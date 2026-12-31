using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using FaceMarq.Setup.Api;

namespace FaceMarq.Setup;

/// <summary>How the server itself is doing.</summary>
internal static class SystemPages
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", async (Db db, Clock clock, Mail mail, IConfiguration config) =>
        {
            var folder = Files.Folder(config);
            Directory.CreateDirectory(folder);
            var drive = new DriveInfo(folder);
            var tables = await db.Database.SqlQueryRaw<TableSize>("select relname as name, pg_total_relation_size(relid) as bytes, n_live_tup as rows from pg_stat_user_tables order by 2 desc limit 6").ToListAsync();
            var files = await db.StoredFiles.GroupBy(f => 1).Select(g => new { Count = g.Count(), Bytes = g.Sum(f => (long)f.Size) }).FirstOrDefaultAsync();
            var lately = clock.Utc.AddMinutes(-10);
            // the state of the whole installation, not of the units of one user
            return new SystemState(Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "", Process.GetCurrentProcess().StartTime.ToUniversalTime(), RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription,
                (await db.Database.SqlQueryRaw<string>("select current_setting('server_version') as \"Value\"").ToListAsync())[0], (await db.Database.SqlQueryRaw<long>("select pg_database_size(current_database()) as \"Value\"").ToListAsync())[0], tables,
                files?.Bytes ?? 0, files?.Count ?? 0, drive.AvailableFreeSpace, drive.TotalSize, folder, await db.Days.IgnoreQueryFilters().MaxAsync(d => (DateOnly?)d.Date), clock.Today,
                await db.SignIns.MinAsync(s => (DateTimeOffset?)s.At), await db.Alerts.IgnoreQueryFilters().CountAsync(a => a.ResolvedAt == null), await db.Sessions.Where(s => s.LastSeen > lately && s.ExpiresAt > clock.Utc).Select(s => s.UserId).Distinct().CountAsync(), mail.Ready);
        }).Needs(Permissions.SetupSystem);

        api.MapGet("/tasks", async (int? skip, int? take, Db db) => new Page<SystemTask>(
            await db.TaskRuns.AsNoTracking().OrderByDescending(t => t.Id).Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? 20, 1, 100)).Select(t => new SystemTask(t.Id, t.Kind, t.Title, t.State, t.Done, t.Total, t.Message, db.Users.Where(u => u.Id == t.UserId).Select(u => u.DisplayName).FirstOrDefault(), t.StartedAt, t.FinishedAt)).ToListAsync(),
            await db.TaskRuns.CountAsync())).Needs(Permissions.SetupSystem);
    }
}
