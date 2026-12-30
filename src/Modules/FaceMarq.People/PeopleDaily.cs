namespace FaceMarq.People;

/// <summary>Carries out what was planned for a later date: transfers and last days. Also watches documents that run out.</summary>
public sealed class PeopleDaily(IServiceScopeFactory scopes, Clock clock, ILogger<PeopleDaily> log) : BackgroundService
{
    public const int DocumentDays = 30;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        DateOnly? done = null;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (done != clock.Today)
                {
                    var today = clock.Today;
                    await Run(today, stop);
                    done = today;
                }
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Planned transfers and leavings could not be carried out and will be tried again"); }
            await Task.Delay(TimeSpan.FromMinutes(1), stop);
        }
    }

    private async Task Run(DateOnly today, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var work = scope.ServiceProvider.GetRequiredService<PeopleWork>();
        var moving = await db.Employees.Where(e => db.EmployeeUnits.Any(u => u.EmployeeId == e.Id && u.Since <= today && u.UnitId != e.UnitId && !db.EmployeeUnits.Any(o => o.EmployeeId == e.Id && o.Since <= today && o.Since > u.Since))).ToListAsync(stop);
        foreach (var e in moving)
            await work.Arrive(e, await db.EmployeeUnits.Where(u => u.EmployeeId == e.Id && u.Since <= today).OrderByDescending(u => u.Since).Select(u => u.UnitId).FirstAsync(stop));
        var leaving = await db.Employees.Where(e => e.State == EmployeeState.Active && e.LeftOn < today).ToListAsync(stop);
        foreach (var e in leaving) await work.Gone(e);
        await db.SaveChangesAsync(stop);
        if (moving.Count + leaving.Count > 0) log.LogInformation("Carried out {Moves} planned transfers and {Leavings} last days", moving.Count, leaving.Count);
        await RemindOfDocuments(db, scope.ServiceProvider.GetRequiredService<Alerts>(), today, stop);
    }

    private static async Task RemindOfDocuments(Db db, Alerts alerts, DateOnly today, CancellationToken stop)
    {
        var until = today.AddDays(DocumentDays);
        var ending = await db.EmployeeDocuments.Where(d => d.ValidUntil <= until && d.Employee!.State == EmployeeState.Active && !db.EmployeeDocuments.Any(o => o.EmployeeId == d.EmployeeId && o.Kind == d.Kind && o.ValidUntil > d.ValidUntil))
            .GroupBy(d => new { d.Employee!.UnitId, d.Employee.Unit!.Name }).Select(g => new { g.Key.UnitId, g.Key.Name, Count = g.Select(d => d.EmployeeId).Distinct().Count() }).ToListAsync(stop);
        foreach (var u in ending)
            await alerts.Raise($"documents:{u.UnitId}", Severity.Warning, $"Documents end soon at {u.Name}", $"{u.Count} {(u.Count == 1 ? "person has a document that ends" : "people have documents that end")} within {DocumentDays} days or already ended.", $"/people?unit={u.UnitId}&documents={DocumentDays}", u.UnitId);
        var still = ending.Select(u => $"documents:{u.UnitId}").ToHashSet();
        foreach (var key in await db.Alerts.Where(a => a.ResolvedAt == null && a.Key.StartsWith("documents:")).Select(a => a.Key).ToListAsync(stop))
            if (!still.Contains(key)) await alerts.Resolve(key);
    }
}
