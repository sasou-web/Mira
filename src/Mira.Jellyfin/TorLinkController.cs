using System.Text.Json;
using MediaBrowser.Controller;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Mira.Core.TorLink;

namespace Mira.Jellyfin;

/// <summary>
/// « Télécharger sur le PC serveur » (see <see cref="TorLinkRelay"/>), for Jellyfin's administrators and the accounts
/// an administrator let download (« Can download », <see cref="HomeFamily.CanDownload"/>): Jellyfin checks the account
/// of each request, then <see cref="TorLinkAccessAttribute"/> its role or that list. The agent's exchange (Mira for
/// Windows on the PC of Jellyfin, which runs the work) stays an administrator's only. Nobody else reaches these addresses.
/// </summary>
[ApiController]
[Authorize]
[TorLinkAccess]
[Route("Mira/torlink")]
public sealed class TorLinkController : ControllerBase
{
    // Jellyfin's own claim for the device of a request (its InternalClaimTypes.DeviceId).
    private const string DeviceClaim = "Jellyfin-DeviceId";
    private static JsonSerializerOptions Json => RemoteProtocol.Json;
    private static TorLinkRelay Relay => TorLinkRelay.Shared;

    /// <summary>Whether this request asks for French (see <see cref="RelayText"/>).</summary>
    private bool French => RelayText.French(Request);

    private readonly IHttpClientFactory _clients;
    private readonly IServerApplicationHost _host;

    public TorLinkController(IHttpClientFactory clients, IServerApplicationHost host)
    {
        _clients = clients;
        _host = host;
    }

    [HttpGet("")]
    public async Task<IActionResult> Status(CancellationToken cancellationToken)
    {
        // « Can download » carries « Manage subtitles »: given here to an account let download before it came with it.
        if (!User.HasClaim(System.Security.Claims.ClaimTypes.Role, "Administrator"))
        {
            using var client = _clients.CreateClient();
            await DownloadRights.TopUpAsync(client, JellyfinLoopback.Roots(_host, Request.PathBase), User.FindFirst("Jellyfin-UserId")?.Value, cancellationToken).ConfigureAwait(false);
        }

        return Answer(RelayText.For(Relay.Status(), French));
    }

    [HttpPost("search")]
    [RequestSizeLimit(16_384)]
    public async Task<IActionResult> Search(CancellationToken cancellationToken)
    {
        var body = await ReadAsync<SearchBody>(cancellationToken).ConfigureAwait(false);
        var (id, error) = Relay.Search(body?.Query, body?.Category);
        return id is null ? Refuse(error) : Answer(new { id });
    }

    [HttpGet("search/{id}")]
    public IActionResult SearchState(string id) => Relay.SearchState(id) is { } search ? Answer(RelayText.For(search, French)) : NotFound();

    [HttpPost("requests")]
    // A .torrent comes in base64: 4 MB at most (RemoteDownloads.MaxTorrent), a third more once encoded.
    [RequestSizeLimit(6 << 20)]
    public async Task<IActionResult> Ask(CancellationToken cancellationToken)
    {
        var body = await ReadAsync<RequestBody>(cancellationToken).ConfigureAwait(false);
        var (id, error) = Relay.Request(body?.Magnet, body?.Search, body?.Result, body?.Name, body?.Size, body?.Replace, body?.Torrent, body?.Missing, body?.Files);
        return id is null ? Refuse(error) : Answer(new { id });
    }

    /// <summary>« Coller un lien magnet »: the agent reads what a pasted link holds, before anything of it is downloaded.</summary>
    [HttpPost("look")]
    [RequestSizeLimit(16_384)]
    public async Task<IActionResult> Look(CancellationToken cancellationToken)
    {
        var body = await ReadAsync<LookBody>(cancellationToken).ConfigureAwait(false);
        var (id, error) = Relay.Look(body?.Magnet);
        return id is null ? Refuse(error) : Answer(new { id });
    }

    [HttpGet("look/{id}")]
    public IActionResult LookState(string id) => Relay.LookState(id) is { } look ? Answer(look with { Error = RelayText.For(look.Error, French) }) : NotFound();

    [HttpDelete("requests/{id}")]
    public IActionResult Cancel(string id) => Relay.Cancel(id) switch
    {
        true => NoContent(),
        false => Conflict(),
        null => NotFound(),
    };

    [HttpPost("control")]
    [RequestSizeLimit(4_096)]
    public async Task<IActionResult> Control(CancellationToken cancellationToken)
    {
        var body = await ReadAsync<ControlBody>(cancellationToken).ConfigureAwait(false);
        var (id, error) = Relay.Control(body?.Id, body?.Action);
        return id is null ? Refuse(error) : Answer(new { id });
    }

    /// <summary>« Suivre une série »: the series followed, without counting as a look at the Downloads page.</summary>
    [HttpGet("follows")]
    public IActionResult Follows() => Answer(RelayText.For(Relay.Follows(), French));

    [HttpPost("follows")]
    [RequestSizeLimit(4_096)]
    public async Task<IActionResult> Follow(CancellationToken cancellationToken)
    {
        var body = await ReadAsync<FollowBody>(cancellationToken).ConfigureAwait(false);
        var (id, error) = Relay.Follow(body?.SeriesId, body?.Name, body?.Query);
        return id is null ? Refuse(error) : Answer(new { id });
    }

    [HttpDelete("follows/{id}")]
    public IActionResult Unfollow(string id) => Relay.Unfollow(id) ? NoContent() : NotFound();

    [HttpPost("follows/{id}/check")]
    public IActionResult CheckNow(string id) => Relay.CheckNow(id) ? NoContent() : NotFound();

    /// <summary>Mira for Windows on the PC of Jellyfin: its report, and the work it leaves with.</summary>
    [HttpPost("agent")]
    [Authorize(Policy = "RequiresElevation")]
    [RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> Agent(CancellationToken cancellationToken)
    {
        var device = User.FindFirst(DeviceClaim)?.Value;
        if (string.IsNullOrEmpty(device))
        {
            return BadRequest();
        }

        var report = await ReadAsync<AgentReport>(cancellationToken).ConfigureAwait(false);
        return report is null ? BadRequest() : Answer(Relay.Exchange(device, report));
    }

    /// <summary>The body as <typeparamref name="T"/>; null when it is not that JSON.</summary>
    private async Task<T?> ReadAsync<T>(CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return await JsonSerializer.DeserializeAsync<T>(HttpContext.Request.Body, Json, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private ContentResult Answer(object value)
    {
        Response.Headers.CacheControl = "no-store";
        return Content(JsonSerializer.Serialize(value, Json), "application/json; charset=utf-8");
    }

    private ContentResult Refuse(string? error)
    {
        var result = Answer(new { error = RelayText.For(error, French) });
        result.StatusCode = StatusCodes.Status400BadRequest;
        return result;
    }

    private sealed record SearchBody(string? Query, string? Category);
    private sealed record RequestBody(string? Magnet, string? Search, string? Result, string? Name, long? Size, string? Replace, string? Torrent, MissingPlace? Missing = null, List<int>? Files = null);
    private sealed record LookBody(string? Magnet);
    private sealed record ControlBody(string? Id, string? Action);
    private sealed record FollowBody(string? SeriesId, string? Name, string? Query);
}
