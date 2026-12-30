namespace FaceMarq.People;

/// <param name="Also">Other headings that mean the same, including the ones common in other attendance systems.</param>
/// <param name="Needs">Permission without which the column is refused.</param>
/// <param name="Lists">Heading of the column on the sheet "Lists" to choose from.</param>
internal sealed record ImportColumnInfo(string Key, string Label, string Group, string Help, string[] Also, string? Needs = null, string? Lists = null, double Width = 16, bool Needed = false);

/// <summary>The columns an Excel file about people may have. The template, the check and the help text all come from here.</summary>
internal static class ImportFields
{
    private const string Basics = "Person", Job = "Unit and job", Rule = "Working rule", Secret = "Private details", Paper = "Documents", Exit = "Leaving";
    private const string Date = "As a date, or written like 27/12/2026.";

    public static readonly IReadOnlyList<ImportColumnInfo> All =
    [
        new("empNo", "Employee number", Basics, "Finds the person. A new number adds somebody.", ["emp no", "empno", "employee no", "employee code", "emp code", "ticket no"], Needed: true),
        new("name", "Name", Basics, "Needed for new people.", ["emp name", "employee name", "full name"], Width: 28, Needed: true),
        new("deviceNo", "Device number", Basics, "The number terminals know the person by. Left empty for new people, the next free one is taken.", ["id no", "idno", "device id", "machine id", "device user id"]),
        new("cardNo", "Card number", Basics, "Only if cards are used.", ["card no", "cardno", "card"]),
        new("gender", "Gender", Basics, "Male, Female or Other.", ["sex"], Lists: "Gender", Width: 11),
        new("birthDate", "Birth date", Basics, Date, ["dob", "date of birth"]),
        new("joinDate", "Joining date", Basics, $"{Date} Left empty for new people, today is used.", ["doj", "joined", "date of joining", "join date", "start date"]),
        new("phone", "Phone", Basics, "With or without +91.", ["mobile", "mobile no", "phone no", "phone number", "contact no"]),
        new("email", "E-mail", Basics, "Leave empty if there is none.", ["email", "email id", "mail"], Width: 26),
        new("phonePunch", "Phone punches", Basics, "Yes if the person may punch with their phone.", ["may punch by phone", "mobile attendance"], Lists: "Yes or no", Width: 14),

        new("unit", "Unit", Job, "Name or code. A different unit transfers the person.", ["ou", "ou name", "ou code", "oucode", "branch", "company"], Lists: "Units", Width: 24, Needed: true),
        new("unitFrom", "Unit from", Job, $"First day in the new unit. {Date} Empty means today.", ["transfer date", "unit since", "effective from"]),
        new("department", "Department", Job, "Name or code.", ["dept", "dept name"], Lists: "Departments", Width: 20),
        new("designation", "Designation", Job, "Name or code.", ["desig", "post"], Lists: "Designations", Width: 20),
        new("grade", "Grade", Job, "Name or code.", [], Lists: "Grades"),
        new("batch", "Batch", Job, "Name or code.", [], Lists: "Batches"),
        new("category", "Category", Job, "Name or code.", ["employee category"], Lists: "Categories"),

        new("mode", "Shift rule", Rule, "Fixed shift, Automatic shifts or Flexible hours. Can stay empty when one of the next two is given.", ["shift type", "shifttype"], Lists: "Shift rules", Width: 18),
        new("shift", "Shift", Rule, "Code of the fixed shift.", ["shift code", "shift name"], Lists: "Shifts"),
        new("autoGroup", "Automatic shifts", Rule, "Name of the group, if the first punch decides the shift.", ["shift group", "auto shift group", "nonshiftgroup"], Lists: "Automatic shifts", Width: 20),
        new("rest", "Weekly offs", Rule, "Such as: Sunday, 2nd and 4th Saturday. Write None for no day off.", ["week off", "weekoff", "weekly off", "rest day", "off day"], Width: 26),
        new("holidays", "Holiday calendar", Rule, "Empty means the calendar of the unit.", ["holiday group"], Lists: "Holiday calendars", Width: 20),
        new("hours", "Working hours are", Rule, "First in to last out, Every in and out, or First to last punch.", ["work hour calculation", "hours"], Lists: "Working hours", Width: 22),
        new("late", "Late counts", Rule, "Yes or No.", ["late applicable"], Lists: "Yes or no", Width: 12),
        new("overtime", "Overtime counts", Rule, "Yes or No.", ["over time applicable", "overtime applicable", "ot applicable"], Lists: "Yes or no"),
        new("onePunch", "One punch is enough", Rule, "Yes or No.", ["single punch allowed"], Lists: "Yes or no", Width: 20),
        new("early", "Early arrival counts", Rule, "Yes or No.", ["shift early as extra"], Lists: "Yes or no", Width: 20),
        new("ruleFrom", "Rule from", Rule, $"First day of a changed rule. {Date} Empty means today.", ["shift from", "rule since"]),

        new("medicalUntil", "Medical check until", Paper, Date, ["medical checkup valid upto", "medical valid upto"], Width: 20),
        new("policeUntil", "Police verification until", Paper, Date, ["police verification valid upto"], Width: 24),
        new("trainingUntil", "Safety training until", Paper, Date, ["safety training valid upto"], Width: 20),
        new("contractUntil", "Contract until", Paper, Date, ["validity date", "contract to", "valid upto"]),

        new("fatherName", "Father's or husband's name", Secret, "Full name.", ["father name", "fathers name", "guardian name"], Permissions.PeoplePrivate, Width: 26),
        new("address", "Address", Secret, "In one cell.", ["address line", "permanent address"], Permissions.PeoplePrivate, Width: 40),
        new("emergencyContact", "Emergency contact", Secret, "Name and phone.", ["alternate mobile no", "alternate phone"], Permissions.PeoplePrivate, Width: 24),
        new("pfNo", "PF number", Secret, "As on the PF account.", ["pf no", "pfno"], Permissions.PeoplePrivate),
        new("esiNo", "ESI number", Secret, "As on the ESI card.", ["esi no", "esino", "esic no"], Permissions.PeoplePrivate),
        new("uan", "UAN", Secret, "12 digits.", ["uan no"], Permissions.PeoplePrivate),
        new("panNo", "PAN", Secret, "Such as ABCDE1234F.", ["pan no", "pan number"], Permissions.PeoplePrivate),
        new("aadhaar", "Aadhaar number", Secret, "12 digits. Only the last four are kept.", ["aadhaar", "aadhar", "aadhar no", "aadhaar no", "adhar no"], Permissions.PeoplePrivate, Width: 18),
        new("maritalStatus", "Marital status", Secret, "Single, Married, Widowed or Divorced.", [], Permissions.PeoplePrivate, "Marital status"),
        new("bloodGroup", "Blood group", Secret, "Such as B+ or O-.", [], Permissions.PeoplePrivate, "Blood groups", 13),

        new("lastDay", "Last day", Exit, $"Marks the person as left after this day. {Date}", ["left on", "date of leaving", "dol", "retirement date"], Permissions.PeopleLeave),
        new("leavingReason", "Leaving reason", Exit, "Needed with a last day.", ["reason of leaving", "exit reason"], Permissions.PeopleLeave, "Leaving reasons", 20),
    ];

