using FaceMarq.Bridge.Api;

namespace FaceMarq.Bridge;

/// <summary>The import from the server's console, for filling a new installation before anybody signs in. Does the same as the page "Import old records".</summary>
public static class ImportCommand
{
    /// <param name="config">Import:Server, Import:Database, Import:User and Import:Password. Environment variables keep the password out of files and lists of programs.</param>
    /// <returns>True when everything was imported.</returns>
    public static async Task<bool> Run(IServiceProvider services, IConfiguration config, CancellationToken cancel = default)
    {
        var from = config.GetSection("Import");
        try
        {
            await using (var scope = services.CreateAsyncScope())
            {
                var bridge = scope.ServiceProvider.GetRequiredService<Bridge>();
                var found = await bridge.Test(new CopyConnect(from["Server"], from["Database"], from["User"], from["Password"], from.GetValue<bool>("CheckCertificate")), cancel);
                Console.WriteLine($"Connected: {found.Units} units, {found.People} people, {found.Punches} punches.");
                await bridge.Start((await bridge.State()).Choices with { Users = false, Photos = false }, null);
            }
            var gate = services.GetRequiredService<Gate>();
            for (string? before = null; gate.Run is { } run; await Task.Delay(500, cancel))
                if (run.Now.Stages.FirstOrDefault(s => s.State == StageState.Running)?.Title is { } now && now != before) Console.WriteLine(before = now);
        }
        catch (Problem p) { Console.WriteLine(p.Message); return false; }

        await using var after = services.CreateAsyncScope();
        var result = (await after.ServiceProvider.GetRequiredService<Bridge>().State()).Result!;
        Console.WriteLine($"{result.State}. {result.Message}");
        foreach (var c in result.Counts) Console.WriteLine($"  {c.Name}: {c.Read} read, {c.Added} added, {c.Changed} changed, {c.Same} the same, {c.Left} left out");
        foreach (var n in result.Notes) Console.WriteLine($"  {(n.Decide ? "To do" : "Note")}: {n.Title} ({n.Total})");
        return result.State == ImportState.Done;
    }
}
