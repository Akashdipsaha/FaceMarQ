namespace FaceMarq.Setup;

/// <summary>Units, lists, users, roles, settings and the audit trail.</summary>
public sealed class SetupModule : IModule
{
    public string Name => "Setup";

    public void Map(IEndpointRouteBuilder api)
    {
        var setup = api.MapGroup("/setup");
        Lists.Map(setup.MapGroup("/lists"));
    }
}
