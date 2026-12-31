using System.Globalization;
using FaceMarq.Reports.Api;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;

namespace FaceMarq.Reports;

/// <summary>Periods that move with the calendar, so that a saved view or a schedule stays right.</summary>
public static class Periods
{
    public static readonly IReadOnlyList<(string Key, string Label)> All =
    [
        ("today", "Today"), ("yesterday", "Yesterday"), ("thisWeek", "This week"), ("lastWeek", "Last week"), ("last7", "Last 7 days"), ("thisMonth", "This month"), ("lastMonth", "Last month"), ("last30", "Last 30 days"),
    ];
    public static string? Label(string? key) => All.FirstOrDefault(p => p.Key == key).Label;

    public static (DateOnly From, DateOnly To)? Of(string? key, DateOnly today)
    {
        var monday = today.AddDays(1 - RestDays.IsoDay(today));
        var first = new DateOnly(today.Year, today.Month, 1);
        return key switch
        {
            "today" => (today, today),
            "yesterday" => (today.AddDays(-1), today.AddDays(-1)),
            "thisWeek" => (monday, today),
            "lastWeek" => (monday.AddDays(-7), monday.AddDays(-1)),
            "last7" => (today.AddDays(-6), today),
            "thisMonth" => (first, today),
            "lastMonth" => (first.AddMonths(-1), first.AddDays(-1)),
            "last30" => (today.AddDays(-29), today),
            _ => null,
        };
    }

    public static string Words(DateOnly from, DateOnly to) => from == to ? from.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture)
        : from.Day == 1 && to == from.AddMonths(1).AddDays(-1) ? from.ToString("MMMM yyyy", CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"{from:d MMM yyyy} to {to:d MMM yyyy}");
}

/// <summary>What somebody chose on a report page. Read from the address, so pages, saved views and schedules mean the same.</summary>
internal sealed class Choices
{
    public string? Period { get; private init; }
    public DateOnly From { get; private init; }
    public DateOnly To { get; private init; }
    public int[] Units { get; private init; } = [];
    public int[] Departments { get; private init; } = [];
    public int[] Designations { get; private init; } = [];
    public int[] Grades { get; private init; } = [];
    public int[] Batches { get; private init; } = [];
    public int[] Categories { get; private init; } = [];
    public int[] Shifts { get; private init; } = [];
    public int[] People { get; private init; } = [];
    public string Show { get; private init; } = "";
    public string Per { get; private init; } = "";
    public string Symbols { get; private init; } = "";
    public string[] Lines { get; private init; } = [];
    public string? Group { get; private init; }
    public string[] Columns { get; private init; } = [];
    public bool Only { get; private init; }
    public int Least { get; private init; }
    public string? Sort { get; private init; }
    public bool Descending { get; private init; }

    private int[]? _below;
    private bool _looked;

    public int DaysLong => To.DayNumber - From.DayNumber + 1;
    public bool HasPeople => People.Length + Departments.Length + Designations.Length + Grades.Length + Batches.Length + Categories.Length > 0;

    public static Choices Read(string? query, ReportInfo report, DateOnly today)
    {
        var q = QueryHelpers.ParseQuery(query);
        var asked = Text(q, "period");
        var fixedFrom = Date(q, "from");
        var (from, to) = report.Period is null ? (today, today)
            : fixedFrom is { } f ? (f, Date(q, "to") ?? f)
            : Periods.Of(asked, today) ?? Periods.Of(report.Period, today)!.Value;
        if (from > to) throw new Problem("The first day is after the last day.", "period");
        if (!report.Future && from > today) throw new Problem("This period has not begun yet.", "period");
        if (!report.Future && to > today) to = today;
        if (to.DayNumber - from.DayNumber + 1 > report.MaxDays) throw new Problem($"Choose at most {report.MaxDays} days for this report.", "period");

        var sort = Text(q, "sort");
        var group = Text(q, "group");
        return new Choices
        {
            Period = report.Period is null || fixedFrom is not null ? null : Periods.Of(asked, today) is null ? report.Period : asked, From = from, To = to,
            Units = Ids(q, "unit"), Departments = Ids(q, "department"), Designations = Ids(q, "designation"), Grades = Ids(q, "grade"), Batches = Ids(q, "batch"), Categories = Ids(q, "category"),
            Shifts = report.HasShift ? Ids(q, "shift") : [], People = Ids(q, "person"),
            Show = One(q, "show", report.Show), Per = One(q, "per", report.Per), Symbols = One(q, "symbols", report.Symbols),
            Lines = [.. (q.TryGetValue("line", out var lines) ? lines : StringValues.Empty).OfType<string>().Where(l => report.Lines.Any(o => o.Value == l)).DefaultIfEmpty(report.Lines.FirstOrDefault()?.Value ?? "")],
            Group = group == "none" ? null : report.Groups.Any(g => g.Value == group) ? group : report.Group,
            Columns = [.. (q.TryGetValue("col", out var cols) ? cols : StringValues.Empty).OfType<string>().Distinct()],
            Only = Text(q, "only") == "1", Least = Math.Clamp(int.TryParse(Text(q, "least"), out var least) ? least : report.Least?.Default ?? 0, 0, 100_000),
            Sort = sort?.TrimStart('-'), Descending = sort?.StartsWith('-') == true,
        };
    }

