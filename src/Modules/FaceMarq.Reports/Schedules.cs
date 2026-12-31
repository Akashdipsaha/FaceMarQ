using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using FaceMarq.Reports.Api;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.WebUtilities;

namespace FaceMarq.Reports;

/// <summary>When a report is due. Without any state, so it can be checked by hand.</summary>
/// <param name="OnDay">Empty: every day. 1 to 7: weekday from Monday. 101 to 131: day of the month; short months use their last day.</param>
public sealed record Rhythm(int? OnDay, int SendAt)
{
    public bool Falls(DateOnly day) => OnDay switch
    {
        null => true,
        <= 7 => RestDays.IsoDay(day) == OnDay,
        _ => day.Day == Math.Min(OnDay.Value - 100, DateTime.DaysInMonth(day.Year, day.Month)),
    };
    /// <summary>The last time it was due, now included.</summary>
    public DateTime Latest(DateTime now)
    {
        for (var day = DateOnly.FromDateTime(now); ; day = day.AddDays(-1))
            if (Falls(day) && At(day) <= now) return At(day);
    }
    public DateTime Next(DateTime now)
    {
        for (var day = DateOnly.FromDateTime(now); ; day = day.AddDays(1))
            if (Falls(day) && At(day) > now) return At(day);
    }
    private DateTime At(DateOnly day) => day.ToDateTime(default).AddMinutes(SendAt);

    public static readonly TimeSpan[] Waits = [TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1)];
    /// <summary>How long to wait after this many failures in a row.</summary>
    public static TimeSpan Wait(int failures) => Waits[Math.Clamp(failures, 1, Waits.Length) - 1];
}

/// <summary>What stands in the options of a schedule: the choices, and how the sending of the last due time went.</summary>
/// <param name="Since">Times before this moment are not made up for.</param>
/// <param name="Due">The due time the failures belong to.</param>
internal sealed record Plan(string Query, string Format, DateTimeOffset Since, DateTimeOffset? Due = null, int Failures = 0, DateTimeOffset? RetryAt = null)
{
    public static Plan Read(string json) => JsonSerializer.Deserialize<Plan>(json) ?? new Plan("", "xlsx", DateTimeOffset.MinValue);
    // a method, because a property would be written into itself
    public string Json() => JsonSerializer.Serialize(this);
}

/// <summary>Makes a scheduled report with the rights of its owner and sends it.</summary>
internal sealed class Post(Db db, Desk desk, Clock clock, Settings settings, FaceMarq.Platform.Mail mail)
{
    /// <summary>Stands in the record while a mail is on its way. Found after a crash, it means nobody knows whether it arrived.</summary>
    public const string OnItsWay = "Is being sent.";
    private const int MostBytes = 15 * 1024 * 1024;

    public sealed record Letter(string Subject, string Text, Attachment File, int Lines);

