using System.Collections.Concurrent;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Mira.Jellyfin;

/// <summary>
/// The texts Jellyfin keeps out of a video put back under their tracks' numbers (<see cref="SubtitleExtracts"/>) before
/// anyone reads them: when a playback is asked for, when a subtitle track is, and when the title playing gets a subtitle
/// file (<see cref="SubtitleNews"/>), whoever put it there. Looked at once per title once its texts are kept, again after Jellyfin read
/// it again; while Jellyfin still takes the texts out of the video (minutes for a large one), until it is done. A title
/// already wrong before this extension heals the same way. Nothing here ever refuses a playback.
/// </summary>
public sealed class SubtitleNumbers : IHostedService, IAsyncActionFilter
{
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(500);
    /// <summary>A playback, or its viewers told, never waits longer; a track asked for waits until its text is right.</summary>
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(2);
    /// <summary>More than Jellyfin takes to read a whole video from its disk.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(15);
    private readonly object _one = new();
    private readonly ConcurrentDictionary<Guid, Lazy<Task>> _looked = new();
    private readonly ILibraryManager _library;
    private readonly IMediaSourceManager _sources;
    private readonly IServerConfigurationManager _config;
    private readonly IServerApplicationHost _host;
    private readonly ILogger<SubtitleNumbers> _logger;

    public SubtitleNumbers(ILibraryManager library, IMediaSourceManager sources, IServerConfigurationManager config, IServerApplicationHost host, ILogger<SubtitleNumbers> logger)
    {
        _library = library; _sources = sources; _config = config; _host = host; _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _library.ItemUpdated += OnItemUpdated;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _library.ItemUpdated -= OnItemUpdated;
        return Task.CompletedTask;
    }

