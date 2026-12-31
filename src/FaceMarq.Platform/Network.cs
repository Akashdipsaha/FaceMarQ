using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Extensions.Configuration;

namespace FaceMarq.Platform;

/// <summary>Where other devices find this server.</summary>
public static class Network
{
    /// <summary>The addresses of this computer with the names of their network cards, the one other devices can reach first.</summary>
    public static IReadOnlyList<(string Address, string Card)> Own()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => (n.Name, Ip: n.GetIPProperties()))
                // the card with a gateway is the one other devices can reach
                .OrderByDescending(n => n.Ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .SelectMany(n => n.Ip.UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && !u.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal)).Select(u => (u.Address.ToString(), n.Name)))];
        }
        catch (NetworkInformationException) { return []; }
    }

    /// <summary>The secure address people type on other devices, as the installer set it up. Null when this server has none of its own.</summary>
    public static string? WebAddress(IConfiguration config)
    {
        if (config["Kestrel:Endpoints:Https:Url"] is not { Length: > 0 } url || !Uri.TryCreate(url.Replace("*", "any", StringComparison.Ordinal), UriKind.Absolute, out var set)) return null;
        var name = config["Names:0"] ?? Own().Select(a => a.Address).FirstOrDefault();
        return name is null ? null : set.IsDefaultPort ? $"https://{name}" : $"https://{name}:{set.Port}";
    }
}