    /// <param name="day">The day it was due. "Yesterday" means the day before that one, however late it is sent.</param>
    public async Task<Letter> Write(ReportSchedule s, DateOnly day)
    {
        var owner = await db.Users.AsNoTracking().Include(u => u.Role).Include(u => u.Units).FirstAsync(u => u.Id == s.UserId);
        bool Can(string p) => owner.Role!.IsAdmin || owner.Role.Permissions.Contains(p);
        if (owner.Disabled || owner.ValidUntil < clock.Today) throw new Problem($"The account of {owner.DisplayName} is closed, so the report is no longer sent.");
        if (!Can(Permissions.ReportsView) || !Can(Permissions.ReportsSchedule)) throw new Problem($"{owner.DisplayName} is no longer allowed to send reports.");
        // the same limits as if the owner were signed in
        db.VisibleUnits = owner.Role!.IsAdmin ? null : [.. owner.Units.Where(u => !u.WithSubUnits).Select(u => u.UnitId), .. await UnitTree.Below(db, owner.Units.Where(u => u.WithSubUnits).Select(u => u.UnitId))];
        db.Actor = new Actor(owner.Id, owner.DisplayName, null);
        desk.Can = Can;
        var plan = Plan.Read(s.Options);
        var ran = await Runner.Run(desk, s.Report, plan.Query, day);
        var cover = Runner.Cover(ran, desk, owner.DisplayName, await Company.Name(db, desk.Settings));
        var csv = plan.Format == "csv";
        var file = new Attachment($"{Runner.FileName(ran, desk)}.{(csv ? "csv" : "xlsx")}", csv ? Book.Csv(ran.Sheet) : Book.Excel(ran.Sheet, cover));
        if (file.Content.Length > MostBytes) throw new Problem("The file is too large to send. Choose fewer units or a shorter period.");
        var figures = ran.Sheet.Figures.Select(f => $"{f.Label}: {Words(f)}{(f.Detail is { } d ? $" {d}" : "")}");
        string[] head = [cover.Company, cover.Title, cover.Period, .. cover.Filters];
        var text = $"{string.Join('\n', head.Where(h => h != ""))}\n\n{string.Join('\n', figures)}\n\n{(ran.Sheet.Count == 0 ? "There is nothing to list for this period." : $"The attached file has {ran.Sheet.Count.ToString("N0", CultureInfo.InvariantCulture)} {(ran.Sheet.Count == 1 ? "line" : "lines")}.")}\n\nSent by FaceMarQ for {owner.DisplayName}.\n";
        return new Letter($"{s.Name}, {cover.Period}", text, file, ran.Sheet.Count);

        static string Words(ReportFigure f) => f.Type is ReportCell.Hours or ReportCell.Minutes ? Clocks.Hours((int)f.Value) : f.Value.ToString("#,0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Sends at most once. The record says "sent" before the mail leaves; only when the server has surely not taken it, the record is put back and it is tried again.
    /// </summary>
    public async Task<bool> Send(ReportSchedule s, DateOnly day, DateTimeOffset? due)
    {
        var old = s.LastSent;
        try
        {
            if (!mail.Ready) throw new Problem("No mail server is set up yet. Add one under Setup, Settings, E-mail.");
            var letter = await Write(s, day);
            await Reach();
            var now = clock.Utc;
            var claimed = await db.ReportSchedules.Where(x => x.Id == s.Id && (old == null ? x.LastSent == null : x.LastSent == old)).ExecuteUpdateAsync(u => u.SetProperty(x => x.LastSent, now).SetProperty(x => x.LastError, OnItsWay));
            if (claimed == 0) return false;
            try { await mail.Send(s.Recipients, letter.Subject, letter.Text, letter.File); }
            catch (Exception e) when (e is SmtpCommandException or AuthenticationException or SslHandshakeException or SocketException or Problem)
            {
                // refused before the mail was taken
                await db.ReportSchedules.Where(x => x.Id == s.Id && x.LastSent == now).ExecuteUpdateAsync(u => u.SetProperty(x => x.LastSent, old));
                throw;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                await Note(s, "The connection broke while sending, so it may or may not have arrived. It is not sent a second time by itself.", null);
                db.Audit("Sending unclear", "ReportSchedule", s.Name, s.Id, new { reason = Short(e.Message) });
                await db.SaveChangesAsync();
                return true;
            }
            await Note(s, null, null);
            db.Audit("Sent", "ReportSchedule", s.Name, s.Id, new { Lines = letter.Lines, To = s.Recipients.Length });
            await db.SaveChangesAsync();
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException && due is not null)
        {
            var plan = Plan.Read(s.Options);
            var failures = plan.Due == due ? plan.Failures + 1 : 1;
            await Note(s, Reason(e), plan with { Due = due, Failures = failures, RetryAt = clock.Utc + Rhythm.Wait(failures) });
            if (failures == 1) { db.ChangeTracker.Clear(); db.Audit("Could not send", "ReportSchedule", s.Name, s.Id, new { reason = Reason(e) }); await db.SaveChangesAsync(); }
            throw;
        }
    }

    public static string Reason(Exception e) => Short(e switch
    {
        Problem p => p.Message,
        AuthenticationException => "The mail server refused the user name or password.",
        SslHandshakeException => "No safe connection to the mail server could be made.",
        SocketException => "The mail server could not be reached.",
        SmtpCommandException { ErrorCode: SmtpErrorCode.RecipientNotAccepted, Mailbox: { } m } => $"The mail server refused the address {m.Address}.",
        SmtpCommandException c => $"The mail server refused the message: {c.Message}",
        _ => "The report could not be made. Details are in the log of the server.",
    });
    private static string Short(string text) => text.Length > 480 ? text[..480] : text;

    /// <summary>A server that does not answer is noticed here, before anything is marked as sent.</summary>
    private async Task Reach()
    {
        using var tcp = new TcpClient();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try { await tcp.ConnectAsync(settings.Text("mail.host"), settings.Int("mail.port"), limit.Token); }
        catch (Exception e) when (e is SocketException or OperationCanceledException) { throw new Problem("The mail server could not be reached."); }
    }

    // written past the audit trail, which is for what people change
    private Task Note(ReportSchedule s, string? problem, Plan? plan)
    {
        var options = (plan ?? Plan.Read(s.Options) with { Due = null, Failures = 0, RetryAt = null }).Json();
        var before = s.Options;
        // somebody may have changed the schedule meanwhile; then their choices stay
        return db.ReportSchedules.Where(x => x.Id == s.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LastError, problem).SetProperty(x => x.Options, x => x.Options == before ? options : x.Options));
    }
}

/// <summary>Looks twice a minute for reports that are due.</summary>
internal sealed class Postman(IServiceScopeFactory scopes, Clock clock, ILogger<Postman> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<Db>().ReportSchedules.Where(s => s.LastError == Post.OnItsWay).ExecuteUpdateAsync(u => u.SetProperty(s => s.LastError, "FaceMarQ was stopped while this was being sent, so it may or may not have arrived."), stop);
        }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Interrupted reports could not be marked"); }

