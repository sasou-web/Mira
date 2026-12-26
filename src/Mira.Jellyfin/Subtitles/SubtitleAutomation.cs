using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Controller.Session;
using MediaBrowser.Controller.Subtitles;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mira.Core;
using Mira.Core.Subtitles;

namespace Mira.Jellyfin;

/// <summary>
/// « Sous-titres automatiques » by itself: each film or episode added to the library waits in <see cref="SubtitleQueue"/>
/// for each language of the Réglages, and is tried by a loop of its own, once a minute, never while anyone is watching
/// something on Jellyfin. A try asks the sources through « Mira » (<see cref="MiraSubtitleProvider"/>), takes only what
/// is sure or good for the file (<see cref="SubtitleMatch.Automatic"/>), has Jellyfin write it where the library
/// keeps its subtitles and read the title again (<see cref="Reread"/>). With « Recaler » on (the default), a subtitle not made for this very file is aligned first on
/// when people speak in the video (<see cref="SubtitleReference"/>, <see cref="SubtitleAlign"/>): moved and sped up or
/// down when it needs it, and one that was only worth taking once aligned is taken only if it fits. Nothing good yet: tried again later; a source's quota
/// spent: everything waits for its reset, or for the sources to be set another way; no source answering: the same, for
/// <see cref="Rest"/>, the title kept as it was. Independent of Jellyfin's own « Télécharger les sous-titres » of each
/// library, which also goes through « Mira » when it is on.
/// </summary>
public sealed class SubtitleAutomation : IHostedService, IDisposable
{
    /// <summary>Titles searched per minute at most.</summary>
    private const int PerTick = 3;
    private static readonly TimeSpan Tick = CheckTick.Or(TimeSpan.FromMinutes(1));
    /// <summary>
    /// A title Jellyfin has not read yet (no length: its streams, embedded subtitles among them, are unknown), or an
    /// episode it has not numbered yet.
    /// </summary>
    private static readonly TimeSpan NotReadYet = TimeSpan.FromMinutes(10);
    /// <summary>No source set: nothing to ask, the titles wait.</summary>
    private static readonly TimeSpan NoSource = TimeSpan.FromHours(6);
    /// <summary>No source answered: none is asked for this long, <see cref="Refused"/> when they all refused the key or the account.</summary>
    private static readonly TimeSpan Rest = CheckTick.Or(TimeSpan.FromMinutes(10)), Refused = TimeSpan.FromHours(1);
    /// <summary>The title no source answered for: not tried, so nothing counted, and after the others.</summary>
    private static readonly TimeSpan NoAnswer = TimeSpan.FromHours(1);

    private readonly ILibraryManager _library;
    private readonly ISessionManager _sessions;
    private readonly ISubtitleManager _subtitles;
    private readonly IMediaEncoder _encoder;
    private readonly IProviderManager _providers;
    private readonly IFileSystem _fileSystem;
    private readonly MiraSubtitleProvider _provider;
    private readonly ILogger<SubtitleAutomation> _logger;
    private readonly CancellationTokenSource _stop = new();
    // Titles that arrived while the queue's or the settings' file was held by another program: added at the next tick.
    private readonly ConcurrentQueue<Guid> _late = new();
    private Task? _loop;
    private static readonly SubtitlePause Pause = new();

    public SubtitleAutomation(ILibraryManager library, ISessionManager sessions, ISubtitleManager subtitles, IMediaSourceManager mediaSources, IMediaEncoder encoder,
        IProviderManager providers, IFileSystem fileSystem, IHttpClientFactory clients, ILogger<SubtitleAutomation> logger, ILogger<MiraSubtitleProvider> providerLogger)
    {
        _library = library; _sessions = sessions; _subtitles = subtitles; _encoder = encoder; _providers = providers; _fileSystem = fileSystem; _logger = logger;
        _provider = new MiraSubtitleProvider(library, mediaSources, clients, providerLogger);
    }

    private static SubtitleQueue Queue => Plugin.SubtitleQueue;

