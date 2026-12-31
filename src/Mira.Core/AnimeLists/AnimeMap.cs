using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Mira.Core.AnimeLists;

/// <summary>An episode of an anime as a site numbers it.</summary>
public readonly record struct AnimeEpisode(int Anime, int Episode);

/// <summary>
/// Which anime of AniList and MyAnimeList a season of Jellyfin is, episode by episode: Jellyfin has seasons, both sites a
/// page for each season, film or OVA (« Attack on Titan » season 4 is four of them on AniList). The table is
/// anibridge-mappings (MIT, made again every day), read by the extension and kept smaller (<see cref="Reduce"/>): only what
/// TheTVDB, TMDB and IMDb number. Checked against a real library on 2026-12-22: 34 seasons of 35 in the aired order.
/// </summary>
public sealed class AnimeMap
{
    /// <summary>A stretch of episodes: from First to Last (null: and on) there, the ranges they are here.</summary>
    private sealed record Stretch(int First, int? Last, (int First, int? Last)[] To, int Ratio);
    private sealed record Link(int Anime, Stretch[] Stretches);

    private readonly Dictionary<string, List<Link>> _anilist = new(StringComparer.Ordinal), _mal = new(StringComparer.Ordinal);
    private readonly Dictionary<int, int> _toMal = [], _toAniList = [];
    private readonly Dictionary<int, List<string>> _fromAniList = [], _fromMal = [];
    private readonly HashSet<string> _shows = new(StringComparer.Ordinal);

    /// <summary>The day the table was made, as it says itself.</summary>
    public DateTimeOffset? Made { get; private set; }
    public int Count => _anilist.Count;

    public static string Tvdb(int id, int season) => $"tvdb_show:{id}:s{season}";
    public static string Tmdb(int id, int season) => $"tmdb_show:{id}:s{season}";
    public static string TmdbFilm(int id) => $"tmdb_movie:{id}";
    public static string ImdbFilm(string id) => $"imdb_movie:{id}";

    /// <summary>The table's lines worth keeping: a source and the ranges it has on each site.</summary>
    private static bool Wanted(string source) =>
        source.StartsWith("tvdb_show:", StringComparison.Ordinal) || source.StartsWith("tmdb_show:", StringComparison.Ordinal)
        || source.StartsWith("tmdb_movie:", StringComparison.Ordinal) || source.StartsWith("imdb_movie:", StringComparison.Ordinal);

