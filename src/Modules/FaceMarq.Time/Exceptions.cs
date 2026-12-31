using FaceMarq.Time.Api;

namespace FaceMarq.Time;

/// <summary>What needs a decision: punches that could not be counted, phone punches, days with one punch, and people who stay away.</summary>
internal static class Exceptions
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/exceptions/counts", async (Db db, Clock clock, Settings settings) => new ExceptionCounts(
            await db.PunchIssues.CountAsync(i => i.State == IssueState.Open),
            await db.Punches.CountAsync(p => p.State == PunchState.Waiting),
            await Moment.Of(clock, settings).In(Scope.Days(db).Where(d => d.Date > clock.Today.AddDays(-31)), RegisterState.SinglePunch).CountAsync())).Needs(Permissions.TimeView);

        /* ------------------------------------------------------------ punches that did not count */

        api.MapGet("/issues", async (IssueState? state, IssueKind? kind, int[]? unit, long? number, DateOnly? from, DateOnly? to, int? skip, int? take, Db db) =>
        {
            var q = db.PunchIssues.AsNoTracking().Where(i => i.State == (state ?? IssueState.Open));
            if (kind is not null) q = q.Where(i => i.Kind == kind);
            if (number is not null) q = q.Where(i => i.DeviceNo == number);
            if (from is not null) q = q.Where(i => i.At >= from.Value.ToDateTime(TimeOnly.MinValue));
            if (to is not null) q = q.Where(i => i.At < to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue));
            if (unit is { Length: > 0 }) { var units = await UnitTree.Below(db, unit); q = q.Where(i => i.EmployeeId != null ? units.Contains(i.Employee!.UnitId) : units.Contains(i.Terminal!.UnitId)); }
            var rows = await q.OrderByDescending(i => i.At).ThenByDescending(i => i.Id).Skip(skip ?? 0).Take(Math.Clamp(take ?? 100, 1, 500)).Select(i => new IssueRow(i.Id, i.At, i.Kind, i.State, i.DeviceNo, i.Name, i.Terminal!.Name, i.Terminal.Unit!.Name,
                i.EmployeeId, i.Employee!.Name, i.Employee.EmpNo, i.PhotoId, i.Note,
                // the number may have been given to someone since
                i.EmployeeId == null && i.DeviceNo != null ? db.Employees.Where(e => e.DeviceNo == i.DeviceNo).Select(e => new PersonHint(e.Id, e.Name, e.EmpNo)).FirstOrDefault() : null,
                i.DeviceNo == null ? 0 : db.PunchIssues.Count(o => o.State == IssueState.Open && o.DeviceNo == i.DeviceNo && o.Id != i.Id),
                db.Users.Where(u => u.Id == i.HandledById).Select(u => u.DisplayName).FirstOrDefault(), i.HandledAt)).ToListAsync();
            return new Page<IssueRow>(rows, await q.CountAsync());
        }).Needs(Permissions.TimeView);

        api.MapPost("/issues/accept", async (AcceptInput input, Db db, Corrector corrector, Clock clock, Me me, Settings settings) =>
        {
            var reason = Corrector.Reason(input.Reason);
            await using var transaction = await db.Database.BeginTransactionAsync();
            var issues = await Open(db, input.Ids, input.SameNumber);
            if (input.EmployeeId is { } chosen && !await db.Employees.AnyAsync(e => e.Id == chosen)) throw new Problem("Choose a person.", "employeeId");
            if (input.At is not null && issues.Count > 1) throw new Problem("Correct the time of one punch at a time.", "at");
            // the person chosen is for punches nobody is known for; a blocked person's punch stays with that person
            if (input.At is null && issues.Any(i => i.Kind == IssueKind.WrongClock)) throw new Problem(issues.Count == 1 ? "The terminal's clock was wrong. Enter the right day and time." : "Punches with a wrong clock need their right time. Accept them one at a time.", issues.Count == 1 ? "at" : null);
            var people = issues.Select(i => i.EmployeeId ?? input.EmployeeId ?? throw new Problem("Choose whose punch this is.", "employeeId")).Distinct().ToArray();
            await DayKeeper.Lock(db, people);
            var history = await UnitHistory.Load(db, people);
            foreach (var issue in issues)
            {
                var at = input.At ?? issue.At;
                if (at > clock.Now.AddMinutes(10) || at.Year < 2015) throw new Problem("The terminal's clock was wrong. Enter the right time.", "at");
                var who = issue.EmployeeId ?? input.EmployeeId!.Value;
                await corrector.Accept(who, at, issue, reason, history);
                (issue.State, issue.EmployeeId, issue.HandledById, issue.HandledAt, issue.Note) = (IssueState.Accepted, who, me.UserId, clock.Utc, reason);
                // the picture now belongs to the person, and is kept as long as other punch pictures
                await db.StoredFiles.Where(f => f.Id == issue.PhotoId).ExecuteUpdateAsync(s => s.SetProperty(f => f.EmployeeId, who).SetProperty(f => f.DeleteAfter, clock.Today.AddDays(settings.Int("faces.keepPhotos"))));
            }
            db.Audit("Accepted", "PunchIssue", $"{issues.Count} punches", null, new { reason, issues = issues.Select(i => new { i.Id, i.At, i.DeviceNo, i.EmployeeId }) });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return new Counted(issues.Count);
        }).Needs(Permissions.TimeCorrect);

        api.MapPost("/issues/ignore", async (IgnoreInput input, Db db, Clock clock, Me me) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var issues = await Open(db, input.Ids, input.SameNumber);
            foreach (var i in issues) (i.State, i.HandledById, i.HandledAt, i.Note) = (IssueState.Ignored, me.UserId, clock.Utc, string.IsNullOrWhiteSpace(input.Reason) ? i.Note : Corrector.Reason(input.Reason));
            db.Audit("Ignored", "PunchIssue", $"{issues.Count} punches", null, new { input.Reason, ids = issues.Select(i => i.Id) });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return new Counted(issues.Count);
        }).Needs(Permissions.TimeCorrect);

        api.MapPost("/issues/reopen", async (IgnoreInput input, Db db) =>
        {
            var issues = await db.PunchIssues.Where(i => input.Ids.Contains(i.Id) && i.State == IssueState.Ignored).ToListAsync();
            if (issues.Count == 0) throw Problem.NotFound("punch");
            foreach (var i in issues) (i.State, i.HandledById, i.HandledAt) = (IssueState.Open, null, null);
            db.Audit("Reopened", "PunchIssue", $"{issues.Count} punches", null, new { ids = input.Ids });
            await db.SaveChangesAsync();
            return new Counted(issues.Count);
        }).Needs(Permissions.TimeCorrect);

        /* ------------------------------------------------------------------ waiting for approval */

        api.MapGet("/waiting", async (int[]? unit, DateOnly? from, DateOnly? to, int? skip, int? take, Db db) =>
        {
            var q = db.Punches.AsNoTracking().Where(p => p.State == PunchState.Waiting);
            if (from is not null) q = q.Where(p => p.At >= from.Value.ToDateTime(TimeOnly.MinValue));
            if (to is not null) q = q.Where(p => p.At < to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue));
            if (unit is { Length: > 0 }) { var units = await UnitTree.Below(db, unit); q = q.Where(p => units.Contains(p.Employee!.UnitId)); }
            var rows = await q.OrderByDescending(p => p.At).Skip(skip ?? 0).Take(Math.Clamp(take ?? 100, 1, 500)).Select(p => new
            {
                p.Id, p.EmployeeId, p.Employee!.Name, p.Employee.EmpNo, p.At, p.Source, p.PhotoId, p.Score, p.Note, p.Latitude, p.Longitude, Unit = p.Employee.Unit!.Name, UnitLat = p.Employee.Unit.Latitude, UnitLong = p.Employee.Unit.Longitude, p.Employee.Unit.RadiusMetres,
            }).ToListAsync();
            return new Page<WaitingRow>([.. rows.Select(p => new WaitingRow(p.Id, p.EmployeeId, p.Name, p.EmpNo, p.Unit, p.At, p.Source, p.PhotoId, p.Score, p.Note, Metres(p.Latitude, p.Longitude, p.UnitLat, p.UnitLong), p.RadiusMetres))], await q.CountAsync());
        }).Needs(Permissions.TimeView);

        api.MapPost("/waiting/decide", async (DecideInput input, Db db, DayKeeper keeper) =>
        {
            if (input.Ids.Length > 500) throw new Problem("Decide on at most 500 punches at once.");
            var note = input.Accept ? input.Note?.Trim() : Corrector.Reason(input.Note);
            var people = await db.Punches.Where(p => input.Ids.Contains(p.Id)).Select(p => p.EmployeeId).Distinct().ToArrayAsync();
            if (people.Length == 0) throw Problem.NotFound("punch");
            await using var transaction = await db.Database.BeginTransactionAsync();
            await DayKeeper.Lock(db, people);
            // read behind the lock, because somebody else may have decided a moment ago
            var punches = await db.Punches.Include(p => p.Employee).Where(p => input.Ids.Contains(p.Id) && p.State == PunchState.Waiting).ToListAsync();
            if (punches.Count == 0) throw Decided();
            var history = await UnitHistory.Load(db, people);
            foreach (var p in punches)
            {
                history.Refuse(p.EmployeeId, p.Day);
                p.State = input.Accept ? PunchState.Counted : PunchState.Refused;
                if (!string.IsNullOrEmpty(note)) p.Note = p.Note is null ? note : $"{p.Note} · {note}" is { Length: > 500 } cut ? cut[..500] : $"{p.Note} · {note}";
                db.Audit(input.Accept ? "Accepted" : "Refused", "Punch", $"{p.Employee!.EmpNo} · {p.Employee.Name}, {p.At:d MMM yyyy HH:mm}", p.Id, new { note });
            }
            await db.SaveChangesAsync();
            if (input.Accept)
                foreach (var day in punches.GroupBy(p => p.Day).ToList()) await keeper.Rebuild([.. day.Select(p => p.EmployeeId)], day.Key.AddDays(-1), day.Key.AddDays(1));
            await transaction.CommitAsync();
            return new Counted(punches.Count);
        }).Needs(Permissions.TimeCorrect);

        /* ----------------------------------------------------------------- days with one punch */

        api.MapGet("/single", async (DateOnly from, DateOnly to, [AsParameters] PeopleFilter f, int? skip, int? take, Db db, Clock clock, Settings settings) =>
        {
            var moment = Moment.Of(clock, settings);
            var q = moment.In(await Scope.Days(db).Where(d => d.Date >= from && d.Date <= to).Of(f, db), RegisterState.SinglePunch).OrderByDescending(d => d.Date).ThenBy(d => d.Employee!.Name).ThenBy(d => d.EmployeeId);
            var page = q.Skip(skip ?? 0).Take(Math.Clamp(take ?? 100, 1, 500));
            var who = await page.Select(d => new { d.EmployeeId, d.Date, d.Employee!.Name, d.Employee.EmpNo, d.Employee.PhotoId, Unit = d.Unit!.Name, Department = d.Employee.Department!.Name }).ToListAsync();
            var rows = (await Rows.Read(db, page, moment)).ToDictionary(r => (r.EmployeeId, r.Date));
            return new Page<RegisterRow>([.. who.Where(w => rows.ContainsKey((w.EmployeeId, w.Date))).Select(w => new RegisterRow(w.EmployeeId, w.Name, w.EmpNo, w.PhotoId, w.Unit, w.Department, rows[(w.EmployeeId, w.Date)]))], await q.CountAsync());
        }).Needs(Permissions.TimeView);

        /* ------------------------------------------------------------------------ away in a row */

        api.MapGet("/away", async (int? days, [AsParameters] PeopleFilter f, int? skip, int? take, Db db, Clock clock) =>
        {
            var (list, total) = await Away(db, clock, days ?? 3, f, skip ?? 0, Math.Clamp(take ?? 100, 1, 500));
            return new Page<AwayRow>(list, total);
        }).Needs(Permissions.TimeView);

        api.MapGet("/away/export", async (int? days, [AsParameters] PeopleFilter f, string? format, Db db, Clock clock) =>
        {
            var (list, _) = await Away(db, clock, days ?? 3, f, 0, 20_000);
            db.Audit("Exported", "Day", $"Absent {days ?? 3} days or more, {list.Count} people");
            await db.SaveChangesAsync();
            return Sheets.Download($"Absent in a row {clock.Today:yyyy-MM-dd}", list, [new("Emp No", r => r.EmpNo, 14), new("Name", r => r.Name, 28), new("Unit", r => r.Unit, 20), new("Department", r => r.Department, 20), new("Phone", r => r.Phone, 18), new("Last here", r => r.LastDay, 14), new("Absent days", r => r.Days, 12)], format, $"Absent {days ?? 3} working days or more");
        }).Needs(Permissions.TimeView);
    }

    private static async Task<(List<AwayRow> Rows, int Total)> Away(Db db, Clock clock, int least, PeopleFilter f, int skip, int take)
    {
        if (least is < 1 or > 365) throw new Problem("Choose between 1 and 365 days.", "days");
        var today = clock.Today;
        // looking back half a year is enough: whoever is away longer shows with an open beginning
        var from = today.AddDays(-183);
        // the days below are read without the unit filter, because a person may have come from another unit. That switches the filter
        // off for the whole query, so the people are limited here in so many words
        var see = db.VisibleUnits;
        var q = (await db.Employees.AsNoTracking().Where(e => e.State == EmployeeState.Active && (see == null || see.Contains(e.UnitId))).Of(f, db)).Select(e => new
        {
            e, Last = db.Days.IgnoreQueryFilters().Where(d => d.EmployeeId == e.Id && d.Date >= from && (d.Punches > 0 || d.LeaveDays > 0 || d.Code == DayCode.OnDuty)).Max(d => (DateOnly?)d.Date),
        }).Select(x => new
        {
            x.e, x.Last, Days = db.Days.IgnoreQueryFilters().Count(d => d.EmployeeId == x.e.Id && d.Date >= from && d.Date < today && (x.Last == null || d.Date > x.Last) && d.Code == DayCode.Absent && !d.IsRest && !d.IsHoliday && d.LeaveDays == 0),
        }).Where(x => x.Days >= least);
        var rows = await q.OrderByDescending(x => x.Days).ThenBy(x => x.e.Name).ThenBy(x => x.e.Id).Skip(skip).Take(take)
            .Select(x => new AwayRow(x.e.Id, x.e.Name, x.e.EmpNo, x.e.PhotoId, x.e.Unit!.Name, x.e.Department!.Name, x.e.Phone, x.Last, x.Days)).ToListAsync();
        return (rows, await q.CountAsync());
    }

    /// <summary>The issues that are still open. Call inside a transaction: until it ends nobody else can decide on them.</summary>
    private static async Task<List<PunchIssue>> Open(Db db, long[] ids, bool sameNumber)
    {
        if (sameNumber && await db.PunchIssues.Where(i => ids.Contains(i.Id)).Select(i => i.DeviceNo).Distinct().ToListAsync() is [{ } number])
            ids = await db.PunchIssues.Where(i => i.DeviceNo == number && i.State == IssueState.Open && i.Kind != IssueKind.WrongClock).Select(i => i.Id).ToArrayAsync();
        if (ids.Length > 500) throw new Problem("Decide on at most 500 punches at once.");
        await db.Database.ExecuteSqlAsync($"select 1 from punch_issues where id = any({ids}) order by id for update");
        var list = await db.PunchIssues.Where(i => ids.Contains(i.Id) && i.State == IssueState.Open).OrderBy(i => i.At).ToListAsync();
        return list.Count == 0 ? throw Decided() : list;
    }

    private static Problem Decided() => new("This was already decided. The list has been refreshed.", status: 409);

    private static int? Metres(double? lat, double? lng, double? toLat, double? toLng)
    {
        if (lat is not { } a || lng is not { } b || toLat is not { } c || toLng is not { } d) return null;
        const double rad = Math.PI / 180;
        var h = Math.Pow(Math.Sin((c - a) * rad / 2), 2) + Math.Cos(a * rad) * Math.Cos(c * rad) * Math.Pow(Math.Sin((d - b) * rad / 2), 2);
        return (int)Math.Round(2 * 6_371_000 * Math.Asin(Math.Sqrt(h)));
    }
}
