using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Mira.Core.TorLink;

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
public sealed class LiveController : ControllerBase
{
    private const string DeviceClaim = "Jellyfin-DeviceId";
    private const string UserClaim = "Jellyfin-UserId";
    /// <summary>A read stays open this long for a piece that hasn't arrived, then ends (the player asks again, and says it waits).</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(250);
    private const int Chunk = 256 * 1024;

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
        ? Answer(state with { Error = RelayText.For(state.Error, French) }) : NotFound();

    [HttpPost("{id:regex(^[[0-9a-f]]{{32}}$)}/{order:regex(^(next|stop|keep)$)}")]
    public IActionResult Order(string id, string order) => Relay.LiveOrder(id, Account, Administrator, order) switch
    {
        true => NoContent(),
        false => Conflict(),
        null => NotFound(),
    };

    /// <summary>The file, as far as it has arrived: a Range from where the player is, served as pieces arrive.</summary>
    [HttpGet("{id:regex(^[[0-9a-f]]{{32}}$)}/file")]
    public async Task File(string id, CancellationToken cancellationToken)
    {
        if (Relay.LiveFile(id, Account, Administrator) is not { } file)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var size = file.Pieces.FileSize;
        if (LiveRange.Parse(Request.Headers.Range.ToString(), size) is not { } range)
        {
            Response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
            Response.Headers.ContentRange = $"bytes */{size}";
            return;
        }

        FileStream stream;
        try
        {
            // qBittorrent still writes it: shared for writing and deleting (a « Stop and delete » never waits for a reader).
            stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, Chunk, FileOptions.Asynchronous);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Response.StatusCode = StatusCodes.Status409Conflict;
            return;
        }

        await using (stream.ConfigureAwait(false))
        {
            Response.StatusCode = range.Partial ? StatusCodes.Status206PartialContent : StatusCodes.Status200OK;
            Response.Headers.AcceptRanges = "bytes";
            Response.Headers.CacheControl = "no-store";
            if (range.Partial) Response.Headers.ContentRange = $"bytes {range.From}-{range.To}/{size}";
            Response.ContentLength = range.To - range.From + 1;
            Response.ContentType = LiveRange.ContentType(file.Path);
            if (HttpMethods.IsHead(Request.Method)) return;

            var buffer = new byte[Chunk];
            var position = range.From;
            var waited = TimeSpan.Zero;
            while (position <= range.To && !cancellationToken.IsCancellationRequested)
            {
                // Read again each time: the agent reports what has arrived every second.
                var pieces = Relay.LiveFile(id, Account, Administrator)?.Pieces;
                var ready = pieces?.Available(position) ?? 0;
                if (ready <= 0)
                {
                    if (waited >= Patience || pieces is null)
                    {
                        // Nothing more within the wait: the response ends short, the player asks again from there.
                        HttpContext.Abort();
                        return;
                    }

                    await Task.Delay(Step, cancellationToken).ConfigureAwait(false);
                    waited += Step;
                    continue;
                }

                waited = TimeSpan.Zero;
                var count = (int)Math.Min(Math.Min(ready, buffer.Length), range.To - position + 1);
                stream.Position = position;
                var read = await stream.ReadAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    HttpContext.Abort();
                    return;
                }

                await Response.Body.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                position += read;
            }
        }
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
