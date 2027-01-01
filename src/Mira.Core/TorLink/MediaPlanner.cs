using System.Text.Json.Serialization;

namespace Mira.Core;

[JsonConverter(typeof(JsonStringEnumConverter<MediaKind>))]
public enum MediaKind { Movie, Series, Anime }

/// <summary>Jellyfin library folders receiving TorLink downloads. Without an anime library, anime go to the series one, and the reverse.</summary>
public sealed record MediaLibraries(string? Movies, string? Series, string? Anime)
{
    public string? RootFor(MediaKind kind) => kind switch { MediaKind.Movie => Movies, MediaKind.Anime => Anime ?? Series, _ => Series ?? Anime };
    public bool IsEmpty => Movies is null && Series is null && Anime is null;

    /// <summary>
    /// Folders of the server's libraries: the first film library, a TV library named like "Anime" for anime,
    /// the other TV library for series. Manual choices (Réglages) take precedence, one kind at a time.
    /// </summary>
    /// <param name="reachable">When given, a library's first folder this PC reaches (a dead drive's folder skipped: its titles come back on another drive), else its first.</param>
    public static MediaLibraries FromJellyfin(IEnumerable<VirtualFolder>? folders, string? movies = null, string? series = null, string? anime = null, Func<string, bool>? reachable = null)
    {
        static string? Pick(string? manual) => string.IsNullOrWhiteSpace(manual) ? null : manual.Trim();
        string? First(VirtualFolder? folder)
        {
            var locations = folder?.Locations.Where(x => !string.IsNullOrWhiteSpace(x)).ToList() ?? [];
            return (reachable is null ? null : locations.FirstOrDefault(reachable)) ?? locations.FirstOrDefault();
        }
        var list = folders?.ToList() ?? [];
        var film = list.FirstOrDefault(x => string.Equals(x.CollectionType, "movies", StringComparison.OrdinalIgnoreCase));
        var shows = list.Where(x => string.Equals(x.CollectionType, "tvshows", StringComparison.OrdinalIgnoreCase)).ToList();
        var animeLibrary = shows.FirstOrDefault(IsAnime);
        var seriesLibrary = shows.FirstOrDefault(x => !ReferenceEquals(x, animeLibrary));
        return new(Pick(movies) ?? First(film), Pick(series) ?? First(seriesLibrary), Pick(anime) ?? First(animeLibrary));
    }

    /// <summary>A library of anime: named or in a folder named like "Anime".</summary>
    public static bool IsAnime(VirtualFolder folder) => AnimeWords(folder.Name) || folder.Locations.Any(x => AnimeWords(Path.GetFileName(x.TrimEnd('\\', '/'))));
    // "Anime", "Animes", "Animés" or アニメ; not "Animation", "Animaux" or "Dessins animés" (western cartoons).
    private static bool AnimeWords(string text)
    {
        var words = ReleaseName.Key(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
            if (words[i] is "anime" or "animes" && (i == 0 || words[i - 1] is not ("dessin" or "dessins"))) return true;
        return text.Contains("アニメ", StringComparison.Ordinal);
    }
}

/// <summary>A downloaded file: where it is now, and its path inside the torrent (which is what gets parsed).</summary>
public sealed record SourceFile(string Path, string RelativePath, long Length);

/// <summary>One file to place in the library. Role: "video", "subtitle" or "extra".</summary>
public sealed record ImportOperation(string Source, string Destination, string Role, string RelativePath);

/// <summary>
/// Where a download goes. <see cref="Ignored"/>: not something for Jellyfin (game, no video), final.
/// <see cref="Problem"/>: cannot be placed yet (no library folder), to be retried.
/// <see cref="OtherRoots"/>: the other libraries a pack of several titles also places files in (a franchise's films beside its
/// shows); <see cref="LibraryRoot"/> is the one most of its videos go to.
/// </summary>
public sealed record ImportPlan(MediaKind Kind, string Title, string? LibraryRoot, IReadOnlyList<string> Folders, IReadOnlyList<ImportOperation> Operations, IReadOnlyList<string> Notes, string? Ignored = null, string? Problem = null, IReadOnlyList<string>? OtherRoots = null)
{
    /// <summary>Every library this plan places files in.</summary>
    public IEnumerable<string> Roots => new[] { LibraryRoot }.Concat(OtherRoots ?? []).OfType<string>();
}

/// <summary>
/// « Suivre une série »: where an episode chosen for a series followed goes, whatever its release calls it: the library
/// (<paramref name="Root"/>), the series' folder in it, the kind of that library, the episode's season and number.
/// </summary>
public sealed record ImportTarget(string Root, string Folder, MediaKind Kind, int Season, int Episode);

/// <summary>
/// A show Mira already placed, under one of the names releases give it (<see cref="ReleaseName.Key"/>): its library,
/// its folder there, and the season of the episodes placed under that name (null when they spanned several).
/// <paramref name="Said"/>: null when a release has that name as its title, otherwise the title of the one that gave it in
/// parentheses (<see cref="ReleaseName.Key"/>): another name of the show, or a word that names nothing (« (Fixed) »).
/// </summary>
public sealed record KnownShow(string Key, string Root, string Folder, int? Season, string? Said = null);

/// <summary>Turns a finished download into Jellyfin-style paths: "Films\Title (Year)\Title (Year).mkv", "Series\Show\Season 01\Show - S01E02.mkv".</summary>
public static partial class MediaPlanner
{
    private static readonly HashSet<string> TvSources = new(StringComparer.OrdinalIgnoreCase) { "eztv", "solid", "tpb-tv", "x1337-tv" };
    private static readonly HashSet<string> AnimeSources = new(StringComparer.OrdinalIgnoreCase) { "nyaa", "subsplease", "animetosho" };

    /// <summary>The library <see cref="RemoteDownloads.KindOf"/> names ("movies", "tv", "anime"); null for anything else.</summary>
    public static MediaKind? HintOf(string? kind) => kind switch { "movies" => MediaKind.Movie, "tv" => MediaKind.Series, "anime" => MediaKind.Anime, _ => null };

    /// <summary>
    /// <paramref name="known"/>: the shows placed before (<see cref="KnownShows"/>), so that an episode named otherwise
    /// (the romaji title of a fansub group, an English one elsewhere) joins the show it belongs to. <paramref name="target"/>:
    /// an episode of a series followed, placed in that series' folder under its number there. <paramref name="hint"/>: what
    /// the search that found it said it is (<see cref="RemoteDownloads.KindOf"/>): it decides where the release's name alone
    /// cannot, never against a show already in a library. <paramref name="placed"/>: the files of this download already in the
    /// library, from an earlier pass: each keeps its number there, and the others follow it. <paramref name="lasts"/>: how long
    /// a video lasts (<see cref="LiveIndex.LengthOf(string)"/>), asked only when names leave a show and films alike.
    /// </summary>
    public static ImportPlan Plan(string torrentName, string? source, IReadOnlyList<SourceFile> files, MediaLibraries libraries, MediaKind? forced = null, IReadOnlyList<KnownShow>? known = null, ImportTarget? target = null,
        MediaKind? hint = null, IReadOnlyList<TorLinkImportedFile>? placed = null, Func<SourceFile, TimeSpan?>? lasts = null)
    {
        if (forced is not null || target is not null) hint = null;
        // Numbers only the files side by side tell: read again under names that say them, each file still told by its own.
        if (forced is not MediaKind.Movie && hint is not MediaKind.Movie && target is not { Episode: >= 1 } && !string.Equals(source, "fitgirl", StringComparison.OrdinalIgnoreCase)
            && PackNumbers.Read(torrentName, files, target?.Kind ?? forced ?? hint, lasts) is { } read)
        {
            var own = files.Zip(read).DistinctBy(x => x.Second.Path).ToDictionary(x => x.Second.Path, x => x.First.RelativePath, StringComparer.Ordinal);
            var there = files.Zip(read).ToLookup(x => x.First.RelativePath, x => x.Second.RelativePath, StringComparer.OrdinalIgnoreCase);
            var plan = PlanRead(torrentName, source, read, libraries, forced, known, target, hint, placed?.Select(x => there[x.RelativePath].FirstOrDefault() is { } name ? x with { RelativePath = name } : x).ToList(), lasts);
            return plan with { Operations = plan.Operations.Select(o => own.TryGetValue(o.Source, out var path) ? o with { RelativePath = path } : o).ToList() };
        }
        return PlanRead(torrentName, source, files, libraries, forced, known, target, hint, placed, lasts);
    }

    private static ImportPlan PlanRead(string torrentName, string? source, IReadOnlyList<SourceFile> files, MediaLibraries libraries, MediaKind? forced, IReadOnlyList<KnownShow>? known, ImportTarget? target, MediaKind? hint, IReadOnlyList<TorLinkImportedFile>? placed, Func<SourceFile, TimeSpan?>? lasts)
    {
        // A franchise in one pack (« 01. Bakemonogatari », « 02. Nisemonogatari », a film's folder among them): each folder
        // is a title of its own, as Jellyfin and its metadata know it, never one film whose episodes would be extras.
        // Two shows each numbered from 01 (« Danganronpa »), whatever their folders say: apart too.
        // One of its folders may hold two of them (« Danganronpa 3/… Mirai Hen - 01 », « … Zetsubou Hen - 01 »).
        List<(string Title, List<SourceFile> Files)>? Within(List<(string Title, List<SourceFile> Files)>? folders) => folders?.SelectMany(x => Apart(x.Title, x.Files) ?? [x]).ToList() is { } all
            && all.Select(x => ReleaseName.Key(x.Title)).Distinct().Count() == all.Count ? all : folders;
        if (target is null && forced is not MediaKind.Movie && (Within(Franchise(files)) ?? Apart(torrentName, files)) is { } titles) return PlanFranchise(torrentName, source, files, titles, libraries, forced, known, hint, placed ?? []);
        return Plan(torrentName, source, files, libraries, forced, known, target, franchise: false, hint, placed ?? [], lasts);
    }

