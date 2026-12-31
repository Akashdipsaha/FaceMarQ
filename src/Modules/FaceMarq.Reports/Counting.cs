namespace FaceMarq.Reports;

/// <summary>
/// Adds up days so that every day stands in exactly one group: Present, Single, Duty, Absent, Rest, Holiday, Leave or Open.
/// A worked weekly off is present, not also a weekly off, and so is a shift that is still going on. The muster counts the same way.
/// </summary>
public sealed class Tally
{
    public decimal Days { get; private set; }
    public decimal Present { get; private set; }
    /// <summary>Part of <see cref="Present"/>.</summary>
    public decimal WorkedRest { get; private set; }
    /// <summary>Part of <see cref="Present"/>. A holiday on a weekly off is a holiday.</summary>
    public decimal WorkedHoliday { get; private set; }
    public decimal HalfDays { get; private set; }
    public decimal Single { get; private set; }
    public decimal Duty { get; private set; }
    public decimal Absent { get; private set; }
    public decimal Rest { get; private set; }
    public decimal Holiday { get; private set; }
    public decimal Leave { get; private set; }
    public decimal PaidLeave { get; private set; }
    public Dictionary<int, decimal> LeaveByType { get; } = [];
    /// <summary>Today, before somebody has come in. Not absent yet.</summary>
    public decimal Open { get; private set; }
    public decimal Paid { get; private set; }
    public decimal Unpaid => Days - Open - Paid;
    public int LateDays { get; private set; }
    public int LateMinutes { get; private set; }
    public int EarlyDays { get; private set; }
    public int EarlyMinutes { get; private set; }
    public int Work { get; private set; }
    public int DaysWithHours { get; private set; }
    public int NormalOvertime { get; private set; }
    public int RestOvertime { get; private set; }
    public int HolidayOvertime { get; private set; }
    public int Overtime => NormalOvertime + RestOvertime + HolidayOvertime;
    public int Corrected { get; private set; }

    /// <summary>False when leave was booked on a day that also counts as something else, so a day stands in two groups.</summary>
    public bool AddsUp => Present + Single + Duty + Absent + Rest + Holiday + Leave + Open == Days;

    public Tally Add(Fact f, bool paidLeave, DateOnly today)
    {
        Days++;
        switch (f.Code)
        {
            case DayCode.Present:
                Present++;
                if (f.Holiday) WorkedHoliday++;
                else if (f.Rest) WorkedRest++;
                break;
            case DayCode.HalfDay:
                Present += 0.5m;
                HalfDays++;
                Absent += Math.Max(0, 0.5m - f.LeaveDays);
                break;
            case DayCode.OnePunch: if (f.AtWork) Present++; else Single++; break;
            case DayCode.OnDuty: Duty++; break;
            default:
                if (f.Holiday) Holiday++;
                else if (f.Rest) Rest++;
                else if (f.LeaveDays > 0 || f.Date < today) Absent += Math.Max(0, 1 - f.LeaveDays);
                else Open++;
                break;
        }
        if (f.LeaveDays > 0)
        {
            Leave += f.LeaveDays;
            // read from what the day was worth, because a kind of leave may be paid differently by now. Only on a day worked in full it cannot be seen
            PaidLeave += f.Code switch { DayCode.Absent => Math.Min(f.LeaveDays, f.Pay), DayCode.HalfDay => Math.Clamp(f.Pay - 0.5m, 0, f.LeaveDays), _ => paidLeave ? f.LeaveDays : 0 };
            int?[] kinds = f.SecondLeave is null ? [f.LeaveType] : [f.LeaveType, f.SecondLeave];
            foreach (var type in kinds.OfType<int>()) LeaveByType[type] = LeaveByType.GetValueOrDefault(type) + f.LeaveDays / kinds.Length;
        }
        if (f.LateCounted > 0) { LateDays++; LateMinutes += f.LateCounted; }
        if (f.EarlyCounted > 0) { EarlyDays++; EarlyMinutes += f.EarlyCounted; }
        if (f.Work is { } work) { Work += work; DaysWithHours++; }
        if (f.Holiday) HolidayOvertime += f.Overtime;
        else if (f.Rest) RestOvertime += f.Overtime;
        else NormalOvertime += f.Overtime;
        if (f.Corrected) Corrected++;
        Paid += f.Pay;
        return this;
    }
}

