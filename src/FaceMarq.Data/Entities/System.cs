namespace FaceMarq.Data;

public sealed class User : IAudited
{
    public int Id { get; set; }
    [MaxLength(100)] public required string Name { get; set; }
    [MaxLength(200)] public required string DisplayName { get; set; }
    [MaxLength(300)] public string? PasswordHash { get; set; }
    public bool MustChangePassword { get; set; }
    public int RoleId { get; set; }
    public Role? Role { get; set; }
    /// <summary>The person behind the account, for self-service.</summary>
    public int? EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public bool Disabled { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public int FailedCount { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset? LastSignIn { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<UserUnit> Units { get; set; } = [];
    string IAudited.Title => $"user {Name}";
}

public sealed class Role : IAudited
{
    public int Id { get; set; }
    [MaxLength(80)] public required string Name { get; set; }
    [MaxLength(300)] public string? Description { get; set; }
    /// <summary>May do everything, everywhere.</summary>
    public bool IsAdmin { get; set; }
    public string[] Permissions { get; set; } = [];
    string IAudited.Title => $"role {Name}";
}

/// <summary>A unit whose people and terminals a user may see.</summary>
public sealed class UserUnit
{
    public int UserId { get; set; }
    public int UnitId { get; set; }
    public Unit? Unit { get; set; }
    public bool WithSubUnits { get; set; } = true;
}

public sealed class Session
{
    [MaxLength(64)] public required string Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    [MaxLength(60)] public string? Address { get; set; }
    [MaxLength(300)] public string? Browser { get; set; }
}

public sealed class SignIn
{
    public long Id { get; set; }
    [MaxLength(100)] public required string Name { get; set; }
    public bool Succeeded { get; set; }
    [MaxLength(60)] public string? Address { get; set; }
    public DateTimeOffset At { get; set; }
}

public sealed class AuditEntry
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }
    public int? UserId { get; set; }
    [MaxLength(200)] public required string UserName { get; set; }
    [MaxLength(60)] public string? Address { get; set; }
    /// <summary>Added, Changed, Deleted, Exported, Signed in and so on.</summary>
    [MaxLength(40)] public required string Action { get; set; }
    [MaxLength(40)] public required string Entity { get; set; }
    [MaxLength(40)] public string? EntityId { get; set; }
    [MaxLength(300)] public required string Title { get; set; }
    /// <summary>Field name to old and new value.</summary>
    public string? Changes { get; set; }
}

public sealed class Setting
{
    [MaxLength(80)] public required string Key { get; set; }
    /// <summary>JSON. Secrets are encrypted.</summary>
    [Sealed] public required string Value { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public enum Severity { Info, Warning, Serious }

public sealed class Alert
{
    public long Id { get; set; }
    /// <summary>Same key while the problem lasts, so it is raised once.</summary>
    [MaxLength(120)] public required string Key { get; set; }
    public Severity Severity { get; set; }
    [MaxLength(200)] public required string Title { get; set; }
    [MaxLength(1000)] public string? Text { get; set; }
    [MaxLength(200)] public string? Link { get; set; }
    public int? UnitId { get; set; }
    public DateTimeOffset RaisedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset? SeenAt { get; set; }
    public int? SeenById { get; set; }
}

public sealed class ReportSchedule : IAudited
{
    public int Id { get; set; }
    [MaxLength(120)] public required string Name { get; set; }
    [MaxLength(40)] public required string Report { get; set; }
    /// <summary>JSON with the choices made on the report page.</summary>
    public required string Options { get; set; }
    /// <summary>Minutes after midnight.</summary>
    public int SendAt { get; set; }
    /// <summary>Empty: every day. 1 to 7: that weekday. 101 to 131: that day of the month.</summary>
    public int? OnDay { get; set; }
    public string[] Recipients { get; set; } = [];
    /// <summary>The report shows what this user may see.</summary>
    public int UserId { get; set; }
    public User? User { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTimeOffset? LastSent { get; set; }
    [MaxLength(500)] public string? LastError { get; set; }
    string IAudited.Title => $"scheduled report {Name}";
}

/// <summary>Long work with progress: imports, recalculation.</summary>
public sealed class TaskRun
{
    public int Id { get; set; }
    [MaxLength(40)] public required string Kind { get; set; }
    [MaxLength(200)] public required string Title { get; set; }
    /// <summary>Running, Done or Failed.</summary>
    [MaxLength(20)] public required string State { get; set; }
    public int Done { get; set; }
    public int Total { get; set; }
    [MaxLength(4000)] public string? Message { get; set; }
    public int? UserId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

/// <summary>Which record here belongs to which record in the old system.</summary>
public sealed class OldLink
{
    [MaxLength(30)] public required string Kind { get; set; }
    [MaxLength(60)] public required string OldId { get; set; }
    public long NewId { get; set; }
}
