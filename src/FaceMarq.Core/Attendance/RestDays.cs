using System.Globalization;

namespace FaceMarq.Core.Attendance;

/// <summary>
/// Weekly offs, written as text such as <c>7;2:6;4:6;L:5</c>: every Sunday, Saturday of calendar
/// weeks 2 and 4, and the last Friday. Days run from 1 (Monday) to 7 (Sunday).
/// </summary>
/// <remarks>
/// "Week 2" is the second row of a calendar that starts on Monday, not the second Saturday of the
/// month. SmartFace counts this way, and people's rosters are built on it.
/// </remarks>
public sealed class RestDays
{
    public static readonly RestDays None = new([], [], "");

    private readonly HashSet<int> _every;
    private readonly HashSet<(int Week, int Day)> _some;

    private RestDays(HashSet<int> every, HashSet<(int, int)> some, string text)
    {
        _every = every;
        _some = some;
        Text = text;
    }

    /// <summary>The same rule in its shortest form.</summary>
    public string Text { get; }

    private const int Last = 0;

    public static RestDays Parse(string? text)
    {
        HashSet<int> every = [];
        HashSet<(int Week, int Day)> some = [];
        foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bits = part.Split(':');
            var days = bits[^1].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(d => int.Parse(d, CultureInfo.InvariantCulture)).ToArray();
            if (days.Any(d => d is < 1 or > 7)) throw new FormatException($"'{part}' is not a weekly off: days run from 1 to 7");
            if (bits.Length == 1) every.UnionWith(days);
            else
            {
                var week = bits[0].Trim().ToUpperInvariant() == "L" ? Last : int.Parse(bits[0], CultureInfo.InvariantCulture);
                if (week is < 0 or > 6) throw new FormatException($"'{part}' is not a weekly off: weeks run from 1 to 6, or L for the last");
                foreach (var d in days) some.Add((week, d));
            }
        }
        // a weekday that is off in all of weeks 1 to 5 and in the last week is simply off every week
        foreach (var d in Enumerable.Range(1, 7))
            if (Enumerable.Range(1, 5).Append(Last).All(w => some.Contains((w, d)))) every.Add(d);
        some.RemoveWhere(s => every.Contains(s.Day));
        if (every.Count + some.Count == 0) return None;
        var words = every.Order().Select(d => d.ToString(CultureInfo.InvariantCulture))
            .Concat(some.OrderBy(s => s.Day).ThenBy(s => s.Week == Last ? 9 : s.Week).Select(s => $"{(s.Week == Last ? "L" : s.Week.ToString(CultureInfo.InvariantCulture))}:{s.Day}"));
        return new RestDays(every, some, string.Join(';', words));
    }

    public static int IsoDay(DateOnly d) => d.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)d.DayOfWeek;

    /// <summary>Row of the date in a month calendar whose weeks start on Monday.</summary>
    public static int CalendarWeek(DateOnly d) => (d.Day + IsoDay(new DateOnly(d.Year, d.Month, 1)) - 2) / 7 + 1;

    public bool Includes(DateOnly d)
    {
        var day = IsoDay(d);
        if (_every.Contains(day)) return true;
        if (_some.Count == 0) return false;
        return _some.Contains((CalendarWeek(d), day)) || (_some.Contains((Last, day)) && d.Day + 7 > DateTime.DaysInMonth(d.Year, d.Month));
    }

    public override string ToString() => Text;
}
