namespace FaceMarq.Setup;

/// <summary>Units, lists, users, roles, settings, the audit trail and the state of the system.</summary>
public sealed class SetupModule : IModule
{
    public string Name => "Setup";

    public void AddServices(IServiceCollection services, IConfiguration config) => services.AddScoped<Rights>().AddSingleton<Updates>().AddHostedService(s => s.GetRequiredService<Updates>());

    public void Map(IEndpointRouteBuilder api)
    {
        var setup = api.MapGroup("/setup");
        Lists.Map(setup.MapGroup("/lists"));
        Units.Map(setup.MapGroup("/units"));
        UnitParts.Map(setup);
        Users.Map(setup.MapGroup("/users"));
        Roles.Map(setup.MapGroup("/roles"));
        SettingPages.Map(setup.MapGroup("/settings"));
        AuditTrail.Map(setup.MapGroup("/audit"));
        SystemPages.Map(setup.MapGroup("/system"));
        Updates.Map(setup.MapGroup("/update"));
    }
}
