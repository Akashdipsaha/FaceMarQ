namespace FaceMarq.Setup.Api;

public sealed record ListRow(int Id, string Code, string Name, bool Archived, int People);
public sealed record ListInput(string? Code, string? Name, bool Archived);

// ------------------------------------------------------------------ units

/// <param name="People">Active people directly in this unit. The page adds up what is below.</param>
/// <param name="Shared">Terminals of other units where people of this unit punch as well.</param>
/// <param name="HasOwnParent">False when the unit above is one this user cannot see.</param>
public sealed record UnitRow(int Id, string Code, string Name, int TypeId, string Type, int? ParentId, int? ContactId, string? Contact, string? ContactPhone, string? Address, double? Latitude, double? Longitude, int? RadiusMetres,
    int? HolidayGroupId, string? HolidayGroup, bool Archived, int People, int Terminals, int Shared, bool HasOwnParent);
/// <param name="RecalculateFrom">When the holiday calendar changed: work the days out again from here on.</param>
public sealed record UnitInput(string? Code, string? Name, int TypeId, int? ParentId, int? ContactId, string? Address, double? Latitude, double? Longitude, int? RadiusMetres, int? HolidayGroupId, DateOnly? RecalculateFrom);
public sealed record UnitMove(int? ParentId);
/// <param name="Gains">Users who will see the unit after the move, and did not before.</param>
/// <param name="Loses">Users who will not see it any more.</param>
public sealed record MoveEffect(IReadOnlyList<string> Gains, IReadOnlyList<string> Loses);
public sealed record ArchiveInput(bool Archived);
public sealed record UnitTypeRow(int Id, string Name, int? ParentId, int Units);
public sealed record UnitTypeInput(string? Name, int? ParentId);
public sealed record ContactRow(int Id, string Name, string? Phone, string? Email, string? SecondEmail, int Units, int Terminals);
public sealed record ContactInput(string? Name, string? Phone, string? Email, string? SecondEmail);
/// <param name="Problem">Why this line cannot be imported. Null when it can.</param>
public sealed record UnitImportLine(int Line, string Code, string Name, string? Type, string? Parent, string? Contact, bool Known, string? Problem);
public sealed record UnitImport(IReadOnlyList<UnitImportLine> Lines, int Saved);

// ------------------------------------------------------------------ users

public enum UserState { Active, Disabled, Expired, Locked, NeverSignedIn }
public sealed record UserLink(int Id, string Name, string EmpNo, Guid? PhotoId, bool Left);
public sealed record UserUnitRow(int UnitId, string Name, bool WithSubUnits);
/// <param name="MayChange">False when the account has rights or units that the signed-in user does not have.</param>
public sealed record UserRow(int Id, string Name, string DisplayName, int RoleId, string Role, bool IsAdmin, UserLink? Employee, IReadOnlyList<UserUnitRow> Units, bool Disabled, DateOnly? ValidUntil, UserState State, bool MustChangePassword, DateTimeOffset? LastSignIn, int Sessions, DateTimeOffset CreatedAt, bool MayChange);
public sealed record UserCounts(int All, int Active, int Disabled, int Expired, int Locked, int NeverSignedIn);
public sealed record UserPage(IReadOnlyList<UserRow> Rows, int Total, UserCounts Counts);
public sealed record UserSession(string Ref, DateTimeOffset Since, DateTimeOffset LastSeen, string? Address, string? Browser, bool Own);
public sealed record SignInRow(long Id, string Name, bool Succeeded, string? Address, DateTimeOffset At);
public sealed record UserDetail(UserRow User, IReadOnlyList<UserSession> Sessions, IReadOnlyList<SignInRow> SignIns);
public sealed record UnitGrant(int UnitId, bool WithSubUnits);
public sealed record UserInput(string? Name, string? DisplayName, int RoleId, int? EmployeeId, IReadOnlyList<UnitGrant>? Units, bool Disabled, DateOnly? ValidUntil);
/// <summary>Shown once. Only its hash is kept.</summary>
public sealed record NewAccount(int Id, string Name, string DisplayName, string? EmpNo, string Password);
public enum NameFrom { EmployeeNumber, Email }
/// <param name="OwnUnit">Gives each account the unit its person works in.</param>
public sealed record ManyAccounts(int[]? UnitIds, int[]? DepartmentIds, int[]? CategoryIds, int RoleId, NameFrom NameFrom, bool OwnUnit, DateOnly? ValidUntil);
public sealed record SkippedAccount(string Name, string EmpNo, string Reason);
public sealed record ManyPreview(int People, int Ready, int AtOnce, IReadOnlyList<SkippedAccount> Skipped);
public sealed record ManyMade(IReadOnlyList<NewAccount> Accounts, int Left, IReadOnlyList<SkippedAccount> Skipped);