    /// <summary>When the loop waits for a source's quota to come back (null: it does not).</summary>
    public static DateTimeOffset? PausedUntil => Pause.QuotaUntil(DateTimeOffset.UtcNow, Plugin.Subtitles.Current);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _library.ItemAdded += OnItemAdded;
        _library.ItemRemoved += OnItemRemoved;
        _loop = Task.Run(() => LoopAsync(_stop.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _library.ItemAdded -= OnItemAdded;
        _library.ItemRemoved -= OnItemRemoved;
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null) await Task.WhenAny(_loop, Task.Delay(Timeout.Infinite, cancellationToken)).ConfigureAwait(false);
    }

    public void Dispose() => _stop.Dispose();

    /// <summary>A film or an episode with a file of its own, for the queue.</summary>
    private static bool Wanted(BaseItem item) => item is Movie or Episode && item is Video { IsVirtualItem: false, Path.Length: > 0 };

    private void OnItemAdded(object? sender, ItemChangeEventArgs e)
    {
        if (!Wanted(e.Item)) return;
        try { Add(e.Item.Id); }
        catch (FileHeldException) { _late.Enqueue(e.Item.Id); }
    }

    private static void Add(Guid title)
    {
        var settings = Plugin.Subtitles.Current;
        if (!settings.Enabled) return;
        foreach (var language in settings.Languages) Queue.Add(title.ToString("N"), language);
    }

    private void OnItemRemoved(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is not Video) return;
        try { Queue.Forget(e.Item.Id.ToString("N")); }
        // Its turn comes, and it is no longer in the library: let go then.
        catch (FileHeldException) { }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(Tick);
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                try { await TickAsync(ct).ConfigureAwait(false); }
                catch (Exception ex) when (!ct.IsCancellationRequested) { _logger.LogError(ex, "Mira: automatic subtitles"); }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Whether anyone is watching something on Jellyfin (paused counts: they are still there).</summary>
    private bool Watching() => _sessions.Sessions.Any(s => s.NowPlayingItem is not null);

