using FaceMarq.Setup.Api;

namespace FaceMarq.Setup;

/// <summary>The tree of companies, mills and departments.</summary>
internal static class Units
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", async (Db db) =>
        {
            var people = await db.Employees.Where(e => e.State == EmployeeState.Active).GroupBy(e => e.UnitId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            var terminals = await db.Terminals.Where(t => t.RetiredAt == null).GroupBy(t => t.UnitId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            var shared = await db.UnitTerminals.Where(x => x.Terminal!.RetiredAt == null).GroupBy(x => x.UnitId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            var units = await db.Units.AsNoTracking().Include(u => u.Type).Include(u => u.Contact).Include(u => u.HolidayGroup).OrderBy(u => u.Name).ToListAsync();
            var seen = units.Select(u => u.Id).ToHashSet();
            return units.ConvertAll(u =>
            {
                var above = u.ParentId is { } p && seen.Contains(p);
                return new UnitRow(u.Id, u.Code, u.Name, u.TypeId, u.Type!.Name, above ? u.ParentId : null, u.ContactId, u.Contact?.Name, u.Contact?.Phone, u.Address, u.Latitude, u.Longitude, u.RadiusMetres, u.HolidayGroupId, u.HolidayGroup?.Name, u.ArchivedAt != null,
                    people.GetValueOrDefault(u.Id), terminals.GetValueOrDefault(u.Id), shared.GetValueOrDefault(u.Id), above || u.ParentId is null);
            });
        }).Needs(Permissions.SetupUnits);

        api.MapPost("", async (UnitInput input, Db db, Me me, Rights rights) =>
        {
            await using var t = await db.Database.BeginTransactionAsync();
            await Queue(db);
            var unit = new Unit { Code = "", Name = "" };
            await Below(db, rights, input.ParentId);
            unit.ParentId = input.ParentId;
            await Fill(db, unit, input);
            db.Units.Add(unit);
            await db.SaveChangesAsync();
            await t.CommitAsync();
            return new Created(unit.Id);
        }).Needs(Permissions.SetupUnits);

        // the place in the tree is changed by a move, never by the form
        api.MapPut("/{id:int}", async (int id, UnitInput input, Db db, Me me, Clock clock, Tasks tasks) =>
        {
            var unit = await Load(db, id);
            var calendar = unit.HolidayGroupId;
            await Fill(db, unit, input);
            if (calendar != unit.HolidayGroupId && input.RecalculateFrom > clock.Today) throw new Problem("Choose today or an earlier day.", "recalculateFrom");
            await db.SaveChangesAsync();
            if (calendar == unit.HolidayGroupId || input.RecalculateFrom is not { } from) return Results.NoContent();
            var people = await db.Employees.Where(e => e.UnitId == id && (e.State == EmployeeState.Active || e.LeftOn >= from) || db.EmployeeUnits.Any(u => u.EmployeeId == e.Id && u.UnitId == id)).Select(e => e.Id).ToListAsync();
            if (people.Count > 0)
                await tasks.Start("recalculate", $"Holidays of {unit.Name}", me.UserId, async (services, progress, cancel) =>
                {
                    await services.GetRequiredService<DayKeeper>().Rebuild(people, from, services.GetRequiredService<Clock>().Today, progress, cancel);
                    return $"The new holidays of {unit.Name} count from {from:d MMM yyyy}. Closed months stayed as they were.";
                });
            return Results.NoContent();
        }).Needs(Permissions.SetupUnits);

        api.MapPost("/{id:int}/move/check", async (int id, UnitMove input, Db db, Rights rights) =>
        {
            await Movable(db, rights, id, input.ParentId);
            var parents = await db.Units.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.ParentId); // only names of users are shown, and only those this user may see
            HashSet<int> Up(int? from) { HashSet<int> up = []; for (var at = from; at is { } p && up.Add(p); at = parents.GetValueOrDefault(p)) { } return up; }
            var (before, after) = (Up(parents.GetValueOrDefault(id)), Up(input.ParentId));
            var users = await (await rights.Visible()).AsNoTracking().Include(u => u.Units).Where(u => !u.Role!.IsAdmin && !u.Disabled && u.Units.Any(x => x.WithSubUnits)).ToListAsync();
            bool Sees(User u, HashSet<int> up) => u.Units.Any(x => x.UnitId == id || x.WithSubUnits && up.Contains(x.UnitId));
            return new MoveEffect([.. users.Where(u => !Sees(u, before) && Sees(u, after)).Select(u => u.DisplayName).Order()], [.. users.Where(u => Sees(u, before) && !Sees(u, after)).Select(u => u.DisplayName).Order()]);
        }).Needs(Permissions.SetupUnits);

        api.MapPost("/{id:int}/move", async (int id, UnitMove input, Db db, Rights rights) =>
        {
            await using var t = await db.Database.BeginTransactionAsync();
            await Queue(db);
            var unit = await Movable(db, rights, id, input.ParentId);
            unit.ParentId = input.ParentId;
            await db.SaveChangesAsync();
            await t.CommitAsync();
            return Results.NoContent();
        }).Needs(Permissions.SetupUnits);

        api.MapPost("/{id:int}/archive", async (int id, ArchiveInput input, Db db) =>
        {
            await using var t = await db.Database.BeginTransactionAsync();
            await Queue(db);
            var unit = await Load(db, id);
            if (input.Archived)
            {
                // counted without the filter: people and units this user cannot see are in the way as well
                var people = await db.Employees.IgnoreQueryFilters().CountAsync(e => e.UnitId == id && e.State == EmployeeState.Active);
                var terminals = await db.Terminals.IgnoreQueryFilters().CountAsync(x => x.UnitId == id && x.RetiredAt == null);
                var below = await db.Units.IgnoreQueryFilters().CountAsync(u => u.ParentId == id && u.ArchivedAt == null);
                string[] inUse = [.. new[] { people > 0 ? $"{people} active {(people == 1 ? "person" : "people")}" : "", terminals > 0 ? $"{terminals} {(terminals == 1 ? "terminal" : "terminals")}" : "", below > 0 ? $"{below} {(below == 1 ? "unit" : "units")} below" : "" }.Where(s => s != "")];
                if (inUse.Length > 0) throw new Problem($"{unit.Name} still has {(inUse.Length > 1 ? $"{string.Join(", ", inUse[..^1])} and {inUse[^1]}" : inUse[0])}. Move them first.", status: 409);
                unit.ArchivedAt ??= DateTimeOffset.UtcNow;
            }
            else
            {
                if (unit.ParentId is { } above && await db.Units.IgnoreQueryFilters().AnyAsync(u => u.Id == above && u.ArchivedAt != null)) throw new Problem("The unit above is archived. Bring that one back first, or move this unit.", status: 409);
                unit.ArchivedAt = null;
            }
            await db.SaveChangesAsync();
            await t.CommitAsync();
            return Results.NoContent();
        }).Needs(Permissions.SetupUnits);

        api.MapGet("/template", () => Sheets.Download("units", new[] { ("NM", "North Mill", "Branch", "BWT", "") }, [new Column<(string, string, string, string, string)>("Code", r => r.Item1), new("Name", r => r.Item2, 30), new("Type", r => r.Item3), new("Parent code", r => r.Item4), new("Contact", r => r.Item5, 24)])).Needs(Permissions.SetupUnits);

        // reads the file and says what would happen; with save it happens
        api.MapPost("/import", async (IFormFile file, bool? save, Db db, Rights rights) =>
        {
            await using var stream = file.OpenReadStream();
            var sheet = Sheets.Read(stream);
            if (sheet.Count > 2000) throw new Problem("Please import at most 2,000 units at once.");
            await using var t = await db.Database.BeginTransactionAsync();
            await Queue(db);
            var lines = await Import(db, rights, sheet);
            if (save != true) { await t.RollbackAsync(); return new UnitImport(lines, 0); }
            if (lines.Any(l => l.Problem is not null)) throw new Problem("Some lines still have a problem. Correct the file and choose it again.");
            await db.SaveChangesAsync();
            await t.CommitAsync();
            return new UnitImport(lines, lines.Count);
        }).Needs(Permissions.SetupUnits).DisableAntiforgery();
    }

    /// <summary>Changes of the tree one after the other, so that two moves cannot make a circle.</summary>
    private static Task Queue(Db db) => db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(7004)");

    private static async Task<Unit> Load(Db db, int id) => await db.Units.FirstOrDefaultAsync(u => u.Id == id) ?? throw Problem.NotFound("unit");

    /// <summary>Something new goes only below a unit that this user sees with everything below it. Otherwise they could not see what they made.</summary>
    private static async Task Below(Db db, Rights rights, int? parent)
    {
        var whole = await rights.Whole();
        if (parent is not { } id) { if (whole is not null) throw new Problem("Choose the unit above. Only somebody who sees every unit can put one at the top.", "parentId", 403); return; }
        var above = await db.Units.FirstOrDefaultAsync(u => u.Id == id) ?? throw new Problem("Choose a unit from the list.", "parentId", 404);
        if (above.ArchivedAt is not null) throw new Problem($"{above.Name} is archived.", "parentId");
        if (whole is not null && !whole.Contains(id)) throw new Problem($"You do not see the units below {above.Name}, so you cannot put one there.", "parentId", 403);
    }

    private static async Task<Unit> Movable(Db db, Rights rights, int id, int? parent)
    {
        var unit = await Load(db, id);
        await Below(db, rights, parent);
        if (await rights.Whole() is { } whole && !whole.Contains(id)) throw new Problem("You do not see everything below this unit, so you cannot move it.", status: 403);
        if (parent is { } p && (await UnitTree.Below(db, [id])).Contains(p)) throw new Problem(p == id ? "A unit cannot be below itself." : "This unit is below the one you are moving.", "parentId");
        return unit;
    }

    private static async Task Fill(Db db, Unit unit, UnitInput input)
    {
        var (code, name, address) = ((input.Code ?? "").Trim().ToUpperInvariant(), (input.Name ?? "").Trim(), (input.Address ?? "").Trim());
        if (name.Length is 0 or > 200) throw new Problem("Enter a name.", "name");
        if (code.Length is 0 or > 50) throw new Problem("Enter a short code.", "code");
        // without the filter: a code is unique in the whole company
        if (await db.Units.IgnoreQueryFilters().AnyAsync(u => u.Id != unit.Id && u.Code == code)) throw new Problem("Another unit has this code.", "code", 409);
        if (!await db.UnitTypes.AnyAsync(t => t.Id == input.TypeId)) throw new Problem("Choose a type.", "typeId");
        if (input.ContactId is { } contact && !await db.Contacts.AnyAsync(c => c.Id == contact)) throw new Problem("Choose a contact from the list.", "contactId");
        if (input.HolidayGroupId is { } group && group != unit.HolidayGroupId && !await db.HolidayGroups.AnyAsync(g => g.Id == group && g.ArchivedAt == null)) throw new Problem("Choose a calendar from the list.", "holidayGroupId");
        if (address.Length > 400) throw new Problem("Use at most 400 characters.", "address");
        if (input.Latitude is null != input.Longitude is null) throw new Problem("Enter both numbers of the place, or none.", "place");
        if (input.Latitude is < -90 or > 90 || input.Longitude is < -180 or > 180) throw new Problem("These are not coordinates. They look like 22.5726, 88.3639.", "place");
        if (input.Latitude is not null && input.RadiusMetres is not (>= 20 and <= 20_000)) throw new Problem("Enter 20 to 20,000 metres.", "radiusMetres");
        (unit.Code, unit.Name, unit.TypeId, unit.ContactId, unit.Address, unit.HolidayGroupId) = (code, name, input.TypeId, input.ContactId, address.Length > 0 ? address : null, input.HolidayGroupId);
        (unit.Latitude, unit.Longitude, unit.RadiusMetres) = (input.Latitude, input.Longitude, input.Latitude is null ? null : input.RadiusMetres);
    }

    /// <summary>Known codes are updated, new ones added. A unit above may stand anywhere in the file.</summary>
    private static async Task<List<UnitImportLine>> Import(Db db, Rights rights, List<Dictionary<string, string>> sheet)
    {
        string Get(Dictionary<string, string> row, string head) => row.GetValueOrDefault(head, "").Trim();
        if (!sheet[0].ContainsKey("Code") || !sheet[0].ContainsKey("Name")) throw new Problem("The first line needs the headings Code, Name, Type, Parent code and Contact. Use the template.");
        var types = await db.UnitTypes.ToListAsync();
        var contacts = await db.Contacts.ToListAsync();
        var units = (await db.Units.ToListAsync()).ToDictionary(u => u.Code, StringComparer.OrdinalIgnoreCase);
        var hidden = (await db.Units.IgnoreQueryFilters().Select(u => u.Code).ToListAsync()).Where(c => !units.ContainsKey(c)).ToHashSet(StringComparer.OrdinalIgnoreCase); // only to refuse them
        var whole = await rights.Whole();
        Dictionary<string, Unit> made = new(StringComparer.OrdinalIgnoreCase);
        List<(Unit? Unit, UnitImportLine Line)> list = [];
        for (var i = 0; i < sheet.Count; i++)
        {
            var row = sheet[i];
            var (code, name, type, parent, contact) = (Get(row, "Code").ToUpperInvariant(), Get(row, "Name"), Get(row, "Type"), Get(row, "Parent code"), Get(row, "Contact"));
            var kind = types.Find(t => t.Name.Equals(type, StringComparison.OrdinalIgnoreCase));
            var person = contact == "" ? null : contacts.Find(c => c.Name.Equals(contact, StringComparison.OrdinalIgnoreCase));
            var known = units.GetValueOrDefault(code);
            var wrong = code.Length is 0 or > 50 ? "The code is missing or too long" : name.Length is 0 or > 200 ? "The name is missing or too long" : hidden.Contains(code) ? "Another unit has this code" : made.ContainsKey(code) ? "This code stands in the file twice"
                : kind is null && (known is null || type != "") ? type == "" ? "The type is missing" : $"There is no type \"{type}\"" : contact != "" && person is null ? $"There is no contact \"{contact}\"" : known?.ArchivedAt is not null ? "This unit is archived" : null;
            Unit? unit = null;
            if (wrong is null)
            {
                unit = known ?? new Unit { Code = code, Name = name };
                unit.Name = name;
                if (kind is not null) (unit.TypeId, unit.Type) = (kind.Id, kind);
                if (person is not null) unit.ContactId = person.Id;
                made[code] = unit;
            }
            list.Add((unit, new(i + 2, code, name, kind?.Name ?? known?.Type?.Name, parent == "" ? null : parent, person?.Name, known is not null, wrong)));
        }
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Unit is not { } unit) continue;
            var line = list[i].Line;
            var above = line.Parent is null ? null : made.GetValueOrDefault(line.Parent) ?? units.GetValueOrDefault(line.Parent);
            var wrong = line.Parent is null ? !line.Known && whole is not null ? "The parent code is missing" : null : above is null ? $"There is no unit \"{line.Parent}\"" : above.ArchivedAt is not null ? "The unit above is archived"
                : whole is not null && (above.Id == 0 ? false : !whole.Contains(above.Id)) ? "You do not see the units below the parent" : whole is not null && line.Known && !whole.Contains(unit.Id) && unit.ParentId != above.Id ? "You cannot move this unit" : null;
            if (wrong is null && above is not null) (unit.Parent, unit.ParentId) = (above, above.Id == 0 ? null : above.Id);
            if (wrong is not null) list[i] = (unit, line with { Problem = wrong });
        }
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Unit is not { } unit || list[i].Line.Problem is not null) continue;
            HashSet<Unit> way = [unit];
            Unit? Next(Unit u) => u.Parent ?? (u.ParentId is { } p ? units.Values.FirstOrDefault(x => x.Id == p) : null);
            var at = Next(unit);
            while (at is not null && way.Add(at)) at = Next(at);
            if (at is not null) list[i] = (unit, list[i].Line with { Problem = "The units above form a circle" });
        }
        foreach (var (unit, line) in list) if (unit is { Id: 0 } && line.Problem is null) db.Units.Add(unit);
        return list.ConvertAll(x => x.Line);
    }
}
