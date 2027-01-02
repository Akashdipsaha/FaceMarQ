using FaceMarq.People.Api;

namespace FaceMarq.People;

/// <summary>What can be done with one or many people at once.</summary>
internal static class Actions
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/move", async (MoveInput x, Db db, PeopleWork work) =>
        {
            var people = await work.Load(x.Ids);
            var (unit, since, note) = (await Target(db, x.UnitId), PeopleWork.CheckSince(x.Since, work.Today), Clean.Text(x.Note, 300, "note"));
            List<int> moved = [];
            foreach (var e in people)
            {
                if (e.State == EmployeeState.Left) throw new Problem($"{e.Name} has left. Take them back first.", status: 409);
                if (since < e.JoinDate) throw new Problem($"{e.Name} joined later, on {Words.Show(e.JoinDate)}.", "since");
                if (await work.MoveTo(e, unit, since, note) is not null) moved.Add(e.Id);
            }
            if (moved.Count == 0) throw new Problem(people.Count == 1 ? $"{people[0].Name} already belongs to {unit.Name} on this day." : $"All of them already belong to {unit.Name} on this day.", "unitId");
            return new PeopleChanged(moved.Count, people.Count - moved.Count, await work.Finish(moved, since));
        }).Needs(Permissions.PeopleMove);

        api.MapPost("/move/effect", async (MoveInput x, Db db, PeopleWork work, TerminalLinks links) =>
        {
            var people = await work.Load(x.Ids);
            var unit = await Target(db, x.UnitId);
            var ids = people.Select(e => e.Id).ToList();
            var there = await links.Of(unit.Id);
            var before = people.Select(e => e.UnitId).Distinct().ToList();
            var calendars = await db.Units.Where(u => before.Contains(u.Id)).Select(u => u.HolidayGroupId).Distinct().ToListAsync();
            var known = await db.TerminalPeople.IgnoreQueryFilters().Where(p => ids.Contains(p.EmployeeId) && p.State != OnTerminal.Removing).Select(p => new { p.TerminalId, p.Terminal!.Name, p.Terminal.Family, p.HasFace, Stored = db.DeviceTemplates.Any(t => t.EmployeeId == p.EmployeeId) }).ToListAsync(); // the people were checked
            var others = known.Where(k => there.All(t => t.Id != k.TerminalId)).ToList();
            string[] Names(bool kiosk) => [.. others.Where(k => k.Family == TerminalFamily.Kiosk == kiosk).Select(k => k.Name).Distinct().Order()];
            return new MoveEffect(people.Count(e => e.UnitId != unit.Id), [.. there.Select(t => t.Name)], Names(false), Names(true), calendars.Any(c => c != unit.HolidayGroupId));
        }).Needs(Permissions.PeopleMove);

        api.MapPost("/group", async (GroupInput x, Db db, PeopleWork work) =>
        {
            var people = await work.Load(x.Ids);
            if (x.Set.Count == 0) throw new Problem("Choose what to change.");
            async Task<int?> Item(string key, ListKind kind, int? id) => !x.Set.Contains(key) || id is null || await db.ListItems.AnyAsync(l => l.Id == id && l.Kind == kind && l.ArchivedAt == null) ? id : throw new Problem("Choose an entry from the list.", key);
            var (dep, des, grade, batch, cat) = (await Item("departmentId", ListKind.Department, x.DepartmentId), await Item("designationId", ListKind.Designation, x.DesignationId), await Item("gradeId", ListKind.Grade, x.GradeId), await Item("batchId", ListKind.Batch, x.BatchId), await Item("categoryId", ListKind.Category, x.CategoryId));
            foreach (var e in people)
            {
                if (x.Set.Contains("departmentId")) e.DepartmentId = dep;
                if (x.Set.Contains("designationId")) e.DesignationId = des;
                if (x.Set.Contains("gradeId")) e.GradeId = grade;
                if (x.Set.Contains("batchId")) e.BatchId = batch;
                if (x.Set.Contains("categoryId")) e.CategoryId = cat;
                if (x.Set.Contains("mayPunchByPhone")) e.MayPunchByPhone = x.MayPunchByPhone == true;
            }
            return new PeopleChanged(people.Count, 0, await work.Finish([], null));
        }).Needs(Permissions.PeopleEdit);

        api.MapPost("/rule", async (BulkRuleInput x, Db db, PeopleWork work) =>
        {
            var people = await work.Load(x.Ids);
            var since = PeopleWork.CheckSince(x.Rule.Since, work.Today);
            var rule = await work.Rule(x.Rule, since);
            var ids = people.Select(e => e.Id).ToList();
            var kept = x.KeepRest ? (await db.WorkRules.AsNoTracking().Where(r => ids.Contains(r.EmployeeId) && r.Since <= since).ToListAsync()).GroupBy(r => r.EmployeeId).ToDictionary(g => g.Key, g => g.MaxBy(r => r.Since)!.Rest) : [];
            foreach (var e in people)
            {
                var own = PeopleWork.Copy(rule, since);
                if (kept.TryGetValue(e.Id, out var rest)) own.Rest = rest;
                await work.SetRule(e.Id, own);
            }
            return new PeopleChanged(people.Count, 0, await work.Finish(ids, since));
        }).Needs(Permissions.PeopleEdit);

        api.MapPost("/block", async (BlockInput x, PeopleWork work) =>
        {
            var people = await work.Load(x.Ids);
            var from = x.From ?? throw new Problem("Choose the first day.", "from");
            if (x.Until < from) throw new Problem("This is before the first day.", "until");
            if (x.Until < work.Today) throw new Problem("This day is already over.", "until");
            var reason = Clean.Text(x.Reason, 500, "reason") ?? throw new Problem("Say why, so that others understand it later.", "reason");
            foreach (var e in people)
            {
                if (e.State == EmployeeState.Left) throw new Problem($"{e.Name} has left, so there is nothing to block.", status: 409);
                (e.BlockedFrom, e.BlockedUntil, e.BlockReason) = (from, x.Until, reason);
            }
            return new PeopleChanged(people.Count, 0, await work.Finish([], null));
        }).Needs(Permissions.PeopleBlock);

        api.MapPost("/unblock", async (IdsInput x, PeopleWork work) =>
        {
            var people = (await work.Load(x.Ids)).Where(e => e.BlockedFrom is not null).ToList();
            foreach (var e in people) (e.BlockedFrom, e.BlockedUntil, e.BlockReason) = (null, null, null);
            return new PeopleChanged(people.Count, x.Ids.Count - people.Count, await work.Finish([], null));
        }).Needs(Permissions.PeopleBlock);

        api.MapPost("/leave", async (LeaveInput x, PeopleWork work) =>
        {
            var people = await work.Load(x.Ids);
            var last = x.LastDay ?? throw new Problem("Choose the last day.", "lastDay");
            if (last > work.Today.AddYears(1) || last.Year < 1950) throw new Problem("Check the year of this date.", "lastDay");
            var reason = x.Reason ?? throw new Problem("Choose the reason.", "reason");
            var note = Clean.Text(x.Note, 500, "note");
            foreach (var e in people) await work.Leave(e, last, reason, note);
            return new PeopleChanged(people.Count, 0, await work.Finish([.. people.Select(e => e.Id)], last.AddDays(1)));
        }).Needs(Permissions.PeopleLeave);

        api.MapPost("/leave/effect", async (LeaveInput x, Db db, PeopleWork work) =>
        {
            var ids = (await work.Load(x.Ids)).Select(e => e.Id).ToList();
            var last = x.LastDay ?? work.Today;
            var after = last.AddDays(1).ToDateTime(TimeOnly.MinValue);
            return new LeaveEffect(await db.TerminalPeople.CountAsync(p => ids.Contains(p.EmployeeId) && p.State != OnTerminal.Removing), await db.Users.CountAsync(u => u.EmployeeId != null && ids.Contains(u.EmployeeId.Value) && !u.Disabled && !u.Role!.IsAdmin),
                await db.Requests.CountAsync(r => ids.Contains(r.EmployeeId) && r.FirstDay > last && (r.State == RequestState.Waiting || r.State == RequestState.SentBack)), await db.RosterDays.CountAsync(r => ids.Contains(r.EmployeeId) && r.Date > last),
                await db.Punches.CountAsync(p => ids.Contains(p.EmployeeId) && p.At >= after && p.State == PunchState.Counted));
        }).Needs(Permissions.PeopleLeave);

        api.MapPost("/return", async (ReturnInput x, PeopleWork work) =>
        {
            var people = await work.Load(x.Ids);
            var on = x.On ?? work.Today;
            DateOnly? from = null;
            foreach (var e in people) { var d = await work.Return(e, on); if (from is null || d < from) from = d; }
            return new PeopleChanged(people.Count, 0, await work.Finish([.. people.Select(e => e.Id)], from));
        }).Needs(Permissions.PeopleLeave);

        api.MapPost("/{id:int}/erase", async (int id, PeopleWork work) => { await work.Erase(id); return Results.NoContent(); }).Needs(Permissions.PeopleErase);
    }

    private static async Task<Unit> Target(Db db, int? id) => id is null ? throw new Problem("Choose the unit.", "unitId") : await db.Units.FirstOrDefaultAsync(u => u.Id == id && u.ArchivedAt == null) ?? throw Problem.NotFound("unit");
}
