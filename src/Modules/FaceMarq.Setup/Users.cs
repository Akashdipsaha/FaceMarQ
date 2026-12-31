using System.Collections.Concurrent;
using System.Security.Cryptography;
using FaceMarq.Setup.Api;

namespace FaceMarq.Setup;

/// <summary>Accounts, what they may see, and where they are signed in.</summary>
internal static class Users
{
    /// <summary>Making a password safe takes a tenth of a second on purpose, so this many accounts still fit into one request.</summary>
    private const int AtOnce = 300;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", async (string? q, int[]? role, int[]? unit, UserState? state, string? sort, bool? desc, int? skip, int? take, Db db, Me me, Clock clock, Rights rights) =>
        {
            var all = await rights.Visible();
            if (Like(q) is { } like) all = all.Where(u => EF.Functions.ILike(u.Name, like) || EF.Functions.ILike(u.DisplayName, like) || db.Employees.Any(e => e.Id == u.EmployeeId && EF.Functions.ILike(e.EmpNo, like)));
            if (role is { Length: > 0 }) all = all.Where(u => role.Contains(u.RoleId));
            if (unit is { Length: > 0 })
            {
                if (await db.Units.CountAsync(u => unit.Contains(u.Id)) != unit.Distinct().Count()) throw Problem.NotFound("unit");
                var above = await Above(db, unit);
                all = all.Where(u => u.Units.Any(x => unit.Contains(x.UnitId) || x.WithSubUnits && above.Contains(x.UnitId)));
            }
            var (today, now) = (clock.Today, clock.Utc);
            var counts = new UserCounts(await all.CountAsync(), await In(all, UserState.Active, today, now).CountAsync(), await In(all, UserState.Disabled, today, now).CountAsync(), await In(all, UserState.Expired, today, now).CountAsync(), await In(all, UserState.Locked, today, now).CountAsync(), await In(all, UserState.NeverSignedIn, today, now).CountAsync());
            var some = state is { } s ? In(all, s, today, now) : all;
            var down = desc == true;
            IOrderedQueryable<User> ordered = sort switch
            {
                "role" => down ? some.OrderByDescending(u => u.Role!.Name) : some.OrderBy(u => u.Role!.Name),
                "last" => down ? some.OrderBy(u => u.LastSignIn == null).ThenByDescending(u => u.LastSignIn) : some.OrderBy(u => u.LastSignIn == null).ThenBy(u => u.LastSignIn),
                "login" => down ? some.OrderByDescending(u => u.Name) : some.OrderBy(u => u.Name),
                _ => down ? some.OrderByDescending(u => u.DisplayName) : some.OrderBy(u => u.DisplayName),
            };
            var rows = await Read(ordered.ThenBy(u => u.Id).Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? 50, 1, 200)), db, me, clock, rights);
            return new UserPage(rows, await some.CountAsync(), counts);
        }).Needs(Permissions.SetupUsers);

        api.MapGet("/{id:int}", async (int id, Db db, Me me, Clock clock, Rights rights) =>
        {
            var row = (await Read((await rights.Visible()).Where(u => u.Id == id), db, me, clock, rights)).FirstOrDefault() ?? throw Problem.NotFound("user");
            var sessions = await db.Sessions.AsNoTracking().Where(s => s.UserId == id && s.ExpiresAt > clock.Utc).OrderByDescending(s => s.LastSeen).ToListAsync();
            return new UserDetail(row, sessions.ConvertAll(s => new UserSession(s.Id[..16], s.CreatedAt, s.LastSeen, s.Address, s.Browser, s.Id == me.SessionId)),
                await db.SignIns.AsNoTracking().Where(s => s.Name == row.Name).OrderByDescending(s => s.Id).Take(20).Select(s => new SignInRow(s.Id, s.Name, s.Succeeded, s.Address, s.At)).ToListAsync());
        }).Needs(Permissions.SetupUsers);

        api.MapPost("", async (UserInput input, Db db, Me me, Clock clock, Rights rights) =>
        {
            var password = NewPassword();
            var user = new User { Name = "", DisplayName = "", CreatedAt = clock.Utc, PasswordHash = Passwords.Hash(password), MustChangePassword = true };
            await using var t = await db.Database.BeginTransactionAsync();
            await rights.Queue();
            await Fill(db, me, clock, rights, user, input);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            await NoteUnits(db, user, []);
            await t.CommitAsync();
            return new NewAccount(user.Id, user.Name, user.DisplayName, null, password);
        }).Needs(Permissions.SetupUsers);

        api.MapPut("/{id:int}", async (int id, UserInput input, Db db, Me me, Clock clock, Rights rights) =>
        {
            await using var t = await db.Database.BeginTransactionAsync();
            await rights.Queue();
            var user = await Changeable(db, me, rights, id);
            var before = user.Units.Select(u => new UnitGrant(u.UnitId, u.WithSubUnits)).ToList();
            var (role, wasAdmin) = (user.RoleId, user.Role!.IsAdmin);
            await Fill(db, me, clock, rights, user, input);
            if (id == me.UserId && user.Disabled) throw new Problem("You cannot disable your own account.", "disabled", 409);
            if (id == me.UserId && user.ValidUntil < clock.Today) throw new Problem("Your own account cannot end in the past.", "validUntil", 409);
            if (id == me.UserId && user.RoleId != role) throw new Problem("You cannot change your own role. Ask another administrator.", "roleId", 409);
            await db.SaveChangesAsync();
            await NoteUnits(db, user, before);
            if (wasAdmin) await rights.KeepAnAdministrator();
            // somebody else may know the password or be signed in with this account, for example whoever made it. That must not make them an administrator
            string? password = null;
            if (!wasAdmin && await db.Roles.AnyAsync(r => r.Id == user.RoleId && r.IsAdmin))
            {
                (user.PasswordHash, user.MustChangePassword) = (Passwords.Hash(password = NewPassword()), true);
                db.Audit("Reset password", "User", user.Name, user.Id);
                // a report shows what its owner may see, so an old one would now send everything to whoever it was set up for
                if (await db.ReportSchedules.Where(s => s.UserId == id && s.Enabled).ExecuteUpdateAsync(s => s.SetProperty(x => x.Enabled, false)) is > 0 and var off)
                    db.Audit("Switched off", "ReportSchedule", $"{(off == 1 ? "one scheduled report" : $"{off} scheduled reports")} of {user.Name}, now an administrator", user.Id);
                await db.SaveChangesAsync();
            }
            if (user.Disabled || password is not null) await db.Sessions.Where(s => s.UserId == id).ExecuteDeleteAsync();
            await t.CommitAsync();
            return password is null ? Results.NoContent() : Results.Ok(new NewAccount(user.Id, user.Name, user.DisplayName, null, password));
        }).Needs(Permissions.SetupUsers);

        api.MapPost("/{id:int}/password", async (int id, Db db, Me me, Rights rights) =>
        {
            // the account must not become an administrator between the check and the new password
            await using var t = await db.Database.BeginTransactionAsync();
            await rights.Queue();
            var user = await Changeable(db, me, rights, id);
            if (id == me.UserId) throw new Problem("Change your own password under My data, or ask another administrator.", status: 409);
            var password = NewPassword();
            (user.PasswordHash, user.MustChangePassword, user.FailedCount, user.LockedUntil) = (Passwords.Hash(password), true, 0, null);
            db.Audit("Reset password", "User", user.Name, user.Id);
            await db.SaveChangesAsync();
            await db.Sessions.Where(s => s.UserId == id).ExecuteDeleteAsync();
            await t.CommitAsync();
            return new NewAccount(user.Id, user.Name, user.DisplayName, null, password);
        }).Needs(Permissions.SetupUsers);

        api.MapPost("/{id:int}/unlock", async (int id, Db db, Me me, Rights rights) =>
        {
            var user = await Changeable(db, me, rights, id);
            (user.FailedCount, user.LockedUntil) = (0, null);
            db.Audit("Unlocked", "User", user.Name, user.Id);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.SetupUsers);

        // one device, or all of them without a reference
        api.MapPost("/{id:int}/sign-out", async (int id, string? device, Db db, Me me, Rights rights) =>
        {
            var user = await Changeable(db, me, rights, id);
            var gone = await db.Sessions.Where(s => s.UserId == id && s.Id != me.SessionId && (device == null || s.Id.StartsWith(device))).ExecuteDeleteAsync();
            db.Audit("Signed out", "User", $"{user.Name}, {(gone == 1 ? "one device" : $"{gone} devices")}", id);
            await db.SaveChangesAsync();
            return new Counted(gone);
        }).Needs(Permissions.SetupUsers);

        api.MapPost("/many/check", async (ManyAccounts input, Db db, Me me, Clock clock, Rights rights) =>
        {
            var (ready, skipped, people) = await Plan(db, me, clock, rights, input);
            return new ManyPreview(people, ready.Count, AtOnce, [.. skipped.Take(200)]);
        }).Needs(Permissions.SetupUsers);

        api.MapPost("/many", async (ManyAccounts input, Db db, Me me, Clock clock, Rights rights) =>
        {
            await using var t = await db.Database.BeginTransactionAsync();
            await rights.Queue();
            var (ready, skipped, _) = await Plan(db, me, clock, rights, input);
            if (ready.Count == 0) throw new Problem("Nobody here needs a new account.", "unitIds");
            var now = ready.Take(AtOnce).ToList();
            var made = new ConcurrentDictionary<int, (string Password, string Hash)>();
            await Parallel.ForEachAsync(now, (p, _) => { var password = NewPassword(); made[p.Id] = (password, Passwords.Hash(password)); return ValueTask.CompletedTask; });
            var users = now.ConvertAll(p => (Person: p, User: new User
            {
                Name = p.Login, DisplayName = p.Name, EmployeeId = p.Id, RoleId = input.RoleId, ValidUntil = input.ValidUntil, CreatedAt = clock.Utc, PasswordHash = made[p.Id].Hash, MustChangePassword = true,
                Units = input.OwnUnit ? [new UserUnit { UnitId = p.UnitId, WithSubUnits = false }] : [],
            }));
            db.Users.AddRange(users.Select(u => u.User));
            await db.SaveChangesAsync();
            await t.CommitAsync();
            return new ManyMade(users.ConvertAll(u => new NewAccount(u.User.Id, u.User.Name, u.User.DisplayName, u.Person.EmpNo, made[u.Person.Id].Password)), ready.Count - now.Count, [.. skipped.Take(200)]);
        }).Needs(Permissions.SetupUsers);
    }

    private static IQueryable<User> In(IQueryable<User> q, UserState state, DateOnly today, DateTimeOffset now) => state switch
    {
        UserState.Disabled => q.Where(u => u.Disabled),
        UserState.Expired => q.Where(u => !u.Disabled && u.ValidUntil < today),
        UserState.Locked => q.Where(u => !u.Disabled && !(u.ValidUntil < today) && u.LockedUntil > now),
        UserState.NeverSignedIn => q.Where(u => !u.Disabled && !(u.ValidUntil < today) && !(u.LockedUntil > now) && u.LastSignIn == null),
        _ => q.Where(u => !u.Disabled && !(u.ValidUntil < today) && !(u.LockedUntil > now) && u.LastSignIn != null),
    };

    private static async Task<List<UserRow>> Read(IQueryable<User> q, Db db, Me me, Clock clock, Rights rights)
    {
        var users = await q.AsNoTracking().Include(u => u.Role).Include(u => u.Units).AsSplitQuery().ToListAsync();
        var people = users.Where(u => u.EmployeeId != null).Select(u => u.EmployeeId!.Value).ToList();
        var links = await db.Employees.AsNoTracking().Where(e => people.Contains(e.Id)).Select(e => new UserLink(e.Id, e.Name, e.EmpNo, e.PhotoId, e.State == EmployeeState.Left)).ToDictionaryAsync(e => e.Id);
        var names = await db.Units.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name);
        var ids = users.ConvertAll(u => u.Id);
        var open = await db.Sessions.Where(s => ids.Contains(s.UserId) && s.ExpiresAt > clock.Utc).GroupBy(s => s.UserId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
        return users.ConvertAll(u => new UserRow(u.Id, u.Name, u.DisplayName, u.RoleId, u.Role!.Name, u.Role.IsAdmin, u.EmployeeId is { } e ? links.GetValueOrDefault(e) : null,
            [.. u.Units.Select(x => new UserUnitRow(x.UnitId, names.GetValueOrDefault(x.UnitId, "Another unit"), x.WithSubUnits)).OrderBy(x => x.Name)], u.Disabled, u.ValidUntil,
            u.Disabled ? UserState.Disabled : u.ValidUntil < clock.Today ? UserState.Expired : u.LockedUntil > clock.Utc ? UserState.Locked : u.LastSignIn is null ? UserState.NeverSignedIn : UserState.Active,
            u.MustChangePassword, u.LastSignIn, open.GetValueOrDefault(u.Id), u.CreatedAt, rights.MayGive(u.Role) && (me.IsAdmin || u.Id != me.UserId)));
    }

    private static async Task<User> Changeable(Db db, Me me, Rights rights, int id)
    {
        var user = await (await rights.Visible()).Include(u => u.Role).Include(u => u.Units).FirstOrDefaultAsync(u => u.Id == id) ?? throw Problem.NotFound("user");
        if (!rights.MayGive(user.Role!)) throw new Problem("This user may do more than you, so you cannot change the account.", status: 403);
        if (!me.IsAdmin && id == me.UserId) throw new Problem("You cannot change your own account. Ask an administrator.", status: 403);
        return user;
    }

    private static async Task Fill(Db db, Me me, Clock clock, Rights rights, User user, UserInput input)
    {
        var name = PlatformModule.CleanName(input.Name);
        if (await db.Users.AnyAsync(u => u.Id != user.Id && u.Name == name)) throw new Problem("Somebody else has this user name.", "name", 409);
        var shown = (input.DisplayName ?? "").Trim();
        if (shown.Length is 0 or > 200) throw new Problem("Enter the name to show.", "displayName");
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == input.RoleId) ?? throw new Problem("Choose a role.", "roleId");
        if (!rights.MayGive(role)) throw new Problem(role.IsAdmin ? "Only administrators can make somebody an administrator." : "This role allows more than your own, so you cannot give it.", "roleId", 403);
        if (input.EmployeeId != user.EmployeeId && input.EmployeeId is { } person)
        {
            var who = await db.Employees.Where(e => e.Id == person).Select(e => new { e.State }).FirstOrDefaultAsync() ?? throw new Problem("This person does not exist, or belongs to a unit you cannot see.", "employeeId", 404);
            if (who.State == EmployeeState.Left && !input.Disabled) throw new Problem("This person has left.", "employeeId");
            if (await db.Users.Where(u => u.EmployeeId == person && u.Id != user.Id).Select(u => u.Name).FirstOrDefaultAsync() is { } other) throw new Problem($"This person already has the account \"{other}\".", "employeeId", 409);
        }
        if (input.ValidUntil < clock.Today && input.ValidUntil != user.ValidUntil) throw new Problem("Choose today or a later day.", "validUntil");
        var grants = (input.Units ?? []).DistinctBy(u => u.UnitId).ToList();
        var ids = grants.ConvertAll(g => g.UnitId);
        if (await db.Units.CountAsync(u => ids.Contains(u.Id)) != ids.Count) throw new Problem("One of these units does not exist, or you cannot see it.", "units", 404);
        if (await rights.Whole() is { } whole)
        {
            if (grants.Any(g => g.WithSubUnits && !whole.Contains(g.UnitId))) throw new Problem("You can only give the units you see yourself. Leave the units below out.", "units", 403);
            if (grants.Count == 0 && input.EmployeeId is null) throw new Problem("Choose at least one unit.", "units");
        }
        (user.Name, user.DisplayName, user.RoleId, user.EmployeeId, user.Disabled, user.ValidUntil) = (name, shown, role.Id, input.EmployeeId, input.Disabled, input.ValidUntil);
        user.Units.RemoveAll(u => !ids.Contains(u.UnitId));
        foreach (var g in grants)
            if (user.Units.Find(u => u.UnitId == g.UnitId) is { } had) had.WithSubUnits = g.WithSubUnits;
            else user.Units.Add(new UserUnit { UnitId = g.UnitId, WithSubUnits = g.WithSubUnits });
    }

    /// <summary>The units of a user are not part of the account record, so the trail gets its own entry.</summary>
    private static async Task NoteUnits(Db db, User user, List<UnitGrant> before)
    {
        var names = await db.Units.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name);
        string Say(IEnumerable<UnitGrant> list) => string.Join(", ", list.Select(g => names.GetValueOrDefault(g.UnitId, "Another unit") + (g.WithSubUnits ? " with units below" : "")).Order());
        var (was, now) = (Say(before), Say(user.Units.Select(u => new UnitGrant(u.UnitId, u.WithSubUnits))));
        if (was == now) return;
        db.Audit("Changed", "User", $"units of user {user.Name}", user.Id, new { Units = new[] { was, now } });
        await db.SaveChangesAsync();
    }

    private sealed record Ready(int Id, string Name, string EmpNo, int UnitId, string Login);

    /// <summary>Active people without an account, and why some of them cannot get one.</summary>
    private static async Task<(List<Ready> Ready, List<SkippedAccount> Skipped, int People)> Plan(Db db, Me me, Clock clock, Rights rights, ManyAccounts input)
    {
        var role = await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == input.RoleId) ?? throw new Problem("Choose a role.", "roleId");
        if (role.IsAdmin) throw new Problem("Administrators are added one by one.", "roleId");
        if (!rights.MayGive(role)) throw new Problem("This role allows more than your own, so you cannot give it.", "roleId", 403);
        if (input.ValidUntil < clock.Today) throw new Problem("Choose today or a later day.", "validUntil");
        var q = db.Employees.AsNoTracking().Where(e => e.State == EmployeeState.Active);
        if (input.UnitIds is { Length: > 0 } chosen)
        {
            if (await db.Units.CountAsync(u => chosen.Contains(u.Id)) != chosen.Distinct().Count()) throw Problem.NotFound("unit");
            var units = await UnitTree.Below(db, chosen);
            q = q.Where(e => units.Contains(e.UnitId));
        }
        if (input.DepartmentIds is { Length: > 0 } departments) q = q.Where(e => e.DepartmentId != null && departments.Contains(e.DepartmentId.Value));
        if (input.CategoryIds is { Length: > 0 } categories) q = q.Where(e => e.CategoryId != null && categories.Contains(e.CategoryId.Value));
        var people = await q.Where(e => !db.Users.Any(u => u.EmployeeId == e.Id)).OrderBy(e => e.Name).ThenBy(e => e.Id).Select(e => new { e.Id, e.Name, e.EmpNo, e.Email, e.UnitId }).ToListAsync();
        var taken = (await db.Users.Select(u => u.Name).ToListAsync()).ToHashSet();
        List<Ready> ready = [];
        List<SkippedAccount> skipped = [];
        foreach (var p in people)
        {
            var login = (input.NameFrom == NameFrom.Email ? p.Email ?? "" : p.EmpNo).Trim().ToLowerInvariant();
            var wrong = login.Length == 0 ? "No e-mail address" : login.Length < 3 ? "The number is shorter than 3 characters" : login.Any(char.IsWhiteSpace) ? "Contains a space" : !taken.Add(login) ? $"The user name {login} is taken" : null;
            if (wrong is null) ready.Add(new(p.Id, p.Name, p.EmpNo, p.UnitId, login));
            else skipped.Add(new(p.Name, p.EmpNo, wrong));
        }
        return (ready, skipped, people.Count);
    }

    private static async Task<HashSet<int>> Above(Db db, int[] units)
    {
        var parents = await db.Units.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.ParentId); // only the numbers of units above are used, nothing of them is shown
        HashSet<int> above = [];
        foreach (var id in units)
            for (var at = parents.GetValueOrDefault(id); at is { } p && above.Add(p); at = parents.GetValueOrDefault(p)) { }
        return above;
    }

    /// <summary>Easy to read out and to type: no letters or digits that look alike.</summary>
    public static string NewPassword() => string.Join('-', Enumerable.Range(0, 3).Select(_ => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 4)));

    private static string? Like(string? q) => string.IsNullOrWhiteSpace(q) ? null : $"%{q.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
}
