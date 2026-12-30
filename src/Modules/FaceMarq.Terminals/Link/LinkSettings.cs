namespace FaceMarq.Terminals.Link;

/// <summary>Where terminals reach this server. Read from the section "Link" of the configuration.</summary>
public sealed class LinkSettings
{
    public bool Enabled { get; init; }
    public int Port { get; init; }
    public int UdpPort { get; init; }
    public byte[]? Key { get; init; }
    /// <summary>Address to show for the terminals when the server's own are not the right ones, for example behind Docker.</summary>
    public string? Address { get; init; }

    public static LinkSettings From(IConfiguration config)
    {
        var development = config["ASPNETCORE_ENVIRONMENT"] == Environments.Development || config["DOTNET_ENVIRONMENT"] == Environments.Development;
        return new LinkSettings
        {
            Enabled = config.GetValue<bool?>("Link:Enabled") ?? !development, Port = config.GetValue("Link:Port", 8000), UdpPort = config.GetValue("Link:UdpPort", 8001),
            Key = Cipher.Key(config["Link:Password"]), Address = config["Link:Address"],
        };
    }
}
