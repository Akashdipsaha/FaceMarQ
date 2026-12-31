namespace FaceMarq.Core.Attendance;

/// <summary>How the shift of a day is found.</summary>
public enum ShiftMode
{
    /// <summary>The same shift every day, unless the roster says otherwise.</summary>
    Fixed = 1,
    /// <summary>No shift: only the hours between punches count.</summary>
    Flexible = 2,
    /// <summary>The first punch of the day decides, using the time windows of a group.</summary>
    Auto = 3,
}

/// <summary>What counts as time at work.</summary>
public enum HoursMode
{
    /// <summary>First in to last out. Breaks are not taken off.</summary>
    FirstInToLastOut = 1,
    /// <summary>Each in to the next out, added up. Breaks are taken off.</summary>
    EveryPair = 2,
    /// <summary>First punch to last punch, whatever their direction.</summary>
    FirstToLastPunch = 3,
}

public enum DayCode
{
    Absent = 0,
    Present = 1,
    /// <summary>One punch only, so the hours are unknown. Someone has to correct it.</summary>
    OnePunch = 2,
    HalfDay = 3,
    /// <summary>Working somewhere else with permission, so no punch is expected.</summary>
    OnDuty = 4,
}

/// <summary>
/// A shift. Clock values are whole minutes after midnight. Shifts without times
/// (flexible, weekly off) never produce late, early or extra minutes.
/// </summary>
public sealed record ShiftTimes(int Id, string Code, int Start, int End, int? LateAfter = null, int? LateFrom = null, int? EarlyBefore = null)
{
    public bool Timed => EarlyBefore is not null;
    public bool CrossesMidnight => End <= Start && Start != 0;
    public int Length => CrossesMidnight ? End + 1440 - Start : End - Start;
}

/// <summary>First punches between From and To (both included) mean this shift.</summary>
public sealed record ShiftWindow(int From, int To, int ShiftId);

/// <summary>Shifts a person may turn up for without a roster.</summary>
/// <param name="Default">Shown as the plan on days nobody punched.</param>
/// <param name="OutLimits">Per shift: how many minutes after its end a punch still closes that day.</param>
public sealed record AutoShifts(int Default, IReadOnlyList<ShiftWindow> Windows, IReadOnlyDictionary<int, int> OutLimits);

/// <summary>The rules that apply to one person.</summary>
public sealed record PersonRules
{
    public ShiftMode Mode { get; init; } = ShiftMode.Fixed;
    public int? ShiftId { get; init; }
    public AutoShifts? Group { get; init; }
    public RestDays Rest { get; init; } = RestDays.None;
    public HoursMode Hours { get; init; } = HoursMode.FirstInToLastOut;
    public bool LateApplies { get; init; } = true;
    public bool OvertimeApplies { get; init; }
    /// <summary>One punch is enough to be present, for people who only sign in.</summary>
    public bool OnePunchIsEnough { get; init; }
    /// <summary>Minutes before the shift starts count as time at work.</summary>
    public bool EarlyArrivalCounts { get; init; }
}

public enum OvertimeBasis
{
    /// <summary>Early arrival for people paid by the span, late stay for people paid by pairs.</summary>
    ByHoursMode = 0,
    AfterShift = 1,
    BeforeAndAfter = 2,
}

public sealed record OvertimeSlab(int FromMinutes, int ToMinutes, int Counts);

/// <summary>Company-wide choices. The defaults follow common payroll practice in Indian mills.</summary>
public sealed record Policy
{
    public static readonly Policy Default = new();

    public OvertimeBasis Overtime { get; init; } = OvertimeBasis.ByHoursMode;
    /// <summary>Overtime shorter than this is not counted.</summary>
    public int OvertimeMinimum { get; init; }
    /// <summary>Rounds overtime: minutes inside a slab count as the slab says. Outside every slab they count as they are.</summary>
    public IReadOnlyList<OvertimeSlab> Slabs { get; init; } = [];
    /// <summary>Part of a day paid when there is only one punch: 0, 0.5 or 1.</summary>
    public decimal OnePunchPay { get; init; }
    /// <summary>A single punch on a weekly off or holiday does not cost the paid rest.</summary>
    public bool OnePunchKeepsPaidRest { get; init; }
    public bool HalfDays { get; init; }
    public int FullDayMinutes { get; init; } = 480;
    public int HalfDayMinutes { get; init; } = 240;
    /// <summary>With half days on: later or earlier than this makes a half day.</summary>
    public int HalfDayLateLimit { get; init; } = 120;
    /// <summary>Punches closer together than this many minutes count once.</summary>
    public int IgnoreRepeatsWithin { get; init; }
    /// <summary>Flexible: longest time from the first punch to an out.</summary>
    public int FlexibleOutLimit { get; init; } = 960;
    /// <summary>Flexible: longest time from the first punch to coming back in.</summary>
    public int FlexibleInLimit { get; init; } = 720;
    /// <summary>Fixed night shifts: how long after the end an out still belongs to the evening before.</summary>
    public int NightOutLimit { get; init; } = 240;
    /// <summary>Leaving before the shift began gives negative hours. Off shows 0 instead.</summary>
    public bool AllowNegativeHours { get; init; }
}

/// <summary>What was decided for a date before anybody punched. A shift here comes from the roster and beats the person's own.</summary>
/// <param name="PaidLeave">The part of <paramref name="LeaveDays"/> that is paid.</param>
public sealed record DayPlan(int? ShiftId, bool IsRest, bool IsHoliday, decimal LeaveDays = 0, decimal PaidLeave = 0, bool OnDuty = false);

/// <summary>One person, one attendance day. A night shift belongs to the day it started.</summary>
public sealed class DayResult(DateOnly date, DayPlan plan)
{
    public DateOnly Date { get; } = date;
    public DayPlan Plan { get; } = plan;
    public List<DateTime> Punches { get; } = [];

    /// <summary>Shift that was worked. Empty while there is no punch.</summary>
    public int? ShiftId { get; internal set; }
    public DateTime? In { get; internal set; }
    /// <summary>Last punch that closed an in.</summary>
    public DateTime? Out { get; internal set; }
    public DateTime? LastPunch { get; internal set; }
    public int LateMinutes { get; internal set; }
    public int EarlyMinutes { get; internal set; }
    public int MinutesBefore { get; internal set; }
    public int MinutesAfter { get; internal set; }
    /// <summary>Unknown (null) until there is an out.</summary>
    public int? WorkMinutes { get; internal set; }
    public int OvertimeMinutes { get; internal set; }
    public DayCode Code { get; internal set; }
    /// <summary>Part of the day that is paid.</summary>
    public decimal Pay { get; internal set; }

    public bool IsOpen => Punches.Count % 2 == 1;
}
