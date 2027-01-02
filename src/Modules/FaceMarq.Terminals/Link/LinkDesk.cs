using System.Collections.Concurrent;
using System.Globalization;
using FaceMarq.Terminals.Api;
using Npgsql;

namespace FaceMarq.Terminals.Link;

/// <summary>Connects the conversation with terminals to the database: who may talk, storing punches, handing out jobs.</summary>
public sealed class LinkDesk(IServiceScopeFactory scopes, Clock clock, Facts facts, Live live, Bell bell, CallLog calls, ILogger<LinkDesk> log) : ILinkDesk
{
    private const int MostUnknown = 200;
    /// <summary>A terminal in order calls in every minute or two.</summary>
    public static readonly TimeSpan OnlineFor = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Remember = TimeSpan.FromSeconds(10), Touch = TimeSpan.FromSeconds(20), InfoEvery = TimeSpan.FromHours(20);
    private static readonly string[] TimeFormats = ["yyyy-M-d H:m:s", "yyyy/M/d H:m:s", "yyyy-M-d'T'H:m:s", "yyyy-M-d H:m", "yyyyMMddHHmmss"];

    /// <summary>When and from where a terminal called last.</summary>
    private readonly record struct Place(DateTimeOffset At, string? Address);
    private sealed class Known(Caller who, string name, int unitId, Place last, DateTimeOffset readAt)
    {
        public Caller Who => who;
        public string Name => name;
        public int UnitId => unitId;
        public Place Last => last;
        public DateTimeOffset ReadAt => readAt;
    }
    private sealed class Run(JobKind kind, IEnumerable<Step> steps)
    {
        public JobKind Kind => kind;
        public LinkedList<Step> Steps { get; } = new(steps);
        public Step? Out { get; set; }
        public int Total { get; set; }
        public int Refused { get; set; }
        public Tally Punches { get; set; }
        public string? Note { get; set; }
    }
    public readonly record struct Tally(int New, int Repeats, int Waiting, int Unreadable)
    {
        public static Tally operator +(Tally a, Tally b) => new(a.New + b.New, a.Repeats + b.Repeats, a.Waiting + b.Waiting, a.Unreadable + b.Unreadable);
        public int All => New + Repeats + Waiting + Unreadable;
    }

    private readonly ConcurrentDictionary<string, Known> _known = [];
    private readonly ConcurrentDictionary<int, Place> _touched = [];
    /// <summary>Those whose first call since the start is in the log.</summary>
    private readonly ConcurrentDictionary<int, bool> _greeted = [];
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _gates = [];
    private readonly ConcurrentDictionary<long, Run> _runs = [];
    /// <summary>Leaves database connections free for the pages when many terminals catch up at once.</summary>
    private readonly SemaphoreSlim _few = new(5);

    /// <summary>After a terminal was installed, changed or retired.</summary>
    public void Forget()
    {
        _known.Clear();
        _touched.Clear();
    }

    /// <summary>Jobs that were under way when the server stopped begin again.</summary>
    public Task Begin() => With(async (db, _) =>
    {
        await db.TerminalJobs.Where(j => j.State == JobState.Sent).ExecuteUpdateAsync(s => s.SetProperty(j => j.State, JobState.Waiting).SetProperty(j => j.SentAt, (DateTimeOffset?)null));
        return 0;
    });

    // ------------------------------------------------------------------ who is calling

    public Task<Caller?> Meet(string serial, TerminalFamily family, string address) => Find(serial, family, address);

    private async Task<Caller?> Find(string serial, TerminalFamily? family, string address)
    {
        if (serial.Length is < 4 or > 60 || !serial.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) { calls.Note(CallKind.NoNumber, address, began: LinkService.Plain(System.Text.Encoding.UTF8.GetBytes(serial))); return null; }
        if (!_known.TryGetValue(serial, out var k) || k.ReadAt + Remember < clock.Utc)
        {
            k = await With<Known?>(async (db, services) =>
            {
                var t = await db.Terminals.FirstOrDefaultAsync(x => x.Serial == serial);
                if (t is null) { calls.Note(CallKind.NotInstalled, address, serial); await Unknown(db, services, serial, family, address); return null; }
                if (t.RetiredAt is not null || t.Family == TerminalFamily.Kiosk) { calls.Note(CallKind.Retired, address, serial, t.Name); return null; }
                if (family is { } speaks && t.Family != speaks)
                {
                    // chosen wrongly when it was installed; the language it speaks is certain
                    t.Family = speaks;
                    await db.SaveChangesAsync();
                }
                return new Known(new Caller(t.Id, t.Serial, t.Family), t.Name, t.UnitId, new Place(t.LastSeen ?? default, t.Address), clock.Utc);
            });
            if (k is null) { _known.TryRemove(serial, out _); return null; }
            _known[serial] = k;
        }
        var last = _touched.GetOrAdd(k.Who.Id, k.Last);
        // the protocol knows no secret, only the serial. While the terminal calls in from one address, another one claiming to be it is refused
        if (last.Address is not null && last.Address != address && last.At + OnlineFor > clock.Utc) { calls.Note(CallKind.Double, address, serial, k.Name); await Double(k, last.Address, address); return null; }
        if (last.At + Touch < clock.Utc && _touched.TryUpdate(k.Who.Id, new Place(clock.Utc, address), last)) await Seen(k, address);
        return k.Who;
    }

