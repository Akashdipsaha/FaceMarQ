namespace FaceMarq.Time.Api;

public enum RegisterState { All, Present, AtWork, Absent, Late, LeftEarly, SinglePunch, Overtime, DayOff, OnLeave, Corrected }
public enum MusterView { Symbol, Shift, InOut, Hours, Overtime, LateEarly }
public enum PunchChangeKind { Add, Move, Remove, PutBack }
public enum FillMode { Times, FromShift }

public sealed record Counted(int Count);

/* days */
public sealed record PunchMark(DateTime At, Direction Direction, bool Manual);
public sealed record DayRow(int EmployeeId, DateOnly Date, string? Shift, int? ShiftStart, int? ShiftEnd, bool Timed, DateTime? FirstIn, DateTime? LastOut, DateTime? LastPunch, IReadOnlyList<PunchMark> Punches,
    int LateMinutes, int EarlyMinutes, bool Excused, int? WorkMinutes, int OvertimeMinutes, decimal Pay, string Symbol, DayCode Code, bool IsRest, bool IsHoliday, string? Leave, decimal LeaveDays, bool Corrected, bool AtWork);
public sealed record DayTotals(decimal Worked, int Single, decimal Absent, int WeeklyOff, int Holiday, decimal Leave, int Duty, int Late, int Early, int WorkMinutes, int OvertimeMinutes, decimal Paid);
public sealed record RegisterRow(int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, string? Department, DayRow Day);
public sealed record StateCount(RegisterState State, int Count);
/// <summary>Minutes after midnight, in whole hours.</summary>
public sealed record HourSpan(int From, int To);
public sealed record RegisterPage(IReadOnlyList<RegisterRow> Rows, int Total, IReadOnlyList<StateCount> Counts, IReadOnlyList<string> ClosedFor, HourSpan Hours);

public sealed record PersonHead(int Id, string Name, string EmpNo, Guid? PhotoId, string Unit, string? Department, string? Designation);
public sealed record ShiftInfo(int Id, string Code, string Name, int StartsAt, int EndsAt, int? LateAfter, int? LateFrom, int? EarlyBefore);
public sealed record RuleInfo(ShiftMode Mode, string? AutoGroup, HoursMode Hours, bool LateApplies, bool OvertimeApplies, bool OnePunchIsEnough, bool EarlyArrivalCounts);
public sealed record PunchRow(long Id, DateTime At, Direction Direction, PunchState State, PunchSource Source, string? Terminal, VerifiedBy Verified, float? Score, Guid? PhotoId, string? Note, string? By, DateTimeOffset ReceivedAt, DateTime? MovedTo);
public sealed record CorrectionRow(long Id, DateOnly Date, CorrectionAction Action, DateTime? OldAt, DateTime? NewAt, string Reason, string? By, DateTimeOffset CreatedAt, int? RequestId);
public sealed record AllowanceRow(int RequestId, RequestKind Kind, string? LeaveType, decimal LeaveDays, bool OnDuty, bool Excused, string Reason);
public sealed record DayDetail(PersonHead Person, DateOnly Date, DayRow? Day, ShiftInfo? Shift, RuleInfo? Rule, bool OnRoster, string? Holiday, IReadOnlyList<PunchRow> Punches, IReadOnlyList<CorrectionRow> Corrections, IReadOnlyList<AllowanceRow> Allowances, bool Closed);
public sealed record Neighbour(int Id, string Name);
public sealed record PersonMonth(PersonHead Person, IReadOnlyList<DayRow> Days, DayTotals Totals, IReadOnlyList<CorrectionRow> Corrections, Neighbour? Before, Neighbour? After, bool Closed);

public sealed record MusterRow(int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, string? Department, string?[] Symbols, string?[]? Values, IReadOnlyList<int> Corrected, DayTotals Totals);
public sealed record DayTotal(DateOnly Date, int Present, int Absent, int People);
public sealed record MusterPage(IReadOnlyList<MusterRow> Rows, int Total, IReadOnlyList<DayTotal> Days, IReadOnlyList<string> ClosedFor);

/* corrections */
public sealed record PunchChange(PunchChangeKind Action, long? PunchId, DateTime? At);
public sealed record CorrectionInput(int EmployeeId, DateOnly Date, IReadOnlyList<PunchChange> Changes, string? Reason, bool Preview);
public sealed record DayFigures(DateOnly Date, string? Shift, DateTime? FirstIn, DateTime? LastPunch, int Punches, int? WorkMinutes, int LateMinutes, int EarlyMinutes, int OvertimeMinutes, string Symbol, decimal Pay);
public sealed record DayChange(DateOnly Date, DayFigures? Before, DayFigures? After);
public sealed record CorrectionResult(IReadOnlyList<DayChange> Days);
public sealed record BulkDay(int EmployeeId, DateOnly Date);
/// <summary>Times are minutes after midnight of each day; more than 1440 is the next morning.</summary>
public sealed record BulkCorrectionInput(IReadOnlyList<BulkDay> Days, FillMode Mode, int? InAt, int? OutAt, string? Reason, bool Preview);
public sealed record BulkResultRow(int EmployeeId, string Name, string EmpNo, DateOnly Date, IReadOnlyList<DateTime> Added, string? Before, string? After, string? Problem);
public sealed record BulkCorrectionResult(IReadOnlyList<BulkResultRow> Rows, int Changed);

