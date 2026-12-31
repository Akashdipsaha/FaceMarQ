using FaceMarq.Time.Api;
using Microsoft.EntityFrameworkCore.Storage;

namespace FaceMarq.Time;

/// <summary>
/// Adds, moves, removes and puts back punches. A moved punch stays as it was, marked removed, and a new one takes its place: the
/// terminal could send its memory again, and the original must neither be lost nor come back. A preview does exactly the
/// same work and then undoes it, so what is shown is what will be saved.
/// </summary>
/// <remarks>
/// New punches are written here and not by <see cref="PunchIntake"/>, which is for punches that arrive: it would announce them on
/// every open page during a preview, and refuse people whose exception was just accepted.
/// </remarks>
public sealed class Corrector(Db db, DayKeeper keeper, Clock clock, Me me, Live live)
{
    public const int MostPeople = 200;
    private sealed record Entry(int EmployeeId, Punch Punch, CorrectionAction Action, DateTime? OldAt, DateTime? NewAt, DateOnly? Was);

    public static string MovedRef(long id) => $"moved:{id}";

    public async Task<CorrectionResult> Apply(CorrectionInput input)
    {
        if (input.Changes.Count is 0 or > 50) throw new Problem("Change at least one punch.");
        var reason = Reason(input.Reason, input.Preview);
        await using var transaction = await Begin([input.EmployeeId]);
        var history = await UnitHistory.Load(db, [input.EmployeeId]);
        history.Refuse(input.EmployeeId, input.Date);
        var (first, last) = (input.Date.AddDays(-1), input.Date.AddDays(1));
        // a missing night punch can turn every later night around, so all days until today are compared
        var until = clock.Today > last ? clock.Today : last;
        var before = await Figures(input.EmployeeId, first, until);

        List<Entry> entries = [];
        foreach (var change in input.Changes)
        {
            if (change.At is { } time && (DateOnly.FromDateTime(time) < input.Date || DateOnly.FromDateTime(time) > last)) throw new Problem("Choose a time on this day or the morning after.", "at");
            entries.AddRange(change.Action switch
            {
                PunchChangeKind.Add => await Add(input.EmployeeId, change.At ?? throw new Problem("Enter a time.", "at"), reason, history),
                PunchChangeKind.Move => await Move(input.EmployeeId, change, reason, history),
                PunchChangeKind.Remove => await Remove(input.EmployeeId, change, history),
                _ => await PutBack(input.EmployeeId, change, history),
            });
        }
        await Finish(entries, reason, history, input.Date);
        var after = await Figures(input.EmployeeId, first, until);
        List<DayChange> days = [];
        for (var d = first; d <= until; d = d.AddDays(1))
        {
            var (a, b) = (before.GetValueOrDefault(d), after.GetValueOrDefault(d));
            if (d == input.Date || a != b) days.Add(new DayChange(d, a, b));
        }
        if (input.Preview) await Undo(transaction);
        else
        {
            db.Audit("Corrected", "Day", $"{history.EmpNoOf(input.EmployeeId)} · {history.NameOf(input.EmployeeId)}, {input.Date:d MMM yyyy}", $"{input.EmployeeId},{input.Date:yyyy-MM-dd}", new { reason, changes = entries.Select(e => new { action = e.Action.ToString(), e.OldAt, e.NewAt }) });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            Tell(entries, history);
        }
        return new CorrectionResult(days);
    }

