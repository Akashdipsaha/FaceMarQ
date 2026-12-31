using FaceMarq.Time.Api;

namespace FaceMarq.Time;

/// <summary>One day, every person as a row.</summary>
internal static class Register
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/register", async (DateOnly date, [AsParameters] PeopleFilter f, int[]? shift, RegisterState? state, string? sort, bool? desc, int? skip, int? take, Db db, Board board, Clock clock, Settings settings) =>
        {
            var moment = Moment.Of(clock, settings);
            var all = await Choose(db, date, f, shift);
            var chosen = await States.On(date, all, board, moment);
            List<StateCount> counts = [];
            foreach (var s in Enum.GetValues<RegisterState>()) counts.Add(new(s, await chosen(s).CountAsync()));
            var rows = await Read(db, Order(chosen(state ?? RegisterState.All), sort, desc == true).Skip(skip ?? 0).Take(Math.Clamp(take ?? 100, 1, 500)), moment);
            var closed = await db.MonthLocks.Where(l => l.Month == Scope.FirstOf(date)).Select(l => l.Unit!.Name).OrderBy(n => n).ToListAsync();
            return new RegisterPage(rows, counts.Single(c => c.State == (state ?? RegisterState.All)).Count, counts, closed, await Hours(db, all, date));
        }).Needs(Permissions.TimeView);

        api.MapGet("/register/export", async (DateOnly date, [AsParameters] PeopleFilter f, int[]? shift, RegisterState? state, string? sort, bool? desc, string? format, Db db, Board board, Clock clock, Settings settings) =>
        {
            var moment = Moment.Of(clock, settings);
            var rows = await Read(db, Order((await States.On(date, await Choose(db, date, f, shift), board, moment))(state ?? RegisterState.All), sort, desc == true), moment);
            db.Audit("Exported", "Register", $"Daily register of {date:d MMM yyyy}, {rows.Count} people");
            await db.SaveChangesAsync();
            return Sheets.Download($"Daily register {date:yyyy-MM-dd}", rows,
            [
                new("Emp No", r => r.EmpNo, 14), new("Name", r => r.Name, 28), new("Unit", r => r.Unit, 20), new("Department", r => r.Department, 20), new("Shift", r => r.Day.Shift, 9),
                new("In", r => Clock(date, r.Day.FirstIn), 9), new("Out", r => Clock(date, r.Day.Punches.Count > 1 ? r.Day.LastPunch : null), 12),
                new("Worked", r => r.Day.WorkMinutes is { } w ? Scope.Hours(w) : null, 9), new("Late (min)", r => r.Day.LateMinutes == 0 ? null : r.Day.LateMinutes, 11), new("Early (min)", r => r.Day.EarlyMinutes == 0 ? null : r.Day.EarlyMinutes, 11),
                new("Overtime", r => r.Day.OvertimeMinutes == 0 ? null : Scope.Hours(r.Day.OvertimeMinutes), 10), new("Symbol", r => r.Day.AtWork ? "At work" : r.Day.Date == moment.Today && r.Day.Symbol == "A" ? "Not in yet" : Symbols.Shown(r.Day.Symbol), 11),
                new("Paid days", r => r.Day.Pay, 10), new("Punches", r => string.Join(", ", r.Day.Punches.Select(p => Clock(date, p.At))), 34), new("Corrected", r => r.Day.Corrected ? "Yes" : null, 10),
            ], format, $"Daily register, {date:dddd d MMMM yyyy}");
        }).Needs(Permissions.TimeView);
    }

    private static async Task<IQueryable<Day>> Choose(Db db, DateOnly date, PeopleFilter f, int[]? shift)
    {
        var days = await Scope.Days(db).Where(d => d.Date == date).Of(f, db);
        return shift is { Length: > 0 } ? days.Where(d => (d.ShiftId ?? d.PlannedShiftId) != null && shift.Contains((d.ShiftId ?? d.PlannedShiftId)!.Value)) : days;
    }

    /// <summary>The part of the clock that holds everybody's day. Taken from all people and not from one page, so the scale stays while more are read.</summary>
    private static async Task<HourSpan> Hours(Db db, IQueryable<Day> days, DateOnly date)
    {
        var midnight = date.ToDateTime(TimeOnly.MinValue);
        int Minutes(DateTime at) => (int)(at - midnight).TotalMinutes;
        var ends = await days.GroupBy(d => d.Date).Select(g => new { First = g.Min(d => d.FirstIn), Last = g.Max(d => d.LastPunch) }).FirstOrDefaultAsync();
        var ids = await days.Select(d => d.ShiftId ?? d.PlannedShiftId).Distinct().ToListAsync();
        var shifts = await db.Shifts.AsNoTracking().Where(s => ids.Contains(s.Id) && s.EarlyBefore != null).ToListAsync();
        List<int> marks = [.. new[] { ends?.First, ends?.Last }.OfType<DateTime>().Select(Minutes), .. shifts.SelectMany(s => new[] { s.StartsAt, s.EndsAt + (Scope.Night(s.StartsAt, s.EndsAt) ? 1440 : 0) })];
        return marks.Count == 0 ? new(360, 1320) : new((int)Math.Floor((marks.Min() - 20) / 60.0) * 60, (int)Math.Ceiling((marks.Max() + 20) / 60.0) * 60);
    }

    private static IQueryable<Day> Order(IQueryable<Day> q, string? sort, bool desc)
    {
        IOrderedQueryable<Day> By<T>(System.Linq.Expressions.Expression<Func<Day, T>> key, System.Linq.Expressions.Expression<Func<Day, bool>>? empty = null)
        {
            if (empty is null) return desc ? q.OrderByDescending(key) : q.OrderBy(key);
            // people without a value stay at the end in both directions
            var ordered = q.OrderBy(empty);
            return desc ? ordered.ThenByDescending(key) : ordered.ThenBy(key);
        }
        return (sort switch
        {
            "empNo" => By(d => d.Employee!.EmpNo),
            "unit" => By(d => d.Unit!.Name),
            "shift" => By(d => d.Shift != null ? d.Shift.StartsAt : d.PlannedShift!.StartsAt, d => d.ShiftId == null && d.PlannedShiftId == null),
            "in" => By(d => d.FirstIn, d => d.FirstIn == null),
            "out" => By(d => d.LastPunch, d => d.Punches < 2),
            "work" => By(d => d.WorkMinutes, d => d.WorkMinutes == null),
            "late" => By(d => d.LateMinutes),
            "early" => By(d => d.EarlyMinutes),
            "overtime" => By(d => d.OvertimeMinutes),
            "symbol" => By(d => d.Symbol),
            _ => By(d => d.Employee!.Name),
        }).ThenBy(d => d.Employee!.Name).ThenBy(d => d.EmployeeId);
    }

    private static async Task<List<RegisterRow>> Read(Db db, IQueryable<Day> days, Moment moment)
    {
        var who = await days.Select(d => new { d.EmployeeId, d.Employee!.Name, d.Employee.EmpNo, d.Employee.PhotoId, Unit = d.Unit!.Name, Department = d.Employee.Department!.Name }).ToListAsync();
        var rows = (await Rows.Read(db, days, moment)).ToDictionary(r => r.EmployeeId);
        return [.. who.Where(w => rows.ContainsKey(w.EmployeeId)).Select(w => new RegisterRow(w.EmployeeId, w.Name, w.EmpNo, w.PhotoId, w.Unit, w.Department, rows[w.EmployeeId]))];
    }

    /// <summary>"06:02", or "06:02 +1" after midnight.</summary>
    private static string? Clock(DateOnly date, DateTime? at) => at is { } t ? t.ToString("HH:mm") + (DateOnly.FromDateTime(t) > date ? " +1" : "") : null;
}
