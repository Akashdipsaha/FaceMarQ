using FaceMarq.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FaceMarq.Platform;

public sealed class Progress(Func<int, int, Task> save)
{
    private DateTime _last;
    /// <summary>Call as often as you like; it is written at most twice a second.</summary>
    public async Task Report(int done, int total)
    {
        if (DateTime.UtcNow - _last < TimeSpan.FromMilliseconds(500) && done != total) return;
        _last = DateTime.UtcNow;
        await save(done, total);
    }
}

/// <summary>Runs long work outside the request and shows its progress on the page.</summary>
public sealed class Tasks(IServiceScopeFactory scopes, Live live, IHostApplicationLifetime app, ILogger<Tasks> log)
{
    /// <param name="work">Gets its own services, without unit limits. Returns the sentence shown at the end.</param>
    public async Task<int> Start(string kind, string title, int? userId, Func<IServiceProvider, Progress, CancellationToken, Task<string?>> work)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var run = new TaskRun { Kind = kind, Title = title, State = "Running", UserId = userId, StartedAt = DateTimeOffset.UtcNow };
        db.TaskRuns.Add(run);
        await db.SaveChangesAsync();
        _ = Task.Run(() => Run(run.Id, title, userId, work));
        return run.Id;
    }

    private async Task Run(int id, string title, int? userId, Func<IServiceProvider, Progress, CancellationToken, Task<string?>> work)
    {
        var (state, message) = ("Done", (string?)null);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            message = await work(scope.ServiceProvider, new Progress((done, total) => Save(id, "Running", null, done, total)), app.ApplicationStopping);
        }
        catch (Exception e)
        {
            log.LogError(e, "Task {Id} failed", id);
            (state, message) = ("Failed", e is Problem ? e.Message : $"It stopped because of an error: {e.Message}");
        }
        await Save(id, state, message, null, null);
        live.Send(new LiveEvent("task", null, new { id, title, state, message }, userId));

        async Task Save(int run, string s, string? m, int? done, int? total)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<Db>();
            var row = await db.TaskRuns.SingleAsync(t => t.Id == run);
            (row.State, row.Message, row.Done, row.Total) = (s, m is { Length: > 4000 } ? m[..4000] : m, done ?? row.Done, total ?? row.Total);
            if (s != "Running") (row.FinishedAt, row.Done) = (DateTimeOffset.UtcNow, s == "Done" ? row.Total : row.Done);
            await db.SaveChangesAsync();
            if (s == "Running") live.Send(new LiveEvent("task", null, new { id = run, title, state = s, done = row.Done, total = row.Total }, userId));
        }
    }
}
