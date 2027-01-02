using System.Collections.Concurrent;
using FaceMarq.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FaceMarq.Platform;

/// <summary>Raises a problem once and keeps it open until it is over.</summary>
public sealed class Alerts(Db db, Live live, AlertPost post)
{
    /// <summary>An alert that is open already gets the words of today, and nobody is told again.</summary>
    public async Task Raise(string key, Severity severity, string title, string? text = null, string? link = null, int? unitId = null)
    {
        if (await db.Alerts.IgnoreQueryFilters().AnyAsync(a => a.Key == key && a.ResolvedAt == null))
        {
            await db.Alerts.IgnoreQueryFilters().Where(a => a.Key == key && a.ResolvedAt == null && (a.Title != title || a.Text != text)).ExecuteUpdateAsync(s => s.SetProperty(a => a.Title, title).SetProperty(a => a.Text, text));
            return;
        }
        var alert = db.Alerts.Add(new Alert { Key = key, Severity = severity, Title = title, Text = text, Link = link, UnitId = unitId, RaisedAt = DateTimeOffset.UtcNow });
        try { await db.SaveChangesAsync(); }
        // raised by somebody else in the same moment, as when a device calls over both of its ports
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation, ConstraintName: "ix_alerts_key" }) { alert.State = EntityState.Detached; return; }
        // no words here: the pages read what they may see by themselves
        live.Send(new LiveEvent("alert", unitId, new { }));
        // what hinders the recording of punches is worth a mail; the rest waits under the bell
        if (severity == Severity.Serious) post.Add(title, text);
    }

    public async Task Resolve(string key)
    {
        if (await db.Alerts.IgnoreQueryFilters().Where(a => a.Key == key && a.ResolvedAt == null).ExecuteUpdateAsync(s => s.SetProperty(a => a.ResolvedAt, DateTimeOffset.UtcNow)) > 0)
            live.Send(new LiveEvent("alert", null, new { }));
    }
}

/// <summary>Mails alerts to the addresses in the settings. Those that come together, as after a power cut, go out in one mail.</summary>
public sealed class AlertPost(Mail mail, Settings settings, ILogger<AlertPost> log) : BackgroundService
{
    private readonly ConcurrentQueue<(string Title, string? Text)> _waiting = new();

    public void Add(string title, string? text) => _waiting.Enqueue((title, text));

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stop))
        {
            var alerts = new List<(string Title, string? Text)>();
            while (_waiting.TryDequeue(out var a)) alerts.Add(a);
            if (alerts.Count == 0) continue;
            var to = Addresses(settings.Text("mail.alerts"));
            if (to.Length == 0 || !mail.Ready) continue;
            var (subject, text) = Letter(alerts);
            for (var attempt = 1; ; attempt++)
            {
                try { await mail.Send(to, subject, text); break; }
                catch (Exception e) when (!stop.IsCancellationRequested)
                {
                    if (attempt == 3) { log.LogWarning(e, "An alert could not be mailed"); break; }
                    await Task.Delay(TimeSpan.FromMinutes(attempt), stop);
                }
            }
        }
    }

    public static string[] Addresses(string lines) => lines.Split(['\n', '\r', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static (string Subject, string Text) Letter(IReadOnlyList<(string Title, string? Text)> alerts) =>
        (alerts.Count == 1 ? $"FaceMarQ: {alerts[0].Title}" : $"FaceMarQ: {alerts.Count} alerts",
            string.Join("\n\n", alerts.Select(a => string.IsNullOrEmpty(a.Text) ? a.Title : $"{a.Title}\n{a.Text}")) + "\n\nYou get this because your address stands under Setup, Settings, E-mail, Send alerts to.");
}
