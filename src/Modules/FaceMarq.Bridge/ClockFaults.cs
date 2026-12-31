namespace FaceMarq.Bridge;

/// <param name="Arrival">The old system numbers punches as they arrive. Empty for those typed in.</param>
/// <param name="Created">When the old system's server stored it, by its own clock, in UTC.</param>
internal readonly record struct ClockMark(long? Arrival, int Terminal, DateTime At, DateTime Created);

/// <summary>A stretch in which one terminal ran on a wrong clock. Times are as stored.</summary>
internal sealed record ClockPeriod(int Terminal, DateTime From, DateTime To, int Punches, int Minutes);

/// <summary>
/// Finds periods stored several hours too early. After the old system's server was moved, its clock and the terminals that take their
/// time from it ran behind by the distance to UTC (5 h 30 min in India), and sometimes by 12 hours.
/// </summary>
/// <remarks>
/// Two witnesses are used. The order of arrival shows when the server itself was slow: punches appear to come from the future,
/// and later its clock jumps ahead. The usual times of each terminal show which stretches fit much better some hours later.
/// The most likely story is then found with two states, right and wrong, where changing state has a price.
/// </remarks>
internal static class ClockFaults
{
    private sealed record Slow(DateTime From, DateTime Until, long FirstArrival, long EndArrival);
    private const int FewestPunches = 500, HalfDay = 720;
    private const double Certain = 30, Enough = 12, ClearAverage = 1.5;

    public static (Dictionary<int, int> Minutes, List<ClockPeriod> Periods) Find(IReadOnlyList<ClockMark> all, int zone)
    {
        Dictionary<int, int> fixes = [];
        List<ClockPeriod> periods = [];
        if (zone <= 60) return (fixes, periods);
        // minutes between the time on the punch and the time it was stored
        double Lag(int i) => (all[i].At - all[i].Created).TotalMinutes - zone;
        var slow = SlowServer(all, zone, Lag);
        Slow? SlowAt(int i) => slow.FirstOrDefault(s => all[i].Arrival is { } a && a >= s.FirstArrival && all[i].Created >= s.From && all[i].Created <= s.Until.AddHours(48));
        // stored at once while the server was slow: the terminal was exactly as slow
        bool SurelySlow(int i) => Math.Abs(Lag(i)) < 5 && SlowAt(i) is { } s && all[i].Arrival < s.EndArrival;

        foreach (var terminal in Enumerable.Range(0, all.Count).Where(i => Lag(i) <= 5).GroupBy(i => all[i].Terminal).OrderBy(g => g.Key))
        {
            var mine = terminal.OrderBy(i => all[i].At).ThenBy(i => all[i].Created).ToArray();
            if (mine.Length < FewestPunches) continue;
            var usual = Usual(mine.Select(i => all[i].At));
            List<(double Score, int Offset, int First, int Last)> found = [];
            foreach (var offset in new[] { zone, HalfDay }.Distinct())
            {
                double Weigh(int i)
                {
                    var at = all[i].At;
                    var fit = Math.Clamp(usual(at.AddMinutes(offset)) - usual(at), -3, 3);
                    if (Math.Abs(Lag(i)) < 5) return SlowAt(i) is not { } s ? -Certain : offset == zone && all[i].Arrival < s.EndArrival ? fit + 5 : fit;
                    return slow.Any(s => at >= s.From.AddMinutes(zone - 1440) && at < s.From.AddMinutes(zone)) ? -Certain : fit;
                }
                foreach (var (first, last, score) in Stretches([.. mine.Select(i => all[i].At)], [.. mine.Select(Weigh)], offset))
                {
                    var size = last - first + 1;
                    // without a witness on the server the pattern itself has to be beyond doubt: a short Saturday also looks a little early
                    if (score >= Enough && size >= 3 && (score / size >= ClearAverage || Enumerable.Range(first, size).Any(k => SlowAt(mine[k]) is not null))) found.Add((score, offset, first, last));
                }
            }
            List<(int First, int Last)> taken = [];
            foreach (var f in found.OrderByDescending(f => f.Score).Where(f => { var free = taken.All(t => f.First > t.Last || f.Last < t.First); if (free) taken.Add((f.First, f.Last)); return free; }))
                for (var k = f.First; k <= f.Last; k++) fixes[mine[k]] = f.Offset;
        }
        // at the beginning of a fault right and wrong times overlap, so these cannot be left to the stretches
        for (var i = 0; i < all.Count; i++) if (!fixes.ContainsKey(i) && SurelySlow(i)) fixes[i] = zone;

        foreach (var g in fixes.GroupBy(f => (all[f.Key].Terminal, Minutes: f.Value)))
        {
            ClockPeriod? open = null;
            foreach (var at in g.Select(f => all[f.Key].At).Order())
            {
                if (open is not null && at - open.To < TimeSpan.FromDays(3)) open = open with { To = at, Punches = open.Punches + 1 };
                else
                {
                    if (open is not null) periods.Add(open);
                    open = new(g.Key.Terminal, at, at, 1, g.Key.Minutes);
                }
            }
            periods.Add(open!);
        }
        return (fixes, [.. periods.OrderBy(p => p.From).ThenBy(p => p.Terminal)]);
    }

