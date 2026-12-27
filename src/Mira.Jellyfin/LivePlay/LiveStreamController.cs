using System.IO;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Mira.Core.TorLink;

namespace Mira.Jellyfin.LivePlay;

/// <summary>
/// A video still arriving, for Apple's player (<see cref="LiveStreams"/>): asked by the same accounts as
/// <see cref="LiveController"/>, each its own « Watch now »; its playlists and segments carry the account's ApiKey in
/// their address, as Jellyfin's own do (Apple's player and an Apple TV send no header).
/// </summary>
[ApiController]
[Authorize]
[TorLinkAccess]
[Route("Mira/live")]
public sealed class LiveStreamController(LiveStreams streams) : ControllerBase
{
    private const string UserClaim = "Jellyfin-UserId";
    private const string PlaylistType = "application/vnd.apple.mpegurl";
    private const string One = "{id:regex(^[[0-9a-f]]{{32}}$)}/hls/{stream:regex(^[[0-9a-f]]{{32}}$)}";
    /// <summary>A subtitle not known after this long is sent without its lines, rather than hold the picture back.</summary>
    private static readonly TimeSpan SubtitlePatience = TimeSpan.FromSeconds(20);

    private string? Account => User.FindFirst(UserClaim)?.Value?.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
    private bool Administrator => User.HasClaim(ClaimTypes.Role, "Administrator");

    /// <summary>
    /// A stream for this device: what the video is made of and where to play it, written as Jellyfin's PlaybackInfo writes a
    /// source, so that the app reads both the same way. 409 while the start hasn't arrived.
    /// </summary>
    [HttpPost("{id:regex(^[[0-9a-f]]{{32}}$)}/stream")]
    [RequestSizeLimit(16_384)]
    public async Task<IActionResult> Open(string id, CancellationToken cancellationToken)
    {
        if (TorLinkRelay.Shared.LiveStateOf(id, Account, Administrator) is null) return NotFound();
        Asked? asked;
        try { asked = await JsonSerializer.DeserializeAsync<Asked>(Request.Body, RemoteProtocol.Json, cancellationToken).ConfigureAwait(false); }
        catch (JsonException) { return BadRequest(); }
        if (asked is null || asked.Bitrate < 0 || asked.Stage is < 0 or > 2 || !double.IsFinite(asked.From)) return BadRequest();
        LiveOpened opened;
        try { opened = await streams.OpenAsync(id, Account, new(asked.Device, asked.Bitrate, asked.Audio, asked.Subtitle, asked.Stage), Math.Max(0, asked.From), Request.PathBase, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested) { return new EmptyResult(); }
        if (opened is not { Id: { } stream, Media: { } media, Plan: { } plan })
        {
            var refused = Answer(new { error = RelayText.For(opened.Error, RelayText.French(Request)) });
            refused.StatusCode = opened.Status;
            return refused;
        }

        return Answer(new
        {
            id = stream,
            name = Path.GetFileNameWithoutExtension(TorLinkRelay.Shared.LiveFile(id, Account, Administrator)?.Path),
            container = media.Container.Split(',')[0],
            size = media.Size,
            bitrate = media.Bitrate,
            runTimeTicks = (long)(media.Duration * TimeSpan.TicksPerSecond),
            supportsDirectPlay = false,
            // As Jellyfin says « Direct Stream »: the picture as it is.
            supportsDirectStream = plan.CopiesVideo,
            transcodingUrl = $"/Mira/live/{id}/hls/{stream}/master.m3u8",
            transcodingSubProtocol = "hls",
            defaultAudioStreamIndex = plan.Audio?.Index,
            defaultSubtitleStreamIndex = plan.Burned?.Index,
            mediaStreams = media.Tracks.Where(x => x.Type != "Subtitle" || x.Text || x.Picture).Select(x => new
            {
                index = x.Index, type = x.Type, codec = x.Codec, language = x.Language, title = x.Title, isDefault = x.Default, isForced = x.Forced, isExternal = false,
                isTextSubtitleStream = x.Text, channels = x.Channels > 0 ? x.Channels : (int?)null, width = x.Width > 0 ? x.Width : (int?)null, height = x.Height > 0 ? x.Height : (int?)null,
                videoRangeType = x.Type != "Video" ? null : x.DolbyVision > 0 ? "DOVI" : x.Range switch { "PQ" => "HDR10", var range => range },
            }),
            chapters = media.Chapters.Select(x => new { startPositionTicks = (long)(x.Start * TimeSpan.TicksPerSecond), name = x.Name }),
        });
    }

    [HttpDelete(One)]
    public IActionResult Close(string id, string stream) => Mine(id) && streams.Close(id, stream) ? NoContent() : NotFound();

    /// <summary>MiraNames: how the app names the subtitles, as for a conversion by Jellyfin (<see cref="HlsController"/>).</summary>
    [HttpGet(One + "/master.m3u8")]
    public IActionResult Master(string id, string stream) =>
        Find(id, stream) is { } found ? Playlist(LivePlaylists.Master(found.Works.Plan, HlsPlaylists.Names(Request.Query["MiraNames"]), Key)) : NotFound();

    [HttpGet(One + "/main.m3u8")]
    public IActionResult Main(string id, string stream) =>
        Find(id, stream) is { } found ? Playlist(LivePlaylists.Media(found.Works.Starts, found.Works.Media.Duration, null, Key, found.From)) : NotFound();

    [HttpGet(One + "/sub{track:int:min(0)}.m3u8")]
    public IActionResult Subtitles(string id, string stream, int track) =>
        Find(id, stream) is { } found && found.Works.Plan.Subtitles.Any(x => x.Index == track)
            ? Playlist(LivePlaylists.Media(found.Works.Starts, found.Works.Media.Duration, track, Key)) : NotFound();

    [HttpGet(One + "/init.mp4")]
    public Task<IActionResult> Start(string id, string stream, CancellationToken cancellationToken) => WaitedAsync(id, stream, async found =>
        await found.StartAsync(cancellationToken).ConfigureAwait(false) is { } bytes ? File(bytes, "video/mp4") : Nothing(found));

    /// <summary>A segment, once it is made: it is waited for as long as Apple's player waits.</summary>
    [HttpGet(One + "/{segment:int:min(0)}.m4s")]
    public Task<IActionResult> Segment(string id, string stream, int segment, CancellationToken cancellationToken) => WaitedAsync(id, stream, async found =>
    {
        for (var tries = 0; tries < 2; tries++)
        {
            if (await found.SegmentAsync(segment, cancellationToken).ConfigureAwait(false) is not { } path) break;
            try
            {
                return File(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.Asynchronous), "video/iso.segment", true);
            }
            catch (IOException)
            {
                // Taken away in between (far behind by then): made again.
            }
        }

        return Nothing(found);
    });

