using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Mira.Jellyfin;

/// <summary>
/// « Inviter par lien », the guest's side: the page of a link (Mira web, #/invite/&lt;code&gt;) opens it here, then
/// talks to Jellyfin only through this gateway, at /Mira/guest, which passes on the routes of
/// <see cref="GuestRoutes"/> and nothing else. Meant for an address on the Internet that reaches only /Mira (Tailscale
/// Funnel): Jellyfin's own pages and API stay out of reach. Each request goes to Jellyfin on its loopback address with
/// the guest's session, the one only this link's device was given, under that device's id; the session's token in it
/// is checked here first, so that no other account goes through. Jellyfin's WebSocket, which SyncPlay needs, answers
/// at any path of the server: the guest's page opens it with that same session.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("Mira/guest")]
public sealed partial class GuestController : ControllerBase
{
    // Jellyfin answers a segment of a conversion once ffmpeg wrote it: a minute at most before its first byte.
    private static readonly TimeSpan HeadersWithin = TimeSpan.FromSeconds(60);
    private const int MaxBody = 65_536;
    private static readonly string[] Passed = ["Accept", "Accept-Language", "Range", "If-Range", "If-None-Match", "If-Modified-Since"];
    private static readonly string[] Returned = ["Content-Range", "Accept-Ranges", "ETag", "Last-Modified", "Cache-Control", "Expires"];
    private static string Version => typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    private readonly IHttpClientFactory _clients;
    private readonly IServerApplicationHost _host;
    private readonly PartyTitles _titles;
    private readonly ISessionManager _sessions;
    private readonly ILogger<GuestController> _logger;

    public GuestController(IHttpClientFactory clients, IServerApplicationHost host, PartyTitles titles, ISessionManager sessions, ILogger<GuestController> logger)
    {
        _clients = clients;
        _host = host;
        _titles = titles;
        _sessions = sessions;
        _logger = logger;
    }

    private bool French => RelayText.French(Request);
    private IEnumerable<string> Roots() => JellyfinLoopback.Roots(_host, Request.PathBase);

