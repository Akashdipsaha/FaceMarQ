using FaceMarq.People.Api;

namespace FaceMarq.People;

/// <summary>
/// Every change to a person, for one or many, from the pages or from Excel. The methods change the records and
/// return the first day that has to be worked out again; <see cref="Finish"/> saves and does that.
/// </summary>
public sealed class PeopleWork(Db db, DayKeeper days, Clock clock, Tasks tasks, TerminalLinks terminals, PeopleFinder finder, Files files)
{
    public DateOnly Today => clock.Today;

    /// <summary>Loads people through the user's units, so one foreign number refuses the whole request.</summary>
    internal async Task<List<Employee>> Load(IReadOnlyList<int> ids)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0) throw new Problem("Choose at least one person.");
        if (wanted.Count > 5000) throw new Problem("Please choose at most 5,000 people at once.");
        var people = await db.Employees.Where(e => wanted.Contains(e.Id)).OrderBy(e => e.Name).ToListAsync();
        return people.Count == wanted.Count ? people : throw Problem.NotFound("person");
    }

    internal async Task<Employee> One(int id) => await db.Employees.FirstOrDefaultAsync(e => e.Id == id) ?? throw Problem.NotFound("person");

    /// <summary>Saves, and works the days out again from the earliest change on. Large amounts go to the background.</summary>
    internal async Task<int?> Finish(IReadOnlyCollection<int> ids, DateOnly? from)
    {
        await db.SaveChangesAsync();
        if (from is not { } start || ids.Count == 0) return null;
        // nothing is made for years before FaceMarQ had any attendance
        var first = await db.Days.IgnoreQueryFilters().MinAsync(d => (DateOnly?)d.Date) ?? Today;
        if (start < first) start = first;
        if (start > Today) return null;
        if (ids.Count <= 200 && (long)ids.Count * (Today.DayNumber - start.DayNumber + 1) <= 12_000) { await days.Rebuild(ids, start, Today); return null; }
        return await tasks.Start("days", "Working days out again", db.Actor.UserId, async (services, progress, cancel) =>
        {
            await services.GetRequiredService<DayKeeper>().Rebuild(ids, start, services.GetRequiredService<Clock>().Today, progress, cancel);
            return $"The days of {ids.Count:N0} {(ids.Count == 1 ? "person" : "people")} are up to date.";
        });
    }

    // ------------------------------------------------------------ details

    /// <summary>Checks and copies the details that every user with "people.edit" may change.</summary>
    internal async Task<DateOnly?> Fill(Employee e, PersonInput x)
    {
        var (number, device, card, name) = (Clean.EmpNo(x.EmpNo), Clean.DeviceNo(x.DeviceNo), Clean.Card(x.CardNo), Clean.Name(x.Name));
        var birth = x.BirthDate == e.BirthDate ? x.BirthDate : Clean.Birth(x.BirthDate, Today);
        var join = Clean.Join(x.JoinDate, birth, Today);
        if (e.LeftOn is { } left && join > left) throw new Problem("This is after the person's last day.", "joinDate");
        foreach (var d in await Doubles(new DuplicateInput(e.Id, number, device, card, null, null, null, null)))
            if (d.Stops) throw new Problem(d.Message, d.Field, 409);
        await Listed(ListKind.Department, x.DepartmentId, e.DepartmentId, "departmentId");
        await Listed(ListKind.Designation, x.DesignationId, e.DesignationId, "designationId");
        await Listed(ListKind.Grade, x.GradeId, e.GradeId, "gradeId");
        await Listed(ListKind.Batch, x.BatchId, e.BatchId, "batchId");
        await Listed(ListKind.Category, x.CategoryId, e.CategoryId, "categoryId");
        var (joined, numbered) = (e.JoinDate, e.DeviceNo);
        (e.EmpNo, e.DeviceNo, e.CardNo, e.Name, e.Gender, e.BirthDate, e.JoinDate) = (number, device, card, name, x.Gender, birth, join);
        (e.Email, e.Phone, e.MayPunchByPhone) = (Clean.Email(x.Email), Clean.Phone(x.Phone), x.MayPunchByPhone);
        (e.DepartmentId, e.DesignationId, e.GradeId, e.BatchId, e.CategoryId) = (x.DepartmentId, x.DesignationId, x.GradeId, x.BatchId, x.CategoryId);
        if (e.Id == 0) return null;
        if (numbered != device) await terminals.Renumber(e, numbered);
        return joined == join ? null : await MoveStart(e.Id, joined, join);
    }

    private async Task Listed(ListKind kind, int? id, int? before, string field)
    {
        if (id is null || id == before) return;
        if (!await db.ListItems.AnyAsync(l => l.Id == id && l.Kind == kind && l.ArchivedAt == null)) throw new Problem("Choose an entry from the list.", field);
    }

    /// <summary>The first unit and the first rule start on the day of joining, so they move with it.</summary>
    internal async Task<DateOnly?> MoveStart(int id, DateOnly? before, DateOnly? after)
    {
        if (after is not { } to) return before;
        var units = await db.EmployeeUnits.Where(u => u.EmployeeId == id).OrderBy(u => u.Since).Take(2).ToListAsync();
        if (Moves(units.Select(u => u.Since).ToList()))
        {
            db.EmployeeUnits.Remove(units[0]);
            db.EmployeeUnits.Add(new EmployeeUnit { EmployeeId = id, Since = to, UnitId = units[0].UnitId, Note = units[0].Note, CreatedAt = units[0].CreatedAt, CreatedById = units[0].CreatedById });
        }
        var rules = await db.WorkRules.Where(r => r.EmployeeId == id).OrderBy(r => r.Since).Take(2).ToListAsync();
        if (Moves(rules.Select(r => r.Since).ToList()))
        {
            db.WorkRules.Remove(rules[0]);
            db.WorkRules.Add(Copy(rules[0], to));
        }
        return before < to ? before : to;

        bool Moves(List<DateOnly> since) => since.Count > 0 && since[0] != to && (since[0] == before || since[0] > to) && (since.Count == 1 || since[1] > to);
    }

    internal static WorkRule Copy(WorkRule r, DateOnly since) => new()
    {
        EmployeeId = r.EmployeeId, Since = since, Mode = r.Mode, ShiftId = r.ShiftId, AutoGroupId = r.AutoGroupId, Rest = r.Rest, HolidayGroupId = r.HolidayGroupId, Hours = r.Hours,
        LateApplies = r.LateApplies, OvertimeApplies = r.OvertimeApplies, OnePunchIsEnough = r.OnePunchIsEnough, EarlyArrivalCounts = r.EarlyArrivalCounts,
    };

    internal static void Fill(EmployeePrivate p, PrivateInput x)
    {
        (p.FatherName, p.Address, p.EmergencyContact) = (Clean.Text(x.FatherName, 200, "fatherName"), Clean.Text(x.Address, 500, "address"), Clean.Text(x.EmergencyContact, 200, "emergencyContact"));
        (p.PfNo, p.EsiNo, p.Uan, p.PanNo) = (Clean.Text(x.PfNo, 40, "pfNo"), Clean.Text(x.EsiNo, 40, "esiNo"), Clean.Uan(x.Uan), Clean.Pan(x.PanNo));
        (p.MaritalStatus, p.BloodGroup) = (Clean.OneOf(x.MaritalStatus, Words.Marital, "maritalStatus"), Clean.OneOf(x.BloodGroup, Words.Blood, "bloodGroup"));
        if (x.Aadhaar is null) return;
        var number = Clean.Aadhaar(x.Aadhaar);
        (p.AadhaarLast4, p.AadhaarHash) = number is null ? (null, null) : (number[^4..], Vault.Fingerprint(number));
    }

    /// <summary>Who else has these numbers. Looks at every unit, because the numbers are unique in the whole company.</summary>
    internal async Task<List<Duplicate>> Doubles(DuplicateInput x)
    {
        List<Duplicate> found = [];
        var seen = db.VisibleUnits;
        async Task Look(string field, string what, bool stops, IQueryable<Employee> same)
        {
            var hit = await same.IgnoreQueryFilters().AsNoTracking().Where(e => e.Id != x.Id).OrderBy(e => e.State).Select(e => new { e.Id, e.Name, e.EmpNo, e.UnitId, e.State, e.LeftOn }).FirstOrDefaultAsync();
            if (hit is null) return;
            var mine = seen is null || seen.Contains(hit.UnitId);
            var who = mine ? $"{hit.Name} ({hit.EmpNo})" : "someone in another unit";
            found.Add(new(field, $"{what} {who}{(hit.State == EmployeeState.Left && mine ? $", who left on {Words.Show(hit.LeftOn)}. You can take them back instead" : "")}.", stops, mine ? hit.Id : null));
        }
        if (Clean.Text(x.EmpNo, 40, "empNo")?.ToUpperInvariant() is { } number) await Look("empNo", "This number belongs to", true, db.Employees.Where(e => e.EmpNo.ToUpper() == number));
        if (x.DeviceNo is { } device) await Look("deviceNo", "This device number belongs to", true, db.Employees.Where(e => e.DeviceNo == device));
        if (Clean.Card(x.CardNo) is { } card) await Look("cardNo", "This card belongs to", true, db.Employees.Where(e => e.CardNo == card));
        if (Clean.Aadhaar(x.Aadhaar) is { } aadhaar) { var hash = Vault.Fingerprint(aadhaar); await Look("aadhaar", "This Aadhaar number belongs to", true, db.Employees.Where(e => e.Private!.AadhaarHash == hash)); }
        if (new string([.. (x.Phone ?? "").Where(char.IsAsciiDigit)]) is { Length: >= 10 } phone) { var last = $"%{phone[^10..]}"; await Look("phone", "The same phone number is used by", false, db.Employees.Where(e => EF.Functions.ILike(e.Phone!.Replace(" ", "").Replace("-", ""), last))); }
        if (Clean.Text(x.Name, 200, "name")?.ToLowerInvariant() is { } name && x.BirthDate is { } birth) await Look("name", "The same name and birth date belong to", false, db.Employees.Where(e => e.Name.ToLower() == name && e.BirthDate == birth));
        return found;
    }

    // ------------------------------------------------------------ working rules

    internal async Task<WorkRule> Rule(RuleInput x, DateOnly since)
    {
        string rest;
        try { rest = RestDays.Parse(x.Rest).Text; } catch (FormatException) { throw new Problem("These weekly offs cannot be read.", "rest"); }
        if (rest.Split(';').Count(p => p.Length == 1) == 7) throw new Problem("At least one day of the week has to be a working day.", "rest");
        if (x.Mode == ShiftMode.Fixed && !await db.Shifts.AnyAsync(s => s.Id == x.ShiftId)) throw new Problem("Choose the shift.", "shiftId");
        if (x.Mode == ShiftMode.Auto && !await db.AutoGroups.AnyAsync(g => g.Id == x.AutoGroupId)) throw new Problem("Choose the group of shifts.", "autoGroupId");
        if (x.HolidayGroupId is { } h && !await db.HolidayGroups.AnyAsync(g => g.Id == h)) throw new Problem("Choose a holiday calendar from the list.", "holidayGroupId");
        return new WorkRule
        {
            Since = since, Mode = x.Mode, ShiftId = x.Mode == ShiftMode.Fixed ? x.ShiftId : null, AutoGroupId = x.Mode == ShiftMode.Auto ? x.AutoGroupId : null, Rest = rest, HolidayGroupId = x.HolidayGroupId, Hours = x.Hours,
            LateApplies = x.LateApplies, OvertimeApplies = x.OvertimeApplies, OnePunchIsEnough = x.OnePunchIsEnough, EarlyArrivalCounts = x.EarlyArrivalCounts,
        };
    }

    internal static DateOnly CheckSince(DateOnly? since, DateOnly today) => since is not { } d ? throw new Problem("Choose the first day.", "since") : d > today.AddYears(1) || d.Year < 1950 ? throw new Problem("Check the year of this date.", "since") : d;

    /// <summary>Puts the rule in place from its date on. An entry of the same date is replaced.</summary>
    internal async Task<DateOnly> SetRule(int id, WorkRule rule, DateOnly? replaces = null)
    {
        var there = await db.WorkRules.Where(r => r.EmployeeId == id && (r.Since == rule.Since || r.Since == replaces)).ToListAsync();
        foreach (var other in there.Where(r => r.Since != rule.Since)) db.WorkRules.Remove(other);
        var fresh = Copy(rule, rule.Since);
        fresh.EmployeeId = id;
        if (there.FirstOrDefault(r => r.Since == rule.Since) is { } same) db.Entry(same).CurrentValues.SetValues(fresh);
        else db.WorkRules.Add(fresh);
        return replaces < rule.Since ? replaces.Value : rule.Since;
    }

    // ------------------------------------------------------------ units

    /// <summary>Returns null when the person already belongs there on that day.</summary>
    internal async Task<DateOnly?> MoveTo(Employee e, Unit to, DateOnly since, string? note)
    {
        var rows = await db.EmployeeUnits.Where(u => u.EmployeeId == e.Id).OrderBy(u => u.Since).ToListAsync();
        var before = rows.LastOrDefault(u => u.Since <= since);
        if (before?.UnitId == to.Id) return null;
        await RefuseClosed(before?.UnitId ?? to.Id, to.Id, since, rows.FirstOrDefault(u => u.Since > since)?.Since);
        var same = rows.FirstOrDefault(u => u.Since == since);
        // going back to the unit before undoes the transfer
        if (same is not null && rows.LastOrDefault(u => u.Since < since)?.UnitId == to.Id) db.EmployeeUnits.Remove(same);
        else if (same is not null) (same.UnitId, same.Note, same.CreatedAt, same.CreatedById) = (to.Id, note, clock.Utc, db.Actor.UserId);
        else db.EmployeeUnits.Add(new EmployeeUnit { EmployeeId = e.Id, UnitId = to.Id, Since = since, Note = note, CreatedAt = clock.Utc, CreatedById = db.Actor.UserId });
        db.Audit("Transferred", "Employee", $"{e.EmpNo} · {e.Name}", e.Id, new Dictionary<string, object?[]> { ["Unit"] = [before is null ? null : (await finder.UnitNames()).GetValueOrDefault(before.UnitId), to.Name], ["From"] = [null, since.ToString("yyyy-MM-dd")], ["Note"] = [null, note] });
        if (since <= Today && !rows.Any(u => u.Since > since && u.Since <= Today)) await Arrive(e, to.Id);
        return since;
    }

    /// <summary>Days of a closed month stay with the unit that was paid for them, so nobody is moved out of it or into it.</summary>
    /// <param name="until">First day of the next transfer, which this one does not reach.</param>
    internal async Task RefuseClosed(int from, int to, DateOnly since, DateOnly? until)
    {
        var first = new DateOnly(since.Year, since.Month, 1);
        // without the unit filter: the closed month of a unit this user does not see counts too
        var closed = await db.MonthLocks.IgnoreQueryFilters().Where(l => (l.UnitId == from || l.UnitId == to) && l.Month >= first && (until == null || l.Month < until)).OrderByDescending(l => l.Month).Select(l => new { l.Month, l.Unit!.Name }).FirstOrDefaultAsync();
        if (closed is not null) throw new Problem($"{closed.Month.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)} is closed for {closed.Name}. Reopen the month first, or choose a day after it.", "since", 409);
    }

    /// <summary>The unit of today changes: on the day of a transfer, or at once when it lies in the past.</summary>
    internal async Task Arrive(Employee e, int unitId)
    {
        if (e.UnitId == unitId) return;
        e.UnitId = unitId;
        if (e.State == EmployeeState.Active) await terminals.Move(e, unitId);
    }

    // ------------------------------------------------------------ leaving and coming back

    internal async Task<DateOnly?> Leave(Employee e, DateOnly lastDay, LeavingReason reason, string? note)
    {
        if (e.State == EmployeeState.Left || e.LeftOn is not null) throw new Problem($"{e.Name} is already marked as left on {Words.Show(e.LeftOn)}.", "lastDay", 409);
        if (lastDay < e.JoinDate) throw new Problem($"This is before {e.Name} joined.", "lastDay");
        var back = await db.Leavings.Where(l => l.EmployeeId == e.Id && l.ReturnedOn > lastDay).OrderByDescending(l => l.ReturnedOn).FirstOrDefaultAsync();
        // the same last day again means that the return was a mistake
        if (back is not null && back.LeftOn != lastDay) throw new Problem($"{e.Name} came back on {Words.Show(back.ReturnedOn)}. Choose that day or a later one.", "lastDay");
        if (back is not null) (back.ReturnedOn, back.Reason, back.Note) = (null, reason, note);
        else db.Leavings.Add(new Leaving { EmployeeId = e.Id, LeftOn = lastDay, Reason = reason, Note = note, CreatedAt = clock.Utc, CreatedById = db.Actor.UserId });
        (e.LeftOn, e.LeftReason) = (lastDay, reason);
        foreach (var r in await db.Requests.IgnoreQueryFilters().Include(r => r.Steps).Where(r => r.EmployeeId == e.Id && r.FirstDay > lastDay && (r.State == RequestState.Waiting || r.State == RequestState.SentBack)).ToListAsync()) // the person was checked
        {
            (r.State, r.DecidedAt) = (RequestState.Withdrawn, clock.Utc);
            r.Steps.Add(new RequestStep { Level = r.Level, Action = "Withdrawn", UserId = db.Actor.UserId, Note = "The person leaves before this day.", At = clock.Utc });
        }
        db.RosterDays.RemoveRange(await db.RosterDays.IgnoreQueryFilters().Where(r => r.EmployeeId == e.Id && r.Date > lastDay).ToListAsync());
        if (lastDay < Today) await Gone(e);
        return lastDay.AddDays(1);
    }

    /// <summary>The day after the last one: terminals and the account forget the person.</summary>
    internal async Task Gone(Employee e)
    {
        e.State = EmployeeState.Left;
        await terminals.Remove(e, _ => true, e.DeviceNo, keepUnsavedFaces: false, ask: true);
        if (await db.Users.FirstOrDefaultAsync(u => u.EmployeeId == e.Id && !u.Disabled && !u.Role!.IsAdmin) is { } user) user.Disabled = true;
    }

    internal async Task<DateOnly?> Return(Employee e, DateOnly on)
    {
        if (e.LeftOn is not { } left) throw new Problem($"{e.Name} has not left.", "on");
        if (on < left) throw new Problem($"This is before the last day, {Words.Show(left)}.", "on");
        if (on > Today) throw new Problem("Take people back on the day they return.", "on");
        var last = await db.Leavings.Where(l => l.EmployeeId == e.Id && l.ReturnedOn == null).OrderByDescending(l => l.Id).FirstOrDefaultAsync();
        // without a day in between the person never really left
        if (on <= left.AddDays(1)) { if (last is not null) db.Leavings.Remove(last); on = left.AddDays(1); }
        else if (last is not null) last.ReturnedOn = on;
        else db.Leavings.Add(new Leaving { EmployeeId = e.Id, LeftOn = left, Reason = e.LeftReason ?? LeavingReason.Inactive, ReturnedOn = on, CreatedAt = clock.Utc, CreatedById = db.Actor.UserId });
        (e.State, e.LeftOn, e.LeftReason) = (EmployeeState.Active, null, null);
        await terminals.Send(e, await terminals.Of(e.UnitId));
        return on;
    }

    // ------------------------------------------------------------ erasing

    /// <summary>Removes everything that says who this was. Days and punch times stay under the employee number.</summary>
    internal async Task Erase(int id)
    {
        var e = await One(id);
        if (e.State != EmployeeState.Left) throw new Problem("Mark the person as left first. Only then can their data be erased.", status: 409);
        await using var t = await db.Database.BeginTransactionAsync();
        await DayKeeper.Lock(db, [id]);
        await terminals.Remove(e, _ => true, e.DeviceNo, keepUnsavedFaces: false, ask: false);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        // from here on the person was checked, and rows of days in earlier units belong to them as well
        var pictures = await db.StoredFiles.Where(f => f.EmployeeId == id).Select(f => f.Id).ToListAsync();
        await db.Punches.IgnoreQueryFilters().Where(p => p.EmployeeId == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.PhotoId, (Guid?)null).SetProperty(p => p.Latitude, (double?)null).SetProperty(p => p.Longitude, (double?)null).SetProperty(p => p.Note, (string?)null));
        await db.PunchIssues.IgnoreQueryFilters().Where(p => p.EmployeeId == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.PhotoId, (Guid?)null).SetProperty(p => p.Name, (string?)null).SetProperty(p => p.Note, (string?)null));
        await db.Faces.IgnoreQueryFilters().Where(f => f.EmployeeId == id).ExecuteDeleteAsync();
        await db.DeviceTemplates.IgnoreQueryFilters().Where(f => f.EmployeeId == id).ExecuteDeleteAsync();
        await db.EmployeePrivates.Where(p => p.EmployeeId == id).ExecuteDeleteAsync();
        await db.EmployeeDocuments.IgnoreQueryFilters().Where(d => d.EmployeeId == id).ExecuteDeleteAsync();
        await db.EmployeeUnits.Where(u => u.EmployeeId == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Note, (string?)null));
        await db.Leavings.IgnoreQueryFilters().Where(l => l.EmployeeId == id).ExecuteUpdateAsync(s => s.SetProperty(l => l.Note, (string?)null));
        await db.Requests.IgnoreQueryFilters().Where(r => r.EmployeeId == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Reason, "Erased"));
        await db.Employees.IgnoreQueryFilters().Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Name, "Erased person").SetProperty(x => x.DeviceNo, (long?)null).SetProperty(x => x.CardNo, (string?)null)
            .SetProperty(x => x.Gender, (Gender?)null).SetProperty(x => x.BirthDate, (DateOnly?)null).SetProperty(x => x.Email, (string?)null).SetProperty(x => x.Phone, (string?)null).SetProperty(x => x.PinHash, (string?)null).SetProperty(x => x.PhotoId, (Guid?)null).SetProperty(x => x.BlockReason, (string?)null).SetProperty(x => x.MayPunchByPhone, false));
        // an administrator's account is only cut loose, or the last one could lock everybody out
        foreach (var user in await db.Users.AsNoTracking().Include(u => u.Role).Where(u => u.EmployeeId == id).ToListAsync())
        {
            if (user.Role!.IsAdmin) { await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmployeeId, (int?)null)); continue; }
            // past the change tracker, because the trail would keep the old name
            var (account, number) = ($"erased-{user.Id}", user.Id.ToString());
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmployeeId, (int?)null).SetProperty(u => u.Disabled, true).SetProperty(u => u.Name, account).SetProperty(u => u.DisplayName, "Erased person").SetProperty(u => u.PasswordHash, (string?)null));
            await db.Sessions.Where(x => x.UserId == user.Id).ExecuteDeleteAsync();
            await db.SignIns.Where(x => x.Name.ToLower() == user.Name.ToLower()).ExecuteUpdateAsync(s => s.SetProperty(x => x.Name, account));
            await db.AuditEntries.Where(a => a.Entity == "User" && a.EntityId == number).ExecuteUpdateAsync(s => s.SetProperty(a => a.Title, $"user {account}").SetProperty(a => a.Changes, (string?)null));
            await db.AuditEntries.Where(a => a.UserId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.UserName, e.EmpNo));
        }
        // the trail keeps who did what and when, but no longer whom by name nor the old values
        var tail = $" of employee {id}";
        var rules = $"{id},";
        await db.AuditEntries.Where(a => a.Entity == "Employee" && a.EntityId == id.ToString()).ExecuteUpdateAsync(s => s.SetProperty(a => a.Title, e.EmpNo).SetProperty(a => a.Changes, (string?)null));
        await db.AuditEntries.Where(a => a.Entity == "EmployeePrivate" && a.EntityId == id.ToString() || a.Entity == "EmployeeDocument" && a.Title.EndsWith(tail) || a.Entity == "WorkRule" && a.EntityId!.StartsWith(rules)).ExecuteUpdateAsync(s => s.SetProperty(a => a.Changes, (string?)null));
        db.Audit("Erased personal data", "Employee", e.EmpNo, id);
        await db.SaveChangesAsync();
        await t.CommitAsync();
        // last, because a deleted file cannot be rolled back
        await files.Remove(db, pictures);
    }
}