    private static string? Text(Dictionary<string, StringValues> q, string key) => q.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v[0]) ? v[0]!.Trim() : null;
    private static string One(Dictionary<string, StringValues> q, string key, IReadOnlyList<ReportOption> of) => (of.FirstOrDefault(o => o.Value == Text(q, key)) ?? of.FirstOrDefault())?.Value ?? "";
    private static int[] Ids(Dictionary<string, StringValues> q, string key) => q.TryGetValue(key, out var v) ? [.. v.Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n > 0).Distinct()] : [];
    private static DateOnly? Date(Dictionary<string, StringValues> q, string key) => Text(q, key) is not { } t ? null
        : DateOnly.TryParseExact(t, "yyyy-MM-dd", out var d) && d.Year is > 1990 and < 2200 ? d : throw new Problem("This is not a date.", "period");

    /// <summary>The chosen units and everything below them. A unit that is not theirs is refused, not ignored.</summary>
    public async Task<int[]?> UnitsBelow(Db db)
    {
        if (_looked) return _below;
        if (Units.Length > 0)
        {
            if (await db.Units.CountAsync(u => Units.Contains(u.Id)) != Units.Length) throw Problem.NotFound("unit");
            _below = await UnitTree.Below(db, Units);
        }
        _looked = true;
        return _below;
    }

    /// <summary>Everything about the person except the unit, which for days is the one of that day.</summary>
    public IQueryable<Employee> OfPeople(IQueryable<Employee> people)
    {
        if (People.Length > 0) { var x = People; people = people.Where(e => x.Contains(e.Id)); }
        if (Departments.Length > 0) { var x = Departments; people = people.Where(e => e.DepartmentId != null && x.Contains(e.DepartmentId.Value)); }
        if (Designations.Length > 0) { var x = Designations; people = people.Where(e => e.DesignationId != null && x.Contains(e.DesignationId.Value)); }
        if (Grades.Length > 0) { var x = Grades; people = people.Where(e => e.GradeId != null && x.Contains(e.GradeId.Value)); }
        if (Batches.Length > 0) { var x = Batches; people = people.Where(e => e.BatchId != null && x.Contains(e.BatchId.Value)); }
        if (Categories.Length > 0) { var x = Categories; people = people.Where(e => e.CategoryId != null && x.Contains(e.CategoryId.Value)); }
        return people;
    }

    /// <summary>The filters in words, for the head of the printed page and of the Excel sheet.</summary>
    public async Task<List<string>> Words(Desk desk, ReportInfo report)
    {
        List<string> words = [];
        if (Units.Length > 0) words.Add($"{(Units.Length == 1 ? "Unit" : "Units")}: {string.Join(", ", Units.Select(u => desk.UnitName(u)).Order())}");
        var picked = Departments.Concat(Designations).Concat(Grades).Concat(Batches).Concat(Categories).ToArray();
        if (picked.Length > 0)
            foreach (var kind in (await desk.Db.ListItems.AsNoTracking().Where(l => picked.Contains(l.Id)).OrderBy(l => l.Name).ToListAsync()).GroupBy(l => l.Kind)) words.Add($"{kind.Key}: {string.Join(", ", kind.Select(k => k.Name))}");
        if (Shifts.Length > 0) words.Add($"Shift: {string.Join(", ", Shifts.Select(s => desk.Shifts.GetValueOrDefault(s)?.Code).OfType<string>().Order())}");
        if (People.Length > 0)
        {
            // through the usual filter, so that a name of a foreign unit is not given away by its number
            var names = await desk.Db.Employees.AsNoTracking().Where(e => People.Contains(e.Id)).OrderBy(e => e.Name).Select(e => e.Name).Take(4).ToListAsync();
            words.Add(names.Count == People.Length && names.Count <= 3 ? string.Join(", ", names) : People.Length == 1 ? "1 chosen person" : $"{People.Length} chosen people");
        }
        if (Show != "" && Show != report.Show[0].Value) words.Add(report.Show.First(s => s.Value == Show).Label);
        if (report.Least is { } least && Least > least.Default) words.Add($"{least.Label} {Least} {least.Unit}");
        if (Only && report.Only is { } only) words.Add(only);
        return words;
    }
}