    private Task Double(Known k, string here, string there) => With(async (_, services) =>
    {
        await services.GetRequiredService<Alerts>().Raise($"terminal-double:{k.Who.Id}", Severity.Serious, $"A second device says it is {k.Name}", $"{there} was refused, because the device is at {here}. If the device just got a new address, it is accepted after five minutes. If not, find out what is at {there}.", $"/devices/{k.Who.Id}", k.UnitId);
        return 0;
    });

    private async Task Unknown(Db db, IServiceProvider services, string serial, TerminalFamily? family, string address)
    {
        var (now, kind) = (clock.Utc, (family ?? TerminalFamily.Fa).ToString());
        var isNew = !await db.UnknownTerminals.AnyAsync(u => u.Serial == serial);
        if (isNew && await db.UnknownTerminals.CountAsync() >= MostUnknown) return;
        await db.Database.ExecuteSqlAsync($"insert into unknown_terminals (serial, family, address, first_seen, last_seen) values ({serial}, {kind}, {address}, {now}, {now}) on conflict (serial) do update set last_seen = excluded.last_seen, address = excluded.address");
        if (family is { } sure) await db.UnknownTerminals.Where(u => u.Serial == serial && u.Family != sure).ExecuteUpdateAsync(s => s.SetProperty(u => u.Family, sure));
        if (!isNew) return;
        await services.GetRequiredService<Alerts>().Raise($"terminal-unknown:{serial}", Severity.Info, "A new device is calling in", "It gets no data until it is installed. Its serial number is on the devices page.", "/devices");
        live.Send(new LiveEvent("terminal", null, new { }));
    }