    /// <summary>
    /// A link opened by a device: Jellyfin makes a session of the guest's account for it (as for a profile of the home:
    /// no password is kept for a guest), and the link becomes that device's. Refused for a code that is no link, a link another
    /// device took, or too many tries.
    /// </summary>
    [HttpPost("open")]
    [RequestSizeLimit(4_096)]
    public async Task<IActionResult> Open(CancellationToken cancellationToken)
    {
        OpenBody? body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<OpenBody>(Request.Body, JsonWeb, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            body = null;
        }

        if (body?.Device is not { } device || !DeviceRule().IsMatch(device))
        {
            return BadRequest();
        }

        GuestInvite? invite;
        var name = DeviceName(body.Name);
        using var client = _clients.CreateClient();
        if (body.Party is not null)
        {
            // « Ta party »: one link for everyone, a guest of its own for each device that opens it.
            var (opening, mine, party) = Plugin.Invites.OpenParty(body.Party, device, ClientAddress());
            // Its host deleted from Jellyfin meanwhile: the party is over, as a link made again.
            if (party is not null && Plugin.Invites.Key is { } hostKey && await GuestAccounts.GoneAsync(client, Roots(), hostKey, party.HostId, cancellationToken).ConfigureAwait(false))
            {
                if (Plugin.Invites.HostGone(party.HostId))
                {
                    GuestCleanup.SweepLater(_clients, Roots(), hostKey);
                }

                opening = GuestInvites.Opening.Unknown;
            }

            switch (opening)
            {
                case GuestInvites.Opening.TooMany:
                    return Refuse(StatusCodes.Status429TooManyRequests, "Trop d’essais : attends une minute.");
                case GuestInvites.Opening.Unknown:
                    return Refuse(StatusCodes.Status404NotFound, "Ce lien ne marche plus : demande-en un nouveau à la personne qui t’a invité.");
                case GuestInvites.Opening.Full:
                    return Refuse(StatusCodes.Status409Conflict, "Cette party est pleine : demande à la personne qui t’a invité de faire de la place.");
                case GuestInvites.Opening.Join:
                    if (Plugin.Invites.Key is not { } key)
                    {
                        return Refuse(StatusCodes.Status502BadGateway, "Jellyfin n’a pas ouvert la séance. Réessaie dans un instant.");
                    }

                    var (made, guestId, guestName) = await GuestAccounts.CreateAsync(client, Roots(), GuestAccounts.WithKey(key), body.Guest, French ? "Invité" : "Guest", cancellationToken).ConfigureAwait(false);
                    if (made == GuestAccounts.Made.BadName)
                    {
                        (made, guestId, guestName) = await GuestAccounts.CreateAsync(client, Roots(), GuestAccounts.WithKey(key), null, French ? "Invité" : "Guest", cancellationToken).ConfigureAwait(false);
                    }

                    if (made != GuestAccounts.Made.Done)
                    {
                        return Refuse(StatusCodes.Status502BadGateway, "Jellyfin n’a pas ouvert la séance. Réessaie dans un instant.");
                    }

                    // Checked again: the party may have been made again, or filled, while the account was made.
                    mine = Plugin.Invites.JoinParty(guestName!, guestId!, party!.Code, device);
                    if (mine is null)
                    {
                        return Refuse(StatusCodes.Status409Conflict, "Ce lien ne marche plus ou la party est pleine : demande à la personne qui t’a invité.");
                    }

                    break;
            }

            invite = mine;
        }
        else
        {
            var (result, single) = Plugin.Invites.Open(body.Code, device, ClientAddress());
            switch (result)
            {
                case GuestInvites.Opening.TooMany:
                    return Refuse(StatusCodes.Status429TooManyRequests, "Trop d’essais : attends une minute.");
                case GuestInvites.Opening.Unknown:
                    return Refuse(StatusCodes.Status404NotFound, "Ce lien ne marche plus : demande-en un nouveau à la personne qui t’a invité.");
                case GuestInvites.Opening.OtherDevice:
                    return Refuse(StatusCodes.Status403Forbidden, "Ce lien sert déjà sur un autre appareil : demande-en un nouveau à la personne qui t’a invité.");
            }

            invite = single;
        }

        string? token = null, userId = null, serverId = null;
        try
        {
            // A guest has one session (MaxActiveSessions), and its account one link on one device (OtherDevice, a party's
            // guest per device): any session Jellyfin still keeps for it is this device's own, from a Mira that quit or
            // lost its network before Jellyfin noticed. It goes, or the guest would be refused until Jellyfin drops it
            // (Together lab, 2026-12-20: the party link opened again 18 s later). Not by its device id: Jellyfin 10.9 and
            // 10.10 key a WebSocket's session by the id in its address, whatever the token's device.
            var guest = Guid.Parse(invite!.UserId);
            var asked = new AuthenticationRequest
            {
                UserId = guest,
                Username = invite.Name,
                App = "Mira",
                // The guest's own Mira, which the group sees (GroupController), not the extension's.
                AppVersion = AppVersion() ?? Version,
                DeviceId = device,
                DeviceName = name,
                RemoteEndPoint = ClientAddress(),
            };
            MediaBrowser.Controller.Authentication.AuthenticationResult? result = null;
            for (var attempt = 1; result is null; attempt++)
            {
                foreach (var earlier in _sessions.Sessions.Where(x => x.UserId.Equals(guest)).ToList())
                {
                    try
                    {
                        await _sessions.ReportSessionEnded(earlier.Id).ConfigureAwait(false);
                    }
                    catch (Exception error) when (error is SynchronizationLockException or WebSocketException)
                    {
                        // Jellyfin 12.1 closing a WebSocket it is still using (its WebSocketController, 2026-12-21), or
                        // 10.10 one the guest's app just cut (« invalid state ('Aborted') », 2026-12-26): the guest was
                        // refused for it. If its session is still there after all, Jellyfin says so below.
                        _logger.LogDebug(error, "Mira: Jellyfin could not close the WebSocket of a guest's earlier session");
                    }
                }

                try
                {
                    result = await _sessions.AuthenticateDirect(asked).ConfigureAwait(false);
                }
                catch (MediaBrowser.Controller.Net.SecurityException) when (attempt < 3)
                {
                    // A request still under way with the earlier token puts its session back between the two: Jellyfin
                    // logs a WebSocket's session only once it has answered 101 (web.yml on 10.9 and 10.10, 2026-12-21:
                    // « at their maximum number of sessions » right after the guest's socket). Ended again, asked again.
                    await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
                }
            }

            token = result.AccessToken;
            userId = result.User?.Id.ToString("N");
            serverId = result.ServerId;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Jellyfin's own refusals (the account gone, too many sessions) and any change of its API.
            _logger.LogWarning(error, "Mira: Jellyfin did not open the session of a guest");
        }

        if (string.IsNullOrEmpty(token) || userId is null)
        {
            return Refuse(StatusCodes.Status502BadGateway, "Jellyfin n’a pas ouvert la séance. Réessaie dans un instant.");
        }

        if (!Plugin.Invites.Opened(invite!.Id, device, name, token))
        {
            await JellyfinLoopback.CallAsync(client, Roots(), HttpMethod.Post, "Sessions/Logout", [("Authorization", Authorization(name, device, token, AppVersion()))], null, CancellationToken.None).ConfigureAwait(false);
            return Refuse(StatusCodes.Status404NotFound, "Ce lien ne marche plus : demande-en un nouveau à la personne qui t’a invité.");
        }

        Response.Headers.CacheControl = "no-store";
        return new JsonResult(new { token, userId, userName = invite.Name, serverId, host = invite.HostName });
    }

