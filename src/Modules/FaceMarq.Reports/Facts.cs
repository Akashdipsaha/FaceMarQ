using System.Globalization;

namespace FaceMarq.Reports;

/// <summary>One person as reports print them. The order is alphabetical.</summary>
public sealed class Person
{
    public int Id { get; init; }
    public string EmpNo { get; init; } = "";
    public string Name { get; init; } = "";
    public long? DeviceNo { get; init; }
    public string? CardNo { get; init; }
    public int UnitId { get; init; }
    public string? Department { get; init; }
    public string? Designation { get; init; }
    public string? Grade { get; init; }
    public string? Batch { get; init; }
    public string? Category { get; init; }
    public DateOnly? JoinDate { get; init; }
    public DateOnly? LeftOn { get; init; }
    public int Order { get; set; }
}

/// <summary>One person on one day, as the day was worked out. Reports only read, add up and print it.</summary>
/// <param name="SecondLeave">Set when two halves of a day were taken as two kinds of leave.</param>
/// <param name="AtWork">The shift is still going on, so nothing is missing yet.</param>
public sealed record Fact(int Person, DateOnly Date, int Unit, int? Shift, int? Planned, bool Rest, bool Holiday, int? LeaveType, decimal LeaveDays, DateTime? In, DateTime? Last, int Punches, int Late, int Early, bool Excused,
    int Before, int After, int? Work, int Overtime, DayCode Code, decimal Pay, string Symbol, bool Corrected, int? SecondLeave = null, bool AtWork = false)
{
    public bool DayOff => Rest || Holiday;
    /// <summary>The last punch, when there is more than one. A single punch is never printed twice.</summary>
    public DateTime? Out => Punches > 1 ? Last : null;
    /// <summary>Minutes that count against the person. An approved late arrival or early exit does not.</summary>
    public int LateCounted => Excused ? 0 : Late;
    public int EarlyCounted => Excused ? 0 : Early;
    public bool Absent => Code == DayCode.Absent && !DayOff && LeaveDays == 0;
    public bool Here => Code is DayCode.Present or DayCode.HalfDay or DayCode.OnePunch;
}

/// <summary>A fact with the names that belong to it.</summary>
internal sealed record PersonDay(Person P, Fact F, Unit? U, Shift? S);

/// <summary>Reads for one user: what they may see, and the names everything is printed with.</summary>
internal sealed class Desk(Db db, Clock clock, Settings settings)
{
    public Db Db => db;
    public Clock Clock => clock;
    public Settings Settings => settings;
    public Func<string, bool> Can { get; set; } = _ => false;
    public Dictionary<int, Unit> Units { get; private set; } = [];
    public Dictionary<int, Shift> Shifts { get; private set; } = [];
    public Dictionary<int, LeaveType> LeaveTypes { get; private set; } = [];

