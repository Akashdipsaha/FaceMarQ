using System.Globalization;

namespace FaceMarq.Requests;

/// <summary>
/// What an approved request does to the person's days, and how it is undone. Leave, duty and excuses are rows that belong to the
/// request; missed punches carry its number; a shift change remembers the roster it replaced. So a revoked request takes back
/// exactly what it did, and nothing somebody else changed since.
/// </summary>
internal sealed class Effects(Db db, DayKeeper keeper, PunchIntake intake, LeaveBalances balances, Clock clock)
{
    private static string RefOf(int request) => $"request:{request}";

    /// <summary>Call inside a transaction that holds the lock of the person.</summary>
    public async Task Apply(Request r, PersonPlan plan)
    {
        var days = plan.Counted(r.Kind, r.FirstDay, r.LastDay, balances.Rules);
        plan.RefuseClosed(PersonPlan.Days(r.FirstDay, r.LastDay));
        switch (r.Kind)
        {
            case RequestKind.Leave:
                if (days.Count == 0) throw new Problem("All these days are days off by now, so no leave is needed.", status: 409);
                var share = r.HalfDay ? 0.5m : 1m;
                var there = (await db.DayAllowances.Where(a => a.EmployeeId == r.EmployeeId && a.Date >= r.FirstDay && a.Date <= r.LastDay).ToListAsync()).ToLookup(a => a.Date);
                foreach (var d in days)
                {
                    if (there[d].Sum(a => a.LeaveDays) + share > 1 || there[d].Any(a => a.OnDuty)) throw new Problem($"{plan.Person.Name} already has leave or duty on {d:d MMM yyyy}.", status: 409);
                    db.DayAllowances.Add(new DayAllowance { EmployeeId = r.EmployeeId, Date = d, RequestId = r.Id, LeaveTypeId = r.LeaveTypeId, LeaveDays = share });
                }
                break;
            case RequestKind.Duty:
                foreach (var d in days) db.DayAllowances.Add(new DayAllowance { EmployeeId = r.EmployeeId, Date = d, RequestId = r.Id, OnDuty = true });
                break;
            case RequestKind.LateOrEarly:
                db.DayAllowances.Add(new DayAllowance { EmployeeId = r.EmployeeId, Date = r.FirstDay, RequestId = r.Id, Excused = true });
                break;
            case RequestKind.MissedPunch:
                foreach (var at in new[] { r.InAt, r.OutAt }.OfType<DateTime>()) await AddPunch(r, plan, at);
                break;
            case RequestKind.ShiftChange:
                await ChangeRoster(r, days);
                break;
        }
        await db.SaveChangesAsync();
        await Rebuild(r);
    }

    public async Task Undo(Request r, PersonPlan plan, string reason)
    {
        plan.RefuseClosed(PersonPlan.Days(r.FirstDay, r.LastDay));
        await db.DayAllowances.Where(a => a.RequestId == r.Id).ExecuteDeleteAsync();
        if (r.Kind == RequestKind.MissedPunch)
        {
            // without the unit filter: the person was checked before
            foreach (var p in await db.Punches.IgnoreQueryFilters().Where(p => p.EmployeeId == r.EmployeeId && p.SourceRef == RefOf(r.Id) && p.State == PunchState.Counted).ToListAsync())
            {
                plan.RefuseClosed([p.Day]);
                p.State = PunchState.Removed;
                db.Corrections.Add(new Correction { EmployeeId = r.EmployeeId, Date = p.Day, Action = CorrectionAction.Removed, PunchId = p.Id, OldAt = p.At, Reason = Cut(reason), RequestId = r.Id, CreatedById = db.Actor.UserId, CreatedAt = clock.Utc });
            }
        }
        if (r.Kind == RequestKind.ShiftChange) await RestoreRoster(r);
        await db.SaveChangesAsync();
        await Rebuild(r);
    }

    private Task Rebuild(Request r) => keeper.Rebuild([r.EmployeeId], r.FirstDay.AddDays(-1), r.LastDay.AddDays(1));

