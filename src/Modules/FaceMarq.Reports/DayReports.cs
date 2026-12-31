using FaceMarq.Reports.Api;

namespace FaceMarq.Reports;

/// <summary>What the reports with one line per person and day have in common.</summary>
internal abstract class DayReport : Report<PersonDay>
{
    protected override int? PersonOf(PersonDay x) => x.P.Id;
    protected override DateOnly? DateOf(PersonDay x) => x.F.Date;
    protected static string UnitOf(PersonDay x) => x.U?.Name ?? "";
    private static readonly Grouping<PersonDay>[] Usual =
    [
        Shared.ByDate<PersonDay>(x => x.F.Date), Shared.ByPerson<PersonDay>(x => x.P), Shared.ByUnit<PersonDay>(UnitOf), .. Shared.BySorts<PersonDay>(x => x.P),
        Shared.Text<PersonDay>("shift", "Shift", x => x.S is { } s ? $"{s.Code} · {s.Name}" : null),
    ];
    protected override IReadOnlyList<Grouping<PersonDay>> Groupings => Usual;

    protected static readonly Col<PersonDay> Date = new("date", "Day", ReportCell.Date, x => x.F.Date, 104) { Pin = true };
    protected static readonly Col<PersonDay> Shift = new("shift", "Shift", ReportCell.Text, x => x.S?.Code, 64) { Help = "The shift that was worked, or the planned one when nobody came." };
    protected static readonly Col<PersonDay> Starts = new("starts", "Starts", ReportCell.Time, x => x.S is { EarlyBefore: not null } s ? x.F.Date.ToDateTime(default).AddMinutes(s.StartsAt) : null, 70) { On = false, Help = "Start of the shift" };
    protected static readonly Col<PersonDay> Ends = new("ends", "Ends", ReportCell.Time, x => x.S is { EarlyBefore: not null } s ? x.F.Date.ToDateTime(default).AddMinutes(s.EndsAt + (s.EndsAt <= s.StartsAt && s.StartsAt != 0 ? 1440 : 0)) : null, 74) { On = false, Help = "End of the shift" };
    protected static readonly Col<PersonDay> In = new("in", "In", ReportCell.Time, x => x.F.In, 64) { Help = "First punch of the day" };
    protected static readonly Col<PersonDay> Out = new("out", "Out", ReportCell.Time, x => x.F.Out, 72) { Help = "Last punch of the day. Empty when there was only one." };
    protected static readonly Col<PersonDay> Late = new("late", "Late", ReportCell.Minutes, x => Positive(x.F.LateCounted), 64) { Sum = true, Help = "Minutes after the start of the shift" };
    protected static readonly Col<PersonDay> Early = new("early", "Left early", ReportCell.Minutes, x => Positive(x.F.EarlyCounted), 86) { Sum = true, Help = "Minutes before the end of the shift" };
    protected static readonly Col<PersonDay> Work = new("work", "Hours", ReportCell.Hours, x => x.F.Work, 74) { Sum = true, Help = "Time at work" };
    protected static readonly Col<PersonDay> Overtime = new("overtime", "Overtime", ReportCell.Hours, x => Positive(x.F.Overtime), 84) { Sum = true, Help = "Extra time that counts" };
    protected static readonly Col<PersonDay> Paid = new("paid", "Paid", ReportCell.Days, x => x.F.Pay, 60) { Sum = true, On = false, Help = "Part of the day that is paid" };
    protected static int? Positive(int minutes) => minutes > 0 ? minutes : null;
    protected static IReadOnlyList<ReportSymbol> Legend(string set = SymbolSets.Full) => [.. SymbolSets.Legend(set).Select(s => new ReportSymbol(s.Symbol, s.Name))];
}

/// <summary>Everybody, one line per day.</summary>
internal sealed class DailyReport : DayReport
{
    protected override IReadOnlyList<Col<PersonDay>> Cols { get; } =
    [
        Date, Shared.Name<PersonDay>(x => x.P), Shared.EmpNo<PersonDay>(x => x.P), Shared.Unit<PersonDay>(UnitOf), .. Shared.Sorts<PersonDay>(x => x.P), Shift, Starts, Ends, In, Out, Late, Early, Work, Overtime, Paid,
        new("symbol", "Result", ReportCell.Symbol, x => x.F.Symbol, 74) { Help = "The letters are explained below the table." },
        new("corrected", "Corrected", ReportCell.YesNo, x => x.F.Corrected ? true : null, 90) { On = false, Help = "Somebody added, moved or removed a punch." },
    ];

