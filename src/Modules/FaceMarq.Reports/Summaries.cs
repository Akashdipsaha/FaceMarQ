using System.Globalization;
using FaceMarq.Reports.Api;

namespace FaceMarq.Reports;

/// <summary>Hours and paid days added up: by person, or by whatever people are sorted by.</summary>
internal sealed class SummaryReport : Report<SummaryReport.Row>
{
    internal sealed record Row(Person? P, IComparable? Order, string Title, string Unit, int People, Tally T);

    protected override int? PersonOf(Row x) => x.P?.Id;
    protected override IReadOnlyList<Grouping<Row>> Groupings { get; } = [Shared.ByUnit<Row>(x => x.Unit), .. Shared.BySorts<Row>(x => x.P ?? Nobody)];
    private static readonly Person Nobody = new();
    private static readonly HashSet<string> OfPerson = ["empNo", "unit", "department", "designation", "category", "grade", "batch"];

    protected override IReadOnlyList<Col<Row>> Cols { get; } =
    [
        new("name", "Name", ReportCell.Text, x => x.Title, 200) { Pin = true }, Shared.EmpNo<Row>(x => x.P ?? Nobody), Shared.Unit<Row>(x => x.Unit), .. Shared.Sorts<Row>(x => x.P ?? Nobody),
        new("people", "People", ReportCell.Number, x => x.People, 74) { Sum = true, Help = "People with at least one day in the period" },
        Sum("days", "Days", ReportCell.Days, x => x.T.Days, 62, "Days on record. The next columns up to Duty add up to it."), Sum("present", "Present", ReportCell.Days, x => x.T.Present, 74, "Days worked, weekly offs and holidays that were worked included. A half day counts as 0.5."),
        Sum("workedRest", "Worked weekly offs", ReportCell.Days, x => x.T.WorkedRest, 104, "Part of Present", false), Sum("workedHoliday", "Worked holidays", ReportCell.Days, x => x.T.WorkedHoliday, 96, "Part of Present", false), Sum("half", "Half days", ReportCell.Number, x => x.T.HalfDays, 80, "How many days were half days", false),
        Sum("single", "One punch", ReportCell.Days, x => x.T.Single, 86, "Hours unknown until somebody corrects the day"), Sum("absent", "Absent", ReportCell.Days, x => x.T.Absent, 72, "Working days without a punch or leave"),
        Sum("rest", "Weekly off", ReportCell.Days, x => x.T.Rest, 86, "Weekly offs that were not worked"), Sum("holiday", "Holiday", ReportCell.Days, x => x.T.Holiday, 76, "Holidays that were not worked"), Sum("leave", "Leave", ReportCell.Days, x => x.T.Leave, 66, "Days of leave, paid or not"),
        Sum("duty", "Duty", ReportCell.Days, x => x.T.Duty, 60, "On duty elsewhere"), Sum("lateDays", "Late", ReportCell.Number, x => x.T.LateDays, 60, "Number of days"), Sum("lateMinutes", "Time late", ReportCell.Hours, x => x.T.LateMinutes, 82, "All late minutes together"),
        Sum("earlyDays", "Left early", ReportCell.Number, x => x.T.EarlyDays, 82, "Number of days"), Sum("earlyMinutes", "Time early", ReportCell.Hours, x => x.T.EarlyMinutes, 86, "All early minutes together", false), Sum("work", "Hours", ReportCell.Hours, x => x.T.Work, 84, "Time at work"),
        new("average", "Hours a day", ReportCell.Hours, x => Average(x.T.Work, x.T.DaysWithHours), 94) { Help = "Average of the days whose hours are known", Total = rows => Average(rows.Sum(r => r.T.Work), rows.Sum(r => r.T.DaysWithHours)) },
        Sum("overtime", "Overtime", ReportCell.Hours, x => x.T.Overtime, 86, "Extra time that counts"), Sum("overtimeOff", "Of it on days off", ReportCell.Hours, x => x.T.RestOvertime + x.T.HolidayOvertime, 110, "Overtime on weekly offs and holidays", false),
        Sum("paid", "Paid days", ReportCell.Days, x => x.T.Paid, 84, "What the days are worth together"), Sum("unpaid", "Unpaid days", ReportCell.Days, x => x.T.Unpaid, 94, "Days on record that are not paid"),
    ];
    private static Col<Row> Sum(string key, string head, ReportCell type, Func<Row, object?> value, int width, string help, bool on = true) => new(key, head, type, value, width) { Sum = true, Help = help, On = on };
    private static object? Average(int minutes, int days) => days == 0 ? null : (int)Math.Round((decimal)minutes / days, MidpointRounding.AwayFromZero);

