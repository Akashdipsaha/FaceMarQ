using FaceMarq.People.Api;

namespace FaceMarq.People;

/// <summary>One row of the file after it was read: what it asks for, and what is wrong with it.</summary>
internal sealed class Draft(int row, Dictionary<string, string> cells)
{
    public int Row { get; } = row;
    public Dictionary<string, string> Cells { get; } = cells;
    public Employee? Person { get; set; }
    /// <summary>Only what differs from now. Null clears a value.</summary>
    public Dictionary<string, object?> Values { get; } = [];
    public Dictionary<string, string> Errors { get; } = [];
    public List<string> Changes { get; } = [];
    public string Action => Errors.Count > 0 ? "Wrong" : Person is null ? "Add" : Values.Count == 0 ? "Same" : "Update";
}

/// <summary>A department or other list entry that the file names and FaceMarQ does not know yet.</summary>
internal sealed record NewItem(ListKind Kind, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Reads people from an Excel file, says what is wrong cell by cell, and carries out what is right.</summary>
public sealed class Importer(Db db, Clock clock, PeopleWork work, TerminalLinks links, DayKeeper days)
{
    private const string Clear = "-";

    internal async Task<(List<Draft> Rows, List<ImportNew> News, List<ImportColumn> Columns)> Check(List<Dictionary<string, string>> file, ImportOptions options, Func<string, bool> can)
    {
        if (file.Count == 0) throw new Problem("There are no rows under the headings.");
        var headings = file.SelectMany(r => r.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        HashSet<string> used = [];
        var fields = headings.ToDictionary(h => h, h => (options.Columns is { } chosen && chosen.TryGetValue(h, out var f) ? f : ImportFields.Match(h)) is { } key && ImportFields.ByKey.ContainsKey(key) && used.Add(key) ? key : null, StringComparer.OrdinalIgnoreCase);
        List<ImportColumn> columns = [.. headings.Select(h => new ImportColumn(h, fields[h], file.Select(r => r.GetValueOrDefault(h, "")).FirstOrDefault(v => v != "")))];
        if (!used.Contains("empNo")) throw new Problem("No column holds the employee number. Choose which one does.", "columns");
        foreach (var key in used) if (ImportFields.ByKey[key] is { Needs: { } need } f && !can(need)) throw new Problem($"You may not import the column “{f.Label}”. Leave it out or ask your administrator.", "columns", 403);

        var rows = file.Select((r, i) => new Draft(i + 2, r.Where(c => fields[c.Key] is not null && c.Value != "").ToDictionary(c => fields[c.Key]!, c => c.Value))).ToList();
        var x = await Lookups.Load(db);
        var numbers = rows.Select(r => r.Cells.GetValueOrDefault("empNo", "").Trim().ToUpperInvariant()).Where(n => n != "").ToHashSet();
        var ids = x.Taken.Where(t => numbers.Contains(t.EmpNo.ToUpperInvariant())).Select(t => t.Id).ToList();
        var people = (await db.Employees.AsNoTracking().Include(e => e.Private).Where(e => ids.Contains(e.Id)).ToListAsync()).ToDictionary(e => e.EmpNo.ToUpperInvariant());
        var today = clock.Today;
        var rules = (await db.WorkRules.AsNoTracking().Where(r => ids.Contains(r.EmployeeId) && r.Since <= today).ToListAsync()).GroupBy(r => r.EmployeeId).ToDictionary(g => g.Key, g => g.MaxBy(r => r.Since)!);
        var papers = (await db.EmployeeDocuments.AsNoTracking().Where(d => ids.Contains(d.EmployeeId)).Select(d => new { d.EmployeeId, d.Kind, d.ValidUntil }).ToListAsync()).GroupBy(d => (d.EmployeeId, d.Kind)).ToDictionary(g => g.Key, g => g.Max(d => d.ValidUntil));
        Dictionary<(string Field, string Name), int> news = [];
        var create = options.Create.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var firstRow = new Dictionary<(string, string), int>();

        foreach (var row in rows)
        {
            var number = row.Cells.GetValueOrDefault("empNo", "").Trim().ToUpperInvariant();
            if (number == "") { row.Errors["empNo"] = "The employee number is missing."; continue; }
            row.Person = people.GetValueOrDefault(number);
            if (!firstRow.TryAdd(("empNo", number), row.Row)) row.Errors["empNo"] = $"This number is also in row {firstRow[("empNo", number)]}.";
            else if (row.Person is null && x.Taken.Any(t => t.EmpNo.Equals(number, StringComparison.OrdinalIgnoreCase))) row.Errors["empNo"] = "This number belongs to someone in a unit you cannot see.";
            else if (row.Person is null && options.Mode == "Update") row.Errors["empNo"] = "Nobody has this number yet. Choose “Add and update” to add them.";
            else if (row.Person is not null && options.Mode == "Add") row.Errors["empNo"] = $"{row.Person.Name} already has this number.";
            if (row.Person is null) Try(row, "empNo", () => row.Values["empNo"] = Clean.EmpNo(number));

            foreach (var (key, text) in row.Cells)
            {
                if (key == "empNo") continue;
                Try(row, key, () =>
                {
                    var value = text.Trim() == Clear ? null : Read(row, key, text, x, news, create, can);
                    if (value is null && (key is "name" or "unit" or "joinDate" or "mode" or "shift" or "rest" or "hours" or "lastDay" || ImportFields.PaperOf.ContainsKey(key))) throw new Problem("This cannot be cleared.");
                    row.Values[key] = value;
                });
            }
            Fits(row, options, x, rules, can);
            foreach (var (key, what) in new[] { ("deviceNo", "device number"), ("cardNo", "card"), ("aadhaar", "Aadhaar number") })
                if (row.Values.GetValueOrDefault(key) is { } v)
                {
                    if (!firstRow.TryAdd((key, Words.Show(v)), row.Row)) row.Errors[key] = $"This {what} is also in row {firstRow[(key, Words.Show(v))]}.";
                    else if (x.Owner(key, v) is { } owner && owner.Id != row.Person?.Id) row.Errors[key] = $"This {what} belongs to {(people.Values.Any(p => p.Id == owner.Id) || db.VisibleUnits is null || db.VisibleUnits.Contains(owner.UnitId) ? $"{owner.Name} ({owner.EmpNo})" : "someone in another unit")}.";
                }
            if (row.Person is not null) KeepChanges(row, rules, papers);
        }
        return (rows, [.. news.Select(n => new ImportNew(n.Key.Field, n.Key.Name, n.Value, can(Permissions.SetupLists))).OrderBy(n => n.Field).ThenBy(n => n.Name)], columns);
    }

    private static void Try(Draft row, string key, Action read)
    {
        try { read(); }
        catch (Problem p) { row.Errors.TryAdd(key, p.Message); }
    }

    private object? Read(Draft row, string key, string text, Lookups x, Dictionary<(string, string), int> news, HashSet<string> create, Func<string, bool> can)
    {
        DateOnly Day() => Words.Date(text) ?? throw new Problem("This is not a date. Write it like 27/12/2026.");
        bool Yes() => Words.YesNo(text) ?? throw new Problem("Write Yes or No.");
        T From<T>(IReadOnlyDictionary<T, string> words) where T : struct, Enum => Words.Pick(words, text) ?? throw new Problem($"Write one of: {string.Join(", ", words.Values)}.");
        if (ImportFields.PaperOf.ContainsKey(key)) return Day();
        if (ImportFields.ListOf.TryGetValue(key, out var kind))
        {
            var name = Clean.Text(text, 160, key)!;
            if (x.Items.TryGetValue((kind, name.ToUpperInvariant()), out var item)) return item;
            var known = news.Keys.FirstOrDefault(k => k.Item1 == key && k.Item2.Equals(name, StringComparison.OrdinalIgnoreCase));
            news[known.Item2 is null ? (key, name) : known] = news.GetValueOrDefault(known.Item2 is null ? (key, name) : known) + 1;
            if (create.Contains($"{key}|{name}") && can(Permissions.SetupLists)) return new NewItem(kind, known.Item2 ?? name);
            throw new Problem("This is not in the list yet. Tick it above, or correct the spelling.");
        }
        switch (key)
        {
            case "name": return Clean.Name(text);
            case "deviceNo": return long.TryParse(text, out var n) ? Clean.DeviceNo(n) : throw new Problem("Use a whole number.");
            case "cardNo": return Clean.Card(text);
            case "gender": return text.Trim().ToLowerInvariant() switch { "m" or "male" => Gender.Male, "f" or "female" => Gender.Female, "o" or "other" => Gender.Other, _ => throw new Problem("Write Male, Female or Other.") };
            case "birthDate": return Clean.Birth(Day(), clock.Today);
            case "joinDate": return Clean.Join(Day(), null, clock.Today);
            case "unitFrom" or "ruleFrom": return PeopleWork.CheckSince(Day(), clock.Today);
            case "lastDay": return Day() is var d && d > clock.Today.AddYears(1) ? throw new Problem("Check the year.") : d;
            case "phone": return Clean.Phone(text);
            case "email": return Clean.Email(text);
            case "phonePunch" or "late" or "overtime" or "onePunch" or "early": return Yes();
            case "unit": return x.Units.TryGetValue(text.Trim().ToUpperInvariant(), out var unit) ? unit : throw new Problem("There is no such unit, or you cannot see it.");
            case "mode": return Words.Pick(Words.Modes, text.Trim().ToLowerInvariant() switch { "auto" => "Automatic shifts", "fixed" => "Fixed shift", _ => text }) ?? throw new Problem($"Write one of: {string.Join(", ", Words.Modes.Values)}.");
            case "shift": return x.Shifts.TryGetValue(text.Trim().ToUpperInvariant(), out var shift) ? shift : throw new Problem("There is no shift with this code.");
            case "autoGroup": return x.Groups.TryGetValue(text.Trim().ToUpperInvariant(), out var group) ? group : throw new Problem("There is no group of shifts with this name.");
            case "holidays": return x.Calendars.TryGetValue(text.Trim().ToUpperInvariant(), out var calendar) ? calendar : throw new Problem("There is no holiday calendar with this name.");
            case "rest": return Words.ReadRest(text) ?? throw new Problem("Write it like: Sunday, 2nd and 4th Saturday.");
            case "hours": return From(Words.Hours);
            case "leavingReason": return From(Words.Reasons);
            case "aadhaar": return Clean.Aadhaar(text);
            case "uan": return Clean.Uan(text);
            case "panNo": return Clean.Pan(text);
            case "maritalStatus": return Clean.OneOf(text, Words.Marital, key);
            case "bloodGroup": return Clean.OneOf(text, Words.Blood, key);
            default: return Clean.Text(text, key == "address" ? 500 : key is "pfNo" or "esiNo" ? 40 : 200, key);
        }
    }

    /// <summary>Rules between the cells of a row.</summary>
    private void Fits(Draft row, ImportOptions options, Lookups x, Dictionary<int, WorkRule> rules, Func<string, bool> can)
    {
        var (v, e) = (row.Values, row.Errors);
        var person = row.Person;
        if (person is null)
        {
            if (!row.Cells.ContainsKey("name")) e["name"] = "The name is missing.";
            if (!row.Cells.ContainsKey("unit")) e["unit"] = "The unit is missing.";
            if (v.ContainsKey("lastDay")) e["lastDay"] = "Add the person first, then mark them as left.";
        }
        else if (v.TryGetValue("unit", out var to) && to is int unit && unit != person.UnitId)
        {
            if (!can(Permissions.PeopleMove)) e["unit"] = "You may not transfer people.";
            else if (person.State == EmployeeState.Left) e["unit"] = "This person has left and cannot be transferred.";
        }
        var join = v.GetValueOrDefault("joinDate") as DateOnly? ?? person?.JoinDate;
        if ((v.GetValueOrDefault("birthDate") as DateOnly? ?? person?.BirthDate) is { } birth && join < birth.AddYears(14)) e.TryAdd(v.ContainsKey("joinDate") ? "joinDate" : "birthDate", "The person would have joined before the age of 14.");
        if (v.GetValueOrDefault("unitFrom") is DateOnly since && since < join) e.TryAdd("unitFrom", "This is before the person joined.");
        if (v.ContainsKey("lastDay"))
        {
            if (person?.LeftOn is { } left && left.Equals(v["lastDay"])) { v.Remove("lastDay"); v.Remove("leavingReason"); }
            else if (person?.LeftOn is { } other) e.TryAdd("lastDay", $"Already marked as left on {Words.Show(other)}. Take them back first.");
            else if (v["lastDay"] is DateOnly last && last < join) e.TryAdd("lastDay", "This is before the person joined.");
            else if (v.GetValueOrDefault("leavingReason") is null && !e.ContainsKey("leavingReason")) e["leavingReason"] = "The reason is missing.";
        }
        else if (v.ContainsKey("leavingReason") && !e.ContainsKey("lastDay")) e["lastDay"] = "The last day is missing.";

        // a shift or a group says enough about the rule
        var touches = ImportFields.RuleKeys.Any(v.ContainsKey);
        if (v.GetValueOrDefault("shift") is not null && v.GetValueOrDefault("autoGroup") is not null) e.TryAdd("autoGroup", "Give a fixed shift or automatic shifts, not both.");
        if (!v.ContainsKey("mode") && v.GetValueOrDefault("shift") is not null) v["mode"] = ShiftMode.Fixed;
        else if (!v.ContainsKey("mode") && v.GetValueOrDefault("autoGroup") is not null) v["mode"] = ShiftMode.Auto;
        else if (person is null && !v.ContainsKey("mode") && !e.ContainsKey("shift") && !e.ContainsKey("autoGroup") && !e.ContainsKey("mode"))
        {
            var id = int.TryParse(options.DefaultRule.AsSpan(Math.Min(1, options.DefaultRule.Length)), out var n) ? n : 0;
            if (options.DefaultRule.StartsWith('s') && x.Shifts.ContainsValue(id)) (v["mode"], v["shift"]) = (ShiftMode.Fixed, id);
            else if (options.DefaultRule.StartsWith('g') && x.Groups.ContainsValue(id)) (v["mode"], v["autoGroup"]) = (ShiftMode.Auto, id);
            else v["mode"] = ShiftMode.Flexible;
        }
        var now = person is null ? null : rules.GetValueOrDefault(person.Id);
        if (v.GetValueOrDefault("mode") is ShiftMode.Fixed && v.GetValueOrDefault("shift") is null && now?.ShiftId is null) e.TryAdd("shift", "A fixed shift needs the code of the shift.");
        if (v.GetValueOrDefault("mode") is ShiftMode.Auto && v.GetValueOrDefault("autoGroup") is null && now?.AutoGroupId is null) e.TryAdd("autoGroup", "Automatic shifts need the name of the group.");
        if (person is not null && !touches) v.Remove("ruleFrom");
    }

    /// <summary>Drops what is as it was, and puts the rest into words for the preview.</summary>
    private void KeepChanges(Draft row, Dictionary<int, WorkRule> rules, Dictionary<(int, DocumentKind), DateOnly> papers)
    {
        var e = row.Person!;
        var rule = rules.GetValueOrDefault(e.Id);
        foreach (var (key, value) in row.Values.ToList())
        {
            var before = key switch
            {
                "name" => e.Name, "deviceNo" => e.DeviceNo, "cardNo" => e.CardNo, "gender" => e.Gender, "birthDate" => e.BirthDate, "joinDate" => e.JoinDate, "phone" => e.Phone, "email" => e.Email, "phonePunch" => e.MayPunchByPhone,
                "unit" => e.UnitId, "department" => e.DepartmentId, "designation" => e.DesignationId, "grade" => e.GradeId, "batch" => e.BatchId, "category" => e.CategoryId,
                "mode" => rule?.Mode, "shift" => rule?.ShiftId, "autoGroup" => rule?.AutoGroupId, "rest" => rule?.Rest, "holidays" => rule?.HolidayGroupId, "hours" => rule?.Hours, "late" => rule?.LateApplies, "overtime" => rule?.OvertimeApplies, "onePunch" => rule?.OnePunchIsEnough, "early" => rule?.EarlyArrivalCounts,
                "fatherName" => e.Private?.FatherName, "address" => e.Private?.Address, "emergencyContact" => e.Private?.EmergencyContact, "pfNo" => e.Private?.PfNo, "esiNo" => e.Private?.EsiNo, "uan" => e.Private?.Uan, "panNo" => e.Private?.PanNo, "maritalStatus" => e.Private?.MaritalStatus, "bloodGroup" => e.Private?.BloodGroup,
                "aadhaar" => value is string number && e.Private?.AadhaarHash == Vault.Fingerprint(number) ? number : e.Private?.AadhaarLast4,
                _ => ImportFields.PaperOf.TryGetValue(key, out var paper) && papers.TryGetValue((e.Id, paper), out var until) ? until : (object?)null,
            };
            if (Equals(before, value)) row.Values.Remove(key);
        }
        if (!row.Values.ContainsKey("unit")) row.Values.Remove("unitFrom");
        if (!ImportFields.RuleKeys.Any(row.Values.ContainsKey)) row.Values.Remove("ruleFrom");
        // private values are named, not shown
        row.Changes.AddRange(row.Values.Keys.Where(k => k is not ("unitFrom" or "ruleFrom" or "leavingReason") && row.Cells.ContainsKey(k)).Select(k => ImportFields.SecretKeys.Contains(k) ? ImportFields.ByKey[k].Label : $"{ImportFields.ByKey[k].Label}: {(row.Cells[k] == Clear ? "cleared" : row.Values[k] is DateOnly day ? Words.Show(day) : row.Cells[k])}"));
    }

    // ------------------------------------------------------------ carrying it out

    internal async Task<string> Run(List<Draft> rows, bool sendToTerminals, Progress progress, CancellationToken cancel)
    {
        var (added, updated, failed, done) = (0, 0, new List<string>(), 0);
        Dictionary<string, int> items = [];
        Dictionary<DateOnly, List<int>> touched = [];
        var total = rows.Count * 2;
        // numbers that later rows of the file ask for are not given to anybody else
        var nextDevice = Math.Max(await db.Employees.MaxAsync(e => e.DeviceNo, cancel) ?? 1000, rows.Max(r => r.Values.GetValueOrDefault("deviceNo") as long?) ?? 0) + 1;
        var month = new DateOnly(clock.Today.Year, clock.Today.Month, 1);
        foreach (var row in rows)
        {
            cancel.ThrowIfCancellationRequested();
            await using var t = await db.Database.BeginTransactionAsync(cancel);
            try
            {
                foreach (var item in row.Values.Values.OfType<NewItem>().Where(i => !items.ContainsKey($"{i.Kind}|{i.Name}")).ToList()) items[$"{item.Kind}|{item.Name}"] = await Create(item);
                foreach (var (key, value) in row.Values.ToList()) if (value is NewItem n) row.Values[key] = items[$"{n.Kind}|{n.Name}"];
                var (id, from) = row.Person is null ? await AddOne(row.Values, () => nextDevice++, sendToTerminals) : await UpdateOne(row.Person.Id, row.Values);
                await db.SaveChangesAsync(cancel);
                await t.CommitAsync(cancel);
                if (row.Person is null) { added++; if (from < month) from = month; } else updated++;
                if (from is { } day && day <= clock.Today) (touched.TryGetValue(day, out var list) ? list : touched[day] = []).Add(id);
            }
            catch (Exception e) when (e is Problem or DbUpdateException)
            {
                await t.RollbackAsync(CancellationToken.None);
                items.Clear();
                failed.Add($"row {row.Row}: {(e is Problem ? e.Message : "a number was taken in the meantime")}");
            }
            db.ChangeTracker.Clear();
            await progress.Report(++done, total);
        }
        var first = await db.Days.MinAsync(d => (DateOnly?)d.Date, cancel) ?? clock.Today;
        foreach (var (day, ids) in touched)
        {
            await days.Rebuild(ids, day < first ? first : day, clock.Today, null, cancel);
            done += ids.Count;
            await progress.Report(Math.Min(done, total), total);
        }
        db.Audit("Imported", "Employee", $"{added} people added and {updated} updated from Excel");
        await db.SaveChangesAsync(cancel);
        await progress.Report(total, total);
        List<string> said = [];
        if (added > 0) said.Add($"{added:N0} added");
        if (updated > 0) said.Add($"{updated:N0} updated");
        if (failed.Count > 0) said.Add($"{failed.Count:N0} left out ({string.Join("; ", failed.Take(5))}{(failed.Count > 5 ? " and more" : "")})");
        return $"Import finished: {(said.Count == 0 ? "nothing had to change" : string.Join(", ", said))}.";
    }

    private async Task<int> Create(NewItem x)
    {
        var name = x.Name.ToLower();
        if (await db.ListItems.FirstOrDefaultAsync(l => l.Kind == x.Kind && l.Name.ToLower() == name) is { } there) return there.Id;
        var code = new string([.. x.Name.ToUpperInvariant().Where(char.IsLetterOrDigit).Take(12)]);
        if (code == "") code = "NEW";
        var free = code;
        for (var n = 2; await db.ListItems.AnyAsync(l => l.Kind == x.Kind && l.Code == free); n++) free = $"{code}{n}";
        var item = db.ListItems.Add(new ListItem { Kind = x.Kind, Code = free, Name = x.Name }).Entity;
        await db.SaveChangesAsync();
        return item.Id;
    }

    private async Task<(int, DateOnly?)> AddOne(Dictionary<string, object?> v, Func<long> device, bool send)
    {
        var joined = v.GetValueOrDefault("joinDate") as DateOnly? ?? clock.Today;
        var unit = (int)v["unit"]!;
        var e = new Employee { EmpNo = (string)v["empNo"]!, Name = (string)v["name"]!, UnitId = unit, CreatedAt = clock.Utc, JoinDate = joined, DeviceNo = v.GetValueOrDefault("deviceNo") as long? ?? device() };
        Put(e, v);
        db.Employees.Add(e);
        await db.SaveChangesAsync();
        db.EmployeeUnits.Add(new EmployeeUnit { EmployeeId = e.Id, UnitId = unit, Since = joined, CreatedAt = clock.Utc, CreatedById = db.Actor.UserId });
        await work.SetRule(e.Id, Rule(new WorkRule(), v, joined));
        await Extras(e, v);
        if (send) await links.Send(e, await links.Of(unit));
        return (e.Id, joined);
    }

    private async Task<(int, DateOnly?)> UpdateOne(int id, Dictionary<string, object?> v)
    {
        var e = await db.Employees.SingleAsync(x => x.Id == id);
        var (joined, numbered) = (e.JoinDate, e.DeviceNo);
        DateOnly? from = null;
        void Earliest(DateOnly? d) { if (d is not null && (from is null || d < from)) from = d; }
        Put(e, v);
        if (e.DeviceNo != numbered) await links.Renumber(e, numbered);
        if (e.JoinDate != joined) { Earliest(await work.MoveStart(id, joined, e.JoinDate)); await db.SaveChangesAsync(); }
        if (v.TryGetValue("unit", out var unit)) Earliest(await work.MoveTo(e, await db.Units.SingleAsync(u => u.Id == (int)unit!), v.GetValueOrDefault("unitFrom") as DateOnly? ?? clock.Today, "From Excel"));
        if (ImportFields.RuleKeys.Any(v.ContainsKey))
        {
            var since = v.GetValueOrDefault("ruleFrom") as DateOnly? ?? clock.Today;
            var now = await db.WorkRules.AsNoTracking().Where(r => r.EmployeeId == id && r.Since <= since).OrderByDescending(r => r.Since).FirstOrDefaultAsync() ?? new WorkRule();
            Earliest(await work.SetRule(id, Rule(now, v, since)));
        }
        await Extras(e, v);
        if (v.GetValueOrDefault("lastDay") is DateOnly last) Earliest(await work.Leave(e, last, (LeavingReason)v["leavingReason"]!, "From Excel"));
        return (id, from);
    }

    private static void Put(Employee e, Dictionary<string, object?> v)
    {
        foreach (var (key, x) in v)
            switch (key)
            {
                case "name": e.Name = (string)x!; break;
                case "deviceNo": e.DeviceNo = x as long?; break;
                case "cardNo": e.CardNo = x as string; break;
                case "gender": e.Gender = x as Gender?; break;
                case "birthDate": e.BirthDate = x as DateOnly?; break;
                case "joinDate": e.JoinDate = x as DateOnly?; break;
                case "phone": e.Phone = x as string; break;
                case "email": e.Email = x as string; break;
                case "phonePunch": e.MayPunchByPhone = x is true; break;
                case "department": e.DepartmentId = x as int?; break;
                case "designation": e.DesignationId = x as int?; break;
                case "grade": e.GradeId = x as int?; break;
                case "batch": e.BatchId = x as int?; break;
                case "category": e.CategoryId = x as int?; break;
            }
    }

    private static WorkRule Rule(WorkRule now, Dictionary<string, object?> v, DateOnly since)
    {
        var r = PeopleWork.Copy(now, since);
        if (v.GetValueOrDefault("mode") is ShiftMode mode) r.Mode = mode;
        if (v.TryGetValue("shift", out var shift)) r.ShiftId = shift as int?;
        if (v.TryGetValue("autoGroup", out var group)) r.AutoGroupId = group as int?;
        if (r.Mode != ShiftMode.Fixed) r.ShiftId = null;
        if (r.Mode != ShiftMode.Auto) r.AutoGroupId = null;
        if (v.GetValueOrDefault("rest") is string rest) r.Rest = rest;
        if (v.TryGetValue("holidays", out var calendar)) r.HolidayGroupId = calendar as int?;
        if (v.GetValueOrDefault("hours") is HoursMode hours) r.Hours = hours;
        if (v.TryGetValue("late", out var late)) r.LateApplies = late is true;
        if (v.TryGetValue("overtime", out var overtime)) r.OvertimeApplies = overtime is true;
        if (v.TryGetValue("onePunch", out var one)) r.OnePunchIsEnough = one is true;
        if (v.TryGetValue("early", out var early)) r.EarlyArrivalCounts = early is true;
        return r;
    }

    private async Task Extras(Employee e, Dictionary<string, object?> v)
    {
        foreach (var (key, kind) in ImportFields.PaperOf)
            if (v.GetValueOrDefault(key) is DateOnly until) db.EmployeeDocuments.Add(new EmployeeDocument { EmployeeId = e.Id, Kind = kind, ValidUntil = until, Note = "From Excel" });
        if (!ImportFields.SecretKeys.Any(v.ContainsKey)) return;
        var p = await db.EmployeePrivates.FirstOrDefaultAsync(x => x.EmployeeId == e.Id) ?? db.EmployeePrivates.Add(new EmployeePrivate { EmployeeId = e.Id }).Entity;
        string? Text(string key, string? before) => v.TryGetValue(key, out var x) ? x as string : before;
        PeopleWork.Fill(p, new PrivateInput(Text("fatherName", p.FatherName), Text("address", p.Address), Text("emergencyContact", p.EmergencyContact), Text("pfNo", p.PfNo), Text("esiNo", p.EsiNo), Text("uan", p.Uan), Text("panNo", p.PanNo),
            v.TryGetValue("aadhaar", out var number) ? number as string ?? "" : null, Text("maritalStatus", p.MaritalStatus), Text("bloodGroup", p.BloodGroup)));
    }

    // ------------------------------------------------------------ what names mean

    private sealed record Taken(int Id, string EmpNo, long? DeviceNo, string? CardNo, string Name, int UnitId);

    private sealed class Lookups
    {
        public required List<Taken> Taken { get; init; }
        public required Dictionary<string, int> Units { get; init; }
        public required Dictionary<(ListKind, string), int> Items { get; init; }
        public required Dictionary<string, int> Shifts { get; init; }
        public required Dictionary<string, int> Groups { get; init; }
        public required Dictionary<string, int> Calendars { get; init; }
        public required Dictionary<long, Taken> Devices { get; init; }
        public required Dictionary<string, Taken> Cards { get; init; }
        public required Dictionary<string, int> Aadhaar { get; init; }

        public Taken? Owner(string key, object v) => key switch
        {
            "deviceNo" => Devices.GetValueOrDefault((long)v), "cardNo" => Cards.GetValueOrDefault((string)v),
            _ => Aadhaar.TryGetValue(Vault.Fingerprint((string)v), out var id) ? Taken.First(t => t.Id == id) : null,
        };

        public static async Task<Lookups> Load(Db db)
        {
            // numbers are unique in the whole company; names of people in foreign units are not shown
            var taken = await db.Employees.IgnoreQueryFilters().AsNoTracking().Select(e => new Taken(e.Id, e.EmpNo, e.DeviceNo, e.CardNo, e.Name, e.UnitId)).ToListAsync();
            // a code beats a name when both exist
            Dictionary<string, int> Both(IEnumerable<(int Id, string? Code, string Name)> rows) { var all = rows.ToList(); return all.Select(r => (Key: r.Code, r.Id)).Concat(all.Select(r => (Key: (string?)r.Name, r.Id))).Where(r => r.Key is not null).DistinctBy(r => r.Key!.ToUpperInvariant()).ToDictionary(r => r.Key!.ToUpperInvariant(), r => r.Id); }
            var items = await db.ListItems.AsNoTracking().Where(l => l.ArchivedAt == null).ToListAsync();
            return new Lookups
            {
                Taken = taken, Devices = taken.Where(t => t.DeviceNo is not null).ToDictionary(t => t.DeviceNo!.Value), Cards = taken.Where(t => t.CardNo is not null).ToDictionary(t => t.CardNo!),
                Aadhaar = (await db.EmployeePrivates.AsNoTracking().Where(p => p.AadhaarHash != null).Select(p => new { p.AadhaarHash, p.EmployeeId }).ToListAsync()).DistinctBy(p => p.AadhaarHash).ToDictionary(p => p.AadhaarHash!, p => p.EmployeeId),
                Units = Both((await db.Units.AsNoTracking().Where(u => u.ArchivedAt == null).ToListAsync()).Select(u => (u.Id, (string?)u.Code, u.Name))),
                Items = items.GroupBy(i => i.Kind).SelectMany(g => Both(g.Select(i => (i.Id, (string?)i.Code, i.Name))).Select(p => (Key: (g.Key, p.Key), p.Value))).ToDictionary(p => p.Key, p => p.Value),
                Shifts = Both((await db.Shifts.AsNoTracking().Where(s => s.ArchivedAt == null).ToListAsync()).Select(s => (s.Id, (string?)s.Code, s.Name))),
                Groups = Both((await db.AutoGroups.AsNoTracking().ToListAsync()).Select(g => (g.Id, (string?)null, g.Name))), Calendars = Both((await db.HolidayGroups.AsNoTracking().Where(g => g.ArchivedAt == null).ToListAsync()).Select(g => (g.Id, (string?)null, g.Name))),
            };
        }
    }
}
