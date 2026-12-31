namespace FaceMarq.Bridge;

// Rows of the old system as they were read. Clock values are minutes after midnight. Moments of creation are UTC there.

internal sealed record OldUnitType(int Id, string Name, int? ParentId);
internal sealed record OldContact(long Id, string Name, string? Email, string? Phone, string? SecondEmail);
internal sealed record OldUnit(int Id, string Code, string Name, int TypeId, int? ParentId, long? OwnerId, int? HolidayGroupId);
internal sealed record OldListItem(int Id, string Code, string? Name);
internal sealed record OldShift(string Code, string Name, int Start, int End, int? LateAfter, int? LateFrom, int? EarlyBefore);
internal sealed record OldWindow(int Id, string Group, int From, int To, string? Shift);
internal sealed record OldWindowShift(int Id, string Group, string? Shift, int? OutLimit);
internal sealed record OldHolidayGroup(int Id, string Name, bool Deleted);
internal sealed record OldHoliday(int Id, string Name, DateOnly Date);
internal sealed record OldHolidayLink(int GroupId, int HolidayId);
internal sealed record OldSlab(int Id, int From, int To, int Counts);
internal sealed record OldTerminal(int Id, string Serial, string Name, int Mode, string Type, long? OwnerId, int? UnitId, DateTime CreatedOn, DateTime? LastSync);
internal sealed record OldPerson(long Id, string EmpNo, long? DeviceNo, string? CardNo, string Name, string? Email, string? Phone, string? SecondPhone, string? Gender, DateOnly? Birth, DateOnly? Joined,
    int? Department, int? Designation, int? Grade, int? Batch, int? Category, DateOnly? LeftOn, DateOnly? BlockedFrom, DateOnly? BlockedUntil, string? BlockReason, DateTime CreatedOn,
    string? Father, string? Pf, string? Esi, string? Uan, string? Pan, string? Aadhaar, string? Marital, string? Blood, string? Address);
internal sealed record OldRule(int? ShiftType, string? Shift, string? Weekdays, string? OtherOffs, string? Group, int? HolidayGroupId, int Hours, bool Late, bool EarlyCounts, bool OnePunch, bool Overtime);
internal sealed record OldMove(long Id, long PersonId, int UnitId, DateOnly Since, DateTime CreatedOn, string? Note);
internal sealed record OldLeaving(int Id, long PersonId, int Type, string? Note, DateOnly On, DateTime CreatedOn);
internal sealed record OldDocument(long PersonId, DocumentKind Kind, DateOnly? From, DateOnly Until);
internal sealed record OldOnTerminal(int TerminalId, long PersonId, int Status);
internal sealed record OldTemplateInfo(long Id, long PersonId, DateTime CreatedOn, long Size, long PictureSize);
internal sealed record OldTemplate(long Id, string? Picture, string? Face, string? Info);
internal sealed record OldUser(long Id, string Name, bool IsAdmin, long PersonId, string? DisplayName);
internal sealed record OldUserUnit(long UserId, int UnitId);
internal sealed record OldPunch(Guid Id, long? RecNo, long PersonId, DateOnly Day, DateTime At, int? Way, string? WorkCode, int TerminalId, double? Latitude, double? Longitude, DateTime CreatedOn);
internal sealed record OldDay(Guid Id, long PersonId, DateOnly Date, TimeSpan? In, TimeSpan? Out, TimeSpan? Last, int Late, int Early, int Before, int After, int? Work, int Overtime, string Status, string? Planned, string? Worked, decimal Pay);
internal sealed record OldAction(long Id, string Type, string? Comment, string? Reason, long By, DateTime On, Guid? PunchId, long PersonId, DateOnly Date);
