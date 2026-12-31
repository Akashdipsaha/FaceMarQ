using FaceMarq.Faces.Api;

namespace FaceMarq.Faces;

/// <summary>Adding, pairing and retiring tablets, phones and PCs.</summary>
internal static class KioskAdmin
{
    private static readonly TimeSpan Quiet = TimeSpan.FromMinutes(2);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", async (Db db, Me me, Clock clock, KioskWatch watch) =>
        {
            var today = clock.Today;
            // terminals of other units that are only shared are looked after by those units
            var list = await Own(db, me).AsNoTracking().Include(t => t.Unit).OrderBy(t => t.Name).ToListAsync();
            List<KioskRow> rows = [];
            foreach (var t in list)
            {
                var units = await KioskDoor.UnitsOf(db, t);
                // the number of people is right for the terminal, also when some of its units are not the user's
                var people = db.Employees.IgnoreQueryFilters().Where(e => units.Contains(e.UnitId) && e.State == EmployeeState.Active && (e.LeftOn == null || e.LeftOn >= today));
                var phase = t.KeyHash is null ? KioskPhase.Unpaired : clock.Utc - t.LastSeen < Quiet ? KioskPhase.Online : KioskPhase.Offline;
                rows.Add(new KioskRow(t.Id, t.Name, t.UnitId, t.Unit!.Name, t.Mode, t.Model, phase, t.LastSeen, t.LastPunchAt, await people.CountAsync(),
                    await people.CountAsync(e => db.Faces.IgnoreQueryFilters().Any(f => f.EmployeeId == e.Id) && db.Consents.Any(c => c.EmployeeId == e.Id && c.WithdrawnAt == null)), KioskDoor.ServiceCode(t), t.KeyHash is null ? null : watch.Last.GetValueOrDefault(t.Id),
                    await db.Units.Where(u => units.Contains(u.Id) && u.Id != t.UnitId).OrderBy(u => u.Name).Select(u => u.Name).ToListAsync()));
            }
            return rows;
        }).Needs(Permissions.TerminalsManage);

        api.MapPost("", async (KioskInput x, Db db, Me me, Clock clock, Pairing pairing, Live live, IConfiguration config) =>
        {
            var t = new Terminal { Serial = $"FM-{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5))}", Name = "", Family = TerminalFamily.Kiosk, CreatedAt = clock.Utc };
            await Fill(db, me, t, x);
            db.Terminals.Add(t);
            await db.SaveChangesAsync();
            live.Send(new LiveEvent("terminal", t.UnitId, new { id = t.Id }));
            var (code, until) = pairing.Make(t.Id);
            return new PairingCode(t.Id, code, until, Network.WebAddress(config));
        }).Needs(Permissions.TerminalsManage);

        api.MapPut("/{id:int}", async (int id, KioskInput x, Db db, Me me) =>
        {
            await Fill(db, me, await One(db, me, id), x);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.TerminalsManage);

        // the device that is paired now goes on working until the new code is used
        api.MapPost("/{id:int}/code", async (int id, Db db, Me me, Pairing pairing, IConfiguration config) =>
        {
            var t = await One(db, me, id);
            var (code, until) = pairing.Make(t.Id);
            return new PairingCode(t.Id, code, until, Network.WebAddress(config));
        }).Needs(Permissions.TerminalsManage);

        api.MapPost("/{id:int}/retire", async (int id, Db db, Me me, Clock clock, Pairing pairing, KioskWatch watch, Alerts alerts, Live live) =>
        {
            var t = await One(db, me, id);
            // without the key the device is refused from its next message on
            (t.RetiredAt, t.KeyHash) = (clock.Utc, null);
            await db.SaveChangesAsync();
            await db.TerminalPeople.IgnoreQueryFilters().Where(p => p.TerminalId == id).ExecuteDeleteAsync(); // also people of units this user cannot see
            pairing.Drop(id);
            watch.Last.TryRemove(id, out _);
            await alerts.Resolve($"terminal-offline:{id}");
            live.Send(new LiveEvent("terminal", t.UnitId, new { id }));
            return Results.NoContent();
        }).Needs(Permissions.TerminalsManage);
    }

    private static IQueryable<Terminal> Own(Db db, Me me) => db.Terminals.Where(t => t.Family == TerminalFamily.Kiosk && t.RetiredAt == null && (me.Units == null || me.Units.Contains(t.UnitId)));
    private static async Task<Terminal> One(Db db, Me me, int id) => await Own(db, me).FirstOrDefaultAsync(t => t.Id == id) ?? throw Problem.NotFound("terminal");

    private static async Task Fill(Db db, Me me, Terminal t, KioskInput x)
    {
        var name = (x.Name ?? "").Trim();
        if (name.Length is 0 or > 120) throw new Problem("Enter a name, such as the gate where it stands.", "name");
        // names have to differ in the whole company
        if (await db.Terminals.IgnoreQueryFilters().AnyAsync(o => o.Id != t.Id && o.RetiredAt == null && o.Name.ToLower() == name.ToLower())) throw new Problem("Another terminal already has this name.", "name");
        if (x.UnitId is not { } unit || !me.Sees(unit) || !await db.Units.AnyAsync(u => u.Id == unit && (u.ArchivedAt == null || u.Id == t.UnitId))) throw new Problem("Choose the unit whose people punch here.", "unitId");
        if (!Enum.IsDefined(x.Mode)) throw new Problem("Choose what a punch means here.", "mode");
        (t.Name, t.UnitId, t.Mode) = (name, unit, x.Mode);
    }
}
