using System.Globalization;
using System.Text.RegularExpressions;

namespace FaceMarq.People;

/// <summary>How values are written in Excel files, and read back from them.</summary>
internal static partial class Words
{
    private static readonly string[] Days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];
    private static readonly string[] Weeks = ["1st", "2nd", "3rd", "4th", "5th", "6th"];

    public static readonly IReadOnlyDictionary<ShiftMode, string> Modes = new Dictionary<ShiftMode, string> { [ShiftMode.Fixed] = "Fixed shift", [ShiftMode.Auto] = "Automatic shifts", [ShiftMode.Flexible] = "Flexible hours" };
    public static readonly IReadOnlyDictionary<HoursMode, string> Hours = new Dictionary<HoursMode, string> { [HoursMode.FirstInToLastOut] = "First in to last out", [HoursMode.EveryPair] = "Every in and out", [HoursMode.FirstToLastPunch] = "First to last punch" };
    public static readonly IReadOnlyDictionary<LeavingReason, string> Reasons = new Dictionary<LeavingReason, string>
    {
        [LeavingReason.Retired] = "Retired", [LeavingReason.Resigned] = "Resigned", [LeavingReason.Death] = "Death", [LeavingReason.VoluntaryRetirement] = "Voluntary retirement", [LeavingReason.ContractEnded] = "Contract ended",
        [LeavingReason.Inactive] = "Inactive", [LeavingReason.ValidityOver] = "Validity over",
    };
    public static readonly IReadOnlyDictionary<DocumentKind, string> Documents = new Dictionary<DocumentKind, string>
    {
        [DocumentKind.PoliceCheck] = "Police verification", [DocumentKind.Medical] = "Medical check", [DocumentKind.Training] = "Safety training", [DocumentKind.GatePass] = "Gate pass", [DocumentKind.Contract] = "Contract", [DocumentKind.Licence] = "Licence", [DocumentKind.Other] = "Other document",
    };
    public static readonly string[] Marital = ["Single", "Married", "Widowed", "Divorced"];
    public static readonly string[] Blood = ["A+", "A-", "B+", "B-", "AB+", "AB-", "O+", "O-"];

    /// <summary>"7;2:6;4:6" becomes "Sunday, 2nd Saturday, 4th Saturday".</summary>
    public static string Rest(string text)
    {
        var parts = RestDays.Parse(text).Text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(':')).ToList();
        return parts.Count == 0 ? "None" : string.Join(", ", parts.Select(p => p.Length == 1 ? Days[p[0][0] - '1'] : $"{(p[0] == "L" ? "Last" : Weeks[p[0][0] - '1'])} {Days[p[1][0] - '1']}"));
    }

    /// <summary>Reads "Sunday, 2nd and 4th Saturday" or the short form. Null when it cannot be understood.</summary>
    public static string? ReadRest(string text)
    {
        if (text.Trim().ToLowerInvariant() is "none" or "no" or "0") return "";
        if (ShortRest().IsMatch(text)) { try { return RestDays.Parse(text).Text; } catch (FormatException) { return null; } }
        List<string> found = [], weeks = [];
        foreach (var word in Word().Matches(text.ToLowerInvariant()).Select(m => m.Value))
        {
            if (word is "and" or "every" or "all" or "off") continue;
            if (word is "last") { weeks.Add("L"); continue; }
            if (Array.FindIndex(["first", "second", "third", "fourth", "fifth"], w => w == word) is >= 0 and var spelled) { weeks.Add($"{spelled + 1}"); continue; }
            if (word[0] is >= '1' and <= '6' && word.Length is 1 or 3) { weeks.Add(word[..1]); continue; }
            var day = word.Length < 3 ? -1 : Array.FindIndex(Days, d => d.StartsWith(word.TrimEnd('s'), StringComparison.OrdinalIgnoreCase));
            if (day < 0) return null;
            if (weeks.Count == 0) found.Add($"{day + 1}"); else found.AddRange(weeks.Select(w => $"{w}:{day + 1}"));
            weeks.Clear();
        }
        return weeks.Count > 0 || found.Count == 0 ? null : RestDays.Parse(string.Join(';', found)).Text;
    }

    [GeneratedRegex(@"^\s*(([1-6L]:)?[1-7](,[1-7])*\s*;?\s*)+$")] private static partial Regex ShortRest();
    [GeneratedRegex("[a-z0-9]+")] private static partial Regex Word();

    private static readonly string[] DateForms = ["yyyy-MM-dd", "d/M/yyyy", "d-M-yyyy", "d.M.yyyy", "d MMM yyyy", "d-MMM-yyyy", "d MMMM yyyy", "d-MMM-yy", "d/M/yy", "yyyy-MM-dd HH:mm:ss", "yyyy/M/d"];
    public static DateOnly? Date(string text) => DateTime.TryParseExact(text.Trim(), DateForms, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is > 1900 and < 2100 ? DateOnly.FromDateTime(d) : null;
    public static bool? YesNo(string text) => text.Trim().ToLowerInvariant() switch { "yes" or "y" or "true" or "1" => true, "no" or "n" or "false" or "0" => false, _ => null };

    /// <summary>Finds a value by its words, by its name in the code, or by the first letters when only one fits.</summary>
    public static T? Pick<T>(IReadOnlyDictionary<T, string> words, string text) where T : struct, Enum
    {
        var t = text.Trim();
        foreach (var (k, v) in words) if (v.Equals(t, StringComparison.OrdinalIgnoreCase) || k.ToString().Equals(t, StringComparison.OrdinalIgnoreCase)) return k;
        var near = t.Length < 3 ? [] : words.Where(w => w.Value.StartsWith(t, StringComparison.OrdinalIgnoreCase)).ToList();
        return near.Count == 1 ? near[0].Key : null;
    }

    public static string Show(object? v) => v switch
    {
        null => "", bool b => b ? "Yes" : "No", DateOnly d => d.ToString("d MMM yyyy", CultureInfo.InvariantCulture), ShiftMode m => Modes[m], HoursMode h => Hours[h], LeavingReason r => Reasons[r], DocumentKind k => Documents[k],
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => v.ToString() ?? "",
    };
}