    /// <summary>The same correction for many days, such as after a terminal was out of order. Days that cannot be changed are listed with the reason.</summary>
    public async Task<BulkCorrectionResult> ApplyMany(BulkCorrectionInput input)
    {
        if (input.Days.Count == 0) throw new Problem("Select at least one day.");
        if (input.Days.Select(d => d.EmployeeId).Distinct().Count() > MostPeople || input.Days.Count > 500) throw new Problem($"Correct at most {MostPeople} people at once.");
        if (input.Mode == FillMode.Times && input.InAt is null && input.OutAt is null) throw new Problem("Enter a time in, a time out, or both.", "inAt");
        if (input.InAt is < 0 or >= 1440) throw new Problem("Enter a time between 00:00 and 23:59.", "inAt");
        if (input.OutAt is < 0 or >= 2880) throw new Problem("Enter a time between 00:00 and 23:59.", "outAt");
        if (input.OutAt <= input.InAt) throw new Problem("The time out must be after the time in. For a night shift, tick that it is on the next morning.", "outAt");
        var reason = Reason(input.Reason, input.Preview);
        var ids = input.Days.Select(d => d.EmployeeId).Distinct().ToArray();
        await using var transaction = await Begin(ids);
        var history = await UnitHistory.Load(db, ids);
        var (from, to) = (input.Days.Min(d => d.Date), input.Days.Max(d => d.Date));
        var days = await Scope.Days(db).Include(d => d.Shift).Include(d => d.PlannedShift).Where(d => ids.Contains(d.EmployeeId) && d.Date >= from && d.Date <= to).ToDictionaryAsync(d => (d.EmployeeId, d.Date));

        List<Entry> entries = [];
        Dictionary<BulkDay, (List<DateTime> Added, string? Problem)> done = [];
        foreach (var item in input.Days.Distinct())
        {
            history.Own(item.EmployeeId, item.Date);
            List<DateTime> added = [];
            string? problem = null;
            try
            {
                history.Refuse(item.EmployeeId, item.Date);
                foreach (var at in Missing(days.GetValueOrDefault((item.EmployeeId, item.Date)), item.Date, input))
                {
                    entries.AddRange(await Add(item.EmployeeId, at, reason, history));
                    added.Add(at);
                }
            }
            catch (Problem p) { problem = p.Message; }
            done[item] = (added, problem);
        }
        await Finish(entries, reason, history, null);
        var after = await Scope.Days(db).Where(d => ids.Contains(d.EmployeeId) && d.Date >= from && d.Date <= to).Select(d => new { d.EmployeeId, d.Date, d.Symbol, d.WorkMinutes }).ToDictionaryAsync(d => (d.EmployeeId, d.Date));
        var rows = done.Select(x => (x.Key, x.Value, Was: days.GetValueOrDefault((x.Key.EmployeeId, x.Key.Date)), Is: after.GetValueOrDefault((x.Key.EmployeeId, x.Key.Date)))).Select(x => new BulkResultRow(x.Key.EmployeeId, history.NameOf(x.Key.EmployeeId), history.EmpNoOf(x.Key.EmployeeId), x.Key.Date, x.Value.Added,
            x.Was?.Symbol, x.Is?.Symbol, x.Was?.WorkMinutes, x.Is?.WorkMinutes, x.Value.Problem)).OrderBy(r => r.Problem != null).ThenBy(r => r.Name).ThenBy(r => r.Date).ToList();
        var changed = rows.Count(r => r.Added.Count > 0);
        if (input.Preview || changed == 0) await Undo(transaction);
        else
        {
            db.Audit("Corrected", "Day", $"{changed} days of {rows.Where(r => r.Added.Count > 0).Select(r => r.EmployeeId).Distinct().Count()} people, {from:d MMM yyyy}{(to > from ? $" to {to:d MMM yyyy}" : "")}", null, new { reason, days = rows.Where(r => r.Added.Count > 0).Select(r => new { r.EmpNo, r.Date, r.Added }) });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            Tell(entries, history);
        }
        return new BulkCorrectionResult(rows, changed);
    }

