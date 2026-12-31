using FaceMarq.Data;
using Microsoft.EntityFrameworkCore;

namespace FaceMarq.Platform;

/// <summary>Raises a problem once and keeps it open until it is over.</summary>
public sealed class Alerts(Db db, Live live)
{
    public async Task Raise(string key, Severity severity, string title, string? text = null, string? link = null, int? unitId = null)
    {
        if (await db.Alerts.IgnoreQueryFilters().AnyAsync(a => a.Key == key && a.ResolvedAt == null)) return;
        db.Alerts.Add(new Alert { Key = key, Severity = severity, Title = title, Text = text, Link = link, UnitId = unitId, RaisedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        // no words here: the pages read what they may see by themselves
        live.Send(new LiveEvent("alert", unitId, new { }));
    }

    public async Task Resolve(string key)
    {
        if (await db.Alerts.IgnoreQueryFilters().Where(a => a.Key == key && a.ResolvedAt == null).ExecuteUpdateAsync(s => s.SetProperty(a => a.ResolvedAt, DateTimeOffset.UtcNow)) > 0)
            live.Send(new LiveEvent("alert", null, new { }));
    }
}
