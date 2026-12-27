namespace FaceMarq.Platform;

/// <summary>The company's wall clock. Punches and days use local time; moments are stored in UTC.</summary>
public sealed class Clock(TimeProvider time)
{
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
    public DateTimeOffset Utc => time.GetUtcNow();
    public DateTime Now => ToLocal(Utc);
    public DateOnly Today => DateOnly.FromDateTime(Now);
    public DateTime ToLocal(DateTimeOffset moment) => DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(moment, Zone).DateTime, DateTimeKind.Unspecified);
    public DateTimeOffset ToUtc(DateTime local) => new(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone), TimeSpan.Zero);
}
