namespace FaceMarq.Requests;

/// <summary>
/// Tells people what happened: open pages at once, the bell while requests wait in a unit, and an e-mail to those whose
/// employee record has an address when a mail server is set up. E-mails say who and what, never the reason somebody gave.
/// </summary>
internal sealed class Notices(Db db, Live live, Alerts alerts, Mail mail, Clock clock, ILogger<Notices> log)
{
    private static readonly TimeSpan Late = TimeSpan.FromHours(48);

    /// <summary>A request waits for somebody new, or was approved in the same step.</summary>
    public async Task Asked(int id, bool decided)
    {
        if (decided) { await Settled(id); return; }
        // background work, not limited to units: the request was checked by whoever changed it
        var r = await db.Requests.IgnoreQueryFilters().AsNoTracking().Include(x => x.Employee).Include(x => x.LeaveType).SingleAsync(x => x.Id == id);
        var levels = (await Deciders.Load(db, clock.Today)).For(new Who(r.EmployeeId, r.Employee!.DepartmentId, r.Employee.UnitId));
        var now = Deciders.Now(levels, r.Level)?.People ?? [];
        Tell(r, now.Select(p => p.Id));
        await Bell(r.Employee.UnitId, true);
        if (mail.Ready && now.Count > 0)
        {
            var employees = now.Select(p => p.EmployeeId).OfType<int>().ToArray();
            var to = await db.Employees.IgnoreQueryFilters().Where(e => employees.Contains(e.Id) && e.Email != null && e.State == EmployeeState.Active).Select(e => e.Email!).ToListAsync();
            Send(to, $"{r.Employee.Name} asks for {Words(r)}", $"{r.Employee.Name} ({r.Employee.EmpNo}) asks for {Words(r)}.\n\nPlease decide in FaceMarq under Requests.");
        }
    }

    /// <summary>A request was decided, sent back or withdrawn.</summary>
    public async Task Settled(int id)
    {
        var r = await db.Requests.IgnoreQueryFilters().AsNoTracking().Include(x => x.Employee).Include(x => x.LeaveType).SingleAsync(x => x.Id == id);
        var users = await db.Users.Where(u => u.EmployeeId == r.EmployeeId).Select(u => u.Id).ToListAsync();
        Tell(r, users);
        await Bell(r.Employee!.UnitId, false);
        var what = r.State switch { RequestState.Approved => "is approved", RequestState.Rejected => "was rejected", RequestState.SentBack => "came back with a question", RequestState.Revoked => "is no longer approved", _ => null };
        if (mail.Ready && what is not null && users.Count > 0 && r.Employee.Email is { } to) Send([to], $"Your request for {Words(r)} {what}", $"Your request for {Words(r)} {what}.\n\nOpen My requests in FaceMarq to see the details.");
    }

    private void Tell(Request r, IEnumerable<int> users)
    {
        // no names here: the pages read what they may see by themselves
        live.Send(new LiveEvent("alert", r.Employee!.UnitId, new { requests = true }));
        foreach (var user in users.Distinct()) live.Send(new LiveEvent("alert", null, new { requests = true }, user));
    }

