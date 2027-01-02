using FaceMarq.Terminals.Api;

namespace FaceMarq.Terminals.Link;

/// <summary>The newest calls from devices, for the page where somebody connects one. Kept in memory only: what matters later is on the device's own page.</summary>
public sealed class CallLog(Clock clock)
{
    private const int Most = 40;
    private readonly Lock _one = new();
    private readonly Dictionary<(CallKind Kind, string Address, string? Serial), CallRow> _calls = [];
    private readonly Dictionary<string, string> _problems = [];
    private readonly DateTimeOffset _since = clock.Utc;

    /// <param name="name">The device here that has this number.</param>
    /// <param name="began">What it sent instead of a number.</param>
    public void Note(CallKind kind, string address, string? serial = null, string? name = null, string? began = null)
    {
        lock (_one)
        {
            (CallKind Kind, string Address, string? Serial) key = (kind, address, serial);
            _calls[key] = new(kind, address, serial, name, began, clock.Utc, _calls.TryGetValue(key, out var before) ? before.Times + 1 : 1);
            // one line for each caller: what was wrong before is settled once it gets in
            if (serial is not null) foreach (var old in _calls.Keys.Where(k => k != key && k.Serial == serial && (k.Address == address || kind == CallKind.Connected && k.Kind != CallKind.Double)).ToList()) _calls.Remove(old);
            // many connected devices do not push out the one that is refused, and one address does not push out the others
            var alike = _calls.Where(c => c.Key.Kind == CallKind.Connected == (kind == CallKind.Connected)).ToList();
            if (alike.Count > Most) _calls.Remove(alike.GroupBy(c => c.Key.Address).MaxBy(g => g.Count())!.MinBy(c => c.Value.At).Key);
        }
    }

    /// <summary>This number was installed, brought back or retired, so what was said about it does not hold any more.</summary>
    public void Settle(string serial)
    {
        lock (_one) foreach (var old in _calls.Keys.Where(k => k.Serial == serial).ToList()) _calls.Remove(old);
    }

    /// <summary>Whether FaceMarQ can hear at all.</summary>
    public void Port(string what, string? problem)
    {
        lock (_one) if (problem is null) _problems.Remove(what); else _problems[what] = problem;
    }

    public CallsNow Now()
    {
        lock (_one) return new(_since, [.. _problems.Values], [.. _calls.Values.OrderByDescending(c => c.At)]);
    }
}
