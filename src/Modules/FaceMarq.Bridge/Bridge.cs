using System.Globalization;
using FaceMarq.Bridge.Api;

namespace FaceMarq.Bridge;

/// <summary>What the follower remembers between two rounds.</summary>
internal sealed record Following(bool On, int Minutes)
{
    public static readonly Following Off = new(false, 5);
    public DateTimeOffset? LastGood { get; init; }
    public DateTimeOffset? LastTry { get; init; }
    public DateTimeOffset? LastRecords { get; init; }
    public DateTimeOffset? LastDeep { get; init; }
    public string? Problem { get; init; }
    public int Failures { get; init; }
    public int NewPunches { get; init; }
    public int ChangedRecords { get; init; }
    /// <summary>Last contact of each terminal as the old system reported it, so it can be taken back when following ends.</summary>
    public Dictionary<int, DateTimeOffset> Contact { get; init; } = [];
}

/// <summary>What the page needs: the login, the choices, the import and its result.</summary>
internal sealed class Bridge(Db db, Settings settings, Clock clock, Gate gate, Tasks tasks, Alerts alerts, IHostApplicationLifetime app, OpenOld open)
{
    public const string LoginKey = "import.login", FoundKey = "import.found", ChoicesKey = "import.choices", ResultKey = "import.result", FollowKey = "import.follow", MonthsKey = "import.months";
    public const string AwayAlert = "import.away", ClockAlert = "import.clock", PageLink = "/setup/import";
    private const int Sample = 200;

    private DateOnly LastMonth => new DateOnly(clock.Today.Year, clock.Today.Month, 1).AddMonths(-1);
    private CopyChoices Choices => settings.Private<CopyChoices>(ChoicesKey) ?? new(null, LastMonth, true, true, true, true, true, false);

    public async Task<CopyState> State()
    {
        var login = settings.Private<OldLogin>(LoginKey);
        var follow = settings.Private<Following>(FollowKey) ?? Following.Off;
        var result = settings.Private<CopyResult>(ResultKey);
        var run = gate.Run?.Now;
        // the server was restarted in the middle of it
        if (result is { State: ImportState.Running } && run is null) result = result with { State = ImportState.Stopped, Message = "The server was restarted before the import was finished. Start it again; nothing will be there twice." };
        var before = result is null ? await db.Employees.CountAsync() : 0;
        return new(login is null ? null : new(login.Server, login.Database, login.User, login.CheckCertificate), settings.Private<CopyFound>(FoundKey), Choices, LastMonth, run, result,
            new(follow.On, follow.Minutes, follow.LastGood, follow.LastTry, follow.Problem, follow.NewPunches, follow.ChangedRecords), before);
    }

    public async Task<CopyFound> Test(CopyConnect x, CancellationToken cancel)
    {
        string Need(string? text, string field, string what) => text?.Trim() is { Length: > 0 } t ? t : throw new Problem($"Enter {what}.", field);
        var (server, database, user) = (Need(x.Server, "server", "the address of the SQL Server"), Need(x.Database, "database", "the name of the database"), Need(x.User, "user", "the user name"));
        var password = x.Password;
        if (string.IsNullOrEmpty(password))
        {
            // the stored password must not travel to a server somebody else typed in
            if (settings.Private<OldLogin>(LoginKey) is not { } stored || !stored.Server.Equals(server, StringComparison.OrdinalIgnoreCase) || !stored.User.Equals(user, StringComparison.OrdinalIgnoreCase)) throw new Problem("Enter the password.", "password");
            password = stored.Password;
        }
        var login = new OldLogin(server, database, user, password, x.CheckCertificate);
        using var turn = await gate.TryEnter(TimeSpan.FromSeconds(20), cancel) ?? throw Busy();
        await using var old = open(login);
        var found = await Look(old, cancel);
        await settings.Set(db, LoginKey, login);
        await settings.Set(db, FoundKey, found);
        // it answers again, so what went wrong before is over, and following goes on now instead of at its next turn
        if (settings.Private<Following>(FollowKey) is { On: true, Problem: not null } follow) await settings.Set(db, FollowKey, follow with { Problem = null, LastTry = null });
        db.Audit("Connected", "Old records", $"{database} on {server}");
        await db.SaveChangesAsync(cancel);
        return found;
    }

