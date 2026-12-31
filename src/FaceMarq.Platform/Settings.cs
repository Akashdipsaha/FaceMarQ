using System.Collections.Concurrent;
using System.Text.Json;
using FaceMarq.Core.Attendance;
using FaceMarq.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FaceMarq.Platform;

public enum SettingType { Text, Number, YesNo, Choice, Secret, Emails }

/// <param name="Unit">Shown after a number, such as "minutes".</param>
public sealed record SettingInfo(string Key, string Group, string Label, string Help, SettingType Type, object? Default, string? Unit = null, string[]? Options = null);

/// <summary>Every setting there is, with its meaning and default. The settings page is drawn from this list.</summary>
public static class SettingList
{
    public static readonly IReadOnlyList<SettingInfo> All =
    [
        new("company.name", "Company", "Company name", "Shown at the top of reports. As long as this says FaceMarQ, the names of your top units are shown instead.", SettingType.Text, "FaceMarQ"),
        new("company.signIn", "Company", "Line on the sign-in page", "Everybody who opens the address can read it. Empty: the company name. A dash: nothing.", SettingType.Text, ""),
        new("company.zone", "Company", "Time zone", "Applies after a restart.", SettingType.Text, "Asia/Kolkata"),

        new("time.overtime", "Working time", "What counts as overtime", "The first choice counts early arrival for people paid from first to last punch, and late stay for people paid by pairs.", SettingType.Choice, nameof(OvertimeBasis.ByHoursMode), Options: Enum.GetNames<OvertimeBasis>()),
        new("time.overtimeMinimum", "Working time", "Shortest overtime", "Shorter times are not counted.", SettingType.Number, 0, "minutes"),
        new("time.onePunchPay", "Working time", "Pay for a day with one punch", "Part of a day: 0, 0.5 or 1.", SettingType.Number, 0m, "days"),
        new("time.onePunchKeepsRest", "Working time", "One punch on a day off keeps it paid", "Off takes the paid day off away.", SettingType.YesNo, false),
        new("time.halfDays", "Working time", "Use half days", "Days shorter than a full day count as half.", SettingType.YesNo, false),
        new("time.fullDay", "Working time", "Full day from", "Only used with half days.", SettingType.Number, 480, "minutes"),
        new("time.halfDay", "Working time", "Half day from", "Less than this is absent. Only used with half days.", SettingType.Number, 240, "minutes"),
        new("time.halfDayLate", "Working time", "Half day when late or early by more than", "Only used with half days.", SettingType.Number, 120, "minutes"),
        new("time.repeats", "Working time", "Count punches close together once", "0 counts every punch.", SettingType.Number, 0, "minutes"),
        new("time.nightOut", "Working time", "Night shift may punch out until", "After the end of a fixed night shift.", SettingType.Number, 240, "minutes"),
        new("time.flexibleOut", "Working time", "Longest flexible day", "From the first punch to going out.", SettingType.Number, 960, "minutes"),
        new("time.flexibleIn", "Working time", "Flexible: back in the same day until", "Counted from the first punch.", SettingType.Number, 720, "minutes"),

        new("faces.match", "Face recognition", "How alike two faces must be", "Higher is stricter. 0.363 is the value the model's makers recommend.", SettingType.Number, 0.42m),
        new("faces.live", "Face recognition", "Check for photos and screens", "Refuses a picture held in front of the camera.", SettingType.YesNo, true),
        new("faces.keepPhotos", "Face recognition", "Keep punch photos for", "Then they are deleted. The punch stays.", SettingType.Number, 90, "days"),

        new("terminals.quiet", "Device Manager", "Offline after", "Without contact for this long.", SettingType.Number, 15, "minutes"),
        new("terminals.alertFrom", "Device Manager", "Alert between, from", "Hour of the day.", SettingType.Number, 5, "o'clock"),
        new("terminals.alertTo", "Device Manager", "Alert between, to", "Hour of the day.", SettingType.Number, 23, "o'clock"),

        new("security.minutes", "Security", "Sign out after no activity for", "", SettingType.Number, 480, "minutes"),
        new("security.passwordLength", "Security", "Shortest password", "", SettingType.Number, 10, "characters"),

        new("mail.host", "E-mail", "Mail server", "Leave empty to send nothing.", SettingType.Text, ""),
        new("mail.port", "E-mail", "Port", "", SettingType.Number, 587),
        new("mail.user", "E-mail", "User name", "", SettingType.Text, ""),
        new("mail.password", "E-mail", "Password", "Stored encrypted.", SettingType.Secret, ""),
        new("mail.from", "E-mail", "Sender address", "", SettingType.Text, ""),
        new("mail.alerts", "E-mail", "Send alerts to", "Silent devices, wrong clocks and the like. One address per line.", SettingType.Emails, ""),
    ];
}

