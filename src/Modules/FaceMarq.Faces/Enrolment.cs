using FaceMarq.Faces.Api;

namespace FaceMarq.Faces;

/// <summary>Who has a face stored, taking new ones, and the permission of the person.</summary>
internal static class Enrolment
{
    private const int MostFaces = 5, LargestPhoto = 400 * 1024;
    /// <summary>Pictures of one person taken one after the other are always more alike than this.</summary>
    private const float SamePerson = 0.36f;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/consent-text", () => Consents.Texts).Needs(Permissions.FacesManage);

        api.MapGet("/summary", async (int[]? unit, Db db, Clock clock) =>
        {
            var people = await Working(db, clock, unit);
            var (all, enrolled, onWall, withdrawn) = (await people.CountAsync(), await InState(db, people, FaceState.Enrolled).CountAsync(), await InState(db, people, FaceState.OnWall).CountAsync(), await InState(db, people, FaceState.Withdrawn).CountAsync());
            return new FaceSummary(all, enrolled, all - enrolled - onWall - withdrawn, onWall, withdrawn);
        }).Needs(Permissions.FacesManage);

        api.MapGet("/people", async (FaceState? state, string? q, int[]? unit, int? page, Db db, Clock clock) =>
        {
            var people = Find(await Working(db, clock, unit), q);
            if (state is { } s) people = InState(db, people, s);
            var rows = await people.OrderBy(e => e.Name).ThenBy(e => e.Id).Skip(Math.Max(0, page ?? 0) * 50).Take(50).Select(e => new
            {
                e.Id, e.Name, e.EmpNo, Unit = e.Unit!.Name, Department = e.Department!.Name, e.PhotoId,
                Faces = db.Faces.Count(f => f.EmployeeId == e.Id), Last = db.Faces.Where(f => f.EmployeeId == e.Id).OrderByDescending(f => f.Id).Select(f => new { f.CreatedAt, f.Source }).FirstOrDefault(),
                OnWall = db.DeviceTemplates.Any(d => d.EmployeeId == e.Id) || db.TerminalPeople.Any(p => p.EmployeeId == e.Id && p.HasFace),
                Withdrawn = db.Consents.Any(c => c.EmployeeId == e.Id) && !db.Consents.Any(c => c.EmployeeId == e.Id && c.WithdrawnAt == null),
            }).ToListAsync();
            return new Page<FacePersonRow>([.. rows.Select(r => new FacePersonRow(r.Id, r.Name, r.EmpNo, r.Unit, r.Department, r.PhotoId,
                r.Faces > 0 ? FaceState.Enrolled : r.Withdrawn ? FaceState.Withdrawn : r.OnWall ? FaceState.OnWall : FaceState.Missing, r.Faces, r.Last?.CreatedAt, r.Last?.Source))], await people.CountAsync());
        }).Needs(Permissions.FacesManage);

