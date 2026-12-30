using System.Text.RegularExpressions;

namespace FaceMarq.People;

/// <summary>Tidies what people type and says what is wrong with it. Used by the forms and by the Excel import.</summary>
internal static partial class Clean
{
    public static string? Text(string? value, int longest, string field)
    {
        var v = Spaces().Replace(value ?? "", " ").Trim();
        return v.Length > longest ? throw new Problem($"Use at most {longest} characters.", field) : v.Length == 0 ? null : v;
    }

    public static string EmpNo(string? value) => Text(value, 40, "empNo") is not { } v ? throw new Problem("Enter an employee number.", "empNo") : v.Any(c => char.IsWhiteSpace(c) || c == ',') ? throw new Problem("Write the number without spaces or commas.", "empNo") : v.ToUpperInvariant();
    public static string Name(string? value) => Text(value, 200, "name") ?? throw new Problem("Enter the name.", "name");
    public static long? DeviceNo(long? value) => value is < 1 or > 99_999_999_999 ? throw new Problem("Use a whole number of up to 11 digits.", "deviceNo") : value;
    public static string? Card(string? value) => Text(value, 40, "cardNo")?.Replace(" ", "");

    public static string? Phone(string? value)
    {
        var v = Text(value, 30, "phone");
        return v is null || PhoneForm().IsMatch(v) && v.Count(char.IsDigit) is >= 7 and <= 15 ? v : throw new Problem("Write a phone number with 7 to 15 digits.", "phone");
    }

    public static string? Email(string? value)
    {
        var v = Text(value, 160, "email")?.ToLowerInvariant();
        return v is null || EmailForm().IsMatch(v) ? v : throw new Problem("This is not an e-mail address.", "email");
    }

    public static DateOnly? Birth(DateOnly? value, DateOnly today) => value is { } d && (d > today.AddYears(-14) || d < today.AddYears(-100)) ? throw new Problem("Check the year: people here are between 14 and 100 years old.", "birthDate") : value;
    public static DateOnly? Join(DateOnly? value, DateOnly? birth, DateOnly today) => value is not { } d ? null : d > today.AddYears(1) || d.Year < 1940 ? throw new Problem("Check the year of joining.", "joinDate") : birth is { } b && d < b.AddYears(14) ? throw new Problem("This is before the person was 14.", "joinDate") : d;

    public static string? Pan(string? value) => Text(value, 10, "panNo")?.ToUpperInvariant() is not { } v ? null : PanForm().IsMatch(v) ? v : throw new Problem("A PAN looks like ABCDE1234F.", "panNo");
    public static string? Uan(string? value) => Text(value, 20, "uan")?.Replace(" ", "") is not { } v ? null : v.Length == 12 && v.All(char.IsAsciiDigit) ? v : throw new Problem("A UAN has 12 digits.", "uan");
    public static string? OneOf(string? value, string[] options, string field) => Text(value, 20, field) is not { } v ? null : options.FirstOrDefault(o => o.Equals(v, StringComparison.OrdinalIgnoreCase)) ?? throw new Problem($"Choose one of: {string.Join(", ", options)}.", field);

    /// <summary>Digits of a valid Aadhaar number, or null when none was given.</summary>
    public static string? Aadhaar(string? value)
    {
        var v = new string([.. (value ?? "").Where(c => !char.IsWhiteSpace(c) && c != '-')]);
        if (v.Length == 0) return null;
        if (v.Length != 12 || !v.All(char.IsAsciiDigit)) throw new Problem("An Aadhaar number has 12 digits.", "aadhaar");
        return v[0] is '0' or '1' || !Verhoeff(v) ? throw new Problem("This is not a valid Aadhaar number. Please check the digits.", "aadhaar") : v;
    }

    /// <summary>The check digit of Aadhaar numbers. Finds every single wrong digit and most swapped ones.</summary>
    internal static bool Verhoeff(string digits)
    {
        ReadOnlySpan<string> d = ["0123456789", "1234067895", "2340178956", "3401289567", "4012395678", "5987604321", "6598710432", "7659821043", "8765932104", "9876543210"];
        ReadOnlySpan<string> p = ["0123456789", "1576283094", "5803796142", "8916043527", "9453126870", "4286573901", "2793806415", "7046913258"];
        var c = 0;
        for (var i = 0; i < digits.Length; i++) c = d[c][p[i % 8][digits[^(i + 1)] - '0'] - '0'] - '0';
        return c == 0;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"^\+?[\d\s()/-]+$")] private static partial Regex PhoneForm();
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s.]{2,}$")] private static partial Regex EmailForm();
    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$")] private static partial Regex PanForm();
}
