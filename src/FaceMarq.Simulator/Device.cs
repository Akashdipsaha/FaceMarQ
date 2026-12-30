using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace FaceMarq.Simulator;

internal sealed class Options
{
    public required string Host { get; init; }
    public int Port { get; init; }
    public int Udp { get; init; }
    public bool Pictures { get; init; }
    public TimeSpan Clock { get; init; }
    public int Lose { get; init; }
    public int Garbage { get; init; }
    public bool Split { get; init; }
    public bool Full { get; init; }
    public int Every { get; init; }
    public int Live { get; init; }
    public required string Password { get; init; }
    public required long[] People { get; init; }
}

internal sealed record SimPunch(long Person, DateTime? At, string Raw);

/// <summary>One terminal: keeps punches until they are acknowledged, sends a heartbeat, asks for work and does it.</summary>
internal sealed class Device(string serial, bool vf, Options o, Random random)
{
    private const string Stamp = "yyyy-MM-dd HH:mm:ss";
    private readonly LinkedList<SimPunch> _memory = [];
    private readonly SortedDictionary<long, (string Name, bool Face, string Data)> _people = [];
    private readonly List<string> _managers = ["9001", "9002"];
    private TimeSpan _clock = o.Clock;
    private bool _called;

    public string Serial => serial;
    public List<SimPunch> Acknowledged { get; } = [];
    public int Waiting { get { lock (_memory) return _memory.Count; } }
    public int Resent { get; private set; }
    public int Breaks { get; private set; }
    public int Jobs { get; private set; }
    private DateTime Now => DateTime.Now + _clock;

    public void Know(long id) => _people[id] = ($"PERSON {id}", true, "");
    public void Punch(long person, DateTime? at) { lock (_memory) _memory.AddLast(new SimPunch(person, at, at?.ToString(Stamp) ?? "24-13-99 xx")); }

    public async Task Run(bool serve, CancellationToken stop)
    {
        var next = DateTime.UtcNow.AddSeconds(o.Live);
        while (!stop.IsCancellationRequested)
        {
            if (serve && o.Live > 0 && DateTime.UtcNow >= next)
            {
                next = DateTime.UtcNow.AddSeconds(o.Live);
                Punch(o.People[random.Next(o.People.Length)], Now);
            }
            try
            {
                if (Waiting > 0) await Session(SendPunches, stop);
                else if (!serve) return;
                if (serve)
                {
                    await Beat(stop);
                    await Session(AskForWork, stop);
                }
            }
            catch (Exception e) when (e is IOException or SocketException or TimeoutException) { Breaks++; }
            catch (OperationCanceledException) { return; }
            try { await Task.Delay(serve && !_called && Waiting == 0 ? o.Every * 1000 : 200, stop); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task Beat(CancellationToken stop)
    {
        using var udp = new UdpClient();
        udp.Connect(o.Host, o.Udp);
        await udp.SendAsync(Scramble(Encoding.ASCII.GetBytes($"HeartBeat(sn=\"{serial}\")")), stop);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
        wait.CancelAfter(400);
        try { _called = Encoding.ASCII.GetString(Scramble((await udp.ReceiveAsync(wait.Token)).Buffer)).StartsWith("PostRequest", StringComparison.Ordinal); }
        catch (Exception e) when (e is OperationCanceledException or SocketException) { stop.ThrowIfCancellationRequested(); _called = false; }
    }

    // ---------------------------------------------------------------- one connection

    private async Task Session(Func<Line, Task> talk, CancellationToken stop)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(o.Host, o.Port, stop);
        client.NoDelay = true;
        var line = new Line(client.GetStream(), this, stop);
        if (random.Next(100) < o.Garbage)
        {
            // noise first: the server must hang up and survive it
            var noise = new byte[random.Next(1, 4000)];
            random.NextBytes(noise);
            await line.Raw(noise);
            throw new IOException("noise");
        }
        await talk(line);
    }

    private async Task SendPunches(Line line)
    {
        if (!vf && await line.Ask($"PostRecord(sn=\"{serial}\")") is not { } welcome) throw new IOException("refused");
        while (true)
        {
            SimPunch? p;
            lock (_memory) p = _memory.First?.Value;
            if (p is null) break;
            var picture = o.Pictures ? Convert.ToBase64String(Picture()) : "";
            // brackets in names are allowed and must not end the message
            var name = $"PERSON ({p.Person})";
            var answer = await line.Ask(vf
                ? JsonSerializer.Serialize(new { COMMAND = "RecogniseResult", PARAM = new { alg_edition = "V0", id = $"{p.Person}", identifyType = 3, job_num = $"{p.Person}", name, pass = 1, score = "0.81", sn = serial, time = p.Raw, capturejpg = picture } })
                : $"Record(time=\"{p.Raw}\" id=\"{p.Person}\" name=\"{name}\" workcode=\"0\" status=\"0\" authority=\"0X11\" card_src=\"from_check\"{(picture.Length > 0 ? $"\r\nphoto=\"{Wrap(picture)}\"" : "")})\r\n");
            if (answer is null || !answer.Contains("success", StringComparison.Ordinal)) throw new IOException("not acknowledged");
            if (random.Next(100) < o.Lose)
            {
                // as if the answer never arrived: the terminal sends the same punch again on a new connection
                Resent++;
                throw new IOException("answer lost");
            }
            lock (_memory) _memory.RemoveFirst();
            Acknowledged.Add(p);
        }
        await line.Say(vf ? "{\"COMMAND\":\"Quit\",\"PARAM\":{}}" : "Quit()");
    }

