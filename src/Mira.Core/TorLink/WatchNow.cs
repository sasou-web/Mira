using System.Globalization;

namespace Mira.Core.TorLink;

// « Watch now » (ogsas, 2026-12-04: « lancer un titre que tu n'as pas, la lecture démarre pendant que le torrent arrive »,
// « je veux 0 erreurs »): a film or an episode the library lacks plays while the qBittorrent of the PC of Jellyfin downloads
// it in order. The file goes through the Mira extension (/Mira/live), which serves only the pieces that have arrived; once
// finished, it is sorted like any download. This file holds the rules shared by the agent, the extension and the apps:
// which release, when to start, how much has arrived, what each state says. Linked into the extension.

/// <summary>Where a « Watch now » is.</summary>
public enum LivePhase
{
    /// <summary>The agent hasn't taken it yet.</summary>
    Waiting,
    /// <summary>qBittorrent looks for the people sharing it (no metadata yet).</summary>
    Connecting,
    /// <summary>The start is arriving; not enough to play without stopping.</summary>
    Loading,
    /// <summary>The download is slower than the film: playable later (<see cref="LiveState.Eta"/>).</summary>
    Slow,
    /// <summary>Enough has arrived: play.</summary>
    Ready,
    /// <summary>Nothing has arrived for <see cref="WatchNow.Stall"/> while the film needs more: another release is offered.</summary>
    Stalled,
    /// <summary>Everything has arrived (the file is whole), before or after sorting.</summary>
    Done,
    /// <summary>Given up: <see cref="LiveState.Error"/> says why.</summary>
    Failed,
}

/// <summary>Why a « Watch now » was given up (<see cref="LivePhase.Failed"/>).</summary>
public enum LiveFailure { Nobody, NoRoom, NoVideo, Refused, Agent, Cancelled }

/// <summary>
/// The pieces of a torrent that hold one file: <paramref name="PieceSize"/>, where the file starts in the torrent
/// (<paramref name="FileOffset"/>), its size, and which pieces have arrived (one bit per piece of the torrent from
/// <paramref name="FirstPiece"/>, the first one holding the file, as qBittorrent's torrents/pieceStates gives them: 2 =
/// downloaded). Never a byte of a piece not verified: a sparse file reads as zeros where nothing has arrived.
/// </summary>
public sealed record LivePieces(long PieceSize, long FileOffset, long FileSize, int FirstPiece, bool[] Arrived)
{
    /// <summary>From qBittorrent: piece states of the whole torrent, piece size, the file's offset and size.</summary>
    public static LivePieces Of(IReadOnlyList<int> states, long pieceSize, long fileOffset, long fileSize)
    {
        if (pieceSize <= 0 || fileSize < 0 || fileOffset < 0) throw new ArgumentException("Pieces");
        var first = (int)(fileOffset / pieceSize);
        var last = fileSize == 0 ? first : (int)((fileOffset + fileSize - 1) / pieceSize);
        var arrived = new bool[Math.Max(0, last - first + 1)];
        for (var i = 0; i < arrived.Length; i++) arrived[i] = first + i < states.Count && states[first + i] == 2;
        return new(pieceSize, fileOffset, fileSize, first, arrived);
    }

    /// <summary>The bytes of the file that can be read from <paramref name="from"/> on, in one run (0: the piece there hasn't arrived).</summary>
    public long Available(long from)
    {
        if (from < 0 || from >= FileSize) return 0;
        var piece = (int)((FileOffset + from) / PieceSize) - FirstPiece;
        var end = piece;
        while (end < Arrived.Length && Arrived[end]) end++;
        if (end == piece) return 0;
        var stop = Math.Min(FileSize, (long)(FirstPiece + end) * PieceSize - FileOffset);
        return Math.Max(0, stop - from);
    }

    /// <summary>The file whole.</summary>
    public bool Whole => Arrived.All(x => x);

