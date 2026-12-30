using FaceMarq.Requests.Api;

namespace FaceMarq.Requests;

/// <summary>Requests for the people who decide. Whoever is signed in may ask; what they see depends on their rights and on the approver rules.</summary>
internal static class Inbox
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", async (InboxView? view, RequestKind? kind, int[]? unit, int[]? department, string? q, DateOnly? from, DateOnly? to, int? skip, int? take, Db db, RequestReader reader) =>
        {
            var all = await Filter(await reader.Visible(), db, unit, department, q, from, to);
            var (jump, size) = (Math.Max(0, skip ?? 0), Math.Clamp(take ?? 50, 1, 100));
            var open = await reader.Open(all);
            List<OpenRequest> mine = [];
            foreach (var r in open) if (await reader.IsTurn(r)) mine.Add(r);
            if (view == InboxView.Decided)
            {
                var done = all.Where(r => r.State != RequestState.Waiting && r.State != RequestState.SentBack);
                var counts = await done.GroupBy(r => r.Kind).Select(g => new KindCount(g.Key, g.Count())).ToListAsync();
                if (kind is not null) done = done.Where(r => r.Kind == kind);
                var ids = await done.OrderByDescending(r => r.DecidedAt).ThenByDescending(r => r.Id).Skip(jump).Take(size).Select(r => r.Id).ToListAsync();
                return new InboxPage(await reader.Rows(ids), await done.CountAsync(), mine.Count, open.Count, counts);
            }
            var list = view == InboxView.Open ? open : mine;
            var kinds = list.GroupBy(r => r.Kind).Select(g => new KindCount(g.Key, g.Count())).ToList();
            if (kind is not null) list = [.. list.Where(r => r.Kind == kind)];
            return new InboxPage(await reader.Rows([.. list.Skip(jump).Take(size).Select(r => r.Id)]), list.Count, mine.Count, open.Count, kinds);
        }).OwnData();

        api.MapGet("/export", async (InboxView? view, RequestKind? kind, int[]? unit, int[]? department, string? q, DateOnly? from, DateOnly? to, string? format, Db db, Clock clock, RequestReader reader) =>
        {
            var all = await Filter(await reader.Visible(), db, unit, department, q, from, to);
            if (kind is not null) all = all.Where(r => r.Kind == kind);
            List<int> ids;
            if (view == InboxView.Decided) ids = await all.Where(r => r.State != RequestState.Waiting && r.State != RequestState.SentBack).OrderByDescending(r => r.DecidedAt).Take(10_000).Select(r => r.Id).ToListAsync();
            else
            {
                ids = [];
                foreach (var r in await reader.Open(all)) if (view == InboxView.Open || await reader.IsTurn(r)) ids.Add(r.Id);
            }
            List<RequestRow> rows = [];
            foreach (var part in ids.Chunk(500)) rows.AddRange(await reader.Rows(part));
            db.Audit("Exported", "Request", $"{rows.Count} requests");
            await db.SaveChangesAsync();
            return Sheets.Download($"Requests {clock.Today:yyyy-MM-dd}", rows,
            [
                new("Emp no", r => r.EmpNo, 12), new("Name", r => r.Name, 24), new("Unit", r => r.Unit, 18), new("Department", r => r.Department, 18), new("Request", r => r.LeaveType ?? KindName(r.Kind), 20), new("From", r => r.FirstDay, 13), new("To", r => r.LastDay, 13),
                new("Days", r => r.Kind is RequestKind.MissedPunch or RequestKind.LateOrEarly ? null : r.Days, 8), new("Time in", r => r.InAt?.ToString("HH:mm"), 9), new("Time out", r => r.OutAt?.ToString("HH:mm"), 9), new("Shift", r => r.Shift, 8), new("Reason", r => r.Reason, 40),
                new("State", r => r.CancelAsked ? "Cancellation asked" : StateName(r.State), 18), new("Asked on", r => clock.ToLocal(r.CreatedAt), 19), new("Waits for", r => string.Join(", ", r.WaitsFor), 24), new("Decided by", r => r.DecidedBy, 20), new("Last note", r => r.LastNote, 40),
            ], format);
        }).OwnData();

        api.MapGet("/{id:int}", (int id, RequestReader reader) => reader.Detail(id)).OwnData();

        api.MapPost("/decide", (DecideRequests x, RequestDesk desk) => desk.Decide(x)).OwnData();

        // asking for somebody else

        api.MapPost("/for/check", async (RequestForInput x, RequestReader reader, RequestDesk desk) =>
        {
            await Person(x.EmployeeId, reader);
            return await desk.Check(x.EmployeeId, x.Request);
        }).Needs(Permissions.RequestsDecide);

        api.MapPost("/for", async (RequestForInput x, Me me, RequestReader reader, RequestDesk desk) =>
        {
            await Person(x.EmployeeId, reader);
            if (x.Approve && x.EmployeeId == me.EmployeeId) throw new Problem("Nobody approves their own request. Send it for a decision instead.", "approve", 403);
            return new Created(await desk.Ask(x.EmployeeId, x.Request, x.Approve));
        }).Needs(Permissions.RequestsDecide);
    }

    private static async Task Person(int id, RequestReader reader)
    {
        if (id == 0) throw new Problem("Choose a person.", "employeeId");
        if (!await reader.SeesPerson(id)) throw Problem.NotFound("person");
    }

    private static async Task<IQueryable<Request>> Filter(IQueryable<Request> all, Db db, int[]? unit, int[]? department, string? q, DateOnly? from, DateOnly? to)
    {
        if (unit is { Length: > 0 }) { var units = await UnitTree.Below(db, unit); all = all.Where(r => units.Contains(r.Employee!.UnitId)); }
        if (department is { Length: > 0 }) all = all.Where(r => r.Employee!.DepartmentId != null && department.Contains(r.Employee.DepartmentId.Value));
        if (from is not null) all = all.Where(r => r.LastDay >= from);
        if (to is not null) all = all.Where(r => r.FirstDay <= to);
        if (Like(q) is { } like) all = all.Where(r => EF.Functions.ILike(r.Employee!.Name, like) || EF.Functions.ILike(r.Employee.EmpNo, like));
        return all;
    }

    public static string? Like(string? q) => string.IsNullOrWhiteSpace(q) ? null : $"%{q.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
    public static string KindName(RequestKind kind) => kind switch { RequestKind.Leave => "Leave", RequestKind.MissedPunch => "Missed punch", RequestKind.LateOrEarly => "Late or early", RequestKind.Duty => "Duty elsewhere", _ => "Shift change" };
    public static string StateName(RequestState state) => state switch { RequestState.SentBack => "Sent back", _ => state.ToString() };
}
