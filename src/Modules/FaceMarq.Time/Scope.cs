namespace FaceMarq.Time;

/// <summary>The filters above every list of people. A unit brings everything below it.</summary>
public sealed record PeopleFilter(int[]? Unit, int[]? Department, int[]? Designation, int[]? Grade, int[]? Batch, int[]? Category, string? Q);

internal static class Scope
{
    /// <summary>
    /// Days belong to the unit of that day, so they are limited by it and not by where the person works today.
    /// Otherwise people who moved would vanish from the registers of both units. That is why the usual filter is replaced here.
    /// </summary>
    public static IQueryable<Day> Days(Db db)
    {
        var see = db.VisibleUnits;
        return db.Days.IgnoreQueryFilters().AsNoTracking().Where(d => see == null || see.Contains(d.UnitId));
    }

    public static async Task<IQueryable<Day>> Of(this IQueryable<Day> days, PeopleFilter f, Db db)
    {
        if (f.Unit is { Length: > 0 }) { var units = await UnitTree.Below(db, f.Unit); days = days.Where(d => units.Contains(d.UnitId)); }
        if (f.Department is { Length: > 0 } a) days = days.Where(d => d.Employee!.DepartmentId != null && a.Contains(d.Employee.DepartmentId.Value));
        if (f.Designation is { Length: > 0 } b) days = days.Where(d => d.Employee!.DesignationId != null && b.Contains(d.Employee.DesignationId.Value));
        if (f.Grade is { Length: > 0 } c) days = days.Where(d => d.Employee!.GradeId != null && c.Contains(d.Employee.GradeId.Value));
        if (f.Batch is { Length: > 0 } e) days = days.Where(d => d.Employee!.BatchId != null && e.Contains(d.Employee.BatchId.Value));
        if (f.Category is { Length: > 0 } g) days = days.Where(d => d.Employee!.CategoryId != null && g.Contains(d.Employee.CategoryId.Value));
        if (Like(f.Q) is { } like) days = days.Where(d => EF.Functions.ILike(d.Employee!.Name, like) || EF.Functions.ILike(d.Employee.EmpNo, like) || d.Employee.DeviceNo.ToString() == f.Q!.Trim());
        return days;
    }

    public static async Task<IQueryable<Employee>> Of(this IQueryable<Employee> people, PeopleFilter f, Db db)
    {
        if (f.Unit is { Length: > 0 }) { var units = await UnitTree.Below(db, f.Unit); people = people.Where(e => units.Contains(e.UnitId)); }
        if (f.Department is { Length: > 0 } a) people = people.Where(e => e.DepartmentId != null && a.Contains(e.DepartmentId.Value));
        if (f.Designation is { Length: > 0 } b) people = people.Where(e => e.DesignationId != null && b.Contains(e.DesignationId.Value));
        if (f.Grade is { Length: > 0 } c) people = people.Where(e => e.GradeId != null && c.Contains(e.GradeId.Value));
        if (f.Batch is { Length: > 0 } d) people = people.Where(e => e.BatchId != null && d.Contains(e.BatchId.Value));
        if (f.Category is { Length: > 0 } g) people = people.Where(e => e.CategoryId != null && g.Contains(e.CategoryId.Value));
        if (Like(f.Q) is { } like) people = people.Where(e => EF.Functions.ILike(e.Name, like) || EF.Functions.ILike(e.EmpNo, like) || e.DeviceNo.ToString() == f.Q!.Trim());
        return people;
    }

    private static string? Like(string? q) => string.IsNullOrWhiteSpace(q) ? null : $"%{q.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";

    public static DateOnly FirstOf(DateOnly d) => new(d.Year, d.Month, 1);
    public static DateOnly LastOf(DateOnly d) => FirstOf(d).AddMonths(1).AddDays(-1);

    /// <summary>Reads "2026-12".</summary>
    public static DateOnly Month(string? text) => DateOnly.TryParseExact($"{text}-01", "yyyy-MM-dd", out var d) ? d : throw new Problem("Choose a month.", "month");

    public static string Hours(int minutes) => $"{(minutes < 0 ? "-" : "")}{Math.Abs(minutes) / 60}:{Math.Abs(minutes) % 60:00}";
    public static string Time(int minutes) => $"{minutes / 60 % 24:00}:{minutes % 60:00}";
    public static bool Night(int start, int end) => end <= start && start != 0;
}

/// <summary>
/// Which unit people belonged to on a date, and which months are closed there. Everything that writes into days asks here first:
/// <see cref="Refuse"/> stops a change in a closed month, <see cref="Own"/> one in a foreign unit.
/// </summary>
internal sealed class UnitHistory
{
    private Dictionary<int, Employee> _people = [];
    private ILookup<int, EmployeeUnit> _moves = null!;
    private HashSet<(int Unit, DateOnly Month)> _closed = [];
    private Dictionary<int, string> _names = [];
    private ILookup<int, Leaving> _leavings = null!;
    private int[]? _visible;

    public static async Task<UnitHistory> Load(Db db, IReadOnlyCollection<int> people)
    {
        // without the unit filter: a person may have come from a unit this user does not see, and its months count too
        return new UnitHistory
        {
            _visible = db.VisibleUnits,
            _people = await db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => people.Contains(e.Id)).ToDictionaryAsync(e => e.Id),
            _moves = (await db.EmployeeUnits.AsNoTracking().Where(u => people.Contains(u.EmployeeId)).OrderByDescending(u => u.Since).ToListAsync()).ToLookup(u => u.EmployeeId),
            _closed = [.. (await db.MonthLocks.IgnoreQueryFilters().AsNoTracking().Select(l => new { l.UnitId, l.Month }).ToListAsync()).Select(l => (l.UnitId, l.Month))],
            _leavings = (await db.Leavings.IgnoreQueryFilters().AsNoTracking().Where(l => people.Contains(l.EmployeeId) && l.ReturnedOn != null).ToListAsync()).ToLookup(l => l.EmployeeId),
            _names = await db.Units.IgnoreQueryFilters().ToDictionaryAsync(u => u.Id, u => u.Name),
        };
    }

    public int UnitOn(int employee, DateOnly date) => (_moves[employee].FirstOrDefault(u => u.Since <= date) ?? _moves[employee].LastOrDefault())?.UnitId ?? _people[employee].UnitId;
    /// <summary>Had left and was taken back later.</summary>
    public bool Away(int employee, DateOnly date) => _leavings[employee].Any(l => l.Away(date));
    public Employee Of(int employee) => _people[employee];
    public string NameOf(int employee) => _people[employee].Name;
    public string EmpNoOf(int employee) => _people[employee].EmpNo;
    public Guid? PhotoOf(int employee) => _people[employee].PhotoId;
    public string UnitName(int unit) => _names.GetValueOrDefault(unit, "");
    public bool Closed(int employee, DateOnly date) => _closed.Contains((UnitOn(employee, date), Scope.FirstOf(date)));
    public bool Sees(int employee, DateOnly date) => _people.ContainsKey(employee) && (_visible is null || _visible.Contains(UnitOn(employee, date)));

    public void Own(int employee, DateOnly date)
    {
        if (!Sees(employee, date)) throw Problem.NotFound("person");
    }

    public void Refuse(int employee, DateOnly date)
    {
        Own(employee, date);
        if (Closed(employee, date)) throw ClosedMonth(date, UnitName(UnitOn(employee, date)));
    }

    public static Problem ClosedMonth(DateOnly date, string unit) => new($"{date:MMMM yyyy} is closed for {unit}, so nothing in it can change. Reopen the month first.", status: 409);
}
