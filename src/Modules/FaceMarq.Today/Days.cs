using FaceMarq.Today.Api;

namespace FaceMarq.Today;

/// <summary>Figures of one day, today or any earlier one, and the trend up to it.</summary>
internal static class Days
{
    private const int TrendDays = 14;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/day", async (DateOnly? date, int[]? unit, Board board, Db db, Clock clock) =>
        {
            var day = board.Day(date);
            var cells = await board.Ask<Cell>(day, day, await board.Within(unit), """
                select p.unit_id, e.department_id, count(*)::int as people, count(*) filter (where standing = 'Present')::int as present, count(*) filter (where standing = 'Away')::int as away, count(*) filter (where standing = 'Untracked')::int as untracked,
                  count(*) filter (where standing = 'Holiday')::int as holiday, count(*) filter (where standing = 'Rest')::int as rest, count(*) filter (where standing = 'NoData')::int as no_data, count(*) filter (where standing = 'Due')::int as due, count(*) filter (where standing = 'Absent')::int as absent,
                  count(*) filter (where late_minutes > 0 and not excused)::int as late, count(*) filter (where early_minutes > 0 and not excused)::int as left_early, count(*) filter (where p.code = 'OnePunch' and not at_work)::int as one_punch, count(*) filter (where at_work)::int as at_work
                from people p join employees e on e.id = p.employee_id group by p.unit_id, e.department_id
                """);
            var unitIds = cells.Select(c => c.UnitId).Distinct().ToArray();
            var units = await db.Units.IgnoreQueryFilters().AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name); // the cells were already limited to units of this user
            var departments = await db.ListItems.AsNoTracking().Where(l => l.Kind == ListKind.Department).ToDictionaryAsync(l => l.Id, l => l.Name);
            return new DayBoard(day, clock.Now, day == clock.Today, Sum(cells),
                [.. cells.GroupBy(c => c.UnitId).Select(g => new PlaceTally(g.Key, units[g.Key], Sum(g))).OrderByDescending(p => p.Tally.People).ThenBy(p => p.Name)],
                [.. cells.GroupBy(c => c.DepartmentId).Select(g => new PlaceTally(g.Key, g.Key is { } id ? departments.GetValueOrDefault(id, "") : "No department", Sum(g))).OrderBy(p => p.Id is null).ThenByDescending(p => p.Tally.People).ThenBy(p => p.Name)]);
        }).Needs(Permissions.TodayView);

        api.MapGet("/course", async (DateOnly? date, int[]? unit, Board board, Db db) =>
        {
            var day = board.Day(date);
            var area = await board.Within(unit);
            var (midnight, next) = (day.ToDateTime(TimeOnly.MinValue), day.AddDays(1).ToDateTime(TimeOnly.MinValue));
            var moves = await db.Database.SqlQueryRaw<Quarter>("""
                select (extract(epoch from p.at - @from)::int / 900) as slot, count(*) filter (where p.direction = 'In')::int as came, count(*) filter (where p.direction = 'Out')::int as went
                from punches p join employees e on e.id = p.employee_id left join days d on d.employee_id = p.employee_id and d.date = p.day
                where p.at >= @from and p.at < @to and p.state = 'Counted' and (@all or coalesce(d.unit_id, e.unit_id) = any(@units)) group by 1
                """, [new Npgsql.NpgsqlParameter("from", midnight), new Npgsql.NpgsqlParameter("to", next), .. Board.Of(area)]).ToListAsync();
            // people who are not expected do not belong to a shift that day
            var shifts = await board.Ask<ShiftCount>(day, day, area, """
                select shift_code as code, starts_at, ends_at, count(*) filter (where standing in ('Present', 'Absent', 'Due', 'NoData'))::int as expected, count(*) filter (where standing = 'Present')::int as present, count(*) filter (where standing = 'Due')::int as due
                from people where timed and standing in ('Present', 'Absent', 'Due', 'NoData') group by 1, 2, 3 order by 2, 1
                """);
            int[] Slots(IEnumerable<(int At, int Count)> list)
            {
                var slots = new int[96];
                foreach (var (at, n) in list) slots[Math.Clamp(at, 0, 95)] += n;
                return slots;
            }
            return new DayCourse(Slots(moves.Select(m => (m.Slot, m.Came))), Slots(moves.Select(m => (m.Slot, m.Went))), Slots(shifts.Select(s => (s.StartsAt / 15, s.Due))),
                [.. shifts.Select(s => new ShiftFlow(s.Code, s.StartsAt, s.EndsAt <= s.StartsAt ? s.EndsAt + 1440 : s.EndsAt, s.Expected, s.Present))]);
        }).Needs(Permissions.TodayView);

        api.MapGet("/trend", async (DateOnly? date, int[]? unit, Board board) =>
        {
            var day = board.Day(date);
            var first = day.AddDays(1 - TrendDays);
            var rows = (await board.Ask<DayCount>(first.AddDays(-7), day, await board.Within(unit), """
                select date, count(*) filter (where standing = 'Present')::int as present, count(*) filter (where standing = 'Absent')::int as absent from people group by date
                """)).ToDictionary(d => d.Date);
            return Enumerable.Range(0, TrendDays).Select(first.AddDays).Select(d =>
            {
                var (now, before) = (rows.GetValueOrDefault(d), rows.GetValueOrDefault(d.AddDays(-7)));
                return new TrendDay(d, now?.Present ?? 0, now?.Absent ?? 0, Rate(now?.Present ?? 0, now?.Absent ?? 0), before?.Present, Rate(before?.Present ?? 0, before?.Absent ?? 0));
            }).ToList();
        }).Needs(Permissions.TodayView);

        api.MapGet("/late", async (DateOnly? date, int[]? unit, int? take, Board board, Db db) =>
        {
            var day = board.Day(date);
            var list = await Named(board, await board.Within(unit), day, "late_minutes > 0 and not excused", "late_minutes desc, name", 0, Math.Clamp(take ?? 8, 1, 50));
            return list.Select(p => new LatePerson(p.EmployeeId, p.Name, p.EmpNo, p.PhotoId, p.Unit, p.Department, p.Shift, p.FirstIn, p.LateMinutes)).ToList();
        }).Needs(Permissions.TodayView);

        // the people behind a figure
        api.MapGet("/people", async (DateOnly? date, int[]? unit, Group group, int? department, int? skip, int? take, Board board) =>
        {
            var day = board.Day(date);
            var area = await board.Within(unit);
            var where = Where(group, department);
            var total = await board.Ask<int>(day, day, area, $"select count(*)::int as \"Value\" from people p join employees e on e.id = p.employee_id where {where}");
            var rows = await Named(board, area, day, where, "name, employee_id", Math.Max(0, skip ?? 0), Math.Clamp(take ?? 100, 1, 500));
            return new Page<GroupPerson>([.. rows.Select(Row)], total[0]);
        }).Needs(Permissions.TodayView);

        api.MapGet("/people/export", async (DateOnly? date, int[]? unit, Group group, int? department, string? format, Board board, Db db) =>
        {
            var day = board.Day(date);
            var rows = (await Named(board, await board.Within(unit), day, Where(group, department), "name, employee_id", 0, 20_000)).ConvertAll(Row);
            db.Audit("Exported", "Day", $"{Words.Of(group)} on {day:d MMM yyyy}, {rows.Count} people");
            await db.SaveChangesAsync();
            return Sheets.Download($"{Words.Of(group)} {day:yyyy-MM-dd}", rows, [new("Employee number", r => r.EmpNo), new("Name", r => r.Name, 28), new("Unit", r => r.Unit, 22), new("Department", r => r.Department, 20), new("Shift", r => r.Shift, 9), new("First punch", r => r.FirstIn?.ToString("HH:mm"), 12), new("Detail", r => r.Detail, 40)],
                format, $"{Words.Of(group)}, {day:dddd d MMMM yyyy}");
        }).Needs(Permissions.TodayView);
    }

    /// <summary>Both values are our own or a number, so nothing from outside gets into the text of the query.</summary>
    private static string Where(Group group, int? department) => $"standing = '{Enum.GetName(group) ?? throw Problem.NotFound("group")}'{(department is { } d ? d == 0 ? " and e.department_id is null" : $" and e.department_id = {d}" : "")}";

    private static Task<List<Person>> Named(Board board, Area area, DateOnly day, string where, string order, int skip, int take) => board.Ask<Person>(day, day, area, $"""
        select p.employee_id, e.name, e.emp_no, e.photo_id, u.name as unit, i.name as department, p.shift_code as shift, p.first_in, p.late_minutes, p.standing, p.last_day, p.silent_name, p.silent_until, l.name as leave, p.no_rule, h.name as holiday
        from people p join employees e on e.id = p.employee_id join units u on u.id = p.unit_id left join list_items i on i.id = e.department_id left join leave_types l on l.id = p.leave_type_id
        left join lateral (select x.name from holidays x join holiday_holiday_group g on g.holidays_id = x.id where p.is_holiday and x.date = p.date
          and g.groups_id = coalesce((select r.holiday_group_id from work_rules r where r.employee_id = p.employee_id and r.since <= p.date order by r.since desc limit 1), u.holiday_group_id) limit 1) h on true
        where {where} order by {order} offset {skip} limit {take}
        """);

    private static GroupPerson Row(Person p) => new(p.EmployeeId, p.Name, p.EmpNo, p.PhotoId, p.Unit, p.Department, p.Shift, p.FirstIn, Enum.Parse<Group>(p.Standing) switch
    {
        Group.Untracked => p.NoRule ? "No working rule yet" : "No punch for 30 days",
        Group.Away => p.Leave ?? "On duty elsewhere",
        Group.Holiday => p.Holiday,
        Group.NoData => $"{p.SilentName} is silent since {p.SilentUntil:d MMM HH:mm}",
        Group.Absent or Group.Due => p.LastDay is { } d ? $"Last here on {d:ddd d MMM}" : null,
        _ => null,
    });

    private static Tally Sum(IEnumerable<Cell> cells)
    {
        var c = cells.ToList();
        var (present, absent) = (c.Sum(x => x.Present), c.Sum(x => x.Absent));
        return new(c.Sum(x => x.People), present, c.Sum(x => x.Away), c.Sum(x => x.Untracked), c.Sum(x => x.Holiday), c.Sum(x => x.Rest), c.Sum(x => x.NoData), c.Sum(x => x.Due), absent,
            c.Sum(x => x.Late), c.Sum(x => x.LeftEarly), c.Sum(x => x.OnePunch), c.Sum(x => x.AtWork), Rate(present, absent));
    }

    private static decimal? Rate(int present, int absent) => present + absent == 0 ? null : Math.Round(100m * present / (present + absent), 1);

    private sealed record Cell(int UnitId, int? DepartmentId, int People, int Present, int Away, int Untracked, int Holiday, int Rest, int NoData, int Due, int Absent, int Late, int LeftEarly, int OnePunch, int AtWork);
    private sealed record Quarter(int Slot, int Came, int Went);
    private sealed record ShiftCount(string Code, int StartsAt, int EndsAt, int Expected, int Present, int Due);
    private sealed record DayCount(DateOnly Date, int Present, int Absent);
    private sealed record Person(int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, string? Department, string? Shift, DateTime? FirstIn, int LateMinutes, string Standing, DateOnly? LastDay, string? SilentName, DateTime? SilentUntil, string? Leave, bool NoRule, string? Holiday);
}

internal static class Words
{
    public static string Of(Group group) => group switch
    {
        Group.Present => "Present", Group.Away => "On leave or duty", Group.Untracked => "Not tracked", Group.Holiday => "Holiday", Group.Rest => "Weekly off",
        Group.NoData => "No data", Group.Due => "Not due yet", _ => "Absent",
    };
}
