using FaceMarq.Time.Api;

namespace FaceMarq.Time;

/// <summary>Holiday calendars, and which unit follows which.</summary>
internal static class Holidays
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/holidays", async (int year, Db db, Clock clock) =>
        {
            var (first, last) = Year(year);
            var today = clock.Today;
            var holidays = await db.Holidays.AsNoTracking().Where(h => h.Date >= first && h.Date <= last).OrderBy(h => h.Date).ThenBy(h => h.Name).Select(h => new HolidayRow(h.Id, h.Name, h.Date, h.Groups.Select(g => g.Id).ToList())).ToListAsync();
            var units = await db.Units.AsNoTracking().Where(u => u.ArchivedAt == null).OrderBy(u => u.Name).Select(u => new CalendarUnit(u.Id, u.Name, u.Type!.Name, u.HolidayGroupId, db.Employees.Count(e => e.UnitId == u.Id && e.State == EmployeeState.Active))).ToListAsync();
            // people may have a calendar of their own, which beats the one of their unit
            var people = await db.Employees.Where(e => e.State == EmployeeState.Active).Select(e => new
            {
                Own = db.WorkRules.Where(r => r.EmployeeId == e.Id && r.Since <= today).OrderByDescending(r => r.Since).Select(r => r.HolidayGroupId).FirstOrDefault(), Unit = e.Unit!.HolidayGroupId,
            }).GroupBy(x => x).Select(g => new { g.Key.Own, g.Key.Unit, Count = g.Count() }).ToListAsync();
            var calendars = await db.HolidayGroups.AsNoTracking().OrderBy(g => g.ArchivedAt != null).ThenBy(g => g.Name).Select(g => new { g.Id, g.Name, Archived = g.ArchivedAt != null }).ToListAsync();
            return new HolidayYear(year, [.. calendars.Select(c => new CalendarRow(c.Id, c.Name, c.Archived, holidays.Count(h => h.CalendarIds.Contains(c.Id)), people.Where(p => (p.Own ?? p.Unit) == c.Id).Sum(p => p.Count), people.Where(p => p.Own == c.Id).Sum(p => p.Count)))],
                holidays, units, people.Where(p => (p.Own ?? p.Unit) is not { } id || calendars.Any(c => c.Id == id && c.Archived)).Sum(p => p.Count));
        }).Needs(Permissions.TimeSetup);

        api.MapPost("/holidays", async (HolidayInput[] input, Db db) =>
        {
            if (input.Length is 0 or > 200) throw new Problem("Choose at least one holiday.");
            foreach (var h in input) db.Holidays.Add(await Fill(db, new Holiday { Name = "" }, h));
            var twice = db.Holidays.Local.SelectMany(h => h.Groups, (h, g) => (h.Date, g.Id)).GroupBy(x => x).FirstOrDefault(g => g.Count() > 1);
            if (twice is not null) throw new Problem($"{twice.Key.Date:d MMM yyyy} is in the list twice for the same calendar.", "date");
            await db.SaveChangesAsync();
            return new SetupSaved(db.Holidays.Local.First().Id, true);
        }).Needs(Permissions.TimeSetup);

        api.MapPut("/holidays/{id:int}", async (int id, HolidayInput input, Db db) =>
        {
            var holiday = await db.Holidays.Include(h => h.Groups).FirstOrDefaultAsync(h => h.Id == id) ?? throw Problem.NotFound("holiday");
            var before = (holiday.Date, string.Join(',', holiday.Groups.Select(g => g.Id).Order()));
            await RefuseClosed(db, holiday.Date, [.. holiday.Groups.Select(g => g.Id)]);
            await Fill(db, holiday, input);
            var after = (holiday.Date, string.Join(',', holiday.Groups.Select(g => g.Id).Order()));
            if (before.Item2 != after.Item2) db.Audit("Changed", nameof(Holiday), $"calendars of {holiday.Name}, {holiday.Date:d MMM yyyy}", id, new { calendars = new[] { before.Item2, after.Item2 } });
            await db.SaveChangesAsync();
            return new SetupSaved(id, before != after);
        }).Needs(Permissions.TimeSetup);

        api.MapDelete("/holidays/{id:int}", async (int id, Db db) =>
        {
            var holiday = await db.Holidays.Include(h => h.Groups).FirstOrDefaultAsync(h => h.Id == id) ?? throw Problem.NotFound("holiday");
            await RefuseClosed(db, holiday.Date, [.. holiday.Groups.Select(g => g.Id)]);
            db.Holidays.Remove(holiday);
            await db.SaveChangesAsync();
            return new SetupSaved(id, true);
        }).Needs(Permissions.TimeSetup);

        api.MapGet("/holidays/suggestions", (int year) => { Year(year); return Suggest(year); }).Needs(Permissions.TimeSetup);

        /* ------------------------------------------------------------------------- calendars */

        api.MapPost("/calendars", async (CalendarInput input, Db db) =>
        {
            var calendar = new HolidayGroup { Name = await Name(db, 0, input.Name) };
            db.HolidayGroups.Add(calendar);
            await db.SaveChangesAsync();
            return new SetupSaved(calendar.Id, false);
        }).Needs(Permissions.TimeSetup);

        api.MapPut("/calendars/{id:int}", async (int id, CalendarInput input, Db db) =>
        {
            var calendar = await db.HolidayGroups.FindAsync(id) ?? throw Problem.NotFound("calendar");
            calendar.Name = await Name(db, id, input.Name);
            var moved = false;
            if (input.Archived && calendar.ArchivedAt is null)
            {
                // units of others use shared calendars too, so all of them count
                var units = await db.Units.IgnoreQueryFilters().Where(u => u.HolidayGroupId == id).ToListAsync();
                var rules = await db.WorkRules.Where(r => r.HolidayGroupId == id).ToListAsync();
                if (units.Count + rules.Count > 0)
                {
                    if (input.ReplaceWith is not { } other || other == id || !await db.HolidayGroups.AnyAsync(g => g.Id == other && g.ArchivedAt == null))
                        throw new Problem("Units or people still use this calendar. Choose the one they should follow instead.", "replaceWith");
                    foreach (var u in units) u.HolidayGroupId = other;
                    foreach (var r in rules) r.HolidayGroupId = other;
                    moved = true;
                }
                calendar.ArchivedAt = DateTimeOffset.UtcNow;
            }
            else if (!input.Archived) calendar.ArchivedAt = null;
            await db.SaveChangesAsync();
            return new SetupSaved(id, moved);
        }).Needs(Permissions.TimeSetup);

        api.MapPut("/calendars/units", async (UnitCalendar[] input, Db db) =>
        {
            var ids = input.Select(u => u.UnitId).ToArray();
            var units = await db.Units.Where(u => ids.Contains(u.Id)).ToListAsync();
            if (units.Count != ids.Distinct().Count()) throw Problem.NotFound("unit");
            var wanted = input.Select(u => u.CalendarId).OfType<int>().Distinct().ToArray();
            if (await db.HolidayGroups.CountAsync(g => wanted.Contains(g.Id) && g.ArchivedAt == null) != wanted.Length) throw Problem.NotFound("calendar");
            var changed = units.Count(u => u.HolidayGroupId != input.First(i => i.UnitId == u.Id).CalendarId);
            foreach (var u in units) u.HolidayGroupId = input.First(i => i.UnitId == u.Id).CalendarId;
            await db.SaveChangesAsync();
            return new SetupSaved(0, changed > 0);
        }).Needs(Permissions.TimeSetup);
    }

    private static (DateOnly, DateOnly) Year(int year) => year is >= 2000 and <= 2100 ? (new(year, 1, 1), new(year, 12, 31)) : throw new Problem("Choose a year between 2000 and 2100.", "year");

    private static async Task<string> Name(Db db, int id, string? text)
    {
        var name = (text ?? "").Trim();
        if (name.Length is 0 or > 100) throw new Problem("Enter a name.", "name");
        if (await db.HolidayGroups.AnyAsync(g => g.Id != id && g.Name.ToLower() == name.ToLower())) throw new Problem("This name is already used.", "name");
        return name;
    }

    private static async Task<Holiday> Fill(Db db, Holiday holiday, HolidayInput input)
    {
        var name = (input.Name ?? "").Trim();
        if (name.Length is 0 or > 120) throw new Problem("Enter a name.", "name");
        if (input.Date is not { } date || date.Year is < 2000 or > 2100) throw new Problem($"Enter the date of {name}.", "date");
        if (input.CalendarIds.Count == 0) throw new Problem("Choose at least one calendar.", "calendarIds");
        var groups = await db.HolidayGroups.Where(g => input.CalendarIds.Contains(g.Id)).ToListAsync();
        if (groups.Count != input.CalendarIds.Distinct().Count()) throw Problem.NotFound("calendar");
        if (await db.Holidays.Where(h => h.Id != holiday.Id && h.Date == date && h.Groups.Any(g => input.CalendarIds.Contains(g.Id))).Select(h => h.Name).FirstOrDefaultAsync() is { } other) throw new Problem($"{date:d MMM yyyy} is already {other} in one of these calendars.", "date");
        await RefuseClosed(db, date, [.. input.CalendarIds]);
        (holiday.Name, holiday.Date, holiday.Groups) = (name, date, groups);
        return holiday;
    }

    /// <summary>A holiday may not change a month that is closed for anybody who follows its calendars.</summary>
    private static async Task RefuseClosed(Db db, DateOnly date, int[] calendars)
    {
        var month = Scope.FirstOf(date);
        // calendars are shared by all units, so foreign ones count as well
        var unit = await db.MonthLocks.IgnoreQueryFilters().Where(l => l.Month == month && (l.Unit!.HolidayGroupId != null && calendars.Contains(l.Unit.HolidayGroupId.Value)
            || db.WorkRules.Any(r => r.HolidayGroupId != null && calendars.Contains(r.HolidayGroupId.Value) && db.Employees.IgnoreQueryFilters().Any(e => e.Id == r.EmployeeId && e.UnitId == l.UnitId)))).Select(l => l.Unit!.Name).FirstOrDefaultAsync();
        if (unit is not null) throw UnitHistory.ClosedMonth(date, unit);
    }

    /* --------------------------------------------------------------------------- suggestions */

    /// <summary>
    /// Common Indian holidays as a starting point, never as an official list. Dates that follow the moon are only known here for some
    /// years and can differ by a day between states; where none is known the date stays empty for people to fill in.
    /// </summary>
    private static List<HolidaySuggestion> Suggest(int year)
    {
        List<HolidaySuggestion> list =
        [
            new("New Year's Day", new(year, 1, 1), true), new("Republic Day", new(year, 1, 26), true), new("Ambedkar Jayanti", new(year, 4, 14), true), new("Labour Day", new(year, 5, 1), true),
            new("Independence Day", new(year, 8, 15), true), new("Gandhi Jayanti", new(year, 10, 2), true), new("Christmas", new(year, 12, 25), true), new("Good Friday", Easter(year).AddDays(-2), true),
        ];
        var known = Moving.GetValueOrDefault(year);
        list.AddRange(MovingNames.Select((name, i) => new HolidaySuggestion(name, known is null ? null : DateOnly.ParseExact($"{year}-{known[i]}", "yyyy-MM-dd"), false)));
        return [.. list.OrderBy(h => h.Date is null).ThenBy(h => h.Date)];
    }

    private static readonly string[] MovingNames = ["Saraswati Puja", "Holi", "Eid al-Fitr", "Ram Navami", "Buddha Purnima", "Eid al-Adha", "Muharram", "Raksha Bandhan", "Janmashtami", "Ganesh Chaturthi", "Milad-un-Nabi", "Durga Puja, Ashtami", "Dussehra", "Diwali", "Guru Nanak Jayanti"];
    private static readonly Dictionary<int, string[]> Moving = new()
    {
        [2026] = ["01-23", "03-04", "03-21", "03-26", "05-01", "05-27", "06-26", "08-28", "09-04", "09-14", "08-26", "10-19", "10-20", "11-08", "11-24"],
        [2027] = ["02-11", "03-22", "03-10", "04-15", "05-20", "05-17", "06-15", "08-17", "08-25", "09-04", "08-15", "10-07", "10-09", "10-29", "11-14"],
    };

    /// <summary>Easter Sunday in the Gregorian calendar.</summary>
    private static DateOnly Easter(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = (19 * a + b - b / 4 - (b - (b + 8) / 25 + 1) / 3 + 15) % 30, e = (32 + 2 * (b % 4) + 2 * (c / 4) - d - c % 4) % 7, m = (a + 11 * d + 22 * e) / 451;
        var n = d + e - 7 * m + 114;
        return new(year, n / 31, n % 31 + 1);
    }
}
