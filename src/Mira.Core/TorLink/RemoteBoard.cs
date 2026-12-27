using System.Globalization;
namespace Mira.Core.TorLink;

/// <summary>
/// One line of « Sur le PC serveur » on the Downloads page (« Régie », 2026-11-14): a request the relay holds, an episode a
/// series followed chose (waiting its 10 min), or a download TorLink has. <paramref name="Title"/> and <paramref name="Year"/>
/// / <paramref name="Episode"/> as read from the release's name, its picture in a few words (<paramref name="Quality"/>),
/// <paramref name="Followed"/> when it is an episode of a series followed, <paramref name="PosterId"/> the title of Jellyfin whose
/// poster it shows (a series followed or asked from its page, the title a better version replaces), never a picture from elsewhere.
/// </summary>
public sealed record BoardLine(string Key, string Title, int? Year, string Episode, string Quality, string? Full, bool Followed, string? PosterId, bool Episodic,
    RelayDownload? Download = null, RelayRequest? Request = null, RelayPick? Pick = null)
{
    /// <summary><see cref="Episode"/> in a line too narrow for it: « S03 » for « Season 3, complete », « E1071 » for « Episode 1071 ».</summary>
    public string EpisodeShort { get; init; } = Episode;
}

/// <summary>
/// A series followed as its row of the table shows it: what is under way for it (or what its last check found), its next
/// episode and when it airs, and when the next search is.
/// </summary>
public sealed record BoardFollow(RelayFollow Follow, string Line, bool Live, bool Warning, string NextEpisode, string Airs, string NextSearch);

/// <summary>
/// The one line under a series followed on its wide picture (« En images », 2026-12-24): <paramref name="Progress"/> of the
/// episode coming, on the picture's bar (<paramref name="Paused"/>: dimmed); <paramref name="Warning"/> when something is
/// wrong; <paramref name="Said"/> what a screen reader hears after it (the last check, the name searched), off the screen.
/// </summary>
public sealed record FollowTile(string Line, bool Warning, int? Progress, bool Paused, string Said);