    /// <summary>Bytes that have arrived, anywhere in the file.</summary>
    public long Bytes
    {
        get
        {
            long total = 0;
            for (var i = 0; i < Arrived.Length; i++)
            {
                if (!Arrived[i]) continue;
                var start = Math.Max(0, (long)(FirstPiece + i) * PieceSize - FileOffset);
                var end = Math.Min(FileSize, (long)(FirstPiece + i + 1) * PieceSize - FileOffset);
                total += Math.Max(0, end - start);
            }
            return total;
        }
    }

    /// <summary>The end of the file (an MKV's or MP4's index often sits there) has arrived: its last <paramref name="bytes"/>.</summary>
    public bool Tail(long bytes) => FileSize == 0 || Available(Math.Max(0, FileSize - Math.Min(bytes, FileSize))) >= Math.Min(bytes, FileSize);

    /// <summary>One bit per piece, for the agent's report (base64), and back.</summary>
    public string Bits()
    {
        var bytes = new byte[(Arrived.Length + 7) / 8];
        for (var i = 0; i < Arrived.Length; i++) if (Arrived[i]) bytes[i / 8] |= (byte)(1 << (i % 8));
        return Convert.ToBase64String(bytes);
    }

    public static LivePieces? FromBits(long pieceSize, long fileOffset, long fileSize, string? bits)
    {
        if (pieceSize <= 0 || fileSize < 0 || fileOffset < 0 || bits is null) return null;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(bits); } catch (FormatException) { return null; }
        var first = (int)(fileOffset / pieceSize);
        var last = fileSize == 0 ? first : (int)((fileOffset + fileSize - 1) / pieceSize);
        var arrived = new bool[last - first + 1];
        if (bytes.Length < (arrived.Length + 7) / 8) return null;
        for (var i = 0; i < arrived.Length; i++) arrived[i] = (bytes[i / 8] & (1 << (i % 8))) != 0;
        return new(pieceSize, fileOffset, fileSize, first, arrived);
    }
}

/// <summary>When to start, and what to say meanwhile (<see cref="WatchNow.Judge"/>).</summary>
public sealed record LiveVerdict(LivePhase Phase, int Percent, TimeSpan? Eta);

/// <summary>
/// What the apps read of a « Watch now » (GET /Mira/live/{id}). <paramref name="Seconds"/>: how far the film can be played from its
/// start, said by the extension once an iPhone opened a stream of it (its player doesn't read the file, whose bytes say nothing to it).
/// </summary>
public sealed record LiveState(string Id, LivePhase Phase, int Percent, long? Eta, long Speed, int Peers, long Size, long Arrived,
    string? Name, string? Quality, int Source, int Sources, string? Error, LiveFailure? Failure = null, string? ItemId = null, int? Next = null, long Edge = 0,
    double? Seconds = null);

/// <summary>
/// What to watch, as any page knows it (Downloads' result, a title page's missing episodes, « Discover »): a title, its year,
/// film or series, the episode wanted, the original title in Latin letters and its length when known. The app searches it on
/// the PC of Jellyfin (the same search as « Get »), keeps <see cref="WatchNow.Candidates"/> and asks /Mira/live.
/// </summary>
public sealed record WatchNowTarget(string Title, int? Year, bool Series, int? Season = null, int? Episode = null, string? OriginalTitle = null,
    long? RuntimeTicks = null, string? SeriesId = null, bool Anime = false);

/// <summary>
/// The releases found for a <see cref="WatchNowTarget"/> on the PC of Jellyfin (<see cref="WatchNow.Choose"/>), best first;
/// <paramref name="SearchId"/>: the relay's search they came from (null when searched on this very PC).
/// </summary>
public sealed record WatchNowFound(string? SearchId, List<RankedRelease> Releases);

/// <summary>A « Watch now » asked by an app: results of a search (ids the relay keeps the magnets of), best first.</summary>
public sealed record LiveAsk(List<string> Hits, int? Season = null, int? Episode = null, long? Runtime = null, string? SeriesId = null);

