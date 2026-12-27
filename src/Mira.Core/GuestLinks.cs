using System.Net;
using System.Text.Json.Serialization;

namespace Mira.Core;

/// <summary>
/// « Inviter par lien » (an administrator of Jellyfin): a link for someone without an account here, who opens it from
/// anywhere (Tailscale Funnel opens /Mira to the Internet) and watches with the host's group. The extension makes each
/// link's account and deletes it with the link (Mira.Jellyfin InvitesController, Mira/invites); Mira web, Windows and
/// Mac say the same things (guests.js).
/// </summary>
public static class GuestLinks
{
    /// <summary>
    /// Where Funnel sends /Mira on the PC of Jellyfin: the port and the base address (« /jellyfin ») of
    /// <paramref name="server"/>, the address its account signed in at. Through https, a proxy stands in front: that
    /// address says nothing of Jellyfin's own port, its usual one is taken.
    /// </summary>
    public static string FunnelTarget(string? server) => Uri.TryCreate(server, UriKind.Absolute, out var at) && at.Scheme == Uri.UriSchemeHttp
        ? $"http://127.0.0.1:{at.Port}{at.AbsolutePath.TrimEnd('/')}/Mira" : "http://127.0.0.1:8096/Mira";
    /// <summary>
    /// What Tailscale Funnel runs on the PC of Jellyfin: /Mira only, never the rest of Jellyfin, kept across restarts (--bg).
    /// </summary>
    public static string FunnelArguments(string? server = null) => $"funnel --bg --yes --set-path=/Mira {FunnelTarget(server)}";
    /// <summary>The same, to type in PowerShell or a terminal on the PC of Jellyfin.</summary>
    public static string FunnelCommand(string? server = null) => $"tailscale funnel --bg --set-path=/Mira {FunnelTarget(server)}";

    /// <summary>/Mira taken off the Internet, and it alone: what else this PC opens with Funnel or Serve stays as it is.</summary>
    public const string FunnelOffArguments = "funnel --yes --https=443 --set-path=/Mira off";

    /// <summary>The first Tailscale that marks what Funnel brings in: how the extension tells the Internet from home (Mira.Jellyfin TunnelGuard).</summary>
    private static readonly Version FunnelMarks = new(1, 72);

    /// <summary>
    /// Why Mira must not be open to the Internet from this PC, in words for its owner; null when nothing stands in the
    /// way. <paramref name="guarded"/>: whether the extension says its guard holds (<see cref="GuestLinkList.Guarded"/>;
    /// null from an extension before it could say). <paramref name="status"/>: <c>tailscale status --json</c>, whose
    /// Version must mark Funnel's requests; one that can't be read stops nothing.
    /// </summary>
    public static string? FunnelBlocked(bool? guarded, string? status)
    {
        if (guarded == false)
            return L("Le lien public reste fermé : sa protection n’a pas démarré dans Jellyfin. Redémarre Jellyfin, puis Mira.",
                "The public link stays closed: its protection didn’t start in Jellyfin. Restart Jellyfin, then Mira.");
        return TailscaleVersion(status) is { } version && version < FunnelMarks
            ? L("Le lien public reste fermé : Tailscale est trop ancien sur ce PC pour le protéger. Mets Tailscale à jour, puis redémarre Mira.",
                "The public link stays closed: Tailscale on this PC is too old to protect it. Update Tailscale, then restart Mira.")
            : null;
    }

