using System.Net;
using Mira.Core.TorLink;
namespace Mira.Core;

/// <summary>
/// TorLink's finished downloads placed in the Jellyfin libraries, reported to Jellyfin, then followed until the title
/// appears in the library: the automatic part of TorLink in Mira for Windows (MainWindow.TorLink keeps its page). The
/// file work runs on the thread pool; the rest, awaited from the interface's thread, stays on it.
/// </summary>
public sealed class TorLinkPlacement : IDisposable
{
    private readonly HashSet<string> _requested = [], _announced = [], _left = [];
    private FileSystemWatcher? _watcher;
    private (DateTime Stamp, long Length) _historyStamp;
    private bool _busy, _again, _checking, _numbering, _extras, _presence, _collecting;
    private readonly Dictionary<string, DateTimeOffset> _numbersTried = new(StringComparer.OrdinalIgnoreCase);
    public TorLinkPlacement(TorLinkState state, TorLinkImporter importer) { State = state; Importer = importer; }
    public TorLinkState State { get; }
    public TorLinkImporter Importer { get; }
    /// <summary>The library folders in use: chosen in Réglages → Serveur → Téléchargements, otherwise those of Jellyfin this PC reaches.</summary>
    public MediaLibraries Libraries { get; private set; } = new(null, null, null);
    /// <summary>Jellyfin's library folders that this PC reaches.</summary>
    public MediaLibraries Detected { get; private set; } = new(null, null, null);
    /// <summary>Jellyfin's folders were looked for: nothing is placed before.</summary>
    public bool Ready { get; private set; }
    /// <summary>A few downloads TorLink finished before automatic placement, to place on request.</summary>
    public List<TorLinkCompletion> Earlier { get; private set; } = [];
    /// <summary>TorLink rewrote history.json, as it does each time a download finishes. Raised on the watcher's thread.</summary>
    public event Action? HistoryChanged;

