using FaceMarq.Requests.Api;

namespace FaceMarq.Requests;

internal sealed record Balance(decimal? Given, decimal Taken, decimal Waiting)
{
    public static readonly Balance None = new(null, 0, 0);
    /// <summary>Null when no balance is kept for this kind of leave.</summary>
    public decimal? Left => Given - Taken;
}

/// <summary>Days given, taken and asked for, per person, kind of leave and leave year.</summary>
internal sealed class LeaveBalances(Db db, Settings settings)
{
    public LeaveRules Rules { get; } = LeaveYear.Rules(settings);
    public string YearName(int year) => LeaveYear.Name(year, Rules.YearStarts);

    /// <param name="without">A request that is looked at right now and must not count twice.</param>
    public async Task<Dictionary<(int Employee, int Type), Balance>> For(IReadOnlyCollection<int> people, int year, int? without = null)
    {
        var (first, last) = LeaveYear.Span(year, Rules.YearStarts);
        var types = await db.LeaveTypes.AsNoTracking().ToListAsync();
        // without the unit filter: these people were checked by whoever asks
        var joined = await db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => people.Contains(e.Id)).Select(e => new { e.Id, e.JoinDate }).ToListAsync();
        var grants = (await db.LeaveGrants.IgnoreQueryFilters().AsNoTracking().Where(g => people.Contains(g.EmployeeId) && g.Year == year).GroupBy(g => new { g.EmployeeId, g.LeaveTypeId }).Select(g => new { g.Key, Days = g.Sum(x => x.Days) }).ToListAsync()).ToDictionary(g => (g.Key.EmployeeId, g.Key.LeaveTypeId), g => g.Days);
        var taken = (await db.DayAllowances.AsNoTracking().Where(a => people.Contains(a.EmployeeId) && a.LeaveTypeId != null && a.Date >= first && a.Date <= last && a.RequestId != without).GroupBy(a => new { a.EmployeeId, a.LeaveTypeId }).Select(g => new { g.Key, Days = g.Sum(x => x.LeaveDays) }).ToListAsync()).ToDictionary(g => (g.Key.EmployeeId, g.Key.LeaveTypeId!.Value), g => g.Days);
        var open = await db.Requests.IgnoreQueryFilters().AsNoTracking().Where(r => people.Contains(r.EmployeeId) && r.Kind == RequestKind.Leave && r.Id != without && (r.State == RequestState.Waiting || r.State == RequestState.SentBack) && r.FirstDay <= last && r.LastDay >= first).ToListAsync();
        Dictionary<(int, int), decimal> waiting = [];
        if (open.Count > 0)
        {
            var plans = await PersonPlan.Load(db, [.. open.Select(r => r.EmployeeId).Distinct()], first, last);
            foreach (var r in open)
            {
                var days = plans[r.EmployeeId].Counted(r.Kind, r.FirstDay < first ? first : r.FirstDay, r.LastDay > last ? last : r.LastDay, Rules).Count * (r.HalfDay ? 0.5m : 1);
                waiting[(r.EmployeeId, r.LeaveTypeId!.Value)] = waiting.GetValueOrDefault((r.EmployeeId, r.LeaveTypeId.Value)) + days;
            }
        }
        return joined.SelectMany(e => types.Select(t => (Key: (e.Id, t.Id), Value: new Balance(
            Yearly(t, e.JoinDate, year) is { } yearly ? yearly + grants.GetValueOrDefault((e.Id, t.Id)) : null, taken.GetValueOrDefault((e.Id, t.Id)), waiting.GetValueOrDefault((e.Id, t.Id)))))).ToDictionary(x => x.Key, x => x.Value);
    }

    public decimal? Yearly(LeaveType type, DateOnly? joined, int year) => type.DaysPerYear is not { } days ? null : Rules.PartYear ? LeaveYear.Part(days, joined, year, Rules.YearStarts) : days;

    /// <summary>What a leave would do to the balance of each year it touches.</summary>
    public async Task<List<YearBalance>> Effect(int employee, int type, IEnumerable<DateOnly> days, decimal perDay, int? without = null)
    {
        List<YearBalance> list = [];
        foreach (var year in days.GroupBy(d => LeaveYear.Of(d, Rules.YearStarts)).OrderBy(g => g.Key))
        {
            var b = (await For([employee], year.Key, without)).GetValueOrDefault((employee, type), Balance.None);
            var need = year.Count() * perDay;
            list.Add(new YearBalance(year.Key, YearName(year.Key), b.Left, need, b.Left - b.Waiting - need));
        }
        return list;
    }

    /// <summary>Refuses a leave that is longer than what is left, unless the rules allow it.</summary>
    /// <param name="withWaiting">Counts days that others requests of the person still wait for. Not when deciding: then only what was approved is gone.</param>
    public void Refuse(IEnumerable<YearBalance> effects, string type, bool withWaiting)
    {
        if (Rules.Overdraw) return;
        foreach (var e in effects)
            if ((withWaiting ? e.After : e.Left - e.Needed) is < 0)
                throw new Problem($"This needs {Days(e.Needed)} of {type.ToLowerInvariant()}, but only {Days(Math.Max(0, withWaiting ? e.After!.Value + e.Needed : e.Left!.Value))} {(e.Left == 1 ? "is" : "are")} left for {e.YearName}.", "lastDay");
    }

    public static string Days(decimal n) => $"{n:0.##} {(n == 1 ? "day" : "days")}";
}