/// <summary>
/// What the agent gets: the releases to try in turn, the episode wanted in a pack, the film's length when Jellyfin knows it,
/// and where it was found (<paramref name="Kind"/>: « movies », « tv » or « anime », as a search's category) so that it is
/// sorted like « Get » once finished: an episode into its series' folder (<paramref name="SeriesId"/>), the rest by kind.
/// <paramref name="Download"/>: the info hash of a download already under way on the PC of Jellyfin that someone wants to
/// watch while it arrives (« Play » on a title still downloading): TorLink can't say which pieces it has, so the agent hands
/// it over to qBittorrent (<see cref="LiveHandover"/>); one already in qBittorrent is simply put in order.
/// </summary>
public sealed record LiveWork(string Id, List<LiveRelease> Releases, int? Season, int? Episode, long? Runtime, string? SeriesId, string? Kind = null, string? Download = null);
public sealed record LiveRelease(string Magnet, string Name, long Size, int Seeders, string Source);

/// <summary>
/// An order from the apps to the agent: switch to the next release (next), give up what never played (stop: what « Watch now »
/// added goes, what was there before stays), let it download on (keep, closed on the way), or « Stop and delete » (delete:
/// always removed with its files, unless someone else watches it).
/// </summary>
public sealed record LiveControl(string Id, string Action);

/// <summary>
/// What the agent reports of a « Watch now » each second: its state for the apps and, once the file is known, where it is
/// and which pieces have arrived (the extension serves those bytes only).
/// </summary>
public sealed record LiveReport(LiveState State, string? Path, long PieceSize, long FileOffset, string? Bits);

/// <summary>
/// The agent's « Watch now » report (POST /Mira/live/agent). <paramref name="Handover"/>: it can watch a download already
/// under way (<see cref="LiveWork.Download"/>; after 0.9.30, an older agent leaves it out). <paramref name="Deletes"/>: it
/// knows the order « delete » (after 0.9.34, an older agent is told « stop »).
/// </summary>
public sealed record LiveAgentReport(List<LiveReport>? Reports, bool Handover = false, bool Deletes = false);

/// <summary>
/// What the PC's other downloader did with a download handed over to qBittorrent: <paramref name="Paused"/> when it had it
/// (paused until qBittorrent's copy plays, then deleted; resumed when it doesn't), and the fuller magnet link it knows
/// (with its trackers) when the relay's has none. <paramref name="Percent"/>: how much of it it had, for a Mira closed
/// before the film played (the copy that has the most goes on); TorLink's API doesn't say it in bytes.
/// </summary>
public sealed record LiveHandover(bool Paused, string? Magnet, int Percent = 0);

/// <summary>
/// What the agent leaves with: new « Watch now », orders, the ones an app still reads (the others, past
/// <see cref="WatchNow.Forgotten"/>, download on as plain downloads), and when to come back (seconds).
/// </summary>
public sealed record LiveAgentWork(List<LiveWork> Starts, List<LiveControl> Controls, List<string> Read, int Next);

