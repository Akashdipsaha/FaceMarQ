using FaceMarq.Requests.Api;

namespace FaceMarq.Requests;

/// <summary>Every change of a request goes through here: asking, answering, deciding and taking back.</summary>
internal sealed class RequestDesk(Db db, Me me, Clock clock, LeaveBalances balances, RequestReader reader, Effects effects, Notices notices)
{
    public const int LongestLeave = 180, LongestDuty = 62, LongestShiftChange = 31;

    /* ---------------------------------------------------------------- asking */

    /// <summary>Fills a request from the form and refuses what cannot be right.</summary>
    /// <returns>The days it is about, and what it does to the leave balance.</returns>
    private async Task<(PersonPlan Plan, List<DateOnly> Days, List<YearBalance> Balances)> Fill(Request r, RequestInput x)
    {
        var first = x.FirstDay ?? throw new Problem(x.Kind is RequestKind.MissedPunch or RequestKind.LateOrEarly ? "Choose the day." : "Choose the first day.", "firstDay");
        var last = x.Kind is RequestKind.MissedPunch or RequestKind.LateOrEarly || x.HalfDay ? first : x.LastDay ?? first;
        if (last < first) throw new Problem("The last day is before the first day.", "lastDay");
        var most = x.Kind switch { RequestKind.Leave => LongestLeave, RequestKind.Duty => LongestDuty, _ => LongestShiftChange };
        if (last > first.AddDays(most - 1)) throw new Problem($"Ask for at most {most} days at once.", "lastDay");
        if (last > clock.Today.AddYears(1)) throw new Problem("This is more than a year ahead.", "firstDay");
        var plan = (await PersonPlan.Load(db, [r.EmployeeId], first, last))[r.EmployeeId];
        if (!plan.Employed(first)) throw new Problem(plan.Person.LeftOn < first ? "The person has left before this day." : first < plan.Person.JoinDate ? "This is before the first day of work." : "The person did not work here on this day.", "firstDay");
        if (!plan.Employed(last)) throw new Problem(plan.Person.LeftOn is { } left ? $"The last day of work is {left:d MMM yyyy}." : "The person did not work here on this day.", "lastDay");
        plan.RefuseClosed(PersonPlan.Days(first, last), "firstDay");

        (r.Kind, r.FirstDay, r.LastDay, r.HalfDay, r.LeaveTypeId, r.InAt, r.OutAt, r.ShiftId) = (x.Kind, first, last, x.Kind == RequestKind.Leave && x.HalfDay, null, null, null, null);
        var days = plan.Counted(x.Kind, first, last, balances.Rules);
        List<YearBalance> effect = [];
        switch (x.Kind)
        {
            case RequestKind.Leave:
                var type = x.LeaveTypeId is { } t ? await db.LeaveTypes.AsNoTracking().FirstOrDefaultAsync(l => l.Id == t && l.ArchivedAt == null) : null;
                r.LeaveTypeId = type?.Id ?? throw new Problem("Choose the kind of leave.", "leaveTypeId");
                if (days.Count == 0) throw new Problem(first == last ? "This is a day off already, so no leave is needed." : "These are all days off already, so no leave is needed.", "firstDay");
                effect = await balances.Effect(r.EmployeeId, type.Id, days, r.HalfDay ? 0.5m : 1, r.Id == 0 ? null : r.Id);
                balances.Refuse(effect, type.Name, true);
                break;
            case RequestKind.MissedPunch:
                if (first > clock.Today) throw new Problem("This day has not come yet.", "firstDay");
                if (x.InAt is null && x.OutAt is null) throw new Problem("Enter the time you came, the time you left, or both.", "inAt");
                r.InAt = Moment(x.InAt, "inAt");
                r.OutAt = Moment(x.OutAt, "outAt");
                if (r.OutAt <= r.InAt) throw new Problem("The time out must be after the time in. After a night shift, tick that it was the next morning.", "outAt");
                foreach (var (at, field) in new[] { (r.InAt, "inAt"), (r.OutAt, "outAt") })
                    // without the unit filter: the person was checked by whoever asks
                    if (at is { } a && await db.Punches.IgnoreQueryFilters().AnyAsync(p => p.EmployeeId == r.EmployeeId && p.At >= a && p.At < a.AddMinutes(1) && p.State == PunchState.Counted)) throw new Problem($"There is already a punch at {a:HH:mm}.", field);
                break;
            case RequestKind.LateOrEarly:
                if (first < clock.Today)
                {
                    var day = await db.Days.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(d => d.EmployeeId == r.EmployeeId && d.Date == first);
                    if (day is null or { LateMinutes: 0, EarlyMinutes: 0 }) throw new Problem("Nobody was late or left early on this day, so there is nothing to excuse.", "firstDay");
                    if (day.Excused) throw new Problem("This day is excused already.", "firstDay");
                }
                break;
            case RequestKind.ShiftChange:
                r.ShiftId = x.ShiftId is { } s && await db.Shifts.AnyAsync(q => q.Id == s && q.ArchivedAt == null) ? s : throw new Problem("Choose the shift.", "shiftId");
                break;
        }
        await RefuseSame(r);
        return (plan, days, effect);

        DateTime? Moment(int? minutes, string field)
        {
            if (minutes is null) return null;
            if (minutes is < 0 or >= 2880) throw new Problem("Enter a time between 00:00 and 23:59.", field);
            var at = first.ToDateTime(TimeOnly.MinValue).AddMinutes(minutes.Value);
            return at > clock.Now ? throw new Problem("This time has not come yet.", field) : at;
        }
    }

