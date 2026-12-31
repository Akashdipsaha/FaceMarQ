using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FaceMarq.Reports.Api;

namespace FaceMarq.Reports;

/// <summary>Hands a month over to payroll: checks first, then one file, and a record of who took it.</summary>
internal static class Payroll
{
    private const string Shelf = "reports.payroll.layouts";
    private static readonly SemaphoreSlim One = new(1, 1);
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd/MM/yyyy", "dd-MM-yyyy", "dd.MM.yyyy", "ddMMyyyy", "yyyyMMdd"];

    /// <param name="Units">Empty for all units, when the user sees all of them.</param>
    /// <param name="Print">Changes when any paid day, overtime or hour of anybody changes.</param>
    internal sealed record Noted(string Month, int[]? Units, string UnitNames, string Layout, string Format, int People, decimal PaidDays, bool Warnings, string Print);

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/setup", async (Desk desk, Me me, Settings settings) =>
        {
            await desk.Open();
            var month = new DateOnly(desk.Clock.Today.Year, desk.Clock.Today.Month, 1);
            List<PayrollField> Fields(PayrollRow row) => [.. PayFields.For(row, month, desk.LeaveTypes.Values).Where(f => !f.Private || me.Can(Permissions.PeoplePrivate)).Select(f => new PayrollField(f.Key, f.Head, f.Group, f.Help))];
            return new PayrollSetup(Layouts(settings), Fields(PayrollRow.Person), Fields(PayrollRow.Day), Fields(PayrollRow.Punch), [.. SymbolSets.All.Select(s => new ReportSymbol(s.Symbol, s.Name)), .. desk.LeaveTypes.Values.OrderBy(l => l.Code).Select(l => new ReportSymbol(l.Code, l.Name))]);
        }).Needs(Permissions.PayrollExport);

        api.MapPost("/layouts", async (PayrollLayout input, Db db, Settings settings) =>
        {
            var name = input.Name?.Trim() ?? "";
            if (name is "" or { Length: > 80 }) throw new Problem("Give it a name of up to 80 characters.", "name");
            if (!Enum.IsDefined(input.Row)) throw new Problem("Choose what a line stands for.", "row");
            var fields = PayFields.For(input.Row, new DateOnly(2000, 1, 1), await db.LeaveTypes.AsNoTracking().ToListAsync()).Select(f => f.Key).ToHashSet();
            var columns = (input.Columns ?? []).Where(c => fields.Contains(c.Field)).Select(c => new PayrollColumn(c.Field, c.Head?.Trim() ?? "")).ToList();
            if (columns.Count is 0 or > 80) throw new Problem("Choose between 1 and 80 columns.", "columns");
            if (columns.Any(c => c.Head.Length > 60)) throw new Problem("A heading can have up to 60 characters.", "columns");
            if (columns.Count(c => c.Field == PayFields.DayLetters) > 1) throw new Problem("The letters of the days can stand in the file only once.", "columns");
            if (input.Digits is < 0 or > 20) throw new Problem("Choose a length from 0 to 20.", "digits");
            if (input.Separator is not ("comma" or "semicolon" or "tab")) throw new Problem("Choose comma, semicolon or tab.", "separator");
            if (!DateFormats.Contains(input.DateFormat)) throw new Problem("Choose one of the date formats.", "dateFormat");
            var codes = (input.Codes ?? new Dictionary<string, string>()).Where(c => !string.IsNullOrWhiteSpace(c.Value) && c.Key.Length <= 20).ToDictionary(c => c.Key, c => c.Value.Trim());
            if (codes.Values.Any(c => c.Length > 20)) throw new Problem("A code can have up to 20 characters.", "codes");
            await One.WaitAsync();
            try
            {
                var list = Layouts(settings);
                var at = list.FindIndex(l => l.Id == input.Id);
                if (list.Any(l => l.Id != input.Id && l.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new Problem("There is already a layout with this name.", "name", 409);
                if (at < 0 && list.Count >= 40) throw new Problem("There can be up to 40 layouts. Delete one you no longer need.", "name");
                var saved = new PayrollLayout(at < 0 ? Guid.NewGuid().ToString("N")[..12] : input.Id, name, input.Row, columns, input.Heads, input.Decimals, input.Digits, input.Separator, input.DateFormat, codes);
                if (at < 0) list.Add(saved); else list[at] = saved;
                db.Audit(at < 0 ? "Added" : "Changed", "PayrollLayout", $"payroll layout {name}", saved.Id);
                await settings.Set(db, Shelf, list);
                await db.SaveChangesAsync();
                return saved;
            }
            finally { One.Release(); }
        }).Needs(Permissions.PayrollExport);

        api.MapDelete("/layouts/{id}", async (string id, Db db, Settings settings) =>
        {
            await One.WaitAsync();
            try
            {
                var list = Layouts(settings);
                var old = list.Find(l => l.Id == id) ?? throw new Problem("This layout does not exist any more.", status: 404);
                if (list.Count == 1) throw new Problem("One layout has to stay. Change it instead.");
                list.Remove(old);
                db.Audit("Deleted", "PayrollLayout", $"payroll layout {old.Name}", id);
                await settings.Set(db, Shelf, list);
                await db.SaveChangesAsync();
                return Results.NoContent();
            }
            finally { One.Release(); }
        }).Needs(Permissions.PayrollExport);

        api.MapGet("/month", async (string month, int[]? unit, Desk desk, Me me) =>
        {
            var pay = await Pay.Open(desk, me, month, unit);
            var people = await pay.People(false);
            var checks = await pay.Checks(people);
            var last = (await History(desk.Db, me, pay.Key)).Find(h => Same(h.Noted.Units, pay.Scope));
            return new PayrollMonth(pay.First, checks, people.Count, people.Sum(p => p.T.Paid), people.Sum(p => p.T.Unpaid), people.Sum(p => p.T.Work), people.Sum(p => p.T.Overtime), last.Row, last.Row is not null && last.Noted.Print != Print(people));
        }).Needs(Permissions.PayrollExport);

        api.MapGet("/preview", async (string month, int[]? unit, string layout, Desk desk, Me me, Settings settings) =>
        {
            var pay = await Pay.Open(desk, me, month, unit);
            var sheet = await pay.Sheet(Layout(settings, layout), 12);
            return new ReportPage(pay.First, pay.Last, sheet.Columns, [.. Enumerable.Range(0, sheet.Count).Select(sheet.Line)], sheet.Count, sheet.People, [], null, [], null, [], [], null);
        }).Needs(Permissions.PayrollExport);

        api.MapPost("/export", async (PayrollExportInput input, Desk desk, Me me, Settings settings, HttpResponse http) =>
        {
            var layout = Layout(settings, input.Layout);
            if (input.Format is not ("xlsx" or "csv")) throw new Problem("Choose Excel or CSV.", "format");
            var pay = await Pay.Open(desk, me, input.Month, input.Units);
            var people = await pay.People(false);
            if (people.Count == 0) throw new Problem("There is nobody to export for these units in this month.");
            var checks = await pay.Checks(people);
            if (checks.FirstOrDefault(c => c.State == CheckState.Stop) is { } stop) throw new Problem(stop.Text, status: 409);
            var open = checks.Any(c => c.State == CheckState.Warning);
            if (open && !input.Accept) throw new Problem("Some checks are still open. Look at them, or confirm that you want to export anyway.", "accept", 409);
            var sheet = await pay.Sheet(layout, null);
            var csv = input.Format == "csv";
            var name = $"Payroll {pay.Key} {layout.Name}";
            var file = csv ? Book.Csv(sheet, layout.Heads, layout.Separator switch { "semicolon" => ';', "tab" => '\t', _ => ',' }, false, layout.DateFormat)
                : Book.Excel(sheet, new Cover(me.Focus ?? await Company.Name(desk.Db, settings), name, Periods.Words(pay.First, pay.Last), [], me.DisplayName, desk.Clock.Now, [Shared.Paid, Shared.Work, Shared.Overtime]), true, layout.Heads);
            desk.Db.Audit("Exported", "Payroll", $"payroll {pay.First.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}, {layout.Name}", pay.Key,
                new Noted(pay.Key, pay.Scope, pay.UnitNames, layout.Name, csv ? "CSV" : "Excel", people.Count, people.Sum(p => p.T.Paid), open, Print(people)));
            await desk.Db.SaveChangesAsync();
            return Results.File(file, csv ? Runner.CsvType : Runner.ExcelType, $"{string.Concat(name.Where(c => !Path.GetInvalidFileNameChars().Contains(c)))}.{input.Format}");
        }).Needs(Permissions.PayrollExport);

        api.MapGet("/history", async (Db db, Me me) => (await History(db, me, null)).Take(100).Select(h => h.Row!).ToList()).Needs(Permissions.PayrollExport);
    }

    private static List<PayrollLayout> Layouts(Settings settings) => settings.Private<List<PayrollLayout>>(Shelf) is { Count: > 0 } list ? list : PayFields.Usual;
    private static PayrollLayout Layout(Settings settings, string? id) => Layouts(settings).Find(l => l.Id == id) ?? throw new Problem("Choose a layout.", "layout");
    private static bool Same(int[]? a, int[]? b) => a is null ? b is null : b is not null && a.Order().SequenceEqual(b.Order());

    /// <summary>Exports are shown to those who see every unit that was in them.</summary>
    private static async Task<List<(PayrollExportRow? Row, Noted Noted)>> History(Db db, Me me, string? month)
    {
        var list = await db.AuditEntries.AsNoTracking().Where(a => a.Entity == "Payroll" && a.Action == "Exported" && (month == null || a.EntityId == month)).OrderByDescending(a => a.Id).Take(500).ToListAsync();
        return [.. list.Select(a => (a, Noted: JsonSerializer.Deserialize<Noted>(a.Changes ?? "{}")!)).Where(x => (me.OwnUnits is null || x.Noted.Units is { } units && units.All(u => me.OwnUnits.Contains(u))) && (me.FocusUnits is null || x.Noted.Units is null || x.Noted.Units.Any(u => me.FocusUnits.Contains(u))))
            .Select(x => ((PayrollExportRow?)new PayrollExportRow(x.a.Id, x.a.At, x.a.UserName, x.Noted.Month, x.Noted.UnitNames, x.Noted.Layout, x.Noted.Format, x.Noted.People, x.Noted.PaidDays, x.Noted.Warnings), x.Noted))];
    }

    internal static string Print(IEnumerable<PayPerson> people) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', people.OrderBy(p => p.P.Id).Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.P.Id}:{p.T.Paid:0.##}:{p.T.Days:0}:{p.T.Work}:{p.T.Overtime}:{p.T.Leave:0.##}"))))))[..24];
}

