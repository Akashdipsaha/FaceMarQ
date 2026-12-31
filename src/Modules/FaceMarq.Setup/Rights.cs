namespace FaceMarq.Setup;

/// <summary>What the signed-in user may hand on. Nobody gives a right or a unit that they do not have.</summary>
public sealed class Rights(Db db, Me me, Clock clock)
{
    private HashSet<int>? _whole;

    /// <summary>Units this user sees together with everything below, also what is added there later. Null: all of them.</summary>
    public async Task<HashSet<int>?> Whole()
    {
        if (me.Units is null) return null;
        return _whole ??= [.. await UnitTree.Below(db, await db.Set<UserUnit>().IgnoreQueryFilters().Where(u => u.UserId == me.UserId && u.WithSubUnits).Select(u => u.UnitId).ToListAsync())];
    }

    public bool MayGive(Role role) => me.IsAdmin || !role.IsAdmin && role.Permissions.All(me.Can);

    /// <summary>Accounts whose people and units lie within the units of this user.</summary>
    public async Task<IQueryable<User>> Visible()
    {
        if (me.Units is not { } mine) return db.Users;
        var whole = (await Whole())!.ToArray();
        return db.Users.Where(u => u.Id == me.UserId || !u.Role!.IsAdmin && (u.EmployeeId == null ? u.Units.Any() : db.Employees.Any(e => e.Id == u.EmployeeId))
            && u.Units.All(x => x.WithSubUnits ? whole.Contains(x.UnitId) : mine.Contains(x.UnitId)));
    }

    /// <summary>Locks the administrators, so that two people cannot remove the last two at the same moment.</summary>
    public async Task KeepAnAdministrator()
    {
        if (!await db.Users.AnyAsync(u => u.Role!.IsAdmin && !u.Disabled && u.PasswordHash != null && !(u.ValidUntil < clock.Today)))
            throw new Problem("At least one administrator must be able to sign in. Give somebody else that role first.", "roleId", 409);
    }

    public static Task Queue(Db db) => db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(7003)");
}
