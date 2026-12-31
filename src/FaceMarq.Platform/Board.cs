using FaceMarq.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FaceMarq.Platform;

/// <summary>
/// Puts every active person of a day in exactly one group. The start page, the register, the muster and the reports of
/// today read from here, so two pages, or a number and the list behind it, cannot disagree.
/// </summary>
/// <remarks>
/// The first match wins: present, on leave or duty, not tracked, holiday, weekly off, no data, not due yet, absent. Somebody without a
/// working rule or without a punch for a month is not tracked, because calling them absent would only hide the people who really stayed
/// away. Written in SQL, because it is asked for every person of three weeks at once.
/// </remarks>
public sealed class Board(Db db, Clock clock, Settings settings)
{
    /// <summary>Without a punch for this long somebody does not count as absent any more.</summary>
    public const int TrackedDays = 30;

    private const string People = """
        with silent as (
          -- a terminal that came back delivers what it kept, so only silence that still lasts leaves a gap
          select t.id, t.name, greatest(t.last_seen at time zone @zone, t.last_punch_at) as until from terminals t
          where t.retired_at is null and greatest(t.last_seen at time zone @zone, t.last_punch_at) < @quiet
        ), base as (
          select d.employee_id, d.date, d.unit_id, d.code, d.is_rest, d.is_holiday, d.leave_days, d.leave_type_id, d.punches, d.late_minutes, d.early_minutes, d.excused, d.shift_id, d.planned_shift_id, d.first_in, d.last_punch,
            d.code in ('Present', 'HalfDay', 'OnePunch') as present
          from days d where d.date between @from and @to and (@all or d.unit_id = any(@units))
        ), known as (
          select b.*, r.mode, r.auto_group_id, w.date as last_day, u.id as silent_id, u.name as silent_name, u.until as silent_until, r.mode is null or r.mode = 'Fixed' and r.shift_id is null and b.planned_shift_id is null as no_rule,
            -- with automatic shifts nobody knows the shift before the first punch. People keep theirs until their next day off
            case when b.shift_id is not null then b.shift_id
              when r.mode = 'Auto' and not exists (select 1 from roster_days o where o.employee_id = b.employee_id and o.date = b.date and o.shift_id is not null)
                then case when not exists (select 1 from days o where o.employee_id = b.employee_id and o.date > w.date and o.date <= b.date and o.is_rest) then w.shift_id end
              else b.planned_shift_id end as shift
          from base b
          left join lateral (select x.mode, x.shift_id, x.auto_group_id from work_rules x where not b.present and x.employee_id = b.employee_id and x.since <= b.date order by x.since desc limit 1) r on true
          left join lateral (select x.date, x.shift_id from days x where not b.present and x.employee_id = b.employee_id and x.date < b.date and x.date > b.date - @tracked and x.punches > 0 order by x.date desc limit 1) w on true
          left join lateral (select s.id, s.name, s.until from silent s where s.id = (
            select x.terminal_id from punches x where not b.present and exists (select 1 from silent) and x.employee_id = b.employee_id and x.day > b.date - @tracked and x.day <= b.date and x.terminal_id is not null group by x.terminal_id order by count(*) desc, x.terminal_id limit 1)) u on true
        ), people as (
          select k.*, s.code as shift_code, s.starts_at, s.ends_at, s.early_before is not null as timed,
            -- the night after a night shift still belongs to it
            k.punches % 2 = 1 and (k.date = @today and (s.id is null or s.early_before is null or s.ends_at <= s.starts_at and s.starts_at <> 0 or @now <= s.ends_at + @nightout)
              or k.date = @today - 1 and s.ends_at <= s.starts_at and s.starts_at <> 0 and @now <= s.ends_at + @nightout) as at_work,
            case
              when k.present then 'Present'
              when k.leave_days > 0 or k.code = 'OnDuty' then 'Away'
              when k.no_rule or k.last_day is null then 'Untracked'
              when k.is_holiday then 'Holiday'
              when k.is_rest then 'Rest'
              when k.date = @today and (case when s.early_before is not null then @now < greatest(s.starts_at, coalesce(s.late_after, 0))
                when k.mode = 'Auto' then @now < (select max(y.starts_at) from auto_window x join shifts y on y.id = x.shift_id where x.group_id = k.auto_group_id)
                else true end) then 'Due'
              when k.silent_until <= k.date + make_interval(mins => coalesce(s.starts_at, 0)) then 'NoData'
              else 'Absent' end as standing
          from known k left join shifts s on s.id = k.shift
        )

        """;

    /// <summary>Asks the people of these days. <paramref name="sql"/> goes on after the tables above and reads from "people".</summary>
    /// <remarks>The text comes from the program only. Whatever a user sends goes in as a parameter.</remarks>
#pragma warning disable EF1003
    public Task<List<T>> Ask<T>(DateOnly from, DateOnly to, Area area, string sql) => db.Database.SqlQueryRaw<T>(People + sql, [
        new NpgsqlParameter("from", from), new NpgsqlParameter("to", to), new NpgsqlParameter("today", clock.Today), new NpgsqlParameter("now", (int)clock.Now.TimeOfDay.TotalMinutes),
        new NpgsqlParameter("zone", clock.Zone.Id), new NpgsqlParameter("quiet", clock.Now - Quiet), new NpgsqlParameter("nightout", settings.Int("time.nightOut")), new NpgsqlParameter("tracked", TrackedDays), .. Of(area)]).ToListAsync();
#pragma warning restore EF1003

    /// <summary>Everybody the user may see on one day, by where they stand: "Absent", "Due", "NoData" and so on.</summary>
    public async Task<ILookup<string, int>> Stand(DateOnly date) => (await Ask<Place>(date, date, new(db.VisibleUnits, null), "select employee_id, standing from people")).ToLookup(p => p.Standing, p => p.EmployeeId);
    private sealed record Place(int EmployeeId, string Standing);

    public static NpgsqlParameter[] Of(Area area) => [new("all", area.Units is null), new("units", area.Units ?? [])];

    public TimeSpan Quiet => TimeSpan.FromMinutes(Math.Max(5, settings.Int("terminals.quiet")));

    /// <summary>The units a question is about: those chosen with everything below them, cut down to what the user may see.</summary>
    public async Task<Area> Within(int[]? chosen)
    {
        if (chosen is not { Length: > 0 }) return new(db.VisibleUnits, null);
        var ids = chosen.Distinct().ToArray();
        if (await db.Units.CountAsync(u => ids.Contains(u.Id)) != ids.Length) throw Problem.NotFound("unit");
        var below = await UnitTree.Below(db, ids);
        var seen = db.VisibleUnits is { } mine ? [.. below.Intersect(mine)] : below;
        return new(seen, seen);
    }

    /// <summary>The day asked for. Days to come have nothing to show yet.</summary>
    public DateOnly Day(DateOnly? date) => date is not { } d ? clock.Today : d > clock.Today ? throw new Problem("This day has not come yet.", "date") : d;
}

/// <param name="Units">Null means every unit.</param>
/// <param name="Chosen">Set when the user picked units in the filter.</param>
public sealed record Area(int[]? Units, int[]? Chosen);