/// <summary>One month of the chosen units, as one user sees it.</summary>
internal sealed class Pay
{
    private readonly Desk _desk;
    private int[]? _units;
    /// <summary>The chosen units as they stand in an address, so that a list opens with the same choice.</summary>
    private string _chosen = "";
    private Pay(Desk desk) => _desk = desk;

    public DateOnly First { get; private init; }
    public DateOnly Last => First.AddMonths(1).AddDays(-1);
    public string Key => First.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    /// <summary>The units in the file. Empty when nothing was left out.</summary>
    public int[]? Scope => _units;
    public string UnitNames { get; private set; } = "";

    public static async Task<Pay> Open(Desk desk, Me me, string? month, int[]? units)
    {
        if (!DateOnly.TryParseExact($"{month}-01", "yyyy-MM-dd", out var first)) throw new Problem("Choose a month.", "month");
        desk.Can = me.Can;
        await desk.Open();
        var pay = new Pay(desk) { First = first };
        if (units is { Length: > 0 })
        {
            if (!units.All(desk.Units.ContainsKey)) throw Problem.NotFound("unit");
            pay._units = await UnitTree.Below(desk.Db, units);
            pay._chosen = string.Concat(units.Distinct().Select(u => $"&unit={u}"));
            pay.UnitNames = string.Join(", ", units.Distinct().Select(u => desk.Units[u].Name).Order(Order.Text));
        }
        else (pay._units, pay.UnitNames) = (desk.Db.VisibleUnits, desk.Db.VisibleUnits is null ? "All units" : string.Join(", ", desk.Units.Values.Select(u => u.Name).Order(Order.Text)));
        // the top company with everything below it is the same as all units
        if (me.OwnUnits is null && pay._units is { } some && !await desk.Db.Units.IgnoreQueryFilters().AnyAsync(u => !some.Contains(u.Id))) (pay._units, pay.UnitNames) = (null, "All units");
        return pay;
    }

