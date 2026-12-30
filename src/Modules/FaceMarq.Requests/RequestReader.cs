using System.Linq.Expressions;
using FaceMarq.Requests.Api;

namespace FaceMarq.Requests;

/// <summary>An open request with just enough to find out who has to decide.</summary>
internal sealed record OpenRequest(int Id, RequestKind Kind, RequestState State, bool CancelAsked, int Level, DateTimeOffset Since, DateOnly FirstDay, DateOnly LastDay, Who Who, string Unit, string Search);

/// <summary>
/// Reads requests for the people who decide. Somebody sees the requests of their units when they may see attendance or decide on
/// requests, and besides those the requests of people an approver rule gives them, wherever these work.
/// </summary>
internal sealed class RequestReader(Db db, Me me, Clock clock, LeaveBalances balances)
{
    public static readonly RequestState[] Unfinished = [RequestState.Waiting, RequestState.SentBack];
    private Deciders? _deciders;
    public async Task<Deciders> Rules() => _deciders ??= await Deciders.Load(db, clock.Today);

    /// <summary>May decide for every person of the units they see.</summary>
    public bool ForUnits => me.Can(Permissions.RequestsDecide);
    private bool SeesUnits => ForUnits || me.Can(Permissions.TimeView);

    /// <summary>The employee was asked to be sent back their leave: approved, but the last word was a wish to cancel.</summary>
    public static readonly Expression<Func<Request, bool>> WantsCancel = r => r.State == RequestState.Approved && r.Steps.OrderByDescending(s => s.Id).Select(s => s.Action).FirstOrDefault() == Actions.CancelAsked;
    public static readonly Expression<Func<Request, bool>> IsOpen = r => r.State == RequestState.Waiting || r.State == RequestState.SentBack || r.State == RequestState.Approved && r.Steps.OrderByDescending(s => s.Id).Select(s => s.Action).FirstOrDefault() == Actions.CancelAsked;

    /// <summary>People an approver rule gives this user, at any level.</summary>
    private async Task<int[]> Mine()
    {
        var rules = await Rules();
        if (!rules.Involves(me.UserId)) return [];
        // without the unit filter: an approver rule reaches further than the units somebody sees
        var people = await db.Employees.IgnoreQueryFilters().AsNoTracking().Select(e => new Who(e.Id, e.DepartmentId, e.UnitId)).ToListAsync();
        return [.. people.Where(w => rules.For(w).Any(l => l.People.Any(p => p.Id == me.UserId))).Select(w => w.EmployeeId)];
    }

    public async Task<IQueryable<Request>> Visible()
    {
        var (mine, wide, units) = (await Mine(), SeesUnits, me.Units);
        // the usual unit filter is replaced by this wider rule
        return db.Requests.IgnoreQueryFilters().Where(r => wide && (units == null || units.Contains(r.Employee!.UnitId)) || mine.Contains(r.EmployeeId));
    }

    public async Task<bool> SeesPerson(int employee) => await (await People()).AnyAsync(e => e.Id == employee);
    private async Task<IQueryable<Employee>> People()
    {
        var (mine, wide, units) = (await Mine(), SeesUnits, me.Units);
        return db.Employees.IgnoreQueryFilters().Where(e => wide && (units == null || units.Contains(e.UnitId)) || mine.Contains(e.Id));
    }

    public async Task<List<OpenRequest>> Open(IQueryable<Request> q) =>
        [.. (await q.Where(IsOpen).AsNoTracking().Select(r => new
        {
            r.Id, r.Kind, r.State, Last = r.Steps.OrderByDescending(s => s.Id).Select(s => new { s.Action, s.At }).FirstOrDefault(), r.Level, r.CreatedAt, r.FirstDay, r.LastDay, r.EmployeeId, r.Employee!.DepartmentId, r.Employee.UnitId, Unit = r.Employee.Unit!.Name, r.Employee.Name, r.Employee.EmpNo,
        }).ToListAsync()).Select(r => new OpenRequest(r.Id, r.Kind, r.State, r.State == RequestState.Approved, r.Level, r.Last?.At ?? r.CreatedAt, r.FirstDay, r.LastDay, new Who(r.EmployeeId, r.DepartmentId, r.UnitId), r.Unit, $"{r.Name} {r.EmpNo}")).OrderBy(r => r.Since)];

