using System.Text.Json;
using FaceMarq.Setup.Api;

namespace FaceMarq.Setup;

/// <summary>The settings page is drawn from <see cref="SettingList"/>; only the limits are kept here.</summary>
internal static class SettingPages
{
    private static readonly Dictionary<string, (decimal Least, decimal Most)> Limits = new()
    {
        ["time.overtimeMinimum"] = (0, 480), ["time.onePunchPay"] = (0, 1), ["time.fullDay"] = (60, 1440), ["time.halfDay"] = (30, 1440), ["time.halfDayLate"] = (0, 720), ["time.repeats"] = (0, 120),
        ["time.nightOut"] = (0, 720), ["time.flexibleOut"] = (60, 1440), ["time.flexibleIn"] = (0, 1440), ["faces.match"] = (0.2m, 0.9m), ["faces.keepPhotos"] = (1, 3650), ["terminals.quiet"] = (5, 1440),
        ["terminals.alertFrom"] = (0, 23), ["terminals.alertTo"] = (0, 24), ["security.minutes"] = (5, 43_200), ["security.passwordLength"] = (8, 64), ["mail.port"] = (1, 65_535),
    };
    private static readonly HashSet<string> Fractions = ["time.onePunchPay", "faces.match"];

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", async (Db db, Settings settings) =>
        {
            var stored = await db.Settings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.UpdatedAt);
            return SettingList.All.Select(s =>
            {
                var value = Now(settings, s);
                var changed = !Equals(value?.ToString(), Normal(s)?.ToString());
                var range = Limits.TryGetValue(s.Key, out var l) ? l : ((decimal Least, decimal Most)?)null;
                return new SettingRow(s.Key, s.Group, s.Label, s.Help, s.Type, s.Unit, s.Options, s.Type == SettingType.Secret ? null : value, s.Type == SettingType.Secret ? null : Normal(s), changed, changed && stored.TryGetValue(s.Key, out var at) ? at : null, range?.Least, range?.Most);
            }).ToList();
        }).Needs(Permissions.SetupSystem);

        api.MapPut("", async (SettingsInput input, Db db, Settings settings) =>
        {
            List<(SettingInfo Info, object? Value)> list = [];
            foreach (var (key, json) in input.Values)
            {
                var info = SettingList.All.FirstOrDefault(s => s.Key == key) ?? throw new Problem("There is no such setting.", key);
                list.Add((info, json is not { ValueKind: not JsonValueKind.Null } v ? null : Read(info, v)));
            }
            Together(settings, list);
            var changed = 0;
            await using var t = await db.Database.BeginTransactionAsync();
            foreach (var (info, value) in list)
            {
                if (value is null && !await db.Settings.AnyAsync(s => s.Key == info.Key) || value is not null && info.Type != SettingType.Secret && Equals(value.ToString(), Now(settings, info)?.ToString())) continue;
                await settings.Set(db, info.Key, value);
                changed++;
            }
            await t.CommitAsync();
            settings.Forget();
            return new SettingsSaved(changed, changed > 0 && list.Any(x => x.Info.Key.StartsWith("time.", StringComparison.Ordinal)), changed > 0 && list.Any(x => x.Info.Key == "company.zone"));
        }).Needs(Permissions.SetupSystem);

        api.MapPost("/test-mail", async (TestMail input, Mail mail, Settings settings, Db db) =>
        {
            var to = (input.To ?? "").Trim();
            if (!UnitParts.Mail(to)) throw new Problem("Enter an e-mail address.", "to");
            try { await mail.Send([to], "Test from FaceMarQ", $"This is a test. If you can read it, FaceMarQ of {await Company.Name(db, settings)} can send e-mail."); }
            catch (Exception e) when (e is not Problem)
            {
                throw new Problem(e switch
                {
                    MailKit.Security.AuthenticationException => "The mail server refused the user name or password.",
                    MailKit.Security.SslHandshakeException => "No secure connection to the mail server. Check the port: usually 587, or 465.",
                    System.Net.Sockets.SocketException or TimeoutException or IOException => "The mail server cannot be reached. Check its name, the port and the firewall.",
                    MailKit.Net.Smtp.SmtpCommandException s => $"The mail server refused the message: {s.Message}",
                    _ => $"The message could not be sent: {e.Message}",
                }, status: 409);
            }
            db.Audit("Sent test mail", "Setting", to);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.SetupSystem);

        api.MapPost("/recalculate", async (RecalculateAll input, Db db, Me me, Clock clock, Tasks tasks) =>
        {
            if (input.From > clock.Today) throw new Problem("Choose today or an earlier day.", "from");
            if (clock.Today.DayNumber - input.From.DayNumber > 800) throw new Problem("Work out at most two years at a time.", "from");
            // settings count for the whole company, so everybody's days are worked out, whatever units this user sees
            var people = await db.Employees.IgnoreQueryFilters().Where(e => e.State == EmployeeState.Active || e.LeftOn >= input.From).Select(e => e.Id).ToListAsync();
            if (people.Count == 0) return new Counted(0);
            db.Audit("Recalculated", "Day", $"{people.Count} people from {input.From:d MMM yyyy}, after changed settings");
            await db.SaveChangesAsync();
            await tasks.Start("recalculate", $"Work out attendance again from {input.From:d MMM yyyy}", me.UserId, async (services, progress, cancel) =>
            {
                await services.GetRequiredService<DayKeeper>().Rebuild(people, input.From, services.GetRequiredService<Clock>().Today, progress, cancel);
                return $"Attendance from {input.From:d MMM yyyy} follows the new settings. Closed months stayed as they were.";
            });
            return new Counted(people.Count);
        }).Needs(Permissions.SetupSystem);
    }

    private static object? Now(Settings settings, SettingInfo s) => s.Type switch
    {
        SettingType.Number => settings.Decimal(s.Key) / 1.000000000000m,
        SettingType.YesNo => settings.YesNo(s.Key),
        _ => settings.Text(s.Key),
    };
    private static object? Normal(SettingInfo s) => s.Type == SettingType.Number ? Convert.ToDecimal(s.Default, System.Globalization.CultureInfo.InvariantCulture) / 1.000000000000m : s.Default;

    private static object Read(SettingInfo s, JsonElement v)
    {
        switch (s.Type)
        {
            case SettingType.YesNo: return v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw new Problem("Choose on or off.", s.Key);
            case SettingType.Number:
                if (v.ValueKind != JsonValueKind.Number || !v.TryGetDecimal(out var n)) throw new Problem("Enter a number.", s.Key);
                if (Limits.TryGetValue(s.Key, out var l) && (n < l.Least || n > l.Most)) throw new Problem($"Enter {l.Least:0.##} to {l.Most:#,0.##}.", s.Key);
                if (!Fractions.Contains(s.Key) && n != decimal.Truncate(n)) throw new Problem("Enter a whole number.", s.Key);
                if (s.Key == "time.onePunchPay" && n is not (0 or 0.5m or 1)) throw new Problem("Enter 0, 0.5 or 1.", s.Key);
                return n / 1.000000000000m;
            default:
                var text = v.ValueKind == JsonValueKind.String ? (s.Type == SettingType.Secret ? v.GetString()! : v.GetString()!.Trim()) : throw new Problem("Enter a text.", s.Key);
                if (text.Length > 2000) throw new Problem("This is too long.", s.Key);
                if (s.Type == SettingType.Choice && !s.Options!.Contains(text)) throw new Problem("Choose one of the options.", s.Key);
                if (s.Key == "company.name" && text.Length is 0 or > 200) throw new Problem("Enter the company name.", s.Key);
                if (s.Key == "company.zone" && !TimeZoneInfo.TryFindSystemTimeZoneById(text, out _)) throw new Problem("This time zone is not known. For India it is Asia/Kolkata.", s.Key);
                if (s.Key == "mail.from" && text.Length > 0 && !UnitParts.Mail(text)) throw new Problem("This is not an e-mail address.", s.Key);
                if (s.Type != SettingType.Emails) return text;
                var list = text.Split(['\n', '\r', ',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (list.FirstOrDefault(a => !UnitParts.Mail(a)) is { } bad) throw new Problem($"\"{bad}\" is not an e-mail address.", s.Key);
                return string.Join('\n', list);
        }
    }

    /// <summary>Values that only make sense side by side.</summary>
    private static void Together(Settings settings, List<(SettingInfo Info, object? Value)> list)
    {
        decimal Will(string key) => list.Find(x => x.Info.Key == key) is { Info: { } info } hit ? hit.Value is decimal d ? d : Convert.ToDecimal(info.Default, System.Globalization.CultureInfo.InvariantCulture) : settings.Decimal(key);
        bool Touched(string key) => list.Exists(x => x.Info.Key == key);
        // otherwise whoever may change settings could have the stored password sent to a server of their own
        var host = list.Find(x => x.Info.Key == "mail.host") is { Info: not null } given ? given.Value as string ?? "" : settings.Text("mail.host");
        if (host != "" && settings.Text("mail.password") != "" && !Touched("mail.password") && list.Exists(x => x.Info.Key is "mail.host" or "mail.port" or "mail.user" && !Equals((x.Value ?? Normal(x.Info))?.ToString(), Now(settings, x.Info)?.ToString())))
            throw new Problem("Enter the password again. It belongs to the server and user name it was stored for.", "mail.password");
        if ((Touched("time.fullDay") || Touched("time.halfDay")) && Will("time.halfDay") > Will("time.fullDay")) throw new Problem("A half day cannot be longer than a full day.", Touched("time.halfDay") ? "time.halfDay" : "time.fullDay");
        if ((Touched("time.flexibleIn") || Touched("time.flexibleOut")) && Will("time.flexibleIn") > Will("time.flexibleOut")) throw new Problem("This cannot be longer than the longest flexible day.", Touched("time.flexibleIn") ? "time.flexibleIn" : "time.flexibleOut");
    }
}
