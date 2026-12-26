using System.Collections.Concurrent;
using System.Text.Json;
using Mira.Core.AnimeLists;

namespace Mira.Jellyfin;

/// <summary>
/// The library as one account sees it, for « My list »: which of its anime are there, and what plays next. Asked of
/// Jellyfin's own API with that person's session (<paramref name="ask"/>), so that a library closed to them stays closed.
/// </summary>
public sealed class AnimeLibrary(AnimeStore store, AnimeMap? map, Func<string, CancellationToken, Task<JsonElement?>> ask)
{
    /// <summary>Where an anime is in the library: a film, or a season and what its first episode is there.</summary>
    private sealed record Spot(AnimeWork Work, int? Season, Func<int, int?> Episode);

    private readonly List<AnimeWork> _series = [], _films = [];
    private ILookup<int, AnimeWork> _byTvdb = Array.Empty<AnimeWork>().ToLookup(_ => 0), _byTmdb = Array.Empty<AnimeWork>().ToLookup(_ => 0), _filmByTmdb = Array.Empty<AnimeWork>().ToLookup(_ => 0), _filmByAniList = Array.Empty<AnimeWork>().ToLookup(_ => 0);
    private ILookup<string, AnimeWork> _filmByImdb = Array.Empty<AnimeWork>().ToLookup(_ => "");
    /// <summary>The episodes with a file, by season: their number and their id.</summary>
    private readonly ConcurrentDictionary<(string Series, int Season), IReadOnlyDictionary<int, string>> _episodes = new();

    /// <summary>The series and films, without pictures nor what was watched: one answer, a few hundred bytes a title.</summary>
    public async Task ReadAsync(string user, CancellationToken ct)
    {
        const int page = 500;
        for (var start = 0; ; start += page)
        {
            var answer = await ask($"Items?userId={user}&recursive=true&includeItemTypes=Movie,Series&fields=ProviderIds,Genres,Tags&enableImages=false&enableUserData=false&enableTotalRecordCount=false&collapseBoxSetItems=false&sortBy=SortName,DateCreated&startIndex={start}&limit={page}", ct).ConfigureAwait(false);
            var count = 0;
            if (answer is { ValueKind: JsonValueKind.Object } a && a.TryGetProperty("Items", out var items))
                foreach (var item in items.EnumerateArray())
                {
                    count++;
                    if (Work(item) is { } work) (Is(item, "Series") ? _series : _films).Add(work);
                }
            if (count < page) break;
        }
        _byTvdb = _series.Where(x => x.Tvdb is not null).ToLookup(x => x.Tvdb!.Value);
        _byTmdb = _series.Where(x => x.Tmdb is not null).ToLookup(x => x.Tmdb!.Value);
        _filmByTmdb = _films.Where(x => x.Tmdb is not null).ToLookup(x => x.Tmdb!.Value);
        _filmByImdb = _films.Where(x => x.Imdb is not null).ToLookup(x => x.Imdb!);
        _filmByAniList = _films.Where(x => x.AniList is not null).ToLookup(x => x.AniList!.Value);
    }