/// <summary>
/// The Downloads page of Mira for Windows and Mac read from what the relay (or this PC's TorLink) says: the queue in one list,
/// the series followed in a table, the titles placed; the words of each in <see cref="RemoteLines"/>.
/// </summary>
public static class RemoteBoard
{
    /// <summary>
    /// The queue: requests not yet in TorLink, then the episodes of the series followed waiting their turn, then TorLink's
    /// downloads; each with what Jellyfin knows of it, and « Followed » when a series followed took it (same release name as
    /// one of its picks or of the episodes it took).
    /// </summary>
    public static List<BoardLine> Queue(RelayStatus status)
    {
        var follows = status.Follows ?? [];
        var byName = new Dictionary<string, RelayFollow>(StringComparer.OrdinalIgnoreCase);
        foreach (var follow in follows)
            foreach (var name in follow.Picks.Select(x => x.Name).Concat(follow.Taken.Select(x => x.Name)))
                byName.TryAdd(name.Trim(), follow);
        var missing = (status.Missing ?? []).Where(x => x.InfoHash.Length > 0).GroupBy(x => x.InfoHash, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var lines = new List<BoardLine>();
        foreach (var request in RemoteLines.Pending(status))
            lines.Add(Line($"r:{request.Id}", request.Name, byName.GetValueOrDefault(request.Name.Trim()), missing.GetValueOrDefault(request.InfoHash)?.SeriesId ?? request.Replace) with { Request = request });
        foreach (var follow in follows)
            foreach (var pick in follow.Picks)
                lines.Add(Line($"p:{pick.Id}", pick.Name, follow, null) with { Pick = pick });
        foreach (var download in Downloads(status))
            lines.Add(Line($"d:{download.Id}", download.Name, byName.GetValueOrDefault(download.Name.Trim()), missing.GetValueOrDefault(download.Id)?.SeriesId) with { Download = download });
        return lines;
    }

    /// <summary>
    /// Its downloads; those under way when Mira was closed on that PC keep how far they were, no longer their speed, the time
    /// left nor their peers, which stood still under « Mira disconnected » (<see cref="ArrivingShows.Away"/>).
    /// </summary>
    private static IEnumerable<RelayDownload> Downloads(RelayStatus status) => status.Agent is not { Online: false } ? status.Downloads
        : status.Downloads.Select(x => x.Status == "downloading" ? x with { Status = ArrivingShows.Away, Progress = RemoteLines.Share(x), Speed = 0, Eta = null, Peers = 0 } : x);

    private static BoardLine Line(string key, string name, RelayFollow? follow, string? poster)
    {
        var release = ReleaseRanking.Parse(name);
        var episode = ReleaseRanking.EpisodeLabel(release);
        var (title, full) = release.Title.Length > 0 ? (release.Title, name.Trim()) : (name.Trim(), null);
        return new(key, title, episode.Length == 0 ? release.Year : null, episode, ReleaseRanking.QualityLine(release), full, follow is not null, follow?.SeriesId ?? poster,
            episode.Length > 0 || follow is not null)
        { EpisodeShort = ReleaseRanking.EpisodeShort(release) };
    }

    /// <summary>
    /// « 2 downloading · 14.2 MB/s · 1 checking · 1 paused · 1 waiting »: what the queue does, its speed all together; empty
    /// when nothing is under way.
    /// </summary>
    public static string Summary(IReadOnlyList<BoardLine> queue, bool rate = true)
    {
        var downloads = queue.Select(x => x.Download).OfType<RelayDownload>().ToList();
        var verifying = downloads.Count(RemoteLines.Checking);
        var downloading = downloads.Count(x => x.Status == "downloading") - verifying;
        var paused = downloads.Count(x => x.Status is "paused" or "stopped");
        var failed = downloads.Count(x => x.Status == "failed") + queue.Count(x => x.Request?.State == "failed" || x.Pick?.State == "failed");
        var waiting = downloads.Count(x => x.Status == "queued") + queue.Count(x => x.Request is { State: not "failed" } || x.Pick is { State: not "failed" });
        var speed = rate && downloading > 0 ? RemoteLines.Speed(downloads.Where(x => x.Status == "downloading").Sum(x => Math.Max(0, x.Speed))) : "";
        return string.Join(" · ", new[]
        {
            downloading > 0 ? L($"{downloading} en cours", $"{downloading} downloading") : "", speed,
            verifying > 0 ? L($"{verifying} en vérification", $"{verifying} checking") : "",
            paused > 0 ? L($"{paused} en pause", $"{paused} paused") : "",
            waiting > 0 ? L($"{waiting} en attente", $"{waiting} waiting") : "",
            failed > 0 ? L($"{failed} en échec", $"{failed} failed") : "",
        }.Where(x => x.Length > 0));
    }

    /// <summary>« 62 % », « 18% »: the share TorLink has of a download, or checked of it (<see cref="RemoteLines.Share"/>).</summary>
    public static string Percent(RelayDownload download) => L($"{RemoteLines.Share(download)} %", $"{RemoteLines.Share(download)}%");

    /// <summary>
    /// What makes a line another one, to draw again rather than change its figures in place. Its buttons: whole, its pieces
    /// are being checked (<see cref="RemoteLines.Checking"/>). What it is called: a link pasted without a name goes by its
    /// code until qBittorrent reads its content, and nothing else changes when the name comes.
    /// </summary>
    public static string Shape(BoardLine line, RelayStatus? status) => string.Join("|",
        line.Download is { } d ? $"d{d.Status}{d.Progress >= 100}{status?.Controls.Any(x => x.Target == d.Id)}" : line.Request is { } r ? $"r{r.State}" : $"p{line.Pick?.State}",
        line.Title, line.Year, line.Episode, line.Quality, line.Full, line.PosterId, line.Episodic);

    /// <summary>
    /// The columns of a download in the wide queue: what it has of its size, its speed (or its state when nothing comes:
    /// « Paused », « Queued », « Looking for peers… », « Checking… » with the time the check still needs), the time left and its
    /// peers; empty where there is nothing to say.
    /// </summary>
    public static (string Amount, string Rate, string Left, string Peers) Columns(RelayDownload download)
    {
        var peers = Math.Max(0, download.Peers);
        var amount = RemoteLines.Amount(download);
        switch (download.Status)
        {
            case "downloading":
                var rate = RemoteLines.Speed(download.Speed);
                if (RemoteLines.Checking(download)) return (amount, RemoteLines.CheckingText, RemoteLines.ShortLeft(download), "");
                if (rate.Length == 0) rate = peers == 0 ? L("Recherche de pairs…", "Looking for peers…") : L("Attend des données", "Waiting for data");
                return (amount, rate, RemoteLines.ShortLeft(download), peers switch { 0 => "", 1 => L("1 pair", "1 peer"), _ => L($"{peers} pairs", $"{peers} peers") });
            case "queued": return (amount, L("En file d’attente", "Queued"), "", "");
            case "paused": return (amount, L("En pause", "Paused"), "", "");
            case "stopped": return (amount, L("Arrêté", "Stopped"), "", "");
            default: return (amount, "", "", "");
        }
    }

    /// <summary>
    /// What a line says when it has no columns: a request (« Waiting for the server PC »), an episode chosen (« Waiting · 1.4 GB ·
    /// goes in 8 min · found for a series you follow »), a download done or failed; null for a download under way, which has
    /// its columns.
    /// </summary>
    public static string? Waiting(BoardLine line, DateTimeOffset now)
    {
        if (line.Request is { } request) return RemoteLines.Request(request);
        if (line.Pick is { } pick)
            return pick.State switch
            {
                "waiting" => string.Join(" · ", new[] { L("En attente", "Waiting"), RemoteLines.Size(pick.Size), pick.SendAt > now ? L($"part dans {In(pick.SendAt - now)}", $"goes in {In(pick.SendAt - now)}") : L("part maintenant", "going now"), L("trouvé pour une série que tu suis", "found for a series you follow") }),
                "claimed" => L("Envoi à TorLink…", "Sending to TorLink…"),
                _ => string.IsNullOrEmpty(pick.Error) ? L("TorLink a refusé ce téléchargement.", "TorLink refused this download.") : pick.Error
            };
        if (line.Download is { Status: "failed" or "completed" or "seeding" } download) return RemoteLines.Download(download);
        return null;
    }

    /// <summary>The series followed, each with what its row says (<see cref="BoardFollow"/>).</summary>
    public static List<BoardFollow> Follows(RelayStatus status, DateTimeOffset now)
    {
        var rows = new List<BoardFollow>();
        foreach (var follow in status.Follows ?? [])
        {
            // Under way for it: an episode chosen waiting its turn, else the latest it took while TorLink has it.
            string? live = null;
            if (follow.Picks.FirstOrDefault(x => x.State != "failed") is { } pick) live = RemoteLines.Pick(pick, now);
            else if (follow.Taken.FirstOrDefault() is { } taken && Downloads(status).FirstOrDefault(x => string.Equals(x.Name.Trim(), taken.Name.Trim(), StringComparison.OrdinalIgnoreCase)) is { Status: "downloading" or "queued" or "paused" or "stopped" or ArrivingShows.Away } download)
                live = $"{taken.Episode} · " + (RemoteLines.Checking(download) ? L($"vérification, {RemoteLines.Share(download)} %", $"checking, {RemoteLines.Share(download)}%")
                    : download.Status == "downloading" ? L($"téléchargement, {Math.Clamp(download.Progress, 0, 100)} %", $"downloading, {Math.Clamp(download.Progress, 0, 100)}%")
                    : download.Status == "queued" ? L("en file d’attente", "queued") : download.Status == ArrivingShows.Away ? Percent(download) : L($"en pause, {Math.Clamp(download.Progress, 0, 100)} %", $"paused, {Math.Clamp(download.Progress, 0, 100)}%"));
            var line = live;
            if (line is null)
            {
                line = follow.Checking ? L("Recherche en cours sur le PC serveur…", "Searching on the server PC…") : RemoteLines.FollowNote(follow.Note);
                if (!follow.Checking && follow.Note?.Kind is "nothing" or null && follow.Taken.FirstOrDefault() is { } last)
                    line = string.Join(" ", new[] { line, L($"Pris {Ago(now - last.At)}.", $"Taken {Ago(now - last.At)}.") }.Where(x => x.Length > 0));
                if (line.Length == 0) line = follow.Latest is { } latest ? L($"Dernier épisode : {latest}", $"Latest episode: {latest}") : L("Pas encore cherchée.", "Not searched yet.");
            }
            var (episode, airs) = follow.Airs is { } coming ? (coming.Episode, AirsDay(coming, now)) : ("", L("pas encore de date", "no date yet"));
            var next = follow.Checking ? L("en cours", "now") : follow.Next is { } at && at > now ? L($"dans {In(at - now)}", $"in {In(at - now)}") : L("bientôt", "soon");
            rows.Add(new(follow, line, live is not null, live is null && !follow.Checking && follow.Note?.Kind is "failed" or "missing" or "unknown", episode, airs, next));
        }
        return rows;
    }

    /// <summary>
    /// What a series followed says under its picture, one thing only: its episode downloading (then paused or queued), the
    /// release chosen for it, a search under way, what is wrong, else its next episode.
    /// </summary>
    public static FollowTile Tile(RelayStatus status, RelayFollow follow, DateTimeOffset now)
    {
        var said = string.Join(" ", new[] { Sentence(RemoteLines.FollowNote(follow.Note)), follow.Taken.FirstOrDefault() is { } last ? L($"{last.Episode} pris {Ago(now - last.At)}.", $"{last.Episode} taken {Ago(now - last.At)}.") : "",
            follow.Query is { Length: > 0 } query ? L($"Cherchée sous « {query} ».", $"Searched as “{query}”.") : "" }.Where(x => x.Length > 0));
        FollowTile Say(string line, bool warning = false) => new(line, warning, null, false, said);
        // The episodes it took that TorLink still has: the one coming first.
        var coming = follow.Taken.Select(taken => (taken.Episode, Download: Downloads(status).FirstOrDefault(x => string.Equals(x.Name.Trim(), taken.Name.Trim(), StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.Download is { Status: "downloading" or "queued" or "paused" or "stopped" or ArrivingShows.Away }).OrderBy(x => x.Download!.Status == "downloading" ? 0 : 1).FirstOrDefault();
        if (coming.Download is { } download)
        {
            var share = Percent(download);
            return download.Status switch
            {
                "downloading" when RemoteLines.Checking(download) => new(L($"{coming.Episode} en vérification, {share}", $"{coming.Episode} being checked, {share}"), false, RemoteLines.Share(download), false, said),
                "downloading" => new(L($"{coming.Episode} en téléchargement, {share}", $"{coming.Episode} downloading, {share}"), false, Math.Clamp(download.Progress, 0, 100), false, said),
                "queued" => Say(L($"{coming.Episode} en file d’attente", $"{coming.Episode} queued")),
                ArrivingShows.Away => new(L($"{coming.Episode} à {share}", $"{coming.Episode} at {share}"), false, RemoteLines.Share(download), false, said),
                _ => new(L($"{coming.Episode} en pause, {share}", $"{coming.Episode} paused, {share}"), false, Math.Clamp(download.Progress, 0, 100), true, said)
            };
        }
        if (follow.Picks.FirstOrDefault(x => x.State != "failed") is { } pick) return Say(RemoteLines.Pick(pick, now));
        if (follow.Checking) return Say(L("Recherche en cours sur le PC serveur…", "Searching on the server PC…"));
        if (follow.Note is { Kind: "held" or "failed" or "missing" or "unknown" } note) return Say(RemoteLines.FollowNote(note), warning: note.Kind != "held");
        if (follow.Airs is not { } airs) return Say(L("Pas encore de date pour le prochain épisode", "No date for the next episode yet"));
        var late = DateOnly.FromDateTime(airs.Day.UtcDateTime) < EpisodeCalendar.Today(now.LocalDateTime);
        return Say($"{airs.Episode} · {AirsDay(airs, now)}" + (late ? L(", toujours cherché", ", still looking") : ""));
    }
    private static string Sentence(string text) => text.Length == 0 || text[^1] is '.' or '…' ? text : text + ".";

    /// <summary>
    /// Right of « Followed series »: « Next search in 10 hr », the nearest of them all, « Searching… » while one is; nothing
    /// when the PC that searches is closed.
    /// </summary>
    public static string NextSearch(IReadOnlyList<RelayFollow>? follows, bool searches, DateTimeOffset now)
    {
        if (!searches || follows is not { Count: > 0 }) return "";
        if (follows.Any(x => x.Checking)) return L("Recherche…", "Searching…");
        if (follows.Min(x => x.Next) is not { } at) return "";
        return at > now ? L($"Prochaine recherche dans {In(at - now)}", $"Next search in {In(at - now)}") : L("Prochaine recherche bientôt", "Next search soon");
    }

    /// <summary>
    /// The wide pictures of the series followed on a page <paramref name="width"/> wide: 3 at the smallest window, 4 at 1347,
    /// 6 at 2194, <see cref="FollowGap"/> apart, a whole number of pixels each.
    /// </summary>
    public static (int Columns, double Width) FollowRow(double width)
    {
        var columns = Math.Clamp((int)Math.Floor((width + FollowGap) / 260), 2, 6);
        return (columns, Math.Max(1, Math.Floor((width - FollowGap * (columns - 1)) / columns)));
    }
    public const double FollowGap = 20;
    /// <summary>The posters placed under them, one row: twice as many, <see cref="PosterGap"/> apart.</summary>
    public static (int Columns, double Width) PosterRow(double width)
    {
        var columns = 2 * FollowRow(width).Columns;
        return (columns, Math.Max(1, Math.Floor((width - PosterGap * (columns - 1)) / columns)));
    }
    public const double PosterGap = 16;

    /// <summary>« airs tomorrow », « aired yesterday », « airs Friday ».</summary>
    private static string AirsDay(RelayAiring airs, DateTimeOffset now)
    {
        var (day, today) = (DateOnly.FromDateTime(airs.Day.UtcDateTime), EpisodeCalendar.Today(now.LocalDateTime));
        var when = EpisodeCalendar.DayText(day, today);
        return day < today ? L($"sorti {when}", $"aired {when}") : L($"sort {when}", $"airs {when}");
    }

    /// <summary>« Arcane S02E06 airs tomorrow »: the first episode coming among the series followed, for its folded line; empty without one.</summary>
    public static string Coming(IReadOnlyList<RelayFollow>? follows, DateTimeOffset now)
    {
        var today = EpisodeCalendar.Today(now.LocalDateTime);
        var next = (follows ?? []).Where(x => x.Airs is { } airs && DateOnly.FromDateTime(airs.Day.UtcDateTime) >= today).OrderBy(x => x.Airs!.Day).FirstOrDefault();
        return next is null ? "" : $"{next.Name} {next.Airs!.Episode} {AirsDay(next.Airs, now)}";
    }

    /// <summary>« Flow, Nimona, Arcane S02E05… »: the latest titles placed, for their folded line.</summary>
    public static string Latest(IReadOnlyList<RelayPlaced> placed, int count = 3) =>
        placed.Count == 0 ? "" : string.Join(", ", placed.Take(count).Select(x => x.Title)) + (placed.Count > count ? "…" : "");

    /// <summary>
    /// The titles placed as posters: the episodes of one series in one poster (« The Apothecary Diaries · 8 episodes »,
    /// where its newest one was), as eight copies of the same poster read as a fault (Dell, 2026-11-14). An episode still
    /// being added or that failed keeps its own poster, with what it waits for.
    /// </summary>
    public static List<RelayPlaced> Shelf(IReadOnlyList<RelayPlaced> placed)
    {
        static string Name(RelayPlaced title) => title.Title.Split(" · ", 2)[0];
        static bool Grouped(RelayPlaced title) => title.Ok && title.ItemId is not null && title.Title.Contains(" · ", StringComparison.Ordinal);
        // « Arcane · 9 episodes », a season placed at once, is nine, « Arcane · S01E05-E06 » two: the digits alone, in whatever
        // language the PC of Jellyfin wrote them (two seasons read « 2 episodes » before, A1-10).
        static int Episodes(RelayPlaced title)
        {
            var what = title.Title.Split(" · ", 2)[1];
            if (ReleaseName.Episode(what, allowAbsolute: false) is { } number) return Math.Max(1, (number.LastEpisode ?? number.Episode) - number.Episode + 1);
            return int.TryParse(what.AsSpan(0, what.TakeWhile(char.IsAsciiDigit).Count()), NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0 ? count : 1;
        }
        var groups = placed.Where(Grouped).GroupBy(Name, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => (Lines: x.Count(), Episodes: x.Sum(Episodes)), StringComparer.OrdinalIgnoreCase);
        var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var shelf = new List<RelayPlaced>();
        foreach (var title in placed)
        {
            if (!Grouped(title) || groups[Name(title)].Lines == 1) { shelf.Add(title); continue; }
            if (shown.Add(Name(title))) shelf.Add(title with { Title = Name(title) + " · " + Lang.Count(groups[Name(title)].Episodes, "épisode", "épisodes", "episode", "episodes") });
        }
        return shelf;
    }

    /// <summary>
    /// The titles placed that Jellyfin still has: one it no longer finds (<paramref name="gone"/>: asked, not in its answer;
    /// removed from the library since) leaves the shelf, else its poster opened onto « Jellyfin can't find what was asked
    /// for » (ogsas, 2026-11-18, after deleting Monogatari). One still being added, or that failed, has no title yet: kept.
    /// </summary>
    public static List<RelayPlaced> Present(IReadOnlyList<RelayPlaced> placed, IReadOnlySet<string> gone) =>
        placed.Where(x => x.ItemId is not { } id || !gone.Contains(id)).ToList();

    /// <summary>« 4.9 TB free », « 850 GB free »: what is left on the disks of the libraries of the PC of Jellyfin.</summary>
    public static string Free(long bytes)
    {
        const double Tib = 1L << 40;
        if (bytes >= 1L << 40)
        {
            var size = (bytes / Tib).ToString(bytes >= 10L << 40 ? "0" : "0.0", Culture);
            return L($"{size} To libres", $"{size} TB free");
        }
        return L($"{RemoteLines.Size(bytes)} libres", $"{RemoteLines.Size(bytes)} free");
    }

    /// <summary>
    /// What is left on the disks holding these folders (the libraries of Jellyfin on this PC): each volume once
    /// (<paramref name="volume"/>: its name, a disk mounted in a folder being its own volume), asked about one of its folders,
    /// those that answer only (<paramref name="free"/> null: unknown). Null when none does.
    /// </summary>
    public static long? FreeSpace(IEnumerable<string?> folders, Func<string, string?> volume, Func<string, long?> free)
    {
        long? total = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders.OfType<string>().Where(x => x.Length > 0))
            if (volume(folder) is { } name && seen.Add(name) && free(folder) is { } bytes and >= 0) total = (total ?? 0) + bytes;
        return total;
    }

    private static string In(TimeSpan span)
    {
        var seconds = span.TotalSeconds;
        return seconds < 60 ? L("moins d’une minute", "less than a minute") : seconds < 3570 ? $"{Round(seconds / 60)} min" : seconds < 129600 ? L($"{Round(seconds / 3600)} h", $"{Round(seconds / 3600)} hr") : Count(Round(seconds / 86400), "jour", "jours", "day", "days");
    }
    private static string Ago(TimeSpan span)
    {
        var seconds = Math.Max(0, span.TotalSeconds);
        return seconds < 90 ? L("à l’instant", "just now") : seconds < 5400 ? L($"il y a {Round(seconds / 60)} min", $"{Round(seconds / 60)} min ago")
            : seconds < 129600 ? L($"il y a {Round(seconds / 3600)} h", $"{Round(seconds / 3600)} hr ago") : L($"il y a {Round(seconds / 86400)} jours", $"{Round(seconds / 86400)} days ago");
    }
    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