    protected override Col<Row>? Adapt(Col<Row> col, Choices c) => c.Per == "person" ? col.Key == "people" ? null : col : OfPerson.Contains(col.Key) ? null : col.Key == "name" ? col with { Head = Per.First(p => p.Value == c.Per).Label } : col;

    protected override async Task<Found<Row>> Find(Desk desk, Choices c)
    {
        var today = desk.Clock.Today;
        var days = await desk.Days(c);
        var people = await desk.People(await days.Select(d => d.EmployeeId).Distinct().ToListAsync());
        Dictionary<object, (Person? P, IComparable? Order, string Title, int Unit, HashSet<int> People, Tally T)> parts = [];
        // read as a stream: a year of a large company is never in memory at once
        await foreach (var f in Desk.Facts(days.OrderBy(d => d.Date)).AsAsyncEnumerable())
        {
            var p = people[f.Person];
            var (key, order, title) = KeyOf(p, f, c.Per, desk);
            if (!parts.TryGetValue(key, out var part)) part = (c.Per == "person" ? p : null, order, title, f.Unit, [], new Tally());
            part.Unit = f.Unit;
            part.People.Add(f.Person);
            part.T.Add(f, desk.PaidLeave(f.LeaveType), today);
            parts[key] = part;
        }
        var rows = parts.Values.Where(p => !c.Only || p.T.Absent + p.T.Single + p.T.LateDays + p.T.EarlyDays > 0).Select(p => new Row(p.P, p.Order, p.Title, desk.UnitName(p.Unit), p.People.Count, p.T)).ToList();
        rows.Sort((a, b) => a.Order is string x && b.Order is string y ? Order.Text.Compare(x, y) : a.Order is null ? 1 : b.Order is null ? -1 : a.Order.CompareTo(b.Order));
        return new Found<Row>(rows)
        {
            Figures = [new("People", parts.Values.SelectMany(p => p.People).Distinct().Count(), ReportCell.Number, null, null), new("Paid days", rows.Sum(r => r.T.Paid), ReportCell.Days, "brand", null), new("Hours", rows.Sum(r => r.T.Work), ReportCell.Hours, null, null),
                new("Overtime", rows.Sum(r => r.T.Overtime), ReportCell.Hours, null, null), new("Days with one punch", rows.Sum(r => r.T.Single), ReportCell.Days, "miss", "to be corrected")],
            Warning = rows.Any(r => !r.T.AddsUp) ? $"For {(rows.Count(r => !r.T.AddsUp) is 1 ? "1 line" : $"{rows.Count(r => !r.T.AddsUp)} lines")} the groups add up to more than the days, because leave was booked on days that were worked or off." : null,
        };
    }

    private static (object Key, IComparable? Order, string Title) KeyOf(Person p, Fact f, string per, Desk desk)
    {
        (object, IComparable?, string) By(string? text) => (text ?? "", text, text ?? "Not set");
        return per switch
        {
            "person" => (p.Id, p.Order, p.Name), "unit" => By(desk.UnitName(f.Unit)), "department" => By(p.Department), "designation" => By(p.Designation), "category" => By(p.Category), "grade" => By(p.Grade), "batch" => By(p.Batch),
            "shift" => By((f.Shift ?? f.Planned) is { } s && desk.Shifts.TryGetValue(s, out var shift) ? $"{shift.Code} · {shift.Name}" : null),
            "month" => (f.Date.Year * 100 + f.Date.Month, f.Date.Year * 100 + f.Date.Month, f.Date.ToString("MMMM yyyy", CultureInfo.InvariantCulture)),
            _ => (f.Date, f.Date, f.Date.ToString("ddd, d MMM yyyy", CultureInfo.InvariantCulture)),
        };
    }
}

/// <summary>How many people were due and how many came, by unit and shift. Longer periods show the average of a day.</summary>
internal sealed class HeadcountReport : Report<HeadcountReport.Row>
{
    internal sealed class Heads
    {
        public int All, Due, Came, Extra, Absent, Away, Off, Open;
        public Heads Add(Fact f, DateOnly today)
        {
            All++;
            if (f.DayOff && f.Here) Extra++;
            else if (f.Code == DayCode.OnDuty || f.LeaveDays >= 1) Away++;
            else if (f.DayOff) Off++;
            else
            {
                Due++;
                if (f.Here) Came++;
                else if (f.LeaveDays > 0 || f.Date < today) Absent++;
                else Open++;
            }
            return this;
        }
    }
    internal sealed record Row(string Part, string Shift, int Starts, Heads H, int Days);

