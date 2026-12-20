using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Mira.Core.Discover;

/// <summary>
/// What « Discover » may ask TMDB, through Mira's extension on the Jellyfin server (DiscoverController): a closed list of
/// read-only addresses and of their parameters (films and series: a person's films, a saga, a title and what TMDB recommends
/// after it, discover by genre, mood or language, upcoming, this week's trends, a search by name and year for the poster of
/// a download still coming), so that the extension never becomes a way to reach anything else, and
/// never passes on a parameter nobody checked. Shared with the extension (linked in its project) and with the apps,
/// which build their requests with it.
/// </summary>
public static partial class TmdbPaths
{
    /// <summary>The picture widths Mira asks for: a card, a large card, a backdrop, a face.</summary>
    public static readonly string[] Widths = ["w92", "w185", "w342", "w500", "w780", "w1280"];

    [GeneratedRegex(@"^/3/(?:person/\d{1,9}(?:/movie_credits)?|collection/\d{1,9}|(?:movie|tv)/\d{1,9}(?:/recommendations)?|discover/(?:movie|tv)|movie/(?:upcoming|now_playing|popular)|trending/(?:movie|tv|all)/(?:day|week)|search/(?:movie|tv))$", RegexOptions.CultureInvariant)]
    private static partial Regex ApiPath();
    [GeneratedRegex(@"^/t/p/(w92|w185|w342|w500|w780|w1280)/[A-Za-z0-9_-]{1,64}\.(?:jpg|png)$", RegexOptions.CultureInvariant)]
    private static partial Regex ImagePath();
    [GeneratedRegex(@"^[a-z]{2}(?:-[A-Z]{2})?$", RegexOptions.CultureInvariant)] private static partial Regex Language();
    [GeneratedRegex(@"^[A-Z]{2}$", RegexOptions.CultureInvariant)] private static partial Regex Region();
    [GeneratedRegex(@"^\d{1,6}(?:[,|]\d{1,6}){0,4}$", RegexOptions.CultureInvariant)] private static partial Regex Ids();
    [GeneratedRegex(@"^[a-z]{2}$", RegexOptions.CultureInvariant)] private static partial Regex Spoken();
    [GeneratedRegex(@"^(?:10|\d)(?:\.\d)?$", RegexOptions.CultureInvariant)] private static partial Regex Score();

    private static readonly HashSet<string> Sorts = new(StringComparer.Ordinal) { "popularity.desc", "vote_average.desc", "primary_release_date.desc", "primary_release_date.asc" };
    private static readonly HashSet<string> Appends = new(StringComparer.Ordinal) { "videos", "release_dates", "content_ratings" };

    /// <summary>
    /// The request to send to TMDB for <paramref name="path"/> and <paramref name="query"/> (its parameters, without the key),
    /// rebuilt in a fixed order; null when the path is not one of the list or a parameter is unknown or out of its bounds.
    /// </summary>
    public static string? Api(string? path, IEnumerable<KeyValuePair<string, string>> query)
    {
        if (path is null || !ApiPath().IsMatch(path)) return null;
        var kept = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in query)
        {
            if (kept.ContainsKey(key) || !Allowed(key, value)) return null;
            kept[key] = value;
        }
        // Never an adult title, whatever the account: Discover is seen by the whole family.
        if (path is "/3/discover/movie" or "/3/discover/tv" or "/3/search/movie" or "/3/search/tv") kept["include_adult"] = "false";
        // A search says what it looks for (a download's title, for its poster before Jellyfin has it: ogsas, 2026-12-20).
        if (path.StartsWith("/3/search/", StringComparison.Ordinal) != kept.ContainsKey("query")) return null;
        var text = new StringBuilder(path);
        var first = true;
        foreach (var (key, value) in kept)
        {
            text.Append(first ? '?' : '&').Append(key).Append('=').Append(Uri.EscapeDataString(value));
            first = false;
        }
        return text.ToString();
    }

    private static bool Allowed(string key, string value) => key switch
    {
        "language" => Language().IsMatch(value),
        "region" => Region().IsMatch(value),
        "page" => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page is >= 1 and <= 10,
        "with_genres" or "without_genres" => Ids().IsMatch(value),
        "sort_by" => Sorts.Contains(value),
        "primary_release_date.gte" or "primary_release_date.lte" => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
        "vote_count.gte" or "vote_count.lte" => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var votes) && votes is >= 0 and <= 100000,
        "vote_average.gte" => Score().IsMatch(value),
        "with_runtime.gte" or "with_runtime.lte" => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes is >= 0 and <= 600,
        "with_original_language" => Spoken().IsMatch(value),
        "query" => value.Trim().Length is >= 1 and <= 100 && value.Length <= 100 && !value.Any(char.IsControl),
        "year" or "primary_release_year" or "first_air_date_year" => value.Length == 4 && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is >= 1870 and <= 2100,
        "append_to_response" => value.Split(',').All(Appends.Contains) && value.Split(',').Distinct().Count() == value.Split(',').Length,
        _ => false,
    };

    /// <summary>The picture's path on image.tmdb.org (« /t/p/w342/abc.jpg »), null when it is not a picture TMDB serves at one of <see cref="Widths"/>.</summary>
    public static string? Image(string? path) => path is not null && ImagePath().IsMatch(path) ? path : null;

    /// <summary>The narrowest of TMDB's widths at least <paramref name="pixels"/> wide, its widest past them all.</summary>
    public static string Size(int pixels) => Widths.FirstOrDefault(x => int.Parse(x.AsSpan(1), CultureInfo.InvariantCulture) >= pixels) ?? Widths[^1];

    /// <summary>The path of a picture TMDB names (« /abc.jpg ») at <paramref name="width"/>, null when there is none.</summary>
    public static string? Picture(string? file, string width) =>
        file is { Length: > 1 } && file[0] == '/' && Array.IndexOf(Widths, width) >= 0 ? Image($"/t/p/{width}{file}") : null;
}
