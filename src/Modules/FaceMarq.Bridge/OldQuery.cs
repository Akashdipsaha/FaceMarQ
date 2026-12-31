using System.Reflection;
using System.Text.RegularExpressions;

namespace FaceMarq.Bridge;

/// <summary>
/// Everything FaceMarq ever asks the old system's database. The list is fixed: nobody outside this class can make a query,
/// and each one has to pass <see cref="Check"/> before it can exist.
/// </summary>
internal sealed partial class OldQuery
{
    public string Sql { get; }
    private OldQuery(string sql) => Sql = Check(sql);

    // has to stand before the queries: they are checked while this class is being set up
    private static readonly HashSet<string> Forbidden =
    [
        "INTO", "INSERT", "UPDATE", "DELETE", "MERGE", "TRUNCATE", "CREATE", "ALTER", "DROP", "RENAME", "GRANT", "REVOKE", "DENY", "EXEC", "EXECUTE", "CALL", "SET", "DECLARE", "USE", "GO",
        "BEGIN", "COMMIT", "ROLLBACK", "SAVE", "WAITFOR", "KILL", "SHUTDOWN", "RECONFIGURE", "BACKUP", "RESTORE", "DBCC", "BULK", "OPENROWSET", "OPENQUERY", "OPENDATASOURCE", "OPENXML", "WRITETEXT", "UPDATETEXT",
        "APPLY", "TABLOCK", "TABLOCKX", "UPDLOCK", "XLOCK", "ROWLOCK", "PAGLOCK", "HOLDLOCK", "SERIALIZABLE", "REPEATABLEREAD", "READCOMMITTED", "READCOMMITTEDLOCK", "NEXT",
    ];

    /// <summary>Numbers in one lookup by key. Every call sends this many parameters, so SQL Server keeps a single plan.</summary>
    public const int Keys = 50;
    private static readonly string KeyList = string.Join(',', Enumerable.Range(0, Keys).Select(i => $"@k{i}"));

    public static readonly OldQuery Summary = new("""
        select (select count(*) from dbo.tblMOU with (nolock)) as Units,
          (select count(*) from dbo.tblMEmployee e with (nolock) where exists (select 1 from dbo.tblREmployeeOU o with (nolock) where o.EmployeeID = e.ID)) as People,
          (select count(*) from dbo.tblMEmployee e with (nolock) where e.RetirementDate is null and exists (select 1 from dbo.tblREmployeeOU o with (nolock) where o.EmployeeID = e.ID)) as Active,
          (select count(*) from dbo.tblROUDevice with (nolock)) as Terminals,
          (select count_big(*) from Attendance.tblTAttendanceData with (nolock)) as Punches,
          (select min(PunchTime) from Attendance.tblTAttendanceData with (nolock)) as FirstPunch,
          (select max(PunchTime) from Attendance.tblTAttendanceData with (nolock)) as LastPunch
        option (maxdop 1)
        """);

    public static readonly OldQuery UnitTypes = new("select ID, OUType, ParentOUType from dbo.tblMOUType with (nolock) order by ID");
    public static readonly OldQuery Contacts = new("select ID, Name, EmailID, MobNo, SecondaryEmailID from dbo.tblMOwner with (nolock) order by ID");
    public static readonly OldQuery Units = new("select u.ID, u.OUCode, u.OUName, u.OUType, u.ParentOU, u.OwnerID, s.HolidayGroupID from dbo.tblMOU u with (nolock) left join Attendance.tblMOUSetting s with (nolock) on s.OUID = u.ID order by u.ID");
    public static readonly OldQuery Departments = new("select ID, Code, Name from dbo.tblMDepartment with (nolock) order by ID");
    public static readonly OldQuery Designations = new("select ID, Code, Name from dbo.tblMDesignation with (nolock) order by ID");
    public static readonly OldQuery Grades = new("select ID, Code, Name from dbo.tblMGrade with (nolock) order by ID");
    public static readonly OldQuery Batches = new("select ID, Code, Name from dbo.tblMBatch with (nolock) order by ID");
    public static readonly OldQuery Categories = new("select ID, Code, Name from dbo.tblMCategory with (nolock) order by ID");
    public static readonly OldQuery Shifts = new("select Code, Name, StartTime, EndTime, LateAfter, LateCalculatedFrom, EarlyExitBefore from Attendance.tblMShift with (nolock) order by Code");
    public static readonly OldQuery Windows = new("select ID, Name, StartTime, EndTime, PreferedShift from Attendance.tblMNonShiftGroup with (nolock) order by ID");
    public static readonly OldQuery WindowShifts = new("select ID, NonShiftGroup, Shift, EndThreshold from Attendance.tblMSelectedShift with (nolock) order by ID");
    public static readonly OldQuery HolidayGroups = new("select ID, GroupName, DeletedOn from Attendance.tblMHolidayGroup with (nolock) order by ID");
    public static readonly OldQuery Holidays = new("select ID, Name, Date from Attendance.tblMHoliday with (nolock) order by ID");
    public static readonly OldQuery HolidayLinks = new("select distinct GroupID, HolidayID from Attendance.tblRHolidayGroup with (nolock) where DeletedOn is null order by GroupID, HolidayID");
    public static readonly OldQuery OvertimeSlabs = new("select ID, FromMinutes, ToMinutes, ApplicableMinutes from Attendance.tblMOverTimeSlab with (nolock) order by ID");

