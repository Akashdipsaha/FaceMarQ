namespace FaceMarq.Today.Api;

/// <summary>Where a person stands on a day. Everybody is in exactly one of these.</summary>
public enum Group { Present, Away, Untracked, Holiday, Rest, NoData, Due, Absent }

/// <param name="Rate">Per cent of those who should have come. Null when nobody should have.</param>
/// <param name="Late">Late, left early, one punch and at work are parts of <paramref name="Present"/>.</param>
public sealed record Tally(int People, int Present, int Away, int Untracked, int Holiday, int Rest, int NoData, int Due, int Absent, int Late, int LeftEarly, int OnePunch, int AtWork, decimal? Rate);
public sealed record PlaceTally(int? Id, string Name, Tally Tally);
/// <param name="AsOf">Wall clock of the company when the figures were read.</param>
/// <param name="Running">The day is still going on.</param>
public sealed record DayBoard(DateOnly Date, DateTime AsOf, bool Running, Tally Total, IReadOnlyList<PlaceTally> Units, IReadOnlyList<PlaceTally> Departments);

public sealed record ShiftFlow(string Code, int StartsAt, int EndsAt, int Expected, int Present);
/// <summary>People by quarter hour of the day.</summary>
public sealed record DayCourse(IReadOnlyList<int> Arrivals, IReadOnlyList<int> Departures, IReadOnlyList<int> Due, IReadOnlyList<ShiftFlow> Shifts);

/// <param name="Before">The same weekday one week earlier.</param>
public sealed record TrendDay(DateOnly Date, int Present, int Absent, decimal? Rate, int? PresentBefore, decimal? RateBefore);

/// <param name="Detail">Why somebody is in this group: the last punch, the leave, the silent terminal.</param>
public sealed record GroupPerson(int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, string? Department, string? Shift, DateTime? FirstIn, string? Detail);
public sealed record LatePerson(int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, string? Department, string? Shift, DateTime? FirstIn, int LateMinutes);

public sealed record InsidePerson(int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string? Department, string? Phone, int UnitId, string Unit, string? Terminal, DateTime Since);
/// <param name="Complete">False when the user only sees some units, so others may be inside as well.</param>
public sealed record InsideNow(DateTime AsOf, int Count, bool Complete, IReadOnlyList<PlaceCount> Units);
public sealed record PlaceCount(int Id, string Name, int Count);
public sealed record InsideList(DateTime AsOf, bool Complete, IReadOnlyList<InsidePerson> People);

/// <param name="Refused">Why it did not count. Null for punches that did.</param>
public sealed record LivePunch(string Key, DateTime At, int? EmployeeId, string? Name, string? EmpNo, Guid? PhotoId, string? Unit, string? Department, string? Terminal, FaceMarq.Data.Direction Direction, int LateMinutes, FaceMarq.Data.IssueKind? Refused);
public sealed record LivePage(DateTime AsOf, int Arrived, int Inside, IReadOnlyList<LivePunch> Rows);

public sealed record SilentTerminal(int Id, string Name, string Unit, DateTime? LastSeen, int People, string? Contact, string? Phone);
public sealed record TerminalWatch(int Total, int Online, IReadOnlyList<SilentTerminal> Silent);

public enum TodoKind { Requests, Unknown, PhonePunches, MissingPunch, NewTerminal, FailedJobs }
public sealed record Todo(TodoKind Kind, int Count, DateTime? Since);

public sealed record Occasion(int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, DateOnly Date, bool Birthday, int Years);
public sealed record EndingDocument(int Id, int EmployeeId, string Name, string EmpNo, Guid? PhotoId, string Unit, FaceMarq.Data.DocumentKind Kind, DateOnly ValidUntil);
/// <param name="People">How many people have a document that ends or has ended; the list shows the first few.</param>
public sealed record EndingDocuments(int People, IReadOnlyList<EndingDocument> Rows);
