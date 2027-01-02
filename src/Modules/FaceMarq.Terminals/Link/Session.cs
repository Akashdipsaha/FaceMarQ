namespace FaceMarq.Terminals.Link;

/// <summary>A terminal that is installed here and may talk to us.</summary>
public sealed record Caller(int Id, string Serial, TerminalFamily Family);

/// <summary>A command on its way to a terminal.</summary>
public sealed record Order(long JobId, Step Step);

/// <summary>A punch as the terminal wrote it. Nothing in it can be trusted yet.</summary>
public sealed record RawPunch(string? Number, string? Name, string? Time, string? Photo = null, string? Score = null, bool Recognised = true)
{
    public static RawPunch From(LinkMessage m) => new(m["id"], m["name"], m["time"], m["photo"] ?? m["capturejpg"], m["score"], m["pass"] is not "0");
}

/// <summary>What a session needs from the rest of the product. Tests put a made-up one in its place.</summary>
public interface ILinkDesk
{
    /// <summary>Whether this serial is one of ours. Null: it gets no data and is hung up on.</summary>
    Task<Caller?> Meet(string serial, TerminalFamily family, string address);
    /// <summary>Returns when every punch is stored for good. Throws when that was not possible, and then nothing is acknowledged.</summary>
    Task Store(Caller who, IReadOnlyList<RawPunch> punches);
    /// <summary>Someone was enrolled at the terminal.</summary>
    Task Enrolled(Caller who, LinkMessage person);
    Task<Order?> Next(Caller who);
    Task Answered(Caller who, Order order, LinkMessage reply);
    Task Unanswered(Caller who, Order order, string why);
}

/// <param name="Text">What to send back. Null: say nothing.</param>
/// <param name="Close">Hang up afterwards.</param>
public readonly record struct Reply(string? Text = null, bool Close = false);

/// <summary>The conversation on one connection. Terminals always speak first; one connection can carry punches and jobs in any order.</summary>
public sealed class LinkSession(ILinkDesk desk, string address, bool wantPhotos = true)
{
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(60);
    private string? _serial;
    private Caller? _who;

    /// <summary>The command the terminal is working on.</summary>
    public Order? Open { get; private set; }
    public bool Known => _who is not null;
    /// <summary>What it called itself. For the log, when it is not let in.</summary>
    public string? Serial => _serial;
    /// <summary>How long to wait for the next message.</summary>
    public TimeSpan Patience { get; private set; } = Idle;

    public async Task<Reply> Handle(LinkMessage m)
    {
        if (m.Word == "Quit") return new(Close: true);
        if (m["sn"] is { Length: > 0 } serial && m.Word != "Return") _serial = serial.Trim();
        // punches of the text family do not repeat the serial, so it must have been given before
        if (_serial is null || await desk.Meet(_serial, m.Family, address) is not { } who) return new(Close: true);
        _who = who;

        switch (m.Word)
        {
            case "Wait":
                Patience = TimeSpan.FromSeconds(Math.Clamp(int.TryParse(m["wait_time"], out var s) ? s + 15 : 60, 30, 600));
                return default;
            case "Return":
                if (Open is not { } done) return default;
                (Open, Patience) = (null, Idle);
                await desk.Answered(who, done, m);
                return default;
            case "GetRequest":
                if (Open is not null) await Lost("The device asked for work again without answering.");
                if (await desk.Next(who) is not { } order) return m.Family == TerminalFamily.Vf ? new(Vf.Answer("GetRequest")) : default;
                (Open, Patience) = (order, order.Step.Patience);
                return new(order.Step.Write(m.Family));
            case "PostRecord":
                return new(Fa.Write("Return", ("result", "success"), ("postphoto", wantPhotos ? "true" : "false")));
            case "Record" or "RecogniseResult":
                await desk.Store(who, [RawPunch.From(m)]);
                return Fine(m);
            case "Employee" or "PostEmployee":
                if (m["id"] is { Length: > 0 }) await desk.Enrolled(who, m);
                return Fine(m);
            default:
                // JSON terminals wait for a receipt for everything they announce
                return m.Family == TerminalFamily.Vf ? Fine(m) : default;
        }
    }

    private static Reply Fine(LinkMessage m) => new(m.Family == TerminalFamily.Vf ? Vf.Answer(m.Word) : Fa.Write("Return", ("result", "success")));

    /// <summary>The connection ended or took too long while a command was open.</summary>
    public async Task Lost(string why)
    {
        if (Open is not { } order || _who is null) return;
        (Open, Patience) = (null, Idle);
        await desk.Unanswered(_who, order, why);
    }
}
