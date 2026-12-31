using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Mira.Core;
using Mira.Core.Subtitles;

namespace Mira.Jellyfin;

/// <summary>
/// « Sync automatically » of the player (Windows, Mac, iPhone), for anyone signed in who may play the title: the lines
/// of the subtitles on screen (sent by the app, whatever their source: a track of the file, a file on Jellyfin, a file
/// loaded from the device) aligned on a stretch of the video around where the player is (<see cref="SubtitleWindows"/>, often read already: <see cref="SubtitlePrefetch"/>): another
/// text track of the file, else its audio through Jellyfin's ffmpeg (<see cref="SubtitleReference"/>). The answer is a
/// shift and a speed for the player to apply; no subtitle file is written. Read from the file on the server, never sent
/// anywhere. One at a time on the server; the app gone, ffmpeg stops. « Sync the season » of the series page (2026-12-18)
/// asks the same for each subtitle track of each episode, with <c>keep</c>: the answer is then kept on the server
/// (<see cref="SubtitleSyncKept"/>, for an account that may manage subtitles) and every player applies it when that track
/// shows (<c>GET kept</c>).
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

    /// <summary>
    /// What the app sends: the title, where the player is (seconds), the subtitles' text, the track of Jellyfin shown if it
    /// is one; <c>Keep</c>: kept for every player (« Sync the season »: a track Jellyfin lists, by an account that may manage subtitles).
    /// </summary>
    public sealed record SyncBody(string? ItemId, double At, string? Subtitles, int? Stream, bool? Keep);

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
        // Kept for every account's players: a track Jellyfin lists, by an account allowed to change the title's subtitles
        // (asked before ffmpeg reads anything).
        MediaBrowser.Model.Entities.MediaStream? keep = null;
        if (body.Keep == true)
        {
            keep = streams.FirstOrDefault(s => s.Index == body.Stream && s.Type == MediaBrowser.Model.Entities.MediaStreamType.Subtitle);
            if (keep is null) return BadRequest();
            if (!await MayManageSubtitlesAsync(cancellationToken).ConfigureAwait(false)) return StatusCode(StatusCodes.Status403Forbidden);
        }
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
        if (SubtitleAlign.AlignEither(reference, speech.Second, cues, start, speech.Kind != "track", own) is not { } sync) return Answer(SyncAnswer.Not("no-speech", speech.Kind) with { Kept = kept });
        // Not sure: what an earlier run kept stays (a file changed since is no longer matched anyway: KeptTracks).
        var stored = keep is not null && sync.Confident && Remember(video.Id, path, streams, keep, sync);
        return Answer(new SyncAnswer(sync.Confident, sync.Confident && sync.Changes, Math.Round(sync.Shift.TotalSeconds, 3), sync.Ratio, speech.Kind, Math.Round(sync.Confidence, 2), null)
        { Kept = kept, Stored = stored, Fit = Math.Round(sync.Fit, 3), Chance = Math.Round(sync.Chance, 3), Gap = Math.Round(sync.Gap.TotalSeconds, 3), Lines = cues.Count, Halves = sync.Halves });
    }

    /// <summary>
    /// What « Sync the season » kept for these titles (their ids, joined by commas): each subtitle track Jellyfin lists now,
    /// by its index, with where its lines belong (shift in seconds, speed); a track whose file changed since is left out.
    /// For any signed-in account (numbers about titles whose ids it already has).
    /// </summary>
    [HttpGet("kept")]
    public IActionResult KeptTracks([FromQuery] string? ids)
    {
        var answer = new JsonObject();
        foreach (var id in (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).Take(300))
        {
            if (!Guid.TryParse(id, out var itemId) || itemId == Guid.Empty) continue;
            var kept = Plugin.SyncKept.Of(itemId);
            if (kept.Count == 0 || _library.GetItemById(itemId) is not Video { Path: { Length: > 0 } path } video) continue;
            var streams = _provider.Streams(video.Id);
            var tracks = new JsonArray();
            foreach (var stream in streams.Where(s => s.Type == MediaBrowser.Model.Entities.MediaStreamType.Subtitle))
            {
                if (Identity(path, streams, stream) is not { } identity || kept.FirstOrDefault(x => x.Key == identity.Key) is not { } found || !SubtitleSyncKept.Stands(found, Stamp(identity.File, path))) continue;
                tracks.Add(new JsonObject { ["stream"] = stream.Index, ["shift"] = found.Shift, ["ratio"] = found.Ratio });
            }
            if (tracks.Count > 0) answer[id] = tracks;
        }
        return Content(answer.ToJsonString(), "application/json");
    }

    /// <summary>Where a track was found to belong, kept for the file it was read from.</summary>
    private static bool Remember(Guid item, string videoPath, IReadOnlyList<MediaBrowser.Model.Entities.MediaStream> streams, MediaBrowser.Model.Entities.MediaStream track, SubtitleSync sync)
    {
        if (Identity(videoPath, streams, track) is not { } identity || Stamp(identity.File, videoPath) is not { } stamp) return false;
        try { Plugin.SyncKept.Keep(item, new SubtitleSyncKept.Track(identity.Key, stamp, Math.Round(sync.Shift.TotalSeconds, 3), sync.Ratio)); }
        catch (FileHeldException) { return false; }
        return true;
    }

    /// <summary>A track as <see cref="SubtitleSyncKept"/> knows it, and the file it is read from: the video's own by its number in the file, a file beside it by its name.</summary>
    private static (string Key, string File)? Identity(string videoPath, IReadOnlyList<MediaBrowser.Model.Entities.MediaStream> streams, MediaBrowser.Model.Entities.MediaStream track) =>
        track.IsExternal ? track.Path is { Length: > 0 } file ? (SubtitleSyncKept.Beside(file), file) : null
        : (SubtitleSyncKept.InFile(SubtitleReference.FileIndex(streams, track)), videoPath);

    private static string? Stamp(string path, string video)
    {
        try
        {
            var info = new System.IO.FileInfo(path);
            if (!info.Exists) return null;
            var stamp = SubtitleSyncKept.Stamp(info.LastWriteTimeUtc, info.Length);
            return path == video ? stamp : SubtitleSyncKept.Stamp(stamp, new System.IO.FileInfo(video).Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Whether the account of the request may change a title's subtitles (an administrator, or Jellyfin's « Manage subtitles »), asked on Jellyfin's own addresses with its token.</summary>
    private async Task<bool> MayManageSubtitlesAsync(CancellationToken cancellationToken)
    {
        var user = User.FindFirst("Jellyfin-UserId")?.Value;
        var token = GuestController.Tokens(Request).FirstOrDefault();
        if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(token)) return false;
        using var client = _clients.CreateClient();
        var (status, text) = await JellyfinLoopback.CallAsync(client, JellyfinLoopback.Roots(_host, Request.PathBase), HttpMethod.Get, $"Users/{Uri.EscapeDataString(user)}",
            [("Authorization", $"MediaBrowser Token=\"{token}\"")], null, cancellationToken, TimeSpan.FromSeconds(8)).ConfigureAwait(false);
        if (status != 200) return false;
        JsonNode? policy;
        try { policy = JsonNode.Parse(text)?["Policy"]; }
        catch (JsonException) { return false; }
        return Flag(policy?["IsAdministrator"]) || Flag(policy?["EnableSubtitleManagement"]);
        static bool Flag(JsonNode? value) => value is JsonValue v && v.TryGetValue<bool>(out var on) && on;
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
        /// <summary>Kept for every player (asked with <c>keep</c>, and sure).</summary>
        public bool Stored { get; init; }
        /// <summary>For measuring (tools/extension/sync-survey.mjs), not used by the apps: the share of the lines on speech once aligned, the share of the reference that is speech, what the starts of speech added to the shift (applied on the audio only), the lines aligned.</summary>
        public double Fit { get; init; }
        public double Chance { get; init; }
        public double Gap { get; init; }
        public int Lines { get; init; }
        public int Halves { get; init; }

        public static SyncAnswer Not(string reason, string? kind = null) => new(false, false, 0, 1, kind, 0, reason);
    }
}
