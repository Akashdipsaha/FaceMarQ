using System.Net.Mail;
using FaceMarq.Setup.Api;

namespace FaceMarq.Setup;

/// <summary>Levels a unit can have, and the people to call when something is wrong.</summary>
internal static class UnitParts
{
    public static void Map(RouteGroupBuilder api)
    {
        // counted over all units: a type or contact that is used where this user cannot see is in use nevertheless
        api.MapGet("/unit-types", async (Db db) => await db.UnitTypes.AsNoTracking().OrderBy(t => t.Id).Select(t => new UnitTypeRow(t.Id, t.Name, t.ParentId, db.Units.IgnoreQueryFilters().Count(u => u.TypeId == t.Id))).ToListAsync()).Needs(Permissions.SetupUnits);

        api.MapPost("/unit-types", async (UnitTypeInput input, Db db) =>
        {
            var type = new UnitType { Name = "" };
            await Fill(db, type, input);
            db.UnitTypes.Add(type);
            await db.SaveChangesAsync();
            return new Created(type.Id);
        }).Needs(Permissions.SetupUnits);

        api.MapPut("/unit-types/{id:int}", async (int id, UnitTypeInput input, Db db) =>
        {
            await Fill(db, await db.UnitTypes.FirstOrDefaultAsync(t => t.Id == id) ?? throw Problem.NotFound("type"), input);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.SetupUnits);

        api.MapDelete("/unit-types/{id:int}", async (int id, Db db) =>
        {
            var type = await db.UnitTypes.FirstOrDefaultAsync(t => t.Id == id) ?? throw Problem.NotFound("type");
            if (await db.Units.IgnoreQueryFilters().AnyAsync(u => u.TypeId == id)) throw new Problem("Units still have this type. Give them another one first.", status: 409);
            if (await db.UnitTypes.AnyAsync(t => t.ParentId == id)) throw new Problem("Another type belongs below this one. Change that first.", status: 409);
            db.UnitTypes.Remove(type);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.SetupUnits);

        api.MapGet("/contacts", async (Db db) => await db.Contacts.AsNoTracking().OrderBy(c => c.Name).Select(c => new ContactRow(c.Id, c.Name, c.Phone, c.Email, c.SecondEmail, db.Units.IgnoreQueryFilters().Count(u => u.ContactId == c.Id && u.ArchivedAt == null), db.Terminals.IgnoreQueryFilters().Count(t => t.ContactId == c.Id && t.RetiredAt == null))).ToListAsync())
            .Needs(Permissions.SetupUnits, Permissions.TerminalsManage);

        api.MapPost("/contacts", async (ContactInput input, Db db) =>
        {
            var contact = new Contact { Name = "" };
            Fill(contact, input);
            db.Contacts.Add(contact);
            await db.SaveChangesAsync();
            return new Created(contact.Id);
        }).Needs(Permissions.SetupUnits);

        api.MapPut("/contacts/{id:int}", async (int id, ContactInput input, Db db) =>
        {
            Fill(await db.Contacts.FirstOrDefaultAsync(c => c.Id == id) ?? throw Problem.NotFound("contact"), input);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.SetupUnits);

        api.MapDelete("/contacts/{id:int}", async (int id, Db db) =>
        {
            var contact = await db.Contacts.FirstOrDefaultAsync(c => c.Id == id) ?? throw Problem.NotFound("contact");
            if (await db.Units.IgnoreQueryFilters().AnyAsync(u => u.ContactId == id) || await db.Terminals.IgnoreQueryFilters().AnyAsync(t => t.ContactId == id)) throw new Problem($"{contact.Name} is still the contact of a unit or terminal. Choose somebody else there first.", status: 409);
            db.Contacts.Remove(contact);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.SetupUnits);
    }

    private static async Task Fill(Db db, UnitType type, UnitTypeInput input)
    {
        var name = (input.Name ?? "").Trim();
        if (name.Length is 0 or > 60) throw new Problem("Enter a name of up to 60 characters.", "name");
        if (await db.UnitTypes.AnyAsync(t => t.Id != type.Id && t.Name.ToLower() == name.ToLower())) throw new Problem("This type is already there.", "name", 409);
        var parents = await db.UnitTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.ParentId);
        for (var at = input.ParentId; at is { } p; at = parents[p])
        {
            if (p == type.Id) throw new Problem("A type cannot belong below itself.", "parentId");
            if (!parents.ContainsKey(p)) throw new Problem("Choose a type from the list.", "parentId");
        }
        (type.Name, type.ParentId) = (name, input.ParentId);
    }

    private static void Fill(Contact contact, ContactInput input)
    {
        string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var (name, phone, email, second) = (Clean(input.Name), Clean(input.Phone), Clean(input.Email), Clean(input.SecondEmail));
        if (name is null or { Length: > 120 }) throw new Problem("Enter a name.", "name");
        if (phone is not null && (phone.Length > 30 || phone.Count(char.IsDigit) < 6 || phone.Any(c => !char.IsDigit(c) && c is not ('+' or ' ' or '-' or '(' or ')')))) throw new Problem("This is not a phone number.", "phone");
        if (email is not null && !Mail(email)) throw new Problem("This is not an e-mail address.", "email");
        if (second is not null && !Mail(second)) throw new Problem("This is not an e-mail address.", "secondEmail");
        if (phone is null && email is null) throw new Problem("Enter a phone number or an e-mail address.", "phone");
        (contact.Name, contact.Phone, contact.Email, contact.SecondEmail) = (name, phone, email, second);
    }

    public static bool Mail(string text) => text.Length <= 160 && MailAddress.TryCreate(text, out var a) && a.Address == text && a.Host.Contains('.');
}
