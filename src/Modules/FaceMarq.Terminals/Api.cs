namespace FaceMarq.Terminals.Api;

public sealed record ServerAddress(string Address, string Name);
public sealed record LinkInfo(bool Enabled, int Port, int UdpPort, bool HasPassword, IReadOnlyList<ServerAddress> Addresses);
public sealed record TerminalRow(int Id, string Serial, string Name, string? Model, TerminalFamily Family, TerminalMode Mode, int UnitId, string Unit, bool Own, TerminalState State, DateTimeOffset? LastSeen, DateTime? LastPunchAt, int PunchesToday,
    int People, int NoFace, int Missing, int Extra, int OpenJobs, int FailedJobs, int? ClockOffset, string? Contact, string? ContactPhone, DateTimeOffset? RetiredAt);
public sealed record UnknownRow(string Serial, TerminalFamily Family, string? Address, DateTimeOffset FirstSeen, DateTimeOffset LastSeen);
public enum CallKind { Connected, NotInstalled, Retired, Double, NoNumber, Silent, Unreadable }
public sealed record CallRow(CallKind Kind, string Address, string? Serial, string? Name, string? Began, DateTimeOffset At, int Times);
/// <param name="Since">When listening began; earlier calls are not known.</param>
/// <param name="Problems">Why FaceMarQ cannot hear devices.</param>
public sealed record CallsNow(DateTimeOffset Since, IReadOnlyList<string> Problems, IReadOnlyList<CallRow> Calls);
public sealed record TerminalList(IReadOnlyList<TerminalRow> Terminals, IReadOnlyList<UnknownRow> Unknown, LinkInfo Link);
public sealed record UnitRef(int Id, string Name);
public sealed record TerminalMemory(DateTimeOffset? ReadAt, string? Firmware, int? Faces, int? FaceLimit, int? Records, int? RecordLimit, int? Managers, int? Strangers);
public sealed record RemovalQuestion(int People, bool Fresh, IReadOnlyList<string> Names, IReadOnlyList<int> Employees);
public sealed record TerminalDetail(TerminalRow Terminal, string? Address, DateTimeOffset CreatedAt, DateTimeOffset? LinkedAt, int? ContactId, IReadOnlyList<UnitRef> AlsoUnits, IReadOnlyList<string> SharedWith, TerminalMemory Memory, RemovalQuestion? Removals, int FacesToFetch, int WaitingPunches);
public sealed record ContactChoice(int Id, string Name, string? Phone);

public sealed record TerminalInput(string? Name, int? UnitId, int? ContactId, TerminalMode Mode, string? Model, int[] AlsoUnits);
public sealed record InstallInput(string? Serial, TerminalFamily Family, string? Name, int? UnitId, int? ContactId, TerminalMode Mode, string? Model, int[] AlsoUnits);
public sealed record SerialInput(string? Serial);
public sealed record ReplaceInput(string? Serial, TerminalFamily Family, string? Model);

/// <summary>Where one person stands on one terminal.</summary>
public enum PlaceOnTerminal { Ready, NoFace, Waiting, Missing, Extra, Removing, Failed, LeftOut }
public sealed record TerminalPersonRow(int EmployeeId, string Name, string EmpNo, long? DeviceNo, string Unit, string? Department, Guid? PhotoId, PlaceOnTerminal Place, bool HasFace, bool FaceReady, bool Guest, string? Problem);
public sealed record TerminalPeoplePage(IReadOnlyList<TerminalPersonRow> Rows, int Total, IReadOnlyDictionary<string, int> Counts);
public sealed record PeopleInput(int[] Employees);

public sealed record TerminalPunchRow(long Id, int EmployeeId, string Name, string EmpNo, Guid? PersonPhotoId, DateTime At, Direction Direction, Guid? PhotoId, DateTimeOffset ReceivedAt);

public sealed record TerminalJobRow(long Id, int TerminalId, string Terminal, JobKind Kind, JobState State, int? EmployeeId, string? Person, string? EmpNo, Guid? PhotoId, long? DeviceNo, DateTime? StartAt, DateTime? EndAt, int Attempts, string? Result, string? By,
    DateTimeOffset CreatedAt, DateTimeOffset? SentAt, DateTimeOffset? FinishedAt, DateTimeOffset? NextTry);
public sealed record TerminalJobsPage(IReadOnlyList<TerminalJobRow> Rows, int Total, int Open, int Failed);
public sealed record JobInput(JobKind Kind, DateTime? From, DateTime? To, bool All);
public sealed record JobsInput(long[] Jobs);
public sealed record Changed(int Count);

public enum SendWhat { Automatic, NameOnly, Remove }
public sealed record SendPersonRow(int Id, string Name, string EmpNo, long? DeviceNo, string Unit, string? Department, Guid? PhotoId, bool FaFace, bool VfFace, int On, int WithFace, int Waiting);
public sealed record SendInput(int[] Employees, int[] Terminals, SendWhat What);
public sealed record SendResult(int Jobs, int People, int Terminals, int WithoutNumber, int WithoutFace);

public sealed record SharingRow(int Id, string Name, IReadOnlyList<UnitRef> Units, int HiddenUnits, int People, int Terminals);
public sealed record SharingInput(string? Name, int[] Units);
