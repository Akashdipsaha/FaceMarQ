using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("FaceMarq.Tests")]

namespace FaceMarq.Reports;

/// <summary>Reports, the files made of them, reports sent by themselves, and the hand-over to payroll. It only reads attendance and never works it out.</summary>
public sealed class ReportsModule : IModule
{
    public string Name => "Reports";

    public void AddServices(IServiceCollection services, IConfiguration config)
    {
        services.AddScoped<Desk>().AddScoped<Post>().AddSingleton<Shelf>().AddHostedService<Postman>();
    }

    public void Map(IEndpointRouteBuilder api)
    {
        var reports = api.MapGroup("/reports");
        ReportPages.Map(reports);
        SchedulePages.Map(reports.MapGroup("/schedules"));
        Payroll.Map(reports.MapGroup("/payroll"));
    }
}
