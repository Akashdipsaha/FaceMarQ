namespace FaceMarq.Data;

public enum TerminalFamily
{
    /// <summary>Hanvon FaceID and FaceGo models that speak text: FT200W, F710X and relatives.</summary>
    Fa,
    /// <summary>Hanvon models that speak JSON: VF100X and relatives.</summary>
    Vf,
    /// <summary>A tablet, phone or PC running the FaceMarq terminal page.</summary>
    Kiosk,
}

/// <summary>What a punch on this terminal means.</summary>
public enum TerminalMode { Automatic, In, Out }

public sealed class Terminal : IAudited
{
    public int Id { get; set; }
    [MaxLength(60)] public required string Serial { get; set; }
    [MaxLength(120)] public required string Name { get; set; }
    [MaxLength(60)] public string? Model { get; set; }
    public TerminalFamily Family { get; set; }
    public TerminalMode Mode { get; set; }
    public int UnitId { get; set; }
    public Unit? Unit { get; set; }
    public int? ContactId { get; set; }
    public Contact? Contact { get; set; }
    /// <summary>Stops counting and alerting, keeps the history.</summary>
    public DateTimeOffset? RetiredAt { get; set; }
    public DateTimeOffset? LastSeen { get; set; }
    public DateTime? LastPunchAt { get; set; }
    [MaxLength(60)] public string? Address { get; set; }
    /// <summary>Kiosk only: hash of the key the paired browser holds.</summary>
    [MaxLength(64)] public string? KeyHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    string IAudited.Title => $"terminal {Name}";
}

public enum OnTerminal { Wanted, Present, Removing, Failed }

/// <summary>Which people a terminal should know.</summary>
public sealed class TerminalPerson
{
    public int TerminalId { get; set; }
    public Terminal? Terminal { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public OnTerminal State { get; set; }
    public bool HasFace { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public enum JobKind
{
    /// <summary>Name and number without a face ("Data Validation").</summary>
    SendPerson,
    /// <summary>Name, number and face ("Face Validation").</summary>
    SendFace,
    RemovePerson,
    /// <summary>Ask the terminal to take a new face of someone.</summary>
    Enrol,
    /// <summary>Fetch the face stored on the terminal ("Get Template").</summary>
    FetchFace,
    /// <summary>Read punches again for a period ("Memory Dump").</summary>
    ReadPunches,
    RemoveManagers,
    SetClock,
    ReadInfo,
}

public enum JobState { Waiting, Sent, Done, Failed, Cancelled }

/// <summary>Something a terminal has to do the next time it calls in.</summary>
public sealed class TerminalJob
{
    public long Id { get; set; }
    public int TerminalId { get; set; }
    public Terminal? Terminal { get; set; }
    public JobKind Kind { get; set; }
    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public long? DeviceNo { get; set; }
    public DateTime? StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public JobState State { get; set; }
    public int Attempts { get; set; }
    [MaxLength(500)] public string? Result { get; set; }
    public int? CreatedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

/// <summary>A terminal that called in but was never installed here.</summary>
public sealed class UnknownTerminal
{
    [MaxLength(60)] public required string Serial { get; set; }
    public TerminalFamily Family { get; set; }
    [MaxLength(60)] public string? Address { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }
}

/// <summary>Units that share faces: someone enrolled in one is sent to the terminals of all ("Auto Download OU Group").</summary>
public sealed class SharingGroup : IAudited
{
    public int Id { get; set; }
    [MaxLength(100)] public required string Name { get; set; }
    public List<Unit> Units { get; set; } = [];
    string IAudited.Title => $"sharing group {Name}";
}
