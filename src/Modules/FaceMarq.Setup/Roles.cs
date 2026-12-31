using FaceMarq.Setup.Api;

namespace FaceMarq.Setup;

/// <summary>Named sets of permissions.</summary>
internal static class Roles
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", async (Db db, Rights rights, Me me) =>
        {
            var used = await db.Users.GroupBy(u => u.RoleId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            var own = await db.Users.Where(u => u.Id == me.UserId).Select(u => u.RoleId).SingleAsync();
            var foreign = await Foreign(db, rights);
            return (await db.Roles.AsNoTracking().OrderBy(r => r.Id).ToListAsync()).ConvertAll(r =>
                new RoleRow(r.Id, r.Name, r.Description, r.IsAdmin, r.IsAdmin ? [.. Permissions.All.Select(p => p.Key)] : [.. Permissions.All.Select(p => p.Key).Where(r.Permissions.Contains)], used.GetValueOrDefault(r.Id), rights.MayGive(r) && (me.IsAdmin || r.Id != own) && !foreign.Contains(r.Id), rights.MayGive(r)));
        }).Needs(Permissions.SetupUsers);

        api.MapGet("/permissions", (Me me) => Permissions.All.Select(p => new PermissionRow(p.Key, p.Group, p.Label, p.Help, me.Can(p.Key))).ToList()).Needs(Permissions.SetupUsers);

        api.MapPost("", async (RoleInput input, Db db, Me me) =>
        {
            var role = new Role { Name = "" };
            await Fill(db, me, role, input);
            db.Roles.Add(role);
            await db.SaveChangesAsync();
            return new Created(role.Id);
        }).Needs(Permissions.SetupUsers);

        api.MapPut("/{id:int}", async (int id, RoleInput input, Db db, Me me, Rights rights) =>
        {
            var role = await Changeable(db, me, rights, id);
            await Fill(db, me, role, input);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.SetupUsers);

        api.MapDelete("/{id:int}", async (int id, Db db, Me me, Rights rights) =>
        {
            var role = await Changeable(db, me, rights, id);
            if (role.IsAdmin) throw new Problem("The administrator role is always there.", status: 409);
            if (await db.Users.CountAsync(u => u.RoleId == id) is > 0 and var n) throw new Problem($"{(n == 1 ? "One user has" : $"{n} users have")} this role. Give them another one first.", status: 409);
            db.Roles.Remove(role);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.SetupUsers);
    }

    private static async Task<Role> Changeable(Db db, Me me, Rights rights, int id)
    {
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == id) ?? throw Problem.NotFound("role");
        if (!rights.MayGive(role)) throw new Problem("This role allows more than your own, so you cannot change it.", status: 403);
        if (!me.IsAdmin && await db.Users.AnyAsync(u => u.Id == me.UserId && u.RoleId == id)) throw new Problem("You cannot change your own role.", status: 403);
        if ((await Foreign(db, rights)).Contains(id)) throw new Problem("Users of other units have this role too, so you cannot change it. Copy it instead.", status: 403);
        return role;
    }

    /// <summary>Roles that users outside the units of this user have.</summary>
    private static async Task<List<int>> Foreign(Db db, Rights rights)
    {
        var mine = (await rights.Visible()).Select(u => u.Id);
        return await db.Users.Where(u => !mine.Contains(u.Id)).Select(u => u.RoleId).Distinct().ToListAsync();
    }

    private static async Task Fill(Db db, Me me, Role role, RoleInput input)
    {
        var (name, about) = ((input.Name ?? "").Trim(), (input.Description ?? "").Trim());
        if (name.Length is 0 or > 80) throw new Problem("Enter a name of up to 80 characters.", "name");
        if (about.Length > 300) throw new Problem("Use at most 300 characters.", "description");
        if (await db.Roles.AnyAsync(r => r.Id != role.Id && r.Name.ToLower() == name.ToLower())) throw new Problem("Another role has this name.", "name");
        (role.Name, role.Description) = (name, about.Length > 0 ? about : null);
        if (role.IsAdmin) return;
        var wanted = (input.Permissions ?? []).Distinct().ToArray();
        if (wanted.FirstOrDefault(k => Permissions.All.All(p => p.Key != k)) is { } odd) throw new Problem($"There is no permission \"{odd}\".", "permissions");
        if (wanted.FirstOrDefault(k => !me.Can(k)) is { } more) throw new Problem($"You cannot give \"{Permissions.All.First(p => p.Key == more).Label}\", because you do not have it yourself.", "permissions", 403);
        role.Permissions = [.. Permissions.All.Select(p => p.Key).Where(wanted.Contains)];
    }
}
