using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Mira.Core.TorLink;
using Mira.Jellyfin.LivePlay;

namespace Mira.Jellyfin;

/// <summary>
/// « Watch now » (<see cref="WatchNow"/>, <see cref="TorLinkRelay"/>): asked, followed and stopped by the apps of the same
/// accounts as the Downloads page (<see cref="TorLinkAccessAttribute"/>), each only its own (an administrator any); the
/// file served from the pieces that have arrived only: a read past them waits for them (<see cref="Patience"/>), never
/// gets the zeros of a sparse file. The agent's exchange stays an administrator's only.
/// </summary>
[ApiController]
[Authorize]
[TorLinkAccess]
[Route("Mira/live")]
public sealed class LiveController(LiveStreams streams) : ControllerBase
{
    private const string DeviceClaim = "Jellyfin-DeviceId";
    private const string UserClaim = "Jellyfin-UserId";
    /// <summary>A read stays open this long for a piece that hasn't arrived, then ends (the player asks again, and says it waits).</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static TorLinkRelay Relay => TorLinkRelay.Shared;
    private string? Account => User.FindFirst(UserClaim)?.Value?.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
    private bool Administrator => User.HasClaim(ClaimTypes.Role, "Administrator");
    private bool French => RelayText.French(Request);

    [HttpPost("")]
    [RequestSizeLimit(32_768)]
    public async Task<IActionResult> Start(CancellationToken cancellationToken)
    {
        var body = await ReadAsync<StartBody>(cancellationToken).ConfigureAwait(false);
        var (id, error) = body?.Download is { } download ? Relay.LiveStartDownload(Account, download, body.Season, body.Episode, body.Runtime)
            : body?.Releases is { } releases
            ? Relay.LiveStartReleases(Account, Administrator, releases, body.Season, body.Episode, body.Runtime, body.SeriesId, body.Kind)
            : Relay.LiveStart(Account, body?.Search, body?.Hits, body?.Season, body?.Episode, body?.Runtime, body?.SeriesId);
        return id is null ? Refuse(error) : Answer(new { id });
    }

    [HttpGet("{id:regex(^[[0-9a-f]]{{32}}$)}")]
    public IActionResult State(string id) => Relay.LiveStateOf(id, Account, Administrator) is { } state
        ? Answer(state with { Error = RelayText.For(state.Error, French), Seconds = streams.Arrived(id) }) : NotFound();

    [HttpPost("{id:regex(^[[0-9a-f]]{{32}}$)}/{order:regex(^(next|stop|keep|delete)$)}")]
    public IActionResult Order(string id, string order) => Relay.LiveOrder(id, Account, Administrator, order) switch
    {
        true => NoContent(),
        false => Conflict(),
        null => NotFound(),
    };

    /// <summary>The file, as far as it has arrived: a Range from where the player is, served as pieces arrive.</summary>
    [HttpGet("{id:regex(^[[0-9a-f]]{{32}}$)}/file")]
    public Task File(string id, CancellationToken cancellationToken)
    {
        var (account, administrator) = (Account, Administrator);
        return LiveBytes.SendAsync(HttpContext, () => Relay.LiveFile(id, account, administrator), Patience, TimeSpan.Zero, cancellationToken);
    }

    /// <summary>Mira for Windows on the PC of Jellyfin: its « Watch now » reports, and the work it leaves with.</summary>
    [HttpPost("agent")]
    [Authorize(Policy = "RequiresElevation")]
    [RequestSizeLimit(1_000_000)]
    public async Task<IActionResult> Agent(CancellationToken cancellationToken)
    {
        var device = User.FindFirst(DeviceClaim)?.Value;
        if (string.IsNullOrEmpty(device)) return BadRequest();
        var report = await ReadAsync<LiveAgentReport>(cancellationToken).ConfigureAwait(false);
        return report is null ? BadRequest() : Answer(Relay.LiveExchange(device, report));
    }

    private async Task<T?> ReadAsync<T>(CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return await JsonSerializer.DeserializeAsync<T>(HttpContext.Request.Body, RemoteProtocol.Json, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private ContentResult Answer(object value)
    {
        Response.Headers.CacheControl = "no-store";
        return Content(JsonSerializer.Serialize(value, RemoteProtocol.Json), "application/json; charset=utf-8");
    }

    private ContentResult Refuse(string? error)
    {
        var result = Answer(new { error = RelayText.For(error, French) });
        result.StatusCode = StatusCodes.Status400BadRequest;
        return result;
    }

    private sealed record StartBody(string? Search, List<string>? Hits, int? Season, int? Episode, long? Runtime, string? SeriesId, List<LiveRelease>? Releases = null, string? Kind = null, string? Download = null);
}
