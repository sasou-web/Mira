using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mira.Jellyfin;

/// <summary>
/// « Inviter par lien »: what a guest's page may ask of Jellyfin through <see cref="GuestController"/>, and how its
/// answers are made to come back there. A closed list: the title the group plays, its pictures, streams and
/// subtitles, the playback reports, the clock, and SyncPlay without the queue (the host chooses the titles). Nothing
/// lists the library, searches it, or reads another account; any other path is a 404. A route that names a title
/// (<see cref="Access.Title"/>) passes only for the title of the guest's group (<see cref="InParty"/>, with its series
/// and every episode of it). Free of ASP.NET, for the tests.
/// </summary>
public static partial class GuestRoutes
{
    /// <summary>The gateway's path after the server's base URL, the guest's page using it as Jellyfin's address.</summary>
    public const string Prefix = "/Mira/guest";

    public enum Access
    {
        /// <summary>Not for a guest: 404.</summary>
        None,
        /// <summary>Public on Jellyfin too (its Id, Ping): passed on without a session.</summary>
        Public,
        /// <summary>The guest's session, passed on as it is.</summary>
        Guest,
        /// <summary>
        /// The guest's session, for a title (<see cref="Titles"/>): only the one their group plays, else 404. The
        /// account sees every library (<see cref="Policy"/>): this is what keeps it to the party's title.
        /// </summary>
        Title,
        /// <summary>SyncPlay's groups: only those of the host who invited.</summary>
        Groups,
        /// <summary>One group: only one of the host's.</summary>
        Group,
        /// <summary>Joining a group: only one of the host's.</summary>
        Join,
    }

    private const string Id = "[0-9a-f]{32}|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}";

    // Method, path below the gateway (case ignored, as Jellyfin's routes), what it is.
    private static readonly (string Method, Regex Path, Access Access)[] Routes =
    [
        ("GET", Route("system/info/public"), Access.Public),
        ("GET", Route("system/ping"), Access.Public),
        ("POST", Route("system/ping"), Access.Public),
        ("GET", Route("users/me"), Access.Guest),
        ("GET", Route($"items/(?:{Id})"), Access.Title),
        ("GET", Route($"items/(?:{Id})/images/[a-z]+(?:/\\d{{1,3}})?"), Access.Title),
        ("POST", Route($"items/(?:{Id})/playbackinfo"), Access.Title),
        ("GET", Route($"videos/(?:{Id})/stream(?:\\.[a-z0-9]{{1,6}})?"), Access.Title),
        ("GET", Route($"videos/(?:{Id})/(?:master|main|live)\\.m3u8"), Access.Title),
        ("GET", Route($"videos/(?:{Id})/hls1/[a-z0-9_-]{{1,40}}/-?\\d{{1,6}}\\.(?:ts|mp4|m4s|aac|mp3)"), Access.Title),
        ("GET", Route($"videos/(?:{Id})/(?:{Id})/subtitles/\\d{{1,3}}/(?:\\d{{1,20}}/)?(?:stream\\.[a-z0-9]{{1,6}}|subtitles\\.m3u8)"), Access.Title),
        ("GET", Route($"videos/(?:{Id})/trickplay/\\d{{1,5}}/(?:\\d{{1,6}}\\.jpg|tiles\\.m3u8)"), Access.Title),
        ("DELETE", Route("videos/activeencodings"), Access.Guest),
        ("GET", Route($"mira/hls/(?:{Id})/master\\.m3u8"), Access.Title),
        ("GET", Route($"mira/hls/(?:{Id})/(?:{Id})/subtitles/\\d{{1,3}}/subtitles\\.m3u8"), Access.Title),
        ("GET", Route($"shows/(?:{Id})/episodes"), Access.Title),
        ("GET", Route("shows/nextup"), Access.Title),
        ("GET", Route($"mediasegments/(?:{Id})"), Access.Title),
        ("POST", Route("sessions/playing(?:/progress|/stopped|/ping)?"), Access.Guest),
        ("POST", Route("sessions/capabilities(?:/full)?"), Access.Guest),
        ("POST", Route("sessions/logout"), Access.Guest),
        ("GET", Route("getutctime"), Access.Guest),
        // The app and version of each one in the guest's own group (GroupController), nothing of the others'.
        ("GET", Route("mira/group"), Access.Guest),
        ("GET", Route("playback/bitratetest"), Access.Guest),
        ("GET", Route("syncplay/list"), Access.Groups),
        ("GET", Route($"syncplay/(?:{Id})"), Access.Group),
        ("POST", Route("syncplay/join"), Access.Join),
        ("POST", Route("syncplay/(?:leave|pause|unpause|seek|buffering|ready|ping|setignorewait|setrepeatmode)"), Access.Guest),
    ];