    /// <summary>The same days cannot be asked for twice. Two half days on one day are fine.</summary>
    private async Task RefuseSame(Request r)
    {
        RequestKind[] rivals = r.Kind is RequestKind.Leave or RequestKind.Duty ? [RequestKind.Leave, RequestKind.Duty] : [r.Kind];
        var same = await db.Requests.IgnoreQueryFilters().AsNoTracking().Where(o => o.EmployeeId == r.EmployeeId && o.Id != r.Id && rivals.Contains(o.Kind) && (o.State == RequestState.Waiting || o.State == RequestState.SentBack || o.State == RequestState.Approved) && o.FirstDay <= r.LastDay && o.LastDay >= r.FirstDay).ToListAsync();
        // a missed punch may follow another one on the same day, as long as the times differ
        if (r.Kind == RequestKind.MissedPunch) same = [.. same.Where(o => o.State != RequestState.Approved)];
        if (r is { Kind: RequestKind.Leave, HalfDay: true } && same.Count == 1 && same[0].HalfDay) return;
        if (same.FirstOrDefault() is not { } o) return;
        var what = o.Kind switch { RequestKind.Leave => "leave", RequestKind.Duty => "duty elsewhere", RequestKind.MissedPunch => "a missed punch", RequestKind.LateOrEarly => "coming late or leaving early", _ => "another shift" };
        throw new Problem($"There is already a request for {what} {(o.FirstDay == o.LastDay ? $"on {o.FirstDay:d MMM yyyy}" : $"from {o.FirstDay:d MMM} to {o.LastDay:d MMM yyyy}")}{(o.State == RequestState.Approved ? ", and it is approved" : "")}.", "firstDay", 409);
    }

    public static string Reason(string? text, string field = "reason", string ask = "Say why, in a few words.")
    {
        text = (text ?? "").Trim();
        return text.Length switch { 0 => throw new Problem(ask, field), > 1000 => throw new Problem("Please keep it under 1,000 characters.", field), _ => text };
    }

    /// <summary>Works everything out and saves nothing.</summary>
    public async Task<RequestCheck> Check(int employee, RequestInput x, int? existing = null)
    {
        var r = new Request { Id = existing ?? 0, EmployeeId = employee, Reason = "" };
        var (plan, days, effect) = await Fill(r, x);
        var levels = (await reader.Rules()).For(Whose(plan.Person));
        List<string> notes = [];
        if (x.Kind == RequestKind.Leave && effect.Any(e => e.After < 0)) notes.Add("This is more than what is left.");
        if (x.Kind == RequestKind.MissedPunch && plan.Off(r.FirstDay)) notes.Add("This was a day off in the plan.");
        var asked = r.LastDay.DayNumber - r.FirstDay.DayNumber + 1;
        return new RequestCheck(days.Count * (r.HalfDay ? 0.5m : 1), asked - days.Count, effect, [.. (levels.FirstOrDefault()?.People ?? []).Select(p => p.Name)], notes);
    }

    public async Task<int> Ask(int employee, RequestInput x, bool approve = false)
    {
        await using var t = await db.Database.BeginTransactionAsync();
        await DayKeeper.Lock(db, [employee]);
        var r = new Request { EmployeeId = employee, Reason = "", CreatedAt = clock.Utc };
        var (plan, _, _) = await Fill(r, x);
        r.Reason = Reason(x.Reason); // asked for last, as it is the last field of the form
        r.Level = (await reader.Rules()).For(Whose(plan.Person)).FirstOrDefault()?.Number ?? 1;
        Step(r, Actions.Asked, null);
        db.Requests.Add(r);
        await db.SaveChangesAsync();
        if (approve)
        {
            await effects.Apply(r, plan);
            (r.State, r.DecidedAt) = (RequestState.Approved, clock.Utc);
            Step(r, Actions.Approved, null);
            Note("Approved", r, plan.Person);
        }
        await db.SaveChangesAsync();
        await t.CommitAsync();
        await notices.Asked(r.Id, approve);
        return r.Id;
    }

