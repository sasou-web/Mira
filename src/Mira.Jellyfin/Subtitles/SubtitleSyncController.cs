using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Mira.Core.Subtitles;

namespace Mira.Jellyfin;

/// <summary>
/// « Sync automatically » of the player (Windows, Mac, iPhone), for anyone signed in who may play the title: the lines
/// of the subtitles on screen (sent by the app, whatever their source: a track of the file, a file on Jellyfin, a file
/// loaded from the device) aligned on a stretch of the video around where the player is (<see cref="SubtitleWindows"/>, often read already: <see cref="SubtitlePrefetch"/>): another
/// text track of the file, else its audio through Jellyfin's ffmpeg (<see cref="SubtitleReference"/>). The answer is a
/// shift and a speed for the player to apply; nothing is written. Read from the file on the server, never sent
/// anywhere. One at a time on the server; the app gone, ffmpeg stops.
/// </summary>
[ApiController]
[Authorize]
[Route("Mira/subtitles/sync")]
public sealed class SubtitleSyncController : ControllerBase
{
    private static readonly SemaphoreSlim One = new(1, 1);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ILibraryManager _library;
    private readonly IMediaEncoder _encoder;
    private readonly IHttpClientFactory _clients;
    private readonly IServerApplicationHost _host;
    private readonly MiraSubtitleProvider _provider;

    public SubtitleSyncController(ILibraryManager library, IMediaSourceManager mediaSources, IMediaEncoder encoder, IHttpClientFactory clients, IServerApplicationHost host,
        Microsoft.Extensions.Logging.ILogger<MiraSubtitleProvider> logger)
    {
        _library = library; _encoder = encoder; _clients = clients; _host = host;
        _provider = new MiraSubtitleProvider(library, mediaSources, clients, logger);
    }

    /// <summary>What the app sends: the title, where the player is (seconds), the subtitles' text, the file's track shown if it is one.</summary>
    public sealed record SyncBody(string? ItemId, double At, string? Subtitles, int? Stream);

    [HttpPost("")]
    [RequestSizeLimit(32_000_000)]
    public async Task<IActionResult> Sync(CancellationToken cancellationToken)
    {
        SyncBody? body;
        try { body = await JsonSerializer.DeserializeAsync<SyncBody>(Request.Body, Json, cancellationToken).ConfigureAwait(false); }
        catch (JsonException) { body = null; }
        if (body is null || !Guid.TryParse(body.ItemId, out var itemId) || itemId == Guid.Empty || string.IsNullOrWhiteSpace(body.Subtitles) || !double.IsFinite(body.At)) return BadRequest();
        // Dialogue only: an anime's track carries its signs as thousands of lines a frame long (and over 4 MB: the limit
        // above was 4 MB until 2026-12-07, Attack on Titan refused with a 500).
        var cues = SubtitleAlign.Dialogue(SubtitleText.Parse(body.Subtitles));
        if (cues.Count == 0) return Answer(SyncAnswer.Not("no-lines"));

        // As Jellyfin would answer this account: a title it cannot see is one that does not exist.
        if (!await VisibleAsync(itemId, cancellationToken).ConfigureAwait(false) || _library.GetItemById(itemId) is not Video { Path: { Length: > 0 } path } video
            || video.RunTimeTicks is not > 0 || !System.IO.File.Exists(path)) return NotFound();
        if (FfmpegPath.Resolve(_encoder.EncoderPath) is not { } ffmpeg) return Answer(SyncAnswer.Not("no-reference"));

        var duration = TimeSpan.FromTicks(video.RunTimeTicks.Value);
        var at = TimeSpan.FromSeconds(Math.Clamp(body.At, 0, duration.TotalSeconds));
        var streams = _provider.Streams(video.Id);
        var key = SubtitleWindows.Key(video.Id, path, System.IO.File.GetLastWriteTimeUtc(path), SubtitleReference.Track(streams, body.Stream)?.Index ?? -1);

        // A stretch read in the background when the title started (SubtitlePrefetch), or by an earlier press: at once.
        SubtitleWindows.Speech? speech = null;
        var start = TimeSpan.Zero;
        var kept = false;
        if (Kept.Find(key, at, duration) is { } found)
        {
            kept = found.Read.IsCompleted;
            speech = await found.Read.WaitAsync(cancellationToken).ConfigureAwait(false);
            start = found.Start;
        }
        if (speech?.Frames is null)
        {
            // Read now, as before; a background read of another stretch gives way.
            kept = false;
            var (from, length) = SubtitleWindows.Window(at, duration);
            start = from;
            Kept.StopBackground();
            speech = await Kept.Add(key, from, length, duration, () => ReadAsync(ffmpeg, path, streams, from, length, body.Stream, false, cancellationToken))
                .WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (speech?.Frames is not { } reference) return Answer(SyncAnswer.Not("no-reference"));
        // The track shown is one inside the video (not a file beside it, nor one from the device): timed for it already.
        var own = body.Stream is { } shown && streams.Any(s => s.Index == shown && !s.IsExternal && s.Type == MediaBrowser.Model.Entities.MediaStreamType.Subtitle);
        return SubtitleAlign.AlignEither(reference, speech.Second, cues, start, speech.Kind != "track", own) is { } sync
            ? Answer(new SyncAnswer(sync.Confident, sync.Confident && sync.Changes, Math.Round(sync.Shift.TotalSeconds, 3), sync.Ratio, speech.Kind, Math.Round(sync.Confidence, 2), null)
            { Kept = kept, Fit = Math.Round(sync.Fit, 3), Chance = Math.Round(sync.Chance, 3), Gap = Math.Round(sync.Gap.TotalSeconds, 3), Lines = cues.Count, Halves = sync.Halves })
            : Answer(SyncAnswer.Not("no-speech", speech.Kind) with { Kept = kept });
    }

    /// <summary>The stretches already read (<see cref="SubtitleWindows"/>), shared with <see cref="SubtitlePrefetch"/>.</summary>
    internal static readonly SubtitleWindows Kept = new();

    /// <summary>
    /// Reads one stretch of the video (<see cref="SubtitleReference"/>), one read at a time on the server;
    /// <paramref name="background"/>: at the lowest priority (someone is watching).
    /// </summary>
    internal static async Task<SubtitleWindows.Speech?> ReadAsync(string ffmpeg, string path, IReadOnlyList<MediaBrowser.Model.Entities.MediaStream> streams, TimeSpan start, TimeSpan length,
        int? besides, bool background, CancellationToken cancellationToken)
    {
        await One.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var reader = new SubtitleReference(ffmpeg, background);
            var frames = await reader.ReadAsync(path, streams, length, cancellationToken, start, besides).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new SubtitleWindows.Speech(frames, reader.Kind, reader.Second);
        }
        finally { One.Release(); }
    }

