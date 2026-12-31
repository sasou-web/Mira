using System.Text.Json;
using System.Text.Json.Serialization;
using Mira.Core.TorLink;

namespace Mira.Core;

[JsonConverter(typeof(JsonStringEnumConverter<TorLinkImportState>))]
public enum TorLinkImportState { Waiting, Blocked, Importing, Imported, Partial, Conflict, Failed, Ignored }

/// <summary>
/// A library file of an import, with its path inside the torrent (kept to re-plan a reclassification).
/// Found: it was already in the library, identical in size, before Mira placed anything; Mira never moves it.
/// </summary>
public sealed record TorLinkImportedFile(string RelativePath, string Destination, string Role, bool Found = false);

/// <summary>What Mira did with one finished TorLink download.</summary>
public sealed record TorLinkImportEntry
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Source { get; init; }
    public DateTimeOffset CompletedAt { get; init; }
    public TorLinkImportState State { get; init; } = TorLinkImportState.Waiting;
    public MediaKind? Kind { get; init; }
    /// <summary>The kind chosen with « Classer comme… »: a new attempt keeps it instead of guessing again.</summary>
    public MediaKind? ForcedKind { get; init; }
    public string Title { get; init; } = "";
    public string? LibraryRoot { get; init; }
    public IReadOnlyList<string> Folders { get; init; } = [];
    public IReadOnlyList<TorLinkImportedFile> Files { get; init; } = [];
    public string? Method { get; init; }
    /// <summary>Files left TorLink's folder for the library: TorLink must not share this download any more.</summary>
    public bool MovedOut { get; init; }
    /// <summary>TorLink's sharing of the moved download is paused (see <see cref="TorLinkState.PauseSeeds"/>).</summary>
    public bool SeedPaused { get; init; }
    public string? Message { get; init; }
    public int Attempts { get; init; }
    /// <summary>
    /// When Mira tries again by itself: files not there yet (<see cref="TorLinkImportState.Waiting"/>), or a file that could
    /// not be placed for a reason that passes (in use, disk full, access refused: <see cref="TorLinkImportState.Partial"/>,
    /// <see cref="TorLinkImportState.Failed"/>). Null: no new attempt planned.
    /// </summary>
    public DateTimeOffset? RetryAt { get; init; }
    public bool Notified { get; init; }
    public string? JellyfinId { get; init; }
    /// <summary>
    /// Files of the library that kept its own from being placed (<see cref="TorLinkImportState.Conflict"/>). Null in a
    /// journal of 0.9.33 or earlier: only <see cref="Folders"/> tells where they were.
    /// </summary>
    public IReadOnlyList<string>? Occupied { get; init; }
    /// <summary>What it says is in the library is no longer there (deleted, moved): no longer listed, never placed again by itself.</summary>
    public bool Gone { get; init; }
    /// <summary>Its episodes' numbers looked at once Jellyfin listed them (<see cref="TorLinkPlacement.RenumberAsync"/>): renamed or not, never again.</summary>
    public bool NumbersChecked { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    /// <summary>« Remplacer par une meilleure version »: the title's file this download was to replace (<see cref="TorLinkReplacement"/>).</summary>
    public string? Replaced { get; init; }
    /// <summary>Bonus videos still to place, a few at a time (<see cref="ExtrasBatches"/>); null when none.</summary>
    public HeldExtras? Extras { get; init; }
    /// <summary>
    /// The collections its title was in when « Classer comme… » moved it: Jellyfin makes another title of it at its new
    /// place, put back in them once it has it (<see cref="TorLinkPlacement.KeepCollectionsAsync"/>). Null when none waits.
    /// </summary>
    public IReadOnlyList<string>? Collections { get; init; }
}

public sealed class TorLinkImportLog
{
    /// <summary>Automatic imports only concern downloads finished after this moment (activation of the feature).</summary>
    public DateTimeOffset Baseline { get; set; }
    public List<TorLinkImportEntry> Entries { get; set; } = [];
    /// <summary>Downloads sent for a series followed: placed where they were chosen for, even with automatic placement off.</summary>
    public List<TorLinkExpected> Expected { get; set; } = [];
    /// <summary>Downloads that take a title's place once finished (« Remplacer par une meilleure version »): never imported as new titles.</summary>
    public List<TorLinkReplacement> Replacements { get; set; } = [];
    /// <summary>Search results downloaded: what their search said they are (films, shows, anime), for the library they go to.</summary>
    public List<TorLinkKindHint> Hints { get; set; } = [];
}

[JsonConverter(typeof(JsonStringEnumConverter<ReplacementState>))]
public enum ReplacementState { Waiting, Swapping, Swapped, Done, Failed }