    private static Regex Route(string path) => new("^" + path + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>The largest connection test a guest may ask for (Mira web asks for 4 MB).</summary>
    public const long MaxBitrateTest = 10_000_000;

    /// <summary>
    /// What this request is, by its method and its path below the gateway (« Items/… », no slash first), and the one
    /// value of its query that matters (<paramref name="query"/>: a name to its value, null when absent). HEAD is GET.
    /// </summary>
    public static Access For(string method, string path, Func<string, string?> query)
    {
        var verb = method.Equals("HEAD", StringComparison.OrdinalIgnoreCase) ? "GET" : method.ToUpperInvariant();
        // Plain path segments only: no « .. », no encoded characters, nothing a route could be smuggled through.
        if (path.Length > 300 || !PathRule().IsMatch(path))
        {
            return Access.None;
        }

        foreach (var (routeMethod, pattern, access) in Routes)
        {
            if (routeMethod != verb || !pattern.IsMatch(path))
            {
                continue;
            }

            // Jellyfin's « next up » across the whole library without a series; a connection test of any size.
            if (path.Equals("shows/nextup", StringComparison.OrdinalIgnoreCase) && !IsId(query("seriesId")))
            {
                return Access.None;
            }

            if (path.Equals("playback/bitratetest", StringComparison.OrdinalIgnoreCase)
                && !(long.TryParse(query("size"), out var size) && size > 0 && size <= MaxBitrateTest))
            {
                return Access.None;
            }

            return access;
        }

        return Access.None;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_-]+(?:\.[A-Za-z0-9]+)?(?:/[A-Za-z0-9_-]+(?:\.[A-Za-z0-9]+)?)*$")]
    private static partial Regex PathRule();

    // The values of the query that name a title for Jellyfin's routes of the list (« shows/…/episodes?seasonId= »
    // reads the season it names, whatever the series in the path).
    private static readonly string[] TitleQuery = ["seriesId", "seasonId", "parentId", "startItemId", "adjacentTo"];

    // The trickplay's list reads the title of « mediaSourceId » when it is given, not the path's (Jellyfin 10.9 to
    // 12.1, TrickplayController): checked as a title there too. Elsewhere Jellyfin looks the source up among the path's
    // title's own, so it names no other title.
    private static readonly string[] TrickplayQuery = [.. TitleQuery, "mediaSourceId"];

    /// <summary>
    /// Every title a request of <see cref="Access.Title"/> names: the first id of its path (a media source's after it is
    /// that title's), and those of its query Jellyfin reads as a title. Null when a value there is no id: refused.
    /// </summary>
    public static IReadOnlyList<Guid>? Titles(string path, Func<string, string?> query)
    {
        var named = new List<Guid>();
        var first = FirstId().Match(path);
        if (first.Success)
        {
            named.Add(Guid.Parse(first.Value));
        }

        foreach (var name in TrickplayPath().IsMatch(path) ? TrickplayQuery : TitleQuery)
        {
            if (query(name) is not { Length: > 0 } value)
            {
                continue;
            }

            if (!IsId(value))
            {
                return null;
            }

            named.Add(Guid.Parse(value));
        }

        return named;
    }

    [GeneratedRegex("^videos/[^/]+/trickplay/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrickplayPath();

    [GeneratedRegex("(?<=/)(?:[0-9a-f]{32}|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})(?=/|\\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FirstId();

    /// <summary>
    /// Whether every title a request names (<paramref name="named"/>, at least one) belongs to the party's: one of the
    /// group's queue (<paramref name="queue"/>), one of their series (<paramref name="series"/>), or a season or an
    /// episode of one of them (<paramref name="seriesOf"/>: the series of a title, null for a film or anything else).
    /// Nothing in the queue (no group, or a group playing nothing): nothing.
    /// </summary>
    public static bool InParty(IReadOnlyList<Guid> named, IReadOnlyCollection<Guid> queue, IReadOnlyCollection<Guid> series, Func<Guid, Guid?> seriesOf) =>
        named.Count > 0 && queue.Count > 0
        && named.All(id => queue.Contains(id) || series.Contains(id) || (seriesOf(id) is { } of && series.Contains(of)));

    /// <summary>
    /// The version a guest's app says in its Authorization header (<paramref name="authorization"/>, each value of it),
    /// read as Jellyfin reads it: the gateway passes that one on, so that the group sees which Mira the guest runs. Null
    /// when it is not said (a stream asked by its address alone) or is no version: Jellyfin then keeps the one it knows.
    /// </summary>
    public static string? AppVersion(IEnumerable<string?> authorization) =>
        authorization.OfType<string>()
            .SelectMany(value => SessionTokens.Parts(value[(value.IndexOf(' ', StringComparison.Ordinal) + 1)..]))
            .Where(part => part.Key.Equals("Version", StringComparison.OrdinalIgnoreCase) && VersionText().IsMatch(part.Value))
            .Select(part => part.Value).LastOrDefault();

    [GeneratedRegex("^\\d{1,5}(?:\\.\\d{1,5}){1,3}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionText();

    public static bool IsId(string? value) => value is not null && Regex.IsMatch(value, "^(?:" + Id + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>
    /// The header Tailscale puts on every request Funnel brings in from the Internet (Tailscale 1.72 and later), once it
    /// took away any the visitor sent: what <see cref="TunnelGuard"/> knows them by. A device of the house that sends
    /// it itself only keeps itself to what a guest may reach.
    /// </summary>
    public const string FunnelHeader = "Tailscale-Funnel-Request";

    /// <summary>What a request that came through Funnel may reach.</summary>
    public enum Tunnel
    {
        /// <summary>Not for the Internet: 404, before Jellyfin sees it.</summary>
        None,
        /// <summary>The extension's pages (/Mira and a party's), their manifest, their files.</summary>
        Page,
        /// <summary>The gateway, which lets through a guest's routes only (<see cref="For"/>).</summary>
        Gateway,
        /// <summary>Jellyfin's WebSocket, which answers at any path: at the gateway's, and for a guest's session only.</summary>
        Socket,
    }

    /// <summary>
    /// What a request that came through Funnel may reach, whatever Funnel itself lets through: by its method, its path
    /// as Jellyfin's server read it (decoded, without « . » nor « .. »), the server's base URL first (« » or
    /// « /jellyfin »), and whether it asks for another protocol (a WebSocket). Only what a guest's page needs.
    /// </summary>
    public static Tunnel ThroughTunnel(string method, string path, string baseUrl, bool upgrade)
    {
        var mira = baseUrl.TrimEnd('/') + "/Mira";
        if (!path.StartsWith(mira, StringComparison.OrdinalIgnoreCase))
        {
            return Tunnel.None;
        }

        var rest = path[mira.Length..];
        if (rest.StartsWith("/guest/", StringComparison.OrdinalIgnoreCase))
        {
            return upgrade ? Tunnel.Socket : Tunnel.Gateway;
        }

        var read = method.Equals("GET", StringComparison.OrdinalIgnoreCase) || method.Equals("HEAD", StringComparison.OrdinalIgnoreCase);
        var page = rest is "" or "/" || rest.Equals("/manifest.webmanifest", StringComparison.OrdinalIgnoreCase) || rest.StartsWith("/v/", StringComparison.OrdinalIgnoreCase)
            || PartyPath().IsMatch(rest);
        return read && !upgrade && page ? Tunnel.Page : Tunnel.None;
    }

    /// <summary>
    /// An HLS playlist as the guest's page must read it: every address from this server's root
    /// (<paramref name="root"/>, its base URL, « » or « /jellyfin ») made to go through the gateway, those Mira's own
    /// playlists write (<see cref="HlsPlaylists"/>) and any Jellyfin would; relative addresses already do.
    /// </summary>
    public static string Playlist(string text, string root)
    {
        var from = root.TrimEnd('/') + "/";
        var to = root.TrimEnd('/') + Prefix + "/";
        string Through(string address) =>
            address.StartsWith(from, StringComparison.Ordinal) && !address.StartsWith(to, StringComparison.Ordinal) && !address.StartsWith("//", StringComparison.Ordinal)
                ? to + address[from.Length..]
                : address;

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            lines[i] = line.StartsWith('#')
                ? UriAttribute().Replace(line, match => match.Groups[1].Value + Through(match.Groups[2].Value) + "\"")
                : Through(line);
        }

        return string.Join('\n', lines);
    }

    [GeneratedRegex("(URI=\")([^\"]*)\"")]
    private static partial Regex UriAttribute();

    /// <summary>
    /// Whether a SyncPlay group (Jellyfin's GroupInfoDto) is the host's: named after them (« Groupe de ogsas »,
    /// « ogsas’s group ») or with them in it.
    /// </summary>
    public static bool HostsGroup(JsonNode? group, string host)
    {
        if (group is not JsonObject value || string.IsNullOrEmpty(host))
        {
            return false;
        }

        var name = value["GroupName"]?.GetValueKind() == System.Text.Json.JsonValueKind.String ? value["GroupName"]!.GetValue<string>() : "";
        if (GroupHost(name) == host)
        {
            return true;
        }

        return value["Participants"] is JsonArray people && people.Any(x => x?.GetValueKind() == System.Text.Json.JsonValueKind.String && x.GetValue<string>() == host);
    }

    /// <summary>Who made a group, by its name as Mira names it in either language (sync.js groupHost); null otherwise.</summary>
    public static string? GroupHost(string? name)
    {
        if (name is null)
        {
            return null;
        }

        var french = Regex.Match(name, "^Groupe de (.+)$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        if (french.Success)
        {
            return french.Groups[1].Value;
        }

        var english = Regex.Match(name, "^(.+)['’]s group$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return english.Success ? english.Groups[1].Value : null;
    }

    /// <summary>
    /// A guest's policy, from the one Jellyfin gave the new account: hidden from the sign-in screen, plays and converts
    /// (an iPhone plays converted HLS), joins the host's groups but makes none, one device, and nothing else: no
    /// download, no administration, no deletion, no other account's devices, no live TV, no sharing. Every library is
    /// open to it, so that SyncPlay lets it play whatever the host puts on: the gateway is what keeps it to that title
    /// (<see cref="Access.Title"/>), and its session goes nowhere else (<see cref="TunnelGuard"/>). Marked by
    /// <see cref="GuestTag"/> among its blocked tags, so that an account whose link was lost is still known as a guest's.
    /// </summary>
    public static JsonObject Policy(JsonObject policy)
    {
        var guest = (JsonObject)policy.DeepClone();
        guest["IsAdministrator"] = false;
        guest["IsHidden"] = true;
        guest["IsDisabled"] = false;
        guest["EnableAllFolders"] = true;
        guest["EnableMediaPlayback"] = true;
        guest["EnableAudioPlaybackTranscoding"] = true;
        guest["EnableVideoPlaybackTranscoding"] = true;
        guest["EnablePlaybackRemuxing"] = true;
        guest["EnableRemoteAccess"] = true;
        // Any device: the link itself is kept to one (GuestInvites.Opened), which Jellyfin cannot know beforehand.
        guest["EnableAllDevices"] = true;
        guest["SyncPlayAccess"] = "JoinGroups";
        guest["MaxActiveSessions"] = 1;
        foreach (var off in new[]
        {
            "EnableContentDownloading", "EnableSyncTranscoding", "EnableMediaConversion", "EnableContentDeletion",
            "EnableRemoteControlOfOtherUsers", "EnableSharedDeviceControl", "EnableLiveTvAccess", "EnableLiveTvManagement",
            "EnablePublicSharing", "EnableUserPreferenceAccess", "EnableCollectionManagement", "EnableSubtitleManagement",
            "EnableLyricManagement", "EnableAllChannels",
        })
        {
            guest[off] = false;
        }

        guest["EnableContentDeletionFromFolders"] = new JsonArray();
        var blocked = guest["BlockedTags"] as JsonArray ?? [];
        if (!blocked.Any(x => x?.GetValueKind() == System.Text.Json.JsonValueKind.String && x.GetValue<string>() == GuestTag))
        {
            blocked.Add(GuestTag);
        }

        guest["BlockedTags"] = blocked.DeepClone();
        return guest;
    }

    /// <summary>
    /// What marks a guest's account (a tag it may not see, which no title carries): the accounts the extension made, found
    /// again on Jellyfin when the file of the links was lost (<see cref="IsGuestAccount"/>).
    /// </summary>
    public const string GuestTag = "mira-guest";

    /// <summary>
    /// Whether an account of Jellyfin (its UserDto) is a guest's the extension made: marked (<see cref="GuestTag"/>),
    /// hidden, never an administrator. Only such an account is ever deleted by the extension.
    /// </summary>
    public static bool IsGuestAccount(JsonNode? user) =>
        user?["Policy"] is JsonObject policy
        && policy["IsAdministrator"]?.GetValueKind() == System.Text.Json.JsonValueKind.False
        && policy["IsHidden"]?.GetValueKind() == System.Text.Json.JsonValueKind.True
        && policy["BlockedTags"] is JsonArray tags && tags.Any(x => x?.GetValueKind() == System.Text.Json.JsonValueKind.String && x.GetValue<string>() == GuestTag);

    /// <summary>Whether an account of Jellyfin (its UserDto) is an administrator: never deleted, whatever the links say.</summary>
    public static bool IsAdministrator(JsonNode? user) => user?["Policy"]?["IsAdministrator"]?.GetValueKind() == System.Text.Json.JsonValueKind.True;

    /// <summary>A secret of 128 bits, written for an address (base64url): an invitation's code.</summary>
    public static string NewCode() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Whether a text could be an invitation's code (<see cref="NewCode"/>).</summary>
    public static bool IsCode(string? code) => code is { Length: 22 } && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>The guest account's password, never shown: 192 bits.</summary>
    public static string NewPassword() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));

    /// <summary>How a session's token is kept: its SHA-256, never the token.</summary>
    public static string TokenHash(string token) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));

    // Jellyfin's own rule for an account's name (Mira.Core Friends), checked on 12.1.
    [GeneratedRegex(@"^(?!\s)[\w\ \-'._@+]+(?<!\s)$")]
    private static partial Regex NameRule();

    /// <summary>
    /// The guest's name in the group (« Léa »), free among <paramref name="taken"/> (« Léa 2 »); <paramref name="fallback"/>
    /// (« Invité ») when none is given. Null when Jellyfin would refuse it.
    /// </summary>
    public static string? GuestName(string? wanted, string fallback, IEnumerable<string> taken)
    {
        var name = (wanted ?? "").Trim().Replace('’', '\'');
        if (name.Length == 0)
        {
            name = fallback;
        }

        if (name.Length > 40 || !NameRule().IsMatch(name))
        {
            return null;
        }

        var used = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!used.Contains(name))
        {
            return name;
        }

        for (var n = 2; n < 1000; n++)
        {
            if (!used.Contains($"{name} {n}"))
            {
                return $"{name} {n}";
            }
        }

        return null;
    }

    /// <summary>A party link's page and its card's image (« Ta party »), never the host's own calls.</summary>
    [GeneratedRegex("^/party/[A-Za-z0-9_-]{22}(?:/image)?$", RegexOptions.CultureInvariant)]
    private static partial Regex PartyPath();
}
