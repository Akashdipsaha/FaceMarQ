using System.Globalization;
using FaceMarq.Requests.Api;

namespace FaceMarq.Requests;

/// <summary>Who is away, and what everybody has left.</summary>
internal static class LeavePages
{
    private const string Opening = "Opening balance";

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/away", async (string? month, int[]? unit, int[]? department, string? q, int? skip, int? take, Db db, Clock clock) =>
        {
            var first = Month(month, clock.Today);
            var last = first.AddMonths(1).AddDays(-1);
            var people = await People(db, unit, department, q);
            var asked = db.Requests.AsNoTracking().Where(r => (r.Kind == RequestKind.Leave || r.Kind == RequestKind.Duty) && (r.State == RequestState.Approved || r.State == RequestState.Waiting) && r.FirstDay <= last && r.LastDay >= first);
            var away = people.Where(e => asked.Any(r => r.EmployeeId == e.Id));
            var rows = await away.OrderBy(e => e.Name).ThenBy(e => e.Id).Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? 50, 1, 100)).Select(e => new { e.Id, e.Name, e.EmpNo, e.PhotoId, Unit = e.Unit!.Name, Department = e.Department!.Name }).ToListAsync();
            var ids = rows.Select(r => r.Id).ToArray();
            var bars = (await asked.Where(r => ids.Contains(r.EmployeeId)).OrderBy(r => r.FirstDay).Select(r => new { r.EmployeeId, Bar = new AwayBar(r.Id, r.Kind, r.FirstDay, r.LastDay, r.HalfDay, r.Kind == RequestKind.Duty ? "OD" : r.LeaveType!.Code, r.Kind == RequestKind.Duty ? "Duty elsewhere" : r.LeaveType!.Name, r.State == RequestState.Waiting) }).ToListAsync()).ToLookup(r => r.EmployeeId, r => r.Bar);
            var counts = await db.DayAllowances.AsNoTracking().Where(a => a.Date >= first && a.Date <= last && (a.LeaveDays > 0 || a.OnDuty) && people.Any(e => e.Id == a.EmployeeId)).GroupBy(a => a.Date).Select(g => new { g.Key, Count = g.Select(a => a.EmployeeId).Distinct().Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            var units = unit is { Length: > 0 } ? await UnitTree.Below(db, unit) : null;
            var calendars = await db.Units.Where(u => u.HolidayGroupId != null && (units == null || units.Contains(u.Id))).Select(u => u.HolidayGroupId!.Value).Distinct().ToArrayAsync();
            var holidays = await db.Holidays.AsNoTracking().Where(h => h.Date >= first && h.Date <= last && h.Groups.Any(g => calendars.Contains(g.Id))).OrderBy(h => h.Date).Select(h => new { h.Date, h.Name }).Distinct().ToListAsync();
            return new AwayMonth(first, [.. rows.Select(r => new AwayLine(r.Id, r.Name, r.EmpNo, r.PhotoId, r.Unit, r.Department, [.. bars[r.Id]]))], await away.CountAsync(),
                [.. PersonPlan.Days(first, last).Select(d => counts.GetValueOrDefault(d))], [.. holidays.OrderBy(h => h.Date).Select(h => new AwayHoliday(h.Date, h.Name))]);
        }).Needs(Permissions.TimeView, Permissions.RequestsDecide);

        api.MapGet("/balances", async (int? year, int[]? unit, int[]? department, string? q, int? skip, int? take, Db db, Clock clock, LeaveBalances balances) =>
        {
            var y = Year(year, clock, balances);
            var people = await People(db, unit, department, q);
            var part = await people.OrderBy(e => e.Name).ThenBy(e => e.Id).Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? 50, 1, 100)).ToListAsync();
            var types = await Types(db);
            var now = LeaveYear.Of(clock.Today, balances.Rules.YearStarts);
            return new BalancePage(y, [.. Enumerable.Range(now - 2, 4).Select(n => new LeaveYearChoice(n, balances.YearName(n)))], types, await Rows(balances, part, types, y), await people.CountAsync());
        }).Needs(Permissions.TimeView, Permissions.RequestsDecide);

        api.MapGet("/balances/export", async (int? year, int[]? unit, int[]? department, string? q, string? format, Db db, Clock clock, LeaveBalances balances) =>
        {
            var y = Year(year, clock, balances);
            var types = await Types(db);
            var rows = await Rows(balances, await (await People(db, unit, department, q)).OrderBy(e => e.Name).ThenBy(e => e.Id).ToListAsync(), types, y);
            db.Audit("Exported", "LeaveGrant", $"Leave balances {balances.YearName(y)}, {rows.Count} people");
            await db.SaveChangesAsync();
            LeaveFigure Of(BalanceRow r, LeaveTypeHead t) => r.Figures.First(f => f.TypeId == t.Id);
            return Sheets.Download($"Leave balances {balances.YearName(y)}", rows,
            [
                new("Emp no", r => r.EmpNo, 12), new("Name", r => r.Name, 26), new("Unit", r => r.Unit, 20), new("Department", r => r.Department, 20),
                .. types.SelectMany(t => new Column<BalanceRow>?[] { t.Kept ? new($"{t.Code} given", r => Of(r, t).Given, 11) : null, new($"{t.Code} taken", r => Of(r, t).Taken, 11), new($"{t.Code} waiting", r => Of(r, t).Waiting, 12), t.Kept ? new($"{t.Code} left", r => Of(r, t).Left, 11) : null }).OfType<Column<BalanceRow>>(),
            ], format);
        }).Needs(Permissions.TimeView, Permissions.RequestsDecide);

        api.MapGet("/people/{id:int}", async (int id, int? year, Db db, Clock clock, LeaveBalances balances) =>
        {
            var y = Year(year, clock, balances);
            var e = await db.Employees.AsNoTracking().Include(x => x.Unit).Include(x => x.Department).FirstOrDefaultAsync(x => x.Id == id) ?? throw Problem.NotFound("person");
            var types = await Types(db);
            var all = await db.LeaveTypes.AsNoTracking().ToDictionaryAsync(t => t.Id);
            var (first, last) = LeaveYear.Span(y, balances.Rules.YearStarts);
            var grants = await db.LeaveGrants.AsNoTracking().Where(g => g.EmployeeId == id && g.Year == y).OrderBy(g => g.Id).Select(g => new GrantRow(g.Id, g.LeaveTypeId, g.LeaveType!.Code, g.Days, g.Note)).ToListAsync();
            var taken = await db.Requests.AsNoTracking().Include(r => r.LeaveType).Where(r => r.EmployeeId == id && r.Kind == RequestKind.Leave && (r.State == RequestState.Approved || r.State == RequestState.Waiting || r.State == RequestState.SentBack) && r.FirstDay <= last && r.LastDay >= first).OrderByDescending(r => r.FirstDay).ToListAsync();
            var plan = (await PersonPlan.Load(db, [id], first, last))[id];
            // what was approved is counted from the days it was written to, what waits from the plan
            var used = await db.DayAllowances.AsNoTracking().Where(a => a.EmployeeId == id && a.LeaveTypeId != null && a.Date >= first && a.Date <= last).GroupBy(a => a.RequestId).Select(g => new { g.Key, Days = g.Sum(a => a.LeaveDays) }).ToDictionaryAsync(g => g.Key, g => g.Days);
            return new LeaveLedger(e.Id, e.Name, e.EmpNo, e.PhotoId, e.Unit!.Name, y, balances.YearName(y), types, (await Rows(balances, [e], types, y))[0].Figures,
                [.. types.Where(t => t.Kept).Select(t => new YearlyRow(t.Id, t.Code, balances.Yearly(all[t.Id], e.JoinDate, y) ?? 0))], grants,
                [.. taken.Select(r => new TakenRow(r.Id, r.LeaveType!.Code, r.FirstDay, r.LastDay,
                    r.State == RequestState.Approved ? used.GetValueOrDefault(r.Id) : plan.Counted(r.Kind, r.FirstDay < first ? first : r.FirstDay, r.LastDay > last ? last : r.LastDay, balances.Rules).Count * (r.HalfDay ? 0.5m : 1), r.State != RequestState.Approved, r.Reason))]);
        }).Needs(Permissions.TimeView, Permissions.RequestsDecide);

        /* ------------------------------------------------------------ changing balances */

        api.MapPost("/grants", async (GrantInput x, Db db, Clock clock, LeaveBalances balances) =>
        {
            var ids = x.EmployeeIds.Distinct().ToList();
            if (ids.Count is 0 or > 500) throw new Problem("Choose 1 to 500 people.", "employeeIds");
            var y = Year(x.Year, clock, balances);
            var type = await Kept(db, x.LeaveTypeId);
            if (x.Days is not { } days || days == 0) throw new Problem("Enter the number of days.", "days");
            if (Math.Abs(days) > 366 || days * 2 % 1 != 0) throw new Problem("Enter up to 366 days, in steps of a half.", "days");
            var note = RequestDesk.Reason(x.Note, "note");
            if (note.Length > 300) throw new Problem("Please keep it under 300 characters.", "note");
            var people = await db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).Select(e => new { e.Id, e.Name }).ToListAsync();
            if (people.Count < ids.Count) throw Problem.NotFound("person");
            await using var t = await db.Database.BeginTransactionAsync();
            await DayKeeper.Lock(db, ids);
            if (days < 0 && !balances.Rules.Overdraw)
            {
                var left = await balances.For(ids, y);
                if (people.FirstOrDefault(p => left[(p.Id, type.Id)].Left + days < 0) is { } poor) throw new Problem($"{poor.Name} has only {LeaveBalances.Days(Math.Max(0, left[(poor.Id, type.Id)].Left ?? 0))} left.", "days");
            }
            db.LeaveGrants.AddRange(ids.Select(id => new LeaveGrant { EmployeeId = id, LeaveTypeId = type.Id, Year = y, Days = days, Note = note }));
            await db.SaveChangesAsync();
            await t.CommitAsync();
            return Results.NoContent();
        }).Needs(Permissions.LeaveSetup);

        api.MapDelete("/grants/{id:int}", async (int id, Db db) =>
        {
            db.LeaveGrants.Remove(await db.LeaveGrants.FirstOrDefaultAsync(g => g.Id == id) ?? throw Problem.NotFound("entry"));
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.LeaveSetup);

        api.MapPost("/carry", async (CarryInput x, Db db, Clock clock, LeaveBalances balances) =>
        {
            var from = Year(x.FromYear, clock, balances);
            if (from > LeaveYear.Of(clock.Today, balances.Rules.YearStarts)) throw new Problem("This year has not begun yet.", "fromYear");
            var type = await Kept(db, x.LeaveTypeId);
            if (x.AtMost is { } most && (most is < 0 or > 366 || most * 2 % 1 != 0)) throw new Problem("Enter 0 to 366 days, in steps of a half.", "atMost");
            await using var t = await db.Database.BeginTransactionAsync();
            // two people must not carry the same days over at the same moment
            await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(7003, 1)");
            var ids = await (await People(db, x.UnitIds?.ToArray(), null, null)).Select(e => e.Id).ToListAsync();
            var left = await balances.For(ids, from);
            var note = $"Carried over from {balances.YearName(from)}";
            var before = (await db.LeaveGrants.AsNoTracking().Where(g => g.Year == from + 1 && g.LeaveTypeId == type.Id && g.Note == note).Select(g => g.EmployeeId).ToListAsync()).ToHashSet();
            // days that still wait for a decision may be needed in the old year, so they stay there
            var over = ids.Select(id => (Id: id, Days: left[(id, type.Id)] is { Left: { } l, Waiting: var w } ? l - w : 0)).Where(p => p.Days > 0).ToList();
            var todo = over.Where(p => !before.Contains(p.Id)).Select(p => (p.Id, Days: Math.Min(p.Days, x.AtMost ?? p.Days))).Where(p => p.Days > 0).ToList();
            var result = new CarryResult(todo.Count, todo.Sum(p => p.Days), over.Count(p => !before.Contains(p.Id) && p.Days > x.AtMost), over.Count(p => before.Contains(p.Id)));
            if (x.Preview) return result;
            if (todo.Count == 0) throw new Problem("There is nothing to carry over.", status: 409);
            db.LeaveGrants.AddRange(todo.Select(p => new LeaveGrant { EmployeeId = p.Id, LeaveTypeId = type.Id, Year = from + 1, Days = p.Days, Note = note }));
            await db.SaveChangesAsync();
            await t.CommitAsync();
            return result;
        }).Needs(Permissions.LeaveSetup);

        /* ------------------------------------------------------------ balances from Excel */

        api.MapGet("/import/template", async (int? year, int[]? unit, Db db, Clock clock, LeaveBalances balances) =>
        {
            var y = Year(year, clock, balances);
            var types = (await Types(db)).Where(t => t.Kept).ToList();
            if (types.Count == 0) throw new Problem("No kind of leave keeps a balance yet. Set the days per year under Setup, Leave setup.");
            var rows = await Rows(balances, await (await People(db, unit, null, null)).OrderBy(e => e.EmpNo).ToListAsync(), types, y);
            db.Audit("Exported", "LeaveGrant", $"Leave balances {balances.YearName(y)} as an import file, {rows.Count} people");
            await db.SaveChangesAsync();
            return Sheets.Download($"Leave balances to fill in {balances.YearName(y)}", rows, [new("Emp no", r => r.EmpNo, 14), new("Name", r => r.Name, 28), .. types.Select(t => new Column<BalanceRow>(t.Code, r => r.Figures.First(f => f.TypeId == t.Id).Left, 10))]);
        }).Needs(Permissions.LeaveSetup);

        // the same call checks and saves, so nothing can differ between the two
        api.MapPost("/import", async (HttpRequest request, Db db, Clock clock, LeaveBalances balances) =>
        {
            if (!request.HasFormContentType) throw new Problem("Choose an Excel file.");
            var form = await request.ReadFormAsync();
            if (form.Files.FirstOrDefault() is not { Length: > 0 } file) throw new Problem("Choose an Excel file.");
            var y = Year(int.TryParse(form["year"], out var n) ? n : null, clock, balances);
            using var memory = new MemoryStream();
            await file.CopyToAsync(memory);
            memory.Position = 0;
            await using var t = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(7003, 1)");
            var (result, grants) = await Read(Sheets.Read(memory), db, balances, y);
            if (form["save"] != "true") return result;
            if (grants.Count == 0) throw new Problem("Nothing in this file differs from what is known.", status: 409);
            db.LeaveGrants.AddRange(grants);
            await db.SaveChangesAsync();
            await t.CommitAsync();
            return result with { Saved = true };
        }).Needs(Permissions.LeaveSetup);
    }

    /// <summary>Each figure in the file is what the person has left now. The difference is added as an entry of its own, so nothing is overwritten.</summary>
    private static async Task<(BalanceImport, List<LeaveGrant>)> Read(List<Dictionary<string, string>> file, Db db, LeaveBalances balances, int year)
    {
        if (file.Count == 0) throw new Problem("There are no rows under the headings.");
        var types = (await Types(db)).Where(t => t.Kept).ToList();
        var heads = file.SelectMany(r => r.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var number = heads.FirstOrDefault(h => new string([.. h.Where(char.IsLetter)]).ToLowerInvariant() is "empno" or "employeeno" or "employeenumber" or "empnumber" or "empcode") ?? throw new Problem("No column is called “Emp no”. Take the file from “Get the file” and fill that in.");
        var columns = heads.Select(h => (Head: h, Type: types.FirstOrDefault(t => t.Code.Equals(h.Trim(), StringComparison.OrdinalIgnoreCase) || t.Name.Equals(h.Trim(), StringComparison.OrdinalIgnoreCase)))).Where(c => c.Type is not null).ToList();
        if (columns.Count == 0) throw new Problem($"No column is a kind of leave with a balance. Name them {string.Join(", ", types.Select(t => t.Code))}.");
        var people = (await db.Employees.AsNoTracking().Where(e => e.State == EmployeeState.Active).Select(e => new { e.Id, e.EmpNo, e.Name }).ToListAsync()).ToDictionary(e => e.EmpNo, StringComparer.OrdinalIgnoreCase);
        var left = await balances.For([.. people.Values.Select(p => p.Id)], year);
        List<BalanceImportRow> rows = [];
        List<LeaveGrant> grants = [];
        HashSet<int> seen = [];
        foreach (var (cells, i) in file.Select((c, i) => (c, i)))
        {
            var no = cells.GetValueOrDefault(number, "").Trim();
            var who = people.GetValueOrDefault(no);
            List<BalanceImportValue> values = [];
            var problem = no == "" ? "The employee number is missing." : who is null ? "Nobody at work in your units has this number." : !seen.Add(who.Id) ? "This number is in the file twice." : null;
            if (problem is null)
                foreach (var (head, type) in columns)
                {
                    if (cells.GetValueOrDefault(head, "").Trim() is not { Length: > 0 } text) continue;
                    if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var days) || days is < 0 or > 366 || days * 2 % 1 != 0) { problem = $"{type!.Code}: “{(text.Length > 20 ? text[..20] : text)}” is not a number of days in steps of a half."; break; }
                    var before = left[(who!.Id, type!.Id)].Left;
                    if (before != days) values.Add(new BalanceImportValue(type.Code, before, days));
                }
            rows.Add(new BalanceImportRow(i + 2, no, who?.Name, values, problem));
            if (problem is null) grants.AddRange(values.Select(v => new LeaveGrant { EmployeeId = who!.Id, LeaveTypeId = types.First(t => t.Code == v.Code).Id, Year = year, Days = v.After - (v.Before ?? 0), Note = Opening }));
        }
        var shown = rows.OrderBy(r => r.Problem is null ? r.Values.Count > 0 ? 1 : 2 : 0).ThenBy(r => r.Line).Take(300).ToList();
        return (new BalanceImport(shown, rows.Count(r => r.Problem is null && r.Values.Count > 0), rows.Count(r => r.Problem is not null), rows.Count(r => r.Problem is null && r.Values.Count == 0), false), grants);
    }

    /* ---------------------------------------------------------------- parts */

    private static async Task<IQueryable<Employee>> People(Db db, int[]? unit, int[]? department, string? q)
    {
        var people = db.Employees.AsNoTracking().Include(e => e.Unit).Include(e => e.Department).Where(e => e.State == EmployeeState.Active);
        if (unit is { Length: > 0 }) { var units = await UnitTree.Below(db, unit); people = people.Where(e => units.Contains(e.UnitId)); }
        if (department is { Length: > 0 }) people = people.Where(e => e.DepartmentId != null && department.Contains(e.DepartmentId.Value));
        if (Inbox.Like(q) is { } like) people = people.Where(e => EF.Functions.ILike(e.Name, like) || EF.Functions.ILike(e.EmpNo, like));
        return people;
    }

    /// <summary>Kinds of leave in use, those with a balance first.</summary>
    public static async Task<List<LeaveTypeHead>> Types(Db db) => await db.LeaveTypes.AsNoTracking().Where(t => t.ArchivedAt == null).OrderBy(t => t.DaysPerYear == null).ThenBy(t => t.Name).Select(t => new LeaveTypeHead(t.Id, t.Code, t.Name, t.DaysPerYear != null)).ToListAsync();

    private static async Task<LeaveType> Kept(Db db, int? id) => await db.LeaveTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && t.ArchivedAt == null && t.DaysPerYear != null) ?? throw new Problem("Choose a kind of leave that keeps a balance.", "leaveTypeId");

    private static async Task<List<BalanceRow>> Rows(LeaveBalances balances, List<Employee> people, List<LeaveTypeHead> types, int year)
    {
        var known = await balances.For([.. people.Select(p => p.Id)], year);
        return [.. people.Select(e => new BalanceRow(e.Id, e.Name, e.EmpNo, e.PhotoId, e.Unit!.Name, e.Department?.Name, [.. types.Select(t => known[(e.Id, t.Id)]).Zip(types, (b, t) => new LeaveFigure(t.Id, b.Given, b.Taken, b.Waiting, b.Left))]))];
    }

    private static int Year(int? year, Clock clock, LeaveBalances balances)
    {
        var now = LeaveYear.Of(clock.Today, balances.Rules.YearStarts);
        return year is null ? now : year < now - 10 || year > now + 1 ? throw new Problem("Choose this year, the next one or an earlier one.", "year") : year.Value;
    }

    /// <summary>Reads "2026-12". Without a value it is the present month.</summary>
    public static DateOnly Month(string? text, DateOnly today) => text is null ? new DateOnly(today.Year, today.Month, 1)
        : DateOnly.TryParseExact($"{text}-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is > 2000 and < 2100 ? d : throw new Problem("Choose a month.", "month");
}