public static class WatchNow
{
    /// <summary>The same title asked again (the same film, or the same episode of the same series).</summary>
    public static bool Same(WatchNowTarget a, WatchNowTarget b) =>
        a.Series == b.Series && a.Season == b.Season && a.Episode == b.Episode && a.Year == b.Year
        && string.Equals(a.Title.Trim(), b.Title.Trim(), StringComparison.OrdinalIgnoreCase);
    /// <summary>The search's category of a title: where it is sorted once finished (<see cref="LiveWork.Kind"/>).</summary>
    public static string Category(WatchNowTarget target) => target.Anime ? "anime" : target.Series ? "tv" : "movies";
    /// <summary>
    /// A result's title without the year it ends with when that is the year shown under it: « Night of the Living Dead
    /// (1968) » then « 1968 » on the curtain and in the player (Dell, 2026-12-09).
    /// </summary>
    public static string TitleOf(string title, int? year) =>
        year is { } y && title.TrimEnd() is var t && t.EndsWith($"({y})", StringComparison.Ordinal) && t[..^6].TrimEnd() is { Length: > 0 } bare ? bare : title;
    /// <summary>Fewer people sharing than this: not tried for « Watch now » (a site that never says, SubsPlease, aside).</summary>
    public const int MinSeeders = 5;
    /// <summary>At most this many releases tried in turn.</summary>
    public const int Tries = 3;
    /// <summary>No metadata after this: the next release.</summary>
    public static readonly TimeSpan Connect = TimeSpan.FromSeconds(45);
    /// <summary>Nothing arrived for this long while the film needs more: <see cref="LivePhase.Stalled"/>.</summary>
    public static readonly TimeSpan Stall = TimeSpan.FromSeconds(60);
    /// <summary>The start that has to be there: this much of the film, and at least <see cref="MinStart"/> bytes.</summary>
    public static readonly TimeSpan StartSeconds = TimeSpan.FromSeconds(30);
    public const long MinStart = 16L << 20;
    /// <summary>The end of the file asked first (qBittorrent's « first and last pieces »).</summary>
    public const long TailBytes = 4L << 20;
    /// <summary>The speed counted for the rest: measured × this (a source slows down, peers leave).</summary>
    public const double Margin = 0.85;
    /// <summary>At most this many bits per second for a film to stay playable while it arrives (a 4K remux is not for « Watch now »).</summary>
    public const long MaxBitrate = 25_000_000;
    /// <summary>A « Watch now » nobody reads (no app asked its state) for this long, and not finished: it downloads on as a plain download.</summary>
    public static readonly TimeSpan Forgotten = TimeSpan.FromMinutes(10);

    /// <summary>How long the film lasts: Jellyfin's runtime when it knows it, otherwise what a film, an anime or a series episode usually lasts.</summary>
    public static TimeSpan Runtime(ReleaseInfo release, string? category, long? ticks)
    {
        if (ticks is > 0) return TimeSpan.FromTicks(ticks.Value);
        if (release.Episode is not null || release.Pack) return category == "anime" || release.Fansub ? TimeSpan.FromMinutes(24) : TimeSpan.FromMinutes(45);
        return category == "anime" ? TimeSpan.FromMinutes(24) : TimeSpan.FromMinutes(110);
    }

    /// <summary>
    /// The releases of a title to try in turn (at most <see cref="Tries"/>), best first as the page ranks them: never a
    /// filmed-in-a-theater copy, a dead one, one too few share (<see cref="MinSeeders"/>), one whose bitrate a connection
    /// can't follow (<see cref="MaxBitrate"/>), nor a pack when an episode isn't asked (the pack's file is chosen by the agent).
    /// </summary>
    public static List<RankedRelease> Candidates(ReleaseGroup group, int? episode = null, long? runtimeTicks = null) =>
        Candidates(new[] { group.Best }.Concat(group.Others), group.Category, episode, runtimeTicks);

    private static List<RankedRelease> Candidates(IEnumerable<RankedRelease> all, string? category, int? episode, long? runtimeTicks)
    {
        bool Fits(RankedRelease x)
        {
            if (x.Release.Source == "cam" || ReleaseRanking.Dead(x)) return false;
            if (ReleaseRanking.ReportsHealth(x.Hit.Source) && x.Hit.Seeders < MinSeeders) return false;
            if (x.Release.Pack && episode is null) return false;
            if (!x.Release.Pack && x.Hit.Size > 0)
            {
                var seconds = Runtime(x.Release, x.Hit.Category ?? category, runtimeTicks).TotalSeconds;
                if (x.Hit.Size * 8 / seconds > MaxBitrate) return false;
            }
            return true;
        }
        // Singles before packs (a pack's episode comes only after its metadata), then the page's order.
        return all.Where(Fits).OrderBy(x => x.Release.Pack).ThenByDescending(x => x.Score).ThenByDescending(x => x.Hit.Seeders).Take(Tries).ToList();
    }

