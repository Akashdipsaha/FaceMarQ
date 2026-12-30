namespace FaceMarq.People.Api;

public sealed record PersonRow(int Id, string EmpNo, long? DeviceNo, string? CardNo, string Name, Guid? PhotoId, int UnitId, string Unit, string? Department, string? Designation, string? Grade, string? Batch, string? Category,
    Gender? Gender, DateOnly? BirthDate, DateOnly? JoinDate, string? Phone, string? Email, bool MayPunchByPhone, EmployeeState State, DateOnly? LeftOn, LeavingReason? LeftReason, DateOnly? BlockedFrom, DateOnly? BlockedUntil, bool HasFace, DateTime? LastPunch,
    PersonRule? Rule, DateOnly? MovesOn, string? MovesTo, DocumentKind? NextDocument, DateOnly? NextDocumentUntil);
public sealed record PeopleSummary(int Active, int NoFace, int NeverPunched, int NotSeen, int NotSeenDays, int Documents, int DocumentDays, int Blocked, int Joined, int Left);

public sealed record PersonRule(DateOnly Since, ShiftMode Mode, int? ShiftId, string? ShiftCode, string? ShiftName, int? StartsAt, int? EndsAt, int? AutoGroupId, string? AutoGroup, string Rest, int? HolidayGroupId, string? HolidayGroup,
    HoursMode Hours, bool LateApplies, bool OvertimeApplies, bool OnePunchIsEnough, bool EarlyArrivalCounts);
/// <param name="Replaces">The entry that is being changed, when its date changes too.</param>
public sealed record RuleInput(DateOnly? Since, ShiftMode Mode, int? ShiftId, int? AutoGroupId, string? Rest, int? HolidayGroupId, HoursMode Hours, bool LateApplies, bool OvertimeApplies, bool OnePunchIsEnough, bool EarlyArrivalCounts, DateOnly? Replaces);

/// <param name="Filled">Names of the private fields that hold something. Null when the user may not know.</param>
public sealed record PersonDetail(PersonRow Row, int? DepartmentId, int? DesignationId, int? GradeId, int? BatchId, int? CategoryId, bool HasPin, string? BlockReason, string? LeftNote, string? UserName, int Documents, int Terminals, IReadOnlyList<string>? Filled, DateTimeOffset CreatedAt);
public sealed record PersonInput(string? EmpNo, long? DeviceNo, string? CardNo, string? Name, Gender? Gender, DateOnly? BirthDate, DateOnly? JoinDate, string? Email, string? Phone,
    int? DepartmentId, int? DesignationId, int? GradeId, int? BatchId, int? CategoryId, bool MayPunchByPhone);
/// <param name="Aadhaar">The full number when it is set or changed, empty to remove it, null to leave it.</param>
public sealed record PrivateInput(string? FatherName, string? Address, string? EmergencyContact, string? PfNo, string? EsiNo, string? Uan, string? PanNo, string? Aadhaar, string? MaritalStatus, string? BloodGroup);
public sealed record PrivateDetails(string? FatherName, string? Address, string? EmergencyContact, string? PfNo, string? EsiNo, string? Uan, string? PanNo, string? AadhaarLast4, string? MaritalStatus, string? BloodGroup);
public sealed record NewPersonInput(PersonInput Person, int? UnitId, RuleInput Rule, PrivateInput? Private, bool SendToTerminals);
public sealed record NumberSuggestion(string EmpNo, long DeviceNo, int Terminals);
public sealed record DuplicateInput(int? Id, string? EmpNo, long? DeviceNo, string? CardNo, string? Phone, string? Aadhaar, string? Name, DateOnly? BirthDate);
/// <param name="Stops">The person cannot be saved like this. Otherwise it is only worth a look.</param>
public sealed record Duplicate(string Field, string Message, bool Stops, int? PersonId);

public sealed record PersonDay(DateOnly Date, string Symbol, DayCode Code, bool IsRest, bool IsHoliday, string? Leave, decimal LeaveDays, string? Shift, DateTime? FirstIn, DateTime? LastOut, int LateMinutes, int EarlyMinutes, bool Excused, int? WorkMinutes, int OvertimeMinutes, bool Corrected);
public sealed record PersonPunch(DateTime At, Direction Direction, string? Terminal, PunchSource Source, VerifiedBy Verified, PunchState State);
public sealed record PersonMonth(IReadOnlyList<PersonDay> Days, decimal Paid, int Present, int Absent, int Late, int LateMinutes, int Early, int OnePunch, decimal Leave, int WorkMinutes, int OvertimeMinutes, IReadOnlyList<PersonPunch> LastPunches);

