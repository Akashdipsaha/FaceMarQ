using FaceMarq.People.Api;

namespace FaceMarq.People;

/// <summary>The list of people with its filters, figures and Excel file.</summary>
internal static class Directory
{
    private const int SeenDays = 14;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", async ([AsParameters] PeopleFilter f, int? page, int? size, PeopleFinder finder) =>
        {
            var found = await finder.Find(f);
            var many = Math.Clamp(size ?? 50, 10, 200);
            var ids = await finder.Sort(found, f.Sort, f.Desc == true).Skip(Math.Max(0, (page ?? 1) - 1) * many).Take(many).ToListAsync();
            return new Page<PersonRow>(await finder.Rows(ids), await found.CountAsync());
        }).Needs(Permissions.PeopleView);

        // for "select all that match"
        api.MapGet("/ids", async ([AsParameters] PeopleFilter f, PeopleFinder finder) => await finder.Sort(await finder.Find(f), f.Sort, f.Desc == true).Take(5000).ToListAsync()).Needs(Permissions.PeopleView);

        api.MapGet("/summary", async (int[]? unit, bool? onlyUnit, Db db, Clock clock, PeopleFinder finder) =>
        {
            var today = clock.Today;
            var month = new DateOnly(today.Year, today.Month, 1);
            Task<IQueryable<Employee>> In(string state) => finder.Find(new PeopleFilter(null, unit, onlyUnit, null, null, null, null, null, null, state, null, null, null, null, null, null, null, null));
            var active = await In("active");
            var all = await In("all");
            return new PeopleSummary(await active.CountAsync(), await finder.NoFace(active).CountAsync(), await active.CountAsync(e => !db.Punches.Any(p => p.EmployeeId == e.Id && p.State != PunchState.Removed)),
                await finder.NotSeen(active, SeenDays).CountAsync(), SeenDays, await finder.DocumentsEnding(active, PeopleDaily.DocumentDays).CountAsync(), PeopleDaily.DocumentDays,
                await (await In("blocked")).CountAsync(), await active.CountAsync(e => e.JoinDate >= month && e.JoinDate <= today), await all.CountAsync(e => e.LeftOn >= month && e.LeftOn <= today));
        }).Needs(Permissions.PeopleView);

        api.MapGet("/export", async ([AsParameters] PeopleFilter f, string? columns, bool? privately, string? format, Db db, Me me, Clock clock, PeopleFinder finder) =>
        {
            if (privately == true && !me.Can(Permissions.PeoplePrivate)) throw new Problem("You may not export private details.", status: 403);
            var ids = await finder.Sort(await finder.Find(f), f.Sort, f.Desc == true).ToListAsync();
            var rows = await finder.Rows(ids);
            var secret = privately == true ? await db.EmployeePrivates.AsNoTracking().Where(p => ids.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId) : [];
            var wanted = columns?.Split(',').ToHashSet();
            List<Column<PersonRow>> table = [.. ExportColumns.Where(c => wanted is null || wanted.Contains(c.Key)).Select(c => c.Column)];
            if (privately == true)
            {
                void Add(string head, Func<EmployeePrivate, object?> value, double width = 18) => table.Add(new(head, r => secret.TryGetValue(r.Id, out var p) ? value(p) : null, width));
                Add("Father's or husband's name", p => p.FatherName, 26); Add("Address", p => p.Address, 40); Add("Emergency contact", p => p.EmergencyContact, 26); Add("PF number", p => p.PfNo); Add("ESI number", p => p.EsiNo); Add("UAN", p => p.Uan);
                Add("PAN", p => p.PanNo); Add("Aadhaar", p => p.AadhaarLast4 is null ? null : $"XXXX XXXX {p.AadhaarLast4}"); Add("Marital status", p => p.MaritalStatus); Add("Blood group", p => p.BloodGroup);
            }
            db.Audit("Exported", "Employee", $"{rows.Count} people to Excel{(privately == true ? ", with private details" : "")}");
            await db.SaveChangesAsync();
            return Sheets.Download($"people-{clock.Today:yyyy-MM-dd}", rows, table, format);
        }).Needs(Permissions.PeopleView);
    }

    /// <summary>The keys are the ones of the columns on the page.</summary>
    private static readonly (string Key, Column<PersonRow> Column)[] ExportColumns =
    [
        ("empNo", new("Employee number", r => r.EmpNo)), ("name", new("Name", r => r.Name, 28)), ("unit", new("Unit", r => r.Unit, 24)), ("department", new("Department", r => r.Department, 20)), ("designation", new("Designation", r => r.Designation, 20)),
        ("grade", new("Grade", r => r.Grade)), ("batch", new("Batch", r => r.Batch)), ("category", new("Category", r => r.Category)), ("deviceNo", new("Device number", r => r.DeviceNo)), ("cardNo", new("Card number", r => r.CardNo)),
        ("gender", new("Gender", r => r.Gender, 10)), ("birthDate", new("Birth date", r => r.BirthDate)), ("joinDate", new("Joined", r => r.JoinDate)), ("phone", new("Phone", r => r.Phone)), ("email", new("E-mail", r => r.Email, 26)),
        ("rule", new("Working rule", r => r.Rule is not { } w ? null : w.Mode switch { ShiftMode.Fixed => $"{w.ShiftName} ({w.ShiftCode})", ShiftMode.Auto => $"Automatic: {w.AutoGroup}", _ => "Flexible hours" }, 26)), ("rest", new("Weekly offs", r => r.Rule is null ? null : Words.Rest(r.Rule.Rest), 30)),
        ("face", new("Face enrolled", r => r.HasFace, 14)), ("lastPunch", new("Last punch", r => r.LastPunch, 20)), ("document", new("Next document to end", r => r.NextDocument is { } k ? Words.Documents[k] : null, 22)), ("document", new("Ends on", r => r.NextDocumentUntil)),
        ("state", new("State", r => r.State == EmployeeState.Left ? "Left" : r.BlockedFrom is not null ? "Blocked" : "Active", 12)), ("leftOn", new("Last day", r => r.LeftOn)), ("leftOn", new("Reason", r => r.LeftReason is { } x ? Words.Reasons[x] : null)),
    ];
}