    /// <summary>Jellyfin, for the guest's page: a route of <see cref="GuestRoutes"/>, or 404.</summary>
    [AcceptVerbs("GET", "HEAD", "POST", "DELETE")]
    [Route("{**path}")]
    public async Task<IActionResult> Relay(string? path, CancellationToken cancellationToken)
    {
        var rest = path ?? "";
        var access = GuestRoutes.For(Request.Method, rest, name => Request.Query.TryGetValue(name, out var value) ? value.ToString() : null);
        if (access == GuestRoutes.Access.None)
        {
            return NotFound();
        }

        GuestInvite? invite = null;
        string? token = null;
        if (access != GuestRoutes.Access.Public)
        {
            var tokens = Tokens(Request).Distinct(StringComparer.Ordinal).ToList();
            invite = tokens.Count == 1 ? Plugin.Invites.ByToken(tokens[0]) : null;
            if (invite?.Device is null)
            {
                return Unauthorized();
            }

            token = tokens[0];
        }

        // A title: only the one the guest's group plays (its series and episodes with it), whatever else the account sees.
        if (access == GuestRoutes.Access.Title
            && !(GuestRoutes.Titles(rest, name => Request.Query.TryGetValue(name, out var value) ? value.ToString() : null) is { } named
                && _titles.Allows(invite!.UserId, invite.Device!, named)))
        {
            return NotFound();
        }

        byte[]? body = null;
        if (Request.ContentLength > MaxBody)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        if (HttpMethods.IsPost(Request.Method))
        {
            using var copy = new MemoryStream();
            await Request.Body.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
            if (copy.Length > MaxBody)
            {
                return StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            body = copy.ToArray();
        }

        var auth = invite is null ? null : Authorization(invite.DeviceName ?? "Mira", invite.Device!, token, AppVersion());
        var query = Query(invite?.Device, token);
        using var client = _clients.CreateClient();
        client.Timeout = Timeout.InfiniteTimeSpan;
        switch (access)
        {
            case GuestRoutes.Access.Groups:
            {
                var (status, text) = await JellyfinLoopback.CallAsync(client, Roots(), HttpMethod.Get, "SyncPlay/List", [("Authorization", auth!)], null, cancellationToken).ConfigureAwait(false);
                if (status != (int)HttpStatusCode.OK)
                {
                    return StatusCode(status);
                }

                var groups = await HostGroupsAsync(client, invite!, text, cancellationToken).ConfigureAwait(false);
                var mine = new JsonArray([.. groups.Select(x => x.DeepClone())]);
                return Content(mine.ToJsonString(), "application/json; charset=utf-8");
            }
            case GuestRoutes.Access.Group:
            {
                var (status, text) = await JellyfinLoopback.CallAsync(client, Roots(), HttpMethod.Get, rest + query, [("Authorization", auth!)], null, cancellationToken).ConfigureAwait(false);
                JsonNode? group = null;
                try { group = status == (int)HttpStatusCode.OK ? JsonNode.Parse(text) : null; }
                catch (JsonException) { group = null; }
                if (group is null || (await HostGroupsAsync(client, invite!, $"[{text}]", cancellationToken).ConfigureAwait(false)).Count == 0)
                {
                    return status is (int)HttpStatusCode.OK or (int)HttpStatusCode.NotFound ? NotFound() : StatusCode(status);
                }

                return Content(text, "application/json; charset=utf-8");
            }
            case GuestRoutes.Access.Join:
            {
                string? wanted = null;
                try { wanted = JsonNode.Parse(body ?? [])?["GroupId"]?.GetValue<string>(); }
                catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException) { wanted = null; }
                var (status, text) = await JellyfinLoopback.CallAsync(client, Roots(), HttpMethod.Get, "SyncPlay/List", [("Authorization", auth!)], null, cancellationToken).ConfigureAwait(false);
                if (status != (int)HttpStatusCode.OK)
                {
                    return StatusCode(status);
                }

                if (wanted is null || !(await HostGroupsAsync(client, invite!, text, cancellationToken).ConfigureAwait(false)).Any(x => SameId(x["GroupId"]?.GetValue<string>(), wanted)))
                {
                    return NotFound();
                }

                break;
            }
        }

        return await ForwardAsync(client, rest + query, auth, body, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The request passed on to Jellyfin, its answer streamed back (a playlist rewritten for the gateway).</summary>
    private async Task<IActionResult> ForwardAsync(HttpClient client, string pathAndQuery, string? auth, byte[]? body, CancellationToken cancellationToken)
    {
        var method = new HttpMethod(Request.Method);
        foreach (var root in Roots())
        {
            using var message = new HttpRequestMessage(method, new Uri(root + pathAndQuery));
            message.Headers.TryAddWithoutValidation(JellyfinLoopback.Header, JellyfinLoopback.Secret);
            if (auth is not null)
            {
                message.Headers.TryAddWithoutValidation("Authorization", auth);
            }

            foreach (var name in Passed)
            {
                if (Request.Headers.TryGetValue(name, out var value))
                {
                    message.Headers.TryAddWithoutValidation(name, value.ToString());
                }
            }

            if (body is not null)
            {
                message.Content = new ByteArrayContent(body);
                if (Request.ContentType is { } type)
                {
                    message.Content.Headers.TryAddWithoutValidation("Content-Type", type);
                }
            }

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(HeadersWithin);
            HttpResponseMessage response;
            try
            {
                response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            }
            catch (HttpRequestException)
            {
                continue;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                continue;
            }

            using (response)
            {
                // The answer started: it streams as long as the guest reads it.
                limit.CancelAfter(Timeout.InfiniteTimeSpan);
                Response.StatusCode = (int)response.StatusCode;
                foreach (var name in Returned)
                {
                    if (response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values))
                    {
                        Response.Headers[name] = values.ToArray();
                    }
                }

                Response.Headers.XContentTypeOptions = "nosniff";
                var type = response.Content.Headers.ContentType?.ToString();
                if (type is not null)
                {
                    Response.ContentType = type;
                }

                if (type is not null && type.Contains("mpegurl", StringComparison.OrdinalIgnoreCase))
                {
                    var text = GuestRoutes.Playlist(await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false), Request.PathBase);
                    var bytes = Encoding.UTF8.GetBytes(text);
                    Response.ContentLength = bytes.Length;
                    await Response.Body.WriteAsync(bytes, limit.Token).ConfigureAwait(false);
                    return new EmptyResult();
                }

                if (response.Content.Headers.ContentLength is { } length)
                {
                    Response.ContentLength = length;
                }

                if (!HttpMethods.IsHead(Request.Method))
                {
                    try
                    {
                        await using var stream = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
                        await stream.CopyToAsync(Response.Body, limit.Token).ConfigureAwait(false);
                    }
                    catch (Exception error) when (error is IOException or HttpRequestException || (error is OperationCanceledException && cancellationToken.IsCancellationRequested))
                    {
                        // The guest went (a seek, the player closed), or Jellyfin stopped the stream: the answer ends here.
                        HttpContext.Abort();
                    }
                }

                return new EmptyResult();
            }
        }

        return StatusCode(StatusCodes.Status502BadGateway);
    }

