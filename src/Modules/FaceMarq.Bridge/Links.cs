using Npgsql;

namespace FaceMarq.Bridge;

/// <summary>
/// Remembers which record here came from which one there, and what that one looked like. A record is written again only when it
/// changed in the old system, so work done in FaceMarq is not undone by the next import.
/// </summary>
internal sealed class Links(Db db)
{
    private const string Prints = "print.";
    private Dictionary<(string Kind, string Old), long> _all = [];
    private readonly Dictionary<(string Kind, string Old), long> _new = [];

    public async Task Load() => _all = await db.OldLinks.AsNoTracking().ToDictionaryAsync(l => (l.Kind, l.OldId), l => l.NewId);

    public int? Of(string kind, object? old) => old is not null && _all.TryGetValue((kind, old.ToString()!), out var id) ? (int)id : null;
    public bool IsSame(string kind, object old, long print) => _all.TryGetValue((Prints + kind, old.ToString()!), out var p) && p == print;
    public IEnumerable<(string Old, int New)> OfKind(string kind) => _all.Where(l => l.Key.Kind == kind).Select(l => (l.Key.Old, (int)l.Value));

    public void Set(string kind, object old, int id) => _new[(kind, old.ToString()!)] = _all[(kind, old.ToString()!)] = id;
    public void Print(string kind, object old, long print) => _new[(Prints + kind, old.ToString()!)] = _all[(Prints + kind, old.ToString()!)] = print;

    /// <summary>Writes what is new, inside the transaction of the records it belongs to.</summary>
    public async Task Save(CancellationToken cancel)
    {
        if (_new.Count == 0) return;
        var rows = _new.ToArray();
        await db.Database.ExecuteSqlRawAsync("insert into old_links (kind, old_id, new_id) select * from unnest(@k, @o, @n) on conflict (kind, old_id) do update set new_id = excluded.new_id",
            [new NpgsqlParameter("k", rows.Select(r => r.Key.Kind).ToArray()), new NpgsqlParameter("o", rows.Select(r => r.Key.Old).ToArray()), new NpgsqlParameter("n", rows.Select(r => r.Value).ToArray())], cancel);
        _new.Clear();
    }
}
