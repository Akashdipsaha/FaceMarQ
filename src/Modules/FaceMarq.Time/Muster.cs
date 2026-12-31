using FaceMarq.Time.Api;

namespace FaceMarq.Time;

/// <summary>People by days of a month.</summary>
internal static class Muster
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/muster", async (string month, MusterView? view, [AsParameters] PeopleFilter f, int? skip, int? take, Db db, Board board, Clock clock, Settings settings) =>
        {
            var first = Scope.Month(month);
            var days = await Month(db, first, f);
            var (rows, total) = await Read(db, days, first, view ?? MusterView.Symbol, skip ?? 0, Math.Clamp(take ?? 100, 1, 200), Moment.Of(clock, settings));
            var perDay = skip is null or 0 ? await days.GroupBy(d => d.Date).Select(g => new DayTotal(g.Key, g.Count(d => d.Code == DayCode.Present || d.Code == DayCode.HalfDay || d.Code == DayCode.OnePunch),
                g.Count(d => d.Code == DayCode.Absent && !d.IsRest && !d.IsHoliday && d.LeaveDays == 0), g.Count())).ToListAsync() : [];
            // today only those are absent who should be here by now, as on the start page
            if (perDay.FindIndex(d => d.Date == clock.Today) is >= 0 and var i) perDay[i] = perDay[i] with { Absent = await (await States.On(clock.Today, days.Where(d => d.Date == clock.Today), board, Moment.Of(clock, settings)))(RegisterState.Absent).CountAsync() };
            var closed = await db.MonthLocks.Where(l => l.Month == first).Select(l => l.Unit!.Name).OrderBy(n => n).ToListAsync();
            return new MusterPage(rows, total, [.. perDay.OrderBy(d => d.Date)], closed);
        }).Needs(Permissions.TimeView);

        api.MapGet("/muster/export", async (string month, MusterView? view, [AsParameters] PeopleFilter f, string? format, Db db, Clock clock, Settings settings) =>
        {
            var first = Scope.Month(month);
            var (rows, _) = await Read(db, await Month(db, first, f), first, view ?? MusterView.Symbol, 0, 20_000, Moment.Of(clock, settings));
            db.Audit("Exported", "Muster", $"Muster of {first:MMMM yyyy}, {rows.Count} people");
            await db.SaveChangesAsync();
            var cells = Enumerable.Range(0, DateTime.DaysInMonth(first.Year, first.Month)).Select(i => new Column<MusterRow>($"{i + 1} {first.AddDays(i):ddd}",
                r => (view is null or MusterView.Symbol ? null : r.Values![i]) ?? (r.Symbols[i] is { } s ? Symbols.Shown(s) : null), view == MusterView.InOut ? 13 : 7));
            return Sheets.Download($"Muster {month}", rows,
            [
                new("Emp No", r => r.EmpNo, 14), new("Name", r => r.Name, 28), new("Unit", r => r.Unit, 18), new("Department", r => r.Department, 18), .. cells,
                new("Present", r => r.Totals.Worked, 9), new("Single punch", r => r.Totals.Single, 12), new("Absent", r => r.Totals.Absent, 8), new("Weekly off", r => r.Totals.WeeklyOff, 10), new("Holiday", r => r.Totals.Holiday, 8),
                new("Leave", r => r.Totals.Leave, 8), new("On duty", r => r.Totals.Duty, 8), new("Late", r => r.Totals.Late, 7), new("Left early", r => r.Totals.Early, 10), new("Worked", r => Scope.Hours(r.Totals.WorkMinutes), 9), new("Overtime", r => Scope.Hours(r.Totals.OvertimeMinutes), 9), new("Paid days", r => r.Totals.Paid, 9),
            ], format, $"Muster, {first:MMMM yyyy}");
        }).Needs(Permissions.TimeView);
    }

    private static Task<IQueryable<Day>> Month(Db db, DateOnly first, PeopleFilter f)
    {
        var last = Scope.LastOf(first);
        return Scope.Days(db).Where(d => d.Date >= first && d.Date <= last).Of(f, db);
    }

    private static async Task<(List<MusterRow> Rows, int Total)> Read(Db db, IQueryable<Day> days, DateOnly first, MusterView view, int skip, int take, Moment moment)
    {
        // people come from their days, which were already limited to the units of this user
        var people = db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => days.Any(d => d.EmployeeId == e.Id));
        var total = await people.CountAsync();
        var page = await people.OrderBy(e => e.Name).ThenBy(e => e.Id).Skip(skip).Take(take).Select(e => new { e.Id, e.Name, e.EmpNo, e.PhotoId, Unit = e.Unit!.Name, Department = e.Department!.Name }).ToListAsync();
        var ids = page.Select(p => p.Id).ToArray();
        var all = (await days.Where(d => ids.Contains(d.EmployeeId)).Select(d => new
        {
            Day = d, d.Shift, d.PlannedShift, Unit = d.Unit!.Name,
        }).ToListAsync()).ConvertAll(d =>
        {
            (d.Day.Shift, d.Day.PlannedShift) = (d.Shift, d.PlannedShift);
            return new { Facts = DayFacts.Of(d.Day, moment), d.Day.Symbol, d.Day.Corrected, Shift = (d.Shift ?? d.PlannedShift)?.Code, d.Day.FirstIn, Out = d.Day.Punches > 1 ? d.Day.LastPunch : null, d.Unit };
        }).ToLookup(d => d.Facts.EmployeeId);
        var length = DateTime.DaysInMonth(first.Year, first.Month);
        return ([.. page.Select(p =>
        {
            var symbols = new string?[length];
            var values = view == MusterView.Symbol ? null : new string?[length];
            List<int> corrected = [];
            foreach (var d in all[p.Id])
            {
                var i = d.Facts.Date.Day - 1;
                symbols[i] = d.Facts.Date == moment.Today && d.Symbol == "A" ? null : d.Facts.AtWork && d.Symbol == "PX" ? "P" : d.Symbol;
                if (d.Corrected) corrected.Add(i);
                if (values is not null) values[i] = view switch
                {
                    MusterView.Shift => d.Shift,
                    MusterView.InOut => d.FirstIn is null ? null : $"{d.FirstIn:HH:mm}{(d.Out is null ? "" : $" {d.Out:HH:mm}")}",
                    MusterView.Hours => d.Facts.Work is { } w ? Scope.Hours(w) : null,
                    MusterView.Overtime => d.Facts.Overtime > 0 ? Scope.Hours(d.Facts.Overtime) : null,
                    _ => d.Facts.Late + d.Facts.Early > 0 ? $"{d.Facts.Late + d.Facts.Early}" : null,
                };
            }
            return new MusterRow(p.Id, p.Name, p.EmpNo, p.PhotoId, all[p.Id].MaxBy(d => d.Facts.Date)?.Unit ?? p.Unit, p.Department, symbols, values, corrected, DayFacts.Sum(all[p.Id].Select(d => d.Facts), moment.Today));
        })], total);
    }
}
