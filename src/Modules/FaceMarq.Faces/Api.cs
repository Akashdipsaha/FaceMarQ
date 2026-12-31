namespace FaceMarq.Faces.Api;

// ------------------------------------------------------------------ enrolment

/// <summary>Who still needs a face. OnWall: a wall terminal knows the face, but FaceMarQ has none of its own.</summary>
public sealed record FaceSummary(int People, int Enrolled, int Missing, int OnWall, int Withdrawn);
public enum FaceState { Missing, OnWall, Enrolled, Withdrawn }
public sealed record FacePersonRow(int Id, string Name, string EmpNo, string Unit, string? Department, Guid? PhotoId, FaceState State, int Faces, DateTimeOffset? Since, string? Source);

public sealed record ConsentText(string Language, string Name, string Title, IReadOnlyList<string> Points, string Agree);
public sealed record ConsentTexts(string Version, IReadOnlyList<ConsentText> Languages);
public sealed record ConsentState(bool Given, string? Version, string? Language, DateTimeOffset? GivenAt, DateTimeOffset? WithdrawnAt, string? RecordedBy);
public sealed record ConsentInput(string? Language);

public sealed record StoredFace(int Id, Guid? PhotoId, float Quality, string Source, DateTimeOffset CreatedAt, string? By, bool Current);
/// <param name="WallTerminals">Terminals of other makers that hold this face.</param>
public sealed record PersonFaces(int Id, string Name, string EmpNo, bool Active, bool HasPhoto, ConsentState Consent, IReadOnlyList<StoredFace> Faces, int WallTerminals);

public sealed record FaceVectors(IReadOnlyList<string> Vectors);
/// <param name="Id">Empty when the person belongs to a unit the user cannot see; then there is no name either.</param>
public sealed record SameFace(int? Id, string? Name, string? EmpNo, string? Unit, Guid? PhotoId, float Score);
public sealed record NewFace(string Vector, string Photo, float Quality);
/// <param name="AlthoughSame">The user has seen that the face belongs to somebody else already and stores it all the same.</param>
public sealed record StoreFaces(IReadOnlyList<NewFace> Faces, bool FromCamera, bool AsPhoto, bool AlthoughSame);

// ------------------------------------------------------- terminals, for administrators

public enum KioskPhase { Unpaired, Online, Offline }
/// <param name="ServiceCode">Opens the service page on the device.</param>
public sealed record KioskRow(int Id, string Name, int UnitId, string Unit, TerminalMode Mode, string? Device, KioskPhase Phase, DateTimeOffset? LastSeen, DateTime? LastPunchAt, int People, int WithFace, string? ServiceCode, KioskHealth? Health, IReadOnlyList<string> AlsoUnits);
/// <summary>What the device last said about itself.</summary>
/// <param name="ClockOffset">Seconds the device's clock is ahead (positive) or behind.</param>
public sealed record KioskHealth(int Queued, int ClockOffset, int? FrameTime, bool Camera, int Faces);
public sealed record KioskInput(string? Name, int? UnitId, TerminalMode Mode);
/// <param name="Address">Where the device finds this server. Null when the server does not know a secure address of its own.</param>
public sealed record PairingCode(int Id, string Code, DateTimeOffset Until, string? Address);

// --------------------------------------------------------------- the terminal itself

public sealed record PairInput(string? Code, string? Device);
/// <summary>What the terminal page has to know. Without a valid key only Paired is told.</summary>
/// <param name="Match">How alike two faces must be.</param>
/// <param name="Margin">How much less alike the second-best person must be.</param>
/// <param name="People">Changes when somebody is added, removed, renamed, blocked or enrolled.</param>
public sealed record KioskState(string Name, string Unit, string Company, TerminalMode Mode, DateTimeOffset Now, string Zone, float Match, float Margin, bool Live, string People, string ServiceSalt, string ServiceHash);
public sealed record KioskHello(bool Paired, KioskState? State);
public sealed record KioskBeat(DateTimeOffset Now, int Queued, int? FrameTime, bool Camera, int Faces);
public sealed record KioskPerson(int Id, string Name, bool Blocked, IReadOnlyList<int> Faces);
public sealed record KioskPeople(string Version, IReadOnlyList<KioskPerson> People);
public sealed record KioskFaceIds(IReadOnlyList<int> Ids);
public sealed record KioskFace(int Id, string Vector);

/// <param name="Key">Made by the device, so a punch that is sent twice counts once.</param>
/// <param name="Sure">The device has compared its clock with the server since it was switched on.</param>
/// <param name="Kept">There was no network at first. The person was told that the punch is stored, and has left.</param>
public sealed record KioskPunch(string Key, DateTimeOffset At, bool Sure, bool Kept, int? PersonId, string? Vector, string? Number, string? Pin, string? Photo);
public sealed record KioskPunches(DateTimeOffset Now, IReadOnlyList<KioskPunch> Punches);
/// <summary>Counted, noted for approval, noted a moment ago, not the same face here, unknown number, wrong PIN, too many attempts, not allowed.</summary>
public enum KioskAnswer { Counted, Waiting, Repeat, NotSame, UnknownNumber, WrongPin, Locked, SeeOffice }
public sealed record KioskResult(string Key, KioskAnswer Answer, string? Name, DateTime? At, Direction Direction);
