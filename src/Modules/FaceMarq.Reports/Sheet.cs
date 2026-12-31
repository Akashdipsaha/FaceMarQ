using FaceMarq.Reports.Api;

namespace FaceMarq.Reports;

/// <summary>One column of a report about <typeparamref name="T"/>.</summary>
internal sealed record Col<T>(string Key, string Head, ReportCell Type, Func<T, object?> Value, int Width)
{
    /// <summary>What the column means, in plain words.</summary>
    public string? Help { get; init; }
    /// <summary>Shown until somebody chooses other columns.</summary>
    public bool On { get; init; } = true;
    public bool Sum { get; init; }
    /// <summary>Works out the total from the rows instead of adding up what is printed.</summary>
    public Func<IReadOnlyList<T>, object?>? Total { get; init; }
    /// <summary>Stays in view while the table scrolls sideways.</summary>
    public bool Pin { get; init; }
    /// <summary>Only for users with this permission.</summary>
    public string? Needs { get; init; }
    // a date stands with its weekday
    public ReportColumn Head_ => new(Key, Head, Type, Type == ReportCell.Date ? Math.Max(Width, 132) : Width, Help, Pin);
}

/// <param name="Of">What the row is sorted by, and the title above the group.</param>
internal sealed record Grouping<T>(string Key, string Label, Func<T, (IComparable? Order, string Title)> Of);

/// <summary>A finished report. Cells are made when they are needed, so a long list costs little until it is read.</summary>
internal abstract class Sheet
{
    public required IReadOnlyList<ReportColumn> Columns { get; init; }
    public abstract int Count { get; }
    public required int People { get; init; }
    public required IReadOnlyList<ReportGroup> Groups { get; init; }
    public required IReadOnlyList<object?>? Totals { get; init; }
    public IReadOnlyList<ReportFigure> Figures { get; init; } = [];
    public ReportChart? Chart { get; init; }
    public IReadOnlyList<ReportSymbol> Legend { get; init; } = [];
    public string? Warning { get; init; }
    public abstract ReportLine Line(int index);
}

internal sealed class Sheet<T>(List<T> rows, Col<T>[] cols, Func<T, int?> person, Func<T, DateOnly?> date) : Sheet
{
    public override int Count => rows.Count;
    public override ReportLine Line(int index)
    {
        var row = rows[index];
        var cells = new object?[cols.Length];
        for (var i = 0; i < cols.Length; i++) cells[i] = cols[i].Value(row);
        return new ReportLine(person(row), date(row), cells);
    }

    /// <summary>Sorts, groups and adds up.</summary>
    public static Sheet<T> Make(List<T> rows, IReadOnlyList<Col<T>> chosen, IReadOnlyList<Col<T>> all, Grouping<T>? group, string? sort, bool descending, Func<T, int?> person, Func<T, DateOnly?> date, Found<T>? found = null)
    {
        var cols = chosen.ToArray();
        if (sort is not null && all.FirstOrDefault(c => c.Key == sort) is { } by) rows = Sorted(rows, by.Value, descending);
        List<ReportGroup> groups = [];
        if (group is not null)
        {
            var parts = rows.GroupBy(r => group.Of(r).Title).Select(g => (g.Key, group.Of(g.First()).Order, Rows: g.ToList())).ToList();
            parts.Sort((a, b) => Compare(a.Order, b.Order) is var n and not 0 ? n : Order.Text.Compare(a.Key, b.Key));
            rows = new List<T>(rows.Count);
            foreach (var p in parts)
            {
                groups.Add(new ReportGroup(p.Key == "" ? "Not set" : p.Key, rows.Count, p.Rows.Count, Sums(cols, p.Rows)));
                rows.AddRange(p.Rows);
            }
        }
        return new Sheet<T>(rows, cols, person, date)
        {
            Columns = [.. cols.Select(c => c.Head_)], Groups = groups, Totals = cols.Any(c => c.Sum || c.Total is not null) && rows.Count > 0 ? Sums(cols, rows) : null,
            People = rows.Select(person).Where(p => p is not null).Distinct().Count(),
            Figures = found?.Figures ?? [], Chart = found?.Chart, Legend = found?.Legend ?? [], Warning = found?.Warning,
        };
    }

    private static object?[] Sums(Col<T>[] cols, List<T> rows) => [.. cols.Select(c => c.Total is { } total ? total(rows) : c.Sum ? rows.Aggregate(0m, (sum, r) => sum + (c.Value(r) switch { int i => i, decimal d => d, _ => 0m })) : (object?)null)];

    private static List<T> Sorted(List<T> rows, Func<T, object?> value, bool descending)
    {
        var keyed = rows.ConvertAll(r => (Row: r, Key: value(r) as IComparable));
        // empty values stay last in both directions, and equal ones keep their order
        return [.. (descending ? keyed.OrderBy(k => k.Key is null).ThenByDescending(k => k.Key, ByValue) : keyed.OrderBy(k => k.Key is null).ThenBy(k => k.Key, ByValue)).Select(k => k.Row)];
    }

