namespace FaceMarq.Requests;

public sealed record Who(int EmployeeId, int? DepartmentId, int UnitId);
internal sealed record DeciderPerson(int Id, string Name, int? EmployeeId);
internal sealed record Level(int Number, IReadOnlyList<DeciderPerson> People);

/// <summary>
/// Finds out who decides for a person. The most exact rule wins as a whole, with all its levels: person, department in a unit,
/// department, unit, everybody. A rule for a unit also holds for the units below it, and the nearest one wins.
/// </summary>
internal sealed class Deciders
{
    /// <summary>After this long without a decision the next level may decide as well.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromDays(5);

    private List<Approver> _rules = [];
    private Dictionary<int, int?> _parents = [];
    private readonly Dictionary<(int?, int), List<Approver>> _known = [];

    public static async Task<Deciders> Load(Db db, DateOnly today) => new()
    {
        // somebody who can no longer sign in does not hold requests up
        _rules = await db.Approvers.AsNoTracking().Include(a => a.User).Where(a => !a.User!.Disabled && !(a.User.ValidUntil < today)).OrderBy(a => a.Id).ToListAsync(),
        _parents = await db.Units.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.ParentId),
    };

    /// <summary>The smaller, the more exact. Null when the rule is not about this person.</summary>
    public int? Rank(int? employee, int? department, int? unit, Who who)
    {
        if (employee is not null) return employee == who.EmployeeId ? 0 : null;
        if (department is not null && department != who.DepartmentId) return null;
        if (unit is null) return department is null ? 100_000 : 10_000;
        var steps = 0;
        for (int? u = who.UnitId; u is not null && steps < 50; u = _parents.GetValueOrDefault(u.Value), steps++)
            if (u == unit) return (department is null ? 20_000 : 100) + steps;
        return null;
    }

    private List<Approver> Winning(Who who)
    {
        if (_rules.Any(r => r.EmployeeId == who.EmployeeId)) return Best(who);
        return _known.TryGetValue((who.DepartmentId, who.UnitId), out var known) ? known : _known[(who.DepartmentId, who.UnitId)] = Best(who);

        List<Approver> Best(Who w) => _rules.Select(r => (Rule: r, Rank: Rank(r.EmployeeId, r.DepartmentId, r.UnitId, w))).Where(x => x.Rank is not null).GroupBy(x => x.Rank!.Value).OrderBy(g => g.Key).FirstOrDefault()?.Select(x => x.Rule).ToList() ?? [];
    }

    /// <summary>The levels of the winning rule. Nobody decides on their own request, so the person is left out, and with them a level that was theirs alone.</summary>
    public IReadOnlyList<Level> For(Who who) =>
        [.. Winning(who).Where(r => r.User!.EmployeeId != who.EmployeeId).GroupBy(r => r.Level).OrderBy(g => g.Key).Select(g => new Level(g.Key, [.. g.Select(r => new DeciderPerson(r.UserId, r.User!.DisplayName, r.User.EmployeeId)).DistinctBy(p => p.Id)]))];

    /// <summary>The level a request waits at. When the rules changed meanwhile, it goes on at the nearest one there is.</summary>
    public static Level? Now(IReadOnlyList<Level> levels, int at) => levels.FirstOrDefault(l => l.Number >= at) ?? levels.LastOrDefault();

    /// <summary>The level at which this user may decide now, or null.</summary>
    public static Level? Of(IReadOnlyList<Level> levels, int at, int userId, TimeSpan waited)
    {
        if (Now(levels, at) is not { } now) return null;
        if (now.People.Any(p => p.Id == userId)) return now;
        return waited > Patience && Next(levels, now) is { } next && next.People.Any(p => p.Id == userId) ? next : null;
    }

    public static Level? Next(IReadOnlyList<Level> levels, Level after) => levels.FirstOrDefault(l => l.Number > after.Number);

    /// <summary>Who has to approve after this user did. Levels where the same user stands again are passed as well.</summary>
    public static Level? After(IReadOnlyList<Level> levels, Level done, int userId)
    {
        var next = Next(levels, done);
        while (next is not null && next.People.Any(p => p.Id == userId)) next = Next(levels, next);
        return next;
    }

    public bool Involves(int userId) => _rules.Any(r => r.UserId == userId);
}

internal static class Actions
{
    public const string Asked = "Asked", Answered = "Answered", Approved = "Approved", PassedOn = "PassedOn", SentBack = "SentBack", Rejected = "Rejected", Withdrawn = "Withdrawn", Revoked = "Revoked", CancelAsked = "CancelAsked", Kept = "Kept";
    /// <summary>Holds the roster as it was before a shift change, so that it can be put back. Not shown to anybody.</summary>
    public const string Roster = "Roster";
}