    public async Task<bool> MayDecide(OpenRequest r) => r.State != RequestState.SentBack && r.Who.EmployeeId != me.EmployeeId && (ForUnits && me.Sees(r.Who.UnitId) || await Stands(r));

    /// <summary>A rule names this user at the level the request waits at. A wish to cancel can be answered from any level.</summary>
    private async Task<bool> Stands(OpenRequest r)
    {
        var levels = (await Rules()).For(r.Who);
        return r.CancelAsked ? levels.Any(l => l.People.Any(p => p.Id == me.UserId)) : Deciders.Of(levels, r.Level, me.UserId, clock.Utc - r.Since) is not null;
    }

    /// <summary>It is this user's turn. Requests nobody was named for come to those who may decide on any.</summary>
    public async Task<bool> IsTurn(OpenRequest r)
    {
        if (!await MayDecide(r)) return false;
        return await Stands(r) || (await Rules()).For(r.Who).Count == 0;
    }

    /// <summary>How many requests wait for this user.</summary>
    public async Task<int> Turn()
    {
        if (!ForUnits && !(await Rules()).Involves(me.UserId)) return 0;
        var n = 0;
        foreach (var r in await Open(await Visible())) if (await IsTurn(r)) n++;
        return n;
    }

    public async Task<IReadOnlyList<string>> WaitsFor(RequestState state, bool cancelAsked, int level, Who who)
    {
        if (state != RequestState.Waiting && !cancelAsked) return [];
        var levels = (await Rules()).For(who);
        return Deciders.Now(levels, cancelAsked ? int.MaxValue : level) is { } now ? [.. now.People.Select(p => p.Name)] : [];
    }

