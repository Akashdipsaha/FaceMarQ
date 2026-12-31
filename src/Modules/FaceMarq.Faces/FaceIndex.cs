using System.Collections.Concurrent;

namespace FaceMarq.Faces;

/// <summary>
/// Keeps opened vectors in memory, because every punch is compared with all people of the terminal. Who belongs to which face is
/// read from the database each time, so a face that was removed is never used again.
/// </summary>
internal sealed class FaceIndex
{
    private readonly ConcurrentDictionary<int, float[]> _open = [];

    public async Task<IReadOnlyList<KnownFace>> Load(Db db, IQueryable<Face> faces)
    {
        var ids = await faces.AsNoTracking().Where(f => f.Model == Vectors.Model).Select(f => new { f.Id, f.EmployeeId }).ToListAsync();
        var missing = ids.Where(f => !_open.ContainsKey(f.Id)).Select(f => f.Id).ToList();
        foreach (var part in missing.Chunk(1000))
            // the ids come from the query above, which has its limits already
            foreach (var f in await db.Faces.IgnoreQueryFilters().AsNoTracking().Where(f => part.Contains(f.Id)).Select(f => new { f.Id, f.Vector }).ToListAsync()) _open[f.Id] = Vectors.From(f.Vector);
        return [.. ids.Where(f => _open.ContainsKey(f.Id)).Select(f => new KnownFace(f.Id, f.EmployeeId, _open[f.Id]))];
    }

    /// <summary>Everybody's faces, for finding out whether one is known already. Also drops what no longer exists.</summary>
    public async Task<IReadOnlyList<KnownFace>> All(Db db)
    {
        // a face of a unit the user cannot see counts as well; only the fact is told, never the name
        var all = await Load(db, db.Faces.IgnoreQueryFilters());
        var there = all.Select(f => f.Id).ToHashSet();
        foreach (var id in _open.Keys.Where(id => !there.Contains(id))) _open.TryRemove(id, out _);
        return all;
    }
}