    /// <summary>
    /// The releases of a search that are this very title, best first, at most <see cref="Tries"/>: a film of the same name
    /// (or original name) and year (±1, a release without a year passes); for an episode, that episode alone under its
    /// season (numbered without a season: only in the first season), or a pack of its season. The search itself and what
    /// is done with the choice (watched now, or simply downloaded) are the app's.
    /// </summary>
    public static List<RankedRelease> Choose(WatchNowTarget target, IEnumerable<RelayHit> hits, bool french, IReadOnlyCollection<string>? spoken = null)
    {
        var keys = new[] { target.Title, target.OriginalTitle }.Select(ReleaseRanking.TitleKey).Where(x => x.Length > 0).ToHashSet();
        var category = target.Anime ? "anime" : target.Series ? "tv" : "movies";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fitting = new List<RankedRelease>();
        var order = 0;
        foreach (var hit in hits)
        {
            if (!seen.Add(hit.Id) || ReleaseRanking.Of(ReleaseRanking.Parse(hit.Name), keys) is not { } release) continue;
            if (release.Year is { } year && target.Year is { } born && Math.Abs(year - born) > 1) continue;
            if (!target.Series)
            {
                if (release.Pack || release.Episode is not null || release.Season is not null) continue;
            }
            else if (target.Episode is not { } episode) continue;
            else if (release.Pack || release.Episode is null)
            {
                // A pack of the season asked (« S02 », « S02E01-E09 » that holds the episode; « (01-28) », « [Batch] »: the first).
                if (ReleaseRanking.PackSeason(hit.Name, release) != (target.Season ?? 1) || release.Episode is { } from && (from > episode || (release.LastEpisode ?? from) < episode)) continue;
                release = release with { Pack = true };
            }
            else
            {
                if (release.Episode != episode || release.LastEpisode is { } last && last != episode || release.Half is not null) continue;
                if (release.Season is { } season ? season != (target.Season ?? 1) : (target.Season ?? 1) != 1) continue;
            }
            fitting.Add(new RankedRelease(hit, release, order++, ReleaseRanking.Score(hit, release, french, hit.Category ?? category, spoken)));
        }
        return Candidates(fitting, category, target.Series ? target.Episode : null, target.RuntimeTicks);
    }

    /// <summary>
    /// Whether the film can start: its start (<see cref="StartSeconds"/>) and its end (<see cref="TailBytes"/>) arrived, and
    /// enough in hand that playing never catches up with the download. Playing at b bytes/s while x bytes are in hand and the
    /// rest arrives at r: x + r·t ≥ b·t until the end, the worst at the end, so x ≥ size·(1 − r/b) (r counted at
    /// <see cref="Margin"/>). Slower: the time until then, said as <see cref="LivePhase.Slow"/> past two minutes.
    /// </summary>
    public static LiveVerdict Judge(LivePieces pieces, double speed, TimeSpan runtime)
    {
        if (pieces.Whole) return new(LivePhase.Ready, 100, TimeSpan.Zero);
        var size = Math.Max(1, pieces.FileSize);
        var bitrate = size / Math.Max(60, runtime.TotalSeconds);
        var start = Math.Min(size, Math.Max(MinStart, (long)(bitrate * StartSeconds.TotalSeconds)));
        var rate = Math.Max(0, speed) * Margin;
        var safe = rate >= bitrate ? 0 : (long)Math.Ceiling(size * (1 - rate / bitrate));
        var need = Math.Min(size, Math.Max(start, safe));
        var have = pieces.Available(0);
        var tail = Ended(pieces);
        var percent = (int)Math.Clamp(Math.Floor(100.0 * have / need), 0, 99);
        if (have >= need && tail) return new(LivePhase.Ready, 100, TimeSpan.Zero);
        TimeSpan? eta = rate > 0 ? TimeSpan.FromSeconds(Math.Ceiling((need - Math.Min(have, need) + (tail ? 0 : TailBytes)) / Math.Max(1, speed))) : null;
        var slow = safe > start && eta is { } e && e > TimeSpan.FromMinutes(2);
        return new(slow ? LivePhase.Slow : LivePhase.Loading, percent, eta);
    }

