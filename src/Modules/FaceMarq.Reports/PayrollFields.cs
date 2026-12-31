using System.Globalization;
using FaceMarq.Reports.Api;

namespace FaceMarq.Reports;

/// <summary>Everything that is known about one person in the month.</summary>
internal sealed record PayPerson(Person P, string Unit, Tally T, EmployeePrivate? Private, IReadOnlyDictionary<int, Fact> Days);
/// <summary>One line of the file: a person, or one of their days or punches.</summary>
internal sealed record PayLine(PayPerson Who, Fact? Day, string? Shift, DateTime? At, Direction Direction, string? Terminal);

/// <summary>One value that can stand in the file.</summary>
/// <param name="Repeat">The field is a row of columns, one for each day of the month.</param>
internal sealed record PayField(string Key, string Head, string Group, ReportCell Type, Func<PayLine, object?> Of, string? Help = null, bool Private = false, bool Repeat = false);

internal static class PayFields
{
    public const string DayLetters = "letters";
    private const string Who = "Person", Count = "Days", Time = "Hours", Leave = "Leave by type", OfDay = "Day", OfPunch = "Punch";

    public static List<PayField> For(PayrollRow row, DateOnly month, IEnumerable<LeaveType> leave)
    {
        List<PayField> list =
        [
            new("empNo", "Emp No", Who, ReportCell.Text, l => l.Who.P.EmpNo), new("name", "Name", Who, ReportCell.Text, l => l.Who.P.Name), new("number", "Terminal No", Who, ReportCell.Text, l => l.Who.P.DeviceNo?.ToString(CultureInfo.InvariantCulture)), new("card", "Card", Who, ReportCell.Text, l => l.Who.P.CardNo),
            new("unit", "Unit", Who, ReportCell.Text, l => l.Who.Unit), new("department", "Department", Who, ReportCell.Text, l => l.Who.P.Department), new("designation", "Designation", Who, ReportCell.Text, l => l.Who.P.Designation), new("category", "Category", Who, ReportCell.Text, l => l.Who.P.Category),
            new("grade", "Grade", Who, ReportCell.Text, l => l.Who.P.Grade), new("batch", "Batch", Who, ReportCell.Text, l => l.Who.P.Batch), new("joined", "Joined", Who, ReportCell.Date, l => l.Who.P.JoinDate), new("left", "Left on", Who, ReportCell.Date, l => l.Who.P.LeftOn),
            new("pf", "PF No", Who, ReportCell.Text, l => l.Who.Private?.PfNo, Private: true), new("esi", "ESI No", Who, ReportCell.Text, l => l.Who.Private?.EsiNo, Private: true), new("uan", "UAN", Who, ReportCell.Text, l => l.Who.Private?.Uan, Private: true),
            new("month", "Month", Who, ReportCell.Text, _ => month.ToString("yyyy-MM", CultureInfo.InvariantCulture)), new("first", "First day", Who, ReportCell.Date, _ => month), new("last", "Last day", Who, ReportCell.Date, _ => month.AddMonths(1).AddDays(-1)),
        ];
        if (row == PayrollRow.Person)
        {
            PayField Days(string key, string head, Func<Tally, decimal> of, string? help = null) => new(key, head, Count, ReportCell.Days, l => of(l.Who.T), help);
            PayField Hours(string key, string head, Func<Tally, int> of, string? help = null) => new(key, head, Time, ReportCell.Hours, l => of(l.Who.T), help);
            list.AddRange(
            [
                Days("paid", "Paid days", t => t.Paid, "What the days are worth together"), Days("unpaid", "Unpaid days", t => t.Unpaid), Days("days", "Days on record", t => t.Days), Days("present", "Present", t => t.Present, "Worked weekly offs and holidays included"),
                Days("workedRest", "Worked weekly offs", t => t.WorkedRest, "Part of Present"), Days("workedHoliday", "Worked holidays", t => t.WorkedHoliday, "Part of Present"), Days("half", "Half days", t => t.HalfDays), Days("single", "One punch", t => t.Single), Days("absent", "Absent", t => t.Absent),
                Days("rest", "Weekly offs", t => t.Rest, "Not worked"), Days("holiday", "Holidays", t => t.Holiday, "Not worked"), Days("duty", "On duty elsewhere", t => t.Duty), Days("leave", "Leave", t => t.Leave), Days("paidLeave", "Paid leave", t => t.PaidLeave), Days("unpaidLeave", "Unpaid leave", t => t.Leave - t.PaidLeave),
                Days("lateDays", "Late days", t => t.LateDays), Days("earlyDays", "Days left early", t => t.EarlyDays),
                Hours("work", "Hours", t => t.Work, "Time at work"), Hours("overtime", "Overtime", t => t.Overtime, "All three kinds together"), Hours("overtimeNormal", "Overtime on working days", t => t.NormalOvertime), Hours("overtimeRest", "Overtime on weekly offs", t => t.RestOvertime),
                Hours("overtimeHoliday", "Overtime on holidays", t => t.HolidayOvertime), Hours("lateMinutes", "Time late", t => t.LateMinutes), Hours("earlyMinutes", "Time early", t => t.EarlyMinutes),
                .. leave.OrderBy(t => t.Code).Select(t => new PayField($"leave:{t.Id}", $"{t.Code} days", Leave, ReportCell.Days, l => l.Who.T.LeaveByType.GetValueOrDefault(t.Id), t.Name)),
                new(DayLetters, "Letter of every day", OfDay, ReportCell.Text, _ => null, "One column for each day of the month, with your own codes", Repeat: true),
            ]);
        }
        if (row == PayrollRow.Day)
            list.AddRange(
            [
                new("date", "Date", OfDay, ReportCell.Date, l => l.Day!.Date), new("symbol", "Result", OfDay, ReportCell.Text, l => l.Day!.Symbol, "With your own codes"), new("shift", "Shift", OfDay, ReportCell.Text, l => l.Shift), new("in", "In", OfDay, ReportCell.Time, l => l.Day!.In), new("out", "Out", OfDay, ReportCell.Time, l => l.Day!.Out),
                new("dayPaid", "Paid", OfDay, ReportCell.Days, l => l.Day!.Pay, "Part of the day that is paid"), new("dayLeave", "Leave", OfDay, ReportCell.Days, l => l.Day!.LeaveDays), new("dayWork", "Hours", OfDay, ReportCell.Hours, l => l.Day!.Work), new("dayOvertime", "Overtime", OfDay, ReportCell.Hours, l => l.Day!.Overtime),
                new("dayLate", "Late", OfDay, ReportCell.Hours, l => l.Day!.LateCounted), new("dayEarly", "Left early", OfDay, ReportCell.Hours, l => l.Day!.EarlyCounted),
            ]);
        if (row == PayrollRow.Punch)
            list.AddRange(
            [
                new("punchDate", "Date", OfPunch, ReportCell.Date, l => DateOnly.FromDateTime(l.At!.Value)), new("punchTime", "Time", OfPunch, ReportCell.Time, l => l.At), new("punchAt", "Date and time", OfPunch, ReportCell.Moment, l => l.At),
                new("direction", "In or out", OfPunch, ReportCell.Text, l => l.Direction switch { Direction.In => "In", Direction.Out => "Out", _ => null }), new("terminal", "Terminal", OfPunch, ReportCell.Text, l => l.Terminal), new("dayOf", "Counts for", OfPunch, ReportCell.Date, l => l.Day?.Date),
            ]);
        return list;
    }