    /// <summary>Tailscale's version in <c>tailscale status --json</c> (« 1.104.5-t0123abc-g4567def »), its two first numbers; null when it can't be read.</summary>
    private static Version? TailscaleVersion(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return null;
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(status);
            if (json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object || !json.RootElement.TryGetProperty("Version", out var version)
                || version.ValueKind != System.Text.Json.JsonValueKind.String) return null;
            var numbers = System.Text.RegularExpressions.Regex.Match(version.GetString()!, @"^(\d{1,4})\.(\d{1,4})(?!\d)");
            return numbers.Success ? new Version(int.Parse(numbers.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), int.Parse(numbers.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)) : null;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>What a link does, said where one is made.</summary>
    public static string Rules => L("Le lien ouvre Mira chez ton invité, sans compte ni Tailscale, et le fait entrer dans ton groupe. Il ne sert qu’à un seul appareil, celui qui l’ouvre en premier. Tu peux le retirer à tout moment ; il s’efface seul après 7 jours sans servir.",
        "The link opens Mira for your guest, with no account and no Tailscale, and brings them into your group. It works on one device only, the first one to open it. You can take it back at any time; it deletes itself after 7 days unused.");

    /// <summary>The words sent with a link.</summary>
    public static string Message(string link) => L($"Regarde avec moi sur Mira : {link}", $"Watch with me on Mira: {link}");

    /// <summary>
    /// What Funnel means, said before it is turned on: the guest's traffic passes through Tailscale's servers (still
    /// encrypted end to end), and the PC's name becomes public.
    /// </summary>
    public static string FunnelPrivacy => L("Pour que ton lien s’ouvre de partout, la vidéo de ton invité passe par les serveurs de Tailscale (Funnel), chiffrée de bout en bout : Tailscale ne la voit pas. Le nom de ce PC dans Tailscale devient public (son certificat HTTPS est publié). Seul Mira est ouvert, jamais le reste de Jellyfin.",
        "For your link to open from anywhere, your guest’s video goes through Tailscale’s servers (Funnel), encrypted end to end: Tailscale can’t see it. This PC’s Tailscale name becomes public (its HTTPS certificate is published). Only Mira is opened, never the rest of Jellyfin.");

    /// <summary>Where a link is: not opened yet, or on which device and since when it served.</summary>
    public static string State(GuestLink link, DateTimeOffset now)
    {
        var ends = Lang.Day(link.Ends.ToLocalTime().DateTime);
        if (!link.Opened) return L($"Pas encore ouvert · s’efface seul le {ends}", $"Not opened yet · deletes itself on {ends}");
        var device = string.IsNullOrWhiteSpace(link.Device) ? L("un appareil", "a device") : link.Device;
        return now - link.Used < TimeSpan.FromHours(24)
            ? L($"Ouvert sur {device} · a servi à {Lang.Time(link.Used.ToLocalTime().DateTime)} · s’efface seul après 7 jours sans servir",
                $"Opened on {device} · used at {Lang.Time(link.Used.ToLocalTime().DateTime)} · deletes itself after 7 days unused")
            : L($"Ouvert sur {device} · a servi le {Lang.Day(link.Used.ToLocalTime().DateTime)} · s’efface seul le {ends} sans servir",
                $"Opened on {device} · used on {Lang.Day(link.Used.ToLocalTime().DateTime)} · deletes itself on {ends} unless used");
    }

    /// <summary>The words of a refusal the extension gives without its own (an account that is not an administrator, an older extension).</summary>
    public static string? Refused(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Forbidden => L("Seuls les comptes administrateurs de Jellyfin peuvent faire des liens d’invités.", "Only Jellyfin administrator accounts can make guest links."),
        HttpStatusCode.NotFound => L("L’extension Mira de ton serveur ne fait pas encore de liens d’invités : mets à jour Mira sur le PC serveur, puis redémarre Jellyfin.",
            "Your server’s Mira extension can’t make guest links yet: update Mira on the server PC, then restart Jellyfin."),
        _ => null
    };

    /// <summary>
    /// The public address Funnel gives this PC, from <c>tailscale status --json</c> (Self.DNSName, its last dot dropped):
    /// <c>https://pc.tailnet.ts.net</c>; null without one.
    /// </summary>
    public static string? FunnelAddress(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return null;
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(status);
            if (!json.RootElement.TryGetProperty("Self", out var self) || self.ValueKind != System.Text.Json.JsonValueKind.Object
                || !self.TryGetProperty("DNSName", out var dns) || dns.GetString() is not { Length: > 0 } name) return null;
            name = name.TrimEnd('.');
            return name.Contains('.') ? $"https://{name}" : null;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>
    /// Whether <c>tailscale funnel status --json</c> says /Mira is open to the Internet on port 443: a Web handler for
    /// <c>/Mira</c> on <c>&lt;name&gt;:443</c>, and that same host in AllowFunnel.
    /// </summary>
    public static bool FunnelServesMira(string? funnelStatus) => FunnelHandler(funnelStatus) is not null;
    /// <summary>
    /// Where Funnel sends /Mira when that is not where Jellyfin is now (<see cref="FunnelTarget"/>): opened before its port
    /// or its base address changed, the party links lead nowhere. Null when it is right, and for a target Mira does not
    /// make (another PC, https), left as it is.
    /// </summary>
    public static string? FunnelElsewhere(string? funnelStatus, string server)
    {
        if (!server.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || FunnelHandler(funnelStatus) is not { ValueKind: System.Text.Json.JsonValueKind.Object } handler
            || !handler.TryGetProperty("Proxy", out var proxy) || proxy.ValueKind != System.Text.Json.JsonValueKind.String
            || !Uri.TryCreate(proxy.GetString(), UriKind.Absolute, out var at) || at.Scheme != Uri.UriSchemeHttp || !at.IsLoopback) return null;
        var target = new Uri(FunnelTarget(server));
        return at.Port == target.Port && at.AbsolutePath.TrimEnd('/').Equals(target.AbsolutePath, StringComparison.OrdinalIgnoreCase) ? null : proxy.GetString()!.TrimEnd('/');
    }
    /// <summary>The handler of /Mira open to the Internet on port 443; null without one.</summary>
    private static System.Text.Json.JsonElement? FunnelHandler(string? funnelStatus)
    {
        if (string.IsNullOrWhiteSpace(funnelStatus)) return null;
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(funnelStatus);
            var root = json.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object || !root.TryGetProperty("Web", out var web) || web.ValueKind != System.Text.Json.JsonValueKind.Object
                || !root.TryGetProperty("AllowFunnel", out var allow) || allow.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            foreach (var host in web.EnumerateObject())
            {
                if (!host.Name.EndsWith(":443", StringComparison.Ordinal)) continue;
                if (!allow.TryGetProperty(host.Name, out var open) || open.ValueKind != System.Text.Json.JsonValueKind.True) continue;
                if (!host.Value.TryGetProperty("Handlers", out var handlers) || handlers.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                foreach (var handler in handlers.EnumerateObject())
                    if (handler.Name.TrimEnd('/').Equals("/Mira", StringComparison.OrdinalIgnoreCase)) return handler.Value.Clone();
            }
            return null;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>
    /// The line under the links: the address they start with, then what the extension found there trying it as from
    /// the Internet; null without an address.
    /// </summary>
    public static string? AddressLine(GuestLinkList list) => list.Address is not { } address ? null
        : L($"Les liens commencent par {address}.", $"Links start with {address}.") + (list.Tunnel?.Text is { Length: > 0 } tunnel ? "\n" + tunnel : "");

    /// <summary>The page where an administrator of the tailnet turns Funnel on, when <c>tailscale funnel</c> asks for it.</summary>
    public static string? EnablePage(string? output)
    {
        if (string.IsNullOrEmpty(output)) return null;
        var match = System.Text.RegularExpressions.Regex.Match(output, @"https://login\.tailscale\.com/f/[A-Za-z0-9/?=&_.%-]+");
        return match.Success ? match.Value : null;
    }
}

/// <summary>A link made for a guest, as the extension lists it (GET Mira/invites): <c>Party</c> for a guest who came in by a party link.</summary>
public sealed record GuestLink(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("created")] DateTimeOffset Created,
    [property: JsonPropertyName("used")] DateTimeOffset Used,
    [property: JsonPropertyName("ends")] DateTimeOffset Ends,
    [property: JsonPropertyName("opened")] bool Opened,
    [property: JsonPropertyName("device")] string? Device,
    [property: JsonPropertyName("party")] bool Party = false);

/// <summary>
/// The links made, the address they start with (null until one is given), and what the extension found trying that
/// address as from the Internet (null before any try, or from an extension older than 0.8.6). <c>Guarded</c>: whether
/// what must stay at home is refused to the Internet there; null from an extension that does not say, or could not tell.
/// </summary>
public sealed record GuestLinkList(
    [property: JsonPropertyName("address")] string? Address,
    [property: JsonPropertyName("invites")] List<GuestLink>? Invites,
    [property: JsonPropertyName("tunnel")] GuestTunnel? Tunnel = null,
    [property: JsonPropertyName("guarded")] bool? Guarded = null);

/// <summary>
/// The address of the links tried from the PC of Jellyfin as a visitor from the Internet would: « closed » (only Mira
/// answers there), « open » (Jellyfin answers outside Mira: no link is made), « unreachable »; said in the language
/// this Mira asked for.
/// </summary>
public sealed record GuestTunnel(
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("text")] string? Text);

/// <summary>
/// Your party (Mira.Jellyfin PartyController, GET Mira/party): the one link of this account to watch together, and who
/// it reaches (« internet » through Funnel, « tailnet », « home »), said in <c>Note</c>.
/// </summary>
public sealed record PartyLink(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("link")] string Link,
    [property: JsonPropertyName("appLink")] string? AppLink,
    [property: JsonPropertyName("reach")] string? Reach,
    [property: JsonPropertyName("note")] string? Note,
    [property: JsonPropertyName("tunnel")] GuestTunnel? Tunnel = null)
{
    /// <summary>The link works from anywhere: through Funnel, and Mira answers there (not off since it was given).</summary>
    [JsonIgnore] public bool Everywhere => Reach == "internet" && Tunnel?.State != "unreachable";

    /// <summary>What to tell the host about who the link reaches: why a Funnel address does not answer, when it does not.</summary>
    [JsonIgnore] public string? Said => Reach == "internet" && !Everywhere && !string.IsNullOrWhiteSpace(Tunnel?.Text) ? Tunnel.Text : Note;

    /// <summary>In two words, on its line in Settings: how far the link goes when it is not everywhere, or nothing.</summary>
    [JsonIgnore]
    public string Reaches => Everywhere ? "" : Reach switch
    {
        null => "",
        "home" => L("Chez toi seulement", "At home only"),
        "tailnet" => L("Tailscale seulement", "Tailscale only"),
        _ => L("Ne répond pas", "Not answering"),
    };

    /// <summary>Once copied: whom to send it to, or that it does not open everywhere, before a friend finds out (a newcomer, 2026-12-27).</summary>
    /// <param name="unfolded">Its line is open, where <see cref="Said"/> is read already.</param>
    public string Copied(bool unfolded = false) => Reaches.Length == 0 || string.IsNullOrWhiteSpace(Said) ? L("Lien copié : envoie-le à qui tu veux.", "Link copied: send it to whoever you like.")
        : L("Lien copié.", "Link copied.") + (unfolded ? "" : " " + Said);
}

/// <summary>
/// A party of another Jellyfin, joined as its guest (<see cref="JellyfinClient.OpenPartyAsync"/>): the guest's session,
/// whose server is that Jellyfin's gateway for guests (<see cref="Together.GuestServer"/>), and who invited.
/// </summary>
public sealed record PartyGuest(Connection Connection, string Host)
{
    /// <summary>
    /// The party's link taken back or made anew by its host (the extension's 404, in its words): nothing more to try with
    /// it. Not an extension without the gateway (<see cref="NoGuestGatewayException"/>), also a 404: its own words say
    /// what to do (analysis of 2026-12-17, W2-5).
    /// </summary>
    public static bool LinkGone(Exception error) => error is TorLink.RelayRefusedException { StatusCode: HttpStatusCode.NotFound } and not NoGuestGatewayException;
}

/// <summary>A Jellyfin whose extension has no gateway for guests (older, or none): « whoever invites you needs to update Mira ».</summary>
public sealed class NoGuestGatewayException(string message) : TorLink.RelayRefusedException(message, HttpStatusCode.NotFound);