    /// <summary>What qBittorrent fetches first at each end with « first and last pieces first »: 1 % of the file, at least a piece.</summary>
    private static long Ends(LivePieces pieces) => Math.Max(1, (long)Math.Ceiling(Math.Max(1, pieces.FileSize) * 0.01 / Math.Max(1, pieces.PieceSize))) * Math.Max(1, pieces.PieceSize);

    /// <summary>Its end is there; never more than <see cref="TailBytes"/> asked (sequential downloads bring the rest of the end only at the end).</summary>
    public static bool Ended(LivePieces pieces) => pieces.Tail(Math.Min(TailBytes, Ends(pieces)));

    /// <summary>The start came and went on without the end: qBittorrent no longer fetches its first and last pieces first.</summary>
    public static bool EndForgotten(LivePieces pieces) => !Ended(pieces) && pieces.Available(0) >= Ends(pieces) + MinStart;

    /// <summary>
    /// The file of a torrent to play: the episode asked in a pack, otherwise the biggest video (never a sample).
    /// <paramref name="name"/>: the torrent's, for files that only have a number (« Show Season 2/02 - Two.mkv »), read then as
    /// they will be placed (<see cref="MediaPlanner"/>).
    /// </summary>
    public static int? FileOf(IReadOnlyList<LinkFile> files, int? season, int? episode, string? name = null)
    {
        static bool Video(LinkFile f) => VideoExtensions.Contains(Path.GetExtension(f.Path).ToLowerInvariant())
            && !f.Path.Replace('\\', '/').Split('/').Any(p => p.Equals("sample", StringComparison.OrdinalIgnoreCase) || p.Equals("samples", StringComparison.OrdinalIgnoreCase))
            && !Path.GetFileNameWithoutExtension(f.Path).EndsWith("sample", StringComparison.OrdinalIgnoreCase);
        var videos = files.Where(Video).ToList();
        if (videos.Count == 0) return null;
        if (episode is { } wanted)
        {
            // Its season, said by its name or its folder (« Season 2/Show - 03 »); « S02E03-E04 » has the fourth too.
            var matching = videos.Select(f => (File: f, Release: ReleaseRanking.Parse(Path.GetFileNameWithoutExtension(f.Path))))
                .Where(x => x.Release.Episode is { } first && (first == wanted || first < wanted && wanted <= x.Release.LastEpisode))
                .Select(x => (x.File, x.Release, Season: ReleaseRanking.SeasonOf(x.Release, x.File.Path), Exact: x.Release.Episode == wanted))
                .OrderByDescending(x => x.Exact).ThenByDescending(x => x.File.Size).ToList();
            if (matching.Where(x => season is null || x.Season is null || x.Season == season).Select(x => x.File).FirstOrDefault() is { } file) return file.Index;
            // Numbered from the show's beginning, all in its first season's folder: that number alone says which.
            if (matching is [{ Release.Absolute: true } only] && wanted > ReleaseRanking.LongSeason) return only.File.Index;
            if (videos.Count > 1)
            {
                name ??= videos.Select(f => f.Path.Split('\\', '/')).ToList() is var paths && paths.All(p => p.Length > 1 && p[0] == paths[0][0]) ? paths[0][0] : "";
                return MagnetLinks.Read(name, [.. videos.Select(f => f with { Path = f.Path.Replace('\\', '/') })], MediaKind.Series).Episodes
                    .Where(e => (season is null || e.Season == season) && e.Number <= wanted && wanted <= (e.Last ?? e.Number))
                    .OrderByDescending(e => e.Number == wanted).Select(e => (int?)e.Files[0]).FirstOrDefault();
            }
        }
        return videos.OrderByDescending(f => f.Size).First().Index;
    }

    private static readonly HashSet<string> VideoExtensions = [".mkv", ".mp4", ".m4v", ".avi", ".webm", ".mov", ".ts", ".m2ts", ".wmv"];

    // ───────── words (English first, French beside; the same in every app)

    /// <summary>What the PC of Jellyfin is asked to search for a title: the film and its year, the season of an episode (its packs come with it), an anime's name.</summary>
    public static string Query(WatchNowTarget target) => target.Series
        ? target.Anime ? target.Title : $"{target.Title} S{target.Season ?? 1:00}"
        : target.Year is { } year ? $"{target.Title} {year}" : target.Title;

