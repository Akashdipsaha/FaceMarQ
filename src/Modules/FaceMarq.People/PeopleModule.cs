using FaceMarq.People.Api;

namespace FaceMarq.People;

/// <summary>The people of the company: directory, profiles, working rules, units, documents and imports.</summary>
public sealed class PeopleModule : IModule
{
    public string Name => "People";

    public void AddServices(IServiceCollection services, IConfiguration config)
    {
        services.AddScoped<PeopleFinder>().AddScoped<PeopleWork>().AddScoped<TerminalLinks>().AddScoped<Importer>();
        services.AddHostedService<PeopleDaily>();
    }

    public void Map(IEndpointRouteBuilder api)
    {
        var people = api.MapGroup("/people");
        Directory.Map(people);
        Profile.Map(people);
        Actions.Map(people);
        Documents.Map(people);
        Changes.Map(people);
        ImportPages.Map(people);
    }
}
