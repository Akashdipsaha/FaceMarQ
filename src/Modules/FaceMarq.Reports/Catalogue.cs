using FaceMarq.Reports.Api;

namespace FaceMarq.Reports;

/// <summary>Every report there is, in the order of the gallery.</summary>
internal static class Catalogue
{
    private const string Here = "Who was here?", Missing = "Who was late or missing?", Money = "What do we pay?", Record = "Can we trust the record?", Staff = "Who works here?";
    private static ReportOption O(string value, string label) => new(value, label);
    private static readonly ReportOption[] Parts = [O("unit", "Unit"), O("department", "Department"), O("designation", "Designation"), O("category", "Category"), O("grade", "Grade"), O("batch", "Batch")];

    public static readonly IReadOnlyList<Report> All =
    [
        new DailyReport
        {
            Key = "daily", Title = "Daily attendance", Question = Here, About = "One line per person and day: shift, in, out, hours and the result.", Icon = "list-checks", Period = "today", MaxDays = 93, HasShift = true,
            Words = "present list in time out time employee card time card day wise status attendance sheet", Only = "Only what needs a look",
            Show = [O("all", "Everybody"), O("present", "People who came"), O("absent", "Absent"), O("late", "Late"), O("early", "Left early"), O("single", "One punch only"), O("dayoff", "Worked on a day off"), O("leave", "Leave and duty"), O("corrected", "Corrected days")],
            Notes = [new("Came", "At least one punch that day."), new("Absent", "A working day without a punch, leave or duty. Today nobody counts as absent, because the day is not over."), Shared.Late, Shared.Early, Shared.Work, Shared.Overtime, Shared.Single, Shared.DayNote, Shared.Units],
        },
        new RegisterReport
        {
            Key = "register", Title = "Monthly register", Question = Here, About = "One line per person, one column per day, and the sums at the end.", Icon = "table", Period = "thisMonth", MaxDays = 31, HasShift = true,
            Words = "muster roll master sheet monthly attendance register symbols periodic shift chart", Only = "Only people with absences, lateness or a missing punch",
            Lines = [O("symbol", "Result"), O("shift", "Shift"), O("inout", "In and out"), O("hours", "Hours"), O("overtime", "Overtime"), O("late", "Late and early minutes")],
            Symbols = [O(SymbolSets.Full, "All letters"), O(SymbolSets.Plain, "Few letters: left early and worked days off print as P too"), O(SymbolSets.Paid, "Paid part of the day: 1, 0.5 or 0")],
            Notes = [new("Counting", "Every day stands in exactly one of Present, One punch, Absent, Weekly off, Holiday, Leave and Duty. A worked weekly off is present, and not also a weekly off."), Shared.Single, Shared.Paid, Shared.Work, Shared.Overtime, Shared.Units],
        },
        new VisitsReport
        {
            Key = "visits", Title = "In and out register", Question = Here, About = "Every time somebody came in and went out, with the breaks in between.", Icon = "arrows-left-right", Period = "yesterday", MaxDays = 31, HasShift = true,
            Words = "movement gate register break lunch multiple in out pairs", Show = [O("all", "Everybody who came"), O("breaks", "People who went out in between")], Only = "Only days with a missing punch",
            Notes = [new("In and out", "The first punch of a day is an in, the next an out, and so on."), new("Breaks", "Time between an out and the next in, added up."), Shared.Work, Shared.DayNote, Shared.Units],
        },
        new HeadcountReport
        {
            Key = "headcount", Title = "Headcount", Question = Here, About = "How many people were expected and how many came, by unit and shift.", Icon = "users-three", Period = "today", MaxDays = 366, HasShift = true, Per = Parts,
            Words = "strength manpower department summary shift wise count dashboard", Notes = [new("Longer periods", "The numbers are the average of a day, over the days on record."), new("Expected", "People on the list without those on a weekly off, holiday, leave or duty elsewhere."), new("Came, of 100", "Of 100 expected people, how many came. People who came on their day off are counted apart."), Shared.Units],
        },
        new LateReport
        {
            Key = "late", Title = "Late and early", Question = Missing, About = "Who came late or left early, by how many minutes, and how often.", Icon = "clock-countdown", Period = "thisMonth", MaxDays = 93, HasShift = true,
            Words = "late list late coming early exit early going grace late counter", Show = [O("all", "Late or left early"), O("late", "Late"), O("early", "Left early"), O("both", "Both on one day"), O("excused", "Approved ones")], Least = new("At least", "minutes", 1),
            Notes = [Shared.Late, Shared.Early, new("Approved", "When a request for it was approved, the day is left out here. Choose \"Approved ones\" to see them."), Shared.DayNote, Shared.Units],
        },
        new AbsenceReport
        {
            Key = "absence", Title = "Absence", Question = Missing, About = "Who was absent, how many working days in a row, and who has not come back.", Icon = "calendar-x", Period = "thisMonth", MaxDays = 93, HasShift = true,
            Words = "absent list continuous consecutive long absent absentee missing", Show = [O("all", "All absences"), O("away", "People who are not back yet")], Least = new("At least", "days in a row", 1),
            Notes = [new("Days absent", "Working days without a punch, leave or duty. Weekly offs and holidays in between are not counted, and do not end the absence."), new("From", "The absence is followed up to 60 days back, so its first day can be before the period."), new("Back on", "The next day with a punch, duty or leave."), Shared.Units],
        },
        new RequestReport
        {
            Key = "leave", Title = "Leave and requests", Question = Missing, About = "Leave, duty elsewhere, missed punches and other requests, with who decided.", Icon = "calendar-check", Period = "thisMonth", MaxDays = 366, Future = true,
            Words = "leave register od on duty regularisation approval application", Show = [O("all", "All requests"), O("waiting", "Waiting"), O("approved", "Approved"), O("refused", "Rejected, withdrawn or revoked"), O("leave", "Approved leave"), O("duty", "Approved duty")],
            Notes = [new("In this list", "Every request that touches the period, even if it began before."), new("Leave days", "Days of leave the request took inside the period. A half day is 0.5."), new("Unit", "The unit the person belongs to now.")],
        },
        new SummaryReport
        {
            Key = "summary", Title = "Hours and paid days", Question = Money, About = "Present, absent, leave, hours, overtime and paid days, added up for each person or group.", Icon = "scales", Period = "lastMonth", MaxDays = 366, HasShift = true,
            Words = "monthly summary payable days total working hours average hours department total", Only = "Only lines with absences, lateness or a missing punch", Per = [O("person", "Person"), .. Parts, O("shift", "Shift"), O("date", "Day"), O("month", "Month")],
            Notes = [new("Counting", "Present, One punch, Absent, Weekly off, Holiday, Leave and Duty add up to Days. A half day is 0.5 present and 0.5 absent or leave."), Shared.Paid, Shared.Work, Shared.Overtime, Shared.Late, Shared.Early, Shared.Units],
        },
        new OvertimeReport
        {
            Key = "overtime", Title = "Overtime", Question = Money, About = "Extra hours on working days, weekly offs and holidays, and time that was worked but does not count.", Icon = "timer", Period = "thisMonth", MaxDays = 93, HasShift = true,
            Words = "ot overtime register extra hours double duty comp off", Show = [O("all", "All overtime"), O("working", "On working days"), O("dayoff", "On weekly offs and holidays"), O("uncounted", "Stayed 30 minutes or longer, not counted")], Least = new("At least", "minutes", 1),
            Notes = [Shared.Overtime, new("Stayed longer", "Time after the end of the shift. It is shown even when it does not count, so the difference can be seen."), new("What counts", "Which minutes are overtime is set under Setup, Settings, Working time, and for each person in their working rules."), Shared.DayNote, Shared.Units],
        },
        new PunchReport
        {
            Key = "punches", Title = "Punch log", Question = Record, About = "Every punch as it arrived, with its terminal, and those that did not count.", Icon = "clock-counter-clockwise", Period = "today", MaxDays = 31,
            Words = "raw data swipe log transaction attendance data unmatched refused access denied", Show = [O("counted", "Punches that count"), O("all", "All punches of known people"), O("waiting", "Waiting for a decision"), O("refused", "Refused or removed"), O("unknown", "Not matched or not allowed"), O("phone", "From phones"), O("manual", "Added by hand")],
            Notes = [new("In or out", "Worked out from the order of the punches of a day, because most terminals do not know."), new("Not matched", "Unknown numbers, faces that were not recognised, and people who are blocked or have left."), new("Unit", "The unit the person belongs to now. For unknown people it is the unit of the terminal.")],
        },
        new CorrectionReport
        {
            Key = "corrections", Title = "Corrections", Question = Record, About = "Punches that were added, moved or removed by hand: by whom, when and why.", Icon = "pencil-simple", Period = "thisMonth", MaxDays = 366,
            Words = "manual punch edited changes audit manual attendance", Show = [O("all", "All"), O("added", "Added"), O("moved", "Moved"), O("removed", "Removed")], Notes = [new("In this list", "Every single change. A punch that was moved twice stands here twice."), new("Unit", "The unit the person belongs to now.")],
        },
        new CoverageReport
        {
            Key = "coverage", Title = "Faces and terminals", Question = Record, About = "Who has no face yet, is on no terminal, or has not punched for a long time.", Icon = "user-focus", Period = null,
            Words = "enrolled not enrolled template missing never punched coverage inactive", Show = [O("problems", "People something is missing for"), O("noface", "No face"), O("noterminal", "On no terminal"), O("nopunch", "No punch for a long time"), O("everybody", "Everybody")], Least = new("No punch for", "days", 30),
            Notes = [new("Face", "Yes when a face is stored in FaceMarQ or on one of the terminals."), new("On no terminal", "People who may punch by phone do not need one."), new("As of", "The list shows how things are now, for people who work here.")],
        },
        new TerminalReport
        {
            Key = "terminals", Title = "Terminals", Question = Record, About = "Which terminals are online, how many people are on them, and what they sent.", Icon = "device-tablet", Period = "last7", MaxDays = 93,
            Words = "device status machine list offline online command jobs", Show = [O("used", "Terminals in use"), O("trouble", "Offline or with failed jobs"), O("all", "Retired ones too")], Notes = [new("State", "Offline when a terminal has not called for longer than the time under Setup, Settings, Terminals."), new("Punches", "Only people of your units are counted.")],
        },
        new PeopleReport
        {
            Key = "people", Title = "People", Question = Staff, About = "The list of people with unit, department, shift and dates. Choose the columns you need.", Icon = "address-book", Period = null,
            Words = "employee list staff master data phone list retired", Show = [O("active", "People who work here"), O("left", "People who have left"), O("all", "Everybody")], Notes = [new("As of", "Units, departments and shifts of today."), new("Years", "Full months since joining, divided by twelve. For people who left, until they left.")],
        },
        new MoveReport
        {
            Key = "joiners", Title = "Joiners and leavers", Question = Staff, About = "Who joined, who left and why, and who came back.", Icon = "user-switch", Period = "last30", MaxDays = 366,
            Words = "new employees resigned retirement retired attrition turnover exit", Show = [O("all", "All"), O("joined", "Joined or came back"), O("left", "Left")], Notes = [new("Joined", "The joining date is in the period."), new("Left", "The last day is in the period. Somebody who left and came back stands here twice."), new("Unit", "The unit the person belongs to now, or belonged to last.")],
        },
    ];

    private static readonly Dictionary<string, Report> ByKey = All.ToDictionary(r => r.Key);
    public static Report Find(string? key) => key is not null && ByKey.TryGetValue(key, out var r) ? r : throw new Problem("There is no such report.", "report", 404);
}
