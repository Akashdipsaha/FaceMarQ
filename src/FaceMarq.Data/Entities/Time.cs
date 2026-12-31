using FaceMarq.Core.Attendance;

namespace FaceMarq.Data;

/// <summary>Clock values are minutes after midnight.</summary>
public sealed class Shift : IAudited
{
    public int Id { get; set; }
    [MaxLength(20)] public required string Code { get; set; }
    [MaxLength(100)] public required string Name { get; set; }
    public int StartsAt { get; set; }
    public int EndsAt { get; set; }
    public int? LateAfter { get; set; }
    public int? LateFrom { get; set; }
    /// <summary>Empty means the shift has no fixed times: nobody is late or early.</summary>
    public int? EarlyBefore { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public ShiftTimes ToTimes() => new(Id, Code, StartsAt, EndsAt, LateAfter, LateFrom, EarlyBefore);
    string IAudited.Title => $"shift {Code}";
}

public sealed class AutoGroup : IAudited
{
    public int Id { get; set; }
    [MaxLength(100)] public required string Name { get; set; }
    public int DefaultShiftId { get; set; }
    public Shift? DefaultShift { get; set; }
    public List<AutoWindow> Windows { get; set; } = [];
    public List<AutoShift> Shifts { get; set; } = [];
    public AutoShifts ToAutoShifts() => new(DefaultShiftId,
        [.. Windows.OrderBy(w => w.FromTime).Select(w => new ShiftWindow(w.FromTime, w.ToTime, w.ShiftId))],
        Shifts.ToDictionary(s => s.ShiftId, s => s.OutLimit));
    string IAudited.Title => $"automatic shifts {Name}";
}

public sealed class AutoWindow
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public int FromTime { get; set; }
    public int ToTime { get; set; }
    public int ShiftId { get; set; }
}

public sealed class AutoShift
{
    public int GroupId { get; set; }
    public int ShiftId { get; set; }
    /// <summary>Minutes after the end of the shift in which a punch still closes the day.</summary>
    public int OutLimit { get; set; }
}

/// <summary>What one person does on one date, when it differs from their rule.</summary>
public sealed class RosterDay
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateOnly Date { get; set; }
    public int? ShiftId { get; set; }
    public Shift? Shift { get; set; }
    public bool IsRest { get; set; }
}