    public static string Button => L("Regarder maintenant", "Watch now");
    public static string Eyebrow => L("REGARDER MAINTENANT", "WATCH NOW");
    public static string Looking => L("Recherche d’une bonne source…", "Looking for a good source…");
    public static string Found => L("Bonne source trouvée", "Found a good source");
    public static string FoundCount(int count) => L($"{count} trouvée{(count > 1 ? "s" : "")}", $"{count} found");
    public static string Connected => L("Connecté", "Connected");
    public static string TryingNext => L("La première était trop lente, essai de la suivante", "The first one was too slow, trying the next");
    public static string SourceOf(int source, int sources) => L($"{source} sur {sources}", $"{source} of {sources}");
    public static string LoadingStart => L("Le début arrive", "Loading the start");
    public static string StartsIn(TimeSpan? eta) => eta is { } e
        ? L($"Démarre dans {About(e)}, puis se lit pendant que la suite arrive.", $"Starts in {About(e)}, then plays while the rest arrives.")
        : L("Démarre dès que le début est là, puis se lit pendant que la suite arrive.", "Starts as soon as the start is here, then plays while the rest arrives.");
    public static string JustDownload => L("Juste le télécharger", "Just download it");
    public static (string Title, string Detail) NothingFound => (L("Rien de bon à regarder tout de suite", "Nothing good to watch right now"),
        L("Aucune version assez partagée n’a été trouvée. Essaie « Télécharger » dans Téléchargements, ou plus tard.", "No version shared enough was found. Try Download in Downloads, or later."));
    public static (string Title, string Detail) Lost => (L("Le PC de Jellyfin a oublié cette séance", "Your Jellyfin PC forgot this one"),
        L("Jellyfin a sans doute redémarré. Relance « Regarder maintenant ».", "Jellyfin probably restarted. Start Watch now again."));
    public static string WatchEpisode(int episode) => L($"Regarder É{episode}", $"Watch E{episode}");

    /// <summary>The main line and the one under it, for a state.</summary>
    public static (string Title, string Detail) Words(LiveState state)
    {
        var sharing = state.Peers > 0 ? L($"{state.Peers} en partage", $"{state.Peers} sharing") : "";
        var speed = state.Speed > 0 ? Speed(state.Speed) : "";
        string Join(params string[] parts) => string.Join(" · ", parts.Where(x => x.Length > 0));
        var eta = state.Eta is { } s ? About(TimeSpan.FromSeconds(s)) : "";
        return state.Phase switch
        {
            LivePhase.Waiting => (L("En attente du PC de Jellyfin…", "Waiting for your Jellyfin PC…"), ""),
            LivePhase.Connecting => (L("Connexion aux gens qui le partagent…", "Connecting to the people sharing it…"),
                state.Sources > 1 ? L($"Source {state.Source} sur {state.Sources}", $"Source {state.Source} of {state.Sources}") : ""),
            LivePhase.Loading => (L("Le début arrive", "Loading the start"), Join(sharing, speed, eta.Length > 0 ? L($"démarre dans {eta}", $"starts in {eta}") : "")),
            LivePhase.Slow => (L("Plus lent que le film", "Slower than the film"),
                Join(eta.Length > 0 ? L($"prêt à regarder dans {eta}", $"ready to watch in {eta}") : "", speed)),
            LivePhase.Ready => (L("Prêt", "Ready"), L("La suite arrive pendant que tu regardes.", "The rest arrives while you watch.")),
            LivePhase.Stalled => (L("La source n’envoie plus rien", "The source has stopped sending"),
                L("Personne n’a partagé la suite depuis une minute.", "Nobody has shared the rest for a minute.")),
            LivePhase.Done => (L("Arrivé en entier", "All here"), L("Il est rangé dans ta bibliothèque comme tout téléchargement.", "It goes into your library like any download.")),
            _ => Failure(state),
        };
    }