    /// <summary>The host's groups among Jellyfin's list (a JSON array): those named after them, or with them in it.</summary>
    /// <summary>
    /// The groups of the guest's host among these (« SyncPlay/List »). None: the host may have been renamed in Jellyfin since
    /// the guest came. Their name is asked for again, once a minute at most, and kept.
    /// </summary>
    private async Task<IReadOnlyList<JsonNode>> HostGroupsAsync(HttpClient client, GuestInvite invite, string text, CancellationToken cancellationToken)
    {
        JsonNode? list;
        try { list = JsonNode.Parse(text); }
        catch (JsonException) { list = null; }
        if (list is not JsonArray { Count: > 0 } groups)
        {
            return [];
        }

        List<JsonNode> Of(string host) => [.. groups.Where(x => GuestRoutes.HostsGroup(x, host)).Select(x => x!)];
        var found = Of(invite.HostName);
        if (found.Count > 0 || Plugin.Invites.Key is not { } key || (NamesAsked.TryGetValue(invite.HostId, out var asked) && DateTimeOffset.UtcNow - asked < TimeSpan.FromMinutes(1)))
        {
            return found;
        }

        NamesAsked[invite.HostId] = DateTimeOffset.UtcNow;
        if (await GuestAccounts.NameAsync(client, Roots(), key, invite.HostId, cancellationToken).ConfigureAwait(false) is not { } name || name == invite.HostName)
        {
            return found;
        }

        Plugin.Invites.HostNamed(invite.HostId, name);
        return Of(name);
    }

