using FaceMarq.Bridge.Api;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FaceMarq.Bridge;

/// <summary>Fetches what is new in the old system every few minutes, until it is switched off. The old system may be away at any time.</summary>
internal sealed class Follower(IServiceScopeFactory scopes, Settings settings, Clock clock, Gate gate, ILogger<Follower> log) : BackgroundService
{
    private const int FailuresBeforeAlert = 2, NewsShown = 50;
    private static readonly TimeSpan RecordsEvery = TimeSpan.FromMinutes(30), DeepEvery = TimeSpan.FromHours(1);
    // punches of people without a unit: they are looked at again after a restart, not every few minutes
    private readonly HashSet<Guid> _refused = [];

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(stopping))
            {
                try { if (settings.Private<Following>(Bridge.FollowKey) is { On: true } f && (f.LastTry is not { } last || clock.Utc - last >= TimeSpan.FromMinutes(f.Minutes))) await Round(stopping); }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Following the old system failed"); }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>One look at the old system. False when somebody else is using the connection.</summary>
    /// <param name="patience">How long to wait for the connection.</param>
    public async Task<bool> Round(CancellationToken cancel, TimeSpan patience = default)
    {
        using var turn = gate.Run is null ? await gate.TryEnter(patience, cancel) : null;
        if (turn is null) return false;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var alerts = scope.ServiceProvider.GetRequiredService<Alerts>();
        if (settings.Private<Following>(Bridge.FollowKey) is not { On: true } state || settings.Private<OldLogin>(Bridge.LoginKey) is not { } login) return true;
        var now = clock.Utc;
        try
        {
            state = await Fetch(scope.ServiceProvider, db, alerts, state, login, now, cancel);
            await alerts.Resolve(Bridge.AwayAlert);
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            if (e is not Problem) log.LogError(e, "Fetching from the old system failed");
            state = state with { LastTry = now, Failures = state.Failures + 1, Problem = e is Problem ? e.Message : "Something went wrong. It has been written to the log of the server." };
            if (state.Failures == FailuresBeforeAlert)
                await alerts.Raise(Bridge.AwayAlert, Severity.Warning, "The old system cannot be reached", $"{state.Problem} New punches are missing here until it answers again; then they are fetched.", Bridge.PageLink);
        }
        await using var fresh = scopes.CreateAsyncScope();
        // it may have been switched off while this was working
        if (settings.Private<Following>(Bridge.FollowKey) is { On: true } current) await settings.Set(fresh.ServiceProvider.GetRequiredService<Db>(), Bridge.FollowKey, state with { Minutes = current.Minutes });
        return true;
    }

    private async Task<Following> Fetch(IServiceProvider services, Db db, Alerts alerts, Following state, OldLogin login, DateTimeOffset now, CancellationToken cancel)
    {
        var choices = settings.Private<CopyChoices>(Bridge.ChoicesKey)!;
        var importer = ActivatorUtilities.CreateInstance<Importer>(services);
        var report = new Report();
        await using var old = services.GetRequiredService<OpenOld>()(login);
        await importer.Start(old, report, cancel);

        List<OldPunch> news = [];
        var deep = state.LastDeep is not { } d || now - d >= DeepEvery;
        if (choices.Punches)
        {
            // terminals that were offline deliver late, so once an hour a longer look back
            var since = clock.Now.AddDays(deep ? -60 : -2);
            if (choices.From is { } from && from.ToDateTime(TimeOnly.MinValue) is var first && first > since) since = first;
            var there = await old.Read(OldQuery.RecentPunches, r => r.Guid("ID")!.Value, cancel, ("@from", since));
            var here = (await db.Punches.AsNoTracking().Where(p => p.At >= since.AddDays(-1) && p.SourceRef != null).Select(p => p.SourceRef!).ToListAsync(cancel)).ToHashSet();
            news = await importer.Fetch([.. there.Where(id => !here.Contains(id.ToString()) && !_refused.Contains(id))]);
        }

        var stranger = news.Exists(p => !importer.Knows(p.PersonId));
        if (stranger || state.LastRecords is not { } r || now - r >= RecordsEvery)
        {
            await importer.Masters();
            await importer.Terminals();
            await importer.People(null, true);
            if (choices.Faces) await importer.Faces();
            if (choices.Punches) await importer.Actions(importer.LastAction);
            state = state with { LastRecords = now };
        }

        var wrongClock = false;
        List<StoredPunch> stored = [];
        if (news.Count > 0)
        {
            _refused.UnionWith(news.Where(p => !importer.Knows(p.PersonId)).Select(p => p.Id));
            stored = await importer.Store(news.ToAsyncEnumerable(), marks => { var fixes = Slow(marks, state.LastGood, now); wrongClock = fixes.Wrong; return choices.FixClock ? fixes.Minutes : []; }, choices.FixClock);
            if (wrongClock) await alerts.Raise(Bridge.ClockAlert, Severity.Warning, "The old system's clock is wrong", "Punches are arriving with a time that is hours too early. Check the clock and time zone of the the old system server. FaceMarq corrects the time where it is sure and notes it on the punch.", Bridge.PageLink);
            else if (stored.Count > 0) await alerts.Resolve(Bridge.ClockAlert);
        }

        var open = Bridge.OpenFrom(choices, choices.From ?? DateOnly.MinValue);
        if (importer.Touched.Count > 0) await importer.Open(open > clock.Today.AddDays(-62) ? open : clock.Today.AddDays(-62), importer.Touched);
        foreach (var group in stored.Where(p => !importer.Touched.Contains(p.EmployeeId)).GroupBy(p => p.EmployeeId).GroupBy(g => DateOnly.FromDateTime(g.Min(p => p.At)).AddDays(-1), g => g.Key))
            await importer.Open(group.Key, [.. group]);
        await Tell(services, db, stored, cancel);

        var contact = await importer.Contact();
        var changed = report.Counts.Where(c => c.Name != "Punches").Sum(c => c.Added + c.Changed);
        return state with { LastTry = now, LastGood = now, LastDeep = deep ? now : state.LastDeep, Problem = null, Failures = 0, NewPunches = state.NewPunches + stored.Count(p => p.IsNew), ChangedRecords = state.ChangedRecords + changed, Contact = contact };
    }

    /// <summary>
    /// A punch that was not there at the last look, but claims to have been stored long before it, was stored by a server whose
    /// clock is behind. If the distance fits the one to UTC, the real time is known.
    /// </summary>
    internal static (Dictionary<int, int> Minutes, bool Wrong) Slow(List<ClockMark> marks, DateTimeOffset? lastLook, DateTimeOffset now, int zone)
    {
        Dictionary<int, int> fixes = [];
        var wrong = false;
        if (lastLook is not { } last) return (fixes, false);
        for (var i = 0; i < marks.Count; i++)
        {
            var made = marks[i].Created;
            var (least, most) = ((last.UtcDateTime - made).TotalMinutes, (now.UtcDateTime - made).TotalMinutes);
            if (least < 60 || Math.Abs((marks[i].At - made).TotalMinutes - zone) > 5) continue;
            wrong = true;
            if (zone > 60 && least - 10 <= zone && zone <= most + 10) fixes[i] = zone;
        }
        return (fixes, wrong);
    }
    private (Dictionary<int, int> Minutes, bool Wrong) Slow(List<ClockMark> marks, DateTimeOffset? lastLook, DateTimeOffset now) => Slow(marks, lastLook, now, (int)clock.Zone.GetUtcOffset(now).TotalMinutes);

    /// <summary>Shows new punches on the live pages.</summary>
    private async Task Tell(IServiceProvider services, Db db, List<StoredPunch> stored, CancellationToken cancel)
    {
        var news = stored.Where(p => p.IsNew && p.At >= clock.Now.AddHours(-1)).TakeLast(NewsShown).ToList();
        if (news.Count == 0) return;
        var (live, people, punches) = (services.GetRequiredService<Live>(), news.Select(p => p.EmployeeId).ToList(), news.Select(p => p.Id).ToList());
        var who = await db.Employees.AsNoTracking().Where(e => people.Contains(e.Id)).Select(e => new { e.Id, e.Name, e.EmpNo, e.PhotoId, e.UnitId }).ToDictionaryAsync(e => e.Id, cancel);
        var ways = await db.Punches.AsNoTracking().Where(p => punches.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Direction, cancel);
        foreach (var p in news)
            if (who.TryGetValue(p.EmployeeId, out var e))
                live.Send(new LiveEvent("punch", e.UnitId, new { id = p.Id, employeeId = e.Id, name = e.Name, empNo = e.EmpNo, photoId = e.PhotoId, at = p.At, terminalId = p.TerminalId, source = p.Source, direction = ways.GetValueOrDefault(p.Id).ToString() }));
    }
}
