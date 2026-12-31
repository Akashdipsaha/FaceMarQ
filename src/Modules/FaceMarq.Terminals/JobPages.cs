using FaceMarq.Terminals.Api;

namespace FaceMarq.Terminals;

/// <summary>What terminals were told to do, and what came of it.</summary>
internal static class JobPages
{
    private const int LongestPeriod = 62;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/jobs", async (int? terminal, string? state, JobKind? kind, string? q, DateOnly? from, DateOnly? to, int? page, Db db, Clock clock) =>
        {
            var jobs = db.TerminalJobs.AsNoTracking().Where(j => (terminal == null || j.TerminalId == terminal) && (kind == null || j.Kind == kind));
            if (from is { } f) { var start = clock.ToUtc(f.ToDateTime(TimeOnly.MinValue)); jobs = jobs.Where(j => j.CreatedAt >= start); }
            if (to is { } l) { var end = clock.ToUtc(l.AddDays(1).ToDateTime(TimeOnly.MinValue)); jobs = jobs.Where(j => j.CreatedAt < end); }
            if (!string.IsNullOrWhiteSpace(q))
            {
                var people = PeoplePages.Matching(db.Employees, q).Select(e => e.Id);
                jobs = jobs.Where(j => j.EmployeeId != null && people.Contains(j.EmployeeId.Value));
            }
            var open = await jobs.CountAsync(j => j.State == JobState.Waiting || j.State == JobState.Sent);
            var failed = await jobs.CountAsync(j => j.State == JobState.Failed);
            jobs = state switch { "open" => jobs.Where(j => j.State == JobState.Waiting || j.State == JobState.Sent), _ when Enum.TryParse<JobState>(state, out var s) => jobs.Where(j => j.State == s), _ => jobs };
            // open ones in the order the terminal gets them, the rest newest first
            var sorted = state == "open" ? jobs.OrderByDescending(j => j.State == JobState.Sent).ThenBy(j => j.Id) : jobs.OrderByDescending(j => j.Id);
            var rows = await sorted.Skip(Math.Max(0, page ?? 0) * 100).Take(100).Select(j => new
            {
                Job = j, Terminal = j.Terminal!.Name, Person = j.Employee!.Name, j.Employee.EmpNo, j.Employee.PhotoId, By = db.Users.Where(u => u.Id == j.CreatedById).Select(u => u.DisplayName).FirstOrDefault(),
            }).ToListAsync();
            return new TerminalJobsPage([.. rows.Select(r => new TerminalJobRow(r.Job.Id, r.Job.TerminalId, r.Terminal, r.Job.Kind, r.Job.State, r.Person is null ? null : r.Job.EmployeeId, r.Person, r.EmpNo, r.PhotoId, r.Job.DeviceNo, r.Job.StartAt, r.Job.EndAt, r.Job.Attempts, r.Job.Result, r.By,
                r.Job.CreatedAt, r.Job.SentAt, r.Job.FinishedAt, r.Job.State == JobState.Waiting && r.Job.SentAt is { } sent ? sent + JobQueue.Pause(r.Job.Attempts) : null))], await jobs.CountAsync(), open, failed);
        }).Needs(Permissions.TerminalsView);

        api.MapPost("/{id:int}/jobs", async (int id, JobInput input, Db db, Me me, Views views, JobQueue queue, Clock clock) =>
        {
            var t = await views.OwnDevice(id);
            switch (input.Kind)
            {
                case JobKind.SetClock or JobKind.ReadInfo:
                    break;
                case JobKind.RemoveManagers:
                    if (!me.Can(Permissions.TerminalsManage)) throw new Problem("Only someone who may change terminals can remove their managers.", status: 403);
                    break;
                case JobKind.FetchFace:
                    var people = await TerminalPages.ToFetch(db, t, input.All).Select(p => p.EmployeeId).ToListAsync();
                    if (people.Count == 0) throw new Problem("There are no faces to fetch from this terminal.");
                    return new Changed(await queue.ForPeople(id, JobKind.FetchFace, people, me.UserId));
                case JobKind.ReadPunches:
                    if (input.From is not { } from || input.To is not { } to) throw new Problem("Choose a period.", "from");
                    if (to < from) throw new Problem("The end is before the beginning.", "to");
                    if ((to - from).TotalDays > LongestPeriod) throw new Problem($"Read at most {LongestPeriod} days at once.", "from");
                    if (from > clock.Now) throw new Problem("This period has not begun yet.", "from");
                    return new Changed(await queue.For(id, input.Kind, me.UserId, from, to) ? 1 : 0);
                default:
                    throw new Problem("Choose people for this on the page Send people.");
            }
            return new Changed(await queue.For(id, input.Kind, me.UserId) ? 1 : 0);
        }).Needs(Permissions.TerminalsSend);

        api.MapPost("/jobs/retry", async (JobsInput input, Db db, JobQueue queue) =>
        {
            var jobs = await Theirs(db, input.Jobs).Where(j => (j.State == JobState.Failed || j.State == JobState.Cancelled) && j.Terminal!.RetiredAt == null).ToListAsync();
            var n = 0;
            foreach (var j in jobs.OrderByDescending(j => j.Id))
            {
                // something newer was already sent for this person; the old job would undo it
                if (j.EmployeeId is { } e && await db.TerminalJobs.AnyAsync(x => x.TerminalId == j.TerminalId && x.EmployeeId == e && x.Id > j.Id && x.State != JobState.Cancelled && x.State != JobState.Failed)) continue;
                (j.State, j.Attempts, j.SentAt, j.FinishedAt, j.Result) = (JobState.Waiting, 0, null, null, null);
                if (j.EmployeeId is { } id && await db.TerminalPeople.FirstOrDefaultAsync(p => p.TerminalId == j.TerminalId && p.EmployeeId == id) is { State: OnTerminal.Failed } row) row.State = j.Kind == JobKind.RemovePerson ? OnTerminal.Removing : OnTerminal.Wanted;
                await db.SaveChangesAsync();
                n++;
            }
            if (n == 0) throw new Problem(jobs.Count == 0 ? "Only failed or cancelled jobs can be tried again." : "A newer job for the same people has already been done.", status: 409);
            foreach (var t in jobs.Select(j => j.TerminalId).Distinct()) await queue.Tell(t);
            return new Changed(n);
        }).Needs(Permissions.TerminalsSend);

        api.MapPost("/jobs/cancel", async (JobsInput input, Db db, Me me, Facts facts, JobQueue queue, Clock clock) =>
        {
            var jobs = await Theirs(db, input.Jobs).Where(j => (j.State == JobState.Waiting || j.State == JobState.Sent)).ToListAsync();
            if (jobs.Count == 0) throw new Problem("These jobs are already finished.", status: 409);
            foreach (var j in jobs) (j.State, j.FinishedAt, j.Result) = (JobState.Cancelled, clock.Utc, $"Cancelled by {me.DisplayName}.");
            foreach (var same in jobs.Where(j => j.EmployeeId is not null).GroupBy(j => j.TerminalId))
            {
                // otherwise the automatic care would send the same thing again a minute later
                var sends = same.Where(j => j.Kind is JobKind.SendFace or JobKind.SendPerson).Select(j => j.EmployeeId!.Value).ToList();
                var removals = same.Where(j => j.Kind == JobKind.RemovePerson).Select(j => j.EmployeeId!.Value).ToList();
                var rows = await db.TerminalPeople.Where(p => p.TerminalId == same.Key && (sends.Contains(p.EmployeeId) || removals.Contains(p.EmployeeId))).ToListAsync();
                foreach (var row in rows)
                    if (removals.Contains(row.EmployeeId)) row.State = OnTerminal.Present;
                    else if (row.State != OnTerminal.Present) db.TerminalPeople.Remove(row);
                var notThere = sends.Where(id => rows.All(r => r.EmployeeId != id || r.State != OnTerminal.Present)).ToList();
                if (notThere.Count > 0) await PeoplePages.TakeOff(db, facts, clock, same.Key, notThere);
                if (removals.Count > 0) await PeoplePages.PutOn(db, facts, clock, same.Key, removals);
            }
            await db.SaveChangesAsync();
            foreach (var t in jobs.Select(j => j.TerminalId).Distinct()) await queue.Tell(t);
            return new Changed(jobs.Count);
        }).Needs(Permissions.TerminalsSend);
    }

    /// <summary>On a shared terminal there are also jobs for people of units the user cannot see. Those are left alone.</summary>
    private static IQueryable<TerminalJob> Theirs(Db db, long[] ids) => db.TerminalJobs.Where(j => ids.Contains(j.Id) && (j.EmployeeId == null || db.Employees.Any(e => e.Id == j.EmployeeId)));
}
