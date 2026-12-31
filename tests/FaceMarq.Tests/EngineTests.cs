using FaceMarq.Core.Attendance;

namespace FaceMarq.Tests;

/// <summary>The rules of working time, one example each. All people and shifts are made up.</summary>
public sealed class EngineTests
{
    private static readonly DateOnly Mon = new(2026, 3, 2);
    private static readonly ShiftTimes General = new(1, "G", 540, 1080, 555, 540, 1080);
    private static readonly ShiftTimes Morning = new(2, "A", 360, 840, 375, 360, 840);
    private static readonly ShiftTimes Night = new(3, "C", 1320, 360, 1335, 1320, 360);
    private static readonly Dictionary<int, ShiftTimes> Shifts = new() { [1] = General, [2] = Morning, [3] = Night };
    private static readonly AutoShifts Mill = new(2, [new(0, 239, 3), new(240, 719, 2), new(1200, 1439, 3)], new Dictionary<int, int> { [2] = 240, [3] = 240 });
    private static readonly PersonRules Fixed = new() { ShiftId = 1 };

    private static DateTime T(string clock, int day = 0) => Mon.AddDays(day).ToDateTime(TimeOnly.Parse(clock, System.Globalization.CultureInfo.InvariantCulture));
    private static DayPlan Workday(DateOnly _) => new(null, false, false);
    private static IReadOnlyList<DayResult> Run(PersonRules r, Func<DateOnly, DayPlan>? plan, Policy? policy, params DateTime[] punches) => new Engine(Shifts, policy).Replay(_ => r, plan ?? Workday, punches);
    private static DayResult One(PersonRules r, params DateTime[] punches) => Assert.Single(Run(r, null, null, punches));

    [Fact]
    public void A_full_day_is_present_and_paid()
    {
        var d = One(Fixed, T("09:00"), T("18:00"));
        Assert.Equal((DayCode.Present, 1m, 540, 0, 0), (d.Code, d.Pay, d.WorkMinutes, d.LateMinutes, d.EarlyMinutes));
    }

    [Theory]
    [InlineData("09:15", 0)] // the last minute of grace
    [InlineData("09:16", 16)] // beyond it, late counts from the start of the shift
    [InlineData("08:40", 0)]
    public void Late_starts_after_the_grace_time(string arrival, int late) => Assert.Equal(late, One(Fixed, T(arrival), T("18:00")).LateMinutes);

    [Fact]
    public void Leaving_early_is_counted_to_the_minute() => Assert.Equal(45, One(Fixed, T("09:00"), T("17:15")).EarlyMinutes);

    [Fact]
    public void Early_arrival_is_not_work_unless_the_rule_says_so()
    {
        Assert.Equal(540, One(Fixed, T("08:30"), T("18:00")).WorkMinutes);
        Assert.Equal(570, One(Fixed with { EarlyArrivalCounts = true }, T("08:30"), T("18:00")).WorkMinutes);
    }

    [Fact]
    public void One_punch_leaves_the_hours_open()
    {
        var d = One(Fixed, T("09:00"));
        Assert.Equal((DayCode.OnePunch, 0m, (int?)null), (d.Code, d.Pay, d.WorkMinutes));
        Assert.Equal(DayCode.Present, One(Fixed with { OnePunchIsEnough = true }, T("09:00")).Code);
    }

    [Fact]
    public void Pairs_leave_out_the_break()
    {
        var d = One(Fixed with { Hours = HoursMode.EveryPair }, T("09:00"), T("13:00"), T("14:00"), T("18:00"));
        Assert.Equal(480, d.WorkMinutes);
    }

    [Fact]
    public void A_night_worked_on_the_weekly_off_stays_one_day()
    {
        var nights = Fixed with { ShiftId = 3 };
        var days = Run(nights, d => new(null, d == Mon, false), null, T("21:55"), T("06:05", 1), T("21:58", 1), T("06:01", 2));
        Assert.Equal([(Mon, 490), (Mon.AddDays(1), 481)], days.Select(d => (d.Date, d.WorkMinutes!.Value)));
        // the night before ends in the morning of the day off, and somebody who then comes at noon begins that day
        days = Run(nights, d => new(null, d == Mon, false), null, T("21:55", -1), T("06:02"), T("12:00"), T("17:00"));
        Assert.Equal([1, 1], days.Select(d => d.Punches.Count / 2));
    }

    [Fact]
    public void A_night_shift_belongs_to_the_evening_it_started()
    {
        var days = Run(Fixed with { ShiftId = 3 }, null, null, T("22:00"), T("06:00", 1), T("22:05", 1), T("06:02", 2));
        Assert.Equal([Mon, Mon.AddDays(1)], days.Select(d => d.Date));
        Assert.All(days, d => Assert.Equal(DayCode.Present, d.Code));
        Assert.Equal(480, days[0].WorkMinutes);
    }

    [Fact]
    public void The_first_punch_finds_the_shift()
    {
        var auto = new PersonRules { Mode = ShiftMode.Auto, Group = Mill };
        Assert.Equal(2, One(auto, T("05:52"), T("14:03")).ShiftId);
        var night = Run(auto, null, null, T("21:55"), T("06:04", 1));
        Assert.Equal((Mon, 3), (Assert.Single(night).Date, night[0].ShiftId));
        // arriving after midnight still means the shift that began the evening before
        Assert.Equal(Mon, Run(auto, null, null, T("00:30", 1), T("06:01", 1))[0].Date);
    }