/* exceptions */
public sealed record ExceptionCounts(int Issues, int Waiting, int Single);
public sealed record PersonHint(int Id, string Name, string EmpNo);
public sealed record IssueRow(long Id, DateTime At, IssueKind Kind, IssueState State, long? DeviceNo, string? Name, string? Terminal, string? Unit, int? EmployeeId, string? Employee, string? EmpNo, Guid? PhotoId, string? Note, PersonHint? Hint, int SameNumber, string? HandledBy, DateTimeOffset? HandledAt);
public sealed record AcceptInput(long[] Ids, int? EmployeeId, DateTime? At, string? Reason, bool SameNumber);
public sealed record IgnoreInput(long[] Ids, string? Reason, bool SameNumber);
public sealed record WaitingRow(long Id, int EmployeeId, string Name, string EmpNo, string Unit, DateTime At, PunchSource Source, Guid? PhotoId, float? Score, string? Note, int? Metres, int? Allowed);
public sealed record DecideInput(long[] Ids, bool Accept, string? Note);
public sealed record AwayRow(int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, string? Department, string? Phone, DateOnly? LastDay, int Days);

/* roster */
public sealed record RosterMark(int Day, int? ShiftId, bool IsRest);
public sealed record RosterLeave(int Day, string Code);
/// <param name="Shifts">The usual shift of each day, without the roster.</param>
/// <param name="Flags">Per day: 1 weekly off, 2 holiday, 4 closed month, 8 automatic shift, 16 not employed.</param>
/// <param name="Set">Days the roster decides.</param>
public sealed record RosterRow(int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, string? Department, int?[] Shifts, int[] Flags, IReadOnlyList<RosterMark> Set, IReadOnlyList<RosterLeave> Leave);
public sealed record RosterChange(int EmployeeId, DateOnly Date, int? ShiftId, bool IsRest, bool Clear);
public sealed record RosterInput(IReadOnlyList<RosterChange> Changes);
public sealed record RosterSaved(int Days, int People, int? TaskId);
public sealed record RosterCopy(int[] People, DateOnly Week, int Weeks);
public sealed record PatternStep(int? ShiftId, bool IsRest);
public sealed record RosterPattern(string? Name, IReadOnlyList<PatternStep> Steps, int EveryDays, bool KeepRest);
public sealed record RosterRotate(int[] People, RosterPattern Pattern, DateOnly From, DateOnly To, bool ContinueEach);
public sealed record RosterProposal(IReadOnlyList<RosterChange> Changes, int People, int Skipped, IReadOnlyList<string> Errors);

/* setup */
public sealed record SetupSaved(int Id, bool Recalculate);
public sealed record ShiftRow(int Id, string Code, string Name, int StartsAt, int EndsAt, int? LateAfter, int? LateFrom, int? EarlyBefore, bool Archived, int People, IReadOnlyList<string> Groups);
public sealed record ShiftInput(string? Code, string? Name, bool Timed, int? StartsAt, int? EndsAt, int? LateAfter, int? LateFrom, int? EarlyBefore, bool Archived);
public sealed record WindowRow(int From, int To, int ShiftId);
public sealed record OutLimitRow(int ShiftId, int Minutes);
public sealed record AutoGroupRow(int Id, string Name, int DefaultShiftId, IReadOnlyList<WindowRow> Windows, IReadOnlyList<OutLimitRow> OutLimits, int People);
public sealed record AutoGroupInput(string? Name, int DefaultShiftId, IReadOnlyList<WindowRow> Windows, IReadOnlyList<OutLimitRow> OutLimits);
public sealed record AutoTestInput(int At, int DefaultShiftId, IReadOnlyList<WindowRow> Windows, IReadOnlyList<OutLimitRow> OutLimits);
public sealed record AutoTestResult(int? ShiftId, bool InWindow, bool DayBefore, int LateMinutes, int? OutUntil);
public sealed record SlabRow(int From, int To, int Counts);
public sealed record OvertimeSetup(OvertimeBasis Basis, int Minimum, IReadOnlyList<SlabRow> Slabs);

public sealed record HolidayRow(int Id, string Name, DateOnly Date, IReadOnlyList<int> CalendarIds);
public sealed record HolidayInput(string? Name, DateOnly? Date, IReadOnlyList<int> CalendarIds);
public sealed record CalendarRow(int Id, string Name, bool Archived, int Holidays, int People, int Own);
public sealed record CalendarInput(string? Name, bool Archived, int? ReplaceWith);
public sealed record CalendarUnit(int Id, string Name, string Type, int? CalendarId, int People);
public sealed record UnitCalendar(int UnitId, int? CalendarId);
public sealed record HolidayYear(int Year, IReadOnlyList<CalendarRow> Calendars, IReadOnlyList<HolidayRow> Holidays, IReadOnlyList<CalendarUnit> Units, int PeopleWithout);
public sealed record HolidaySuggestion(string Name, DateOnly? Date, bool Fixed);

public sealed record SilentTerminal(string Name, DateTimeOffset? LastSeen);
public sealed record ClosingRow(int UnitId, string Unit, string Type, int People, int Requests, int Issues, int Waiting, int Single, IReadOnlyList<SilentTerminal> Silent, DateTimeOffset? ClosedAt, string? ClosedBy);
public sealed record ClosingMonth(DateOnly Month, bool Over, IReadOnlyList<ClosingRow> Units);
public sealed record CloseInput(int[] UnitIds, string Month, string? Note);
public sealed record ClosingEvent(DateTimeOffset At, string Action, string By, string? Reason);
public sealed record RecalculateInput(DateOnly From, DateOnly? To, int[]? UnitIds, int? ShiftId, int? AutoGroupId, int[]? CalendarIds);
public sealed record TaskStarted(int TaskId, int People);
