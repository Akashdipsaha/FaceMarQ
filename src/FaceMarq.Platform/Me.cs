using System.Collections.Frozen;
using FaceMarq.Core.Access;
using FaceMarq.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace FaceMarq.Platform;

/// <summary>The person behind this request.</summary>
public sealed class Me
{
    public int UserId { get; internal set; }
    public string Name { get; internal set; } = "";
    public string DisplayName { get; internal set; } = "";
    public string RoleName { get; internal set; } = "";
    public int? EmployeeId { get; internal set; }
    public bool IsAdmin { get; internal set; }
    public bool MustChangePassword { get; internal set; }
    public FrozenSet<string> Permissions { get; internal set; } = [];
    /// <summary>Null means every unit.</summary>
    public int[]? Units { get; internal set; }
    /// <summary>The units this person really may see, whatever the page is narrowed to. Null means every unit.</summary>
    public int[]? OwnUnits { get; internal set; }
    /// <summary>The unit this request is narrowed to, with those below it. Null when it is not.</summary>
    public int[]? FocusUnits { get; internal set; }
    /// <summary>The name of the unit this request is narrowed to, see <see cref="Platform.Focus"/>.</summary>
    public string? Focus { get; internal set; }
    public string SessionId { get; internal set; } = "";
    public bool SignedIn => UserId != 0;
    public bool Can(string permission) => IsAdmin || Permissions.Contains(permission);
    public bool Sees(int? unitId) => Units is null || unitId is null || Units.Contains(unitId.Value);
    /// <summary>The employee record of the signed-in user, for their own pages.</summary>
    public int OwnEmployee => EmployeeId ?? throw new Problem("Your account is not linked to an employee. Ask your administrator to link it.", status: 409);
}

public static class UnitTree
{
    /// <summary>The unit and everything below it.</summary>
    public static async Task<int[]> Below(Db db, IEnumerable<int> roots)
    {
        var children = (await db.Units.IgnoreQueryFilters().AsNoTracking().Select(u => new { u.Id, u.ParentId }).ToListAsync()).ToLookup(u => u.ParentId, u => u.Id);
        HashSet<int> all = [.. roots];
        Queue<int> todo = new(all);
        while (todo.TryDequeue(out var id))
            foreach (var child in children[id])
                if (all.Add(child)) todo.Enqueue(child);
        return [.. all];
    }
}

/// <summary>Finds out who is asking, limits the database to their units, and refuses what they may not do.</summary>
public sealed class SessionMiddleware(RequestDelegate next)
{
    public const string Cookie = "fm_session";

    public async Task Invoke(HttpContext http, Db db, Me me, Settings settings)
    {
        if (!http.Request.Path.StartsWithSegments("/api")) { await next(http); return; }
        db.VisibleUnits = [];
        http.Response.Headers.CacheControl = "no-store";

        // another website must not be able to act with this person's cookie
        if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method) && http.Request.Headers["Sec-Fetch-Site"].ToString() is not ("" or "same-origin" or "none"))
            throw new Problem("This request came from another website.", status: 403);

        if (http.Request.Cookies[Cookie] is { Length: > 20 } key) await Load(http, db, me, settings, Passwords.HashKey(key));

        var endpoint = http.GetEndpoint();
        var access = endpoint?.Metadata.GetMetadata<Access>();
        if (endpoint is not null && access is not { Open: true })
        {
            if (!me.SignedIn) throw new Problem("Please sign in.", status: 401);
            if (me.MustChangePassword && !http.Request.Path.StartsWithSegments("/api/auth")) throw new Problem("Please choose a new password first.", "password", 403);
            if (access is { AnyOf.Length: > 0 } && !access.AnyOf.Any(me.Can)) throw new Problem("You are not allowed to do this. Ask your administrator if you need it.", status: 403);
        }
        if (me.SignedIn) await Focus.Apply(http, db, me);
        await next(http);
    }

    private static async Task Load(HttpContext http, Db db, Me me, Settings settings, string id)
    {
        var now = DateTimeOffset.UtcNow;
        var s = await db.Sessions.Include(x => x.User!).ThenInclude(u => u.Role).Include(x => x.User!).ThenInclude(u => u.Units).AsSplitQuery().FirstOrDefaultAsync(x => x.Id == id);
        if (s?.User is not { Disabled: false } user || s.ExpiresAt < now || user.ValidUntil < DateOnly.FromDateTime(now.UtcDateTime)) return;
        if (now - s.LastSeen > TimeSpan.FromMinutes(1))
            await db.Sessions.Where(x => x.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LastSeen, now).SetProperty(x => x.ExpiresAt, now.AddMinutes(settings.Int("security.minutes"))));
        (me.UserId, me.Name, me.DisplayName, me.EmployeeId, me.SessionId, me.MustChangePassword) = (user.Id, user.Name, user.DisplayName, user.EmployeeId, id, user.MustChangePassword);
        (me.IsAdmin, me.RoleName) = (user.Role!.IsAdmin, user.Role.Name);
        me.Permissions = user.Role.Permissions.ToFrozenSet();
        me.Units = me.IsAdmin ? null : [.. user.Units.Where(u => !u.WithSubUnits).Select(u => u.UnitId), .. await UnitTree.Below(db, user.Units.Where(u => u.WithSubUnits).Select(u => u.UnitId))];
        me.OwnUnits = me.Units;
        db.VisibleUnits = me.Units;
        db.Actor = new Actor(user.Id, user.DisplayName, http.Connection.RemoteIpAddress?.ToString());
        db.ChangeTracker.Clear();
    }
}

/// <summary>Turns mistakes into a short JSON answer the page can show.</summary>
public sealed class ProblemMiddleware(RequestDelegate next, Microsoft.Extensions.Logging.ILogger<ProblemMiddleware> log)
{
    public async Task Invoke(HttpContext http)
    {
        try { await next(http); }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested) { }
        catch (Exception e) when (!http.Response.HasStarted)
        {
            var (status, message, field) = e switch
            {
                Problem p => (p.Status, p.Message, p.Field),
                BadHttpRequestException b => (b.StatusCode, "Something in this request could not be read.", null),
                DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: "23505" } } => (409, "This already exists.", null),
                DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: "23503" } } => (409, "This is still in use, so it cannot be removed.", null),
                _ => (500, "Something went wrong on the server. It has been written to the log.", (string?)null),
            };
            if (status == 500) Microsoft.Extensions.Logging.LoggerExtensions.LogError(log, e, "{Method} {Path}", http.Request.Method, http.Request.Path);
            http.Response.Clear();
            http.Response.StatusCode = status;
            await http.Response.WriteAsJsonAsync(new { message, field });
        }
    }
}
