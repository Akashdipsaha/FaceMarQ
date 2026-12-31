using System.Security.Cryptography;
using System.Text;
using FaceMarq.Faces.Api;

namespace FaceMarq.Faces;

/// <summary>
/// Everything the terminal page asks for. Nobody is signed in there, so each address is open and checks the device's own key.
/// </summary>
internal static class KioskPages
{
    private static readonly string Worker = new StreamReader(typeof(KioskPages).Assembly.GetManifestResourceStream("kiosk-worker.js")!).ReadToEnd();

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/state", async (KioskDoor door, Db db, Settings settings, Clock clock, HttpContext http) =>
            await door.Open(http) ? new KioskHello(true, await State(door, db, settings, clock)) : new KioskHello(false, null)).Open();

        api.MapPost("/pair", async (PairInput x, Db db, Pairing pairing, Attempts attempts, Clock clock, Live live, HttpContext http) =>
        {
            var from = http.Connection.RemoteIpAddress?.ToString() ?? "";
            // together with eight digits this leaves no room for guessing, also from many addresses at once
            if (!attempts.Allow($"pair:{from}", 10) || !attempts.Allow("pair", 100)) throw new Problem("Too many attempts. Wait 15 minutes, then make a new code.", "code", 429);
            if (pairing.Take(x.Code) is not { } id) throw new Problem("This code is not right, or it has run out. Make a new one under Terminals, Kiosks.", "code");
            var t = await db.Terminals.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Id == id && t.RetiredAt == null) ?? throw new Problem("This terminal was retired. Add a new one.", "code");
            var key = Passwords.RandomKey();
            var device = new string([.. (x.Device ?? "").Where(c => !char.IsControl(c))]).Trim();
            (t.KeyHash, t.Model, t.LastSeen, t.Address) = (Passwords.HashKey(key), device.Length == 0 ? null : device[..Math.Min(60, device.Length)], clock.Utc, from);
            db.Actor = new Actor(null, t.Name, from);
            db.Audit("Paired", "Terminal", $"terminal {t.Name}", t.Id, new { Device = t.Model });
            await db.SaveChangesAsync();
            attempts.Forget($"pair:{from}");
            KioskDoor.Remember(http, key);
            live.Send(new LiveEvent("terminal", t.UnitId, new { id }));
            return Results.NoContent();
        }).Open();

        api.MapPost("/beat", async (KioskBeat x, KioskDoor door, Db db, Settings settings, Clock clock, KioskWatch watch, HttpContext http) =>
        {
            await door.Require(http);
            var id = door.Terminal.Id;
            await db.Terminals.Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.LastSeen, clock.Utc).SetProperty(t => t.Address, http.Connection.RemoteIpAddress!.ToString()));
            watch.Last[id] = new KioskHealth(Math.Max(0, x.Queued), (int)Math.Clamp((x.Now - clock.Utc).TotalSeconds, -1e9, 1e9), x.FrameTime, x.Camera, x.Faces);
            return await State(door, db, settings, clock);
        }).Open();

        api.MapGet("/people", async (KioskDoor door, HttpContext http, Clock clock) =>
        {
            await door.Require(http);
            var people = await People(door, clock);
            return new KioskPeople(Version(people), people);
        }).Open();

        // the only place where vectors leave the server, and only those of people who punch at this terminal
        api.MapPost("/faces", async (KioskFaceIds x, KioskDoor door, FaceIndex index, Db db, HttpContext http) =>
        {
            await door.Require(http);
            var ids = (x.Ids ?? []).Distinct().Take(500).ToList();
            return (await index.Load(db, door.Faces().Where(f => ids.Contains(f.Id)))).Select(f => new KioskFace(f.Id, Convert.ToBase64String(Vectors.Bytes(f.Vector)))).ToList();
        }).Open();

        api.MapPost("/punches", async (KioskPunches x, KioskDoor door, KioskDesk desk, HttpContext http) =>
        {
            await door.Require(http);
            return await desk.Take(x);
        }).Open();

        api.MapPost("/leave", async (KioskDoor door, Db db, Live live, HttpContext http) =>
        {
            await door.Require(http);
            await db.Terminals.Where(t => t.Id == door.Terminal.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.KeyHash, (string?)null));
            db.Audit("Unpaired", "Terminal", $"terminal {door.Terminal.Name}", door.Terminal.Id);
            await db.SaveChangesAsync();
            KioskDoor.Forget(http);
            live.Send(new LiveEvent("terminal", door.Terminal.UnitId, new { id = door.Terminal.Id }));
            return Results.NoContent();
        }).Open();

        // Keeps the page for times without network. It is served from here, because a browser lets such a script look after
        // other addresses only when the server says so, and it must look after the terminal page alone.
        api.MapGet("/worker.js", (HttpContext http) =>
        {
            http.Response.Headers["Service-Worker-Allowed"] = "/kiosk";
            return Results.Text(Worker, "text/javascript");
        }).Open();
    }

    private static async Task<KioskState> State(KioskDoor door, Db db, Settings settings, Clock clock)
    {
        var t = door.Terminal;
        var (salt, hash) = KioskDoor.ServiceCheck(t);
        return new KioskState(t.Name, t.Unit!.Name, await Company.Name(db, settings), t.Mode, clock.Utc, clock.Zone.Id, (float)settings.Decimal("faces.match"), Matching.Margin, settings.YesNo("faces.live"), Version(await People(door, clock)), salt, hash);
    }

    private static async Task<IReadOnlyList<KioskPerson>> People(KioskDoor door, Clock clock)
    {
        var today = clock.Today;
        var faces = (await door.Faces().OrderBy(f => f.Id).Select(f => new { f.Id, f.EmployeeId }).ToListAsync()).ToLookup(f => f.EmployeeId, f => f.Id);
        var people = await door.People().OrderBy(e => e.Id).Select(e => new { e.Id, e.Name, Blocked = e.BlockedFrom != null && e.BlockedFrom <= today && (e.BlockedUntil == null || e.BlockedUntil >= today) }).ToListAsync();
        // names of people without a face are of no use on the device, so they stay here
        return [.. people.Where(p => faces.Contains(p.Id)).Select(p => new KioskPerson(p.Id, p.Name, p.Blocked, [.. faces[p.Id]]))];
    }

    private static string Version(IReadOnlyList<KioskPerson> people) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', people.Select(p => $"{p.Id} {p.Blocked} {string.Join(',', p.Faces)} {p.Name}")))))[..16];
}