    private void OnItemUpdated(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is Video video) _looked.TryRemove(video.Id, out _);
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context); ArgumentNullException.ThrowIfNull(next);
        var (controller, action) = context.ActionDescriptor is ControllerActionDescriptor { ControllerName: var name, ActionName: var method } ? (name, method) : ("", "");
        // One track: « Videos/{title}/{version}/Subtitles/{number}/… », before Jellyfin reads it.
        if (controller == "Subtitle" && HttpMethods.IsGet(context.HttpContext.Request.Method))
            foreach (var value in context.RouteData.Values.Where(x => x.Key.EndsWith("MediaSourceId", StringComparison.OrdinalIgnoreCase)))
                if (Guid.TryParse(value.Value?.ToString(), out var id))
                {
                    var looked = Looked(id);
                    if (looked.IsCompleted) continue;
                    var before = Subtitles(id); var asked = context.ActionArguments.Where(x => x.Key.EndsWith("index", StringComparison.OrdinalIgnoreCase)).Select(x => (Name: x.Key, Number: x.Value as int? ?? -1)).Where(x => x.Number >= 0).ToList();
                    // A file beside the video is given as it is: the one just added shows at once, whatever still comes out of the video.
                    if (asked.TrueForAll(x => SubtitleExtracts.AsItIs(before, x.Number))) continue;
                    try { await looked.WaitAsync(context.HttpContext.RequestAborted).ConfigureAwait(false); }
                    catch (OperationCanceledException) { context.Result = new EmptyResult(); return; }
                    // Another file may have come during the wait: the track asked for, under its number of now.
                    var now = Subtitles(id);
                    foreach (var (argument, number) in asked)
                        if (SubtitleExtracts.NumberNow(before, now, number) is { } moved) context.ActionArguments[argument] = moved;
                        else { context.Result = new NotFoundResult(); return; }
                }
        var done = await next().ConfigureAwait(false);
        // A playback: each version it offers, before the app has its answer (a conversion may draw the text itself).
        if (controller == "MediaInfo" && done.Result is ObjectResult { Value: PlaybackInfoResponse { MediaSources: { } versions } })
            foreach (var version in versions)
                if (Guid.TryParse(version.Id, out var id)) await FollowAsync(id).ConfigureAwait(false);
    }

    /// <summary>The kept texts of a title under their numbers of now, or soon: for a playback, or its viewers about to be told.</summary>
    public Task FollowAsync(Guid id) => Task.WhenAny(Looked(id), Task.Delay(Soon));
    private Task Looked(Guid id) => _looked.GetOrAdd(id, key => new Lazy<Task>(() => Task.Run(() => LookAsync(key)))).Value;

    private async Task LookAsync(Guid id)
    {
        try
        {
            // Its tracks read again each time: another file may come while Jellyfin still takes the texts out.
            SubtitleExtracts.Done done;
            for (var since = DateTime.UtcNow; (done = Look(id)) == SubtitleExtracts.Done.Busy && DateTime.UtcNow - since < Longest; await Task.Delay(Between).ConfigureAwait(false)) { }
            // Not while there is nothing: Jellyfin may be starting to take them out, under the numbers of a moment ago. Once they
            // went, it is: a video with an empty track never has all its texts, and each reader would wait and have it read again.
            if (done is SubtitleExtracts.Done.Empty or SubtitleExtracts.Done.Busy) _looked.TryRemove(id, out _);
        }
        catch (Exception ex)
        {
            _looked.TryRemove(id, out _);
            _logger.LogWarning(ex, "Mira: the subtitles Jellyfin keeps out of a video, not checked");
        }
    }

    private SubtitleExtracts.Done Look(Guid id)
    {
        // One at a time: a title looked at again, as another file came, while the first look still waits.
        lock (_one)
        {
            if (_library.GetItemById(id) is not Video { Path: { Length: > 0 } path } video || video.IsVirtualItem || !File.Exists(path)) return SubtitleExtracts.Done.Nothing;
            var streams = MiraSubtitleProvider.Streams(_sources, id);
            List<ExtractedTrack> tracks = [.. streams.Where(s => s.Type == MediaStreamType.Subtitle).Select(Track).OfType<ExtractedTrack>()];
            var subtitles = Path.Combine(_config.ApplicationPaths.DataPath, "subtitles"); var file = new FileInfo(path);
            var extracts = _host.ApplicationVersion >= new Version(10, 11) ? SubtitleExtracts.ByTitle(subtitles, id)
                // Files beside the video that went since may have been as many as that.
                : SubtitleExtracts.ByHash(subtitles, path, file.LastWriteTimeUtc, streams.Select(s => s.Index).DefaultIfEmpty().Max() + 40);
            var since = file.CreationTimeUtc > file.LastWriteTimeUtc ? file.CreationTimeUtc : file.LastWriteTimeUtc;
            var done = extracts.Follow(tracks, since, DateTime.UtcNow);
            if (done is SubtitleExtracts.Done.Moved or SubtitleExtracts.Done.Deleted)
                _logger.LogInformation("Mira: the tracks of {Title} changed number, the subtitles Jellyfin keeps out of it {Done}", video.Name, done == SubtitleExtracts.Done.Moved ? "follow" : "will be read again");
            return done;
        }
    }

    private List<(int Number, string? File)> Subtitles(Guid id) =>
        [.. MiraSubtitleProvider.Streams(_sources, id).Where(s => s.Type == MediaStreamType.Subtitle).Select(s => (s.Index, s.IsExternal ? s.Path ?? "" : null))];

    /// <summary>What Jellyfin takes out of a video for this track (SubtitleEncoder, 10.9 to 12.4); null for a track it leaves there.</summary>
    private static ExtractedTrack? Track(MediaStream stream)
    {
        var beside = stream.IsExternal;
        if (beside && stream.Path?.EndsWith(".mks", StringComparison.OrdinalIgnoreCase) != true) return null;
        var codec = stream.Codec ?? "";
        if (stream.IsTextSubtitleStream) return new(stream.Index, codec.ToLowerInvariant() is "ass" or "ssa" ? "." + codec.ToLowerInvariant() : ".srt", beside);
        if (codec.Equals("pgssub", StringComparison.OrdinalIgnoreCase)) return new(stream.Index, ".sup", beside);
        return codec.Contains("dvdsub", StringComparison.OrdinalIgnoreCase) || codec.Contains("vobsub", StringComparison.OrdinalIgnoreCase) ? new(stream.Index, ".mks", beside) : null;
    }
}
