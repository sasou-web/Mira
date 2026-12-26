using System.IO;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mira.Core;
using Mira.Core.AnimeLists;

namespace Mira.Jellyfin;

/// <summary>
/// « Anime lists » for the apps, at /Mira/lists: each signed-in account connects its own AniList or MyAnimeList, reads « My
/// list », changes an entry, undoes a tick, links a season. The apps speak to neither site: they open the address given
/// by <see cref="Start"/> in the browser and hand back what it returns. No key is ever in an answer. Not for a party's
/// guests (<see cref="GuestRoutes"/> does not have it), nor through Tailscale Funnel (<see cref="TunnelGuard"/>).
/// </summary>
[ApiController]
[Authorize]
[Route("Mira/lists")]
public sealed class AnimeListsController : ControllerBase
{
    private const int MaxPicture = 5 * 1024 * 1024;
    private static readonly HashSet<string> Pictures = new(StringComparer.OrdinalIgnoreCase) { "s4.anilist.co", "cdn.myanimelist.net" };

    private readonly AnimeListsService _lists;
    private readonly IHttpClientFactory _clients;
    private readonly IServerApplicationHost _host;
    private readonly IConfigurationManager _config;

    public AnimeListsController(AnimeListsService lists, IHttpClientFactory clients, IServerApplicationHost host, IConfigurationManager config)
    {
        _lists = lists; _clients = clients; _host = host; _config = config;
    }

