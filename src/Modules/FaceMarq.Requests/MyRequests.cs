using FaceMarq.Requests.Api;

namespace FaceMarq.Requests;

/// <summary>Asking for something, and following what becomes of it.</summary>
internal static class MyRequests
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/requests", async (int? skip, int? take, Db db, Me me, Clock clock, RequestReader reader, LeaveBalances balances) =>
        {
            var id = me.OwnEmployee;
            // own requests are visible whatever units the person may see
            var all = db.Requests.IgnoreQueryFilters().AsNoTracking().Where(r => r.EmployeeId == id);
            // what needs an answer first, then what waits, then the rest with the newest on top
            var rows = await all.Include(r => r.LeaveType).Include(r => r.Shift).Include(r => r.Steps).ThenInclude(s => s.User).AsSplitQuery()
                .OrderBy(r => r.State == RequestState.SentBack ? 0 : r.State == RequestState.Waiting ? 1 : 2).ThenByDescending(r => r.Id).Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? 20, 1, 100)).ToListAsync();
            var person = await db.Employees.IgnoreQueryFilters().AsNoTracking().SingleAsync(e => e.Id == id);
            var who = new Who(id, person.DepartmentId, person.UnitId);
            var plan = rows.Count == 0 ? null : (await PersonPlan.Load(db, [id], rows.Min(r => r.FirstDay), rows.Max(r => r.LastDay)))[id];
            List<MyRequest> shown = [];
            foreach (var r in rows)
            {
                var steps = r.Steps.Where(s => s.Action != Actions.Roster).OrderBy(s => s.Id).ToList();
                var cancel = r.State == RequestState.Approved && steps.LastOrDefault()?.Action == Actions.CancelAsked;
                var open = r.State is RequestState.Waiting or RequestState.SentBack;
                shown.Add(new MyRequest(r.Id, r.Kind, r.State, cancel, r.FirstDay, r.LastDay, r.HalfDay, plan!.Counted(r.Kind, r.FirstDay, r.LastDay, balances.Rules).Count * (r.HalfDay ? 0.5m : 1), r.LeaveTypeId, r.LeaveType?.Name, r.InAt, r.OutAt, r.ShiftId, r.Shift?.Name,
                    r.Reason, r.CreatedAt, await reader.WaitsFor(r.State, cancel, r.Level, who), [.. steps.Select(s => new RequestStepRow(s.Action, s.User?.DisplayName, s.Note, s.At))],
                    open, open, r.State == RequestState.Approved && !cancel && !PersonPlan.Days(r.FirstDay, r.LastDay).Any(plan.Closed)));
            }
            var year = LeaveYear.Of(clock.Today, balances.Rules.YearStarts);
            var left = await balances.For([id], year);
            var types = await db.LeaveTypes.AsNoTracking().Where(t => t.ArchivedAt == null).OrderBy(t => t.DaysPerYear == null).ThenBy(t => t.Name).ToListAsync();
            return new MyRequestsPage(shown, await all.CountAsync(), [.. types.Select(t => (t, b: left[(id, t.Id)])).Select(x => new MyLeave(x.t.Id, x.t.Code, x.t.Name, x.t.Paid, x.b.Given, x.b.Taken, x.b.Waiting, x.b.Left))], balances.YearName(year), await reader.Turn());
        }).OwnData();

        api.MapPost("/requests/check", (RequestInput x, int? existing, Me me, RequestDesk desk) => desk.Check(me.OwnEmployee, x, existing)).OwnData();
        api.MapPost("/requests", async (RequestInput x, Me me, RequestDesk desk) => new Created(await desk.Ask(me.OwnEmployee, x))).OwnData();
        api.MapPut("/requests/{id:int}", async (int id, RequestInput x, Me me, RequestDesk desk) =>
        {
            await desk.Answer(me.OwnEmployee, id, x);
            return Results.NoContent();
        }).OwnData();
        api.MapPost("/requests/{id:int}/withdraw", async (int id, Me me, RequestDesk desk) =>
        {
            await desk.Withdraw(me.OwnEmployee, id);
            return Results.NoContent();
        }).OwnData();
        api.MapPost("/requests/{id:int}/cancel", async (int id, MyNote x, Me me, RequestDesk desk) =>
        {
            await desk.AskCancel(me.OwnEmployee, id, x.Note);
            return Results.NoContent();
        }).OwnData();
    }
}
