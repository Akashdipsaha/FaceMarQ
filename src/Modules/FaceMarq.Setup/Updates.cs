using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using FaceMarq.Setup.Api;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace FaceMarq.Setup;

/// <summary>
/// Brings in a new version when an administrator asks for it. The checks on GitHub publish every version that passes. This class puts it into the
/// folder app of the data, and deploy/docker/run.sh starts it from there, or goes back to the one before when it does not start.
/// </summary>
public sealed partial class Updates(IServiceScopeFactory scopes, IConfiguration config, IHostApplicationLifetime app, ILogger<Updates> log) : BackgroundService
{
    private const string ImageVersion = "/app/version";
    private const string Package = "FaceMarQ-linux-x64.tar.gz";
    private static readonly HttpClient Web = new() { Timeout = Timeout.InfiniteTimeSpan, DefaultRequestHeaders = { { "User-Agent", "FaceMarQ" } } };
    private readonly string _folder = Path.Combine(Files.Folder(config), "app");
    private readonly SemaphoreSlim _asking = new(1);
    private UpdateManifest? _latest;
    private DateTimeOffset? _checkedAt;
    private string? _checkError, _error;
    private UpdateStep _step;
    private int _percent, _busy;

    /// <summary>Where versions are published. Empty where FaceMarQ cannot replace itself, such as on Windows without Docker.</summary>
    private string Source => RuntimeInformation.OSArchitecture == Architecture.X64 ? config["Updates"]?.TrimEnd('/') ?? "" : "";