    /// <summary>One line in the bell per unit while requests wait there.</summary>
    /// <param name="fresh">Lights the bell again for people who have seen the line before.</param>
    public async Task Bell(int unit, bool fresh)
    {
        var key = $"requests:{unit}";
        var waiting = await db.Requests.IgnoreQueryFilters().Where(r => r.Employee!.UnitId == unit).Where(RequestReader.IsOpen).Where(r => r.State != RequestState.SentBack)
            .Select(r => r.Steps.OrderByDescending(s => s.Id).Select(s => (DateTimeOffset?)s.At).FirstOrDefault() ?? r.CreatedAt).ToListAsync();
        if (waiting.Count == 0) { await alerts.Resolve(key); return; }
        var name = await db.Units.IgnoreQueryFilters().Where(u => u.Id == unit).Select(u => u.Name).SingleAsync();
        var (oldest, late) = (waiting.Min(), clock.Utc - waiting.Min() > Late);
        var title = $"{(waiting.Count == 1 ? "1 request waits" : $"{waiting.Count} requests wait")} in {name}";
        var text = $"{(waiting.Count == 1 ? "It has waited" : "The oldest has waited")} since {clock.ToLocal(oldest):d MMM, HH:mm}.";
        var severity = late ? Severity.Warning : Severity.Info;
        var changed = await db.Alerts.IgnoreQueryFilters().Where(a => a.Key == key && a.ResolvedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Title, title).SetProperty(a => a.Text, text).SetProperty(a => a.Severity, severity).SetProperty(a => a.SeenAt, a => fresh ? null : a.SeenAt));
        if (changed == 0) await alerts.Raise(key, severity, title, text, $"/time/requests?view=open&unit={unit}", unit);
    }

    /// <summary>Once a morning: whoever has let a request wait for two days hears about it.</summary>
    public async Task Remind()
    {
        if (!mail.Ready) return;
        var deciders = await Deciders.Load(db, clock.Today);
        var waiting = await db.Requests.AsNoTracking().Where(r => r.State == RequestState.Waiting).Select(r => new { r.EmployeeId, r.Employee!.DepartmentId, r.Employee.UnitId, r.Level, Since = r.Steps.OrderByDescending(s => s.Id).Select(s => (DateTimeOffset?)s.At).FirstOrDefault() ?? r.CreatedAt }).ToListAsync();
        var late = waiting.Where(r => clock.Utc - r.Since > Late).SelectMany(r => Deciders.Now(deciders.For(new Who(r.EmployeeId, r.DepartmentId, r.UnitId)), r.Level)?.People ?? []).Where(p => p.EmployeeId is not null).GroupBy(p => p.EmployeeId!.Value).ToDictionary(g => g.Key, g => g.Count());
        var addresses = await db.Employees.AsNoTracking().Where(e => late.Keys.Contains(e.Id) && e.Email != null && e.State == EmployeeState.Active).Select(e => new { e.Id, e.Email }).ToListAsync();
        foreach (var a in addresses) Send([a.Email!], $"{(late[a.Id] == 1 ? "1 request waits" : $"{late[a.Id]} requests wait")} for your decision", "They have waited for more than two days. After five days the next level may decide as well.\n\nPlease open FaceMarq under Requests.");
    }

    /// <summary>In the background: a slow mail server must not hold up a decision.</summary>
    private void Send(IReadOnlyCollection<string> to, string subject, string text)
    {
        if (to.Count == 0) return;
        _ = Task.Run(async () =>
        {
            try { await mail.Send(to, subject, text); }
            catch (Exception e) { log.LogWarning(e, "An e-mail about a request could not be sent"); }
        });
    }

    private static string Words(Request r)
    {
        var what = r.Kind switch { RequestKind.Leave => r.LeaveType!.Name.ToLowerInvariant(), RequestKind.MissedPunch => "a missed punch", RequestKind.LateOrEarly => "coming late or leaving early", RequestKind.Duty => "duty elsewhere", _ => "another shift" };
        return $"{what}, {(r.FirstDay == r.LastDay ? $"{r.FirstDay:d MMM yyyy}" : $"{r.FirstDay:d MMM} to {r.LastDay:d MMM yyyy}")}";
    }
}

/// <summary>Keeps the bell right when nothing else happens, and sends the morning's reminder.</summary>
internal sealed class RequestClock(IServiceScopeFactory scopes, Clock clock, Settings settings, ILogger<RequestClock> log) : BackgroundService
{
    private const string Reminded = "requests.reminded";

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<Db>();
                var notices = scope.ServiceProvider.GetRequiredService<Notices>();
                var units = await db.Requests.Where(RequestReader.IsOpen).Select(r => r.Employee!.UnitId).Distinct().ToListAsync(stop);
                // a person may have moved, so units with an old line in the bell are looked at too
                var lit = await db.Alerts.Where(a => a.ResolvedAt == null && a.Key.StartsWith("requests:")).Select(a => a.UnitId).ToListAsync(stop);
                foreach (var unit in units.Union(lit.OfType<int>())) await notices.Bell(unit, false);
                if (clock.Now.Hour >= 8 && settings.Private<string>(Reminded) != $"{clock.Today:yyyy-MM-dd}")
                {
                    await settings.Set(db, Reminded, $"{clock.Today:yyyy-MM-dd}");
                    await notices.Remind();
                }
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Requests that wait could not be checked"); }
            await Task.Delay(TimeSpan.FromMinutes(15), stop);
        }
    }
}
