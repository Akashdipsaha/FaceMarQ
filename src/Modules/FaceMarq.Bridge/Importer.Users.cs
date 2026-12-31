namespace FaceMarq.Bridge;

internal sealed partial class Importer
{
    /// <summary>Names and units of the accounts, never passwords. Nobody can sign in until an administrator sets a new password.</summary>
    public async Task Users()
    {
        var rows = await _old.Read(OldQuery.Users, r => new OldUser(r.Long("ID")!.Value, r.Text("UserName")!, r.Yes("IsSuperAdmin"), r.Long("EmployeeID")!.Value, r.Text("Name")), _cancel);
        var access = (await _old.Read(OldQuery.UserUnits, r => new OldUserUnit(r.Long("UserID")!.Value, r.Int("OUID")!.Value), _cancel)).ToLookup(a => a.UserId, a => a.UnitId);
        await Together(async () =>
        {
            var roles = await db.Roles.ToListAsync(_cancel);
            var (admin, other) = (roles.First(r => r.IsAdmin), roles.Find(r => r.Name == "Unit HR"));
            var children = (await db.Units.AsNoTracking().ToListAsync(_cancel)).ToLookup(u => u.ParentId, u => u.Id);
            var names = (await db.Users.Select(u => u.Name).ToListAsync(_cancel)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var taken = (await db.Users.Where(u => u.EmployeeId != null).Select(u => u.EmployeeId!.Value).ToListAsync(_cancel)).ToHashSet();
            List<(long Old, User Item)> fresh = [];
            foreach (var u in rows)
            {
                if (_links.Of("user", u.Id) is not null) { _report.Count("Accounts", read: 1, same: 1); continue; }
                var name = u.Name.ToLowerInvariant();
                if (!u.IsAdmin && other is null) throw new Problem("There is no role \"Unit HR\" for the imported accounts. Create it, or leave the accounts out.");
                if (!names.Add(name))
                {
                    _report.Count("Accounts", read: 1, left: 1);
                    _report.Note("samename", "Accounts that exist already", "An account with this name was here before. It was not changed.", false, name);
                    continue;
                }
                var person = _links.Of("person", u.PersonId) is { } p && taken.Add(p) ? p : (int?)null;
                var user = new User { Name = name, DisplayName = Cut(u.DisplayName ?? u.Name, 200), RoleId = u.IsAdmin ? admin.Id : other!.Id, EmployeeId = person, Disabled = true, MustChangePassword = true, CreatedAt = clock.Utc };
                if (!u.IsAdmin) user.Units.AddRange(Grants([.. access[u.Id].Select(o => _links.Of("unit", o)).OfType<int>()], children));
                db.Users.Add(user);
                fresh.Add((u.Id, user));
                _report.Count("Accounts", read: 1, added: 1);
                _report.Note("accounts", "Accounts that wait for a password", "They are switched off. Set a password and switch them on, one by one, for the people who still need them.", true, $"{name} · {user.DisplayName}", u.IsAdmin ? "Administrator" : $"Unit HR, {access[u.Id].Count()} units");
            }
            await db.SaveChangesAsync(_cancel);
            foreach (var (old, item) in fresh) _links.Set("user", old, item.Id);
        });
    }

    /// <summary>The old system ticks every unit one by one. A unit whose whole branch is ticked becomes one entry with its sub-units.</summary>
    internal static List<UserUnit> Grants(HashSet<int> ticked, ILookup<int?, int> children)
    {
        bool Whole(int unit) => ticked.Contains(unit) && children[unit].All(Whole);
        List<UserUnit> grants = [];
        void Walk(int? parent)
        {
            foreach (var unit in children[parent])
            {
                if (Whole(unit)) { grants.Add(new UserUnit { UnitId = unit, WithSubUnits = children[unit].Any() }); continue; }
                if (ticked.Contains(unit)) grants.Add(new UserUnit { UnitId = unit, WithSubUnits = false });
                Walk(unit);
            }
        }
        Walk(null);
        return grants;
    }
}
