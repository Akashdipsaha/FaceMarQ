namespace FaceMarq.Core.Attendance;

/// <summary>
/// Turns punches into attendance days. No clock, no database and no memory between calls: the same
/// punches always give the same days, in whatever order they arrived.
/// </summary>
/// <remarks>
/// Mills differ in how they count overtime, a worked weekly off or a single punch, so each of these is
/// a choice in the <see cref="Policy"/>.
/// </remarks>
public sealed class Engine(IReadOnlyDictionary<int, ShiftTimes> shifts, Policy? policy = null)
{
    private readonly Policy _policy = policy ?? Policy.Default;

    /// <param name="rules">The person's rules on a date. They may change over time.</param>
    /// <param name="plan">Roster, rest day, holiday and leave decided for a date.</param>
    /// <param name="punches">Local clock times in any order.</param>
    /// <param name="before">The day just before the first of these and its punches, when only part of the history is replayed.</param>
    /// <returns>Every date from the first punch to the last, in order. Dates nobody punched come back as absent or rest.</returns>
    public IReadOnlyList<DayResult> Replay(Func<DateOnly, PersonRules> rules, Func<DateOnly, DayPlan> plan, IEnumerable<DateTime> punches, (DateOnly Date, IEnumerable<DateTime> Punches)? before = null)
    {
        SortedDictionary<DateOnly, DayResult> days = [];
        DayResult? last = null;
        DateTime? previous = null;
        if (before is { } earlier)
            foreach (var at in earlier.Punches.Order()) Add(at, earlier.Date);
        foreach (var at in punches.Order())
        {
            if (_policy.IgnoreRepeatsWithin > 0 && previous is { } p && (at - p).TotalMinutes < _policy.IgnoreRepeatsWithin) continue;
            Add(at, DayOf(rules, at, last));
        }
        if (days.Count > 0)
            for (var d = days.Keys.First(); d < days.Keys.Last(); d = d.AddDays(1)) Get(d);
        foreach (var day in days.Values) Calculate(rules(day.Date), day);
        return [.. days.Values];

        DayResult Get(DateOnly d) => days.TryGetValue(d, out var hit) ? hit : days[d] = new DayResult(d, plan(d));

        void Add(DateTime at, DateOnly date)
        {
            previous = at;
            last = Get(date);
            last.Punches.Add(at);
            // the first punch settles the shift, which later punches of the same day depend on
            if (last.Punches.Count == 1) last.ShiftId = WorkedShift(rules(date), last);
        }
    }

    /// <summary>A date without punches: absent, weekly off, holiday or leave.</summary>
    public DayResult Empty(PersonRules rules, DateOnly date, DayPlan plan)
    {
        var day = new DayResult(date, plan);
        Calculate(rules, day);
        return day;
    }

    /// <summary>The shift that was planned, or null for flexible hours and rest days.</summary>
    public static int? PlannedShift(PersonRules rules, DayPlan plan) =>
        plan.IsRest ? null : plan.ShiftId ?? (rules.Mode switch { ShiftMode.Fixed => rules.ShiftId, ShiftMode.Auto => rules.Group?.Default, _ => null });

    /* ---------------------------------------------- which day does a punch belong to? */

    private DateOnly DayOf(Func<DateOnly, PersonRules> rules, DateTime at, DayResult? last)
    {
        var today = DateOnly.FromDateTime(at);
        var own = rules(today);
        var date = own.Mode == ShiftMode.Auto ? AutoDate(own, at) : today;
        return last is not null && Continues(rules(last.Date), at, last, date) ? last.Date : date;
    }

    /// <summary>Does this punch still belong to the last day somebody worked?</summary>
    private bool Continues(PersonRules rules, DateTime at, DayResult last, DateOnly date)
    {
        if (last.Date == date) return true;
        var shift = Find(last.ShiftId);
        switch (rules.Mode)
        {
            case ShiftMode.Flexible:
                return (at - last.Punches[0]).TotalMinutes <= (last.IsOpen ? _policy.FlexibleOutLimit : _policy.FlexibleInLimit);
            case ShiftMode.Auto:
                if (shift is null) return false;
                var end = EndOf(shift, last.Date);
                return last.IsOpen ? at <= end.AddMinutes(rules.Group?.OutLimits.GetValueOrDefault(shift.Id) ?? 0) : at < end;
            default:
                // a night shift is closed the next morning, also one worked on a rest day
                shift ??= RestNight(rules, last);
                return last.IsOpen && shift is { Timed: true, CrossesMidnight: true } && at <= EndOf(shift, last.Date).AddMinutes(_policy.NightOutLimit);
        }
    }