    [Theory]
    [InlineData(HoursMode.FirstInToLastOut, 0)]
    [InlineData(HoursMode.EveryPair, 5)] // stayed five minutes longer
    public void Coming_after_midnight_for_a_night_shift_is_late(HoursMode hours, int overtime)
    {
        var d = Assert.Single(Run(new PersonRules { Mode = ShiftMode.Auto, Group = Mill, Hours = hours, OvertimeApplies = true }, null, null, T("00:30", 1), T("06:05", 1)));
        Assert.Equal((Mon, 150, 335, overtime), (d.Date, d.LateMinutes, d.WorkMinutes, d.OvertimeMinutes));
    }

    [Fact]
    public void Half_a_day_of_paid_and_half_a_day_of_unpaid_leave_is_half_a_day_paid() => Assert.Equal(0.5m, new Engine(Shifts).Empty(Fixed, Mon, new(null, false, false, 1, 0.5m)).Pay);

    [Fact]
    public void Punches_may_arrive_in_any_order()
    {
        DateTime[] list = [T("09:01"), T("13:00"), T("13:45"), T("18:10"), T("09:20", 1), T("17:00", 1)];
        var expected = Run(Fixed, null, null, list).Select(d => (d.Date, d.LateMinutes, d.EarlyMinutes, d.WorkMinutes));
        Assert.Equal(expected, Run(Fixed, null, null, [.. list.Reverse()]).Select(d => (d.Date, d.LateMinutes, d.EarlyMinutes, d.WorkMinutes)));
    }

    [Fact]
    public void Work_on_a_day_off_is_overtime()
    {
        var d = Assert.Single(Run(Fixed with { OvertimeApplies = true }, x => new(null, true, false), null, T("10:00"), T("14:00")));
        Assert.Equal((240, "WOP"), (d.OvertimeMinutes, Symbols.For(d.Code, true, false, 0, 0)));
    }

    [Fact]
    public void Overtime_follows_the_policy_and_its_slabs()
    {
        var r = Fixed with { OvertimeApplies = true };
        DateTime[] day = [T("08:30"), T("19:10")];
        Assert.Equal(30, Run(r, null, null, day)[0].OvertimeMinutes);
        Assert.Equal(70, Run(r, null, new Policy { Overtime = OvertimeBasis.AfterShift }, day)[0].OvertimeMinutes);
        Assert.Equal(60, Run(r, null, new Policy { Overtime = OvertimeBasis.AfterShift, Slabs = [new(55, 84, 60)] }, day)[0].OvertimeMinutes);
        Assert.Equal(0, Run(r, null, new Policy { Overtime = OvertimeBasis.AfterShift, OvertimeMinimum = 90 }, day)[0].OvertimeMinutes);
    }

    [Fact]
    public void Half_days_are_a_choice()
    {
        DateTime[] day = [T("09:00"), T("14:00")];
        Assert.Equal(DayCode.Present, Run(Fixed, null, null, day)[0].Code);
        var d = Run(Fixed, null, new Policy { HalfDays = true }, day)[0];
        Assert.Equal((DayCode.HalfDay, 0.5m), (d.Code, d.Pay));
    }

    [Theory]
    [InlineData(false, false, 0, false, 0, "A")]
    [InlineData(true, false, 0, false, 1, "WO")]
    [InlineData(false, true, 0, false, 1, "HO")]
    [InlineData(false, false, 1, true, 1, "CL")]
    [InlineData(false, false, 1, false, 0, "CL")]
    public void Days_without_a_punch(bool rest, bool holiday, int leave, bool paid, int pay, string symbol)
    {
        var d = new Engine(Shifts).Empty(Fixed, Mon, new(null, rest, holiday, leave, paid ? leave : 0));
        Assert.Equal((pay, symbol), ((int)d.Pay, Symbols.For(d.Code, rest, holiday, 0, 0, leave > 0 ? "CL" : null)));
    }

    [Fact]
    public void Repeats_can_be_counted_once()
    {
        DateTime[] day = [T("09:00"), T("09:01"), T("18:00")];
        Assert.Equal(1, Run(Fixed, null, null, day)[0].WorkMinutes is { } m && m < 60 ? 1 : 0);
        Assert.Equal(540, Run(Fixed, null, new Policy { IgnoreRepeatsWithin = 5 }, day)[0].WorkMinutes);
    }

    [Theory]
    [InlineData("7", "2026-03-01", true)]
    [InlineData("7", "2026-03-02", false)]
    [InlineData("2:6;4:6", "2026-03-07", true)] // March 2026 starts on a Sunday, so its first Saturday is in calendar week 2
    [InlineData("2:6;4:6", "2026-03-14", false)]
    [InlineData("L:5", "2026-03-27", true)]
    [InlineData("L:5", "2026-03-20", false)]
    public void Weekly_offs(string rule, string date, bool off) => Assert.Equal(off, RestDays.Parse(rule).Includes(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void A_weekly_off_in_every_week_is_written_short() => Assert.Equal("6;7", RestDays.Parse("7;1:6;2:6;3:6;4:6;5:6;L:6").Text);
}