    /// <summary>The employee answers a question, with or without changing the request, and it goes back to the same level.</summary>
    public async Task Answer(int employee, int id, RequestInput x)
    {
        await using var t = await db.Database.BeginTransactionAsync();
        await DayKeeper.Lock(db, [employee]);
        var r = await Own(employee, id);
        if (r.State is not (RequestState.SentBack or RequestState.Waiting)) throw new Problem("This request is decided and can no longer be changed.", status: 409);
        if (r.Kind != x.Kind) throw new Problem("Withdraw this request and make a new one instead.");
        await Fill(r, x);
        var reason = Reason(x.Reason);
        (r.Reason, r.State) = (reason, RequestState.Waiting);
        Step(r, Actions.Answered, null);
        await db.SaveChangesAsync();
        await t.CommitAsync();
        await notices.Asked(r.Id, false);
    }

    public async Task Withdraw(int employee, int id)
    {
        await using var t = await db.Database.BeginTransactionAsync();
        await DayKeeper.Lock(db, [employee]);
        var r = await Own(employee, id);
        if (r.State is not (RequestState.SentBack or RequestState.Waiting)) throw new Problem("This request is decided and can no longer be withdrawn.", status: 409);
        (r.State, r.DecidedAt) = (RequestState.Withdrawn, clock.Utc);
        Step(r, Actions.Withdrawn, null);
        await db.SaveChangesAsync();
        await t.CommitAsync();
        await notices.Settled(r.Id);
    }

    /// <summary>Asks for an approved request to be taken back. It stays in force until somebody does.</summary>
    public async Task AskCancel(int employee, int id, string? note)
    {
        var why = Reason(note, "note", "Say why it should be cancelled.");
        await using var t = await db.Database.BeginTransactionAsync();
        await DayKeeper.Lock(db, [employee]);
        var r = await Own(employee, id);
        if (r.State != RequestState.Approved) throw new Problem("Only an approved request can be cancelled.", status: 409);
        if (LastAction(r) == Actions.CancelAsked) throw new Problem("You have asked for this already.", status: 409);
        var plan = (await PersonPlan.Load(db, [employee], r.FirstDay, r.LastDay))[employee];
        plan.RefuseClosed(PersonPlan.Days(r.FirstDay, r.LastDay));
        Step(r, Actions.CancelAsked, why);
        await db.SaveChangesAsync();
        await t.CommitAsync();
        await notices.Asked(r.Id, false);
    }

    private async Task<Request> Own(int employee, int id) =>
        // own requests are visible whatever units the person may see
        await db.Requests.IgnoreQueryFilters().Include(r => r.Steps).FirstOrDefaultAsync(r => r.Id == id && r.EmployeeId == employee) ?? throw Problem.NotFound("request");

    /* ---------------------------------------------------------------- deciding */

    public async Task<DecisionResult> Decide(DecideRequests x)
    {
        var ids = x.Ids.Distinct().ToList();
        if (ids.Count is 0 or > 200) throw new Problem("Decide on 1 to 200 requests at once.");
        var note = x.Decision switch
        {
            Decision.Reject => Reason(x.Note, "note", "Say why it is rejected. The person can read it."),
            Decision.SendBack => Reason(x.Note, "note", "Write what you need to know. The person can read it."),
            Decision.Revoke => Reason(x.Note, "note", "Say why the approval is taken back. The person can read it."),
            _ => string.IsNullOrWhiteSpace(x.Note) ? null : Reason(x.Note, "note"),
        };
        var seen = await (await reader.Visible()).Where(r => ids.Contains(r.Id)).Select(r => new { r.Id, r.EmployeeId, r.Employee!.Name }).ToListAsync();
        if (seen.Count < ids.Count) throw Problem.NotFound("request");
        var (done, passed) = (0, 0);
        List<DecisionProblem> problems = [];
        // one after the other: a request that cannot be decided does not hold the others up
        foreach (var r in seen.OrderBy(r => ids.IndexOf(r.Id)))
        {
            try
            {
                if (await One(r.Id, r.EmployeeId, x.Decision, note)) passed++;
                done++;
            }
            catch (Problem p) when (ids.Count > 1) { problems.Add(new DecisionProblem(r.Id, r.Name, p.Message)); }
            finally { db.ChangeTracker.Clear(); }
        }
        return new DecisionResult(done, passed, problems);
    }