    private async Task<CopyFound> Look(IOldSource old, CancellationToken cancel) => (await old.Read(OldQuery.Summary, r => Found(r, clock.Utc), cancel))[0];

    internal static CopyFound Found(OldRow r, DateTimeOffset at) => new CopyFound(at, r.Int("Units") ?? 0, r.Int("People") ?? 0, r.Int("Active") ?? 0, r.Int("Terminals") ?? 0, r.Long("Punches") ?? 0, r.Time("FirstPunch"), r.Time("LastPunch"));

    private static Problem Busy() => new("FaceMarQ is reading from the old system at this moment. Try again when it has finished.", status: 409);

    public async Task Forget()
    {
        if (gate.Run is not null) throw Busy();
        await Follow(false, (settings.Private<Following>(FollowKey) ?? Following.Off).Minutes);
        await db.Settings.Where(s => s.Key == LoginKey || s.Key == FoundKey).ExecuteDeleteAsync();
        settings.Forget();
        db.Audit("Disconnected", "Old records", "The login was deleted");
        await db.SaveChangesAsync();
    }

    public async Task Follow(bool on, int minutes)
    {
        if (minutes is < 2 or > 120) throw new Problem("Choose between 2 and 120 minutes.", "minutes");
        var now = settings.Private<Following>(FollowKey) ?? Following.Off;
        if (on)
        {
            if (settings.Private<OldLogin>(LoginKey) is null) throw new Problem("Connect to the old system first.", status: 409);
            if (settings.Private<CopyResult>(ResultKey) is not { State: ImportState.Done }) throw new Problem("Finish an import first. Following continues where it ended.", status: 409);
            now = now.On ? now with { Minutes = minutes } : new(true, minutes);
        }
        else
        {
            // from now on only what a terminal tells FaceMarQ itself counts as contact
            foreach (var (id, seen) in now.Contact) await db.Terminals.Where(t => t.Id == id && t.LastSeen == seen).ExecuteUpdateAsync(s => s.SetProperty(t => t.LastSeen, (DateTimeOffset?)null));
            now = now with { On = false, Minutes = minutes, Contact = [], Problem = null, Failures = 0 };
            await alerts.Resolve(AwayAlert);
            await alerts.Resolve(ClockAlert);
        }
        await settings.Set(db, FollowKey, now);
        db.Audit(on ? "Switched on" : "Switched off", "Old records", "Following the old records");
        await db.SaveChangesAsync();
    }

    public async Task Start(CopyChoices x, int? userId)
    {
        var login = settings.Private<OldLogin>(LoginKey) ?? throw new Problem("Connect to the old system first.", status: 409);
        if (x.From > clock.Today) throw new Problem("Choose a day in the past.", "from");
        if (x.KeepUntil.Day != 1 || x.KeepUntil > LastMonth) throw new Problem("Only months that are over can be copied and closed.", "keepUntil");
        if (x.Days && x.From > x.KeepUntil.AddMonths(1).AddDays(-1)) throw new Problem("This month ends before the first day to import.", "keepUntil");
        var turn = await gate.TryEnter(TimeSpan.FromSeconds(10)) ?? throw Busy();
        try
        {
            string[] stages = ["Units, lists, shifts and calendars", "Devices", "People and their rules", .. x.Faces ? ["Faces"] : Array.Empty<string>(), .. x.Users ? ["Accounts"] : Array.Empty<string>(),
                .. x.Punches ? ["Punches and corrections"] : Array.Empty<string>(), .. x.Photos && x.Punches ? ["Punch photos"] : Array.Empty<string>(), .. x.Days ? ["Days of closed months"] : Array.Empty<string>(), "Open days", .. x.Days && x.Punches ? ["Comparison"] : Array.Empty<string>()];
            var run = gate.Run = new Run(stages, app.ApplicationStopping);
            await settings.Set(db, ChoicesKey, x);
            await settings.Set(db, ResultKey, new CopyResult(ImportState.Running, clock.Utc, null, null, [], [], null, []));
            db.Audit("Started", "Old records", "Import of old records");
            await db.SaveChangesAsync();
            var actor = db.Actor;
            await tasks.Start("import", "Import of old records", userId, async (services, progress, _) =>
            {
                try { run.Show(progress); return await Work(services, login, x, run, actor); }
                finally { gate.Run = null; run.Dispose(); turn.Dispose(); }
            });
        }
        catch { gate.Run = null; turn.Dispose(); throw; }
    }