    public static readonly OldQuery Terminals = new("""
        select d.ID, d.CPUID, d.Name, d.DeviceMode, t.Name as TypeName, d.OwnerID, d.CreatedOn,
          (select max(o.OU) from dbo.tblROUDevice o with (nolock) where o.Device = d.ID) as UnitID,
          (select max(s.LastSyncWithServer) from dbo.tblTDeviceStatus s with (nolock) where s.CPUID = d.CPUID) as LastSync
        from dbo.tblMDevice d with (nolock) left join dbo.tblMDeviceType t with (nolock) on t.ID = d.DeviceType order by d.ID
        """);

    public static readonly OldQuery People = new("""
        select e.ID, e.EmpNo, e.TicketNo, e.CardNo, e.Name, e.Email, e.MobileNo, e.AlternateMobileNo, e.Gender, e.DOB, e.DOC, e.Department, e.Designation, e.Grade, e.Batch, e.Category,
          e.RetirementDate, e.BlackListedOn, e.BlackListedUpto, e.BlackListReason, e.CreatedOn, e.FatherName, e.PFNo, e.ESINo, e.UAN, e.PANNo, e.AadhaarNumber, e.MaritalStatus, e.BloodGroup,
          e.AddressLine1, e.AddressLine2, e.City, e.State, e.Zip, e.ShiftType,
          s.EmployeeID as RuleOf, s.Shift, s.AltShiftWO, s.AltHoliday, s.NonShiftGroup, s.HolidayGroupID, s.CalculateWorkHour, s.LateApplicable, s.ShiftEarlyAsExtra, s.SinglePunchAllowed, s.OverTimeApplicable
        from dbo.tblMEmployee e with (nolock) left join Attendance.tblMEmployeeShift s with (nolock) on s.EmployeeID = e.ID order by e.ID
        """);
    public static readonly OldQuery Moves = new("select ID, EmployeeID, OUID, StartDate, CreatedOn, Remarks from dbo.tblREmployeeOU with (nolock) order by EmployeeID, StartDate, CreatedOn, ID");
    public static readonly OldQuery Leavings = new("select ID, EmployeeID, RetirementType, Remarks, RetiredOn, CreatedOn from dbo.tblTRetirement with (nolock) order by ID");
    public static readonly OldQuery Documents = new("""
        select EmployeeID, PoliceVerificationVerifiedOn, PoliceVerificationValidUpto, MedicalCheckupDoneOn, MedicalCheckupValidUpto, SafetyTrainingDoneOn, SafetyTrainingValidUpto
        from dbo.tblMEmployeeDateValidation with (nolock) order by EmployeeID
        """);
    public static readonly OldQuery OnTerminals = new("select DeviceID, EmployeeID, max(Status) as Status from dbo.tblREmployeeDevice with (nolock) group by DeviceID, EmployeeID order by DeviceID, EmployeeID");
    /// <summary>Changes when a face was taken again, and saves reading a hundred megabytes to find out.</summary>
    public static readonly OldQuery TemplateList = new("select ID, EmployeeID, CreatedOn, datalength(FaceTemplate) as Size, datalength(Picture) as PictureSize from dbo.tblMEmployeeTemplate with (nolock) order by ID");
    public static readonly OldQuery Templates = new($"select ID, Picture, FaceTemplate, AttendanceInfo from dbo.tblMEmployeeTemplate with (nolock) where ID in ({KeyList})");
    public static readonly OldQuery Users = new("""
        select u.ID, u.UserName, r.IsSuperAdmin, u.EmployeeID, e.Name from dbo.tblMUser u with (nolock)
          join dbo.tblMUserRole r with (nolock) on r.UserRole_Id = u.UserRole left join dbo.tblMEmployee e with (nolock) on e.ID = u.EmployeeID order by u.ID
        """);
    public static readonly OldQuery UserUnits = new("select distinct UserID, OUID from dbo.tblRUserOUAccess with (nolock) order by UserID, OUID");

