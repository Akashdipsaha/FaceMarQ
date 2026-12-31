using FaceMarq.Terminals.Api;

namespace FaceMarq.Terminals;

/// <summary>Who is on a terminal, sending people, and units that share faces.</summary>
internal static class PeoplePages
{
    private const int MostJobs = 20_000;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/{id:int}/people", async (int id, string? q, PlaceOnTerminal? place, int? page, Db db, Facts facts, Clock clock) =>
        {
            var t = await db.Terminals.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw Problem.NotFound("terminal");
            var all = await Places(db, facts, clock, t);
            var counts = all.Values.GroupBy(p => p.Place).ToDictionary(g => g.Key.ToString(), g => g.Count());
            var ids = all.Where(p => place == null || p.Value.Place == place).Select(p => p.Key).ToArray();
            var found = Matching(db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)), q);
            var rows = await found.OrderBy(e => e.Name).ThenBy(e => e.Id).Skip(Math.Max(0, page ?? 0) * 100).Take(100)
                .Select(e => new { e.Id, e.Name, e.EmpNo, e.DeviceNo, Unit = e.Unit!.Name, Department = e.Department!.Name, e.PhotoId }).ToListAsync();
            var shown = rows.Select(r => r.Id).ToArray();
            var problems = (await db.TerminalJobs.AsNoTracking().Where(j => j.TerminalId == id && j.State == JobState.Failed && j.EmployeeId != null && shown.Contains(j.EmployeeId.Value)).OrderBy(j => j.Id).Select(j => new { Id = j.EmployeeId!.Value, j.Result }).ToListAsync()).ToLookup(j => j.Id, j => j.Result);
            return new TerminalPeoplePage([.. rows.Select(r => { var p = all[r.Id]; return new TerminalPersonRow(r.Id, r.Name, r.EmpNo, r.DeviceNo, r.Unit, r.Department, r.PhotoId, p.Place, p.HasFace, p.FaceReady, p.ByHand, p.Place == PlaceOnTerminal.Failed ? problems[r.Id].LastOrDefault() : null); })],
                await found.CountAsync(), counts);
        }).Needs(Permissions.TerminalsView);

        api.MapPost("/{id:int}/people/send", (int id, PeopleInput input, Db db, Me me, Facts facts, Clock clock, JobQueue queue) => Send(db, me, facts, clock, queue, new SendInput(input.Employees, [id], SendWhat.Automatic))).Needs(Permissions.TerminalsSend);
        api.MapPost("/{id:int}/people/remove", (int id, PeopleInput input, Db db, Me me, Facts facts, Clock clock, JobQueue queue) => Send(db, me, facts, clock, queue, new SendInput(input.Employees, [id], SendWhat.Remove))).Needs(Permissions.TerminalsSend);

        api.MapPost("/{id:int}/people/keep", async (int id, PeopleInput input, Db db, Views views, Facts facts, Clock clock, Bell bell) =>
        {
            await views.OwnDevice(id);
            var allowed = await Reach.Allowed(db.Employees.AsNoTracking(), clock.Today).Where(e => input.Employees.Contains(e.Id)).Select(e => e.Id).ToListAsync();
            if (allowed.Count == 0) throw new Problem("Somebody who has left or is blocked cannot be kept on a terminal.");
            await PutOn(db, facts, clock, id, allowed);
            bell.Ring();
            return new Changed(allowed.Count);
        }).Needs(Permissions.TerminalsSend);

        api.MapPost("/{id:int}/people/enrol", async (int id, PeopleInput input, Db db, Me me, Views views, JobQueue queue, Clock clock) =>
        {
            await views.OwnDevice(id);
            var people = await Reach.Allowed(db.Employees.AsNoTracking(), clock.Today).Where(e => input.Employees.Contains(e.Id)).Select(e => e.Id).ToListAsync();
            if (people.Count != 1 || input.Employees.Length != 1) throw new Problem("Choose one person who works here and has a number for terminals.");
            // the terminal waits in front of this person, so an earlier one that nobody came for must not be in the way
            return new Changed(await queue.ForPeople(id, JobKind.Enrol, people, me.UserId));
        }).Needs(Permissions.TerminalsSend);

        // the confirmation asked for when many people would be taken off at once, or the terminal is new
        api.MapPost("/{id:int}/removals", async (int id, PeopleInput input, Db db, Me me, Views views, Facts facts, Clock clock, JobQueue queue, Alerts alerts) =>
        {
            await views.OwnDevice(id);
            var d = await Care.Compare(db, facts, clock, await Reach.Load(db, clock.Today, [id]), id);
            // only those the question showed; whoever was found since then is asked about again
            var go = d.Remove.Intersect(input.Employees).ToList();
            var n = await queue.ForPeople(id, JobKind.RemovePerson, go, me.UserId);
            if (go.Count == d.Remove.Count) await alerts.Resolve($"terminal-remove:{id}");
            return new Changed(n);
        }).Needs(Permissions.TerminalsSend);

        api.MapGet("/send/people", async (string? q, int? unit, int? department, string? need, [Microsoft.AspNetCore.Mvc.FromQuery] int[]? terminals, int? page, bool? ids, Db db, Facts facts, Clock clock) =>
        {
            var chosen = await Chosen(db, terminals ?? []);
            var reach = await Reach.Load(db, clock.Today, []);
            var people = Matching(Reach.Allowed(db.Employees.AsNoTracking(), clock.Today), q).Where(e => (unit == null || e.UnitId == unit) && (department == null || e.DepartmentId == department));
            var picked = chosen.Select(t => t.Id).ToArray();
            var rows = (await db.TerminalPeople.AsNoTracking().Where(p => picked.Contains(p.TerminalId)).Select(p => new { p.EmployeeId, p.State, p.HasFace }).ToListAsync()).ToLookup(p => p.EmployeeId);
            // who is missing where is worked out here, so only the plain list can be cut to a page by the database
            var plain = need is not ("missing" or "face" or "none");
            var total = plain ? await people.CountAsync() : 0;
            var sorted = people.OrderBy(e => e.Name).ThenBy(e => e.Id);
            if (plain && ids == true) return Results.Ok(await sorted.Select(e => e.Id).ToListAsync());
            var from = Math.Max(0, page ?? 0) * 100;
            var list = await (plain ? sorted.Skip(from).Take(100) : sorted).Select(e => new { e.Id, e.Name, e.EmpNo, e.DeviceNo, Unit = e.Unit!.Name, Department = e.Department!.Name, e.PhotoId }).ToListAsync();
            var all = list.Select(e =>
            {
                var on = rows[e.Id].ToList();
                return new SendPersonRow(e.Id, e.Name, e.EmpNo, e.DeviceNo, e.Unit, e.Department, e.PhotoId, reach.HasFace(e.Id, TerminalFamily.Fa), reach.HasFace(e.Id, TerminalFamily.Vf), on.Count(p => p.State == OnTerminal.Present), on.Count(p => p.State == OnTerminal.Present && p.HasFace), on.Count(p => p.State == OnTerminal.Wanted));
            }).Where(p => need switch { "missing" => p.On + p.Waiting < picked.Length, "face" => p.WithFace < picked.Length, "none" => !p.FaFace && !p.VfFace, _ => true }).ToList();
            // for ticking everybody a filter finds
            return ids == true ? Results.Ok(all.Select(p => p.Id)) : Results.Ok(plain ? new Page<SendPersonRow>(all, total) : new Page<SendPersonRow>([.. all.Skip(from).Take(100)], all.Count));
        }).Needs(Permissions.TerminalsSend);

        api.MapPost("/send", (SendInput input, Db db, Me me, Facts facts, Clock clock, JobQueue queue) => Send(db, me, facts, clock, queue, input)).Needs(Permissions.TerminalsSend);

        var sharing = api.MapGroup("/sharing");
        sharing.MapGet("", async (Db db, Me me) =>
        {
            // units the user cannot see are counted, not named
            var groups = await db.SharingGroups.IgnoreQueryFilters().AsNoTracking().OrderBy(g => g.Name).Select(g => new { g.Id, g.Name, Units = g.Units.OrderBy(u => u.Name).Select(u => new { u.Id, u.Name }).ToList() }).ToListAsync();
            var people = await db.Employees.AsNoTracking().Where(e => e.State == EmployeeState.Active).GroupBy(e => e.UnitId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            var terminals = await db.Terminals.AsNoTracking().Where(t => t.RetiredAt == null).GroupBy(t => t.UnitId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            return groups.Where(g => me.Units is null || g.Units.Any(u => me.Sees(u.Id))).Select(g =>
            {
                var mine = g.Units.Where(u => me.Sees(u.Id)).ToList();
                return new SharingRow(g.Id, g.Name, [.. mine.Select(u => new UnitRef(u.Id, u.Name))], g.Units.Count - mine.Count, mine.Sum(u => people.GetValueOrDefault(u.Id)), mine.Sum(u => terminals.GetValueOrDefault(u.Id)));
            }).ToList();
        }).Needs(Permissions.TerminalsView);
        sharing.MapPost("", async (SharingInput input, Db db, Me me, Bell bell) =>
        {
            var g = new SharingGroup { Name = "" };
            db.SharingGroups.Add(g);
            await Fill(db, me, g, input, bell);
            return new Created(g.Id);
        }).Needs(Permissions.TerminalsManage);
        sharing.MapPut("/{id:int}", async (int id, SharingInput input, Db db, Me me, Bell bell) =>
        {
            await Fill(db, me, await Group(db, me, id), input, bell);
            return Results.NoContent();
        }).Needs(Permissions.TerminalsManage);
        sharing.MapDelete("/{id:int}", async (int id, Db db, Me me, Bell bell) =>
        {
            var g = await Group(db, me, id);
            if (g.Units.Any(u => !me.Sees(u.Id))) throw new Problem("This group also holds units you cannot see. Ask an administrator to remove it.", status: 403);
            db.SharingGroups.Remove(g);
            await db.SaveChangesAsync();
            bell.Ring();
            return Results.NoContent();
        }).Needs(Permissions.TerminalsManage);
    }

    private static async Task<SharingGroup> Group(Db db, Me me, int id)
    {
        // with all its units, so that saving does not drop those the user cannot see
        var g = await db.SharingGroups.IgnoreQueryFilters().Include(x => x.Units).FirstOrDefaultAsync(x => x.Id == id);
        return g is null || me.Units is not null && !g.Units.Any(u => me.Sees(u.Id)) ? throw Problem.NotFound("group") : g;
    }

    private static async Task Fill(Db db, Me me, SharingGroup g, SharingInput input, Bell bell)
    {
        var name = (input.Name ?? "").Trim();
        if (name.Length is 0 or > 100) throw new Problem("Enter a name.", "name");
        if (await db.SharingGroups.AnyAsync(x => x.Id != g.Id && x.Name.ToLower() == name.ToLower())) throw new Problem("This name is already used.", "name");
        var ids = (input.Units ?? []).Distinct().ToArray();
        var units = await db.Units.Where(u => ids.Contains(u.Id)).ToListAsync();
        if (units.Count != ids.Length) throw Problem.NotFound("unit");
        var hidden = g.Units.Where(u => !me.Sees(u.Id)).ToList();
        if (units.Count + hidden.Count < 2) throw new Problem("Choose at least two units.", "units");
        var before = g.Units.Select(u => u.Name).Order().ToList();
        g.Name = name;
        g.Units.RemoveAll(u => !hidden.Contains(u) && !ids.Contains(u.Id));
        g.Units.AddRange(units.Where(u => g.Units.All(x => x.Id != u.Id)));
        var after = g.Units.Select(u => u.Name).Order().ToList();
        if (!before.SequenceEqual(after)) db.Audit("Changed", "SharingGroup", $"units of sharing group {name}", g.Id == 0 ? null : g.Id, new { Units = new[] { before, after } });
        await db.SaveChangesAsync();
        bell.Ring();
    }

    public static IQueryable<Employee> Matching(IQueryable<Employee> people, string? q)
    {
        foreach (var word in (q ?? "").Trim().ToLower().Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5))
        {
            var number = long.TryParse(word, out var n) ? n : -1;
            people = people.Where(e => e.Name.ToLower().Contains(word) || e.EmpNo.ToLower().Contains(word) || e.DeviceNo == number);
        }
        return people;
    }

    private sealed record PlaceOf(PlaceOnTerminal Place, bool HasFace, bool FaceReady, bool ByHand);

    private static async Task<Dictionary<int, PlaceOf>> Places(Db db, Facts facts, Clock clock, Terminal t)
    {
        var reach = await Reach.Load(db, clock.Today, [t.Id]);
        var picked = facts.Picked(t.Id);
        var wanted = reach.Wanted(t.Id, picked).ToDictionary(w => w.EmployeeId);
        var rows = await db.TerminalPeople.AsNoTracking().Where(p => p.TerminalId == t.Id).ToDictionaryAsync(p => p.EmployeeId);
        var kept = picked.Kept.ToHashSet();
        Dictionary<int, PlaceOf> places = [];
        foreach (var id in wanted.Keys.Union(rows.Keys).Union(t.RetiredAt is null ? picked.Left : []))
        {
            var (row, w) = (rows.GetValueOrDefault(id), wanted.GetValueOrDefault(id));
            var ready = reach.HasFace(id, t.Family);
            // a FaceMarQ terminal recognises everybody whose face is stored here
            var place = t.Family == TerminalFamily.Kiosk ? ready ? PlaceOnTerminal.Ready : PlaceOnTerminal.NoFace : row switch
            {
                null => w is null ? PlaceOnTerminal.LeftOut : PlaceOnTerminal.Missing,
                { State: OnTerminal.Removing } => PlaceOnTerminal.Removing,
                { State: OnTerminal.Failed } => PlaceOnTerminal.Failed,
                _ when w is null => PlaceOnTerminal.Extra,
                { State: OnTerminal.Wanted } => PlaceOnTerminal.Waiting,
                { HasFace: false } => PlaceOnTerminal.NoFace,
                _ => PlaceOnTerminal.Ready,
            };
            places[id] = new(place, t.Family == TerminalFamily.Kiosk ? ready : row?.HasFace == true, ready, kept.Contains(id));
        }
        return places;
    }

    private static async Task<List<Terminal>> Chosen(Db db, int[] ids)
    {
        var list = await db.Terminals.AsNoTracking().Where(t => ids.Contains(t.Id)).ToListAsync();
        if (list.Count != ids.Distinct().Count()) throw Problem.NotFound("terminal");
        return list;
    }

    private static async Task<SendResult> Send(Db db, Me me, Facts facts, Clock clock, JobQueue queue, SendInput input)
    {
        var terminals = await Chosen(db, input.Terminals ?? []);
        if (terminals.Count == 0) throw new Problem("Choose at least one terminal.", "terminals");
        if (terminals.FirstOrDefault(t => t.RetiredAt is not null || t.Family == TerminalFamily.Kiosk) is { } wrong) throw new Problem($"Nothing can be sent to {wrong.Name}.", "terminals");
        if ((long)(input.Employees?.Length ?? 0) * terminals.Count > MostJobs) throw new Problem("This is too much at once. Choose fewer people or terminals.", "employees");
        // taking somebody off also works after they have left or were blocked
        var ids = input.Employees ?? [];
        var people = await (input.What == SendWhat.Remove ? db.Employees : Reach.Allowed(db.Employees, clock.Today)).AsNoTracking().Where(e => ids.Contains(e.Id)).Select(e => new { e.Id, e.DeviceNo }).ToListAsync();
        var chosen = await db.Employees.CountAsync(e => ids.Contains(e.Id));
        if (chosen != ids.Distinct().Count()) throw Problem.NotFound("person");
        var able = people.Where(p => p.DeviceNo is not null).Select(p => p.Id).ToArray();
        if (able.Length == 0) throw new Problem(ids.Length == 0 ? "Choose at least one person." : "None of these people can be sent: they have no number for terminals, have left or are blocked.", "employees");

        var reach = await Reach.Load(db, clock.Today, []);
        var (jobs, faceless) = (0, new HashSet<int>());
        foreach (var t in terminals)
        {
            if (input.What == SendWhat.Remove)
            {
                var there = await db.TerminalPeople.Where(p => p.TerminalId == t.Id && able.Contains(p.EmployeeId)).Select(p => p.EmployeeId).ToListAsync();
                await TakeOff(db, facts, clock, t.Id, able);
                jobs += await queue.ForPeople(t.Id, JobKind.RemovePerson, there, me.UserId);
                continue;
            }
            await PutOn(db, facts, clock, t.Id, able);
            var withFace = input.What == SendWhat.Automatic ? able.Where(id => reach.HasFace(id, t.Family)).ToArray() : [];
            var without = able.Except(withFace).ToArray();
            if (input.What == SendWhat.Automatic) faceless.UnionWith(without);
            jobs += await queue.ForPeople(t.Id, JobKind.SendFace, withFace, me.UserId);
            jobs += await queue.ForPeople(t.Id, JobKind.SendPerson, without, me.UserId);
        }
        return new SendResult(jobs, able.Length, terminals.Count, chosen - able.Length, faceless.Count);
    }

    public static async Task PutOn(Db db, Facts facts, Clock clock, int terminal, IReadOnlyCollection<int> people)
    {
        var (own, others) = await Split(db, clock, terminal, people);
        await facts.Pick(db, terminal, others, [], own);
    }

    public static async Task TakeOff(Db db, Facts facts, Clock clock, int terminal, IReadOnlyCollection<int> people)
    {
        var (own, others) = await Split(db, clock, terminal, people);
        await facts.Pick(db, terminal, [], own, others);
    }

    /// <summary>Those the terminal would get by itself, and those it would not.</summary>
    private static async Task<(List<int> Own, List<int> Others)> Split(Db db, Clock clock, int terminal, IReadOnlyCollection<int> people)
    {
        var units = (await Reach.Load(db, clock.Today, [terminal])).Sites.TryGetValue(terminal, out var site) ? site.Units : new HashSet<int>();
        var where = await db.Employees.AsNoTracking().Where(e => people.Contains(e.Id)).Select(e => new { e.Id, e.UnitId }).ToListAsync();
        return ([.. where.Where(e => units.Contains(e.UnitId)).Select(e => e.Id)], [.. where.Where(e => !units.Contains(e.UnitId)).Select(e => e.Id)]);
    }
}