        while (!stop.IsCancellationRequested)
        {
            try { await Round(stop); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Scheduled reports could not be looked up"); }
            await Task.Delay(TimeSpan.FromSeconds(30), stop);
        }
    }

    private async Task Round(CancellationToken stop)
    {
        List<ReportSchedule> all;
        await using (var scope = scopes.CreateAsyncScope()) all = await scope.ServiceProvider.GetRequiredService<Db>().ReportSchedules.AsNoTracking().Where(s => s.Enabled).OrderBy(s => s.SendAt).ThenBy(s => s.Id).ToListAsync(stop);
        foreach (var s in all)
        {
            var plan = Plan.Read(s.Options);
            var local = new Rhythm(s.OnDay, s.SendAt).Latest(clock.Now);
            var due = clock.ToUtc(local);
            if (due < plan.Since || due <= s.LastSent || plan.Due == due && plan.RetryAt > clock.Utc) continue;
            // each with its own connection, because each sees other units
            await using var scope = scopes.CreateAsyncScope();
            try { await scope.ServiceProvider.GetRequiredService<Post>().Send(s, DateOnly.FromDateTime(local), due); }
            catch (Problem e) { log.LogWarning("Report {Name} was not sent: {Reason}", s.Name, e.Message); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Report {Name} was not sent", s.Name); }
        }
    }
}

internal static class SchedulePages
{
    private const int MostRecipients = 30;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", async (Db db, Me me, Clock clock, FaceMarq.Platform.Mail mail) =>
        {
            var rows = await Mine(db, me).AsNoTracking().Include(s => s.User).OrderBy(s => s.Name).ToListAsync();
            return new ReportScheduleList(rows.ConvertAll(s => Tell(s, me, clock)), mail.Ready);
        }).Needs(Permissions.ReportsSchedule);

        api.MapPost("", async (ReportScheduleInput input, Db db, Me me, Clock clock) =>
        {
            var s = new ReportSchedule { Name = "", Report = "", Options = "", UserId = me.UserId };
            await Fill(s, input, db, me, clock);
            db.ReportSchedules.Add(s);
            await db.SaveChangesAsync();
            return new Created(s.Id);
        }).Needs(Permissions.ReportsSchedule);

        api.MapPut("/{id:int}", async (int id, ReportScheduleInput input, Db db, Me me, Clock clock) =>
        {
            var s = await One(db, me, id);
            await Fill(s, input, db, me, clock);
            s.LastError = null;
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.ReportsSchedule);

        api.MapDelete("/{id:int}", async (int id, Db db, Me me) =>
        {
            db.ReportSchedules.Remove(await One(db, me, id));
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).Needs(Permissions.ReportsSchedule);

        api.MapPost("/{id:int}/send", async (int id, Db db, Me me, Clock clock, Post post, ILogger<Post> log) =>
        {
            var s = await One(db, me, id);
            db.ChangeTracker.Clear();
            try { if (!await post.Send(s, clock.Today, null)) throw new Problem("It is being sent right now.", status: 409); }
            catch (Exception e) when (e is not (Problem or OperationCanceledException)) { log.LogWarning(e, "Report {Name} was not sent", s.Name); throw new Problem(Post.Reason(e)); }
            var after = await db.ReportSchedules.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == id).Select(x => x.LastError).FirstAsync();
            return after is null ? Results.NoContent() : throw new Problem(after);
        }).Needs(Permissions.ReportsSchedule);

        api.MapGet("/{id:int}/history", async (int id, Db db, Me me) =>
        {
            await One(db, me, id);
            var key = id.ToString(CultureInfo.InvariantCulture);
            var list = await db.AuditEntries.AsNoTracking().Where(a => a.Entity == "ReportSchedule" && a.EntityId == key).OrderByDescending(a => a.Id).Take(60).ToListAsync();
            return list.ConvertAll(a => new ReportSending(a.At, a.Action, a.UserName, Detail(a)));
        }).Needs(Permissions.ReportsSchedule);
    }

