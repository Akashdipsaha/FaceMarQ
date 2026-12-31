using FaceMarq.Time.Api;

namespace FaceMarq.Time;

/// <summary>One person: a day with every punch, and a month.</summary>
internal static class PersonDays
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/people/{id:int}/days/{date}", async (int id, DateOnly date, Db db, Clock clock, Settings settings) =>
        {
            var history = await UnitHistory.Load(db, [id]);
            history.Own(id, date);
            // the unit of that day was checked above; the person may work somewhere else by now
            var person = await Person(db, id, history.UnitName(history.UnitOn(id, date)));
            var day = (await Rows.Read(db, Scope.Days(db).Where(d => d.EmployeeId == id && d.Date == date), Moment.Of(clock, settings))).FirstOrDefault();
            var stored = await Scope.Days(db).Where(d => d.EmployeeId == id && d.Date == date).Select(d => new { d.Shift, d.PlannedShift, Leave = d.LeaveType!.Name }).FirstOrDefaultAsync();
            var shift = stored?.Shift ?? stored?.PlannedShift;
            var rule = await db.WorkRules.AsNoTracking().Include(r => r.AutoGroup).Where(r => r.EmployeeId == id && r.Since <= date).OrderByDescending(r => r.Since).FirstOrDefaultAsync();
            var onRoster = await db.RosterDays.IgnoreQueryFilters().AnyAsync(r => r.EmployeeId == id && r.Date == date);

            var punches = await db.Punches.IgnoreQueryFilters().AsNoTracking().Where(p => p.EmployeeId == id && p.Day == date).OrderBy(p => p.At).ThenBy(p => p.Id)
                .Select(p => new { P = p, Terminal = p.Terminal!.Name }).ToListAsync();
            var refs = punches.Select(p => Corrector.MovedRef(p.P.Id)).ToList();
            var moved = await db.Punches.IgnoreQueryFilters().Where(p => p.EmployeeId == id && p.SourceRef != null && refs.Contains(p.SourceRef) && p.State == PunchState.Counted).ToDictionaryAsync(p => p.SourceRef!, p => p.At);
            var corrections = await db.Corrections.IgnoreQueryFilters().AsNoTracking().Where(c => c.EmployeeId == id && c.Date == date).OrderByDescending(c => c.Id)
                .Select(c => new CorrectionRow(c.Id, c.Date, c.Action, c.OldAt, c.NewAt, c.Reason, c.CreatedBy!.DisplayName, c.CreatedAt, c.RequestId)).ToListAsync();
            var makers = punches.Where(p => p.P.CreatedById != null).Select(p => p.P.CreatedById!.Value).Distinct().ToList();
            var names = await db.Users.Where(u => makers.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
            var allowances = await (from a in db.DayAllowances.AsNoTracking() where a.EmployeeId == id && a.Date == date join r in db.Requests.IgnoreQueryFilters() on a.RequestId equals r.Id
                select new AllowanceRow(r.Id, r.Kind, a.LeaveType!.Name, a.LeaveDays, a.OnDuty, a.Excused, r.Reason)).ToListAsync();
            var calendar = rule?.HolidayGroupId ?? await db.Units.IgnoreQueryFilters().Where(u => u.Id == history.UnitOn(id, date)).Select(u => u.HolidayGroupId).FirstOrDefaultAsync();
            var holiday = await db.Holidays.Where(h => h.Date == date && h.Groups.Any(g => g.Id == calendar)).Select(h => h.Name).FirstOrDefaultAsync();

            return new DayDetail(person, date, day,
                shift is null ? null : new ShiftInfo(shift.Id, shift.Code, shift.Name, shift.StartsAt, shift.EndsAt, shift.LateAfter, shift.LateFrom, shift.EarlyBefore),
                rule is null ? null : new RuleInfo(rule.Mode, rule.AutoGroup?.Name, rule.Hours, rule.LateApplies, rule.OvertimeApplies, rule.OnePunchIsEnough, rule.EarlyArrivalCounts), onRoster, holiday,
                [.. punches.Select(p => new PunchRow(p.P.Id, p.P.At, p.P.State == PunchState.Counted ? p.P.Direction : Direction.None, p.P.State, p.P.Source, p.Terminal, p.P.Verified, p.P.Score, p.P.PhotoId, p.P.Note,
                    p.P.CreatedById is { } by ? names.GetValueOrDefault(by) : null, p.P.ReceivedAt, moved.TryGetValue(Corrector.MovedRef(p.P.Id), out var to) ? to : null))],
                corrections, allowances, history.Closed(id, date));
        }).Needs(Permissions.TimeView);

        api.MapGet("/people/{id:int}/month", async (int id, string month, Db db, Clock clock, Settings settings) => await Load(db, id, Scope.Month(month), clock, settings)).Needs(Permissions.TimeView);

        api.MapGet("/people/{id:int}/month/export", async (int id, string month, string? format, Db db, Clock clock, Settings settings) =>
        {
            var m = await Load(db, id, Scope.Month(month), clock, settings);
            db.Audit("Exported", "Employee", $"Attendance of {m.Person.Name}, {Scope.Month(month):MMMM yyyy}", id);
            await db.SaveChangesAsync();
            return Sheets.Download($"Attendance {m.Person.EmpNo} {month}", m.Days,
            [
                new("Date", d => d.Date, 13), new("Day", d => d.Date.ToString("ddd"), 7), new("Shift", d => d.Shift, 9), new("In", d => d.FirstIn?.ToString("HH:mm"), 8), new("Out", d => d.Punches.Count > 1 ? d.LastPunch?.ToString("HH:mm") : null, 8),
                new("Worked", d => d.WorkMinutes is { } w ? Scope.Hours(w) : null, 9), new("Late (min)", d => d.LateMinutes == 0 ? null : d.LateMinutes, 11), new("Early (min)", d => d.EarlyMinutes == 0 ? null : d.EarlyMinutes, 11),
                new("Overtime", d => d.OvertimeMinutes == 0 ? null : Scope.Hours(d.OvertimeMinutes), 10), new("Symbol", d => Symbols.Shown(d.Symbol), 9), new("Paid", d => d.Pay, 8), new("Corrected", d => d.Corrected ? "Yes" : null, 10),
            ], format, $"{m.Person.Name}, {m.Person.EmpNo}, {Scope.Month(month):MMMM yyyy}");
        }).Needs(Permissions.TimeView);
    }

    private static async Task<PersonMonth> Load(Db db, int id, DateOnly first, Clock clock, Settings settings)
    {
        var last = Scope.LastOf(first);
        var visible = await db.Employees.AnyAsync(e => e.Id == id);
        var mine = Scope.Days(db).Where(d => d.EmployeeId == id && d.Date >= first && d.Date <= last);
        if (!visible && !await mine.AnyAsync()) throw Problem.NotFound("person");
        var history = await UnitHistory.Load(db, [id]);
        var unit = history.UnitOn(id, last < clock.Today ? last : clock.Today);
        var person = await Person(db, id, history.UnitName(unit));
        var days = await Rows.Read(db, mine.OrderBy(d => d.Date), Moment.Of(clock, settings));
        var corrections = await db.Corrections.IgnoreQueryFilters().AsNoTracking().Where(c => c.EmployeeId == id && c.Date >= first && c.Date <= last).OrderByDescending(c => c.Id)
            .Select(c => new CorrectionRow(c.Id, c.Date, c.Action, c.OldAt, c.NewAt, c.Reason, c.CreatedBy!.DisplayName, c.CreatedAt, c.RequestId)).ToListAsync();
        var shown = days.Select(d => d.Date).ToHashSet();
        // neighbours by name in the same unit, for going through a unit person by person
        var near = db.Employees.AsNoTracking().Where(e => e.UnitId == unit && e.Id != id && (e.State == EmployeeState.Active || e.LeftOn >= first));
        var before = await near.Where(e => e.Name.CompareTo(person.Name) < 0 || e.Name == person.Name && e.Id < id).OrderByDescending(e => e.Name).ThenByDescending(e => e.Id).Select(e => new Neighbour(e.Id, e.Name)).FirstOrDefaultAsync();
        var after = await near.Where(e => e.Name.CompareTo(person.Name) > 0 || e.Name == person.Name && e.Id > id).OrderBy(e => e.Name).ThenBy(e => e.Id).Select(e => new Neighbour(e.Id, e.Name)).FirstOrDefaultAsync();
        return new PersonMonth(person, days, DayFacts.Sum(days.Select(Rows.Facts), clock.Today), [.. corrections.Where(c => shown.Contains(c.Date))], before, after, history.Closed(id, first));
    }

    private static async Task<PersonHead> Person(Db db, int id, string unit) =>
        // called after the unit of the day was checked
        await db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => e.Id == id).Select(e => new PersonHead(e.Id, e.Name, e.EmpNo, e.PhotoId, unit, e.Department!.Name, e.Designation!.Name)).FirstOrDefaultAsync() ?? throw Problem.NotFound("person");
}
