using System.Globalization;
using FaceMarq.Requests.Api;

namespace FaceMarq.Requests;

/// <summary>
/// Punching with the own phone. The phone says where it is and shows a face; the time is the server's. Whatever cannot be
/// confirmed is kept and waits for a decision under Time, Exceptions, so an honest person loses nothing.
/// </summary>
internal static class MyPunch
{
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(2);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/punch", async (Db db, Me me, Clock clock) =>
        {
            var e = await Person(db, me);
            var today = (await db.Punches.IgnoreQueryFilters().AsNoTracking().Where(p => p.EmployeeId == e.Id && p.At >= clock.Now.Date && (p.State == PunchState.Counted || p.State == PunchState.Waiting)).OrderBy(p => p.At).ToListAsync())
                .Select(p => new MyPunchMark(p.At, p.State == PunchState.Waiting ? Direction.None : p.Direction, p.Source, p.State == PunchState.Waiting)).ToList();
            return new MyPunchState(e.MayPunchByPhone, await Consents.Given(db, e.Id), Refused(e, clock.Today), e.Unit!.Name, Area.Of(e.Unit) is not null, e.Unit.RadiusMetres, clock.Now, today);
        }).OwnData();

        api.MapPost("/punch", async (HttpRequest request, Db db, Me me, Clock clock, PunchIntake intake) =>
        {
            var e = await Person(db, me);
            if (!e.MayPunchByPhone) throw new Problem("Punching by phone is not switched on for you. Ask your HR office.", status: 403);
            if (Refused(e, clock.Today) is { } why) throw new Problem(why, status: 409);
            if (!await Consents.Given(db, e.Id)) throw new Problem("Please agree to the use of your picture first.", "consent", 409);
            if (!request.HasFormContentType) throw new Problem("Take a picture first.", "photo");
            var form = await request.ReadFormAsync();
            if (form.Files.FirstOrDefault() is not { Length: > 0 and <= 2 * 1024 * 1024 } file) throw new Problem("Take a picture first.", "photo");
            using var memory = new MemoryStream();
            await file.CopyToAsync(memory);
            var photo = memory.ToArray();
            Files.PictureType(photo);

            var (lat, lon, accuracy) = (Number(form["latitude"], 90), Number(form["longitude"], 180), Number(form["accuracy"], 1e7));
            var place = lat is { } a && lon is { } b ? new Place(a, b, accuracy is > 0 ? accuracy.Value : null) : null;
            var doubt = Area.Doubt(place, Area.Of(e.Unit!));

            await using var t = await db.Database.BeginTransactionAsync();
            await DayKeeper.Lock(db, [e.Id]);
            var now = clock.Now;
            // a second tap on a slow network must not become a second punch
            if (await db.Punches.IgnoreQueryFilters().Where(p => p.EmployeeId == e.Id && p.Source == PunchSource.Phone && p.At > now - Pause && p.State != PunchState.Removed).OrderByDescending(p => p.At).Select(p => (DateTime?)p.At).FirstOrDefaultAsync() is { } before)
                throw new Problem($"You punched at {before:HH:mm} already. Wait two minutes before the next punch.", status: 409);
            var added = await intake.Add(new NewPunch(now, PunchSource.Phone) { EmployeeId = e.Id, Photo = photo, Latitude = place?.Latitude, Longitude = place?.Longitude, Note = doubt, NeedsApproval = doubt is not null, CreatedById = me.UserId });
            await t.CommitAsync();
            return added.Outcome is PunchOutcome.Counted or PunchOutcome.Waiting ? new MyPunchDone(added.Outcome == PunchOutcome.Counted, now, doubt) : throw new Problem("This punch could not be taken. Ask your HR office.", status: 409);
        }).OwnData();
    }

    private static async Task<Employee> Person(Db db, Me me)
    {
        var id = me.OwnEmployee;
        // the own record, whatever units the person may see
        return await db.Employees.IgnoreQueryFilters().AsNoTracking().Include(e => e.Unit).SingleAsync(e => e.Id == id);
    }

    private static string? Refused(Employee e, DateOnly today) => e.LeftOn < today || e.State == EmployeeState.Left ? "You no longer work here, so punches are not taken." : e.BlockedFrom <= today && !(e.BlockedUntil < today) ? "Your punches are blocked at the moment. Ask your HR office." : null;
    private static double? Number(string? text, double most) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) && Math.Abs(n) <= most ? n : null;
}

/// <param name="Accuracy">The phone's own guess of how far it may be off, in metres.</param>
public sealed record Place(double Latitude, double Longitude, double? Accuracy);

/// <summary>The round area of a unit in which phone punches count at once.</summary>
public sealed record Area(double Latitude, double Longitude, int Radius)
{
    public static Area? Of(Unit u) => u is { Latitude: { } lat, Longitude: { } lon, RadiusMetres: > 0 and { } r } ? new Area(lat, lon, r) : null;

    /// <summary>A location that may be off by more than this proves nothing. A larger area allows a rougher one.</summary>
    public int Tolerance => Math.Clamp(Radius, 50, 150);

    /// <summary>Metres along the surface of the earth.</summary>
    public double Metres(double lat, double lon)
    {
        const double earth = 6_371_000, rad = Math.PI / 180;
        var (dy, dx) = (Math.Sin((lat - Latitude) * rad / 2), Math.Sin((lon - Longitude) * rad / 2));
        return 2 * earth * Math.Asin(Math.Min(1, Math.Sqrt(dy * dy + Math.Cos(lat * rad) * Math.Cos(Latitude * rad) * dx * dx)));
    }

    /// <summary>Why a punch from this place has to be looked at by somebody, or null when it counts.</summary>
    public static string? Doubt(Place? p, Area? area)
    {
        if (p is null) return "The phone did not say where it is";
        if (area is null) return "The unit has no punch area yet";
        var away = area.Metres(p.Latitude, p.Longitude);
        if (p.Accuracy is not { } off || off > area.Tolerance) return p.Accuracy is { } rough ? $"The location is only accurate to {Far(rough)}" : "The phone did not say how accurate its location is";
        return away <= area.Radius ? null : $"{Far(away - area.Radius)} outside the punch area";
    }

    private static string Far(double metres) => metres < 1000 ? $"{Math.Max(1, Math.Round(metres)):0} m" : string.Create(CultureInfo.InvariantCulture, $"{metres / 1000:0.#} km");
}