    private static (string, string) Failure(LiveState state) => state.Failure switch
    {
        LiveFailure.Nobody => (L("Personne ne le partage en ce moment", "Nobody is sharing it right now"),
            L($"Mira a essayé {Math.Max(1, state.Sources)} version{(state.Sources > 1 ? "s" : "")}.", $"Mira tried {Math.Max(1, state.Sources)} version{(state.Sources > 1 ? "s" : "")}.")),
        LiveFailure.NoRoom => (L("Pas assez de place sur le PC de Jellyfin", "Not enough room on your Jellyfin PC"), state.Error ?? ""),
        LiveFailure.NoVideo => (L("Pas de vidéo à lire dans ce lien", "No video to play in this link"), state.Error ?? ""),
        LiveFailure.Agent => (L("Le PC de Jellyfin ne répond pas", "Your Jellyfin PC isn’t answering"),
            L("« Regarder maintenant » a besoin de Mira ouvert sur le PC de Jellyfin.", "Watch now needs Mira open on the PC that runs Jellyfin.")),
        LiveFailure.Cancelled => (L("Annulé", "Cancelled"), ""),
        _ => (L("Impossible de le lancer", "Couldn’t start it"), state.Error ?? ""),
    };

    /// <summary>« about 20 s », « about 4 min », « about 1 hr 10 min ».</summary>
    public static string About(TimeSpan time)
    {
        if (time < TimeSpan.FromSeconds(60)) return L($"environ {Math.Max(5, (int)Math.Ceiling(time.TotalSeconds / 5) * 5)} s", $"about {Math.Max(5, (int)Math.Ceiling(time.TotalSeconds / 5) * 5)} s");
        if (time < TimeSpan.FromHours(1)) return L($"environ {(int)Math.Ceiling(time.TotalMinutes)} min", $"about {(int)Math.Ceiling(time.TotalMinutes)} min");
        var h = (int)time.TotalHours; var m = time.Minutes;
        return L($"environ {h} h{(m > 0 ? $" {m} min" : "")}", $"about {h} hr{(m > 0 ? $" {m} min" : "")}");
    }

    public static string Speed(long bytesPerSecond) => bytesPerSecond >= 1 << 20
        ? (bytesPerSecond / (double)(1 << 20)).ToString("0.0", Lang.Culture) + L(" Mo/s", " MB/s")
        : Math.Max(1, bytesPerSecond >> 10).ToString(CultureInfo.InvariantCulture) + L(" Ko/s", " KB/s");

    /// <summary>A jump past what has arrived: the play head stays at the edge, and this is said.</summary>
    public static (string Title, string Detail) NotHereYet(TimeSpan? wait) => (L("Pas encore arrivé", "Not here yet"),
        wait is { } w ? L($"{About(w)} · ça arrive dans l’ordre", $"{About(w)} · it arrives in order") : L("Ça arrive dans l’ordre", "It arrives in order"));

    /// <summary>
    /// The curtain cancelled on a title that has played already: closed once (<paramref name="closes"/>) then asked again, or
    /// its source silent since it started (<see cref="LivePhase.Stalled"/> only comes then, even when another device of the
    /// account watched it). It downloads on, as when its player closes: only « Stop and delete » deletes it.
    /// </summary>
    public static bool HasPlayed(int closes, LiveState? state) => closes > 0 || state?.Phase is LivePhase.Stalled or LivePhase.Done;

    /// <summary>Closed on the way: the notice, with « Stop and delete ».</summary>
    public static string KeepsDownloading(string title) => L($"{title} continue de se télécharger", $"{title} keeps downloading");
    public static string IntoLibrary => L("Il va dans ta bibliothèque.", "It goes into your library.");
    public static string StopAndDelete => L("Arrêter et supprimer", "Stop and delete");
    public static string SwitchAndContinue => L("Changer et continuer", "Switch and continue");
    public static string KeepWaiting => L("Attendre encore", "Keep waiting");
    public static string PlayWhenReady => L("Lancer quand c’est prêt", "Play when ready");
}
