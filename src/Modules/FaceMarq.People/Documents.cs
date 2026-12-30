using FaceMarq.People.Api;

namespace FaceMarq.People;

/// <summary>Papers that run out: medical checks, police verification, trainings, contracts.</summary>
internal static class Documents
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/{id:int}/documents", async (int id, Db db, PeopleWork work) =>
        {
            await work.One(id);
            var rows = await db.EmployeeDocuments.AsNoTracking().Where(d => d.EmployeeId == id).OrderByDescending(d => d.ValidUntil).ToListAsync();
            return rows.Select(d => new DocumentRow(d.Id, d.Kind, d.Number, d.ValidFrom, d.ValidUntil, d.Note, rows.Any(o => o.Kind == d.Kind && o.ValidUntil > d.ValidUntil))).ToList();
        }).Needs(Permissions.PeopleView);

        api.MapPost("/{id:int}/documents", async (int id, DocumentInput x, Db db, PeopleWork work) =>
        {
            await work.One(id);
            var d = new EmployeeDocument { EmployeeId = id };
            Fill(d, x);
            db.EmployeeDocuments.Add(d);
            await db.SaveChangesAsync();
            return new Created(d.Id);
        }).Needs(Permissions.PeopleEdit);

        api.MapPut("/{id:int}/documents/{doc:int}", async (int id, int doc, DocumentInput x, Db db) =>
        {
            Fill(await One(db, id, doc), x);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.PeopleEdit);

        api.MapDelete("/{id:int}/documents/{doc:int}", async (int id, int doc, Db db) =>
        {
            db.EmployeeDocuments.Remove(await One(db, id, doc));
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.PeopleEdit);
    }

    private static async Task<EmployeeDocument> One(Db db, int id, int doc) => await db.EmployeeDocuments.FirstOrDefaultAsync(d => d.Id == doc && d.EmployeeId == id) ?? throw Problem.NotFound("document");

    private static void Fill(EmployeeDocument d, DocumentInput x)
    {
        var until = x.ValidUntil ?? throw new Problem("Choose the last day it is valid.", "validUntil");
        if (x.ValidFrom > until) throw new Problem("This is after the last day.", "validFrom");
        if (until.Year is < 1990 or > 2100) throw new Problem("Check the year.", "validUntil");
        (d.Kind, d.Number, d.ValidFrom, d.ValidUntil, d.Note) = (x.Kind, Clean.Text(x.Number, 80, "number"), x.ValidFrom, until, Clean.Text(x.Note, 300, "note"));
    }
}
