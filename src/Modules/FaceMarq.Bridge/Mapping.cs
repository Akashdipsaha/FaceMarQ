using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace FaceMarq.Bridge;

internal sealed record RuleSpec(ShiftMode Mode, string? Shift, string? Group, string Rest, int? HolidayGroup, HoursMode Hours, bool Late, bool Overtime, bool OnePunch, bool EarlyArrival);
internal sealed record DayStatus(DayCode Code, bool IsHoliday, bool IsRest, bool Corrected);
internal sealed record DayTimes(DateTime? In, DateTime? Out, DateTime? Last);

/// <summary>What the old system's codes mean in FaceMarQ. Nothing here touches a database.</summary>
internal static partial class Mapping
{
    public static int Minutes(TimeSpan t) => (int)t.TotalMinutes;

    /// <summary>"--" and "WO" stand in the list of shifts, but mean "no shift" and "weekly off".</summary>
    public static bool IsRealShift(string? code) => code is not (null or "" or "--" or "WO");

    public static ShiftMode Mode(int? shiftType) => shiftType switch { 2 => ShiftMode.Flexible, 3 => ShiftMode.Auto, _ => ShiftMode.Fixed };

    public static HoursMode Hours(int calculateWorkHour) => calculateWorkHour switch { 2 => HoursMode.EveryPair, 3 => HoursMode.FirstToLastPunch, _ => HoursMode.FirstInToLastOut };