    /// <summary>The rows in the order of the numbers given, each with what helps to decide.</summary>
    public async Task<List<RequestRow>> Rows(IReadOnlyList<int> ids)
    {
        if (ids.Count == 0) return [];
        // these numbers came out of Visible
        var list = await db.Requests.IgnoreQueryFilters().AsNoTracking().Where(r => ids.Contains(r.Id)).Select(r => new
        {
            R = r, r.Employee!.Name, r.Employee.EmpNo, r.Employee.PhotoId, r.Employee.UnitId, Unit = r.Employee.Unit!.Name, r.Employee.DepartmentId, Department = r.Employee.Department!.Name, LeaveCode = r.LeaveType!.Code, LeaveType = r.LeaveType.Name, Shift = r.Shift!.Code,
            Last = r.Steps.Where(s => s.Action != Actions.Roster).OrderByDescending(s => s.Id).Select(s => new { s.Action, s.At, s.Note, By = s.User!.DisplayName }).FirstOrDefault(),
        }).ToListAsync();
        var (from, to) = (list.Min(x => x.R.FirstDay), list.Max(x => x.R.LastDay));
        var people = list.Select(x => x.R.EmployeeId).Distinct().ToArray();
        var plans = await PersonPlan.Load(db, people, from, to);
        var single = list.Where(x => x.R.Kind is RequestKind.MissedPunch or RequestKind.LateOrEarly && x.R.FirstDay <= clock.Today).ToList();
        var dates = single.Select(x => x.R.FirstDay).Distinct().ToArray();
        var who = single.Select(x => x.R.EmployeeId).Distinct().ToArray();
        // the person was checked with the request, so the days and punches come with it
        var days = await db.Days.IgnoreQueryFilters().AsNoTracking().Where(d => who.Contains(d.EmployeeId) && dates.Contains(d.Date)).Select(d => new { d.EmployeeId, d.Date, d.LateMinutes, d.EarlyMinutes, Shift = d.Shift ?? d.PlannedShift }).ToDictionaryAsync(d => (d.EmployeeId, d.Date));
        var punches = (await db.Punches.IgnoreQueryFilters().AsNoTracking().Where(p => who.Contains(p.EmployeeId) && dates.Contains(p.Day) && p.State == PunchState.Counted).OrderBy(p => p.At).Select(p => new { p.EmployeeId, p.Day, p.At }).ToListAsync()).ToLookup(p => (p.EmployeeId, p.Day), p => p.At);
        var units = list.Select(x => x.UnitId).Distinct().ToArray();
        var away = await db.Requests.IgnoreQueryFilters().AsNoTracking().Where(r => r.State == RequestState.Approved && (r.Kind == RequestKind.Leave || r.Kind == RequestKind.Duty) && r.FirstDay <= to && r.LastDay >= from && units.Contains(r.Employee!.UnitId)).Select(r => new { r.EmployeeId, r.FirstDay, r.LastDay, r.Employee!.UnitId, r.Employee.DepartmentId }).ToListAsync();
        Dictionary<int, Dictionary<(int, int), Balance>> left = [];

        List<RequestRow> rows = [];
        foreach (var x in list)
        {
            var r = x.R;
            var plan = plans[r.EmployeeId];
            var cancel = r.State == RequestState.Approved && x.Last?.Action == Actions.CancelAsked;
            var open = new OpenRequest(r.Id, r.Kind, r.State, cancel, r.Level, x.Last?.At ?? r.CreatedAt, r.FirstDay, r.LastDay, new Who(r.EmployeeId, x.DepartmentId, x.UnitId), x.Unit, "");
            var day = days.GetValueOrDefault((r.EmployeeId, r.FirstDay));
            decimal? after = null;
            if (r is { Kind: RequestKind.Leave, LeaveTypeId: { } type } && Unfinished.Contains(r.State))
            {
                var year = LeaveYear.Of(r.FirstDay, balances.Rules.YearStarts);
                if (!left.TryGetValue(year, out var known)) left[year] = known = await balances.For(people, year);
                // everything that waits is taken off, this one included
                after = known.GetValueOrDefault((r.EmployeeId, type), Balance.None) is { Left: { } l, Waiting: var w } ? l - w : null;
            }
            var decided = r.State is RequestState.Approved or RequestState.Rejected or RequestState.Revoked;
            rows.Add(new RequestRow(r.Id, r.Kind, r.State, cancel, r.EmployeeId, x.Name, x.EmpNo, x.PhotoId, x.Unit, x.Department, r.FirstDay, r.LastDay, r.HalfDay, plan.Counted(r.Kind, r.FirstDay, r.LastDay, balances.Rules).Count * (r.HalfDay ? 0.5m : 1),
                x.LeaveCode, x.LeaveType, r.InAt, r.OutAt, x.Shift, r.Reason, r.CreatedAt, open.Since, await WaitsFor(r.State, cancel, r.Level, open.Who), (r.State == RequestState.Waiting || cancel) && await MayDecide(open), r.EmployeeId == me.EmployeeId,
                new RowContext([.. punches[(r.EmployeeId, r.FirstDay)]], day?.Shift?.Code, day?.Shift?.EarlyBefore is null ? null : day.Shift.StartsAt, day?.Shift?.EarlyBefore is null ? null : day.Shift.EndsAt, day?.LateMinutes ?? 0, day?.EarlyMinutes ?? 0, after,
                    r.Kind is RequestKind.Leave or RequestKind.Duty ? away.Where(a => a.EmployeeId != r.EmployeeId && a.UnitId == x.UnitId && a.DepartmentId == x.DepartmentId && a.FirstDay <= r.LastDay && a.LastDay >= r.FirstDay).Select(a => a.EmployeeId).Distinct().Count() : 0),
                decided ? x.Last?.By : null, x.Last?.Note));
        }
        return [.. rows.OrderBy(r => ids.ToList().IndexOf(r.Id))];
    }

