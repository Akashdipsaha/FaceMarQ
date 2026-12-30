using FaceMarq.People.Api;

namespace FaceMarq.People;

/// <summary>Who came, went, moved or has a birthday in a period.</summary>
internal static class Changes
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/changes/summary", async (DateOnly from, DateOnly to, int[]? unit, int? age, Db db, Clock clock, PeopleFinder finder) =>
        {
            Check(from, to);
            var people = await People(db, unit);
            var active = await people.CountAsync(e => e.State == EmployeeState.Active);
            var start = new DateOnly(clock.Today.Year, clock.Today.Month, 1).AddMonths(-11);
            var joined = (await people.Where(e => e.JoinDate >= start && e.JoinDate <= clock.Today).GroupBy(e => new { e.JoinDate!.Value.Year, e.JoinDate.Value.Month }).Select(g => new { g.Key.Year, g.Key.Month, Count = g.Count() }).ToListAsync()).ToDictionary(x => (x.Year, x.Month), x => x.Count);
            var left = (await db.Leavings.Where(l => l.LeftOn >= start && l.LeftOn <= clock.Today && people.Any(e => e.Id == l.EmployeeId)).GroupBy(l => new { l.LeftOn.Year, l.LeftOn.Month }).Select(g => new { g.Key.Year, g.Key.Month, Count = g.Count() }).ToListAsync()).ToDictionary(x => (x.Year, x.Month), x => x.Count);
            async Task<int> Count(string kind) => (await Rows(db, finder, kind, from, to, unit, age)).Count;
            return new ChangesSummary(await Count("joined"), await Count("left"), await Count("moved"), await Count("birthdays"), await Count("anniversaries"), await Count("retiring"), active,
                [.. Enumerable.Range(0, 12).Select(start.AddMonths).Select(m => new MonthTurn(m, joined.GetValueOrDefault((m.Year, m.Month)), left.GetValueOrDefault((m.Year, m.Month))))]);
        }).Needs(Permissions.PeopleView);

        api.MapGet("/changes/{kind}", async (string kind, DateOnly from, DateOnly to, int[]? unit, int? age, Db db, PeopleFinder finder) => { Check(from, to); return await Rows(db, finder, kind, from, to, unit, age); }).Needs(Permissions.PeopleView);

        api.MapGet("/changes/{kind}/export", async (string kind, DateOnly from, DateOnly to, int[]? unit, int? age, string? format, Db db, PeopleFinder finder) =>
        {
            Check(from, to);
            var rows = await Rows(db, finder, kind, from, to, unit, age);
            db.Audit("Exported", "Employee", $"{rows.Count} people from Joiners and leavers ({kind})");
            await db.SaveChangesAsync();
            var (date, detail) = kind switch { "left" => ("Last day", "Reason"), "moved" => ("Since", "Came from"), "birthdays" => ("Birthday", "Turns"), "anniversaries" => ("Day", "Years completed"), "retiring" => ("Reaches the age on", "Age"), _ => ("Joined", "") };
            List<Column<ChangeRow>> columns = [new("Employee number", r => r.EmpNo), new("Name", r => r.Name, 28), new("Unit", r => r.Unit, 24), new("Department", r => r.Department, 20), new("Designation", r => r.Designation, 20), new(date, r => r.Date)];
            if (detail != "") columns.Add(new(detail, r => r.Detail, 22));
            if (kind is "left" or "moved") columns.Add(new("Note", r => r.Note, 36));
            return Sheets.Download($"people-{kind}-{from:yyyy-MM-dd}-to-{to:yyyy-MM-dd}", rows, columns, format);
        }).Needs(Permissions.PeopleView);
    }

    private static void Check(DateOnly from, DateOnly to)
    {
        if (to < from) throw new Problem("The last day is before the first.", "to");
        if (to.DayNumber - from.DayNumber > 366) throw new Problem("Choose a period of up to one year.", "to");
    }

    private static async Task<IQueryable<Employee>> People(Db db, int[]? unit)
    {
        if (unit is not { Length: > 0 }) return db.Employees.AsNoTracking();
        var units = await UnitTree.Below(db, unit);
        return db.Employees.AsNoTracking().Where(e => units.Contains(e.UnitId));
    }

    private sealed record Person(int Id, string EmpNo, string Name, Guid? PhotoId, string Unit, string? Department, string? Designation, DateOnly? BirthDate, DateOnly? JoinDate);

    private static async Task<List<ChangeRow>> Rows(Db db, PeopleFinder finder, string kind, DateOnly from, DateOnly to, int[]? unit, int? age)
    {
        var people = await People(db, unit);
        static IQueryable<Person> Pick(IQueryable<Employee> q) => q.Select(e => new Person(e.Id, e.EmpNo, e.Name, e.PhotoId, e.Unit!.Name, e.Department!.Name, e.Designation!.Name, e.BirthDate, e.JoinDate));
        static ChangeRow Row(Person p, DateOnly date, string? detail = null, string? note = null) => new(p.Id, p.EmpNo, p.Name, p.PhotoId, p.Unit, p.Department, p.Designation, date, detail, note);
        List<ChangeRow> rows;
        switch (kind)
        {
            case "joined":
                rows = [.. (await Pick(people.Where(e => e.JoinDate >= from && e.JoinDate <= to)).ToListAsync()).Select(p => Row(p, p.JoinDate!.Value))];
                break;
            case "left":
            {
                var gone = await db.Leavings.AsNoTracking().Where(l => l.LeftOn >= from && l.LeftOn <= to && people.Any(e => e.Id == l.EmployeeId)).ToListAsync();
                var who = await Find(gone.Select(l => l.EmployeeId));
                rows = [.. gone.Select(l => Row(who[l.EmployeeId], l.LeftOn, Words.Reasons[l.Reason], l.ReturnedOn is { } back ? $"Returned on {Words.Show(back)}{(l.Note is null ? "" : $". {l.Note}")}" : l.Note))];
                break;
            }
            case "moved":
            {
                // the first unit of a person is not a transfer
                var moves = await db.EmployeeUnits.AsNoTracking().Where(u => u.Since >= from && u.Since <= to && people.Any(e => e.Id == u.EmployeeId))
                    .Select(u => new { u.EmployeeId, u.Since, u.Note, u.UnitId, Before = db.EmployeeUnits.Where(o => o.EmployeeId == u.EmployeeId && o.Since < u.Since).OrderByDescending(o => o.Since).Select(o => (int?)o.UnitId).FirstOrDefault() }).Where(x => x.Before != null).ToListAsync();
                var names = moves.Count > 0 ? await finder.UnitNames() : [];
                var who = await Find(moves.Select(m => m.EmployeeId));
                rows = [.. moves.Select(m => Row(who[m.EmployeeId], m.Since, names[m.Before!.Value], m.Note) with { Unit = names[m.UnitId] })];
                break;
            }
            case "birthdays" or "anniversaries":
            {
                var birthday = kind == "birthdays";
                var active = await Pick(people.Where(e => e.State == EmployeeState.Active && (birthday ? e.BirthDate != null : e.JoinDate != null))).ToListAsync();
                rows = [.. active.SelectMany(p =>
                {
                    var day = (birthday ? p.BirthDate : p.JoinDate)!.Value;
                    // 29 February is kept on the 28th in other years
                    return Enumerable.Range(from.Year, to.Year - from.Year + 1).Select(y => (On: day.AddYears(y - day.Year), Years: y - day.Year)).Where(x => x.On >= from && x.On <= to && x.Years > 0).Select(x => Row(p, x.On, $"{x.Years}"));
                })];
                break;
            }
            case "retiring":
            {
                var years = Math.Clamp(age ?? 60, 40, 80);
                var (first, last) = (from.AddYears(-years).AddDays(-1), to.AddYears(-years).AddDays(1));
                rows = [.. (await Pick(people.Where(e => e.State == EmployeeState.Active && e.BirthDate >= first && e.BirthDate <= last)).ToListAsync()).Select(p => Row(p, p.BirthDate!.Value.AddYears(years), $"{years}")).Where(r => r.Date >= from && r.Date <= to)];
                break;
            }
            default: throw Problem.NotFound("list");
        }
        return [.. rows.OrderBy(r => r.Date).ThenBy(r => r.Name)];

        async Task<Dictionary<int, Person>> Find(IEnumerable<int> ids) { var list = ids.Distinct().ToList(); return await Pick(db.Employees.AsNoTracking().Where(e => list.Contains(e.Id))).ToDictionaryAsync(p => p.Id); }
    }
}