    /// <summary>Times at which several terminals sent punches "from the future". It ends when the server's clock jumps ahead.</summary>
    private static List<Slow> SlowServer(IReadOnlyList<ClockMark> all, int zone, Func<int, double> lag)
    {
        var arrived = Enumerable.Range(0, all.Count).Where(i => all[i].Arrival is not null).OrderBy(i => all[i].Arrival).ToArray();
        List<(DateTime From, DateTime Until, long First, long Last, int Count, HashSet<int> Terminals)> bursts = [];
        foreach (var i in arrived.Where(i => lag(i) > 45))
        {
            var (made, number) = (all[i].Created, all[i].Arrival!.Value);
            if (bursts.Count > 0 && bursts[^1] is var b && (made - b.Until).TotalHours < 2 && number - b.Last < 3000)
            {
                b.Terminals.Add(all[i].Terminal);
                bursts[^1] = (b.From, made > b.Until ? made : b.Until, b.First, number, b.Count + 1, b.Terminals);
            }
            else bursts.Add((made, made, number, number, 1, [all[i].Terminal]));
        }
        List<Slow> slow = [];
        foreach (var b in bursts.Where(b => b.Count >= 3 && b.Terminals.Count > 1))
        {
            var end = long.MaxValue;
            DateTime? before = null;
            foreach (var i in arrived.SkipWhile(i => all[i].Arrival < b.First))
            {
                if (before is { } t && (all[i].Created - t).TotalMinutes >= zone - 5) { end = all[i].Arrival!.Value; break; }
                before = all[i].Created;
            }
            slow.Add(new(b.From, b.Until, b.First, end));
        }
        return slow;
    }

    /// <summary>How usual a time of the week is for a terminal, as a logarithm. Half-hours, half from the weekday and half from all days.</summary>
    private static Func<DateTime, double> Usual(IEnumerable<DateTime> times)
    {
        var count = new double[7, 48];
        foreach (var t in times) count[(int)t.DayOfWeek, Slot(t)]++;
        double[] Smooth(Func<int, double> n)
        {
            var v = Enumerable.Range(0, 48).Select(i => (n((i + 47) % 48) + 2 * n(i) + n((i + 1) % 48)) / 4).ToArray();
            var sum = Math.Max(1, v.Sum());
            return [.. v.Select(x => x / sum)];
        }
        var whole = Smooth(i => Enumerable.Range(0, 7).Sum(d => count[d, i]));
        var days = Enumerable.Range(0, 7).Select(d => { var own = Smooth(i => count[d, i]); return Enumerable.Range(0, 48).Select(i => Math.Log(0.5 * whole[i] + 0.5 * own[i] + 0.0005)).ToArray(); }).ToArray();
        return t => days[(int)t.DayOfWeek][Slot(t)];
        static int Slot(DateTime t) => t.Hour * 2 + t.Minute / 30;
    }

    private static List<(int First, int Last, double Score)> Stretches(DateTime[] at, double[] weight, int offset)
    {
        var (right, wrong) = (0d, double.NegativeInfinity);
        var from = new (bool RightWasWrong, bool WrongWasWrong)[at.Length];
        for (var i = 0; i < at.Length; i++)
        {
            // putting the clock right leaves a hole as long as the fault was wide
            var back = i == 0 || (at[i] - at[i - 1]).TotalMinutes >= offset - 10 ? wrong - 3 : double.NegativeInfinity;
            from[i] = (back > right, wrong >= right - 9);
            (right, wrong) = (Math.Max(right, back), Math.Max(wrong, right - 9) + weight[i]);
        }
        List<(int, int, double)> found = [];
        var state = wrong > right;
        for (int i = at.Length - 1, last = i; i >= 0; i--)
        {
            var before = state ? from[i].WrongWasWrong : from[i].RightWasWrong;
            if (state && (!before || i == 0)) found.Add((i, last, weight.AsSpan(i, last - i + 1).ToArray().Sum()));
            if (!state && before) last = i - 1;
            state = before;
        }
        return found;
    }
}