        api.MapGet("/people/{id:int}", async (int id, Db db) =>
        {
            var e = await db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw Problem.NotFound("person");
            var faces = await db.Faces.AsNoTracking().Where(f => f.EmployeeId == id).OrderBy(f => f.Id).Select(f => new { f.Id, f.PhotoId, f.Quality, f.Source, f.CreatedAt, f.CreatedById, f.Model }).ToListAsync();
            var consent = await db.Consents.AsNoTracking().Where(c => c.EmployeeId == id).OrderBy(c => c.WithdrawnAt != null).ThenByDescending(c => c.Id).FirstOrDefaultAsync();
            var users = faces.Select(f => f.CreatedById).Append(consent?.RecordedById).OfType<int>().Distinct().ToList();
            var names = await db.Users.AsNoTracking().Where(u => users.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
            string? Who(int? user) => user is { } u ? names.GetValueOrDefault(u) : null;
            return new PersonFaces(e.Id, e.Name, e.EmpNo, e.State == EmployeeState.Active, e.PhotoId is not null,
                new ConsentState(consent is { WithdrawnAt: null }, consent?.Version, consent?.Language, consent?.GivenAt, consent?.WithdrawnAt, Who(consent?.RecordedById)),
                [.. faces.Select(f => new StoredFace(f.Id, f.PhotoId, f.Quality, f.Source, f.CreatedAt, Who(f.CreatedById), f.Model == Vectors.Model))],
                await db.TerminalPeople.CountAsync(p => p.EmployeeId == id && p.HasFace));
        }).Needs(Permissions.PeopleView, Permissions.FacesManage);

        api.MapPost("/people/{id:int}/consent", async (int id, ConsentInput x, Db db, Me me, Clock clock, Alerts alerts) =>
        {
            var e = await Person(db, id);
            if (!Consents.Knows(x.Language)) throw new Problem("Choose the language in which the text was read.", "language");
            if (await Given(db, id)) return Results.NoContent();
            db.Consents.Add(new Consent { EmployeeId = id, Version = Consents.Version, Language = x.Language!, GivenAt = clock.Utc, RecordedById = me.UserId });
            db.Audit("Gave consent", "Employee", Title(e), id, new { x.Language, Consents.Version });
            await db.SaveChangesAsync();
            await alerts.Resolve($"consent:{id}");
            return Results.NoContent();
        }).Needs(Permissions.FacesManage);

        api.MapDelete("/people/{id:int}/consent", async (int id, Db db, Clock clock, Files files) =>
        {
            var e = await Person(db, id, working: false);
            await using var t = await db.Database.BeginTransactionAsync();
            foreach (var c in await db.Consents.Where(c => c.EmployeeId == id && c.WithdrawnAt == null).ToListAsync()) c.WithdrawnAt = clock.Utc;
            var pictures = Drop(db, e, await db.Faces.Where(f => f.EmployeeId == id).ToListAsync());
            db.DeviceTemplates.RemoveRange(await db.DeviceTemplates.Where(f => f.EmployeeId == id).ToListAsync());
            await TakeOffTerminals(db, e, clock);
            db.Audit("Withdrew consent", "Employee", Title(e), id);
            await db.SaveChangesAsync();
            await files.Remove(db, pictures);
            await t.CommitAsync();
            return Results.NoContent();
        }).Needs(Permissions.FacesManage);

        // does this face belong to somebody else already?
        api.MapPost("/people/{id:int}/same", async (int id, FaceVectors x, Db db, Me me, FaceIndex index, Settings settings) =>
        {
            await Person(db, id);
            return await Same(db, me, index, settings, id, Read(x.Vectors));
        }).Needs(Permissions.FacesManage);

        api.MapPost("/people/{id:int}", async (int id, StoreFaces x, Db db, Me me, FaceIndex index, Settings settings, Files files, Clock clock) =>
        {
            var e = await Person(db, id);
            if (!await Given(db, id)) throw new Problem("Ask the person for their permission first.", "consent", 409);
            if (x.Faces is not { Count: > 0 and <= MostFaces }) throw new Problem($"Take one to {MostFaces} pictures.", "faces");
            var vectors = Read(x.Faces.Select(f => f.Vector));
            if (vectors.Any(v => Vectors.Alike(v, vectors[0]) < SamePerson)) throw new Problem("These pictures do not show the same person. Take them again.", "faces");
            var photos = x.Faces.Select(f => Picture(f.Photo)).ToList();
            var same = await Same(db, me, index, settings, id, vectors);
            if (same.Count > 0 && !x.AlthoughSame) throw new Problem("This face already belongs to somebody else.", "same", 409);

            await using var t = await db.Database.BeginTransactionAsync();
            // new pictures take the place of the old ones, so that an outdated face cannot open the way for somebody else
            var old = Drop(db, e, await db.Faces.Where(f => f.EmployeeId == id).ToListAsync());
            for (var i = 0; i < vectors.Count; i++)
            {
                var photo = await files.Add(db, photos[i], Files.PictureType(photos[i]), "face", id);
                db.Faces.Add(new Face { EmployeeId = id, Model = Vectors.Model, Vector = Vectors.Bytes(vectors[i]), Quality = Math.Clamp(x.Faces[i].Quality, 0, 1), PhotoId = photo, Source = x.FromCamera ? "Camera" : "Photo", CreatedAt = clock.Utc, CreatedById = me.UserId });
                if (i == 0 && x.AsPhoto && e.PhotoId is null) e.PhotoId = photo;
            }
            db.Audit("Stored face", "Employee", Title(e), id, new { Pictures = vectors.Count, Same = same.Count > 0 ? same.Select(s => s.EmpNo ?? "another unit") : null });
            await db.SaveChangesAsync();
            await files.Remove(db, old);
            await t.CommitAsync();
            return Results.NoContent();
        }).Needs(Permissions.FacesManage);

        api.MapDelete("/people/{id:int}/{face:int}", async (int id, int face, Db db, Files files) =>
        {
            var e = await Person(db, id, working: false);
            var gone = await db.Faces.Where(f => f.EmployeeId == id && f.Id == face).ToListAsync();
            if (gone.Count == 0) throw Problem.NotFound("picture");
            await using var t = await db.Database.BeginTransactionAsync();
            var pictures = Drop(db, e, gone);
            db.Audit("Removed face", "Employee", Title(e), id);
            await db.SaveChangesAsync();
            await files.Remove(db, pictures);
            await t.CommitAsync();
            return Results.NoContent();
        }).Needs(Permissions.FacesManage);
    }