    private async Task AskForWork(Line line)
    {
        while (await line.Ask(vf ? JsonSerializer.Serialize(new { COMMAND = "GetRequest", PARAM = new { sn = serial } }) : $"GetRequest(sn=\"{serial}\")", vf ? 15000 : 1500, quietIsFine: true) is { } order)
        {
            var (word, get) = Read(order);
            if (word.Length == 0) return; // nothing to do
            await line.Say(Do(word, get, order));
            Jobs++;
        }
    }

    // ---------------------------------------------------------------- doing what it is told

    private string Do(string word, Func<string, string?> get, string order)
    {
        long Id() => long.TryParse(get("id"), out var n) ? n : 0;
        switch (word)
        {
            case "AddNameTable":
                foreach (var (id, name) in Names(order)) _people[id] = _people.TryGetValue(id, out var old) ? (name, old.Face, old.Data) : (name, false, "");
                return Good();
            case "SetEmployee":
                if (o.Full) return Bad("employee overflow");
                _people[Id()] = (get("name")!.Trim(), true, order);
                return Good();
            case "DeleteEmployee" or "DeleteNameTable":
                return _people.Remove(Id()) ? Good() : Bad("unknown id");
            case "GetEmployeeID":
                var known = _people.Where(p => p.Value.Face).Select(p => p.Key).ToList();
                return vf ? Json(new() { ["result"] = "success", ["total"] = known.Count, ["id"] = known.Select(k => $"{k}").ToArray() }) : $"Return(result=\"success\" total=\"{known.Count}\"{string.Concat(known.Select(k => $" id=\"{k}\""))})";
            case "GetEmployee":
                return _people.TryGetValue(Id(), out var p) && p.Face ? Person(Id(), p.Name) : Bad("unknown id");
            case "EnrollEmployee":
                _people[Id()] = (get("name")!.Trim(), true, "");
                return Good();
            case "GetManagerID":
                return vf ? Json(new() { ["result"] = "success", ["total"] = _managers.Count, ["id"] = _managers.ToArray() }) : $"Return(result=\"success\" total=\"{_managers.Count}\"{string.Concat(_managers.Select(k => $" id=\"{k}\""))})";
            case "DeleteManager":
                return _managers.Remove(get("id")!) ? Good() : Bad("unknown id");
            case "SetDeviceInfo":
                _clock = DateTime.ParseExact(get("time")!, Stamp, CultureInfo.InvariantCulture) - DateTime.Now;
                return Good();
            case "GetDeviceInfo":
                var faces = _people.Count(x => x.Value.Face);
                return vf ? Json(new() { ["result"] = "success", ["time"] = Now.ToString(Stamp), ["alg_edition"] = "V5.0", ["real_faceregist"] = faces, ["max_faceregist"] = 3000 })
                    : $"Return(result=\"success\" dev_id=\"{serial}\" time=\"{Now.ToString(Stamp)}\" volume=\"1\" edition=\"2.000.001\" weigen= 0 max_managernum=\"8\" managernum=\"{_managers.Count}\" max_faceregist=\"3000\" real_faceregist=\"{faces}\" max_facerecord=\"200000\" real_facerecord=\"{Acknowledged.Count}\")";
            case "GetRecord":
                var (from, to) = (DateTime.Parse(get("start_time")!, CultureInfo.InvariantCulture), DateTime.Parse(get("end_time")!, CultureInfo.InvariantCulture));
                var all = Acknowledged.Where(x => x.At >= from && x.At <= to).ToList();
                return vf ? Json(new() { ["result"] = "success", ["total"] = all.Count, ["record"] = all.Select(x => new { id = $"{x.Person}", name = $"PERSON {x.Person}", time = x.Raw }).ToArray() })
                    : $"Return(result=\"success\" dev_id=\"{serial}\" total=\"{all.Count}\"{string.Concat(all.Select(x => $"\r\ntime=\"{x.Raw}\" id=\"{x.Person}\" name=\"PERSON {x.Person}\" workcode=\"0\" status=\"0\" card_src=\"from_check\""))}\r\n)";
            default:
                return Bad("unknown command");
        }
    }

    private string Person(long id, string name)
    {
        var picture = Convert.ToBase64String(Picture());
        if (vf) return Json(new() { ["result"] = "success", ["id"] = $"{id}", ["name"] = name, ["capturejpg"] = picture, ["userType"] = "1" });
        // eighteen made-up blocks take the place of a real template
        var blocks = string.Concat(Enumerable.Range(0, 18).Select(i => { var b = new byte[657]; new Random((int)(id * 31 + i)).NextBytes(b); return $"\r\nface_data=\"{Convert.ToBase64String(b)}\""; }));
        return $"Return(result=\"success\" id=\"{id}\" name=\"{name}\" authority=\"0X11\" card_num=\"0Xffffffff\" calid=\"0\" check_type=\"face\" opendoor_type=\"face\" password=\"\" alg_edition=\"3.1\" sn=\"{serial}\"\r\nphoto=\"{Wrap(picture)}\"{blocks})";
    }

    private string Good() => vf ? Json(new() { ["result"] = "success", ["reason"] = "" }) : "Return(result=\"success\")";
    private string Bad(string why) => vf ? Json(new() { ["result"] = "failed", ["reason"] = why }) : $"Return(result=\"failed\" reason=\"{why}\")";
    private static string Json(Dictionary<string, object> param) => JsonSerializer.Serialize(new { COMMAND = "Return", PARAM = param });

    private static (string Word, Func<string, string?> Get) Read(string message)
    {
        if (message[0] == '{')
        {
            var param = JsonDocument.Parse(message).RootElement.GetProperty("PARAM");
            string? Of(string k) => param.TryGetProperty(k, out var v) ? v.ToString() : null;
            return (Of("command") ?? "", Of);
        }
        return (message[..message.IndexOf('(')], k =>
        {
            var at = message.IndexOf($"{k}=\"", StringComparison.Ordinal);
            if (at < 0) return null;
            at += k.Length + 2;
            return message[at..message.IndexOf('"', at)];
        });
    }

    private static IEnumerable<(long, string)> Names(string order)
    {
        if (order[0] == '{') return [.. JsonDocument.Parse(order).RootElement.GetProperty("PARAM").GetProperty("nameTable").EnumerateArray().Select(n => (long.Parse(n.GetProperty("id").GetString()!), n.GetProperty("name").GetString()!.Trim()))];
        var inner = order[(order.IndexOf('(') + 1)..order.LastIndexOf(')')];
        var parts = inner.Split('"');
        return [.. Enumerable.Range(0, parts.Length / 2).Select(i => (long.Parse(parts[i * 2].Trim(' ', '=')), parts[i * 2 + 1].Trim()))];
    }

    private static string Wrap(string base64) => string.Join("\r\n", base64.Chunk(76).Select(c => new string(c)));

    private byte[] Picture() => Portrait.Draw(random);

    private byte[] Scramble(byte[] data)
    {
        if (o.Password.Length == 0) return data;
        for (var i = 0; i < data.Length; i++) data[i] ^= (byte)((i % 8 < o.Password.Length ? o.Password[i % 8] : 0) + (i % 8 == 0 ? 0 : 1 << (i % 8 - 1)));
        return data;
    }

    private sealed class Line(NetworkStream stream, Device device, CancellationToken stop)
    {
        public async Task Raw(byte[] data)
        {
            if (!device.OptionsOf.Split) { await stream.WriteAsync(data, stop); return; }
            for (var i = 0; i < data.Length;)
            {
                var n = Math.Min(data.Length - i, device.Dice(1, 700));
                await stream.WriteAsync(data.AsMemory(i, n), stop);
                i += n;
                if (device.Dice(0, 4) == 0) await Task.Delay(device.Dice(1, 15), stop);
            }
        }
        public Task Say(string text) => Raw(device.Scramble(Encoding.UTF8.GetBytes(text.TrimEnd('\r', '\n'))));

        /// <summary>Sends and waits for one whole answer. Null when the server hung up or stayed silent.</summary>
        public async Task<string?> Ask(string text, int patience = 20000, bool quietIsFine = false)
        {
            await Say(text);
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timer.CancelAfter(patience);
            var buffer = new byte[64 * 1024];
            using var got = new MemoryStream();
            while (true)
            {
                int n;
                try { n = await stream.ReadAsync(buffer, timer.Token); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return quietIsFine ? null : throw new TimeoutException(); }
                if (n == 0) return null;
                got.Write(buffer, 0, n);
                var all = Encoding.UTF8.GetString(device.Scramble(got.ToArray())).Trim();
                if (Whole(all)) return all;
            }
        }

        private static bool Whole(string s)
        {
            if (s.Length == 0) return false;
            if (s[0] == '{') { try { using var _ = JsonDocument.Parse(s); return true; } catch (JsonException) { return false; } }
            return s[^1] == ')' && s.Count(c => c == '"') % 2 == 0;
        }
    }
    private Options OptionsOf => o;
    private int Dice(int from, int to) => random.Next(from, to);
}
