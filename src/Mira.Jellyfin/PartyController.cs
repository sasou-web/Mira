using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using MediaBrowser.Controller;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Mira.Jellyfin;

/// <summary>
/// « Ta party », the one link of « Regarder ensemble »: each account has its own, the same from one evening to the next,
/// which anyone opens. Its page (public, through Tailscale Funnel too) shows chat apps who invites and what they watch,
/// and offers Mira's apps (mira://party/…), which open it as a guest of its own for each device
/// (<see cref="GuestController"/>). The host's own calls (their link, a new one) need their session.
/// </summary>
[ApiController]
[Route("Mira/party")]
public sealed class PartyController : ControllerBase
{
    private readonly IHttpClientFactory _clients;
    private readonly IServerApplicationHost _host;

    public PartyController(IHttpClientFactory clients, IServerApplicationHost host)
    {
        _clients = clients;
        _host = host;
    }

    private bool French => RelayText.French(Request);
    private IEnumerable<string> Roots() => JellyfinLoopback.Roots(_host, Request.PathBase);
    private static GuestInvites Invites => Plugin.Invites;

    /// <summary>This account's party link, made the first time, with where it works and who it let in.</summary>
    [HttpGet("")]
    [Authorize]
    public Task<IActionResult> Mine(CancellationToken cancellationToken) => HostAsync(false, cancellationToken);

    /// <summary>This account's party link made again: the old one stops, its guests go.</summary>
    [HttpPost("new")]
    [Authorize]
    public Task<IActionResult> New(CancellationToken cancellationToken) => HostAsync(true, cancellationToken);

    private async Task<IActionResult> HostAsync(bool again, CancellationToken cancellationToken)
    {
        var session = GuestAccounts.SessionOf(Request);
        using var client = _clients.CreateClient();
        var (status, text) = await JellyfinLoopback.CallAsync(client, Roots(), HttpMethod.Get, "Users/Me", session, null, cancellationToken).ConfigureAwait(false);
        var me = status == (int)HttpStatusCode.OK ? GuestAccounts.Parse(text) : null;
        if (GuestAccounts.Text(me?["Id"]) is not { } id)
        {
            return status == (int)HttpStatusCode.Unauthorized ? Unauthorized() : Refuse(StatusCodes.Status502BadGateway, "Jellyfin n’a pas répondu. Réessaie dans un instant.");
        }

        if (Invites.All().Any(x => SameId(x.UserId, id)))
        {
            return Refuse(StatusCodes.Status403Forbidden, "Un invité ne peut pas inviter.");
        }

        if (me?["Policy"]?["IsAdministrator"]?.GetValue<bool>() == true)
        {
            await GuestAccounts.KeepKeyAsync(client, Roots(), session, cancellationToken).ConfigureAwait(false);
        }

        if (Invites.Key is null)
        {
            return Refuse(StatusCodes.Status409Conflict, "Un administrateur de ce Jellyfin doit d’abord ouvrir Regarder ensemble dans Mira une fois.");
        }

        var name = GuestAccounts.Text(me?["Name"]) ?? "";
        var party = again ? Invites.NewParty(id, name) : Invites.PartyOf(id, name);
        if (again)
        {
            await GuestCleanup.SweepAsync(client, Roots(), GuestAccounts.WithKey(Invites.Key), cancellationToken).ConfigureAwait(false);
        }

        // Through Funnel when its address is set and lets only Mira through; else at this computer's own address.
        var address = Invites.Address;
        var tunnel = await InvitesController.TunnelAsync(Roots().ToList(), address, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), cancellationToken).ConfigureAwait(false);
        string origin, reach;
        if (address is not null && tunnel?.State is not TunnelCheck.State.Open)
        {
            (origin, reach) = (address, "internet");
        }
        else if (PartyPage.TailnetAddress(OwnAddresses()) is { } tailnet)
        {
            (origin, reach) = ($"http://{tailnet}:{_host.HttpPort}{Request.PathBase}", "tailnet");
        }
        else
        {
            (origin, reach) = (Home(), "home");
        }