    private async Task AddPunch(Request r, PersonPlan plan, DateTime at)
    {
        plan.RefuseClosed([DateOnly.FromDateTime(at)]);
        if (at > clock.Now) throw new Problem($"{at:HH:mm} on {at:d MMM} has not come yet.", status: 409);
        var reason = Cut(r.Reason);
        var added = await intake.Add(new NewPunch(at, PunchSource.Manual) { EmployeeId = r.EmployeeId, SourceRef = RefOf(r.Id), Note = reason, CreatedById = db.Actor.UserId });
        if (added.Outcome is PunchOutcome.Blocked or PunchOutcome.Left) throw new Problem($"{plan.Person.Name} {(added.Outcome == PunchOutcome.Left ? "had already left" : "is blocked")} on {at:d MMM yyyy}, so no punch can be added.", status: 409);
        if (added.PunchId is not { } id) throw new Problem($"A punch at {at:d MMM, HH:mm} cannot be added.", status: 409);
        var punch = await db.Punches.IgnoreQueryFilters().SingleAsync(p => p.Id == id);
        if (added.Outcome == PunchOutcome.Repeat)
        {
            if (punch.State == PunchState.Counted) throw new Problem($"There is already a punch at {at:HH:mm} on {at:d MMM}.", status: 409);
            // it was added by hand once and taken away again
            (punch.State, punch.Source, punch.SourceRef, punch.Note, punch.CreatedById) = (PunchState.Counted, PunchSource.Manual, RefOf(r.Id), reason, db.Actor.UserId);
            await db.SaveChangesAsync();
            await Rebuild(r);
        }
        plan.RefuseClosed([punch.Day]);
        db.Corrections.Add(new Correction { EmployeeId = r.EmployeeId, Date = punch.Day, Action = CorrectionAction.Added, PunchId = punch.Id, NewAt = at, Reason = reason, RequestId = r.Id, CreatedById = db.Actor.UserId, CreatedAt = clock.Utc });
        await db.SaveChangesAsync();
    }

    /* ---------------------------------------------------------------- roster */

    // written as "2026-12-27=5" for shift 5, "=R" for a day off and "=-" for no entry
    private async Task ChangeRoster(Request r, List<DateOnly> days)
    {
        var there = await db.RosterDays.IgnoreQueryFilters().Where(x => x.EmployeeId == r.EmployeeId && x.Date >= r.FirstDay && x.Date <= r.LastDay).ToDictionaryAsync(x => x.Date);
        List<string> before = [];
        foreach (var d in days)
        {
            var old = there.GetValueOrDefault(d);
            before.Add($"{d:yyyy-MM-dd}={(old is null ? "-" : $"{old.ShiftId}{(old.IsRest ? "R" : "")}")}");
            var row = old ?? db.RosterDays.Add(new RosterDay { EmployeeId = r.EmployeeId, Date = d }).Entity;
            (row.ShiftId, row.IsRest) = (r.ShiftId, false);
        }
        r.Steps.Add(new RequestStep { Level = r.Level, Action = Actions.Roster, Note = string.Join(';', before), At = clock.Utc });
    }

    private async Task RestoreRoster(Request r)
    {
        var there = await db.RosterDays.IgnoreQueryFilters().Where(x => x.EmployeeId == r.EmployeeId && x.Date >= r.FirstDay && x.Date <= r.LastDay).ToDictionaryAsync(x => x.Date);
        foreach (var step in r.Steps.Where(s => s.Action == Actions.Roster).ToList())
        {
            foreach (var (date, shift, isRest, existed) in ReadRoster(step.Note))
            {
                // somebody planned this day anew since; that stays
                if (there.GetValueOrDefault(date) is not { IsRest: false } now || now.ShiftId != r.ShiftId) continue;
                if (existed) (now.ShiftId, now.IsRest) = (shift, isRest);
                else db.RosterDays.Remove(now);
            }
        }
    }

    public static IEnumerable<(DateOnly Date, int? Shift, bool IsRest, bool Existed)> ReadRoster(string? note)
    {
        foreach (var part in (note ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var (date, value) = (DateOnly.ParseExact(part[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture), part[11..]);
            yield return (date, int.TryParse(value.TrimEnd('R'), out var id) ? id : null, value.EndsWith('R'), value != "-");
        }
    }

    private static string Cut(string text) => text.Length > 500 ? text[..500] : text;
}
