using System.Globalization;
using FaceMarq.Reports.Api;

namespace FaceMarq.Reports;

/// <summary>One line per person and one column per day, with the sums payroll needs at the end.</summary>
internal sealed class RegisterReport : Report<RegisterReport.Row>
{
    internal sealed record Row(Person P, string Unit, IReadOnlyDictionary<DateOnly, PersonDay> Days, Tally T);

    protected override int? PersonOf(Row x) => x.P.Id;
    protected override IReadOnlyList<Grouping<Row>> Groupings { get; } = [Shared.ByUnit<Row>(x => x.Unit), .. Shared.BySorts<Row>(x => x.P)];
    protected override IReadOnlyList<Col<Row>> Cols { get; } =
    [
        Shared.Name<Row>(x => x.P), Shared.EmpNo<Row>(x => x.P), Shared.Unit<Row>(x => x.Unit, false), .. Shared.Sorts<Row>(x => x.P, false),
        Sum("present", "Present", ReportCell.Days, x => x.T.Present, 68, "Days worked, weekly offs and holidays that were worked included"),
        Sum("workedOff", "Of these on days off", ReportCell.Days, x => x.T.WorkedRest + x.T.WorkedHoliday, 104, "Worked weekly offs and holidays. They are part of Present.", false),
        Sum("single", "One punch", ReportCell.Days, x => x.T.Single, 82, "Days with one punch only. Somebody has to correct them."), Sum("absent", "Absent", ReportCell.Days, x => x.T.Absent, 66, "Working days without a punch or leave"),
        Sum("rest", "Weekly off", ReportCell.Days, x => x.T.Rest, 82, "Weekly offs that were not worked"), Sum("holiday", "Holiday", ReportCell.Days, x => x.T.Holiday, 70, "Holidays that were not worked"),
        Sum("leave", "Leave", ReportCell.Days, x => x.T.Leave, 62, "Days of leave, paid or not"), Sum("duty", "Duty", ReportCell.Days, x => x.T.Duty, 58, "On duty elsewhere"),
        Sum("late", "Late", ReportCell.Number, x => x.T.LateDays, 56, "Number of days"), Sum("early", "Left early", ReportCell.Number, x => x.T.EarlyDays, 82, "Number of days", false),
        Sum("work", "Hours", ReportCell.Hours, x => x.T.Work, 78, "Time at work"), Sum("overtime", "Overtime", ReportCell.Hours, x => x.T.Overtime, 82, "Extra time that counts"), Sum("paid", "Paid days", ReportCell.Days, x => x.T.Paid, 80, "What the days are worth together"),
    ];
    private static Col<Row> Sum(string key, string head, ReportCell type, Func<Row, object?> value, int width, string help, bool on = true) => new(key, head, type, value, width) { Sum = true, Help = help, On = on };

    protected override async Task<Found<Row>> Find(Desk desk, Choices c)
    {
        var today = desk.Clock.Today;
        List<Row> rows = [];
        foreach (var own in (await desk.Read(await desk.Days(c))).GroupBy(d => d.P))
        {
            var sum = new Tally();
            foreach (var d in own) sum.Add(d.F, desk.PaidLeave(d.F.LeaveType), today);
            if (c.Only && sum is { Absent: 0, Single: 0, LateDays: 0, EarlyDays: 0 }) continue;
            rows.Add(new Row(own.Key, own.Last().U?.Name ?? "", own.ToDictionary(d => d.F.Date), sum));
        }
        rows.Sort((a, b) => a.P.Order.CompareTo(b.P.Order));
        // one symbol alone is a coloured letter; several things below each other are plain text
        var plain = c.Lines is ["symbol"];
        var wide = c.Lines.Contains("inout") ? 86 : c.Lines.Any(l => l is "hours" or "overtime") ? 48 : 38;
        return new Found<Row>(rows)
        {
            Between = [.. Enumerable.Range(0, c.DaysLong).Select(i =>
            {
                var date = c.From.AddDays(i);
                return new Col<Row>($"d{date:yyyyMMdd}", $"{date.Day} {date.ToString("ddd", CultureInfo.InvariantCulture)[..2]}", plain ? ReportCell.Symbol : ReportCell.Lines, x => x.Days.TryGetValue(date, out var d) ? Print(d, c, today, plain) : null, wide);
            })],
            Figures = [new("People", rows.Count, ReportCell.Number, null, null), new("Present", rows.Sum(r => r.T.Present), ReportCell.Days, "ok", "days"), new("Absent", rows.Sum(r => r.T.Absent), ReportCell.Days, "absent", "days"), new("One punch", rows.Sum(r => r.T.Single), ReportCell.Days, "miss", "days"),
                new("Paid days", rows.Sum(r => r.T.Paid), ReportCell.Days, "brand", null)],
            Legend = [.. SymbolSets.Legend(c.Symbols).Select(s => new ReportSymbol(s.Symbol, s.Name)), .. c.Symbols == SymbolSets.Paid ? [] : desk.LeaveTypes.Values.Where(l => rows.Any(r => r.T.LeaveByType.ContainsKey(l.Id))).OrderBy(l => l.Code).Select(l => new ReportSymbol(l.Code, l.Name))],
        };
    }

    private static object? Print(PersonDay d, Choices c, DateOnly today, bool plain)
    {
        var symbol = SymbolSets.Print(d.F, c.Symbols, today);
        if (plain) return symbol;
        // a line without a value stays empty, so that the same thing stands at the same height in the whole register
        var lines = c.Lines.Select(l => l switch
        {
            "symbol" => symbol ?? "",
            "shift" => d.S?.Code ?? "",
            "inout" => d.F.In is { } start ? $"{start:HH:mm}{(d.F.Out is { } end ? $"–{end:HH:mm}" : "")}" : "",
            "hours" => d.F.Work is { } w ? Clocks.Hours(w) : "",
            "overtime" => d.F.Overtime > 0 ? Clocks.Hours(d.F.Overtime) : "",
            _ => d.F.LateCounted + d.F.EarlyCounted is > 0 and var m ? $"{m}" : "",
        }).ToArray();
        return lines.All(l => l == "") ? null : string.Join('\n', lines);
    }
}

internal static class Clocks
{
    public static string Hours(int minutes) => $"{(minutes < 0 ? "-" : "")}{Math.Abs(minutes) / 60}:{Math.Abs(minutes) % 60:00}";
}