    /// <returns>True when it goes on to another level.</returns>
    private async Task<bool> One(int id, int employee, Decision decision, string? note)
    {
        await using var t = await db.Database.BeginTransactionAsync();
        await DayKeeper.Lock(db, [employee]);
        // checked above against what this user sees
        var r = await db.Requests.IgnoreQueryFilters().Include(x => x.Steps).Include(x => x.Employee).Include(x => x.LeaveType).SingleAsync(x => x.Id == id);
        if (employee == me.EmployeeId) throw new Problem("Nobody decides on their own request. Somebody else has to do it.", status: 403);
        var cancel = r.State == RequestState.Approved && LastAction(r) == Actions.CancelAsked;
        var plan = (await PersonPlan.Load(db, [employee], r.FirstDay, r.LastDay))[employee];
        var passed = false;

        if (decision is Decision.Revoke or Decision.Keep)
        {
            if (r.State != RequestState.Approved || decision == Decision.Keep && !cancel) throw Decided(r);
            if (!await reader.MayRevoke(r)) throw NotYours();
            if (decision == Decision.Keep) Step(r, Actions.Kept, note);
            else
            {
                await effects.Undo(r, plan, note!);
                (r.State, r.DecidedAt) = (RequestState.Revoked, clock.Utc);
                Step(r, Actions.Revoked, note);
            }
        }
        else
        {
            if (r.State != RequestState.Waiting) throw Decided(r);
            var open = new OpenRequest(r.Id, r.Kind, r.State, false, r.Level, r.Steps.OrderBy(s => s.Id).LastOrDefault()?.At ?? r.CreatedAt, r.FirstDay, r.LastDay, Whose(r.Employee!), "", "");
            if (!await reader.MayDecide(open)) throw NotYours();
            if (decision == Decision.Reject)
            {
                (r.State, r.DecidedAt) = (RequestState.Rejected, clock.Utc);
                Step(r, Actions.Rejected, note);
            }
            else if (decision == Decision.SendBack)
            {
                r.State = RequestState.SentBack;
                Step(r, Actions.SentBack, note);
            }
            else
            {
                var levels = (await reader.Rules()).For(open.Who);
                // an approver answers for one level; somebody who may decide on any request ends it
                var next = Deciders.Of(levels, r.Level, me.UserId, clock.Utc - open.Since) is { } at ? Deciders.After(levels, at, me.UserId) : null;
                if (r is { Kind: RequestKind.Leave, LeaveTypeId: { } type }) balances.Refuse(await balances.Effect(employee, type, plan.Counted(r.Kind, r.FirstDay, r.LastDay, balances.Rules), r.HalfDay ? 0.5m : 1, r.Id), r.LeaveType!.Name, false);
                plan.RefuseClosed(PersonPlan.Days(r.FirstDay, r.LastDay));
                if (next is not null)
                {
                    Step(r, Actions.PassedOn, note);
                    r.Level = next.Number;
                    passed = true;
                }
                else
                {
                    await effects.Apply(r, plan);
                    (r.State, r.DecidedAt) = (RequestState.Approved, clock.Utc);
                    Step(r, Actions.Approved, note);
                }
            }
        }
        Note(r.Steps[^1].Action, r, r.Employee!);
        await db.SaveChangesAsync();
        await t.CommitAsync();
        if (passed) await notices.Asked(id, false);
        else await notices.Settled(id);
        return passed;
    }

    private static Problem NotYours() => new("You are not the one who decides on this request.", status: 403);
    private static Problem Decided(Request r) => new(r.State switch
    {
        RequestState.Withdrawn => "This request was withdrawn in the meantime.",
        RequestState.SentBack => "This request was sent back and waits for an answer.",
        RequestState.Waiting => "This request is not approved yet.",
        _ => "This request was decided in the meantime.",
    }, status: 409);

    private void Step(Request r, string action, string? note) => r.Steps.Add(new RequestStep { Level = r.Level, Action = action, UserId = db.Actor.UserId, Note = note, At = clock.Utc });
    private static string? LastAction(Request r) => r.Steps.Where(s => s.Action != Actions.Roster).OrderBy(s => s.Id).LastOrDefault()?.Action;
    private void Note(string action, Request r, Employee e) => db.Audit(action, "Request", $"{r.Kind} of {e.EmpNo} · {e.Name}, {r.FirstDay:d MMM yyyy}{(r.LastDay > r.FirstDay ? $" to {r.LastDay:d MMM yyyy}" : "")}", r.Id, new { note = r.Steps[^1].Note });
    private static Who Whose(Employee e) => new(e.Id, e.DepartmentId, e.UnitId);
}