    protected override async Task<Found<PersonDay>> Find(Desk desk, Choices c)
    {
        var today = desk.Clock.Today;
        var all = await desk.Read(await desk.Days(c));
        // today only those are absent who should be here by now, as on the start page
        var missing = c.From <= today && c.To >= today ? (await new Board(desk.Db, desk.Clock, desk.Settings).Stand(today))["Absent"].ToHashSet() : [];
        bool Absent(Fact f) => f.Date == today ? missing.Contains(f.Person) : f.Absent;
        // the figures describe everybody, the list only those who were asked for
        var rows = all.Where(x => (Fits(x.F, c.Show, today) || c.Show == "absent" && Absent(x.F)) && (!c.Only || NeedsLook(x.F, today))).Select(x => x.F.Date == today ? x with { F = x.F with { Symbol = SymbolSets.Print(x.F, SymbolSets.Full, today) ?? "" } } : x).ToList();
        var sum = new Tally();
        foreach (var x in all) sum.Add(x.F, desk.PaidLeave(x.F.LeaveType), today);
        return new Found<PersonDay>(rows)
        {
            Figures =
            [
                new("Came", sum.Present + sum.Single, ReportCell.Days, "ok", c.DaysLong > 1 ? "days worked" : $"of {all.Count} people"), new("Absent", sum.Absent + all.Count(x => x.F.Date == today && Absent(x.F)), ReportCell.Days, "absent", null), new("Late", sum.LateDays, ReportCell.Number, "late", null),
                new("One punch", sum.Single, ReportCell.Days, "miss", null), new("Leave and duty", sum.Leave + sum.Duty, ReportCell.Days, "leave", null), new("Day off", sum.Rest + sum.Holiday, ReportCell.Days, "away", null),
            ],
            Chart = Charts.ByDay("People who came and people who were absent, by day", c, false, [new("Came", "ok"), new("Absent", "absent")],
                all.SelectMany(x => new[] { (x.F.Date, 0, x.F.Here ? 1m : 0m), (x.F.Date, 1, Absent(x.F) ? 1m : 0m) })),
            Legend = Legend(),
        };
    }

    public static bool NeedsLook(Fact f, DateOnly today) => f.LateCounted > 0 || f.EarlyCounted > 0 || f.Date < today && f.Absent || f.Code == DayCode.OnePunch && !f.AtWork;
    public static bool Fits(Fact f, string show, DateOnly today) => show switch
    {
        "present" => f.Here, "absent" => f.Absent && f.Date < today, "late" => f.LateCounted > 0, "early" => f.EarlyCounted > 0, "single" => f.Code == DayCode.OnePunch && !f.AtWork,
        "dayoff" => f.DayOff && f.Here, "leave" => f.LeaveDays > 0 || f.Code == DayCode.OnDuty, "corrected" => f.Corrected, _ => true,
    };
}

/// <summary>Every visit of a day, with the breaks between them.</summary>
internal sealed class VisitsReport : Report<VisitsReport.Row>
{
    internal sealed record Row(PersonDay D, Visits V, string? FirstAt, string? LastAt);

    protected override int? PersonOf(Row x) => x.D.P.Id;
    protected override DateOnly? DateOf(Row x) => x.D.F.Date;
    protected override IReadOnlyList<Grouping<Row>> Groupings { get; } = [Shared.ByDate<Row>(x => x.D.F.Date), Shared.ByPerson<Row>(x => x.D.P), Shared.ByUnit<Row>(x => x.D.U?.Name ?? ""), .. Shared.BySorts<Row>(x => x.D.P)];
    protected override IReadOnlyList<Col<Row>> Cols { get; } =
    [
        new("date", "Day", ReportCell.Date, x => x.D.F.Date, 104) { Pin = true }, Shared.Name<Row>(x => x.D.P), Shared.EmpNo<Row>(x => x.D.P), Shared.Unit<Row>(x => x.D.U?.Name ?? "", false), .. Shared.Sorts<Row>(x => x.D.P),
        new("shift", "Shift", ReportCell.Text, x => x.D.S?.Code, 64), new("terminalIn", "First at", ReportCell.Text, x => x.FirstAt, 150) { On = false, Help = "Terminal of the first punch" }, new("terminalOut", "Last at", ReportCell.Text, x => x.LastAt, 150) { On = false, Help = "Terminal of the last punch" },
        new("visits", "Visits", ReportCell.Number, x => x.V.Pairs.Count, 66) { On = false, Help = "How often the person came in" },
        new("break", "Breaks", ReportCell.Hours, x => x.V.Break > 0 ? x.V.Break : null, 74) { Sum = true, Help = "Time between going out and coming back in" },
        new("work", "Hours", ReportCell.Hours, x => x.D.F.Work, 74) { Sum = true, Help = "Time at work, as the person's working rules count it" },
    ];