    /// <summary>Which times to add to a day, or why none.</summary>
    private List<DateTime> Missing(Day? day, DateOnly date, BulkCorrectionInput input)
    {
        DateTime At(int minutes) => date.ToDateTime(TimeOnly.MinValue).AddMinutes(minutes);
        if (day is null) throw new Problem("Nothing was worked out for this day.");
        if (day.Punches > 1 && day.Punches % 2 == 0) throw new Problem("No punch is missing.");
        if (day.Punches == 0 && (day.IsRest || day.IsHoliday)) throw new Problem("It was a day off.");
        if (day.Punches == 0 && day.LeaveDays > 0) throw new Problem("The person was on leave.");
        var given = input.Mode == FillMode.Times;
        var shift = (day.Shift ?? day.PlannedShift) is { EarlyBefore: not null } s ? s : null;
        if (!given && shift is null) throw new Problem("There is no shift with fixed times. Enter the times instead.");
        // a time that was not entered is only used to tell which punch is missing
        var start = given && input.InAt is { } i ? At(i) : shift is null ? (DateTime?)null : At(shift.StartsAt);
        var end = given && input.OutAt is { } o ? At(o) : shift is null ? (DateTime?)null : At(shift.EndsAt + (Scope.Night(shift.StartsAt, shift.EndsAt) ? 1440 : 0));
        var (mayIn, mayOut) = (!given || input.InAt is not null, !given || input.OutAt is not null);
        if (day.Punches == 0)
        {
            if (!mayIn) throw new Problem("There is no punch at all. Enter the time in as well.");
            return mayOut && end <= clock.Now ? [start!.Value, end.Value] : [start!.Value];
        }
        // one punch close to the end is the way out, so the way in is what is missing
        var (first, last) = (day.FirstIn!.Value, day.LastPunch!.Value);
        if (day.Punches == 1 && (start is null ? first >= end : end is null ? first > start : (first - end.Value).Duration() < (first - start.Value).Duration()))
        {
            if (!mayIn) throw new Problem("The time in is missing, not the time out.");
            return start is { } at && at < first ? [at] : throw new Problem($"The only punch is at {first:HH:mm}, before the time in.");
        }
        if (!mayOut) throw new Problem("The time out is missing, not the time in.");
        if (!given && end > clock.Now) throw new Problem("The shift is not over yet.");
        return end is { } leave && leave > last ? [leave] : throw new Problem($"The last punch is at {last:HH:mm}, after the time out.");
    }

