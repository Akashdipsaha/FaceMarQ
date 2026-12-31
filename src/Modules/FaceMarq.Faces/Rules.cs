using System.Buffers.Text;
using System.Numerics;
using System.Runtime.InteropServices;

namespace FaceMarq.Faces;

/// <summary>A face as 128 numbers with length one. The same numbers in the same order as the page makes them.</summary>
internal static class Vectors
{
    /// <summary>Name of the network that made them. Vectors of different networks cannot be compared.</summary>
    public const string Model = "sface-2021dec";
    public const int Length = 128;

    /// <summary>Null when the text is no such vector. Never say what it was: vectors do not belong into messages or logs.</summary>
    public static float[]? Read(string? base64)
    {
        if (base64 is null || base64.Length > 800 || !Base64.IsValid(base64)) return null;
        var bytes = Convert.FromBase64String(base64);
        if (bytes.Length != Length * sizeof(float)) return null;
        var v = MemoryMarshal.Cast<byte, float>(bytes).ToArray();
        var size = Math.Sqrt(v.Sum(x => (double)x * x));
        if (!double.IsFinite(size) || Math.Abs(size - 1) > 0.01) return null;
        return v;
    }

    public static byte[] Bytes(float[] v) => MemoryMarshal.AsBytes(v.AsSpan()).ToArray();
    public static float[] From(byte[] stored) => MemoryMarshal.Cast<byte, float>(stored).ToArray();

    /// <summary>From -1 to 1: how alike two faces are.</summary>
    public static float Alike(float[] a, float[] b)
    {
        var sum = Vector<float>.Zero;
        var i = 0;
        for (; i <= a.Length - Vector<float>.Count; i += Vector<float>.Count) sum += new Vector<float>(a, i) * new Vector<float>(b, i);
        var rest = Vector.Sum(sum);
        for (; i < a.Length; i++) rest += a[i] * b[i];
        return rest;
    }
}

internal sealed record KnownFace(int Id, int EmployeeId, float[] Vector);
internal sealed record Hit(int EmployeeId, float Score);
internal enum Verdict { Same, NotAlikeEnough, SomebodyElseIsCloser }

internal static class Matching
{
    /// <summary>The second-best person must be this much less alike, or two people who look alike could be mixed up.</summary>
    public const float Margin = 0.06f;

    /// <summary>The best picture of each person counts. Best person first.</summary>
    public static IReadOnlyList<Hit> Rank(float[] v, IEnumerable<KnownFace> faces) =>
        [.. faces.GroupBy(f => f.EmployeeId).Select(g => new Hit(g.Key, g.Max(f => Vectors.Alike(v, f.Vector)))).OrderByDescending(h => h.Score)];

    /// <summary>The terminal says who it was. Here the same question is asked again with the faces stored on the server.</summary>
    public static (Verdict Verdict, float Score) Judge(float[] v, int claimed, IEnumerable<KnownFace> faces, float match)
    {
        var ranked = Rank(v, faces);
        var score = ranked.FirstOrDefault(h => h.EmployeeId == claimed)?.Score ?? -1;
        if (score < match) return (Verdict.NotAlikeEnough, score);
        var other = ranked.FirstOrDefault(h => h.EmployeeId != claimed)?.Score ?? -1;
        return (score - other < Margin ? Verdict.SomebodyElseIsCloser : Verdict.Same, score);
    }
}

/// <param name="Doubt">Why somebody should look at the time before it counts.</param>
internal sealed record Moment(DateTimeOffset At, string? Doubt);

internal static class DeviceTime
{
    /// <summary>A clock that is off by less is simply corrected.</summary>
    public static readonly TimeSpan Tolerated = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan Oldest = TimeSpan.FromDays(35);

    /// <summary>
    /// When a punch really happened. The device sends its own time with every message, so the difference to the server's clock is
    /// known and taken off. That only helps if the device's clock was not changed between the punch and the message.
    /// </summary>
    public static Moment Of(DateTimeOffset at, bool sure, DateTimeOffset deviceNow, DateTimeOffset now)
    {
        var off = deviceNow - now;
        var real = at - off;
        // nobody punches in the future; a message may have been on its way for a moment
        if (real > now) return real - now <= Tolerated ? new(now, null) : new(now, "The device gave a time in the future, so the time when it arrived was taken.");
        if (now - real > Oldest) return new(real, $"It arrived {(int)(now - real).TotalDays} days later.");
        return !sure && off.Duration() > Tolerated ? new(real, $"The device's clock was {Span(off.Duration())} {(off > TimeSpan.Zero ? "ahead" : "behind")} and had not been checked. The time was corrected by that.") : new(real, null);
    }

    private static string Span(TimeSpan t) => t.TotalHours >= 48 ? $"{Math.Round(t.TotalDays)} days" : t.TotalMinutes >= 120 ? $"{Math.Round(t.TotalHours)} hours" : $"{(int)Math.Ceiling(t.TotalMinutes)} minutes";
}

/// <summary>Counts attempts, so that codes and PINs cannot be guessed. A restart of the server forgets them, which only helps for a moment.</summary>
internal sealed class Attempts(TimeProvider time)
{
    private readonly Dictionary<string, List<DateTimeOffset>> _tries = [];
    private readonly Lock _gate = new();
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>False when there were too many in the last quarter of an hour. Otherwise this one is counted.</summary>
    public bool Allow(string what, int most)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (_tries.Count > 10_000) foreach (var old in _tries.Where(t => t.Value.All(x => x < now - Window)).Select(t => t.Key).ToList()) _tries.Remove(old);
            var list = _tries.TryGetValue(what, out var l) ? l : _tries[what] = [];
            list.RemoveAll(x => x < now - Window);
            if (list.Count >= most) return false;
            list.Add(now);
            return true;
        }
    }

    public void Forget(string what) { lock (_gate) _tries.Remove(what); }
}
