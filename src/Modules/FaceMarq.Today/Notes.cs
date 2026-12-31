using FaceMarq.Today.Api;
using Npgsql;

namespace FaceMarq.Today;

/// <summary>Things that want somebody's attention today.</summary>
internal static class Notes
{
    private const int OccasionDays = 7, DocumentDays = 30;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/terminals", async (int[]? unit, Board board, Db db, Clock clock) =>
        {
            var area = await board.Within(unit);
            var (all, units) = (area.Chosen is null, area.Chosen ?? []);
            var limit = clock.Utc - board.Quiet;
            var mine = db.Terminals.AsNoTracking().Where(t => t.RetiredAt == null && (all || units.Contains(t.UnitId)));
            var silent = await mine.Where(t => t.LastSeen == null || t.LastSeen < limit).OrderBy(t => t.LastSeen == null).ThenByDescending(t => t.LastSeen).ThenBy(t => t.Name)
                .Select(t => new { t.Id, t.Name, t.UnitId, t.LastSeen, People = db.TerminalPeople.IgnoreQueryFilters().Count(p => p.TerminalId == t.Id && p.State != OnTerminal.Removing), Contact = t.Contact ?? db.Units.IgnoreQueryFilters().Where(u => u.Id == t.UnitId).Select(u => u.Contact).FirstOrDefault() }).ToListAsync();
            var names = await db.Units.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name); // a shared terminal can stand in a unit this user does not see
            var total = await mine.CountAsync();
            return new TerminalWatch(total, total - silent.Count, [.. silent.Select(t => new SilentTerminal(t.Id, t.Name, names[t.UnitId], t.LastSeen is { } at ? clock.ToLocal(at) : null, t.People, t.Contact?.Name, t.Contact?.Phone))]);
        }).Needs(Permissions.TodayView, Permissions.TerminalsView);

        api.MapGet("/todo", async (int[]? unit, Board board, Db db, Clock clock, Settings settings, Me me) =>
        {
            var area = await board.Within(unit);
            var (all, units) = (area.Units is null, area.Units ?? []);
            List<Todo> list = [];
            void Add(TodoKind kind, int count, DateTime? since = null) { if (count > 0) list.Add(new(kind, count, since)); }
            DateTime? Local(DateTimeOffset? at) => at is { } t ? clock.ToLocal(t) : null;

            if (me.Can(Permissions.RequestsDecide) || me.Can(Permissions.TimeView))
            {
                var waiting = db.Requests.Where(r => r.State == RequestState.Waiting && (all || units.Contains(r.Employee!.UnitId)));
                Add(TodoKind.Requests, await waiting.CountAsync(), Local(await waiting.MinAsync(r => (DateTimeOffset?)r.CreatedAt)));
            }
            if (me.Can(Permissions.TimeView))
            {
                var issues = db.PunchIssues.Where(i => i.State == IssueState.Open && (all || (i.EmployeeId != null ? units.Contains(i.Employee!.UnitId) : units.Contains(i.Terminal!.UnitId))));
                Add(TodoKind.Unknown, await issues.CountAsync(), await issues.MinAsync(i => (DateTime?)i.At));
                var phone = db.Punches.Where(p => p.State == PunchState.Waiting && (all || units.Contains(p.Employee!.UnitId)));
                Add(TodoKind.PhonePunches, await phone.CountAsync(), await phone.MinAsync(p => (DateTime?)p.At));
                var single = await db.Database.SqlQueryRaw<Single>("""
                    select count(*)::int as count, min(d.date) as first from days d left join shifts s on s.id = d.shift_id
                    where d.date > @today - 31 and d.code = 'OnePunch' and (@all or d.unit_id = any(@units)) and (d.date < @today - 1
                      or d.date = @today and s.early_before is not null and not (s.ends_at <= s.starts_at and s.starts_at <> 0) and @now > s.ends_at + @nightout
                      or d.date = @today - 1 and (s.id is null or not (s.ends_at <= s.starts_at and s.starts_at <> 0) or @now > s.ends_at + @nightout))
                    """, [new NpgsqlParameter("today", clock.Today), new NpgsqlParameter("now", (int)clock.Now.TimeOfDay.TotalMinutes), new NpgsqlParameter("nightout", settings.Int("time.nightOut")), .. Board.Of(area)]).ToListAsync();
                Add(TodoKind.MissingPunch, single[0].Count, single[0].First?.ToDateTime(TimeOnly.MinValue));
            }
            // a terminal nobody installed belongs to no unit yet, so only those who see all units are told
            if (me.Can(Permissions.TerminalsManage) && me.Units is null) Add(TodoKind.NewTerminal, await db.UnknownTerminals.CountAsync(), Local(await db.UnknownTerminals.MinAsync(t => (DateTimeOffset?)t.FirstSeen)));
            if (me.Can(Permissions.TerminalsSend))
            {
                var failed = db.TerminalJobs.Where(j => j.State == JobState.Failed && j.FinishedAt > clock.Utc.AddDays(-7) && (all || units.Contains(j.Terminal!.UnitId)));
                Add(TodoKind.FailedJobs, await failed.CountAsync(), Local(await failed.MinAsync(j => j.FinishedAt)));
            }
            return list;
        }).Needs(Permissions.TodayView);

        api.MapGet("/occasions", async (int[]? unit, Board board, Db db, Clock clock) =>
        {
            var area = await board.Within(unit);
            var (all, units) = (area.Units is null, area.Units ?? []);
            var days = Enumerable.Range(0, OccasionDays).Select(clock.Today.AddDays).ToList();
            // 29 February is kept on the 28th in other years
            var keys = days.Select(d => d.Month * 100 + d.Day).Concat(days.Any(d => d is { Month: 2, Day: 28 }) && !DateTime.IsLeapYear(clock.Today.Year) ? [229] : []).ToArray();
            var people = await db.Employees.AsNoTracking().Where(e => e.State == EmployeeState.Active && (all || units.Contains(e.UnitId))
                && (e.BirthDate != null && keys.Contains(e.BirthDate.Value.Month * 100 + e.BirthDate.Value.Day) || e.JoinDate != null && keys.Contains(e.JoinDate.Value.Month * 100 + e.JoinDate.Value.Day)))
                .Select(e => new { e.Id, e.Name, e.EmpNo, e.PhotoId, Unit = e.Unit!.Name, e.BirthDate, e.JoinDate }).ToListAsync();
            List<Occasion> list = [];
            foreach (var p in people)
                foreach (var (from, birthday) in new[] { (p.BirthDate, true), (p.JoinDate, false) })
                    if (from is { } start)
                        list.AddRange(days.Where(d => d.Year > start.Year && start.AddYears(d.Year - start.Year) == d).Select(d => new Occasion(p.Id, p.Name, p.EmpNo, p.PhotoId, p.Unit, d, birthday, d.Year - start.Year)));
            return list.OrderBy(o => o.Date).ThenByDescending(o => o.Birthday).ThenBy(o => o.Name).Take(60).ToList();
        }).Needs(Permissions.PeopleView);

        api.MapGet("/documents", async (int[]? unit, Board board, Db db, Clock clock) =>
        {
            var area = await board.Within(unit);
            var (all, units) = (area.Units is null, area.Units ?? []);
            var until = clock.Today.AddDays(DocumentDays);
            // an old paper does not matter once there is a newer one of the same kind
            var ending = db.EmployeeDocuments.AsNoTracking().Where(d => d.ValidUntil <= until && d.Employee!.State == EmployeeState.Active && (all || units.Contains(d.Employee.UnitId)) && !db.EmployeeDocuments.Any(o => o.EmployeeId == d.EmployeeId && o.Kind == d.Kind && o.ValidUntil > d.ValidUntil));
            return new EndingDocuments(await ending.Select(d => d.EmployeeId).Distinct().CountAsync(),
                await ending.OrderBy(d => d.ValidUntil).ThenBy(d => d.Employee!.Name).Take(6).Select(d => new EndingDocument(d.Id, d.EmployeeId, d.Employee!.Name, d.Employee.EmpNo, d.Employee.PhotoId, d.Employee.Unit!.Name, d.Kind, d.ValidUntil)).ToListAsync());
        }).Needs(Permissions.PeopleView);
    }

    private sealed record Single(int Count, DateOnly? First);
}