    protected override async Task<Found<Row>> Find(Desk desk, Choices c)
    {
        var days = (await desk.Days(c)).Where(d => d.Punches > 0);
        if (c.Show == "breaks") days = days.Where(d => d.Punches > 2);
        if (c.Only) { var today = desk.Clock.Today; days = days.Where(d => d.Punches % 2 == 1 && d.Date < today); }
        var list = await desk.Read(days);
        // the days were already limited to units of this user; their punches come with them
        var punches = (await desk.Db.Punches.IgnoreQueryFilters().AsNoTracking().Where(p => p.State == PunchState.Counted && p.Day >= c.From && p.Day <= c.To && days.Any(d => d.EmployeeId == p.EmployeeId && d.Date == p.Day))
            .OrderBy(p => p.At).ThenBy(p => p.Id).Select(p => new { p.EmployeeId, p.Day, p.At, p.TerminalId }).ToListAsync()).ToLookup(p => (p.EmployeeId, p.Day));
        var terminals = await desk.Db.Terminals.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name);
        string? At(int? id) => id is { } t ? terminals.GetValueOrDefault(t) : null;
        var rows = list.ConvertAll(d => { var own = punches[(d.P.Id, d.F.Date)].ToList(); return new Row(d, Visits.Of([.. own.Select(p => p.At)]), At(own.FirstOrDefault()?.TerminalId), own.Count > 1 ? At(own[^1].TerminalId) : null); });
        // as many pairs of columns as the busiest day needs
        var most = Math.Clamp(rows.Count == 0 ? 1 : rows.Max(r => r.V.Pairs.Count), 1, 12);
        return new Found<Row>(rows)
        {
            Between = [.. Enumerable.Range(0, most).SelectMany(i => new Col<Row>[]
            {
                new($"in{i + 1}", most == 1 ? "In" : $"In {i + 1}", ReportCell.Time, x => i < x.V.Pairs.Count ? x.V.Pairs[i].In : null, 66),
                new($"out{i + 1}", most == 1 ? "Out" : $"Out {i + 1}", ReportCell.Time, x => i < x.V.Pairs.Count ? x.V.Pairs[i].Out : null, 72),
            })],
            Figures = [new("Days", rows.Count, ReportCell.Number, null, null), new("Left again during the day", rows.Count(r => r.V.Pairs.Count > 1), ReportCell.Number, null, null), new("Breaks", rows.Sum(r => r.V.Break), ReportCell.Hours, null, null),
                new("Last punch missing", rows.Count(r => r.D.F.Punches % 2 == 1 && r.D.F.Date < desk.Clock.Today), ReportCell.Number, "miss", null)],
        };
    }
}

/// <summary>Who came late or left early, how much, and how often.</summary>
internal sealed class LateReport : DayReport
{
    protected override IReadOnlyList<Col<PersonDay>> Cols { get; } =
    [
        Date, Shared.Name<PersonDay>(x => x.P), Shared.EmpNo<PersonDay>(x => x.P), Shared.Unit<PersonDay>(UnitOf), .. Shared.Sorts<PersonDay>(x => x.P), Shift,
        Starts with { On = true }, In, new("late", "Late", ReportCell.Minutes, x => Positive(x.F.Late), 64) { Sum = true, Help = "Minutes after the start of the shift" },
        Ends with { On = true }, Out, new("early", "Left early", ReportCell.Minutes, x => Positive(x.F.Early), 86) { Sum = true, Help = "Minutes before the end of the shift" },
        Work with { On = false }, new("excused", "Approved", ReportCell.YesNo, x => x.F.Excused ? true : null, 86) { On = false, Help = "A request for it was approved, so it does not count against the person." },
    ];