    private static readonly Comparer<IComparable?> ByValue = Comparer<IComparable?>.Create(Compare);
    private static int Compare(IComparable? a, IComparable? b) => a is null ? b is null ? 0 : 1 : b is null ? -1 : a is string x && b is string y ? Order.Text.Compare(x, y) : a.GetType() == b.GetType() ? a.CompareTo(b) : string.CompareOrdinal(a.ToString(), b.ToString());
}

/// <summary>What a report read: its rows in their natural order, and what stands above them.</summary>
internal sealed record Found<T>(List<T> Rows)
{
    public IReadOnlyList<ReportFigure> Figures { get; init; } = [];
    public ReportChart? Chart { get; init; }
    public IReadOnlyList<ReportSymbol> Legend { get; init; } = [];
    /// <summary>Columns that depend on the choices, such as the days of a month. They follow the pinned ones.</summary>
    public IReadOnlyList<Col<T>> Between { get; init; } = [];
    public string? Warning { get; init; }
}

/// <summary>One kind of report: what it is called, what can be chosen, and how it reads.</summary>
internal abstract class Report
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required string Question { get; init; }
    public required string About { get; init; }
    public required string Icon { get; init; }
    /// <summary>Other words people use for it.</summary>
    public string Words { get; init; } = "";
    public string? Period { get; init; } = "thisMonth";
    public int MaxDays { get; init; } = 93;
    public bool Future { get; init; }
    public bool HasShift { get; init; }
    public IReadOnlyList<ReportOption> Show { get; init; } = [];
    public ReportLeast? Least { get; init; }
    public string? Only { get; init; }
    public IReadOnlyList<ReportOption> Per { get; init; } = [];
    public IReadOnlyList<ReportOption> Lines { get; init; } = [];
    public IReadOnlyList<ReportOption> Symbols { get; init; } = [];
    public string? Group { get; init; }
    public IReadOnlyList<ReportNote> Notes { get; init; } = [];

    protected abstract IReadOnlyList<ReportOption> GroupOptions { get; }
    protected abstract IReadOnlyList<ReportColumnChoice> ColumnsFor(Func<string, bool> can);
    public ReportInfo Info(Func<string, bool> can) => new(Key, Title, Question, About, Icon, Words, Period, MaxDays, Future, HasShift, Show, Least, Only, Per, Lines, Symbols, GroupOptions, Group, ColumnsFor(can), Notes);
    public abstract Task<Sheet> Build(Desk desk, Choices choices);
}

internal abstract class Report<T> : Report
{
    protected abstract IReadOnlyList<Col<T>> Cols { get; }
    protected virtual IReadOnlyList<Grouping<T>> Groupings => [];
    protected abstract int? PersonOf(T row);
    protected virtual DateOnly? DateOf(T row) => null;
    protected abstract Task<Found<T>> Find(Desk desk, Choices c);
    /// <summary>Changes a column for these choices, or leaves it out with null.</summary>
    protected virtual Col<T>? Adapt(Col<T> col, Choices c) => col;

    protected override IReadOnlyList<ReportOption> GroupOptions => [.. Groupings.Select(g => new ReportOption(g.Key, g.Label))];
    protected override IReadOnlyList<ReportColumnChoice> ColumnsFor(Func<string, bool> can) => [.. Cols.Where(c => c.Needs is null || can(c.Needs)).Select(c => new ReportColumnChoice(c.Key, c.Head, c.Help, c.On))];

    public override async Task<Sheet> Build(Desk desk, Choices c)
    {
        var allowed = Cols.Where(x => x.Needs is null || desk.Can(x.Needs)).ToList();
        // the columns stay in their usual order, whatever the order of choosing
        var shown = allowed.Where(x => c.Columns.Length > 0 ? c.Columns.Contains(x.Key) : x.On).ToList();
        if (shown.Count == 0) shown = allowed.Where(x => x.On).ToList();
        shown = [.. shown.Select(x => Adapt(x, c)).OfType<Col<T>>()];
        var found = await Find(desk, c);
        shown.InsertRange(shown.FindLastIndex(x => x.Pin) + 1, found.Between);
        return Sheet<T>.Make(found.Rows, shown, allowed, Groupings.FirstOrDefault(g => g.Key == c.Group), c.Sort, c.Descending, PersonOf, DateOf, found);
    }
}

