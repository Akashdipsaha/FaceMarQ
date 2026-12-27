using FaceMarq.Core.Attendance;
using FaceMarq.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FaceMarq.Platform;

/// <summary>
/// The only place that writes attendance days. Reads punches, rules, roster, holidays and approved requests,
/// lets the engine work out each day, and stores what changed. Closed months are left alone.
/// </summary>
public sealed class DayKeeper(Db db, Clock clock, Settings settings)
{
    private static readonly PersonRules NoRules = new() { Mode = ShiftMode.Flexible, LateApplies = false };

    /// <summary>Rebuilds the days of these people. Days after today are not made.</summary>
    public async Task Rebuild(IReadOnlyCollection<int> employees, DateOnly from, DateOnly to, Progress? progress = null, CancellationToken cancel = default)
    {
        if (to > clock.Today) to = clock.Today;
        if (from > to || employees.Count == 0) return;
        var shifts = (await db.Shifts.AsNoTracking().ToListAsync(cancel)).ToDictionary(s => s.Id, s => s.ToTimes());
        var groups = (await db.AutoGroups.AsNoTracking().Include(g => g.Windows).Include(g => g.Shifts).AsSplitQuery().ToListAsync(cancel)).ToDictionary(g => g.Id, g => g.ToAutoShifts());
        var holidays = (await db.HolidayGroups.AsNoTracking().SelectMany(g => g.Holidays, (g, h) => new { g.Id, h.Date }).Where(x => x.Date >= from.AddDays(-1) && x.Date <= to.AddDays(2)).ToListAsync(cancel)).Select(x => (x.Id, x.Date)).ToHashSet();
        var calendars = await db.Units.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.HolidayGroupId, cancel);
        var slabs = (await db.OvertimeRanges.AsNoTracking().OrderBy(o => o.FromMinutes).ToListAsync(cancel)).Select(o => new OvertimeSlab(o.FromMinutes, o.ToMinutes, o.Counts)).ToList();
        var engine = new Engine(shifts, settings.Policy(slabs));
        var done = 0;
        foreach (var part in employees.Distinct().Order().Chunk(50))
        {
            // a few weeks at a time keeps memory small when years are rebuilt
            for (var start = from; start <= to; start = start.AddDays(62))
                await Part(part, start, start.AddDays(61) < to ? start.AddDays(61) : to, engine, groups, holidays, calendars, cancel);
            done += part.Length;
            if (progress is not null) await progress.Report(done, employees.Count);
        }
    }

    private async Task Part(int[] ids, DateOnly from, DateOnly to, Engine engine, Dictionary<int, AutoShifts> groups, HashSet<(int, DateOnly)> holidays, Dictionary<int, int?> calendars, CancellationToken cancel)
    {
        await using var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancel) : null;
        await Lock(db, ids, cancel);
        var day0 = from.AddDays(-1);
        var (begin, end) = (from.ToDateTime(TimeOnly.MinValue), to.AddDays(2).ToDateTime(TimeOnly.MinValue));

        var people = await db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => ids.Contains(e.Id)).Select(e => new { e.Id, e.UnitId, e.JoinDate, e.LeftOn }).ToListAsync(cancel);
        var rules = (await db.WorkRules.AsNoTracking().Where(r => ids.Contains(r.EmployeeId)).ToListAsync(cancel)).ToLookup(r => r.EmployeeId);
        var units = (await db.EmployeeUnits.AsNoTracking().Where(u => ids.Contains(u.EmployeeId)).ToListAsync(cancel)).ToLookup(u => u.EmployeeId);
        var roster = await db.RosterDays.IgnoreQueryFilters().AsNoTracking().Where(r => ids.Contains(r.EmployeeId) && r.Date >= day0 && r.Date <= to.AddDays(2)).ToDictionaryAsync(r => (r.EmployeeId, r.Date), cancel);
        var allowances = (await db.DayAllowances.AsNoTracking().Include(a => a.LeaveType).Where(a => ids.Contains(a.EmployeeId) && a.Date >= day0 && a.Date <= to.AddDays(2)).ToListAsync(cancel)).ToLookup(a => (a.EmployeeId, a.Date));
        var punches = (await db.Punches.IgnoreQueryFilters().Where(p => ids.Contains(p.EmployeeId) && p.State == PunchState.Counted && p.At < end && (p.At >= begin || p.Day == day0)).OrderBy(p => p.At).ThenBy(p => p.Id).ToListAsync(cancel)).ToLookup(p => p.EmployeeId);
        var corrected = (await db.Corrections.IgnoreQueryFilters().AsNoTracking().Where(c => ids.Contains(c.EmployeeId) && c.Date >= day0 && c.Date <= to).Select(c => new { c.EmployeeId, c.Date }).ToListAsync(cancel)).Select(c => (c.EmployeeId, c.Date)).ToHashSet();
        var locked = (await db.MonthLocks.IgnoreQueryFilters().AsNoTracking().Select(l => new { l.UnitId, l.Month }).ToListAsync(cancel)).Select(l => (l.UnitId, l.Month)).ToHashSet();
        var stored = (await db.Days.IgnoreQueryFilters().Where(d => ids.Contains(d.EmployeeId) && d.Date >= day0 && d.Date <= to).ToListAsync(cancel)).ToDictionary(d => (d.EmployeeId, d.Date));

        foreach (var e in people)
        {
            var mine = rules[e.Id].OrderByDescending(r => r.Since).ToList();
            var moves = units[e.Id].OrderByDescending(u => u.Since).ToList();
            WorkRule? RuleOn(DateOnly d) => mine.FirstOrDefault(r => r.Since <= d);
            int UnitOn(DateOnly d) => (moves.FirstOrDefault(u => u.Since <= d) ?? moves.LastOrDefault())?.UnitId ?? e.UnitId;
            PersonRules Rules(DateOnly d) => RuleOn(d) is not { } r ? NoRules : new PersonRules
            {
                Mode = r.Mode, ShiftId = r.ShiftId, Group = r.AutoGroupId is { } g ? groups.GetValueOrDefault(g) : null, Hours = r.Hours,
                LateApplies = r.LateApplies, OvertimeApplies = r.OvertimeApplies, OnePunchIsEnough = r.OnePunchIsEnough, EarlyArrivalCounts = r.EarlyArrivalCounts,
            };
            DayPlan Plan(DateOnly d)
            {
                var r = RuleOn(d);
                var turn = roster.GetValueOrDefault((e.Id, d));
                var calendar = r?.HolidayGroupId ?? calendars.GetValueOrDefault(UnitOn(d));
                var extra = allowances[(e.Id, d)].ToList();
                var leave = extra.Where(a => a.LeaveDays > 0).ToList();
                return new DayPlan(turn?.ShiftId, turn?.IsRest ?? (r is not null && RestOf(r.Rest).Includes(d)), calendar is { } c && holidays.Contains((c, d)),
                    leave.Sum(a => a.LeaveDays), leave.Any(a => a.LeaveType!.Paid), extra.Any(a => a.OnDuty));
            }

            var before = punches[e.Id].Where(p => p.At < begin).ToList();
            var results = engine.Replay(Rules, Plan, punches[e.Id].Where(p => p.At >= begin).Select(p => p.At), before.Count > 0 ? (day0, before.Select(p => p.At)) : null).ToDictionary(r => r.Date);

            // where each punch ended up
            var places = results.Values.SelectMany(r => r.Punches.Select((at, i) => (at, r.Date, Way: i % 2 == 0 ? Direction.In : Direction.Out))).ToLookup(x => x.at);
            foreach (var same in punches[e.Id].GroupBy(p => p.At))
            {
                var spots = places[same.Key].ToList();
                foreach (var (p, i) in same.Select((p, i) => (p, i)))
                {
                    var (date, way) = i < spots.Count ? (spots[i].Date, spots[i].Way) : (p.Day, Direction.None);
                    if (date <= to && !locked.Contains((UnitOn(date), new DateOnly(date.Year, date.Month, 1)))) (p.Day, p.Direction) = (date, way);
                }
            }

            for (var d = before.Count > 0 ? day0 : from; d <= to; d = d.AddDays(1))
            {
                var unit = UnitOn(d);
                if (locked.Contains((unit, new DateOnly(d.Year, d.Month, 1)))) continue;
                var old = stored.GetValueOrDefault((e.Id, d));
                var worked = results.GetValueOrDefault(d);
                var employed = (e.JoinDate ?? moves.LastOrDefault()?.Since ?? d) <= d && !(e.LeftOn < d);
                if (!employed && worked is not { Punches.Count: > 0 })
                {
                    if (old is not null) db.Days.Remove(old);
                    continue;
                }
                var plan = Plan(d);
                var result = worked ?? engine.Empty(Rules(d), d, plan);
                var row = old ?? db.Days.Add(new Day { EmployeeId = e.Id, Date = d, Symbol = "" }).Entity;
                var leave = allowances[(e.Id, d)].FirstOrDefault(a => a.LeaveDays > 0);
                row.UnitId = unit;
                row.PlannedShiftId = Engine.PlannedShift(Rules(d), plan);
                row.ShiftId = result.ShiftId;
                (row.IsRest, row.IsHoliday) = (plan.IsRest, plan.IsHoliday);
                (row.LeaveTypeId, row.LeaveDays) = (leave?.LeaveTypeId, plan.LeaveDays);
                (row.FirstIn, row.LastOut, row.LastPunch, row.Punches) = (result.In, result.Out, result.LastPunch, result.Punches.Count);
                (row.LateMinutes, row.EarlyMinutes, row.Excused) = (result.LateMinutes, result.EarlyMinutes, allowances[(e.Id, d)].Any(a => a.Excused));
                (row.BeforeMinutes, row.AfterMinutes, row.WorkMinutes, row.OvertimeMinutes) = (result.MinutesBefore, result.MinutesAfter, result.WorkMinutes, result.OvertimeMinutes);
                (row.Code, row.Pay, row.Corrected) = (result.Code, result.Pay, corrected.Contains((e.Id, d)));
                var counts = !row.Excused;
                row.Symbol = Symbols.For(result.Code, plan.IsRest, plan.IsHoliday, counts ? result.LateMinutes : 0, counts ? result.EarlyMinutes : 0, leave?.LeaveType?.Code);
            }
        }
        await db.SaveChangesAsync(cancel);
        if (own is not null) { await own.CommitAsync(cancel); db.ChangeTracker.Clear(); }
    }

    /// <summary>One change at a time per person. Released when the transaction ends.</summary>
    public static Task Lock(Db db, IEnumerable<int> employees, CancellationToken cancel = default)
    {
        var ids = employees.Order().ToArray();
        return db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(7001, id) from (select unnest({ids}) id order by 1) x", cancel);
    }

    private readonly Dictionary<string, RestDays> _rest = [];
    private RestDays RestOf(string text) => _rest.TryGetValue(text, out var r) ? r : _rest[text] = RestDays.Parse(text);
}