    protected override async Task<Found<PersonDay>> Find(Desk desk, Choices c)
    {
        var least = Math.Max(1, c.Least);
        var days = (await desk.Days(c)).Where(d => d.LateMinutes > 0 || d.EarlyMinutes > 0);
        days = c.Show == "excused" ? days.Where(d => d.Excused) : days.Where(d => !d.Excused);
        days = c.Show switch
        {
            "late" => days.Where(d => d.LateMinutes >= least), "early" => days.Where(d => d.EarlyMinutes >= least), "both" => days.Where(d => d.LateMinutes >= least && d.EarlyMinutes >= least), _ => days.Where(d => d.LateMinutes >= least || d.EarlyMinutes >= least),
        };
        var rows = await desk.Read(days);
        return new Found<PersonDay>(rows)
        {
            Figures = [new("Late", rows.Count(r => r.F.Late > 0), ReportCell.Number, "late", "days"), new("Minutes late", rows.Sum(r => r.F.Late), ReportCell.Hours, null, null), new("Left early", rows.Count(r => r.F.Early > 0), ReportCell.Number, "late", "days"),
                new("Minutes early", rows.Sum(r => r.F.Early), ReportCell.Hours, null, null), new("People", rows.Select(r => r.P.Id).Distinct().Count(), ReportCell.Number, null, null)],
            Chart = Charts.ByDay("Late arrivals and early exits, by day", c, false, [new("Late", "late"), new("Left early", "holiday")], rows.SelectMany(r => new[] { (r.F.Date, 0, r.F.Late > 0 ? 1m : 0m), (r.F.Date, 1, r.F.Early > 0 ? 1m : 0m) }), stacked: false),
        };
    }
}

/// <summary>Extra time that counts, and on request the extra time that does not.</summary>
internal sealed class OvertimeReport : DayReport
{
    private const int Notable = 30;

    protected override IReadOnlyList<Col<PersonDay>> Cols { get; } =
    [
        Date, Shared.Name<PersonDay>(x => x.P), Shared.EmpNo<PersonDay>(x => x.P), Shared.Unit<PersonDay>(UnitOf), .. Shared.Sorts<PersonDay>(x => x.P),
        new("kind", "Kind of day", ReportCell.Text, x => KindOf(x.F), 116) { Help = "Working day, weekly off or holiday" }, Shift, Starts, Ends, In, Out, Work,
        new("before", "Came earlier", ReportCell.Hours, x => Positive(x.F.Before), 104) { Sum = true, On = false, Help = "Time before the start of the shift" },
        new("after", "Stayed longer", ReportCell.Hours, x => Positive(x.F.After), 110) { Sum = true, Help = "Time after the end of the shift, whether it counts or not" }, Overtime,
    ];
    protected override IReadOnlyList<Grouping<PersonDay>> Groupings => [.. base.Groupings, new("kind", "Kind of day", x => (x.F.Holiday ? 2 : x.F.Rest ? 1 : 0, KindOf(x.F)))];
    protected override Col<PersonDay>? Adapt(Col<PersonDay> col, Choices c) => c.Show == "uncounted" && col.Key == "overtime" ? null : col;
    internal static string KindOf(Fact f) => f.Holiday ? "Holiday" : f.Rest ? "Weekly off" : "Working day";

    protected override async Task<Found<PersonDay>> Find(Desk desk, Choices c)
    {
        var days = await desk.Days(c);
        var least = Math.Max(1, c.Least);
        var longer = Math.Max(Notable, c.Least);
        days = c.Show switch
        {
            "working" => days.Where(d => d.OvertimeMinutes >= least && !d.IsRest && !d.IsHoliday), "dayoff" => days.Where(d => d.OvertimeMinutes >= least && (d.IsRest || d.IsHoliday)),
            "uncounted" => days.Where(d => d.OvertimeMinutes == 0 && d.AfterMinutes >= longer), _ => days.Where(d => d.OvertimeMinutes >= least),
        };
        var rows = await desk.Read(days);
        int Sum(Func<Fact, bool> of) => rows.Where(r => of(r.F)).Sum(r => r.F.Overtime);
        var uncounted = c.Show == "uncounted";
        return new Found<PersonDay>(rows)
        {
            Figures = uncounted ? [new("Stayed longer", rows.Sum(r => r.F.After), ReportCell.Hours, "late", "not counted"), new("Days", rows.Count, ReportCell.Number, null, null), new("People", rows.Select(r => r.P.Id).Distinct().Count(), ReportCell.Number, null, null)]
                : [new("Overtime", Sum(_ => true), ReportCell.Hours, "brand", null), new("On working days", Sum(f => !f.DayOff), ReportCell.Hours, null, null), new("On weekly offs", Sum(f => f.Rest && !f.Holiday), ReportCell.Hours, null, null),
                    new("On holidays", Sum(f => f.Holiday), ReportCell.Hours, null, null), new("People", rows.Select(r => r.P.Id).Distinct().Count(), ReportCell.Number, null, null)],
            Chart = Charts.ByDay(uncounted ? "Hours after the shift that did not count, by day" : "Hours of overtime, by day", c, true, [new(uncounted ? "Not counted" : "Overtime", "brand")], rows.Select(r => (r.F.Date, 0, (decimal)(uncounted ? r.F.After : r.F.Overtime)))),
        };
    }
}

