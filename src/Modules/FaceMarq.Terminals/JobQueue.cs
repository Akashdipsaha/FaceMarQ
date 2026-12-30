namespace FaceMarq.Terminals;

/// <summary>Wakes the automatic care when something changed that matters for the terminals.</summary>
public sealed class Bell
{
    private readonly SemaphoreSlim _rung = new(0, 1);
    public void Ring() { try { _rung.Release(); } catch (SemaphoreFullException) { } }
    public Task Wait(TimeSpan most, CancellationToken stop) => _rung.WaitAsync(most, stop);
}

/// <summary>Writes jobs for terminals. They are handed out in order when the terminal calls in.</summary>
public sealed class JobQueue(Db db, Clock clock, Live live)
{
    public const int MostAttempts = 5;
    private static readonly JobKind[] AboutPeople = [JobKind.SendPerson, JobKind.SendFace, JobKind.RemovePerson];

    /// <summary>After a failed attempt the terminal gets a break, longer each time.</summary>
    public static TimeSpan Pause(int attempts) => attempts switch { 0 => TimeSpan.Zero, 1 => TimeSpan.FromMinutes(1), 2 => TimeSpan.FromMinutes(5), 3 => TimeSpan.FromMinutes(15), _ => TimeSpan.FromHours(1) };
    public static bool Due(TerminalJob job, DateTimeOffset now) => job.SentAt is null || job.SentAt + Pause(job.Attempts) <= now;

    /// <summary>One job per person. An older one about the same person that has not begun is replaced, so nobody is sent and removed in the wrong order.</summary>
    public async Task<int> ForPeople(int terminal, JobKind kind, IReadOnlyCollection<int> employees, int? by)
    {
        var saved = 0;
        foreach (var part in employees.Distinct().Chunk(500))
        {
            var people = await db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => part.Contains(e.Id) && e.DeviceNo != null).Select(e => new { e.Id, e.DeviceNo }).ToListAsync();
            var ids = people.Select(p => p.Id).ToArray();
            var now = clock.Utc;
            var kinds = AboutPeople.Contains(kind) ? AboutPeople : [kind];
            await db.TerminalJobs.IgnoreQueryFilters().Where(j => j.TerminalId == terminal && j.State == JobState.Waiting && j.EmployeeId != null && ids.Contains(j.EmployeeId.Value) && kinds.Contains(j.Kind))
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.State, JobState.Cancelled).SetProperty(j => j.FinishedAt, now).SetProperty(j => j.Result, "Replaced by a newer job."));
            db.TerminalJobs.AddRange(people.OrderBy(p => p.DeviceNo).Select(p => new TerminalJob { TerminalId = terminal, Kind = kind, EmployeeId = p.Id, DeviceNo = p.DeviceNo, State = JobState.Waiting, CreatedById = by, CreatedAt = now }));
            if (AboutPeople.Contains(kind))
            {
                var rows = await db.TerminalPeople.IgnoreQueryFilters().Where(p => p.TerminalId == terminal && ids.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId);
                foreach (var id in ids)
                    if (kind == JobKind.RemovePerson) { if (rows.TryGetValue(id, out var row)) (row.State, row.UpdatedAt) = (OnTerminal.Removing, now); }
                    else if (!rows.TryGetValue(id, out var row)) db.TerminalPeople.Add(new TerminalPerson { TerminalId = terminal, EmployeeId = id, State = OnTerminal.Wanted, UpdatedAt = now });
                    else if (row.State != OnTerminal.Present) row.State = OnTerminal.Wanted;
            }
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            saved += people.Count;
        }
        if (saved > 0) await Tell(terminal);
        return saved;
    }

    /// <summary>A job about the terminal itself. The same one is not queued twice.</summary>
    public async Task<bool> For(int terminal, JobKind kind, int? by, DateTime? from = null, DateTime? to = null)
    {
        if (await db.TerminalJobs.IgnoreQueryFilters().AnyAsync(j => j.TerminalId == terminal && j.Kind == kind && j.StartAt == from && j.EndAt == to && (j.State == JobState.Waiting || j.State == JobState.Sent))) return false;
        db.TerminalJobs.Add(new TerminalJob { TerminalId = terminal, Kind = kind, StartAt = from, EndAt = to, State = JobState.Waiting, CreatedById = by, CreatedAt = clock.Utc });
        await db.SaveChangesAsync();
        await Tell(terminal);
        return true;
    }

    public async Task Tell(int terminal)
    {
        var unit = await db.Terminals.IgnoreQueryFilters().Where(t => t.Id == terminal).Select(t => (int?)t.UnitId).FirstOrDefaultAsync();
        if (unit is not null) live.Send(new LiveEvent("job", unit, new { terminalId = terminal }));
    }
}