/// <summary>Working days somebody was absent without a break. Weekly offs and holidays in between neither count nor end it.</summary>
/// <param name="LastSeen">Last day before it with a punch or on duty.</param>
/// <param name="Back">First day after it that was not an absence. Empty while it goes on.</param>
public sealed record Absence(int Person, DateOnly From, DateOnly To, int Days, DateOnly? LastSeen, DateOnly? Back);

public static class Absences
{
    /// <param name="days">Days of one person in order. Today counts only when it is over, so it has to be left out by the caller.</param>
    public static List<Absence> Of(IReadOnlyList<Fact> days)
    {
        List<Absence> found = [];
        DateOnly? from = null, seen = null, before = null, previous = null;
        DateOnly to = default;
        var count = 0;
        foreach (var d in days)
        {
            // a hole in the record says nothing about these days, so it ends what was counted
            if (previous is { } p && d.Date != p.AddDays(1)) Close(null);
            previous = d.Date;
            if (d.Absent)
            {
                if (count == 0) (from, seen) = (d.Date, before);
                (to, count) = (d.Date, count + 1);
            }
            else if (d.Code != DayCode.Absent || d.LeaveDays > 0) Close(d.Date);
            if (d.Code != DayCode.Absent) before = d.Date;
        }
        Close(null);
        return found;

        void Close(DateOnly? back)
        {
            if (count > 0) found.Add(new Absence(days[0].Person, from!.Value, to, count, seen, back));
            count = 0;
        }
    }
}

/// <summary>Punches of one day as visits: in, out, in, out. The time between an out and the next in is a break.</summary>
public sealed record Visits(IReadOnlyList<(DateTime In, DateTime? Out)> Pairs, int Break)
{
    public static Visits Of(IReadOnlyList<DateTime> punches)
    {
        List<(DateTime, DateTime?)> pairs = [];
        var pause = TimeSpan.Zero;
        for (var i = 0; i < punches.Count; i += 2)
        {
            pairs.Add((punches[i], i + 1 < punches.Count ? punches[i + 1] : null));
            if (i > 0) pause += punches[i] - punches[i - 1];
        }
        return new Visits(pairs, (int)Math.Round(pause.TotalMinutes));
    }
}

/// <summary>The ways to print the result of a day in a register.</summary>
public static class SymbolSets
{
    public const string Full = "full", Plain = "plain", Paid = "paid";

    public static string? Print(Fact f, string set, DateOnly today)
    {
        // today is not over: nobody is absent yet, and somebody with one punch may still be at work
        if (f.Date == today && f.Symbol == "A") return null;
        if (set == Paid) return f.AtWork && f.Code == DayCode.OnePunch ? null : f.Pay switch { 0 => "0", 1 => "1", var p => p.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) };
        var symbol = f.AtWork && f.Symbol == "PX" ? "P" : FaceMarq.Core.Attendance.Symbols.Shown(f.Symbol);
        if (set != Plain) return symbol;
        var (main, rest) = symbol.Split('-', 2) is [var a, var b] ? (a, "-" + b) : (symbol, "");
        return (main is "EE" or "WOP" or "HOP" ? "P" : main) + rest;
    }

    private static readonly (string Symbol, string Name)[] Names =
    [
        ("P", "Present"), ("Lt", "Late"), ("EE", "Left early"), ("LE", "Late and left early"), ("PX", "One punch only"), ("HD", "Half day"), ("A", "Absent"), ("WO", "Weekly off"), ("WOP", "Worked on a weekly off"),
        ("HO", "Holiday"), ("HOP", "Worked on a holiday"), ("OD", "On duty elsewhere"),
    ];
    public static IReadOnlyList<(string Symbol, string Name)> All => Names;
    public static IEnumerable<(string Symbol, string Name)> Legend(string set) => set switch
    {
        Paid => [("1", "Paid day"), ("0.5", "Half a day paid"), ("0", "Not paid")],
        Plain => Names.Where(n => n.Symbol is not ("Lt" or "EE" or "LE" or "WOP" or "HOP")),
        _ => Names.Where(n => n.Symbol is not ("Lt" or "LE")),
    };

    /// <summary>Colour group of a symbol, the same everywhere in FaceMarQ.</summary>
    public static string Tone(string? symbol) => symbol switch
    {
        null or "" => "", "P" or "Lt" or "WOP" or "HOP" or "1" => "ok", "EE" or "LE" => "late", "PX" => "miss", "HD" or "0.5" => "half", "A" or "0" => "absent", "WO" => "away", "HO" => "holiday", _ => "leave",
    };
}