    private static string Title(Employee e) => $"{e.EmpNo} · {e.Name}";

    /// <summary>People who can be enrolled. A unit stands for those below it as well.</summary>
    private static async Task<IQueryable<Employee>> Working(Db db, Clock clock, int[]? units)
    {
        var today = clock.Today;
        var q = db.Employees.AsNoTracking().Where(e => e.State == EmployeeState.Active && (e.LeftOn == null || e.LeftOn >= today));
        if (units is not { Length: > 0 }) return q;
        var all = await UnitTree.Below(db, units);
        return q.Where(e => all.Contains(e.UnitId));
    }

    private static IQueryable<Employee> Find(IQueryable<Employee> people, string? text)
    {
        if ((text ?? "").Trim() is not { Length: > 0 } t) return people;
        var like = $"%{t.Replace("\\", "").Replace("%", "").Replace("_", "\\_")}%";
        return people.Where(e => EF.Functions.ILike(e.Name, like) || EF.Functions.ILike(e.EmpNo, like) || e.DeviceNo.ToString() == t);
    }

    /// <summary>Every person is in exactly one of these states.</summary>
    private static IQueryable<Employee> InState(Db db, IQueryable<Employee> people, FaceState state)
    {
        if (state == FaceState.Enrolled) return people.Where(e => db.Faces.Any(f => f.EmployeeId == e.Id));
        people = people.Where(e => !db.Faces.Any(f => f.EmployeeId == e.Id));
        if (state == FaceState.Withdrawn) return people.Where(e => db.Consents.Any(c => c.EmployeeId == e.Id) && !db.Consents.Any(c => c.EmployeeId == e.Id && c.WithdrawnAt == null));
        people = people.Where(e => !db.Consents.Any(c => c.EmployeeId == e.Id) || db.Consents.Any(c => c.EmployeeId == e.Id && c.WithdrawnAt == null));
        return state == FaceState.OnWall ? people.Where(e => db.DeviceTemplates.Any(d => d.EmployeeId == e.Id) || db.TerminalPeople.Any(p => p.EmployeeId == e.Id && p.HasFace))
            : people.Where(e => !db.DeviceTemplates.Any(d => d.EmployeeId == e.Id) && !db.TerminalPeople.Any(p => p.EmployeeId == e.Id && p.HasFace));
    }

    private static async Task<Employee> Person(Db db, int id, bool working = true)
    {
        var e = await db.Employees.FirstOrDefaultAsync(x => x.Id == id) ?? throw Problem.NotFound("person");
        return working && e.State != EmployeeState.Active ? throw new Problem("This person no longer works here, so no face can be stored.", status: 409) : e;
    }

