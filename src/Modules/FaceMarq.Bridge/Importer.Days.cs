using FaceMarq.Bridge.Api;
using Npgsql;
using NpgsqlTypes;

namespace FaceMarq.Bridge;

internal sealed partial class Importer
{
    private const int DayPageSize = 10000;

    /// <summary>
    /// Copies the days of closed months exactly as the old system had worked them out, because wages were paid on them, and closes
    /// these months. Months that were copied before and opened again in FaceMarQ since are left alone.
    /// </summary>
    /// <param name="before">Months copied by earlier imports.</param>
    public async Task<(List<MonthCheck> Months, List<DateOnly> Copied)> Days(DateOnly from, DateOnly lastMonth, IReadOnlyCollection<DateOnly> before)
    {
        var first = new DateOnly(from.Year, from.Month, 1);
        var until = lastMonth.AddMonths(1);
        var units = await db.Units.AsNoTracking().Select(u => u.Id).ToListAsync(_cancel);
        var locks = (await db.MonthLocks.AsNoTracking().Select(l => new { l.UnitId, l.Month }).ToListAsync(_cancel)).Select(l => (l.UnitId, l.Month)).ToHashSet();
        var months = Enumerable.Range(0, Math.Max(0, (until.Year - first.Year) * 12 + until.Month - first.Month)).Select(first.AddMonths).ToList();
        // a unit added later has no closed months of its own yet, so one closed unit is enough
        var opened = months.Where(m => before.Contains(m) && units.TrueForAll(u => !locks.Contains((u, m)))).ToHashSet();
        foreach (var m in opened) _report.Note("opened", "Months opened again in FaceMarQ", "Their days belong to FaceMarQ now and were not copied again.", false, m.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture));

