namespace FaceMarq.Today;

/// <summary>The start page, the live wall and the list of people who are inside.</summary>
public sealed class TodayModule : IModule
{
    public string Name => "Today";

    public void AddServices(IServiceCollection services, IConfiguration config) => services.AddScoped<Board>();

    public void Map(IEndpointRouteBuilder api)
    {
        var today = api.MapGroup("/today");
        Days.Map(today);
        Present.Map(today);
        Notes.Map(today);
    }
}