    private static string? Detail(AuditEntry a)
    {
        if (a.Changes is null) return null;
        using var json = JsonDocument.Parse(a.Changes);
        if (json.RootElement.TryGetProperty("reason", out var reason)) return reason.GetString();
        return a.Action == "Sent" && json.RootElement.TryGetProperty("Lines", out var lines) && json.RootElement.TryGetProperty("To", out var to) ? $"{lines} {(lines.ToString() == "1" ? "line" : "lines")}, to {to} {(to.ToString() == "1" ? "address" : "addresses")}" : null;
    }

    /// <summary>Everybody works with their own. Administrators see all, so that nothing leaves the house unseen.</summary>
    private static IQueryable<ReportSchedule> Mine(Db db, Me me) => db.ReportSchedules.Where(s => me.IsAdmin || s.UserId == me.UserId);
    private static async Task<ReportSchedule> One(Db db, Me me, int id) => await Mine(db, me).FirstOrDefaultAsync(s => s.Id == id) ?? throw new Problem("This schedule does not exist, or it belongs to somebody else.", status: 404);

    private static ReportScheduleRow Tell(ReportSchedule s, Me me, Clock clock)
    {
        var plan = Plan.Read(s.Options);
        var report = Catalogue.All.FirstOrDefault(r => r.Key == s.Report);
        var asked = QueryHelpers.ParseQuery(plan.Query).TryGetValue("period", out var p) ? p[0] : null;
        return new ReportScheduleRow(s.Id, s.Name, s.Report, report?.Title ?? s.Report, plan.Query, report?.Period is null ? "As things are then" : Periods.Label(asked) ?? Periods.Label(report.Period) ?? "",
            s.OnDay switch { null => ScheduleRhythm.Daily, <= 7 => ScheduleRhythm.Weekly, _ => ScheduleRhythm.Monthly }, s.OnDay > 100 ? s.OnDay - 100 : s.OnDay, s.SendAt, s.Recipients, plan.Format, s.Enabled, s.User!.DisplayName, s.UserId == me.UserId,
            s.Enabled ? new Rhythm(s.OnDay, s.SendAt).Next(clock.Now) : null, s.LastSent, s.LastError, s.Enabled && plan.RetryAt is { } r ? clock.ToLocal(r) : null);
    }

    private static async Task Fill(ReportSchedule s, ReportScheduleInput input, Db db, Me me, Clock clock)
    {
        var name = input.Name?.Trim() ?? "";
        if (name is "" or { Length: > 120 }) throw new Problem("Give it a name of up to 120 characters. It is the subject of the e-mail.", "name");
        var report = Catalogue.Find(input.Report);
        var query = (input.Query ?? "").TrimStart('?');
        if (query.Length > 4000) throw new Problem("These choices are too many to keep. Choose groups instead of single people.", "report");
        var parsed = QueryHelpers.ParseQuery(query);
        if (report.Period is not null && (parsed.ContainsKey("from") || parsed.ContainsKey("to"))) throw new Problem("Choose a period that moves with the calendar, such as yesterday or last month.", "period");
        // refuses choices the report does not know, and units that are not theirs
        await Choices.Read(query, report.Info(me.Can), clock.Today).UnitsBelow(db);
        if (input.SendAt is not (>= 0 and < 1440)) throw new Problem("Choose a time.", "sendAt");
        int? day = input.Rhythm switch
        {
            ScheduleRhythm.Daily => null,
            ScheduleRhythm.Weekly => input.Day is >= 1 and <= 7 ? input.Day : throw new Problem("Choose a weekday.", "day"),
            _ => input.Day is >= 1 and <= 31 ? input.Day + 100 : throw new Problem("Choose a day from 1 to 31.", "day"),
        };
        string[] to = [.. (input.Recipients ?? []).SelectMany(r => r.Split([',', ';', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (to.Length == 0) throw new Problem("Add at least one e-mail address.", "recipients");
        if (to.Length > MostRecipients) throw new Problem($"At most {MostRecipients} addresses. For more people, use a mailing list.", "recipients");
        if (to.FirstOrDefault(a => !IsAddress(a)) is { } wrong) throw new Problem($"\"{(wrong.Length > 60 ? wrong[..60] : wrong)}\" is not an e-mail address.", "recipients");
        if (input.Format is not ("xlsx" or "csv")) throw new Problem("Choose Excel or CSV.", "format");
        (s.Name, s.Report, s.OnDay, s.SendAt, s.Recipients, s.Enabled) = (name, report.Key, day, input.SendAt.Value, to, input.Enabled);
        // a new or changed schedule begins with its next time, not with one that has already passed
        s.Options = new Plan(query, input.Format, clock.Utc).Json();
    }

    public static bool IsAddress(string text) => text.Length <= 254 && System.Net.Mail.MailAddress.TryCreate(text, out var a) && a.Address == text && a.Host.Contains('.') && !a.Host.EndsWith('.') && a.Host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-') && text.All(c => c is > ' ' and < (char)127);
}