    /// <summary>The columns of the file, in the order of the layout.</summary>
    public static List<Col<PayLine>> Columns(PayrollLayout layout, IReadOnlyList<PayField> fields, DateOnly month, Func<string, bool> can)
    {
        List<Col<PayLine>> cols = [];
        string? Code(string? symbol) => symbol is null ? null : layout.Codes.TryGetValue(symbol, out var own) && own != "" ? own : symbol;
        foreach (var c in layout.Columns)
        {
            // a leave type may be gone, and private numbers need their own permission
            if (fields.FirstOrDefault(f => f.Key == c.Field) is not { } f || f.Private && !can(Permissions.PeoplePrivate)) continue;
            if (f.Repeat)
            {
                for (var d = 1; d <= DateTime.DaysInMonth(month.Year, month.Month); d++) { var day = d; cols.Add(new Col<PayLine>($"d{day}", day.ToString(CultureInfo.InvariantCulture), ReportCell.Text, l => l.Who.Days.TryGetValue(day, out var x) ? Code(x.Symbol) : null, 44)); }
                continue;
            }
            var of = f.Key switch
            {
                "empNo" => l => Pad((string?)f.Of(l), layout.Digits),
                "symbol" => l => Code((string?)f.Of(l)),
                _ when f.Type == ReportCell.Hours && layout.Decimals => l => f.Of(l) is int m ? Math.Round(m / 60m, 2, MidpointRounding.AwayFromZero) : null,
                _ => f.Of,
            };
            cols.Add(new Col<PayLine>($"{f.Key}.{cols.Count}", c.Head, f.Type == ReportCell.Hours && layout.Decimals ? ReportCell.Days : f.Type, of, f.Type switch { ReportCell.Text => f.Key is "name" or "unit" or "terminal" ? 170 : 110, ReportCell.Moment => 150, ReportCell.Date => 104, _ => 92 }));
        }
        return cols;
    }

    /// <summary>"42" becomes "000042" for payroll programs that want a fixed length. Numbers with letters stay as they are.</summary>
    public static string? Pad(string? number, int digits) => number is { Length: > 0 } && number.All(char.IsAsciiDigit) ? number.PadLeft(digits, '0') : number;

    private static PayrollLayout Layout(string id, string name, PayrollRow row, params (string Field, string Head)[] columns) => new(id, name, row, [.. columns.Select(c => new PayrollColumn(c.Field, c.Head))], true, false, 0, "comma", "yyyy-MM-dd", new Dictionary<string, string>());
    /// <summary>What everybody can start from, until somebody changes the list.</summary>
    public static List<PayrollLayout> Usual =>
    [
        Layout("month", "Month in one line", PayrollRow.Person, ("empNo", "Emp No"), ("name", "Name"), ("unit", "Unit"), ("department", "Department"), ("present", "Present"), ("rest", "Weekly offs"), ("holiday", "Holidays"), ("paidLeave", "Paid leave"), ("unpaidLeave", "Unpaid leave"), ("duty", "On duty"), ("absent", "Absent"), ("single", "One punch"),
            ("paid", "Paid days"), ("unpaid", "Unpaid days"), ("work", "Hours"), ("overtime", "Overtime")),
        Layout("letters", "Letter of every day", PayrollRow.Person, ("empNo", "Emp No"), ("name", "Name"), (DayLetters, "Days"), ("paid", "Paid days"), ("overtime", "Overtime")),
        Layout("days", "One line per day", PayrollRow.Day, ("empNo", "Emp No"), ("date", "Date"), ("shift", "Shift"), ("in", "In"), ("out", "Out"), ("symbol", "Result"), ("dayPaid", "Paid"), ("dayWork", "Hours"), ("dayOvertime", "Overtime")),
        Layout("punches", "Every punch", PayrollRow.Punch, ("empNo", "Emp No"), ("punchDate", "Date"), ("punchTime", "Time"), ("direction", "In or out"), ("terminal", "Terminal")),
    ];
}