    protected override int? PersonOf(Row x) => null;
    protected override IReadOnlyList<Grouping<Row>> Groupings { get; } = [Shared.Text<Row>("part", "Unit", x => x.Part), new("shift", "Shift", x => (x.Starts, x.Shift))];
    protected override IReadOnlyList<Col<Row>> Cols { get; } =
    [
        new("part", "Unit", ReportCell.Text, x => x.Part, 200) { Pin = true }, new("shift", "Shift", ReportCell.Text, x => x.Shift, 150),
        Heads_("all", "On the list", x => x.All, 100, "Everybody whose day belongs to this unit and shift"), Heads_("due", "Expected", x => x.Due, 90, "On the list, without people on a day off, on leave or on duty elsewhere"), Heads_("came", "Came", x => x.Came, 76, "Expected, and punched"),
        Heads_("absent", "Absent", x => x.Absent, 80, "Expected, and never came"), Heads_("open", "Not in yet", x => x.Open, 92, "Expected today, and not here so far", false),
        Heads_("extra", "Came on a day off", x => x.Extra, 128, "Punched on a weekly off or holiday"), Heads_("away", "Leave and duty", x => x.Away, 112, "On leave or on duty elsewhere"), Heads_("off", "Day off", x => x.Off, 80, "Weekly off or holiday"),
        new("rate", "Came, of 100", ReportCell.Number, x => Rate(x.H.Came, x.H.Due), 104) { Help = "How many of 100 expected people came", Total = rows => Rate(rows.Sum(r => r.H.Came), rows.Sum(r => r.H.Due)) },
    ];
    private static Col<Row> Heads_(string key, string head, Func<Heads, int> of, int width, string help, bool on = true) => new(key, head, ReportCell.Days, x => PerDay(of(x.H), x.Days), width) { Help = help, On = on, Total = rows => PerDay(rows.Sum(r => of(r.H)), rows[0].Days) };
    public static object PerDay(int sum, int days) => Math.Round((decimal)sum / Math.Max(1, days), 1, MidpointRounding.AwayFromZero);
    private static object? Rate(int came, int due) => due == 0 ? null : (int)Math.Round(100m * came / due, MidpointRounding.AwayFromZero);

    protected override Col<Row>? Adapt(Col<Row> col, Choices c) => col.Key == "part" ? col with { Head = Per.First(p => p.Value == c.Per).Label } : col.Key == "open" && c.To == c.From && c.Period == "today" ? col with { On = true } : col;

    protected override async Task<Found<Row>> Find(Desk desk, Choices c)
    {
        var today = desk.Clock.Today;
        var days = await desk.Days(c);
        var people = await desk.People(await days.Select(d => d.EmployeeId).Distinct().ToListAsync());
        Dictionary<(string Part, int? Shift), Heads> parts = [];
        Dictionary<DateOnly, (int Came, int Absent)> perDay = [];
        await foreach (var f in Desk.Facts(days).AsAsyncEnumerable())
        {
            var p = people[f.Person];
            var part = c.Per switch { "department" => p.Department, "designation" => p.Designation, "category" => p.Category, "grade" => p.Grade, "batch" => p.Batch, _ => desk.UnitName(f.Unit) } ?? "Not set";
            var key = (part, f.Shift ?? f.Planned);
            (parts.TryGetValue(key, out var h) ? h : parts[key] = new Heads()).Add(f, today);
            var d = perDay.GetValueOrDefault(f.Date);
            perDay[f.Date] = (d.Came + (f.Here ? 1 : 0), d.Absent + (f.Absent && f.Date < today ? 1 : 0));
        }
        var count = Math.Max(1, perDay.Count);
        var rows = parts.Select(p => p.Key.Shift is { } id && desk.Shifts.TryGetValue(id, out var s) ? new Row(p.Key.Part, $"{s.Code} · {s.Name}", s.StartsAt, p.Value, count) : new Row(p.Key.Part, "Without shift", 9999, p.Value, count)).ToList();
        rows.Sort((a, b) => Order.Text.Compare(a.Part, b.Part) is var n and not 0 ? n : a.Starts != b.Starts ? a.Starts.CompareTo(b.Starts) : Order.Text.Compare(a.Shift, b.Shift));
        decimal Average(Func<Heads, int> of) => (decimal)PerDay(rows.Sum(r => of(r.H)), count);
        var note = count > 1 ? "a day" : null;
        return new Found<Row>(rows)
        {
            Figures = [new("Expected", Average(h => h.Due), ReportCell.Days, null, note), new("Came", Average(h => h.Came), ReportCell.Days, "ok", note), new("Absent", Average(h => h.Absent), ReportCell.Days, "absent", note), new("Came on a day off", Average(h => h.Extra), ReportCell.Days, null, note), new("Leave and duty", Average(h => h.Away), ReportCell.Days, "leave", note)],
            Chart = Charts.ByDay("People who came and people who were absent, by day", c, false, [new("Came", "ok"), new("Absent", "absent")], perDay.SelectMany(d => new[] { (d.Key, 0, (decimal)d.Value.Came), (d.Key, 1, (decimal)d.Value.Absent) })),
        };
    }
}
