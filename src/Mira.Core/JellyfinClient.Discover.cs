using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Mira.Core.Discover;

namespace Mira.Core;

// « Discover » (Mira/discover of the extension): TMDB's answers and pictures, asked by the Jellyfin server, never by this
// device (ogsas, 2026-12-04). The rows themselves are made here, from the library (Discover, DiscoverPage).
public sealed partial class JellyfinClient
{
    /// <summary>Whether this server's extension has Discover (0.9.20 or later): false for an older one or none.</summary>
    public async Task<bool> DiscoverAvailableAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Mira/discover", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        await CheckAsync(response);
        return response.Content.Headers.ContentType?.MediaType == "application/json";
    }

    /// <summary>
    /// One of TMDB's answers through the extension (a path and parameters of <see cref="TmdbPaths"/>); null when TMDB
    /// does not know it (404). Throws <see cref="HttpRequestException"/> when TMDB or the server cannot answer.
    /// </summary>
    public async Task<JsonElement?> TmdbAsync(string path, IReadOnlyDictionary<string, string>? query = null, CancellationToken ct = default)
    {
        var address = new StringBuilder("Mira/discover/api?path=").Append(Uri.EscapeDataString(path));
        foreach (var (key, value) in query ?? new Dictionary<string, string>()) address.Append('&').Append(Uri.EscapeDataString(key)).Append('=').Append(Uri.EscapeDataString(value));
        using var response = await _http.GetAsync(address.ToString(), ct);
        if (response.StatusCode == HttpStatusCode.NotFound && response.Content.Headers.ContentType?.MediaType != "application/json") return null;
        await CheckAsync(response);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return document.RootElement.Clone();
    }

    /// <summary>A poster or a backdrop of TMDB (<see cref="TmdbPaths.Picture"/>) through the extension; null when it cannot be had.</summary>
    public async Task<byte[]?> TmdbImageAsync(string picture, CancellationToken ct = default)
    {
        if (TmdbPaths.Image(picture) is null) return null;
        using var response = await _http.GetAsync("Mira/discover/image?path=" + Uri.EscapeDataString(picture), ct);
        return response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true
            ? await response.Content.ReadAsByteArrayAsync(ct) : null;
    }

    /// <summary>
    /// Every film and series this account sees, with what Discover reads (<see cref="Discovery.Fields"/>) and what it watched
    /// (« Because you watched »: never sent anywhere but as a title's TMDB id), without pictures.
    /// </summary>
    /// <remarks>
    /// By pages of <see cref="DiscoverPageSize"/>: with « People », Jellyfin builds each title's whole cast, and a library of
    /// thousands of titles in one answer could pass this client's 12 s, the page in error at each try: about 0.1 s a series
    /// on the Dell (2026-12-18), so 50 titles a page keep a slow server far from it. In a fixed order (name, year, date
    /// added) so that no title falls between two pages; a page with nothing new ends it (a server that ignored startIndex).
    /// </remarks>
    public async Task<List<MediaItem>> DiscoverFilmsAsync(CancellationToken ct = default)
    {
        var all = new List<MediaItem>();
        var seen = new HashSet<string>();
        for (var start = 0; ; start += DiscoverPageSize)
        {
            var page = (await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Movie,Series&fields={Discovery.Fields}" +
                $"&enableImages=false&enableUserData=true&enableTotalRecordCount=false&collapseBoxSetItems=false&sortBy=SortName,ProductionYear,DateCreated&sortOrder=Ascending&startIndex={start}&limit={DiscoverPageSize}", ct)).Items;
            var fresh = page.Where(x => seen.Add(x.Id)).ToList();
            all.AddRange(fresh);
            if (page.Count < DiscoverPageSize || fresh.Count == 0) return all;
        }
    }
    /// <summary>Titles per request of <see cref="DiscoverFilmsAsync"/>.</summary>
    public const int DiscoverPageSize = 50;

    /// <summary>A person as Jellyfin keeps them (their TMDB id among their ids); null when Jellyfin does not know them.</summary>
    public async Task<MediaItem?> PersonAsync(string name, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"Persons/{Uri.EscapeDataString(name)}?userId={Connection.UserId}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckAsync(response);
        return await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<MediaItem>(response.Content, Json.Options, ct);
    }
}