    /// <summary>Watches TorLink's history, once its folder exists.</summary>
    public void Watch()
    {
        if (_watcher is not null || !Directory.Exists(State.DataDirectory)) return;
        try
        {
            var watcher = new FileSystemWatcher(State.DataDirectory) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
            void Changed(string? name) { if (string.Equals(name, "history.json", StringComparison.OrdinalIgnoreCase)) HistoryChanged?.Invoke(); }
            watcher.Changed += (_, e) => Changed(e.Name); watcher.Created += (_, e) => Changed(e.Name); watcher.Renamed += (_, e) => Changed(e.Name);
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { }
    }
    /// <summary>The safety net for missed file events: the history changed since the last round, or a download still waits.</summary>
    public bool PlacementDue() => Importer.Held || HistoryStamp() != _historyStamp || Importer.Entries.Any(x => TorLinkImporter.RetryDue(x, DateTimeOffset.UtcNow) || TorLinkImporter.RootBack(x));
    private (DateTime, long) HistoryStamp()
    {
        try { var file = new FileInfo(State.HistoryFile); return file.Exists ? (file.LastWriteTimeUtc, file.Length) : default; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return default; }
    }

    /// <summary>Jellyfin's library folders (none without <paramref name="client"/>), kept only where this PC reaches them.</summary>
    public async Task DetectLibrariesAsync(JellyfinClient? client, CancellationToken token)
    {
        List<VirtualFolder>? folders = null;
        if (client is not null)
        {
            try { folders = await client.VirtualFoldersAsync(token); }
            catch (Exception ex) when (ExpectedErrors.Are(ex)) { }
        }
        // A remote or containerised server may describe paths this PC does not have: those are not used.
        Detected = await Task.Run(() =>
        {
            var detected = MediaLibraries.FromJellyfin(folders, reachable: x => Reachable(x) is not null);
            return new MediaLibraries(Reachable(detected.Movies), Reachable(detected.Series), Reachable(detected.Anime));
        });
        Ready = true;
    }
    /// <summary>The folders chosen in Réglages → Serveur → Téléchargements first (empty: the one found). True when the folders in use changed.</summary>
    public bool Choose(string movies, string series, string anime)
    {
        var previous = Libraries;
        Libraries = new(Manual(movies) ?? Detected.Movies, Manual(series) ?? Detected.Series, Manual(anime) ?? Detected.Anime);
        return Libraries != previous;
    }
    private static string? Manual(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string? Reachable(string? path)
    {
        try { return path is not null && Directory.Exists(path) ? path : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>A download to place at the next round, even without automatic placement.</summary>
    public void Request(string id) => _requested.Add(id);
    /// <summary>
    /// « Réessayer » on a download of qBittorrent, which TorLink's history knows nothing of: placed again now, whatever became
    /// of it. Null once tried (its line says how it went), otherwise why it couldn't be.
    /// </summary>
    public async Task<string?> PlaceAgainAsync(QBittorrentClient client, string id, CancellationToken token)
    {
        if (await client.TorrentAsync(id, token) is not { } torrent) return L("qBittorrent n’a plus ce téléchargement : Mira n’a rien à ranger de nouveau.", "qBittorrent no longer has this download, so Mira has nothing to sort again.");
        if (!QBittorrentDownloads.Finished(torrent)) return L("Ce téléchargement n’est pas encore fini dans qBittorrent.", "This download isn’t finished in qBittorrent yet.");
        var history = await QBittorrentHistory.ReadAsync([torrent], client.FilesAsync, new HashSet<string>(), token);
        await Importer.ProcessAsync(history, Libraries, ImportMode.Share, automatic: false, [id], token);
        return null;
    }
    /// <summary>
    /// Places what TorLink finished, then <paramref name="placed"/>; again while a round was asked for meanwhile, never two
    /// at once. <paramref name="options"/> is read at each round: automatic placement, and whether files keep being shared.
    /// </summary>
    public async Task PlaceAsync(Func<(bool Automatic, ImportMode Mode)> options, Func<Task> placed, CancellationToken token)
    {
        if (!Ready || token.IsCancellationRequested) return;
        if (_busy) { _again = true; return; }
        _busy = true;
        try
        {
            do
            {
                _again = false;
                // What was asked waits for a journal held by another program.
                if (!await Task.Run(Importer.Readable, token)) return;
                _historyStamp = HistoryStamp();
                var libraries = Libraries; var (automatic, mode) = options();
                var requested = _requested.ToList(); _requested.Clear();
                var state = State; var importer = Importer;
                // File work stays on the thread pool: a copy never slows the interface or the video.
                Earlier = await Task.Run(async () =>
                {
                    await importer.ProcessAsync(state, libraries, mode, automatic, requested, token);
                    // A better version of a title is never offered as a download to place.
                    var known = importer.Entries.Select(x => x.Id).Concat(importer.Replacements.Select(x => x.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    return (state.ReadHistory() ?? []).Where(x => !known.Contains(x.Id)).Take(5).ToList();
                }, token);
                await placed();
            } while (_again && !token.IsCancellationRequested);
        }
        catch (OperationCanceledException) { }
        finally { _busy = false; }
    }

    /// <summary>Tells Jellyfin where new titles arrived; its own folder monitor would find them too, a little later.</summary>
    public async Task NotifyAsync(JellyfinClient client, CancellationToken token)
    {
        if (client.SessionOver) return;
        foreach (var entry in Importer.Entries.Where(x => !x.Notified && x.State is TorLinkImportState.Imported or TorLinkImportState.Partial && x.Folders.Count > 0).Take(10).ToList())
        {
            try { if (await client.ReportMediaChangedAsync(entry.Folders, ct: token)) Importer.MarkNotified(entry.Id); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Finds the placed titles Jellyfin has indexed, by their exact file paths: one request for all of them.</summary>
    public async Task FindIndexedAsync(JellyfinClient client, CancellationToken token)
    {
        // Every 20 s while a title placed is not in Jellyfin: not with a session that is over (one more error in its log each time).
        if (_checking || client.SessionOver) return;
        var pending = Importer.Entries.Where(x => x.JellyfinId is null && !x.Gone && x.State is TorLinkImportState.Imported or TorLinkImportState.Partial
            && DateTimeOffset.UtcNow - x.UpdatedAt < TimeSpan.FromHours(6) && x.Files.Any(f => f.Role == "video")).Take(20).ToList();
        if (pending.Count == 0) return;
        _checking = true;
        try
        {
            var found = await client.FindIndexedAsync(pending.SelectMany(x => x.Files.Where(f => f.Role == "video").Select(f => f.Destination)).ToList(), token);
            foreach (var entry in pending)
                if (entry.Files.Where(f => f.Role == "video").Select(f => found.GetValueOrDefault(f.Destination)).FirstOrDefault(x => x is not null) is { } id)
                    Importer.MarkAvailable(entry.Id, id);
        }
        catch (Exception ex) when (ExpectedErrors.Are(ex)) { }
        finally { _checking = false; }
    }

    /// <summary>
    /// Titles « Classer comme… » moved, put back in the collections they were in (<see cref="TorLinkImportEntry.Collections"/>)
    /// once Jellyfin has them at their new place, where it makes another title of each: the move took a show out of its
    /// collection for good (Dell, 2026-12-26). A collection deleted meanwhile, or one this account may not change, is left at
    /// that; Jellyfin restarting or not answering, it is tried again at the next look. True when a title was put back in one.
    /// </summary>
    public async Task<bool> KeepCollectionsAsync(JellyfinClient client, CancellationToken token)
    {
        if (_collecting || client.SessionOver) return false;
        _collecting = true;
        var changed = false;
        try
        {
            foreach (var entry in Importer.Entries.Where(x => x is { Collections.Count: > 0, JellyfinId: not null } && DateTimeOffset.UtcNow - x.UpdatedAt < TimeSpan.FromHours(6)).Take(10).ToList())
            {
                var waiting = new List<string>();
                foreach (var collection in entry.Collections!)
                {
                    try { await client.SetInCollectionAsync(collection, [entry.JellyfinId!], true, token); changed = true; }
                    catch (Exception ex) when (ex is UserInputException or HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.BadRequest }) { }
                    catch (Exception ex) when (ExpectedErrors.Are(ex) && !token.IsCancellationRequested) { waiting.Add(collection); }
                }
                if (waiting.Count < entry.Collections.Count) Importer.MarkCollected(entry.Id, entry.JellyfinId!, waiting);
            }
        }
        catch (Exception ex) when (ExpectedErrors.Are(ex)) { }
        finally { _collecting = false; }
        return changed;
    }

    /// <summary>
    /// The collections holding the title of <paramref name="entry"/> as Jellyfin has it now: the series whose folder holds its
    /// files (Jellyfin may have made it again since), or the title of its video. None when Jellyfin cannot say (older than
    /// 12.1) or does not answer: the title moves all the same.
    /// </summary>
    private static async Task<IReadOnlyList<string>> CollectionsOfAsync(JellyfinClient client, TorLinkImportEntry entry, CancellationToken token)
    {
        if (client.SessionOver || entry.Files.FirstOrDefault(f => f.Role == "video") is not { } video) return [];
        try
        {
            var series = entry.Kind is MediaKind.Movie ? null
                : AbsoluteNumbers.SeriesOf(video.Destination, (await client.SeriesFoldersAsync(token)).Items.Where(x => x.Path is { Length: > 0 }).Select(x => (x.Id, x.Path!)));
            return (series ?? (await client.FindIndexedAsync([video.Destination], token)).GetValueOrDefault(video.Destination) ?? entry.JellyfinId) is { } id
                && await client.CollectionsOfAsync(id, token) is { } collections ? [.. collections] : [];
        }
        catch (Exception ex) when (ExpectedErrors.Are(ex)) { return []; }
    }

    /// <summary>The titles placed looked for in the library again (<see cref="TorLinkImporter.CheckPresent"/>), on the thread pool.</summary>
    public async Task CheckPresentAsync(CancellationToken token)
    {
        if (_presence) return;
        _presence = true;
        try { var libraries = Libraries; await Task.Run(() => Importer.CheckPresent(libraries), token); }
        catch (OperationCanceledException) { }
        finally { _presence = false; }
    }

    /// <summary>
    /// The next few extras of a download whose bonus videos arrive a few at a time (<see cref="ExtrasBatches"/>), once
    /// Jellyfin lists every extra Mira placed in that title's folder, or <see cref="ExtrasBatches.Patience"/> after the
    /// last batch. One batch of one download at a time, whatever the number of downloads waiting.
    /// </summary>
    public async Task ExtrasAsync(JellyfinClient client, CancellationToken token)
    {
        if (_extras || client.SessionOver) return;
        if (Importer.Entries.FirstOrDefault(x => x is { Extras.Operations.Count: > 0, Gone: false, State: TorLinkImportState.Imported or TorLinkImportState.Partial }) is not { Extras: { } held } entry) return;
        _extras = true;
        try
        {
            var batch = ExtrasBatches.Next(held.Operations);
            var folder = ExtrasBatches.OwnerFolder(batch[0].Destination);
            var placed = entry.Files.Where(f => f.Role == "extra" && !f.Found && ExtrasBatches.Under(f.Destination, folder)).Select(f => f.Destination).ToList();
            var settled = placed.Count == 0 || await ListedAsync(client, entry, folder, placed, token);
            if (!ExtrasBatches.Due(held, DateTimeOffset.UtcNow, settled)) return;
            await Task.Run(() => Importer.PlaceHeldAsync(entry.Id, token), token);
        }
        catch (Exception ex) when (ExpectedErrors.Are(ex)) { }
        finally { _extras = false; }
    }

    /// <summary>Jellyfin lists every one of <paramref name="placed"/> among the extras of the title in <paramref name="folder"/>.</summary>
    private static async Task<bool> ListedAsync(JellyfinClient client, TorLinkImportEntry entry, string folder, IReadOnlyList<string> placed, CancellationToken token)
    {
        if (entry.Files.FirstOrDefault(f => f.Role == "video" && ExtrasBatches.Under(f.Destination, folder)) is not { } video) return false;
        // The film, or the series of the episode: the id found once the title appeared, otherwise looked for by the video's path.
        var first = entry.Files.FirstOrDefault(f => f.Role == "video");
        var owner = entry.JellyfinId is { } id && first is not null && ExtrasBatches.Under(first.Destination, folder) ? id
            : (await client.FindIndexedAsync([video.Destination], token)).GetValueOrDefault(video.Destination);
        if (owner is null) return false;
        try { return ExtrasBatches.Settled(placed, (await client.ExtrasAsync(owner, token)).Select(x => x.Path)); }
        // Not under that id, or no longer: not read yet, ExtrasBatches.Patience goes on. Thrown, it held the extras of every title for good.
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound) { return false; }
    }

    /// <summary>
    /// How long a download sorted waits before its episodes' numbers are looked at: an episode Jellyfin found no description
    /// for (TheTVDB silent) reads as one past its season's end, and may be described when asked again. Mira's own pages show
    /// a pack numbered end to end by season meanwhile.
    /// </summary>
    private static readonly TimeSpan NumbersPatience = TimeSpan.FromHours(1);

    /// <summary>
    /// The season a download of a single episode says itself (« Show.S01E28 », « Show S1 - 28 »), null for one numbered alone
    /// (« Show - 28 ») and for a pack (« Season 1-2 », numbered end to end whatever its files say).
    /// </summary>
    private static int? OwnSeason(TorLinkImportEntry entry)
    {
        int? Said(string name) => ReleaseName.Episode(name, allowAbsolute: false) is { Absolute: false } own ? own.Season : null;
        return entry.Files.Where(f => f.Role == "video").ToList() is [var video] ? Said(Path.GetFileName(video.RelativePath)) ?? Said(entry.Name) : null;
    }

    /// <summary>
    /// Episodes placed under a number from the series' start (« Season 02/Show - S02E26 », a pack numbered 1 to 89 across
    /// four seasons) renamed to their season's number (« S02E01 », <see cref="AbsoluteNumbers"/>), or past their season's end into the next (« Season 1-2 » numbered 1 to 37: « Season 01/S01E26 » → « Season 02/S02E01 ») once Jellyfin lists
    /// them and TheTVDB's extension knows the seasons: Jellyfin then finds their names and pictures, and the missing
    /// episodes are only those missing (ogsas, 2026-11-18). Only the files Mira placed, named as Mira names them, of a
    /// download of the last two weeks (the one placed before this version too); never an episode watched or started (Jellyfin's ids follow the file's path),
    /// never onto a file already there. Once per download, tried again ten minutes later when TheTVDB knows nothing yet
    /// (a day at most) or a file is in use. Never in the first hour (<see cref="NumbersPatience"/>), and never a single
    /// episode out of the season its name says (<see cref="OwnSeason"/>): a last episode TheTVDB doesn't describe looks
    /// just like the first of the next season.
    /// </summary>
    public async Task RenumberAsync(JellyfinClient client, CancellationToken token, DateTimeOffset? at = null)
    {
        if (_numbering || client.SessionOver) return;
        var now = at ?? DateTimeOffset.UtcNow;
        var due = Importer.Entries.Where(x => !x.NumbersChecked && x.JellyfinId is not null && x.Kind is MediaKind.Series or MediaKind.Anime
            && x.State is TorLinkImportState.Imported or TorLinkImportState.Partial && now - x.CompletedAt < TimeSpan.FromDays(14) && now - x.UpdatedAt >= NumbersPatience
            && (!_numbersTried.TryGetValue(x.Id, out var tried) || now - tried > TimeSpan.FromMinutes(10))).Take(5).ToList();
        if (due.Count == 0) return;
        _numbering = true;
        try
        {
            var virtuals = await client.VirtualEpisodesAsync(token);
            List<(string Id, string Folder)>? folders = null;
            foreach (var entry in due)
            {
                _numbersTried[entry.Id] = now;
                var seriesId = entry.JellyfinId!;
                var known = virtuals.Where(x => string.Equals(x.SeriesId, seriesId, StringComparison.OrdinalIgnoreCase)).ToList();
                // The id kept at the placing may name a series Jellyfin made again since: the series is the one holding the files now.
                if (known.Count == 0 && entry.Files.FirstOrDefault(f => f.Role == "video") is { } video)
                {
                    folders ??= (await client.SeriesFoldersAsync(token)).Items.Where(x => x.Path is { Length: > 0 }).Select(x => (x.Id, x.Path!)).ToList();
                    if (AbsoluteNumbers.SeriesOf(video.Destination, folders) is { } current && !string.Equals(current, seriesId, StringComparison.OrdinalIgnoreCase))
                    {
                        seriesId = current; Importer.MarkAvailable(entry.Id, seriesId);
                        known = virtuals.Where(x => string.Equals(x.SeriesId, seriesId, StringComparison.OrdinalIgnoreCase)).ToList();
                    }
                }
                if (known.Count == 0) { if (now - entry.CompletedAt > TimeSpan.FromDays(1)) Importer.MarkNumbersChecked(entry.Id); continue; }
                var held = (await client.EpisodePathsAsync(seriesId, token)).Items;
                var placed = entry.Files.Where(f => !f.Found).Select(f => f.Destination).ToList();
                var renames = await Task.Run(() => AbsoluteNumbers.Renames(placed, held, known, File.Exists), token);
                if (OwnSeason(entry) is { } season && renames.Any(x => ReleaseName.Episode(Path.GetFileName(x.To), allowAbsolute: false) is { } to && to.Season != season)) renames = [];
                var moving = renames.Select(x => x.From).ToHashSet(StringComparer.OrdinalIgnoreCase);
                // Nothing to rename while TheTVDB hasn't described every episode placed (a season's length is read from them,
                // « Season 1-2 » numbered 1 to 37 in season 1): looked at again ten minutes later, for a day at most.
                if (renames.Count == 0 && now - entry.CompletedAt < TimeSpan.FromDays(1)
                    && held.Any(x => x.Path is { } path && placed.Contains(path, StringComparer.OrdinalIgnoreCase) && !AbsoluteNumbers.Described(x)))
                    continue;
                if (renames.Count == 0 || held.Any(x => x.Path is { } path && moving.Contains(path) && (x.UserData.Played || x.UserData.PlaybackPositionTicks > 0)))
                {
                    Importer.MarkNumbersChecked(entry.Id);
                    continue;
                }
                if (!await Task.Run(() => Rename(renames), token)) continue;
                Importer.MarkRenumbered(entry.Id, renames);
                // Then what Jellyfin wrote beside them under the old names: never in the way of the episodes' own renames.
                var (moves, deletes) = await Task.Run(() => AbsoluteNumbers.Beside(renames, File.Exists), token);
                await Task.Run(() => Tidy(moves, deletes), token);
                await client.ReportMediaChangedAsync(renames.Select(x => x.To), renames.Select(x => x.From), token);
            }
        }
        catch (Exception ex) when (ExpectedErrors.Are(ex)) { }
        finally { _numbering = false; }
    }

    /// <summary>Jellyfin's pictures and NFO files beside renamed episodes: each on its own, one in use left as it is.</summary>
    private static void Tidy(IEnumerable<(string From, string To)> moves, IEnumerable<string> deletes)
    {
        foreach (var (from, to) in moves)
        {
            try { File.Move(from, to); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (var file in deletes)
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>All the renames, or none: those done put back when one fails (a file in use).</summary>
    private static bool Rename(IReadOnlyList<(string From, string To)> renames)
    {
        var done = new List<(string From, string To)>();
        try
        {
            foreach (var (from, to) in renames)
            {
                // Into another season's folder, made when it isn't there yet.
                if (Path.GetDirectoryName(to) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
                File.Move(from, to); done.Add((from, to));
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var (from, to) in Enumerable.Reverse(done))
            {
                try { File.Move(to, from); }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException) { }
            }
            return false;
        }
    }

    /// <summary>
    /// Moves a placed title to the library of <paramref name="kind"/>, and tells Jellyfin (when given) about both; the
    /// collections it is in are noted first, for the title Jellyfin makes of it there (<see cref="KeepCollectionsAsync"/>).
    /// </summary>
    public async Task ReclassifyAsync(string id, MediaKind kind, JellyfinClient? client, CancellationToken token)
    {
        var libraries = Libraries; var importer = Importer;
        try
        {
            var collections = client is not null && importer.Find(id) is { } placed && placed.Kind != kind ? await CollectionsOfAsync(client, placed, token) : [];
            var (entry, left) = await Task.Run(() => importer.ReclassifyAsync(id, kind, libraries, token, collections), token);
            if (entry is { State: TorLinkImportState.Imported or TorLinkImportState.Partial } && client is not null
                && await client.ReportMediaChangedAsync(entry.Folders, left, token)) importer.MarkNotified(entry.Id);
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Just before TorLink starts, closed at this point: the downloads moved into the library stop being shared (started
    /// again, TorLink would fetch pieces of them back), and the others Mira is done with unless they are kept shared
    /// (<see cref="TorLinkImporter.SeedsToStop"/>), and TorLink downloads on the library's volume, where each move is
    /// a rename: chosen for a TorLink never set up, or moved there from its default folder or an earlier choice of Mira on
    /// another volume (a drive mounted in the library's folder, for one) once nothing downloads nor is shared from the old
    /// one. Returns that folder when it was set.
    /// </summary>
    public string? PrepareStart(bool keepShared)
    {
        if (Importer.SeedsToStop(keepShared) is { Count: > 0 } done) Importer.MarkSeedPaused(State.PauseSeeds(done));
        return Ready && TorLinkState.DownloadFolderBeside(Libraries, State.DownloadDirectory()) is { } folder
            && (State.ChooseDownloadDirectory(folder) || State.MoveDownloadDirectory(folder)) ? folder : null;
    }

    /// <summary>An outcome not told yet (one message per outcome, not one per step): false while it is still being placed, or once deleted from the library.</summary>
    /// <remarks>
    /// Taken up again (deleted then asked for, downloaded once more), what comes of it is told again. Not one whose file
    /// only came back (put back from the Recycle Bin), nor a file in use at each new attempt.
    /// </remarks>
    public bool FirstOutcome(TorLinkImportEntry entry)
    {
        if (entry.Gone) { _left.Add(entry.Id); return false; }
        if (entry.State is TorLinkImportState.Importing or TorLinkImportState.Waiting)
        {
            if (_left.Remove(entry.Id) | entry is { State: TorLinkImportState.Waiting, Attempts: 0 }) _announced.RemoveWhere(x => x.StartsWith(entry.Id + ":", StringComparison.Ordinal));
            return false;
        }
        return _announced.Add($"{entry.Id}:{entry.State}:{entry.JellyfinId is not null}");
    }
    /// <summary>What Mira says of an outcome, if anything.</summary>
    public static string? Outcome(TorLinkImportEntry entry) => entry.State switch
    {
        TorLinkImportState.Imported when entry.Replaced is not null => L($"« {TitleOf(entry)} » : la meilleure version a pris la place de l’ancienne, mise à la Corbeille.", $"“{TitleOf(entry)}”: the better version took the old one’s place, moved to the Recycle Bin."),
        TorLinkImportState.Failed when entry.Replaced is not null => L($"« {TitleOf(entry)} » n’a pas été remplacé : {entry.Message}", $"“{TitleOf(entry)}” wasn’t replaced: {entry.Message}"),
        TorLinkImportState.Imported when entry.JellyfinId is not null => L($"« {TitleOf(entry)} » est disponible dans ta bibliothèque.", $"“{TitleOf(entry)}” is available in your library."),
        TorLinkImportState.Imported => L($"« {TitleOf(entry)} » rejoint {KindName(entry.Kind)}. Jellyfin l’ajoute à la bibliothèque.", $"“{TitleOf(entry)}” goes to {KindName(entry.Kind)}. Jellyfin is adding it to the library."),
        TorLinkImportState.Partial => L($"« {TitleOf(entry)} » : une partie des fichiers est rangée. Détails dans Téléchargements.", $"“{TitleOf(entry)}”: some of the files are in place. Details in Downloads."),
        TorLinkImportState.Conflict => L($"« {TitleOf(entry)} » est déjà dans la bibliothèque : rien n’a été remplacé.", $"“{TitleOf(entry)}” is already in the library: nothing was replaced."),
        TorLinkImportState.Failed => L($"« {TitleOf(entry)} » n’a pas pu être rangé. Détails dans Téléchargements.", $"“{TitleOf(entry)}” couldn’t be put in place. Details in Downloads."),
        TorLinkImportState.Blocked when entry.LibraryRoot is { } root => L($"« {TitleOf(entry)} » attend le dossier {root} (disque débranché ?) : rangé dès qu’il revient.", $"“{TitleOf(entry)}” is waiting for the folder {root} (drive unplugged?): sorted as soon as it’s back."),
        TorLinkImportState.Blocked => L("TorLink : choisis les dossiers de ta bibliothèque dans Réglages → Serveur → Téléchargements.", "TorLink: choose your library folders in Settings → Server → Downloads."),
        _ => null
    };
    /// <summary>The line above the list of downloads.</summary>
    public string Summary(bool automatic)
    {
        var libraries = Libraries;
        var missing = new[] { (L("Films", "Movies"), libraries.RootFor(MediaKind.Movie)), (L("Séries", "Shows"), libraries.RootFor(MediaKind.Series)) }.Where(x => x.Item2 is null).Select(x => x.Item1).ToList();
        if (!automatic) return L("Rangement automatique désactivé : « Importer » range un téléchargement à la demande.", "Automatic sorting is off: “Import” puts a download in place when you ask.");
        if (missing.Count == 2) return L("Choisis les dossiers de ta bibliothèque dans Réglages → Serveur → Téléchargements pour ranger les téléchargements.", "Choose your library folders in Settings → Server → Downloads to sort downloads.");
        if (missing.Count == 1) return L($"Rangement automatique. Dossier {missing[0]} à choisir dans Réglages → Serveur → Téléchargements.", $"Automatic sorting. Choose the {missing[0]} folder in Settings → Server → Downloads.");
        return libraries.Anime is null ? L("Rangement automatique dans Films et Séries (les animes rejoignent les séries).", "Automatic sorting into Movies and Shows (anime goes with shows).") : L("Rangement automatique dans Films, Séries et Animes.", "Automatic sorting into Movies, Shows and Anime.");
    }
    public static string TitleOf(TorLinkImportEntry entry) => entry.Title.Length > 0 ? entry.Title : entry.Name;
    public static string KindName(MediaKind? kind) => kind switch { MediaKind.Movie => L("Films", "Movies"), MediaKind.Series => L("Séries", "Shows"), MediaKind.Anime => L("Animes", "Anime"), _ => L("la bibliothèque", "the library") };
    public static string StatusOf(TorLinkImportEntry entry) => entry.State switch
    {
        _ when entry.Gone => L("fichier parti de la bibliothèque", "file gone from the library"),
        TorLinkImportState.Imported when entry.Replaced is not null => L("meilleure version en place, l’ancienne dans la Corbeille", "better version in place, the old one in the Recycle Bin"),
        TorLinkImportState.Failed when entry.Replaced is not null => L($"pas remplacé : {entry.Message}", $"not replaced: {entry.Message}"),
        TorLinkImportState.Waiting => L("en attente des fichiers", "waiting for the files"),
        TorLinkImportState.Blocked when entry.LibraryRoot is not null => L("dossier de bibliothèque introuvable", "library folder not found"),
        TorLinkImportState.Blocked => L("dossier de bibliothèque à choisir", "library folder to choose"),
        TorLinkImportState.Importing => L("rangement en cours…", "sorting…"),
        TorLinkImportState.Imported => entry.JellyfinId is not null ? L("disponible dans Jellyfin", "available in Jellyfin") : entry.Notified ? L("Jellyfin l’ajoute", "Jellyfin is adding it") : L("rangé", "in place"),
        TorLinkImportState.Partial => L("rangé en partie", "partly in place"),
        TorLinkImportState.Conflict => L("déjà dans la bibliothèque", "already in the library"),
        TorLinkImportState.Failed => L("échec", "failed"),
        _ => L("ignoré", "skipped")
    };
    public static string DetailOf(TorLinkImportEntry entry)
    {
        var status = StatusOf(entry);
        if (entry.Gone) return $"{KindName(entry.Kind)} · {status}";
        var line = entry.Kind is { } kind && entry.State is not (TorLinkImportState.Ignored or TorLinkImportState.Waiting) ? $"{KindName(kind)} · {status}" : char.ToUpper(status[0], Culture) + status[1..];
        if (entry.Method is { } method && entry.State is TorLinkImportState.Imported or TorLinkImportState.Partial) line += " · " + method;
        // A replacement that failed says why in its status already.
        return entry.Message is { Length: > 0 } message && !(entry.Replaced is not null && entry.State == TorLinkImportState.Failed) ? line + "\n" + message : line;
    }

    public void Dispose() { _watcher?.Dispose(); _watcher = null; }
}
