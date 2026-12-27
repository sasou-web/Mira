using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Mira.Core.TorLink;
using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>One title of the rescue catalog: a film or an episode, what finds it again, where it was, and how it came.</summary>
public sealed record RescueTitle
{
    /// <summary>« movie » or « episode ».</summary>
    public string Kind { get; init; } = "movie";
    public string Name { get; init; } = "";
    public string? Series { get; init; }
    public int? Season { get; init; }
    public int? Episode { get; init; }
    public int? Year { get; init; }
    public string? Tmdb { get; init; }
    public string? Tvdb { get; init; }
    public string? Imdb { get; init; }
    /// <summary>The series' own ids, for an episode.</summary>
    public string? SeriesTmdb { get; init; }
    public string? SeriesTvdb { get; init; }
    public string Path { get; init; } = "";
    public long? Size { get; init; }
    /// <summary>« 4K · HDR10 », as the title page says it (<see cref="MediaQuality.Label(MediaSource?)"/>).</summary>
    public string? Quality { get; init; }
    /// <summary>The download it came from, when Mira placed it: its release name, info hash and source (« qbittorrent », a TorLink site).</summary>
    public string? Release { get; init; }
    public string? Hash { get; init; }
    public string? Source { get; init; }
    /// <summary>Watched, and a favorite, for the account that wrote the catalog (Jellyfin's administrator on its PC).</summary>
    public bool Watched { get; init; }
    public bool Favorite { get; init; }
}

/// <summary>A row of « To bring back »: a film, or a series' season (<see cref="RescueCatalog.Rows"/>).</summary>
public sealed record RescueRow(string Name, string Detail, string Query, int Count, long Size);

/// <summary>A drive the catalog's titles were on: its name as Windows shows it (« Seagate Expansion 4 TB ») and its size.</summary>
public sealed record RescueDrive(string Root, string Label, long Size);

/// <summary>The catalog as written: when, from which server, every title.</summary>
public sealed record RescueCatalogFile
{
    public int Version { get; init; } = 1;
    public DateTimeOffset Saved { get; init; }
    public string Server { get; init; } = "";
    public List<RescueTitle> Titles { get; init; } = [];
    public List<RescueDrive> Drives { get; init; } = [];

    /// <summary>A drive's name for the guide: « Seagate (E:) » with its label, else its letter or folder.</summary>
    public string DriveName(string root) => Drives.FirstOrDefault(x => string.Equals(x.Root, root, StringComparison.OrdinalIgnoreCase)) is { Label.Length: > 0 } drive
        ? $"{drive.Label} ({root.TrimEnd('\\')})" : root.TrimEnd('\\');
}

/// <summary>
/// What Mira brings back after a drive died (<see cref="RescueCatalog.Lost"/>, then « It's gone »): the drive, since when,
/// where its titles go now, and the titles still missing; written in Mira's data until every title is back.
/// </summary>
public sealed record RescueList
{
    public int Version { get; init; } = 1;
    public string Drive { get; init; } = "";
    public string Label { get; init; } = "";
    public DateTimeOffset Started { get; init; }
    public string Destination { get; init; } = "";
    public int Total { get; init; }
    public RescueCatalog.Order Order { get; init; }
    public List<RescueTitle> Titles { get; init; } = [];
}