    [HttpGet(One + "/sub{track:int:min(0)}_{segment:int:min(0)}.vtt")]
    public Task<IActionResult> Subtitle(string id, string stream, int track, int segment, CancellationToken cancellationToken) => WaitedAsync(id, stream, async found =>
        await found.SubtitleAsync(track, segment, SubtitlePatience, cancellationToken).ConfigureAwait(false) is { } text ? Content(text, "text/vtt", Encoding.UTF8) : NotFound());

    /// <summary>500 once ffmpeg failed each time, for the app to ask it another way; 404 past the end of the picture.</summary>
    private StatusCodeResult Nothing(LiveStream found) => StatusCode(found.Over ? StatusCodes.Status500InternalServerError : StatusCodes.Status404NotFound);

    /// <summary>What a stream answers once it has it; nothing when the player went elsewhere meanwhile (Jellyfin would log an error each time).</summary>
    private async Task<IActionResult> WaitedAsync(string id, string stream, Func<LiveStream, Task<IActionResult>> answer)
    {
        if (Find(id, stream) is not { } found) return NotFound();
        Response.Headers.CacheControl = "no-store";
        try { return await answer(found).ConfigureAwait(false); }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested) { return new EmptyResult(); }
    }

    private bool Mine(string id) => TorLinkRelay.Shared.LiveStateOf(id, Account, Administrator) is not null;
    private LiveStream? Find(string id, string stream) => Mine(id) ? streams.Find(id, stream) : null;

    /// <summary>The account's key, as it came, for the addresses of the playlist.</summary>
    private string Key
    {
        get
        {
            var key = Request.Query.FirstOrDefault(x => x.Key.Equals("ApiKey", StringComparison.OrdinalIgnoreCase) || x.Key.Equals("api_key", StringComparison.OrdinalIgnoreCase));
            return string.IsNullOrEmpty(key.Value) ? "" : $"?{key.Key}={Uri.EscapeDataString(key.Value.ToString())}";
        }
    }

    private ContentResult Playlist(string text)
    {
        Response.Headers.CacheControl = "no-cache";
        return Content(text, PlaylistType, Encoding.UTF8);
    }

    private ContentResult Answer(object value)
    {
        Response.Headers.CacheControl = "no-store";
        return Content(JsonSerializer.Serialize(value, RemoteProtocol.Json), "application/json; charset=utf-8");
    }

    private sealed record Asked(LiveDevice? Device = null, long Bitrate = 0, int? Audio = null, int? Subtitle = null, int Stage = 0, double From = 0);
}

/// <summary>
/// The file of a stream as ffmpeg reads it, for this server only: an address with a secret of 256 bits drawn for this
/// file, told to ffmpeg alone (<see cref="LiveStreams"/>); it dies with the « Watch now ».
/// </summary>
[ApiController]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("Mira/live/feed")]
public sealed class LiveFeedController(LiveStreams streams) : ControllerBase
{
    [HttpGet("{token:regex(^[[0-9a-f]]{{64}}$)}")]
    [HttpHead("{token:regex(^[[0-9a-f]]{{64}}$)}")]
    public Task Feed(string token, CancellationToken cancellationToken) => LiveBytes.SendAsync(HttpContext, () => streams.Feed(token), null, LiveStreams.Silence, cancellationToken);
}
