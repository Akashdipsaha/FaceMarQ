namespace FaceMarq.Requests.Api;

/* ---------------------------------------------------------------- asking */

/// <param name="InAt">Minutes after midnight of the first day. After midnight it is more than 1440.</param>
public sealed record RequestInput(RequestKind Kind, DateOnly? FirstDay, DateOnly? LastDay, bool HalfDay, int? LeaveTypeId, int? InAt, int? OutAt, int? ShiftId, string? Reason);
/// <summary>For somebody else. With <paramref name="Approve"/> it counts at once.</summary>
public sealed record RequestForInput(int EmployeeId, RequestInput Request, bool Approve);
/// <summary>What the request would mean, before it is sent.</summary>
public sealed record RequestCheck(decimal Days, int DaysOff, IReadOnlyList<YearBalance> Balances, IReadOnlyList<string> WaitsFor, IReadOnlyList<string> Notes);
/// <param name="After">What is left when everything that waits is approved too.</param>
public sealed record YearBalance(int Year, string YearName, decimal? Left, decimal Needed, decimal? After);

/* ---------------------------------------------------------------- inbox */

public enum InboxView { Mine, Open, Decided }
public enum Decision { Approve, Reject, SendBack, Revoke, Keep }

/// <param name="Context">What helps to decide without opening the request.</param>
public sealed record RequestRow(int Id, RequestKind Kind, RequestState State, bool CancelAsked, int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, string? Department, DateOnly FirstDay, DateOnly LastDay, bool HalfDay,
    decimal Days, string? LeaveCode, string? LeaveType, DateTime? InAt, DateTime? OutAt, string? Shift, string Reason, DateTimeOffset CreatedAt, DateTimeOffset Since, IReadOnlyList<string> WaitsFor, bool MayDecide, bool Own, RowContext Context, string? DecidedBy, string? LastNote);
public sealed record RowContext(IReadOnlyList<DateTime> Punches, string? ShiftCode, int? ShiftStart, int? ShiftEnd, int Late, int Early, decimal? LeftAfter, int Away);
public sealed record KindCount(RequestKind Kind, int Count);
public sealed record InboxPage(IReadOnlyList<RequestRow> Rows, int Total, int Mine, int Open, IReadOnlyList<KindCount> Kinds);

public sealed record RequestStepRow(string Action, string? By, string? Note, DateTimeOffset At);
public sealed record LevelRow(int Level, IReadOnlyList<string> Names, bool Done, bool Now);
/// <param name="Counts">False for days off that the request leaves alone.</param>
public sealed record RequestDay(DateOnly Date, string? Symbol, bool IsRest, string? Holiday, bool Counts, string? Shift, int? ShiftStart, int? ShiftEnd, IReadOnlyList<DateTime> Punches, int Late, int Early, int? Work);
public sealed record AwayPerson(string Name, DateOnly FirstDay, DateOnly LastDay, string What, bool Waiting);
/// <param name="PassesTo">Who decides next when it is approved now. Empty when the approval is final.</param>
public sealed record RequestDetail(RequestRow Row, IReadOnlyList<LevelRow> Levels, IReadOnlyList<RequestStepRow> Steps, IReadOnlyList<RequestDay> Days, IReadOnlyList<YearBalance> Balances, IReadOnlyList<AwayPerson> Away, int Colleagues,
    bool Closed, bool MayRevoke, IReadOnlyList<string> PassesTo, IReadOnlyList<string> Notes);
public sealed record DecideRequests(IReadOnlyList<int> Ids, Decision Decision, string? Note);
public sealed record DecisionProblem(int Id, string Name, string Problem);
/// <param name="PassedOn">Approved, but somebody else has to approve as well.</param>
public sealed record DecisionResult(int Done, int PassedOn, IReadOnlyList<DecisionProblem> Problems);

/* ---------------------------------------------------------------- leave */

