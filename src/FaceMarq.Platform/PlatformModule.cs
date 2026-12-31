using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using FaceMarq.Core.Access;
using FaceMarq.Data;
using FaceMarq.Platform.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FaceMarq.Platform
{
    /// <summary>Signing in, files, live updates and everything the other modules lean on.</summary>
    public sealed class PlatformModule : IModule
    {
        public string Name => "Platform";
        /// <summary>Needed for the first account when the browser is not on this computer. Printed in the log.</summary>
        private static readonly string SetupCode = RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 10);

        public void AddServices(IServiceCollection services, IConfiguration config)
        {
            services.AddSingleton(TimeProvider.System).AddSingleton<Clock>().AddSingleton<Settings>().AddSingleton<Live>().AddSingleton<Files>().AddSingleton<Tasks>().AddSingleton<Mail>();
            services.AddSingleton<AlertPost>().AddHostedService(s => s.GetRequiredService<AlertPost>());
            services.AddScoped<Me>().AddScoped<DayKeeper>().AddScoped<PunchIntake>().AddScoped<Board>().AddScoped<Alerts>();
            services.AddHostedService<Housekeeping>();
        }

        public void Map(IEndpointRouteBuilder api)
        {
            var auth = api.MapGroup("/auth");
            auth.MapGet("/state", async (Db db, Me me, Settings settings, HttpContext http) =>
            {
                var empty = !me.SignedIn && !await db.Users.AnyAsync();
                if (empty && !Local(http)) http.RequestServices.GetRequiredService<ILogger<PlatformModule>>().LogWarning("Code for setting up the first account: {Code}", SetupCode);
                return new SignInState(me.SignedIn ? await Company.Name(db, settings) : await Company.Greeting(db, settings), settings.Text("company.zone"), empty, empty && !Local(http), me.SignedIn ? await About(db, me) : null);
            }).Open();

            auth.MapPost("/setup", async (SetupInput input, Db db, Settings settings, HttpContext http) =>
            {
                await using var t = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlAsync($"select pg_advisory_xact_lock(7002)");
                if (await db.Users.AnyAsync()) throw new Problem("FaceMarQ is already set up. Please sign in.", status: 409);
                if (!Local(http) && !string.Equals(input.Code?.Trim(), SetupCode, StringComparison.OrdinalIgnoreCase)) throw new Problem("Enter the setup code from the server's log.", "code");
                if (string.IsNullOrWhiteSpace(input.DisplayName)) throw new Problem("Enter your name.", "displayName");
                CheckPassword(settings, input.Password);
                var user = new User { Name = CleanName(input.Name), DisplayName = input.DisplayName.Trim(), PasswordHash = Passwords.Hash(input.Password), RoleId = (await db.Roles.FirstAsync(r => r.IsAdmin)).Id, CreatedAt = DateTimeOffset.UtcNow, LastSignIn = DateTimeOffset.UtcNow };
                db.Users.Add(user);
                // the new administrator is signed in right away
                db.SignIns.Add(new SignIn { Name = user.Name, Succeeded = true, Address = http.Connection.RemoteIpAddress?.ToString(), At = DateTimeOffset.UtcNow });
                await db.SaveChangesAsync();
                await t.CommitAsync();
                await Begin(db, http, user, settings);
                return Results.NoContent();
            }).Open();

            auth.MapPost("/sign-in", async (SignInInput input, Db db, Settings settings, Clock clock, HttpContext http) =>
            {
                var name = (input.Name ?? "").Trim().ToLowerInvariant();
                var address = http.Connection.RemoteIpAddress?.ToString();
                var now = DateTimeOffset.UtcNow;
                var recent = now.AddMinutes(-15);
                if (await db.SignIns.CountAsync(s => s.Address == address && !s.Succeeded && s.At > recent) >= 30) throw new Problem("Too many wrong attempts from this device. Try again in 15 minutes.", status: 429);
                // every try is counted before its password is checked, so many at once do not get more than five
                var open = await db.Users.Where(u => u.Name == name && (u.LockedUntil == null || u.LockedUntil <= now)).ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.LockedUntil, u => u.FailedCount >= 4 ? now.AddMinutes(15) : null).SetProperty(u => u.FailedCount, u => u.FailedCount >= 4 ? 0 : u.FailedCount + 1)) == 1;
                var user = await db.Users.FirstOrDefaultAsync(u => u.Name == name);
                var ok = Passwords.Check(input.Password ?? "", user?.PasswordHash) && open && !user!.Disabled && !(user.ValidUntil < clock.Today);
                db.SignIns.Add(new SignIn { Name = name.Length > 100 ? name[..100] : name, Succeeded = ok, Address = address, At = now });
                if (!ok)
                {
                    await db.SaveChangesAsync();
                    // the same words for every name, so nobody learns which accounts exist
                    throw new Problem("The user name or password is not right. After five wrong passwords an account is locked for 15 minutes.", "password", 401);
                }
                // not with a password that was replaced while it was being checked: the account may have become an administrator's
                await using var t = await db.Database.BeginTransactionAsync();
                if (await db.Users.Where(u => u.Id == user!.Id && u.PasswordHash == user.PasswordHash).ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.FailedCount, 0).SetProperty(u => u.LockedUntil, (DateTimeOffset?)null).SetProperty(u => u.LastSignIn, now)) == 0) throw new Problem("The password was changed just now. Use the new one.", "password", 401);
                await Begin(db, http, user!, settings);
                await t.CommitAsync();
                return Results.NoContent();
            }).Open();

            auth.MapPost("/sign-out", async (Db db, Me me, HttpContext http) =>
            {
                await db.Sessions.Where(s => s.Id == me.SessionId).ExecuteDeleteAsync();
                http.Response.Cookies.Delete(SessionMiddleware.Cookie);
                http.Response.Cookies.Delete(Focus.Cookie);
                return Results.NoContent();
            }).Open();

            auth.MapPost("/password", async (PasswordInput input, Db db, Me me, Settings settings) =>
            {
                var user = await db.Users.SingleAsync(u => u.Id == me.UserId);
                if (!Passwords.Check(input.Current ?? "", user.PasswordHash)) throw new Problem("This is not your current password.", "current");
                CheckPassword(settings, input.New);
                if (input.New == input.Current) throw new Problem("Choose a password you have not used just now.", "new");
                var hash = Passwords.Hash(input.New);
                await using var t = await db.Database.BeginTransactionAsync();
                // an administrator may have given the account another password in the meantime, and that one counts
                if (await db.Users.Where(u => u.Id == user.Id && u.PasswordHash == user.PasswordHash).ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.PasswordHash, hash).SetProperty(u => u.MustChangePassword, false)) == 0) throw new Problem("Your password was changed by an administrator just now. Sign in with the new one.", "current", 409);
                db.Audit("Changed password", "User", user.Name, user.Id);
                await db.SaveChangesAsync();
                await db.Sessions.Where(s => s.UserId == me.UserId && s.Id != me.SessionId).ExecuteDeleteAsync();
                await t.CommitAsync();
                return Results.NoContent();
            }).OwnData();

            // the short lists nearly every page needs for its filters and forms
            api.MapGet("/choices", async (Db db, Me me) =>
            {
                var items = await db.ListItems.AsNoTracking().Where(l => l.ArchivedAt == null).OrderBy(l => l.Name).ToListAsync();
                List<Choice> Kind(ListKind k) => [.. items.Where(i => i.Kind == k).Select(i => new Choice(i.Id, i.Name, i.Code))];
                return new Choices(
                    await db.Units.AsNoTracking().Where(u => u.ArchivedAt == null).OrderBy(u => u.Name).Select(u => new UnitChoice(u.Id, u.Name, u.Code, u.ParentId, u.Type!.Name)).ToListAsync(),
                    Kind(ListKind.Department), Kind(ListKind.Designation), Kind(ListKind.Grade), Kind(ListKind.Batch), Kind(ListKind.Category),
                    await db.Shifts.AsNoTracking().Where(s => s.ArchivedAt == null).OrderBy(s => s.StartsAt).ThenBy(s => s.Code).Select(s => new ShiftChoice(s.Id, s.Code, s.Name, s.StartsAt, s.EndsAt, s.EarlyBefore != null)).ToListAsync(),
                    await db.AutoGroups.AsNoTracking().OrderBy(g => g.Name).Select(g => new Choice(g.Id, g.Name, null)).ToListAsync(),
                    await db.HolidayGroups.AsNoTracking().Where(g => g.ArchivedAt == null).OrderBy(g => g.Name).Select(g => new Choice(g.Id, g.Name, null)).ToListAsync(),
                    await db.LeaveTypes.AsNoTracking().Where(l => l.ArchivedAt == null).OrderBy(l => l.Name).Select(l => new Choice(l.Id, l.Name, l.Code)).ToListAsync());
            }).OwnData();

            // people as you type, for every picker
            api.MapGet("/choices/people", async (string? q, bool? left, Db db) =>
            {
                var like = $"%{(q ?? "").Trim().Replace("%", "").Replace("_", "\\_")}%";
                return await db.Employees.AsNoTracking().Where(e => (left == true || e.State == EmployeeState.Active) && (EF.Functions.ILike(e.Name, like) || EF.Functions.ILike(e.EmpNo, like) || e.DeviceNo.ToString() == (q ?? "").Trim()))
                    .OrderBy(e => e.Name).Take(20).Select(e => new PersonChoice(e.Id, e.Name, e.EmpNo, e.Unit!.Name, e.PhotoId)).ToListAsync();
            }).Needs(Permissions.PeopleView, Permissions.TimeView, Permissions.TerminalsView, Permissions.ReportsView);

            api.MapGet("/files/{id:guid}", async (Guid id, Db db, Me me, Files files, HttpContext http) =>
            {
                var f = await db.StoredFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw Problem.NotFound("file");
                var allowed = f.EmployeeId is { } owner ? owner == me.EmployeeId || (me.Can(Permissions.PeopleView) || me.Can(Permissions.TodayView)) && await db.Employees.AnyAsync(e => e.Id == owner)
                    // the face of somebody unknown belongs to the unit of the terminal, like the punch it came with
                    : (me.Can(Permissions.TimeView) || me.Can(Permissions.TerminalsView)) && await db.PunchIssues.AnyAsync(i => i.PhotoId == id);
                if (!allowed || await files.Read(id) is not { } bytes) throw Problem.NotFound("file");
                http.Response.Headers.CacheControl = "private, max-age=86400, immutable";
                http.Response.Headers["Content-Security-Policy"] = "default-src 'none'";
                return Results.File(bytes, f.ContentType);
            }).OwnData();

            api.MapGet("/live", async (HttpContext http, Me me, Live live, IOptions<JsonOptions> json, IHostApplicationLifetime app) =>
            {
                // these answers never end by themselves and would hold up a restart for half a minute
                using var over = app.ApplicationStopping.Register(http.Abort);
                http.Response.ContentType = "text/event-stream";
                http.Response.Headers["X-Accel-Buffering"] = "no";
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
                var gate = new SemaphoreSlim(1);
                async Task Write(string s) { await gate.WaitAsync(http.RequestAborted); try { await http.Response.WriteAsync(s, http.RequestAborted); await http.Response.Body.FlushAsync(http.RequestAborted); } finally { gate.Release(); } }
                await Write("retry: 3000\n\n");
                var beat = Task.Run(async () => { while (await timer.WaitForNextTickAsync(http.RequestAborted)) await Write(": still here\n\n"); });
                await foreach (var e in live.Listen(http.RequestAborted))
                    if (e.UserId is { } only ? only == me.UserId : me.Sees(e.UnitId) && (e.Topic != "task" || me.IsAdmin) && (e.Topic != "punch" || me.Can(Permissions.TodayView)))
                        await Write($"event: {e.Topic}\ndata: {JsonSerializer.Serialize(e.Data, json.Value.SerializerOptions)}\n\n");
            }).OwnData();

            api.MapGet("/alerts", async (Db db) => await db.Alerts.AsNoTracking().Where(a => a.ResolvedAt == null || a.RaisedAt > DateTimeOffset.UtcNow.AddDays(-2)).OrderBy(a => a.ResolvedAt != null).ThenByDescending(a => a.Id).Take(50)
                .Select(a => new AlertRow(a.Id, a.Severity, a.Title, a.Text, a.Link, a.RaisedAt, a.ResolvedAt, a.SeenAt != null)).ToListAsync()).Needs(Permissions.TodayView, Permissions.TerminalsView);
            api.MapPost("/alerts/seen", async (Db db, Me me) =>
            {
                await db.Alerts.Where(a => a.SeenAt == null).ExecuteUpdateAsync(s => s.SetProperty(a => a.SeenAt, DateTimeOffset.UtcNow).SetProperty(a => a.SeenById, me.UserId));
                return Results.NoContent();
            }).Needs(Permissions.TodayView, Permissions.TerminalsView);

            api.MapGet("/tasks", async (Db db, Me me) => await db.TaskRuns.AsNoTracking().Where(t => t.UserId == me.UserId || me.IsAdmin).OrderByDescending(t => t.Id).Take(20)
                .Select(t => new TaskInfo(t.Id, t.Kind, t.Title, t.State, t.Done, t.Total, t.Message, t.StartedAt, t.FinishedAt)).ToListAsync()).OwnData();
        }

        /// <summary>Asked from this computer and by its own name. A proxy or another website that points here uses a different name.</summary>
        private static bool Local(HttpContext http) => (http.Connection.RemoteIpAddress is not { } address || IPAddress.IsLoopback(address))
            && (http.Request.Host.Host == "localhost" || IPAddress.TryParse(http.Request.Host.Host.Trim('[', ']'), out var named) && IPAddress.IsLoopback(named));

        public static string CleanName(string? name)
        {
            name = (name ?? "").Trim().ToLowerInvariant();
            if (name.Length is < 3 or > 100 || name.Any(char.IsWhiteSpace)) throw new Problem("A user name has at least 3 characters and no spaces.", "name");
            return name;
        }

        public static void CheckPassword(Settings settings, string? password)
        {
            var least = Math.Max(8, settings.Int("security.passwordLength"));
            if ((password ?? "").Length < least) throw new Problem($"Use at least {least} characters.", "password");
            if (password!.Distinct().Count() < 5) throw new Problem("This password is too easy to guess.", "password");
        }

        private static async Task Begin(Db db, HttpContext http, User user, Settings settings)
        {
            var key = Passwords.RandomKey();
            var now = DateTimeOffset.UtcNow;
            db.Sessions.Add(new Session
            {
                Id = Passwords.HashKey(key), UserId = user.Id, CreatedAt = now, LastSeen = now, ExpiresAt = now.AddMinutes(settings.Int("security.minutes")),
                Address = http.Connection.RemoteIpAddress?.ToString(), Browser = http.Request.Headers.UserAgent.ToString() is { Length: > 300 } long300 ? long300[..300] : http.Request.Headers.UserAgent.ToString(),
            });
            await db.SaveChangesAsync();
            // the last person at this computer may have looked at one unit only
            http.Response.Cookies.Delete(Focus.Cookie);
            http.Response.Cookies.Append(SessionMiddleware.Cookie, key, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = http.Request.IsHttps, Path = "/", MaxAge = TimeSpan.FromDays(30) });
        }

        private static async Task<SignedIn> About(Db db, Me me) => new(me.UserId, me.Name, me.DisplayName, me.RoleName, me.IsAdmin, me.MustChangePassword, me.EmployeeId,
            me.EmployeeId is { } e ? await db.Employees.IgnoreQueryFilters().Where(x => x.Id == e).Select(x => x.PhotoId).FirstOrDefaultAsync() : null,
            me.IsAdmin ? [.. Permissions.All.Select(p => p.Key)] : [.. me.Permissions], me.Units is null || me.Units.Length > 0);
    }

    /// <summary>Makes the new day for everybody after midnight and clears what is too old to keep.</summary>
    public sealed class Housekeeping(IServiceScopeFactory scopes, Clock clock, ILogger<Housekeeping> log) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stop)
        {
            DateOnly? done = null;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (done != clock.Today)
                    {
                        await Nightly(stop);
                        done = clock.Today;
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "The nightly work failed and will be tried again"); }
                await Task.Delay(TimeSpan.FromMinutes(1), stop);
            }
        }

        private async Task Nightly(CancellationToken stop)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<Db>();
            var today = clock.Today;
            var last = await db.Days.MaxAsync(d => (DateOnly?)d.Date, stop) ?? today;
            // after an outage every missing day is made, not only today
            var from = last < today.AddDays(-45) ? today.AddDays(-45) : last < today ? last : today.AddDays(-1);
            var people = await db.Employees.Where(e => e.State == EmployeeState.Active || e.LeftOn >= from).Select(e => e.Id).ToListAsync(stop);
            await scope.ServiceProvider.GetRequiredService<DayKeeper>().Rebuild(people, from, today, null, stop);

            var files = scope.ServiceProvider.GetRequiredService<Files>();
            while (await db.StoredFiles.Where(f => f.DeleteAfter < today).OrderBy(f => f.Id).Take(200).Select(f => f.Id).ToListAsync(stop) is { Count: > 0 } old)
            {
                await db.Punches.Where(p => p.PhotoId != null && old.Contains(p.PhotoId.Value)).ExecuteUpdateAsync(s => s.SetProperty(p => p.PhotoId, (Guid?)null), stop);
                await db.PunchIssues.Where(p => p.PhotoId != null && old.Contains(p.PhotoId.Value)).ExecuteUpdateAsync(s => s.SetProperty(p => p.PhotoId, (Guid?)null), stop);
                await files.Remove(db, old);
            }
            await db.Sessions.Where(s => s.ExpiresAt < clock.Utc).ExecuteDeleteAsync(stop);
            await db.SignIns.Where(s => s.At < clock.Utc.AddYears(-1)).ExecuteDeleteAsync(stop);
            await db.TerminalJobs.Where(j => j.FinishedAt < clock.Utc.AddDays(-90)).ExecuteDeleteAsync(stop);
        }
    }
}

