using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace FaceMarq.Terminals.Link;

/// <summary>Listens for terminals: punches and jobs over TCP, signs of life over UDP.</summary>
public sealed partial class LinkService(LinkDesk desk, LinkSettings options, Settings settings, ILogger<LinkService> log) : BackgroundService
{
    private const int MostConnections = 400, MostPerAddress = 24;
    /// <summary>Before a terminal has said who it is, and afterwards. Reading punches again with pictures makes long answers.</summary>
    private const int StrangerLimit = 2 * 1024 * 1024, KnownLimit = 24 * 1024 * 1024;
    private static readonly TimeSpan WholeMessage = TimeSpan.FromMinutes(3), Sending = TimeSpan.FromSeconds(20);
    private readonly ConcurrentDictionary<string, int> _open = [];
    private int _count;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await desk.Begin();
        await Task.WhenAll(Keep(Listen, "TCP", options.Port, stop), Keep(Hear, "UDP", options.UdpPort, stop));
    }

    /// <summary>A port that is still taken by the last run, or a network card that went away, is tried again.</summary>
    private async Task Keep(Func<CancellationToken, Task> work, string what, int port, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { await work(stop); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) { log.LogError(e, "The terminal link cannot use {What} port {Port}. It tries again in 10 seconds.", what, port); }
            try { await Task.Delay(TimeSpan.FromSeconds(10), stop); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task Listen(CancellationToken stop)
    {
        using var listener = new TcpListener(IPAddress.Any, options.Port);
        listener.Start(200);
        log.LogInformation("Terminals can connect on TCP port {Port}", options.Port);
        while (true)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(stop); }
            catch (SocketException) { continue; }
            var address = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
            var here = _open.AddOrUpdate(address, 1, (_, n) => n + 1);
            if (Interlocked.Increment(ref _count) > MostConnections || here > MostPerAddress) { Leave(address); client.Dispose(); continue; }
            _ = Task.Run(async () =>
            {
                try { await Serve(client, address, stop); }
                catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException) { }
                catch (WireException e) { log.LogInformation("{Address} was hung up on: {Why}", address, e.Message); }
                catch (Exception e) { log.LogError(e, "The connection from {Address} failed. The terminal will try again.", address); }
                finally { Leave(address); client.Dispose(); }
            }, CancellationToken.None);
        }
    }

    private void Leave(string address)
    {
        Interlocked.Decrement(ref _count);
        if (_open.AddOrUpdate(address, 0, (_, n) => n - 1) <= 0) _open.TryRemove(new(address, 0));
    }

    private async Task Serve(TcpClient client, string address, CancellationToken stop)
    {
        client.NoDelay = true;
        var stream = client.GetStream();
        var reader = new MessageReader(options.Key) { Limit = StrangerLimit };
        var session = new LinkSession(desk, address, settings.Int("faces.keepPhotos") > 0);
        var chunk = ArrayPool<byte>.Shared.Rent(32 * 1024);
        var why = "The connection was lost before the terminal answered.";
        DateTime? begun = null;
        try
        {
            while (true)
            {
                // a peer that sends one byte now and then must not hold the connection for ever
                var wait = begun is { } t ? t + WholeMessage - DateTime.UtcNow : session.Patience;
                if (wait <= TimeSpan.Zero) { why = "The answer took too long."; return; }
                int got;
                using (var timer = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    timer.CancelAfter(wait);
                    try { got = await stream.ReadAsync(chunk, timer.Token); }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested) { why = "The terminal did not answer in time."; return; }
                }
                if (got == 0) return;
                foreach (var message in reader.Feed(chunk.AsSpan(0, got)))
                {
                    var reply = await session.Handle(LinkMessage.Read(message));
                    if (session.Known) reader.Limit = KnownLimit;
                    if (reply.Text is { } text)
                    {
                        using var timer = CancellationTokenSource.CreateLinkedTokenSource(stop);
                        timer.CancelAfter(Sending);
                        await stream.WriteAsync(Cipher.Apply(Charsets.Gbk.GetBytes(text), options.Key), timer.Token);
                    }
                    if (reply.Close) return;
                }
                begun = reader.Pending ? begun ?? DateTime.UtcNow : null;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
            if (session.Open is not null) await session.Lost(stop.IsCancellationRequested ? "The server was stopped." : why);
        }
    }

    private async Task Hear(CancellationToken stop)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, options.UdpPort));
        while (true)
        {
            UdpReceiveResult got;
            try { got = await udp.ReceiveAsync(stop); }
            catch (SocketException) { continue; } // Windows reports a peer that went away here
            try
            {
                if (got.Buffer.Length is 0 or > 4096) continue;
                var serial = SerialIn(got.Buffer) ?? SerialIn(Cipher.Apply(got.Buffer, options.Key));
                // a terminal with work waiting is asked to call in now instead of at its next turn
                if (await desk.Alive(serial, got.RemoteEndPoint.Address.ToString())) await udp.SendAsync(Cipher.Apply("PostRequest()"u8, options.Key), got.RemoteEndPoint, stop);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "A sign of life from {Address} could not be handled", got.RemoteEndPoint.Address); }
        }
    }

    /// <summary>The exact text of the heartbeat differs between models, so the serial is looked for in it.</summary>
    public static string? SerialIn(byte[] datagram)
    {
        var text = System.Text.Encoding.Latin1.GetString(datagram);
        var hit = Named().Match(text);
        return hit.Success ? hit.Groups[1].Value : Bare().Match(text) is { Success: true } bare ? bare.Value : null;
    }

    [GeneratedRegex("""\b(?:sn|SN|dev_id)"?\s*[=:]\s*"?([A-Za-z0-9_-]{4,60})""")] private static partial Regex Named();
    [GeneratedRegex(@"(?<!\d)\d{16}(?!\d)")] private static partial Regex Bare();
}