    public static readonly IReadOnlyDictionary<string, ImportColumnInfo> ByKey = All.ToDictionary(f => f.Key);
    private static readonly Dictionary<string, string> Headings = All.SelectMany(f => f.Also.Append(f.Label).Append(f.Key).Select(h => (Plain(h), f.Key))).DistinctBy(x => x.Item1).ToDictionary(x => x.Item1, x => x.Key);

    private static string Plain(string heading) => new([.. heading.ToLowerInvariant().Where(char.IsLetterOrDigit)]);
    public static string? Match(string heading) => Headings.GetValueOrDefault(Plain(heading));

    public static readonly IReadOnlyDictionary<string, ListKind> ListOf = new Dictionary<string, ListKind> { ["department"] = ListKind.Department, ["designation"] = ListKind.Designation, ["grade"] = ListKind.Grade, ["batch"] = ListKind.Batch, ["category"] = ListKind.Category };
    public static readonly IReadOnlyDictionary<string, DocumentKind> PaperOf = new Dictionary<string, DocumentKind> { ["medicalUntil"] = DocumentKind.Medical, ["policeUntil"] = DocumentKind.PoliceCheck, ["trainingUntil"] = DocumentKind.Training, ["contractUntil"] = DocumentKind.Contract };
    public static readonly string[] RuleKeys = ["mode", "shift", "autoGroup", "rest", "holidays", "hours", "late", "overtime", "onePunch", "early"];
    public static readonly string[] SecretKeys = [.. All.Where(f => f.Group == Secret).Select(f => f.Key)];
}