    /// <summary>Days belong to the unit of that day, so somebody who moved is paid by both units for their own part.</summary>
    private IQueryable<Day> Days()
    {
        var days = _desk.Db.Days.IgnoreQueryFilters().AsNoTracking().Where(d => d.Date >= First && d.Date <= Last);
        if (_desk.Db.VisibleUnits is { } see) days = days.Where(d => see.Contains(d.UnitId));
        if (_units is { } units) days = days.Where(d => units.Contains(d.UnitId));
        return days;
    }

    public async Task<List<PayPerson>> People(bool withPrivate, int? only = null)
    {
        var days = Days();
        if (only is { } n) { var some = await days.Select(d => d.EmployeeId).Distinct().OrderBy(id => id).Take(n).ToListAsync(); days = days.Where(d => some.Contains(d.EmployeeId)); }
        var facts = await _desk.Facts(days).ToListAsync();
        var people = await _desk.People(facts.Select(f => f.Person));
        var ids = people.Keys.ToArray();
        var hidden = withPrivate ? await _desk.Db.EmployeePrivates.AsNoTracking().Where(p => ids.Contains(p.EmployeeId)).ToDictionaryAsync(p => p.EmployeeId) : [];
        List<PayPerson> list = [];
        foreach (var own in facts.GroupBy(f => f.Person))
        {
            var ordered = own.OrderBy(f => f.Date).ToList();
            var sum = new Tally();
            foreach (var f in ordered) sum.Add(f, _desk.PaidLeave(f.LeaveType), _desk.Clock.Today);
            list.Add(new PayPerson(people[own.Key], _desk.UnitName(ordered[^1].Unit), sum, hidden.GetValueOrDefault(own.Key), ordered.ToDictionary(f => f.Date.Day)));
        }
        list.Sort((a, b) => a.P.Order.CompareTo(b.P.Order));
        return list;
    }

