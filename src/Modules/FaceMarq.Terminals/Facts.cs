namespace FaceMarq.Terminals;

/// <summary>What a terminal last said about itself. Kept as a private setting, because it changes about once a day.</summary>
public sealed record TerminalFacts
{
    /// <summary>First contact with this server. Until then nothing is sent to the terminal.</summary>
    public DateTimeOffset? LinkedAt { get; init; }
    public DateTimeOffset? ReadAt { get; init; }
    /// <summary>Seconds the terminal's clock is ahead (positive) or behind.</summary>
    public int? ClockOffset { get; init; }
    public string? Firmware { get; init; }
    public int? Faces { get; init; }
    public int? FaceLimit { get; init; }
    public int? Records { get; init; }
    public int? RecordLimit { get; init; }
    public int? Managers { get; init; }
    /// <summary>Numbers on the terminal that belong to nobody here.</summary>
    public int? Strangers { get; init; }

    /// <summary>When its list last showed somebody nobody here knew was on it.</summary>
    public DateTimeOffset? FoundAt { get; init; }
    /// <summary>
    /// Everybody known to be on it belonged there. Until then nobody is taken off without a question, however long the answer takes.
    /// Cleared again as soon as its list shows somebody new.
    /// </summary>
    public DateTimeOffset? SettledAt { get; init; }

    public bool Settles(int extras, DateTimeOffset now) => SettledAt is null && extras == 0 && ReadAt is not null && LinkedAt < now - Difference.Settling;

    public bool ClockIsWrong => ClockOffset is > 600 or < -600;
}

/// <summary>The ports set on a terminal, where they are not the server's own. For whoever connects it; the server has to be reachable there as well.</summary>
public sealed record TerminalPorts(int? Port, int? UdpPort)
{
    public static string Key(int terminal) => $"terminals.ports.{terminal}";
}

public sealed class Facts(Settings settings)
{
    private static readonly SemaphoreSlim One = new(1);

    public TerminalFacts Of(int terminal) => settings.Private<TerminalFacts>($"terminals.facts.{terminal}") ?? new();
    public HandPicked Picked(int terminal) => settings.Private<HandPicked>(HandPicked.Key(terminal)) ?? HandPicked.None;

    public Task Change(Db db, int terminal, Func<TerminalFacts, TerminalFacts> change) => Locked(() => settings.Set(db, $"terminals.facts.{terminal}", change(Of(terminal))));

    /// <summary>Notes that these people were put on or taken off by hand, so the automatic care does not undo it.</summary>
    public Task Pick(Db db, int terminal, IReadOnlyCollection<int> kept, IReadOnlyCollection<int> left, IReadOnlyCollection<int> automatic) => Locked(async () =>
    {
        var old = Picked(terminal);
        var next = new HandPicked([.. old.Kept.Except(left).Except(automatic).Union(kept).Order()], [.. old.Left.Except(kept).Except(automatic).Union(left).Order()]);
        if (!next.Kept.SequenceEqual(old.Kept) || !next.Left.SequenceEqual(old.Left)) await settings.Set(db, HandPicked.Key(terminal), next);
    });

    private static async Task Locked(Func<Task> work)
    {
        await One.WaitAsync();
        try { await work(); }
        finally { One.Release(); }
    }
}
