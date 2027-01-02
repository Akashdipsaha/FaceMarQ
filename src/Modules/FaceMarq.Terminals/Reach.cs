namespace FaceMarq.Terminals;

/// <summary>Someone a terminal should know.</summary>
/// <param name="FaceFrom">When the face that could be sent was taken. Null: there is none for this kind of terminal.</param>
/// <param name="FaceBarred">The person withdrew the permission to use their face.</param>
public sealed record Want(int EmployeeId, DateTimeOffset? FaceFrom, bool FaceBarred = false, int? FaceSource = null);
/// <summary>Someone a terminal has, as far as we know.</summary>
public sealed record Has(int EmployeeId, OnTerminal State, bool HasFace, DateTimeOffset UpdatedAt);

/// <param name="Ask">Removing waits until somebody confirms it.</param>
/// <param name="Extras">Everybody who has to go, also those already under way.</param>
public sealed record Difference(IReadOnlyList<int> SendFace, IReadOnlyList<int> SendName, IReadOnlyList<int> Remove, bool Ask, int Extras)
{
    public const int MostRemovals = 20;
    public static readonly TimeSpan Settling = TimeSpan.FromHours(24);

    /// <param name="busy">People with a job that is waiting, or one that failed a short while ago.</param>
    /// <param name="fresh">Newly connected: the lists may still be wrong, so nobody goes without a question.</param>
    public static Difference Between(IReadOnlyCollection<Want> wanted, IReadOnlyCollection<Has> has, IReadOnlySet<int> busy, bool fresh, int terminalId = 0)
    {
        var there = has.ToDictionary(h => h.EmployeeId);
        List<int> face = [], name = [], remove = [];
        foreach (var w in wanted)
        {
            var h = there.GetValueOrDefault(w.EmployeeId);
            if (w.FaceBarred && h is { HasFace: true }) { remove.Add(w.EmployeeId); continue; }
            if (busy.Contains(w.EmployeeId)) continue;
            var ready = w.FaceFrom is not null && !w.FaceBarred;
            if (h is null || h.State != OnTerminal.Present) (ready ? face : name).Add(w.EmployeeId);
            else if (ready && (!h.HasFace || w.FaceFrom > h.UpdatedAt && w.FaceSource != terminalId)) face.Add(w.EmployeeId);
        }
        var needed = wanted.Select(w => w.EmployeeId).ToHashSet();
        remove.AddRange(has.Where(h => !needed.Contains(h.EmployeeId)).Select(h => h.EmployeeId));
        List<int> next = [.. remove.Where(id => !busy.Contains(id))];
        // the size counts everybody who has to go, also those already under way
        return new(face, name, next, next.Count > 0 && (fresh || remove.Count > MostRemovals), remove.Count);
    }
}

/// <summary>
/// Works out who punches where: people of the terminal's unit, of units that use it as well, and of units that share faces with it.
/// Somebody may punch at any number of terminals, so whoever works here and is on a terminal already stays there, whatever their unit.
/// </summary>
public sealed class Reach
{
    public sealed record Site(int Id, int UnitId, TerminalFamily Family, IReadOnlySet<int> Units);
    public sealed record Person(int Id, int UnitId);

    public required IReadOnlyDictionary<int, Site> Sites { get; init; }
    private ILookup<int, Person> _people = null!;
    private Dictionary<int, Person> _byId = null!;
    private Dictionary<(int, TerminalFamily), (DateTimeOffset At, int? Terminal)> _faces = null!;
    private HashSet<int> _barred = null!;