    public async Task<RequestDetail> Detail(int id)
    {
        if (!await (await Visible()).AnyAsync(r => r.Id == id)) throw Problem.NotFound("request");
        var row = (await Rows([id]))[0];
        var r = await db.Requests.IgnoreQueryFilters().AsNoTracking().Include(x => x.Employee).Include(x => x.Steps).ThenInclude(s => s.User).SingleAsync(x => x.Id == id);
        var who = new Who(r.EmployeeId, r.Employee!.DepartmentId, r.Employee.UnitId);
        var levels = (await Rules()).For(who);
        var waiting = r.State == RequestState.Waiting;
        var now = waiting ? Deciders.Now(levels, r.Level) : null;

        var until = r.LastDay > r.FirstDay.AddDays(30) ? r.FirstDay.AddDays(30) : r.LastDay;
        var plan = (await PersonPlan.Load(db, [r.EmployeeId], r.FirstDay, r.LastDay))[r.EmployeeId];
        var counted = plan.Counted(r.Kind, r.FirstDay, r.LastDay, balances.Rules);
        var days = await db.Days.IgnoreQueryFilters().AsNoTracking().Include(d => d.Shift).Include(d => d.PlannedShift).Where(d => d.EmployeeId == r.EmployeeId && d.Date >= r.FirstDay && d.Date <= until).ToDictionaryAsync(d => d.Date);
        var punches = (await db.Punches.IgnoreQueryFilters().AsNoTracking().Where(p => p.EmployeeId == r.EmployeeId && p.Day >= r.FirstDay && p.Day <= until && p.State == PunchState.Counted).OrderBy(p => p.At).Select(p => new { p.Day, p.At }).ToListAsync()).ToLookup(p => p.Day, p => p.At);
        var shown = PersonPlan.Days(r.FirstDay, until).Select(d =>
        {
            var day = days.GetValueOrDefault(d);
            var shift = day?.Shift ?? day?.PlannedShift ?? plan.Planned(d);
            var timed = shift?.EarlyBefore is not null;
            return new RequestDay(d, day?.Symbol, plan.Rest(d), plan.Holiday(d), counted.Contains(d), shift?.Code, timed ? shift!.StartsAt : null, timed ? shift!.EndsAt : null, [.. punches[d]], day?.LateMinutes ?? 0, day?.EarlyMinutes ?? 0, day?.WorkMinutes);
        }).ToList();

        var colleagues = db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => e.UnitId == who.UnitId && e.DepartmentId == who.DepartmentId && e.Id != r.EmployeeId);
        var away = await db.Requests.IgnoreQueryFilters().AsNoTracking().Where(o => o.EmployeeId != r.EmployeeId && o.Employee!.UnitId == who.UnitId && o.Employee.DepartmentId == who.DepartmentId && (o.Kind == RequestKind.Leave || o.Kind == RequestKind.Duty)
            && (o.State == RequestState.Approved || o.State == RequestState.Waiting) && o.FirstDay <= r.LastDay && o.LastDay >= r.FirstDay).OrderBy(o => o.FirstDay).Take(20).Select(o => new AwayPerson(o.Employee!.Name, o.FirstDay, o.LastDay, o.Kind == RequestKind.Duty ? "On duty elsewhere" : o.LeaveType!.Name, o.State == RequestState.Waiting)).ToListAsync();

        List<YearBalance> effects = r is { Kind: RequestKind.Leave, LeaveTypeId: { } type } && Unfinished.Contains(r.State) ? await balances.Effect(r.EmployeeId, type, counted, r.HalfDay ? 0.5m : 1, r.Id) : [];
        List<string> notes = [];
        if (r.Kind == RequestKind.Leave && waiting && counted.Count == 0) notes.Add("All these days are days off by now.");
        if (effects.Any(e => e.Left - e.Needed < 0)) notes.Add(balances.Rules.Overdraw ? "This is more than what is left." : "This is more than what is left, so it cannot be approved. Add days to the balance first, or send it back.");
        var mine = Deciders.Of(levels, r.Level, me.UserId, clock.Utc - row.Since);
        return new RequestDetail(row, [.. levels.Select(l => new LevelRow(l.Number, [.. l.People.Select(p => p.Name)], now is not null ? l.Number < now.Number : r.State == RequestState.Approved, l == now))],
            [.. r.Steps.Where(s => s.Action != Actions.Roster).OrderBy(s => s.Id).Select(s => new RequestStepRow(s.Action, s.User?.DisplayName, s.Note, s.At))], shown, effects, away, await colleagues.CountAsync(e => e.State == EmployeeState.Active),
            PersonPlan.Days(r.FirstDay, r.LastDay).Any(plan.Closed), r.State == RequestState.Approved && await MayRevoke(r),
            waiting && mine is not null && Deciders.After(levels, mine, me.UserId) is { } next ? [.. next.People.Select(p => p.Name)] : [], notes);
    }

    /// <summary>Taking an approval back is for those who may decide on any request, and for approvers of the person.</summary>
    public async Task<bool> MayRevoke(Request r) => r.EmployeeId != me.EmployeeId
        && (ForUnits && me.Sees(r.Employee!.UnitId) || (await Rules()).For(new Who(r.EmployeeId, r.Employee!.DepartmentId, r.Employee.UnitId)).Any(l => l.People.Any(p => p.Id == me.UserId)));
}
