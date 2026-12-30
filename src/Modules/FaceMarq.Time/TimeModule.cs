namespace FaceMarq.Time;

/// <summary>Attendance days, corrections, exceptions, roster, shifts, holidays and closing of months.</summary>
public sealed class TimeModule : IModule
{
    public string Name => "Time";

    public void AddServices(IServiceCollection services, IConfiguration config) => services.AddScoped<Corrector>();

    public void Map(IEndpointRouteBuilder api)
    {
        var time = api.MapGroup("/time");
        Register.Map(time);
        PersonDays.Map(time);
        Muster.Map(time);
        CorrectionPoints.Map(time);
        Exceptions.Map(time);
        Roster.Map(time);
        Shifts.Map(time);
        Holidays.Map(time);
        Closing.Map(time);
    }
}
