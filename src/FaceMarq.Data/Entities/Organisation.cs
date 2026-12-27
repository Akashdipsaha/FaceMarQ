namespace FaceMarq.Data;

/// <summary>Changes to these are written to the audit trail by themselves.</summary>
public interface IAudited
{
    string Title { get; }
}

/// <summary>Company, branch, department: the levels a unit can have.</summary>
public sealed class UnitType : IAudited
{
    public int Id { get; set; }
    [MaxLength(60)] public required string Name { get; set; }
    public int? ParentId { get; set; }
    public UnitType? Parent { get; set; }
    string IAudited.Title => Name;
}

/// <summary>Someone to reach when a unit or terminal needs attention ("OU Owner" in SmartFace). Not a user account.</summary>
public sealed class Contact : IAudited
{
    public int Id { get; set; }
    [MaxLength(120)] public required string Name { get; set; }
    [MaxLength(30)] public string? Phone { get; set; }
    [MaxLength(160)] public string? Email { get; set; }
    [MaxLength(160)] public string? SecondEmail { get; set; }
    string IAudited.Title => Name;
}

/// <summary>A mill, office or department. Units form a tree.</summary>
public sealed class Unit : IAudited
{
    public int Id { get; set; }
    [MaxLength(50)] public required string Code { get; set; }
    [MaxLength(200)] public required string Name { get; set; }
    public int TypeId { get; set; }
    public UnitType? Type { get; set; }
    public int? ParentId { get; set; }
    public Unit? Parent { get; set; }
    public int? ContactId { get; set; }
    public Contact? Contact { get; set; }
    [MaxLength(400)] public string? Address { get; set; }
    /// <summary>Middle of the area where phone punches are accepted.</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int? RadiusMetres { get; set; }
    /// <summary>Holiday calendar for everybody here who has none of their own.</summary>
    public int? HolidayGroupId { get; set; }
    public HolidayGroup? HolidayGroup { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    string IAudited.Title => $"{Code} · {Name}";
}

/// <summary>Terminals of another unit where people of this unit punch as well.</summary>
public sealed class UnitTerminal
{
    public int UnitId { get; set; }
    public Unit? Unit { get; set; }
    public int TerminalId { get; set; }
    public Terminal? Terminal { get; set; }
}

public enum ListKind { Department, Designation, Grade, Batch, Category }

/// <summary>One entry of the simple lists people are sorted by.</summary>
public sealed class ListItem : IAudited
{
    public int Id { get; set; }
    public ListKind Kind { get; set; }
    [MaxLength(40)] public required string Code { get; set; }
    [MaxLength(160)] public required string Name { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    string IAudited.Title => $"{Kind} {Name}";
}