public sealed record AwayBar(int RequestId, RequestKind Kind, DateOnly FirstDay, DateOnly LastDay, bool HalfDay, string Code, string What, bool Waiting);
public sealed record AwayLine(int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, string? Department, IReadOnlyList<AwayBar> Bars);
public sealed record AwayHoliday(DateOnly Date, string Name);
/// <param name="Counts">People away on each day of the month, over all rows and not only this page.</param>
public sealed record AwayMonth(DateOnly Month, IReadOnlyList<AwayLine> Rows, int Total, IReadOnlyList<int> Counts, IReadOnlyList<AwayHoliday> Holidays);

public sealed record LeaveTypeHead(int Id, string Code, string Name, bool Kept);
public sealed record LeaveFigure(int TypeId, decimal? Given, decimal Taken, decimal Waiting, decimal? Left);
public sealed record BalanceRow(int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, string? Department, IReadOnlyList<LeaveFigure> Figures);
public sealed record LeaveYearChoice(int Year, string Name);
public sealed record BalancePage(int Year, IReadOnlyList<LeaveYearChoice> Years, IReadOnlyList<LeaveTypeHead> Types, IReadOnlyList<BalanceRow> Rows, int Total);
public sealed record GrantRow(int Id, int TypeId, string Code, decimal Days, string? Note);
public sealed record TakenRow(int RequestId, string Code, DateOnly FirstDay, DateOnly LastDay, decimal Days, bool Waiting, string Reason);
public sealed record LeaveLedger(int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, int Year, string YearName, IReadOnlyList<LeaveTypeHead> Types, IReadOnlyList<LeaveFigure> Figures, IReadOnlyList<YearlyRow> Yearly, IReadOnlyList<GrantRow> Grants, IReadOnlyList<TakenRow> Taken);
/// <summary>The days somebody gets every year without a grant.</summary>
public sealed record YearlyRow(int TypeId, string Code, decimal Days);
/// <param name="Days">Negative takes days away, such as when they are paid out.</param>
public sealed record GrantInput(IReadOnlyList<int> EmployeeIds, int? LeaveTypeId, int Year, decimal? Days, string? Note);
public sealed record CarryInput(int FromYear, int? LeaveTypeId, decimal? AtMost, IReadOnlyList<int>? UnitIds, bool Preview);
/// <param name="Capped">People who had more left than may be carried over.</param>
/// <param name="Already">People whose days were carried over before. They are left alone.</param>
public sealed record CarryResult(int People, decimal Days, int Capped, int Already);
public sealed record BalanceImportRow(int Line, string EmpNo, string? Name, IReadOnlyList<BalanceImportValue> Values, string? Problem);
public sealed record BalanceImportValue(string Code, decimal? Before, decimal After);
public sealed record BalanceImport(IReadOnlyList<BalanceImportRow> Rows, int Good, int Bad, int Unchanged, bool Saved);

/* ---------------------------------------------------------------- setup */

public sealed record LeaveTypeRow(int Id, string Code, string Name, bool Paid, decimal? DaysPerYear, bool Archived, int Requests);
/// <param name="PaidFrom">Needed when <paramref name="Paid"/> changes for a kind that was taken before: open months are worked out again from here.</param>
public sealed record LeaveTypeInput(string? Code, string? Name, bool Paid, decimal? DaysPerYear, bool Archived, DateOnly? PaidFrom);
/// <summary>House rules for leave.</summary>
/// <param name="CountDaysOff">Weekly offs and holidays inside a leave use up leave days too.</param>
/// <param name="Overdraw">A leave may be longer than the balance.</param>
/// <param name="PartYear">Whoever joins during the year gets a part of the yearly days.</param>
/// <param name="YearStarts">Month in which the leave year begins.</param>
public sealed record LeaveRules(bool CountDaysOff = false, bool Overdraw = false, bool PartYear = false, int YearStarts = 1);