    /// <summary>
    /// Weekly offs. The old system keeps them in two places: seven codes of two letters from Monday to Sunday, where WO is off every
    /// week, and a list such as "2:6;4:6;" for certain weeks of the month.
    /// </summary>
    /// <returns>The offs, and codes of other shifts found among the weekdays (day 1 is Monday).</returns>
    /// <exception cref="FormatException">The list cannot be read.</exception>
    public static (string Offs, IReadOnlyList<(int Day, string Shift)> OtherShifts) Rest(string? weekdays, string? certainWeeks)
    {
        List<string> parts = [];
        List<(int, string)> others = [];
        var text = weekdays ?? "";
        for (var day = 1; day <= 7 && (day - 1) * 2 < text.Length; day++)
        {
            var code = text.Substring((day - 1) * 2, Math.Min(2, text.Length - (day - 1) * 2)).Trim();
            if (code == "WO") parts.Add($"{day}");
            else if (IsRealShift(code)) others.Add((day, code));
        }
        // "3:;" names a week without a day
        foreach (var part in (certainWeeks ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (!part.EndsWith(':')) parts.Add(part.TrimEnd(','));
        return (RestDays.Parse(string.Join(';', parts)).Text, others);
    }

    public static Gender? Sex(string? s) => s?.ToUpperInvariant() switch { "M" or "MALE" => Gender.Male, "F" or "FEMALE" => Gender.Female, null => null, _ => Gender.Other };

    public static LeavingReason Reason(int retirementType) => retirementType switch
    {
        1 => LeavingReason.Retired, 2 => LeavingReason.Resigned, 3 => LeavingReason.Death, 4 => LeavingReason.VoluntaryRetirement,
        5 => LeavingReason.ContractEnded, 7 => LeavingReason.ValidityOver, _ => LeavingReason.Inactive,
    };

    public static TerminalMode TerminalMode(int deviceMode) => deviceMode switch { 1 => FaceMarq.Data.TerminalMode.In, 2 => FaceMarq.Data.TerminalMode.Out, _ => FaceMarq.Data.TerminalMode.Automatic };

    /// <summary>"FA___FT200W" is family and model. Null for the entry that stands for punches typed in by hand.</summary>
    public static (TerminalFamily Family, string? Model)? Terminal(string type)
    {
        var cut = type.Split("___", 2);
        TerminalFamily? family = cut[0].ToUpperInvariant() switch { "FA" => TerminalFamily.Fa, "VF" => TerminalFamily.Vf, _ => null };
        return family is { } f ? (f, cut.Length > 1 ? cut[1].Trim() : null) : null;
    }

    /// <summary>Entries the old system needed because the field could not be left empty.</summary>
    public static bool IsFiller(string? name) => name is null || Filler().IsMatch(name);
    [GeneratedRegex(@"^(null|dept ?1|des ?1|first batch 1|first category|grade 1|-+)$", RegexOptions.IgnoreCase)] private static partial Regex Filler();

    /// <summary>The old system made addresses up from the employee number when none was given.</summary>
    public static string? Email(string? email, string empNo) => email is null || !email.Contains('@') || email.Split('@')[0].Equals(empNo, StringComparison.OrdinalIgnoreCase) ? null : email;

    /// <summary>The status is a row of two-letter fields: result, holiday, weekly off, two unused ones, punch changed, punch added.</summary>
    public static DayStatus Status(string status)
    {
        string Field(int i) => status.Length > i * 2 ? status.Substring(i * 2, Math.Min(2, status.Length - i * 2)).Trim() : "";
        return new(Field(0) switch { "P" => DayCode.Present, "PX" => DayCode.OnePunch, _ => DayCode.Absent }, Field(1) == "HO", Field(2) == "WO", Field(5) == "M4" || Field(6) == "M1");
    }

    /// <summary>The old system keeps clock times without a date. A time that is earlier than the one before it belongs to the next day.</summary>
    public static DayTimes Times(DateOnly date, TimeSpan? @in, TimeSpan? @out, TimeSpan? last, ShiftTimes? shift)
    {
        if (@in is not { } i) return new(null, null, null);
        // someone who comes to a night shift after midnight
        var start = (shift is { CrossesMidnight: true } && i.TotalMinutes < shift.End ? date.AddDays(1) : date).ToDateTime(TimeOnly.MinValue) + i;
        DateTime? After(TimeSpan? t) => t is not { } x ? null : x < i ? start.Date.AddDays(1) + x : start.Date + x;
        return new(start, After(@out), After(last));
    }

    /// <summary>What a FaceID terminal stored about a face, in the words it uses itself.</summary>
    public static string? FaTemplate(OldTemplate t)
    {
        var faces = Faces(t);
        // the three kinds are made by the same algorithm and work on each other's terminals
        if (new[] { "100", "104", "106" }.Select(k => faces.GetValueOrDefault(k)).FirstOrDefault(f => f is not null) is not { } face) return null;
        var fields = Field().Matches($"{Info(t, "FA")} {(t.Picture?.Contains("photo=", StringComparison.Ordinal) == true ? t.Picture : "")}")
            .Where(m => m.Groups[1].Value != "password" && m.Groups[2].Length > 0).DistinctBy(m => m.Groups[1].Value).Concat(Field().Matches(face).Where(m => m.Groups[1].Value == "face_data"));
        var text = string.Join(' ', fields.Select(m => $"{m.Groups[1].Value}=\"{m.Groups[2].Value}\""));
        return text.Contains("face_data=", StringComparison.Ordinal) ? $"Employee({text})" : null;
    }

    /// <summary>The other family works from a picture.</summary>
    public static string? VfTemplate(OldTemplate t) => Faces(t).GetValueOrDefault("102") is { } face && Picture(face) is { } picture
        ? JsonSerializer.Serialize(new { COMMAND = "Employee", PARAM = new { capturejpg = Convert.ToBase64String(picture) } }) : null;

    /// <summary>A JPEG written as text, on its own or as photo="...".</summary>
    public static byte[]? Picture(string? text)
    {
        if (text is null) return null;
        var bare = text.Contains("photo=", StringComparison.Ordinal) ? Field().Match(text).Groups[2].Value : text;
        var bytes = new byte[bare.Length * 3 / 4 + 3];
        return Convert.TryFromBase64String(bare.Trim(), bytes, out var n) && n > 100 && bytes is [0xFF, 0xD8, 0xFF, ..] ? bytes[..n] : null;
    }

    private static Dictionary<string, string> Faces(OldTemplate t)
    {
        if (t.Face is null) return [];
        try { return XElement.Parse(t.Face).Elements().Where(e => e.Element("Template")?.Value.Length > 0).DistinctBy(e => e.Element("Type")?.Value).ToDictionary(e => e.Element("Type")?.Value ?? "", e => e.Element("Template")!.Value); }
        catch (System.Xml.XmlException) { return []; }
    }

    private static string Info(OldTemplate t, string family)
    {
        try
        {
            using var json = JsonDocument.Parse(t.Info ?? "[]");
            return json.RootElement.EnumerateArray().Where(e => e.GetProperty("Type").GetString() == family).Select(e => e.GetProperty("Info").GetString()).FirstOrDefault() ?? "";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { return ""; }
    }

    [GeneratedRegex("""([A-Za-z_]\w*)\s*=\s*"([^"]*)["]""")] private static partial Regex Field();

    /// <summary>The time a user typed, inside the note the old system made about it.</summary>
    public static DateTime? ActionTime(string? comment) => comment is not null && Stamp().Match(comment) is { Success: true } m ? DateTime.ParseExact(m.Value, "s", CultureInfo.InvariantCulture) : null;
    [GeneratedRegex(@"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d")] private static partial Regex Stamp();

    /// <summary>A short number that changes when any field of the record does.</summary>
    public static long Print(object record) => BitConverter.ToInt64(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(record, record.GetType())));
}