public sealed record PermissionRow(string Key, string Group, string Label, string Help, bool Held);
public sealed record RoleRow(int Id, string Name, string? Description, bool IsAdmin, IReadOnlyList<string> Permissions, int Users, bool MayChange, bool MayGive);
public sealed record RoleInput(string? Name, string? Description, string[]? Permissions);

// ------------------------------------------------------------------ settings, audit, system

/// <param name="Value">Null for secrets; <paramref name="Changed"/> then says that one is stored.</param>
public sealed record SettingRow(string Key, string Group, string Label, string Help, FaceMarq.Platform.SettingType Type, string? Unit, IReadOnlyList<string>? Options, object? Value, object? Default, bool Changed, DateTimeOffset? ChangedAt, decimal? Least, decimal? Most);
/// <summary>Null puts a setting back to its default.</summary>
public sealed record SettingsInput(Dictionary<string, System.Text.Json.JsonElement?> Values);
public sealed record SettingsSaved(int Changed, bool DaysChange, bool NeedsRestart);
public sealed record TestMail(string? To);
public sealed record RecalculateAll(DateOnly From);
public sealed record Counted(int Count);

public sealed record AuditChange(string Field, string? Before, string? After);
/// <param name="What">"unit", "working rule" and so on.</param>
public sealed record AuditRow(long Id, DateTimeOffset At, int? UserId, string UserName, string? Address, string Action, string Kind, string What, string Title, IReadOnlyList<AuditChange> Changes);
public sealed record AuditKind(string Kind, string Name);
public sealed record AuditUser(int Id, string Name);
/// <param name="SignIns">The user may see who signed in.</param>
public sealed record AuditChoices(IReadOnlyList<AuditKind> Kinds, IReadOnlyList<string> Actions, IReadOnlyList<AuditUser> Users, bool SignIns);

public sealed record SystemState(string Version, DateTimeOffset StartedAt, string Runtime, string Machine, string DatabaseVersion, long DatabaseBytes, IReadOnlyList<TableSize> Tables, long FilesBytes, int Files, long DiskFree, long DiskTotal, string DataFolder,
    DateOnly? DaysUntil, DateOnly Today, DateTimeOffset? OldestSignIn, int OpenAlerts, int UsersOnline, bool MailReady);
public enum UpdateStep { None, Download, Unpack, Save, Restart, GoBack }
/// <param name="Offered">This installation can update itself.</param>
/// <param name="Latest">A version newer than this one, or null.</param>
/// <param name="Error">Why the last try ended before anything was changed.</param>
/// <param name="Failed">A version that did not start, so that the one before came back.</param>
/// <param name="Back">The version that can be gone back to.</param>
/// <param name="Left">A version somebody went back from. It can still be installed, but nobody is reminded of it.</param>
public sealed record UpdateState(bool Offered, string Version, string? Latest, IReadOnlyList<string> News, long Size, DateTimeOffset? CheckedAt, string? CheckError, UpdateStep Step, int Percent, string? Error, string? Failed, string? Back, string? Left);
public sealed record UpdateInput(string Version);
public sealed record TableSize(string Name, long Bytes, long Rows);
public sealed record SystemTask(int Id, string Kind, string Title, string State, int Done, int Total, string? Message, string? StartedBy, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt);