    /// <summary>
    /// The table as anibridge publishes it (9 MB of JSON) made a small text, a line a link:
    /// « tvdb_show:267440:s4 TAB anilist:110277 TAB 1-16=1-16;… ». Read once, on the way in; never kept whole in memory.
    /// </summary>
    public static void Reduce(ReadOnlySpan<byte> json, TextWriter output)
    {
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
        string? source = null, target = null, range = null;
        var line = new StringBuilder();
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName when reader.CurrentDepth == 1:
                    source = reader.GetString();
                    if (source == "$meta") { reader.Read(); using var meta = JsonDocument.ParseValue(ref reader); if (meta.RootElement.TryGetProperty("generated_on", out var made)) output.Write("made\t" + made.GetString() + "\n"); source = null; }
                    else if (source is null || !(Wanted(source) || source.StartsWith("anilist:", StringComparison.Ordinal))) { reader.Read(); reader.Skip(); source = null; }
                    break;
                case JsonTokenType.PropertyName when reader.CurrentDepth == 2:
                    target = reader.GetString();
                    // From AniList, only its number on MyAnimeList; from the others, both sites.
                    var keep = target is not null && source is not null && (target.StartsWith("mal:", StringComparison.Ordinal) || (target.StartsWith("anilist:", StringComparison.Ordinal) && Wanted(source)));
                    if (!keep) { reader.Read(); reader.Skip(); target = null; }
                    else line.Clear();
                    break;
                case JsonTokenType.PropertyName:
                    range = reader.GetString();
                    break;
                case JsonTokenType.String when target is not null && range is not null:
                    if (line.Length > 0) line.Append(';');
                    line.Append(range).Append('=').Append(reader.GetString());
                    range = null;
                    break;
                case JsonTokenType.EndObject when reader.CurrentDepth == 2 && target is not null && source is not null:
                    output.Write(source + "\t" + target + "\t" + line + "\n");
                    target = null;
                    break;
            }
        }
    }

    /// <summary>The table read back from <see cref="Reduce"/>'s text; a line it cannot read is left out.</summary>
    public static AnimeMap Read(TextReader input)
    {
        var map = new AnimeMap();
        while (input.ReadLine() is { } line)
        {
            var parts = line.Split('\t');
            if (parts is ["made", var made]) { map.Made = DateTimeOffset.TryParse(made, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null; continue; }
            if (parts.Length != 3) continue;
            var colon = parts[1].IndexOf(':');
            if (colon < 0 || !Number(parts[1][(colon + 1)..], out var anime)) continue;
            var mal = parts[1].StartsWith("mal:", StringComparison.Ordinal);
            if (parts[0].StartsWith("anilist:", StringComparison.Ordinal))
            {
                if (mal && Number(parts[0]["anilist:".Length..], out var anilist)) { map._toMal.TryAdd(anilist, anime); map._toAniList.TryAdd(anime, anilist); }
                continue;
            }
            var stretches = parts[2].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(Parse).OfType<Stretch>().ToArray();
            if (stretches.Length == 0) continue;
            var table = mal ? map._mal : map._anilist;
            if (!table.TryGetValue(parts[0], out var links)) table[parts[0]] = links = [];
            links.Add(new Link(anime, stretches));
            var back = mal ? map._fromMal : map._fromAniList;
            if (!back.TryGetValue(anime, out var from)) back[anime] = from = [];
            from.Add(parts[0]);
            var season = parts[0].LastIndexOf(":s", StringComparison.Ordinal);
            if (season > 0) map._shows.Add(parts[0][..season]);
        }
        return map;
    }

    private static bool Number(string text, out int number) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0;

    private static (int First, int? Last)? Range(string text)
    {
        var dash = text.IndexOf('-');
        if (dash < 0) return Number(text, out var one) ? (one, one) : null;
        if (!Number(text[..dash], out var first)) return null;
        if (dash == text.Length - 1) return (first, null);
        return Number(text[(dash + 1)..], out var last) && last >= first ? (first, last) : null;
    }

    private static Stretch? Parse(string text)
    {
        var equal = text.IndexOf('=');
        if (equal < 0 || Range(text[..equal]) is not { } from) return null;
        var target = text[(equal + 1)..];
        var ratio = 1;
        if (target.IndexOf('|') is > 0 and var bar)
        {
            if (!int.TryParse(target[(bar + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out ratio)) ratio = 1;
            // « 1|0 »: these episodes count for none of that anime's (The End of Evangelion for Death & Rebirth): no link.
            if (ratio == 0) return null;
            target = target[..bar];
        }
        var to = target.Split(',').Select(Range).ToArray();
        return to.Length == 0 || to.Any(x => x is null) ? null : new Stretch(from.First, from.Last, to.Select(x => x!.Value).ToArray(), ratio);
    }

    /// <summary>
    /// How far into the anime <paramref name="episode"/> brings: its number there; 0 when it is only a part of one (two
    /// halves of a film: the first ticks nothing). An episode that holds several (a film made of two OVAs) brings to the last.
    /// </summary>
    private static int? Place(Stretch s, int episode)
    {
        if (episode < s.First || episode > (s.Last ?? int.MaxValue)) return null;
        var nth = episode - s.First + 1;
        int? length = s.To.Any(x => x.Last is null) ? null : s.To.Sum(x => x.Last!.Value - x.First + 1);
        // Counted by the two lengths when both are known: the table's own ratio only says the same (« 1=1-2|-2 »).
        if (length is { } there && s.Last is { } last) nth = (int)((long)nth * there / (last - s.First + 1));
        else if (s.Ratio < 0) nth *= -s.Ratio;
        else nth /= s.Ratio;
        if (nth <= 0) return 0;
        foreach (var (first, end) in s.To)
        {
            var size = end is { } e ? e - first + 1 : int.MaxValue;
            if (nth <= size) return first + nth - 1;
            nth -= size;
        }
        return null;
    }

    private Dictionary<string, List<Link>> Table(string site) => site == AnimeSites.Mal ? _mal : _anilist;

    /// <summary>Every anime of the site this episode is part of, by the table's line of one source.</summary>
    private List<AnimeEpisode> At(string site, string source, int episode)
    {
        var found = new List<AnimeEpisode>();
        if (Table(site).TryGetValue(source, out var links))
            foreach (var link in links)
                foreach (var stretch in link.Stretches)
                    if (Place(stretch, episode) is { } place) { found.Add(new(link.Anime, place)); break; }
        return found;
    }

    /// <summary>
    /// The anime this episode of Jellyfin is, when the table leaves no doubt; null otherwise. TheTVDB's numbers and
    /// TMDB's are both tried (a library may be numbered after either): one is enough, two that disagree are a doubt, as is
    /// an episode the table puts in two anime.
    /// </summary>
    public AnimeEpisode? Episode(string site, IEnumerable<string> sources, int episode)
    {
        AnimeEpisode? sure = null;
        foreach (var source in sources)
        {
            var found = At(site, source, episode);
            if (found.Count == 0) continue;
            if (found.Count > 1 || (sure is { } other && other != found[0])) return null;
            sure = found[0];
        }
        return sure;
    }

    /// <summary>A film: it is seen, the anime is (its last episode when the film gathers several).</summary>
    public AnimeEpisode? Film(string site, IEnumerable<string> sources) => Episode(site, sources, 1);

    /// <summary>Whether the table knows this series, whatever the season: it is an anime.</summary>
    public bool Knows(int? tvdb, int? tmdb) =>
        (tvdb is { } a && _shows.Contains($"tvdb_show:{a}")) || (tmdb is { } b && _shows.Contains($"tmdb_show:{b}"));

    /// <summary>The same anime on the other site; null when the table does not say.</summary>
    public int? Other(string site, int anime) => (site == AnimeSites.Mal ? _toAniList : _toMal).TryGetValue(anime, out var id) ? id : null;

    /// <summary>Where an anime is on TheTVDB, TMDB and IMDb (« tvdb_show:424536:s1 »): what finds it in the library, or on TMDB.</summary>
    public IReadOnlyList<string> Sources(string site, int anime) => (site == AnimeSites.Mal ? _fromMal : _fromAniList).TryGetValue(anime, out var list) ? list : [];

    /// <summary>The episode of a source that brings to <paramref name="place"/> in the anime, null when there is none within 2 000.</summary>
    public int? Back(string site, string source, int anime, int place)
    {
        if (!Table(site).TryGetValue(source, out var links)) return null;
        foreach (var stretch in links.Where(x => x.Anime == anime).SelectMany(x => x.Stretches))
        {
            var last = Math.Min(stretch.Last ?? int.MaxValue, stretch.First + 2000);
            for (var episode = stretch.First; episode <= last; episode++) if (Place(stretch, episode) is { } at && at >= place) return episode;
        }
        return null;
    }

    /// <summary>A source read back: « tvdb_show:424536:s1 » → (« tvdb_show », « 424536 », 1).</summary>
    public static (string Kind, string Id, int? Season)? Split(string source)
    {
        var parts = source.Split(':');
        return parts.Length switch
        {
            2 => (parts[0], parts[1], null),
            3 when parts[2].StartsWith('s') && int.TryParse(parts[2].AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var season) => (parts[0], parts[1], season),
            _ => null,
        };
    }
}
