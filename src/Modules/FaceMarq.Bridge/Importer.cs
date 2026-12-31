namespace FaceMarq.Bridge;

/// <summary>
/// Copies the old system's data into FaceMarQ, in steps that can be repeated: masters, people, faces, punches, days, users.
/// The files named Importer.*.cs each hold one step.
/// </summary>
internal sealed partial class Importer(Db db, Settings settings, Clock clock, DayKeeper days, Files files)
{
    private readonly Links _links = new(db);
    private IOldSource _old = null!;
    private Report _report = null!;
    private CancellationToken _cancel;
    private Action<int, int> _progress = (_, _) => { };

    /// <summary>People whose days have to be worked out again, because something about them changed.</summary>
    public HashSet<int> Touched { get; } = [];

    public async Task Start(IOldSource old, Report report, CancellationToken cancel, Action<int, int>? progress = null)
    {
        (_old, _report, _cancel, _progress) = (old, report, cancel, progress ?? _progress);
        db.Actor = new Actor(db.Actor.UserId, "Import of old records");
        await _links.Load();
    }

    private async Task Together(Func<Task> work)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(_cancel);
        await work();
        await _links.Save(_cancel);
        await transaction.CommitAsync(_cancel);
        db.ChangeTracker.Clear();
    }

    /// <summary>Brings one kind of record up to date.</summary>
    /// <param name="match">Finds a record that is already here without a link, by its code or name.</param>
    /// <param name="shared">Several old records may become the same new one.</param>
    private async Task Sync<TOld, T>(string kind, string label, IReadOnlyList<TOld> rows, Func<TOld, object> key, Func<TOld, string> title, IQueryable<T> here, Func<T, int> id,
        Func<TOld, T, bool> match, Func<TOld, T> make, Action<T, TOld> fill, Dictionary<string, T> into, bool shared = false) where T : class where TOld : class
    {
        var all = await here.ToListAsync(_cancel);
        var byId = all.ToDictionary(id);
        var linked = rows.Select(r => _links.Of(kind, key(r))).Where(l => l is not null && byId.ContainsKey(l.Value)).Select(l => byId[l!.Value]).ToHashSet();
        List<(string Old, T Item, long Print)> fresh = [];
        HashSet<T> used = [];
        foreach (var row in rows)
        {
            var old = key(row).ToString()!;
            var print = Mapping.Print(row);
            T? item = null;
            if (_links.Of(kind, old) is { } known)
            {
                if (!byId.TryGetValue(known, out item))
                {
                    _report.Count(label, read: 1, left: 1);
                    _report.Note("deleted", "Deleted in FaceMarQ", "These records were imported before and then deleted here. They were not brought back.", false, $"{label}: {title(row)}");
                    continue;
                }
                if (_links.IsSame(kind, old, print)) { into[old] = item; _report.Count(label, read: 1, same: 1); continue; }
                _report.Count(label, read: 1, changed: 1);
            }
            else if ((item = all.FirstOrDefault(x => match(row, x) && (shared || !linked.Contains(x) && !used.Contains(x)))) is not null) _report.Count(label, read: 1, same: 1);
            else
            {
                db.Add(item = make(row));
                all.Add(item);
                _report.Count(label, read: 1, added: 1);
            }
            into[old] = item;
            if (used.Add(item)) fill(item, row);
            fresh.Add((old, item, print));
        }
        await db.SaveChangesAsync(_cancel);
        foreach (var (old, item, print) in fresh) { _links.Set(kind, old, id(item)); _links.Print(kind, old, print); }
    }

    public bool Knows(long oldPerson) => _links.Of("person", oldPerson) is not null;
    public long LastAction => _links.OfKind("correction").Select(l => long.Parse(l.Old, System.Globalization.CultureInfo.InvariantCulture)).DefaultIfEmpty().Max();
    public Task<List<OldPunch>> Fetch(IReadOnlyCollection<Guid> ids) => _old.Lookup(OldQuery.PunchesByKey, ids, Guid.Empty, ReadPunch, _cancel);

    /// <summary>When each terminal last spoke to the old system. Terminals that already speak to FaceMarQ know better themselves.</summary>
    public async Task<Dictionary<int, DateTimeOffset>> Contact()
    {
        Dictionary<int, DateTimeOffset> seen = [];
        foreach (var (old, last) in await _old.Read(OldQuery.Terminals, r => (r.Int("ID")!.Value, r.Time("LastSync")), _cancel))
        {
            if (_links.Of("terminal", old) is not { } id || last is not { } time) continue;
            var moment = Moment(time);
            if (await db.Terminals.Where(t => t.Id == id && t.RetiredAt == null && (t.LastSeen == null || t.LastSeen <= moment)).ExecuteUpdateAsync(s => s.SetProperty(t => t.LastSeen, moment), _cancel) > 0) seen[id] = moment;
        }
        return seen;
    }

    private static bool Like(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
    private static string? CutOrNull(string? text, int length) => text is null ? null : Cut(text, length);
    private static DateTimeOffset Moment(DateTime utc) => new(DateTime.SpecifyKind(utc, DateTimeKind.Unspecified), TimeSpan.Zero);
}
