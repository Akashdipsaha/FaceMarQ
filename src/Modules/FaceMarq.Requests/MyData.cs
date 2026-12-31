using ClosedXML.Excel;
using FaceMarq.Requests.Api;

namespace FaceMarq.Requests;

internal static class Consents
{
    public const string Version = ConsentWords.Version, Language = "en";
    public static readonly IReadOnlyList<string> Text = ConsentWords.All.Single(w => w.Language == Language).Points;

    public static Task<bool> Given(Db db, int employee) => db.Consents.AnyAsync(c => c.EmployeeId == employee && c.WithdrawnAt == null);
}

/// <summary>Own details, consent, signed-in devices and a copy of everything that is stored about the person.</summary>
internal static class MyData
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/profile", async (Db db, Me me, Settings settings) =>
        {
            var sessions = await db.Sessions.AsNoTracking().Where(s => s.UserId == me.UserId && s.ExpiresAt > DateTimeOffset.UtcNow).OrderByDescending(s => s.LastSeen).ToListAsync();
            var last = me.EmployeeId is { } id ? await db.Consents.AsNoTracking().Where(c => c.EmployeeId == id).OrderBy(c => c.WithdrawnAt != null).ThenByDescending(c => c.Id).FirstOrDefaultAsync() : null;
            return new MyProfile(me.Name, me.RoleName, me.EmployeeId is null ? null : await Details(db, me.OwnEmployee),
                me.EmployeeId is null ? null : new MyConsent(last is { WithdrawnAt: null }, last?.GivenAt, last?.WithdrawnAt, last?.Version ?? Consents.Version, Consents.Text, await db.Faces.IgnoreQueryFilters().AnyAsync(f => f.EmployeeId == me.OwnEmployee) || await db.DeviceTemplates.IgnoreQueryFilters().AnyAsync(f => f.EmployeeId == me.OwnEmployee)),
                [.. sessions.Select(s => new MySession(s.Id, Device(s.Browser), s.Address, s.CreatedAt, s.LastSeen, s.Id == me.SessionId))], Math.Max(8, settings.Int("security.passwordLength")));
        }).OwnData();

        // without a number: every device except this one
        api.MapPost("/sessions/end", async (EndSessions x, Db db, Me me) =>
        {
            if (x.Id == me.SessionId) throw new Problem("This is the device you are using. Sign out from the menu at the top instead.", status: 409);
            var ended = await db.Sessions.Where(s => s.UserId == me.UserId && s.Id != me.SessionId && (x.Id == null || s.Id == x.Id)).ExecuteDeleteAsync();
            if (ended == 0) throw new Problem("This device is signed out already.", status: 409);
            db.Audit("Signed out", "User", ended == 1 ? $"{me.Name}, one other device" : $"{me.Name}, {ended} other devices", me.UserId);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).OwnData();

        api.MapPost("/consent", async (MyConsentInput x, Db db, Me me, Clock clock, Files files, Alerts alerts) =>
        {
            // the own record, whatever units the person may see
            var e = await db.Employees.IgnoreQueryFilters().AsNoTracking().SingleAsync(p => p.Id == me.OwnEmployee);
            var key = $"consent:{e.Id}";
            if (x.Given == await Consents.Given(db, e.Id)) return Results.NoContent();
            await using var t = await db.Database.BeginTransactionAsync();
            if (x.Given)
            {
                db.Consents.Add(new Consent { EmployeeId = e.Id, Version = Consents.Version, Language = Consents.Language, GivenAt = clock.Utc, RecordedById = me.UserId });
                db.Audit("Gave consent", "Employee", $"{e.EmpNo} · {e.Name}", e.Id);
                await db.SaveChangesAsync();
                await t.CommitAsync();
                await alerts.Resolve(key);
                return Results.NoContent();
            }
            foreach (var c in await db.Consents.Where(c => c.EmployeeId == e.Id && c.WithdrawnAt == null).ToListAsync()) c.WithdrawnAt = clock.Utc;
            // nothing may recognise the person from now on, so the stored face goes at once and not when somebody gets to it
            var faces = await db.Faces.IgnoreQueryFilters().Where(f => f.EmployeeId == e.Id).ToListAsync();
            var pictures = faces.Select(f => f.PhotoId).OfType<Guid>().Where(p => p != e.PhotoId).ToList();
            db.Faces.RemoveRange(faces);
            db.DeviceTemplates.RemoveRange(await db.DeviceTemplates.IgnoreQueryFilters().Where(f => f.EmployeeId == e.Id).ToListAsync());
            db.Audit("Withdrew consent", "Employee", $"{e.EmpNo} · {e.Name}", e.Id);
            await db.SaveChangesAsync();
            await files.Remove(db, pictures);
            await t.CommitAsync();
            await alerts.Raise(key, Severity.Warning, $"{e.Name} no longer agrees to the use of their face", "The face stored here is deleted. Remove it from the terminals too, and agree on another way to punch.", $"/people/{e.Id}", e.UnitId);
            return Results.NoContent();
        }).OwnData();

        api.MapGet("/download", async (Db db, Me me, Clock clock) =>
        {
            var name = $"{(me.EmployeeId is null ? me.Name : (await Details(db, me.OwnEmployee)).EmpNo)} {clock.Today:yyyy-MM-dd}";
            var file = await Book(db, me, clock);
            db.Audit("Exported", "Employee", "Own data", me.EmployeeId);
            await db.SaveChangesAsync();
            return Results.File(file, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"My data {name}.xlsx");
        }).OwnData();
    }

    private static async Task<MyDetails> Details(Db db, int id)
    {
        // the own record, whatever units the person may see
        var e = await db.Employees.IgnoreQueryFilters().AsNoTracking().Include(x => x.Unit).Include(x => x.Department).Include(x => x.Designation).Include(x => x.Grade).Include(x => x.Category).Include(x => x.Private).SingleAsync(x => x.Id == id);
        var p = e.Private;
        return new MyDetails(e.Name, e.EmpNo, e.PhotoId, e.Unit!.Name, e.Department?.Name, e.Designation?.Name, e.Grade?.Name, e.Category?.Name, e.JoinDate, e.BirthDate, e.Phone, e.Email, p?.FatherName, p?.Address, p?.EmergencyContact, p?.PfNo, p?.EsiNo, p?.Uan, p?.PanNo, p?.AadhaarLast4, p?.BloodGroup);
    }

    /// <summary>Everything about the person in one Excel file, a sheet for each kind.</summary>
    private static async Task<byte[]> Book(Db db, Me me, Clock clock)
    {
        using var book = new XLWorkbook();
        DateTime Local(DateTimeOffset at) => clock.ToLocal(at);
        void Sheet<T>(string name, IReadOnlyList<T> rows, params (string Head, Func<T, object?> Value)[] columns)
        {
            var sheet = book.AddWorksheet(name);
            for (var c = 0; c < columns.Length; c++)
            {
                sheet.Cell(1, c + 1).SetValue(columns[c].Head).Style.Font.SetBold();
                sheet.Column(c + 1).Width = 20;
                for (var r = 0; r < rows.Count; r++)
                {
                    var cell = sheet.Cell(r + 2, c + 1);
                    switch (columns[c].Value(rows[r]))
                    {
                        case null: break;
                        case DateOnly d: cell.SetValue(d.ToDateTime(TimeOnly.MinValue)).Style.DateFormat.Format = "dd-mmm-yyyy"; break;
                        case DateTime d: cell.SetValue(d).Style.DateFormat.Format = "dd-mmm-yyyy hh:mm:ss"; break;
                        case int n: cell.SetValue(n); break;
                        case decimal n: cell.SetValue(n); break;
                        case bool b: cell.SetValue(b ? "Yes" : "No"); break;
                        case var v: cell.SetValue(v.ToString()); break;
                    }
                }
            }
            sheet.SheetView.FreezeRows(1);
        }

        List<(string What, object? Value)> about = [("Account", me.Name), ("Role", me.RoleName)];
        if (me.EmployeeId is { } id)
        {
            var d = await Details(db, id);
            about.AddRange([("Name", d.Name), ("Employee number", d.EmpNo), ("Unit", d.Unit), ("Department", d.Department), ("Designation", d.Designation), ("Grade", d.Grade), ("Category", d.Category), ("Joined", d.JoinDate), ("Birth date", d.BirthDate), ("Phone", d.Phone), ("E-mail", d.Email),
                ("Father's name", d.FatherName), ("Address", d.Address), ("Emergency contact", d.EmergencyContact), ("PF number", d.PfNo), ("ESI number", d.EsiNo), ("UAN", d.Uan), ("PAN", d.PanNo), ("Aadhaar, last four digits", d.AadhaarLast4), ("Blood group", d.BloodGroup),
                ("Stored faces", await db.Faces.IgnoreQueryFilters().CountAsync(f => f.EmployeeId == id) + await db.DeviceTemplates.IgnoreQueryFilters().CountAsync(f => f.EmployeeId == id))]);
        }
        Sheet("About me", about, ("What", x => x.What), ("Stored", x => x.Value));
        if (me.EmployeeId is { } own)
        {
            // the own rows, whatever units the person may see
            Sheet("Days", await db.Days.IgnoreQueryFilters().AsNoTracking().Include(d => d.Shift).Where(d => d.EmployeeId == own).OrderByDescending(d => d.Date).ToListAsync(),
                ("Date", d => d.Date), ("Shift", d => d.Shift?.Name), ("First in", d => d.FirstIn), ("Last out", d => d.LastOut), ("Minutes worked", d => d.WorkMinutes), ("Late, minutes", d => d.LateMinutes), ("Left early, minutes", d => d.EarlyMinutes), ("Overtime, minutes", d => d.OvertimeMinutes), ("Symbol", d => d.Symbol), ("Paid", d => d.Pay));
            Sheet("Punches", await db.Punches.IgnoreQueryFilters().AsNoTracking().Include(p => p.Terminal).Where(p => p.EmployeeId == own).OrderByDescending(p => p.At).ToListAsync(),
                ("Time", p => p.At), ("Day", p => p.Day), ("Came from", p => p.Terminal?.Name ?? p.Source.ToString()), ("State", p => p.State), ("Picture stored", p => p.PhotoId is not null), ("Latitude", p => p.Latitude), ("Longitude", p => p.Longitude), ("Note", p => p.Note));
            Sheet("Requests", await db.Requests.IgnoreQueryFilters().AsNoTracking().Include(r => r.LeaveType).Where(r => r.EmployeeId == own).OrderByDescending(r => r.Id).ToListAsync(),
                ("Asked on", r => Local(r.CreatedAt)), ("Request", r => r.LeaveType?.Name ?? Inbox.KindName(r.Kind)), ("From", r => r.FirstDay), ("To", r => r.LastDay), ("Reason", r => r.Reason), ("State", r => Inbox.StateName(r.State)));
            Sheet("Corrections", await db.Corrections.IgnoreQueryFilters().AsNoTracking().Where(c => c.EmployeeId == own).OrderByDescending(c => c.Id).ToListAsync(),
                ("Date", c => c.Date), ("What", c => c.Action), ("Before", c => c.OldAt), ("After", c => c.NewAt), ("Reason", c => c.Reason), ("Changed on", c => Local(c.CreatedAt)));
            Sheet("Consent", await db.Consents.AsNoTracking().Where(c => c.EmployeeId == own).OrderByDescending(c => c.Id).ToListAsync(),
                ("Given on", c => Local(c.GivenAt)), ("Taken back on", c => c.WithdrawnAt is { } w ? Local(w) : null), ("Version", c => c.Version));
        }
        Sheet("Signed-in devices", await db.Sessions.AsNoTracking().Where(s => s.UserId == me.UserId).OrderByDescending(s => s.LastSeen).ToListAsync(),
            ("Device", s => Device(s.Browser)), ("Address", s => s.Address), ("Signed in on", s => Local(s.CreatedAt)), ("Last used", s => Local(s.LastSeen)));
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>"Chrome on Android" from what the browser says about itself.</summary>
    public static string Device(string? agent)
    {
        var a = agent ?? "";
        bool Has(string s) => a.Contains(s, StringComparison.OrdinalIgnoreCase);
        var browser = Has("Edg") ? "Edge" : Has("OPR/") ? "Opera" : Has("SamsungBrowser") ? "Samsung Internet" : Has("Firefox") || Has("FxiOS") ? "Firefox" : Has("Chrome") || Has("CriOS") ? "Chrome" : Has("Safari") ? "Safari" : null;
        var system = Has("Android") ? "Android" : Has("iPhone") ? "iPhone" : Has("iPad") ? "iPad" : Has("Windows") ? "Windows" : Has("Mac OS") ? "Mac" : Has("Linux") ? "Linux" : null;
        return (browser, system) switch { ({ } b, { } s) => $"{b} on {s}", ({ } b, null) => b, (null, { } s) => s, _ => "Unknown device" };
    }
}
