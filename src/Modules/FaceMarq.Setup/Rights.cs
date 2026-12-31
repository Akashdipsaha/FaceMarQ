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
        if (!await db.Users.AnyAsync(u => u.Role!.IsAdmin && !u.Disabled && u.PasswordHash != null && u.ValidUntil == null))
            throw new Problem("At least one administrator must always be able to sign in, without a \"Valid until\" date. Give somebody else that role first.", "roleId", 409);
    }

    /// <summary>One change of accounts after the other. While this one waited, the user may have stopped being an administrator.</summary>
    public async Task Queue()
    {
        await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(7003)");
        var today = clock.Today;
        if (me.IsAdmin && !await db.Users.AnyAsync(u => u.Id == me.UserId && u.Role!.IsAdmin && !u.Disabled && (u.ValidUntil == null || u.ValidUntil >= today)))
            throw new Problem("You are no longer an administrator. Sign in again.", status: 403);
    }
}
