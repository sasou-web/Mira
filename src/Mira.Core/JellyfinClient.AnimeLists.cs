using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Mira.Core.AnimeLists;

namespace Mira.Core;

/// <summary>What the extension answers when a site did not do what was asked, or refuses a sign-in it did not start.</summary>
public sealed class AnimeListsException(AnimeProblem problem, bool notAsked = false) : IOException(notAsked ? "No sign-in asked" : "Anime lists: " + problem)
{
    public AnimeProblem Problem { get; } = problem;
    /// <summary>The browser brought back a sign-in this account did not ask for in the last ten minutes.</summary>
    public bool NotAsked { get; } = notAsked;
}

// « Anime lists » (Mira/lists of the extension): AniList and MyAnimeList, asked by the Jellyfin server, never by this
// device. What the browser brings back of a sign-in goes straight to it, neither kept nor written here.
public sealed partial class JellyfinClient
{
    /// <summary>The lists of this account; null when the server's extension is older than « Anime lists », or missing.</summary>
    public async Task<AnimeListsState?> AnimeListsAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Mira/lists", ct);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed) return null;
        await CheckAsync(response);
        // An extension without this route answers /Mira/… with its page.
        return response.Content.Headers.ContentType?.MediaType == "application/json" ? await response.Content.ReadFromJsonAsync<AnimeListsState>(AnimeWire.Json, ct) : null;
    }

    /// <summary>Where the browser goes to approve Mira on the site: only ever the site's own address.</summary>
    public async Task<string> AnimeSignInAsync(string site, CancellationToken ct = default)
    {
        var address = (await ListsAsync<JsonElement>(HttpMethod.Post, $"{site}/start", null, ct)).GetProperty("address").GetString();
        return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == (site == AnimeSites.Mal ? "myanimelist.net" : "anilist.co") ? uri.AbsoluteUri
            : throw new AnimeListsException(AnimeProblem.Refused);
    }

    public Task<AnimeListsState?> AnimeSignedInAsync(AnimeReturn back, CancellationToken ct = default) =>
        ListsAsync<AnimeListsState?>(HttpMethod.Post, $"{back.Site}/finish", new { token = back.Token, seconds = back.Seconds, code = back.Code, state = back.State }, ct);
    public Task AnimeSignOutAsync(string site, CancellationToken ct = default) => ListsAsync<object?>(HttpMethod.Delete, site, null, ct);
    public Task AnimeChooseAsync(AnimeChoices choices, CancellationToken ct = default) => ListsAsync<object?>(HttpMethod.Put, "choices", choices, ct);

    /// <summary>« My list ». <paramref name="kept"/>: what the server has already, at once; null when it has nothing.</summary>
    public Task<AnimePage?> AnimePageAsync(bool kept, bool again = false, CancellationToken ct = default) => ListsAsync<AnimePage?>(HttpMethod.Get, $"page?kept={(kept ? "true" : "false")}&again={(again ? "true" : "false")}", null, ct);

    /// <summary>What « My list » says of a title: a film, or a series at the season and episode its page shows.</summary>
    public Task<AnimeOnTitle?> AnimeOnTitleAsync(string itemId, int? season, int? episode, CancellationToken ct = default) =>
        ListsAsync<AnimeOnTitle?>(HttpMethod.Get, $"title/{Uri.EscapeDataString(itemId)}?{(season is { } s ? $"season={s}&episode={Math.Max(1, episode ?? 1)}" : "")}", null, ct);

    /// <summary>An entry changed, or added, on each list connected. The sites that did not take it.</summary>
    public async Task<IReadOnlyList<string>> AnimeChangeAsync(int? anilist, int? mal, string? key, AnimeStatus? status = null, int? progress = null, int? score = null, CancellationToken ct = default) =>
        [.. (await ListsAsync<JsonElement>(HttpMethod.Put, "entry", new { anilist, mal, key, status, progress, score }, ct)).GetProperty("failed").EnumerateArray().Select(x => x.GetString()!)];

    /// <summary>« Undo »; false when a list was changed since, and left as it is.</summary>
    public async Task<bool> AnimeUndoAsync(string id, CancellationToken ct = default) => (await ListsAsync<JsonElement>(HttpMethod.Post, $"journal/{Uri.EscapeDataString(id)}/undo", null, ct)).GetProperty("whole").GetBoolean();

    public async Task<List<AnimeTitle>> AnimeSearchAsync(string text, CancellationToken ct = default) =>
        (await ListsAsync<JsonElement>(HttpMethod.Get, "search?q=" + Uri.EscapeDataString(text), null, ct)).GetProperty("found").Deserialize<List<AnimeTitle>>(AnimeWire.Json) ?? [];

    /// <summary>Which anime a season is: <paramref name="anime"/>, « It’s not in this list » (null), or Mira's own answer again (<paramref name="auto"/>).</summary>
    public Task AnimeLinkAsync(string itemId, int? season, int episode, AnimeTitle? anime, bool move = false, bool auto = false, CancellationToken ct = default) =>
        ListsAsync<object?>(HttpMethod.Put, "link", new
        {
            itemId, season, episode, move, auto, none = anime is null && !auto,
            anilist = anime?.Site == AnimeSites.AniList ? anime.Id : (int?)null, mal = anime?.Site == AnimeSites.Mal ? anime.Id : anime?.Other,
        }, ct);

    /// <summary>A notice shown, never to show again (« first », « differ », or a season's key).</summary>
    public Task AnimeSaidAsync(string what, CancellationToken ct = default) => ListsAsync<object?>(HttpMethod.Post, "said", new { value = what }, ct);
    public Task AnimeAsideAsync(AnimeTitle anime, CancellationToken ct = default) => ListsAsync<object?>(HttpMethod.Post, "aside", new { site = anime.Site, anime = anime.Id }, ct);
    public Task AnimeMalClientAsync(string? clientId, CancellationToken ct = default) => ListsAsync<object?>(HttpMethod.Put, "mal/client", new { value = clientId ?? "" }, ct);

    /// <summary>A cover of one of the two sites, through the server; null when it cannot be had.</summary>
    public async Task<byte[]?> AnimeImageAsync(string address, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Mira/lists/image?url=" + Uri.EscapeDataString(address), ct);
        return response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true ? await response.Content.ReadAsByteArrayAsync(ct) : null;
    }

    private async Task<T> ListsAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, "Mira/lists/" + path);
        if (body is not null) request.Content = JsonContent.Create(body, options: AnimeWire.Json);
        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Conflict) throw new AnimeListsException(AnimeProblem.None, true);
        if (response.StatusCode == HttpStatusCode.BadGateway && response.Content.Headers.ContentType?.MediaType == "application/json")
        {
            var why = await response.Content.ReadFromJsonAsync<JsonElement>(AnimeWire.Json, ct);
            throw new AnimeListsException(why.TryGetProperty("problem", out var p) && p.Deserialize<AnimeProblem>(AnimeWire.Json) is var problem and not AnimeProblem.None ? problem : AnimeProblem.Down);
        }
        await CheckAsync(response);
        if (response.StatusCode == HttpStatusCode.NoContent) return default!;
        return (await response.Content.ReadFromJsonAsync<T>(AnimeWire.Json, ct))!;
    }
}