    /// <summary>A token cancelled as soon as someone starts watching (looked at every 2 s), or with <paramref name="ct"/>.</summary>
    private CancellationTokenSource WhileNobodyWatches(CancellationToken ct)
    {
        var watch = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = watch.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    if (Watching()) { watch.Cancel(); return; }
                    await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
        }, CancellationToken.None);
        return watch;
    }

    private async Task TickAsync(CancellationToken ct)
    {
        var settings = Plugin.Subtitles.Current;
        _ = Queue;
        while (_late.TryDequeue(out var late)) Add(late);
        if (!settings.Enabled || Queue.Count == 0) return;
        if (Pause.Holds(DateTimeOffset.UtcNow, settings)) return;
        // Titles that need no search (already there, gone, not read yet) do not count: a whole library goes through fast.
        // The quick ones written once at the end, not the whole file for each; a search's outcome at once.
        var searched = 0;
        using var held = Queue.Hold();
        foreach (var wait in Queue.Due(200))
        {
            if (searched >= PerTick || Watching() || ct.IsCancellationRequested) return;
            Outcome outcome;
            try { outcome = await TryAsync(wait, settings, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not FileHeldException && !ct.IsCancellationRequested)
            {
                // Nothing expected for this title (a file no reader takes, an error of Jellyfin's): it counts as a try. Left
                // where it is, it would come first again at each tick, and no title behind it would ever be searched.
                _logger.LogError(ex, "Mira: automatic subtitles for {Item}", wait.ItemId);
                if (Guid.TryParse(wait.ItemId, out var id) && SubtitleLanguages.Two(wait.Language) is { } two) MiraSubtitleProvider.Forget(id, two);
                Plugin.SubtitleJournal.Add(new SubtitleJournalEntry(DateTimeOffset.UtcNow, wait.ItemId, Name(wait), wait.Language, "failed", Detail: Unwrap(ex).Message));
                Queue.Retry(wait.ItemId, wait.Language);
                outcome = Outcome.Searched;
            }
            if (outcome == Outcome.Stop) return;
            if (outcome == Outcome.Searched) { searched++; Queue.Flush(); }
        }
    }

    private enum Outcome { Quick, Searched, Stop }

    /// <summary>How the journal names the title of a wait; empty for one Jellyfin no longer gives.</summary>
    private string Name(SubtitleWait wait)
    {
        try { return Guid.TryParse(wait.ItemId, out var id) && _library.GetItemById(id) is Video video ? MiraSubtitleProvider.Title(video) : ""; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return ""; }
    }

    /// <summary>The exception under Jellyfin's wrapping (an AggregateException from its subtitle manager).</summary>
    private static Exception Unwrap(Exception ex) => ex is AggregateException { InnerExceptions.Count: 1 } one ? Unwrap(one.InnerExceptions[0]) : ex;

    /// <summary>One title in one language: done without asking anything (Quick), asked the sources, or stop for now (a quota spent, someone watching).</summary>
    private async Task<Outcome> TryAsync(SubtitleWait wait, SubtitleSettings settings, CancellationToken ct)
    {
        var two = SubtitleLanguages.Two(wait.Language);
        if (!Guid.TryParse(wait.ItemId, out var id) || _library.GetItemById(id) is not Video video || !Wanted(video) || two is null || !settings.Languages.Contains(wait.Language))
        {
            Queue.Done(wait.ItemId, wait.Language);
            return Outcome.Quick;
        }
        if (video.RunTimeTicks is null || video is Episode && MiraSubtitleProvider.Numbers(video).Episode is null) { Queue.NotReady(wait.ItemId, wait.Language, DateTimeOffset.UtcNow + NotReadYet); return Outcome.Quick; }
        foreach (var other in OtherVersions(video)) Queue.Add(other, wait.Language, wait.Backlog);
        if (Has(video, two)) { Queue.Done(wait.ItemId, wait.Language); return Outcome.Quick; }
        var sources = _provider.Sources(settings);
        if (sources.Count == 0) { Queue.Postpone(wait.ItemId, wait.Language, DateTimeOffset.UtcNow + NoSource); return Outcome.Quick; }
        // Through Jellyfin, as « Chercher des sous-titres »: it writes the file where the library keeps subtitles. A
        // library where « Mira » is turned off among the subtitle downloaders is left alone.
        var mira = _subtitles.GetSupportedProviders(video).FirstOrDefault(p => p.Name == MiraSubtitleProvider.ProviderName);
        if (mira is null) { Queue.Done(wait.ItemId, wait.Language); return Outcome.Quick; }

        var failed = new List<(string Source, bool Refused)>();
        var ranked = await _provider.RankAsync(video, sources, two, settings.Preferences, false, ct, failed: failed).ConfigureAwait(false);
        if (failed.Count == sources.Count)
        {
            // Nobody answered: not a try. Counted, a title of the backlog would be let go for good, a whole library within an outage.
            Queue.Postpone(wait.ItemId, wait.Language, DateTimeOffset.UtcNow + NoAnswer);
            Pause.Start(DateTimeOffset.UtcNow + (failed.All(x => x.Refused) ? Refused : Rest), settings, quota: false);
            return Outcome.Stop;
        }
        var ffmpeg = FfmpegPath.Resolve(_encoder.EncoderPath);
        var syncing = settings.Sync && ffmpeg is not null && video.Path is { Length: > 0 } && File.Exists(video.Path);
        var chosen = SubtitleMatch.Automatic(ranked, syncAvailable: syncing);
        var name = MiraSubtitleProvider.Title(video);

        // Aligning needs when people speak in the video: read once for the title, before any download (a download
        // spends the source's quota), and given up for now when someone starts watching.
        float[]? reference = null, second = null; string? referenceKind = null;
        if (syncing && chosen.Any(x => x.Verdict != MatchVerdict.Sure))
        {
            using var watch = WhileNobodyWatches(ct);
            var reader = new SubtitleReference(ffmpeg!);
            try
            {
                try { reference = await reader.ReadAsync(video.Path!, _provider.Streams(video.Id), TimeSpan.FromTicks(video.RunTimeTicks.Value), watch.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                if (watch.IsCancellationRequested && !ct.IsCancellationRequested) return Outcome.Stop;
            }
            finally
            {
                // Its watch ends with the reading: disposed alone, it would go on reading the sessions every 2 s until
                // someone watches, one more for each title read.
                watch.Cancel();
            }
            referenceKind = reader.Kind; second = reader.Second;
        }

        foreach (var score in chosen.Take(3))
        {
            var candidate = score.Candidate;
            var writing = false;
            try
            {
                if (!syncing || score.Verdict == MatchVerdict.Sure)
                {
                    // Made for this very file (or nothing to align with): as « Chercher des sous-titres » would.
                    writing = true;
                    await _subtitles.DownloadSubtitles(video, mira.Id + "_" + MiraSubtitleProvider.Id(candidate), ct).ConfigureAwait(false);
                    Reread(video);
                    Plugin.SubtitleJournal.Add(new SubtitleJournalEntry(DateTimeOffset.UtcNow, wait.ItemId, name, wait.Language, "kept", candidate.Source, candidate.ReleaseName, score.Score));
                    Queue.Done(wait.ItemId, wait.Language);
                    return Outcome.Searched;
                }
                var fetched = await _provider.GetSubtitles(MiraSubtitleProvider.Id(candidate), ct).ConfigureAwait(false);
                string text;
                using (var reader = new StreamReader(fetched.Stream, Encoding.UTF8)) text = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
                var cues = SubtitleText.Parse(text);
                var sync = reference is null ? null : SubtitleAlign.AlignEither(reference, second, SubtitleAlign.Dialogue(cues), audio: referenceKind != "track");
                if (sync is not { Confident: true } && score.Verdict == MatchVerdict.IfSynced)
                {
                    // Only worth taking once found to fit the video: it does not.
                    MiraSubtitleProvider.Forget(video.Id, two);
                    Plugin.SubtitleJournal.Add(new SubtitleJournalEntry(DateTimeOffset.UtcNow, wait.ItemId, name, wait.Language, "rejected", candidate.Source, candidate.ReleaseName, score.Score,
                        AlignedOn: referenceKind, Code: reference is null ? "no-reference" : "does-not-fit"));
                    continue;
                }
                var format = fetched.Format;
                if (sync is { Changes: true })
                {
                    var moved = SubtitleAlign.Apply(cues, sync);
                    // An ASS file stays one (signs, karaoke and drawings kept), any other becomes an SRT.
                    if (SubtitleMatch.Check(moved, TimeSpan.FromTicks(video.RunTimeTicks.Value)).Verdict == SubtitleCheckVerdict.Ok) (text, format) = SubtitleText.Moved(text, moved, sync);
                    else sync = null;
                }
                writing = true;
                await _subtitles.UploadSubtitle(video, new SubtitleResponse
                {
                    Format = format,
                    Language = fetched.Language,
                    IsForced = fetched.IsForced,
                    IsHearingImpaired = fetched.IsHearingImpaired,
                    Stream = new MemoryStream(Encoding.UTF8.GetBytes(text)),
                }).ConfigureAwait(false);
                Reread(video);
                Plugin.SubtitleJournal.Add(new SubtitleJournalEntry(DateTimeOffset.UtcNow, wait.ItemId, name, wait.Language, "kept", candidate.Source, candidate.ReleaseName, score.Score, null,
                    sync is { Confident: true } ? referenceKind : null, sync is { Changes: true } ? Math.Round(sync.Shift.TotalSeconds, 2) : null, sync is { Changes: true } && sync.Ratio != 1 ? Math.Round(sync.Ratio, 5) : null));
                Queue.Done(wait.ItemId, wait.Language);
                return Outcome.Searched;
            }
            catch (SubtitleSourceException ex) when (ex.Until is { } until)
            {
                // The source's downloads of the day are spent: every title waits for them, this one keeps its place.
                Plugin.SubtitleJournal.Add(new SubtitleJournalEntry(DateTimeOffset.UtcNow, wait.ItemId, name, wait.Language, "quota", candidate.Source, null, null, ex.Message));
                Pause.Start(until, settings, quota: true);
                Queue.Postpone(wait.ItemId, wait.Language, until);
                return Outcome.Stop;
            }
            catch (Exception ex) when (writing && Unwrap(ex) is IOException or UnauthorizedAccessException && !ct.IsCancellationRequested)
            {
                // Jellyfin 12 no longer falls back to its own folder when the media folder is read-only (Docker :ro, a NAS):
                // every other candidate would fail the same way and spend a download of the day. Tried again later: fetched, but
                // not there, or the next try would find the title already done.
                MiraSubtitleProvider.Forget(video.Id, two);
                var cause = Unwrap(ex).Message;
                _logger.LogWarning("Mira: subtitles for {Name} not written by Jellyfin: {Message}", name, cause);
                Plugin.SubtitleJournal.Add(new SubtitleJournalEntry(DateTimeOffset.UtcNow, wait.ItemId, name, wait.Language, "failed", candidate.Source, candidate.ReleaseName, score.Score,
                    "Jellyfin could not write the subtitles next to the video (read-only folder?): " + cause));
                Queue.Retry(wait.ItemId, wait.Language);
                return Outcome.Searched;
            }
            catch (Exception ex) when (ex is SubtitleSourceException or InvalidOperationException or HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                // A file set aside by the check is already in the journal (FetchCheckedAsync); the next candidate is tried.
                MiraSubtitleProvider.Forget(video.Id, two);
                _logger.LogWarning("Mira: subtitles for {Name} not kept: {Message}", name, ex.Message);
                if (ex is not InvalidOperationException)
                    Plugin.SubtitleJournal.Add(new SubtitleJournalEntry(DateTimeOffset.UtcNow, wait.ItemId, name, wait.Language, "failed", candidate.Source, candidate.ReleaseName, score.Score, ex.Message));
            }
        }
        var best = ranked.FirstOrDefault();
        var again = Queue.Retry(wait.ItemId, wait.Language);
        if (chosen.Count == 0)
            Plugin.SubtitleJournal.Add(new SubtitleJournalEntry(DateTimeOffset.UtcNow, wait.ItemId, name, wait.Language, again ? "none" : "given-up",
                best?.Candidate.Source, best?.Candidate.ReleaseName, best?.Score, Reasons: best?.Reasons));
        return Outcome.Searched;
    }

    /// <summary>
    /// A subtitle just written beside the title: Jellyfin reads the title again, as after its own « Chercher des
    /// sous-titres » (its <see cref="ISubtitleManager"/> writes the file and nothing more), otherwise no app lists the
    /// subtitle before the next scan of the library, hours later.
    /// </summary>
    private void Reread(Video video) => _providers.QueueRefresh(video.Id, new MetadataRefreshOptions(new DirectoryService(_fileSystem)), RefreshPriority.High);

    /// <summary>
    /// The title's other versions in its folder (« Film - 720p.mkv » beside « Film - 1080p.mkv »), each with a file of its
    /// own, so with subtitles of its own (another release, another cut). Jellyfin keeps them as items owned by this one,
    /// read with it, which it never announces as added nor lists among the library's titles: they wait with it, as it does.
    /// </summary>
    private IEnumerable<string> OtherVersions(Video video) =>
        (video.LocalAlternateVersions ?? [])
            .Select(path => _library.GetItemById(_library.GetNewItemId(path, video.GetType())))
            .OfType<Video>()
            .Where(other => other.Id != video.Id && Wanted(other))
            .Select(other => other.Id.ToString("N"));

    /// <summary>
    /// Whether the title already has subtitles in this language, not only forced ones nor a track of its signs and songs
    /// (a dubbed anime's, not always marked as forced): in the file itself, beside it, in Jellyfin's data, or just given
    /// by « Mira ».
    /// </summary>
    private bool Has(Video video, string two) =>
        MiraSubtitleProvider.AlreadyHas(video, two)
        || _provider.Streams(video.Id).Any(s => s.Type == MediaStreamType.Subtitle && !s.IsForced && !SubtitleAlign.SignsOnly(s.Title) && SubtitleLanguages.Of(s.Language) == two);
}
