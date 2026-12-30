using FaceMarq.Time.Api;

namespace FaceMarq.Time;

/// <summary>Shifts, automatic shift groups and overtime slabs.</summary>
internal static class Shifts
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/shifts", async (Db db, Clock clock) =>
        {
            var today = clock.Today;
            var used = await db.Employees.Where(e => e.State == EmployeeState.Active).Select(e => db.WorkRules.Where(r => r.EmployeeId == e.Id && r.Since <= today).OrderByDescending(r => r.Since).Select(r => r.ShiftId).FirstOrDefault())
                .Where(s => s != null).GroupBy(s => s).Select(g => new { Id = g.Key!.Value, Count = g.Count() }).ToDictionaryAsync(g => g.Id, g => g.Count);
            var groups = await db.AutoGroups.AsNoTracking().Include(g => g.Windows).OrderBy(g => g.Name).ToListAsync();
            return (await db.Shifts.AsNoTracking().OrderBy(s => s.ArchivedAt != null).ThenBy(s => s.StartsAt).ThenBy(s => s.Code).ToListAsync())
                .Select(s => new ShiftRow(s.Id, s.Code, s.Name, s.StartsAt, s.EndsAt, s.LateAfter, s.LateFrom, s.EarlyBefore, s.ArchivedAt != null, used.GetValueOrDefault(s.Id), [.. groups.Where(g => g.Windows.Any(w => w.ShiftId == s.Id)).Select(g => g.Name)])).ToList();
        }).Needs(Permissions.TimeSetup);

        api.MapPost("/shifts", async (ShiftInput input, Db db) =>
        {
            var shift = new Shift { Code = "", Name = "" };
            await Fill(db, shift, input);
            db.Shifts.Add(shift);
            await db.SaveChangesAsync();
            return new SetupSaved(shift.Id, false);
        }).Needs(Permissions.TimeSetup);

        api.MapPut("/shifts/{id:int}", async (int id, ShiftInput input, Db db) =>
        {
            var shift = await db.Shifts.FindAsync(id) ?? throw Problem.NotFound("shift");
            var before = shift.ToTimes();
            await Fill(db, shift, input);
            if (input.Archived && await db.AutoGroups.Where(g => g.DefaultShiftId == id || g.Windows.Any(w => w.ShiftId == id)).Select(g => g.Name).FirstOrDefaultAsync() is { } group)
                throw new Problem($"The automatic group \"{group}\" still uses this shift. Take it out there first.", "archived");
            await db.SaveChangesAsync();
            return new SetupSaved(id, before with { Code = shift.Code } != shift.ToTimes());
        }).Needs(Permissions.TimeSetup);

        /* ------------------------------------------------------------------ automatic groups */

        api.MapGet("/auto-groups", async (Db db, Clock clock) =>
        {
            var today = clock.Today;
            var used = await db.Employees.Where(e => e.State == EmployeeState.Active).Select(e => db.WorkRules.Where(r => r.EmployeeId == e.Id && r.Since <= today).OrderByDescending(r => r.Since).Select(r => r.AutoGroupId).FirstOrDefault())
                .Where(g => g != null).GroupBy(g => g).Select(g => new { Id = g.Key!.Value, Count = g.Count() }).ToDictionaryAsync(g => g.Id, g => g.Count);
            return (await db.AutoGroups.AsNoTracking().Include(g => g.Windows).Include(g => g.Shifts).OrderBy(g => g.Name).AsSplitQuery().ToListAsync())
                .Select(g => new AutoGroupRow(g.Id, g.Name, g.DefaultShiftId, [.. g.Windows.OrderBy(w => w.FromTime).Select(w => new WindowRow(w.FromTime, w.ToTime, w.ShiftId))], [.. g.Shifts.Select(s => new OutLimitRow(s.ShiftId, s.OutLimit))], used.GetValueOrDefault(g.Id))).ToList();
        }).Needs(Permissions.TimeSetup);

        api.MapPost("/auto-groups", async (AutoGroupInput input, Db db) =>
        {
            var group = new AutoGroup { Name = "" };
            await Fill(db, group, input);
            db.AutoGroups.Add(group);
            await db.SaveChangesAsync();
            return new SetupSaved(group.Id, false);
        }).Needs(Permissions.TimeSetup);

        api.MapPut("/auto-groups/{id:int}", async (int id, AutoGroupInput input, Db db) =>
        {
            var group = await db.AutoGroups.Include(g => g.Windows).Include(g => g.Shifts).AsSplitQuery().FirstOrDefaultAsync(g => g.Id == id) ?? throw Problem.NotFound("group");
            var before = Signature(group);
            await using var transaction = await db.Database.BeginTransactionAsync();
            await Fill(db, group, input);
            var changed = before != Signature(group);
            // the windows are not part of the audit trail by themselves
            if (changed) db.Audit("Changed", nameof(AutoGroup), $"automatic shifts {group.Name}", id, new { windows = new[] { before, Signature(group) } });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return new SetupSaved(id, changed);
        }).Needs(Permissions.TimeSetup);

        api.MapDelete("/auto-groups/{id:int}", async (int id, Db db) =>
        {
            var group = await db.AutoGroups.FindAsync(id) ?? throw Problem.NotFound("group");
            var used = await db.WorkRules.Where(r => r.AutoGroupId == id).Select(r => r.EmployeeId).Distinct().CountAsync();
            if (used > 0) throw new Problem($"{used} people have or had this group in their rules. Give them another one first.", status: 409);
            db.AutoGroups.Remove(group);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.TimeSetup);

        // the engine itself answers, so the tester cannot disagree with the attendance
        api.MapPost("/auto-groups/test", async (AutoTestInput input, Db db, Clock clock, Settings settings) =>
        {
            if (input.At is < 0 or >= 1440) throw new Problem("Enter a time between 00:00 and 23:59.", "at");
            var shifts = (await db.Shifts.AsNoTracking().ToListAsync()).ToDictionary(s => s.Id);
            var group = new AutoShifts(input.DefaultShiftId, [.. input.Windows.OrderBy(w => w.From).Select(w => new ShiftWindow(w.From, w.To, w.ShiftId))], input.OutLimits.DistinctBy(o => o.ShiftId).ToDictionary(o => o.ShiftId, o => o.Minutes));
            var engine = new Engine(shifts.ToDictionary(s => s.Key, s => s.Value.ToTimes()), settings.Policy([]));
            var at = clock.Today.ToDateTime(TimeOnly.MinValue).AddMinutes(input.At);
            var day = engine.Replay(_ => new PersonRules { Mode = ShiftMode.Auto, Group = group }, _ => new DayPlan(null, false, false), [at]).Single(d => d.Punches.Count > 0);
            var shift = day.ShiftId is { } id ? shifts.GetValueOrDefault(id) : null;
            int? until = shift is null ? null : (shift.EndsAt + group.OutLimits.GetValueOrDefault(shift.Id)) % 1440;
            return new AutoTestResult(shift?.Id, group.Windows.Any(w => w.From <= input.At && input.At <= w.To), day.Date < clock.Today, day.LateMinutes, until);
        }).Needs(Permissions.TimeSetup);

        /* ------------------------------------------------------------------- overtime slabs */

        api.MapGet("/overtime-slabs", async (Db db, Settings settings) => new OvertimeSetup(Enum.TryParse<OvertimeBasis>(settings.Text("time.overtime"), out var basis) ? basis : OvertimeBasis.ByHoursMode, settings.Int("time.overtimeMinimum"),
            await db.OvertimeRanges.AsNoTracking().OrderBy(o => o.FromMinutes).Select(o => new SlabRow(o.FromMinutes, o.ToMinutes, o.Counts)).ToListAsync())).Needs(Permissions.TimeSetup);

        api.MapPut("/overtime-slabs", async (SlabRow[] input, Db db) =>
        {
            if (input.Length > 100) throw new Problem("Use at most 100 slabs.");
            var list = input.OrderBy(s => s.From).ToList();
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].From < 0 || list[i].To < list[i].From || list[i].To > 1440) throw new Problem($"The slab from {list[i].From} to {list[i].To} minutes is not a range within a day.", "slabs");
                if (list[i].Counts is < 0 or > 1440) throw new Problem($"The slab from {list[i].From} minutes must count between 0 and 1,440 minutes.", "slabs");
                if (i > 0 && list[i].From <= list[i - 1].To) throw new Problem($"The slabs from {list[i - 1].From} and from {list[i].From} minutes overlap.", "slabs");
            }
            var stored = await db.OvertimeRanges.ToListAsync();
            var same = stored.Where(o => list.Contains(new SlabRow(o.FromMinutes, o.ToMinutes, o.Counts))).ToList();
            db.OvertimeRanges.RemoveRange(stored.Except(same));
            var fresh = list.Where(s => !same.Any(o => new SlabRow(o.FromMinutes, o.ToMinutes, o.Counts) == s)).ToList();
            db.OvertimeRanges.AddRange(fresh.Select(s => new OvertimeRange { FromMinutes = s.From, ToMinutes = s.To, Counts = s.Counts }));
            await db.SaveChangesAsync();
            return new SetupSaved(0, fresh.Count > 0 || same.Count < stored.Count);
        }).Needs(Permissions.TimeSetup);
    }

    private static async Task Fill(Db db, Shift shift, ShiftInput input)
    {
        var (code, name) = ((input.Code ?? "").Trim().ToUpperInvariant(), (input.Name ?? "").Trim());
        if (code.Length is 0 or > 20) throw new Problem("Enter a code of at most 20 characters, such as A or G1.", "code");
        // these words mean something else in the roster file
        if (code is "WO" or "OFF" or "W/O" or "-" or "AUTO") throw new Problem($"{code} is kept for the roster. Choose another code.", "code");
        if (name.Length is 0 or > 100) throw new Problem("Enter a name.", "name");
        if (await db.Shifts.AnyAsync(s => s.Id != shift.Id && s.Code == code)) throw new Problem("This code is already used.", "code");
        (shift.Code, shift.Name) = (code, name);
        shift.ArchivedAt = input.Archived ? shift.ArchivedAt ?? DateTimeOffset.UtcNow : null;
        if (!input.Timed) { (shift.StartsAt, shift.EndsAt, shift.LateAfter, shift.LateFrom, shift.EarlyBefore) = (0, 0, null, null, null); return; }

        if (input.StartsAt is not (>= 0 and < 1440 and var start)) throw new Problem("Enter when the shift starts.", "startsAt");
        if (input.EndsAt is not (>= 0 and < 1440 and var end)) throw new Problem("Enter when the shift ends.", "endsAt");
        if (start == end) throw new Problem("The shift ends when it starts. Turn off fixed times if there are none.", "endsAt");
        var late = input.LateAfter ?? start;
        if (late < start || late >= 1440) throw new Problem("The end of the grace time must be between the start and midnight.", "lateAfter");
        var from = input.LateFrom ?? start;
        if (from < start || from > late) throw new Problem("Count from the start of the shift, the end of the grace time, or in between.", "lateFrom");
        if (input.EarlyBefore is not (null or >= 0 and < 1440)) throw new Problem("Enter a time between 00:00 and 23:59.", "earlyBefore");
        (shift.StartsAt, shift.EndsAt, shift.LateAfter, shift.LateFrom, shift.EarlyBefore) = (start, end, late, from, input.EarlyBefore ?? end);
    }

    private static async Task Fill(Db db, AutoGroup group, AutoGroupInput input)
    {
        var name = (input.Name ?? "").Trim();
        if (name.Length is 0 or > 100) throw new Problem("Enter a name.", "name");
        if (await db.AutoGroups.AnyAsync(g => g.Id != group.Id && g.Name.ToLower() == name.ToLower())) throw new Problem("This name is already used.", "name");
        var windows = input.Windows.OrderBy(w => w.From).ToList();
        if (windows.Count is 0 or > 48) throw new Problem("Add at least one window.", "windows");
        for (var i = 0; i < windows.Count; i++)
        {
            if (windows[i].From < 0 || windows[i].To > 1439 || windows[i].To < windows[i].From) throw new Problem($"The window from {Scope.Time(Math.Clamp(windows[i].From, 0, 1439))} is not a period within a day.", "windows");
            if (i > 0 && windows[i].From <= windows[i - 1].To) throw new Problem($"The windows from {Scope.Time(windows[i - 1].From)} and {Scope.Time(windows[i].From)} overlap.", "windows");
        }
        var ids = windows.Select(w => w.ShiftId).Append(input.DefaultShiftId).Distinct().ToArray();
        if (await db.Shifts.CountAsync(s => ids.Contains(s.Id) && s.EarlyBefore != null) != ids.Length) throw new Problem("Choose shifts with fixed times.", ids.Contains(input.DefaultShiftId) && input.DefaultShiftId == 0 ? "defaultShiftId" : "windows");
        if (input.OutLimits.Any(o => o.Minutes is < 0 or > 960)) throw new Problem("Allow between 0 and 16 hours after the end of a shift.", "outLimits");
        (group.Name, group.DefaultShiftId) = (name, input.DefaultShiftId);
        // saved first, so that a window may take the place of one that goes
        group.Windows.Clear();
        group.Shifts.Clear();
        if (group.Id != 0) await db.SaveChangesAsync();
        group.Windows.AddRange(windows.Select(w => new AutoWindow { FromTime = w.From, ToTime = w.To, ShiftId = w.ShiftId }));
        group.Shifts.AddRange(ids.Select(id => new AutoShift { ShiftId = id, OutLimit = input.OutLimits.FirstOrDefault(o => o.ShiftId == id)?.Minutes ?? 240 }));
    }

    private static string Signature(AutoGroup g) => $"default {g.DefaultShiftId}; " + string.Join(", ", g.Windows.OrderBy(w => w.FromTime).Select(w => $"{Scope.Time(w.FromTime)}-{Scope.Time(w.ToTime)}: {w.ShiftId}")) + "; out " + string.Join(", ", g.Shifts.OrderBy(s => s.ShiftId).Select(s => $"{s.ShiftId}+{s.OutLimit}"));
}
