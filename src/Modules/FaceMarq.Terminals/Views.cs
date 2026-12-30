using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using FaceMarq.Terminals.Api;
using FaceMarq.Terminals.Link;

namespace FaceMarq.Terminals;

/// <summary>Reads terminals the way the pages show them.</summary>
public sealed class Views(Db db, Me me, Clock clock, Settings settings, Facts facts, LinkSettings options)
{
    public async Task<IReadOnlyList<TerminalRow>> Rows(int? only = null)
    {
        var list = await db.Terminals.AsNoTracking().Include(t => t.Contact).Where(t => only == null || t.Id == only).OrderBy(t => t.Name).ToListAsync();
        var ids = list.Select(t => t.Id).ToArray();
        // the name of a foreign unit is shown for its terminal where own people punch
        var unitIds = list.Select(t => t.UnitId).Distinct().ToArray();
        var units = await db.Units.IgnoreQueryFilters().AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name);
        var people = (await db.TerminalPeople.AsNoTracking().Where(p => ids.Contains(p.TerminalId)).Select(p => new { p.TerminalId, p.EmployeeId, p.State, p.HasFace }).ToListAsync()).ToLookup(p => p.TerminalId);
        var lately = clock.Utc.AddDays(-7);
        var jobs = await db.TerminalJobs.AsNoTracking().Where(j => ids.Contains(j.TerminalId) && (j.State == JobState.Waiting || j.State == JobState.Sent || j.State == JobState.Failed && j.FinishedAt > lately))
            .GroupBy(j => new { j.TerminalId, Failed = j.State == JobState.Failed }).Select(g => new { g.Key.TerminalId, g.Key.Failed, Count = g.Count() }).ToListAsync();
        var today = clock.Today.ToDateTime(TimeOnly.MinValue);
        var tomorrow = today.AddDays(1);
        var punches = await db.Punches.AsNoTracking().Where(p => p.TerminalId != null && ids.Contains(p.TerminalId.Value) && p.At >= today && p.At < tomorrow && p.State != PunchState.Removed).GroupBy(p => p.TerminalId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
        var reach = await Reach.Load(db, clock.Today, ids);
        return [.. list.Select(t =>
        {
            var there = people[t.Id].ToList();
            var known = there.Select(p => p.EmployeeId).ToHashSet();
            var wanted = reach.Wanted(t.Id, facts.Picked(t.Id));
            var wants = wanted.Select(w => w.EmployeeId).ToHashSet();
            var kiosk = t.Family == TerminalFamily.Kiosk;
            return new TerminalRow(t.Id, t.Serial, t.Name, t.Model, t.Family, t.Mode, t.UnitId, units.GetValueOrDefault(t.UnitId, ""), me.Sees(t.UnitId), StateOf(t), t.LastSeen, t.LastPunchAt, punches.GetValueOrDefault(t.Id),
                kiosk ? wanted.Count : there.Count(p => p.State is OnTerminal.Present or OnTerminal.Removing), kiosk ? wanted.Count(w => w.FaceFrom is null) : there.Count(p => p.State == OnTerminal.Present && !p.HasFace), kiosk ? 0 : wanted.Count(w => !known.Contains(w.EmployeeId)),
                kiosk || t.RetiredAt is not null ? 0 : there.Count(p => p.State != OnTerminal.Removing && !wants.Contains(p.EmployeeId)),
                jobs.Where(j => j.TerminalId == t.Id && !j.Failed).Sum(j => j.Count), jobs.Where(j => j.TerminalId == t.Id && j.Failed).Sum(j => j.Count), facts.Of(t.Id).ClockOffset, t.Contact?.Name, t.Contact?.Phone, t.RetiredAt);
        })];
    }

    public TerminalState StateOf(Terminal t)
    {
        if (t.RetiredAt is not null) return TerminalState.Retired;
        if (t.LastSeen is not { } seen) return TerminalState.Never;
        var silent = clock.Utc - seen;
        return silent <= LinkDesk.OnlineFor ? TerminalState.Online : silent <= TimeSpan.FromMinutes(Math.Max(5, settings.Int("terminals.quiet"))) ? TerminalState.Quiet : TerminalState.Offline;
    }

    /// <summary>A terminal of an own unit, to change it. One that is only shared with an own unit can be looked at, not changed.</summary>
    public async Task<Terminal> Own(int id, bool retired = false)
    {
        var t = await db.Terminals.FirstOrDefaultAsync(x => x.Id == id) ?? throw Problem.NotFound("terminal");
        if (!me.Sees(t.UnitId)) throw new Problem("This terminal belongs to another unit. Ask someone who looks after that unit.", status: 403);
        if (t.RetiredAt is not null && !retired) throw new Problem("This terminal is retired. Bring it back first.");
        return t;
    }

    public async Task<Terminal> OwnHanvon(int id)
    {
        var t = await Own(id);
        return t.Family == TerminalFamily.Kiosk ? throw new Problem("FaceMarq terminals keep themselves up to date. There is nothing to send.") : t;
    }

    public LinkInfo Link() => new(options.Enabled, options.Port, options.UdpPort, options.Key is not null, options.Address is { Length: > 0 } a ? [new ServerAddress(a, "")] : OwnAddresses());

    private static IReadOnlyList<ServerAddress> OwnAddresses()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => (n.Name, Ip: n.GetIPProperties()))
                // the card with a gateway is the one other devices can reach
                .OrderByDescending(n => n.Ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .SelectMany(n => n.Ip.UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && !u.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal)).Select(u => new ServerAddress(u.Address.ToString(), n.Name)))];
        }
        catch (NetworkInformationException) { return []; }
    }
}