namespace FaceMarq.Platform.Api
{
    /// <summary>A month of one person added up. Every day is in one of the first seven figures.</summary>
    public sealed record DayTotals(decimal Worked, int Single, decimal Absent, int WeeklyOff, int Holiday, decimal Leave, int Duty, int Late, int Early, int WorkMinutes, int OvertimeMinutes, decimal Paid);
    public sealed record SignInState(string Company, string Zone, bool NeedsSetup, bool NeedsCode, SignedIn? Me);
    public sealed record SignedIn(int UserId, string Name, string DisplayName, string Role, bool IsAdmin, bool MustChangePassword, int? EmployeeId, Guid? PhotoId, IReadOnlyList<string> Permissions, bool HasUnits);
    public sealed record SetupInput(string DisplayName, string Name, string Password, string? Code);
    public sealed record SignInInput(string? Name, string? Password);
    public sealed record PasswordInput(string? Current, string New);
    public sealed record Choice(int Id, string Name, string? Code);
    public sealed record UnitChoice(int Id, string Name, string Code, int? ParentId, string Type);
    public sealed record ShiftChoice(int Id, string Code, string Name, int StartsAt, int EndsAt, bool Timed);
    public sealed record PersonChoice(int Id, string Name, string EmpNo, string Unit, Guid? PhotoId);
    public sealed record Choices(IReadOnlyList<UnitChoice> Units, IReadOnlyList<Choice> Departments, IReadOnlyList<Choice> Designations, IReadOnlyList<Choice> Grades, IReadOnlyList<Choice> Batches, IReadOnlyList<Choice> Categories,
        IReadOnlyList<ShiftChoice> Shifts, IReadOnlyList<Choice> AutoGroups, IReadOnlyList<Choice> HolidayGroups, IReadOnlyList<Choice> LeaveTypes);
    public sealed record AlertRow(long Id, FaceMarq.Data.Severity Severity, string Title, string? Text, string? Link, DateTimeOffset RaisedAt, DateTimeOffset? ResolvedAt, bool Seen);
    public sealed record TaskInfo(int Id, string Kind, string Title, string State, int Done, int Total, string? Message, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt);
}