    /// <summary>Somebody on nights who comes in the evening of a rest day works their usual night, although none was planned.</summary>
    private ShiftTimes? RestNight(PersonRules rules, DayResult day) =>
        day.Plan.IsRest && Find(rules.ShiftId) is { Timed: true, CrossesMidnight: true } usual && Clock(day.Punches[0]) >= usual.Start - _policy.NightOutLimit ? usual : null;

    /// <summary>A first punch after midnight that means a night shift belongs to the evening before.</summary>
    private DateOnly AutoDate(PersonRules rules, DateTime at)
    {
        var today = DateOnly.FromDateTime(at);
        var shift = Find(AutoShift(rules, at));
        return shift is { CrossesMidnight: true } && Clock(at) < shift.End ? today.AddDays(-1) : today;
    }

    private int? AutoShift(PersonRules rules, DateTime at)
    {
        if (rules.Group is not { } group) return rules.ShiftId;
        var clock = Clock(at);
        foreach (var w in group.Windows)
            if (w.From <= clock && clock <= w.To) return w.ShiftId;
        // a gap between windows: take the shift that starts closest to this time
        return group.Windows.Select(w => Find(w.ShiftId)).OfType<ShiftTimes>().MinBy(s => Math.Min(Math.Abs(s.Start - clock), 1440 - Math.Abs(s.Start - clock)))?.Id ?? group.Default;
    }

    private int? WorkedShift(PersonRules rules, DayResult day) =>
        rules.Mode == ShiftMode.Auto && day.Plan.ShiftId is null ? AutoShift(rules, day.Punches[0]) : PlannedShift(rules, day.Plan);

    /* ------------------------------------------------------------- the figures of a day */