    public async Task<Sheet> Sheet(PayrollLayout layout, int? only)
    {
        var fields = PayFields.For(layout.Row, First, _desk.LeaveTypes.Values);
        var cols = PayFields.Columns(layout, fields, First, _desk.Can);
        if (cols.Count == 0) throw new Problem("This layout has no column you may export.", "layout");
        var people = await People(_desk.Can(Permissions.PeoplePrivate) && layout.Columns.Any(c => fields.Any(f => f.Key == c.Field && f.Private)), only);
        List<PayLine> lines = [];
        if (layout.Row == PayrollRow.Punch)
        {
            // by the day a punch counts for: the end of a night shift stays with its month and its unit
            var days = Days();
            var punches = (await _desk.Db.Punches.IgnoreQueryFilters().AsNoTracking().Where(p => p.State == PunchState.Counted && p.Day >= First && p.Day <= Last && days.Any(d => d.EmployeeId == p.EmployeeId && d.Date == p.Day)).OrderBy(p => p.At).ThenBy(p => p.Id)
                .Select(p => new { p.EmployeeId, p.At, p.Day, p.Direction, Terminal = p.Terminal!.Name }).ToListAsync()).ToLookup(p => p.EmployeeId);
            foreach (var p in people) lines.AddRange(punches[p.P.Id].Select(x => new PayLine(p, x.Day is { } d ? p.Days.GetValueOrDefault(d.Day) : null, null, x.At, x.Direction, x.Terminal)));
        }
        else if (layout.Row == PayrollRow.Day)
            foreach (var p in people) lines.AddRange(p.Days.Values.OrderBy(d => d.Date).Select(d => new PayLine(p, d, (d.Shift ?? d.Planned) is { } s ? _desk.Shifts.GetValueOrDefault(s)?.Code : null, null, Direction.None, null)));
        else lines.AddRange(people.Select(p => new PayLine(p, null, null, null, Direction.None, null)));
        if (only is not null) lines = [.. lines.Take(12)];
        return Sheet<PayLine>.Make(lines, cols, cols, null, null, false, l => l.Who.P.Id, l => l.Day?.Date);
    }

