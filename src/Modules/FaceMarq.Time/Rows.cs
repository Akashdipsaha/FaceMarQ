using FaceMarq.Time.Api;

namespace FaceMarq.Time;

/// <summary>States people filter by. Each is defined once, for the list, its counts and its export.</summary>
internal sealed record Moment(DateOnly Today, int Now, int NightOut)
{
    public static Moment Of(Clock clock, Settings settings) => new(clock.Today, (int)clock.Now.TimeOfDay.TotalMinutes, settings.Int("time.nightOut"));

    /// <summary>An odd number of punches while the shift can still go on: the person is inside, nothing is missing yet.</summary>
    public IQueryable<Day> AtWork(IQueryable<Day> q)
    {
        var (today, yesterday, now, late) = (Today, Today.AddDays(-1), Now, NightOut);
        return q.Where(d => d.Punches % 2 == 1 && (
            d.Date == today && (d.Shift == null || d.Shift.EarlyBefore == null || d.Shift.EndsAt <= d.Shift.StartsAt && d.Shift.StartsAt != 0 || now <= d.Shift.EndsAt + late) ||
            d.Date == yesterday && d.Shift != null && d.Shift.EndsAt <= d.Shift.StartsAt && d.Shift.StartsAt != 0 && now <= d.Shift.EndsAt + late));
    }

    public bool AtWork(DateOnly date, int punches, int? start, int? end, bool timed)
    {
        if (punches % 2 == 0) return false;
        var night = start is { } s && end is { } e && Scope.Night(s, e);
        return date == Today ? !timed || night || Now <= end + NightOut : date == Today.AddDays(-1) && night && Now <= end + NightOut;
    }

    public IQueryable<Day> In(IQueryable<Day> q, RegisterState state) => state switch
    {
        RegisterState.Present => q.Where(d => d.Code == DayCode.Present || d.Code == DayCode.HalfDay || d.Code == DayCode.OnePunch),
        RegisterState.AtWork => AtWork(q),
        RegisterState.Absent => q.Where(d => d.Code == DayCode.Absent && !d.IsRest && !d.IsHoliday && d.LeaveDays == 0),
        RegisterState.Late => q.Where(d => d.LateMinutes > 0 && !d.Excused),
        RegisterState.LeftEarly => q.Where(d => d.EarlyMinutes > 0 && !d.Excused),
        RegisterState.SinglePunch => Except(q.Where(d => d.Code == DayCode.OnePunch)),
        RegisterState.Overtime => q.Where(d => d.OvertimeMinutes > 0),
        RegisterState.DayOff => q.Where(d => d.Code == DayCode.Absent && (d.IsRest || d.IsHoliday) && d.LeaveDays == 0),
        RegisterState.OnLeave => q.Where(d => d.LeaveDays > 0 || d.Code == DayCode.OnDuty),
        RegisterState.Corrected => q.Where(d => d.Corrected),
        _ => q,
    };

    private IQueryable<Day> Except(IQueryable<Day> q)
    {
        var (today, yesterday, now, late) = (Today, Today.AddDays(-1), Now, NightOut);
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

    /// <summary>Adds up days so that every day is counted once: a worked weekly off is not counted twice.</summary>
    public static DayTotals Sum(IEnumerable<DayFacts> days, DateOnly today)
    {
        decimal worked = 0, absent = 0, leave = 0, paid = 0;
        int single = 0, off = 0, holiday = 0, duty = 0, late = 0, early = 0, work = 0, extra = 0;
        foreach (var d in days)
        {
            switch (d.Code)
            {
                case DayCode.Present: worked++; break;
                case DayCode.HalfDay: worked += 0.5m; absent += Math.Max(0, 0.5m - d.LeaveDays); break;
                case DayCode.OnePunch: single++; break;
                case DayCode.OnDuty: duty++; break;
                default:
                    if (d.IsHoliday) holiday++;
                    else if (d.IsRest) off++;
                    // today is not over: somebody who is not here yet is not absent
                    else if (d.LeaveDays > 0 || d.Date < today) absent += Math.Max(0, 1 - d.LeaveDays);
                    break;
            }
            leave += d.LeaveDays;
            if (d.Late > 0) late++;
            if (d.Early > 0) early++;
            work += d.Work ?? 0;
            extra += d.Overtime;
            paid += d.Pay;
        }
        return new DayTotals(worked, single, absent, off, holiday, leave, duty, late, early, work, extra, paid);
    }

    public sealed record DayFacts(int EmployeeId, DateOnly Date, DayCode Code, bool IsRest, bool IsHoliday, decimal LeaveDays, int Late, int Early, int? Work, int Overtime, decimal Pay)
    {
        public static DayFacts Of(DayRow r) => new(r.EmployeeId, r.Date, r.Code, r.IsRest, r.IsHoliday, r.LeaveDays, r.Excused ? 0 : r.LateMinutes, r.Excused ? 0 : r.EarlyMinutes, r.WorkMinutes, r.OvertimeMinutes, r.Pay);
    }
}
