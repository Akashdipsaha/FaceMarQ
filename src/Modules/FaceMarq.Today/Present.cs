using FaceMarq.Today.Api;
using Npgsql;

namespace FaceMarq.Today;

/// <summary>What happens right now: who is inside, and the newest punches.</summary>
internal static class Present
{
    /// <summary>After this long without a punch somebody has gone home and forgot to punch.</summary>
    private const int StaysHours = 16;

    /// <summary>
    /// Somebody is inside when their last punch was an entry. In an emergency it counts where they are, so they belong to the unit of the terminal
    /// they came in at, and to their own unit when they punched by phone. Who may be seen still depends on the person's unit. The unit chosen at the
    /// top of the page is a place here as well: a roll call must not leave out visitors.
    /// </summary>
    private const string Inside = """
        with last as (
          select distinct on (p.employee_id) p.employee_id, p.at, p.direction, p.terminal_id, e.unit_id
          from punches p join employees e on e.id = p.employee_id
          where p.at > @since and p.at <= @until and p.state = 'Counted' and (@all or e.unit_id = any(@units))
          order by p.employee_id, p.at desc, p.id desc
        ), inside as (
          select l.employee_id, l.at, t.name as terminal, coalesce(t.unit_id, l.unit_id) as place from last l left join terminals t on t.id = l.terminal_id where l.direction = 'In'
        )

        """;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/inside", async (int[]? unit, Board board, Db db, Clock clock, Me me) =>
        {
            var area = await board.Within(unit);
            var units = await db.Database.SqlQueryRaw<Place>(Inside + "select u.id, u.name, count(*)::int as count from inside i join units u on u.id = i.place where @anywhere or i.place = any(@chosen) group by u.id, u.name order by 3 desc, 2", With(me, clock, area)).ToListAsync();
            return new InsideNow(clock.Now, units.Sum(u => u.Count), me.OwnUnits is null, [.. units.Select(u => new PlaceCount(u.Id, u.Name, u.Count))]);
        }).Needs(Permissions.TodayView);

        // everybody at once and not page by page: in an emergency it is printed
        api.MapGet("/inside/people", async (int[]? unit, Board board, Db db, Clock clock, Me me) =>
        {
            var rows = await db.Database.SqlQueryRaw<InsidePerson>(Inside + """
                select i.employee_id, e.name, e.emp_no, e.photo_id, d.name as department, case when @phones then e.phone end as phone, u.id as unit_id, u.name as unit, i.terminal, i.at as since
                from inside i join employees e on e.id = i.employee_id join units u on u.id = i.place left join list_items d on d.id = e.department_id where @anywhere or i.place = any(@chosen) order by u.name, e.name, e.id
                """, [.. With(me, clock, await board.Within(unit)), new NpgsqlParameter("phones", me.Can(Permissions.PeopleView))]).ToListAsync();
            return new InsideList(clock.Now, me.OwnUnits is null, rows);
        }).Needs(Permissions.TodayView);

        api.MapGet("/live", async (int[]? unit, bool? refused, int? take, Board board, Db db, Clock clock, Me me) =>
        {
            var area = await board.Within(unit);
            var (from, to, size) = (clock.Now.AddHours(-24), clock.Now.AddMinutes(10), Math.Clamp(take ?? 40, 1, 100));
            var all = area.Units is null;
            var units = area.Units ?? [];
            List<LivePunch> rows = [];
            if (refused != true)
                rows = await db.Punches.AsNoTracking().Where(p => p.At > from && p.At <= to && p.State == PunchState.Counted && (all || units.Contains(p.Employee!.UnitId))).OrderByDescending(p => p.At).ThenByDescending(p => p.Id).Take(size)
                    .Select(p => new LivePunch("p" + p.Id, p.At, p.EmployeeId, p.Employee!.Name, p.Employee.EmpNo, p.Employee.PhotoId ?? p.PhotoId, p.Employee.Unit!.Name, p.Employee.Department!.Name, p.Terminal!.Name, p.Direction,
                        db.Days.Where(d => d.EmployeeId == p.EmployeeId && d.Date == p.Day && d.FirstIn == p.At && !d.Excused).Select(d => d.LateMinutes).FirstOrDefault(), null)).ToListAsync();
            var issues = await db.PunchIssues.AsNoTracking().Where(i => i.At > from && i.At <= to && (all || (i.EmployeeId != null ? units.Contains(i.Employee!.UnitId) : units.Contains(i.Terminal!.UnitId)))).OrderByDescending(i => i.At).ThenByDescending(i => i.Id).Take(size)
                .Select(i => new LivePunch("i" + i.Id, i.At, i.EmployeeId, i.Employee!.Name ?? i.Name ?? (i.DeviceNo != null ? "Number " + i.DeviceNo : null), i.Employee.EmpNo, i.Employee.PhotoId ?? i.PhotoId, i.Employee.Unit!.Name ?? i.Terminal!.Unit!.Name, i.Employee.Department!.Name, i.Terminal!.Name, Direction.None, 0, i.Kind)).ToListAsync();
            var arrived = await db.Days.CountAsync(d => d.Date == clock.Today && d.FirstIn != null && (all || units.Contains(d.UnitId)));
            var inside = await db.Database.SqlQueryRaw<int>(Inside + "select count(*)::int as \"Value\" from inside i where @anywhere or i.place = any(@chosen)", With(me, clock, area)).ToListAsync();
            return new LivePage(clock.Now, arrived, inside[0], [.. rows.Concat(issues).OrderByDescending(r => r.At).ThenByDescending(r => r.Key).Take(size)]);
        }).Needs(Permissions.TodayView);
    }

    private static NpgsqlParameter[] With(Me me, Clock clock, Area area) => [new("since", clock.Now.AddHours(-StaysHours)), new("until", clock.Now.AddMinutes(10)), .. Board.Of(new Area(me.OwnUnits, null)), new("anywhere", (area.Chosen ?? me.FocusUnits) is null), new("chosen", area.Chosen ?? me.FocusUnits ?? [])];

    private sealed record Place(int Id, string Name, int Count);
}
