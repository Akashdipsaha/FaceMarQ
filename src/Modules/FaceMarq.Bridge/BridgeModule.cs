using FaceMarq.Bridge.Api;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FaceMarq.Bridge;

/// <summary>Brings a company's data over from the old system and keeps following it until the switch-over.</summary>
public sealed class BridgeModule : IModule
{
    public string Name => "Bridge";

    public void AddServices(IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton<Gate>();
        services.TryAddSingleton<OpenOld>(_ => login => new OldDatabase(login));
        services.AddScoped<Bridge>();
        services.AddSingleton<Follower>();
        services.AddHostedService(s => s.GetRequiredService<Follower>());
    }

    public void Map(IEndpointRouteBuilder api)
    {
        var bridge = api.MapGroup("/bridge");
        // the import touches every unit, so whoever runs it has to be responsible for all of them
        bridge.AddEndpointFilter(async (context, next) =>
        {
            var (me, db) = (context.HttpContext.RequestServices.GetRequiredService<Me>(), context.HttpContext.RequestServices.GetRequiredService<Db>());
            if (me.Units is { } mine && await db.Units.IgnoreQueryFilters().AnyAsync(u => !mine.Contains(u.Id))) throw new Problem("Only someone who may see every unit can work with the old system's data.", status: 403);
            return await next(context);
        });

        bridge.MapGet("/state", (Bridge b) => b.State()).Needs(Permissions.SetupSystem);
        bridge.MapPost("/connection", (CopyConnect x, Bridge b, CancellationToken cancel) => b.Test(x, cancel)).Needs(Permissions.SetupSystem);
        bridge.MapDelete("/connection", (Bridge b) => b.Forget()).Needs(Permissions.SetupSystem);
        bridge.MapPost("/import", async (CopyChoices x, Bridge b, Me me) =>
        {
            // the old accounts bring administrators with them
            if (x.Users && !me.IsAdmin) throw new Problem("Only administrators can bring over accounts.", "users", 403);
            await b.Start(x, me.UserId);
            return Results.NoContent();
        }).Needs(Permissions.SetupSystem);
        bridge.MapPost("/import/stop", (Bridge b) => { b.Stop(); return Results.NoContent(); }).Needs(Permissions.SetupSystem);
        bridge.MapPut("/follow", async (FollowChange x, Bridge b) => { await b.Follow(x.On, x.Minutes); return Results.NoContent(); }).Needs(Permissions.SetupSystem);
        bridge.MapPost("/follow/now", async (Follower follower, Bridge b, CancellationToken cancel) =>
        {
            if ((await b.State()).Follow is not { On: true }) throw new Problem("Following is switched off.", status: 409);
            if (!await follower.Round(cancel, TimeSpan.FromSeconds(45))) throw new Problem("FaceMarQ is reading from the old system at this moment. Try again when it has finished.", status: 409);
            return (await b.State()).Follow;
        }).Needs(Permissions.SetupSystem);
    }
}