/// <summary>A holiday calendar.</summary>
public sealed class HolidayGroup : IAudited
{
    public int Id { get; set; }
    [MaxLength(100)] public required string Name { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public List<Holiday> Holidays { get; set; } = [];
    string IAudited.Title => $"holiday calendar {Name}";
}

public sealed class Holiday : IAudited
{
    public int Id { get; set; }
    [MaxLength(120)] public required string Name { get; set; }
    public DateOnly Date { get; set; }
    public List<HolidayGroup> Groups { get; set; } = [];
    string IAudited.Title => $"holiday {Name} on {Date:yyyy-MM-dd}";
}

/// <summary>Rounds overtime: minutes in the range count as <see cref="Counts"/>.</summary>
public sealed class OvertimeRange : IAudited
{
    public int Id { get; set; }
    public int FromMinutes { get; set; }
    public int ToMinutes { get; set; }
    public int Counts { get; set; }
    string IAudited.Title => $"overtime slab {FromMinutes} to {ToMinutes}";
}

public enum PunchSource { Terminal, Kiosk, Phone, Manual, Import }
public enum PunchState { Counted, Waiting, Refused, Removed }
public enum Direction { None, In, Out }
public enum VerifiedBy { Unknown, Face, Card, Finger, Pin }

public sealed class Punch
{
    public long Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    /// <summary>Clock on the wall.</summary>
    public DateTime At { get; set; }
    /// <summary>The attendance day this counts for. After midnight it can be the day before.</summary>
    public DateOnly Day { get; set; }
    /// <summary>Worked out from the order of punches.</summary>
    public Direction Direction { get; set; }
    public int? TerminalId { get; set; }
    public Terminal? Terminal { get; set; }
    public PunchSource Source { get; set; }
    /// <summary>Key of the record where it came from.</summary>
    [MaxLength(100)] public string? SourceRef { get; set; }
    public VerifiedBy Verified { get; set; }
    public float? Score { get; set; }
    public Guid? PhotoId { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public PunchState State { get; set; }
    [MaxLength(500)] public string? Note { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public int? CreatedById { get; set; }
}

public enum IssueKind { UnknownNumber, NotRecognised, Blocked, Left, OutsideArea, WrongClock, MonthClosed }
public enum IssueState { Open, Accepted, Ignored }

/// <summary>A punch that could not be counted and waits for a decision ("Exceptional punches", "Access denied").</summary>
public sealed class PunchIssue
{
    public long Id { get; set; }
    public DateTime At { get; set; }
    public int? TerminalId { get; set; }
    public Terminal? Terminal { get; set; }
    public long? DeviceNo { get; set; }
    [MaxLength(200)] public string? Name { get; set; }
    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public IssueKind Kind { get; set; }
    public IssueState State { get; set; }
    public Guid? PhotoId { get; set; }
    [MaxLength(500)] public string? Note { get; set; }
    public int? HandledById { get; set; }
    public DateTimeOffset? HandledAt { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
}

public enum CorrectionAction { Added, Moved, Removed }

/// <summary>Who changed a punch, from what to what, and why. Never edited or deleted.</summary>
public sealed class Correction
{
    public long Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateOnly Date { get; set; }
    public CorrectionAction Action { get; set; }
    public long PunchId { get; set; }
    public DateTime? OldAt { get; set; }
    public DateTime? NewAt { get; set; }
    [MaxLength(500)] public required string Reason { get; set; }
    public int? RequestId { get; set; }
    public int? CreatedById { get; set; }
    public User? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>One person, one day. Rebuilt from the punches whenever something changes.</summary>
public sealed class Day
{
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>Unit on that day.</summary>
    public int UnitId { get; set; }
    public Unit? Unit { get; set; }
    public int? PlannedShiftId { get; set; }
    public Shift? PlannedShift { get; set; }
    public int? ShiftId { get; set; }
    public Shift? Shift { get; set; }
    public bool IsRest { get; set; }
    public bool IsHoliday { get; set; }
    public int? LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }
    public decimal LeaveDays { get; set; }
    public DateTime? FirstIn { get; set; }
    public DateTime? LastOut { get; set; }
    public DateTime? LastPunch { get; set; }
    public int Punches { get; set; }
    public int LateMinutes { get; set; }
    public int EarlyMinutes { get; set; }
    /// <summary>A late arrival or early exit that was approved. The minutes stay, but do not count against the person.</summary>
    public bool Excused { get; set; }
    public int BeforeMinutes { get; set; }
    public int AfterMinutes { get; set; }
    public int? WorkMinutes { get; set; }
    public int OvertimeMinutes { get; set; }
    public DayCode Code { get; set; }
    public decimal Pay { get; set; }
    /// <summary>Letters printed in registers: P, A, WO, HO, Lt and so on.</summary>
    [MaxLength(16)] public required string Symbol { get; set; }
    /// <summary>Somebody added, moved or removed a punch.</summary>
    public bool Corrected { get; set; }
}

public sealed class LeaveType : IAudited
{
    public int Id { get; set; }
    [MaxLength(6)] public required string Code { get; set; }
    [MaxLength(80)] public required string Name { get; set; }
    public bool Paid { get; set; } = true;
    /// <summary>Days given every year. Empty means no balance is kept.</summary>
    public decimal? DaysPerYear { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    string IAudited.Title => $"leave type {Code}";
}

/// <summary>Days added to or taken from someone's balance by hand: opening balance, extra grant, lapse.</summary>
public sealed class LeaveGrant : IAudited
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public int LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }
    public int Year { get; set; }
    public decimal Days { get; set; }
    [MaxLength(300)] public string? Note { get; set; }
    string IAudited.Title => $"leave balance of employee {EmployeeId}, {Year}";
}

public enum RequestKind { Leave, MissedPunch, LateOrEarly, Duty, ShiftChange }
public enum RequestState { Waiting, SentBack, Approved, Rejected, Withdrawn, Revoked }

/// <summary>Something an employee asks for: leave, a missed punch, an excuse, duty elsewhere, another shift.</summary>
public sealed class Request
{
    public int Id { get; set; }
    public RequestKind Kind { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateOnly FirstDay { get; set; }
    public DateOnly LastDay { get; set; }
    public bool HalfDay { get; set; }
    public int? LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }
    /// <summary>Missed punch: the times to add.</summary>
    public DateTime? InAt { get; set; }
    public DateTime? OutAt { get; set; }
    public int? ShiftId { get; set; }
    public Shift? Shift { get; set; }
    [MaxLength(1000)] public required string Reason { get; set; }
    public RequestState State { get; set; }
    public int Level { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public List<RequestStep> Steps { get; set; } = [];
}

public sealed class RequestStep
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int Level { get; set; }
    [MaxLength(20)] public required string Action { get; set; }
    public int? UserId { get; set; }
    public User? User { get; set; }
    [MaxLength(1000)] public string? Note { get; set; }
    public DateTimeOffset At { get; set; }
}

/// <summary>What an approved request does to one day.</summary>
public sealed class DayAllowance
{
    public int EmployeeId { get; set; }
    public DateOnly Date { get; set; }
    public int RequestId { get; set; }
    public int? LeaveTypeId { get; set; }
    public LeaveType? LeaveType { get; set; }
    public decimal LeaveDays { get; set; }
    public bool OnDuty { get; set; }
    public bool Excused { get; set; }
}

/// <summary>Who decides on requests. The most exact match wins: person, then department, then unit, then everybody.</summary>
public sealed class Approver : IAudited
{
    public int Id { get; set; }
    public int Level { get; set; } = 1;
    public int UserId { get; set; }
    public User? User { get; set; }
    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public int? DepartmentId { get; set; }
    public ListItem? Department { get; set; }
    public int? UnitId { get; set; }
    public Unit? Unit { get; set; }
    string IAudited.Title => $"approver rule {Id}";
}

/// <summary>A month that payroll has used. Nothing in it changes any more.</summary>
public sealed class MonthLock : IAudited
{
    public int Id { get; set; }
    public int UnitId { get; set; }
    public Unit? Unit { get; set; }
    /// <summary>First day of the month.</summary>
    public DateOnly Month { get; set; }
    public DateTimeOffset LockedAt { get; set; }
    public int? LockedById { get; set; }
    string IAudited.Title => $"month {Month:yyyy-MM} of unit {UnitId}";
}