    private const string PunchFields = "ID, RecNo, EmployeeID, AttendanceDate, PunchTime, ProcessedInOutMode, WorkCode, DeviceID, Latitude, Longitude, CreatedOn from Attendance.tblTAttendanceData with (nolock)";
    /// <summary>Walks along the primary key, so every page costs the same and nothing has to be sorted.</summary>
    public static readonly OldQuery PunchPage = new($"select top (@size) {PunchFields} where ID > @after and PunchTime >= @from order by ID option (maxdop 1)");
    public static readonly OldQuery PunchesByKey = new($"select {PunchFields} where ID in ({KeyList})");
    /// <summary>Answered from an index alone.</summary>
    public static readonly OldQuery RecentPunches = new("select ID from Attendance.tblTAttendanceData with (nolock) where PunchTime >= @from option (maxdop 1)");
    public static readonly OldQuery PunchPhotos = new($"select ID, HeadPhoto from Attendance.tblTAttendanceData with (nolock) where ID in ({KeyList})");
    public static readonly OldQuery DayPage = new("""
        select top (@size) ID, EmployeeID, Date, InTime, OutTime, LastPunch, LateIn, EarlyOut, EntryExtraTime, EndExtraTime, WorkingTime, OverTime, AttendanceStatus, ShiftAllocated, ShiftReported, ApplicablePayFactor
        from Attendance.tblTAttendance with (nolock) where ID > @after and Date >= @from and Date < @until order by ID option (maxdop 1)
        """);
    public static readonly OldQuery ManualActions = new("""
        select l.ID, l.ActionType, l.SystemComment, l.UserComment, l.PerformedBy, l.PerformedOn, l.AttendanceDataID, a.EmployeeID, a.Date
        from Attendance.tblTManualActionLog l with (nolock) join Attendance.tblTAttendance a with (nolock) on a.ID = l.AttendanceID where l.ID > @after order by l.ID
        """);

    public static IReadOnlyList<OldQuery> All { get; } = [.. typeof(OldQuery).GetFields(BindingFlags.Static | BindingFlags.Public).Where(f => f.FieldType == typeof(OldQuery)).Select(f => (OldQuery)f.GetValue(null)!)];

    /// <summary>
    /// Lets one plain SELECT through and nothing else. Every table must be read without locks, so the old system never waits for FaceMarq.
    /// Values come as parameters only, which is why quotes are not allowed at all.
    /// </summary>
    public static string Check(string sql)
    {
        if (Regex.Match(sql, """[;'"#\[\]\\]|--|/\*|@@""") is { Success: true } sign) throw new InvalidOperationException($"'{sign.Value}' is not allowed in a query to the old system.");
        var words = Word().Matches(sql).Select(m => m.Value.ToUpperInvariant()).ToList();
        if (words is not ["SELECT", ..]) throw new InvalidOperationException("A query to the old system must begin with SELECT.");
        if (words.FirstOrDefault(w => Forbidden.Contains(w) || w.StartsWith("SP_", StringComparison.Ordinal) || w.StartsWith("XP_", StringComparison.Ordinal)) is { } bad)
            throw new InvalidOperationException($"{bad} is not allowed in a query to the old system.");
        var tables = Table().Matches(sql);
        if (tables.Count != words.Count(w => w is "FROM" or "JOIN") || tables.Count == 0 || tables.Count != Schema().Count(sql) || tables.Any(t => !t.Groups["free"].Success))
            throw new InvalidOperationException("Every table of the old system must be read with (nolock).");
        return sql;
    }

    // counts tables listed after a comma too
    [GeneratedRegex(@"\b(?:dbo|Attendance)\.", RegexOptions.IgnoreCase)] private static partial Regex Schema();
    [GeneratedRegex(@"@?[A-Za-z_][\w$]*")] private static partial Regex Word();
    [GeneratedRegex(@"\b(?:from|join)\s+(?:dbo|Attendance)\.\w+(?:\s+(?!with\b)\w+)?(?<free>\s+with \(nolock\))?", RegexOptions.IgnoreCase)] private static partial Regex Table();
}