/// <summary>Absences without a break as one line, however long they are.</summary>
internal sealed class AbsenceReport : Report<AbsenceReport.Row>
{
    /// <summary>How far back an absence is followed to find its first day.</summary>
    private const int LookBack = 60;
    internal sealed record Row(Absence A, Person P, string Unit, string? Shift);

    protected override int? PersonOf(Row x) => x.P.Id;
    protected override DateOnly? DateOf(Row x) => x.A.From;
    protected override IReadOnlyList<Grouping<Row>> Groupings { get; } = [Shared.ByUnit<Row>(x => x.Unit), .. Shared.BySorts<Row>(x => x.P), Shared.ByPerson<Row>(x => x.P)];
    protected override IReadOnlyList<Col<Row>> Cols { get; } =
    [
        Shared.Name<Row>(x => x.P), Shared.EmpNo<Row>(x => x.P), Shared.Unit<Row>(x => x.Unit), .. Shared.Sorts<Row>(x => x.P), new("shift", "Shift", ReportCell.Text, x => x.Shift, 64) { On = false },
        new("days", "Days absent", ReportCell.Number, x => x.A.Days, 104) { Sum = true, Help = "Working days in a row. Weekly offs and holidays in between are not counted, and do not end the absence." },
        new("from", "From", ReportCell.Date, x => x.A.From, 110) { Help = "First day of the absence. It can be before the period." }, new("to", "To", ReportCell.Date, x => x.A.To, 110),
        new("seen", "Last at work", ReportCell.Date, x => x.A.LastSeen, 112) { Help = "Last day with a punch before the absence" }, new("back", "Back on", ReportCell.Date, x => x.A.Back, 110) { Help = "Empty while the person is still away" },
        new("calendar", "Calendar days", ReportCell.Number, x => x.A.To.DayNumber - x.A.From.DayNumber + 1, 110) { On = false, Help = "Including weekly offs and holidays" },
    ];

    protected override async Task<Found<Row>> Find(Desk desk, Choices c)
    {
        // today is not over, so nobody is absent today yet
        var last = c.To < desk.Clock.Today ? c.To : desk.Clock.Today.AddDays(-1);
        var absent = (await desk.Days(c)).Where(d => d.Date <= last && d.Code == DayCode.Absent && !d.IsRest && !d.IsHoliday && d.LeaveDays == 0);
        var see = desk.Db.VisibleUnits;
        var begin = c.From.AddDays(-LookBack);
        // to know how long an absence is, the days before the period and those after it are needed for the same people
        var until = desk.Clock.Today;
        var days = desk.Db.Days.IgnoreQueryFilters().AsNoTracking().Where(d => (see == null || see.Contains(d.UnitId)) && d.Date >= begin && d.Date <= until && absent.Any(a => a.EmployeeId == d.EmployeeId));
        var end = c.To.AddDays(LookBack);
        var facts = (await desk.Facts(days.Where(d => d.Date <= end)).ToListAsync()).GroupBy(f => f.Person).ToDictionary(g => g.Key, g => g.OrderBy(f => f.Date).ToList());
        var people = await desk.People(facts.Keys);
        List<Row> rows = [];
        foreach (var (person, list) in facts)
        {
            var past = list.Where(f => f.Date < until || f.Punches > 0).ToList();
            foreach (var a in Absences.Of(past).Where(a => a.To >= c.From && a.From <= c.To && a.Days >= Math.Max(1, c.Least) && (c.Show != "away" || a.Back is null)))
            {
                var f = list.Last(f => f.Date == a.To);
                rows.Add(new Row(a, people[person], desk.UnitName(f.Unit), desk.Shifts.GetValueOrDefault(f.Shift ?? f.Planned ?? 0)?.Code));
            }
        }
        rows.Sort((a, b) => b.A.Days.CompareTo(a.A.Days) is var n and not 0 ? n : a.P.Order.CompareTo(b.P.Order));
        var perDay = await absent.GroupBy(d => d.Date).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        return new Found<Row>(rows)
        {
            Figures = [new("Days absent", perDay.Sum(d => d.Count), ReportCell.Number, "absent", "in this period"), new("People", rows.Select(r => r.P.Id).Distinct().Count(), ReportCell.Number, null, null),
                new("3 days or longer", rows.Count(r => r.A.Days >= 3), ReportCell.Number, "late", null), new("Still away", rows.Count(r => r.A.Back is null), ReportCell.Number, null, null)],
            Chart = Charts.ByDay("People absent, by day", c, false, [new("Absent", "absent")], perDay.Select(d => (d.Key, 0, (decimal)d.Count))),
        };
    }
}