    /// <summary>Counts a punch from the exceptions, with its terminal and picture. Also for people who were blocked or had left: someone has decided.</summary>
    internal async Task<long> Accept(int employee, DateTime at, PunchIssue issue, string reason, UnitHistory history)
    {
        history.Refuse(employee, DateOnly.FromDateTime(at));
        var punch = await db.Punches.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.EmployeeId == employee && p.At == at && (p.State == PunchState.Counted || p.TerminalId == issue.TerminalId));
        if (punch is { State: PunchState.Counted }) return punch.Id;
        if (punch is null)
        {
            punch = new Punch
            {
                EmployeeId = employee, At = at, Day = DateOnly.FromDateTime(at), TerminalId = issue.TerminalId, Source = PunchSource.Terminal, SourceRef = $"issue:{issue.Id}", PhotoId = issue.PhotoId,
                ReceivedAt = issue.ReceivedAt, Note = reason, CreatedById = me.UserId,
            };
            db.Punches.Add(punch);
        }
        punch.State = PunchState.Counted;
        await db.SaveChangesAsync();
        await Finish([new(employee, punch, CorrectionAction.Added, null, at, null)], reason, history, null);
        return punch.Id;
    }

    /* ------------------------------------------------------------------ the four changes */

    private async Task<List<Entry>> Add(int employee, DateTime at, string reason, UnitHistory history, string? sourceRef = null)
    {
        at = new DateTime(at.Year, at.Month, at.Day, at.Hour, at.Minute, at.Second);
        var date = DateOnly.FromDateTime(at);
        history.Refuse(employee, date);
        if (at > clock.Now) throw new Problem($"{at:HH:mm} on {at:d MMM} has not come yet.", "at");
        var person = history.Of(employee);
        if (person.LeftOn < date) throw new Problem($"{person.Name} left on {person.LeftOn:d MMM yyyy}.", "at");
        if (person.BlockedFrom <= date && !(person.BlockedUntil < date)) throw new Problem($"{person.Name} is blocked on {date:d MMM yyyy}. Unblock the person first.", "at");
        var same = await db.Punches.IgnoreQueryFilters().Where(p => p.EmployeeId == employee && p.At == at).ToListAsync();
        if (same.Any(p => p.State == PunchState.Counted)) throw new Problem($"There is already a punch at {at:HH:mm}.", "at");
        var punch = same.FirstOrDefault(p => p.TerminalId == null);
        if (punch is null) db.Punches.Add(punch = new Punch { EmployeeId = employee, At = at, Day = date, ReceivedAt = clock.Utc });
        (punch.State, punch.Source, punch.Note, punch.CreatedById, punch.SourceRef) = (PunchState.Counted, PunchSource.Manual, reason, me.UserId, sourceRef);
        await db.SaveChangesAsync();
        return [new(employee, punch, CorrectionAction.Added, null, at, null)];
    }

    private async Task<List<Entry>> Move(int employee, PunchChange change, string reason, UnitHistory history)
    {
        var old = await Find(employee, change, history);
        if (old.State != PunchState.Counted) throw new Problem("This punch does not count. Put it back first.");
        var at = change.At ?? throw new Problem("Enter a time.", "at");
        if (at == old.At) return [];
        old.State = PunchState.Removed;
        await db.SaveChangesAsync();
        var fresh = (await Add(employee, at, reason, history, MovedRef(old.Id)))[0].Punch;
        return [new(employee, fresh, CorrectionAction.Moved, old.At, at, old.Day)];
    }

    private async Task<List<Entry>> Remove(int employee, PunchChange change, UnitHistory history)
    {
        var punch = await Find(employee, change, history);
        if (punch.State == PunchState.Removed) return [];
        punch.State = PunchState.Removed;
        await db.SaveChangesAsync();
        return [new(employee, punch, CorrectionAction.Removed, punch.At, null, punch.Day)];
    }

    private async Task<List<Entry>> PutBack(int employee, PunchChange change, UnitHistory history)
    {
        var punch = await Find(employee, change, history);
        if (punch.State == PunchState.Counted) return [];
        // when it had been moved, the punch that took its place goes
        var instead = await db.Punches.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.SourceRef == MovedRef(punch.Id) && p.State == PunchState.Counted);
        if (instead is not null) { history.Refuse(employee, instead.Day); instead.State = PunchState.Removed; }
        punch.State = PunchState.Counted;
        await db.SaveChangesAsync();
        return [new(employee, punch, CorrectionAction.Added, instead?.At ?? punch.At, punch.At, instead?.Day)];
    }

    private async Task<Punch> Find(int employee, PunchChange change, UnitHistory history)
    {
        var punch = await db.Punches.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == change.PunchId && p.EmployeeId == employee) ?? throw Problem.NotFound("punch");
        history.Refuse(employee, punch.Day);
        return punch;
    }

    /* ---------------------------------------------------------------------- working out */

    /// <summary>Works out the days again and writes the history under the day each punch ended up on.</summary>
    private async Task Finish(List<Entry> entries, string reason, UnitHistory history, DateOnly? day)
    {
        if (entries.Count == 0) return;
        var rows = entries.Select(e => (e, Row: new Correction { EmployeeId = e.EmployeeId, Date = e.Was ?? DateOnly.FromDateTime(e.Punch.At), Action = e.Action, PunchId = e.Punch.Id, OldAt = e.OldAt, NewAt = e.NewAt, Reason = reason, CreatedById = me.UserId, CreatedAt = clock.Utc })).ToList();
        db.Corrections.AddRange(rows.Select(r => r.Row));
        await db.SaveChangesAsync();
        await Work();

        var late = false;
        foreach (var (e, row) in rows)
        {
            // on the first of a month an early punch can belong to the evening before, which may be closed
            if (e.Punch is { State: PunchState.Counted, Direction: Direction.None } && history.Closed(e.EmployeeId, e.Punch.Day.AddDays(-1)))
                throw UnitHistory.ClosedMonth(e.Punch.Day.AddDays(-1), history.UnitName(history.UnitOn(e.EmployeeId, e.Punch.Day.AddDays(-1))));
            if (e.Punch.State != PunchState.Counted || e.Punch.Day == row.Date) continue;
            // the day it came from keeps its mark as well
            if (e.Was is { } was && e.Action == CorrectionAction.Moved) db.Corrections.Add(new Correction { EmployeeId = row.EmployeeId, Date = e.Punch.Day, Action = row.Action, PunchId = row.PunchId, OldAt = row.OldAt, NewAt = row.NewAt, Reason = reason, CreatedById = me.UserId, CreatedAt = row.CreatedAt });
            else row.Date = e.Punch.Day;
            late = true;
        }
        await db.SaveChangesAsync();
        if (late) await Work();

        async Task Work()
        {
            // one day earlier, because a punch after midnight can belong to the evening before
            var spans = entries.GroupBy(e => e.EmployeeId).Select(g =>
            {
                List<DateOnly> dates = [.. g.SelectMany(e => new[] { e.Punch.Day, DateOnly.FromDateTime(e.Punch.At), e.Was ?? e.Punch.Day }), .. day is { } d ? [d] : Array.Empty<DateOnly>()];
                return (Id: g.Key, From: dates.Min().AddDays(-1), To: dates.Max().AddDays(1));
            }).ToList();
            foreach (var same in spans.GroupBy(s => (s.From, s.To))) await keeper.Rebuild([.. same.Select(s => s.Id)], same.Key.From, same.Key.To);
        }
    }

    /// <summary>Pages that show today follow at once.</summary>
    private void Tell(List<Entry> entries, UnitHistory history)
    {
        foreach (var e in entries.Where(e => e.Punch.State == PunchState.Counted && e.Punch.Day == clock.Today).Take(50))
            live.Send(new LiveEvent("punch", history.UnitOn(e.EmployeeId, e.Punch.Day), new { id = e.Punch.Id, employeeId = e.EmployeeId, name = history.NameOf(e.EmployeeId), empNo = history.EmpNoOf(e.EmployeeId), photoId = history.PhotoOf(e.EmployeeId), at = e.Punch.At, terminalId = e.Punch.TerminalId, source = e.Punch.Source.ToString(), direction = e.Punch.Direction.ToString() }));
    }

    private async Task<Dictionary<DateOnly, DayFigures>> Figures(int employee, DateOnly from, DateOnly to) =>
        await db.Days.IgnoreQueryFilters().AsNoTracking().Where(d => d.EmployeeId == employee && d.Date >= from && d.Date <= to)
            .Select(d => new DayFigures(d.Date, d.Shift!.Code, d.FirstIn, d.Punches > 1 ? d.LastPunch : null, d.Punches, d.WorkMinutes, d.LateMinutes, d.EarlyMinutes, d.OvertimeMinutes, d.Symbol, d.Pay)).ToDictionaryAsync(d => d.Date);

    private async Task<IDbContextTransaction> Begin(int[] people)
    {
        var transaction = await db.Database.BeginTransactionAsync();
        await DayKeeper.Lock(db, people);
        return transaction;
    }

    private async Task Undo(IDbContextTransaction transaction)
    {
        await transaction.RollbackAsync();
        db.ChangeTracker.Clear();
    }

    public static string Reason(string? text, bool preview = false)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0 && preview) return "Preview";
        return text.Length is 0 or > 500 ? throw new Problem("Say why, in at most 500 characters. It stays with the day.", "reason") : text;
    }
}

internal static class CorrectionPoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/corrections", (CorrectionInput input, Corrector corrector) => corrector.Apply(input)).Needs(Permissions.TimeCorrect);
        api.MapPost("/corrections/many", (BulkCorrectionInput input, Corrector corrector) => corrector.ApplyMany(input)).Needs(Permissions.TimeCorrect);
    }
}
