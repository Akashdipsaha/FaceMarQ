using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using FaceMarq.Setup.Api;
using Npgsql;

namespace FaceMarq.Setup;

/// <summary>Who changed what and when, in words.</summary>
internal static partial class AuditTrail
{
    private const int MostRows = 50_000;

    /// <summary>
    /// Entries this user may read. Somebody limited to units reads what happened to people, units and terminals they see, to lists everybody shares, and what they did themselves.
    /// Signing in moves a date in the account as well. That is no change anybody made, and has a list of its own.
    /// The owner of an entry is found by the number in front of the comma: "12" or "12,2026-05-01".
    /// Braces are doubled because the text goes through a format.
    /// </summary>
    private const string Readable = """
        select a.* from audit_entries a cross join lateral (select case when a.entity_id ~ '^\d{{1,9}}(,.*)?$' then split_part(a.entity_id, ',', 1)::int end as id) k
        where (@all or a.user_id = @me or a.entity in ('UnitType', 'ListItem', 'Shift', 'AutoGroup', 'HolidayGroup', 'Holiday', 'OvertimeRange', 'LeaveType')
            or a.entity in ('Employee', 'EmployeePrivate', 'WorkRule', 'Day') and exists (select 1 from employees e where e.id = k.id and e.unit_id = any(@units))
            or a.entity = 'EmployeeDocument' and exists (select 1 from employee_documents x join employees e on e.id = x.employee_id where x.id = k.id and e.unit_id = any(@units))
            or a.entity = 'LeaveGrant' and exists (select 1 from leave_grants x join employees e on e.id = x.employee_id where x.id = k.id and e.unit_id = any(@units))
            or a.entity = 'Request' and exists (select 1 from requests x join employees e on e.id = x.employee_id where x.id = k.id and e.unit_id = any(@units))
            or a.entity = 'Unit' and k.id = any(@units) or a.entity = 'Month' and split_part(a.entity_id, ':', 1) = any(@unitkeys)
            or a.entity = 'Terminal' and exists (select 1 from terminals t where t.id = k.id and t.unit_id = any(@units)))
          and (@person is null or a.entity in ('Employee', 'EmployeePrivate', 'WorkRule', 'Day') and k.id = @person
            or a.entity = 'EmployeeDocument' and exists (select 1 from employee_documents x where x.id = k.id and x.employee_id = @person)
            or a.entity = 'LeaveGrant' and exists (select 1 from leave_grants x where x.id = k.id and x.employee_id = @person)
            or a.entity = 'Request' and exists (select 1 from requests x where x.id = k.id and x.employee_id = @person)
            or a.entity = 'User' and exists (select 1 from users x where x.id = k.id and x.employee_id = @person))
          and not (a.entity = 'User' and a.action = 'Changed' and a.changes is not null and a.changes::jsonb - array['LastSignIn', 'FailedCount', 'LockedUntil'] = '{{}}'::jsonb)
        """;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", async (string? q, int? person, int? user, string? kind, string? action, DateOnly? from, DateOnly? to, int? skip, int? take, Db db, Me me, Clock clock) =>
        {
            var some = await Find(db, me, clock, q, person, user, kind, action, from, to);
            var page = await some.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? 50, 1, 200)).ToListAsync();
            return new Page<AuditRow>(await Tell(db, me, clock, page), await some.CountAsync());
        }).Needs(Permissions.AuditView);

        api.MapGet("/choices", async (Db db, Me me, Clock clock) =>
        {
            var all = await Find(db, me, clock, null, null, null, null, null, null, null);
            var kinds = await all.Select(a => a.Entity).Distinct().ToListAsync();
            var actions = await all.Select(a => a.Action).Distinct().OrderBy(a => a).ToListAsync();
            var users = await all.Where(a => a.UserId != null).Select(a => a.UserId!.Value).Distinct().ToListAsync();
            return new AuditChoices([.. kinds.Select(k => new AuditKind(k, First(What(k)))).OrderBy(k => k.Name)], actions,
                await db.Users.Where(u => users.Contains(u.Id)).OrderBy(u => u.DisplayName).Select(u => new AuditUser(u.Id, u.DisplayName)).ToListAsync(), me.Can(Permissions.SetupUsers));
        }).Needs(Permissions.AuditView);

        api.MapGet("/export", async (string? q, int? person, int? user, string? kind, string? action, DateOnly? from, DateOnly? to, string? format, Db db, Me me, Clock clock) =>
        {
            var some = await Find(db, me, clock, q, person, user, kind, action, from, to);
            var count = await some.CountAsync();
            if (count > MostRows) throw new Problem($"These are {count:#,0} entries. Choose a shorter period, at most {MostRows:#,0} fit into one file.", "from");
            var rows = await Tell(db, me, clock, await some.OrderByDescending(a => a.At).ThenByDescending(a => a.Id).ToListAsync());
            db.Audit("Exported", "AuditEntry", $"{count:#,0} entries of the audit trail");
            await db.SaveChangesAsync();
            return Sheets.Download($"audit-trail {clock.Today:yyyy-MM-dd}", rows, [new("Time", r => clock.ToLocal(r.At), 20), new("User", r => r.UserName, 22), new("Action", r => r.Action, 16), new("Kind", r => First(r.What), 20), new("What", r => r.Title, 44),
                new("Changes", r => string.Join("\n", r.Changes.Select(c => c.Before is null ? $"{c.Field}: {c.After}" : c.After is null ? $"{c.Field}: {c.Before} removed" : $"{c.Field}: {c.Before} to {c.After}")), 70), new("Address", r => r.Address, 18)], format, "Audit trail");
        }).Needs(Permissions.AuditView);

        // failed names may be typing errors or even passwords, so only people who manage users read them
        api.MapGet("/sign-ins", async (string? q, bool? failed, DateOnly? from, DateOnly? to, int? skip, int? take, Db db, Me me, Clock clock, Rights rights) =>
        {
            if (!me.Can(Permissions.SetupUsers)) throw new Problem("Only people who manage users can see this.", status: 403);
            var all = db.SignIns.AsNoTracking().AsQueryable();
            if (me.Units is not null) { var mine = (await rights.Visible()).Select(u => u.Name); all = all.Where(s => mine.Contains(s.Name)); }
            if (Like(q) is { } like) all = all.Where(s => EF.Functions.ILike(s.Name, like) || s.Address != null && EF.Functions.ILike(s.Address, like));
            if (failed == true) all = all.Where(s => !s.Succeeded);
            if (from is { } f) { var start = clock.ToUtc(f.ToDateTime(TimeOnly.MinValue)); all = all.Where(s => s.At >= start); }
            if (to is { } t) { var end = clock.ToUtc(t.AddDays(1).ToDateTime(TimeOnly.MinValue)); all = all.Where(s => s.At < end); }
            return new Page<SignInRow>(await all.OrderByDescending(s => s.Id).Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? 50, 1, 200)).Select(s => new SignInRow(s.Id, s.Name, s.Succeeded, s.Address, s.At)).ToListAsync(), await all.CountAsync());
        }).Needs(Permissions.AuditView);
    }

    private static async Task<IQueryable<AuditEntry>> Find(Db db, Me me, Clock clock, string? q, int? person, int? user, string? kind, string? action, DateOnly? from, DateOnly? to)
    {
        if (person is { } p && !await db.Employees.AnyAsync(e => e.Id == p)) throw Problem.NotFound("person");
        var units = me.Units?.ToArray() ?? [];
        var some = db.AuditEntries.FromSqlRaw(Readable, new NpgsqlParameter("all", me.Units is null), new NpgsqlParameter("me", me.UserId), new NpgsqlParameter("units", units), new NpgsqlParameter("unitkeys", units.Select(u => u.ToString(CultureInfo.InvariantCulture)).ToArray()),
            new NpgsqlParameter("person", NpgsqlTypes.NpgsqlDbType.Integer) { Value = (object?)person ?? DBNull.Value }).AsNoTracking();
        if (user is { } u) some = some.Where(a => a.UserId == u);
        if (!string.IsNullOrEmpty(kind)) some = some.Where(a => a.Entity == kind);
        if (!string.IsNullOrEmpty(action)) some = some.Where(a => a.Action == action);
        if (Like(q) is { } like) 
        {
            var before = like.Replace("device", "terminal", StringComparison.OrdinalIgnoreCase); // the word that entries about devices were written with
            some = some.Where(a => EF.Functions.ILike(a.Title, like) || EF.Functions.ILike(a.UserName, like) || a.Entity == "Terminal" && EF.Functions.ILike(a.Title, before));
        }
        if (from is { } f) { var start = clock.ToUtc(f.ToDateTime(TimeOnly.MinValue)); some = some.Where(a => a.At >= start); }
        if (to is { } t) { var end = clock.ToUtc(t.AddDays(1).ToDateTime(TimeOnly.MinValue)); some = some.Where(a => a.At < end); }
        return some;
    }

    // ------------------------------------------------------------------ in words

    /// <summary>Fields that hold the number of something else.</summary>
    private static readonly Dictionary<string, string> Points = new()
    {
        ["UnitId"] = "Unit", ["DepartmentId"] = "ListItem", ["DesignationId"] = "ListItem", ["GradeId"] = "ListItem", ["BatchId"] = "ListItem", ["CategoryId"] = "ListItem", ["ShiftId"] = "Shift", ["DefaultShiftId"] = "Shift", ["AutoGroupId"] = "AutoGroup",
        ["HolidayGroupId"] = "HolidayGroup", ["LeaveTypeId"] = "LeaveType", ["ContactId"] = "Contact", ["RoleId"] = "Role", ["UserId"] = "User", ["LockedById"] = "User", ["EmployeeId"] = "Employee", ["TypeId"] = "UnitType",
    };

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["EmpNo"] = "Employee number", ["DeviceNo"] = "Number on devices", ["CardNo"] = "Card number", ["MayPunchByPhone"] = "May punch by phone", ["PhotoId"] = "Photo", ["PfNo"] = "PF number", ["EsiNo"] = "ESI number", ["Uan"] = "UAN", ["PanNo"] = "PAN",
        ["AadhaarLast4"] = "Aadhaar, last 4 digits", ["Hours"] = "Hours counted by", ["Rest"] = "Days off", ["Mode"] = "Mode", ["LateApplies"] = "Late counts", ["OvertimeApplies"] = "Overtime counts", ["OnePunchIsEnough"] = "One punch is enough", ["EarlyArrivalCounts"] = "Early arrival counts",
        ["ArchivedAt"] = "Archived", ["RetiredAt"] = "Retired", ["RadiusMetres"] = "Radius in metres", ["ParentId"] = "Belongs below", ["TypeId"] = "Type", ["StartsAt"] = "Starts", ["EndsAt"] = "Ends", ["LateAfter"] = "Late after", ["LateFrom"] = "Late counted from", ["EarlyBefore"] = "Early before",
        ["DisplayName"] = "Name", ["PasswordHash"] = "Password", ["MustChangePassword"] = "Must change password", ["IsAdmin"] = "Administrator", ["SendAt"] = "Sent at", ["Counts"] = "Counts as minutes", ["FromMinutes"] = "From minutes", ["ToMinutes"] = "To minutes", ["LeftOn"] = "Left on", ["LeftReason"] = "Reason for leaving",
        ["SecondEmail"] = "Second e-mail", ["Email"] = "E-mail", ["LockedAt"] = "Closed", ["LockedById"] = "Closed by", ["DaysPerYear"] = "Days a year", ["Units"] = "Units", ["Serial"] = "Serial number",
    };

    private static readonly HashSet<string> ClockFields = ["StartsAt", "EndsAt", "LateAfter", "LateFrom", "EarlyBefore", "SendAt"];
    private static readonly HashSet<string> Silent = ["CreatedAt", "CreatedById", "LastError", "LastSent", "Options", "PinHash", "KeyHash", "AadhaarHash", "FailedCount", "LockedUntil", "LastSignIn", "LastSeen", "LastPunchAt"];

    private static string What(string entity) => entity switch
    {
        "EmployeePrivate" => "private details", "Terminal" => "device", "WorkRule" => "working rule", "EmployeeDocument" => "document", "ListItem" => "list entry", "AutoGroup" => "automatic shifts", "HolidayGroup" => "holiday calendar", "OvertimeRange" => "overtime slab", "MonthLock" => "closed month",
        "Month" => "month", "PunchIssue" => "unclear punch", "AuditEntry" => "audit trail", "ReportSchedule" => "scheduled report", "Day" => "attendance", "Muster" => "muster", "Register" => "daily register",
        _ => Spaced(entity),
    };

    /// <summary>Everything the entries of one page point to, read at once.</summary>
    private sealed class Names
    {
        private readonly Dictionary<(string, int), string> _all = [];
        public string? this[string kind, int id] => _all.GetValueOrDefault((kind, id));

        public static async Task<Names> Load(Db db, IEnumerable<(string Kind, int Id)> wanted)
        {
            var names = new Names();
            // without the filters: the entry itself was already allowed, and "Unit 7" would help nobody
            foreach (var group in wanted.Distinct().GroupBy(w => w.Kind))
            {
                var ids = group.Select(g => g.Id).ToArray();
                var list = await (group.Key switch
                {
                    "Unit" => db.Units.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Name }),
                    "ListItem" => db.ListItems.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Name }),
                    "Shift" => db.Shifts.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, Name = x.Code + " · " + x.Name }),
                    "AutoGroup" => db.AutoGroups.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Name }),
                    "HolidayGroup" => db.HolidayGroups.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Name }),
                    "LeaveType" => db.LeaveTypes.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Name }),
                    "Contact" => db.Contacts.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Name }),
                    "Role" => db.Roles.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Name }),
                    "User" => db.Users.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, Name = x.DisplayName }),
                    "UnitType" => db.UnitTypes.Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Name }),
                    _ => db.Employees.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, Name = x.EmpNo + " · " + x.Name }),
                }).ToListAsync();
                foreach (var x in list) names._all[(group.Key, x.Id)] = x.Name;
            }
            return names;
        }
    }

    private static string? PointsTo(string entity, string field) => field == "ParentId" ? entity : Points.GetValueOrDefault(field);

    private static async Task<List<AuditRow>> Tell(Db db, Me me, Clock clock, List<AuditEntry> page)
    {
        var read = page.ConvertAll(a => (Entry: a, Fields: Fields(a.Changes)));
        List<(string, int)> wanted = [];
        foreach (var (a, fields) in read)
        {
            if (OfEmployee().Match(a.Title) is { Success: true } m) wanted.Add(("Employee", int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)));
            if (a.Entity == "MonthLock" && OfUnit().Match(a.Title) is { Success: true } u) wanted.Add(("Unit", int.Parse(u.Groups[1].Value, CultureInfo.InvariantCulture)));
            foreach (var (name, before, after) in fields)
                if (PointsTo(a.Entity, name) is { } to)
                    foreach (var v in new[] { before, after }) if (v is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out var id)) wanted.Add((to, id));
        }
        var names = await Names.Load(db, wanted);
        return read.ConvertAll(x =>
        {
            var a = x.Entry;
            var title = OfEmployee().Replace(a.Title, m => names["Employee", int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] is { } n ? $"of {n}" : m.Value);
            if (a.Entity == "MonthLock") title = OfUnit().Replace(title, m => names["Unit", int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] is { } n ? $"of {n}" : m.Value);
            // written before devices had their present name
            if (a.Entity == "Terminal" && title.StartsWith("terminal ", StringComparison.Ordinal)) title = $"device {title[9..]}";
            else if (title == "units that punch at this terminal") title = "units that punch at this device";
            title = IsoDate().Replace(title, m => DateOnly.TryParse(m.Value, CultureInfo.InvariantCulture, out var d) ? d.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : m.Value);
            var changes = x.Fields.Where(f => !Silent.Contains(f.Name) && !(f.Name == "EmployeeId" && a.Entity is "EmployeeDocument" or "LeaveGrant"))
                .Select(f => new AuditChange(Labels.GetValueOrDefault(f.Name) ?? First(Spaced(f.Name.EndsWith("Id", StringComparison.Ordinal) && f.Name.Length > 2 ? f.Name[..^2] : f.Name)), Say(names, clock, a.Entity, f.Name, f.Before), Say(names, clock, a.Entity, f.Name, f.After)))
                .Select(c => a.Entity == "EmployeePrivate" && !me.Can(Permissions.PeoplePrivate) ? c with { Before = c.Before is null ? null : "•••", After = c.After is null ? null : "•••" } : c)
                .Select(c => a.Entity == "Setting" ? c with { Before = Plainly(c.Before), After = Plainly(c.After) ?? "the default" } : c)
                .Where(c => c.Before != c.After || c.Before == "•••").ToList();
            return new AuditRow(a.Id, a.At, a.UserId, a.UserName, a.Address, a.Action, a.Entity, What(a.Entity), First(title), changes);
        });
    }

    /// <summary>A pair is a value before and after, anything else is a remark.</summary>
    private static List<(string Name, JsonElement? Before, JsonElement? After)> Fields(string? changes)
    {
        if (changes is null) return [];
        using var json = JsonDocument.Parse(changes);
        if (json.RootElement.ValueKind != JsonValueKind.Object) return [];
        return [.. json.RootElement.EnumerateObject().Select(p => p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() == 2 && Pair(p.Name)
            ? (p.Name, (JsonElement?)p.Value[0].Clone(), (JsonElement?)p.Value[1].Clone()) : p.Name == "before" ? ("Value", p.Value.Clone(), null) : (p.Name, null, p.Value.Clone()))
            .GroupBy(f => f.Item1 == "after" ? "Value" : f.Item1).Select(g => (g.Key, g.Select(f => f.Item2).FirstOrDefault(v => v is not null), g.Select(f => f.Item3).FirstOrDefault(v => v is not null)))];
    }

    /// <summary>Lists that happen to have two entries.</summary>
    private static bool Pair(string name) => name is not ("ids" or "issues" or "days" or "patterns" or "changes" or "Added" or "Removed" or "Same");

    private static string? Say(Names names, Clock clock, string entity, string field, JsonElement? value)
    {
        if (value is not { } v) return null;
        // that it changed is worth knowing, the value itself never leaves the server
        if (field.EndsWith("Hash", StringComparison.Ordinal)) return v.ValueKind == JsonValueKind.Null ? null : "•••";
        switch (v.ValueKind)
        {
            case JsonValueKind.Null or JsonValueKind.Undefined: return null;
            case JsonValueKind.True: return "Yes";
            case JsonValueKind.False: return "No";
            case JsonValueKind.Number:
                if (PointsTo(entity, field) is { } to && v.TryGetInt32(out var id)) return names[to, id] ?? $"{First(What(to))} {id}";
                if (ClockFields.Contains(field) && v.TryGetInt32(out var minutes)) return $"{minutes / 60 % 24:00}:{minutes % 60:00}";
                return v.GetDecimal().ToString("0.######", CultureInfo.InvariantCulture);
            case JsonValueKind.Array:
                var items = v.EnumerateArray().ToList();
                if (items.All(i => i.ValueKind == JsonValueKind.String)) return Short(string.Join(", ", items.Select(i => field == "Permissions" ? Permissions.All.FirstOrDefault(p => p.Key == i.GetString())?.Label ?? i.GetString() : i.GetString())));
                return field == "changes" ? Short(string.Join(", ", items.Select(i => i.ValueKind == JsonValueKind.Object ? string.Join(' ', i.EnumerateObject().Select(p => Say(names, clock, entity, p.Name, p.Value)).Where(s => s is not null)) : i.ToString()))) : $"{items.Count}";
            case JsonValueKind.Object:
                return Short(string.Join(", ", v.EnumerateObject().Select(p => (p.Name, Text: Say(names, clock, entity, p.Name, p.Value))).Where(p => p.Text is not null).Select(p => $"{First(Spaced(p.Name))} {p.Text}")));
            default:
                var text = v.GetString()!;
                if (text.Length == 0) return null;
                if (field == "PhotoId") return "a photo";
                if (Moment().IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at))
                    return text[^1] == 'Z' || text.LastIndexOfAny(['+', '-']) > 10 ? clock.ToLocal(at).ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) : DateTime.Parse(text, CultureInfo.InvariantCulture).ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
                if (text.Length == 10 && DateOnly.TryParseExact(text, "yyyy-MM-dd", out var day)) return day.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
                if (field == "Rest" && text.Length == 7 && text.All(char.IsAsciiDigit)) return text;
                return EnumWord().IsMatch(text) && field is "Mode" or "Hours" or "State" or "Gender" or "LeftReason" or "Kind" or "Family" ? First(Spaced(text)) : Short(text);
        }
    }

    /// <summary>Settings are kept as texts.</summary>
    private static string? Plainly(string? text) => text switch { "True" => "Yes", "False" => "No", _ => text };

    private static string Short(string text) => text.Length <= 400 ? text : text[..400] + " …";
    private static string First(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    private static string Spaced(string name) => Hump().Replace(name, " $1").ToLowerInvariant();
    private static string? Like(string? q) => string.IsNullOrWhiteSpace(q) ? null : $"%{q.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";

    [GeneratedRegex(@"of employee (\d+)")] private static partial Regex OfEmployee();
    [GeneratedRegex(@"of unit (\d+)")] private static partial Regex OfUnit();
    [GeneratedRegex(@"\b\d{4}-\d{2}-\d{2}\b")] private static partial Regex IsoDate();
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}")] private static partial Regex Moment();
    [GeneratedRegex("^[A-Z][A-Za-z]+$")] private static partial Regex EnumWord();
    [GeneratedRegex("(?<=[a-z])([A-Z])")] private static partial Regex Hump();
}
