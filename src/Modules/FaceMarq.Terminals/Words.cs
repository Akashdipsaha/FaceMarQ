namespace FaceMarq.Terminals;

/// <summary>Contact with a terminal, in words people use.</summary>
public enum TerminalState { Online, Quiet, Offline, Never, Retired }

public static class Words
{
    public static string Count(int n, string one, string? many = null) => n == 1 ? $"1 {one}" : $"{n:N0} {many ?? one + "s"}";

    public static string Span(int seconds) => seconds switch
    {
        < 60 => Count(seconds, "second"),
        < 3600 => Count(seconds / 60, "minute"),
        < 86400 => seconds % 3600 < 60 ? Count(seconds / 3600, "hour") : $"{Count(seconds / 3600, "hour")} {Count(seconds % 3600 / 60, "minute")}",
        _ => Count(seconds / 86400, "day"),
    };
}