    private Task Seen(Known k, string address) => With(async (db, services) =>
    {
        var id = k.Who.Id;
        calls.Note(CallKind.Connected, address, k.Who.Serial, k.Name);
        var before = await db.Terminals.Where(t => t.Id == id).Select(t => t.LastSeen).FirstOrDefaultAsync();
        await db.Terminals.Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.LastSeen, clock.Utc).SetProperty(t => t.Address, address));
        var isBack = before is null || clock.Utc - before > OnlineFor;
        if (isBack)
        {
            await services.GetRequiredService<Alerts>().Resolve($"terminal-offline:{id}");
        }
        var known = facts.Of(id);
        // the old system may have seen it a minute ago, so being back is not all that counts
        if (isBack || known.LinkedAt is null) live.Send(new LiveEvent("terminal", k.UnitId, new { id }));
        if (_greeted.TryAdd(id, true) || isBack || known.LinkedAt is null) log.LogInformation("Device {Serial} is connected, from {Address}", k.Who.Serial, address);
        var linked = known.LinkedAt ?? clock.Utc;
        if (known.LinkedAt is null) await facts.Change(db, id, f => f with { LinkedAt = linked });
        // its clock, its memory and who is on it are read about once a day, and always when it comes back: a short power cut may have reset the clock
        if (isBack || known.ReadAt is null || clock.Utc - known.ReadAt > InfoEvery)
        {
            // raised again if the second device still calls
            await services.GetRequiredService<Alerts>().Resolve($"terminal-double:{id}");
            var lately = isBack && before is { } silentSince ? silentSince : clock.Utc - InfoEvery;
            // what an earlier device at this place was asked does not count
            if (linked > lately) lately = linked;
            if (!await db.TerminalJobs.AnyAsync(j => j.TerminalId == id && j.Kind == JobKind.ReadInfo && j.CreatedAt >= lately)) await services.GetRequiredService<JobQueue>().For(id, JobKind.ReadInfo, null);
        }
        if (known.LinkedAt is null) bell.Ring();
        return 0;
    });

    /// <summary>A sign of life over UDP. True when there is work for the terminal.</summary>
    public async Task<bool> Alive(string? serial, string address, string? began = null)
    {
        if (serial is null)
        {
            // some models do not name themselves here; the address tells when only one terminal has it
            var here = await With((db, _) => db.Terminals.Where(t => t.Address == address && t.RetiredAt == null && t.Family != TerminalFamily.Kiosk).Select(t => t.Serial).Take(2).ToListAsync());
            // behind Docker or a router several share one address, and then this is most likely one of them
            if (here.Count == 0) calls.Note(CallKind.NoNumber, address, began: began);
            if (here.Count != 1) return false;
            serial = here[0];
        }
        if (await Find(serial, null, address) is not { } who) return false;
        return await With(async (db, _) => (await db.TerminalJobs.AsNoTracking().Where(j => j.TerminalId == who.Id && j.State == JobState.Waiting).OrderBy(j => j.Id).Take(50).ToListAsync()).Any(j => JobQueue.Due(j, clock.Utc)));
    }

    // ------------------------------------------------------------------ punches

    public Task Store(Caller who, IReadOnlyList<RawPunch> punches) => Alone(who.Id, () => StoreAll(who, punches));

    private async Task<Tally> StoreAll(Caller who, IReadOnlyList<RawPunch> punches)
    {
        var tally = new Tally();
        foreach (var part in punches.Chunk(100))
        {
            try { tally += await Write(who, part); }
            catch (Exception e) when (!Passing(e))
            {
                if (part.Length > 1) log.LogWarning(e, "A batch of {Count} punches from {Serial} is stored one by one", part.Length, who.Serial);
                foreach (var one in part) tally += await WriteOne(who, one);
            }
        }
        return tally;
    }

    /// <summary>A punch that cannot be stored as it is must not hold up the ones behind it: it is kept for a decision instead.</summary>
    private async Task<Tally> WriteOne(Caller who, RawPunch p)
    {
        try { return await Write(who, [p]); }
        catch (Exception e) when (!Passing(e)) { log.LogWarning(e, "A punch from {Serial} is stored without its picture", who.Serial); }
        try { return await Write(who, [p with { Photo = null, Name = null }]); }
        catch (Exception e) when (!Passing(e)) { log.LogError(e, "A punch from {Serial} is kept for a decision", who.Serial); }
        await With(async (db, _) =>
        {
            var (at, _) = TimeOf(p);
            db.PunchIssues.Add(new PunchIssue { At = at ?? clock.Now, TerminalId = who.Id, DeviceNo = NumberOf(p), Kind = IssueKind.UnknownNumber, ReceivedAt = clock.Utc, Note = "This punch could not be stored in the normal way. The server's log has the details." });
            return await db.SaveChangesAsync();
        });
        return new Tally(0, 0, 1, 0);
    }

    private Task<Tally> Write(Caller who, IReadOnlyList<RawPunch> punches) => With(async (db, services) =>
    {
        var t = await db.Terminals.AsNoTracking().Where(x => x.Id == who.Id).Select(x => new { x.Mode, x.Name, x.UnitId, x.LastPunchAt }).SingleAsync();
        var known = facts.Of(who.Id);
        var now = clock.Now;
        var tally = new Tally();
        List<NewPunch> good = [];
        List<(NewPunch Punch, string? EmpNo)> named = [];
        List<PunchIssue> issues = [];
        DateTime? latest = null;
        var wrongClock = false;
        foreach (var p in punches)
        {
            var (at, readable) = TimeOf(p);
            var number = NumberOf(p);
            var name = CleanName(p.Name);
            PunchIssue Issue(IssueKind kind, string note) => new() { At = at ?? new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second), TerminalId = who.Id, DeviceNo = number, Name = name, Kind = kind, Note = note.Length > 500 ? note[..500] : note, ReceivedAt = clock.Utc };
            if (at is not { } when)
            {
                issues.Add(Issue(IssueKind.WrongClock, $"The device sent a time that cannot be read: '{CleanName(readable)}'."));
                tally += new Tally(0, 0, 0, 1);
                continue;
            }
            if (!p.Recognised || string.IsNullOrWhiteSpace(p.Number) || p.Number.Trim() is "0" or "-1") { issues.Add(Issue(IssueKind.NotRecognised, "The device did not recognise the person.")); continue; }
            if (known.ClockIsWrong)
            {
                wrongClock = true;
                var behind = known.ClockOffset < 0;
                issues.Add(Issue(IssueKind.WrongClock, $"The clock of the device was {Words.Span(Math.Abs(known.ClockOffset!.Value))} {(behind ? "behind" : "ahead")}. The real time was probably {when.AddSeconds(-known.ClockOffset.Value):d MMM HH:mm}."));
                continue;
            }
            if (when > now.AddMinutes(10)) wrongClock = true;
            else if (latest is null || when > latest) latest = when;
            var punch = new NewPunch(when, PunchSource.Terminal)
            {
                DeviceNo = number, Name = name, TerminalId = who.Id, Verified = VerifiedBy.Face, Photo = Picture(p.Photo),
                Score = float.TryParse(p.Score, NumberStyles.Float, CultureInfo.InvariantCulture, out var score) && float.IsFinite(score) ? score : null,
                Note = t.Mode switch { TerminalMode.In => "Punched at an entry device.", TerminalMode.Out => "Punched at an exit device.", _ => null },
            };
            if (number is not null) good.Add(punch);
            else named.Add((punch, CleanName(p.Number)));
        }

        var intake = services.GetRequiredService<PunchIntake>();
        void Count(IEnumerable<PunchResult> results)
        {
            foreach (var r in results) tally += r.Outcome switch { PunchOutcome.Counted => new Tally(1, 0, 0, 0), PunchOutcome.Repeat => new Tally(0, 1, 0, 0), _ => new Tally(0, 0, 1, 0) };
        }
        if (good.Count > 0) Count(await intake.AddMany(good));
        foreach (var (p, empNo) in named)
        {
            // a few terminals were set up with employee numbers that hold letters
            var employee = await db.Employees.Where(e => e.EmpNo == empNo).Select(e => (int?)e.Id).FirstOrDefaultAsync();
            Count([await intake.Add(p with { EmployeeId = employee, Note = employee is null ? $"The device sent '{empNo}' instead of a number." : p.Note })]);
        }
        foreach (var i in issues)
        {
            // sent again after the clock was found to be wrong: what was counted before stays counted
            if (i.DeviceNo is { } no && await db.Punches.AnyAsync(x => x.TerminalId == who.Id && x.At == i.At && x.Employee!.DeviceNo == no)) { tally += new Tally(0, 1, 0, 0); continue; }
            if (await db.PunchIssues.AnyAsync(x => x.TerminalId == who.Id && x.At == i.At && x.DeviceNo == i.DeviceNo && x.Kind == i.Kind)) continue;
            db.PunchIssues.Add(i);
            await db.SaveChangesAsync();
            tally += new Tally(0, 0, 1, 0);
        }
        if (latest is { } l && !(t.LastPunchAt >= l)) await db.Terminals.Where(x => x.Id == who.Id && (x.LastPunchAt == null || x.LastPunchAt < l)).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastPunchAt, l));
        if (wrongClock)
        {
            await services.GetRequiredService<Alerts>().Raise($"terminal-clock:{who.Id}", Severity.Serious, $"The clock of {t.Name} is wrong", "Its punches are kept aside until someone checks them. Set the clock on the device's page.", $"/devices/{who.Id}", t.UnitId);
            var lately = clock.Utc.AddMinutes(-30);
            if (!(known.ReadAt > lately) && !await db.TerminalJobs.AnyAsync(j => j.TerminalId == who.Id && j.Kind == JobKind.ReadInfo && j.CreatedAt > lately)) await services.GetRequiredService<JobQueue>().For(who.Id, JobKind.ReadInfo, null);
        }
        return tally;
    });

    private static (DateTime? At, string? Text) TimeOf(RawPunch p) => DateTime.TryParseExact(p.Time?.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) && at.Year >= 1990 ? (at, p.Time) : (null, p.Time);
    private static long? NumberOf(RawPunch p) => long.TryParse(p.Number?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
    private static string? CleanName(string? s)
    {
        var clean = new string([.. (s ?? "").Where(c => !char.IsControl(c) && !char.IsSurrogate(c) && c != '\'')]).Trim();
        return clean.Length == 0 ? null : clean.Length > 120 ? clean[..120] : clean;
    }
    private static byte[]? Picture(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64) || base64.Length > 6 * 1024 * 1024) return null;
        try
        {
            var bytes = Convert.FromBase64String(base64);
            Files.PictureType(bytes);
            return bytes;
        }
        catch (Exception e) when (e is FormatException or Problem) { return null; }
    }

    /// <summary>Trouble that will pass, such as a restarting database. Then nothing is acknowledged and the terminal sends again.</summary>
    private static bool Passing(Exception e)
    {
        for (var x = e; x is not null; x = x.InnerException!)
            if (x is PostgresException p) return p.IsTransient || p.SqlState[..2] is "08" or "40" or "53" or "55" or "57" or "58";
            else if (x is NpgsqlException or IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException) return true;
        return false;
    }

    // ------------------------------------------------------------------ faces

    public Task Enrolled(Caller who, LinkMessage person) => Alone(who.Id, () => With(async (db, services) =>
    {
        var number = long.TryParse(person["id"], out var n) ? n : 0;
        var name = CleanName(person["name"]);
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.DeviceNo == number);
        if (employee is null)
        {
            var t = await db.Terminals.AsNoTracking().SingleAsync(x => x.Id == who.Id);
            await services.GetRequiredService<Alerts>().Raise($"terminal-enrol:{who.Id}:{number}", Severity.Warning, $"Someone unknown was enrolled at {t.Name}", $"Device number {number}{(name is null ? "" : $", {name}")}. Nobody here has this number, so their punches wait for a decision. Add the person, or correct the number.", $"/devices/{who.Id}", t.UnitId);
            return 0;
        }
        await SaveFace(db, who, employee, person);
        return 0;
    }));

    /// <summary>False when the message holds no face, or the person does not allow it to be used.</summary>
    private async Task<bool> SaveFace(Db db, Caller who, Employee employee, LinkMessage m)
    {
        var fields = m.Fields.Where(f => f.Key is not ("password" or "Pin" or "result" or "reason") && f.Value.Length > 0).ToList();
        var hasFace = m.Family == TerminalFamily.Vf ? Picture(m["capturejpg"]) is not null : fields.Any(f => f.Key == "face_data");
        var consents = await db.Consents.Where(c => c.EmployeeId == employee.Id).Select(c => c.WithdrawnAt == null).ToListAsync();
        if (!hasFace || consents.Count > 0 && !consents.Contains(true)) return false;
        var now = clock.Utc;
        var data = m.Family == TerminalFamily.Vf
            ? System.Text.Json.JsonSerializer.Serialize(new { COMMAND = "Employee", PARAM = fields.DistinctBy(f => f.Key).ToDictionary(f => f.Key, f => f.Value) })
            : Fa.Write("Employee", fields.Select(f => (f.Key, f.Value)));
        db.DeviceTemplates.RemoveRange(await db.DeviceTemplates.Where(t => t.EmployeeId == employee.Id && t.Family == m.Family).ToListAsync());
        db.DeviceTemplates.Add(new DeviceTemplate { EmployeeId = employee.Id, Family = m.Family, Data = data, TerminalId = who.Id, CreatedAt = now });
        await On(db, who.Id, employee.Id, p => (p.State, p.HasFace, p.UpdatedAt) = (OnTerminal.Present, true, now));
        db.Audit("Stored face", "Employee", $"{employee.EmpNo} · {employee.Name}", employee.Id, new { Terminal = who.Serial });
        await db.SaveChangesAsync();
        // the other terminals where this person punches get the face as well
        bell.Ring();
        return true;
    }

    private static async Task On(Db db, int terminal, int employee, Action<TerminalPerson> change)
    {
        var row = await db.TerminalPeople.FirstOrDefaultAsync(p => p.TerminalId == terminal && p.EmployeeId == employee) ?? db.TerminalPeople.Add(new TerminalPerson { TerminalId = terminal, EmployeeId = employee }).Entity;
        change(row);
    }

    // ------------------------------------------------------------------ jobs

    public Task<Order?> Next(Caller who) => Alone(who.Id, () => With<Order?>(async (db, services) =>
    {
        var open = await db.TerminalJobs.Where(j => j.TerminalId == who.Id && (j.State == JobState.Waiting || j.State == JobState.Sent)).OrderBy(j => j.Id).Take(300).ToListAsync();
        HashSet<int> held = [];
        foreach (var job in open)
        {
            var run = _runs.GetValueOrDefault(job.Id);
            if (job.State == JobState.Sent)
            {
                if (run is { Out: null, Steps.Count: > 0 }) return await Give(job, run);
                if (job.EmployeeId is { } e) held.Add(e);
                continue;
            }
            // what is meant for one person stays in order
            if (!JobQueue.Due(job, clock.Utc) || job.EmployeeId is { } same && held.Contains(same)) { if (job.EmployeeId is { } later) held.Add(later); continue; }
            if (run is null)
            {
                var (steps, why) = await Plan(db, services, who, job);
                if (steps is null)
                {
                    await End(db, services, job, JobState.Failed, why);
                    continue;
                }
                run = _runs[job.Id] = new Run(job.Kind, steps) { Total = steps.Count };
            }
            (job.State, job.Attempts, job.Result) = (JobState.Sent, job.Attempts + 1, null);
            return await Give(job, run);
        }
        return null;

        async Task<Order> Give(TerminalJob job, Run run)
        {
            run.Out = run.Steps.First!.Value;
            run.Steps.RemoveFirst();
            job.SentAt = clock.Utc;
            await db.SaveChangesAsync();
            await services.GetRequiredService<JobQueue>().Tell(job.TerminalId);
            return new Order(job.Id, run.Out);
        }
    }));

    private async Task<(IReadOnlyList<Step>? Steps, string? Why)> Plan(Db db, IServiceProvider services, Caller who, TerminalJob job)
    {
        switch (job.Kind)
        {
            case JobKind.SetClock: return ([new SetTime(() => clock.Now), new GetInfo { Optional = true }], null);
            case JobKind.ReadInfo: return ([new GetInfo(), new ListPeople { Optional = true }, new ListManagers { Optional = true }], null);
            case JobKind.RemoveManagers: return ([new ListManagers()], null);
            case JobKind.ReadPunches:
                List<Step> days = [];
                // a day at a time keeps answers small, and a broken connection costs one day only
                for (var from = job.StartAt!.Value; from <= job.EndAt!.Value; from = from.Date.AddDays(1))
                    days.Add(new GetPunches(from, from.Date == job.EndAt.Value.Date ? job.EndAt.Value : from.Date.AddDays(1).AddSeconds(-1)));
                return (days, null);
        }
        if (job.DeviceNo is not { } number) return (null, "This person has no number for devices.");
        if (job.Kind == JobKind.RemovePerson) return ([new DeletePerson(number), new DeleteName(number) { Optional = true }], null);
        if (job.Kind == JobKind.FetchFace) return ([new GetPerson(number)], null);
        var e = await db.Employees.AsNoTracking().FirstAsync(x => x.Id == job.EmployeeId);
        if (e.DeviceNo != number) return (null, "The number of this person was changed. Send them again.");
        if (job.Kind == JobKind.SendPerson) return ([new AddName(number, e.Name, e.EmpNo)], null);
        if (job.Kind == JobKind.Enrol) return ([new EnrolPerson(number, e.Name, e.EmpNo), new GetPerson(number) { Optional = true }], null);

        var template = await db.DeviceTemplates.AsNoTracking().Where(t => t.EmployeeId == e.Id && t.Family == who.Family).OrderByDescending(t => t.CreatedAt).Select(t => t.Data).FirstOrDefaultAsync();
        byte[]? picture = null;
        if (template is null && who.Family == TerminalFamily.Vf && await Reach.Pictures(db.Employees.Where(x => x.Id == e.Id), db).FirstOrDefaultAsync() is { } p) picture = await services.GetRequiredService<Files>().Read(p.FileId);
        return template is null && picture is null ? (null, "There is no face to send any more.") : ([new SetPerson(number, e.Name, e.EmpNo, template, picture)], null);
    }

    public Task Answered(Caller who, Order order, LinkMessage reply) => Alone(who.Id, async () =>
    {
        if (!_runs.TryGetValue(order.JobId, out var run) || run.Out != order.Step) return 0;
        run.Out = null;
        try
        {
            await With(async (db, services) =>
            {
                var job = await db.TerminalJobs.FirstOrDefaultAsync(j => j.Id == order.JobId);
                // cancelled in the meantime: what the terminal did is still noted, but nothing more is sent
                if (job is null) { _runs.TryRemove(order.JobId, out _); return 0; }
                var (problem, again) = reply.Succeeded ? await Took(db, services, who, job, run, order.Step, reply) : Refused(order.Step, run, reply);
                if (problem is not null && !order.Step.Optional)
                {
                    if (again) run.Steps.AddFirst(order.Step);
                    await Trouble(db, services, job, problem, again);
                }
                else if (job.State == JobState.Cancelled) _runs.TryRemove(job.Id, out _);
                else if (run.Steps.Count == 0) await Finish(db, services, who, job, run);
                return 0;
            });
        }
        catch (Exception e)
        {
            log.LogError(e, "The answer of {Serial} to job {Job} could not be handled", who.Serial, order.JobId);
            run.Steps.AddFirst(order.Step);
            await With(async (db, services) => { if (await db.TerminalJobs.FirstOrDefaultAsync(j => j.Id == order.JobId) is { } job) await Trouble(db, services, job, "The answer could not be stored on the server.", true); return 0; });
        }
        return 0;
    });

    private static (string? Problem, bool Again) Refused(Step step, Run run, LinkMessage reply)
    {
        var reason = (reply["reason"] ?? "").Trim().ToLowerInvariant();
        // it is gone, which is what was wanted
        if (step is DeletePerson or DeleteName or DeleteManager && reason == "unknown id") return (null, false);
        // models differ in whether a day without punches counts as a failure
        if (step is GetPunches && reason.Length == 0) { run.Refused++; return (null, false); }
        return reason switch
        {
            "unknown id" => ("The device does not know this person.", false),
            "employee overflow" => ("The device is full.", false),
            "bad parameter" => ("The device did not accept the data.", false),
            "unknown command" => ("This model cannot do that.", false),
            "device busy" => ("The device was busy.", true),
            _ => (reason.Length == 0 ? "The device refused without giving a reason." : $"The device refused: {CleanName(reason)}.", true),
        };
    }

    /// <summary>The terminal did what it was told. Uses what it sent back.</summary>
    private async Task<(string? Problem, bool Again)> Took(Db db, IServiceProvider services, Caller who, TerminalJob job, Run run, Step step, LinkMessage reply)
    {
        switch (step)
        {
            case AddName:
                await On(db, who.Id, job.EmployeeId!.Value, p => (p.State, p.UpdatedAt) = (OnTerminal.Present, clock.Utc));
                break;
            case SetPerson:
                await On(db, who.Id, job.EmployeeId!.Value, p => (p.State, p.HasFace, p.UpdatedAt) = (OnTerminal.Present, true, clock.Utc));
                break;
            case EnrolPerson when reply["status"] is "cancel":
                return ("Cancelled at the device.", false);
            case GetPerson:
                var employee = await db.Employees.AsNoTracking().FirstAsync(e => e.Id == job.EmployeeId);
                if (!await SaveFace(db, who, employee, reply)) return ("The device has this person without a face.", false);
                break;
            case GetPunches:
                run.Punches += await StoreAll(who, [.. reply.Records().Select(RawPunch.From)]);
                break;
            case GetInfo:
                await Info(db, services, who, reply);
                break;
            case ListPeople:
                await Compare(db, who, reply);
                break;
            case ListManagers when job.Kind == JobKind.ReadInfo:
                await facts.Change(db, who.Id, f => f with { Managers = Numbers(reply).Count });
                break;
            case ListManagers:
                foreach (var id in Numbers(reply)) run.Steps.AddLast(new DeleteManager(id));
                run.Note = run.Steps.Count == 0 ? "There were no managers." : $"{Words.Count(run.Steps.Count, "manager")} removed.";
                break;
            case DeleteManager:
                if (run.Steps.Count == 0) await facts.Change(db, who.Id, f => f with { Managers = 0 });
                break;
        }
        await db.SaveChangesAsync();
        return (null, false);
    }

    private static List<string> Numbers(LinkMessage reply) => [.. reply.All("id").Concat(reply.Family == TerminalFamily.Vf ? reply.Records().Select(r => r["id"] ?? "") : []).Where(x => x.Length > 0).Distinct()];

    private async Task Info(Db db, IServiceProvider services, Caller who, LinkMessage m)
    {
        static int? Number(params string?[] texts) => texts.Select(t => int.TryParse(t, out var n) ? (int?)n : null).FirstOrDefault(n => n is not null);
        int? offset = DateTime.TryParseExact(m["time"]?.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? (int)Math.Clamp((time - clock.Now).TotalSeconds, int.MinValue / 2, int.MaxValue / 2) : null;
        await facts.Change(db, who.Id, f => f with
        {
            ReadAt = clock.Utc, ClockOffset = offset ?? f.ClockOffset, Firmware = CleanName(m["edition"] ?? m["alg_edition"]) ?? f.Firmware,
            Faces = Number(m["real_faceregist"], m["real_employee"]), FaceLimit = Number(m["max_faceregist"], m["max_employee"]), Records = Number(m["real_facerecord"]), RecordLimit = Number(m["max_facerecord"]), Managers = Number(m["managernum"]) ?? f.Managers,
        });
        var alerts = services.GetRequiredService<Alerts>();
        var t = await db.Terminals.AsNoTracking().SingleAsync(x => x.Id == who.Id);
        if (!facts.Of(who.Id).ClockIsWrong) await alerts.Resolve($"terminal-clock:{who.Id}");
        else await alerts.Raise($"terminal-clock:{who.Id}", Severity.Serious, $"The clock of {t.Name} is wrong", $"It is {Words.Span(Math.Abs(offset ?? 0))} {(offset < 0 ? "behind" : "ahead")}. Its punches are kept aside until someone checks them. Set the clock on the device's page.", $"/devices/{who.Id}", t.UnitId);
        live.Send(new LiveEvent("terminal", t.UnitId, new { id = t.Id }));
    }

    /// <summary>Compares who is on the terminal with what we believe. This is how people it already knew, or lost in a reset, are found.</summary>
    private async Task Compare(Db db, Caller who, LinkMessage reply)
    {
        var there = Numbers(reply).Select(x => long.TryParse(x, out var n) ? n : 0).ToHashSet();
        var ours = await db.Employees.AsNoTracking().Where(e => e.DeviceNo != null && there.Contains(e.DeviceNo.Value)).Select(e => new { e.Id, Number = e.DeviceNo!.Value }).ToListAsync();
        var rows = await db.TerminalPeople.Where(p => p.TerminalId == who.Id).ToDictionaryAsync(p => p.EmployeeId);
        var now = clock.Utc;
        // before they are stored, so that nobody is taken off in between
        if (ours.Any(e => !rows.ContainsKey(e.Id))) await facts.Change(db, who.Id, f => f with { FoundAt = now, SettledAt = null });
        foreach (var e in ours)
            if (!rows.TryGetValue(e.Id, out var row)) db.TerminalPeople.Add(new TerminalPerson { TerminalId = who.Id, EmployeeId = e.Id, State = OnTerminal.Present, HasFace = true, UpdatedAt = now });
            else if (row.State != OnTerminal.Removing && !(row.State == OnTerminal.Present && row.HasFace)) (row.State, row.HasFace, row.UpdatedAt) = (OnTerminal.Present, true, now);
        // only trust an empty or short list when the terminal says it is complete
        if (int.TryParse(reply["total"], out var total) && total == there.Count)
        {
            var found = ours.Select(e => e.Id).ToHashSet();
            foreach (var row in rows.Values.Where(r => r.State == OnTerminal.Present && r.HasFace && !found.Contains(r.EmployeeId))) row.HasFace = false;
        }
        await db.SaveChangesAsync();
        await facts.Change(db, who.Id, f => f with { Strangers = there.Count - ours.Count, Faces = f.Faces ?? there.Count });
        bell.Ring();
    }

    private async Task Finish(Db db, IServiceProvider services, Caller who, TerminalJob job, Run run)
    {
        if (job.Kind == JobKind.RemovePerson) await db.TerminalPeople.Where(p => p.TerminalId == who.Id && p.EmployeeId == job.EmployeeId).ExecuteDeleteAsync();
        if (job.Kind == JobKind.ReadPunches && run.Refused == run.Total) { await End(db, services, job, JobState.Failed, "The device gave no punches for this period."); return; }
        var p = run.Punches;
        var clockNow = facts.Of(who.Id).ClockOffset;
        if (job.Kind == JobKind.SetClock && clockNow is (> 120 or < -120)) { await End(db, services, job, JobState.Failed, $"The device did not take the new time: its clock is still {Words.Span(Math.Abs(clockNow.Value))} {(clockNow < 0 ? "behind" : "ahead")}."); return; }
        await End(db, services, job, JobState.Done, job.Kind switch
        {
            JobKind.ReadPunches => p.All == 0 ? "No punches in this period." : string.Join(", ", new[] { $"{Words.Count(p.All, "punch", "punches")} read", $"{p.New} new", p.Waiting > 0 ? $"{p.Waiting} waiting for a decision" : null, p.Unreadable > 0 ? $"{p.Unreadable} not readable" : null }.Where(x => x is not null)) + ".",
            JobKind.SetClock => clockNow is { } c ? $"The clock is right to within {Words.Span(Math.Max(1, Math.Abs(c)))}." : "The clock was set.",
            _ => run.Note,
        });
        if (job.Kind is JobKind.RemovePerson) bell.Ring();
    }

    /// <summary>A failed attempt: again after a pause, or given up.</summary>
    private async Task Trouble(Db db, IServiceProvider services, TerminalJob job, string why, bool again)
    {
        if (job.State != JobState.Sent) { _runs.TryRemove(job.Id, out _); return; }
        if (!again || job.Attempts >= JobQueue.MostAttempts || job.Kind == JobKind.Enrol) { await End(db, services, job, JobState.Failed, why); return; }
        // reading punches goes on where it stopped; everything else is prepared afresh
        if (job.Kind != JobKind.ReadPunches) _runs.TryRemove(job.Id, out _);
        (job.State, job.SentAt, job.Result) = (JobState.Waiting, clock.Utc, why);
        await db.SaveChangesAsync();
        await services.GetRequiredService<JobQueue>().Tell(job.TerminalId);
    }

    private async Task End(Db db, IServiceProvider services, TerminalJob job, JobState state, string? result)
    {
        _runs.TryRemove(job.Id, out _);
        (job.State, job.Result, job.FinishedAt) = (state, result, clock.Utc);
        if (state == JobState.Failed && job.EmployeeId is { } e && await db.TerminalPeople.FirstOrDefaultAsync(p => p.TerminalId == job.TerminalId && p.EmployeeId == e) is { State: not OnTerminal.Present } row) (row.State, row.UpdatedAt) = (OnTerminal.Failed, clock.Utc);
        await db.SaveChangesAsync();
        await services.GetRequiredService<JobQueue>().Tell(job.TerminalId);
    }

    public Task Unanswered(Caller who, Order order, string why) => Alone(who.Id, async () =>
    {
        if (!_runs.TryGetValue(order.JobId, out var run) || run.Out != order.Step) return 0;
        run.Out = null;
        run.Steps.AddFirst(order.Step);
        return await With(async (db, services) => { if (await db.TerminalJobs.FirstOrDefaultAsync(j => j.Id == order.JobId) is { } job) await Trouble(db, services, job, job.Kind == JobKind.Enrol ? "Nobody was enrolled in time." : why, true); return 0; });
    });

    /// <summary>Jobs that were handed out and then forgotten by both sides.</summary>
    public async Task Sweep()
    {
        var longAgo = clock.Utc.AddMinutes(-15);
        await With(async (db, services) =>
        {
            foreach (var job in await db.TerminalJobs.Where(j => j.State == JobState.Sent && j.SentAt < longAgo).Take(200).ToListAsync())
            {
                _runs.TryRemove(job.Id, out _);
                await Trouble(db, services, job, "The device did not finish this.", true);
            }
            return 0;
        });
    }

    // ------------------------------------------------------------------ helpers

    private async Task<T> With<T>(Func<Db, IServiceProvider, Task<T>> work)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<Db>(), scope.ServiceProvider);
    }

    /// <summary>One thing at a time per terminal, and a few terminals at a time.</summary>
    private async Task<T> Alone<T>(int terminal, Func<Task<T>> work)
    {
        var gate = _gates.GetOrAdd(terminal, _ => new SemaphoreSlim(1));
        await gate.WaitAsync();
        try
        {
            await _few.WaitAsync();
            try { return await work(); }
            finally { _few.Release(); }
        }
        finally { gate.Release(); }
    }
}
