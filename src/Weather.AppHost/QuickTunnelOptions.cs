namespace Weather.AppHost;

public sealed class QuickTunnelOptions
{
    public const string SectionName = "Tunnel";

    public bool Enabled { get; set; }

    public string Command { get; set; } = "cloudflared";

    public int MetricsPort { get; set; } = 20241;
}
