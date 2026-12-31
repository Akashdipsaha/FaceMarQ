using FaceMarq.Requests.Api;

namespace FaceMarq.Requests;

/// <summary>Kinds of leave, house rules, and who decides for whom.</summary>
internal static class LeaveSetup
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/types", async (Db db) => await db.LeaveTypes.AsNoTracking().OrderBy(t => t.ArchivedAt != null).ThenBy(t => t.Name)
            // a count over all units, without names
            .Select(t => new LeaveTypeRow(t.Id, t.Code, t.Name, t.Paid, t.DaysPerYear, t.ArchivedAt != null, db.Requests.IgnoreQueryFilters().Count(r => r.LeaveTypeId == t.Id))).ToListAsync()).Needs(Permissions.LeaveSetup);

        api.MapPost("/types", async (LeaveTypeInput x, Db db) =>
        {
            var type = new LeaveType { Code = "", Name = "" };
            await Fill(db, type, x);
            db.LeaveTypes.Add(type);
            await db.SaveChangesAsync();
            return new Created(type.Id);
        }).Needs(Permissions.LeaveSetup);

        api.MapPut("/types/{id:int}", async (int id, LeaveTypeInput x, Db db, Clock clock, Tasks tasks) =>
        {
            var type = await db.LeaveTypes.FirstOrDefaultAsync(t => t.Id == id) ?? throw Problem.NotFound("kind of leave");
            var paid = type.Paid;
            await Fill(db, type, x);
            var used = db.DayAllowances.Where(a => a.LeaveTypeId == id && a.LeaveDays > 0 && a.Date <= clock.Today);
            var changed = paid != type.Paid && await used.AnyAsync();
            if (changed && x.PaidFrom is null) throw new Problem("Choose the first day this counts for.", "paidFrom");
            if (changed && x.PaidFrom > clock.Today) throw new Problem("Choose today or an earlier day.", "paidFrom");
            await db.SaveChangesAsync();
            if (changed && await used.Where(a => a.Date >= x.PaidFrom).Select(a => a.EmployeeId).Distinct().ToArrayAsync() is { Length: > 0 } people)
                await tasks.Start("days", $"Work out {type.Name} again", db.Actor.UserId, async (services, progress, cancel) =>
                {
                    await services.GetRequiredService<DayKeeper>().Rebuild(people, x.PaidFrom!.Value, services.GetRequiredService<Clock>().Today, progress, cancel);
                    return $"{type.Name} is {(type.Paid ? "paid" : "not paid")} from {x.PaidFrom:d MMM yyyy}. Closed months stayed as they were.";
                });
            return Results.NoContent();
        }).Needs(Permissions.LeaveSetup);

        api.MapGet("/rules", (Settings settings) => LeaveYear.Rules(settings)).Needs(Permissions.LeaveSetup);
        api.MapPut("/rules", async (LeaveRules x, Db db, Settings settings) =>
        {
            if (x.YearStarts is < 1 or > 12) throw new Problem("Choose the month in which the leave year starts.", "yearStarts");
            var before = LeaveYear.Rules(settings);
            await settings.Set(db, LeaveYear.RulesKey, x);
            if (before != x)
            {
                db.Audit("Changed", "Setting", "Leave rules", LeaveYear.RulesKey, new { before, after = x });
                await db.SaveChangesAsync();
            }
            return Results.NoContent();
        }).Needs(Permissions.LeaveSetup);

        /* ------------------------------------------------------------ who decides */

        api.MapGet("/deciders", async (Db db, Clock clock) => await Rules(db, clock)).Needs(Permissions.LeaveSetup);

        api.MapGet("/deciders/users", async (string? q, Db db, Clock clock) =>
        {
            var like = Inbox.Like(q) ?? "%";
            return await db.Users.AsNoTracking().Where(u => !u.Disabled && !(u.ValidUntil < clock.Today) && (EF.Functions.ILike(u.DisplayName, like) || EF.Functions.ILike(u.Name, like))).OrderBy(u => u.DisplayName).Take(50)
                .Select(u => new DeciderUser(u.Id, u.DisplayName, u.Role!.Name, u.EmployeeId == null ? null : db.Employees.IgnoreQueryFilters().Where(e => e.Id == u.EmployeeId).Select(e => e.EmpNo).FirstOrDefault(), true)).ToListAsync();
        }).Needs(Permissions.LeaveSetup);

        api.MapPut("/deciders", async (DeciderRuleInput x, Db db, Clock clock) =>
        {
            await CheckScope(db, x.EmployeeId, x.DepartmentId, x.UnitId);
            var levels = x.Levels.Where(l => l.Count > 0).Select(l => l.Distinct().ToList()).ToList();
            if (levels.Count == 0) throw new Problem("Choose at least one person who decides.", "levels");
            if (levels.Count > 5 || levels.Any(l => l.Count > 20)) throw new Problem("Use at most 5 levels with up to 20 people each.", "levels");
            var ids = levels.SelectMany(l => l).Distinct().ToList();
            if (await db.Users.CountAsync(u => ids.Contains(u.Id) && !u.Disabled && !(u.ValidUntil < clock.Today)) != ids.Count) throw new Problem("One of these people cannot sign in. Choose somebody else.", "levels");
            if (x.EmployeeId is { } self && await db.Users.Where(u => ids.Contains(u.Id)).AllAsync(u => u.EmployeeId == self)) throw new Problem("Nobody can decide on their own requests. Choose somebody else.", "levels");
            var old = await db.Approvers.Where(a => a.EmployeeId == x.EmployeeId && a.DepartmentId == x.DepartmentId && a.UnitId == x.UnitId).ToListAsync();
            if (x.IsNew && old.Count > 0) throw new Problem("There is already a rule for this. Change that one instead.", "scope", 409);
            var wanted = levels.SelectMany((l, i) => l.Select(u => (Level: i + 1, User: u))).ToHashSet();
            db.Approvers.RemoveRange(old.Where(o => !wanted.Contains((o.Level, o.UserId))));
            db.Approvers.AddRange(wanted.Where(w => !old.Any(o => o.Level == w.Level && o.UserId == w.User)).OrderBy(w => w.Level).Select(w => new Approver { Level = w.Level, UserId = w.User, EmployeeId = x.EmployeeId, DepartmentId = x.DepartmentId, UnitId = x.UnitId }));
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.LeaveSetup);

        api.MapPost("/deciders/remove", async (DeciderScope x, Db db) =>
        {
            await CheckScope(db, x.EmployeeId, x.DepartmentId, x.UnitId);
            var old = await db.Approvers.Where(a => a.EmployeeId == x.EmployeeId && a.DepartmentId == x.DepartmentId && a.UnitId == x.UnitId).ToListAsync();
            if (old.Count == 0) throw Problem.NotFound("rule");
            db.Approvers.RemoveRange(old);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.LeaveSetup);

        api.MapGet("/deciders/for/{employee:int}", async (int employee, Db db, Clock clock) =>
        {
            var e = await db.Employees.AsNoTracking().Include(x => x.Unit).Include(x => x.Department).FirstOrDefaultAsync(x => x.Id == employee) ?? throw Problem.NotFound("person");
            var who = new Who(e.Id, e.DepartmentId, e.UnitId);
            var deciders = await Deciders.Load(db, clock.Today);
            // a rule whose people can no longer sign in is passed over, as it is for real requests
            var matching = (await Rules(db, clock, true)).Where(r => r.Levels.Any(l => l.Users.Any(u => u.CanSignIn))).Select(r => (Rule: r, Rank: deciders.Rank(r.EmployeeId, r.DepartmentId, r.UnitId, who))).Where(x => x.Rank is not null).OrderBy(x => x.Rank).ToList();
            // everybody with the right to decide on any request of this unit
            var holders = await db.Users.AsNoTracking().Include(u => u.Role).Include(u => u.Units).AsSplitQuery().Where(u => !u.Disabled && !(u.ValidUntil < clock.Today) && u.EmployeeId != employee && (u.Role!.IsAdmin || u.Role.Permissions.Contains(Permissions.RequestsDecide))).OrderBy(u => u.DisplayName).ToListAsync();
            List<string> also = [];
            foreach (var u in holders)
                if (u.Role!.IsAdmin || u.Units.Any(x => x.UnitId == e.UnitId) || (await UnitTree.Below(db, u.Units.Where(x => x.WithSubUnits).Select(x => x.UnitId))).Contains(e.UnitId)) also.Add($"{u.DisplayName}, {u.Role.Name}");
            var chain = deciders.For(who);
            var won = matching.FirstOrDefault().Rule;
            var kept = chain.Sum(l => l.People.Count);
            var all = won?.Levels.Sum(l => l.Users.Count(u => u.CanSignIn)) ?? 0;
            // shown as it works for this person: without themselves, and without empty levels
            var rule = won is null ? null : won with { Levels = [.. chain.Select(l => new DeciderLevel(l.Number, [.. won.Levels.SelectMany(x => x.Users).Where(u => l.People.Any(p => p.Id == u.Id)).DistinctBy(u => u.Id)]))] };
            return new DeciderTest(e.Name, e.Unit!.Name, e.Department?.Name, rule, [.. matching.Skip(1).Select(x => x.Rule.Detail is { } d ? $"{x.Rule.Scope}, {d}" : x.Rule.Scope)], also, kept < all);
        }).Needs(Permissions.LeaveSetup);
    }

    private static async Task Fill(Db db, LeaveType type, LeaveTypeInput x)
    {
        var (code, name) = ((x.Code ?? "").Trim().ToUpperInvariant(), (x.Name ?? "").Trim());
        if (name.Length is 0 or > 80) throw new Problem("Enter a name.", "name");
        if (code.Length is 0 or > 6 || !code.All(char.IsLetterOrDigit)) throw new Problem("Use 1 to 6 letters or digits. The code is printed in registers.", "code");
        if (new[] { "P", "A", "WO", "HO", "WOP", "HOP", "HD", "PX", "OD", "LT", "EE", "LE" }.Contains(code)) throw new Problem($"{code} already means something else in registers. Choose another code.", "code");
        if (await db.LeaveTypes.AnyAsync(t => t.Id != type.Id && t.Code == code)) throw new Problem("This code is already used.", "code");
        if (await db.LeaveTypes.AnyAsync(t => t.Id != type.Id && t.Name.ToLower() == name.ToLower())) throw new Problem("This name is already used.", "name");
        if (x.DaysPerYear is { } yearly && (yearly is < 0 or > 366 || yearly * 2 % 1 != 0)) throw new Problem("Enter 0 to 366 days, in steps of a half.", "daysPerYear");
        (type.Code, type.Name, type.Paid, type.DaysPerYear) = (code, name, x.Paid, x.DaysPerYear);
        type.ArchivedAt = x.Archived ? type.ArchivedAt ?? DateTimeOffset.UtcNow : null;
    }

    /// <summary>A rule may only reach people of units the user sees. One for everybody or a whole department needs all units.</summary>
    private static async Task CheckScope(Db db, int? employee, int? department, int? unit)
    {
        if (employee is not null && (department is not null || unit is not null)) throw new Problem("Choose one person, or a unit and department.", "scope");
        if (employee is { } e && !await db.Employees.AnyAsync(x => x.Id == e)) throw Problem.NotFound("person");
        if (unit is { } u && !await db.Units.AnyAsync(x => x.Id == u)) throw Problem.NotFound("unit");
        if (department is { } d && !await db.ListItems.AnyAsync(x => x.Id == d && x.Kind == ListKind.Department)) throw Problem.NotFound("department");
        if (employee is null && unit is null && await Limited(db)) throw new Problem("This rule reaches units you cannot see. Choose one of your units.", "scope", 403);
    }

    // compared with all units on purpose: that is the question
    private static async Task<bool> Limited(Db db) => db.VisibleUnits is not null && await db.Units.CountAsync() < await db.Units.IgnoreQueryFilters().CountAsync();

    /// <param name="all">For the tester: rules of units above the user's own count too.</param>
    private static async Task<List<DeciderRule>> Rules(Db db, Clock clock, bool all = false)
    {
        var see = db.VisibleUnits;
        // the filter is replaced by the condition below, so that rules for everybody show as well
        var rows = await db.Approvers.IgnoreQueryFilters().AsNoTracking().Where(a => all || see == null || (a.EmployeeId == null || see.Contains(a.Employee!.UnitId)) && (a.UnitId == null || see.Contains(a.UnitId.Value))).Select(a => new
        {
            a.EmployeeId, a.DepartmentId, a.UnitId, a.Level, a.Id, Person = a.Employee!.Name, a.Employee.EmpNo, PersonUnit = a.Employee.Unit!.Name, Department = a.Department!.Name, Unit = a.Unit!.Name,
            User = new DeciderUser(a.UserId, a.User!.DisplayName, a.User.Role!.Name, null, !a.User.Disabled && !(a.User.ValidUntil < clock.Today)),
        }).ToListAsync();
        var people = await db.Employees.AsNoTracking().Where(e => e.State == EmployeeState.Active).GroupBy(e => new { e.UnitId, e.DepartmentId }).Select(g => new { g.Key.UnitId, g.Key.DepartmentId, Count = g.Count() }).ToListAsync();
        List<DeciderRule> list = [];
        foreach (var g in rows.GroupBy(r => new { r.EmployeeId, r.DepartmentId, r.UnitId }))
        {
            var r = g.First();
            var units = g.Key.UnitId is { } u ? await UnitTree.Below(db, [u]) : null;
            var count = g.Key.EmployeeId is not null ? 1 : people.Where(p => (g.Key.DepartmentId is null || p.DepartmentId == g.Key.DepartmentId) && (units is null || units.Contains(p.UnitId))).Sum(p => p.Count);
            var (scope, detail) = g.Key.EmployeeId is not null ? (r.Person, $"{r.EmpNo}, {r.PersonUnit}") : g.Key.DepartmentId is not null ? (r.Department, g.Key.UnitId is null ? "In every unit" : $"In {r.Unit}") : g.Key.UnitId is not null ? (r.Unit, units!.Length > 1 ? "With the units below it" : (string?)null) : ("Everybody", null);
            list.Add(new DeciderRule(g.Key.EmployeeId, g.Key.DepartmentId, g.Key.UnitId, scope, detail, count, [.. g.GroupBy(x => x.Level).OrderBy(l => l.Key).Select(l => new DeciderLevel(l.Key, [.. l.OrderBy(x => x.Id).Select(x => x.User)]))]));
        }
        return [.. list.OrderBy(r => r.EmployeeId is not null ? 4 : r.DepartmentId is not null ? r.UnitId is not null ? 3 : 2 : r.UnitId is not null ? 1 : 0).ThenBy(r => r.Scope)];
    }
}
