using System.Globalization;
using FaceMarq.Simulator;

// Plays Hanvon terminals against a FaceMarq server, for tests without a device. It follows the same description of the
// protocol as the server does, so it proves that the two fit together, not how a real terminal behaves.
if (args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("""
        FaceMarq.Simulator [options]

          --host 127.0.0.1    server
          --port 8000         TCP port for punches and jobs
          --udp 8001          UDP port for the heartbeat
          --family fa         fa, vf or mixed
          --terminals 1       how many terminals
          --serial 9900000000000001   serial number of the first one; the others count up
          --punches 0         punches in all, shared among the terminals
          --people 1001-1040  terminal numbers of the people who punch
          --from 2026-01-31   day of the punches (default: today, all before now)
          --pictures          send a small generated picture with every punch
          --serve             stay online afterwards, send heartbeats and do jobs
          --every 5           seconds between two calls when serving
          --live 0            when serving, seconds between two new punches (0: none)
          --clock 0           minutes the terminal's clock is wrong
          --known 1001-1020   people who are already on the terminal
          --password ""       communication password, 1 to 8 digits

          --lose 0            per cent of acknowledgements that get lost; the punch is sent again
          --garbage 0         per cent of connections that begin with noise
          --split             send in small pieces with breaks in between
          --bad 0             punches with a time that cannot be read
          --name-table-only   refuse faces, as a full terminal does
          --out punches.csv   list of every punch that was acknowledged
          --seed 1            the same seed gives the same punches
        """);
    return 0;
}

string Text(string name, string start) => Array.IndexOf(args, $"--{name}") is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : start;
int Number(string name, int start) => int.Parse(Text(name, start.ToString()), CultureInfo.InvariantCulture);
long[] Range(string s) => s.Length == 0 ? [] : s.Split('-') is [var a, var b] ? [.. Enumerable.Range(0, (int)(long.Parse(b) - long.Parse(a)) + 1).Select(i => long.Parse(a) + i)] : [long.Parse(s)];

var options = new Options
{
    Host = Text("host", "127.0.0.1"), Port = Number("port", 8000), Udp = Number("udp", 8001), Pictures = args.Contains("--pictures"), Clock = TimeSpan.FromMinutes(Number("clock", 0)),
    Lose = Number("lose", 0), Garbage = Number("garbage", 0), Split = args.Contains("--split"), Full = args.Contains("--name-table-only"), Every = Number("every", 5), Live = Number("live", 0), Password = Text("password", ""), People = Range(Text("people", "1001-1040")),
};
var (count, punches, family, seed) = (Number("terminals", 1), Number("punches", 0), Text("family", "fa"), Number("seed", 1));
var first = long.Parse(Text("serial", "9900000000000001"));
var random = new Random(seed);
var now = DateTime.Now;
var day = Text("from", "") is { Length: > 0 } d ? DateTime.Parse(d, CultureInfo.InvariantCulture) : now.Date;
var seconds = day == now.Date ? Math.Max(60, (int)now.TimeOfDay.TotalSeconds - 60) : 86_000;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
List<Device> devices = [];
for (var i = 0; i < count; i++)
{
    var vf = family == "vf" || family == "mixed" && i % 2 == 1;
    var device = new Device($"{first + i:D16}", vf, options, new Random(seed * 1000 + i));
    foreach (var id in Range(Text("known", ""))) device.Know(id);
    HashSet<(long, int)> used = [];
    var share = punches / count + (i < punches % count ? 1 : 0);
    while (used.Count < share)
    {
        // nobody can stand in front of the same terminal twice in one second
        var one = (options.People[random.Next(options.People.Length)], random.Next(seconds));
        if (used.Add(one)) device.Punch(one.Item1, day.AddSeconds(one.Item2));
    }
    for (var b = 0; b < Number("bad", 0); b++) device.Punch(options.People[0], null);
    devices.Add(device);
}

var began = DateTime.UtcNow;
using var report = new Timer(_ => Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {devices.Sum(x => x.Acknowledged.Count)} of {devices.Sum(x => x.Acknowledged.Count + x.Waiting)} acknowledged, {devices.Sum(x => x.Resent)} sent again, {devices.Sum(x => x.Breaks)} connections broken, {devices.Sum(x => x.Jobs)} commands done"), null, 5000, 5000);
await Task.WhenAll(devices.Select(x => x.Run(args.Contains("--serve"), stop.Token)));
Console.WriteLine($"Finished in {(DateTime.UtcNow - began).TotalSeconds:0.0} s: {devices.Sum(x => x.Acknowledged.Count)} acknowledged, {devices.Sum(x => x.Waiting)} not, {devices.Sum(x => x.Resent)} sent again, {devices.Sum(x => x.Breaks)} connections broken.");
if (Text("out", "") is { Length: > 0 } file) File.WriteAllLines(file, devices.SelectMany(x => x.Acknowledged.Select(p => $"{x.Serial},{p.Person},{p.At:yyyy-MM-dd HH:mm:ss}")));
return devices.Sum(x => x.Waiting) == 0 ? 0 : 1;
