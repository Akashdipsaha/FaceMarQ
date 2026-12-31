using System.Globalization;
using Npgsql;
using NpgsqlTypes;

namespace FaceMarq.Bridge;

/// <summary>A punch that is new here, or whose time changed.</summary>
internal sealed record StoredPunch(long Id, int EmployeeId, DateTime At, int? TerminalId, string Source, bool IsNew);

internal sealed partial class Importer
{
    private const int PageSize = 5000;
    private NpgsqlConnection Connection => (NpgsqlConnection)db.Database.GetDbConnection();

    private static OldPunch ReadPunch(OldRow r) => new(r.Guid("ID")!.Value, r.Long("RecNo"), r.Long("EmployeeID")!.Value, r.Date("AttendanceDate")!.Value, r.Time("PunchTime")!.Value, r.Int("ProcessedInOutMode"), r.Text("WorkCode"), r.Int("DeviceID")!.Value,
        Coordinate(r.Text("Latitude"), 90), Coordinate(r.Text("Longitude"), 180), r.Time("CreatedOn")!.Value);

    // The old system writes 0 when a phone gave no position
    private static double? Coordinate(string? text, double limit) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v != 0 && Math.Abs(v) <= limit ? v : null;

    /// <summary>All punches, page by page along the old system's own order.</summary>
    public async Task Punches(DateOnly from, bool fixClock, int expected)
    {
        async IAsyncEnumerable<OldPunch> Pages()
        {
            var (after, read) = (OldDatabase.First, 0);
            while (true)
            {
                var page = await _old.Read(OldQuery.PunchPage, ReadPunch, _cancel, ("@size", PageSize), ("@after", after), ("@from", from.ToDateTime(TimeOnly.MinValue)));
                foreach (var p in page) yield return p;
                _progress(read += page.Count, expected);
                if (page.Count < PageSize) break;
                after = page[^1].Id;
            }
        }
        var zone = (int)clock.Zone.GetUtcOffset(clock.Utc).TotalMinutes;
        IReadOnlyList<ClockPeriod> periods = [];
        var stored = await Store(Pages(), marks => { if (!fixClock) return []; (var minutes, periods) = ClockFaults.Find(marks, zone); return minutes; }, fixClock);
        Touched.UnionWith(stored.Select(p => p.EmployeeId));
        var names = await db.Terminals.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, _cancel);
        foreach (var p in periods)
            _report.Note("clock", "Clock faults that were put right", "After the old system's server was moved, its clock and the terminals were hours behind. These punches got their real time, and each one carries a note. The days of closed months stay as the old system had them.", false,
                names.GetValueOrDefault(p.Terminal, "Entered by hand"), string.Create(CultureInfo.InvariantCulture, $"{p.From:d MMM yyyy HH:mm} to {p.To:d MMM yyyy HH:mm}: {p.Punches} punches, {p.Minutes / 60} h {p.Minutes % 60:00} min too early"));
        await Actions(null);
    }

    /// <summary>Puts punches into the table in one go. Those that are known already keep what was done to them in FaceMarQ.</summary>
    /// <param name="faults">Gets all punches and returns the minutes to add, by position.</param>
    public async Task<List<StoredPunch>> Store(IAsyncEnumerable<OldPunch> punches, Func<List<ClockMark>, Dictionary<int, int>> faults, bool fixClock)
    {
        var people = _links.OfKind("person").ToDictionary(l => long.Parse(l.Old, CultureInfo.InvariantCulture), l => l.New);
        var terminals = _links.OfKind("terminal").ToDictionary(l => int.Parse(l.Old, CultureInfo.InvariantCulture), l => l.New);
        var existing = (await db.Terminals.AsNoTracking().Select(t => t.Id).ToListAsync(_cancel)).ToHashSet();
        var alive = (await db.Employees.AsNoTracking().Select(e => e.Id).ToListAsync(_cancel)).ToHashSet();
        List<ClockMark> marks = [];
        await db.Database.OpenConnectionAsync(_cancel);
        try
        {
            await Run("""
                create temp table if not exists smf_punch (n int, ref text, employee_id int, terminal_id int, at timestamp, day date, direction text, source text, made timestamptz, latitude float8, longitude float8, minutes int);
                create temp table if not exists smf_fix (n int primary key, minutes int);
                create temp table if not exists smf_done (id bigint, employee_id int, at timestamp, terminal_id int, source text, is_new boolean);
                truncate smf_punch, smf_fix, smf_done
                """);
            await using (var copy = await Connection.BeginBinaryImportAsync("copy smf_punch (n, ref, employee_id, terminal_id, at, day, direction, source, made, latitude, longitude) from stdin (format binary)", _cancel))
            {
                await foreach (var p in punches.WithCancellation(_cancel))
                {
                    if (!people.TryGetValue(p.PersonId, out var employee) || !alive.Contains(employee)) { _report.Count("Punches", read: 1, left: 1); continue; }
                    // the entry "MobileAttendance" and the work code FF stand for a person at a desk
                    int? terminal = p.WorkCode != "FF" && terminals.TryGetValue(p.TerminalId, out var t) && existing.Contains(t) ? t : null;
                    var at = new DateTime(p.At.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond);
                    await copy.StartRowAsync(_cancel);
                    await copy.WriteAsync(marks.Count, NpgsqlDbType.Integer, _cancel);
                    await copy.WriteAsync(p.Id.ToString(), NpgsqlDbType.Text, _cancel);
                    await copy.WriteAsync(employee, NpgsqlDbType.Integer, _cancel);
                    await Maybe(copy, terminal, NpgsqlDbType.Integer);
                    await copy.WriteAsync(at, NpgsqlDbType.Timestamp, _cancel);
                    await copy.WriteAsync(p.Day, NpgsqlDbType.Date, _cancel);
                    await copy.WriteAsync((p.Way switch { 1 => Direction.In, 2 => Direction.Out, _ => Direction.None }).ToString(), NpgsqlDbType.Text, _cancel);
                    await copy.WriteAsync((terminal is null ? PunchSource.Manual : PunchSource.Import).ToString(), NpgsqlDbType.Text, _cancel);
                    await copy.WriteAsync(DateTime.SpecifyKind(p.CreatedOn, DateTimeKind.Utc), NpgsqlDbType.TimestampTz, _cancel);
                    await Maybe(copy, p.Latitude, NpgsqlDbType.Double);
                    await Maybe(copy, p.Longitude, NpgsqlDbType.Double);
                    marks.Add(new(terminal is null ? null : p.RecNo, terminal ?? 0, at, p.CreatedOn));
                }
                await copy.CompleteAsync(_cancel);
            }
            var fixes = faults(marks);
            await using (var copy = await Connection.BeginBinaryImportAsync("copy smf_fix (n, minutes) from stdin (format binary)", _cancel))
            {
                foreach (var (n, minutes) in fixes)
                {
                    await copy.StartRowAsync(_cancel);
                    await copy.WriteAsync(n, NpgsqlDbType.Integer, _cancel);
                    await copy.WriteAsync(minutes, NpgsqlDbType.Integer, _cancel);
                }
                await copy.CompleteAsync(_cancel);
            }
            await using var transaction = await db.Database.BeginTransactionAsync(_cancel);
            await Run("""
                update smf_punch p set at = p.at + make_interval(mins => f.minutes), minutes = f.minutes from smf_fix f where f.n = p.n;
                create index if not exists smf_punch_ref on smf_punch (ref);
                analyze smf_punch;
                """);
            var note = "case when s.minutes is not null then 'The old system had ' || to_char(s.at - make_interval(mins => s.minutes), 'FMDD Mon YYYY HH24:MI') || '. Its clock was ' || s.minutes / 60 || ' h ' || lpad((s.minutes % 60)::text, 2, '0') || ' min behind.' end";
            // a time that was corrected here stays; so does one that was found wrong while following, unless clocks are not to be corrected
            await Run($"""
                with x as (
                  update punches p set at = s.at, note = {note} from smf_punch s
                  where p.source_ref = s.ref and p.at <> s.at and p.source in ('Import', 'Manual') and not (@fix and s.minutes is null and p.note like 'The old system had %')
                    and not exists (select 1 from corrections c where c.punch_id = p.id)
                    and not exists (select 1 from punches o where o.employee_id = p.employee_id and o.at = s.at and o.terminal_id is not distinct from p.terminal_id)
                  returning p.id, p.employee_id, p.at, p.terminal_id, p.source)
                insert into smf_done select x.*, false from x
                """, new NpgsqlParameter("fix", fixClock));
            await Run($"""
                with x as (
                  insert into punches (employee_id, at, day, direction, terminal_id, source, source_ref, verified, state, note, received_at, latitude, longitude)
                  select distinct on (s.employee_id, s.at, s.terminal_id) s.employee_id, s.at, s.day, s.direction, s.terminal_id, s.source, s.ref, 'Unknown', 'Counted', {note}, greatest(s.made, s.at at time zone @zone), s.latitude, s.longitude
                  from smf_punch s where not exists (select 1 from punches p where p.source_ref = s.ref)
                  order by s.employee_id, s.at, s.terminal_id, s.n
                  on conflict (employee_id, at, terminal_id) do nothing
                  returning id, employee_id, at, terminal_id, source)
                insert into smf_done select x.*, true from x
                """, new NpgsqlParameter("zone", clock.Zone.Id));
            await Run("update terminals t set last_punch_at = x.at from (select terminal_id, max(at) at from punches where state = 'Counted' group by terminal_id) x where x.terminal_id = t.id and (t.last_punch_at is null or t.last_punch_at < x.at)");
            await transaction.CommitAsync(_cancel);

            List<StoredPunch> done = [];
            await using (var read = new NpgsqlCommand("select id, employee_id, at, terminal_id, source, is_new from smf_done order by at", Connection))
            await using (var rows = await read.ExecuteReaderAsync(_cancel))
                while (await rows.ReadAsync(_cancel)) done.Add(new(rows.GetInt64(0), rows.GetInt32(1), rows.GetDateTime(2), rows.IsDBNull(3) ? null : rows.GetInt32(3), rows.GetString(4), rows.GetBoolean(5)));
            var added = done.Count(d => d.IsNew);
            _report.Count("Punches", read: marks.Count, added: added, changed: done.Count - added, same: marks.Count - done.Count);
            await Run("truncate smf_punch, smf_fix, smf_done");
            return done;
        }
        finally { await db.Database.CloseConnectionAsync(); }

        async Task Maybe<T>(NpgsqlBinaryImporter copy, T? value, NpgsqlDbType type) where T : struct
        {
            if (value is { } v) await copy.WriteAsync(v, type, _cancel);
            else await copy.WriteNullAsync(_cancel);
        }
    }

    /// <summary>Hundreds of thousands of rows take longer than an ordinary query may.</summary>
    private async Task Run(string sql, params NpgsqlParameter[] values)
    {
        await using var command = new NpgsqlCommand(sql, Connection) { CommandTimeout = 900 };
        command.Parameters.AddRange(values);
        await command.ExecuteNonQueryAsync(_cancel);
    }

    /// <summary>What people changed by hand in the old system, with the reason they gave.</summary>
    /// <param name="after">Only entries after this one.</param>
    public async Task Actions(long? after)
    {
        var rows = await _old.Read(OldQuery.ManualActions, r => new OldAction(r.Long("ID")!.Value, r.Text("ActionType")!, r.Text("SystemComment"), r.Text("UserComment"), r.Long("PerformedBy")!.Value, r.Time("PerformedOn")!.Value, r.Guid("AttendanceDataID"), r.Long("EmployeeID")!.Value, r.Date("Date")!.Value), _cancel, ("@after", after ?? 0L));
        foreach (var a in rows)
        {
            if (_links.Of("correction", a.Id) is not null) { _report.Count("Corrections", read: 1, same: 1); continue; }
            var (time, reference) = (Mapping.ActionTime(a.Comment), a.PunchId?.ToString());
            var person = _links.Of("person", a.PersonId);
            var punch = person is null ? null : await db.Punches.AsNoTracking().Where(p => p.EmployeeId == person && (reference != null ? p.SourceRef == reference : p.At == time && p.Source == PunchSource.Manual)).FirstOrDefaultAsync(_cancel);
            if (punch is null)
            {
                _report.Count("Corrections", read: 1, left: 1);
                _report.Note("correction", "Corrections without a punch", "The old system noted these changes, but the punch is not there any more, so they had no effect on the day.", false,
                    person is { } id ? await db.Employees.Where(e => e.Id == id).Select(e => $"{e.EmpNo} · {e.Name}").FirstOrDefaultAsync(_cancel) ?? "" : "Unknown person", string.Create(CultureInfo.InvariantCulture, $"{a.Date:d MMM yyyy}, {time:HH:mm}"));
                continue;
            }
            await Together(async () =>
            {
                var added = a.Type == "AddPunch";
                var correction = new Correction
                {
                    EmployeeId = punch.EmployeeId, Date = a.Date, Action = added ? CorrectionAction.Added : CorrectionAction.Moved, PunchId = punch.Id, OldAt = added ? null : punch.At, NewAt = punch.At,
                    Reason = Cut(a.Reason ?? (added ? "Added in the old system, no reason given" : "Changed in the old system, no reason given"), 500), CreatedById = _links.Of("user", a.By), CreatedAt = Moment(a.On),
                };
                db.Corrections.Add(correction);
                await db.SaveChangesAsync(_cancel);
                _links.Set("correction", a.Id, (int)correction.Id);
            });
            Touched.Add(punch.EmployeeId);
            _report.Count("Corrections", read: 1, added: 1);
        }
    }

    /// <summary>Photos of the last weeks. Older ones would be deleted by FaceMarQ soon anyway.</summary>
    public async Task Photos()
    {
        var keep = settings.Int("faces.keepPhotos");
        var since = clock.Now.AddDays(-Math.Min(30, keep));
        var wanted = await db.Punches.AsNoTracking().Where(p => p.At >= since && p.PhotoId == null && p.SourceRef != null && p.Source == PunchSource.Import).Select(p => new { p.Id, p.EmployeeId, p.At, p.SourceRef }).ToListAsync(_cancel);
        var done = 0;
        foreach (var part in wanted.Chunk(OldQuery.Keys))
        {
            var rows = (await _old.Lookup(OldQuery.PunchPhotos, [.. part.Select(p => Guid.Parse(p.SourceRef!))], Guid.Empty, r => (Id: r.Guid("ID")!.Value, Photo: Mapping.Picture(r.Text("HeadPhoto"))), _cancel)).Where(r => r.Photo is not null).ToDictionary(r => r.Id.ToString(), r => r.Photo!);
            await Together(async () =>
            {
                foreach (var p in part.Where(p => rows.ContainsKey(p.SourceRef!)))
                {
                    var picture = rows[p.SourceRef!];
                    var file = await files.Add(db, picture, Files.PictureType(picture), "punch", p.EmployeeId, DateOnly.FromDateTime(p.At).AddDays(keep));
                    await db.Punches.Where(x => x.Id == p.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.PhotoId, file), _cancel);
                }
                await db.SaveChangesAsync(_cancel);
            });
            _report.Count("Punch photos", read: part.Length, added: rows.Count, left: part.Length - rows.Count);
            _progress(done += part.Length, wanted.Count);
        }
    }
}