    private static ImportPlan Plan(string torrentName, string? source, IReadOnlyList<SourceFile> files, MediaLibraries libraries, MediaKind? forced, IReadOnlyList<KnownShow>? known, ImportTarget? target, bool franchise, MediaKind? hint, IReadOnlyList<TorLinkImportedFile> placed, Func<SourceFile, TimeSpan?>? lasts = null)
    {
        if (target is not null) forced = target.Kind;
        if (string.Equals(source, "fitgirl", StringComparison.OrdinalIgnoreCase))
            return Ignore(L("Jeu vidéo : il reste dans tes téléchargements, rien n’est ajouté à Jellyfin.", "Video game: it stays in your downloads, nothing is added to Jellyfin."));
        var videos = files.Where(f => ReleaseName.IsVideo(f.RelativePath)).ToList();
        var largest = videos.Count == 0 ? 0 : videos.Max(v => v.Length);
        // A clip called "sample" beside a real feature is left out; a lone "sample" file is not second-guessed.
        var samples = videos.Where(v => ReleaseName.IsSample(v.RelativePath) && v.Length < largest * .3).ToList();
        videos = videos.Except(samples).ToList();
        var subtitles = files.Where(f => ReleaseName.IsSubtitle(f.RelativePath) && !ReleaseName.IsSample(f.RelativePath)).ToList();
        if (videos.Count == 0) return Ignore(L("Aucune vidéo dans ce téléchargement.", "No video in this download."));
        // A film's whole disc (« Film.2010.COMPLETE.BLURAY », BDMV/STREAM/00800.m2ts): its longest clip is the film. The others
        // (menus, logos, trailers, named by a number) stay: an empty show and a hundred extras before (B7-7).
        var disc = forced is null or MediaKind.Movie && hint is null or MediaKind.Movie && ReleaseName.Season(torrentName) is null && ReleaseName.Code(torrentName) is null
            && videos.Select(v => DiscOf(v.RelativePath)).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is [{ }];
        if (disc) (videos, subtitles) = ([videos.MaxBy(v => v.Length)!], []);
        var notes = new NoteList();
        var others = files.Count - videos.Count - subtitles.Count - samples.Count;
        if (samples.Count > 0) notes.Add(samples.Count, "échantillon ignoré", "échantillons ignorés", "sample skipped", "samples skipped");
        if (others > 0) notes.Add(others, "fichier annexe laissé dans tes téléchargements", "fichiers annexes laissés dans tes téléchargements", "extra file left in your downloads", "extra files left in your downloads");

        var context = new Context(torrentName, source, libraries, notes)
        {
            Known = known ?? [],
            AnimeSource = source is not null && AnimeSources.Contains(source),
            TvSource = source is not null && TvSources.Contains(source),
            // A title of a franchise has its folder's name, or its show's: its files alone say a group's.
            Grouped = ReleaseName.HasGroupPrefix(torrentName) || franchise && videos.Any(v => Path.GetFileName(v.RelativePath) is var name && ReleaseName.HasGroupPrefix(name) && ReleaseName.FansubNumbered(name)),
            // One title of a franchise: its folder's name is the title whole (« Monogatari Series Second Season »), its
            // episodes its first season (« Bakemonogatari 01 - Hitagi Crab »).
            Code = target is null && !franchise ? ReleaseName.Code(torrentName) : null,
            PackSeason = target?.Season ?? (franchise ? 1 : ReleaseName.Code(torrentName)?.Season ?? ReleaseName.Season(torrentName)),
            Show = franchise ? torrentName : ReleaseName.Show(torrentName).Title,
            Target = target,
            Franchise = franchise,
            Hint = hint,
            Folders = videos.GroupBy(v => string.Join('/', ReleaseName.Parts(v.RelativePath).SkipLast(1)), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase),
            Placed = placed.DistinctBy(x => x.RelativePath, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.RelativePath, StringComparer.OrdinalIgnoreCase)
        };
        if (disc) return PlanMovies(context, videos, subtitles);
        var mains = videos.Where(v => !IsBonus(v)).ToList();
        // The one episode of a series followed: its number is the one chosen, not what the file says. A season asked from a
        // series' page (episode 0): each file under its own number, in that season.
        if (target is { Episode: >= 1 } && mains.Count == 1) context.Main = mains[0];
        if (mains.Count == 0) mains = videos;
        var single = videos.Count == 1;
        // "Complete Collection", "Complete Saga", "Intégrale 1981-2008" of films: each file another film with its year.
        var everyPart = ReleaseName.IsCompletePack(torrentName);
        var several = everyPart || Collection(torrentName);
        var collection = forced is null && target is null && context.PackSeason is null && everyPart && mains.Count > 1 && Films(mains, several);
        context.Numbers = target is null && !franchise && forced is not MediaKind.Movie && hint is not MediaKind.Movie && context.PackSeason is null && NumbersAlone(mains, several && !everyPart, context.Show, forced ?? hint, lasts);
        // A pack of every episode ("Complete Series") numbers them "Show - 01" as often as an anime does.
        context.AbsoluteAllowed = context.Numbers || context.AnimeSource || context.Grouped || context.PackSeason is not null || forced is MediaKind.Anime or MediaKind.Series || hint is MediaKind.Anime or MediaKind.Series || everyPart && !collection
            // « Fullmetal Alchemist Brotherhood 1-64 », or files numbered one after the other (« Show - 01 », « Show - 02 »): episodes, never
            // one film in several versions. A pack of films with their years stays films.
            || forced is null && (ReleaseName.HasEpisodeSpan(torrentName) && !(mains.Count > 1 && Films(mains, several)) || Sequence(mains, several) || MostNumbered(torrentName, mains, several)
                // « Queen.of.Tears.E05 », « Planet.Earth.01of11 »: no film is named so, but in a pack of films (« Star Wars M01 E04 »).
                || mains.Count(v => ReleaseName.SaysEpisode(Path.GetFileName(v.RelativePath))) is var said && (said == mains.Count || said * 2 > mains.Count && !PackNumbers.FilmWords().IsMatch(torrentName)));
        // As many files as the release says episodes, numbered in a row: they are those, in their order. More files than that:
        // their own numbers.
        if (context.Code is { } code && mains.Select(v => BareNumber(v, context)).OfType<EpisodeNumber>().Select(x => x.Episode).Order().ToList() is { Count: > 0 } bare
            && (code.LastEpisode ?? code.Episode) - code.Episode + 1 is var length && bare.Count >= length)
            context.FirstNumber = bare.Count > length ? code.Episode : bare.Count == mains.Count && bare.SequenceEqual(Enumerable.Range(bare[0], length)) ? bare[0] : null;
        context.Dashed = DashedSeasons(mains, context);
        // « monk.101 », « monk.102 » in « Monk.S01 »: season 1's episodes 1 and 2, as old season packs number them; each season
        // of a pack by itself. Not when the name gives the episodes' own numbers past 100 (« Naruto Season 1 (101-110) »).
        if (mains.Count > 1 && !franchise && ReleaseName.EpisodeSpanStart(torrentName) is not >= 100)
            context.Compact = mains.Select(v => (Number: NumberOf(v, context, single), Folder: ReleaseName.Parts(v.RelativePath).SkipLast(1).LastOrDefault() ?? "")).Where(x => x.Number is not null).GroupBy(x => x.Number!.Season)
                .Where(g => g.All(x => x.Number is { Episode: >= 100, LastEpisode: null } n && n.Episode / 100 == n.Season && n.Episode % 100 >= 1 && ReleaseName.EpisodeSpanStart(x.Folder) is not >= 100) && g.Select(x => x.Number!.Episode).Distinct().Count() == g.Count())
                .Select(g => g.Key).ToHashSet();
        var numbered = mains.Any(v => EpisodeOf(v, context, single) is not null || HalfOf(v, context, single) is not null);
        // « The.Night.Manager.2016.Part.1 », « Part.2 », nothing else numbered: a miniseries' episodes when a show is what was
        // asked for or the pack is a season's. Never films in parts, whose year follows the part (« Dune Part 2 2024 »), nor one
        // file alone that may be a film or half a season (« Show The Movie Part 1 », « Show Season 4 Part 2 »).
        if (!numbered && !franchise && (forced is MediaKind.Series or MediaKind.Anime || forced is null && (hint is MediaKind.Series || context.PackSeason is > 0)
                && (mains.Count > 1 || Path.GetFileName(mains[0].RelativePath) is var alone && ReleaseName.Movie(alone).Year is not null && ReleaseName.Season(alone) is null))
            && mains.Select(v => PartOf(v.RelativePath)).ToList() is var parts && parts.All(x => x is not null) && parts.Distinct().Count() == parts.Count
            && !mains.Any(v => ReleaseName.Movie(Path.GetFileName(v.RelativePath)) is { Year: not null } movie && PartOf(movie.Title) is not null))
            context.Parts = numbered = true;
        // In a franchise, only numbered files are episodes: « Kizumonogatari I », « II », « III » are its films.
        // « Gekijouban Soushuuhen Made in Abyss 01 - Tabidachi no Yoake »: films too, numbered in their order, each with a name.
        context.Films = franchise && numbered && PackNumbers.FilmWords().IsMatch(torrentName) && !ReleaseName.NamesPart(torrentName) && !mains.Any(v => SaysSeason(Path.GetFileName(v.RelativePath)))
            && mains.Select(v => string.Concat(ReleaseName.Key(ReleaseName.Movie(Path.GetFileName(v.RelativePath)).Title).Where(c => !char.IsAsciiDigit(c)))).Distinct().Count() == mains.Count;
        var episodic = target is not null || (franchise ? numbered && !context.Films : forced switch
        {
            MediaKind.Movie => false,
            MediaKind.Series or MediaKind.Anime => true,
            // Found only among films: films (« Harry Potter 1-8 », « Rocky 2 »), unless its files say a season and an episode.
            _ when hint is MediaKind.Movie && context.PackSeason is null && !mains.Any(v => ReleaseName.Episode(Path.GetFileName(v.RelativePath), allowAbsolute: false) is not null) => false,
            // « Kaguya-sama - OVA »: a special of a show, numbered or not, never a film.
            _ => !collection && (numbered || context.PackSeason == 0 || (mains.Count > 1 && (context.PackSeason is not null || everyPart))
                // Found among shows, several files Mira can't tell apart: a show, never one film in as many versions.
                || hint is MediaKind.Series && FeaturesOf(context, mains) is { Stacked: false, Pack: false, Files.Count: > 1 })
        });
        return episodic ? PlanShow(context, videos, subtitles, forced) : PlanMovies(context, videos, subtitles);
    }

    /// <summary>
    /// What a plan leaves out or puts aside, in its words. Each is counted once: the titles of a pack add theirs up
    /// (« 1 extra file left · 3 extra files left » was said of six, 2026-12-31).
    /// </summary>
    private sealed class NoteList : IReadOnlyList<string>
    {
        private readonly List<(long Number, string One, string Many, string EnglishOne, string EnglishMany)> _said = [];
        public int Count => _said.Count;
        public string this[int index] => _said[index] is { Number: > 0 } x ? Lang.Count(x.Number, x.One, x.Many, x.EnglishOne, x.EnglishMany) : _said[index].One;

        public void Add(long number, string one, string many, string englishOne, string englishMany)
        {
            var at = _said.FindIndex(x => x.Number > 0 && x.One == one);
            if (at < 0) _said.Add((number, one, many, englishOne, englishMany)); else _said[at] = _said[at] with { Number = _said[at].Number + number };
        }

        /// <summary>A sentence of its own.</summary>
        public void Add(string sentence) { if (!_said.Any(x => x.Number == 0 && x.One == sentence)) _said.Add((0, sentence, "", "", "")); }

        /// <summary>Another plan's, added up with these.</summary>
        public void Add(IReadOnlyList<string> notes)
        {
            if (notes is not NoteList { _said: var others }) { foreach (var x in notes) Add(x); return; }
            foreach (var x in others) if (x.Number > 0) Add(x.Number, x.One, x.Many, x.EnglishOne, x.EnglishMany); else Add(x.One);
        }

        public IEnumerator<string> GetEnumerator() => Enumerable.Range(0, Count).Select(i => this[i]).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class Context(string torrentName, string? source, MediaLibraries libraries, NoteList notes)
    {
        public string TorrentName { get; } = torrentName;
        public string? Source { get; } = source;
        public MediaLibraries Libraries { get; } = libraries;
        public NoteList Notes { get; } = notes;
        public bool AnimeSource, TvSource, Grouped, AbsoluteAllowed;
        public int? PackSeason;
        /// <summary>The season and episodes the release says in full (<see cref="ReleaseName.Code"/>).</summary>
        public EpisodeNumber? Code;
        /// <summary>The number its files give the first of them, when they hold them all (« - 01 » for « S00E08-E09 »).</summary>
        public int? FirstNumber;
        /// <summary>The show's title in the torrent's name.</summary>
        public string Show = "";
        public IReadOnlyList<KnownShow> Known = [];
        /// <summary>The files of this download already in the library, by their path in the torrent.</summary>
        public Dictionary<string, TorLinkImportedFile> Placed = [];
        /// <summary>The folders with several videos of their own.</summary>
        public HashSet<string> Folders = [];
        /// <summary>Their numbers when one of them has another in the library than its own (« - 26 » as S02E01): its own, then the library's.</summary>
        public List<(EpisodeNumber Own, EpisodeNumber There)> Kept = [];
        /// <summary>The seasons whose files are named « season-episode » (« 5-01 - Title » in season 5).</summary>
        public HashSet<int> Dashed = [];
        public ImportTarget? Target;
        /// <summary>What the search that found it said it is (films, shows, anime): after a show already there and the source, before any guess.</summary>
        public MediaKind? Hint;
        public SourceFile? Main;
        public bool Franchise;
        /// <summary>The seasons whose files are numbered « 101 », « 102 »: the season, then the episode.</summary>
        public HashSet<int> Compact = [];
        /// <summary>Its files are episodes numbered by their parts (« Part 1 », « Part 2 »).</summary>
        public bool Parts;
        /// <summary>A title of a franchise whose files are films, each with its number and its name.</summary>
        public bool Films;
        /// <summary>Its files are episodes that only have a number (« 01 », « S05 », « 01 - Title »), no season said anywhere.</summary>
        public bool Numbers;
    }

    /// <summary>
    /// The shows of earlier placements under the name of their release and the other names it gave
    /// (<see cref="ReleaseName.AlternateTitles"/>), one per name: the folder that received the most episodes under it
    /// (the most recent at equal count), and their season. Only folders still there count.
    /// </summary>
    public static List<KnownShow> KnownShows(IEnumerable<TorLinkImportEntry> entries)
    {
        var seen = new List<(string Key, string Root, string Folder, int? Season, DateTimeOffset At, string Title)>();
        foreach (var entry in entries.Where(x => x.Kind is MediaKind.Series or MediaKind.Anime && x.LibraryRoot is not null))
        {
            var root = entry.LibraryRoot!;
            var episodes = entry.Files.Where(f => f.Role == "video" && !f.Found).Select(f => Path.GetRelativePath(root, f.Destination).Split('\\', '/')).Where(x => x.Length == 3 && x[0] is not ("." or "..")).ToList();
            if (episodes.Count == 0) continue;
            var folder = episodes[0][0];
            if (episodes.Any(x => !string.Equals(x[0], folder, StringComparison.OrdinalIgnoreCase)) || !Directory.Exists(Path.Combine(root, folder))) continue;
            var seasons = episodes.Select(x => ReleaseName.SeasonOfFolder(x[1])).Distinct().ToList();
            var season = seasons is [{ } one] ? one : (int?)null;
            var title = ReleaseName.Key(ReleaseName.Show(entry.Name).Title);
            foreach (var key in ReleaseName.AlternateTitles(entry.Name).Select(ReleaseName.Key).Prepend(title).Where(x => x.Length > 0).Distinct())
                seen.Add((key, root, folder, season, entry.CompletedAt, title));
        }
        return seen.GroupBy(x => x.Key).Select(byKey =>
        {
            var place = byKey.GroupBy(x => (Root: x.Root.ToLowerInvariant(), Folder: x.Folder.ToLowerInvariant())).OrderByDescending(x => x.Count()).ThenByDescending(x => x.Max(y => y.At)).First().OrderByDescending(x => x.At).ToList();
            return new KnownShow(byKey.Key, place[0].Root, place[0].Folder, place.FirstOrDefault(x => x.Season is not null).Season, byKey.Any(x => x.Title == x.Key) ? null : place[0].Title);
        }).ToList();
    }