    public static bool Is(JsonElement item, string type) => Text(item, "Type") == type;
    private static string? Text(JsonElement item, string name) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static int? Int(JsonElement item, string name) => item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    /// <summary>A series or a film as Jellyfin's API gives it.</summary>
    public static AnimeWork? Work(JsonElement item)
    {
        if (Text(item, "Id") is not { Length: > 0 } id) return null;
        var ids = item.TryGetProperty("ProviderIds", out var p) && p.ValueKind == JsonValueKind.Object
            ? p.EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.String).GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().Value.GetString(), StringComparer.OrdinalIgnoreCase) : [];
        IEnumerable<string> Words(string name) => item.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!) : [];
        return AnimeWork.Of(id.Replace("-", "", StringComparison.Ordinal), Text(item, "Name"), key => ids.GetValueOrDefault(key), Text(item, "DisplayOrder"), Words("Genres").Concat(Words("Tags")));
    }

    /// <summary>Every place of the library this anime may be: linked by hand first, then by the table.</summary>
    private IEnumerable<Spot> Spots(string site, int anime, int? episodes = null)
    {
        foreach (var (key, chosen) in store.Links(site, anime))
            foreach (var x in Keyed(key))
            {
                var from = AnimeKey.Season(key) is { } linked ? store.From(key, chosen, AnimeSeen.OfSeries(x, linked, 1, map).Sources, map) : 1;
                // As a tick is (AnimeKeeper.Placed): an anime over before that is this season alone.
                if (episodes is > 0 && from > episodes) from = 1;
                yield return new(x, AnimeKey.Season(key), place => place >= from && (chosen.Count <= 0 || place < from + chosen.Count) ? place - from + 1 : null);
            }
        if (site == AnimeSites.AniList) foreach (var film in _filmByAniList[anime]) yield return new(film, null, _ => 1);
        if (map is null) yield break;
        foreach (var source in map.Sources(site, anime))
        {
            if (AnimeMap.Split(source) is not var (kind, id, season)) continue;
            if (kind == "imdb_movie") { foreach (var film in _filmByImdb[id]) if (!Otherwise(AnimeKey.Film(film.Tmdb, film.Id), site, anime)) yield return new(film, null, _ => 1); continue; }
            if (!int.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)) continue;
            if (kind == "tmdb_movie") { foreach (var film in _filmByTmdb[number]) if (!Otherwise(AnimeKey.Film(film.Tmdb, film.Id), site, anime)) yield return new(film, null, _ => 1); continue; }
            if (season is not { } n) continue;
            foreach (var series in (kind == "tvdb_show" ? _byTvdb : _byTmdb)[number])
                if (AnimeKey.Aired(series.Order) && !Otherwise(AnimeKey.Of(series.Tvdb, series.Tmdb, series.Id, series.Order, n), site, anime)) yield return new(series, n, place => map.Back(site, source, anime, place));
        }
    }

    /// <summary>Whether someone said this season is something else: the table no longer speaks for it.</summary>
    private bool Otherwise(string key, string site, int anime) => store.Link(key) is { } chosen && (chosen.None || chosen.Of(site) != anime);

    private IEnumerable<AnimeWork> Keyed(string key)
    {
        if (AnimeKey.Season(key) is not { } season) return _films.Where(x => AnimeKey.Film(x.Tmdb, x.Id) == key);
        return _series.Where(x => AnimeKey.Of(x.Tvdb, x.Tmdb, x.Id, x.Order, season) == key);
    }

    /// <summary>Reads the seasons these anime are in, a few at a time: what <see cref="Place"/> then answers from.</summary>
    public async Task SeasonsAsync(string user, string site, IEnumerable<int> anime, CancellationToken ct)
    {
        var wanted = anime.Distinct().SelectMany(x => Spots(site, x)).Where(x => x.Season is not null).Select(x => (x.Work, Season: x.Season!.Value)).DistinctBy(x => (x.Work.Id, x.Season)).Where(x => !_episodes.ContainsKey((x.Work.Id, x.Season))).ToList();
        await Parallel.ForEachAsync(wanted, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (x, token) =>
            // A season linked by hand may have got episodes since.
            store.Counted(AnimeKey.Of(x.Work.Tvdb, x.Work.Tmdb, x.Work.Id, x.Work.Order, x.Season), await CountAsync(user, x.Work.Id, x.Season, token).ConfigureAwait(false))).ConfigureAwait(false);
    }

    private async Task<IReadOnlyDictionary<int, string>> EpisodesAsync(string user, string series, int season, CancellationToken ct)
    {
        if (_episodes.TryGetValue((series, season), out var known)) return known;
        var found = new Dictionary<int, string>();
        if (await ask($"Shows/{series}/Episodes?userId={user}&season={season}&enableImages=false&enableUserData=false", ct).ConfigureAwait(false) is { ValueKind: JsonValueKind.Object } answer && answer.TryGetProperty("Items", out var items))
            foreach (var item in items.EnumerateArray())
            {
                // Specials shown among a season's episodes are of season 0; one without a file does not play.
                if (Int(item, "ParentIndexNumber") != season || Int(item, "IndexNumber") is not { } first || Text(item, "LocationType") == "Virtual" || Text(item, "Id") is not { } id) continue;
                for (var n = first; n <= Math.Min(Int(item, "IndexNumberEnd") ?? first, first + 50); n++) found.TryAdd(n, id);
            }
        return _episodes[(series, season)] = found;
    }

    /// <summary>How many episodes a season has here, by its last number: what a next season linked to the same anime starts after.</summary>
    public async Task<int> CountAsync(string user, string series, int season, CancellationToken ct) => (await EpisodesAsync(user, series, season, ct).ConfigureAwait(false)).Keys.DefaultIfEmpty(0).Max();

    /// <summary>An anime of the list placed in the library, or where to look for it outside (<see cref="SeasonsAsync"/> first).</summary>
    public AnimeCard Place(AnimeTitle title, AnimeEntry? entry)
    {
        var next = (entry?.Status == AnimeStatus.Completed ? 0 : entry?.Progress ?? 0) + 1;
        AnimeCard? here = null;
        foreach (var spot in Spots(title.Site, title.Id, title.Episodes))
        {
            if (spot.Season is not { } season)
            {
                // A film: seen, it is not to watch again.
                return new(title, entry, spot.Work.Id, next == 1 || title.Episodes is > 1 ? spot.Work.Id : null);
            }
            if (!_episodes.TryGetValue((spot.Work.Id, season), out var episodes) || episodes.Count == 0) continue;
            if (spot.Episode(next) is { } episode && episodes.TryGetValue(episode, out var id)) return new(title, entry, spot.Work.Id, id, season, episode);
            here ??= new(title, entry, spot.Work.Id, null, season);
        }
        if (here is not null) return here;
        foreach (var source in map?.Sources(title.Site, title.Id) ?? [])
            if (AnimeMap.Split(source) is var (kind, id, season) && kind is "tmdb_movie" or "tmdb_show" && int.TryParse(id, out var tmdb)) return new(title, entry, Tmdb: tmdb, TmdbShow: kind == "tmdb_show", TmdbSeason: season);
        return new(title, entry);
    }

    /// <summary>« My list »: the list kept, arranged with what this library has.</summary>
    public async Task<AnimePage> PageAsync(string user, string site, string name, string? format, AnimeKeeper.KeptList kept, List<AnimeListed> list, ISet<int> aside, AnimeProblem problem, CancellationToken ct)
    {
        await ReadAsync(user, ct).ConfigureAwait(false);
        // First without the library, only to know which titles the page may show: their seasons are then read, no others.
        var shown = MyList.Arrange(site, name, format, list, x => new(x.Title, x.Entry), aside, null, problem);
        await SeasonsAsync(user, site, list.Where(x => x.Entry.Status is AnimeStatus.Watching or AnimeStatus.Planning).Select(x => x.Title.Id).Concat(shown.Next.Concat(shown.Finished).Select(x => x.Title.Id)), ct).ConfigureAwait(false);
        return MyList.Arrange(site, name, format, list, x => Place(x.Title, x.Entry), aside, kept.Synced, problem, x => Place(x, null));
    }
}