    /// <summary>The number of this version, and the day it was made.</summary>
    public static string Full { get; } = (Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "").Split('+')[0];
    // the file lies beside the program in packages for Docker
    public static string Current { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "version")) ? File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "version")).Trim() : Full.Split(' ')[0];

    [GeneratedRegex(@"^[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,9}\z")] private static partial Regex Number { get; }
    [GeneratedRegex(@"^[a-z0-9_]+\z")] private static partial Regex PlainName { get; }
    /// <summary>Anything that is not a plain number counts as old, so that it is never offered.</summary>
    public static bool Newer(string? a, string b) => a is not null && Number.IsMatch(a) && (!Number.IsMatch(b) || Version.Parse(a) > Version.Parse(b));

    public UpdateState State()
    {
        var latest = Newer(_latest?.Version, Current) ? _latest : null;
        return new(Source != "", Current, latest?.Version, [.. latest?.News.Where(n => Newer(n.Version, Current)).Select(n => n.Text) ?? []], latest?.Size ?? 0, _checkedAt, _checkError, _step, _percent, _error,
            _step == UpdateStep.None ? Named("failed") : null, Before()?.Version, Named("left"));
    }

    /// <summary>What one of the small files in the folder says, see run.sh.</summary>
    private string? Named(string file)
    {
        try { return File.ReadAllText(Path.Combine(_folder, file)).Trim(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// What would run after going back: the version before, or the one of the image. Decided the same way as in run.sh, which starts it.
    /// Null while this version is still on trial, and when it is the one of the image itself.
    /// </summary>
    private (string Version, bool FromImage)? Before()
    {
        if (Source == "" || AppContext.BaseDirectory.TrimEnd('/') != Path.Combine(_folder, Current) || Named("current") != Current || File.Exists(Path.Combine(_folder, "trying"))) return null;
        string image;
        try { image = File.ReadAllText(ImageVersion).Trim(); }
        catch (IOException) { return null; }
        return Named("previous") is { } p && p != Current && Newer(p, image) && File.Exists(Path.Combine(_folder, p, "FaceMarq.Server")) ? (p, false) : Number.IsMatch(image) ? (image, true) : null;
    }

    /// <summary>Starts the version before again. The data stays as it is: new versions only ever add to the database.</summary>
    public async Task GoBack(string version, Db db)
    {
        if (Before() is not { } to || to.Version != version) throw new Problem("There is no such version to go back to. Load the page again.", status: 409);
        await NothingRuns(db);
        if (Interlocked.Exchange(ref _busy, 1) == 1) throw new Problem("An update is running already.", status: 409);
        try
        {
            db.Audit("WentBack", "Program", $"FaceMarQ {version}", null, new { Version = new[] { Current, version } });
            await db.SaveChangesAsync();
            await File.WriteAllTextAsync(Path.Combine(_folder, "left"), Current);
            File.Delete(Path.Combine(_folder, "next"));
            File.Delete(Path.Combine(_folder, "failed"));
            if (to.FromImage) { File.Delete(Path.Combine(_folder, "previous")); File.Delete(Path.Combine(_folder, "current")); }
            else File.Move(Path.Combine(_folder, "previous"), Path.Combine(_folder, "current"), true);
        }
        catch { _busy = 0; throw; }
        (_error, _step) = (null, UpdateStep.GoBack);
        log.LogInformation("Going back from version {Current} to {Version}", Current, version);
        // the page asks every second; let it see that the restart comes now. Docker starts the program again
        _ = Task.Run(async () => { await Task.Delay(1500, CancellationToken.None); app.StopApplication(); });
    }

    public async Task Check(CancellationToken stop)
    {
        if (Source == "") return;
        await _asking.WaitAsync(stop);
        try
        {
            // a second person asking at the same time gets the answer of the first
            if (_checkError is null && _checkedAt > DateTimeOffset.UtcNow.AddSeconds(-10)) return;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            var m = await Web.GetFromJsonAsync<UpdateManifest>($"{Source}/latest/download/version.json", limit.Token);
            if (m is null || !Number.IsMatch(m.Version) || m.Sha256.Length != 64 || m.Size is <= 0 or > 1_000_000_000) throw new InvalidDataException("The answer is not a version.");
            (_latest, _checkError) = (m, null);
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            log.LogWarning("New versions cannot be looked up: {Error}", e.Message);
            _checkError = "GitHub cannot be reached. This server needs internet access to look for new versions.";
        }
        finally
        {
            _checkedAt = DateTimeOffset.UtcNow;
            _asking.Release();
        }
    }

    public async Task Install(string version, Db db)
    {
        if (Source == "") throw new Problem("This installation cannot update itself.", status: 409);
        if (_latest is not { } m || m.Version != version || !Newer(version, Current)) throw new Problem("This version is no longer the newest. Look again and choose the one that is offered.", status: 409);
        await NothingRuns(db);
        if (Interlocked.Exchange(ref _busy, 1) == 1) throw new Problem("The update is running already.", status: 409);
        try
        {
            db.Audit("Updated", "Program", $"FaceMarQ {version}", null, new { Version = new[] { Current, version } });
            await db.SaveChangesAsync();
        }
        catch { _busy = 0; throw; }
        (_error, _percent, _step) = (null, 0, UpdateStep.Download);
        _ = Task.Run(async () =>
        {
            try { await Bring(m, app.ApplicationStopping); }
            catch (Exception e)
            {
                log.LogError(e, "The update to {Version} did not work", version);
                _error = e is Problem ? e.Message : $"The update did not work, and nothing was changed: {e.Message}";
                (_step, _busy) = (UpdateStep.None, 0);
            }
        });
    }

    private static async Task NothingRuns(Db db)
    {
        if (await db.TaskRuns.AnyAsync(t => t.State == "Running")) throw new Problem("Some work is still running, for example an import. Wait until it has finished, then try again.", status: 409);
    }

    private async Task Bring(UpdateManifest m, CancellationToken stop)
    {
        Directory.CreateDirectory(_folder);
        var (file, target, half) = (Path.Combine(_folder, "download"), Path.Combine(_folder, m.Version), Path.Combine(_folder, m.Version + ".part"));
        // the package, unpacked, and the copy of the database
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        var database = (await db.Database.SqlQueryRaw<long>("select pg_database_size(current_database()) as \"Value\"").ToListAsync(stop))[0];
        if (new DriveInfo(_folder).AvailableFreeSpace < m.Size * 5 + database + 500_000_000) throw new Problem("There is too little free space on the disk of the server for an update.");
        try
        {
            using (var answer = await Web.GetAsync($"{Source}/download/v{m.Version}/{Package}", HttpCompletionOption.ResponseHeadersRead, stop))
            {
                answer.EnsureSuccessStatusCode();
                await using var from = await answer.Content.ReadAsStreamAsync(stop);
                await using var to = File.Create(file);
                var part = new byte[1 << 17];
                long done = 0;
                while (true)
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    limit.CancelAfter(TimeSpan.FromMinutes(1));
                    int n;
                    try { n = await from.ReadAsync(part, limit.Token); }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new Problem("The download stopped halfway. Nothing was changed. Please try again."); }
                    if (n == 0) break;
                    if ((done += n) > m.Size) throw new Problem("The download is not what was published. Nothing was changed.");
                    await to.WriteAsync(part.AsMemory(0, n), stop);
                    _percent = (int)(done * 100 / m.Size);
                }
            }
            _step = UpdateStep.Unpack;
            await using (var packed = File.OpenRead(file))
            {
                if (!Convert.ToHexString(await SHA256.HashDataAsync(packed, stop)).Equals(m.Sha256, StringComparison.OrdinalIgnoreCase)) throw new Problem("The download arrived damaged. Nothing was changed. Please try again.");
                packed.Position = 0;
                Remove(half);
                Remove(target);
                Directory.CreateDirectory(half);
                await using var plain = new GZipStream(packed, CompressionMode.Decompress);
                await TarFile.ExtractToDirectoryAsync(plain, half, overwriteFiles: false, stop);
            }
            if (!File.Exists(Path.Combine(half, "FaceMarq.Server")) || (await File.ReadAllTextAsync(Path.Combine(half, "version"), stop)).Trim() != m.Version) throw new Problem("The download is not what was published. Nothing was changed.");
            Directory.Move(half, target);

            _step = UpdateStep.Save;
            await SaveDatabase(db, stop);
            // somebody may have started something meanwhile
            await NothingRuns(db);
        }
        catch { Remove(half); throw; }
        finally { File.Delete(file); }

        _step = UpdateStep.Restart;
        File.Delete(Path.Combine(_folder, "failed"));
        File.Delete(Path.Combine(_folder, "left"));
        await File.WriteAllTextAsync(Path.Combine(_folder, "next.new"), m.Version, CancellationToken.None);
        File.Move(Path.Combine(_folder, "next.new"), Path.Combine(_folder, "next"), true);
        // the page asks every second how far it is; let it see that the restart comes now
        await Task.Delay(1500, CancellationToken.None);
        app.StopApplication();
    }

    /// <summary>The database container writes the copy itself, because only it has pg_dump of the right version.</summary>
    private async Task SaveDatabase(Db db, CancellationToken stop)
    {
        var c = new NpgsqlConnectionStringBuilder(config.GetConnectionString("Default"));
        if (c.Username is not { } user || c.Database is not { } name || !PlainName.IsMatch(user) || !PlainName.IsMatch(name)) throw new Problem("The database could not be saved first, so nothing was changed.");
        const string To = "/var/lib/postgresql/before-update.dump";
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(30));
        try
        {
#pragma warning disable EF1002 // both names are plain letters, see above
            await db.Database.ExecuteSqlRawAsync($"copy (select 1) to program 'cat >/dev/null; pg_dump -U {user} -Fc -f {To}.new {name} && mv {To}.new {To}'", stop);
#pragma warning restore EF1002
        }
        catch (PostgresException e)
        {
            log.LogError(e, "The database could not be saved before the update");
            throw new Problem("The database could not be saved first, so nothing was changed. The log of the server says why.");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var started = new TaskCompletionSource();
        await using (app.ApplicationStarted.Register(started.SetResult)) await started.Task.WaitAsync(stop);
        // on trial: works when it is still there a little later. Until this is written down, run.sh takes it for one that hangs
        do await Task.Delay(TimeSpan.FromSeconds(15), stop);
        while (!await Keep(stop));
        if (Source == "") return;
        while (!stop.IsCancellationRequested)
        {
            await Check(stop);
            await Task.Delay(TimeSpan.FromHours(3), stop);
        }
    }

    /// <summary>Says that this version works and clears away older ones, except the one before. False: try again.</summary>
    private async Task<bool> Keep(CancellationToken stop)
    {
        try
        {
            await using (var scope = scopes.CreateAsyncScope()) await scope.ServiceProvider.GetRequiredService<Db>().Users.AnyAsync(stop);
            if (!Directory.Exists(_folder)) return true;
            var (trying, current, previous) = (Path.Combine(_folder, "trying"), Path.Combine(_folder, "current"), Path.Combine(_folder, "previous"));
            if (Named("trying") is { } me && AppContext.BaseDirectory.TrimEnd('/') == Path.Combine(_folder, me))
            {
                if (File.Exists(current)) File.Copy(current, previous, true);
                File.Move(trying, current, true);
            }
            string?[] keep = [Named("current"), Named("previous")];
            foreach (var old in Directory.GetDirectories(_folder)) if (!keep.Contains(Path.GetFileName(old)) && _busy == 0) Remove(old);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "The version could not be kept yet");
            return false;
        }
    }

    private static void Remove(string folder) { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    internal static void Map(RouteGroupBuilder api)
    {
        api.MapGet("", (Updates updates) => updates.State()).Needs(Permissions.SetupSystem);
        api.MapPost("/check", async (Updates updates, CancellationToken stop) => { await updates.Check(stop); return updates.State(); }).Needs(Permissions.SetupSystem);
        // new program code for everybody: administrators only, whatever a role allows
        api.MapPost("/install", async (UpdateInput input, Updates updates, Me me, Db db) =>
        {
            if (!me.IsAdmin) throw new Problem("Only administrators can update FaceMarQ.", status: 403);
            await updates.Install(input.Version, db);
            return updates.State();
        }).Needs(Permissions.SetupSystem);
        api.MapPost("/go-back", async (UpdateInput input, Updates updates, Me me, Db db) =>
        {
            if (!me.IsAdmin) throw new Problem("Only administrators can change the version of FaceMarQ.", status: 403);
            await updates.GoBack(input.Version, db);
            return updates.State();
        }).Needs(Permissions.SetupSystem);
    }

    private sealed record UpdateManifest(string Version, long Size, string Sha256, IReadOnlyList<UpdateNews> News);
    private sealed record UpdateNews(string Version, string Text);
}