    /// <summary>
    /// The titles of a franchise pack: its videos in two folders or more under the torrent's own, each named after another
    /// title (« 01. Bakemonogatari », « 02. Nisemonogatari »: numbered in order, or each folder's files named after it),
    /// none a season or extras folder. Null for any other download: a season pack (« Season 1 », « Show.S02 ») or one title.
    /// </summary>
    private static List<(string Title, List<SourceFile> Files)>? Franchise(IReadOnlyList<SourceFile> files)
    {
        var videos = files.Where(f => ReleaseName.IsVideo(f.RelativePath)).ToList();
        if (videos.Count < 2) return null;
        static string[] Parts(SourceFile f) => ReleaseName.Parts(f.RelativePath);
        // The torrent's own folder, when every file is in it.
        var skip = files.All(f => Parts(f).Length > 1) && files.Select(f => Parts(f)[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1 ? 1 : 0;
        // A few films beside the folders (« Dirty Pair/01 … », « Dirty Pair Flash/01 … », « Dirty Pair Project Eden.mkv »): a title each.
        var beside = videos.Where(v => Parts(v).Length < skip + 2 && !IsBonus(v) && !ReleaseName.IsSample(v.RelativePath)).ToList();
        if (beside.Count * 4 > videos.Count || beside.Any(v => ReleaseName.Episode(Parts(v)[^1], allowAbsolute: true) is not null || ReleaseName.LeadingEpisode(Parts(v)[^1], "") is not null)) return null;
        var groups = files.Where(f => Parts(f).Length >= skip + 2).GroupBy(f => Parts(f)[skip], StringComparer.OrdinalIgnoreCase).ToList();
        var folders = groups.Where(g => g.Any(f => ReleaseName.IsVideo(f.RelativePath))).ToList();
        if (folders.Count < 2) return null;
        if (folders.Any(g => ReleaseName.SeasonOfFolder(g.Key) is not null || ReleaseName.InExtrasFolder($"x/{g.Key}/x") || ReleaseName.InSpecialsFolder($"x/{g.Key}/x"))) return null;
        // One show numbered on through the pack's folders (« 01. Bakemonogatari/… S01E01 », « 03. Nisemonogatari/… S03E01 »:
        // a release that follows a show's order, such as TheTVDB's « Book Order » of Monogatari): each folder its own
        // seasons, none shared, every episode with its season. Never a franchise: one show, as its files number it.
        var seasons = folders.Select(g => g.Where(f => ReleaseName.IsVideo(f.RelativePath) && !IsBonus(f))
            .Select(f => ReleaseName.Episode(Parts(f)[^1], allowAbsolute: false)?.Season).ToList()).ToList();
        if (seasons.All(x => x.Count > 0 && x.All(n => n is not null)))
        {
            var sets = seasons.Select(x => x.OfType<int>().ToHashSet()).ToList();
            if (sets.SelectMany(x => x).Count() == sets.SelectMany(x => x).Distinct().Count() && sets.SelectMany(x => x).Distinct().Count() > 1) return null;
        }
        var numbered = folders.All(g => FranchiseOrder().IsMatch(g.Key));
        // « 1-26 », « 27-51 »: the episodes of one show, not two shows « 26 » and « 51 ».
        if (folders.Count(g => !g.Key.Any(char.IsLetter) && ReleaseName.HasEpisodeSpan(g.Key)) > 1) return null;
        var titles = folders.Select(g => (Folder: g.Key, Title: FranchiseTitle(g.Key))).ToList();
        // « 1. S01 VOSTFR », « 2. S02 VOSTFR », « 3. Movie »; « 01-Series 1 (The Black Adder) », « 02-Series 2 (Blackadder II) »; « TV
        // Series », « Movies », « Shorts »: the parts of one title.
        if (titles.Any(t => ReleaseName.NamesPart(t.Title) && SeasonIn(t.Folder) is > 0) || titles.Count(t => SeasonIn(t.Folder) is > 0 && ReleaseName.SeasonOfFolder(t.Title) is not null) > 1
            || titles.Any(t => ReleaseName.NamesPart(t.Title)) && titles.Count(t => !ReleaseName.NamesPart(t.Title)) < 2) return null;
        if (titles.Any(t => ReleaseName.Key(t.Title).Length == 0) || titles.Select(t => ReleaseName.Key(t.Title)).Distinct().Count() != titles.Count) return null;
        // A season pack names its folders after one show (« Show.S01.1080p », « Show.S02.1080p »): never a franchise.
        // « K-ON! 2009 » and « K-ON!! 2010 »: two, unless their files say their seasons.
        if (titles.Select(t => ReleaseName.Show(t.Folder)).ToList() is var called && called.Select(x => ReleaseName.Key(x.Title)).Distinct().Count() == 1
            && (called.Any(x => x.Year is null) || called.Select(x => x.Year).Distinct().Count() < called.Count || titles.Any(t => SeasonIn(t.Folder) is not null))) return null;
        var named = folders.All(g => g.Where(f => ReleaseName.IsVideo(f.RelativePath)).Any(f =>
            ReleaseName.Key(ReleaseName.Readable(Parts(f)[^1], out _)).StartsWith(ReleaseName.Key(FranchiseTitle(g.Key)), StringComparison.Ordinal)));
        // « Dirty Pair/01 - … », « Dirty Pair Flash/01 - … »: nothing but numbers, each folder from its own beginning.
        bool Counted()
        {
            if (titles.Any(t => ReleaseName.NamesTags(t.Title))) return false;
            var numbers = folders.Select(g => g.Where(f => ReleaseName.IsVideo(f.RelativePath) && !IsBonus(f)).Select(f => ReleaseName.LeadingEpisode(Parts(f)[^1], "") ?? (ReleaseName.ShowKey(Parts(f)[^1]).Length == 0 ? ReleaseName.Episode(Parts(f)[^1], allowAbsolute: true) : null)).ToList()).ToList();
            return numbers.All(x => x.Count > 1 && x.All(n => n is not null) && x.Min(n => n!.Episode) <= 1);
        }
        if (!(numbered || named && beside.Count == 0) && !Counted()) return null;
        var films = beside.Select(v => (Title: FranchiseTitle(Path.GetFileNameWithoutExtension(Parts(v)[^1])), Files: files.Where(f => Parts(f).Length < skip + 2 && Parts(f)[^1].StartsWith(Path.GetFileNameWithoutExtension(Parts(v)[^1]), StringComparison.OrdinalIgnoreCase)).Select(f => f with { RelativePath = Parts(f)[^1] }).ToList())).ToList();
        if (films.Any(x => ReleaseName.Key(x.Title).Length == 0) || films.Select(x => x.Title).Concat(titles.Select(x => x.Title)).Select(ReleaseName.Key).Distinct().Count() != films.Count + titles.Count) return null;
        // A file named from its title's folder, as if that folder were the torrent: « Extras » in it stays a folder of extras.
        // « Jujutsu Kaisen S2 », « Yama no Susume Second Season » beside « Yama no Susume », in no order of their own: that show's seasons.
        (string Title, string Path) Placed(int i)
        {
            if (!numbered && ReleaseName.Season(titles[i].Folder) is > 1 and var season && ReleaseName.Key(ReleaseName.Show(titles[i].Folder).Title) is var of && titles.FirstOrDefault(t => ReleaseName.Key(t.Title) == of) is { Title: { } whole })
                return (whole, $"Season {season:00}/");
            return (titles[i].Title, titles[i].Folder + "/");
        }
        return folders.Select((g, i) => (At: Placed(i), Files: g)).GroupBy(x => x.At.Title, x => x.Files.Select(f => f with
        {
            RelativePath = Parts(f).Length == skip + 2 && x.At.Path[..^1] == x.Files.Key ? Parts(f)[^1] : x.At.Path + string.Join('/', Parts(f)[(skip + 1)..])
        })).Select(g => (g.Key, g.SelectMany(x => x).ToList())).Concat(films).ToList();
    }

    /// <summary>
    /// The titles of a pack told apart by its files: two shows or more, each numbered from its own beginning, so that the
    /// same numbers are said under two titles (« Danganronpa - … - The Animation - 01 », « Danganronpa - Ji Endo obu
    /// Kibogamine Gakuen - 01 »), in folders or not. Read as one show before, the larger file kept for each number: a season
    /// made of both, the other files left out (ogsas, 2026-12-31). A video of no number goes with the show of its folder or of
    /// its name, else it is a title of its own (an OVA). Null as long as no number is said twice: one show, whatever its files
    /// are called (arcs numbered on), and for the same show twice (a dub, another quality, a mini-show beside it).
    /// </summary>
    private static List<(string Title, List<SourceFile> Files)>? Apart(string torrentName, IReadOnlyList<SourceFile> files)
    {
        if (ReleaseName.Season(torrentName) is not null || ReleaseName.Code(torrentName) is not null) return null;
        var cut = files.Select(f => (File: f with { RelativePath = string.Join('/', ReleaseName.Parts(f.RelativePath)) }, Parts: ReleaseName.Parts(f.RelativePath))).Where(x => x.Parts.Length > 0).ToList();
        var skip = cut.All(x => x.Parts.Length > 1) && cut.Select(x => x.Parts[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1 ? 1 : 0;
        var numbered = cut.Where(x => ReleaseName.IsVideo(x.File.RelativePath) && !ReleaseName.IsSample(x.File.RelativePath) && !IsBonus(x.File))
            .Select(x => (x.File, x.Parts, Key: ReleaseName.ShowKey(x.Parts[^1]), Number: NumberSaid(x.Parts))).Where(x => x.Number is not null && x.Key.Length > 0).ToList();
        // « [Hellsing][01] » in the folder of « Hellsing Ultimate - 01 », where another folder holds « Hellsing »: what its folder says.
        string Top(string[] parts) => parts.Length > skip + 1 ? parts[skip] : "";
        foreach (var folder in numbered.GroupBy(x => Top(x.Parts), StringComparer.OrdinalIgnoreCase).Where(g => g.Key.Length > 0).ToList())
            foreach (var key in folder.Select(x => x.Key).Distinct().ToList())
                if (folder.Select(x => x.Key).Where(x => x.StartsWith(key + " ", StringComparison.Ordinal) && (ReleaseName.Key(FranchiseTitle(folder.Key)) + " ").StartsWith(x + " ", StringComparison.Ordinal)).MaxBy(x => x.Length) is { } longer
                    && numbered.Any(x => x.Key == key && !Top(x.Parts).Equals(folder.Key, StringComparison.OrdinalIgnoreCase)))
                    numbered = numbered.Select(x => x.Key == key && Top(x.Parts).Equals(folder.Key, StringComparison.OrdinalIgnoreCase) ? x with { Key = longer } : x).ToList();
        // « Rozen Maiden - 01 », « Rozen Maiden ~2013~ 01 »: one name, another year, the same numbers: two shows, unless one folder holds both.
        var years = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in numbered.GroupBy(x => x.Key).Select(g => g.GroupBy(x => ReleaseName.Show(x.Parts[^1]).Year).ToList()).Where(g => g.Count > 1).ToList())
            if (name.OrderByDescending(g => g.Count()).Select(g => g.Select(x => (x.Number!.Season, x.Number.Episode)).ToHashSet()).ToList() is var counts && counts.Skip(1).All(x => x.Count > 2 && x.Intersect(counts[0]).Count() > 2)
                && !name.SelectMany(g => g.Select(x => Top(x.Parts)).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)).GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            {
                years[name[0].First().Key] = name.MaxBy(g => g.Count())!.Key is { } most ? $"{name[0].First().Key} {most}" : name[0].First().Key;
                numbered = numbered.Select(x => x.Key == name[0].First().Key && ReleaseName.Show(x.Parts[^1]).Year is { } year ? x with { Key = $"{x.Key} {year}" } : x).ToList();
            }
        var shows = numbered.GroupBy(x => x.Key).ToDictionary(g => g.Key, g => (Numbers: g.Select(x => (x.Number!.Season, x.Number.Episode)).ToHashSet(), Size: g.Select(x => x.File.Length).Order().ElementAt(g.Count() / 2)));
        if (shows.Count < 2) return null;
        // « Re Zero Break Time - 01 », a few minutes long beside « Re Zero - 01 »: no other show.
        bool Beside(string a, string b) => a.StartsWith(b + " ", StringComparison.Ordinal) && shows[a].Size < shows[b].Size * .3;
        bool Same(string a, string b) => shows[a].Numbers.Overlaps(shows[b].Numbers);
        if (!shows.Keys.Any(a => shows.Keys.Any(b => a != b && !Beside(a, b) && !Beside(b, a) && shows[a].Numbers.Intersect(shows[b].Numbers).Count() > 1))) return null;
        // One show under several names: what is beside it, and the arcs of one folder that number on (« Show - Dawn - 12 », « Show - Dusk - 13 »).
        var show = shows.Keys.ToDictionary(x => x, x => shows.Keys.Where(b => Beside(x, b)).MaxBy(b => b.Length) ?? x);
        // « S2/Show - Return 01 » beside « S1/Show - 01 »: its season 2, whatever it is called. Not « S2 Show Return/ », a title of its own.
        foreach (var later in numbered.Where(x => x.Parts.Length > 1).GroupBy(x => x.Key).Where(g => show[g.Key] == g.Key && g.All(x => ReleaseName.SeasonOfFolder(x.Parts[^2]) is > 1 && SeasonAlone().IsMatch(x.Parts[^2]))).ToList())
            if (shows.Keys.Where(x => later.Key.StartsWith(x + " ", StringComparison.Ordinal) && !shows[x].Numbers.Any(n => shows[later.Key].Numbers.Any(m => m.Season == n.Season))).MaxBy(x => x.Length) is { } first) show[later.Key] = show[first];
        foreach (var folder in numbered.Where(x => x.Parts.Length > skip + 1).GroupBy(x => x.Parts[skip], StringComparer.OrdinalIgnoreCase))
            if (folder.Select(x => show[x.Key]).Distinct().ToList() is { Count: > 1 } names && !names.Any(a => names.Any(b => a != b && Same(a, b)))
                && !numbered.Any(x => names.Contains(show[x.Key]) && (x.Parts.Length <= skip + 1 || !x.Parts[skip].Equals(folder.Key, StringComparison.OrdinalIgnoreCase))) && (FranchiseTitle(folder.Key) is var called && ReleaseName.NamesPart(called) ? FranchiseTitle(torrentName) : called) is { Length: > 0 } whole)
                foreach (var key in show.Keys.Where(x => names.Contains(show[x])).ToList()) show[key] = "/" + whole;
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in numbered.GroupBy(x => show[x.Key]))
            titles[group.Key] = group.Key[0] == '/' ? group.Key[1..] : ReleaseName.SafeName(group.Where(x => x.Key == group.Key).Select(x => ReleaseName.Show(x.Parts[^1])).GroupBy(x => x).MaxBy(x => x.Count())!.Key is var (title, year) && year is { } y ? group.Key.EndsWith($" {y}", StringComparison.Ordinal) ? $"{title} {y}" : $"{title} ({y})" : title);
        // Whose files each folder holds, kept as they are given: a pack of thousands (fonts, scans, subtitles) took minutes to look through again for each.
        var owner = new Dictionary<SourceFile, string>(); var holds = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        void Own(SourceFile file, string[] parts, string title)
        {
            owner[file] = title;
            for (var depth = parts.Length - 1; depth > skip; depth--)
            {
                var folder = string.Join('/', parts[..depth]);
                if (!holds.TryGetValue(folder, out var titlesThere)) holds[folder] = titlesThere = new(StringComparer.Ordinal);
                titlesThere.Add(title);
            }
        }
        foreach (var x in numbered) Own(x.File, x.Parts, show[x.Key]);
        // What is in « Films » or « OAV » beside its episodes is the main show's.
        var largest = numbered.GroupBy(x => show[x.Key]).MaxBy(g => g.Count())!.Key;
        // The show of the nearest folder that holds one alone, else the one whose name the file's starts with.
        string? Around(SourceFile file, string[] parts)
        {
            for (var depth = parts.Length - 1; depth > skip; depth--)
                if (holds.TryGetValue(string.Join('/', parts[..depth]), out var inside)) return inside.Count == 1 ? inside.Single() : Named(parts) is { } named && inside.Contains(named) && (IsBonus(file) || HalfNumber().IsMatch(parts[^1])) ? named : null;
            return null;
        }
        // What only goes with a show (a trailer, « SPs/Show - IV »), in a folder that holds several: the main one's there. Never a disc of music.
        var episodes = numbered.GroupBy(x => show[x.Key]).ToDictionary(g => g.Key, g => g.Count());
        string? Beneath(SourceFile file, string[] parts)
        {
            if (!IsBonus(file) && !SpecialsFolder().IsMatch(string.Join('/', parts)) || PackNumbers.Disc().IsMatch(file.RelativePath)) return null;
            for (var depth = parts.Length - 1; depth > skip; depth--)
                if (holds.TryGetValue(string.Join('/', parts[..depth]), out var inside) && inside.Where(episodes.ContainsKey).MaxBy(x => episodes[x]) is { } main) return main;
            return largest;
        }
        string? Named(string[] parts) => ReleaseName.Key(ReleaseName.Readable(parts[^1], out _)) is var name && show.Keys.Where(x => (name + " ").StartsWith(x + " ", StringComparison.Ordinal)).MaxBy(x => x.Length) is { } key ? show[key] : null;
        foreach (var (file, parts) in cut.Where(x => !owner.ContainsKey(x.File) && ReleaseName.IsVideo(x.File.RelativePath) && !ReleaseName.IsSample(x.File.RelativePath) && !IsBonus(x.File)))
        {
            // « Movies, Specials & OVA/(1987) The Fuma Conspiracy/… »: the first folder that is a title's.
            var at = skip; while (at < parts.Length - 2 && ReleaseName.NamesPart(FranchiseTitle(parts[at]))) at++;
            // « Films/[Group] SD - HD »: the picture's, no title.
            if (at > skip && ReleaseName.NamesTags(FranchiseTitle(parts[at]))) at = skip;
            var folder = parts.Length > skip + 1 && !ReleaseName.InSpecialsFolder("x/" + string.Join('/', parts)) ? parts[at] : null;
            // « Films » holds films, as long as their names have no episode's number.
            var part = folder is not null && ReleaseName.NamesPart(FranchiseTitle(folder)); var films = part && PackNumbers.FilmWords().IsMatch(folder!) && ReleaseName.LeadingEpisode(parts[^1], "") is null;
            if ((Around(file, parts) ?? (OvaWord().IsMatch(ReleaseName.Readable(parts[^1], out _)) && years.TryGetValue(ReleaseName.ShowKey(parts[^1]), out var kin) ? show[kin] : null) ?? (folder is null ? Named(parts) : part && !films ? largest : null) ?? Beneath(file, parts)) is not { } own)
            {
                // Alone in its folder, its own name says more than the folder's (« Super Danganronpa 2.5 OVA - … »).
                var with = cut.Where(x => folder is not null && ReleaseName.IsVideo(x.File.RelativePath) && x.Parts.Length > at + 1 && x.Parts[at].Equals(folder, StringComparison.OrdinalIgnoreCase)).ToList();
                var title = with.Count < 2 && ReleaseName.Movie(OvaWord().Replace(ReleaseName.Readable(parts[^1], out _), " ")) is { Title.Length: > 0 } film ? ReleaseName.SafeName(film.Year is { } y ? $"{film.Title} ({y})" : film.Title) : FranchiseTitle(folder ?? parts[^1]);
                // « [头文字D][新剧场版1][觉醒] » beside another folder of « 头文字D »: what follows the title in its name tells it apart.
                if (folder is not null && with.Count(x => !IsBonus(x.File)) < 2 && ReleaseName.Key(title) is var key && cut.Any(x => x.Parts.Length > at + 1 && !x.Parts[at].Equals(folder, StringComparison.OrdinalIgnoreCase) && ReleaseName.Key(FranchiseTitle(x.Parts[at])) == key) && ReleaseName.BracketsAfter(parts[^1], title) is { Length: > 0 } more) title = ReleaseName.SafeName($"{title} {more}");
                // « ~Alicization~ 18.5 » in « Alicization/ », which holds two shows: the one of that name, never another of its name.
                own = titles.FirstOrDefault(x => ReleaseName.Key(x.Value) == ReleaseName.Key(title)).Key ?? "/" + title;
                titles.TryAdd(own, title);
            }
            Own(file, parts, own);
        }
        foreach (var (file, parts) in cut.Where(x => !owner.ContainsKey(x.File)))
            if ((ReleaseName.IsVideo(file.RelativePath) || ReleaseName.IsSubtitle(file.RelativePath) ? Named(parts) ?? Around(file, parts) ?? Beneath(file, parts) : Around(file, parts)) is { } own) Own(file, parts, own);
        if (titles.Values.Any(x => ReleaseName.Key(x).Length == 0) || titles.Values.Select(ReleaseName.Key).Distinct().Count() != titles.Count) return null;
        return cut.Where(x => owner.ContainsKey(x.File)).GroupBy(x => owner[x.File]).Select(g => (titles[g.Key], g.Select(x => x.File).ToList())).ToList();
    }

    // « Show 18.5 », « [Show][18.5] », « Show 00 »: an episode between two or before the first, in a folder of two shows.
    [System.Text.RegularExpressions.GeneratedRegex(@"[\s\[(#_-](?:[0-9]{1,3}\.5|00)(?=[\s\])_-])")]
    private static partial System.Text.RegularExpressions.Regex HalfNumber();
    [System.Text.RegularExpressions.GeneratedRegex(@"^\s*(?:S|Season|Saison)[\s._-]*[0-9]{1,2}\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex SeasonAlone();
    [System.Text.RegularExpressions.GeneratedRegex(@"(?:^|/)SPs?/", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex SpecialsFolder();

    /// <summary>The number a file says by its name, in the season its folder says; null for none, and for a « 00 ».</summary>
    internal static EpisodeNumber? NumberSaid(string[] parts)
    {
        if (ReleaseName.Episode(parts[^1], allowAbsolute: true) is not { Episode: >= 1 } number) return null;
        if (!number.Absolute) return number;
        return (ReleaseName.InSpecialsFolder(string.Join('/', parts)) ? 0 : SeasonOfFolders(parts)) is { } season ? number with { Season = season, Absolute = false } : number;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<=\S)\s+(?:OVA|OAD)\b", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex OvaWord();

    private static string Tidy(string name) => ReleaseName.Readable(name, out _).Trim();

    // « 04. Nekomonogatari (Kuro) » → « Nekomonogatari Kuro »: Jellyfin reads a folder's name without what is in
    // parentheses (« Nekomonogatari » alone found another show, Kuro and Shiro one folder); a year in them stays one.
    private static string FranchiseTitle(string folder)
    {
        var name = ReleaseName.BeforeTags(Tidy(FranchiseOrder().Replace(folder, "")));
        name = System.Text.RegularExpressions.Regex.Replace(name, @"\((?!\d{4}\))([^()]*)\)", " $1 ");
        return ReleaseName.SafeName(System.Text.RegularExpressions.Regex.Replace(name, @"\s+", " ").Trim());
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<![a-z0-9])(?:part|partie)\s*(\d{1,2})(?![0-9])", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex FolderPart();
    private static int? PartOf(string path) => FolderPart().Match(ReleaseName.Readable(Path.GetFileName(path), out _)) is { Success: true } m ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>The order a franchise pack numbers its folders by: « 01. », « 02 - », « 3) », « 10.- », « 2a. ».</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"^\s*\d{1,3}[a-z]?\s*(?:[.)_]\s*-?|-)\s*")]
    private static partial System.Text.RegularExpressions.Regex FranchiseOrder();

    /// <summary>Each title of a franchise pack placed as its own download would be, all in one plan.</summary>
    private static ImportPlan PlanFranchise(string torrentName, string? source, IReadOnlyList<SourceFile> all, List<(string Title, List<SourceFile> Files)> titles, MediaLibraries libraries, MediaKind? forced, IReadOnlyList<KnownShow>? known,
        MediaKind? hint, IReadOnlyList<TorLinkImportedFile> placed)
    {
        var plans = new List<ImportPlan>(); ImportPlan? skipped = null;
        // Each operation names its file as the torrent does (qBittorrent's list, the import journal), not as its folder does.
        var original = all.GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().RelativePath, StringComparer.OrdinalIgnoreCase);
        foreach (var (title, files) in titles)
        {
            var there = files.Join(placed, f => original[f.Path], x => x.RelativePath, (f, x) => x with { RelativePath = f.RelativePath }, StringComparer.OrdinalIgnoreCase).ToList();
            var plan = Plan(title, source, files, libraries, forced, known, null, franchise: true, hint, there);
            if (plan.Problem is not null) return plan;
            if (plan.Ignored is not null) skipped ??= plan;
            else
                plans.Add(plan with { Operations = plan.Operations.Select(o => original.TryGetValue(o.Source, out var path) ? o with { RelativePath = path } : o).ToList() });
        }
        if (plans.Count == 0) return skipped ?? Ignore(L("Aucune vidéo dans ce téléchargement.", "No video in this download."));
        var main = plans.GroupBy(p => p.Kind).OrderByDescending(g => g.Sum(p => p.Operations.Count(o => o.Role == "video"))).First();
        var ordered = main.Concat(plans.Except(main)).ToList();
        var shows = plans.Count(p => p.Kind != MediaKind.Movie);
        var films = plans.Where(p => p.Kind == MediaKind.Movie).Sum(p => p.Folders.Count);
        var parts = new List<string>();
        if (shows > 0) parts.Add(Count(shows, "série", "séries", "show", "shows"));
        if (films > 0) parts.Add(Count(films, "film", "films", "film", "films"));
        // Each thing said once for the whole pack, with what no title of it claims.
        var notes = new NoteList();
        foreach (var plan in ordered) notes.Add(plan.Notes);
        var taken = titles.SelectMany(x => x.Files).Select(x => x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var left = all.Where(x => !taken.Contains(x.Path) && !ReleaseName.IsSample(x.RelativePath)).ToList();
        if (left.Count(x => ReleaseName.IsVideo(x.RelativePath)) is > 0 and var videos) notes.Add(videos, "bonus non attribué laissé dans tes téléchargements", "bonus non attribués laissés dans tes téléchargements", "unmatched extra left in your downloads", "unmatched extras left in your downloads");
        if (left.Count(x => ReleaseName.IsSubtitle(x.RelativePath)) is > 0 and var subtitles) notes.Add(subtitles, "sous-titre non attribué", "sous-titres non attribués", "unmatched subtitle", "unmatched subtitles");
        if (left.Count(x => !ReleaseName.IsVideo(x.RelativePath) && !ReleaseName.IsSubtitle(x.RelativePath)) is > 0 and var others) notes.Add(others, "fichier annexe laissé dans tes téléchargements", "fichiers annexes laissés dans tes téléchargements", "extra file left in your downloads", "extra files left in your downloads");
        var name = ReleaseName.Show(torrentName).Title is { Length: > 0 } show ? show : ReleaseName.SafeName(Path.GetFileNameWithoutExtension(torrentName));
        return new(main.Key, $"{name} · {string.Join(", ", parts)}", main.First().LibraryRoot, ordered.SelectMany(p => p.Folders).ToList(), ordered.SelectMany(p => p.Operations).ToList(),
            notes, OtherRoots: ordered.Select(p => p.LibraryRoot).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).ToList());
    }

    /// <summary>The folder of the Blu-ray disc a clip is of (« Film/BDMV/STREAM/00001.m2ts »: « Film »); null for any other file.</summary>
    private static string? DiscOf(string path) =>
        ReleaseName.Parts(path) is { Length: >= 3 } parts && Array.FindIndex(parts, x => x.Equals("BDMV", StringComparison.OrdinalIgnoreCase)) is >= 0 and var at && at < parts.Length - 1 ? string.Join('/', parts[..at]) : null;

    /// <summary>A folder's name without its order (« 1 - Show »).</summary>
    internal static string WithoutOrder(string folder) => FranchiseOrder().Replace(folder, "");
    internal static bool Ordered(string folder) => FranchiseOrder().IsMatch(folder);

    internal static bool IsBonus(SourceFile file) =>
        ReleaseName.InExtrasFolder(file.RelativePath) || ReleaseName.InSpecialsFolder(file.RelativePath) && DiscTrack().IsMatch(ReleaseName.Parts(file.RelativePath)[^1]) || ReleaseName.IsClip(Path.GetFileName(file.RelativePath)) || ReleaseName.CreditlessLabel(Path.GetFileName(file.RelativePath), bare: false) is not null;

    // « specials/disc 01-004.mkv »: a clip named by its place on a disc.
    [System.Text.RegularExpressions.GeneratedRegex(@"^(?:Dis[ck]|DVD|BD)[\s._-]?\d{1,2}[\s._-]+\d{2,3}\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex DiscTrack();

    /// <summary>A name that says its season (« S01 », « S01E03 », « 1x03 », « Season 2 »), not only an episode's number.</summary>
    private static bool SaysSeason(string name) => ReleaseName.Season(name) is not null || ReleaseName.Episode(name, allowAbsolute: false) is { Absolute: false };

    /// <summary>
    /// The episode a file is. One already in the library keeps its number there (a special numbered by Mira, an episode past
    /// its season's end renamed by <see cref="TorLinkPlacement.RenumberAsync"/>), and those beside it in the torrent follow:
    /// « - 26 » there as S02E01, « - 27 » is S02E02. A pack sorted in several times put them in twice (B4-7, B7-8).
    /// </summary>
    private static EpisodeNumber? EpisodeOf(SourceFile file, Context context, bool single)
    {
        if (context.Target is { } target && file == context.Main) return new(target.Season, target.Episode);
        return NumberThere(file, context) ?? (NumberOf(file, context, single) is { } own ? Following(own, context) : null);
    }

    /// <summary>A file's own number, moved as those already in the library were (<see cref="Context.Kept"/>).</summary>
    private static EpisodeNumber Following(EpisodeNumber own, Context context)
    {
        if (context.Kept.Count == 0) return own;
        EpisodeNumber Beside((EpisodeNumber Own, EpisodeNumber There) x)
        {
            var number = x.There.Episode + own.Episode - x.Own.Episode;
            return own with { Season = x.There.Season, Episode = number, LastEpisode = own.LastEpisode - own.Episode + number };
        }
        // The next one there first, when it leaves room for this one in its season; else the one before.
        var season = context.Kept.Where(x => x.Own.Season == own.Season).ToList();
        if (season.Where(x => x.Own.Episode >= own.Episode).OrderBy(x => x.Own.Episode).Take(1).Select(Beside).FirstOrDefault() is { Episode: >= 1 } before) return before;
        return season.Where(x => x.Own.Episode < own.Episode).OrderByDescending(x => x.Own.Episode).Take(1).Select(Beside).FirstOrDefault() ?? own;
    }

    /// <summary>The number a file of the download already has in the library.</summary>
    private static EpisodeNumber? NumberThere(SourceFile file, Context context) =>
        context.Placed.TryGetValue(file.RelativePath, out var placed) && placed.Role != "extra" ? ReleaseName.Episode(Path.GetFileName(placed.Destination), allowAbsolute: false) : null;

    /// <summary>The number a file gives by itself, or with its folder and the release's name.</summary>
    private static EpisodeNumber? NumberOf(SourceFile file, Context context, bool single)
    {
        var name = Path.GetFileName(file.RelativePath);
        var folder = Path.GetFileName(Path.GetDirectoryName(file.RelativePath) ?? "") ?? "";
        var season = SeasonAround(file, context);
        if (season is { } dashed && context.Dashed.Contains(dashed) && ReleaseName.DashedNumbers(name, context.Show) is { } two && two.First == dashed) return new(dashed, two.Second);
        // The season known, a number alone is the episode's: "Show - 05", or the number the file starts with ("05 - Title").
        var episode = (season is not null || context.Numbers ? ReleaseName.EpisodeAlone(name, context.Show) : ReleaseName.Episode(name, context.AbsoluteAllowed))
            ?? (context.Numbers && ReleaseName.NumberAlone(name, context.Show) is { } alone ? new EpisodeNumber(1, alone.Number, Absolute: true) : null)
            ?? (single ? ReleaseName.Episode(context.TorrentName, context.AbsoluteAllowed) : null)
            // « Saison 02 (Kizumonogatari)/Kizumonogatari Part 1 »: the films of a show's season, numbered by their part.
            // « The.Night.Manager.2016.Part.1 »: a miniseries' episodes too.
            ?? ((ReleaseName.SeasonOfFolder(folder) ?? (context.Parts ? season ?? 1 : null)) is { } partSeason && PartOf(name) is { } part ? new EpisodeNumber(partSeason, part) : null);
        if (episode is not { Absolute: true }) return episode;
        if (season is not { } value) return episode;
        if (context.Code is { } code && code.Season == value) return InRelease(episode, code, context.FirstNumber);
        return context.Compact.Contains(value) && episode.Episode / 100 == value ? new EpisodeNumber(value, episode.Episode % 100) : episode with { Season = value, Absolute = false };
    }

    /// <summary>
    /// The season of the file's folders inside the pack, the nearest that says one ("Season 03", "Specials", "Show.S03.1080p" in
    /// a complete pack, "Season 1/Disc 2"), or the pack's own season. Below a season's folder that has its episodes in it, another
    /// folder is something else (« Season 3/Inside Breaking Bad/301 Commentary »).
    /// </summary>
    private static int? SeasonAround(SourceFile file, Context context)
    {
        if (ReleaseName.InSpecialsFolder(file.RelativePath)) return 0;
        var parts = ReleaseName.Parts(file.RelativePath);
        for (var depth = parts.Length - 1; depth > 0; depth--)
            if (SeasonIn(parts[depth - 1]) is { } season) return depth < parts.Length - 1 && context.Folders.Contains(string.Join('/', parts[..depth])) ? context.PackSeason : season;
        return context.PackSeason;
    }
    internal static int? SeasonOfFolders(string[] parts) => parts.SkipLast(1).Reverse().Select(SeasonIn).FirstOrDefault(x => x is not null);
    private static int? SeasonIn(string folder) => ReleaseName.SeasonOfFolder(folder) ?? ReleaseName.SeasonOfFolder(FranchiseOrder().Replace(folder, "")) ?? ReleaseName.Code(folder)?.Season ?? ReleaseName.Season(folder);

    /// <summary>
    /// The seasons whose files are named « 5-01 - Title », their season then their episode: every pair of numbers starts with
    /// the season's own, on half its files at least, and they can't all be two episodes in one file (« 01-02 - Pilot », then
    /// « 03 »): the second number is no later one, is too far, or changes from a file to the next. Read as « episodes 5 to 1 »
    /// before, which stopped the download on « Importing » for good (S-C1).
    /// </summary>
    private static HashSet<int> DashedSeasons(List<SourceFile> videos, Context context)
    {
        var seasons = new HashSet<int>();
        foreach (var season in videos.GroupBy(v => SeasonAround(v, context)))
        {
            if (season.Key is not { } number) continue;
            var pairs = season.Select(v => ReleaseName.DashedNumbers(Path.GetFileName(v.RelativePath), context.Show)).OfType<(int First, int Second)>().ToList();
            if (pairs.Count > 0 && pairs.Count * 2 >= season.Count() && pairs.All(x => x.First == number)
                && (pairs.Any(x => x.Second <= number || x.Second > number + 2) || pairs.Distinct().Count() > 1)) seasons.Add(number);
        }
        return seasons;
    }

    /// <summary>The number a file gives without any season (« Show - 01 », « 01 - Title »); null when it says one, or none.</summary>
    private static EpisodeNumber? BareNumber(SourceFile file, Context context)
    {
        var name = Path.GetFileName(file.RelativePath);
        return ReleaseName.EpisodeAlone(name, context.Show) is { Absolute: true } bare ? bare : null;
    }

    /// <summary>
    /// A file's own number (« Show - 01 ») among the episodes its release says (« S00E08-E09 », TheTVDB's order, which Jellyfin
    /// reads): in its place among them when they are all there (<paramref name="first"/>: the first one's number), else the
    /// number itself when it is one of theirs, else its place from 1. Ogsas, 2026-12-26: S00E08-E09 placed as S00E01-E02,
    /// under the titles of two others.
    /// </summary>
    private static EpisodeNumber InRelease(EpisodeNumber bare, EpisodeNumber code, int? first)
    {
        var last = code.LastEpisode ?? code.Episode;
        var from = first ?? (bare.Episode >= code.Episode && bare.Episode <= last || bare.Episode < 1 || bare.Episode > last - code.Episode + 1 ? code.Episode : 1);
        var number = bare.Episode - from + code.Episode;
        return number < 1 ? bare with { Season = code.Season } : bare with { Season = code.Season, Episode = number, LastEpisode = bare.LastEpisode - bare.Episode + number };
    }

    /// <summary>
    /// Videos numbered one after the other as a show's episodes (« Show - 01 », « Show - 02 », the same name around their
    /// numbers), not a pack of films told apart by their years.
    /// </summary>
    private static bool Sequence(List<SourceFile> mains, bool collection)
    {
        if (mains.Count < 2 || Films(mains, collection)) return false;
        var numbers = new List<int>(); string? shape = null;
        foreach (var video in mains)
        {
            var name = Path.GetFileName(video.RelativePath);
            if (ReleaseName.Episode(name, allowAbsolute: true) is not { Absolute: true } number) return false;
            var key = ReleaseName.Key(ReleaseName.Show(name).Title);
            if (shape is not null && key != shape) return false;
            shape = key; numbers.Add(number.Episode);
        }
        return numbers.Distinct().Count() == numbers.Count;
    }

    /// <summary>
    /// Most videos numbered one after the other under one title, whatever else is beside them (a special, a recap, a second
    /// season, the same episodes again in the folder of another edition): a show, even from a source that says nothing of it.
    /// A pasted link's whole series was a film in 87 versions.
    /// </summary>
    private static bool MostNumbered(string torrentName, List<SourceFile> mains, bool collection)
    {
        if (mains.Count < 4 || Films(mains, collection)) return false;
        // « (001-220 + Movies) »: films beside the show. Thirty numbers are no films'.
        var least = PackNumbers.FilmWords().IsMatch(BesideFilms().Replace(torrentName, " ")) ? 30 : 4;
        var numbered = mains.Select(v => (Folder: Path.GetDirectoryName(v.RelativePath), Name: Path.GetFileName(v.RelativePath))).Select(x => (x.Folder, Key: ReleaseName.ShowKey(x.Name).TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', ' '), Number: ReleaseName.Episode(x.Name, allowAbsolute: true))).Where(x => x.Number is not null).ToList();
        return numbered.GroupBy(x => x.Key).Where(g => g.Select(x => x.Number!.Episode).Distinct().Count() >= least && g.Select(x => (x.Folder, x.Number!.Episode)).Distinct().Count() * 2 > g.Count()).Sum(g => g.Count()) * 2 > mains.Count;
    }
    [System.Text.RegularExpressions.GeneratedRegex(@"(?:[+&,]|\band)\s*(?:the\s+|\d+\s+)?(?:movies?|films?)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex BesideFilms();

    /// <summary>
    /// Videos that only have a number, each another one or two of them at least (« 01 », « 02 »; « S05 », « S09 »;
    /// « 01 - Pilot », « 02 - The Rest »; « Show 01 », « Show 02 »): a show's episodes, whatever its name leaves out. Never
    /// films: told apart by their years or by the pack's name, the same title after each number (« 21 Jump Street »,
    /// « 22 Jump Street »), or a single digit beside a title (« Toy Story 2 », « 2 - The Empire Strikes Back »). Films in a row
    /// are named as episodes are (« 01 - Dr No », « Rocky 01 »): with any title, a show was <paramref name="asked"/> for, or
    /// most of those that say how long they last less than an hour.
    /// </summary>
    private static bool NumbersAlone(List<SourceFile> mains, bool collection, string show, MediaKind? asked, Func<SourceFile, TimeSpan?>? lasts)
    {
        if (mains.Count < 2 || collection || Films(mains, collection)) return false;
        var numbers = mains.Select(v => ReleaseName.NumberAlone(Path.GetFileName(v.RelativePath), show)).OfType<(int Number, int Digits, string After, bool Titled)>().ToList();
        if (numbers.Count < mains.Count || numbers.Select(x => x.Number).Distinct().Count() < 2) return false;
        var named = numbers.Select(x => ReleaseName.Movie(x.After)).ToList();
        if (named.Count(x => x.Year is not null) * 2 >= named.Count) return false;
        var titles = named.Select(x => ReleaseName.Key(x.Title)).ToList();
        if (titles[0].Length > 0 && titles.Distinct().Count() == 1) return false;
        if (numbers.All(x => !x.Titled) && titles.All(x => x.Length == 0)) return true;
        if (numbers.All(x => x.Digits < 2)) return false;
        if (asked is not null || lasts is null) return asked is not null;
        var times = mains.Select(lasts).OfType<TimeSpan>().ToList();
        return times.Count(x => x < TimeSpan.FromHours(1)) * 2 > times.Count;
    }

    // « Show - 07.5 », « Show S3 - Episode 12.5 »: an episode between two (a recap, a special), numbered as none of the
    // show's episodes: never one of them, and never a film. Its season as EpisodeOf finds it.
    private static HalfEpisodeNumber? HalfOf(SourceFile file, Context context, bool single)
    {
        if (context.Target is not null && file == context.Main) return null;
        var name = Path.GetFileName(file.RelativePath);
        var season = SeasonAround(file, context);
        var allowed = context.AbsoluteAllowed || season is not null;
        var half = ReleaseName.HalfEpisode(name, allowed)
            ?? (single && ReleaseName.Episode(name, allowed) is null ? ReleaseName.HalfEpisode(context.TorrentName, allowed) : null);
        return half is { Season: null } && season is not null ? half with { Season = season } : half;
    }

    // "Subs/Show.S01E01.1080p/2_English.srt": a subtitle with no episode in its name, in a folder named after one episode
    // (the number is the stream's, as RARBG numbered them).
    private static EpisodeNumber? FolderEpisode(SourceFile subtitle)
    {
        if (ReleaseName.Episode(Path.GetFileName(subtitle.RelativePath), allowAbsolute: false) is not null) return null;
        var folder = Path.GetFileName(Path.GetDirectoryName(subtitle.RelativePath) ?? "") ?? "";
        return ReleaseName.Episode(folder, allowAbsolute: false) is { LastEpisode: null, Absolute: false } episode ? episode : null;
    }

    // Each file another film, with its year: « Mockingjay Part 1 (2014) » and « Mockingjay Part 2 (2015) » are two.
    private static bool Films(IReadOnlyCollection<(SourceFile File, (string Title, int? Year) Movie)> files) =>
        files.All(p => p.Movie.Title.Length > 0 && p.Movie.Year is not null) && files.Select(p => FilmKey(p.Movie)).Distinct().Count() == files.Count
        // « 01. Princess Tutu (2002) », « 02. Princess Tutu (2002) »: one title of one year, numbered: a show's episodes.
        && !(files.Count > 3 && files.Where(p => CountBefore().Match(p.Movie.Title) is { Success: true } n && n.Length < p.Movie.Title.Length)
            .GroupBy(p => (ReleaseName.Key(CountBefore().Replace(p.Movie.Title, "")), p.Movie.Year)).Any(g => g.Count() > 3 && g.Count() * 2 > files.Count));
    [System.Text.RegularExpressions.GeneratedRegex(@"^(?:Episode\s+)?\d{1,3}\b[\s.)_-]*", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex CountBefore();

    // The features of a pack are each another film, none numbered as an episode.
    private static bool Films(List<SourceFile> mains, bool collection) =>
        Features(mains, collection) is { Count: > 1 } features && features.All(p => ReleaseName.Episode(Path.GetFileName(p.File.RelativePath), allowAbsolute: false) is null) && Films(features)
        // Three films, larger, beside the 220 episodes of their show: no pack of films.
        && mains.Except(features.Select(p => p.File)).Count(v => ReleaseName.Episode(Path.GetFileName(v.RelativePath), allowAbsolute: true) is not null) is var numbered && (numbered < 4 || numbered <= features.Count);

    /// <summary>
    /// The films among these files, each with the title and the year its name gives: those at least half as large as the
    /// largest and, in a collection (its name says so, or those are each another film), any other with a title and a year of
    /// its own (« Alien 3 (1992) », 6 GB beside the 14 GB of « Aliens (1986) »), never its bonus (« Making of Alien (2003) »).
    /// </summary>
    private static List<(SourceFile File, (string Title, int? Year) Movie)> Features(IReadOnlyCollection<SourceFile> mains, bool collection)
    {
        var largest = mains.Max(v => v.Length);
        var named = mains.Zip(ReleaseName.Movies(mains.Select(v => Path.GetFileName(v.RelativePath)).ToList()), (v, movie) => (File: v, Movie: movie)).ToList();
        var features = named.Where(p => p.File.Length >= largest * .5).ToList();
        if (!collection && !(features.Count > 1 && Films(features))) return features;
        var seen = features.Select(p => FilmKey(p.Movie)).ToHashSet();
        // « 04. Thor », 700 MB beside the 1.5 GB of « 17. Thor - Ragnarok »: with no year, as large as the others.
        var usual = collection && mains.Count > 2 ? Math.Max(300_000_000, mains.Select(v => v.Length).Order().ElementAt(mains.Count / 2) * .5) : double.MaxValue;
        return named.Where(p => p.File.Length >= largest * .5 || (p.Movie.Year is not null || p.File.Length >= usual) && ReleaseName.Key(p.Movie.Title).Length > 0 && !BonusTitle().IsMatch(p.Movie.Title) && seen.Add(FilmKey(p.Movie))).ToList();
    }
    private static string FilmKey((string Title, int? Year) movie) => ReleaseName.Key(movie.Title) + "|" + movie.Year;
    [System.Text.RegularExpressions.GeneratedRegex(@"\b(?:Making[ -]Of|Behind the Scenes|Deleted Scenes?|Featurettes?|Bonus|(?:Trailers?|Teasers?|Interviews?)$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex BonusTitle();

    /// <summary>
    /// The features of films, and how they go together: the parts of one film (« cd1 », « part2 », unless their names say they
    /// are different films), a pack of films, or else one film, its other features its versions.
    /// </summary>
    private static (List<(SourceFile File, (string Title, int? Year) Movie)> Files, bool Stacked, bool Pack) FeaturesOf(Context context, List<SourceFile> mains)
    {
        var stacked = mains.Count > 1 && mains.All(v => ReleaseName.StackPart(Path.GetFileName(v.RelativePath)) is not null)
            && !Films(mains.Select(v => (v, ReleaseName.Movie(Path.GetFileName(v.RelativePath)))).ToList());
        var collection = Collection(context.TorrentName);
        if (context.Films) return (mains.Zip(ReleaseName.Movies(mains.Select(v => Path.GetFileName(v.RelativePath)).ToList()), (v, movie) => (v, movie)).ToList(), false, true);
        var features = Features(mains, collection);
        // A franchise's films need no year to be told apart (« Kizumonogatari I - Tekketsu-hen », « II - Nekketsu-hen »).
        // So do the films of a collection (« Toy Story 1-4 Collection », « Shrek Quadrilogy »): never one film in versions.
        var pack = !stacked && features.Count > 1 && (Films(features) || (context.Franchise || collection) && features.All(p => p.Movie.Title.Length > 0)
            && features.Select(p => ReleaseName.Key(p.Movie.Title)).Distinct().Count() == features.Count);
        // Each of them, its shorter ones too (« Hoshi no Koe », 25 minutes beside « Byousoku 5 Centimeter »).
        if (!pack && !stacked && Different(context.TorrentName, features)) (features, pack) = (Features(mains, collection: true).OrderByDescending(p => p.File.Length).DistinctBy(p => ReleaseName.Key(p.Movie.Title)).ToList(), true);
        return (features, stacked, pack);
    }

    /// <summary>
    /// Three films or more of other titles (« Kiki's Delivery Service », « Porco Rosso »), whatever the pack's name: never one
    /// film in versions, whose files all have its title.
    /// </summary>
    private static bool Different(string torrentName, List<(SourceFile File, (string Title, int? Year) Movie)> features)
    {
        // « BDMV/STREAM/00004.m2ts »: the clips of a disc have no title.
        if (features.Count < 3 || features.Any(p => PackNumbers.Disc().IsMatch(p.File.RelativePath)) || features.Select(p => p.File.Length).Order().ElementAt(features.Count / 2) < 400_000_000) return false;
        var pack = ReleaseName.Key(ReleaseName.Movie(torrentName).Title); var keys = features.Select(p => ReleaseName.Key(p.Movie.Title)).ToList();
        return keys.All(x => x.Length > 0 && x != pack) && (pack.Length == 0 || keys.Count(x => x.StartsWith(pack + " ", StringComparison.Ordinal)) * 2 < keys.Count) && keys.Distinct().Count() is >= 3 and var different && different * 5 >= keys.Count * 4;
    }

    /// <summary>A name that says several films: « Collection », « Trilogy », « Quadrilogy », « Saga », « 1-4 ».</summary>
    internal static bool Collection(string name) => System.Text.RegularExpressions.Regex.IsMatch(ReleaseName.Readable(name, out _),
        @"\b(?:Collection|Saga|Box\s?Set|Antholog(?:y|ie)|(?:Duo|Tri|Tetra|Quadri|Penta|Hexa)log(?:y|ie)|Int[ée]grale|Complete)\b|(?<![\w-])\d\s?-\s?\d{1,2}(?![\w-])",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static ImportPlan PlanMovies(Context context, List<SourceFile> videos, List<SourceFile> subtitles)
    {
        var root = context.Libraries.RootFor(MediaKind.Movie);
        if (root is null) return Blocked(MediaKind.Movie, L("Choisis le dossier Films de Jellyfin dans Réglages → Serveur → Téléchargements.", "Choose Jellyfin’s Movies folder in Settings → Server → Downloads."));
        var mains = videos.Where(v => !IsBonus(v)).OrderByDescending(v => v.Length).ToList();
        if (mains.Count == 0) mains = videos.OrderByDescending(v => v.Length).ToList();
        var bonus = videos.Except(mains).ToList();
        var main = mains[0];
        var targets = new List<(string Folder, List<(SourceFile File, string Name, string Role)> Files)>();
        var used = new UsedNames();
        // Folders of the same film found under another name (FilmFolder): never this download's own from an earlier attempt.
        var elsewhere = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var (parsed, stacked, pack) = FeaturesOf(context, mains);
        if (pack)
        {
            // A collection: each feature becomes its own film, named from its own file.
            foreach (var (file, (title, year)) in parsed)
                targets.Add((MovieFolder(root, title, year, elsewhere), [(file, "", "video")]));
            var loose = mains.Except(parsed.Select(p => p.File)).Concat(bonus).Count();
            if (loose > 0) context.Notes.Add(loose, "bonus non attribué laissé dans tes téléchargements", "bonus non attribués laissés dans tes téléchargements", "unmatched extra left in your downloads", "unmatched extras left in your downloads");
        }
        else
        {
            var (title, year) = ReleaseName.Movie(context.TorrentName);
            if (title.Length == 0) (title, year) = ReleaseName.Movie(Path.GetFileName(main.RelativePath));
            var folder = MovieFolder(root, title.Length == 0 ? Path.GetFileNameWithoutExtension(main.RelativePath) : title, year, elsewhere);
            var list = new List<(SourceFile File, string Name, string Role)>();
            if (stacked)
                foreach (var part in mains.OrderBy(v => ReleaseName.StackPart(Path.GetFileName(v.RelativePath))))
                    list.Add((part, $"{folder} - part{ReleaseName.StackPart(Path.GetFileName(part.RelativePath))}", "video"));
            else
            {
                list.Add((main, folder, "video"));
                var version = 1;
                foreach (var other in mains.Skip(1))
                {
                    // A second full-length file of the same film is a version; anything shorter is bonus material.
                    if (other.Length >= main.Length * .5) list.Add((other, $"{folder} - version {++version}", "video"));
                    else bonus.Add(other);
                }
            }
            foreach (var extra in bonus) list.Add((extra, Path.Combine("Extras", ReleaseName.SafeName(Path.GetFileNameWithoutExtension(extra.RelativePath))), "extra"));
            targets.Add((folder, list));
        }

        // Never a second version of a film: a folder that already holds its feature in another file keeps it alone.
        var owned = targets.Where(t => HeldFeature(Path.Combine(root, t.Folder), elsewhere.Contains(t.Folder) ? [] : t.Files.Where(f => f.Role == "video").Select(f => Path.Combine(root, t.Folder, f.Name.Length == 0 ? t.Folder : f.Name) + Path.GetExtension(f.File.RelativePath).ToLowerInvariant()))).ToList();
        if (owned.Count > 0)
        {
            if (owned.Count == targets.Count) return Ignore(AlreadyOwned, MediaKind.Movie);
            targets = targets.Except(owned).ToList();
            context.Notes.Add(owned.Count, "film déjà dans la bibliothèque laissé dans tes téléchargements", "films déjà dans la bibliothèque laissés dans tes téléchargements", "film already in the library left in your downloads", "films already in the library left in your downloads");
        }
        var operations = new List<ImportOperation>();
        foreach (var (folder, list) in targets)
        {
            foreach (var (file, name, role) in list)
            {
                var stem = name.Length == 0 ? folder : name;
                operations.Add(Operation(file, Unique(Path.Combine(root, folder, stem), Path.GetExtension(file.RelativePath), used), role));
            }
        }
        // Subtitles follow their film; in a collection, only the ones named after a feature file.
        var features = targets.Select(t => (t.Folder, Videos: t.Files.Where(f => f.Role == "video").Select(f => Path.GetFileNameWithoutExtension(f.File.RelativePath)).ToList())).ToList();
        var bonusNames = targets.SelectMany(t => t.Files).Where(f => f.Role == "extra").Select(f => Path.GetFileNameWithoutExtension(f.File.RelativePath)).ToList();
        var unmatched = 0;
        foreach (var subtitle in subtitles)
        {
            var subtitleName = Path.GetFileNameWithoutExtension(subtitle.RelativePath);
            // Subtitles of bonus material must not become the film's subtitles.
            if (ReleaseName.InExtrasFolder(subtitle.RelativePath) || bonusNames.Any(b => subtitleName.StartsWith(b, StringComparison.OrdinalIgnoreCase))) { unmatched++; continue; }
            var owner = pack ? features.FirstOrDefault(t => t.Videos.Any(v => subtitleName.StartsWith(v, StringComparison.OrdinalIgnoreCase))).Folder : targets[0].Folder;
            if (owner is null) { unmatched++; continue; }
            // A film in parts: each part's own, the only ones Jellyfin gives it.
            var stem = stacked && ReleaseName.StackPart(Path.GetFileName(subtitle.RelativePath)) is { } part ? $"{owner} - part{part}" : owner;
            operations.Add(Operation(subtitle, Unique(Path.Combine(root, owner, stem) + ReleaseName.SubtitleTags(subtitle.RelativePath), Path.GetExtension(subtitle.RelativePath), used), "subtitle"));
        }
        if (unmatched > 0) context.Notes.Add(unmatched, "sous-titre non attribué", "sous-titres non attribués", "unmatched subtitle", "unmatched subtitles");
        var display = targets.Count == 1 ? targets[0].Folder : $"{targets.Count} films";
        return new(MediaKind.Movie, display, root, targets.Select(t => Path.Combine(root, t.Folder)).Distinct().ToList(), operations, context.Notes);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^(?<t>.*?\p{L}.*?)(?:\s+\(?(?<y>(?:19|20)[0-9]{2})(?:-(?:19|20)[0-9]{2})?\)?)?(?:\s+TV|(?<with>(?i:(?:\s+[-–])?(?:\s+Complete)?(?:\s+(?:TV|Series|TV\s+Series))?(?:\s*(?:[+&,]|\band\b)\s*(?:the\s+)?(?:[0-9]+\s+)?(?:Movies?|Films?|OVAs?|OADs?|SPs?|Specials?)\b)+)))$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex TvShow();

    private static ImportPlan PlanShow(Context context, List<SourceFile> videos, List<SourceFile> subtitles, MediaKind? forced)
    {
        var reference = videos.OrderByDescending(v => v.Length).First();
        // « The.Night.Manager.2016.Part.1 » alone: the show's title comes before its part.
        var before = context.Parts && FolderPart().Match(ReleaseName.Readable(context.TorrentName, out _)) is { Success: true, Index: > 0 } cut ? ReleaseName.Readable(context.TorrentName, out _)[..cut.Index] : context.TorrentName;
        var (title, year) = context.Franchise ? (context.Show, (int?)null) : ReleaseName.Show(before);
        // « [DBD-Raws][幸运星][01-24TV全集] » of files « [DBD-Raws][Lucky Star][01] »: the name metadata knows first.
        if (!context.Franchise && title.Length > 0 && title.Count(char.IsAsciiLetter) * 2 < title.Count(char.IsLetter)
            && videos.Where(v => !IsBonus(v)).Select(v => ReleaseName.Show(Path.GetFileName(v.RelativePath))).GroupBy(x => x).MaxBy(x => x.Count()) is { Key: var (latin, made) } often && often.Count() * 2 > videos.Count(v => !IsBonus(v)) && latin.Count(char.IsAsciiLetter) > 2 && !ReleaseName.NamesTags(latin)) (title, year) = (latin, made ?? year);
        if (title.Length == 0) (title, year) = ReleaseName.Show(Path.GetFileName(reference.RelativePath));
        if (title.Length == 0) title = ReleaseName.SafeName(Path.GetFileNameWithoutExtension(context.TorrentName));
        // « Clannad.2007.TV.BDRIP », « Black Clover TV », « Ranma ½ TV + Movies »: the pack of the show; no metadata knows it by that name.
        // A show whose name ends so says its seasons.
        if (!context.Franchise && videos.Count > 3 && TvShow().Match(title) is { Success: true } tv && (tv.Groups["with"].Success || videos.All(v => ReleaseName.Code(Path.GetFileName(v.RelativePath)) is null))
            && FindFolder(context.Libraries.Anime, title, year, loose: true) is null && FindFolder(context.Libraries.Series, title, year, loose: true) is null)
            (title, year) = (tv.Groups["t"].Value, year ?? (tv.Groups["y"].Success ? int.Parse(tv.Groups["y"].Value, System.Globalization.CultureInfo.InvariantCulture) : null));
        var single = videos.Count == 1;
        // « Show (2019) - S01E01 » was once placed in « Show 2019 »: that folder still is the show's.
        // « One.Piece.2023.S01 » beside « One Piece », which Jellyfin says of 1999: another show, in a folder of its own (B7-5).
        // Never past a first season, where the year may be the season's (« Show.2024.S02 »).
        bool Namesake(string? folder, string? found) => folder is not null && found is not null && year is { } said && context.PackSeason is not > 1 && context.Target is null && ReleaseName.FolderYearOf(found) is null
            && ShowYear(Path.Combine(folder, found)) is { } aired && Math.Abs(aired - said) > 1;
        string? Find(string? folder) => (FindFolder(folder, title, year, loose: true) is { } named && !Namesake(folder, named) ? named : null) ?? (year is { } y ? FindFolder(folder, $"{title} {y}", null) : null);
        var animeFolder = Find(context.Libraries.Anime);
        var seriesFolder = string.Equals(context.Libraries.Series, context.Libraries.Anime, StringComparison.OrdinalIgnoreCase) ? null : Find(context.Libraries.Series);
        // Part of this download is already in a show's folder: the rest joins it, whatever the names or the years say since.
        var home = context.Target is null && HomeOf(context) is { } folder && (forced is null || SameFolder(context.Libraries.RootFor(forced.Value), folder.Root)) ? folder : null;
        if (home is not null) (animeFolder, seriesFolder) = SameFolder(home.Root, context.Libraries.Anime) ? (home.Folder, (string?)null) : (null, home.Folder);
        // No folder under this name: a show placed before under it, or one of the other names this release gives.
        var alias = animeFolder is null && seriesFolder is null && KnownAs(context, title) is { } other && !Namesake(other.Root, other.Folder) ? other : null;
        // Nothing but specials, under a title of their own (« Haikyu!! Land vs. Air »): their show's, already there.
        var joined = animeFolder is null && seriesFolder is null && alias is null && !context.Franchise && (context.PackSeason == 0
            || videos.Where(v => !IsBonus(v)).Select(v => EpisodeOf(v, context, single)).ToList() is { Count: > 0 } mains && mains.All(x => x is { Season: 0 })) ? ShowOfSpecials(context, title) : null;
        alias ??= joined;
        if (alias is not null)
        {
            if (forced is null || context.Libraries.RootFor(forced.Value) is { } forcedRoot && SameFolder(forcedRoot, alias.Root))
            {
                if (SameFolder(alias.Root, context.Libraries.Anime)) animeFolder = alias.Folder; else if (SameFolder(alias.Root, context.Libraries.Series)) seriesFolder = alias.Folder; else alias = null;
            }
            else alias = null;
        }
        // « Overlord IV », « Mob Psycho 100 III » beside a show « Overlord » already there: its season 4, in its folder. Never
        // when a season is said (« Planet Earth II S01E03 », « Overlord II S01E01 »): another show, numbered on its own (W4-1).
        if (animeFolder is null && seriesFolder is null && alias is null && context.Target is null && !context.Franchise && !SaysSeason(context.TorrentName)
            && !videos.Any(v => !IsBonus(v) && SaysSeason(Path.GetFileName(v.RelativePath))) && ReleaseName.Sequel(title) is { } sequel)
        {
            var sequelAnime = FindFolder(context.Libraries.Anime, sequel.Title, year);
            var sequelSeries = string.Equals(context.Libraries.Series, context.Libraries.Anime, StringComparison.OrdinalIgnoreCase) ? null : FindFolder(context.Libraries.Series, sequel.Title, year);
            if (sequelAnime is not null || sequelSeries is not null)
            {
                (animeFolder, seriesFolder, title) = (sequelAnime, sequelSeries, sequel.Title);
                context.PackSeason ??= sequel.Season;
            }
        }
        // « Shingeki no Kyojin - The Final Season », « Jujutsu Kaisen Cour 2 » beside the show already there: one of its
        // seasons, in its folder, never a show of its own. The final season after the last one held (Jellyfin's TheTVDB
        // order), a part of a season in the last one held; later episodes follow by the name (KnownShows).
        if (animeFolder is null && seriesFolder is null && alias is null && context.Target is null && !context.Franchise && ReleaseName.NamedSeason(title) is { } namedSeason)
        {
            var namedAnime = FindFolder(context.Libraries.Anime, namedSeason.Title, year, loose: true);
            var namedSeries = string.Equals(context.Libraries.Series, context.Libraries.Anime, StringComparison.OrdinalIgnoreCase) ? null : FindFolder(context.Libraries.Series, namedSeason.Title, year, loose: true);
            if ((namedAnime ?? namedSeries) is { } found)
            {
                var last = ExistingFolders(Path.Combine(namedAnime is not null ? context.Libraries.Anime! : context.Libraries.Series!, found)).Select(ReleaseName.SeasonOfFolder).OfType<int>().DefaultIfEmpty(0).Max();
                (animeFolder, seriesFolder, title) = (namedAnime, namedSeries, namedSeason.Title);
                context.PackSeason ??= namedSeason.Final ? last + 1 : Math.Max(last, 1);
            }
        }
        // Numbered without a season ("[Erai-raws] Show - 05"): the season of the episodes placed under this name.
        if (alias?.Season is { } aliasSeason) context.PackSeason ??= aliasSeason;
        var kept = videos.Where(v => !IsBonus(v)).Select(v => (Own: NumberOf(v, context, single), There: NumberThere(v, context))).Where(x => x.Own is not null && x.There is not null).Select(x => (x.Own!, x.There!)).ToList();
        if (kept.Any(x => (x.Item1.Season, x.Item1.Episode) != (x.Item2.Season, x.Item2.Episode))) context.Kept = kept;
        var numbered = videos.Where(v => !IsBonus(v)).Select(v => EpisodeOf(v, context, single)).OfType<EpisodeNumber>().ToList();
        // An existing show decides first, then TorLink's source, then fansub conventions.
        var kind = forced ?? (animeFolder is not null ? MediaKind.Anime
            : seriesFolder is not null ? MediaKind.Series
            : context.AnimeSource ? MediaKind.Anime
            : context.TvSource ? MediaKind.Series
            // Found among anime (« Frieren S01E05 » of a web release), or among shows and not films nor anime.
            : context.Hint is MediaKind.Anime or MediaKind.Series ? context.Hint.Value
            // Numbered as fansub groups number (« Show - 05 »), never as a broadcaster does (« Planet Earth II Ep1 »).
            : context.Grouped || numbered.Any(x => x.Absolute) && (videos.Any(v => !IsBonus(v) && ReleaseName.FansubNumbered(Path.GetFileName(v.RelativePath))) || single && ReleaseName.FansubNumbered(context.TorrentName)) ? MediaKind.Anime
            // A franchise's episodes numbered without any season (« Bakemonogatari 01 »), as fansubs number them: an anime.
            : context.Franchise && numbered.Count > 0 && videos.All(v => ReleaseName.Episode(Path.GetFileName(v.RelativePath), allowAbsolute: false) is null) ? MediaKind.Anime
            : MediaKind.Series);
        var root = context.Target?.Root ?? context.Libraries.RootFor(kind);
        if (root is null) return Blocked(kind, kind == MediaKind.Anime ? L("Choisis le dossier Animes de Jellyfin dans Réglages → Serveur → Téléchargements.", "Choose Jellyfin’s Anime folder in Settings → Server → Downloads.")
            : L("Choisis le dossier Séries de Jellyfin dans Réglages → Serveur → Téléchargements.", "Choose Jellyfin’s Shows folder in Settings → Server → Downloads."));
        var show = context.Target?.Folder ?? (home is not null && SameFolder(home.Root, root) ? home.Folder : null) ?? Find(root) ?? (alias is not null && SameFolder(alias.Root, root) ? alias.Folder : null) ?? ReleaseName.SafeName(year is null ? title : $"{title} ({year})");
        var showPath = Path.Combine(root, show);
        if (joined is not null && SameFolder(alias?.Root, root)) AfterHeldSpecials(context, videos, showPath);
        var seasons = ExistingFolders(showPath);
        string SeasonFolder(int season) => seasons.FirstOrDefault(x => ReleaseName.SeasonOfFolder(x) == season) ?? (season == 0 ? "Season 00" : SeasonName(seasons, season));

        var used = new UsedNames();
        var operations = new List<ImportOperation>();
        var episodes = new Dictionary<string, (SourceFile File, EpisodeNumber Number)>(StringComparer.OrdinalIgnoreCase);
        var bonus = new List<(SourceFile File, string? Label)>();
        var halves = new Dictionary<string, SourceFile>(StringComparer.OrdinalIgnoreCase);
        var duplicates = 0;
        var specials = new List<SourceFile>();
        foreach (var video in videos.OrderByDescending(v => v.Length))
        {
            var name = Path.GetFileName(video.RelativePath);
            if (IsBonus(video)) { bonus.Add((video, ReleaseName.CreditlessLabel(name, bare: true))); continue; }
            if (EpisodeOf(video, context, single) is { } number)
            {
                // « Show S2 - 00 »: a special, TheTVDB's season 0, under the next number free there.
                if (number is { Episode: 0, LastEpisode: null }) { specials.Add(video); continue; }
                // Two files for one episode (v2, second release): the larger one is kept.
                if (!episodes.TryAdd(number.Label, (video, number))) duplicates++;
                continue;
            }
            if (HalfOf(video, context, single) is { } half)
            {
                if (!halves.TryAdd(half.Label, video)) duplicates++;
                continue;
            }
            // « Kaguya-sama - OVA », unnumbered: a special too.
            if (context.PackSeason == 0 && ReleaseName.CreditlessLabel(name, bare: false) is null) { specials.Add(video); continue; }
            bonus.Add((video, ReleaseName.CreditlessLabel(name, bare: true)));
        }
        if (duplicates > 0) context.Notes.Add(duplicates, "doublon d’épisode laissé dans tes téléchargements", "doublons d’épisodes laissés dans tes téléchargements", "duplicate episode left in your downloads", "duplicate episodes left in your downloads");
        // Never a second version of an episode: one the show already has in another file (another name, another container,
        // a double episode) stays in TorLink. A file under the very name Mira gives is its own, from an earlier attempt.
        var held = HeldEpisodes(showPath);
        // One this download put there earlier keeps its place, and its name.
        string? There(SourceFile file, string role) => context.Placed.TryGetValue(file.RelativePath, out var x) && x.Role == role && x.Destination.StartsWith(showPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? x.Destination : null;
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var halfOwned = new List<(string Label, List<string> Missing)>();
        foreach (var (label, (file, number)) in episodes)
        {
            var natural = There(file, "video") ?? Path.Combine(showPath, SeasonFolder(number.Season), $"{show} - {label}") + Path.GetExtension(file.RelativePath).ToLowerInvariant();
            var there = Enumerable.Range(number.Episode, (number.LastEpisode ?? number.Episode) - number.Episode + 1).ToLookup(e => held.TryGetValue((number.Season, e), out var paths) && paths.Any(x => !SamePath(x, natural)));
            if (!there[true].Any()) continue;
            owned.Add(label);
            if (there[false].Any()) halfOwned.Add((label, [.. there[false].Select(e => new EpisodeNumber(number.Season, e).Label)]));
        }
        foreach (var label in owned) episodes.Remove(label);
        // The specials without a number of their own: after the last one held or placed in season 0, in their order.
        var nextSpecial = held.Keys.Where(x => x.Season == 0).Select(x => x.Episode).Concat(episodes.Values.Where(x => x.Number.Season == 0).SelectMany(x => new[] { x.Number.Episode, x.Number.LastEpisode ?? 0 })).DefaultIfEmpty(0).Max();
        foreach (var special in specials.OrderBy(x => x.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            var number = new EpisodeNumber(0, ++nextSpecial);
            episodes[number.Label] = (special, number);
        }
        if (owned.Count > 0)
        {
            if (halfOwned.Count > 0)
            {
                context.Notes.Add(HalfOwned(halfOwned));
                if (episodes.Count == 0 && halves.Count == 0) return Ignore(HalfOwned(halfOwned), kind);
            }
            if (owned.Count > halfOwned.Count) context.Notes.Add(owned.Count - halfOwned.Count, "épisode déjà dans la bibliothèque laissé dans tes téléchargements", "épisodes déjà dans la bibliothèque laissés dans tes téléchargements", "episode already in the library left in your downloads", "episodes already in the library left in your downloads");
            if (episodes.Count == 0 && halves.Count == 0) return Ignore(AlreadyOwned, kind);
        }
        var episodeStems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (label, (file, number)) in episodes.OrderBy(x => x.Value.Number.Season).ThenBy(x => x.Value.Number.Episode))
        {
            var destination = There(file, "video") is { } place && used.Add(place) ? place : Unique(Path.Combine(showPath, SeasonFolder(number.Season), $"{show} - {label}"), Path.GetExtension(file.RelativePath), used);
            episodeStems[label] = destination[..^Path.GetExtension(destination).Length];
            operations.Add(Operation(file, destination, "video"));
        }
        var unnumbered = 0;
        // Those already there first: the others never take their names.
        foreach (var (file, label) in bonus.OrderBy(x => There(x.File, "extra") is null))
        {
            if (label is null) unnumbered++;
            if (There(file, "extra") is { } place) { used.Add(place); operations.Add(Operation(file, place, "extra")); continue; }
            // « Bakemonogatari - NCOP01 » in a pack of the whole show: named after its own title, as forty « NCOP01 » would clash.
            // « NCED1 - … » names no title: its show's, never « Untitled - NCED01 » (18 files of three real downloads, 2026-12-31).
            var own = label is null ? null : System.Text.RegularExpressions.Regex.Split(ReleaseName.Show(Path.GetFileNameWithoutExtension(file.RelativePath)).Title, @"[\s\-]*\b(?:NC\s*(?:OP|ED)|Creditless|Clean|Textless)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)[0].Trim() is { Length: > 0 } words ? ReleaseName.SafeName(words) : null;
            // Two seasons have their own opening 1 each: « Jujutsu Kaisen S2 - NCOP01 », beside the first season's (Dell, 2026-12-24).
            var named = own is { Length: > 0 } && ReleaseName.Key(own) != ReleaseName.Key(show) ? own : label is not null && SeasonOfExtra(file, context) is > 1 and var season ? $"{show} S{season}" : show;
            var stem = label is null ? ReleaseName.SafeName(Path.GetFileNameWithoutExtension(file.RelativePath)) : $"{named} - {label}";
            operations.Add(Operation(file, Unique(Path.Combine(showPath, "Extras", stem), Path.GetExtension(file.RelativePath), used), "extra"));
        }
        if (unnumbered > 0) context.Notes.Add(unnumbered, "vidéo sans numéro placée dans Extras", "vidéos sans numéro placées dans Extras", "unnumbered video put in Extras", "unnumbered videos put in Extras");
        // Among the extras too, under its number: Jellyfin has no place for an episode « 7.5 » among the others.
        var halfStems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (label, file) in halves.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var destination = Unique(Path.Combine(showPath, "Extras", $"{show} - {label}"), Path.GetExtension(file.RelativePath), used);
            halfStems[label] = destination[..^Path.GetExtension(destination).Length];
            operations.Add(Operation(file, destination, "extra"));
        }
        if (halves.Count > 0) context.Notes.Add(halves.Count, "épisode « .5 » (récap, spécial) placé dans Extras", "épisodes « .5 » (récaps, spéciaux) placés dans Extras", "“.5” episode (recap, special) put in Extras", "“.5” episodes (recaps, specials) put in Extras");
        var unmatched = 0;
        foreach (var subtitle in subtitles)
        {
            var number = NumberThere(subtitle, context) ?? (FolderEpisode(subtitle) is { } folderNumber ? Following(folderNumber, context) : EpisodeOf(subtitle, context, single: false));
            // The subtitles of an episode left out go with it, never onto another one.
            if (number is not null && owned.Contains(number.Label)) continue;
            var half = number is null ? HalfOf(subtitle, context, single: false) : null;
            var stem = number is not null && episodeStems.TryGetValue(number.Label, out var match) ? match
                : half is not null && halfStems.TryGetValue(half.Label, out var halfMatch) ? halfMatch
                : episodeStems.Count == 1 && owned.Count == 0 ? episodeStems.Values.Single()
                : episodeStems.Count == 0 && halfStems.Count == 1 ? halfStems.Values.Single() : null;
            if (stem is null) { unmatched++; continue; }
            operations.Add(Operation(subtitle, Unique(stem + ReleaseName.SubtitleTags(subtitle.RelativePath), Path.GetExtension(subtitle.RelativePath), used), "subtitle"));
        }
        if (unmatched > 0) context.Notes.Add(unmatched, "sous-titre non attribué", "sous-titres non attribués", "unmatched subtitle", "unmatched subtitles");
        var cleanTitle = ReleaseName.Key(show).Length > 0 ? show : title;
        var display = episodes.Count == 1 ? $"{cleanTitle} · {episodes.Keys.Single()}" : episodes.Count > 1 ? $"{cleanTitle} · " + Count(episodes.Count, "épisode", "épisodes", "episode", "episodes")
            : halves.Count == 1 ? $"{cleanTitle} · {halves.Keys.Single()}" : cleanTitle;
        return new(kind, display, root, [showPath], operations, context.Notes);
    }

    /// <summary>
    /// A new season's folder named as the show's others are (« Saison 1 » gives « Saison 2 »), « Season 02 » otherwise:
    /// a show's seasons side by side, as the person named them.
    /// </summary>
    internal static string SeasonName(IEnumerable<string> existing, int season)
    {
        foreach (var folder in existing)
        {
            var m = System.Text.RegularExpressions.Regex.Match(folder.Trim(), @"^(?<p>Season|Saison|Staffel|Temporada|Stagione|Seizoen|Sezon|Series|S)(?<s>\s*)(?<n>\d{1,3})$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            if (!m.Success || ReleaseName.SeasonOfFolder(folder) is not > 0) continue;
            var digits = m.Groups["n"].Value.StartsWith('0') ? m.Groups["n"].Length : 1;
            return m.Groups["p"].Value + m.Groups["s"].Value + season.ToString(new string('0', digits), System.Globalization.CultureInfo.InvariantCulture);
        }
        return $"Season {season:00}";
    }

    /// <summary>The show's folder this download's episodes are already in: null for none, or several.</summary>
    private static KnownShow? HomeOf(Context context)
    {
        var videos = context.Placed.Values.Where(x => x.Role == "video").Select(x => x.Destination).ToList();
        if (videos.Count == 0) return null;
        foreach (var root in new[] { context.Libraries.Anime, context.Libraries.Series }.OfType<string>())
            if (videos.Select(x => Path.GetRelativePath(root, x).Split('\\', '/')).Select(x => x.Length >= 3 && x[0] is not ("." or "..") ? x[0] : null).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is [{ } folder]
                && Directory.Exists(Path.Combine(root, folder))) return new("", root, folder, null);
        return null;
    }

    /// <summary>
    /// The show known under <paramref name="title"/> (placed before under that name, or under one of the release's
    /// other names), else an existing folder named like one of those other names. Two releases that only share what they
    /// give in parentheses are of one show when one's title goes on from the other's (« Kimetsu no Yaiba (Demon Slayer) »,
    /// « Kimetsu no Yaiba Hashira Geiko-hen (Demon Slayer) »), never otherwise: « Dandadan (Fixed) » went to the folder of
    /// « Jujutsu Kaisen (Fixed) » (2026-12-31), as « (WKN) » and « (Weekly) » had made others do before they were on a list.
    /// </summary>
    private static KnownShow? KnownAs(Context context, string title)
    {
        var own = ReleaseName.Key(title);
        var names = ReleaseName.AlternateTitles(context.TorrentName).Select(ReleaseName.Key).Prepend(own).Where(x => x.Length > 0).Distinct().ToList();
        foreach (var key in names)
            if (context.Known.FirstOrDefault(x => x.Key == key) is { } known && (key == own || known.Said is not { } said || own.StartsWith(said, StringComparison.Ordinal) || said.StartsWith(own, StringComparison.Ordinal))) return known;
        foreach (var name in ReleaseName.AlternateTitles(context.TorrentName))
            foreach (var root in new[] { context.Libraries.Anime, context.Libraries.Series }.OfType<string>())
                if (FindFolder(root, name, null, loose: true) is { } folder) return new(ReleaseName.Key(name), root, folder, null);
        return null;
    }

    /// <summary>
    /// The show already there that these specials are of, by the start of their title: « Haikyu!! Land vs. Air » and « Haikyuu!!:
    /// Riku vs. Kuu » are Haikyu!!'s, « Shingeki no Kyojin - Lost Girls » Shingeki no Kyojin's. Only where a sign closes the
    /// show's name: « Naruto Shippuden » is another show than « Naruto ». The longest name first.
    /// </summary>
    private static KnownShow? ShowOfSpecials(Context context, string title)
    {
        foreach (var name in ReleaseName.AlternateTitles(context.TorrentName).Prepend(title))
            foreach (var end in ShowNameEnd().Matches(name).Reverse())
            {
                var show = name[..end.Index]; var key = ReleaseName.Key(show);
                if (key.Length == 0) continue;
                foreach (var root in new[] { context.Libraries.Anime, context.Libraries.Series }.OfType<string>())
                    if (FindFolder(root, show, null, loose: true) is { } folder) return new(key, root, folder, null);
                if (context.Known.FirstOrDefault(x => x.Key == key) is { } known) return known with { Season = null };
            }
        return null;
    }

    /// <summary>The libraries already have a title of this name: a film's folder, a show's, or a show placed before under it.</summary>
    internal static bool Holds(MediaLibraries libraries, IReadOnlyList<KnownShow> known, string title, int? year) =>
        libraries.Movies is { } films && (FindFolder(films, title, year) ?? FilmFolder(films, title, year)) is not null
        || FindFolder(libraries.Series, title, year, loose: true) is not null || FindFolder(libraries.Anime, title, year, loose: true) is not null
        || ReleaseName.Key(title) is { Length: > 0 } key && known.Any(x => x.Key == key);

    /// <summary>The season an extra is of: its name's, its folders' from the nearest, else the pack's.</summary>
    private static int? SeasonOfExtra(SourceFile file, Context context) => ReleaseName.Parts(file.RelativePath).Reverse()
        .Select((x, i) => (i > 0 ? ReleaseName.SeasonOfFolder(x) : null) ?? ReleaseName.Code(x)?.Season ?? ReleaseName.Season(x)).FirstOrDefault(x => x is not null) ?? context.PackSeason;

    /// <summary>
    /// Specials joined to their show by its name alone, numbered by their group (« Shingeki no Kyojin - Lost Girls - 01 »): after
    /// the ones already there when one of them has that number, never taken for it. One of them placed before: they follow it
    /// (<see cref="EpisodeOf"/>).
    /// </summary>
    private static void AfterHeldSpecials(Context context, List<SourceFile> videos, string showPath)
    {
        var theirs = videos.Where(v => !IsBonus(v)).Select(v => (File: v, Number: BareNumber(v, context))).Where(x => x.Number is not null).ToList();
        if (context.Code is not null || theirs.Count == 0 || theirs.Any(x => NumberThere(x.File, context) is not null)) return;
        var held = HeldEpisodes(showPath).Where(x => x.Key.Season == 0).ToDictionary(x => x.Key.Episode, x => x.Value);
        var (first, last) = (theirs.Min(x => x.Number!.Episode), theirs.Max(x => x.Number!.LastEpisode ?? x.Number!.Episode));
        if (!theirs.Any(x => held.ContainsKey(x.Number!.Episode))) return;
        var start = held.Keys.Max() + 1;
        context.Code = new(0, start, start + last - first);
        context.FirstNumber = first;
    }
    [System.Text.RegularExpressions.GeneratedRegex(@"\s*[:–—]\s+|\s+-\s+|(?<=[!?…])\s+")]
    private static partial System.Text.RegularExpressions.Regex ShowNameEnd();

    private static bool SameFolder(string? a, string? b) =>
        a is not null && b is not null && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>
    /// An existing folder of the library for this title (any punctuation or case), preferring the same year.
    /// <paramref name="loose"/> (a show): else the only folder named alike but for a long vowel written twice or once
    /// (« Haikyuu!! » and « Haikyu!! », ogsas 2026-11-18: season 2 apart from seasons 1, 3 and 4).
    /// </summary>
    public static string? FindFolder(string? root, string title, int? year, bool loose = false)
    {
        var key = ReleaseName.Key(title);
        if (root is null || key.Length == 0) return null;
        var candidates = ExistingFolders(root).Where(x => ReleaseName.Key(x) == key).ToList();
        if (candidates.Count == 0 && loose)
        {
            var near = ExistingFolders(root).Where(x => ReleaseName.LooseKey(x) == ReleaseName.LooseKey(title)).ToList();
            return near.Count == 1 && (year is null || ReleaseName.FolderYearOf(near[0]) is null || ReleaseName.FolderYearOf(near[0]) == year) ? near[0] : null;
        }
        if (candidates.Count == 0) return null;
        // A year one off (a show's first airing, a film's festival year: « Doctor.Who.2006 » for « Doctor Who (2005) »).
        if (year is not null) return candidates.FirstOrDefault(x => ReleaseName.FolderYearOf(x) == year) ?? candidates.FirstOrDefault(x => ReleaseName.FolderYearOf(x) is { } y && Math.Abs(y - year.Value) == 1 && !candidates.Any(c => c != x && ReleaseName.FolderYearOf(c) is { } o && Math.Abs(o - year.Value) == 1))
                ?? candidates.FirstOrDefault(x => ReleaseName.FolderYearOf(x) is null);
        if (candidates.Count == 1) return candidates[0];
        // A show without its year beside its namesakes (« Doctor Who (1963) », « Doctor Who (2005) »): the one without a year,
        // else the latest, as releases name the show airing now; never a third folder. A film is never guessed.
        return loose ? candidates.FirstOrDefault(x => ReleaseName.FolderYearOf(x) is null) ?? candidates.OrderByDescending(x => ReleaseName.FolderYearOf(x)).First() : null;
    }

    private static string MovieFolder(string root, string title, int? year, HashSet<string> elsewhere)
    {
        if (FindFolder(root, title, year) is { } folder) return folder;
        if (FilmFolder(root, title, year) is { } other) { elsewhere.Add(other); return other; }
        return ReleaseName.SafeName(year is null ? title : $"{title} ({year})");
    }

    /// <summary>
    /// The folder of the same film under another name, as the NFO Jellyfin wrote beside it says (its title, its original title,
    /// its year one off at most): « Jack et la mécanique du coeur (2013) » finds « Jack and the Cuckoo-Clock Heart (2014) »,
    /// whose movie.nfo says « Jack et la mécanique du cœur », 2014 (2026-12-05: a VF placed beside the original version).
    /// Without a year, only a single folder that fits. Null when none does, or when the library keeps no NFO.
    /// </summary>
    public static string? FilmFolder(string root, string title, int? year)
    {
        var key = Mira.Core.TorLink.ReleaseRanking.TitleKey(title);
        if (key.Length == 0) return null;
        var found = new List<string>();
        foreach (var folder in ExistingFolders(root))
        {
            if (FilmNfo(Path.Combine(root, folder)) is not { } nfo) continue;
            if (!nfo.Titles.Any(t => Mira.Core.TorLink.ReleaseRanking.TitleKey(t) == key)) continue;
            if (year is { } y && nfo.Year is { } n && Math.Abs(n - y) > 1) continue;
            found.Add(folder);
        }
        return found.Count == 1 || year is not null && found.Count > 0 ? found[0] : null;
    }

    /// <summary>The titles and the year of a film's NFO (movie.nfo, else one beside its video); null without one, or unreadable.</summary>
    internal static (List<string> Titles, int? Year)? FilmNfo(string folder)
    {
        try
        {
            var path = Path.Combine(folder, "movie.nfo");
            if (!File.Exists(path)) path = Directory.EnumerateFiles(folder, "*.nfo").FirstOrDefault() ?? "";
            return path.Length == 0 ? null : ReadNfo(path, "movie");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The year a show began, as Jellyfin wrote it in its folder (tvshow.nfo); null without one.</summary>
    private static int? ShowYear(string folder) => ReadNfo(Path.Combine(folder, "tvshow.nfo"), "tvshow")?.Year;

    private static (List<string> Titles, int? Year)? ReadNfo(string path, string root)
    {
        try
        {
            if (new FileInfo(path) is not { Exists: true, Length: <= 1_000_000 }) return null;
            var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true };
            using var reader = System.Xml.XmlReader.Create(path, settings);
            if (reader.MoveToContent() != System.Xml.XmlNodeType.Element || reader.Name != root) return null;
            var titles = new List<string>(); int? year = null; var depth = reader.Depth;
            reader.Read();
            // ReadElementContentAsString moves past its element itself: the next one is never skipped.
            while (!reader.EOF)
            {
                if (reader.NodeType != System.Xml.XmlNodeType.Element || reader.Depth != depth + 1 || reader.Name is not ("title" or "originaltitle" or "year" or "premiered")) { reader.Read(); continue; }
                var name = reader.Name; var text = reader.ReadElementContentAsString().Trim();
                if (name is "title" or "originaltitle") { if (text.Length > 0) titles.Add(text); }
                else if (text.Length >= 4 && int.TryParse(text[..4], out var y) && y > 1800) year ??= y;
            }
            return titles.Count == 0 ? null : (titles, year);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException) { return null; }
    }

    private static List<string> ExistingFolders(string path)
    {
        try { return Directory.Exists(path) ? Directory.EnumerateDirectories(path).Select(Path.GetFileName).OfType<string>().ToList() : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>A destination not already claimed by this plan: "Name.en.srt", then "Name.en.2.srt".</summary>
    private static string Unique(string stem, string extension, UsedNames used)
    {
        var name = stem + extension.ToLowerInvariant(); var candidate = name;
        for (var i = used.Next.GetValueOrDefault(name, 2); !used.Add(candidate); used.Next[name] = i) candidate = $"{stem}.{i++}{extension.ToLowerInvariant()}";
        return candidate;
    }

    /// <summary>The names given in a plan, and where to go on from for each asked again: thousands of subtitles of one video all want its name.</summary>
    private sealed class UsedNames() : HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        public Dictionary<string, int> Next { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static ImportOperation Operation(SourceFile file, string destination, string role) => new(file.Path, destination, role, file.RelativePath);
    private static ImportPlan Ignore(string reason, MediaKind kind = MediaKind.Movie) => new(kind, "", null, [], [], [], Ignored: reason);

    private static string AlreadyOwned => L("Déjà dans ta bibliothèque : Mira n’ajoute jamais une deuxième version d’un titre, ces fichiers restent dans tes téléchargements. Pour changer de fichier : « Chercher une meilleure version ».",
        "Already in your library: Mira never adds a second version of a title, these files stay in your downloads. To change its file: “Find a better version”.");

    /// <summary>« S01E06-E07 » left out for the episode 6 already there: what it would have brought, still missing (B7-10).</summary>
    private static string HalfOwned(List<(string Label, List<string> Missing)> files)
    {
        static string Some(IReadOnlyCollection<string> labels) => string.Join(", ", labels.Take(3)) + (labels.Count > 3 ? "…" : "");
        var (names, missing) = (Some([.. files.Select(x => x.Label).Order(StringComparer.Ordinal)]), Some([.. files.SelectMany(x => x.Missing).Order(StringComparer.Ordinal)]));
        return L($"{names} laissé dans tes téléchargements : une partie est déjà dans ta bibliothèque, et Mira n’ajoute jamais une deuxième version d’un épisode. Il te manque encore {missing}.",
            $"{names} left in your downloads: part of it is already in your library, and Mira never adds a second version of an episode. You’re still missing {missing}.");
    }

    private static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>
    /// The episodes a show's folder holds, by season and number (each of a double episode), with their files: videos at its
    /// top and in its season folders, numbered « S01E05 » or « 1x05 », or by a number alone in a season's folder (« 05 - Title »).
    /// </summary>
    private static Dictionary<(int Season, int Episode), List<string>> HeldEpisodes(string showPath)
    {
        var held = new Dictionary<(int, int), List<string>>();
        try
        {
            if (!Directory.Exists(showPath)) return held;
            var show = ReleaseName.Show(Path.GetFileName(showPath)).Title;
            var folders = Directory.EnumerateDirectories(showPath).Where(x => ReleaseName.SeasonOfFolder(Path.GetFileName(x)) is not null || ReleaseName.InSpecialsFolder(Path.GetFileName(x) + "/x")).Prepend(showPath);
            foreach (var file in folders.SelectMany(x => Directory.EnumerateFiles(x)).Where(x => ReleaseName.IsVideo(x) && !ReleaseName.IsSample(Path.GetFileName(x))))
            {
                // In a season's folder, a number alone is that season's (« Season 01/[SubsPlease] Frieren - 05 »).
                var folder = Path.GetFileName(Path.GetDirectoryName(file)) ?? "";
                var folderSeason = ReleaseName.InSpecialsFolder(folder + "/x") ? 0 : SamePath(Path.GetDirectoryName(file)!, showPath) ? null : ReleaseName.SeasonOfFolder(folder);
                if ((folderSeason is null ? ReleaseName.Episode(Path.GetFileName(file), allowAbsolute: false) : ReleaseName.EpisodeAlone(Path.GetFileName(file), show)) is not { } number || number.Absolute && folderSeason is null) continue;
                var season = folderSeason == 0 ? 0 : number.Absolute ? folderSeason!.Value : number.Season;
                for (var e = number.Episode; e <= (number.LastEpisode ?? number.Episode); e++)
                {
                    if (!held.TryGetValue((season, e), out var paths)) held[(season, e)] = paths = [];
                    paths.Add(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return held;
    }

    /// <summary>
    /// A film's folder already holds a feature in another file than <paramref name="ours"/> (the names Mira gives this
    /// download's videos): a video at its top, not a sample nor a trailer, at least a tenth as large as a feature (50 MB).
    /// </summary>
    private static bool HeldFeature(string folder, IEnumerable<string> ours)
    {
        try
        {
            if (!Directory.Exists(folder)) return false;
            var mine = ours.ToList();
            return Directory.EnumerateFiles(folder).Any(x => ReleaseName.IsVideo(x) && !mine.Any(o => SamePath(o, x)) && !ReleaseName.IsSample(Path.GetFileName(x))
                && !Path.GetFileNameWithoutExtension(x).EndsWith("trailer", StringComparison.OrdinalIgnoreCase) && new FileInfo(x).Length >= 50_000_000);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
    private static ImportPlan Blocked(MediaKind kind, string problem) => new(kind, "", null, [], [], [], Problem: problem);
}