/// <summary>Charts by day. Long periods are added up by week or month, because hundreds of thin bars say nothing.</summary>
internal static class Charts
{
    /// <param name="Weekly">A label for the bars when each is a week.</param>
    public static ReportChart? ByDay(string label, Choices c, bool hours, IReadOnlyList<ReportSeries> series, IEnumerable<(DateOnly Date, int Series, decimal Value)> values, bool stacked = true)
    {
        if (c.DaysLong < 2) return null;
        var months = c.DaysLong > 190;
        var weeks = !months && c.DaysLong > 45;
        DateOnly Slot(DateOnly d) => months ? new DateOnly(d.Year, d.Month, 1) : weeks ? c.From.AddDays((d.DayNumber - c.From.DayNumber) / 7 * 7) : d;
        SortedDictionary<DateOnly, decimal[]> slots = [];
        for (var d = c.From; d <= c.To; d = d.AddDays(1)) slots.TryAdd(Slot(d), new decimal[series.Count]);
        foreach (var (date, s, value) in values) slots[Slot(date)][s] += value;
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        return new ReportChart(label, stacked, hours, series, [.. slots.Select(s => new ReportPoint(s.Key.ToString(months ? "MMM" : c.DaysLong > 28 || weeks ? "d MMM" : "ddd d", culture),
            months ? s.Key.ToString("MMMM yyyy", culture) : weeks ? $"Week from {s.Key.ToString("d MMMM", culture)}" : s.Key.ToString("dddd, d MMMM", culture), s.Value))]);
    }
}

/// <summary>Columns and groups that many reports share. The same thing has the same name in all of them.</summary>
internal static class Shared
{
    public static Col<T> Name<T>(Func<T, Person> p) => new("name", "Name", ReportCell.Text, x => p(x).Name, 190) { Pin = true };
    public static Col<T> EmpNo<T>(Func<T, Person> p) => new("empNo", "Emp No", ReportCell.Text, x => p(x).EmpNo, 100) { Pin = true };
    public static Col<T> Unit<T>(Func<T, string> unit, bool on = true) => new("unit", "Unit", ReportCell.Text, x => unit(x), 140) { On = on };
    /// <summary>Department and what else people are sorted by. Only the department is shown at first.</summary>
    public static IEnumerable<Col<T>> Sorts<T>(Func<T, Person> p, bool department = true) =>
    [
        new("department", "Department", ReportCell.Text, x => p(x).Department, 140) { On = department },
        new("designation", "Designation", ReportCell.Text, x => p(x).Designation, 130) { On = false },
        new("category", "Category", ReportCell.Text, x => p(x).Category, 110) { On = false },
        new("grade", "Grade", ReportCell.Text, x => p(x).Grade, 90) { On = false },
        new("batch", "Batch", ReportCell.Text, x => p(x).Batch, 110) { On = false },
    ];

    public static Grouping<T> ByUnit<T>(Func<T, string> unit) => new("unit", "Unit", x => (unit(x), unit(x)));
    public static IEnumerable<Grouping<T>> BySorts<T>(Func<T, Person> p) =>
    [
        Text<T>("department", "Department", x => p(x).Department), Text<T>("designation", "Designation", x => p(x).Designation), Text<T>("category", "Category", x => p(x).Category), Text<T>("grade", "Grade", x => p(x).Grade), Text<T>("batch", "Batch", x => p(x).Batch),
    ];
    public static Grouping<T> ByPerson<T>(Func<T, Person> p) => new("person", "Person", x => (p(x).Order, $"{p(x).Name} · {p(x).EmpNo}"));
    public static Grouping<T> ByDate<T>(Func<T, DateOnly> d) => new("date", "Day", x => (d(x), d(x).ToString("dddd, d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)));
    public static Grouping<T> Text<T>(string key, string label, Func<T, string?> of) => new(key, label, x => (of(x), of(x) ?? ""));

    public static readonly ReportNote DayNote = new("Day", "A night shift belongs to the day it began. Its end the next morning is marked +1.");
    public static readonly ReportNote Units = new("Unit", "The unit of that day. Somebody who moved stands in both units, each with their own days.");
    public static readonly ReportNote Late = new("Late", "Minutes after the start of the shift, once the allowed grace is over. An approved late arrival counts as 0.");
    public static readonly ReportNote Early = new("Left early", "Minutes between the last punch and the earliest time the shift allows to leave. An approved early exit counts as 0.");
    public static readonly ReportNote Work = new("Hours", "Time at work as the working rules of the person say: from first in to last out, or only between in and out. Empty when a punch is missing.");
    public static readonly ReportNote Overtime = new("Overtime", "Extra minutes for people who get overtime, rounded by the slabs under Shifts. On a weekly off or holiday all hours count.");
    public static readonly ReportNote Single = new("One punch", "Only one punch that day, so the hours are unknown. It is shown apart until somebody corrects it.");
    public static readonly ReportNote Paid = new("Paid days", "Worked days, paid weekly offs and holidays, duty elsewhere and paid leave. What a day with one punch is worth is a setting.");
}