    private static async Task<string?> Work(IServiceProvider services, OldLogin login, CopyChoices x, Run run, Actor actor)
    {
        var (db, settings, clock) = (services.GetRequiredService<Db>(), services.GetRequiredService<Settings>(), services.GetRequiredService<Clock>());
        var importer = ActivatorUtilities.CreateInstance<Importer>(services);
        var report = new Report();
        var started = clock.Utc;
        List<MonthCheck> months = [];
        Agreement? agreement = null;
        db.Actor = actor;
        try
        {
            await using var old = services.GetRequiredService<OpenOld>()(login);
            await run.Begin("Units, lists, shifts and calendars");
            var found = (await old.Read(OldQuery.Summary, r => new { First = r.Time("FirstPunch"), Punches = r.Int("Punches") ?? 0 }, run.Cancel))[0];
            var from = x.From ?? (found.First is { } first ? DateOnly.FromDateTime(first) : new DateOnly(clock.Today.Year, clock.Today.Month, 1));
            await importer.Start(old, report, run.Cancel, run.Report);
            await importer.Masters();
            await run.Begin("Devices");
            await importer.Terminals();
            await run.Begin("People and their rules");
            await importer.People(from, true);
            if (x.Faces) { await run.Begin("Faces"); await importer.Faces(); }
            if (x.Users) { await run.Begin("Accounts"); await importer.Users(); }
            if (x.Punches) { await run.Begin("Punches and corrections"); await importer.Punches(from, x.FixClock, x.From is null ? found.Punches : 0); }
            if (x.Photos && x.Punches) { await run.Begin("Punch photos"); await importer.Photos(); }
            if (x.Days)
            {
                await run.Begin("Days of closed months");
                var before = settings.Private<HashSet<DateOnly>>(MonthsKey) ?? [];
                (months, var copied) = await importer.Days(from, x.KeepUntil, before);
                await settings.Set(db, MonthsKey, before.Concat(copied).Distinct().Order().ToArray());
            }
            await run.Begin("Open days");
            await importer.Open(OpenFrom(x, from), await db.Employees.Select(e => e.Id).ToListAsync(run.Cancel));
            if (x.Days && x.Punches) { await run.Begin("Comparison"); agreement = await importer.Compare(x.KeepUntil, Sample); }
            // the next round of following looks at everything again
            if (settings.Private<Following>(FollowKey) is { } follow) await settings.Set(db, FollowKey, follow with { LastGood = null, LastDeep = null, LastRecords = null });
            var count = report.Counts.Sum(c => c.Added + c.Changed);
            await Finish(ImportState.Done, null);
            db.Audit("Finished", "Old records", "Import of old records", null, report.Counts.ToDictionary(c => c.Name, c => new { c.Added, c.Changed }));
            await db.SaveChangesAsync();
            return string.Create(CultureInfo.InvariantCulture, $"The import is finished: {count:N0} records are new or changed.");
        }
        catch (Exception e)
        {
            var stopped = e is OperationCanceledException && run.Cancel.IsCancellationRequested;
            await Finish(stopped ? ImportState.Stopped : ImportState.Failed, stopped ? "The import was stopped. What was copied before stays; start it again to continue." : e is Problem ? e.Message : "Something went wrong. It has been written to the log of the server. What was copied before stays.");
            if (stopped) return "The import was stopped.";
            throw;
        }

        async Task Finish(ImportState state, string? message)
        {
            await using var scope = services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
            // a context that failed in the middle of something cannot be trusted with the result
            await settings.Set(scope.ServiceProvider.GetRequiredService<Db>(), ResultKey, new CopyResult(state, started, clock.Utc, message, report.Counts, months, agreement, report.Notes));
        }
    }

    /// <summary>The first day FaceMarQ works out by itself.</summary>
    public static DateOnly OpenFrom(CopyChoices x, DateOnly from) => x.Days && x.KeepUntil.AddMonths(1) is var open && open > from ? open : from;

    public void Stop() => (gate.Run ?? throw new Problem("No import is running.", status: 409)).Stop();
}
