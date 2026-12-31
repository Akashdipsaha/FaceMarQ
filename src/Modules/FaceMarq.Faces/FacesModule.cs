namespace FaceMarq.Faces;

/// <summary>Enrolment of faces, and the tablets, phones and PCs that recognise them.</summary>
public sealed class FacesModule : IModule
{
    public string Name => "Faces";

    public void AddServices(IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton<FaceIndex>().AddSingleton<Pairing>().AddSingleton<Attempts>().AddSingleton<KioskWatch>();
        services.AddScoped<KioskDoor>().AddScoped<KioskDesk>();
    }

    public void Map(IEndpointRouteBuilder api)
    {
        var faces = api.MapGroup("/faces");
        Enrolment.Map(faces);
        KioskAdmin.Map(faces.MapGroup("/kiosks"));
        KioskPages.Map(faces.MapGroup("/kiosk"));
    }
}