public sealed record DeciderUser(int Id, string Name, string Role, string? EmpNo, bool CanSignIn);
public sealed record DeciderLevel(int Level, IReadOnlyList<DeciderUser> Users);
/// <summary>All approver rules with the same reach.</summary>
public sealed record DeciderRule(int? EmployeeId, int? DepartmentId, int? UnitId, string Scope, string? Detail, int People, IReadOnlyList<DeciderLevel> Levels);
public sealed record DeciderRuleInput(int? EmployeeId, int? DepartmentId, int? UnitId, IReadOnlyList<IReadOnlyList<int>> Levels, bool IsNew);
public sealed record DeciderScope(int? EmployeeId, int? DepartmentId, int? UnitId);
public sealed record DeciderTest(string Name, string Unit, string? Department, DeciderRule? Rule, IReadOnlyList<string> Overruled, IReadOnlyList<string> AlsoMay, bool SkipsSelf);

/* ---------------------------------------------------------------- own pages */

public sealed record MyPunchMark(DateTime At, Direction Direction, PunchSource Source, bool Waiting);
/// <param name="Plan">For days that have not come yet: the shift that is planned.</param>
public sealed record MyDay(DateOnly Date, string? Symbol, string? Shift, int? ShiftStart, int? ShiftEnd, bool Timed, bool IsRest, string? Holiday, string? Leave, bool OnDuty, IReadOnlyList<MyPunchMark> Punches,
    int Late, int Early, bool Excused, int? Work, int Overtime, bool Corrected, bool AtWork, bool Employed);
public sealed record MyTotals(decimal Present, decimal Absent, decimal Leave, int Duty, int Off, int Late, int OnePunch, int WorkMinutes, int OvertimeMinutes, decimal Paid);
/// <param name="SoFar">Minutes at work until <paramref name="Now"/>; the page counts on from there.</param>
public sealed record MyToday(MyDay Day, int? SoFar, DateTime Now);
public sealed record MyMonth(DateOnly Month, string Name, bool MayPunch, bool Closed, MyToday Today, IReadOnlyList<MyDay> Days, MyTotals Totals, int ToDecide);

public sealed record MyRequest(int Id, RequestKind Kind, RequestState State, bool CancelAsked, DateOnly FirstDay, DateOnly LastDay, bool HalfDay, decimal Days, int? LeaveTypeId, string? LeaveType, DateTime? InAt, DateTime? OutAt, int? ShiftId, string? Shift,
    string Reason, DateTimeOffset CreatedAt, IReadOnlyList<string> WaitsFor, IReadOnlyList<RequestStepRow> Steps, bool MayWithdraw, bool MayAnswer, bool MayAskCancel);
public sealed record MyLeave(int TypeId, string Code, string Name, bool Paid, decimal? Given, decimal Taken, decimal Waiting, decimal? Left);
public sealed record MyRequestsPage(IReadOnlyList<MyRequest> Rows, int Total, IReadOnlyList<MyLeave> Leave, string YearName, int ToDecide);
public sealed record MyNote(string? Note);

public sealed record MyPunchState(bool May, bool Consent, string? Blocked, string Unit, bool HasArea, int? Radius, DateTime Now, DateOnly Day, IReadOnlyList<MyPunchMark> Punches);
public sealed record MyPunchDone(bool Counted, DateTime At, string? Why);

public sealed record MyDetails(string Name, string EmpNo, Guid? PhotoId, string Unit, string? Department, string? Designation, string? Grade, string? Category, DateOnly? JoinDate, DateOnly? BirthDate, string? Phone, string? Email,
    string? FatherName, string? Address, string? EmergencyContact, string? PfNo, string? EsiNo, string? Uan, string? PanNo, string? AadhaarLast4, string? BloodGroup);
/// <param name="Text">What was, or would be, agreed to.</param>
public sealed record MyConsent(bool Given, DateTimeOffset? Since, DateTimeOffset? WithdrawnAt, string Version, IReadOnlyList<string> Text, bool HasFace);
public sealed record MySession(string Id, string Device, string? Address, DateTimeOffset CreatedAt, DateTimeOffset LastSeen, bool This);
public sealed record MyProfile(string UserName, string Role, MyDetails? Details, MyConsent? Consent, IReadOnlyList<MySession> Sessions, int PasswordLength);
public sealed record MyConsentInput(bool Given);
public sealed record EndSessions(string? Id);
