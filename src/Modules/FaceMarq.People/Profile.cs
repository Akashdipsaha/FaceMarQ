using System.Text.Json;
using FaceMarq.People.Api;

namespace FaceMarq.People;

/// <summary>One person: what the tabs of the profile show, and the details that are changed there.</summary>
internal static class Profile
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/{id:int}", async (int id, Db db, Me me, PeopleFinder finder, PeopleWork work) =>
        {
            var e = await work.One(id);
            var row = (await finder.Rows([id]))[0];
            var p = me.Can(Permissions.PeoplePrivate) ? await db.EmployeePrivates.AsNoTracking().FirstOrDefaultAsync(x => x.EmployeeId == id) : null;
            List<string> filled = p is null ? [] : [.. new (string Name, string? Value)[] { ("fatherName", p.FatherName), ("address", p.Address), ("emergencyContact", p.EmergencyContact), ("pfNo", p.PfNo), ("esiNo", p.EsiNo), ("uan", p.Uan), ("panNo", p.PanNo), ("aadhaar", p.AadhaarLast4), ("maritalStatus", p.MaritalStatus), ("bloodGroup", p.BloodGroup) }.Where(x => x.Value is not null).Select(x => x.Name)];
            return new PersonDetail(row, e.DepartmentId, e.DesignationId, e.GradeId, e.BatchId, e.CategoryId, e.PinHash is not null, e.BlockReason,
                e.LeftOn is null ? null : await db.Leavings.Where(l => l.EmployeeId == id && l.ReturnedOn == null).OrderByDescending(l => l.Id).Select(l => l.Note).FirstOrDefaultAsync(),
                await db.Users.Where(u => u.EmployeeId == id).Select(u => u.Name).FirstOrDefaultAsync(), await db.EmployeeDocuments.CountAsync(d => d.EmployeeId == id), await db.TerminalPeople.CountAsync(t => t.EmployeeId == id),
                me.Can(Permissions.PeoplePrivate) ? filled : null, e.CreatedAt);
        }).Needs(Permissions.PeopleView);

        api.MapGet("/{id:int}/month", async (int id, DateOnly month, Db db, PeopleWork work, Clock clock, Settings settings) =>
        {
            await work.One(id);
            var from = new DateOnly(month.Year, month.Month, 1);
            var to = from.AddMonths(1).AddDays(-1);
            var days = await db.Days.AsNoTracking().Include(d => d.Shift).Include(d => d.PlannedShift).Include(d => d.LeaveType).Where(d => d.EmployeeId == id && d.Date >= from && d.Date <= to).OrderBy(d => d.Date).ToListAsync();
            var moment = Moment.Of(clock, settings);
            var rows = days.ConvertAll(d => new PersonDay(d.Date, d.Symbol, d.Code, d.IsRest, d.IsHoliday, d.LeaveType?.Name, d.LeaveDays, d.Shift?.Code, d.FirstIn, d.LastOut, d.LateMinutes, d.EarlyMinutes, d.Excused, d.WorkMinutes, d.OvertimeMinutes, d.Corrected, moment.AtWork(d)));
            var last = await db.Punches.AsNoTracking().Where(p => p.EmployeeId == id && p.State != PunchState.Removed).OrderByDescending(p => p.At).Take(8)
                .Select(p => new PersonPunch(p.At, p.Direction, db.Terminals.Where(t => t.Id == p.TerminalId).Select(t => t.Name).FirstOrDefault(), p.Source, p.Verified, p.State)).ToListAsync();
            return new PersonMonth(rows, DayFacts.Sum(days.Select(d => DayFacts.Of(d, moment)), moment.Today), rows.Where(d => !d.Excused).Sum(d => d.LateMinutes), last);
        }).Needs(Permissions.TimeView);

        api.MapGet("/new", async (int unitId, Db db, TerminalLinks links) =>
        {
            if (!await db.Units.AnyAsync(u => u.Id == unitId)) throw Problem.NotFound("unit");
            // the newest numbers of the unit show how it counts
            var recent = await db.Employees.AsNoTracking().Where(e => e.UnitId == unitId).OrderByDescending(e => e.Id).Take(60).Select(e => e.EmpNo).ToListAsync();
            if (recent.Count == 0) recent = await db.Employees.AsNoTracking().OrderByDescending(e => e.Id).Take(60).Select(e => e.EmpNo).ToListAsync();
            var best = recent.Select(Split).Where(x => x.Digits.Length > 0).GroupBy(x => x.Head).OrderByDescending(g => g.Count()).FirstOrDefault();
            var head = best?.Key ?? "";
            // numbers are unique in the whole company, so taken ones of other units count too
            var taken = await db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => e.EmpNo.StartsWith(head)).Select(e => e.EmpNo).ToListAsync();
            var top = taken.Select(Split).Where(x => x.Head == head && x.Digits.Length is > 0 and < 16).DefaultIfEmpty((Head: head, Digits: "1000")).MaxBy(x => long.Parse(x.Digits));
            var device = (await db.Employees.IgnoreQueryFilters().MaxAsync(e => e.DeviceNo) ?? 1000) + 1;
            return new NumberSuggestion(head + (long.Parse(top.Digits) + 1).ToString().PadLeft(top.Digits.Length, '0'), device, (await links.Of(unitId)).Count);
        }).Needs(Permissions.PeopleEdit);

        // the numbers go in the body, because addresses end up in logs
        api.MapPost("/duplicates", async (DuplicateInput x, PeopleWork work) => await work.Doubles(x)).Needs(Permissions.PeopleEdit);

        api.MapPost("", async (NewPersonInput x, Db db, Me me, PeopleWork work, TerminalLinks links, Clock clock) =>
        {
            var unit = x.UnitId is null ? throw new Problem("Choose the unit.", "unitId") : await db.Units.FirstOrDefaultAsync(u => u.Id == x.UnitId && u.ArchivedAt == null) ?? throw Problem.NotFound("unit");
            if (x.Person.JoinDate is not { } joined) throw new Problem("Choose the first day of work.", "joinDate");
            var e = new Employee { EmpNo = "", Name = "", UnitId = unit.Id, CreatedAt = clock.Utc };
            await work.Fill(e, x.Person);
            var rule = await work.Rule(x.Rule, joined);
            e.Rules.Add(rule);
            e.Units.Add(new EmployeeUnit { UnitId = unit.Id, Since = joined, CreatedAt = clock.Utc, CreatedById = db.Actor.UserId });
            if (x.Private is { } secret && me.Can(Permissions.PeoplePrivate))
            {
                await RefuseSameAadhaar(work, null, secret.Aadhaar);
                e.Private = new EmployeePrivate();
                PeopleWork.Fill(e.Private, secret);
            }
            db.Employees.Add(e);
            await db.SaveChangesAsync();
            if (x.SendToTerminals) await links.Send(e, await links.Of(unit.Id));
            // earlier months are not filled with absences of someone FaceMarQ did not know
            var month = new DateOnly(clock.Today.Year, clock.Today.Month, 1);
            await work.Finish([e.Id], joined > month ? joined : month);
            return new Created(e.Id);
        }).Needs(Permissions.PeopleEdit);

        api.MapPut("/{id:int}", async (int id, PersonInput x, PeopleWork work) =>
        {
            var e = await work.One(id);
            await work.Finish([id], await work.Fill(e, x));
            return Results.NoContent();
        }).Needs(Permissions.PeopleEdit);

        // showing is a POST because it leaves a trace
        api.MapPost("/{id:int}/private/show", async (int id, Db db, PeopleWork work) =>
        {
            var e = await work.One(id);
            var p = await db.EmployeePrivates.AsNoTracking().FirstOrDefaultAsync(x => x.EmployeeId == id) ?? new EmployeePrivate();
            db.Audit("Looked at", "EmployeePrivate", $"private details of {e.EmpNo} · {e.Name}", id);
            await db.SaveChangesAsync();
            return new PrivateDetails(p.FatherName, p.Address, p.EmergencyContact, p.PfNo, p.EsiNo, p.Uan, p.PanNo, p.AadhaarLast4, p.MaritalStatus, p.BloodGroup);
        }).Needs(Permissions.PeoplePrivate);

        api.MapPut("/{id:int}/private", async (int id, PrivateInput x, Db db, Me me, PeopleWork work) =>
        {
            if (!me.Can(Permissions.PeopleEdit)) throw new Problem("You may see private details, but not change them.", status: 403);
            await work.One(id);
            await RefuseSameAadhaar(work, id, x.Aadhaar);
            var p = await db.EmployeePrivates.FirstOrDefaultAsync(y => y.EmployeeId == id) ?? db.EmployeePrivates.Add(new EmployeePrivate { EmployeeId = id }).Entity;
            PeopleWork.Fill(p, x);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.PeoplePrivate);

        api.MapPost("/{id:int}/photo", async (int id, HttpRequest request, Db db, PeopleWork work, Files files) =>
        {
            var e = await work.One(id);
            if (!request.HasFormContentType || (await request.ReadFormAsync()).Files.FirstOrDefault() is not { } sent) throw new Problem("Choose a picture.");
            if (sent.Length > Files.Largest) throw new Problem("The picture is larger than 8 MB.");
            using var memory = new MemoryStream();
            await sent.CopyToAsync(memory);
            var bytes = memory.ToArray();
            var before = e.PhotoId;
            e.PhotoId = await files.Add(db, bytes, Files.PictureType(bytes), "photo", id);
            await db.SaveChangesAsync();
            if (before is { } old) await files.Remove(db, [old]);
            return Results.NoContent();
        }).Needs(Permissions.PeopleEdit);

        api.MapDelete("/{id:int}/photo", async (int id, Db db, PeopleWork work, Files files) =>
        {
            var e = await work.One(id);
            if (e.PhotoId is not { } old) return Results.NoContent();
            e.PhotoId = null;
            await db.SaveChangesAsync();
            await files.Remove(db, [old]);
            return Results.NoContent();
        }).Needs(Permissions.PeopleEdit);

        api.MapPut("/{id:int}/pin", async (int id, PinInput x, Db db, PeopleWork work) =>
        {
            var e = await work.One(id);
            string? hash = null;
            if (x.Pin is { Length: > 0 } pin)
            {
                if (pin.Length is < 4 or > 8 || !pin.All(char.IsAsciiDigit)) throw new Problem("Use 4 to 8 digits.", "pin");
                if (pin.Distinct().Count() < 2 || "01234567890".Contains(pin) || "09876543210".Contains(pin)) throw new Problem("This PIN is too easy to guess.", "pin");
                hash = Passwords.Hash(pin);
            }
            // written past the change tracker, because the audit trail would keep the hash, and a short PIN can be guessed from it
            await db.Employees.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.PinHash, hash));
            db.Audit(hash is null ? "Removed PIN" : "Set PIN", "Employee", $"{e.EmpNo} · {e.Name}", id);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.PeopleEdit);

        api.MapGet("/{id:int}/rules", async (int id, Db db, PeopleWork work) =>
        {
            await work.One(id);
            return (await db.WorkRules.AsNoTracking().Include(r => r.Shift).Include(r => r.AutoGroup).Include(r => r.HolidayGroup).Where(r => r.EmployeeId == id).OrderByDescending(r => r.Since).ToListAsync()).Select(PeopleFinder.Show).ToList();
        }).Needs(Permissions.PeopleView);

        api.MapPut("/{id:int}/rules", async (int id, RuleInput x, Db db, PeopleWork work) =>
        {
            await work.One(id);
            var since = PeopleWork.CheckSince(x.Since, work.Today);
            if (x.Replaces is { } old && old != since && await db.WorkRules.AnyAsync(r => r.EmployeeId == id && r.Since == since)) throw new Problem("There is already an entry from this date.", "since", 409);
            var from = await work.SetRule(id, await work.Rule(x, since), x.Replaces);
            return new PeopleChanged(1, 0, await work.Finish([id], from));
        }).Needs(Permissions.PeopleEdit);

        api.MapDelete("/{id:int}/rules/{since}", async (int id, DateOnly since, Db db, PeopleWork work) =>
        {
            await work.One(id);
            var rows = await db.WorkRules.Where(r => r.EmployeeId == id).ToListAsync();
            var row = rows.FirstOrDefault(r => r.Since == since) ?? throw Problem.NotFound("entry");
            if (rows.Count == 1) throw new Problem("Everybody needs one working rule. Change this one instead.", status: 409);
            db.WorkRules.Remove(row);
            return new PeopleChanged(1, 0, await work.Finish([id], since));
        }).Needs(Permissions.PeopleEdit);

        api.MapGet("/{id:int}/units", async (int id, Db db, PeopleFinder finder, PeopleWork work) =>
        {
            await work.One(id);
            var names = await finder.UnitNames();
            var rows = await db.EmployeeUnits.AsNoTracking().Where(u => u.EmployeeId == id).OrderByDescending(u => u.Since).Select(u => new { u.Since, u.UnitId, u.Note, u.CreatedAt, By = db.Users.Where(x => x.Id == u.CreatedById).Select(x => x.DisplayName).FirstOrDefault() }).ToListAsync();
            return new PersonUnits([.. rows.Select(u => new PersonUnitRow(u.Since, u.UnitId, names.GetValueOrDefault(u.UnitId, ""), u.Note, u.CreatedAt, u.By))],
                await db.Leavings.AsNoTracking().Where(l => l.EmployeeId == id).OrderByDescending(l => l.LeftOn).Select(l => new LeavingRow(l.LeftOn, l.Reason, l.Note, l.ReturnedOn)).ToListAsync());
        }).Needs(Permissions.PeopleView);

        api.MapDelete("/{id:int}/units/{since}", async (int id, DateOnly since, Db db, PeopleFinder finder, PeopleWork work) =>
        {
            var e = await work.One(id);
            var rows = await db.EmployeeUnits.Where(u => u.EmployeeId == id).OrderBy(u => u.Since).ToListAsync();
            var row = rows.FirstOrDefault(r => r.Since == since) ?? throw Problem.NotFound("transfer");
            if (row == rows[0]) throw new Problem("This is the person's first unit. Transfer them instead.", status: 409);
            await work.RefuseClosed(row.UnitId, rows[rows.IndexOf(row) - 1].UnitId, since, rows.FirstOrDefault(r => r.Since > since)?.Since);
            db.EmployeeUnits.Remove(row);
            var names = await finder.UnitNames();
            db.Audit("Cancelled transfer", "Employee", $"{e.EmpNo} · {e.Name}", id, new Dictionary<string, object?[]> { ["Unit"] = [names.GetValueOrDefault(row.UnitId), null], ["From"] = [since.ToString("yyyy-MM-dd"), null] });
            if (rows.LastOrDefault(r => r != row && r.Since <= work.Today) is { } now) await work.Arrive(e, now.UnitId);
            return new PeopleChanged(1, 0, await work.Finish([id], since));
        }).Needs(Permissions.PeopleMove);

        api.MapGet("/{id:int}/terminals", async (int id, Db db, Clock clock, Settings settings, PeopleWork work) =>
        {
            await work.One(id);
            var quiet = clock.Utc.AddMinutes(-settings.Int("terminals.quiet"));
            // someone who moved may still be on a terminal of a unit the user does not see
            return await db.TerminalPeople.IgnoreQueryFilters().AsNoTracking().Where(p => p.EmployeeId == id).OrderBy(p => p.Terminal!.Name).Select(p => new PersonTerminal(p.TerminalId, p.Terminal!.Name, p.Terminal.Unit!.Name, p.State, p.HasFace, p.Terminal.LastSeen > quiet, p.UpdatedAt,
                db.TerminalJobs.Where(j => j.TerminalId == p.TerminalId && j.EmployeeId == id && (j.State == JobState.Waiting || j.State == JobState.Sent)).OrderBy(j => j.Id).Select(j => (string?)j.Kind.ToString()).FirstOrDefault(), p.Terminal.Family == TerminalFamily.Kiosk)).ToListAsync();
        }).Needs(Permissions.PeopleView);

        // here as well as on the device's page: after a transfer the device may belong to a unit this user does not see
        api.MapDelete("/{id:int}/terminals/{terminal:int}", async (int id, int terminal, Db db, PeopleWork work, TerminalLinks links) =>
        {
            var e = await work.One(id);
            if (!await db.TerminalPeople.IgnoreQueryFilters().AnyAsync(p => p.EmployeeId == id && p.TerminalId == terminal && p.Terminal!.Family != TerminalFamily.Kiosk)) throw Problem.NotFound("device");
            await links.TakeOff(e, terminal);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.TerminalsSend);

        api.MapGet("/{id:int}/history", async (int id, int? page, Db db, Me me, PeopleFinder finder, PeopleWork work) => await History(id, Math.Max(1, page ?? 1), db, me, finder, work)).Needs(Permissions.PeopleEdit, Permissions.AuditView);
    }

    private static (string Head, string Digits) Split(string number)
    {
        var at = number.Length;
        while (at > 0 && char.IsAsciiDigit(number[at - 1])) at--;
        return (number[..at], number[at..]);
    }

    private static async Task RefuseSameAadhaar(PeopleWork work, int? id, string? aadhaar)
    {
        if (string.IsNullOrWhiteSpace(aadhaar)) return;
        if ((await work.Doubles(new DuplicateInput(id, null, null, null, null, aadhaar, null, null))).FirstOrDefault() is { } same) throw new Problem(same.Message, "aadhaar", 409);
    }

    private static readonly HashSet<string> Personal = ["AadhaarLast4", "MaritalStatus", "BloodGroup"];

    private static async Task<Page<HistoryRow>> History(int id, int page, Db db, Me me, PeopleFinder finder, PeopleWork work)
    {
        await work.One(id);
        var (key, prefix, tail) = (id.ToString(), $"{id},", $" of employee {id}");
        var found = db.AuditEntries.AsNoTracking().Where(a => (a.Entity == "Employee" || a.Entity == "EmployeePrivate") && a.EntityId == key || a.Entity == "WorkRule" && a.EntityId!.StartsWith(prefix) || a.Entity == "EmployeeDocument" && a.Title.EndsWith(tail));
        const int many = 30;
        var rows = await found.OrderByDescending(a => a.Id).Skip((page - 1) * many).Take(many).ToListAsync();
        var units = await finder.UnitNames();
        var lists = await db.ListItems.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.Name);
        var shifts = await db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id, s => $"{s.Name} ({s.Code})");
        var groups = await db.AutoGroups.AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.Name);
        var calendars = await db.HolidayGroups.AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.Name);

        string Value(string field, JsonElement v)
        {
            if (v.ValueKind == JsonValueKind.Null) return "";
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n))
            {
                var name = field switch { "UnitId" => units.GetValueOrDefault(n), "ShiftId" => shifts.GetValueOrDefault(n), "AutoGroupId" => groups.GetValueOrDefault(n), "HolidayGroupId" => calendars.GetValueOrDefault(n), "DepartmentId" or "DesignationId" or "GradeId" or "BatchId" or "CategoryId" => lists.GetValueOrDefault(n), _ => null };
                if (name is not null) return name;
            }
            if (v.ValueKind is JsonValueKind.True or JsonValueKind.False) return v.GetBoolean() ? "Yes" : "No";
            var text = v.ToString();
            if (field == "Rest") return Words.Rest(text);
            return Enum.TryParse<ShiftMode>(text, out var mode) && field == "Mode" ? Words.Modes[mode] : Enum.TryParse<HoursMode>(text, out var hours) && field == "Hours" ? Words.Hours[hours] : Enum.TryParse<LeavingReason>(text, out var why) && field == "LeftReason" ? Words.Reasons[why]
                : Enum.TryParse<DocumentKind>(text, out var kind) && field == "Kind" ? Words.Documents[kind] : text;
        }

        List<HistoryRow> shown = [];
        foreach (var a in rows)
        {
            List<string[]> values = [];
            if (a.Changes is { } json)
                foreach (var p in JsonDocument.Parse(json).RootElement.EnumerateObject())
                {
                    if (p.Value.ValueKind != JsonValueKind.Array || p.Name is "PhotoId" or "PinHash" or "AadhaarHash" or "CreatedAt" or "EmployeeId" || p.Name == "UnitId" && a.Action == "Changed") continue;
                    var hide = Personal.Contains(p.Name) && !me.Can(Permissions.PeoplePrivate);
                    var (before, after) = (Value(p.Name, p.Value[0]), Value(p.Name, p.Value[1]));
                    if (before == "" && after == "" || a.Action == "Added" && after is "" or "No") continue;
                    values.Add([p.Name, hide && before != "" ? "•••" : before, hide && after != "" ? "•••" : after]);
                }
            var photo = a.Entity == "Employee" && a.Action == "Changed" && a.Changes?.Contains("\"PhotoId\"") == true;
            if (a.Entity == "Employee" && a.Action == "Changed" && values.Count == 0 && !photo) continue;
            var what = a.Entity switch { "WorkRule" => "Working rule" + (a.EntityId!.Split(',') is [_, var since] && DateOnly.TryParse(since, System.Globalization.CultureInfo.InvariantCulture, out var d) ? $" from {Words.Show(d)}" : ""), "EmployeePrivate" => "Private details", "EmployeeDocument" => "Document", _ => photo && values.Count == 0 ? "Photo" : "Details" };
            shown.Add(new(a.Id, a.At, a.UserName, a.Action, what, values));
        }
        return new Page<HistoryRow>(shown, await found.CountAsync());
    }
}