        var people = _links.OfKind("person").ToDictionary(l => long.Parse(l.Old, System.Globalization.CultureInfo.InvariantCulture), l => l.New);
        var homes = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.UnitId, _cancel);
        var moves = (await db.EmployeeUnits.AsNoTracking().OrderByDescending(u => u.Since).ToListAsync(_cancel)).ToLookup(u => u.EmployeeId);
        var shifts = (await db.Shifts.AsNoTracking().ToListAsync(_cancel)).ToDictionary(s => s.Id, s => s.ToTimes());
        Dictionary<DateOnly, long[]> sums = [];

        await db.Database.OpenConnectionAsync(_cancel);
        try
        {
            await Run("""
                create temp table if not exists smf_day (employee_id int, date date, unit_id int, planned int, shift int, rest boolean, holiday boolean, first_in timestamp, last_out timestamp, last_punch timestamp,
                  late int, early int, before int, after int, work int, overtime int, code text, pay numeric, symbol text, corrected boolean);
                truncate smf_day
                """);
            var (after, read) = (OldDatabase.First, 0);
            await using (var copy = await Connection.BeginBinaryImportAsync("copy smf_day from stdin (format binary)", _cancel))
            {
                while (true)
                {
                    var page = await _old.Read(OldQuery.DayPage, r => new OldDay(r.Guid("ID")!.Value, r.Long("EmployeeID")!.Value, r.Date("Date")!.Value, r.Clock("InTime"), r.Clock("OutTime"), r.Clock("LastPunch"),
                        r.Int("LateIn") ?? 0, r.Int("EarlyOut") ?? 0, r.Int("EntryExtraTime") ?? 0, r.Int("EndExtraTime") ?? 0, r.Int("WorkingTime"), r.Int("OverTime") ?? 0, r.Raw("AttendanceStatus") ?? "AA", r.Text("ShiftAllocated"), r.Text("ShiftReported"), r.Decimal("ApplicablePayFactor") ?? 0),
                        _cancel, ("@size", DayPageSize), ("@after", after), ("@from", first < from ? from : first), ("@until", until));
                    foreach (var d in page)
                    {
                        var month = new DateOnly(d.Date.Year, d.Date.Month, 1);
                        if (opened.Contains(month)) { _report.Count("Days", read: 1, left: 1); continue; }
                        var status = Mapping.Status(d.Status);
                        Add(sums, month, d, status);
                        if (!people.TryGetValue(d.PersonId, out var e) || !homes.TryGetValue(e, out var home)) { _report.Count("Days", read: 1, left: 1); continue; }
                        var shift = _links.Of("shift", d.Worked);
                        var times = Mapping.Times(d.Date, d.In, d.Out, d.Last, shift is { } s ? shifts.GetValueOrDefault(s) : null);
                        await copy.StartRowAsync(_cancel);
                        await copy.WriteAsync(e, NpgsqlDbType.Integer, _cancel);
                        await copy.WriteAsync(d.Date, NpgsqlDbType.Date, _cancel);
                        await copy.WriteAsync((moves[e].FirstOrDefault(m => m.Since <= d.Date) ?? moves[e].LastOrDefault())?.UnitId ?? home, NpgsqlDbType.Integer, _cancel);
                        await Number(copy, _links.Of("shift", d.Planned));
                        await Number(copy, shift);
                        await copy.WriteAsync(status.IsRest, NpgsqlDbType.Boolean, _cancel);
                        await copy.WriteAsync(status.IsHoliday, NpgsqlDbType.Boolean, _cancel);
                        foreach (var t in new[] { times.In, times.Out, times.Last })
                            if (t is { } time) await copy.WriteAsync(time, NpgsqlDbType.Timestamp, _cancel);
                            else await copy.WriteNullAsync(_cancel);
                        await copy.WriteAsync(d.Late, NpgsqlDbType.Integer, _cancel);
                        await copy.WriteAsync(d.Early, NpgsqlDbType.Integer, _cancel);
                        await copy.WriteAsync(d.Before, NpgsqlDbType.Integer, _cancel);
                        await copy.WriteAsync(d.After, NpgsqlDbType.Integer, _cancel);
                        await Number(copy, d.Work);
                        await copy.WriteAsync(d.Overtime, NpgsqlDbType.Integer, _cancel);
                        await copy.WriteAsync(status.Code.ToString(), NpgsqlDbType.Text, _cancel);
                        await copy.WriteAsync(d.Pay, NpgsqlDbType.Numeric, _cancel);
                        await copy.WriteAsync(Symbols.For(status.Code, status.IsRest, status.IsHoliday, d.Late, d.Early), NpgsqlDbType.Text, _cancel);
                        await copy.WriteAsync(status.Corrected, NpgsqlDbType.Boolean, _cancel);
                    }
                    _progress(read += page.Count, 0);
                    if (page.Count < DayPageSize) break;
                    after = page[^1].Id;
                }
                await copy.CompleteAsync(_cancel);
            }

            await using var transaction = await db.Database.BeginTransactionAsync(_cancel);
            var stored = Convert.ToInt32(await One("select count(*) from smf_day"));
            var known = Convert.ToInt32(await One("select count(*) from smf_day s join days d on d.employee_id = s.employee_id and d.date = s.date"));
            const string Values = "unit_id, planned_shift_id, shift_id, is_rest, is_holiday, leave_type_id, leave_days, first_in, last_out, last_punch, punches, late_minutes, early_minutes, excused, before_minutes, after_minutes, work_minutes, overtime_minutes, code, pay, symbol, corrected";
            var columns = Values.Split(", ");
            // the number of punches is not stored in the old system; without punches here it is at least the times that are known
            var changed = await Count($"""
                insert into days (employee_id, date, {Values})
                select s.employee_id, s.date, s.unit_id, s.planned, s.shift, s.rest, s.holiday, null, 0, s.first_in, s.last_out, s.last_punch,
                  coalesce(p.n, case when s.first_in is null then 0 when s.last_out is null then 1 else 2 end), s.late, s.early, false, s.before, s.after, s.work, s.overtime, s.code, s.pay, s.symbol, s.corrected
                from smf_day s left join (select employee_id, day, count(*)::int n from punches where state = 'Counted' group by employee_id, day) p on p.employee_id = s.employee_id and p.day = s.date
                on conflict (employee_id, date) do update set {string.Join(", ", columns.Select(c => $"{c} = excluded.{c}"))}
                where ({string.Join(", ", columns.Select(c => $"days.{c}"))}) is distinct from ({string.Join(", ", columns.Select(c => $"excluded.{c}"))})
                """);
            _report.Count("Days", read: stored, added: stored - known, changed: changed - (stored - known), same: stored - changed);

            var closing = months.Except(opened).ToArray();
            var closed = await db.Database.ExecuteSqlAsync($"""
                insert into month_locks (unit_id, month, locked_at, locked_by_id) select u.id, m, now(), {db.Actor.UserId}::int from units u cross join unnest({closing}) m on conflict (unit_id, month) do nothing
                """, _cancel);
            if (closed > 0) db.Audit("Closed", "MonthLock", $"{closing.Length} months of {units.Count} units, copied from the old records", null, new { From = closing[0], Until = closing[^1] });
            await db.SaveChangesAsync(_cancel);
            await Run("truncate smf_day");
            await transaction.CommitAsync(_cancel);
            db.ChangeTracker.Clear();

            List<MonthCheck> checks = [];
            foreach (var (month, s) in sums.OrderBy(s => s.Key))
                checks.Add(new(month, new((int)s[0], (int)s[1], (int)s[2], (int)s[3], (int)s[4], (int)s[5], s[6], s[7]), await SumsHere(month)));
            return (checks, closing.ToList());
        }
        finally { await db.Database.CloseConnectionAsync(); }

        async Task Number(NpgsqlBinaryImporter copy, int? value)
        {
            if (value is { } v) await copy.WriteAsync(v, NpgsqlDbType.Integer, _cancel);
            else await copy.WriteNullAsync(_cancel);
        }
        async Task<object?> One(string sql)
        {
            await using var command = new NpgsqlCommand(sql, Connection) { CommandTimeout = 300 };
            return await command.ExecuteScalarAsync(_cancel);
        }
        async Task<int> Count(string sql)
        {
            await using var command = new NpgsqlCommand(sql, Connection) { CommandTimeout = 900 };
            return await command.ExecuteNonQueryAsync(_cancel);
        }
    }

    /// <summary>Counted the way the old system's reports do: one punch is present, and a day off is not an absence.</summary>
    private static void Add(Dictionary<DateOnly, long[]> sums, DateOnly month, OldDay d, DayStatus s)
    {
        if (!sums.TryGetValue(month, out var m)) sums[month] = m = new long[8];
        m[0]++;
        if (s.Code != DayCode.Absent) m[1]++;
        else if (!s.IsRest && !s.IsHoliday) m[2]++;
        if (s.Code == DayCode.OnePunch) m[3]++;
        if (d.Late > 0) m[4]++;
        if (d.Early > 0) m[5]++;
        (m[6], m[7]) = (m[6] + (d.Work ?? 0), m[7] + d.Overtime);
    }

    private async Task<MonthSums> SumsHere(DateOnly month)
    {
        var next = month.AddMonths(1);
        return await db.Days.AsNoTracking().Where(d => d.Date >= month && d.Date < next).GroupBy(_ => 1).Select(g => new MonthSums(g.Count(), g.Count(d => d.Code != DayCode.Absent), g.Count(d => d.Code == DayCode.Absent && !d.IsRest && !d.IsHoliday),
            g.Count(d => d.Code == DayCode.OnePunch), g.Count(d => d.LateMinutes > 0), g.Count(d => d.EarlyMinutes > 0), g.Sum(d => (long)(d.WorkMinutes ?? 0)), g.Sum(d => (long)d.OvertimeMinutes))).FirstOrDefaultAsync(_cancel) ?? new(0, 0, 0, 0, 0, 0, 0, 0);
    }

    /// <summary>Works out the open days from the punches.</summary>
    public async Task Open(DateOnly from, IReadOnlyCollection<int> people)
    {
        // whoever left before has no open days, unless a punch says otherwise
        var start = from.ToDateTime(TimeOnly.MinValue);
        var ids = await db.Employees.AsNoTracking().Where(e => people.Contains(e.Id) && (e.LeftOn == null || e.LeftOn >= from || db.Punches.Any(p => p.EmployeeId == e.Id && p.At >= start))).Select(e => e.Id).ToListAsync(_cancel);
        await days.Rebuild(ids, from, clock.Today, new Progress((done, total) => { _progress(done, total); return Task.CompletedTask; }), _cancel);
    }

    /// <summary>
    /// Works out days of closed months again from the punches and compares them with what the old system had stored.
    /// Everything happens inside a transaction that is undone.
    /// </summary>
    public async Task<Agreement?> Compare(DateOnly lastMonth, int sample)
    {
        var (from, to) = (lastMonth.AddMonths(-1), lastMonth.AddMonths(1).AddDays(-1));
        var ids = await db.Days.AsNoTracking().Where(d => d.Date >= from && d.Date <= to && d.Punches > 0).Select(d => d.EmployeeId).Distinct().OrderBy(x => x).ToListAsync(_cancel);
        if (ids.Count == 0) return null;
        // spread evenly, so all units are in it, and the same people every time
        ids = [.. Enumerable.Range(0, Math.Min(sample, ids.Count)).Select(i => ids[(int)((long)i * ids.Count / Math.Min(sample, ids.Count))])];
        Dictionary<string, (int Count, string Example)> differences = [];
        var (total, same, done) = (0, 0, 0);
        foreach (var part in ids.Chunk(25))
        {
            await using (var transaction = await db.Database.BeginTransactionAsync(_cancel))
            {
                Task<List<Day>> Stored() => db.Days.AsNoTracking().Include(d => d.Employee).Include(d => d.PlannedShift).Include(d => d.Shift).Where(d => part.Contains(d.EmployeeId) && d.Date >= from && d.Date <= to).ToListAsync(_cancel);
                var old = await Stored();
                await db.MonthLocks.Where(l => l.Month >= from && l.Month <= to).ExecuteDeleteAsync(_cancel);
                await days.Rebuild(part, from, to, null, _cancel);
                db.ChangeTracker.Clear();
                var fresh = (await Stored()).ToDictionary(d => (d.EmployeeId, d.Date));
                foreach (var o in old)
                {
                    total++;
                    var n = fresh.GetValueOrDefault((o.EmployeeId, o.Date));
                    if (Difference(o, n) is not { } what) { same++; continue; }
                    var example = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{o.Employee!.EmpNo}, {o.Date:d MMM}: {Brief(o)}, FaceMarQ {(n is null ? "has no day" : Brief(n))}");
                    differences[what] = differences.TryGetValue(what, out var d) ? (d.Count + 1, d.Example) : (1, example);
                }
                await transaction.RollbackAsync(_cancel);
            }
            db.ChangeTracker.Clear();
            _progress(done += part.Length, ids.Count);
        }
        return new(from, to, ids.Count, total, same, [.. differences.OrderByDescending(d => d.Value.Count).Select(d => new AgreementLine(d.Key, d.Value.Count, d.Value.Example))]);
    }

    private static string Brief(Day d) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{d.Symbol} {d.FirstIn:HH:mm}–{d.LastOut:HH:mm} {d.Shift?.Code}, work {d.WorkMinutes ?? 0}, late {d.LateMinutes}, early {d.EarlyMinutes}, overtime {d.OvertimeMinutes}");

    /// <summary>The first thing in which two days differ, in the order in which one leads to the next.</summary>
    private static string? Difference(Day old, Day? now) =>
        now is null ? "The day is outside the time of employment"
        : (old.IsRest, old.IsHoliday) != (now.IsRest, now.IsHoliday) ? "Weekly off or holiday"
        : old.FirstIn != now.FirstIn || old.LastOut != now.LastOut ? "First in or last out"
        : old.Code != now.Code ? "Present, absent or one punch"
        : old.ShiftId != now.ShiftId ? "Shift that was worked"
        : (old.LateMinutes, old.EarlyMinutes) != (now.LateMinutes, now.EarlyMinutes) ? "Late or early minutes"
        : (old.WorkMinutes ?? 0) != (now.WorkMinutes ?? 0) ? "Working time"
        : old.OvertimeMinutes != now.OvertimeMinutes ? "Overtime"
        : old.Pay != now.Pay ? "Paid part of the day"
        : null;
}
