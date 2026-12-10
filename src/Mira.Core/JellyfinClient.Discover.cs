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
    public async Task<List<MediaItem>> DiscoverFilmsAsync(CancellationToken ct = default) =>
        (await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Movie,Series&fields={Discovery.Fields}" +
            "&enableImages=false&enableUserData=true&enableTotalRecordCount=false&collapseBoxSetItems=false", ct)).Items;

    /// <summary>A person as Jellyfin keeps them (their TMDB id among their ids); null when Jellyfin does not know them.</summary>
    public async Task<MediaItem?> PersonAsync(string name, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"Persons/{Uri.EscapeDataString(name)}?userId={Connection.UserId}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckAsync(response);
        return await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<MediaItem>(response.Content, Json.Options, ct);
    }
}