    /// <summary>The account of this session, as Jellyfin's own claims name it; null for the server's API key, which is nobody.</summary>
    private string? Me => Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id) && id != Guid.Empty ? id.ToString("N") : null;
    private bool Admin => User.IsInRole("Administrator");

    public sealed record Finish(string? Token, int? Seconds, string? Code, string? State);
    public sealed record Change(int? Anilist, int? Mal, string? Key, AnimeStatus? Status, int? Progress, int? Score);
    public sealed record Link(string? ItemId, int? Season, int Episode, int? Anilist, int? Mal, bool None, bool Move, bool Auto = false);
    public sealed record What(string? Value);
    public sealed record Put(string? Site, int Anime);

    /// <summary>One answer for an account: who asks is checked, a file held or a site that fails becomes a status the apps know.</summary>
    private async Task<IActionResult> For(Func<AnimeKeeper, string, Task<object?>> act)
    {
        Response.Headers.CacheControl = "no-store";
        if (Me is not { } user) return Forbid();
        try { return await act(_lists.Keeper, user).ConfigureAwait(false) is { } answer ? new ContentResult { Content = JsonSerializer.Serialize(answer, AnimeWire.Json), ContentType = "application/json", StatusCode = 200 } : NoContent(); }
        catch (FileHeldException) { return StatusCode((int)HttpStatusCode.ServiceUnavailable); }
        catch (InvalidOperationException) { return Conflict(); }
        catch (AnimeSiteException ex) { return new ContentResult { Content = JsonSerializer.Serialize(new { problem = ex.Problem }, AnimeWire.Json), ContentType = "application/json", StatusCode = 502 }; }
    }

    private Task<IActionResult> For(Action<AnimeKeeper, string> act) => For((keeper, user) => { act(keeper, user); return Task.FromResult<object?>(null); });

    [HttpGet]
    public Task<IActionResult> State() => For((keeper, user) => Task.FromResult<object?>(keeper.State(user, Admin)));

    /// <summary>Where the browser goes to approve Mira on the site.</summary>
    [HttpPost("{site}/start")]
    public Task<IActionResult> Start(string site) => For((keeper, user) => Task.FromResult<object?>(new { address = keeper.Start(user, site) ?? throw new InvalidOperationException("Not offered") }));

    /// <summary>What the browser brought back to the app. 409: no sign-in was asked in the last ten minutes, or not this one.</summary>
    [HttpPost("{site}/finish")]
    public Task<IActionResult> Finished(string site, [FromBody] Finish back, CancellationToken cancellationToken) => For(async (keeper, user) =>
    {
        await keeper.FinishAsync(user, site, back.Token, back.Seconds, back.Code, back.State, cancellationToken).ConfigureAwait(false);
        // The table of the seasons, asked for the first time by the first account that connects a list; the page does not wait for it.
        _lists.Wake();
        return keeper.State(user, Admin);
    });

    [HttpDelete("{site}")]
    public Task<IActionResult> SignOut(string site) => For((keeper, user) => { if (AnimeSites.Known(site)) keeper.SignOut(user, site); });

    [HttpPut("choices")]
    public Task<IActionResult> Choices([FromBody] AnimeChoices choices) => For((keeper, user) => keeper.Choose(user, choices));

    /// <summary>« My list ». <paramref name="kept"/>: only what the server has already, at once (204 when it has nothing).</summary>
    [HttpGet("page")]
    public Task<IActionResult> Page([FromQuery] bool kept, [FromQuery] bool again, CancellationToken cancellationToken) => For(async (keeper, user) =>
    {
        if (keeper.State(user, false).Followed is not { } site) return null;
        // Read for the server, not for this request: an app that gives up after 12 s finds them the next time. Too slow,
        // the page answers with the list kept, or without the library's part (the table's first download, 9 MB from GitHub).
        var fetch = kept ? Task.FromResult((keeper.Kept(user, site.Site), site.Problem)) : keeper.ListAsync(user, site.Site, again, CancellationToken.None);
        var table = keeper.Map is null && !kept ? _lists.TableAsync(CancellationToken.None) : Task.CompletedTask;
        await Task.WhenAny(Task.WhenAll(fetch, table), Task.Delay(TimeSpan.FromSeconds(8), cancellationToken)).ConfigureAwait(false);
        var (list, problem) = fetch.IsCompleted ? await fetch.ConfigureAwait(false) : (keeper.Kept(user, site.Site), AnimeProblem.Down);
        if (list is null) return kept ? null : throw new AnimeSiteException(problem == AnimeProblem.None ? AnimeProblem.Down : problem, "No list yet");
        var entries = site.Site == AnimeSites.Mal ? keeper.WithNext(user, list.List) : list.List;
        return await Library(keeper).PageAsync(user, site.Site, site.Name ?? "", site.Format, list, entries, keeper.AsideOf(user, site.Site), problem, cancellationToken).ConfigureAwait(false);
    });

    /// <summary>What « My list » says of a title of the library, at the season and episode its page shows.</summary>
    [HttpGet("title/{itemId}")]
    public Task<IActionResult> Title(string itemId, [FromQuery] int? season, [FromQuery] int? episode, CancellationToken cancellationToken) => For(async (keeper, user) =>
    {
        var state = keeper.State(user, false);
        if (state.Followed is not { } follows || await SeenAsync(keeper, user, itemId, season, episode, cancellationToken).ConfigureAwait(false) is not { } seen) return new AnimeOnTitle(AnimeOnTitle.None);
        var chosen = keeper.Store.Link(seen.Key);
        if (chosen?.None == true) return new AnimeOnTitle(AnimeOnTitle.None, seen.Key, seen.Season, Chosen: true);
        var sites = new List<AnimeOnSite>();
        foreach (var site in state.Connected)
        {
            if (keeper.Resolve(site.Site, seen) is not { } at) continue;
            try { if (await keeper.TitleAsync(user, site.Site, at.Anime, cancellationToken).ConfigureAwait(false) is { } found) sites.Add(new(site.Site, found.Title, found.Entry, site.Format)); }
            catch (AnimeSiteException ex) { sites.Add(new(site.Site, new(site.Site, at.Anime, seen.Name, null, null, null, null, null, null, null, true), null, site.Format, ex.Problem)); }
        }
        if (sites.Count > 0) return new AnimeOnTitle(AnimeOnTitle.Linked, seen.Key, seen.Season, sites, follows.Site, chosen is not null) { Ticked = keeper.Ticked(user, seen.Key) };
        // The table not read yet: nothing to say, rather than asking about a season it knows.
        return new AnimeOnTitle(seen.Anime && keeper.Map is not null ? AnimeOnTitle.Unsure : AnimeOnTitle.None, seen.Key, seen.Season, Follows: follows.Site);
    });

    /// <summary>An entry changed by hand (or added), on each list connected. The answer names the sites that did not take it.</summary>
    [HttpPut("entry")]
    public Task<IActionResult> Entry([FromBody] Change change, CancellationToken cancellationToken) => For(async (keeper, user) =>
    {
        if (change.Anilist is null && change.Mal is null) throw new InvalidOperationException("No anime");
        return new { failed = await keeper.EditAsync(user, change.Anilist, change.Mal, change.Key ?? "", change.Status, change.Progress, change.Score, cancellationToken).ConfigureAwait(false) };
    });

    /// <summary>« Undo ». whole: false when a list was changed since, and left as it is.</summary>
    [HttpPost("journal/{id}/undo")]
    public Task<IActionResult> Undo(string id, CancellationToken cancellationToken) => For(async (keeper, user) => new { whole = await keeper.UndoAsync(user, id, cancellationToken).ConfigureAwait(false) });

    /// <summary>An anime looked for by its name, on the list followed.</summary>
    [HttpGet("search")]
    public Task<IActionResult> Search([FromQuery] string? q, CancellationToken cancellationToken) => For(async (keeper, user) =>
    {
        if (q?.Trim() is not { Length: >= 2 and <= 100 } text || keeper.State(user, false).Followed is not { } site) return new { found = Array.Empty<AnimeTitle>() };
        return new { found = await keeper.SearchAsync(user, site.Site, text, cancellationToken).ConfigureAwait(false) };
    });

    /// <summary>Which anime a season is, chosen by hand: for everyone on this server.</summary>
    [HttpPut("link")]
    public Task<IActionResult> LinkSeason([FromBody] Link link, CancellationToken cancellationToken) => For(async (keeper, user) =>
    {
        if ((!link.None && !link.Auto && link.Anilist is null && link.Mal is null) || keeper.State(user, false).Connected.Count == 0
            || await SeenAsync(keeper, user, link.ItemId, link.Season, link.Episode, cancellationToken).ConfigureAwait(false) is not { } seen) throw new InvalidOperationException("Nothing to link");
        // « Let Mira choose »: the table's own answer again.
        if (link.Auto) { keeper.Store.RemoveLink(seen.Key); return null; }
        var library = Library(keeper);
        var count = seen.Season is { } season ? await library.CountAsync(user, seen.ItemId, season, cancellationToken).ConfigureAwait(false) : 1;
        // This season starts after the earlier ones linked to the same anime, which may have got episodes since.
        for (var earlier = 1; earlier < seen.Season; earlier++)
            if (keeper.Store.Link(AnimeKey.Other(seen.Key, earlier)) is { None: false }) keeper.Store.Counted(AnimeKey.Other(seen.Key, earlier), await library.CountAsync(user, seen.ItemId, earlier, cancellationToken).ConfigureAwait(false));
        await keeper.LinkAsync(user, seen, new() { AniList = link.None ? null : link.Anilist, Mal = link.None ? null : link.Mal, None = link.None, Count = count }, link.Move, cancellationToken).ConfigureAwait(false);
        _lists.Wake();
        return null;
    });

    /// <summary>A notice the app showed, never to show again (« first », « differ », or a season's key).</summary>
    [HttpPost("said")]
    public Task<IActionResult> Said([FromBody] What what) => For((keeper, user) => { if (what.Value is { Length: > 0 and < 200 } value) keeper.SaidTo(user, value); });

    /// <summary>« Not interested »: an anime no longer offered as what comes next.</summary>
    [HttpPost("aside")]
    public Task<IActionResult> Aside([FromBody] Put anime) => For((keeper, user) => { if (AnimeSites.Known(anime.Site)) keeper.Aside(user, anime.Site!, anime.Anime); });

    /// <summary>« Use another Client ID » for MyAnimeList (empty: Mira's again), for the whole server.</summary>
    [HttpPut("mal/client")]
    [Authorize(Policy = "RequiresElevation")]
    public Task<IActionResult> MalClient([FromBody] What client) => For((keeper, _) =>
    {
        var id = client.Value?.Trim() ?? "";
        if (id.Length > 100 || !id.All(char.IsAsciiLetterOrDigit)) throw new InvalidOperationException("Not a Client ID");
        keeper.SetMalClient(id.Length == 0 ? null : id);
    });

    /// <summary>A cover of one of the two sites, relayed: the apps speak to neither.</summary>
    [HttpGet("image")]
    public async Task<IActionResult> Image([FromQuery] string? url, CancellationToken cancellationToken)
    {
        if (IdentifyImages.Allowed(url) is not { } uri || !Pictures.Contains(uri.Host)) return BadRequest();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var client = _clients.CreateClient(NamedClient.Default);
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            var type = response.Content.Headers.ContentType?.MediaType;
            if (!response.IsSuccessStatusCode || type?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true || response.RequestMessage?.RequestUri is not { } reached || !Pictures.Contains(reached.Host)) return StatusCode(502);
            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            using var copy = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, limit.Token).ConfigureAwait(false)) > 0)
            {
                if (copy.Length + read > MaxPicture) return StatusCode(502);
                copy.Write(buffer, 0, read);
            }
            Response.Headers.CacheControl = "private, max-age=604800";
            return File(copy.ToArray(), type);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)) { return StatusCode(504); }
    }

    // ——— The library, by this person's own session ———

    private AnimeLibrary Library(AnimeKeeper keeper) => new(keeper.Store, keeper.Map, AskAsync);

    private async Task<JsonElement?> AskAsync(string path, CancellationToken cancellationToken)
    {
        using var client = _clients.CreateClient();
        var (status, text) = await JellyfinLoopback.CallAsync(client, JellyfinLoopback.Roots(_host, JellyfinLoopback.BaseUrl(_config)), HttpMethod.Get, path, GuestAccounts.SessionOf(Request), null, cancellationToken, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        if (status != 200) return null;
        try { using var json = JsonDocument.Parse(text); return json.RootElement.Clone(); }
        catch (JsonException) { return null; }
    }

    /// <summary>The season (or the film) an app speaks of, read from Jellyfin with this person's session; null when it is not theirs to see, or not a title Mira links.</summary>
    private async Task<AnimeSeen?> SeenAsync(AnimeKeeper keeper, string user, string? itemId, int? season, int? episode, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(itemId, out var id) || await AskAsync($"Items/{id:N}?userId={user}", cancellationToken).ConfigureAwait(false) is not { } item || AnimeLibrary.Work(item) is not { } work) return null;
        if (AnimeLibrary.Is(item, "Movie")) return AnimeSeen.OfFilm(work, keeper.Map);
        return AnimeLibrary.Is(item, "Series") && season is > 0 and var s ? AnimeSeen.OfSeries(work, s, Math.Max(1, episode ?? 1), keeper.Map) : null;
    }
}
