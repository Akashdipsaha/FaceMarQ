using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using FaceMarq.Terminals.Api;

namespace FaceMarq.Terminals.Link;

/// <summary>Listens for terminals: punches and jobs over TCP, signs of life over UDP.</summary>
public sealed partial class LinkService(LinkDesk desk, LinkSettings options, Settings settings, CallLog calls, ILogger<LinkService> log) : BackgroundService
{
    // behind Docker or a router all devices come from one address
    private const int MostConnections = 400, MostPerAddress = 200;
    /// <summary>Before a terminal has said who it is, and afterwards. Reading punches again with pictures makes long answers.</summary>
    private const int StrangerLimit = 2 * 1024 * 1024, KnownLimit = 24 * 1024 * 1024;
    private static readonly TimeSpan WholeMessage = TimeSpan.FromMinutes(3), Sending = TimeSpan.FromSeconds(20);
    private readonly ConcurrentDictionary<string, int> _open = [];
    private readonly ConcurrentDictionary<string, DateTime> _told = [];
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
            catch (Exception e) { log.LogError(e, "The device link cannot use {What} port {Port}. It tries again in 10 seconds.", what, port); calls.Port(what, $"FaceMarQ cannot hear devices on {what} port {port}{(e is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse } ? ", because another program on this server uses it" : "")}. It tries again every 10 seconds."); }
            try { await Task.Delay(TimeSpan.FromSeconds(10), stop); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task Listen(CancellationToken stop)
    {
        using var listener = new TcpListener(IPAddress.Any, options.Port);
        listener.Start(200);
        calls.Port("TCP", null);
        log.LogInformation("Devices can connect on TCP port {Port}", options.Port);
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
                catch (WireException e) { calls.Note(CallKind.Unreadable, address); Tell(address, $"was hung up on: {e.Message} Does it have a communication password?"); }
                catch (Exception e) { log.LogError(e, "The connection from {Address} failed. The device will try again.", address); }
                finally { Leave(address); client.Dispose(); }
            }, CancellationToken.None);
        }
    }

    /// <summary>Why somebody who called was not let in, for whoever connects a device. The same only once in a minute.</summary>
    private void Tell(string address, string what)
    {
        var (key, now) = ($"{address} {what}", DateTime.UtcNow);
        if (_told.Count > 500) _told.Clear();
        if (_told.TryGetValue(key, out var last) && now - last < TimeSpan.FromMinutes(1)) return;
        _told[key] = now;
        log.LogInformation("Device at {Address} {What}", address, what);
    }

    /// <summary>Strangers write this, so nothing but plain characters goes into the log.</summary>
    internal static string Plain(ReadOnlySpan<byte> bytes) => string.Concat(System.Text.Encoding.Latin1.GetString(bytes[..Math.Min(bytes.Length, 80)]).Select(c => c is >= ' ' and <= '~' ? c : '.'));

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
        var why = "The connection was lost before the device answered.";
        DateTime? begun = null;
        byte[]? start = null;
        var unreadable = false;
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
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested) { why = "The device did not answer in time."; return; }
                }
                if (got == 0) return;
                start ??= chunk.AsSpan(0, Math.Min(got, 80)).ToArray();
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
        catch (WireException) { unreadable = true; throw; }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
            if (!session.Known && session.Serial is null && !unreadable && !stop.IsCancellationRequested) calls.Note(start is null ? CallKind.Silent : CallKind.NoNumber, address, began: start is null ? null : Plain(start));
            if (!session.Known && !stop.IsCancellationRequested)
                Tell(address, session.Serial is { } serial ? $"with the CPU ID {Plain(System.Text.Encoding.UTF8.GetBytes(serial))} was not let in: it is not installed, or retired, or another device uses the same CPU ID."
                    : start is null ? "opened the command port and said nothing." : $"did not give a CPU ID. It began with: {Plain(start)}");
            if (session.Open is not null) await session.Lost(stop.IsCancellationRequested ? "The server was stopped." : why);
        }
    }

    private async Task Hear(CancellationToken stop)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, options.UdpPort));
        calls.Port("UDP", null);
        while (true)
        {
            UdpReceiveResult got;
            try { got = await udp.ReceiveAsync(stop); }
            catch (SocketException) { continue; } // Windows reports a peer that went away here
            try
            {
                if (got.Buffer.Length is 0 or > 4096) continue;
                var serial = SerialIn(got.Buffer) ?? SerialIn(Cipher.Apply(got.Buffer, options.Key));
                if (serial is null) Tell(got.RemoteEndPoint.Address.ToString(), $"gave a sign of life without a CPU ID: {Plain(got.Buffer)}");
                // a terminal with work waiting is asked to call in now instead of at its next turn
                if (await desk.Alive(serial, got.RemoteEndPoint.Address.ToString(), Plain(got.Buffer))) await udp.SendAsync(Cipher.Apply("PostRequest()"u8, options.Key), got.RemoteEndPoint, stop);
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
