using FaceMarq.Setup.Api;

namespace FaceMarq.Setup;

/// <summary>Departments, designations, grades, batches and categories.</summary>
internal static class Lists
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/{kind}", async (ListKind kind, Db db) => await db.ListItems.AsNoTracking().Where(l => l.Kind == kind).OrderBy(l => l.Name)
            .Select(l => new ListRow(l.Id, l.Code, l.Name, l.ArchivedAt != null, db.Employees.Count(e => e.State == EmployeeState.Active && (e.DepartmentId == l.Id || e.DesignationId == l.Id || e.GradeId == l.Id || e.BatchId == l.Id || e.CategoryId == l.Id))))
            .ToListAsync()).Needs(Permissions.SetupLists);

        api.MapPost("/{kind}", async (ListKind kind, ListInput input, Db db) =>
        {
            var item = new ListItem { Kind = kind, Code = "", Name = "" };
            await Fill(db, item, input);
            db.ListItems.Add(item);
            await db.SaveChangesAsync();
            return new Created(item.Id);
        }).Needs(Permissions.SetupLists);

        api.MapPut("/{kind}/{id:int}", async (ListKind kind, int id, ListInput input, Db db) =>
        {
            var item = await db.ListItems.FirstOrDefaultAsync(l => l.Id == id && l.Kind == kind) ?? throw Problem.NotFound("entry");
            await Fill(db, item, input);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.SetupLists);
    }

    private static async Task Fill(Db db, ListItem item, ListInput input)
    {
        var (code, name) = ((input.Code ?? "").Trim().ToUpperInvariant(), (input.Name ?? "").Trim());
        if (name.Length is 0 or > 160) throw new Problem("Enter a name.", "name");
        if (code.Length is 0 or > 40) throw new Problem("Enter a short code.", "code");
        if (await db.ListItems.AnyAsync(l => l.Kind == item.Kind && l.Id != item.Id && l.Code == code)) throw new Problem("This code is already used.", "code");
        if (await db.ListItems.AnyAsync(l => l.Kind == item.Kind && l.Id != item.Id && l.Name.ToLower() == name.ToLower())) throw new Problem("This name is already used.", "name");
        (item.Code, item.Name) = (code, name);
        item.ArchivedAt = input.Archived ? item.ArchivedAt ?? DateTimeOffset.UtcNow : null;
    }
}