    public async Task<List<PayrollCheck>> Checks(List<PayPerson> people)
    {
        var db = _desk.Db;
        var today = _desk.Clock.Today;
        List<PayrollCheck> list = [];
        void Add(string key, int count, string good, string title, string text, string? link, string? needs) => list.Add(new PayrollCheck(key, count == 0 ? CheckState.Ok : CheckState.Warning, count == 0 ? good : title, count == 0 ? "" : text, count, count == 0 || needs is not null && !_desk.Can(needs) ? null : link));
        static string N(int n, string one, string many) => $"{n.ToString("N0", CultureInfo.InvariantCulture)} {(n == 1 ? one : many)}";

        if (First > today) return [new("over", CheckState.Stop, "The month has not begun", "This month has not begun, so there is nothing to export.", 1, null)];
        Add("over", Last < today ? 0 : 1, "The month is over", "The month is not over", $"It ends on {Last.ToString("d MMMM", CultureInfo.InvariantCulture)}. Days after today are missing.", null, null);

        var units = await Days().Select(d => d.UnitId).Distinct().ToListAsync();
        var closed = await db.MonthLocks.Where(l => l.Month == First && units.Contains(l.UnitId)).Select(l => l.UnitId).ToListAsync();
        var openUnits = units.Except(closed).Select(u => _desk.UnitName(u)).Order(Order.Text).ToList();
        Add("closed", openUnits.Count, "Closed for all units", $"{N(openUnits.Count, "unit is", "units are")} not closed", $"Punches can still change the days of {string.Join(", ", openUnits.Take(3))}{(openUnits.Count > 3 ? $" and {openUnits.Count - 3} more" : "")}.", $"/time/closing?month={Key}", Permissions.TimeLock);

        var until = Last < today ? Last : today;
        var period = $"from={First:yyyy-MM-dd}&to={until:yyyy-MM-dd}{_chosen}";
        var single = (int)people.Sum(p => p.T.Single);
        Add("single", single, "No day with only one punch", N(single, "day has only one punch", "days have only one punch"), "Their hours are unknown. Add the missing punch, or the setting decides what the day is worth.", $"/time/exceptions?tab=single&{period}", Permissions.TimeView);

        var requests = db.Requests.Where(r => (r.State == RequestState.Waiting || r.State == RequestState.SentBack) && r.FirstDay <= Last && r.LastDay >= First);
        if (_units is { } mine) requests = requests.Where(r => mine.Contains(r.Employee!.UnitId));
        var asked = await requests.CountAsync();
        Add("requests", asked, "No open requests", N(asked, "request is open", "requests are open"), "Once decided, leave and corrected punches change the paid days.", $"/time/requests?view=open{_chosen}", Permissions.TimeView);

        var (begin, end) = (First.ToDateTime(default), Last.AddDays(1).ToDateTime(default));
        var waiting = db.Punches.Where(p => p.State == PunchState.Waiting && p.At >= begin && p.At < end);
        var issues = db.PunchIssues.Where(i => i.State == IssueState.Open && i.At >= begin && i.At < end);
        if (_units is { } own) { waiting = waiting.Where(p => own.Contains(p.Employee!.UnitId)); issues = issues.Where(i => i.EmployeeId != null ? own.Contains(i.Employee!.UnitId) : own.Contains(i.Terminal!.UnitId)); }
        var (undecided, unmatched) = (await waiting.CountAsync(), await issues.CountAsync());
        var loose = undecided + unmatched;
        Add("punches", loose, "Every punch has been looked at", N(loose, "punch does not count yet", "punches do not count yet"), "They wait for a decision, or could not be matched to a person.", $"/time/exceptions?{(unmatched == 0 ? "tab=waiting&" : "")}{period}", Permissions.TimeView);

        var staff = db.Employees.AsNoTracking().Where(e => (e.JoinDate == null || e.JoinDate <= Last) && (e.State == EmployeeState.Active || e.LeftOn != null && e.LeftOn >= First));
        if (_units is { } here) staff = staff.Where(e => here.Contains(e.UnitId));
        var back = (await db.Leavings.Where(l => l.ReturnedOn != null && l.LeftOn < Last && l.ReturnedOn > First).Select(l => new { l.EmployeeId, l.LeftOn, l.ReturnedOn }).ToListAsync()).ToLookup(l => l.EmployeeId);
        // all days count here, whatever unit they belong to: somebody who moved is not missing
        var known = await staff.Select(e => new { e.Id, e.JoinDate, LeftOn = e.State == EmployeeState.Active ? null : e.LeftOn, Rules = e.Rules.Any(), Days = db.Days.IgnoreQueryFilters().Count(d => d.EmployeeId == e.Id && d.Date >= First && d.Date <= Last) }).ToListAsync();
        // the time between leaving and coming back belongs to nobody
        var holes = known.Count(e => e.Days < Expected(First, until, e.JoinDate, e.LeftOn) - back[e.Id].Sum(l => Expected(First, until, l.LeftOn.AddDays(1), l.ReturnedOn!.Value.AddDays(-1))));
        Add("missing", holes, "Every day is on record", N(holes, "person has days missing", "people have days missing"), "Not every day of the month has been worked out for them, so paid days are too few. Work the month out again under Closing months.", $"/time/closing?month={Key}", Permissions.TimeSetup);
        var without = known.Count(e => !e.Rules);
        Add("rules", without, "Everybody has working rules", N(without, "person has no working rules", "people have no working rules"), "Without a shift and a weekly off their days cannot be judged.", "/people", Permissions.PeopleView);
        var twice = people.Count(p => !p.T.AddsUp);
        Add("twice", twice, "No day counts twice", N(twice, "person has a day that counts twice", "people have days that count twice"), "Leave was booked on a day that was worked or off.", $"/time/requests?view=decided&from={First:yyyy-MM-dd}&to={Last:yyyy-MM-dd}{_chosen}", Permissions.TimeView);
        return list;
    }

    /// <summary>How many days of the month somebody belongs to the company.</summary>
    internal static int Expected(DateOnly first, DateOnly last, DateOnly? joined, DateOnly? left)
    {
        var from = joined > first ? joined.Value : first;
        var to = left < last ? left.Value : last;
        return Math.Max(0, to.DayNumber - from.DayNumber + 1);
    }
}