/// <summary>
/// « Remplacer par une meilleure version »: a download (its info hash) that takes the place of a film's or an episode's
/// file once finished, checked (readable, as long as the old one) and swapped (<see cref="TitleSwap"/>): its title in
/// Jellyfin, the old file and its length (ticks, as Jellyfin measured it), then where it is: <see cref="ReplacementState.Swapping"/>
/// while the files change, <see cref="ReplacementState.Swapped"/> until Jellyfin has the new file and the state of the
/// old title (<see cref="Saved"/>) is copied onto it, <see cref="ReplacementState.Done"/> or <see cref="ReplacementState.Failed"/>
/// (<see cref="Message"/>: why; the old file stays).
/// </summary>
public sealed record TorLinkReplacement
{
    public string Id { get; init; } = "";
    public string ItemId { get; init; } = "";
    public string Title { get; init; } = "";
    public string OldPath { get; init; } = "";
    public long Runtime { get; init; }
    /// <summary>The old file's size when the files began to change: told from the new one when both have the same name.</summary>
    public long OldSize { get; init; }
    public ReplacementState State { get; init; } = ReplacementState.Waiting;
    public string? NewPath { get; init; }
    public string? NewItemId { get; init; }
    public TitleSnapshot? Saved { get; init; }
    public string? Message { get; init; }
    /// <summary>Times the old file was open when its turn came (someone watching, Jellyfin reading it), and when to try again.</summary>
    public int Attempts { get; init; }
    public DateTimeOffset? RetryAt { get; init; }
    public DateTimeOffset At { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>
/// What Mira for Windows says before a file is replaced: the old title's state to copy onto the new one, why it cannot
/// be replaced (<paramref name="Problem"/>: the title is gone or moved), or why it waits (<paramref name="Wait"/>: watched now).
/// </summary>
public sealed record ReplacementCheck(TitleSnapshot? Saved, string? Problem = null, string? Wait = null);

/// <summary>What Jellyfin knew of a title before its file was replaced, copied onto the new one: each account's state, the collections holding it.</summary>
public sealed record TitleSnapshot(List<SavedUserData> Users, List<string> Collections);
/// <summary>An account's state of a title: watched, how many times, where it resumes, favourite, last watched, liked, rated.</summary>
public sealed record SavedUserData(string UserId, bool Played, int PlayCount, long PlaybackPositionTicks, bool IsFavorite, DateTimeOffset? LastPlayedDate, bool? Likes, double? Rating)
{
    /// <summary>Something to copy: an account that never touched the title has nothing.</summary>
    [JsonIgnore] public bool Kept => Played || PlayCount > 0 || PlaybackPositionTicks > 0 || IsFavorite || Likes is not null || Rating is not null;
}

/// <summary>A download sent to TorLink for a series followed (its info hash), and where it goes once finished.</summary>
/// <summary>
/// Where finished downloads are read from: TorLink's history and the .torrent files it keeps (<see cref="TorLinkState"/>),
/// or qBittorrent's downloads in Mira's category (<see cref="QBittorrentHistory"/>).
/// </summary>
public interface IDownloadSource
{
    /// <summary>Finished downloads; null while they can't be read (try again).</summary>
    List<TorLinkCompletion>? ReadHistory();
    /// <summary>A download's files; <paramref name="refused"/>: its metadata was over <see cref="Bencode"/>'s limits.</summary>
    TorrentInfo? ReadTorrent(string id, out bool refused);
}

public sealed record TorLinkExpected(string Id, ImportTarget Target, DateTimeOffset At);
public sealed record TorLinkKindHint(string Id, MediaKind Kind, DateTimeOffset At);

/// <summary>
/// Places finished TorLink downloads in the Jellyfin libraries and remembers each decision (data/torlink-imports.json).
/// One import runs at a time; files are never overwritten and, by default, TorLink keeps its own copy to share.
/// </summary>
public sealed class TorLinkImporter
{
    public const int MaxAttempts = 6;
    /// <summary>
    /// Time before attempt n + 1 (n from 1): a file just finished, read by an antivirus or still written by the client,
    /// is there at the next round; a disk filled or a file held by a player needs longer. About 2 h 35 in all.
    /// </summary>
    public static TimeSpan RetryDelay(int attempts) => attempts switch
    {
        <= 1 => TimeSpan.Zero,
        2 => TimeSpan.FromMinutes(1),
        3 => TimeSpan.FromMinutes(5),
        4 => TimeSpan.FromMinutes(30),
        _ => TimeSpan.FromHours(2)
    };
    /// <summary>An entry Mira tries again by itself once <see cref="TorLinkImportEntry.RetryAt"/> has come (without one: at once, as before). Never a title deleted since.</summary>
    public static bool RetryDue(TorLinkImportEntry entry, DateTimeOffset now) =>
        !entry.Gone && entry.Attempts < MaxAttempts && (entry.RetryAt is null ? entry.State is TorLinkImportState.Waiting : entry.State is TorLinkImportState.Waiting or TorLinkImportState.Partial or TorLinkImportState.Failed && entry.RetryAt <= now);
    /// <summary>Blocked by a library folder that was missing (a drive unplugged) and is there again: tried again at once.</summary>
    public static bool RootBack(TorLinkImportEntry entry)
    {
        if (entry.State is not TorLinkImportState.Blocked || entry.LibraryRoot is not { Length: > 0 } root) return false;
        try { return Directory.Exists(root); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }
    /// <summary>Its download's files are still wanted: waiting for them, or a new attempt planned.</summary>
    public static bool NeedsFiles(TorLinkImportEntry entry) => !entry.Gone &&
        (entry.State is TorLinkImportState.Waiting or TorLinkImportState.Importing || entry.RetryAt is not null && entry.State is TorLinkImportState.Partial or TorLinkImportState.Failed && entry.Attempts < MaxAttempts);
    private const int MaxEntries = 500, MaxExpected = 200, MaxReplacements = 100;
    /// <summary>An old file open this many times in a row, <see cref="RetryEvery"/> apart, is given up: about an hour.</summary>
    private const int MaxBusy = 30;
    private static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(2);
    /// <summary>A download expected that long and never finished is forgotten.</summary>
    private static readonly TimeSpan ExpectedFor = TimeSpan.FromDays(30);
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private TorLinkImportLog _log;
    private bool _held, _restarted;
    private MediaLibraries? _blockedWith;
    /// <summary>Raised on the worker thread after an entry changed and was saved.</summary>
    public event Action<TorLinkImportEntry>? Changed;

    public TorLinkImporter(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "torlink-imports.json");
        _log = Load(TimeSpan.FromMilliseconds(500));
    }
    /// <summary>The journal is held by another program and still to read.</summary>
    public bool Held { get { lock (_sync) return _held; } }
    /// <summary>
    /// The journal was read. One held when Mira started (an antivirus, a backup) is read again here, and what was asked
    /// meanwhile joins it; until then nothing is placed nor written: every title sorted was forgotten, and what had
    /// finished with Mira closed never placed (B4-10).
    /// </summary>
    public bool Readable()
    {
        lock (_sync)
        {
            if (!_held) return true;
            var log = Load(TimeSpan.Zero);
            if (_held) return false;
            var asked = _log;
            log.Expected = [.. asked.Expected, .. log.Expected.Where(x => asked.Expected.All(y => y.Id != x.Id))];
            log.Hints = [.. asked.Hints, .. log.Hints.Where(x => asked.Hints.All(y => y.Id != x.Id))];
            log.Replacements = [.. asked.Replacements, .. log.Replacements.Where(x => asked.Replacements.All(y => y.Id != x.Id))];
            if (_restarted) log.Baseline = asked.Baseline;
            _log = log;
            Write(log);
            return true;
        }
    }
    public DateTimeOffset Baseline { get { lock (_sync) return _log.Baseline; } }
    public IReadOnlyList<TorLinkImportEntry> Entries { get { lock (_sync) return _log.Entries.ToList(); } }
    public TorLinkImportEntry? Find(string id) { lock (_sync) return _log.Entries.FirstOrDefault(x => x.Id == id); }
    /// <summary>
    /// The downloads whose files are not wanted any more, so not asked of qBittorrent at every look (<see cref="QBittorrentHistory.ReadAsync"/>).
    /// Not a better version tried again after a refusal: its entry says « failed » until it takes its title's place.
    /// </summary>
    public ISet<string> Settled()
    {
        var replacing = Replacements.Where(x => x.State is ReplacementState.Waiting or ReplacementState.Swapping).Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Entries.Where(x => !NeedsFiles(x) && !replacing.Contains(x.Id)).Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>« Suivre une série »: this download (its info hash) goes to <paramref name="target"/> once finished.</summary>
    public void Expect(string id, ImportTarget target)
    {
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            _log.Expected.RemoveAll(x => x.Id == id || now - x.At > ExpectedFor);
            _log.Expected.Insert(0, new(id.ToLowerInvariant(), target, now));
            if (_log.Expected.Count > MaxExpected) _log.Expected.RemoveRange(MaxExpected, _log.Expected.Count - MaxExpected);
        }
        Save();
    }
    public ImportTarget? Expected(string id) { lock (_sync) return _log.Expected.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase))?.Target; }

