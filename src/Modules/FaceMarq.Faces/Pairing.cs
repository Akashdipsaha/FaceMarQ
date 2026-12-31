using System.Security.Cryptography;

namespace FaceMarq.Faces;

/// <summary>
/// One-time codes that turn a browser into a terminal. They live in memory for a quarter of an hour; after a restart of the
/// server a new one is made with one press.
/// </summary>
internal sealed class Pairing(TimeProvider time)
{
    public static readonly TimeSpan Valid = TimeSpan.FromMinutes(15);
    private readonly Dictionary<string, (int Terminal, DateTimeOffset Until)> _codes = [];
    private readonly Lock _gate = new();

    /// <summary>A new code for this terminal. An earlier one stops working.</summary>
    public (string Code, DateTimeOffset Until) Make(int terminal)
    {
        lock (_gate)
        {
            Drop(terminal);
            string code;
            do code = RandomNumberGenerator.GetInt32(100_000_000).ToString("D8"); while (_codes.ContainsKey(code));
            var until = time.GetUtcNow() + Valid;
            _codes[code] = (terminal, until);
            return (code, until);
        }
    }

    /// <summary>The terminal this code belongs to. The code is used up.</summary>
    public int? Take(string? code)
    {
        var digits = new string([.. (code ?? "").Where(char.IsAsciiDigit)]);
        lock (_gate) return _codes.Remove(digits, out var c) && c.Until > time.GetUtcNow() ? c.Terminal : null;
    }

    public void Drop(int terminal)
    {
        lock (_gate) foreach (var old in _codes.Where(c => c.Value.Terminal == terminal || c.Value.Until < time.GetUtcNow()).Select(c => c.Key).ToList()) _codes.Remove(old);
    }
}
