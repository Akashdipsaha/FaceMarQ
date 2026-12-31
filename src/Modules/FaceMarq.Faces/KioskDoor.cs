using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using FaceMarq.Faces.Api;

namespace FaceMarq.Faces;

/// <summary>What the devices last said about themselves. Kept in memory, because it is new every half minute.</summary>
internal sealed class KioskWatch
{
    public ConcurrentDictionary<int, KioskHealth> Last { get; } = [];
}

/// <summary>Lets a paired device in by the key in its cookie, and limits everything it can reach to the units that punch there.</summary>
internal sealed class KioskDoor(Db db, Clock clock)
{
    private const string Cookie = "fm_kiosk", Path = "/api/faces/kiosk";
    /// <summary>With ten thousand rounds a tablet still answers at once, and the six digits only open a page about the device's health.</summary>
    public const int ServiceRounds = 10_000;

    public Terminal Terminal { get; private set; } = null!;
    public int[] Units { get; private set; } = [];

    /// <summary>Null when this device is not paired, or was retired or paired anew since.</summary>
    public async Task<bool> Open(HttpContext http)
    {
        if (http.Request.Cookies[Cookie] is not { Length: > 20 and < 100 } key) return false;
        var hash = Passwords.HashKey(key);
        // nobody is signed in here; the key says which terminal it is
        var t = await db.Terminals.IgnoreQueryFilters().AsNoTracking().Include(x => x.Unit).FirstOrDefaultAsync(x => x.KeyHash == hash && x.Family == TerminalFamily.Kiosk && x.RetiredAt == null);
        if (t is null) return false;
        Terminal = t;
        Units = await UnitsOf(db, t);
        db.VisibleUnits = Units;
        db.Actor = new Actor(null, t.Name, http.Connection.RemoteIpAddress?.ToString());
        // browsers forget cookies after some time, so a terminal in use gets a fresh one
        Remember(http, key);
        return true;
    }

    /// <summary>Like <see cref="Open"/>, for everything a stranger must not even try.</summary>
    public async Task Require(HttpContext http)
    {
        if (!await Open(http)) throw new Problem("This device is not paired any more.", status: 401);
    }

    /// <summary>Its own unit, those that use it as well, and those that share faces with it.</summary>
    public static async Task<int[]> UnitsOf(Db db, Terminal t) =>
    [
        t.UnitId,
        .. await db.UnitTerminals.AsNoTracking().Where(u => u.TerminalId == t.Id).Select(u => u.UnitId).ToListAsync(),
        .. await db.SharingGroups.AsNoTracking().Where(g => g.Units.Any(u => u.Id == t.UnitId)).SelectMany(g => g.Units.Select(u => u.Id)).ToListAsync(),
    ];

    public static void Remember(HttpContext http, string key) => http.Response.Cookies.Append(Cookie, key, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = http.Request.IsHttps, Path = Path, MaxAge = TimeSpan.FromDays(390) });
    public static void Forget(HttpContext http) => http.Response.Cookies.Delete(Cookie, new CookieOptions { Path = Path });

    /// <summary>Six digits that open the service page on the device. They follow from the device's key, so pairing again changes them.</summary>
    public static string? ServiceCode(Terminal t) => t.KeyHash is null ? null : (Convert.ToUInt32(Vault.Fingerprint($"kiosk-service:{t.Id}:{t.KeyHash}")[..8], 16) % 1_000_000).ToString("D6");

    /// <summary>Lets the device check the code when there is no network.</summary>
    public static (string Salt, string Hash) ServiceCheck(Terminal t)
    {
        var salt = Vault.Fingerprint($"kiosk-service-salt:{t.Id}:{t.KeyHash}");
        return (salt, Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(ServiceCode(t)!, Encoding.UTF8.GetBytes(salt), ServiceRounds, HashAlgorithmName.SHA256, 32)));
    }

    /// <summary>People who may punch here with their face: they work here and allow it. Blocked people are told where to go.</summary>
    public IQueryable<Employee> People()
    {
        var today = clock.Today;
        return db.Employees.AsNoTracking().Where(e => e.State == EmployeeState.Active && (e.LeftOn == null || e.LeftOn >= today) && db.Consents.Any(c => c.EmployeeId == e.Id && c.WithdrawnAt == null));
    }

    public IQueryable<Face> Faces() => People().SelectMany(e => db.Faces.Where(f => f.EmployeeId == e.Id && f.Model == Vectors.Model));
}
