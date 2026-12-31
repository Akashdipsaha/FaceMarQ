using FaceMarq.Core.Attendance;

namespace FaceMarq.Data;

public enum EmployeeState { Active, Left }
public enum Gender { Male, Female, Other }
public enum LeavingReason { Retired, Resigned, Death, VoluntaryRetirement, ContractEnded, Inactive, ValidityOver }

public sealed class Employee : IAudited
{
    public int Id { get; set; }
    [MaxLength(40)] public required string EmpNo { get; set; }
    /// <summary>The number terminals know this person by.</summary>
    public long? DeviceNo { get; set; }
    [MaxLength(40)] public string? CardNo { get; set; }
    [MaxLength(200)] public required string Name { get; set; }
    public Gender? Gender { get; set; }
    public DateOnly? BirthDate { get; set; }
    public DateOnly? JoinDate { get; set; }
    [MaxLength(160)] public string? Email { get; set; }
    [MaxLength(30)] public string? Phone { get; set; }
    /// <summary>Unit today. Earlier ones are in <see cref="EmployeeUnit"/>.</summary>
    public int UnitId { get; set; }
    public Unit? Unit { get; set; }
    public int? DepartmentId { get; set; }
    public ListItem? Department { get; set; }
    public int? DesignationId { get; set; }
    public ListItem? Designation { get; set; }
    public int? GradeId { get; set; }
    public ListItem? Grade { get; set; }
    public int? BatchId { get; set; }
    public ListItem? Batch { get; set; }
    public int? CategoryId { get; set; }
    public ListItem? Category { get; set; }
    public bool MayPunchByPhone { get; set; }
    /// <summary>Hashed. Used on FaceMarq terminals when the face is not recognised.</summary>
    [MaxLength(200)] public string? PinHash { get; set; }
    public Guid? PhotoId { get; set; }
    public EmployeeState State { get; set; }
    public DateOnly? LeftOn { get; set; }
    public LeavingReason? LeftReason { get; set; }
    /// <summary>Punches between these dates are refused and terminals do not let the person in.</summary>
    public DateOnly? BlockedFrom { get; set; }
    public DateOnly? BlockedUntil { get; set; }
    [MaxLength(500)] public string? BlockReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public EmployeePrivate? Private { get; set; }
    public List<WorkRule> Rules { get; set; } = [];
    public List<EmployeeUnit> Units { get; set; } = [];
    public List<Face> Faces { get; set; } = [];
    string IAudited.Title => $"{EmpNo} · {Name}";
}

/// <summary>Identity and contact details that only some users may see. Encrypted in the database.</summary>
public sealed class EmployeePrivate : IAudited
{
    public int EmployeeId { get; set; }
    [Sealed] public string? FatherName { get; set; }
    [Sealed] public string? Address { get; set; }
    [Sealed] public string? EmergencyContact { get; set; }
    [Sealed] public string? PfNo { get; set; }
    [Sealed] public string? EsiNo { get; set; }
    [Sealed] public string? Uan { get; set; }
    [Sealed] public string? PanNo { get; set; }
    /// <summary>Only the last four digits are ever kept.</summary>
    [MaxLength(4)] public string? AadhaarLast4 { get; set; }
    /// <summary>Lets duplicates be found without storing the number.</summary>
    [MaxLength(64)] public string? AadhaarHash { get; set; }
    [MaxLength(20)] public string? MaritalStatus { get; set; }
    [MaxLength(10)] public string? BloodGroup { get; set; }
    string IAudited.Title => $"private details of employee {EmployeeId}";
}