    private static Task<bool> Given(Db db, int id) => db.Consents.AnyAsync(c => c.EmployeeId == id && c.WithdrawnAt == null);

    private static List<float[]> Read(IEnumerable<string>? vectors)
    {
        List<float[]> list = [.. (vectors ?? []).Take(MostFaces + 1).Select(v => Vectors.Read(v) ?? throw new Problem("The pictures could not be read. Load the page again and repeat them.", "faces"))];
        return list.Count is 0 or > MostFaces ? throw new Problem($"Take one to {MostFaces} pictures.", "faces") : list;
    }

    private static byte[] Picture(string? base64)
    {
        if (base64 is null || base64.Length > LargestPhoto * 4 / 3 || !System.Buffers.Text.Base64.IsValid(base64)) throw new Problem("One of the pictures is too large or damaged. Take them again.", "faces");
        var bytes = Convert.FromBase64String(base64);
        Files.PictureType(bytes);
        return bytes;
    }

    private static async Task<IReadOnlyList<SameFace>> Same(Db db, Me me, FaceIndex index, Settings settings, int id, List<float[]> vectors)
    {
        var match = (float)settings.Decimal("faces.match");
        var others = (await index.All(db)).Where(f => f.EmployeeId != id).ToList();
        var hits = vectors.SelectMany(v => Matching.Rank(v, others).TakeWhile(h => h.Score >= match)).GroupBy(h => h.EmployeeId).Select(g => new Hit(g.Key, g.Max(h => h.Score))).OrderByDescending(h => h.Score).Take(3).ToList();
        var ids = hits.Select(h => h.EmployeeId).ToList();
        // names only of people the user may see
        var known = await db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).Select(e => new { e.Id, e.Name, e.EmpNo, Unit = e.Unit!.Name, e.PhotoId }).ToDictionaryAsync(e => e.Id);
        return [.. hits.Select(h => known.GetValueOrDefault(h.EmployeeId) is { } k ? new SameFace(k.Id, k.Name, k.EmpNo, k.Unit, k.PhotoId, h.Score) : new SameFace(null, null, null, null, null, h.Score))];
    }

    /// <summary>Takes faces out and says which picture files can go. The profile photo stays.</summary>
    private static List<Guid> Drop(Db db, Employee e, List<Face> faces)
    {
        db.Faces.RemoveRange(faces);
        return [.. faces.Select(f => f.PhotoId).OfType<Guid>().Where(p => p != e.PhotoId)];
    }

    /// <summary>Wall terminals remove the person the next time they call in.</summary>
    private static async Task TakeOffTerminals(Db db, Employee e, Clock clock)
    {
        if (e.DeviceNo is not { } number) return;
        // a terminal of another unit that still knows the face has to forget it as well
        foreach (var on in await db.TerminalPeople.IgnoreQueryFilters().Where(p => p.EmployeeId == e.Id && p.State != OnTerminal.Removing && p.Terminal!.Family != TerminalFamily.Kiosk && p.Terminal.RetiredAt == null).ToListAsync())
        {
            await db.TerminalJobs.IgnoreQueryFilters().Where(j => j.EmployeeId == e.Id && j.TerminalId == on.TerminalId && j.State == JobState.Waiting && (j.Kind == JobKind.SendFace || j.Kind == JobKind.SendPerson || j.Kind == JobKind.FetchFace))
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.State, JobState.Cancelled).SetProperty(j => j.FinishedAt, clock.Utc));
            (on.State, on.UpdatedAt) = (OnTerminal.Removing, clock.Utc);
            db.TerminalJobs.Add(new TerminalJob { TerminalId = on.TerminalId, Kind = JobKind.RemovePerson, EmployeeId = e.Id, DeviceNo = number, CreatedAt = clock.Utc, CreatedById = db.Actor.UserId });
        }
    }
}