public sealed record PersonUnitRow(DateOnly Since, int UnitId, string Unit, string? Note, DateTimeOffset CreatedAt, string? By);
public sealed record LeavingRow(DateOnly LeftOn, LeavingReason Reason, string? Note, DateOnly? ReturnedOn);
public sealed record PersonUnits(IReadOnlyList<PersonUnitRow> Units, IReadOnlyList<LeavingRow> Leavings);
public sealed record DocumentRow(int Id, DocumentKind Kind, string? Number, DateOnly? ValidFrom, DateOnly ValidUntil, string? Note, bool Replaced);
public sealed record DocumentInput(DocumentKind Kind, string? Number, DateOnly? ValidFrom, DateOnly? ValidUntil, string? Note);
public sealed record PersonTerminal(int TerminalId, string Terminal, string Unit, OnTerminal State, bool HasFace, bool Reachable, DateTimeOffset UpdatedAt, string? Waiting);
/// <param name="Values">Field, what it was, what it became. Private values are masked.</param>
public sealed record HistoryRow(long Id, DateTimeOffset At, string By, string Action, string What, IReadOnlyList<string[]> Values);
public sealed record PinInput(string? Pin);

public sealed record MoveInput(IReadOnlyList<int> Ids, int? UnitId, DateOnly? Since, string? Note);
/// <summary>What a transfer means for terminals and holidays, before it is made.</summary>
public sealed record MoveEffect(int Moving, IReadOnlyList<string> Joins, IReadOnlyList<string> Leaves, int WithoutStoredFace, bool CalendarChanges);
/// <param name="Set">Which of the fields to change; a field in it with no value is cleared.</param>
public sealed record GroupInput(IReadOnlyList<int> Ids, IReadOnlyList<string> Set, int? DepartmentId, int? DesignationId, int? GradeId, int? BatchId, int? CategoryId, bool? MayPunchByPhone);
public sealed record BulkRuleInput(IReadOnlyList<int> Ids, RuleInput Rule, bool KeepRest);
public sealed record BlockInput(IReadOnlyList<int> Ids, DateOnly? From, DateOnly? Until, string? Reason);
public sealed record LeaveInput(IReadOnlyList<int> Ids, DateOnly? LastDay, LeavingReason? Reason, string? Note);
public sealed record LeaveEffect(int Terminals, int Accounts, int Requests, int Roster, int PunchesAfter);
public sealed record ReturnInput(IReadOnlyList<int> Ids, DateOnly? On);
public sealed record IdsInput(IReadOnlyList<int> Ids);
/// <param name="TaskId">Set when the days are still being worked out in the background.</param>
public sealed record PeopleChanged(int People, int Skipped, int? TaskId);

public sealed record ImportField(string Key, string Label, string Group, string Help, bool Needed);
public sealed record ImportColumn(string Heading, string? Field, string? Sample);
public sealed record ImportNew(string Field, string Name, int People, bool Allowed);
/// <param name="Action">Add, Update, Same or Wrong.</param>
/// <param name="Errors">Field to message. An empty field name is about the whole row.</param>
public sealed record ImportRow(int Row, string Action, string? EmpNo, string? Name, IReadOnlyDictionary<string, string> Cells, IReadOnlyDictionary<string, string> Errors, IReadOnlyList<string> Changes);
public sealed record ImportCheck(IReadOnlyList<ImportColumn> Columns, int Rows, int Adds, int Updates, int Same, int Wrong, IReadOnlyList<ImportNew> NewValues, IReadOnlyList<ImportRow> Preview);
/// <param name="Mode">Both, Add or Update.</param>
/// <param name="Columns">Heading to field. Null lets FaceMarq match them.</param>
/// <param name="DefaultRule">For new people whose row names no shift: flexible, s and a shift, or g and a group.</param>
/// <param name="Create">List entries to add, written as field|name.</param>
public sealed record ImportOptions(string Mode, IReadOnlyDictionary<string, string?>? Columns, string DefaultRule, IReadOnlyList<string> Create, bool SkipWrong, bool SendToTerminals);
public sealed record TaskStarted(int TaskId);

/// <param name="Detail">Leaving reason, the unit before, or years completed.</param>
public sealed record ChangeRow(int PersonId, string EmpNo, string Name, Guid? PhotoId, string Unit, string? Department, string? Designation, DateOnly Date, string? Detail, string? Note);
public sealed record MonthTurn(DateOnly Month, int Joined, int Left);
public sealed record ChangesSummary(int Joined, int Left, int Moved, int Birthdays, int Anniversaries, int Retiring, int Active, IReadOnlyList<MonthTurn> Months);
