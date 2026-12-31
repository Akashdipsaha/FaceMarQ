namespace FaceMarq.Core.Attendance;

/// <summary>
/// The letters printed in registers. They are the ones registers in Indian mills commonly use:
/// P present, A absent, WO weekly off, HO holiday, Lt late, EE early exit, LE late and early,
/// PX one punch, HD half day, OD on duty elsewhere, and WOP or HOP for a day off that was worked.
/// </summary>
public static class Symbols
{
    /// <param name="keepRest">
    /// On (the default) a worked weekly off always prints as WOP. Off lets late and early win,
    /// which hides about three in ten worked weekly offs; pass false to print it that way.
    /// </param>
    public static string For(DayCode code, bool isRest, bool isHoliday, int late, int early, string? leave = null, bool keepRest = true)
    {
        var symbol = Base(code, isRest, isHoliday, late, early, keepRest);
        if (string.IsNullOrEmpty(leave)) return symbol;
        return symbol is "A" ? leave : $"{symbol}-{leave}";
    }

    /// <summary>For showing and printing. Who came late was there: the minutes stand in their own column, and the day itself is not marked.</summary>
    public static string Shown(string symbol)
    {
        var dash = symbol.IndexOf('-');
        var (main, rest) = dash < 0 ? (symbol, "") : (symbol[..dash], symbol[dash..]);
        return main switch { "Lt" => "P" + rest, "LE" => "EE" + rest, _ => symbol };
    }

    private static string Base(DayCode code, bool isRest, bool isHoliday, int late, int early, bool keepRest)
    {
        var off = isHoliday ? "HO" : isRest ? "WO" : "";
        return code switch
        {
            DayCode.OnePunch => "PX",
            DayCode.HalfDay => "HD",
            DayCode.OnDuty => "OD",
            DayCode.Present when off != "" && (keepRest || (late == 0 && early == 0)) => off + "P",
            DayCode.Present => (late > 0, early > 0) switch { (true, true) => "LE", (true, false) => "Lt", (false, true) => "EE", _ => "P" },
            _ => off != "" ? off : "A",
        };
    }
}