        var note = reach switch
        {
            "internet" => "Ce lien ouvre ta party depuis Internet, pour tout le monde.",
            "tailnet" => "Ce lien ne marche que pour ceux qui sont sur ton réseau Tailscale. Pour qu’il marche partout : Réglages → Loin de chez toi → Invités d’une party, dans Mira sur le PC de Jellyfin.",
            _ => "Ce lien ne marche qu’à la maison. Pour qu’il marche partout : Réglages → Loin de chez toi → Invités d’une party, dans Mira sur le PC de Jellyfin.",
        };
        return Answer(new
        {
            code = party.Code,
            link = PartyPage.Link(origin, party.Code),
            appLink = PartyPage.AppLink(origin, party.Code, _host.SystemId),
            reach,
            // An address that lets too much through is the reason the link stays at home: said, rather than « open Funnel ».
            note = tunnel?.State is TunnelCheck.State.Open ? TunnelCheck.Text(tunnel, French) : RelayText.For(note, French),
            tunnel = tunnel is null ? null : new { state = tunnel.State.ToString().ToLowerInvariant(), text = TunnelCheck.Text(tunnel, French) },
            guests = Invites.Guests(party.Code).Select(x => new { id = x.Id, name = x.Name, device = x.DeviceName, used = x.Used }),
        });
    }

    /// <summary>
    /// The page of a party link, for anyone who has it: who invites and what they watch (Open Graph, for the card of a
    /// chat app), then « Open in Mira ». JSON for Mira's apps (Accept: application/json).
    /// </summary>
    [HttpGet("{code}")]
    [AllowAnonymous]
    public async Task<IActionResult> Page(string code, CancellationToken cancellationToken)
    {
        var party = await LiveAsync(Invites.Party(code), cancellationToken).ConfigureAwait(false);
        var watching = party is null ? null : await WatchingAsync(party, cancellationToken).ConfigureAwait(false);
        Response.Headers.CacheControl = "no-store";
        if (Request.Headers.Accept.Any(x => x?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true))
        {
            return party is null ? NotFound() : Answer(new { host = party.HostName, serverId = _host.SystemId, watching = watching?.Title });
        }

        var files = WebFiles.Current;
        if (!files.TryGet("party.html", out var file))
        {
            return NotFound();
        }

        var origin = Origin();
        // Its picture when Jellyfin has one, else Mira's logo: a show Jellyfin did not recognize has no poster.
        var pictured = party is not null && watching is not null && await PictureAsync(watching, cancellationToken).ConfigureAwait(false) is not null;
        var image = pictured ? $"{origin}/Mira/party/{party!.Code}/image" : $"{origin}/Mira/v/{files.Revision}/{Logo}";
        var html = PartyPage.Render(Encoding.UTF8.GetString(file.Content), new Dictionary<string, string?>
        {
            ["title"] = party is null ? "Mira" : PartyPage.Title,
            ["description"] = party is null ? "This party link no longer works." : PartyPage.Description(party.HostName, watching),
            ["image"] = image,
            // The page's own picture from its own address: Funnel's or not, never another origin than the page's.
            ["picture"] = new Uri(image).PathAndQuery,
            ["url"] = party is null ? "" : PartyPage.Link(origin, party.Code),
            ["host"] = party?.HostName,
            ["watching"] = watching?.Title,
            ["app"] = party is null ? "" : PartyPage.AppLink(origin, party.Code, _host.SystemId),
            ["state"] = party is null ? "gone" : "open",
        });
        Response.Headers.ContentSecurityPolicy = ContentPolicy.For(html);
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.StatusCode = party is null ? StatusCodes.Status404NotFound : StatusCodes.Status200OK;
        return Content(html, "text/html; charset=utf-8");
    }

    /// <summary>
    /// The poster of what the host is watching, for the card; Mira's logo when it has none, or when they stopped since the
    /// page was read (a chat app asks for it a moment later); 404 for a party that is over.
    /// </summary>
    [HttpGet("{code}/image")]
    [AllowAnonymous]
    public async Task<IActionResult> Image(string code, CancellationToken cancellationToken)
    {
        if (await LiveAsync(Invites.Party(code), cancellationToken).ConfigureAwait(false) is not { } party)
        {
            return NotFound();
        }

        var watching = await WatchingAsync(party, cancellationToken).ConfigureAwait(false);
        var picture = watching is null ? null : await PictureAsync(watching, cancellationToken).ConfigureAwait(false);
        if (picture is null && WebFiles.Current.TryGet(Logo, out var logo))
        {
            picture = (logo.Content, logo.ContentType);
        }

        if (picture is not var (bytes, type))
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "public, max-age=300";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(bytes, type);
    }

    /// <summary>Mira's logo among the extension's pages.</summary>
    private const string Logo = "img/apple-touch-icon.png";

    /// <summary>
    /// The picture of what is being watched, from Jellyfin: the show's poster, else the episode's own; null when it has
    /// neither, or when Jellyfin takes too long to draw it (the page never waits for a picture).
    /// </summary>
    private async Task<(byte[] Bytes, string Type)?> PictureAsync(PartyPage.Watching watching, CancellationToken cancellationToken)
    {
        using var client = _clients.CreateClient();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        foreach (var root in Roots())
        {
            try
            {
                foreach (var item in new[] { watching.ImageItemId, watching.Otherwise }.OfType<string>())
                {
                    using var response = await client.GetAsync(new Uri($"{root}Items/{item}/Images/Primary?maxWidth=600&quality=85"), limit.Token).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType is { } type && type.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                    {
                        return (await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false), type);
                    }
                }

                return null;
            }
            catch (HttpRequestException)
            {
                // Not listening there: the next address.
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// The party, unless Jellyfin no longer has its host's account: then gone (<see cref="GuestInvites.HostGone"/>), its
    /// guests with it, and null. Jellyfin unreachable or the key missing: the party as it is.
    /// </summary>
    private async Task<GuestParty?> LiveAsync(GuestParty? party, CancellationToken cancellationToken)
    {
        if (party is null || Invites.Key is not { } key)
        {
            return party;
        }

        using var client = _clients.CreateClient();
        if (!await GuestAccounts.GoneAsync(client, Roots(), key, party.HostId, cancellationToken).ConfigureAwait(false))
        {
            return party;
        }

        if (Invites.HostGone(party.HostId))
        {
            GuestCleanup.SweepLater(_clients, Roots(), key);
        }

        return null;
    }

    /// <summary>What the host is watching now, read with the plugin's key (no session of theirs is at hand).</summary>
    private async Task<PartyPage.Watching?> WatchingAsync(GuestParty party, CancellationToken cancellationToken)
    {
        if (Invites.Key is not { } key)
        {
            return null;
        }

        using var client = _clients.CreateClient();
        var (status, text) = await JellyfinLoopback.CallAsync(client, Roots(), HttpMethod.Get, "Sessions?activeWithinSeconds=600", GuestAccounts.WithKey(key), null, cancellationToken, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return status == (int)HttpStatusCode.OK ? PartyPage.WatchingOf(GuestAccounts.Parse(text), party.HostId) : null;
    }

    /// <summary>
    /// Where this page was opened: Funnel's address when the request came through it (Funnel speaks to Jellyfin in
    /// plain HTTP on this computer), else the address the request names.
    /// </summary>
    private string Origin() => Request.Headers.ContainsKey(GuestRoutes.FunnelHeader) && Invites.Address is { } address
        ? address
        : Asked();

    /// <summary>The address the request names, https behind Tailscale Serve or Funnel (<see cref="PartyPage.Origin"/>).</summary>
    private string Asked() => PartyPage.Origin(
        HttpContext.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote),
        Request.Headers["X-Forwarded-Proto"].FirstOrDefault(), Request.Headers["X-Forwarded-Host"].FirstOrDefault(),
        Request.Scheme, Request.Host.ToString(), Request.PathBase);

    /// <summary>This computer's address on its own network, as Jellyfin gives it.</summary>
    private string Home()
    {
        try
        {
            if (_host.GetApiUrlForLocalAccess(null, false) is { Length: > 0 } local)
            {
                return local.TrimEnd('/');
            }
        }
        catch (InvalidOperationException)
        {
            // No address for its own network.
        }

        return Asked();
    }

    private static IEnumerable<IPAddress> OwnAddresses()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces().Where(x => x.OperationalStatus == OperationalStatus.Up).SelectMany(x => x.GetIPProperties().UnicastAddresses).Select(x => x.Address)];
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    private static bool SameId(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Replace("-", "", StringComparison.Ordinal), b.Replace("-", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);

    private ContentResult Answer(object value)
    {
        Response.Headers.CacheControl = "no-store";
        return Content(JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web)), "application/json; charset=utf-8");
    }

    private ObjectResult Refuse(int status, string error)
    {
        Response.Headers.CacheControl = "no-store";
        return StatusCode(status, new { error = RelayText.For(error, French) });
    }
}