    private void Calculate(PersonRules rules, DayResult day)
    {
        var plan = day.Plan;
        var rest = plan.IsRest || plan.IsHoliday;
        var p = day.Punches;
        day.LateMinutes = day.EarlyMinutes = day.MinutesBefore = day.MinutesAfter = day.OvertimeMinutes = 0;
        day.WorkMinutes = null;
        if (p.Count == 0)
        {
            day.Code = plan.OnDuty ? DayCode.OnDuty : DayCode.Absent;
            day.Pay = rest || plan.OnDuty ? 1 : Math.Min(1, plan.PaidLeave);
            return;
        }

        var first = p[0];
        var final = p[^1];
        DateTime? leave = p.Count > 1 ? p[p.Count / 2 * 2 - 1] : null;
        (day.In, day.Out, day.LastPunch) = (first, leave, final);
        var shift = Find(day.ShiftId) is { Timed: true } timed ? timed : null;

        // late: decided on whole clock minutes, counted from where the shift says counting starts. After midnight the clock goes on from 24:00
        var arrived = Clock(first) + (DateOnly.FromDateTime(first) > day.Date ? 1440 : 0);
        if (shift is not null && rules.LateApplies && arrived > shift.LateAfter) day.LateMinutes = arrived - (shift.LateFrom ?? shift.Start);

        if (leave is { } left)
        {
            var reference = rules.Hours == HoursMode.FirstToLastPunch ? final : left;
            if (shift is not null && rules.LateApplies)
            {
                var limit = At(day.Date, shift.EarlyBefore!.Value).AddDays(shift.CrossesMidnight ? 1 : 0);
                if (reference >= At(day.Date, shift.Start) && reference < limit) day.EarlyMinutes = (int)Math.Floor((limit - reference).TotalMinutes);
            }

            var start = first;
            if (shift is not null && !rules.EarlyArrivalCounts && At(day.Date, shift.Start) is var opening && opening > first) start = opening;
            var work = Hours(rules.Hours, p, first, start, left, final);
            day.WorkMinutes = _policy.AllowNegativeHours ? work : Math.Max(0, work);

            if (shift is not null)
            {
                var opens = At(day.Date, shift.Start);
                if (first < opens) day.MinutesBefore = Round(opens - first);
                day.MinutesAfter = After(rules.Hours, p, reference, day.Date, shift, work);
            }
            if (rules.OvertimeApplies)
            {
                var extra = rest ? work : _policy.Overtime switch
                {
                    OvertimeBasis.AfterShift => day.MinutesAfter,
                    OvertimeBasis.BeforeAndAfter => day.MinutesBefore + day.MinutesAfter,
                    _ => rules.Hours == HoursMode.EveryPair ? day.MinutesAfter : day.MinutesBefore,
                };
                if (extra > 0 && extra >= _policy.OvertimeMinimum)
                    day.OvertimeMinutes = _policy.Slabs.FirstOrDefault(s => s.FromMinutes <= extra && extra <= s.ToMinutes)?.Counts ?? extra;
            }
        }

        day.Code = leave is null && !rules.OnePunchIsEnough ? DayCode.OnePunch : DayCode.Present;
        if (_policy.HalfDays && !rest && day.Code == DayCode.Present && day.WorkMinutes is { } minutes)
        {
            if (minutes < _policy.HalfDayMinutes) day.Code = DayCode.Absent;
            else if (minutes < _policy.FullDayMinutes || Math.Max(day.LateMinutes, day.EarlyMinutes) > _policy.HalfDayLateLimit) day.Code = DayCode.HalfDay;
        }
        if (plan.OnDuty && day.Code != DayCode.Present) day.Code = DayCode.OnDuty;
        var worked = day.Code switch
        {
            DayCode.Present or DayCode.OnDuty => 1,
            DayCode.HalfDay => 0.5m,
            DayCode.OnePunch => rest && _policy.OnePunchKeepsPaidRest ? 1 : _policy.OnePunchPay,
            _ => 0,
        };
        day.Pay = Math.Min(1, worked + plan.PaidLeave);
    }

    private static int Hours(HoursMode mode, List<DateTime> p, DateTime first, DateTime start, DateTime left, DateTime final)
    {
        switch (mode)
        {
            case HoursMode.EveryPair:
                var sum = 0;
                for (var i = 0; i + 1 < p.Count; i += 2) sum += Round(p[i + 1] - (i == 0 ? start : p[i]));
                return Math.Max(0, sum);
            case HoursMode.FirstToLastPunch:
                return Round(final - (p.Count % 2 == 0 ? start : first));
            default:
                // across midnight, subtract whole clock minutes instead of rounding the difference
                return left.Date == start.Date ? Round(left - start) : 1440 - Clock(start) + Clock(left);
        }
    }

    /// <summary>Minutes stayed after the shift ended.</summary>
    private static int After(HoursMode mode, List<DateTime> p, DateTime reference, DateOnly date, ShiftTimes shift, int work)
    {
        var end = EndOf(shift, date);
        if (mode != HoursMode.EveryPair) return reference > end ? Round(reference - end) : 0;
        var tail = 0;
        for (var i = 0; i + 1 < p.Count; i += 2)
            if (p[i + 1] > end) tail += Round(p[i + 1] - (p[i] > end ? p[i] : end));
        var over = work - shift.Length;
        // only what is both after the end and beyond a full shift counts, when both are known
        return (tail > 0, over > 0) switch { (true, true) => Math.Min(tail, over), (true, false) => tail, (false, true) => over, _ => 0 };
    }

    private ShiftTimes? Find(int? id) => id is { } key ? shifts.GetValueOrDefault(key) : null;
    private static int Clock(DateTime t) => t.Hour * 60 + t.Minute;
    private static DateTime At(DateOnly d, int minutes) => d.ToDateTime(TimeOnly.MinValue).AddMinutes(minutes);
    private static DateTime EndOf(ShiftTimes s, DateOnly d) => At(d, s.End).AddDays(s.CrossesMidnight ? 1 : 0);
    private static int Round(TimeSpan span) => (int)Math.Round(span.TotalMinutes, MidpointRounding.ToEven);
}
