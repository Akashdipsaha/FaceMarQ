using FaceMarq.Terminals.Link;

namespace FaceMarq.Terminals;

/// <summary>
/// Keeps terminals right without anybody thinking about it: sends new people and faces, takes off those who left or are blocked,
/// raises an alert when a terminal goes silent, and picks up jobs that got stuck.
/// </summary>
public sealed class Care(IServiceScopeFactory scopes, LinkDesk desk, Bell bell, Clock clock, Settings settings, Facts facts, ILogger<Care> log) : BackgroundService
{
    private static readonly TimeSpan Round = TimeSpan.FromMinutes(1), ForgetStrangers = TimeSpan.FromDays(7);
    private DateTimeOffset _started;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        _started = clock.Utc;
        while (!stop.IsCancellationRequested)
        {
            foreach (var work in (Func<Task>[])[Watch, desk.Sweep, Balance, Tidy])
                try { await work(); }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Part of the care for devices failed and is tried again in a minute"); }
            try
            {
                await bell.Wait(Round, stop);
                // several changes in a row become one round
                await Task.Delay(TimeSpan.FromSeconds(2), stop);
            }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Hours of the day, also across midnight. The same hour twice means always.</summary>
    public static bool Within(int hour, int from, int to) => from == to || (from < to ? hour >= from && hour < to : hour >= from || hour < to);

    private async Task Watch()
    {
        var quiet = TimeSpan.FromMinutes(Math.Max(2, settings.Int("terminals.quiet")));
        // after a restart every terminal gets the chance to call in first
        if (clock.Utc - _started < quiet) return;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var alerts = scope.ServiceProvider.GetRequiredService<Alerts>();
        var open = await db.Alerts.Where(a => a.ResolvedAt == null && a.Key.StartsWith("terminal-offline:")).Select(a => a.Key).ToListAsync();
        var mayRaise = Within(clock.Now.Hour, settings.Int("terminals.alertFrom"), settings.Int("terminals.alertTo"));
        foreach (var t in await db.Terminals.AsNoTracking().Where(t => t.LastSeen != null).ToListAsync())
        {
            var key = $"terminal-offline:{t.Id}";
            var silent = t.RetiredAt is null && clock.Utc - t.LastSeen > quiet;
            if (!silent) { if (open.Contains(key)) await alerts.Resolve(key); }
            else if (mayRaise && !open.Contains(key))
            {
                var people = await db.TerminalPeople.CountAsync(p => p.TerminalId == t.Id);
                var since = clock.ToLocal(t.LastSeen!.Value);
                await alerts.Raise(key, Severity.Serious, $"{t.Name} is offline", $"No contact since {(since.Date == clock.Now.Date ? since.ToString("HH:mm") : since.ToString("d MMM HH:mm"))}.{(people > 0 ? $" {Words.Count(people, "person punches", "people punch")} there." : "")} Check its power and network. Punches stay on the device and arrive when it is back.", $"/devices/{t.Id}", t.UnitId);
            }
        }
    }

    /// <summary>Strangers that gave up calling are dropped, so that the list always has room for a new one.</summary>
    private async Task Tidy()
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var alerts = scope.ServiceProvider.GetRequiredService<Alerts>();
        var longAgo = clock.Utc - ForgetStrangers;
        foreach (var serial in await db.UnknownTerminals.Where(u => u.LastSeen < longAgo).Select(u => u.Serial).ToListAsync())
        {
            await db.UnknownTerminals.Where(u => u.Serial == serial && u.LastSeen < longAgo).ExecuteDeleteAsync();
            await alerts.Resolve($"terminal-unknown:{serial}");
        }
    }

    public async Task Balance()
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        // only terminals that talk to this server; imported ones may still be served by the old system
        var ids = (await db.Terminals.AsNoTracking().Where(t => t.RetiredAt == null && t.Family != TerminalFamily.Kiosk).Select(t => t.Id).ToListAsync()).Where(id => facts.Of(id).LinkedAt is not null).ToArray();
        if (ids.Length == 0) return;
        var reach = await Reach.Load(db, clock.Today, ids);
        foreach (var id in ids)
        {
            // first find out who it already knows
            if (await db.TerminalJobs.AnyAsync(j => j.TerminalId == id && j.Kind == JobKind.ReadInfo && (j.State == JobState.Waiting || j.State == JobState.Sent))) continue;
            var t = await db.Terminals.AsNoTracking().SingleAsync(x => x.Id == id);
            var known = facts.Of(id);
            // remembered, so that they come back after a block, a reset or a new device in the same place
            var picked = facts.Picked(id);
            var there = await db.TerminalPeople.AsNoTracking().Where(p => p.TerminalId == id && p.State == OnTerminal.Present).Select(p => p.EmployeeId).ToListAsync();
            var guests = reach.Guests(id, there).Except(picked.Kept).Except(picked.Left).ToList();
            if (guests.Count > 0) await facts.Remember(db, id, guests);
            var d = await Compare(db, facts, clock, reach, id);
            // not if the device was replaced or its list was read meanwhile
            if (known.Settles(d.Extras, clock.Utc)) await facts.Change(db, id, f => f == known ? f with { SettledAt = clock.Utc } : f);
            var queue = scope.ServiceProvider.GetRequiredService<JobQueue>();
            await queue.ForPeople(id, JobKind.SendFace, d.SendFace, null);
            await queue.ForPeople(id, JobKind.SendPerson, d.SendName, null);
            var alerts = scope.ServiceProvider.GetRequiredService<Alerts>();
            if (d.Ask) await alerts.Raise($"terminal-remove:{id}", Severity.Warning, $"Should people be removed from {t.Name}?", "They have left, are blocked or were taken off by hand. Nobody is removed until somebody answers on the device's page.", $"/devices/{id}", t.UnitId);
            else
            {
                await alerts.Resolve($"terminal-remove:{id}");
                await queue.ForPeople(id, JobKind.RemovePerson, d.Remove, null);
            }
        }
    }

    /// <summary>What would have to happen on this terminal. The page shows the same as the automatic care does.</summary>
    public static async Task<Difference> Compare(Db db, Facts facts, Clock clock, Reach reach, int id)
    {
        // terminals know people by number, so without one nobody can be sent or taken off
        var has = await db.TerminalPeople.AsNoTracking().Where(p => p.TerminalId == id && p.Employee!.DeviceNo != null).Select(p => new Has(p.EmployeeId, p.State, p.HasFace, p.UpdatedAt)).ToListAsync();
        var yesterday = clock.Utc.AddDays(-1);
        // a job that failed is not repeated all day; tomorrow it is tried once more
        var busy = await db.TerminalJobs.AsNoTracking().Where(j => j.TerminalId == id && j.EmployeeId != null && (j.State == JobState.Waiting || j.State == JobState.Sent || j.State == JobState.Failed && j.FinishedAt > yesterday)
            && (j.Kind == JobKind.SendFace || j.Kind == JobKind.SendPerson || j.Kind == JobKind.RemovePerson)).Select(j => j.EmployeeId!.Value).Distinct().ToListAsync();
        return Difference.Between(reach.Wanted(id, facts.Picked(id), has.Select(h => h.EmployeeId)), has, busy.ToHashSet(), facts.Of(id).SettledAt is null, id);
    }
}