public sealed class Settings(IServiceScopeFactory scopes)
{
    private ConcurrentDictionary<string, JsonElement>? _cache;
    private static readonly Dictionary<string, SettingInfo> ByKey = SettingList.All.ToDictionary(s => s.Key);

    public string Text(string key) => Read(key)?.ToString() ?? ByKey[key].Default?.ToString() ?? "";
    public int Int(string key) => (int)Decimal(key);
    public decimal Decimal(string key) => Read(key) is { ValueKind: JsonValueKind.Number } v ? v.GetDecimal() : Convert.ToDecimal(ByKey[key].Default, System.Globalization.CultureInfo.InvariantCulture);
    public bool YesNo(string key) => Read(key) is { ValueKind: JsonValueKind.True or JsonValueKind.False } v ? v.GetBoolean() : ByKey[key].Default is true;

    /// <summary>For values that modules keep for themselves; these do not appear on the settings page.</summary>
    public T? Private<T>(string key) => Read(key) is { } v ? v.Deserialize<T>() : default;

    /// <summary>False for a terminal where nobody may be taken off without a question. See TerminalFacts.</summary>
    public bool TerminalSettled(int id) => Read($"terminals.facts.{id}") is { ValueKind: JsonValueKind.Object } f && f.TryGetProperty("SettledAt", out var at) && at.ValueKind == JsonValueKind.String;

    public async Task Set(Db db, string key, object? value)
    {
        var json = JsonSerializer.Serialize(value);
        var known = ByKey.GetValueOrDefault(key);
        var row = await db.Settings.FindAsync(key);
        if (row is null) db.Settings.Add(new Setting { Key = key, Value = json, UpdatedAt = DateTimeOffset.UtcNow });
        else if (row.Value == json) return;
        else (row.Value, row.UpdatedAt) = (json, DateTimeOffset.UtcNow);
        if (known is not null) db.Audit("Changed", "Setting", known.Label, key, known.Type == SettingType.Secret ? null : new { Value = new[] { Text(key), value?.ToString() } });
        await db.SaveChangesAsync();
        _cache = null;
    }

    public void Forget() => _cache = null;

    private JsonElement? Read(string key)
    {
        if (_cache is null)
        {
            using var scope = scopes.CreateScope();
            var rows = scope.ServiceProvider.GetRequiredService<Db>().Settings.AsNoTracking().ToList();
            _cache = new(rows.ToDictionary(r => r.Key, r => JsonDocument.Parse(r.Value).RootElement.Clone()));
        }
        return _cache is { } c && c.TryGetValue(key, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;
    }

    public Policy Policy(IReadOnlyList<OvertimeSlab> slabs) => new()
    {
        Overtime = Enum.TryParse<OvertimeBasis>(Text("time.overtime"), out var basis) ? basis : OvertimeBasis.ByHoursMode,
        OvertimeMinimum = Int("time.overtimeMinimum"), Slabs = slabs,
        OnePunchPay = Decimal("time.onePunchPay"), OnePunchKeepsPaidRest = YesNo("time.onePunchKeepsRest"),
        HalfDays = YesNo("time.halfDays"), FullDayMinutes = Int("time.fullDay"), HalfDayMinutes = Int("time.halfDay"), HalfDayLateLimit = Int("time.halfDayLate"),
        IgnoreRepeatsWithin = Int("time.repeats"), NightOutLimit = Int("time.nightOut"), FlexibleOutLimit = Int("time.flexibleOut"), FlexibleInLimit = Int("time.flexibleIn"),
    };
}
