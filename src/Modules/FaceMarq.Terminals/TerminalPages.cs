using System.Text.RegularExpressions;
using FaceMarq.Terminals.Api;
using FaceMarq.Terminals.Link;

namespace FaceMarq.Terminals;

/// <summary>The list, one terminal, installing, replacing and retiring.</summary>
internal static partial class TerminalPages
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", async (Db db, Views views, Me me) => new TerminalList(await views.Rows(),
            // a stranger belongs to no unit yet, so only those who may install see it
            me.Can(Permissions.TerminalsManage) ? await db.UnknownTerminals.AsNoTracking().OrderByDescending(u => u.LastSeen).Select(u => new UnknownRow(u.Serial, u.Family, u.Address, u.FirstSeen, u.LastSeen)).ToListAsync() : [],
            views.Link())).Needs(Permissions.TerminalsView);

        api.MapGet("/calls", async (CallLog calls, Db db) =>
        {
            var now = calls.Now();
            var serials = now.Calls.Where(c => c.Name is not null).Select(c => c.Serial!).ToArray();
            var mine = await db.Terminals.AsNoTracking().Where(t => serials.Contains(t.Serial)).Select(t => t.Serial).ToListAsync();
            // devices of units this user does not see stay out, as in the list of devices
            return now with { Calls = [.. now.Calls.Where(c => c.Name is null || mine.Contains(c.Serial!))] };
        }).Needs(Permissions.TerminalsManage);

        api.MapGet("/contacts", async (Db db) => await db.Contacts.AsNoTracking().OrderBy(c => c.Name).Select(c => new ContactChoice(c.Id, c.Name, c.Phone)).ToListAsync()).Needs(Permissions.TerminalsManage);

        api.MapGet("/{id:int}", async (int id, Db db, Views views, Facts facts, Clock clock) =>
        {
            var row = (await views.Rows(id)).FirstOrDefault() ?? throw Problem.NotFound("device");
            var t = await db.Terminals.AsNoTracking().SingleAsync(x => x.Id == id);
            var f = facts.Of(id);
            var also = await db.UnitTerminals.AsNoTracking().Where(u => u.TerminalId == id).Select(u => new UnitRef(u.UnitId, u.Unit!.Name)).ToListAsync();
            var groups = await db.SharingGroups.IgnoreQueryFilters().AsNoTracking().Where(g => g.Units.Any(u => u.Id == t.UnitId)).Select(g => g.Name).ToListAsync();
            RemovalQuestion? question = null;
            var fetch = 0;
            if (row.Own && t.RetiredAt is null && t.Family != TerminalFamily.Kiosk)
            {
                var d = await Care.Compare(db, facts, clock, await Reach.Load(db, clock.Today, [id]), id);
                if (d.Ask && f.LinkedAt is not null) question = new(d.Remove.Count, f.SettledAt is null, await db.Employees.AsNoTracking().Where(e => d.Remove.Contains(e.Id)).OrderBy(e => e.Name).Take(5).Select(e => e.Name).ToListAsync(), d.Remove);
                fetch = await ToFetch(db, t, false).CountAsync();
            }
            var waiting = await db.PunchIssues.CountAsync(i => i.TerminalId == id && i.State == IssueState.Open);
            return new TerminalDetail(row, t.Address, t.CreatedAt, f.LinkedAt, t.ContactId, also, groups, new(f.ReadAt, f.Firmware, f.Faces, f.FaceLimit, f.Records, f.RecordLimit, f.Managers, f.Strangers), question, fetch, waiting);
        }).Needs(Permissions.TerminalsView);

        api.MapGet("/{id:int}/punches", async (int id, DateOnly? date, int? page, Db db, Clock clock) =>
        {
            if (!await db.Terminals.AnyAsync(t => t.Id == id)) throw Problem.NotFound("device");
            var from = (date ?? clock.Today).ToDateTime(TimeOnly.MinValue);
            var to = from.AddDays(1);
            var q = db.Punches.AsNoTracking().Where(p => p.TerminalId == id && p.At >= from && p.At < to && p.State != PunchState.Removed);
            return new Page<TerminalPunchRow>(await q.OrderByDescending(p => p.At).ThenByDescending(p => p.Id).Skip(Math.Max(0, page ?? 0) * 100).Take(100)
                .Select(p => new TerminalPunchRow(p.Id, p.EmployeeId, p.Employee!.Name, p.Employee.EmpNo, p.Employee.PhotoId, p.At, p.Direction, p.PhotoId, p.ReceivedAt)).ToListAsync(), await q.CountAsync());
        }).Needs(Permissions.TerminalsView);

        api.MapPost("", async (InstallInput input, Db db, Me me, LinkDesk desk, CallLog calls, Alerts alerts, Live live, Clock clock) =>
        {
            if (input.Family == TerminalFamily.Kiosk) throw new Problem("Tablets, phones and PCs are paired on their own page.", "family");
            var serial = await FreeSerial(db, input.Serial);
            var t = new Terminal { Serial = serial, Name = "", Family = input.Family, CreatedAt = clock.Utc };
            await Fill(db, me, t, new TerminalInput(input.Name, input.UnitId, input.ContactId, input.Mode, input.Model, input.AlsoUnits));
            db.Terminals.Add(t);
            await db.SaveChangesAsync();
            await Share(db, me, t.Id, t.UnitId, input.AlsoUnits);
            await Welcome(db, alerts, calls, serial);
            desk.Forget();
            live.Send(new LiveEvent("terminal", t.UnitId, new { id = t.Id }));
            return new Created(t.Id);
        }).Needs(Permissions.TerminalsManage);

        api.MapPut("/{id:int}", async (int id, TerminalInput input, Db db, Me me, Views views, LinkDesk desk, CallLog calls, Bell bell) =>
        {
            var t = await views.Own(id);
            await Fill(db, me, t, input);
            await db.SaveChangesAsync();
            await Share(db, me, id, t.UnitId, input.AlsoUnits);
            desk.Forget();
            bell.Ring();
            return Results.NoContent();
        }).Needs(Permissions.TerminalsManage);

        // a number that was mistyped. Once the device has called in, another CPU ID means another device
        api.MapPut("/{id:int}/serial", async (int id, SerialInput input, Db db, Views views, Facts facts, LinkDesk desk, CallLog calls, Alerts alerts, Live live) =>
        {
            var t = await views.OwnDevice(id);
            if (t.Serial == input.Serial?.Trim()) return Results.NoContent();
            if (facts.Of(id).LinkedAt is not null) throw new Problem("This device has called in with its CPU ID. For another device open it, tab Settings, and click Replace.", "serial", 409);
            t.Serial = await FreeSerial(db, input.Serial);
            await db.SaveChangesAsync();
            await Welcome(db, alerts, calls, t.Serial);
            desk.Forget();
            live.Send(new LiveEvent("terminal", t.UnitId, new { id }));
            return Results.NoContent();
        }).Needs(Permissions.TerminalsManage);

        api.MapPost("/{id:int}/replace", async (int id, ReplaceInput input, Db db, Views views, Facts facts, Settings settings, LinkDesk desk, CallLog calls, Alerts alerts, Clock clock, Live live) =>
        {
            var t = await views.OwnDevice(id);
            if (input.Family == TerminalFamily.Kiosk) throw new Problem("Choose the kind of the new device.", "family");
            var serial = await FreeSerial(db, input.Serial);
            await using var transaction = await db.Database.BeginTransactionAsync();
            var (old, wasFamily, wasModel) = (t.Serial, t.Family, t.Model);
            (t.Serial, t.Family, t.Model) = (serial, input.Family, Trimmed(input.Model, 60));
            (t.LastSeen, t.Address) = (null, null);
            await db.SaveChangesAsync();
            // the old device stays on record under its own number, so it is refused if it ever calls in again
            var name = $"{t.Name}, replaced on {clock.Today:d MMM yyyy}";
            db.Terminals.Add(new Terminal { Serial = old, Name = name.Length > 120 ? name[^120..] : name, Family = wasFamily, Model = wasModel, UnitId = t.UnitId, CreatedAt = clock.Utc, RetiredAt = clock.Utc });
            db.Audit("Replaced", "Terminal", $"device {t.Name}", t.Id, new { Serial = new[] { old, serial } });
            await db.SaveChangesAsync();
            await Empty(db, id, clock, "The device was replaced.");
            await facts.Change(db, id, _ => new TerminalFacts());
            await transaction.CommitAsync();
            // somebody may have read the old ones again before this was final
            settings.Forget();
            await Welcome(db, alerts, calls, serial);
            await Quiet(alerts, id);
            desk.Forget();
            live.Send(new LiveEvent("terminal", t.UnitId, new { id }));
            return Results.NoContent();
        }).Needs(Permissions.TerminalsManage);

        api.MapPost("/{id:int}/retire", async (int id, Db db, Views views, LinkDesk desk, CallLog calls, Alerts alerts, Clock clock, Live live) =>
        {
            var t = await views.Own(id);
            t.RetiredAt = clock.Utc;
            // a lost tablet must not go on working; it is paired again if it comes back
            t.KeyHash = null;
            await db.SaveChangesAsync();
            await Empty(db, id, clock, "The device was retired.");
            await Quiet(alerts, id);
            desk.Forget();
            calls.Settle(t.Serial);
            live.Send(new LiveEvent("terminal", t.UnitId, new { id }));
            return Results.NoContent();
        }).Needs(Permissions.TerminalsManage);

        api.MapPost("/{id:int}/restore", async (int id, Db db, Views views, Facts facts, LinkDesk desk, CallLog calls, Bell bell, Live live) =>
        {
            var t = await views.Own(id, retired: true);
            if (t.RetiredAt is null) return Results.NoContent();
            t.RetiredAt = null;
            await db.SaveChangesAsync();
            // what it knows has to be read again before anything is sent
            await facts.Change(db, id, _ => new TerminalFacts());
            desk.Forget();
            calls.Settle(t.Serial);
            bell.Ring();
            live.Send(new LiveEvent("terminal", t.UnitId, new { id }));
            return Results.NoContent();
        }).Needs(Permissions.TerminalsManage);

        api.MapDelete("/unknown/{serial}", async (string serial, Db db, Alerts alerts) =>
        {
            await db.UnknownTerminals.Where(u => u.Serial == serial).ExecuteDeleteAsync();
            await alerts.Resolve($"terminal-unknown:{serial}");
            return Results.NoContent();
        }).Needs(Permissions.TerminalsManage);
    }

    /// <summary>People whose face is on the terminal but not stored here, or everybody with a face on it.</summary>
    public static IQueryable<TerminalPerson> ToFetch(Db db, Terminal t, bool all) => db.TerminalPeople.Where(p => p.TerminalId == t.Id && p.State == OnTerminal.Present && p.HasFace && (all || !db.DeviceTemplates.Any(d => d.EmployeeId == p.EmployeeId && d.Family == t.Family)));

    private static async Task Fill(Db db, Me me, Terminal t, TerminalInput input)
    {
        var name = (input.Name ?? "").Trim();
        if (name.Length is 0 or > 120) throw new Problem("Enter a name, such as the gate where it hangs.", "name");
        if (await db.Terminals.IgnoreQueryFilters().AnyAsync(x => x.Id != t.Id && x.RetiredAt == null && x.Name.ToLower() == name.ToLower())) throw new Problem("Another device already has this name.", "name");
        if (input.UnitId is not { } unit || !await db.Units.AnyAsync(u => u.Id == unit && (u.ArchivedAt == null || u.Id == t.UnitId))) throw new Problem("Choose the unit where it hangs.", "unitId");
        if (input.ContactId is { } contact && !await db.Contacts.AnyAsync(c => c.Id == contact)) throw new Problem("Choose a contact from the list.", "contactId");
        if (!Enum.IsDefined(input.Mode)) throw new Problem("Choose what a punch means here.", "mode");
        var foreign = (input.AlsoUnits ?? []).Where(u => !me.Sees(u)).ToList();
        if (foreign.Count > 0) throw Problem.NotFound("unit");
        (t.Name, t.UnitId, t.ContactId, t.Mode, t.Model) = (name, unit, input.ContactId, input.Mode, Trimmed(input.Model, 60));
    }

    /// <summary>Which other units punch here. Units the user cannot see stay as they are.</summary>
    private static async Task Share(Db db, Me me, int terminal, int ownUnit, int[]? units)
    {
        var wanted = (units ?? []).Where(u => u != ownUnit).ToHashSet();
        var valid = await db.Units.Where(u => wanted.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var now = await db.UnitTerminals.Where(u => u.TerminalId == terminal).ToListAsync();
        var gone = now.Where(u => u.UnitId == ownUnit || me.Sees(u.UnitId) && !wanted.Contains(u.UnitId)).ToList();
        var added = valid.Where(u => now.All(n => n.UnitId != u)).ToList();
        if (gone.Count + added.Count == 0) return;
        db.UnitTerminals.RemoveRange(gone);
        db.UnitTerminals.AddRange(added.Select(u => new UnitTerminal { UnitId = u, TerminalId = terminal }));
        db.Audit("Changed", "Terminal", "units that punch at this device", terminal, new { Added = added, Removed = gone.Select(g => g.UnitId) });
        await db.SaveChangesAsync();
    }

    private static string? Trimmed(string? s, int most) => (s ?? "").Trim() is { Length: > 0 } x ? x.Length > most ? x[..most] : x : null;

    private static async Task<string> FreeSerial(Db db, string? given)
    {
        var serial = (given ?? "").Trim();
        if (!SerialShape().IsMatch(serial)) throw new Problem("Enter the CPU ID (serial number) as shown on the device, without spaces.", "serial");
        if (await db.Terminals.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Serial == serial) is not { } known) return serial;
        throw new Problem(known.RetiredAt is null ? "A device with this serial number is already installed." : $"This device was retired as '{known.Name}'. Open it under Retired and bring it back.", "serial", 409);
    }

    private static async Task Empty(Db db, int id, Clock clock, string why)
    {
        await db.TerminalJobs.IgnoreQueryFilters().Where(j => j.TerminalId == id && (j.State == JobState.Waiting || j.State == JobState.Sent)).ExecuteUpdateAsync(s => s.SetProperty(j => j.State, JobState.Cancelled).SetProperty(j => j.FinishedAt, clock.Utc).SetProperty(j => j.Result, why));
        // all of them, also people of units this user cannot see
        await db.TerminalPeople.IgnoreQueryFilters().Where(p => p.TerminalId == id).ExecuteDeleteAsync();
    }

    private static async Task Quiet(Alerts alerts, int id)
    {
        foreach (var kind in (string[])["offline", "clock", "remove", "double"]) await alerts.Resolve($"terminal-{kind}:{id}");
    }

    private static async Task Welcome(Db db, Alerts alerts, CallLog calls, string serial)
    {
        calls.Settle(serial);
        await db.UnknownTerminals.Where(u => u.Serial == serial).ExecuteDeleteAsync();
        await alerts.Resolve($"terminal-unknown:{serial}");
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{4,60}$")] private static partial Regex SerialShape();
}
