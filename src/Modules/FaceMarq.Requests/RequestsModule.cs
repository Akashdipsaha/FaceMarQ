namespace FaceMarq.Requests;

/// <summary>Leave and other requests: asking, deciding, what a decision does to the days, and the pages employees have for themselves.</summary>
public sealed class RequestsModule : IModule
{
    public string Name => "Requests";

    public void AddServices(IServiceCollection services, IConfiguration config)
    {
        services.AddScoped<LeaveBalances>().AddScoped<RequestDesk>().AddScoped<Effects>().AddScoped<Notices>().AddScoped<RequestReader>();
        services.AddHostedService<RequestClock>();
    }

    public void Map(IEndpointRouteBuilder api)
    {
        var requests = api.MapGroup("/requests");
        Inbox.Map(requests);
        LeavePages.Map(requests.MapGroup("/leave"));
        LeaveSetup.Map(requests.MapGroup("/setup"));
        var me = api.MapGroup("/me");
        MyDays.Map(me);
        MyRequests.Map(me);
        MyPunch.Map(me);
        MyData.Map(me);
    }
}
