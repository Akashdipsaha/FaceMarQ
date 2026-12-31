using FaceMarq.Time.Api;

namespace FaceMarq.Time;

/// <summary>Closing months for payroll, and working out days again.</summary>
internal static class Closing
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/closing", async (string month, Db db, Clock clock, Settings settings) =>
        {
            var first = Scope.Month(month);
            var last = Scope.LastOf(first);
            var (begin, end) = (first.ToDateTime(TimeOnly.MinValue), last.AddDays(1).ToDateTime(TimeOnly.MinValue));
            var units = await db.Units.AsNoTracking().Where(u => u.ArchivedAt == null).OrderBy(u => u.Name).Select(u => new { u.Id, u.Name, Type = u.Type!.Name }).ToListAsync();
            var days = Scope.Days(db).Where(d => d.Date >= first && d.Date <= last);
            var people = await days.GroupBy(d => d.UnitId).Select(g => new { g.Key, Count = g.Select(d => d.EmployeeId).Distinct().Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            var single = await Moment.Of(clock, settings).In(days, RegisterState.SinglePunch).GroupBy(d => d.UnitId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            var requests = await db.Requests.Where(r => (r.State == RequestState.Waiting || r.State == RequestState.SentBack) && r.FirstDay <= last && r.LastDay >= first).GroupBy(r => r.Employee!.UnitId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            var issues = await db.PunchIssues.Where(i => i.State == IssueState.Open && i.At >= begin && i.At < end).GroupBy(i => i.EmployeeId != null ? i.Employee!.UnitId : i.Terminal!.UnitId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            var waiting = await db.Punches.Where(p => p.State == PunchState.Waiting && p.At >= begin && p.At < end).GroupBy(p => p.Employee!.UnitId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            // a terminal that has not called since the month ended may still hold punches of it
            var called = clock.ToUtc(end);
            var limit = clock.Utc.AddMinutes(-settings.Int("terminals.quiet")) is var quiet && quiet < called ? quiet : called;
            var silent = (await db.Terminals.AsNoTracking().Where(t => t.RetiredAt == null && (t.LastSeen == null || t.LastSeen < limit)).Select(t => new { t.UnitId, t.Name, t.LastSeen }).ToListAsync()).ToLookup(t => t.UnitId);
            var locks = await db.MonthLocks.AsNoTracking().Where(l => l.Month == first).Select(l => new { l.UnitId, l.LockedAt, By = db.Users.Where(u => u.Id == l.LockedById).Select(u => u.DisplayName).FirstOrDefault() }).ToDictionaryAsync(l => l.UnitId);
            return new ClosingMonth(first, last < clock.Today, [.. units.Select(u => new ClosingRow(u.Id, u.Name, u.Type, people.GetValueOrDefault(u.Id), requests.GetValueOrDefault(u.Id), issues.GetValueOrDefault(u.Id), waiting.GetValueOrDefault(u.Id), single.GetValueOrDefault(u.Id),
                [.. silent[u.Id].Select(t => new SilentTerminal(t.Name, t.LastSeen))], locks.GetValueOrDefault(u.Id)?.LockedAt, locks.GetValueOrDefault(u.Id)?.By))]);
        }).Needs(Permissions.TimeLock, Permissions.TimeSetup);

        api.MapPost("/closing", async (CloseInput input, Db db, Clock clock, Settings settings, Me me) =>
        {
            var first = Scope.Month(input.Month);
            if (Scope.LastOf(first) >= clock.Today) throw new Problem($"{first:MMMM yyyy} is not over yet. It can be closed from {first.AddMonths(1):d MMMM} on.", "month");
            var units = await Units(db, input.UnitIds);
            var closed = await db.MonthLocks.Where(l => l.Month == first).Select(l => l.UnitId).ToListAsync();
            var fresh = units.Where(u => !closed.Contains(u.Id)).ToList();
            if (await NightsOver(db, settings, [.. fresh.Select(u => u.Id)], Scope.LastOf(first)) is { } over && over > clock.Now) throw new Problem($"The last night shift is not over yet. Close from {over:HH:mm}{(over.Date > clock.Now.Date ? $" on {over:d MMMM}" : "")}.", "month", 409);
            foreach (var u in fresh)
            {
                db.MonthLocks.Add(new MonthLock { UnitId = u.Id, Month = first, LockedAt = clock.Utc, LockedById = me.UserId });
                db.Audit("Closed", "Month", $"{first:MMMM yyyy}, {u.Name}", Key(u.Id, first), string.IsNullOrWhiteSpace(input.Note) ? null : new { reason = input.Note.Trim() });
            }
            await db.SaveChangesAsync();
            return new Counted(fresh.Count);
        }).Needs(Permissions.TimeLock);

        api.MapPost("/closing/reopen", async (CloseInput input, Db db) =>
        {
            var first = Scope.Month(input.Month);
            var reason = Corrector.Reason(input.Note);
            var units = await Units(db, input.UnitIds);
            var ids = units.Select(u => u.Id).ToArray();
            var locks = await db.MonthLocks.Where(l => l.Month == first && ids.Contains(l.UnitId)).ToListAsync();
            db.MonthLocks.RemoveRange(locks);
            foreach (var l in locks) db.Audit("Reopened", "Month", $"{first:MMMM yyyy}, {units.First(u => u.Id == l.UnitId).Name}", Key(l.UnitId, first), new { reason });
            await db.SaveChangesAsync();
            return new Counted(locks.Count);
        }).Needs(Permissions.TimeLock);

        api.MapGet("/closing/history", async (int unitId, string month, Db db) =>
        {
            var first = Scope.Month(month);
            await Units(db, [unitId]);
            var key = Key(unitId, first);
            return (await db.AuditEntries.AsNoTracking().Where(a => a.Entity == "Month" && a.EntityId == key).OrderByDescending(a => a.Id).Take(50).ToListAsync())
                .Select(a => new ClosingEvent(a.At, a.Action, a.UserName, a.Changes is null ? null : System.Text.Json.JsonDocument.Parse(a.Changes).RootElement.TryGetProperty("reason", out var r) ? r.GetString() : null)).ToList();
        }).Needs(Permissions.TimeLock, Permissions.TimeSetup);

        /* ---------------------------------------------------------------------- working out again */

        api.MapPost("/recalculate/count", async (RecalculateInput input, Db db) => new Counted((await People(db, input)).Length)).Needs(Permissions.TimeSetup, Permissions.TimeLock);

        api.MapPost("/recalculate", async (RecalculateInput input, Db db, Clock clock, Tasks tasks, Me me) =>
        {
            var to = input.To is { } t && t < clock.Today ? t : clock.Today;
            if (input.From > to) throw new Problem("The first day is after the last.", "from");
            if (to.DayNumber - input.From.DayNumber > 800) throw new Problem("Work out at most two years at a time.", "from");
            var people = await People(db, input);
            if (people.Length == 0) throw new Problem("Nobody fits this choice.", "unitIds");
            db.Audit("Recalculated", "Day", $"{people.Length} people, {input.From:d MMM yyyy} to {to:d MMM yyyy}");
            await db.SaveChangesAsync();
            return new TaskStarted(await StartRebuild(tasks, me, people, input.From, to, $"Work out {people.Length} people again, {input.From:d MMM} to {to:d MMM yyyy}"), people.Length);
        }).Needs(Permissions.TimeSetup, Permissions.TimeLock);
    }

    public static Task<int> StartRebuild(Tasks tasks, Me me, int[] people, DateOnly from, DateOnly to, string title) => tasks.Start("recalculate", title, me.UserId, async (services, progress, cancel) =>
    {
        await services.GetRequiredService<DayKeeper>().Rebuild(people, from, to, progress, cancel);
        return $"{people.Length} people worked out from {from:d MMM yyyy} to {to:d MMM yyyy}. Closed months stayed as they were.";
    });

    /// <summary>
    /// Until when a punch can still belong to the last day of a month. Which nights are worked is read from the last week, because
    /// somebody with automatic shifts who comes after midnight has no shift on the last day yet.
    /// </summary>
    private static async Task<DateTime?> NightsOver(Db db, Settings settings, int[] units, DateOnly last)
    {
        var week = Scope.Days(db).Where(d => units.Contains(d.UnitId) && d.Date > last.AddDays(-7) && d.Date <= last);
        var shifts = await week.Select(d => d.ShiftId ?? d.PlannedShiftId).Distinct().ToListAsync();
        var night = settings.Int("time.nightOut");
        var ends = await db.Shifts.Where(s => shifts.Contains(s.Id) && s.EarlyBefore != null && s.EndsAt <= s.StartsAt && s.StartsAt != 0)
            .Select(s => new { s.EndsAt, Longest = db.AutoGroups.SelectMany(g => g.Shifts).Where(a => a.ShiftId == s.Id).Max(a => (int?)a.OutLimit) }).ToListAsync();
        var over = ends.Count == 0 ? (DateTime?)null : last.AddDays(1).ToDateTime(TimeOnly.MinValue).AddMinutes(ends.Max(e => e.EndsAt + Math.Max(night, e.Longest ?? 0)));
        // with flexible hours the time runs from the first punch
        var inside = await week.Where(d => d.Date == last && d.Punches % 2 == 1 && db.WorkRules.Where(r => r.EmployeeId == d.EmployeeId && r.Since <= last).OrderByDescending(r => r.Since).Select(r => r.Mode).FirstOrDefault() == ShiftMode.Flexible).MaxAsync(d => d.FirstIn);
        var home = inside?.AddMinutes(settings.Int("time.flexibleOut"));
        return over is null || home > over ? home : over;
    }

    private static string Key(int unit, DateOnly month) => $"{unit}:{month:yyyy-MM}";

    private static async Task<List<Unit>> Units(Db db, int[] ids)
    {
        if (ids.Length == 0) throw new Problem("Select at least one unit.", "unitIds");
        var units = await db.Units.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync();
        return units.Count == ids.Distinct().Count() ? units : throw Problem.NotFound("unit");
    }

    /// <summary>The people whose days a changed shift, group, calendar or unit can touch. The filter on units stays on.</summary>
    private static async Task<int[]> People(Db db, RecalculateInput input)
    {
        var q = db.Employees.AsNoTracking().Where(e => e.State == EmployeeState.Active || e.LeftOn >= input.From);
        if (input.UnitIds is { Length: > 0 }) { await Units(db, input.UnitIds); var units = await UnitTree.Below(db, input.UnitIds); q = q.Where(e => units.Contains(e.UnitId)); }
        if (input.ShiftId is { } shift)
        {
            var groups = await db.AutoGroups.Where(g => g.DefaultShiftId == shift || g.Windows.Any(w => w.ShiftId == shift)).Select(g => (int?)g.Id).ToListAsync();
            q = q.Where(e => db.WorkRules.Any(r => r.EmployeeId == e.Id && (r.ShiftId == shift || groups.Contains(r.AutoGroupId))) || db.RosterDays.Any(r => r.EmployeeId == e.Id && r.ShiftId == shift && r.Date >= input.From));
        }
        if (input.AutoGroupId is { } group) q = q.Where(e => db.WorkRules.Any(r => r.EmployeeId == e.Id && r.AutoGroupId == group));
        if (input.CalendarIds is { Length: > 0 } calendars) q = q.Where(e => e.Unit!.HolidayGroupId != null && calendars.Contains(e.Unit.HolidayGroupId.Value) || db.WorkRules.Any(r => r.EmployeeId == e.Id && r.HolidayGroupId != null && calendars.Contains(r.HolidayGroupId.Value)));
        return await q.OrderBy(e => e.Id).Select(e => e.Id).ToArrayAsync();
    }
}
