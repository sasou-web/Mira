using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Mira.Jellyfin;

/// <summary>
/// « Sync automatically » ready before it is pressed: when someone starts a film or an episode that has subtitles, the
/// stretch of video the button would read (<see cref="SubtitleWindows.Ahead"/>) is read in the background and kept
/// (<see cref="SubtitleSyncController.Kept"/>), so that a press there answers in a second instead of the 7 to 38 s of
/// ffmpeg through the file (the Dell's USB drive, 2026-12-06: the 8 minutes of picture around the subtitles are read
/// too). As the playback goes on (its progress reports, or a jump), the next stretch is read before the player gets
/// there; what the player has just read is usually still in the server's memory, so this costs the drive little.
/// Never in the way of the picture: it waits until the player has filled its buffer (<see cref="Wait"/>, a few
/// seconds after a jump), never while paused, runs ffmpeg at the lowest priority, one read at a time on the server,
/// stops when that playback stops and gives way to a press that needs another stretch. Read from the file on the
/// server, kept in memory only, never sent anywhere.
/// </summary>
public sealed class SubtitlePrefetch : IHostedService, IDisposable
{
    /// <summary>After the start of a playback, before reading: the player's own reads first.</summary>
    private static readonly TimeSpan Wait = CheckTick.Or(TimeSpan.FromSeconds(20));
    /// <summary>After a progress report that leaves the stretch kept (a jump, or the player reaching its end).</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(5);

    private readonly ILibraryManager _library;
    private readonly ISessionManager _sessions;
    private readonly IMediaEncoder _encoder;
    private readonly MiraSubtitleProvider _provider;
    private readonly ILogger<SubtitlePrefetch> _logger;
    private readonly CancellationTokenSource _stop = new();
    /// <summary>The background read of each session (its id), stopped with its playback.</summary>
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new();

    public SubtitlePrefetch(ILibraryManager library, ISessionManager sessions, IMediaSourceManager mediaSources, IMediaEncoder encoder, IHttpClientFactory clients,
        ILogger<SubtitlePrefetch> logger, ILogger<MiraSubtitleProvider> providerLogger)
    {
        _library = library; _sessions = sessions; _encoder = encoder; _logger = logger;
        _provider = new MiraSubtitleProvider(library, mediaSources, clients, providerLogger);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _sessions.PlaybackStart += OnPlaybackStart;
        _sessions.PlaybackProgress += OnPlaybackProgress;
        _sessions.PlaybackStopped += OnPlaybackStopped;
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _sessions.PlaybackStart -= OnPlaybackStart;
        _sessions.PlaybackProgress -= OnPlaybackProgress;
        _sessions.PlaybackStopped -= OnPlaybackStopped;
        await _stop.CancelAsync().ConfigureAwait(false);
    }

    public void Dispose() => _stop.Dispose();

    private void OnPlaybackStart(object? sender, PlaybackProgressEventArgs e) => Start(e, Wait, restart: true);

    /// <summary>A progress report: the next stretch, if the one kept no longer covers the player (nothing while a read runs).</summary>
    private void OnPlaybackProgress(object? sender, PlaybackProgressEventArgs e)
    {
        if (!e.IsPaused) Start(e, Settle, restart: false);
    }

    private void Start(PlaybackProgressEventArgs e, TimeSpan wait, bool restart)
    {
        if (e.Item is not Video { IsVirtualItem: false, Path.Length: > 0 } video || e.Session?.Id is not { Length: > 0 } session || _stop.IsCancellationRequested) return;
        if (!restart && _running.ContainsKey(session)) return;
        CancellationTokenSource stop;
        try { stop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token); }
        catch (ObjectDisposedException) { return; }
        if (restart && _running.TryRemove(session, out var before)) Cancel(before);
        if (!_running.TryAdd(session, stop)) { stop.Dispose(); return; }
        _ = Task.Run(async () =>
        {
            try { await PrefetchAsync(video.Id, session, wait, stop.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _logger.LogWarning(ex, "Mira: subtitle stretch read in the background"); }
            finally
            {
                _running.TryRemove(new KeyValuePair<string, CancellationTokenSource>(session, stop));
                stop.Dispose();
            }
        }, CancellationToken.None);
    }

    private void OnPlaybackStopped(object? sender, PlaybackStopEventArgs e)
    {
        if (e.Session?.Id is { Length: > 0 } session && _running.TryRemove(session, out var stop)) Cancel(stop);
    }

    private static void Cancel(CancellationTokenSource stop)
    {
        try { stop.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private async Task PrefetchAsync(Guid itemId, string sessionId, TimeSpan wait, CancellationToken ct)
    {
        await Task.Delay(wait, ct).ConfigureAwait(false);
        // Still watching that title: where the player is now (a resumed film starts where it was left).
        if (_sessions.Sessions.FirstOrDefault(s => s.Id == sessionId) is not { NowPlayingItem: { } playing } session || playing.Id != itemId || session.PlayState?.IsPaused == true) return;
        if (_library.GetItemById(itemId) is not Video { Path: { Length: > 0 } path } video || video.RunTimeTicks is not > 0 || !System.IO.File.Exists(path)) return;
        var streams = _provider.Streams(video.Id);
        // Only a title that has subtitles (a track of its own or a file beside it): the others are never synced.
        if (!streams.Any(s => s.Type == MediaStreamType.Subtitle) || FfmpegPath.Resolve(_encoder.EncoderPath) is not { } ffmpeg) return;
        var duration = TimeSpan.FromTicks(video.RunTimeTicks.Value);
        var at = TimeSpan.FromTicks(Math.Clamp(session.PlayState?.PositionTicks ?? 0, 0, duration.Ticks));
        var key = SubtitleWindows.Key(video.Id, path, System.IO.File.GetLastWriteTimeUtc(path), SubtitleReference.Track(streams)?.Index ?? -1);
        var kept = SubtitleSyncController.Kept;
        if (kept.Find(key, at, duration) is not null && kept.Find(key, at + SubtitleWindows.Lead, duration) is not null) return;
        var (start, length) = SubtitleWindows.Ahead(at, duration);
        using var own = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var clock = Stopwatch.StartNew();
        var speech = await kept.Add(key, start, length, duration, () => SubtitleSyncController.ReadAsync(ffmpeg, path, streams, start, length, null, true, own.Token), own)
            .ConfigureAwait(false);
        if (speech?.Frames is not null)
            _logger.LogInformation("Mira: subtitle stretch {Start:hh\\:mm\\:ss} to {End:hh\\:mm\\:ss} of {Item} read in the background ({Kind}, {Seconds:0.0} s)",
                start, start + length, video.Name, speech.Kind, clock.Elapsed.TotalSeconds);
    }
}