    /// <summary>When the name of each host was last asked of Jellyfin (<see cref="HostGroupsAsync"/>).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> NamesAsked = new(StringComparer.OrdinalIgnoreCase);

    private static bool SameId(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Replace("-", "", StringComparison.Ordinal), b.Replace("-", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The query as it goes on: its session once, as ApiKey (Jellyfin writes it into the addresses of its playlists,
    /// which the player asks for next), and the device of the link wherever a device is named, so that no request
    /// speaks for another device (its conversions, its sessions).
    /// </summary>
    private string Query(string? device, string? token)
    {
        var pairs = Request.Query
            .Where(x => !x.Key.Equals("ApiKey", StringComparison.OrdinalIgnoreCase) && !x.Key.Equals("api_key", StringComparison.OrdinalIgnoreCase))
            .SelectMany(x => x.Value.Select(value => new KeyValuePair<string, string?>(x.Key, device is not null && x.Key.Equals("deviceId", StringComparison.OrdinalIgnoreCase) ? device : value)));
        if (token is not null)
        {
            pairs = pairs.Append(new KeyValuePair<string, string?>("ApiKey", token));
        }

        return QueryString.Create(pairs).ToString();
    }

    /// <summary>Every session token the request carries, in any of the places and ways Jellyfin reads one (<see cref="SessionTokens"/>).</summary>
    internal static IEnumerable<string> Tokens(HttpRequest request) =>
        SessionTokens.Of(name => request.Headers[name].ToArray(), name => request.Query[name].ToArray());

    [GeneratedRegex("^[A-Za-z0-9_-]{16,64}$")]
    private static partial Regex DeviceRule();

    /// <summary>The device as the host's lists name it: « iPhone », « Chrome »… (Mira web's names), never more.</summary>
    private static string DeviceName(string? name)
    {
        var clean = new string((name ?? "").Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '.').Take(30).ToArray()).Trim();
        return clean.Length == 0 ? "Navigateur" : clean;
    }

    // The device's name escaped, as Jellyfin's own clients send it (Jellyfin unescapes it): an HTTP header takes ASCII
    // only, and « Téléphone de Léa » as it is made the request fail before it left.
    // The version is the guest's app's own; not said (a stream, asked by its address alone), it is left out: Jellyfin
    // keeps the one this session last gave.
    private static string Authorization(string device, string deviceId, string? token, string? version) =>
        $"MediaBrowser Client=\"Mira\", Device=\"{Uri.EscapeDataString(device)}\", DeviceId=\"{deviceId}\"" + (version is null ? "" : $", Version=\"{version}\"") + (token is null ? "" : $", Token=\"{token}\"");

    /// <summary>The version of Mira the guest's app says in this request; null when it says none.</summary>
    private string? AppVersion() => GuestRoutes.AppVersion([.. Request.Headers.Authorization, .. Request.Headers["X-Emby-Authorization"]]);

    /// <summary>
    /// Where the request comes from, for the tries counted: the visitor's address that Tailscale Funnel (or any proxy
    /// on this computer) gives, else the connection's.
    /// </summary>
    private string ClientAddress()
    {
        var remote = HttpContext.Connection.RemoteIpAddress;
        if (remote is not null && IPAddress.IsLoopback(remote) && Request.Headers.TryGetValue("X-Forwarded-For", out var forwarded))
        {
            var first = forwarded.ToString().Split(',')[0].Trim();
            if (first.Length > 0)
            {
                return first;
            }
        }

        return remote?.ToString() ?? "";
    }

    private ObjectResult Refuse(int status, string error)
    {
        Response.Headers.CacheControl = "no-store";
        return StatusCode(status, new { error = RelayText.For(error, French) });
    }

    private static readonly JsonSerializerOptions JsonWeb = new(JsonSerializerDefaults.Web);

    /// <summary>A link's code, or a party link's (<see cref="Party"/>), the device, its name, and the guest's own name for a party.</summary>
    private sealed record OpenBody(string? Code, string? Device, string? Name, string? Party = null, string? Guest = null);
}
