using FaceMarq.Time.Api;

namespace FaceMarq.Time;

/// <summary>States people filter by. Each is defined once, for the list, its counts and its export.</summary>
internal static class States
{
    /// <summary>The states that depend on more than the day itself: absent is only who was expected by now, and could have punched.</summary>
    public static async Task<Func<RegisterState, IQueryable<Day>>> On(DateOnly date, IQueryable<Day> q, Board board, Moment moment)
    {
        var stand = await board.Stand(date);
        IQueryable<Day> Those(string standing) { var ids = stand[standing].ToArray(); return q.Where(d => ids.Contains(d.EmployeeId)); }
        return state => state is RegisterState.Absent or RegisterState.Due or RegisterState.NoData or RegisterState.Untracked ? Those(state.ToString()) : moment.In(q, state);
    }

    public static IQueryable<Day> In(this Moment moment, IQueryable<Day> q, RegisterState state) => state switch
    {
        RegisterState.Present => q.Where(d => d.Code == DayCode.Present || d.Code == DayCode.HalfDay || d.Code == DayCode.OnePunch),
        RegisterState.AtWork => moment.AtWork(q),
        RegisterState.Late => q.Where(d => d.LateMinutes > 0 && !d.Excused),
        RegisterState.LeftEarly => q.Where(d => d.EarlyMinutes > 0 && !d.Excused),
        RegisterState.SinglePunch => moment.Except(q.Where(d => d.Code == DayCode.OnePunch)),
        RegisterState.Overtime => q.Where(d => d.OvertimeMinutes > 0),
        RegisterState.DayOff => q.Where(d => d.Code == DayCode.Absent && (d.IsRest || d.IsHoliday) && d.LeaveDays == 0),
        RegisterState.OnLeave => q.Where(d => d.LeaveDays > 0 || d.Code == DayCode.OnDuty),
        RegisterState.Corrected => q.Where(d => d.Corrected),
        _ => q,
    };

    private static IQueryable<Day> Except(this Moment moment, IQueryable<Day> q)
    {
        var (today, yesterday, now, late) = (moment.Today, moment.Today.AddDays(-1), moment.Now, moment.NightOut);
        return q.Where(d => d.Date < yesterday
            || d.Date == today && d.Shift != null && d.Shift.EarlyBefore != null && !(d.Shift.EndsAt <= d.Shift.StartsAt && d.Shift.StartsAt != 0) && now > d.Shift.EndsAt + late
            || d.Date == yesterday && (d.Shift == null || !(d.Shift.EndsAt <= d.Shift.StartsAt && d.Shift.StartsAt != 0) || now > d.Shift.EndsAt + late));
    }
}

internal static class Rows
{
    /// <summary>The days in the order given, with their punches.</summary>
    public static async Task<List<DayRow>> Read(Db db, IQueryable<Day> days, Moment moment)
    {
        var rows = await days.Select(d => new
        {
            d.EmployeeId, d.Date, d.ShiftId, Shift = d.Shift, d.PlannedShift, d.FirstIn, d.LastOut, d.LastPunch, d.Punches, d.LateMinutes, d.EarlyMinutes, d.Excused, d.WorkMinutes, d.OvertimeMinutes, d.Pay,
            d.Symbol, d.Code, d.IsRest, d.IsHoliday, Leave = d.LeaveType!.Code, d.LeaveDays, d.Corrected,
        }).ToListAsync();
        if (rows.Count == 0) return [];
        var people = rows.Select(r => r.EmployeeId).Distinct().ToArray();
        var (from, to) = (rows.Min(r => r.Date), rows.Max(r => r.Date));
        // the days were already limited to units of this user; their punches come with them
        var punches = (await db.Punches.IgnoreQueryFilters().AsNoTracking().Where(p => people.Contains(p.EmployeeId) && p.Day >= from && p.Day <= to && p.State == PunchState.Counted).OrderBy(p => p.At).ThenBy(p => p.Id)
            .Select(p => new { p.EmployeeId, p.Day, Mark = new PunchMark(p.At, p.Direction, p.Source == PunchSource.Manual) }).ToListAsync()).ToLookup(p => (p.EmployeeId, p.Day), p => p.Mark);
        return [.. rows.Select(r =>
        {
            var shift = r.Shift ?? r.PlannedShift;
            return new DayRow(r.EmployeeId, r.Date, shift?.Code, shift?.StartsAt, shift?.EndsAt, shift?.EarlyBefore is not null, r.FirstIn, r.LastOut, r.LastPunch, [.. punches[(r.EmployeeId, r.Date)]],
                r.LateMinutes, r.EarlyMinutes, r.Excused, r.WorkMinutes, r.OvertimeMinutes, r.Pay, r.Symbol, r.Code, r.IsRest, r.IsHoliday, r.Leave, r.LeaveDays, r.Corrected,
                moment.AtWork(r.Date, r.Punches, shift?.StartsAt, shift?.EndsAt, shift?.EarlyBefore is not null));
        })];
    }

    public static DayFacts Facts(DayRow r) => new(r.EmployeeId, r.Date, r.Code, r.IsRest, r.IsHoliday, r.LeaveDays, r.Excused ? 0 : r.LateMinutes, r.Excused ? 0 : r.EarlyMinutes, r.WorkMinutes, r.OvertimeMinutes, r.Pay, r.AtWork);
}