    /// <summary>
    /// A search result sent to download: what its search said it is (<see cref="RemoteDownloads.KindOf"/>), which
    /// <see cref="MediaPlanner.Plan"/> follows where the name alone cannot say (an anime of a web release among the anime).
    /// </summary>
    public void Hint(string id, MediaKind kind)
    {
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            _log.Hints.RemoveAll(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase) || now - x.At > ExpectedFor);
            _log.Hints.Insert(0, new(id.ToLowerInvariant(), kind, now));
            if (_log.Hints.Count > MaxExpected) _log.Hints.RemoveRange(MaxExpected, _log.Hints.Count - MaxExpected);
        }
        Save();
    }
    public MediaKind? HintFor(string id) { lock (_sync) return _log.Hints.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase))?.Kind; }

    /// <summary>« Remplacer par une meilleure version »: this download takes <paramref name="replacement"/>'s title's place once finished, never imported as a new title.</summary>
    public void ExpectReplacement(TorLinkReplacement replacement)
    {
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            // Finished ones are forgotten after the time a download is expected; one under way never is.
            _log.Replacements.RemoveAll(x => x.Id == replacement.Id || x.State is ReplacementState.Done or ReplacementState.Failed && now - x.UpdatedAt > ExpectedFor);
            _log.Replacements.Insert(0, replacement with { Id = replacement.Id.ToLowerInvariant(), State = ReplacementState.Waiting, At = now, UpdatedAt = now });
            while (_log.Replacements.Count > MaxReplacements && _log.Replacements.FindLastIndex(x => x.State is ReplacementState.Done or ReplacementState.Failed) is var last and >= 0) _log.Replacements.RemoveAt(last);
        }
        Save();
    }
    public TorLinkReplacement? Replacement(string id) { lock (_sync) return _log.Replacements.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)); }
    public IReadOnlyList<TorLinkReplacement> Replacements { get { lock (_sync) return _log.Replacements.ToList(); } }
    /// <summary>A replacement moved on (Jellyfin has the new title, its state copied, or given up).</summary>
    public void UpdateReplacement(TorLinkReplacement replacement)
    {
        lock (_sync)
        {
            var index = _log.Replacements.FindIndex(x => x.Id == replacement.Id);
            if (index < 0) return;
            _log.Replacements[index] = replacement with { UpdatedAt = DateTimeOffset.UtcNow };
        }
        Save();
    }

    /// <summary>« Réessayer » on a better version that couldn't take its title's place: checked again, the old file being still there.</summary>
    public void ReplaceAgain(string id)
    {
        if (Replacement(id) is { State: ReplacementState.Failed } failed && File.Exists(failed.OldPath))
            UpdateReplacement(failed with { State = ReplacementState.Waiting, Message = null, Attempts = 0, RetryAt = null });
    }

    /// <summary>
    /// A download placed before has a new file coming (another episode of its pack, asked for later): placed again once
    /// finished, what is already in the library staying as it is.
    /// </summary>
    public void Reopen(string id) => Reopen(id, null, L("Un autre épisode arrive.", "Another episode is on its way."));
    private void Reopen(string id, DateTimeOffset? completed, string message)
    {
        if (Find(id) is { State: not TorLinkImportState.Importing } entry && Replacement(id) is null)
            Update(entry with { State = TorLinkImportState.Waiting, CompletedAt = completed ?? entry.CompletedAt, MovedOut = completed is null && entry.MovedOut, Attempts = 0, RetryAt = null, SeedPaused = false, Notified = false, NumbersChecked = false, Gone = false, Message = message, UpdatedAt = DateTimeOffset.UtcNow });
    }

    /// <summary>
    /// The downloads of <paramref name="history"/> started again since they were sorted, their title deleted meanwhile (or
    /// never sorted): sorted as the first time. The same download finished once more (checked, its client restarted) is not
    /// one of them: a deleted title never comes back unless someone asks for it.
    /// </summary>
    public void TakeBack(IEnumerable<TorLinkCompletion> history, MediaLibraries? libraries)
    {
        foreach (var completion in history)
            if (Find(completion.Id) is { } entry && (completion.AddedAt ?? completion.CompletedAt) > entry.CompletedAt && Lacks(entry, libraries))
                Reopen(entry.Id, completion.CompletedAt, L("Téléchargé de nouveau, bientôt rangé.", "Downloaded again, sorted in a moment."));
    }
    /// <summary>A download asked for again that its client still has (its link pasted again, « Watch now »): what left the library since is sorted again, once it is finished.</summary>
    public void AskedAgain(string id, MediaLibraries? libraries)
    {
        if (Find(id) is { } entry && Lacks(entry, libraries)) Reopen(id, null, L("Demandé de nouveau, bientôt rangé.", "Asked for again, sorted in a moment."));
    }
    /// <summary>The library doesn't have all of what it sorted: given up, or a video deleted since. False when nothing tells (<see cref="Present"/>).</summary>
    private static bool Lacks(TorLinkImportEntry entry, MediaLibraries? libraries) => entry.State is TorLinkImportState.Failed || entry.Gone
        || Present(entry, libraries) is { } there && (!there || entry.Files.Any(x => x.Role == "video" && !File.Exists(x.Destination)));

    /// <summary>Automatic imports restart from now (used when the option is switched back on).</summary>
    public void RestartBaseline() { lock (_sync) { _log.Baseline = DateTimeOffset.UtcNow; _restarted = true; } Save(); }

    /// <summary>
    /// Imports the downloads TorLink finished since the baseline (when <paramref name="automatic"/>), retries the ones
    /// still waiting for their files or for a library folder, and imports the <paramref name="requested"/> ones in any case.
    /// </summary>
    public async Task<int> ProcessAsync(IDownloadSource state, MediaLibraries libraries, ImportMode mode, bool automatic, IReadOnlyCollection<string>? requested = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!Readable()) return 0;
            var history = await Task.Run(state.ReadHistory, ct);
            if (history is null) return 0;
            var baseline = Baseline; var processed = 0;
            if (automatic) await Task.Run(() => TakeBack(history, libraries), ct);
            foreach (var completion in history.OrderBy(x => x.CompletedAt))
            {
                ct.ThrowIfCancellationRequested();
                // A better version of a title takes its place (ReplaceAsync), never imported beside it.
                if (Replacement(completion.Id) is not null) continue;
                var entry = Find(completion.Id);
                var asked = requested?.Contains(completion.Id) == true;
                var target = Expected(completion.Id);
                // A download blocked by a missing library folder is tried again once the folders change.
                var due = asked || (entry is null
                    ? automatic && completion.CompletedAt >= baseline || target is not null
                    : RetryDue(entry, DateTimeOffset.UtcNow) || entry.State is TorLinkImportState.Blocked && (!Equals(libraries, _blockedWith) || RootBack(entry)));
                if (!due) continue;
                try { await ImportAsync(completion, entry, state, libraries, mode, target, ct); }
                // An error nobody foresaw stayed « Importing » for good, and the downloads after it waited (S-C1).
                catch (Exception ex) when (ex is not OperationCanceledException) { Unforeseen(completion, ex); }
                processed++;
            }
            return processed;
        }
        finally { _gate.Release(); }
    }

    /// <summary>A download whose sorting failed in a way nobody foresaw: written to errors.log, said, tried again when a file or a disk was the cause.</summary>
    private void Unforeseen(TorLinkCompletion completion, Exception error)
    {
        ErrorLog.Append(Path.GetDirectoryName(_path)!, error);
        if (Find(completion.Id) is not { } entry) return;
        var attempts = entry.Attempts + 1; var again = error is IOException or UnauthorizedAccessException && attempts < MaxAttempts;
        var message = L($"Mira n’a pas réussi à ranger ce téléchargement. Ses fichiers sont toujours dans le dossier de {Where(completion)}.", $"Mira couldn’t sort this download. Its files are still in {Where(completion)}’s folder.");
        Update(entry with
        {
            State = TorLinkImportState.Failed,
            Attempts = attempts,
            RetryAt = again ? DateTimeOffset.UtcNow + RetryDelay(attempts) : null,
            UpdatedAt = DateTimeOffset.UtcNow,
            Message = again ? message + " · " + RetryHint(RetryDelay(attempts)) : message
        });
    }

    private async Task ImportAsync(TorLinkCompletion completion, TorLinkImportEntry? previous, IDownloadSource state, MediaLibraries libraries, ImportMode mode, ImportTarget? target, CancellationToken ct)
    {
        var entry = previous ?? new TorLinkImportEntry { Id = completion.Id, Name = ChosenName.Of(completion.Name, completion.Chosen), Source = completion.Source, CompletedAt = completion.CompletedAt };
        // Deleted since, then asked for again: what comes of it is said, not that it left the library.
        entry = entry with { State = TorLinkImportState.Importing, Message = null, RetryAt = null, Gone = false, UpdatedAt = DateTimeOffset.UtcNow };
        Update(entry);
        // Files an earlier attempt already placed stay tracked; a move took them out of TorLink's folder.
        var tracked = await Task.Run(() => entry.Files.Where(f => File.Exists(f.Destination)).ToList(), ct);
        var (files, refused) = await Task.Run(() => (DownloadedFiles(state, completion, tracked, out var torrentRefused), torrentRefused), ct);
        string? Noted(string? message) => refused ? string.Join(" · ", new[] { message, TorrentRefusedHint }.OfType<string>()) : message;
        if (files is null)
        {
            var attempts = entry.Attempts + 1;
            Update(entry with
            {
                State = attempts >= MaxAttempts ? TorLinkImportState.Failed : TorLinkImportState.Waiting,
                Attempts = attempts,
                RetryAt = attempts >= MaxAttempts ? null : DateTimeOffset.UtcNow + RetryDelay(attempts),
                UpdatedAt = DateTimeOffset.UtcNow,
                Message = Noted(attempts >= MaxAttempts ? L($"Les fichiers terminés sont introuvables dans le dossier de {Where(completion)}.", $"The finished files can’t be found in {Where(completion)}’s folder.") : L("Fichiers pas encore disponibles, nouvel essai bientôt.", "Files not available yet, trying again soon."))
            });
            return;
        }
        // The shows placed before: an episode named otherwise joins its show (« JoJo no Kimyou na Bouken - 05 » after « JoJos Bizarre Adventure S06E04 »).
        var known = Entries.Where(x => x.Id != completion.Id).ToList();
        // « Classer comme… » another kind wins over the series it was sent for.
        if (entry.ForcedKind is { } forced && forced != target?.Kind) target = null;
        var shows = await Task.Run(() => MediaPlanner.KnownShows(known), ct);
        ImportPlan Planned(string name) => MediaPlanner.Plan(name, completion.Source, files, libraries, entry.ForcedKind, shows, target, HintFor(completion.Id), tracked, x => LiveIndex.LengthOf(x.Path));
        // What an earlier attempt placed stays under its name: the rest joins it.
        if (tracked.Count == 0) entry = entry with { Name = completion.Name };
        var plan = await Task.Run(() => Planned(entry.Name), ct);
        // One film, its files read: the name chosen for it, if it says more. A show may have its numbers in its files alone,
        // and several films their names: the torrent's stays.
        if (tracked.Count == 0 && plan is { Kind: MediaKind.Movie, Ignored: null, Folders.Count: <= 1 }
            && await Task.Run(() => ChosenName.Of(completion.Name, completion.Chosen, (title, year) => MediaPlanner.Holds(libraries, shows, title, year)), ct) is var chosen && chosen != completion.Name)
        {
            entry = entry with { Name = chosen };
            plan = await Task.Run(() => Planned(chosen), ct);
        }
        if (plan.Ignored is { } reason) { Update(entry with { State = TorLinkImportState.Ignored, Message = reason, UpdatedAt = DateTimeOffset.UtcNow }); return; }
        if (plan.Problem is not null || !Directory.Exists(plan.LibraryRoot))
        {
            _blockedWith = libraries;
            // A folder chosen whose drive is unplugged (W4-2): its root kept, tried again as soon as it is back.
            var gone = plan.Problem is null && plan.LibraryRoot is { Length: > 0 } ? plan.LibraryRoot : null;
            Update(entry with
            {
                State = TorLinkImportState.Blocked,
                Kind = plan.Kind,
                LibraryRoot = gone,
                UpdatedAt = DateTimeOffset.UtcNow,
                Message = plan.Problem ?? L($"Dossier de bibliothèque introuvable : {plan.LibraryRoot}. Rangé dès qu’il revient.", $"Library folder not found: {plan.LibraryRoot}. Sorted as soon as it’s back.")
            });
            return;
        }
        // A few extras at once: Jellyfin analyses every new extra of a title together (ExtrasBatches).
        var result = await MediaImporter.ExecuteAsync(plan, mode, ct, ExtrasBatches.Size);
        // The download's folders in TorLink's, once emptied by the move, go too; TorLink's own folder stays.
        if (result.Moved) MediaImporter.PruneEmptyFolders(result.Placed.Select(x => Path.GetDirectoryName(x.Source)), [completion.Directory], TorLinkState.Playlist);
        // Episodes added to a pack already sorted: their numbers are looked at in their turn (RenumberAsync, B7-8).
        var outcome = Outcome(entry, plan, result, tracked, mode) with { NumbersChecked = entry.NumbersChecked && !result.Placed.Any(x => x.Role == "video") };
        // Only for a download leaving TorLink: a reclassified file crossing drives says nothing about TorLink's folder.
        if (result.OtherDrive) outcome = outcome with { Message = string.Join(" · ", new[] { outcome.Message, OtherDriveHint }.OfType<string>()) };
        outcome = outcome with { Message = Noted(outcome.Message) };
        // A file in use, a disk full, a folder refused for a moment: tried again by itself, later each time.
        if (outcome.State is TorLinkImportState.Partial or TorLinkImportState.Failed && result.Failures.Any(x => x.Transient))
        {
            var attempts = entry.Attempts + 1;
            outcome = attempts >= MaxAttempts ? outcome with { Attempts = attempts }
                : outcome with { Attempts = attempts, RetryAt = DateTimeOffset.UtcNow + RetryDelay(attempts), Message = string.Join(" · ", new[] { outcome.Message, RetryHint(RetryDelay(attempts)) }.OfType<string>()) };
        }
        else if (outcome.State is TorLinkImportState.Imported) outcome = outcome with { Attempts = 0 };
        // Interrupted by closing Mira: what was placed is kept, the rest follows at the next start.
        Update(result.Canceled ? outcome with { State = TorLinkImportState.Waiting, Message = L("Rangement interrompu : il reprendra à la prochaine ouverture de Mira.", "Sorting stopped: it’ll resume the next time Mira opens.") } : outcome);
        ct.ThrowIfCancellationRequested();
    }

    /// <summary>The downloader that has it, as Mira names it.</summary>
    private static string Where(TorLinkCompletion completion) => completion.Source == QBittorrentHistory.Source ? "qBittorrent" : "TorLink";

    /// <summary>
    /// The replacements whose download is finished in <paramref name="source"/>, to check and swap now (<see cref="ReplaceAsync"/>):
    /// TorLink, or qBittorrent for one watched while it came.
    /// </summary>
    public IReadOnlyList<TorLinkReplacement> Due(IDownloadSource source)
    {
        var waiting = Replacements.Where(x => x.State is ReplacementState.Waiting or ReplacementState.Swapping).ToList();
        if (waiting.Count == 0) return [];
        var finished = (source.ReadHistory() ?? []).Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return waiting.Where(x => finished.Contains(x.Id)).ToList();
    }

    /// <summary>
    /// « Remplacer par une meilleure version », once its downloader finished it: its video checked (one film or episode,
    /// readable by <paramref name="probe"/>, as long as the old file within <see cref="TitleUpgrade.LengthTolerance"/>), then
    /// put in the old file's place, which goes to the Recycle Bin by <paramref name="recycle"/> (<see cref="TitleSwap"/>), and
    /// written in the log as a title placed. <paramref name="prepare"/>, just before: the old title's state, kept to copy
    /// onto the new one, or why it waits (watched now) or cannot be (gone from Jellyfin).
    /// Null while its files are not all there; otherwise the replacement as it now is. Nothing changes when a check fails:
    /// the old file stays, the download stays where it is.
    /// </summary>
    public async Task<TorLinkReplacement?> ReplaceAsync(string id, IDownloadSource source, ImportMode mode, Func<TorLinkReplacement, CancellationToken, Task<ReplacementCheck>> prepare,
        Func<string, CancellationToken, Task<TimeSpan?>> probe, Func<string, bool> recycle, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (Replacement(id) is not { State: ReplacementState.Waiting or ReplacementState.Swapping } replacement) return Replacement(id);
            if (replacement.RetryAt > DateTimeOffset.UtcNow) return replacement;
            var history = await Task.Run(source.ReadHistory, ct);
            if (history?.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)) is not { } completion) return null;
            // Mira closed while the files changed: the old file still there means nothing happened (a new attempt clears
            // what it left); gone, the new one is in its place, or still beside it under its temporary name.
            if (replacement.State == ReplacementState.Swapping && Recover(replacement) is { } recovered)
                return recovered.Placed is { } path ? Swapped(replacement with { NewPath = path }, completion, path, false)
                    : Failed(replacement, completion, recovered.Problem ?? "", kept: false);
            if (replacement.State == ReplacementState.Swapping) replacement = replacement with { State = ReplacementState.Waiting };
            var files = await Task.Run(() => DownloadedFiles(source, completion), ct);
            if (files is null) return null;
            var videos = files.Where(f => ReleaseName.IsVideo(f.RelativePath) && !ReleaseName.InExtrasFolder(f.RelativePath)).ToList();
            var largest = videos.Count == 0 ? 0 : videos.Max(v => v.Length);
            // A clip called "sample" beside the feature is left out; anything else as long is another title.
            var features = videos.Where(v => v.Length >= largest * .5 && !(ReleaseName.IsSample(v.RelativePath) && v.Length < largest * .3)).ToList();
            if (features.Count != 1)
                return Failed(replacement, completion, features.Count == 0 ? L("Aucune vidéo dans ce téléchargement.", "No video in this download.")
                    : L("Ce téléchargement contient plusieurs vidéos : Mira ne sait pas laquelle garder.", "This download has several videos: Mira can’t tell which one to keep."));
            var video = features[0];
            if (await probe(video.Path, ct) is not { } length)
                return Failed(replacement, completion, L("Jellyfin ne sait pas lire la nouvelle version (ffprobe).", "Jellyfin can’t read the new version (ffprobe)."));
            var old = TimeSpan.FromTicks(replacement.Runtime);
            if (!TitleUpgrade.SameLength(old, length))
                return Failed(replacement, completion, L($"La nouvelle version dure {MediaItem.FormatDuration(length)}, l’ancienne {MediaItem.FormatDuration(old)} : un autre montage, ou un autre titre.",
                    $"The new version runs {MediaItem.FormatDuration(length)}, the old one {MediaItem.FormatDuration(old)}: another cut, or another title."));
            var check = await prepare(replacement, ct);
            if (check.Problem is { } problem) return Failed(replacement, completion, problem);
            if (check.Wait is { } wait) return Later(replacement, wait, counted: false);
            var subtitles = files.Where(f => ReleaseName.IsSubtitle(f.RelativePath) && !ReleaseName.IsSample(f.RelativePath) && !ReleaseName.InExtrasFolder(f.RelativePath)).ToList();
            var size = new FileInfo(replacement.OldPath) is { Exists: true } info ? info.Length : 0;
            replacement = replacement with { State = ReplacementState.Swapping, NewPath = TitleSwap.Destination(replacement.OldPath, video.Path), OldSize = size, Saved = check.Saved, Message = null };
            UpdateReplacement(replacement);
            var result = await TitleSwap.SwapAsync(replacement.OldPath, video, subtitles, mode, recycle, ct);
            if (result.Busy)
                return replacement.Attempts + 1 >= MaxBusy ? Failed(replacement, completion, L("L’ancien fichier est resté ouvert pendant plus d’une heure.", "The old file stayed open for over an hour."))
                    : Later(replacement with { State = ReplacementState.Waiting }, result.Problem ?? "", counted: true);
            if (result.NewPath is not { } placed) return Failed(replacement, completion, result.Problem ?? "", kept: !result.Recycled);
            if (result.Moved) MediaImporter.PruneEmptyFolders([Path.GetDirectoryName(video.Path)], [completion.Directory], TorLinkState.Playlist);
            return Swapped(replacement, completion, placed, result.Moved, result.Subtitles, video.RelativePath);
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Where a swap cut short by Mira's end stands: null when the old file is still there (nothing happened); otherwise the
    /// new file in its place (moved there now when it was still beside it), or why not.
    /// </summary>
    private static (string? Placed, string? Problem)? Recover(TorLinkReplacement replacement)
    {
        if (replacement.NewPath is not { } path) return File.Exists(replacement.OldPath) ? null : (null, Lost);
        var same = string.Equals(Path.GetFullPath(path), Path.GetFullPath(replacement.OldPath), StringComparison.OrdinalIgnoreCase);
        // Under the same name, the old file is the one of the size it had.
        if (File.Exists(replacement.OldPath) && (!same || new FileInfo(path).Length == replacement.OldSize)) return null;
        if (File.Exists(path)) return (path, null);
        var temporary = path + TitleSwap.Suffix;
        if (!File.Exists(temporary)) return (null, Lost);
        try { File.Move(temporary, path, false); JellyfinServiceAccess.ShareWithFolder(path); return (path, null); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, Lost); }
    }
    private static string Lost => L("Mira s’est fermé pendant le remplacement : l’ancien fichier est dans la Corbeille, la nouvelle version à côté du titre ou dans le dossier du téléchargement.",
        "Mira closed during the replacement: the old file is in the Recycle Bin, the new version beside the title or in the download’s folder.");

    /// <summary>Tried again in a few minutes: someone watches it (<paramref name="counted"/> false: as long as it takes), or it is open.</summary>
    private TorLinkReplacement Later(TorLinkReplacement replacement, string why, bool counted)
    {
        var later = replacement with { Message = why, Attempts = replacement.Attempts + (counted ? 1 : 0), RetryAt = DateTimeOffset.UtcNow + RetryEvery };
        UpdateReplacement(later);
        return later;
    }

    private TorLinkReplacement Swapped(TorLinkReplacement replacement, TorLinkCompletion completion, string placed, bool moved, IReadOnlyList<string>? subtitles = null, string? relative = null)
    {
        var done = replacement with { State = ReplacementState.Swapped, NewPath = placed, Message = null };
        UpdateReplacement(done);
        Update(new TorLinkImportEntry
        {
            Id = completion.Id, Name = completion.Name, Source = completion.Source, CompletedAt = completion.CompletedAt,
            State = TorLinkImportState.Imported, Title = replacement.Title, Folders = [Path.GetDirectoryName(placed) ?? placed],
            Files = (subtitles ?? []).Select(x => new TorLinkImportedFile(Path.GetFileName(x), x, "subtitle")).Prepend(new TorLinkImportedFile(relative ?? Path.GetFileName(placed), placed, "video")).ToList(),
            MovedOut = moved, Replaced = replacement.OldPath,
            // Mira tells Jellyfin itself, with the old file gone.
            Notified = true, UpdatedAt = DateTimeOffset.UtcNow
        });
        return done;
    }

    /// <param name="kept">The old file is where it was (every check that fails before the swap).</param>
    private TorLinkReplacement Failed(TorLinkReplacement replacement, TorLinkCompletion completion, string reason, bool kept = true)
    {
        var failed = replacement with { State = ReplacementState.Failed, Message = reason };
        UpdateReplacement(failed);
        Update(new TorLinkImportEntry
        {
            Id = completion.Id, Name = completion.Name, Source = completion.Source, CompletedAt = completion.CompletedAt,
            State = TorLinkImportState.Failed, Title = replacement.Title, Replaced = replacement.OldPath, Notified = true, UpdatedAt = DateTimeOffset.UtcNow,
            Message = kept ? string.Join(" ", reason, L($"L’ancien fichier reste ; le téléchargement aussi, dans {Where(completion)}.", $"The old file stays; so does the download, in {Where(completion)}.")) : reason
        });
        return failed;
    }

    /// <summary>Moves an imported download to another kind of library (film, series, anime), keeping its files.</summary>
    /// <param name="collections">The collections its title is in, to put it back in (<see cref="TorLinkImportEntry.Collections"/>), with those an earlier move still waits for.</param>
    /// <returns>The entry and the library folders it left, to report to Jellyfin.</returns>
    public async Task<(TorLinkImportEntry? Entry, IReadOnlyList<string> Left)> ReclassifyAsync(string id, MediaKind kind, MediaLibraries libraries, CancellationToken ct = default, IReadOnlyList<string>? collections = null)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (Find(id) is not { } entry || entry.Files.Count == 0 || entry.Kind == kind || entry.Replaced is not null) return (Find(id), []);
            // Its extras still arriving a few at a time are placed for the kind chosen first: the move waits for the last.
            if (entry.Extras is not null)
            {
                var later = entry with { Message = L("Ses bonus arrivent encore quelques-uns à la fois : choisis à nouveau « Classer » dans quelques minutes.", "Its extras are still arriving a few at a time: choose “Sort” again in a few minutes."), UpdatedAt = DateTimeOffset.UtcNow };
                Update(later); return (later, []);
            }
            // Only the links and copies Mira placed move; a file that was already in the library stays where it is.
            var sources = entry.Files.Where(f => !f.Found && File.Exists(f.Destination)).Select(f => new SourceFile(f.Destination, f.RelativePath, new FileInfo(f.Destination).Length)).ToList();
            if (sources.Count == 0)
            {
                var gone = entry with
                {
                    Message = entry.Files.All(f => f.Found) ? L("Ces fichiers étaient déjà dans la bibliothèque : Mira ne les déplace pas.", "These files were already in the library: Mira doesn’t move them.") : L("Les fichiers importés ont été déplacés ou supprimés depuis.", "The imported files have been moved or deleted since."),
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                Update(gone); return (gone, []);
            }
            var known = Entries.Where(x => x.Id != id).ToList();
            var plan = await Task.Run(() => MediaPlanner.Plan(entry.Name, entry.Source, sources, libraries, kind, MediaPlanner.KnownShows(known), placed: entry.Files), ct);
            if (plan.Problem is not null || plan.Ignored is not null || !Directory.Exists(plan.LibraryRoot))
            {
                // Ignored: the video was already in the library before Mira, so only side files would move.
                var message = plan.Problem ?? (plan.Ignored is not null ? L("La vidéo était déjà dans la bibliothèque : le classement reste tel quel.", "The video was already in the library: its sorting stays as it is.") : L($"Dossier de bibliothèque introuvable : {plan.LibraryRoot}", $"Library folder not found: {plan.LibraryRoot}"));
                var blocked = entry with { Message = message, UpdatedAt = DateTimeOffset.UtcNow };
                Update(blocked); return (blocked, []);
            }
            // Only Mira's own copies or links move here; TorLink's download is not touched.
            var result = await MediaImporter.ExecuteAsync(plan, ImportMode.Move, ct, ExtrasBatches.Size);
            var moved = result.Placed.Select(x => x.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var stayed = entry.Files.Where(f => !moved.Contains(f.Destination)).ToList();
            // Stopped halfway, Jellyfin's files wait for the rest: choosing the same kind again finishes the move.
            if (!result.Canceled) TitleFiles.Follow([.. result.Placed.Where(x => ReleaseName.IsVideo(x.Source)).Select(x => (x.Source, x.Destination))],
                [libraries.Movies, libraries.Series, libraries.Anime, entry.LibraryRoot], (entry.Kind == MediaKind.Movie) == (kind == MediaKind.Movie), stayed.Select(f => f.Destination));
            MediaImporter.PruneEmptyFolders(entry.Files.Select(f => Path.GetDirectoryName(f.Destination)), [libraries.Movies, libraries.Series, libraries.Anime, entry.LibraryRoot]);
            // Moving Mira's own link or copy does not change how the file first arrived. Interrupted by closing Mira:
            // every file stays tracked where it now is, and choosing the same kind again finishes the move.
            var updated = result.Canceled
                ? entry with
                {
                    State = TorLinkImportState.Partial,
                    Folders = entry.Folders.Concat(plan.Folders).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    Files = stayed.Concat(result.Placed.Select(x => new TorLinkImportedFile(x.RelativePath, x.Destination, x.Role))).ToList(),
                    Message = L("Classement interrompu : choisis à nouveau « Classer » pour le terminer.", "Sorting stopped: choose “Sort” again to finish it."),
                    Notified = false,
                    UpdatedAt = DateTimeOffset.UtcNow
                }
                : Outcome(entry, plan, result, stayed, ImportMode.Move) with
                {
                    Method = entry.Method,
                    MovedOut = entry.MovedOut,
                    ForcedKind = kind,
                    Collections = (entry.Collections ?? []).Union(collections ?? [], StringComparer.OrdinalIgnoreCase).ToList() is { Count: > 0 } kept ? kept : null
                };
            Update(updated);
            return (updated, entry.Folders.Where(x => !Directory.Exists(x) || !updated.Folders.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList());
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Whether the library still has what <paramref name="entry"/> says it has: a video it placed or found there, or the file
    /// that took its place. Null when nothing tells: not placed, or the library's drive unplugged. A better version of a
    /// title (<see cref="ReplaceAsync"/>) doesn't say its library: the one of <paramref name="libraries"/> that holds its file
    /// does; it stayed among the titles sorted for good once deleted (A1-2).
    /// </summary>
    public static bool? Present(TorLinkImportEntry entry, MediaLibraries? libraries = null)
    {
        if (entry.State is not (TorLinkImportState.Imported or TorLinkImportState.Partial or TorLinkImportState.Conflict)) return null;
        try
        {
            var file = entry.Files.FirstOrDefault(f => f.Role == "video")?.Destination ?? entry.Replaced;
            var root = entry.LibraryRoot is { Length: > 0 } own ? own : file is null || libraries is null ? null
                : new[] { libraries.Movies, libraries.Series, libraries.Anime }.OfType<string>().Where(x => x.Length > 0 && Path.GetFullPath(file).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(x)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).MaxBy(x => x.Length);
            if (root is null || !Directory.Exists(root)) return null;
            var files = entry.State is TorLinkImportState.Conflict ? entry.Occupied ?? [] : entry.Files.Where(f => f.Role == "video").Select(f => f.Destination).ToList();
            if (files.Count > 0) return files.Any(File.Exists);
            if (entry.Folders.Count == 0) return null;
            return entry.Folders.Any(x => Directory.Exists(x) && Directory.EnumerateFiles(x, "*", SearchOption.AllDirectories).Any(ReleaseName.IsVideo));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }
    /// <summary>
    /// The latest entries placed looked for in the library again (<see cref="Present"/>): one deleted since is marked
    /// <see cref="TorLinkImportEntry.Gone"/>, its extras still to come forgotten; one restored from the Recycle Bin no
    /// longer is. Only the journal changes.
    /// </summary>
    public void CheckPresent(MediaLibraries? libraries = null)
    {
        foreach (var entry in Entries.Take(60))
            // Placed again meanwhile: its new outcome stands.
            if (Present(entry, libraries) is { } present && (present == entry.Gone || !present && entry.Extras is not null) && Find(entry.Id) is { } now && now.State == entry.State && now.UpdatedAt == entry.UpdatedAt)
                Change(entry.Id, x => present ? x with { Gone = false } : Left(x));
    }
    /// <summary>Deleted from the library: its extras held back would make its folder again, with nothing else in it.</summary>
    private static TorLinkImportEntry Left(TorLinkImportEntry entry) => entry with { Gone = true, Extras = null, Message = entry.Extras is null ? entry.Message : null };

    public void MarkNotified(string id) => Change(id, x => x with { Notified = true });
    /// <summary>
    /// Downloads TorLink must stop sharing, not paused yet: moved out of its folder, and, unless the person keeps them
    /// shared (<paramref name="keepShared"/>, Settings), every one Mira is done with (placed, already in the library,
    /// refused…). TorLink's torrents are all public, and a public torrent stops being shared as soon as it is done: one
    /// already in the library stayed shared for good before (2026-12-21).
    /// </summary>
    public IReadOnlyList<string> SeedsToStop(bool keepShared)
    {
        lock (_sync)
            return _log.Entries.Where(x => !x.SeedPaused && (x.MovedOut || !keepShared && x.State is not (TorLinkImportState.Waiting or TorLinkImportState.Importing)))
                .Select(x => x.Id).ToList();
    }
    public void MarkSeedPaused(IEnumerable<string> ids) { foreach (var id in ids) Change(id, x => x with { SeedPaused = true }); }
    public void MarkAvailable(string id, string jellyfinId) => Change(id, x => x with { JellyfinId = jellyfinId });
    /// <summary>The title <paramref name="jellyfinId"/> is back in its collections, but for <paramref name="waiting"/>. Moved again meanwhile: its new title waits for them all.</summary>
    public void MarkCollected(string id, string jellyfinId, IReadOnlyList<string> waiting) => Change(id, x => x.JellyfinId == jellyfinId ? x with { Collections = waiting.Count > 0 ? waiting : null } : x);
    public void MarkNumbersChecked(string id) => Change(id, x => x with { NumbersChecked = true });
    /// <summary>Files renamed to their season's numbers: the entry lists them where they now are.</summary>
    public void MarkRenumbered(string id, IReadOnlyList<(string From, string To)> renames)
    {
        var moved = renames.ToDictionary(x => x.From, x => x.To, StringComparer.OrdinalIgnoreCase);
        Change(id, x => x with { NumbersChecked = true, Files = x.Files.Select(f => moved.TryGetValue(f.Destination, out var to) ? f with { Destination = to } : f).ToList() });
    }

    /// <summary>
    /// Finished files of a download, only once every video and subtitle is complete on disk; never outside TorLink's folder.
    /// A file an earlier attempt moved into the library (<paramref name="placed"/>) counts where it now is.
    /// </summary>
    public static List<SourceFile>? DownloadedFiles(IDownloadSource state, TorLinkCompletion completion, IReadOnlyList<TorLinkImportedFile>? placed = null) =>
        DownloadedFiles(state, completion, placed, out _);
    /// <summary><paramref name="torrentRefused"/>: the download's .torrent was too large to read; its files are looked for by name.</summary>
    public static List<SourceFile>? DownloadedFiles(IDownloadSource state, TorLinkCompletion completion, IReadOnlyList<TorLinkImportedFile>? placed, out bool torrentRefused)
    {
        torrentRefused = false;
        string root;
        try { root = Path.GetFullPath(completion.Directory); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        var prefix = root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        bool Inside(string path) => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        var ours = (placed ?? []).Where(f => !f.Found).GroupBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Destination, StringComparer.OrdinalIgnoreCase);
        SourceFile? Placed(string relative, long? length)
        {
            if (!ours.TryGetValue(relative, out var destination)) return null;
            var info = new FileInfo(destination);
            return info.Exists && (length is null || info.Length == length) ? new(destination, relative, info.Length) : null;
        }
        try
        {
            var metadata = state.ReadTorrent(completion.Id, out torrentRefused);
            if (metadata is { Files.Count: > 0 } torrent)
            {
                var files = new List<SourceFile>();
                foreach (var file in torrent.Files)
                {
                    var path = Path.GetFullPath(Path.Combine(root, file.RelativePath));
                    if (!Inside(path)) continue;
                    var media = ReleaseName.IsVideo(path) || ReleaseName.IsSubtitle(path);
                    var info = new FileInfo(path);
                    if (!info.Exists)
                    {
                        if (!media) continue;
                        if (Placed(file.RelativePath, file.Length) is { } moved) { files.Add(moved); continue; }
                        return null;
                    }
                    if (media && info.Length != file.Length) return null;
                    files.Add(new(path, file.RelativePath, info.Length));
                }
                return files;
            }
            // Without saved metadata: the file or folder named after the torrent, as WebTorrent names it.
            var sanitized = new string(completion.Name.Where(c => c >= 32 && "<>:\"/\\|?*".IndexOf(c) < 0).ToArray());
            foreach (var name in new[] { completion.Name, sanitized }.Where(x => x.Length > 0).Distinct())
            {
                var path = Path.GetFullPath(Path.Combine(root, name));
                if (!Inside(path)) continue;
                if (File.Exists(path)) return [new(path, name, new FileInfo(path).Length)];
                if (!Directory.Exists(path)) continue;
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
                var found = Directory.EnumerateFiles(path, "*", options).Take(20_000)
                    .Select(f => new SourceFile(f, Path.Combine(name, Path.GetRelativePath(path, f)), new FileInfo(f).Length)).ToList();
                var present = found.Select(f => f.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                return found.Concat(ours.Keys.Where(x => !present.Contains(x)).Select(x => Placed(x, null)).OfType<SourceFile>()).ToList();
            }
            // Everything already moved into the library by an earlier attempt.
            var moves = ours.Keys.Select(x => Placed(x, null)).OfType<SourceFile>().ToList();
            return moves.Count > 0 ? moves : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>Said when a new attempt is planned.</summary>
    public static string RetryHint(TimeSpan delay) => delay < TimeSpan.FromMinutes(1)
        ? L("Nouvel essai dans quelques secondes.", "Trying again in a few seconds.")
        : delay < TimeSpan.FromHours(1) ? L($"Nouvel essai dans {delay.TotalMinutes:0} min.", $"Trying again in {delay.TotalMinutes:0} min.")
        : L($"Nouvel essai dans {delay.TotalHours:0} h.", $"Trying again in {delay.TotalHours:0} h.");

    /// <summary>Said when the download's .torrent was over <see cref="Bencode"/>'s limits: Mira did not read it.</summary>
    public static string TorrentRefusedHint => L("Son fichier .torrent est trop gros pour que Mira le lise : ses fichiers sont cherchés d’après le nom du téléchargement.",
        "Its .torrent file is too big for Mira to read: its files are looked for by the download’s name.");
    /// <summary>Said when files crossed from another drive: the way to make the next moves instant.</summary>
    public static string OtherDriveHint => L("TorLink télécharge sur un autre disque que la bibliothèque : chaque fichier a été copié puis supprimé. Pour un déplacement instantané, choisis dans TorLink (touche o) un dossier sur le disque de la bibliothèque.",
        "TorLink downloads to another drive than the library: each file was copied, then deleted. For an instant move, choose in TorLink (o key) a folder on the library’s drive.");

    private static TorLinkImportEntry Outcome(TorLinkImportEntry entry, ImportPlan plan, ImportResult result, IReadOnlyList<TorLinkImportedFile> kept, ImportMode mode)
    {
        var placed = result.Placed.Concat(result.AlreadyThere).ToList();
        var held = result.Held ?? [];
        var total = plan.Operations.Count - held.Count;
        var state = placed.Count == total ? TorLinkImportState.Imported
            : placed.Count > 0 ? TorLinkImportState.Partial
            : result.Conflicts.Count > 0 ? TorLinkImportState.Conflict : TorLinkImportState.Failed;
        var problems = result.Conflicts.Count + result.Failures.Count;
        var message = state switch
        {
            TorLinkImportState.Imported => plan.Notes.Concat(held.Count > 0 ? [HeldNote(held.Count)] : []) is var notes && notes.Any() ? string.Join(" · ", notes) : null,
            TorLinkImportState.Partial => L($"{placed.Count} fichier{(placed.Count > 1 ? "s" : "")} placé{(placed.Count > 1 ? "s" : "")}, {problems} non placé{(problems > 1 ? "s" : "")} : ",
                $"{placed.Count} {(placed.Count == 1 ? "file" : "files")} in place, {problems} not: ") + (result.Conflicts.FirstOrDefault()?.Reason ?? result.Failures.FirstOrDefault()?.Reason),
            TorLinkImportState.Conflict => L("Déjà dans la bibliothèque avec un fichier différent : rien n’a été remplacé.", "Already in the library with a different file: nothing was replaced."),
            _ => result.Failures.FirstOrDefault()?.Reason ?? L("Aucun fichier n’a pu être placé.", "No file could be put in place.")
        };
        // A same-size file already at its destination is Mira's own when it was tracked, when it is the source itself
        // (a file moved earlier) or a hard link of it; otherwise it was found there and Mira will never move it.
        var ours = kept.Select(x => x.Destination).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = kept
            .Concat(result.Placed.Select(x => new TorLinkImportedFile(x.RelativePath, x.Destination, x.Role)))
            .Concat(result.AlreadyThere.Select(x => new TorLinkImportedFile(x.RelativePath, x.Destination, x.Role, Found: !ours.Contains(x.Destination) && !MediaImporter.IsSameFile(x.Source, x.Destination))))
            .DistinctBy(x => x.Destination, StringComparer.OrdinalIgnoreCase).ToList();
        return entry with
        {
            State = state,
            Kind = plan.Kind,
            Title = plan.Title,
            LibraryRoot = plan.LibraryRoot,
            Folders = plan.Folders,
            Files = files,
            Method = result.Method ?? entry.Method ?? (result.AlreadyThere.Count > 0 ? L("déjà présent", "already there") : null),
            Message = message,
            MovedOut = entry.MovedOut || result.Moved,
            Notified = false,
            JellyfinId = null,
            Occupied = state is TorLinkImportState.Conflict ? result.Conflicts.Select(x => x.Operation).Where(x => x.Role == "video").Select(x => x.Destination).ToList() is { Count: > 0 } videos ? videos : null : null,
            Gone = false,
            Extras = held.Count > 0 ? new HeldExtras(held, mode, DateTimeOffset.UtcNow) : null,
            UpdatedAt = DateTimeOffset.UtcNow
        };
    }

    private static string HeldNote(int count) => Count(count, $"bonus de plus arrive {ExtrasBatches.Size} par {ExtrasBatches.Size}", $"bonus de plus arrivent {ExtrasBatches.Size} par {ExtrasBatches.Size}",
        $"more extra on its way, {ExtrasBatches.Size} at a time", $"more extras on their way, {ExtrasBatches.Size} at a time");

    /// <summary>
    /// The next few extras held back (<see cref="ExtrasBatches.Next"/>) placed now, as the import placed the others, and
    /// Jellyfin told again about the title's folders. Null when the download has none waiting.
    /// </summary>
    public async Task<TorLinkImportEntry?> PlaceHeldAsync(string id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (Find(id) is not { Extras: { } held } entry) return null;
            // Deleted meanwhile, before anything noticed.
            if (Present(entry) == false) { Update(Left(entry)); return null; }
            var batch = ExtrasBatches.Next(held.Operations);
            // Within the library and the title folders the import chose: never anywhere else.
            var plan = new ImportPlan(entry.Kind ?? MediaKind.Movie, entry.Title, entry.LibraryRoot, entry.Folders, batch, [], OtherRoots: entry.Folders);
            var result = await MediaImporter.ExecuteAsync(plan, held.Mode, ct);
            var done = result.Placed.Concat(result.AlreadyThere).Concat(result.Conflicts.Select(x => x.Operation)).Concat(result.Failures.Select(x => x.Operation)).ToHashSet();
            var left = held.Operations.Where(x => !done.Contains(x)).ToList();
            // A file moved from elsewhere in the library (« Classer comme… ») is tracked where it now is.
            var moved = result.Placed.Select(x => x.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var files = entry.Files.Where(f => !moved.Contains(f.Destination))
                .Concat(result.Placed.Select(x => new TorLinkImportedFile(x.RelativePath, x.Destination, x.Role)))
                .Concat(result.AlreadyThere.Select(x => new TorLinkImportedFile(x.RelativePath, x.Destination, x.Role, Found: !MediaImporter.IsSameFile(x.Source, x.Destination))))
                .DistinctBy(x => x.Destination, StringComparer.OrdinalIgnoreCase).ToList();
            var problems = result.Conflicts.Count + result.Failures.Count;
            var note = left.Count > 0 ? HeldNote(left.Count) : problems > 0
                ? Count(problems, "bonus non placé", "bonus non placés", "extra not in place", "extras not in place") + L(" : ", ": ") + (result.Conflicts.FirstOrDefault()?.Reason ?? result.Failures.FirstOrDefault()?.Reason)
                : null;
            // What the import said besides (files left in the downloads) stays said once the extras are in.
            var said = (entry.Message ?? "").Split(" · ").Where(x => x.Length > 0 && x != HeldNote(held.Operations.Count)).Concat(note is null ? [] : [note]).ToList();
            var updated = entry with
            {
                Files = files,
                Extras = left.Count > 0 && !result.Canceled ? held with { Operations = left, At = DateTimeOffset.UtcNow } : left.Count > 0 ? held : null,
                MovedOut = entry.MovedOut || result.Moved,
                Message = said.Count > 0 ? string.Join(" · ", said) : null,
                // Jellyfin is told about the title's folders again (NotifyAsync): it looks now rather than in a minute.
                Notified = result.Placed.Count == 0 && entry.Notified,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            Update(updated);
            return updated;
        }
        finally { _gate.Release(); }
    }

    private void Change(string id, Func<TorLinkImportEntry, TorLinkImportEntry> change)
    {
        TorLinkImportEntry? updated = null;
        lock (_sync)
        {
            var index = _log.Entries.FindIndex(x => x.Id == id);
            if (index < 0) return;
            updated = _log.Entries[index] = change(_log.Entries[index]);
        }
        Save(); Changed?.Invoke(updated);
    }

    private void Update(TorLinkImportEntry entry)
    {
        lock (_sync)
        {
            _log.Entries.RemoveAll(x => x.Id == entry.Id);
            _log.Entries.Insert(0, entry);
            if (_log.Entries.Count > MaxEntries) _log.Entries.RemoveRange(MaxEntries, _log.Entries.Count - MaxEntries);
        }
        Save(); Changed?.Invoke(entry);
    }

    private TorLinkImportLog Load(TimeSpan patience)
    {
        string? text;
        try { text = ServerFile.Read(_path, patience); _held = false; }
        catch (FileHeldException) { _held = true; return new() { Baseline = DateTimeOffset.UtcNow }; }
        if (text is not null)
        {
            try
            {
                if (JsonSerializer.Deserialize<TorLinkImportLog>(text, Json.Options) is { } log)
                {
                    // An import interrupted by closing Mira is simply tried again; incomplete entries are dropped.
                    log.Entries = (log.Entries ?? []).Where(x => x is not null && x.Id is not null && TorLinkState.IsInfoHash(x.Id))
                        .Select(x => x with
                        {
                            State = x.State == TorLinkImportState.Importing ? TorLinkImportState.Waiting : x.State,
                            Name = x.Name ?? "",
                            Title = x.Title ?? "",
                            Folders = x.Folders ?? [],
                            Files = (x.Files ?? []).Where(f => f is { Destination: not null, RelativePath: not null }).ToList()
                        }).ToList();
                    log.Expected = (log.Expected ?? []).Where(x => x is { Id: not null, Target: { Root: not null, Folder: not null } } && TorLinkState.IsInfoHash(x.Id)).ToList();
                    log.Hints = (log.Hints ?? []).Where(x => x is { Id: not null } && TorLinkState.IsInfoHash(x.Id) && Enum.IsDefined(x.Kind)).ToList();
                    log.Replacements = (log.Replacements ?? []).Where(x => x is { Id: not null, ItemId: not null, OldPath: not null } && TorLinkState.IsInfoHash(x.Id)).ToList();
                    return log;
                }
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException) { }
            // Unreadable: kept aside instead of being lost, then a new log starts.
            try { File.Copy(_path, _path + ".bad-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"), true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        var created = new TorLinkImportLog { Baseline = DateTimeOffset.UtcNow };
        Write(created);
        return created;
    }

    private void Save() { lock (_sync) if (Readable()) Write(_log); }
    private void Write(TorLinkImportLog log)
    {
        try
        {
            WholeFile.Write(_path, JsonSerializer.SerializeToUtf8Bytes(log, Json.Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
