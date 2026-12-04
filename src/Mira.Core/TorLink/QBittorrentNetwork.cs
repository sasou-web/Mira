namespace Mira.Core.TorLink;

/// <summary>A network adapter of the PC as Windows names it (System.Net.NetworkInformation, read by the app).</summary>
public sealed record NetworkAdapter(string Name, string Description, bool Up);

/// <summary>
/// qBittorrent through the VPN only (idea 4 of 2026-11-18, ogsas chose « VPN only » on 2026-12-04): when the PC of
/// Jellyfin has a VPN (Mullvad, Proton VPN, NordVPN, a WireGuard or OpenVPN tunnel…), Mira binds qBittorrent to its
/// adapter, so that a download never leaves by the plain connection: VPN off, qBittorrent waits. No anonymous mode
/// (it hides the client's id, which private trackers such as C411 check) and encryption left at qBittorrent's « allow ».
/// Tailscale is never taken for one: it joins the PC to the person's devices and doesn't hide it (an exit node through
/// Tailscale isn't followed). Nothing is sent anywhere: only qBittorrent's settings, on 127.0.0.1.
/// </summary>
public static class QBittorrentNetwork
{
    /// <summary>Words of a VPN's adapter, in its name or its description (case ignored).</summary>
    private static readonly string[] VpnWords =
    [
        "wireguard", "mullvad", "nordlynx", "nordvpn", "protonvpn", "proton vpn", "tap-windows", "openvpn", "private internet access",
        "surfshark", "expressvpn", "cyberghost", "windscribe", "ivpn", "airvpn", "hide.me", "purevpn", "torguard", "pia ",
    ];

    /// <summary>Adapters that look like a tunnel but aren't a VPN to the Internet.</summary>
    private static readonly string[] NotVpnWords = ["tailscale", "zerotier", "hyper-v", "virtualbox", "vmware", "loopback", "warp", "wsl"];

    /// <summary>The adapter is a VPN's.</summary>
    public static bool IsVpn(NetworkAdapter adapter)
    {
        var text = (adapter.Name + " " + adapter.Description + " ").ToLowerInvariant();
        return !NotVpnWords.Any(text.Contains) && VpnWords.Any(text.Contains);
    }

    /// <summary>
    /// The adapter qBittorrent goes through (empty: any), the one Mira remembers from now on, and whether qBittorrent waits
    /// for it. A VPN is taken once it is seen connected (an adapter left behind by an old VPN, never up, is never taken),
    /// then kept: VPN off, or its adapter gone while it is off, qBittorrent waits rather than download in the clear.
    /// <paramref name="off"/>: the person chose « Download without the VPN ».
    /// </summary>
    public static (string Bind, string Remember, bool Waiting) Choose(IReadOnlyList<NetworkAdapter> adapters, string remembered, bool off)
    {
        if (off) return ("", remembered, false);
        var up = adapters.Where(x => x.Up && IsVpn(x)).ToList();
        if (up.FirstOrDefault(x => string.Equals(x.Name, remembered, StringComparison.OrdinalIgnoreCase)) is { } same) return (same.Name, same.Name, false);
        if (up.Count > 0) { var first = up.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).First(); return (first.Name, first.Name, false); }
        return remembered.Length > 0 ? (remembered, remembered, true) : ("", "", false);
    }

    /// <summary>
    /// qBittorrent's own value for the adapter named <paramref name="name"/>, from app/networkInterfaceList (« name » is
    /// the adapter's name as Windows shows it, « value » what qBittorrent keeps); empty for « any », null when qBittorrent
    /// doesn't list it (a VPN off whose adapter went: its last value is kept as it is).
    /// </summary>
    public static string? Value(IReadOnlyList<(string Name, string Value)> interfaces, string name) =>
        name.Length == 0 ? ""
        : interfaces.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Value, name, StringComparison.OrdinalIgnoreCase)) is { Value.Length: > 0 } found ? found.Value : null;
}
