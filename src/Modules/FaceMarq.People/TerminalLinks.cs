using System.Text.Json;

namespace FaceMarq.People;

/// <summary>
/// Keeps the terminals in step when someone joins, moves, leaves or gets another device number.
/// It only notes what each terminal has to do; the terminal picks that up when it calls in.
/// </summary>
public sealed class TerminalLinks(Db db, Clock clock, Settings settings)
{
    /// <summary>Terminals where people of a unit punch: its own, and those of other units it shares.</summary>
    internal Task<List<Terminal>> Of(int unitId) => db.Terminals.IgnoreQueryFilters().AsNoTracking()
        // someone moving to a unit is sent there even when the user sees only the unit they come from
        .Where(t => t.RetiredAt == null && (t.UnitId == unitId || db.UnitTerminals.Any(u => u.UnitId == unitId && u.TerminalId == t.Id))).OrderBy(t => t.Name).ToListAsync();

    private Task<List<TerminalPerson>> On(int employeeId) => db.TerminalPeople.IgnoreQueryFilters().Include(p => p.Terminal).Where(p => p.EmployeeId == employeeId).ToListAsync(); // the caller has checked the person

    /// <summary>A face is stored here, so it can be sent to any terminal again.</summary>
    internal Task<bool> FaceStored(int employeeId) => db.DeviceTemplates.IgnoreQueryFilters().AnyAsync(t => t.EmployeeId == employeeId); // the caller has checked the person

    public async Task Send(Employee e, IReadOnlyList<Terminal> to)
    {
        if (e.DeviceNo is null || to.Count == 0) return;
        var known = (await On(e.Id)).ToDictionary(p => p.TerminalId);
        var face = await FaceStored(e.Id);
        foreach (var t in to)
        {
            if (known.GetValueOrDefault(t.Id) is { State: OnTerminal.Present or OnTerminal.Wanted }) continue;
            // a tablet asks the server each time, so there is nothing to send
            var ready = t.Family == TerminalFamily.Kiosk;
            var row = known.GetValueOrDefault(t.Id) ?? db.TerminalPeople.Add(new TerminalPerson { TerminalId = t.Id, EmployeeId = e.Id }).Entity;
            (row.State, row.HasFace, row.UpdatedAt) = (ready ? OnTerminal.Present : OnTerminal.Wanted, false, clock.Utc);
            if (!ready) await Job(t.Id, face ? JobKind.SendFace : JobKind.SendPerson, e, e.DeviceNo);
        }
    }

    /// <param name="ask">On a newly connected terminal the person stays until somebody has answered there.</param>
    public async Task Remove(Employee e, Func<Terminal, bool> from, long? deviceNo, bool ask)
    {
        foreach (var row in await On(e.Id))
        {
            if (!from(row.Terminal!) || row.State == OnTerminal.Removing) continue;
            if (row.Terminal!.Family == TerminalFamily.Kiosk || deviceNo is null) { db.TerminalPeople.Remove(row); continue; }
            var wait = ask && !settings.TerminalSettled(row.TerminalId);
            if (wait && row.State == OnTerminal.Present) continue;
            await db.TerminalJobs.IgnoreQueryFilters().Where(j => j.EmployeeId == e.Id && j.TerminalId == row.TerminalId && j.State == JobState.Waiting && (j.Kind == JobKind.SendFace || j.Kind == JobKind.SendPerson))
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.State, JobState.Cancelled).SetProperty(j => j.FinishedAt, clock.Utc));
            // not sent yet as far as anybody knows. If the terminal has the person after all, its list shows it
            if (wait) { db.TerminalPeople.Remove(row); continue; }
            (row.State, row.UpdatedAt) = (OnTerminal.Removing, clock.Utc);
            await Job(row.TerminalId, JobKind.RemovePerson, e, deviceNo);
        }
    }

    /// <summary>
    /// The person now belongs to another unit. They are sent to its terminals and stay on those they know: many work in more than one place.
    /// Only tablets follow the unit by themselves.
    /// </summary>
    public async Task Move(Employee e, int unitId)
    {
        var there = await Of(unitId);
        // whoever was taken off by hand before belongs there now
        foreach (var t in there) await Pick(t.Id, p => p with { Left = [.. p.Left.Where(id => id != e.Id)] });
        await Send(e, there);
        await Remove(e, t => t.Family == TerminalFamily.Kiosk && there.All(x => x.Id != t.Id), e.DeviceNo, ask: true);
        // the new terminals need the face, and it may exist on an old one only
        if (e.DeviceNo is not null && !await FaceStored(e.Id))
            foreach (var row in (await On(e.Id)).Where(r => r is { HasFace: true, State: OnTerminal.Present } && r.Terminal!.Family != TerminalFamily.Kiosk)) await Job(row.TerminalId, JobKind.FetchFace, e, e.DeviceNo);
    }

    /// <summary>Off one terminal, by hand, and not sent there again by itself.</summary>
    public async Task TakeOff(Employee e, int terminal)
    {
        await Pick(terminal, p => new([.. p.Kept.Where(id => id != e.Id)], [.. p.Left.Append(e.Id).Distinct().Order()]));
        await Remove(e, t => t.Id == terminal, e.DeviceNo, ask: false);
    }

    /// <summary>Saved together with everything else the caller changes, and only then known to others.</summary>
    private async Task Pick(int terminal, Func<HandPicked, HandPicked> change)
    {
        var key = HandPicked.Key(terminal);
        var row = await db.Settings.FindAsync(key);
        var old = row is null ? HandPicked.None : JsonSerializer.Deserialize<HandPicked>(row.Value)!;
        var next = change(old);
        if (next.Kept.SequenceEqual(old.Kept) && next.Left.SequenceEqual(old.Left)) return;
        row ??= db.Settings.Add(new Setting { Key = key, Value = "" }).Entity;
        (row.Value, row.UpdatedAt) = (JsonSerializer.Serialize(next), clock.Utc);
        db.SavedChanges += (_, _) => settings.Forget();
    }

    /// <summary>Terminals know people by this number, so the old entry goes and a new one comes.</summary>
    public async Task Renumber(Employee e, long? before)
    {
        var rows = (await On(e.Id)).Where(r => r.State is OnTerminal.Present or OnTerminal.Wanted && r.Terminal!.Family != TerminalFamily.Kiosk).ToList();
        var face = await FaceStored(e.Id);
        foreach (var row in rows)
        {
            if (before is not null) await Job(row.TerminalId, JobKind.RemovePerson, e, before);
            if (e.DeviceNo is null) { row.State = OnTerminal.Removing; continue; }
            (row.State, row.HasFace, row.UpdatedAt) = (OnTerminal.Wanted, false, clock.Utc);
            await Job(row.TerminalId, face ? JobKind.SendFace : JobKind.SendPerson, e, e.DeviceNo);
        }
    }

    private async Task Job(int terminalId, JobKind kind, Employee e, long? deviceNo)
    {
        if (await db.TerminalJobs.IgnoreQueryFilters().AnyAsync(j => j.TerminalId == terminalId && j.Kind == kind && j.EmployeeId == e.Id && j.DeviceNo == deviceNo && j.State == JobState.Waiting)) return;
        db.TerminalJobs.Add(new TerminalJob { TerminalId = terminalId, Kind = kind, EmployeeId = e.Id, DeviceNo = deviceNo, CreatedAt = clock.Utc, CreatedById = db.Actor.UserId });
    }
}
