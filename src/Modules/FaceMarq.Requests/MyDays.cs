using FaceMarq.Requests.Api;

namespace FaceMarq.Requests;

/// <summary>What somebody sees of their own attendance. Every query here starts from the employee behind the account, never from a number in the address.</summary>
internal static class MyDays
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/month", async (string? month, Db db, Me me, Clock clock, Settings settings, RequestReader reader) =>
        {
            var id = me.OwnEmployee;
            var first = LeavePages.Month(month, clock.Today);
            var last = first.AddMonths(1).AddDays(-1);
            if (first > clock.Today.AddMonths(12)) throw new Problem("Choose a month within the next year.", "month");
            var plan = (await PersonPlan.Load(db, [id], first < clock.Today ? first : clock.Today.AddDays(-1), last > clock.Today ? last : clock.Today))[id];
            var days = await Read(db, plan, first, last, clock, settings);
            var near = first <= clock.Today.AddDays(-1) && last >= clock.Today ? days.Where(d => d.Date == clock.Today || d.Date == clock.Today.AddDays(-1)).ToList() : await Read(db, plan, clock.Today.AddDays(-1), clock.Today, clock, settings);
            var now = Current(near, clock.Today);
            var stored = await db.Days.IgnoreQueryFilters().AsNoTracking().Include(d => d.Shift).Include(d => d.PlannedShift).Where(d => d.EmployeeId == id && d.Date >= first && d.Date <= last).ToListAsync();
            return new MyMonth(first, plan.Person.Name, plan.Person.MayPunchByPhone, plan.Closed(last < clock.Today ? last : clock.Today) && first <= clock.Today, new MyToday(now, SoFar(now, plan, clock.Now), clock.Now), days, Sum(stored, Moment.Of(clock, settings)), await reader.Turn());
        }).OwnData();

        // for the request form: what is known about the day somebody asks about
        api.MapGet("/days/{date}", async (DateOnly date, Db db, Me me, Clock clock, Settings settings) =>
        {
            if (date > clock.Today.AddYears(1) || date.Year < 2000) throw new Problem("Choose a day within the next year.", "date");
            var plan = (await PersonPlan.Load(db, [me.OwnEmployee], date, date))[me.OwnEmployee];
            return (await Read(db, plan, date, date, clock, settings))[0];
        }).OwnData();
    }

    /// <summary>The day somebody is in now, out of yesterday and today: after midnight a night shift is still the day it began.</summary>
    public static MyDay Current(IReadOnlyList<MyDay> near, DateOnly today) => near.FirstOrDefault(d => d.Date < today && d.AtWork && near.All(o => o.Date <= d.Date || o.Punches.Count == 0)) ?? near[^1];

    /// <summary>The days as they were worked out, and the plan for those that have not come yet.</summary>
    public static async Task<List<MyDay>> Read(Db db, PersonPlan plan, DateOnly from, DateOnly to, Clock clock, Settings settings)
    {
        var id = plan.Person.Id;
        var moment = Moment.Of(clock, settings);
        // own data does not depend on the units somebody may see
        var stored = await db.Days.IgnoreQueryFilters().AsNoTracking().Include(d => d.Shift).Include(d => d.PlannedShift).Include(d => d.LeaveType).Where(d => d.EmployeeId == id && d.Date >= from && d.Date <= to).ToDictionaryAsync(d => d.Date);
        var punches = (await db.Punches.IgnoreQueryFilters().AsNoTracking().Where(p => p.EmployeeId == id && p.Day >= from && p.Day <= to && (p.State == PunchState.Counted || p.State == PunchState.Waiting)).OrderBy(p => p.At).ThenBy(p => p.Id).Select(p => new { p.Day, p.At, p.Direction, p.Source, p.State }).ToListAsync())
            .ToLookup(p => p.Day, p => new MyPunchMark(p.At, p.State == PunchState.Waiting ? Direction.None : p.Direction, p.Source, p.State == PunchState.Waiting));
        var allowances = (await db.DayAllowances.AsNoTracking().Include(a => a.LeaveType).Where(a => a.EmployeeId == id && a.Date >= from && a.Date <= to).ToListAsync()).ToLookup(a => a.Date);
        return [.. PersonPlan.Days(from, to).Select(date =>
        {
            var extra = allowances[date].ToList();
            var leave = extra.FirstOrDefault(a => a.LeaveDays > 0);
            var (rest, holiday, duty) = (plan.Rest(date), plan.Holiday(date), extra.Any(a => a.OnDuty));
            if (stored.GetValueOrDefault(date) is not { } d)
            {
                var planned = plan.Planned(date);
                var symbol = duty ? "OD" : Symbols.For(DayCode.Absent, rest, holiday is not null, 0, 0, leave?.LeaveType?.Code);
                return new MyDay(date, date <= clock.Today || symbol == "A" ? null : symbol, planned?.Code, planned?.StartsAt, planned?.EndsAt, planned?.EarlyBefore is not null, rest, holiday, leave?.LeaveType?.Name, duty, [.. punches[date]], 0, 0, false, null, 0, false, false, plan.Employed(date));
            }
            var shift = d.Shift ?? d.PlannedShift;
            // nobody is absent before the day is over
            return new MyDay(date, date == clock.Today && d.Symbol == "A" && d.Punches == 0 ? null : d.Symbol, shift?.Code, shift?.StartsAt, shift?.EndsAt, shift?.EarlyBefore is not null, d.IsRest, holiday, d.LeaveType?.Name, d.Code == DayCode.OnDuty, [.. punches[date]], d.LateMinutes, d.EarlyMinutes, d.Excused, d.WorkMinutes, d.OvertimeMinutes, d.Corrected,
                moment.AtWork(d), true);
        })];
    }

    /// <summary>Minutes at work until now, counted the way the person's rule counts them once the day is over.</summary>
    private static int? SoFar(MyDay d, PersonPlan plan, DateTime now)
    {
        var at = d.Punches.Where(p => !p.Waiting).Select(p => p.At).ToList();
        if (!d.AtWork || at.Count == 0) return d.Work;
        var rule = plan.Rule(d.Date);
        // coming before the shift does not count, unless the rule says so
        if (d is { Timed: true, ShiftStart: { } start } && rule?.EarlyArrivalCounts != true && d.Date.ToDateTime(TimeOnly.MinValue).AddMinutes(start) is var opens && opens > at[0]) at[0] = opens;
        double minutes = 0;
        if (rule?.Hours == HoursMode.EveryPair) for (var i = 0; i < at.Count; i += 2) minutes += Math.Max(0, ((i + 1 < at.Count ? at[i + 1] : now) - at[i]).TotalMinutes);
        else minutes = (now - at[0]).TotalMinutes;
        return Math.Max(0, (int)minutes);
    }

    private static MyTotals Sum(IEnumerable<Day> days, Moment moment)
    {
        var t = DayFacts.Sum(days.Select(d => DayFacts.Of(d, moment)), moment.Today);
        return new MyTotals(t.Worked, t.Absent, t.Leave, t.Duty, t.WeeklyOff + t.Holiday, t.Late, t.Single, t.WorkMinutes, t.OvertimeMinutes, t.Paid);
    }
}
