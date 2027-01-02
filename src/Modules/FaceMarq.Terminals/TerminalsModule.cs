using FaceMarq.Terminals.Link;

namespace FaceMarq.Terminals;

/// <summary>Terminals: the link they talk to, who is on them, and the pages about them.</summary>
public sealed class TerminalsModule : IModule
{
    public string Name => "Terminals";

    public void AddServices(IServiceCollection services, IConfiguration config)
    {
        var options = LinkSettings.From(config);
        services.AddSingleton(options).AddSingleton<Bell>().AddSingleton<Facts>().AddSingleton<CallLog>().AddSingleton<LinkDesk>().AddScoped<JobQueue>().AddScoped<Views>();
        if (!options.Enabled) return;
        services.AddHostedService<LinkService>().AddHostedService<Care>();
    }

    public void Map(IEndpointRouteBuilder api)
    {
        var terminals = api.MapGroup("/terminals");
        TerminalPages.Map(terminals);
        PeoplePages.Map(terminals);
        JobPages.Map(terminals);
    }
}
