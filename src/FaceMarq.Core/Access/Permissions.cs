namespace FaceMarq.Core.Access;

public sealed record Permission(string Key, string Group, string Label, string Help);

/// <summary>Everything a role can be allowed to do. Nothing is allowed unless it is ticked.</summary>
public static class Permissions
{
    public const string TodayView = "today.view";
    public const string PeopleView = "people.view", PeoplePrivate = "people.private", PeopleEdit = "people.edit", PeopleImport = "people.import",
        PeopleMove = "people.move", PeopleLeave = "people.leave", PeopleBlock = "people.block", PeopleErase = "people.erase", FacesManage = "faces.manage";
    public const string TimeView = "time.view", TimeCorrect = "time.correct", TimeRoster = "time.roster", TimeSetup = "time.setup", TimeLock = "time.lock";
    public const string RequestsDecide = "requests.decide", LeaveSetup = "leave.setup";
    public const string TerminalsView = "terminals.view", TerminalsManage = "terminals.manage", TerminalsSend = "terminals.send";
    public const string ReportsView = "reports.view", ReportsSchedule = "reports.schedule", PayrollExport = "payroll.export";
    public const string SetupUnits = "setup.units", SetupLists = "setup.lists", SetupUsers = "setup.users", SetupSystem = "setup.system", AuditView = "audit.view";

    public static readonly IReadOnlyList<Permission> All =
    [
        new(TodayView, "Today", "See today's attendance", "Overview, live punches and alerts"),
        new(PeopleView, "People", "See people", "Names, units, departments and photos"),
        new(PeoplePrivate, "People", "See private details", "Identity numbers, address and family contacts"),
        new(PeopleEdit, "People", "Add and change people", "Includes their working rules and documents"),
        new(PeopleImport, "People", "Import from Excel", "Add or update many people at once"),
        new(PeopleMove, "People", "Transfer between units", "Now or on a later date"),
        new(PeopleLeave, "People", "Mark as left or returned", ""),
        new(PeopleBlock, "People", "Block and unblock", "A blocked person's punches are refused"),
        new(PeopleErase, "People", "Erase personal data", "Removes face, photos and private details for good"),
        new(FacesManage, "People", "Enrol and remove faces", ""),
        new(TimeView, "Time", "See attendance", "Daily register, muster and roster"),
        new(TimeCorrect, "Time", "Correct punches", "Add, move or remove, always with a reason"),
        new(TimeRoster, "Time", "Plan the roster", ""),
        new(TimeSetup, "Time", "Set up shifts and holidays", "Applies to every unit that uses them"),
        new(TimeLock, "Time", "Close and reopen months", "A closed month does not change any more"),
        new(RequestsDecide, "Time", "Decide on any request", "Approvers can decide on their own people without this"),
        new(LeaveSetup, "Time", "Set up leave and approvers", ""),
        new(TerminalsView, "Device Manager", "See devices", "State, people on them and jobs"),
        new(TerminalsManage, "Device Manager", "Install and change devices", "Includes replacing and retiring"),
        new(TerminalsSend, "Device Manager", "Send jobs to devices", "People, faces, removals and reading punches again"),
        new(ReportsView, "Reports", "See and export reports", ""),
        new(ReportsSchedule, "Reports", "Send reports by e-mail", "On a schedule"),
        new(PayrollExport, "Reports", "Export for payroll", ""),
        new(SetupUnits, "Setup", "Change units and contacts", ""),
        new(SetupLists, "Setup", "Change lists", "Departments, designations, grades, batches and categories"),
        new(SetupUsers, "Setup", "Manage users and roles", "Whoever has this can give any right they hold. Only administrators can make administrators"),
        new(SetupSystem, "Setup", "Change settings", "Includes data import and mail server"),
        new(AuditView, "Setup", "See the audit trail", ""),
    ];

    public sealed record StartRole(string Name, string Description, bool IsAdmin, string[] Keys);

    public static readonly IReadOnlyList<StartRole> StartRoles =
    [
        new("Administrator", "Everything, in every unit", true, []),
        new("HR manager", "People, time and reports, including shared setup", false, [.. All.Select(p => p.Key).Except([SetupUsers, SetupSystem, PeopleErase, TerminalsManage])]),
        new("Unit HR", "People, time and reports of their own units", false, [TodayView, PeopleView, PeoplePrivate, PeopleEdit, PeopleImport, PeopleMove, PeopleLeave, PeopleBlock, FacesManage, TimeView, TimeCorrect, TimeRoster, RequestsDecide, TerminalsView, TerminalsSend, ReportsView, PayrollExport]),
        new("Supervisor", "Sees attendance and decides on requests", false, [TodayView, PeopleView, TimeView, TimeRoster, ReportsView]),
        new("Device technician", "Looks after the devices", false, [PeopleView, FacesManage, TerminalsView, TerminalsManage, TerminalsSend]),
        new("Auditor", "Sees everything in their units, changes nothing", false, [TodayView, PeopleView, TimeView, TerminalsView, ReportsView, AuditView]),
        new("Employee", "Own attendance and requests only", false, []),
    ];
}
