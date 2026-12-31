using System.Globalization;
using FaceMarq.Time.Api;

namespace FaceMarq.Time;

/// <summary>Who works which shift on which date, where it differs from the person's rule.</summary>
internal static class Roster
{
    private const int LongestView = 42;
    private const string PatternKey = "time.patterns";

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/roster", async (DateOnly from, DateOnly to, [AsParameters] PeopleFilter f, int? skip, int? take, Db db) =>
        {
            if (to < from || to.DayNumber - from.DayNumber >= LongestView) throw new Problem($"Show at most {LongestView} days.");
            var q = await db.Employees.AsNoTracking().Where(e => e.State == EmployeeState.Active || e.LeftOn >= from).Of(f, db);
            var page = await q.OrderBy(e => e.Name).ThenBy(e => e.Id).Skip(skip ?? 0).Take(Math.Clamp(take ?? 200, 1, 500)).Select(e => new { e.Id, e.Name, e.EmpNo, e.PhotoId, Unit = e.Unit!.Name, Department = e.Department!.Name }).ToListAsync();
            var plan = await Planner.Load(db, [.. page.Select(p => p.Id)], from, to);
            return new Page<RosterRow>([.. page.Select(p => plan.Row(p.Id, p.Name, p.EmpNo, p.PhotoId, p.Unit, p.Department))], await q.CountAsync());
        }).Needs(Permissions.TimeView);

        api.MapPost("/roster", async (RosterInput input, Db db, DayKeeper keeper, Clock clock, Tasks tasks, Me me) =>
        {
            if (input.Changes.Count == 0) throw new Problem("There is nothing to save.");
            if (input.Changes.Count > 40_000) throw new Problem("Save at most 40,000 days at once. Choose a shorter period or fewer people.");
            var changes = input.Changes.DistinctBy(c => (c.EmployeeId, c.Date)).ToList();
            var people = changes.Select(c => c.EmployeeId).Distinct().ToArray();
            var (from, to) = (changes.Min(c => c.Date), changes.Max(c => c.Date));
            if (from < clock.Today.AddYears(-2) || to > clock.Today.AddYears(2)) throw new Problem("Plan at most two years ahead.");
            var shifts = changes.Where(c => c is { Clear: false, ShiftId: not null }).Select(c => c.ShiftId!.Value).Distinct().ToArray();
            if (await db.Shifts.CountAsync(s => shifts.Contains(s.Id)) != shifts.Length) throw Problem.NotFound("shift");
            var history = await UnitHistory.Load(db, people);
            foreach (var c in changes) history.Refuse(c.EmployeeId, c.Date);

            await using var transaction = await db.Database.BeginTransactionAsync();
            await DayKeeper.Lock(db, people);
            var stored = await db.RosterDays.Where(r => people.Contains(r.EmployeeId) && r.Date >= from && r.Date <= to).ToDictionaryAsync(r => (r.EmployeeId, r.Date));
            foreach (var c in changes)
            {
                var row = stored.GetValueOrDefault((c.EmployeeId, c.Date));
                if (c.Clear) { if (row is not null) db.RosterDays.Remove(row); continue; }
                row ??= db.RosterDays.Add(new RosterDay { EmployeeId = c.EmployeeId, Date = c.Date }).Entity;
                (row.ShiftId, row.IsRest) = (c.IsRest ? null : c.ShiftId, c.IsRest);
            }
            db.Audit("Changed", "Roster", $"{changes.Count} days of {people.Length} people, {from:d MMM yyyy} to {to:d MMM yyyy}", null, new { days = changes.Take(2000).Select(c => new { c.EmployeeId, c.Date, c.ShiftId, c.IsRest, c.Clear }) });
            await db.SaveChangesAsync();
            int? task = null;
            // only days that have begun are worked out already
            if (from <= clock.Today && people.Length <= Corrector.MostPeople) await keeper.Rebuild(people, from, to);
            await transaction.CommitAsync();
            if (from <= clock.Today && people.Length > Corrector.MostPeople) task = await Closing.StartRebuild(tasks, me, people, from, to < clock.Today ? to : clock.Today, $"Work out {people.Length} people again");
            return new RosterSaved(changes.Count, people.Length, task);
        }).Needs(Permissions.TimeRoster);

        api.MapPost("/roster/copy", async (RosterCopy input, Db db) =>
        {
            if (input.Weeks is < 1 or > 26) throw new Problem("Copy to between 1 and 26 weeks.", "weeks");
            var people = await Mine(db, input.People);
            var last = input.Week.AddDays(7 * input.Weeks + 6);
            var plan = await Planner.Load(db, people, input.Week, last);
            List<RosterChange> changes = [];
            var skipped = 0;
            foreach (var id in people)
                for (var i = 7; i < 7 * (input.Weeks + 1); i++)
                    Put(plan, id, input.Week.AddDays(i), plan.On(id, input.Week.AddDays(i % 7)), changes, ref skipped);
            return new RosterProposal(changes, people.Length, skipped, []);
        }).Needs(Permissions.TimeRoster);

        api.MapPost("/roster/rotate", async (RosterRotate input, Db db, Clock clock) =>
        {
            var p = input.Pattern;
            if (p.Steps.Count is < 1 or > 31) throw new Problem("Add at least one step.", "steps");
            if (p.EveryDays is < 1 or > 31) throw new Problem("Change between every day and every 31 days.", "everyDays");
            if (input.To < input.From) throw new Problem("The last day is before the first.", "to");
            if (input.To.DayNumber - input.From.DayNumber > 366) throw new Problem("Rotate at most one year at a time.", "to");
            var people = await Mine(db, input.People);
            var plan = await Planner.Load(db, people, input.From.AddDays(-1), input.To);
            // people with automatic shifts have no planned one, so the last one they worked says where they are
            var worked = input.ContinueEach ? await db.Days.Where(d => people.Contains(d.EmployeeId) && d.ShiftId != null && d.Date < input.From && d.Date > input.From.AddDays(-15)).GroupBy(d => d.EmployeeId).Select(g => g.OrderByDescending(d => d.Date).Select(d => new { d.EmployeeId, d.ShiftId }).First()).ToDictionaryAsync(d => d.EmployeeId, d => d.ShiftId) : [];
            List<RosterChange> changes = [];
            var skipped = 0;
            foreach (var id in people)
            {
                var start = 0;
                if (input.ContinueEach)
                {
                    var now = plan.On(id, input.From.AddDays(-1)) is { Auto: false, ShiftId: { } own } ? own : worked.GetValueOrDefault(id);
                    var at = now is null ? -1 : p.Steps.ToList().FindIndex(s => s.ShiftId == now);
                    start = at + 1;
                }
                for (var d = input.From; d <= input.To; d = d.AddDays(1))
                {
                    var step = p.Steps[(start + (d.DayNumber - input.From.DayNumber) / p.EveryDays) % p.Steps.Count];
                    var rest = step.IsRest || p.KeepRest && plan.On(id, d).Rest;
                    Put(plan, id, d, rest ? new Turn(null, true, false) : step.ShiftId is null ? plan.Usual(id, d) : new Turn(step.ShiftId, false, false), changes, ref skipped);
                }
            }
            return new RosterProposal(changes, people.Length, skipped, []);
        }).Needs(Permissions.TimeRoster);

        api.MapGet("/roster/patterns", (Settings settings) => settings.Private<List<RosterPattern>>(PatternKey) ?? []).Needs(Permissions.TimeView);
        api.MapPut("/roster/patterns", async (RosterPattern[] input, Db db, Settings settings) =>
        {
            if (input.Length > 50 || input.Any(p => string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 60)) throw new Problem("Give the pattern a name of at most 60 characters.", "name");
            if (input.DistinctBy(p => p.Name!.Trim().ToLowerInvariant()).Count() != input.Length) throw new Problem("There is already a pattern with this name.", "name");
            await settings.Set(db, PatternKey, input);
            db.Audit("Changed", "Roster", "Rotation patterns", null, new { patterns = input.Select(p => p.Name) });
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.TimeRoster);

        api.MapGet("/roster/export", async (DateOnly from, DateOnly to, [AsParameters] PeopleFilter f, string? format, Db db) =>
        {
            if (to < from || to.DayNumber - from.DayNumber >= LongestView) throw new Problem($"Show at most {LongestView} days.");
            var people = await (await db.Employees.AsNoTracking().Where(e => e.State == EmployeeState.Active || e.LeftOn >= from).Of(f, db)).OrderBy(e => e.Name).ThenBy(e => e.Id).Take(20_000).Select(e => new { e.Id, e.Name, e.EmpNo, Unit = e.Unit!.Name }).ToListAsync();
            var plan = await Planner.Load(db, [.. people.Select(p => p.Id)], from, to);
            var codes = await db.Shifts.ToDictionaryAsync(s => s.Id, s => s.Code);
            db.Audit("Exported", "Roster", $"Roster {from:d MMM yyyy} to {to:d MMM yyyy}, {people.Count} people");
            await db.SaveChangesAsync();
            var days = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(i => from.AddDays(i)).Select(d => new Column<(int Id, string Name, string EmpNo, string Unit)>(d.ToString("yyyy-MM-dd"),
                r => plan.On(r.Id, d) is var t && t.Rest ? "WO" : t.Auto ? "AUTO" : t.ShiftId is { } s ? codes.GetValueOrDefault(s) : null, 11));
            // no title above the headings, so the same file can be changed and read in again
            return Sheets.Download($"Roster {from:yyyy-MM-dd}", people.Select(p => (p.Id, p.Name, p.EmpNo, p.Unit)), [new("Emp No", r => r.EmpNo, 14), new("Name", r => r.Name, 28), new("Unit", r => r.Unit, 20), .. days], format);
        }).Needs(Permissions.TimeView);

        api.MapPost("/roster/import", async (IFormFile file, Db db) =>
        {
            await using var stream = file.OpenReadStream();
            return await Import(db, Sheets.Read(stream));
        }).Needs(Permissions.TimeRoster).DisableAntiforgery();
    }

    /// <summary>The people given, if this user may see all of them.</summary>
    private static async Task<int[]> Mine(Db db, int[] ids)
    {
        if (ids.Length == 0) throw new Problem("Select at least one person.", "people");
        if (ids.Length > 5000) throw new Problem("Plan at most 5,000 people at once.", "people");
        ids = [.. ids.Distinct()];
        return await db.Employees.CountAsync(e => ids.Contains(e.Id)) == ids.Length ? ids : throw Problem.NotFound("person");
    }

    /// <summary>Notes a change only where the plan would really be different.</summary>
    private static void Put(Planner plan, int employee, DateOnly date, Turn wanted, List<RosterChange> changes, ref int skipped)
    {
        if (plan.Closed(employee, date) || !plan.Employed(employee, date)) { skipped++; return; }
        var now = plan.On(employee, date);
        if (now == wanted) return;
        if (plan.Base(employee, date) == wanted) changes.Add(new(employee, date, null, false, true));
        else changes.Add(new(employee, date, wanted.Rest || wanted.Auto ? null : wanted.ShiftId, wanted.Rest, false));
    }

    /// <summary>Reads a grid with a column per date, or lines with from, to and shift.</summary>
    private static async Task<RosterProposal> Import(Db db, List<Dictionary<string, string>> rows)
    {
        if (rows.Count == 0) throw new Problem("There are no rows below the headings.");
        string? Head(params string[] names) => rows[0].Keys.FirstOrDefault(k => names.Contains(k.Replace(" ", "").Replace("_", "").ToLowerInvariant()));
        var number = Head("empno", "employeeno", "employeenumber") ?? Head("idno", "deviceno") ?? throw new Problem("The first row needs a column \"Emp No\".");
        var byDevice = Head("empno", "employeeno", "employeenumber") is null;
        var (fromHead, toHead, shiftHead) = (Head("from", "fromdate", "startdate"), Head("to", "todate", "enddate"), Head("shift", "shiftcode"));
        var dates = rows[0].Keys.Select(k => (Head: k, Date: Date(k))).Where(x => x.Date is not null).Select(x => (x.Head, Date: x.Date!.Value)).ToList();
        if (dates.Count == 0 && (fromHead is null || shiftHead is null)) throw new Problem("No dates found. Use a column for each date, or the columns From, To and Shift. The exported roster shows how it should look.");

        var shifts = await db.Shifts.Where(s => s.ArchivedAt == null).ToDictionaryAsync(s => s.Code.ToUpperInvariant(), s => s.Id);
        var known = await db.Employees.AsNoTracking().Select(e => new { e.Id, e.EmpNo, e.DeviceNo }).ToListAsync();
        var people = byDevice ? known.Where(e => e.DeviceNo != null).ToDictionary(e => e.DeviceNo.ToString()!, e => e.Id) : known.ToDictionary(e => e.EmpNo.ToUpperInvariant(), e => e.Id);
        List<string> errors = [];
        Dictionary<(int, DateOnly), Turn?> wanted = [];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var no = row[number].Trim().ToUpperInvariant();
            if (no == "") continue;
            if (!people.TryGetValue(no, out var id)) { errors.Add($"Row {i + 2}: there is no person with the number {row[number]}."); continue; }
            if (dates.Count > 0)
                foreach (var (head, date) in dates) Read(id, date, row[head], i, date.ToString("d MMM"));
            else
            {
                if (Date(row[fromHead!]) is not { } from) { errors.Add($"Row {i + 2}: the first date cannot be read."); continue; }
                var to = toHead is null || row[toHead] == "" ? from : Date(row[toHead]);
                if (to is null || to < from || to.Value.DayNumber - from.DayNumber > 366) { errors.Add($"Row {i + 2}: the last date cannot be used."); continue; }
                for (var d = from; d <= to; d = d.AddDays(1)) if (!Read(id, d, row[shiftHead!], i, "Shift")) break;
            }
        }
        if (wanted.Count == 0) return new RosterProposal([], 0, 0, errors);
        if (wanted.Count > 40_000) throw new Problem("Import at most 40,000 days at once.");
        var plan = await Planner.Load(db, [.. wanted.Keys.Select(k => k.Item1).Distinct()], wanted.Keys.Min(k => k.Item2), wanted.Keys.Max(k => k.Item2));
        List<RosterChange> changes = [];
        var skipped = 0;
        foreach (var ((id, date), turn) in wanted) Put(plan, id, date, turn ?? plan.Base(id, date), changes, ref skipped);
        return new RosterProposal(changes, changes.Select(c => c.EmployeeId).Distinct().Count(), skipped, errors);

        bool Read(int id, DateOnly date, string text, int i, string where)
        {
            var t = text.Trim().ToUpperInvariant();
            if (t == "") return true;
            if (t is "WO" or "OFF" or "W/O") wanted[(id, date)] = new Turn(null, true, false);
            else if (t is "-" or "AUTO") wanted[(id, date)] = null;
            else if (shifts.TryGetValue(t, out var shift)) wanted[(id, date)] = new Turn(shift, false, false);
            else { errors.Add($"Row {i + 2}, {where}: \"{text}\" is not a shift. Use a shift code, WO for a day off, or - for the usual plan."); return false; }
            return true;
        }
    }

    private static readonly string[] DateForms = ["yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "dd-MMM-yyyy", "d-MMM-yy", "dd-MMM-yy", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "dd.MM.yyyy"];
    private static DateOnly? Date(string text) => DateTime.TryParseExact(text.Trim(), DateForms, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? DateOnly.FromDateTime(d) : null;
}

/// <summary>What someone does on a date. Auto: the first punch decides, and the shift given is only the usual one.</summary>
internal sealed record Turn(int? ShiftId, bool Rest, bool Auto);

/// <summary>Rules, weekly offs, holidays, leave and roster put together, for people and dates.</summary>
internal sealed class Planner
{
    private DateOnly _from, _to;
    private ILookup<int, WorkRule> _rules = null!;
    private Dictionary<(int, DateOnly), RosterDay> _roster = [];
    private Dictionary<(int, DateOnly), string> _leave = [];
    private HashSet<(int, DateOnly)> _holidays = [];
    private Dictionary<int, int?> _calendars = [];
    private Dictionary<int, int> _groups = [];
    private readonly Dictionary<string, RestDays> _rest = [];
    private UnitHistory _units = null!;

    public static async Task<Planner> Load(Db db, int[] people, DateOnly from, DateOnly to) => new()
    {
        _from = from, _to = to,
        _rules = (await db.WorkRules.AsNoTracking().Where(r => people.Contains(r.EmployeeId)).OrderByDescending(r => r.Since).ToListAsync()).ToLookup(r => r.EmployeeId),
        _roster = await db.RosterDays.AsNoTracking().Where(r => people.Contains(r.EmployeeId) && r.Date >= from && r.Date <= to).ToDictionaryAsync(r => (r.EmployeeId, r.Date)),
        _leave = (await db.DayAllowances.AsNoTracking().Where(a => people.Contains(a.EmployeeId) && a.Date >= from && a.Date <= to && (a.LeaveDays > 0 || a.OnDuty)).Select(a => new { a.EmployeeId, a.Date, Code = a.LeaveType!.Code ?? "OD" }).ToListAsync()).DistinctBy(a => (a.EmployeeId, a.Date)).ToDictionary(a => (a.EmployeeId, a.Date), a => a.Code),
        _holidays = [.. (await db.HolidayGroups.AsNoTracking().SelectMany(g => g.Holidays, (g, h) => new { g.Id, h.Date }).Where(h => h.Date >= from && h.Date <= to).ToListAsync()).Select(h => (h.Id, h.Date))],
        // people may belong to a unit this user sees only partly; its calendar still counts
        _calendars = await db.Units.IgnoreQueryFilters().ToDictionaryAsync(u => u.Id, u => u.HolidayGroupId),
        _groups = await db.AutoGroups.ToDictionaryAsync(g => g.Id, g => g.DefaultShiftId),
        _units = await UnitHistory.Load(db, people),
    };

    private WorkRule? Rule(int id, DateOnly d) => _rules[id].FirstOrDefault(r => r.Since <= d);

    /// <summary>What the person's rule says, without the roster.</summary>
    public Turn Base(int id, DateOnly d)
    {
        if (Rule(id, d) is not { } r) return new Turn(null, false, false);
        if (!_rest.TryGetValue(r.Rest, out var rest)) _rest[r.Rest] = rest = RestDays.Parse(r.Rest);
        if (rest.Includes(d)) return new Turn(null, true, false);
        return Usual(id, d);
    }

    public Turn On(int id, DateOnly d)
    {
        if (_roster.GetValueOrDefault((id, d)) is not { } set) return Base(id, d);
        if (set.IsRest) return new Turn(null, true, false);
        return set.ShiftId is { } shift ? new Turn(shift, false, false) : Usual(id, d);
    }

    /// <summary>The usual shift, on a day that would be off.</summary>
    public Turn Usual(int id, DateOnly d) => Rule(id, d) switch
    {
        { Mode: ShiftMode.Auto } r => new Turn(r.AutoGroupId is { } g ? _groups.GetValueOrDefault(g) : null, false, true),
        { Mode: ShiftMode.Fixed } r => new Turn(r.ShiftId, false, false),
        _ => new Turn(null, false, false),
    };

    public bool Closed(int id, DateOnly d) => _units.Closed(id, d);
    public bool Employed(int id, DateOnly d) => _units.Of(id) is var e && !(e.JoinDate > d) && !(e.LeftOn < d) && !_units.Away(id, d);

    public RosterRow Row(int id, string name, string empNo, Guid? photo, string unit, string? department)
    {
        var length = _to.DayNumber - _from.DayNumber + 1;
        var shifts = new int?[length];
        var flags = new int[length];
        List<RosterMark> set = [];
        List<RosterLeave> leave = [];
        for (var i = 0; i < length; i++)
        {
            var d = _from.AddDays(i);
            var plan = Base(id, d);
            // the usual shift is given for days off too, for when a day off is cancelled
            var usual = plan.Rest ? Usual(id, d) : plan;
            shifts[i] = usual.ShiftId;
            var calendar = Rule(id, d)?.HolidayGroupId ?? _calendars.GetValueOrDefault(_units.UnitOn(id, d));
            flags[i] = (plan.Rest ? 1 : 0) | (calendar is { } c && _holidays.Contains((c, d)) ? 2 : 0) | (Closed(id, d) ? 4 : 0) | (usual.Auto ? 8 : 0) | (Employed(id, d) ? 0 : 16);
            if (_roster.GetValueOrDefault((id, d)) is { } r) set.Add(new(i, r.ShiftId, r.IsRest));
            if (_leave.GetValueOrDefault((id, d)) is { } l) leave.Add(new(i, l));
        }
        return new RosterRow(id, name, empNo, photo, unit, department, shifts, flags, set, leave);
    }
}