    /// <summary>Whether Jellyfin shows this title to the account of the request (asked on its own addresses, with the request's token).</summary>
    private async Task<bool> VisibleAsync(Guid itemId, CancellationToken cancellationToken)
    {
        var user = User.FindFirst("Jellyfin-UserId")?.Value;
        var token = GuestController.Tokens(Request).FirstOrDefault();
        if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(token)) return false;
        using var client = _clients.CreateClient();
        foreach (var root in JellyfinLoopback.Roots(_host, Request.PathBase))
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Get, new Uri($"{root}Items/{itemId:N}?userId={Uri.EscapeDataString(user)}"));
                message.Headers.TryAddWithoutValidation(JellyfinLoopback.Header, JellyfinLoopback.Secret);
                // Jellyfin 12 reads the token from Authorization only (X-Emby-Token is refused there).
                message.Headers.TryAddWithoutValidation("Authorization", $"MediaBrowser Token=\"{token}\"");
                using var response = await client.SendAsync(message, limit.Token).ConfigureAwait(false);
                return response.IsSuccessStatusCode;
            }
            catch (HttpRequestException) { }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
        }
        return false;
    }

    private ContentResult Answer(SyncAnswer answer) => Content(JsonSerializer.Serialize(answer, Json), "application/json");

    /// <summary>
    /// The answer: Confident (the lines found their place), Changes (worth applying: more than 40 ms or another speed),
    /// Shift in seconds and Ratio (time × Ratio + Shift: mpv's sub-speed and sub-delay), what the reference was made
    /// from (« track », « audio »), or why there is none (« no-lines », « no-reference », « no-speech »); Kept: the stretch
    /// was read already (the apps do not use it; check.mjs does).
    /// </summary>
    public sealed record SyncAnswer(bool Confident, bool Changes, double Shift, double Ratio, string? Kind, double Confidence,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason)
    {
        public bool Kept { get; init; }
        /// <summary>For measuring (tools/extension/sync-survey.mjs), not used by the apps: the share of the lines on speech once aligned, the share of the reference that is speech, what the starts of speech added to the shift (applied on the audio only), the lines aligned.</summary>
        public double Fit { get; init; }
        public double Chance { get; init; }
        public double Gap { get; init; }
        public int Lines { get; init; }
        public int Halves { get; init; }

        public static SyncAnswer Not(string reason, string? kind = null) => new(false, false, 0, 1, kind, 0, reason);
    }
}