    public async Task Open()
    {
        Units = await db.Units.AsNoTracking().ToDictionaryAsync(u => u.Id);
        Shifts = await db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id);
        LeaveTypes = await db.LeaveTypes.AsNoTracking().ToDictionaryAsync(l => l.Id);
    }

    public string UnitName(int? id) => id is { } u && Units.TryGetValue(u, out var unit) ? unit.Name : "";
    public string? LeaveCode(int? id) => id is { } l && LeaveTypes.TryGetValue(l, out var type) ? type.Code : null;
    public bool PaidLeave(int? id) => id is { } l && LeaveTypes.TryGetValue(l, out var type) && type.Paid;

    /// <summary>
    /// Days belong to the unit of that day, so they are limited by it and not by where the person works today: people who moved
    /// stay in the old months of their old unit, as in the muster. That is why the usual filter is replaced here.
    /// </summary>
    public async Task<IQueryable<Day>> Days(Choices c)
    {
        var see = db.VisibleUnits;
        var days = db.Days.IgnoreQueryFilters().AsNoTracking().Where(d => (see == null || see.Contains(d.UnitId)) && d.Date >= c.From && d.Date <= c.To);
        if (await c.UnitsBelow(db) is { } units) days = days.Where(d => units.Contains(d.UnitId));
        if (c.HasPeople) { var ids = c.OfPeople(db.Employees.IgnoreQueryFilters()).Select(e => e.Id); days = days.Where(d => ids.Contains(d.EmployeeId)); }
        if (c.Shifts.Length > 0) { var shifts = c.Shifts; days = days.Where(d => d.ShiftId != null ? shifts.Contains(d.ShiftId.Value) : d.PlannedShiftId != null && shifts.Contains(d.PlannedShiftId.Value)); }
        return days;
    }

    /// <summary>People of the units this user sees, today.</summary>
    public async Task<IQueryable<Employee>> Employees(Choices c)
    {
        var people = c.OfPeople(db.Employees.AsNoTracking());
        if (await c.UnitsBelow(db) is { } units) people = people.Where(e => units.Contains(e.UnitId));
        return people;
    }

    public async IAsyncEnumerable<Fact> Facts(IQueryable<Day> days)
    {
        var moment = Moment.Of(clock, settings);
        await foreach (var f in Select(days).AsAsyncEnumerable())
        {
            var s = Shifts.GetValueOrDefault(f.Shift ?? f.Planned ?? 0);
            yield return moment.AtWork(f.Date, f.Punches, s?.StartsAt, s?.EndsAt, s?.EarlyBefore is not null) ? f with { AtWork = true } : f;
        }
    }

    private IQueryable<Fact> Select(IQueryable<Day> days) => days.Select(d => new Fact(d.EmployeeId, d.Date, d.UnitId, d.ShiftId, d.PlannedShiftId, d.IsRest, d.IsHoliday, d.LeaveTypeId, d.LeaveDays, d.FirstIn, d.LastPunch, d.Punches,
        d.LateMinutes, d.EarlyMinutes, d.Excused, d.BeforeMinutes, d.AfterMinutes, d.WorkMinutes, d.OvertimeMinutes, d.Code, d.Pay, d.Symbol, d.Corrected,
        d.LeaveDays < 1 ? null : db.DayAllowances.Where(a => a.EmployeeId == d.EmployeeId && a.Date == d.Date && a.LeaveDays > 0 && a.LeaveTypeId != d.LeaveTypeId).Select(a => a.LeaveTypeId).FirstOrDefault(), false));

    /// <summary>The people behind days or events that were already limited to the units of this user.</summary>
    public async Task<Dictionary<int, Person>> People(IEnumerable<int> of)
    {
        var ids = of.Distinct().ToArray();
        var list = await db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => ids.Contains(e.Id)).Select(e => new Person
        {
            Id = e.Id, EmpNo = e.EmpNo, Name = e.Name, DeviceNo = e.DeviceNo, CardNo = e.CardNo, UnitId = e.UnitId, JoinDate = e.JoinDate, LeftOn = e.LeftOn,
            Department = e.Department!.Name, Designation = e.Designation!.Name, Grade = e.Grade!.Name, Batch = e.Batch!.Name, Category = e.Category!.Name,
        }).ToListAsync();
        list.Sort((a, b) => Order.Text.Compare(a.Name, b.Name) is var n and not 0 ? n : Order.Text.Compare(a.EmpNo, b.EmpNo));
        for (var i = 0; i < list.Count; i++) list[i].Order = i;
        return list.ToDictionary(p => p.Id);
    }

    /// <summary>Days with their names, by date and then by name.</summary>
    public async Task<List<PersonDay>> Read(IQueryable<Day> days)
    {
        var facts = await Facts(days).ToListAsync();
        var people = await People(facts.Select(f => f.Person));
        var rows = facts.ConvertAll(f => new PersonDay(people[f.Person], f, Units.GetValueOrDefault(f.Unit), (f.Shift ?? f.Planned) is { } s ? Shifts.GetValueOrDefault(s) : null));
        rows.Sort((a, b) => a.F.Date.CompareTo(b.F.Date) is var n and not 0 ? n : a.P.Order.CompareTo(b.P.Order));
        return rows;
    }
}

internal static class Order
{
    /// <summary>"NM9" before "NM10", and capitals make no difference.</summary>
    public static readonly StringComparer Text = CultureInfo.GetCultureInfo("en-IN").CompareInfo.GetStringComparer(CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
}
