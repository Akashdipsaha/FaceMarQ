using System.Collections.Concurrent;
using System.Threading.Channels;

namespace FaceMarq.Platform;

/// <param name="Topic">punch, terminal, alert, job or task.</param>
/// <param name="UnitId">Only sent to users who may see this unit. Null goes to everybody who is signed in, so the data must not tell anything then. Tasks of nobody go to administrators.</param>
public sealed record LiveEvent(string Topic, int? UnitId, object Data, int? UserId = null);

/// <summary>Tells open pages what just happened, so nobody has to press refresh.</summary>
public sealed class Live
{
    private readonly ConcurrentDictionary<Guid, Channel<LiveEvent>> _open = [];

    public void Send(LiveEvent e)
    {
        foreach (var c in _open.Values) c.Writer.TryWrite(e);
    }

    public async IAsyncEnumerable<LiveEvent> Listen([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        var id = Guid.NewGuid();
        // a page that cannot keep up loses the oldest events, never the newest
        var channel = Channel.CreateBounded<LiveEvent>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest });
        _open[id] = channel;
        try { await foreach (var e in channel.Reader.ReadAllAsync(cancel)) yield return e; }
        finally { _open.TryRemove(id, out _); }
    }
}