    /// <summary>The structure is read without unit limits, the people only as far as the user may see them.</summary>
    public static async Task<Reach> Load(Db db, DateOnly today, int[]? only = null)
    {
        // a unit HR must get the right answer for their own people on a terminal of another unit
        var terminals = await db.Terminals.IgnoreQueryFilters().AsNoTracking().Where(t => t.RetiredAt == null && (only == null || only.Contains(t.Id))).Select(t => new { t.Id, t.UnitId, t.Family }).ToListAsync();
        var also = (await db.UnitTerminals.AsNoTracking().Select(u => new { u.UnitId, u.TerminalId }).ToListAsync()).ToLookup(u => u.TerminalId, u => u.UnitId);
        var groups = await db.SharingGroups.IgnoreQueryFilters().AsNoTracking().Select(g => g.Units.Select(u => u.Id).ToList()).ToListAsync();
        var people = await Allowed(db.Employees.AsNoTracking(), today).Select(e => new Person(e.Id, e.UnitId)).ToListAsync();
        var templates = await db.DeviceTemplates.AsNoTracking().OrderBy(t => t.CreatedAt).Select(t => new { t.EmployeeId, t.Family, t.TerminalId, t.CreatedAt }).ToListAsync();
        Dictionary<(int, TerminalFamily), (DateTimeOffset, int?)> faces = [];
        foreach (var t in templates) faces[(t.EmployeeId, t.Family)] = (t.CreatedAt, t.TerminalId);
        // JSON terminals learn a face from an ordinary picture
        foreach (var p in await Pictures(db.Employees, db).ToListAsync()) faces.TryAdd((p.EmployeeId, TerminalFamily.Vf), (p.At, null));
        // FaceMarQ's own terminals compare with the faces stored here
        foreach (var id in await db.Faces.AsNoTracking().Select(f => f.EmployeeId).Distinct().ToListAsync()) faces[(id, TerminalFamily.Kiosk)] = (DateTimeOffset.MinValue, null);
        var consents = await db.Consents.AsNoTracking().Select(c => new { c.EmployeeId, Given = c.WithdrawnAt == null }).ToListAsync();
        return new Reach
        {
            Sites = terminals.ToDictionary(t => t.Id, t => new Site(t.Id, t.UnitId, t.Family, new HashSet<int>([t.UnitId, .. also[t.Id], .. groups.Where(g => g.Contains(t.UnitId)).SelectMany(g => g)]))),
            _people = people.ToLookup(p => p.UnitId), _byId = people.ToDictionary(p => p.Id), _faces = faces, _barred = [.. consents.GroupBy(c => c.EmployeeId).Where(g => !g.Any(c => c.Given)).Select(g => g.Key)],
        };
    }

    /// <summary>People who have a number for terminals, work here and are not blocked.</summary>
    public static IQueryable<Employee> Allowed(IQueryable<Employee> people, DateOnly today) => people.Where(e =>
        e.DeviceNo != null && e.State == EmployeeState.Active && (e.LeftOn == null || e.LeftOn >= today) && (e.BlockedFrom == null || e.BlockedFrom > today || e.BlockedUntil < today));

    public sealed record Picture(int EmployeeId, Guid FileId, DateTimeOffset At);
    public static IQueryable<Picture> Pictures(IQueryable<Employee> people, Db db) => people.Where(e => e.PhotoId != null).Join(db.StoredFiles.Where(f => f.ContentType == "image/jpeg"), e => e.PhotoId, f => (Guid?)f.Id, (e, f) => new Picture(e.Id, f.Id, f.CreatedAt));

    /// <param name="there">Who is on it now.</param>
    public IReadOnlyList<Want> Wanted(int terminal, HandPicked picked, IEnumerable<int> there)
    {
        if (!Sites.TryGetValue(terminal, out var site)) return [];
        var left = picked.Left.ToHashSet();
        return [.. site.Units.SelectMany(u => _people[u]).Concat(picked.Kept.Concat(site.Family == TerminalFamily.Kiosk ? [] : there).Where(_byId.ContainsKey).Select(id => _byId[id])).DistinctBy(p => p.Id).Where(p => !left.Contains(p.Id)).Select(p => Make(p.Id, site.Family))];
    }

    /// <summary>Those on it who work here and belong to a unit that is not sent there by itself.</summary>
    public IReadOnlyList<int> Guests(int terminal, IEnumerable<int> there) => Sites.TryGetValue(terminal, out var site) ? [.. there.Where(id => _byId.TryGetValue(id, out var p) && !site.Units.Contains(p.UnitId))] : [];

    private Want Make(int id, TerminalFamily family) => _faces.TryGetValue((id, family), out var f) ? new(id, f.At, _barred.Contains(id), f.Terminal) : new(id, null, _barred.Contains(id));
    public bool HasFace(int employee, TerminalFamily family) => !_barred.Contains(employee) && _faces.ContainsKey((employee, family));
}