/// <summary>How a person's days are worked out, from a date on. The latest one that has started applies.</summary>
public sealed class WorkRule : IAudited
{
    public int EmployeeId { get; set; }
    public DateOnly Since { get; set; }
    public ShiftMode Mode { get; set; } = ShiftMode.Fixed;
    public int? ShiftId { get; set; }
    public Shift? Shift { get; set; }
    public int? AutoGroupId { get; set; }
    public AutoGroup? AutoGroup { get; set; }
    /// <summary>Weekly offs, such as "7;2:6;4:6". See <see cref="RestDays"/>.</summary>
    [MaxLength(80)] public string Rest { get; set; } = "7";
    /// <summary>Empty means the calendar of the unit.</summary>
    public int? HolidayGroupId { get; set; }
    public HolidayGroup? HolidayGroup { get; set; }
    public HoursMode Hours { get; set; } = HoursMode.FirstInToLastOut;
    public bool LateApplies { get; set; } = true;
    public bool OvertimeApplies { get; set; }
    public bool OnePunchIsEnough { get; set; }
    public bool EarlyArrivalCounts { get; set; }
    string IAudited.Title => $"working rules of employee {EmployeeId} from {Since:yyyy-MM-dd}";
}

/// <summary>Where a person belonged, from a date on.</summary>
public sealed class EmployeeUnit
{
    public int EmployeeId { get; set; }
    public DateOnly Since { get; set; }
    public int UnitId { get; set; }
    public Unit? Unit { get; set; }
    [MaxLength(300)] public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int? CreatedById { get; set; }
}

/// <summary>One exit, and the return if there was one.</summary>
public sealed class Leaving
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DateOnly LeftOn { get; set; }
    public LeavingReason Reason { get; set; }
    [MaxLength(500)] public string? Note { get; set; }
    public DateOnly? ReturnedOn { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int? CreatedById { get; set; }
    /// <summary>Between the last day and the return. While somebody has not come back, the last day of the employee says it.</summary>
    public bool Away(DateOnly date) => LeftOn < date && date < ReturnedOn;
}

public enum DocumentKind { PoliceCheck, Medical, Training, GatePass, Contract, Licence, Other }

/// <summary>A paper that runs out, such as a medical check.</summary>
public sealed class EmployeeDocument : IAudited
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DocumentKind Kind { get; set; }
    [MaxLength(80)] public string? Number { get; set; }
    public DateOnly? ValidFrom { get; set; }
    public DateOnly ValidUntil { get; set; }
    [MaxLength(300)] public string? Note { get; set; }
    string IAudited.Title => $"{Kind} until {ValidUntil:yyyy-MM-dd} of employee {EmployeeId}";
}

/// <summary>A face as 128 numbers. The picture cannot be rebuilt from it. Encrypted in the database.</summary>
public sealed class Face
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    [MaxLength(40)] public required string Model { get; set; }
    [Sealed] public required byte[] Vector { get; set; }
    public float Quality { get; set; }
    public Guid? PhotoId { get; set; }
    [MaxLength(40)] public required string Source { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int? CreatedById { get; set; }
}

/// <summary>What a face terminal stored about a face, in its own format. Only good for sending to terminals of the same family.</summary>
public sealed class DeviceTemplate
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public TerminalFamily Family { get; set; }
    /// <summary>The whole record as the terminal sent it. Encrypted in the database.</summary>
    [Sealed] public required string Data { get; set; }
    public int? TerminalId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Permission to use a person's face, as Indian data protection law asks for.</summary>
public sealed class Consent
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    [MaxLength(20)] public required string Version { get; set; }
    [MaxLength(5)] public required string Language { get; set; }
    public DateTimeOffset GivenAt { get; set; }
    public DateTimeOffset? WithdrawnAt { get; set; }
    public int? RecordedById { get; set; }
}

/// <summary>A picture or document kept as an encrypted file next to the database.</summary>
public sealed class StoredFile
{
    public Guid Id { get; set; }
    public int? EmployeeId { get; set; }
    [MaxLength(30)] public required string Kind { get; set; }
    [MaxLength(80)] public required string ContentType { get; set; }
    public int Size { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateOnly? DeleteAfter { get; set; }
}
