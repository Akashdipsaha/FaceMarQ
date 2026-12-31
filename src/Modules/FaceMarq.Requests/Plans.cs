using FaceMarq.Requests.Api;

namespace FaceMarq.Requests;

/// <summary>A leave year runs for twelve months from the month the rules name, and is called after the year it begins in.</summary>
public static class LeaveYear
{
    public const string RulesKey = "leave.rules";
    public static LeaveRules Rules(Settings settings) => settings.Private<LeaveRules>(RulesKey) ?? new LeaveRules();
    public static int Of(DateOnly day, int starts) => day.Month >= starts ? day.Year : day.Year - 1;
    public static (DateOnly First, DateOnly Last) Span(int year, int starts) => (new DateOnly(year, starts, 1), new DateOnly(year, starts, 1).AddYears(1).AddDays(-1));
    public static string Name(int year, int starts) => starts == 1 ? $"{year}" : $"{year}-{(year + 1) % 100:00}";

    /// <summary>Yearly days for somebody who joins during the year: a twelfth for each month from the month of joining, in half days.</summary>
    public static decimal Part(decimal days, DateOnly? joined, int year, int starts)
    {
        var (first, last) = Span(year, starts);
        if (joined is not { } j || j <= first) return days;
        if (j > last) return 0;
        var months = (last.Year - j.Year) * 12 + last.Month - j.Month + 1;
        return Math.Round(days * months / 12 * 2, MidpointRounding.AwayFromZero) / 2;
    }
}

/// <summary>
/// What is planned for one person: unit, weekly offs, holidays, roster and closed months. It reads the same rules as
/// <see cref="DayKeeper"/>, but for days that have not come yet, which have no row.
/// </summary>
internal sealed class PersonPlan
{
    private List<WorkRule> _rules = [];
    private List<EmployeeUnit> _moves = [];
    private Dictionary<DateOnly, RosterDay> _roster = [];
    private Dictionary<(int, DateOnly), string> _holidays = null!;
    private Dictionary<int, (string Name, int? Calendar)> _units = null!;
    private HashSet<(int, DateOnly)> _locked = null!;
    private Dictionary<int, Shift> _shifts = null!;
    private List<Leaving> _leavings = [];
    private readonly Dictionary<string, RestDays> _rest = [];

    public Employee Person { get; private init; } = null!;

    public static async Task<Dictionary<int, PersonPlan>> Load(Db db, IReadOnlyCollection<int> ids, DateOnly from, DateOnly to)
    {
        // without the unit filter: whoever asks was checked before, and an approver may stand outside the person's unit
        var people = await db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => ids.Contains(e.Id)).ToListAsync();
        var rules = (await db.WorkRules.AsNoTracking().Where(r => ids.Contains(r.EmployeeId)).OrderByDescending(r => r.Since).ToListAsync()).ToLookup(r => r.EmployeeId);
        var moves = (await db.EmployeeUnits.AsNoTracking().Where(u => ids.Contains(u.EmployeeId)).OrderByDescending(u => u.Since).ToListAsync()).ToLookup(u => u.EmployeeId);
        var roster = (await db.RosterDays.IgnoreQueryFilters().AsNoTracking().Where(r => ids.Contains(r.EmployeeId) && r.Date >= from && r.Date <= to).ToListAsync()).ToLookup(r => r.EmployeeId);
        var holidays = (await db.HolidayGroups.AsNoTracking().SelectMany(g => g.Holidays, (g, h) => new { g.Id, h.Date, h.Name }).Where(x => x.Date >= from && x.Date <= to).ToListAsync()).DistinctBy(x => (x.Id, x.Date)).ToDictionary(x => (x.Id, x.Date), x => x.Name);
        var units = await db.Units.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(u => u.Id, u => (u.Name, u.HolidayGroupId));
        var locked = (await db.MonthLocks.IgnoreQueryFilters().AsNoTracking().Select(l => new { l.UnitId, l.Month }).ToListAsync()).Select(l => (l.UnitId, l.Month)).ToHashSet();
        var shifts = await db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id);
        var leavings = (await db.Leavings.IgnoreQueryFilters().AsNoTracking().Where(l => ids.Contains(l.EmployeeId) && l.ReturnedOn != null).ToListAsync()).ToLookup(l => l.EmployeeId);
        return people.ToDictionary(e => e.Id, e => new PersonPlan
        {
            Person = e, _rules = [.. rules[e.Id]], _moves = [.. moves[e.Id]], _roster = roster[e.Id].ToDictionary(r => r.Date), _holidays = holidays, _units = units, _locked = locked, _shifts = shifts, _leavings = [.. leavings[e.Id]],
        });
    }

    public WorkRule? Rule(DateOnly d) => _rules.FirstOrDefault(r => r.Since <= d);
    public int UnitOn(DateOnly d) => (_moves.FirstOrDefault(u => u.Since <= d) ?? _moves.LastOrDefault())?.UnitId ?? Person.UnitId;
    public RosterDay? Roster(DateOnly d) => _roster.GetValueOrDefault(d);
    public bool Rest(DateOnly d) => Roster(d)?.IsRest ?? (Rule(d) is { } r && RestOf(r.Rest).Includes(d));
    public string? Holiday(DateOnly d) => (Rule(d)?.HolidayGroupId ?? _units.GetValueOrDefault(UnitOn(d)).Calendar) is { } c ? _holidays.GetValueOrDefault((c, d)) : null;
    public bool Off(DateOnly d) => Rest(d) || Holiday(d) is not null;
    public Shift? Planned(DateOnly d) => (Roster(d)?.ShiftId ?? (Rule(d) is { Mode: ShiftMode.Fixed } r ? r.ShiftId : null)) is { } id ? _shifts.GetValueOrDefault(id) : null;
    public bool Closed(DateOnly d) => _locked.Contains((UnitOn(d), new DateOnly(d.Year, d.Month, 1)));
    public bool Employed(DateOnly d) => (Person.JoinDate ?? DateOnly.MinValue) <= d && !(Person.LeftOn < d) && !_leavings.Any(l => l.Away(d));

    /// <summary>Refuses days in a month that payroll has used.</summary>
    public void RefuseClosed(IEnumerable<DateOnly> days, string? field = null)
    {
        foreach (var d in days)
            if (Closed(d)) throw new Problem($"{d:MMMM yyyy} is closed for {_units.GetValueOrDefault(UnitOn(d)).Name}, so nothing in it can change.", field, 409);
    }

    /// <summary>
    /// The days a request is about. Leave uses up working days only, unless the rules count days off too. Duty and shift changes
    /// skip days off as well, but when somebody asks for nothing but days off, that is what they mean: they will work then.
    /// </summary>
    public List<DateOnly> Counted(RequestKind kind, DateOnly first, DateOnly last, LeaveRules rules)
    {
        if (kind is RequestKind.MissedPunch or RequestKind.LateOrEarly) return [first];
        var all = Days(first, last).ToList();
        if (kind == RequestKind.Leave && rules.CountDaysOff) return all;
        var working = all.Where(d => !Off(d)).ToList();
        return working.Count == 0 && kind != RequestKind.Leave ? all : working;
    }

    public static IEnumerable<DateOnly> Days(DateOnly first, DateOnly last)
    {
        for (var d = first; d <= last; d = d.AddDays(1)) yield return d;
    }

    private RestDays RestOf(string text) => _rest.TryGetValue(text, out var r) ? r : _rest[text] = RestDays.Parse(text);
}
