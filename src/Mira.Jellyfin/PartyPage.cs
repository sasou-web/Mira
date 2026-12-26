using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace Mira.Jellyfin;

/// <summary>
/// « Ta party »: the page a party link opens (/Mira/party/&lt;code&gt;), with what a chat app shows of it (Discord,
/// iMessage: Open Graph), and the link Mira's apps open (mira://party/…). Free of ASP.NET, for the tests;
/// <see cref="PartyController"/> serves it.
/// </summary>
public static class PartyPage
{
    /// <summary>
    /// What the host is watching: the title as the card says it, and the item whose poster it shows, else
    /// <paramref name="Otherwise"/>, the episode itself when its show has none.
    /// </summary>
    public sealed record Watching(string Title, string ImageItemId, string? Otherwise = null);

    /// <summary>The page's title, as the card shows it.</summary>
    public const string Title = "Join the Mira party";

    /// <summary>The card's line: who invites, and what they are watching when they are.</summary>
    public static string Description(string host, Watching? watching) => watching is null
        ? $"{host} invites you to watch together in Mira."
        : $"{host} is watching {watching.Title}. Join in Mira.";

    /// <summary>The link of a party at an address (« https://pc.tailnet.ts.net », a base URL after it, or not).</summary>
    public static string Link(string origin, string code) => origin.TrimEnd('/') + "/Mira/party/" + code;

    /// <summary>
    /// The address a request reached this Jellyfin at. Tailscale Serve and Funnel speak plain HTTP to Jellyfin from this
    /// computer and keep the asked name in <c>Host</c>: the request alone says « http://pc.tailnet.ts.net », a port no one
    /// listens to (the friend's Mira timed out there). Behind them (a loopback caller, <c>X-Forwarded-Proto: https</c>), the
    /// origin is https at the forwarded name; anyone else's forwarded headers are never read.
    /// </summary>
    public static string Origin(bool loopback, string? forwardedProto, string? forwardedHost, string scheme, string host, string pathBase)
    {
        if (loopback && string.Equals(forwardedProto?.Trim(), "https", StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(forwardedHost) ? host : forwardedHost.Trim()) is { Length: > 0 } name
            && Uri.TryCreate("https://" + name, UriKind.Absolute, out var https) && https.Authority.Equals(name, StringComparison.OrdinalIgnoreCase)
            && https.AbsolutePath == "/" && https.UserInfo.Length == 0)
        {
            return "https://" + https.Authority + pathBase;
        }

        return $"{scheme}://{host}{pathBase}";
    }

    /// <summary>
    /// The link Mira's apps open: the party's code, the address it was opened at, and this Jellyfin's id, by which an app
    /// signed in to it finds it whatever address it reaches it at.
    /// </summary>
    public static string AppLink(string origin, string code, string? serverId) =>
        "mira://party/" + code + "?server=" + Uri.EscapeDataString(origin.TrimEnd('/')) + (string.IsNullOrEmpty(serverId) ? "" : "&id=" + Uri.EscapeDataString(serverId));

    /// <summary>
    /// What a host is watching, from Jellyfin's sessions (a JSON array): the first of theirs with a title, paused or
    /// not. An episode is « Show · S1 E3 », with the show's poster, else its own picture.
    /// </summary>
    public static Watching? WatchingOf(JsonNode? sessions, string hostId)
    {
        if (sessions is not JsonArray list)
        {
            return null;
        }

        foreach (var session in list)
        {
            if (!SameId(Text(session?["UserId"]), hostId) || session?["NowPlayingItem"] is not JsonObject item || Text(item["Id"]) is not { } id)
            {
                continue;
            }

            var name = Mira.Core.TitleNames.Clean(Text(item["Name"]) ?? "");
            if (Text(item["Type"]) == "Episode" && Mira.Core.TitleNames.CleanOrNull(Text(item["SeriesName"])) is { Length: > 0 } series)
            {
                var season = Number(item["ParentIndexNumber"]);
                var episode = Number(item["IndexNumber"]);
                var code = season is null || episode is null ? "" : $" · S{season} E{episode}";
                return Text(item["SeriesId"]) is { } show ? new(series + code, show, id) : new(series + code, id);
            }

            return name.Length == 0 ? null : new(name, id);
        }

        return null;
    }

    /// <summary>
    /// The party page from its template: every « {{name}} » replaced by its value, written for HTML (in text and
    /// attributes alike); a name not given stays empty.
    /// </summary>
    public static string Render(string template, IReadOnlyDictionary<string, string?> values)
    {
        var text = template;
        foreach (var (name, value) in values)
        {
            text = text.Replace("{{" + name + "}}", WebUtility.HtmlEncode(value ?? ""), StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>This computer's address on Tailscale (100.64.0.0/10) among its own, for a link when Funnel is not open.</summary>
    public static string? TailnetAddress(IEnumerable<IPAddress> addresses) => addresses
        .Where(x => x.AddressFamily == AddressFamily.InterNetwork)
        .Select(x => x.GetAddressBytes())
        .Where(b => b[0] == 100 && (b[1] & 0xC0) == 64)
        .Select(b => new IPAddress(b).ToString())
        .FirstOrDefault();

    private static bool SameId(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Replace("-", "", StringComparison.Ordinal), b.Replace("-", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);

    private static string? Text(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;

    private static int? Number(JsonNode? value) => value is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;
}