/// <summary>
/// The rescue catalog (idea 7 of 2026-11-18, mock-up C chosen on 2026-12-04, /mnt/project-files/idees-2026-12/): the list
/// of every film and episode the library holds, with what finds each again (TMDb, TheTVDB and IMDb ids, year, quality)
/// and, for what Mira placed itself, the download it came from. Mira for Windows writes it once a day on Jellyfin's PC,
/// in its own data (never on a media drive) and beside each copy of Jellyfin's backups. When a drive dies, it says what
/// was on it (<see cref="Lost"/>), which Mira can then put back in the download queue. Nothing leaves the PC.
/// </summary>
public static class RescueCatalog
{
    public const string FileName = "mira-rescue-catalog.json";
    /// <summary>Written again once its day is over.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromDays(1);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// The catalog of <paramref name="items"/> (films and episodes with Path, ProviderIds, MediaSources), the series' ids
    /// from <paramref name="series"/>, the downloads from <paramref name="imports"/> (a placed file's destination is the
    /// title's path). Titles without a file (virtual episodes) are left out; sorted by path. <paramref name="volume"/> tells
    /// the drive of a folder (a drive mounted in a folder included: its folder is its root); null leaves the drives out.
    /// </summary>
    public static RescueCatalogFile Build(string server, DateTimeOffset now, IEnumerable<MediaItem> items, IEnumerable<MediaItem> series, IEnumerable<TorLinkImportEntry> imports,
        Func<string, RescueDrive?>? volume = null)
    {
        var seriesIds = series.Where(x => x.Id.Length > 0).GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First().ProviderIds);
        var placed = new Dictionary<string, TorLinkImportEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in imports.OrderBy(x => x.CompletedAt))
            foreach (var file in entry.Files)
                if (file.Destination.Length > 0) placed[Normalized(file.Destination)] = entry;
        var titles = new List<RescueTitle>();
        foreach (var item in items)
        {
            if (item.Type is not ("Movie" or "Episode") || item.LocationType == "Virtual") continue;
            var source = item.OwnSource;
            var path = source?.Path is { Length: > 0 } own ? own : item.Path;
            if (string.IsNullOrEmpty(path)) continue;
            var episode = item.Type == "Episode";
            var parent = episode && item.SeriesId is { } id ? seriesIds.GetValueOrDefault(id) : null;
            placed.TryGetValue(Normalized(path), out var download);
            titles.Add(new RescueTitle
            {
                Kind = episode ? "episode" : "movie",
                Name = item.Name,
                Series = episode ? item.SeriesName : null,
                Season = episode ? item.ParentIndexNumber : null,
                Episode = episode ? item.IndexNumber : null,
                Year = item.ProductionYear,
                Tmdb = Id(item.ProviderIds, "Tmdb"),
                Tvdb = Id(item.ProviderIds, "Tvdb"),
                Imdb = Id(item.ProviderIds, "Imdb"),
                SeriesTmdb = Id(parent, "Tmdb"),
                SeriesTvdb = Id(parent, "Tvdb"),
                Path = path,
                Size = source?.Size,
                Quality = MediaQuality.Label(source)?.Replace("  ·  ", " · ", StringComparison.Ordinal),
                Release = download?.Name is { Length: > 0 } name ? name : null,
                Hash = download is not null && Regex.IsMatch(download.Id, "^[0-9a-fA-F]{40}$") ? download.Id.ToLowerInvariant() : null,
                Source = download?.Source,
                Watched = item.UserData.Played,
                Favorite = item.UserData.IsFavorite,
            });
        }
        titles.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
        var drives = new List<RescueDrive>();
        if (volume is not null)
            foreach (var folder in titles.Select(x => x.Path[..Math.Max(0, x.Path.LastIndexOfAny(['\\', '/']))]).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                if (volume(folder) is { } found && !drives.Any(x => string.Equals(x.Root, found.Root, StringComparison.OrdinalIgnoreCase)))
                    drives.Add(found with { Root = found.Root.TrimEnd('\\', '/') + "\\" });
        return new RescueCatalogFile { Saved = now, Server = server, Titles = titles, Drives = drives };
    }

    /// <summary>
    /// <paramref name="now"/>, just read from Jellyfin, with what <paramref name="before"/> knew of the drives that don't
    /// answer (<paramref name="absent"/>): only that goes on saying what they held, while the other drives' titles follow
    /// Jellyfin. Those of a drive said <paramref name="gone"/>, which Jellyfin still lists, are left out.
    /// </summary>
    public static RescueCatalogFile Kept(RescueCatalogFile before, RescueCatalogFile now, IEnumerable<string> absent, IEnumerable<string> gone)
    {
        var silent = absent.ToList(); var left = silent.Concat(gone).ToList();
        if (left.Count == 0) return now;
        bool On(RescueTitle title, List<string> roots) => roots.Any(x => Under(title.Path, x));
        var titles = now.Titles.Where(x => !On(x, left)).Concat(before.Titles.Where(x => On(x, silent))).OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var known = before.Drives.Where(x => silent.Contains(x.Root, StringComparer.OrdinalIgnoreCase)).ToList();
        return now with { Titles = titles, Drives = [.. now.Drives.Where(x => !known.Any(k => string.Equals(k.Root, x.Root, StringComparison.OrdinalIgnoreCase))), .. known] };
    }

    public static string Write(RescueCatalogFile catalog) => JsonSerializer.Serialize(catalog, Json);

    /// <summary>The catalog read back; null when unreadable or of a newer version.</summary>
    public static RescueCatalogFile? Read(string text)
    {
        try { return JsonSerializer.Deserialize<RescueCatalogFile>(text, Json) is { Version: 1 } catalog ? catalog : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// The drive a path is on, as Windows names it: « E:\ », « \\NAS\share\ »; empty for another kind of path. A library
    /// in a folder where a drive is mounted is the folder's drive here: Mira also checks the folder itself.
    /// </summary>
    public static string Drive(string path)
    {
        var unc = Regex.Match(path, @"^[\\/]{2}([^\\/]+)[\\/]+([^\\/]+)");
        if (unc.Success) return $@"\\{unc.Groups[1].Value}\{unc.Groups[2].Value}\";
        return Regex.IsMatch(path, @"^[A-Za-z]:([\\/]|$)") ? char.ToUpperInvariant(path[0]) + @":\" : "";
    }

    /// <summary>
    /// What was on each drive that no longer answers (<paramref name="reachable"/> false), largest first: the titles
    /// catalogued there and their size.
    /// </summary>
    public static List<(string Drive, List<RescueTitle> Titles, long Size)> Lost(RescueCatalogFile catalog, Func<string, bool> reachable) =>
        catalog.Titles.GroupBy(x => RootOf(catalog, x.Path), StringComparer.OrdinalIgnoreCase)
            .Where(x => x.Key.Length > 0 && !reachable(x.Key))
            .Select(x => (x.Key, x.ToList(), x.Sum(t => t.Size ?? 0)))
            .OrderByDescending(x => x.Item2.Count).ToList();

    /// <summary>The drive <paramref name="path"/> was on: the deepest of the catalog's drives holding it (a drive mounted in a folder), else its letter or share.</summary>
    public static string RootOf(RescueCatalogFile catalog, string path) =>
        catalog.Drives.Where(x => Under(path, x.Root)).MaxBy(x => x.Root.Length)?.Root ?? Drive(path);

    private static bool Under(string path, string root)
    {
        var folder = Normalized(root);
        var full = Normalized(path);
        return folder.Length > 0 && full.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (full.Length == folder.Length || full[folder.Length] == '\\' || folder.EndsWith(':'));
    }

    /// <summary>« 1 248 titres »: the half sentence of the Backup row.</summary>
    public static string Summary(RescueCatalogFile catalog)
    {
        int movies = catalog.Titles.Count(x => x.Kind == "movie"), episodes = catalog.Titles.Count - movies;
        var parts = new[] { movies > 0 ? Count(movies, "film", "films", "movie", "movies") : null, episodes > 0 ? Count(episodes, "épisode", "épisodes", "episode", "episodes") : null }.OfType<string>().ToList();
        return parts.Count == 0 ? L("Catalogue de secours : rien à y mettre pour l’instant.", "Rescue catalog: nothing to put in it yet.")
            : L($"Avec le catalogue de secours de tes {string.Join(" et ", parts)} : si un disque meurt, Mira sait ce qu’il contenait.", $"With the rescue catalog of your {string.Join(" and ", parts)}: if a drive dies, Mira knows what was on it.");
    }

    /// <summary>
    /// Whether <paramref name="lost"/> is in the library again (<paramref name="now"/>, a newer catalog), on another path:
    /// a film by its TMDb or IMDb id, else its name and year; an episode by its series' id, season and number, else its
    /// series' name. A title still on <paramref name="dead"/> (Jellyfin lists it until its next scan) is not back.
    /// </summary>
    public static bool Back(RescueTitle lost, RescueCatalogFile now, Func<string, bool> reachable, string? dead = null)
    {
        bool Same(string? a, string? b) => a is { Length: > 0 } && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        return now.Titles.Any(x => x.Kind == lost.Kind && reachable(RootOf(now, x.Path)) && (dead is null || !Under(x.Path, dead)) && (lost.Kind == "movie"
            ? Same(lost.Tmdb, x.Tmdb) || Same(lost.Imdb, x.Imdb) || lost.Tmdb is null && lost.Imdb is null && Same(lost.Name, x.Name) && lost.Year == x.Year
            : lost.Season == x.Season && lost.Episode == x.Episode && (Same(lost.SeriesTvdb, x.SeriesTvdb) || Same(lost.SeriesTmdb, x.SeriesTmdb) || Same(lost.Series, x.Series))));
    }

    /// <summary>The titles of <paramref name="list"/> still missing from <paramref name="now"/>.</summary>
    public static List<RescueTitle> Remaining(RescueList list, RescueCatalogFile now, Func<string, bool> reachable) =>
        list.Titles.Where(x => !Back(x, now, reachable, list.Drive)).ToList();

    public enum Order { Unwatched, Favorites, Name }

    /// <summary>The titles in the order chosen: not watched yet (or favorites) first, then by name, a series' episodes together in order.</summary>
    public static List<RescueTitle> Sorted(IEnumerable<RescueTitle> titles, Order order) => titles
        .OrderBy(x => order switch { Order.Unwatched => x.Watched ? 1 : 0, Order.Favorites => x.Favorite ? 0 : 1, _ => 0 })
        .ThenBy(x => x.Series ?? x.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Season ?? 0).ThenBy(x => x.Episode ?? 0).ToList();

    /// <summary>How many of <paramref name="titles"/>, in their order, fit in <paramref name="free"/> bytes (a title of unknown size counts for nothing).</summary>
    public static int Fitting(IReadOnlyList<RescueTitle> titles, long free)
    {
        long used = 0; var count = 0;
        foreach (var title in titles) { used += title.Size ?? 0; if (used > free) break; count++; }
        return count;
    }

    /// <summary>A library folder that was on <paramref name="dead"/>, moved to <paramref name="destination"/> under the same path: « E:\Movies 4K » → « D:\Movies 4K »; another folder as it is.</summary>
    public static string Moved(string location, string dead, string destination)
    {
        if (!Under(location, dead)) return location;
        var rest = Normalized(location)[Normalized(dead).Length..].TrimStart('\\');
        return rest.Length == 0 ? destination : destination.TrimEnd('\\') + "\\" + rest;
    }

    /// <summary>
    /// The rows of « To bring back »: a film alone, a series' season together (« Arcane · Season 1 · 9 episodes »), in the
    /// order of <paramref name="titles"/>, each with what to search for (« Dune 2021 », « Arcane S01 »).
    /// </summary>
    public static List<RescueRow> Rows(IEnumerable<RescueTitle> titles)
    {
        var rows = new List<RescueRow>(); var seasons = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var title in titles)
        {
            if (title.Kind != "episode" || title.Series is not { Length: > 0 } series)
            {
                var detail = string.Join(" · ", new[] { title.Year?.ToString(Culture), title.Quality, title.Size is > 0 and var size ? OfflineCopies.SizeText(size) : null }.OfType<string>());
                rows.Add(new(title.Name, detail, title.Year is { } year ? $"{title.Name} {year}" : title.Name, 1, title.Size ?? 0));
                continue;
            }
            var key = series + "\n" + title.Season;
            if (seasons.TryGetValue(key, out var at)) { var row = rows[at]; rows[at] = row with { Count = row.Count + 1, Size = row.Size + (title.Size ?? 0) }; continue; }
            seasons[key] = rows.Count;
            rows.Add(new(series, title.Season is { } season ? L($"Saison {season}", $"Season {season}") : "", title.Season is { } number ? $"{series} S{number:00}" : series, 1, title.Size ?? 0));
        }
        foreach (var at in seasons.Values)
            rows[at] = rows[at] with { Detail = string.Join(" · ", new[] { rows[at].Detail, Count(rows[at].Count, "épisode", "épisodes", "episode", "episodes"), rows[at].Size > 0 ? OfflineCopies.SizeText(rows[at].Size) : "" }.Where(x => x.Length > 0)) };
        return rows;
    }

    private static readonly JsonSerializerOptions ListJson = new(JsonSerializerDefaults.Web) { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    public static string WriteList(RescueList list) => JsonSerializer.Serialize(list, ListJson);
    public static RescueList? ReadList(string text)
    {
        try { return JsonSerializer.Deserialize<RescueList>(text, ListJson) is { Version: 1 } list ? list : null; }
        catch (JsonException) { return null; }
    }

    private static string? Id(Dictionary<string, string>? ids, string name) =>
        ids?.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } value ? value : null;

    private static string Normalized(string path) => path.Replace('/', '\\').TrimEnd('\\');
}
