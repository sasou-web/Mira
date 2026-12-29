using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mira.Core.Tailscale;
using Mira.Core.TorLink;

namespace Mira.Core;

public sealed partial class JellyfinClient : IDisposable
{
    private readonly HttpClient _http;
    /// <summary>The handler given (the tests'), for the rare request longer than <see cref="_http"/>'s limit.</summary>
    private readonly HttpMessageHandler? _handler;
    public Connection Connection { get; private set; }
    public JellyfinClient(Connection connection, HttpMessageHandler? handler = null)
    {
        var server = NormalizeServer(connection.Server);
        Connection = connection with { Server = server };
        _handler = handler;
        // Mira's own network unless the tests give theirs: straight, or through Mira's Tailscale node for a device of the tailnet.
        _http = new HttpClient(new Refusals(this, handler ?? TailnetNetwork.Default.Handler), disposeHandler: handler is not null);
        _http.BaseAddress = new Uri(server);
        _http.Timeout = TimeSpan.FromSeconds(12);
        SetAuthorization();
    }
    /// <summary>
    /// Jellyfin may no longer know the session (its 401), whatever was asked: the app looks at once whether it is over
    /// (<see cref="SessionValidAsync"/>). Only the page's own refresh found it out: a title clicked said so in passing,
    /// « Play » said it could not, and « Who's watching? » came a minute later (Dell, 2026-12-25). On any thread.
    /// </summary>
    public event Action? SessionRefused;
    /// <summary>Hears every answer, those whose refusal means « not allowed » to who asked included.</summary>
    private sealed class Refusals(JellyfinClient client, HttpMessageHandler network) : DelegatingHandler(network)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var poll = AskedByItself(request.RequestUri);
            // Over: Jellyfin's answer is known, and it writes an error in its log at each request. Nothing leaves for it.
            if (poll && client.SessionOver) { client.SessionRefused?.Invoke(); return new(HttpStatusCode.Unauthorized) { RequestMessage = request }; }
            var response = await base.SendAsync(request, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                client.SessionRefused?.Invoke();
                // The app may not look into it (a film plays, its sign-in form already shows): whether it is over is asked here.
                if (poll) _ = AskWhetherOverAsync();
            }
            return response;
        }
        private async Task AskWhetherOverAsync()
        {
            try { await client.SessionValidAsync().ConfigureAwait(false); }
            catch (Exception ex) when (ExpectedErrors.Are(ex) || ex is ObjectDisposedException) { }
        }
        /// <summary>
        /// What Mira asks again and again without anyone asking: the relay and « Watch now » (the visits of Jellyfin's PC,
        /// Downloads that stays open), who is watching, and where a film that goes on is. With a dead session, 61 refusals
        /// in 2 min 10 s until the next sign-in (2026-12-26).
        /// </summary>
        private static bool AskedByItself(Uri? address) => address?.AbsolutePath is { } path
            && (path.Contains("/Mira/torlink", StringComparison.Ordinal) || path.Contains("/Mira/live", StringComparison.Ordinal)
                || path.EndsWith("/Sessions", StringComparison.Ordinal) || path.Contains("/Sessions/Playing", StringComparison.Ordinal));
    }
    /// <summary>The session (its Authorization header) Jellyfin last said is over, by its 401 to Users/Me; null once it takes it again.</summary>
    private volatile string? _over;
    /// <summary>When Jellyfin last said so, in <see cref="Environment.TickCount64"/>.</summary>
    private long _overSaid;
    /// <summary>
    /// Jellyfin said that this session is over: only Users/Me, or another sign-in, says otherwise. What asks on a timer
    /// looks here first: each request made with it is one more error in Jellyfin's log.
    /// </summary>
    public bool SessionOver => _over is { } over && over == AuthorizationHeader;
    /// <summary>
    /// How long after its last « over » Jellyfin is asked again by itself, while <see cref="ListenAsync"/> runs: the Mira of
    /// a server PC nobody is in front of comes back on its own if Jellyfin was wrong for a moment.
    /// </summary>
    public TimeSpan OverAskedAgain { get; init; } = TimeSpan.FromMinutes(10);
    /// <summary>Version of the running application, read once from the entry assembly.</summary>
    public static string AppVersion { get; } = (System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0");
    /// <summary>The kind of device Jellyfin's dashboard shows for this app: "Windows", or "Mac" for Mira on macOS.</summary>
    public static string DeviceName { get; set; } = "Windows";
    public static string NormalizeServer(string server)
    {
        if (!Uri.TryCreate(server.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https") || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new UserInputException(L("Saisis une adresse http:// ou https://, sans identifiants dans l’adresse.", "Enter an http:// or https:// address, without credentials in it."));
        return uri.AbsoluteUri.TrimEnd('/') + "/";
    }
    private void SetAuthorization()
    {
        // Another account or another token: nothing kept of the one before.
        ForgetMe();
        _http.DefaultRequestHeaders.Remove("Authorization");
        // Mira's own language, so that the TorLink relay of the extension answers in it.
        _http.DefaultRequestHeaders.AcceptLanguage.Clear();
        _http.DefaultRequestHeaders.AcceptLanguage.Add(new(Code));
        var token = Connection.Token.Replace("\"", "").Replace("\r", "").Replace("\n", "");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization",
            $"MediaBrowser Client=\"Mira\", Device=\"{DeviceName}\", DeviceId=\"{Connection.DeviceId}\", Version=\"{AppVersion}\"" +
            (token.Length > 0 ? $", Token=\"{token}\"" : ""));
    }
    public async Task<Connection> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Users/AuthenticateByName", new { Username = username, Pw = password }, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new UnauthorizedAccessException(L("Nom d’utilisateur ou mot de passe incorrect.", "Wrong username or password."));
        // 403 to a sign-in: the right password, an account Jellyfin won't let in now (checked on 12.4: « User is not allowed
        // access at this time », « account is currently disabled »). Said as a wrong password, it left no way out.
        if (response.StatusCode == HttpStatusCode.Forbidden) throw new UnauthorizedAccessException(AccountRefused);
        await CheckAsync(response);
        var result = await response.Content.ReadFromJsonAsync<AuthenticationResult>(Json.Options, ct)
            ?? throw new IOException(L("Réponse de connexion vide.", "Empty sign-in answer."));
        Connection = Connection with { Token = result.AccessToken, UserId = result.User.Id, UserName = result.User.Name, ServerId = result.ServerId is { Length: > 0 } id ? id : Connection.ServerId, PasswordLength = password.Length };
        SetAuthorization();
        return Connection;
    }
    // Quick Connect, Jellyfin's sign-in by a code: a device that is not signed in (Mira web on a phone) shows six
    // digits, and a device signed in approves them for its account, so no password is typed on the first one.
    /// <summary>Whether Jellyfin lets devices in by a code: false when its dashboard turned it off, or on any other answer.</summary>
    public async Task<bool> QuickConnectEnabledAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("QuickConnect/Enabled", ct);
        return response.IsSuccessStatusCode && (await response.Content.ReadAsStringAsync(ct)).Trim() == "true";
    }
    /// <summary>
    /// Approves another device's code for this account, or for another one (<paramref name="userId"/>, which an
    /// administrator may: a friend's phone). Asks first whether Quick Connect is on: turned off, Jellyfin answers 401,
    /// which Mira would take for an ended session.
    /// </summary>
    public async Task<CodeApproval> ApproveCodeAsync(string code, string? userId = null, CancellationToken ct = default)
    {
        if (!await QuickConnectEnabledAsync(ct)) return CodeApproval.Disabled;
        using var response = await _http.PostAsync($"QuickConnect/Authorize?code={Uri.EscapeDataString(code)}&userId={Uri.EscapeDataString(userId ?? Connection.UserId)}", null, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return CodeApproval.Unknown;
        await CheckAsync(response);
        return CodeApproval.Approved;
    }
    /// <summary>The six digits of a code as typed (« 458 128 », « 458-128 »); null when it is not six digits.</summary>
    public static string? QuickConnectCode(string? text)
    {
        var digits = new string((text ?? "").Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 6 && (text ?? "").All(c => char.IsAsciiDigit(c) || c is ' ' or '-' or '\u00a0' or '\u202f') ? digits : null;
    }
    /// <summary>The longest « Déconnecter » waits for Jellyfin: a server that is off must not hold the sign-out.</summary>
    public static readonly TimeSpan LogoutTimeout = TimeSpan.FromSeconds(3);
    /// <summary>
    /// Ends this session on Jellyfin too (Sessions/Logout), which then forgets its token: signed out of Mira, it can no
    /// longer be used. True when Jellyfin confirmed or already no longer knew it; false when it could not be told (the
    /// session then stays in its list of devices). Never throws: signing out goes on either way.
    /// </summary>
    public async Task<bool> LogoutAsync(CancellationToken ct = default)
    {
        if (Connection.Token.Length == 0) return false;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(LogoutTimeout);
        try
        {
            using var response = await _http.PostAsync("Sessions/Logout", null, limit.Token);
            return response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.Unauthorized;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { return false; }
    }
    // Off the window's thread from Jellyfin's answer on (ConfigureAwait(false)): the JSON of a page of titles was read on
    // it, tens of ms for hundreds of titles. The caller comes back to its own thread as always.
    public async Task<T> GetAsync<T>(string path, CancellationToken ct = default)
    {
        using var response = await GetJsonAsync(path, ct).ConfigureAwait(false);
        await CheckAsync(response).ConfigureAwait(false);
        return await ReadJsonAsync<T>(response.Content, ct).ConfigureAwait(false) ?? throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin."));
    }
    /// <summary>
    /// A request whose answer is read as JSON, Jellyfin asked to compress it: it does over http too, gzip or Brotli
    /// (10.9.11 and 12.1, checked on 2026-12-06), a page of titles at about a third of its size. Only these requests ask:
    /// a download (its <c>Range</c>, its length), a picture, a subtitle, the speed test, the WebSocket and every probe of
    /// another server go as before, without Accept-Encoding, nothing decompressed.
    /// </summary>
    private async Task<HttpResponseMessage> GetJsonAsync(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.AcceptEncoding.Add(new("gzip")); request.Headers.AcceptEncoding.Add(new("br"));
        return await _http.SendAsync(request, ct).ConfigureAwait(false);
    }
    /// <summary>An answer of <see cref="GetJsonAsync"/> read as JSON, decompressed when Jellyfin compressed it.</summary>
    private static async Task<T?> ReadJsonAsync<T>(HttpContent content, CancellationToken ct)
    {
        var codings = content.Headers.ContentEncoding.Where(x => !x.Equals("identity", StringComparison.OrdinalIgnoreCase)).ToList();
        if (codings.Count == 0) return await content.ReadFromJsonAsync<T>(Json.Options, ct).ConfigureAwait(false);
        await using var raw = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        // Only what was asked; JSON between machines is UTF-8 (RFC 8259), Jellyfin's always is.
        await using Stream plain = codings is [var coding] && coding.Equals("gzip", StringComparison.OrdinalIgnoreCase) ? new System.IO.Compression.GZipStream(raw, System.IO.Compression.CompressionMode.Decompress)
            : codings is [var other] && other.Equals("br", StringComparison.OrdinalIgnoreCase) ? new System.IO.Compression.BrotliStream(raw, System.IO.Compression.CompressionMode.Decompress)
            : throw new IOException(L($"Jellyfin a répondu dans une compression inconnue ({string.Join(", ", codings)}).", $"Jellyfin answered in an unknown compression ({string.Join(", ", codings)})."));
        return await JsonSerializer.DeserializeAsync<T>(plain, Json.Options, ct).ConfigureAwait(false);
    }
    public Task<ItemsResult> ResumeAsync(CancellationToken ct = default) => GetAsync<ItemsResult>(
        $"UserItems/Resume?userId={Connection.UserId}&limit=16&mediaTypes=Video&includeItemTypes=Movie,Episode&fields=Overview,Genres&enableImageTypes=Primary,Backdrop,Thumb,Logo&enableTotalRecordCount=false", ct);
    public Task<ItemsResult> NextUpAsync(CancellationToken ct = default) => GetAsync<ItemsResult>(
        $"Shows/NextUp?userId={Connection.UserId}&limit=16&fields=Overview,Genres&disableFirstEpisode=true&enableTotalRecordCount=false", ct);
    /// <summary>
    /// The films and episodes this account played lately, on any device, newest first (Jellyfin's record of each title's
    /// last play, as the iPhone asks it): « Continuer à regarder » puts each film or series where its last activity is,
    /// even when it happened elsewhere (<see cref="ContinueWatching.Order"/>).
    /// </summary>
    public async Task<List<MediaItem>> HistoryAsync(CancellationToken ct = default) =>
        (await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Movie,Episode&sortBy=DatePlayed&sortOrder=Descending&limit=40" +
            "&enableImages=false&enableUserData=true&enableTotalRecordCount=false", ct)).Items.Where(x => x.UserData.LastPlayedDate is not null).ToList();
    public const int PageSize = 60;
    /// <summary>The most titles one request asks Jellyfin for: a longer list comes in several.</summary>
    private const int MostPerRequest = 600;
    /// <summary>
    /// Titles of the library, <paramref name="limit"/> from <paramref name="start"/>. Past what one request asks, the
    /// rest come request after request: a refresh of every page already loaded (Windows, Mac) keeps them all, so the
    /// grid never shrinks back to 600 titles under the reader.
    /// </summary>
    /// <param name="everyTitle">
    /// Every film and series, even on a server set to « Group movies into collections » (or shows; Jellyfin's dashboard,
    /// Libraries → Display), which would otherwise list a collection in place of its titles, under its own date added.
    /// Home asks so: a film added to an old collection would never be among « Recently added » or « New in … », and a
    /// collection would come up in its banner with a Play that plays nothing. Movies and Shows follow the server.
    /// </param>
    /// <param name="counted">
    /// Whether Jellyfin counts every title the request finds (<see cref="ItemsResult.TotalRecordCount"/>), which a grid
    /// pages on. Home's rows of 30 read only their titles: without it Jellyfin skips counting the whole library
    /// (enableTotalRecordCount=false, taken by 10.9.11 and 12.1, checked on 2026-12-06), and its total is then not the
    /// library's (the titles sent, on 12.1): a full page says there may be more.
    /// </param>
    public async Task<ItemsResult> BrowseAsync(string types = "Movie,Series", string? parentId = null, string? search = null, int start = 0, bool favorites = false, CancellationToken ct = default, CatalogQuery? filters = null, int limit = PageSize, bool everyTitle = false, bool counted = true)
    {
        var wanted = Math.Max(1, limit);
        var result = await BrowsePageAsync(types, parentId, search, start, favorites, filters, Math.Min(wanted, MostPerRequest), everyTitle, counted, ct);
        var seen = result.Items.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase); var next = start + result.Items.Count;
        var full = result.Items.Count >= Math.Min(wanted, MostPerRequest);
        while (result.Items.Count < wanted && result.Items.Count > 0 && (counted ? next < result.TotalRecordCount : full))
        {
            var asked = Math.Min(wanted - result.Items.Count, MostPerRequest);
            var page = await BrowsePageAsync(types, parentId, search, next, favorites, filters, asked, everyTitle, counted, ct);
            next += page.Items.Count;
            var fresh = page.Items.Where(x => seen.Add(x.Id)).ToList(); result.Items.AddRange(fresh);
            result = result with { TotalRecordCount = page.TotalRecordCount };
            // The last page, or a server that gives the same page again: nothing more to ask.
            if (page.Items.Count < asked || fresh.Count == 0) break;
        }
        return result;
    }
    /// <summary>
    /// « Random » (<see cref="RandomTitle"/>): two titles drawn by Jellyfin among those of the grid's request (its types,
    /// library, Favorites, genre, person, studio and filters), never a collection's card; nothing kept in the page cache.
    /// </summary>
    public async Task<List<MediaItem>> RandomAsync(string types, string? parentId, bool favorites, CatalogQuery? filters, CancellationToken ct = default) =>
        (await GetAsync<ItemsResult>(RandomTitle.Request(Connection.UserId, types, parentId, favorites, filters), ct)).Items;
    private Task<ItemsResult> BrowsePageAsync(string types, string? parentId, string? search, int start, bool favorites, CatalogQuery? filters, int limit, bool everyTitle, bool counted, CancellationToken ct) =>
        GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes={types}&limit={limit}&startIndex={start}" +
            "&fields=Overview,Genres,ChildCount,RecursiveItemCount&enableImages=true" + (filters ?? new CatalogQuery()).For(types) +
            (parentId is null ? "" : $"&parentId={Uri.EscapeDataString(parentId)}") +
            (string.IsNullOrWhiteSpace(search) ? "" : $"&searchTerm={Uri.EscapeDataString(search)}") +
            (favorites ? "&isFavorite=true" : "") + (everyTitle ? "&collapseBoxSetItems=false" : "") + (counted ? "" : "&enableTotalRecordCount=false"), ct);
    /// <summary>
    /// « Ton bilan »: the films and episodes played to the end since <paramref name="from"/> (by their last play), newest
    /// first, a few pages at most, and the series of those episodes (their genres, whether all is watched).
    /// </summary>
    public async Task<(List<MediaItem> Played, List<MediaItem> Series)> PlayedSinceAsync(DateTimeOffset from, CancellationToken ct = default)
    {
        const int page = 300, most = 3000;
        var played = new List<MediaItem>();
        while (played.Count < most)
        {
            var result = await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Movie,Episode&isPlayed=true&sortBy=DatePlayed&sortOrder=Descending" +
                $"&fields=Genres&enableImages=false&enableUserData=true&enableTotalRecordCount=false&startIndex={played.Count}&limit={page}", ct);
            played.AddRange(result.Items);
            if (result.Items.Count < page || result.Items[^1].UserData.LastPlayedDate is not { } last || last < from) break;
        }
        played.RemoveAll(x => x.UserData.LastPlayedDate is not { } at || at < from);
        var ids = played.Where(x => x.Type == "Episode").Select(x => x.SeriesId).OfType<string>().Distinct().ToList();
        var series = new List<MediaItem>();
        foreach (var chunk in ids.Chunk(100))
            series.AddRange((await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&ids={string.Join(',', chunk.Select(Uri.EscapeDataString))}&fields=Genres&enableImages=false&enableUserData=true", ct)).Items);
        return (played, series);
    }
    /// <summary>
    /// The actors, directors and other people whose name matches a search, a dozen at most, with their photo when
    /// Jellyfin has one (Mira web asks the same). A title's search (Items) never finds a name.
    /// </summary>
    public async Task<List<MediaItem>> PersonsAsync(string search, CancellationToken ct = default) =>
        (await GetAsync<ItemsResult>($"Persons?userId={Connection.UserId}&searchTerm={Uri.EscapeDataString(search)}&limit=12&enableImageTypes=Primary", ct)).Items;
    /// <summary>
    /// The studios whose name holds the search (« Ghibli », « MAPPA »), among those of the titles this account sees, a
    /// dozen at most (Mira web asks the same). A title's search (Items) never looks at its studios.
    /// </summary>
    public async Task<List<MediaItem>> StudiosAsync(string search, CancellationToken ct = default) =>
        (await GetAsync<ItemsResult>($"Studios?userId={Connection.UserId}&searchTerm={Uri.EscapeDataString(search)}&limit=12&enableImages=false", ct)).Items;
    /// <summary>
    /// « Du même studio »: the other titles of a title's studios (three at most, newest first), from the first studio
    /// that has some beside <paramref name="except"/>; null when none has.
    /// </summary>
    public Task<(StudioInfo Studio, List<MediaItem> Items)?> StudioTitlesAsync(MediaItem title, IReadOnlySet<string> except, CancellationToken ct = default) =>
        StudioTitlesAsync(title, Task.FromResult(except), ct);
    /// <param name="except">The titles left out, known after the studio's are asked (a title page's collection, asked beside them: Mira for Mac).</param>
    public async Task<(StudioInfo Studio, List<MediaItem> Items)?> StudioTitlesAsync(MediaItem title, Task<IReadOnlySet<string>> except, CancellationToken ct = default)
    {
        var studios = title.Studios.Where(x => x.Id is { Length: > 0 }).Take(3).ToList();
        var asked = studios.Select(x => BrowseAsync(ct: ct, filters: new CatalogQuery(Sort: "year", StudioId: x.Id, StudioName: x.Name), limit: 21)).ToList();
        var left = await except;
        for (var i = 0; i < studios.Count; i++)
        {
            var items = (await asked[i]).Items.Where(x => x.Id != title.Id && !left.Contains(x.Id)).Take(20).ToList();
            if (items.Count > 0) return (studios[i], items);
        }
        return null;
    }
    /// <summary>
    /// What a search finds beside films and series (Mira web asks the same): episodes by their own name, those Jellyfin
    /// lists as missing left out (<paramref name="type"/> « Episode »), or sagas, its collections (« BoxSet »); a dozen at most.
    /// </summary>
    public async Task<List<MediaItem>> SearchOthersAsync(string type, string search, CancellationToken ct = default) =>
        (await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes={type}&searchTerm={Uri.EscapeDataString(search)}&limit=12" +
            "&fields=Overview,Genres,ChildCount,RecursiveItemCount&enableImages=true" + (type == "Episode" ? "&isMissing=false" : ""), ct)).Items;
    /// <summary>The genres of every film or every series (one list per title), for the chips of Films and Séries.</summary>
    public async Task<IReadOnlyList<string[]>> TitleGenresAsync(string type, CancellationToken ct = default) =>
        (await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&includeItemTypes={type}&recursive=true&fields=Genres&enableImages=false&enableUserData=false&enableTotalRecordCount=false", ct)).Items.Select(x => x.Genres).ToList();
    /// <param name="types">« Movie », « Series » or both: the genres and years of Films are those of its films only (a
    /// series' genre or year there gave an empty page, the Dell, 2026-11-14).</param>
    public async Task<CatalogFilters> FiltersAsync(string types = "Movie,Series", CancellationToken ct = default)
    {
        // The legacy Filters endpoint only examines immediate children of the user root.
        var filters = GetAsync<JsonElement>($"Items/Filters2?userId={Connection.UserId}&includeItemTypes={types}&recursive=true", ct);
        var years = GetAsync<ItemsResult>($"Years?userId={Connection.UserId}&includeItemTypes={types}&recursive=true&enableImages=false", ct);
        await Task.WhenAll(filters, years);
        var genres = filters.Result.TryGetProperty("Genres", out var values) && values.ValueKind == JsonValueKind.Array
            ? values.EnumerateArray().Select(x => x.GetProperty("Name").GetString()).Where(x => !string.IsNullOrWhiteSpace(x)).Cast<string>().ToArray() : [];
        return new CatalogFilters { Genres = genres, Years = years.Result.Items.Select(x => int.TryParse(x.Name, out var year) ? year : 0).Where(x => x > 0).Distinct().ToArray() };
    }
    public async Task<List<LibrarySection>> LibrariesAsync(CancellationToken ct = default)
    {
        var result = await GetAsync<JsonElement>($"UserViews?userId={Connection.UserId}", ct);
        return result.GetProperty("Items").EnumerateArray().Select(x => new LibrarySection(x.GetProperty("Id").GetString()!,
            x.GetProperty("Name").GetString()!, x.TryGetProperty("CollectionType", out var c) ? c.GetString() : null)).ToList();
    }
    /// <summary>
    /// Every episode of a series, in order: long anime run past a thousand. Without the episodes Jellyfin lists as missing
    /// (its "afficher les épisodes manquants" option), which have no file to play.
    /// </summary>
    public Task<ItemsResult> EpisodesAsync(string seriesId, CancellationToken ct = default) =>
        GetAsync<ItemsResult>($"Shows/{Uri.EscapeDataString(seriesId)}/Episodes?userId={Connection.UserId}&fields=Overview&isMissing=false", ct);
    /// <summary>
    /// How many seasons a series has, as its page names them: the count that comes with a series (ChildCount) takes the
    /// specials, and the files lying at its root, for seasons.
    /// </summary>
    public async Task<int> SeasonCountAsync(string seriesId, CancellationToken ct = default) =>
        (await GetAsync<ItemsResult>($"Shows/{Uri.EscapeDataString(seriesId)}/Seasons?userId={Connection.UserId}&isMissing=false&enableImages=false&enableUserData=false", ct))
            .Items.Select(x => x.IndexNumber ?? 1).Where(x => x > 0).Distinct().Count();
    /// <summary>
    /// « Télécharger sur le PC serveur »: the films and series Jellyfin finds for a title found or a word of it, to say it is
    /// already here (OwnedTitles.FindAsync).
    /// </summary>
    public Task<ItemsResult> OwnedAsync(string title, CancellationToken ct = default) =>
        GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Movie,Series&searchTerm={Uri.EscapeDataString(title)}&limit=50&fields=OriginalTitle,ProductionYear&enableImages=false&enableUserData=false", ct);
    /// <summary>The episodes a series has, their numbers, files' paths and this account's progress (AbsoluteNumbers).</summary>
    public Task<ItemsResult> EpisodePathsAsync(string seriesId, CancellationToken ct = default) =>
        GetAsync<ItemsResult>($"Shows/{Uri.EscapeDataString(seriesId)}/Episodes?userId={Connection.UserId}&isMissing=false&fields=Path,Overview&enableImages=false", ct);
    /// <summary>Every series with its folder (Path), nothing else: which series a file is in now.</summary>
    public Task<ItemsResult> SeriesFoldersAsync(CancellationToken ct = default) =>
        GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Series&fields=Path&enableImages=false&enableUserData=false", ct);
    /// <summary>Every series, its names, year and ids: which one a download is of (<see cref="ArrivingReader"/>).</summary>
    public Task<ItemsResult> SeriesNamesAsync(CancellationToken ct = default) =>
        GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Series&fields=ProviderIds,OriginalTitle&enableImages=false&enableUserData=false", ct);
    /// <summary>These series as the grid shows them (their poster, their progress).</summary>
    public Task<ItemsResult> SeriesCardsAsync(IReadOnlyList<string> ids, CancellationToken ct = default) =>
        GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&ids={string.Join(',', ids.Select(Uri.EscapeDataString))}&fields=Overview,Genres,ChildCount,RecursiveItemCount&enableImages=true", ct);
    /// <summary>The episodes a series has, their numbers only.</summary>
    public Task<ItemsResult> OwnedEpisodesAsync(string seriesId, CancellationToken ct = default) =>
        GetAsync<ItemsResult>($"Shows/{Uri.EscapeDataString(seriesId)}/Episodes?userId={Connection.UserId}&isMissing=false&enableImages=false&enableUserData=false", ct);
    /// <summary>
    /// A series' episodes with their files (TitleSizes: their sizes), nothing else: no pictures, no progress. Jellyfin
    /// sends each file's tracks too (no way to leave them out): about 2 KB an episode.
    /// </summary>
    public async Task<List<MediaItem>> EpisodeFilesAsync(string seriesId, CancellationToken ct = default) =>
        (await GetAsync<ItemsResult>($"Shows/{Uri.EscapeDataString(seriesId)}/Episodes?userId={Connection.UserId}&isMissing=false&fields=MediaSources&enableImages=false&enableUserData=false", ct)).Items;
    /// <summary>The other files of a title in several parts (<see cref="MovieParts"/>), in Jellyfin's order, each with this account's progress.</summary>
    public async Task<List<MediaItem>> AdditionalPartsAsync(string id, CancellationToken ct = default) =>
        (await GetAsync<ItemsResult>($"Videos/{Uri.EscapeDataString(id)}/AdditionalParts?userId={Connection.UserId}", ct)).Items;
    /// <summary>A title with everything its page shows; its cast without the voices of its dubs (<see cref="DubbedCast"/>).</summary>
    public async Task<MediaItem> ItemAsync(string id, CancellationToken ct = default)
    {
        var item = await GetAsync<MediaItem>($"Items/{Uri.EscapeDataString(id)}?userId={Connection.UserId}", ct).ConfigureAwait(false);
        return DubbedCast.ToAsk(item.People) is { Length: > 0 } voices ? item with { People = DubbedCast.Of(item.People, await OriginalVoicesAsync(id, voices, ct).ConfigureAwait(false)) } : item;
    }
    /// <summary>Kept for the session, by title: a page read again (every 45 s, after a mark) asks nothing more.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlySet<string>> _originalVoices = new();
    /// <summary>How long a title's page waits for them, at most.</summary>
    private static readonly TimeSpan VoicesPatience = TimeSpan.FromSeconds(3);
    /// <summary>
    /// Those of these people AniDB knows. A title's credits don't say it: asked by ids, a hundred a request (130 people in
    /// 20 ms on Jellyfin 12.1, ten times less than by the title they appear in). Null when Jellyfin does not answer, or
    /// not in time: the page shows the first voice listed, and the next reading asks again.
    /// </summary>
    private async Task<IReadOnlySet<string>?> OriginalVoicesAsync(string title, string[] people, CancellationToken ct)
    {
        if (_originalVoices.TryGetValue(title, out var known)) return known;
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct); patience.CancelAfter(VoicesPatience);
        try
        {
            var answers = await Task.WhenAll(people.Chunk(100).Select(ids => GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&ids={string.Join(',', ids.Select(Uri.EscapeDataString))}"
                + "&fields=ProviderIds&enableImages=false&enableUserData=false&enableTotalRecordCount=false", patience.Token))).ConfigureAwait(false);
            return _originalVoices[title] = answers.SelectMany(x => x.Items)
                .Where(x => x.ProviderIds?.Any(p => p.Key.Equals(DubbedCast.OriginalProvider, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(p.Value)) == true).Select(x => x.Id).ToHashSet();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ExpectedErrors.Are(ex)) { return null; }
    }
    /// <summary>Titles Jellyfin finds close to this one (shared genres, people, studios).</summary>
    public Task<ItemsResult> SimilarAsync(string id, int limit = 12, CancellationToken ct = default) =>
        GetAsync<ItemsResult>($"Items/{Uri.EscapeDataString(id)}/Similar?userId={Connection.UserId}&limit={limit}&fields=Overview,Genres,ChildCount,RecursiveItemCount", ct);
    /// <summary>A film's or a series' bonus videos: making-of, deleted scenes, textless credits of its Extras folders (Jellyfin 10.9+).</summary>
    public Task<List<MediaItem>> ExtrasAsync(string id, CancellationToken ct = default) =>
        GetAsync<List<MediaItem>>($"Items/{Uri.EscapeDataString(id)}/SpecialFeatures?userId={Connection.UserId}", ct);
    /// <summary>A film's or a series' trailers kept beside it (a « trailers » folder, « …-trailer.mkv »), played as any video: served by Jellyfin alone.</summary>
    public Task<List<MediaItem>> LocalTrailersAsync(string id, CancellationToken ct = default) =>
        GetAsync<List<MediaItem>>($"Items/{Uri.EscapeDataString(id)}/LocalTrailers?userId={Connection.UserId}", ct);
    /// <summary>
    /// The collection a film or a series belongs to (its first Jellyfin collection, a saga or one made by hand), with all its
    /// titles, those of a collection inside it taken in its place (<see cref="CollectionTitlesAsync"/>), in no order: the page
    /// of the title puts them in this account's (<see cref="CollectionShelf.RowOf"/>). Null when it belongs to none, or when
    /// Jellyfin cannot say which collections hold a title (404: older than 12.1, where it was checked).
    /// </summary>
    public async Task<Saga?> SagaAsync(string id, CancellationToken ct = default)
    {
        using var response = await GetJsonAsync($"Items/{Uri.EscapeDataString(id)}/Collections?userId={Connection.UserId}&limit=1", ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckAsync(response).ConfigureAwait(false);
        var found = await ReadJsonAsync<ItemsResult>(response.Content, ct).ConfigureAwait(false);
        if (found?.Items.FirstOrDefault(x => x.Type == "BoxSet") is not { } box) return null;
        return new Saga(box, await CollectionTitlesAsync(box.Id, ct).ConfigureAwait(false));
    }
    // Collections made by hand (TitleCollections), beside the sagas: Jellyfin's own, which only list titles.
    /// <summary>
    /// Every collection this account sees, sagas and those made by hand, by name, with their folder
    /// (<see cref="TitleCollections.NameProblem"/>): page after page, since a new name is checked against all of them
    /// (one past the first page that has it would lose its titles to the new one: checked on 12.1, with 507 collections)
    /// and « Ajouter à une collection… » lists them all. <paramref name="limit"/>: the first ones only (Home's row).
    /// </summary>
    public async Task<List<MediaItem>> CollectionsAsync(int? limit = null, CancellationToken ct = default)
    {
        const int page = 500;
        var all = new List<MediaItem>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var start = 0;
        while (limit is not { } most || all.Count < most)
        {
            var asked = limit is { } wanted ? Math.Clamp(wanted - all.Count, 1, page) : page;
            var result = await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=BoxSet&sortBy=SortName&startIndex={start}&limit={asked}&fields=ChildCount,Path&enableImages=true", ct);
            start += result.Items.Count;
            var fresh = result.Items.Where(x => seen.Add(x.Id)).ToList(); all.AddRange(fresh);
            // The last page, or a server that gives the same page again: nothing more to ask.
            if (result.Items.Count < asked || fresh.Count == 0 || start >= result.TotalRecordCount) break;
        }
        return all;
    }
    // « L'étagère »: collections grouped in the library (CollectionShelf).
    private const string ShelfFields = "&fields=ProviderIds,ChildCount,RecursiveItemCount,PremiereDate,Overview,Genres,DateCreated&enableImages=true&enableUserData=true";
    /// <summary>
    /// A collection's films and series, each once, those of a collection inside it taken in its place
    /// (<see cref="CollectionShelf.Flatten"/>), with this account's progress; in no particular order.
    /// </summary>
    public async Task<List<MediaItem>> CollectionTitlesAsync(string collectionId, CancellationToken ct = default)
    {
        var children = new Dictionary<string, IReadOnlyList<MediaItem>>(StringComparer.OrdinalIgnoreCase);
        var waiting = new Queue<(string Id, int Depth)>([(collectionId, 0)]);
        while (waiting.Count > 0)
        {
            var (id, depth) = waiting.Dequeue();
            if (children.ContainsKey(id) || depth > 3) continue;
            var items = (await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&parentId={Uri.EscapeDataString(id)}{ShelfFields}", ct)).Items;
            children[id] = items;
            foreach (var inner in items.Where(x => x.Type == "BoxSet")) waiting.Enqueue((inner.Id, depth + 1));
        }
        return CollectionShelf.Flatten(collectionId, id => children.GetValueOrDefault(id));
    }
    /// <summary>
    /// The collections grouped in this account's library, with their titles: each collection's titles asked once, a few
    /// at a time. A collection made by hand is asked only when this account grouped it (<see cref="CollectionShelf.Grouped"/>).
    /// </summary>
    public async Task<CollectionShelf.Index> ShelvesAsync(IReadOnlyDictionary<string, CollectionShelf.Choice> choices, CancellationToken ct = default)
    {
        var boxes = (await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=BoxSet&sortBy=SortName&fields=ProviderIds,ChildCount&enableImages=true&enableUserData=true", ct)).Items
            .Where(x => x.Type == "BoxSet" && x.ChildCount is not 0 && CollectionShelf.Grouped(x, choices.GetValueOrDefault(x.Id))).ToList();
        using var gate = new SemaphoreSlim(6);
        var shelves = await Task.WhenAll(boxes.Select(async box =>
        {
            await gate.WaitAsync(ct);
            try { return new CollectionShelf.Shelf(box, await CollectionTitlesAsync(box.Id, ct)); }
            finally { gate.Release(); }
        }));
        return new CollectionShelf.Index(shelves);
    }
    /// <summary>This account's choices for its collections (<see cref="CollectionShelf.Preference"/>), kept beside « mira.choices ».</summary>
    public async Task<Dictionary<string, CollectionShelf.Choice>> ShelfChoicesAsync(CancellationToken ct = default) =>
        CollectionShelf.Read((await ChoicesAsync(ct))["CustomPrefs"]?[CollectionShelf.Preference]);
    /// <summary>One collection's choice changed, the others and Mira's other preferences read just before and sent back whole.</summary>
    public async Task<Dictionary<string, CollectionShelf.Choice>> SetShelfChoiceAsync(string collectionId, Func<CollectionShelf.Choice, CollectionShelf.Choice> change, CancellationToken ct = default)
    {
        Dictionary<string, CollectionShelf.Choice> choices = [];
        await ChangeChoicesAsync(preferences =>
        {
            choices = CollectionShelf.Read(preferences["CustomPrefs"]?[CollectionShelf.Preference]);
            var changed = change(choices.GetValueOrDefault(collectionId) ?? new());
            if (changed.Empty) choices.Remove(collectionId); else choices[collectionId] = changed;
            if (preferences["CustomPrefs"] is not JsonObject custom) preferences["CustomPrefs"] = custom = [];
            custom[CollectionShelf.Preference] = CollectionShelf.Write(choices);
            return true;
        }, ct);
        return choices;
    }
    /// <summary>The titles this account said « Not my kind » to on « Surprise me » (<see cref="Discover.Surprise.Preference"/>).</summary>
    public async Task<List<int>> NotMyKindAsync(CancellationToken ct = default) =>
        Discover.Surprise.Read((await ChoicesAsync(ct))["CustomPrefs"]?[Discover.Surprise.Preference]);
    /// <summary>A title refused, or taken back by « Undo »; Mira's other preferences read just before and sent back whole.</summary>
    public async Task<List<int>> SetNotMyKindAsync(int key, bool refused, CancellationToken ct = default)
    {
        var text = "";
        await ChangeChoicesAsync(preferences =>
        {
            var kept = Discover.Surprise.Read(preferences["CustomPrefs"]?[Discover.Surprise.Preference]);
            if (preferences["CustomPrefs"] is not JsonObject custom) preferences["CustomPrefs"] = custom = [];
            text = refused ? Discover.Surprise.Refuse(kept, key) : Discover.Surprise.Forgive(kept, key);
            custom[Discover.Surprise.Preference] = text;
            return true;
        }, ct);
        return Discover.Surprise.Read(JsonValue.Create(text));
    }
    /// <summary>The ids of the collections holding a title; null when Jellyfin cannot say (404: older than 12.1).</summary>
    public async Task<HashSet<string>?> CollectionsOfAsync(string id, CancellationToken ct = default)
    {
        using var response = await GetJsonAsync($"Items/{Uri.EscapeDataString(id)}/Collections?userId={Connection.UserId}&enableImages=false", ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckAsync(response).ConfigureAwait(false);
        var found = await ReadJsonAsync<ItemsResult>(response.Content, ct).ConfigureAwait(false);
        return (found?.Items ?? []).Where(x => x.Type == "BoxSet").Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
    /// <summary>What this account may do with collections, read from its policy; none when Jellyfin does not say.</summary>
    public async Task<TitleCollections.Rights> CollectionRightsAsync(CancellationToken ct = default)
    {
        var me = await MeAsync(ct);
        if (!me.Ok) return TitleCollections.Rights.None;
        using var user = JsonDocument.Parse(me.Body);
        return user.RootElement.ValueKind == JsonValueKind.Object && user.RootElement.TryGetProperty("Policy", out var policy) ? TitleCollections.Rights.From(policy) : TitleCollections.Rights.None;
    }
    /// <summary>
    /// A new collection holding <paramref name="ids"/>: its id. The name is checked first against those already there
    /// (<see cref="TitleCollections.NameProblem"/>): Jellyfin would put a second collection of the same folder in the first's place.
    /// </summary>
    public async Task<string> CreateCollectionAsync(string name, IEnumerable<string> ids, CancellationToken ct = default)
    {
        var clean = TitleCollections.Clean(name);
        if (TitleCollections.NameProblem(clean, await CollectionsAsync(ct: ct)) is { } refusal) throw new UserInputException(refusal.Text);
        // Without titles, an empty collection (« Nouvelle collection » of the collections' page).
        var titles = string.Join(',', ids.Select(Uri.EscapeDataString));
        using var response = await _http.PostAsync($"Collections?name={Uri.EscapeDataString(clean)}{(titles.Length > 0 ? "&ids=" + titles : "")}", null, ct);
        await CheckCollectionAsync(response);
        using var made = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return made.RootElement.TryGetProperty("Id", out var id) && id.GetString() is { Length: > 0 } text ? text : throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin."));
    }
    /// <summary>Titles put in a collection, or taken out of it (the titles themselves stay where they are).</summary>
    public async Task SetInCollectionAsync(string collectionId, IEnumerable<string> ids, bool inside, CancellationToken ct = default)
    {
        var path = $"Collections/{Uri.EscapeDataString(collectionId)}/Items?ids={string.Join(',', ids.Select(Uri.EscapeDataString))}";
        using var response = inside ? await _http.PostAsync(path, null, ct) : await _http.DeleteAsync(path, ct);
        await CheckCollectionAsync(response);
    }
    /// <summary>
    /// A collection renamed (an administrator): its details as Jellyfin gives them, sent back with the new name, so that
    /// nothing else of it changes. Its folder keeps its first name.
    /// </summary>
    public async Task RenameCollectionAsync(string collectionId, string name, CancellationToken ct = default)
    {
        var clean = TitleCollections.Clean(name);
        if (TitleCollections.NameProblem(clean, await CollectionsAsync(ct: ct), collectionId) is { } refusal) throw new UserInputException(refusal.Text);
        var item = await CollectionAsync(collectionId, ct);
        item["Name"] = clean;
        using var content = new StringContent(item.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync($"Items/{Uri.EscapeDataString(collectionId)}", content, ct);
        await CheckCollectionAsync(response);
    }
    /// <summary>
    /// A collection deleted: its list and its folder in Jellyfin's data, never its titles. Jellyfin deletes anything by
    /// this route, files included: it is asked first what <paramref name="collectionId"/> is, and only a collection goes.
    /// </summary>
    public async Task DeleteCollectionAsync(string collectionId, CancellationToken ct = default)
    {
        await CollectionAsync(collectionId, ct);
        using var response = await _http.DeleteAsync($"Items/{Uri.EscapeDataString(collectionId)}", ct);
        await CheckCollectionAsync(response);
    }
    /// <summary>
    /// A refusal of Jellyfin said as one: this account may not manage collections (its rights changed since they were
    /// read), never « session expirée », which would sign it out.
    /// </summary>
    private Task CheckCollectionAsync(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Forbidden ? throw new UserInputException(TitleCollections.Refused) : CheckAsync(response);
    /// <summary>A collection's details as Jellyfin gives them; refused for anything else.</summary>
    private async Task<JsonObject> CollectionAsync(string collectionId, CancellationToken ct)
    {
        var item = await GetAsync<JsonObject>($"Items/{Uri.EscapeDataString(collectionId)}?userId={Connection.UserId}", ct);
        return item["Type"] is JsonValue type && type.TryGetValue<string>(out var kind) && kind == "BoxSet"
            ? item : throw new UserInputException(L("Ce n’est pas une collection : Mira n’y touche pas.", "This isn’t a collection: Mira leaves it alone."));
    }
    /// <summary>What Jellyfin decides for a device profile (<see cref="ServerStreams.Request"/>): the file as it is, or its conversion.</summary>
    public async Task<PlaybackInfo> PlaybackInfoAsync(string id, JsonObject request, CancellationToken ct = default)
    {
        using var content = new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync($"Items/{Uri.EscapeDataString(id)}/PlaybackInfo?userId={Connection.UserId}", content, ct);
        await CheckAsync(response);
        return await response.Content.ReadFromJsonAsync<PlaybackInfo>(Json.Options, ct) ?? throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin."));
    }
    /// <summary>
    /// The connection's speed to Jellyfin, in bits per second (« Qualité » on « Automatique », away from home): up to
    /// <paramref name="size"/> bytes, read for <paramref name="limit"/> at most once Jellyfin starts sending (the wait for
    /// its answer is not counted: on a fast line it would be most of a short download), as Mira web measures it. Throws
    /// when Jellyfin refuses (a 503 while it starts is not a slow line), does not answer within 5 s, or sends nothing.
    /// </summary>
    public async Task<double> BitrateTestAsync(int size = 4_000_000, int limit = 1500, CancellationToken ct = default)
    {
        using var answer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        answer.CancelAfter(TimeSpan.FromSeconds(5));
        using var response = await _http.GetAsync($"Playback/BitrateTest?size={size}", HttpCompletionOption.ResponseHeadersRead, answer.Token);
        await CheckAsync(response);
        answer.CancelAfter(Timeout.InfiniteTimeSpan);
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(ct);
        reading.CancelAfter(limit);
        var started = System.Diagnostics.Stopwatch.StartNew(); long bytes = 0;
        var buffer = new byte[64 * 1024];
        try
        {
            await using var body = await response.Content.ReadAsStreamAsync(reading.Token);
            for (int read; (read = await body.ReadAsync(buffer, reading.Token)) > 0;) bytes += read;
        }
        catch (OperationCanceledException) when (reading.IsCancellationRequested && !ct.IsCancellationRequested && bytes > 0) { }
        if (bytes == 0) throw new IOException(L("Jellyfin n’a rien envoyé.", "Jellyfin sent nothing."));
        return bytes * 8 / Math.Max(.05, started.Elapsed.TotalSeconds);
    }
    /// <summary>Ends Jellyfin's conversion of a play session at once (another quality, another track, the player closed).</summary>
    public async Task StopEncodingAsync(string playSessionId, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync($"Videos/ActiveEncodings?deviceId={Uri.EscapeDataString(Connection.DeviceId)}&playSessionId={Uri.EscapeDataString(playSessionId)}", ct);
    }
    /// <summary>An address Jellyfin gives (« /videos/…/master.m3u8 »), on this server, under its path when it has one.</summary>
    public Uri ServerUri(string path) => new(_http.BaseAddress!, path.TrimStart('/'));
    /// <summary>Typed intro/credits markers (Jellyfin 10.10+, filled by the server or a plugin such as Intro Skipper).</summary>
    public async Task<List<MediaSegment>> SegmentsAsync(string itemId, CancellationToken ct = default) =>
        (await GetAsync<MediaSegmentsResult>($"MediaSegments/{Uri.EscapeDataString(itemId)}" +
            "?includeSegmentTypes=Intro&includeSegmentTypes=Outro&includeSegmentTypes=Recap&includeSegmentTypes=Preview&includeSegmentTypes=Commercial", ct)).Items;
    /// <summary>
    /// What the player draws on its timeline: the chapters known to Jellyfin and its trickplay pictures, both returned by
    /// the single-item endpoint without extra fields.
    /// </summary>
    public async Task<TitleTimeline> TimelineAsync(string itemId, string? sourceId = null, CancellationToken ct = default)
    {
        var item = await GetAsync<TimelineHolder>($"Items/{Uri.EscapeDataString(itemId)}?userId={Connection.UserId}", ct);
        return new(item.Chapters ?? [], TrickplaySet.Pick(itemId, item.Trickplay, sourceId));
    }
    private sealed record TimelineHolder { public List<ChapterInfo>? Chapters { get; init; } public Dictionary<string, Dictionary<string, TrickplayInfo>>? Trickplay { get; init; } }
    /// <summary>One tile image of a title's trickplay pictures.</summary>
    public async Task<byte[]> TrickplayTileAsync(TrickplaySet set, int tile, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(set.TilePath(tile), ct);
        await CheckAsync(response);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
    public Uri StreamUri(string itemId, string sourceId) => new(_http.BaseAddress!,
        $"Videos/{Uri.EscapeDataString(itemId)}/stream?static=true&mediaSourceId={Uri.EscapeDataString(sourceId)}");
    public string AuthorizationHeader => _http.DefaultRequestHeaders.GetValues("Authorization").Single();
    /// <summary>
    /// Jellyfin's file of a title as it is (« Garder sur ce PC »), from <paramref name="from"/> bytes on when a previous
    /// try stopped there: 206 then, or 200 with the whole file when Jellyfin ignores the range. The caller reads and
    /// disposes the answer; HttpClient's time limit ends once its headers are in.
    /// </summary>
    public async Task<HttpResponseMessage> DownloadAsync(string itemId, long from, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"Items/{Uri.EscapeDataString(itemId)}/Download");
        if (from > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(from, null);
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        // 403: this account's policy forbids downloads, once Users/Me is served; refused too, Jellyfin does not let the
        // account in for now (a child's allowed hours), or its session is over: the copies wait, none is given up.
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            response.Dispose();
            var me = await MeAsync(ct, exact: true);
            throw Failure(me.Status, me.Refused) ?? new OfflineRefusedException();
        }
        if (from > 0 && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) return response;
        try { await CheckAsync(response); } catch { response.Dispose(); throw; }
        return response;
    }
    /// <summary>An external subtitle file of a title, in <paramref name="extension"/> (« srt », « ass »), converted by Jellyfin if needed.</summary>
    public async Task<byte[]> SubtitleFileAsync(string itemId, string sourceId, int index, string extension, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"Videos/{Uri.EscapeDataString(itemId)}/{Uri.EscapeDataString(sourceId)}/Subtitles/{index}/0/Stream.{extension}", ct);
        await CheckAsync(response);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
    // —— Titles recognized badly (TitleIdentity), for an administrator ——
    /// <summary>
    /// Every film and series this account sees, with what « Titres à corriger » judges (<see cref="TitleIdentity.Check"/>):
    /// each one even on a server that groups them into collections, whose films would otherwise never be checked.
    /// </summary>
    public async Task<List<MediaItem>> TitlesToCheckAsync(CancellationToken ct = default) =>
        (await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Movie,Series&fields={TitleIdentity.Fields}" +
            "&enableImageTypes=Primary&imageTypeLimit=1&enableUserData=false&sortBy=SortName&collapseBoxSetItems=false", ct)).Items;
    /// <summary>
    /// What Jellyfin's metadata sources propose for a film or series (TMDb and the others it has), searched by Jellyfin:
    /// its RemoteSearch, as its dashboard's « Identifier » does.
    /// </summary>
    public async Task<List<RemoteMatch>> FindMatchesAsync(MediaItem item, TitleIdentity.Query query, CancellationToken ct = default)
    {
        var ids = new JsonObject();
        foreach (var (key, value) in query.ProviderIds) ids[key] = value;
        var info = new JsonObject { ["Name"] = query.Name, ["ProviderIds"] = ids };
        if (query.Year is { } year) info["Year"] = year;
        var body = new JsonObject { ["SearchInfo"] = info, ["ItemId"] = item.Id, ["IncludeDisabledProviders"] = true };
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync($"Items/RemoteSearch/{(item.Type == "Series" ? "Series" : "Movie")}", content, ct);
        await CheckAsync(response);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) is JsonArray found ? [.. found.OfType<JsonObject>().Select(RemoteMatch.From).Where(x => x.Name.Length > 0)] : [];
    }
    /// <summary>
    /// Gives the title the proposal chosen: Jellyfin replaces its metadata and pictures with those of that title, then
    /// reads it again from its source before answering. False when it has not answered within Mira's time limit: a
    /// series with many episodes takes longer, and Jellyfin goes on without the answer.
    /// </summary>
    public async Task<bool> ApplyMatchAsync(string itemId, RemoteMatch match, CancellationToken ct = default)
    {
        using var content = new StringContent(match.Raw.ToJsonString(), Encoding.UTF8, "application/json");
        try
        {
            using var response = await _http.PostAsync($"Items/RemoteSearch/Apply/{Uri.EscapeDataString(itemId)}?replaceAllImages=true", content, ct);
            await CheckAsync(response);
            return true;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return false; }
    }
    /// <summary>« Actualiser les métadonnées »: Jellyfin reads the title again from its sources, filling what is missing (queued, it answers at once).</summary>
    public Task RefreshMetadataAsync(string itemId, CancellationToken ct = default) => FullRefreshAsync(itemId, images: true, ct);
    /// <summary>
    /// Jellyfin's FullRefresh of a title, through Mira's extension first: there a title with many extras is not read
    /// again with all its extras at once (Jellyfin analyses each in its own task, without limit: 47 ffprobe together on
    /// the Dell, 2026-11-18). An older extension, or none: Jellyfin's own.
    /// </summary>
    private async Task FullRefreshAsync(string itemId, bool images, CancellationToken ct)
    {
        using (var mira = await _http.PostAsync($"Mira/refresh/{Uri.EscapeDataString(itemId)}?images={(images ? "true" : "false")}", null, ct))
            if (mira.IsSuccessStatusCode) return;
        var mode = images ? "FullRefresh" : "Default";
        using var response = await _http.PostAsync($"Items/{Uri.EscapeDataString(itemId)}/Refresh?metadataRefreshMode=FullRefresh&imageRefreshMode={mode}&replaceAllMetadata=false&replaceAllImages=false", null, ct);
        await CheckAsync(response);
    }
    /// <summary>A proposal's poster, through Mira's extension (<see cref="TitleIdentity.ImagePath"/>); null without it (an older extension, none).</summary>
    public async Task<byte[]?> MatchImageAsync(string url, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(TitleIdentity.ImagePath(url), ct);
        return response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true
            ? await response.Content.ReadAsByteArrayAsync(ct) : null;
    }
    // —— Subtitles kept on Jellyfin (JellyfinSubtitles) ——
    /// <summary>
    /// Whether this account may add subtitles to Jellyfin: an administrator, or allowed to manage them. Null when Jellyfin
    /// does not say. Without the right, Mira's relay is asked once (GET Mira/torlink): for a « Can download » profile the
    /// extension gives « Manage subtitles » before it answers, so the policy is read again (a season's subtitles asked
    /// before the start's own call to the relay hid the button, 2026-12-01).
    /// </summary>
    public async Task<bool?> CanManageSubtitlesAsync(CancellationToken ct = default)
    {
        var known = await SubtitlePolicyAsync(ct);
        if (known != false) return known;
        using (var relay = await _http.GetAsync("Mira/torlink", ct)) { if (!relay.IsSuccessStatusCode) return false; }
        // The right may have been given just now: read again, never what was kept.
        return await SubtitlePolicyAsync(ct, exact: true);
    }
    private async Task<bool?> SubtitlePolicyAsync(CancellationToken ct, bool exact = false)
    {
        var me = await MeAsync(ct, exact);
        if (!me.Ok) return null;
        if (JsonNode.Parse(me.Body)?["Policy"] is not JsonObject policy) return null;
        return Flag(policy, "IsAdministrator") || Flag(policy, "EnableSubtitleManagement");
    }
    /// <summary>Whether this account may delete a subtitle file from Jellyfin, which only lets its administrators (« Manage subtitles » is not enough).</summary>
    public async Task<bool> CanDeleteSubtitlesAsync(CancellationToken ct = default) =>
        await MeAsync(ct) is { Ok: true } me && JsonNode.Parse(me.Body)?["Policy"] is JsonObject policy && Flag(policy, "IsAdministrator");
    /// <summary>
    /// Deletes a subtitle file beside a title from the server, for everyone. The file is looked for by its path in what
    /// Jellyfin lists now, just before: Jellyfin only takes a number, and another file added or deleted since the playback
    /// started moved them all. With it, the title's tracks as they are numbered afterwards.
    /// </summary>
    public async Task<(SubtitleDeleted Result, IReadOnlyList<MediaStream> Streams)> DeleteSubtitleAsync(string itemId, string? sourceId, string path, CancellationToken ct = default)
    {
        var sources = (await ItemAsync(itemId, ct)).MediaSources ?? [];
        var source = sources.FirstOrDefault(x => x.Id == sourceId) ?? MediaSource.Own(sources, itemId);
        IReadOnlyList<MediaStream> streams = source?.MediaStreams ?? [];
        if (streams.FirstOrDefault(s => s.Type == "Subtitle" && s.IsExternal && s.Path == path) is not { } file) return (SubtitleDeleted.Gone, streams);
        if (!BesideSubtitles.Deletable(streams, path)) return (SubtitleDeleted.NotDeleted, streams);
        // Another version of the title is an item of its own on Jellyfin, and the file is one of its.
        using var response = await _http.DeleteAsync($"Videos/{Uri.EscapeDataString(source is { Id.Length: > 0 } ? source.Id : itemId)}/Subtitles/{file.Index}", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return (SubtitleDeleted.Refused, streams);
        if (response.StatusCode == HttpStatusCode.InternalServerError) return (SubtitleDeleted.NotDeleted, streams);
        await CheckAsync(response);
        return (SubtitleDeleted.Deleted, await SinceAsync() ?? BesideSubtitles.Without(streams, file));
        // Jellyfin answers once it has read the title again: its own numbers, which one file gone does not always lower
        // (pictures in two files, .idx and .sub: the other is listed in its place). Worked out only when it cannot be read.
        async Task<IReadOnlyList<MediaStream>?> SinceAsync()
        {
            try { return await StreamsAsync(itemId, sourceId, ct) is { Count: > 0 } now && !now.Any(s => s.IsExternal && s.Path == path) ? now : null; }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or JsonException) { return null; }
        }
    }
    /// <summary>The subtitle extensions installed on Jellyfin (« Open Subtitles »); empty without one, or for an account that may not use them.</summary>
    public async Task<IReadOnlyList<string>> SubtitleProvidersAsync(CancellationToken ct = default)
    {
        if (await CanManageSubtitlesAsync(ct) != true) return [];
        using var response = await _http.GetAsync("Libraries/AvailableOptions?libraryContentType=movies", ct);
        if (!response.IsSuccessStatusCode) return [];
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))?["SubtitleFetchers"] is JsonArray fetchers
            ? fetchers.OfType<JsonObject>().Select(x => Field(x, "Name")).OfType<string>().ToList() : [];
    }
    /// <summary>What Jellyfin's subtitle extensions find for a title in a language (« fre »), sorted (<see cref="JellyfinSubtitles.Sort"/>).</summary>
    public async Task<IReadOnlyList<RemoteSubtitle>> SearchSubtitlesAsync(string itemId, string language, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"Items/{Uri.EscapeDataString(itemId)}/RemoteSearch/Subtitles/{Uri.EscapeDataString(language)}", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new HttpRequestException(JellyfinSubtitles.KeptText(SubtitleKept.Refused, null), null, response.StatusCode);
        await CheckAsync(response);
        var found = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonArray ?? [];
        return JellyfinSubtitles.Sort(found.OfType<JsonObject>().Select(x => JellyfinSubtitles.FromJellyfin(x, language)).OfType<RemoteSubtitle>());
    }
    /// <summary>
    /// Keeps a subtitle found by the search: fetched through Jellyfin, then sent back to it as a file
    /// (<see cref="KeepSubtitleAsync"/>). Jellyfin's own download (POST RemoteSearch/Subtitles/{id}) answers 204 even
    /// when it could not write the file.
    /// </summary>
    public async Task<SubtitleKept> KeepRemoteSubtitleAsync(string itemId, RemoteSubtitle subtitle, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"Providers/Subtitles/Subtitles/{Uri.EscapeDataString(subtitle.Id)}", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return SubtitleKept.Refused;
        // The provider could not give this result (an archive without this episode, a file gone from the site).
        if (response.StatusCode is HttpStatusCode.InternalServerError or HttpStatusCode.NotFound) return SubtitleKept.Unavailable;
        await CheckAsync(response);
        var data = await response.Content.ReadAsByteArrayAsync(ct);
        var format = JellyfinSubtitles.FormatOf(data, subtitle.Format, subtitle.Language);
        return await KeepSubtitleAsync(itemId, new SubtitleUpload(format, subtitle.Language.Length > 0 ? subtitle.Language : "und", subtitle.Forced, subtitle.HearingImpaired, data), ct);
    }
    /// <summary>
    /// Sends a subtitle file to Jellyfin, which keeps it for every device. Jellyfin writes it beside the video unless
    /// its library says otherwise (SaveSubtitlesWithMedia). When it cannot (500: a media folder it only reads, as a
    /// Mira install leaves them), the library of an administrator is switched to Jellyfin's own data and the file sent
    /// again: the next ones go there too.
    /// </summary>
    public async Task<SubtitleKept> KeepSubtitleAsync(string itemId, SubtitleUpload subtitle, CancellationToken ct = default)
    {
        var sent = await SendSubtitleAsync(itemId, subtitle, ct);
        if (sent is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return SubtitleKept.Refused;
        if (sent != HttpStatusCode.InternalServerError) return SubtitleKept.Kept;
        if (!await KeepSubtitlesInJellyfinDataAsync(itemId, ct)) return SubtitleKept.NotWritten;
        return await SendSubtitleAsync(itemId, subtitle, ct) switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => SubtitleKept.Refused,
            HttpStatusCode.InternalServerError => SubtitleKept.NotWritten,
            _ => SubtitleKept.KeptInJellyfinData,
        };
    }
    private async Task<HttpStatusCode> SendSubtitleAsync(string itemId, SubtitleUpload subtitle, CancellationToken ct)
    {
        var body = new JsonObject { ["Language"] = subtitle.Language, ["Format"] = subtitle.Format, ["IsForced"] = subtitle.Forced, ["IsHearingImpaired"] = subtitle.HearingImpaired, ["Data"] = Convert.ToBase64String(subtitle.Data) };
        using var response = await _http.PostAsJsonAsync($"Videos/{Uri.EscapeDataString(itemId)}/Subtitles", body, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.InternalServerError) return response.StatusCode;
        await CheckAsync(response);
        return response.StatusCode;
    }
    /// <summary>
    /// The library holding this title keeps the subtitles Jellyfin is given in its own data (SaveSubtitlesWithMedia off),
    /// its other options sent back as they were. False when it already does, or the account may not change it.
    /// </summary>
    private async Task<bool> KeepSubtitlesInJellyfinDataAsync(string itemId, CancellationToken ct)
    {
        var ancestors = await GetAsync<List<MediaItem>>($"Items/{Uri.EscapeDataString(itemId)}/Ancestors?userId={Connection.UserId}", ct);
        using var response = await _http.GetAsync("Library/VirtualFolders", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
        await CheckAsync(response);
        var folders = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonArray ?? [];
        var library = folders.OfType<JsonObject>().FirstOrDefault(x => Field(x, "ItemId") is { } id && ancestors.Any(a => a.Id == id));
        if (library?["LibraryOptions"] is not JsonObject options || !Flag(options, "SaveSubtitlesWithMedia")) return false;
        var changed = (JsonObject)options.DeepClone();
        changed["SaveSubtitlesWithMedia"] = false;
        using var saved = await _http.PostAsJsonAsync("Library/VirtualFolders/LibraryOptions", new JsonObject { ["Id"] = Field(library, "ItemId"), ["LibraryOptions"] = changed }, ct);
        if (saved.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
        await CheckAsync(saved);
        return true;
    }
    /// <summary>The address mpv reads a title's subtitle file from (with <see cref="AuthorizationHeader"/>), in its own format.</summary>
    public Uri SubtitleUri(string itemId, string sourceId, MediaStream subtitle) => new(_http.BaseAddress!,
        $"Videos/{Uri.EscapeDataString(itemId)}/{Uri.EscapeDataString(sourceId)}/Subtitles/{subtitle.Index}/0/Stream.{JellyfinSubtitles.Extension(subtitle.Codec)}");
    /// <summary>
    /// The same for a file added while its title plays (<see cref="NewSubtitles"/>), pictures in a file of their own
    /// included (.sup); null for one mpv can't be given (a VobSub is two files).
    /// </summary>
    public Uri? AddedSubtitleUri(string itemId, MediaSource source, MediaStream subtitle) =>
        !ServerStreams.Picture(subtitle) ? SubtitleUri(itemId, source.Id, subtitle) : ServerStreams.PictureFile(source, subtitle) is { } path ? ServerUri(path) : null;
    /// <summary>Whether Jellyfin serves the file at <paramref name="path"/>, its content left unread.</summary>
    internal async Task<bool> ServesAsync(string path, CancellationToken ct)
    {
        try { using var response = await _http.GetAsync(ServerUri(path), HttpCompletionOption.ResponseHeadersRead, ct); return response.IsSuccessStatusCode; }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException) { return false; }
    }
    /// <summary>A title's streams as Jellyfin lists them now: those of <paramref name="sourceId"/>, else of its own file (<see cref="MediaSource.Own"/>).</summary>
    public async Task<IReadOnlyList<MediaStream>> StreamsAsync(string itemId, string? sourceId, CancellationToken ct = default)
    {
        var sources = (await ItemAsync(itemId, ct)).MediaSources ?? [];
        return (sources.FirstOrDefault(x => x.Id == sourceId) ?? MediaSource.Own(sources, itemId))?.MediaStreams ?? [];
    }
    /// <summary>
    /// The subtitle file just kept on a title, once Jellyfin lists it (it reads the file about a second later): looked
    /// for every 1.5 s, null after <paramref name="timeout"/>.
    /// </summary>
    public async Task<MediaStream?> KeptSubtitleAsync(string itemId, string? sourceId, IReadOnlyList<MediaStream> before, TimeSpan timeout, string? language = null, string? format = null, CancellationToken ct = default)
    {
        var until = DateTimeOffset.UtcNow + timeout;
        while (true)
        {
            if (JellyfinSubtitles.Arrived(before, await StreamsAsync(itemId, sourceId, ct), language, format) is { } arrived) return arrived;
            if (DateTimeOffset.UtcNow >= until) return null;
            await Task.Delay(1500, ct);
        }
    }
    private static string? Field(JsonObject node, string name) => node[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    private static bool Flag(JsonObject node, string name) => node[name] is JsonValue value && value.TryGetValue<bool>(out var on) && on;
    public async Task ReportAsync(string kind, PlaybackReport report, CancellationToken ct = default)
    {
        if (kind == "watched") { await SetPlayedAsync(report.ItemId, true, ct); return; }
        var path = kind switch { "start" => "Sessions/Playing", "progress" => "Sessions/Playing/Progress", "stop" => "Sessions/Playing/Stopped", _ => throw new ArgumentException("Invalid report kind") };
        using var response = await _http.PostAsJsonAsync(path, report, Json.Options, ct);
        await CheckAsync(response);
    }
    /// <summary>
    /// Where a title resumes, the rest of its user data kept (checked on Jellyfin 12.1): 0 takes it out of
    /// « Reprendre » on every device.
    /// </summary>
    public async Task SetPlaybackPositionAsync(string id, long ticks, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync($"UserItems/{Uri.EscapeDataString(id)}/UserData?userId={Connection.UserId}", new { PlaybackPositionTicks = Math.Max(0, ticks) }, Json.Options, ct);
        await CheckAsync(response);
    }
    /// <summary>
    /// An account's state of a title (an administrator reads anyone's): « Remplacer par une meilleure version » copies it
    /// onto the new file. Null for an account that does not see the title's library (Jellyfin answers 404).
    /// </summary>
    public async Task<SavedUserData?> UserDataOfAsync(string id, string userId, CancellationToken ct = default)
    {
        JsonElement data;
        try { data = await GetAsync<JsonElement>($"UserItems/{Uri.EscapeDataString(id)}/UserData?userId={Uri.EscapeDataString(userId)}", ct); }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound) { return null; }
        bool Flag(string name) => data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
        long Number(string name) => data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : 0;
        return new(userId, Flag("Played"), (int)Math.Clamp(Number("PlayCount"), 0, int.MaxValue), Math.Max(0, Number("PlaybackPositionTicks")), Flag("IsFavorite"),
            data.TryGetProperty("LastPlayedDate", out var last) && last.ValueKind == JsonValueKind.String && last.TryGetDateTimeOffset(out var at) ? at : null,
            data.TryGetProperty("Likes", out var likes) && likes.ValueKind is JsonValueKind.True or JsonValueKind.False ? likes.GetBoolean() : null,
            data.TryGetProperty("Rating", out var rating) && rating.ValueKind == JsonValueKind.Number ? rating.GetDouble() : null);
    }
    /// <summary>That state written on another title: what is not known (null) is left as it is.</summary>
    public async Task SetUserDataAsync(string id, SavedUserData data, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync($"UserItems/{Uri.EscapeDataString(id)}/UserData?userId={Uri.EscapeDataString(data.UserId)}",
            new { data.Played, data.PlayCount, data.PlaybackPositionTicks, data.IsFavorite, data.LastPlayedDate, data.Likes, data.Rating }, Json.Options, ct);
        await CheckAsync(response);
    }
    /// <summary>Marks an item (or every episode of a series) as watched or not watched.</summary>
    public async Task SetPlayedAsync(string id, bool played, CancellationToken ct = default)
    {
        var path = $"UserPlayedItems/{Uri.EscapeDataString(id)}?userId={Connection.UserId}";
        using var response = played ? await _http.PostAsync(path, null, ct) : await _http.DeleteAsync(path, ct);
        await CheckAsync(response);
    }
    /// <summary>
    /// Library folders of the server, with their paths. Reading them needs administrator rights: null when the
    /// account may not, without ending the session (folders are then chosen in Réglages → TorLink).
    /// </summary>
    public async Task<List<VirtualFolder>?> VirtualFoldersAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Library/VirtualFolders", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        await CheckAsync(response);
        return await response.Content.ReadFromJsonAsync<List<VirtualFolder>>(Json.Options, ct) ?? [];
    }
    /// <summary>
    /// One more folder in the library <paramref name="library"/> (the folder must exist on Jellyfin's PC), without a scan:
    /// where a dead drive's titles come back (<see cref="RescueCatalog"/>). False when refused (not an administrator).
    /// </summary>
    public async Task<bool> AddLibraryFolderAsync(string library, string folder, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Library/VirtualFolders/Paths?refreshLibrary=false",
            new JsonObject { ["Name"] = library, ["PathInfo"] = new JsonObject { ["Path"] = folder } }, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
        await CheckAsync(response);
        return true;
    }
    /// <summary>
    /// Reports new or removed media paths, the same signal Jellyfin's own folder monitor produces
    /// (the server rescans them after its monitor delay). Optional: false when refused or unreachable.
    /// </summary>
    public async Task<bool> ReportMediaChangedAsync(IEnumerable<string> created, IEnumerable<string>? deleted = null, CancellationToken ct = default)
    {
        var updates = created.Select(x => new MediaUpdate(x, "Created")).Concat((deleted ?? []).Select(x => new MediaUpdate(x, "Deleted"))).ToArray();
        if (updates.Length == 0) return true;
        try
        {
            // Json.Options keeps Jellyfin's own property casing ("Updates", "Path", "UpdateType").
            using var response = await _http.PostAsJsonAsync("Library/Media/Updated", new MediaUpdates(updates), Json.Options, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested)) { return false; }
    }
    /// <summary>
    /// Asks Jellyfin to look through every library folder for new, changed or removed files, like « Analyser toutes
    /// les médiathèques » in its dashboard. False when this account may not: only an administrator can.
    /// </summary>
    public async Task<bool> ScanLibrariesAsync(CancellationToken ct = default)
    {
        using var response = await _http.PostAsync("Library/Refresh", null, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
        await CheckAsync(response);
        return true;
    }
    /// <summary>Jellyfin's library scan task: running or not, its progress (0 to 100), when it last ended. Null when unreadable (not an administrator).</summary>
    public async Task<LibraryScan?> LibraryScanAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("ScheduledTasks?isHidden=false", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        await CheckAsync(response);
        var tasks = await response.Content.ReadFromJsonAsync<List<ScheduledTask>>(Json.Options, ct) ?? [];
        return tasks.FirstOrDefault(x => x?.Key == "RefreshLibrary") is { } task
            ? new(task.State is "Running" or "Cancelling", task.CurrentProgressPercentage, task.LastExecutionResult?.EndTimeUtc) : null;
    }
    /// <summary>
    /// Scans the libraries and follows the scan to its end, reporting its progress from 0 to 1 (null before it
    /// starts). False when this account may not scan. A scan that does not start within <paramref name="startLimit"/>
    /// (queued behind another task) or whose progress cannot be read is not waited for.
    /// </summary>
    public async Task<bool> ScanAndWaitAsync(IProgress<double?>? progress, TimeSpan poll, TimeSpan startLimit, CancellationToken ct = default)
    {
        var before = await LibraryScanAsync(ct);
        if (!await ScanLibrariesAsync(ct)) return false;
        progress?.Report(null);
        var started = DateTime.UtcNow; var seen = false;
        while (DateTime.UtcNow - started < TimeSpan.FromMinutes(30))
        {
            await Task.Delay(poll, ct);
            if (await LibraryScanAsync(ct) is not { } scan) return true;
            if (scan.Running) { seen = true; progress?.Report(scan.Progress is { } p ? Math.Clamp(p / 100, 0, 1) : null); continue; }
            // Ended: seen running, or finished between two looks (a small library takes less than a second).
            if (seen || scan.LastEnded != before?.LastEnded || DateTime.UtcNow - started > startLimit) return true;
        }
        return true;
    }
    /// <summary>
    /// Whether Jellyfin gathers the films of a saga into a collection by itself at each library scan (« Ajouter
    /// automatiquement à une collection » of every film library, Jellyfin 10.9 and later, off by default): what the
    /// saga row of a film page needs. Null when Mira can neither tell nor change it: not an administrator, no film
    /// library, or a Jellyfin without the option.
    /// </summary>
    public async Task<bool?> SagasAsync(CancellationToken ct = default) =>
        await LibraryOptionsAsync(["movies"], ct) is { Count: > 0 } films && films.All(x => AutoCollections(x.Options) is not null)
            ? films.All(x => AutoCollections(x.Options) == true) : null;
    /// <summary>
    /// Turns that option on in every film library, sending back their other options as Jellyfin gave them. Jellyfin
    /// makes the sagas at its next scan. False when refused (only an administrator may).
    /// </summary>
    public async Task<bool> EnableSagasAsync(CancellationToken ct = default)
    {
        if (await LibraryOptionsAsync(["movies"], ct) is not { } films) return false;
        foreach (var (id, options) in films)
        {
            if (AutoCollections(options) != false) continue;
            var changed = (JsonObject)options!.DeepClone();
            changed["AutomaticallyAddToCollection"] = true;
            using var response = await _http.PostAsJsonAsync("Library/VirtualFolders/LibraryOptions", new JsonObject { ["Id"] = id, ["LibraryOptions"] = changed }, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
            await CheckAsync(response);
        }
        return true;
    }
    /// <summary>How many sagas (Jellyfin collections) this account sees.</summary>
    public async Task<int> SagaCountAsync(CancellationToken ct = default) =>
        (await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&includeItemTypes=BoxSet&recursive=true&limit=0", ct)).TotalRecordCount;
    private static bool? AutoCollections(JsonObject? options) =>
        options?["AutomaticallyAddToCollection"] is JsonValue value && value.TryGetValue<bool>(out var on) ? on : null;
    /// <summary>
    /// Whether Jellyfin makes the trickplay pictures (the timeline's previews) of every film and series library: their
    /// option « EnableTrickplayImageExtraction », off by default. Null as for <see cref="SagasAsync"/>.
    /// </summary>
    public async Task<bool?> TrickplayEnabledAsync(CancellationToken ct = default) =>
        await LibraryOptionsAsync(["movies", "tvshows"], ct) is { Count: > 0 } libraries && libraries.All(x => Trickplay(x.Options) is not null)
            ? libraries.All(x => Trickplay(x.Options) == true) : null;
    /// <summary>
    /// Turns that option on in every film and series library, their other options kept, the pictures made the light way
    /// (<see cref="LightTrickplay"/>), then, with <paramref name="now"/>, starts Jellyfin's task that makes them
    /// (« Generate Trickplay Images », run every night anyway, and for each new title after a scan). False when refused.
    /// </summary>
    public async Task<bool> EnableTrickplayAsync(bool now = true, CancellationToken ct = default)
    {
        using (var read = await _http.GetAsync("System/Configuration", ct))
        {
            if (read.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
            await CheckAsync(read);
            if (JsonNode.Parse(await read.Content.ReadAsStringAsync(ct)) is JsonObject configuration && LightTrickplay(configuration))
            {
                using var content = new StringContent(configuration.ToJsonString(), Encoding.UTF8, "application/json");
                using var saved = await _http.PostAsync("System/Configuration", content, ct);
                if (saved.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
                await CheckAsync(saved);
            }
        }
        if (await LibraryOptionsAsync(["movies", "tvshows"], ct) is not { } libraries) return false;
        foreach (var (id, options) in libraries)
        {
            if (Trickplay(options) != false) continue;
            var changed = (JsonObject)options!.DeepClone();
            changed["EnableTrickplayImageExtraction"] = true;
            using var response = await _http.PostAsJsonAsync("Library/VirtualFolders/LibraryOptions", new JsonObject { ["Id"] = id, ["LibraryOptions"] = changed }, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
            await CheckAsync(response);
        }
        if (now && await ScheduledTaskAsync("RefreshTrickplayImages", ct) is { Id: { } task, Running: false })
        {
            using var started = await _http.PostAsync($"ScheduledTasks/Running/{Uri.EscapeDataString(task)}", null, ct);
            await CheckAsync(started);
        }
        return true;
    }
    /// <summary>How far Jellyfin's trickplay task is (0 to 1, null before it says), or null when it is not running.</summary>
    public async Task<double?> TrickplayProgressAsync(CancellationToken ct = default) =>
        await ScheduledTaskAsync("RefreshTrickplayImages", ct) is { Running: true } task ? task.Progress ?? 0 : null;
    /// <summary>One of Jellyfin's scheduled tasks by its key: its id, whether it runs, how far, and when it last ended; null when refused or missing.</summary>
    private async Task<(string? Id, bool Running, double? Progress, string? Ended)?> ScheduledTaskAsync(string key, CancellationToken ct)
    {
        using var response = await _http.GetAsync("ScheduledTasks?isHidden=false", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        await CheckAsync(response);
        if (JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) is not JsonArray tasks) return null;
        var task = tasks.OfType<JsonObject>().FirstOrDefault(x => x["Key"] is JsonValue found && found.TryGetValue<string>(out var name) && name == key);
        if (task is null) return null;
        var running = task["State"] is JsonValue state && state.TryGetValue<string>(out var value) && value == "Running";
        var progress = task["CurrentProgressPercentage"] is JsonValue percent && percent.TryGetValue<double>(out var share) ? Math.Clamp(share / 100, 0, 1) : (double?)null;
        var ended = task["LastExecutionResult"] is JsonObject last && last["EndTimeUtc"] is JsonValue end && end.TryGetValue<string>(out var at) ? at : null;
        return (task["Id"] is JsonValue id && id.TryGetValue<string>(out var text) ? text : null, running, progress, ended);
    }
    /// <summary>
    /// Jellyfin's trickplay settings (<c>TrickplayOptions</c> of System/Configuration) made light for the server: only
    /// the video's key frames read (nothing decoded between them, many times faster), ffmpeg at Windows' idle priority
    /// on one thread, at the 320 px width Jellyfin makes by default. Left as they are when Jellyfin has none (before
    /// 10.9). Whether anything changed.
    /// </summary>
    public static bool LightTrickplay(JsonObject configuration)
    {
        if (configuration["TrickplayOptions"] is not JsonObject options) return false;
        var changed = false;
        void Set(string name, JsonNode value)
        {
            if (JsonNode.DeepEquals(options[name], value)) return;
            options[name] = value; changed = true;
        }
        Set("EnableKeyFrameOnlyExtraction", true);
        // As Jellyfin writes it: a name, or ProcessPriorityClass's number (Idle = 64).
        Set("ProcessPriority", options["ProcessPriority"] is JsonValue priority && priority.TryGetValue<int>(out _) ? 64 : "Idle");
        Set("ProcessThreads", 1);
        return changed;
    }
    /// <summary>
    /// Jellyfin's library scans made light for the PC it runs on (<see cref="LightScans"/>), in System/Configuration,
    /// its other settings kept. False when refused (not an administrator); true when nothing was left to change.
    /// </summary>
    public async Task<bool> LightenScansAsync(CancellationToken ct = default)
    {
        using var read = await _http.GetAsync("System/Configuration", ct);
        if (read.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
        await CheckAsync(read);
        if (JsonNode.Parse(await read.Content.ReadAsStringAsync(ct)) is not JsonObject configuration || !LightScans(configuration)) return true;
        using var content = new StringContent(configuration.ToJsonString(), Encoding.UTF8, "application/json");
        using var saved = await _http.PostAsync("System/Configuration", content, ct);
        if (saved.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
        await CheckAsync(saved);
        return true;
    }
    /// <summary>
    /// How many folders a scan reads and how many titles it analyses at once (<c>LibraryScanFanoutConcurrency</c>,
    /// <c>LibraryMetadataRefreshConcurrency</c>), set to <see cref="ScanConcurrency"/> when Jellyfin leaves them to
    /// itself (0 = one per processor core): a big pack placed at once otherwise starts one ffprobe per core on its
    /// extras, each holding its 1 GB probe (49 of them, 6.9 GB of memory, on a 16-core PC). A number someone chose is
    /// kept. Left as they are when Jellyfin has neither (before 10.9). Whether anything changed.
    /// </summary>
    public static bool LightScans(JsonObject configuration)
    {
        var changed = false;
        foreach (var name in (string[])["LibraryScanFanoutConcurrency", "LibraryMetadataRefreshConcurrency"])
        {
            if (configuration[name] is not JsonValue value || !value.TryGetValue<int>(out var count) || count > 0) continue;
            configuration[name] = ScanConcurrency; changed = true;
        }
        return changed;
    }
    /// <summary>Titles Jellyfin analyses at once on its own PC once Mira made its scans light.</summary>
    public const int ScanConcurrency = 2;
    private static bool? Trickplay(JsonObject? options) =>
        options?["EnableTrickplayImageExtraction"] is JsonValue value && value.TryGetValue<bool>(out var on) ? on : null;
    /// <summary>
    /// The film and series libraries with their folders, and whether each keeps its metadata beside the files
    /// (<see cref="MetadataBeside.Keeps"/>); null when refused (not an administrator).
    /// </summary>
    public async Task<List<(string Id, string[] Locations, bool? Keeps)>?> MetadataLibrariesAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Library/VirtualFolders", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        await CheckAsync(response);
        var folders = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonArray ?? [];
        return folders.OfType<JsonObject>().Where(x => x["CollectionType"] is JsonValue type && type.TryGetValue<string>(out var kind) && MetadataBeside.Kinds.Contains(kind) && x["ItemId"] is JsonValue)
            .Select(x => ((string)x["ItemId"]!, (x["Locations"] as JsonArray ?? []).OfType<JsonValue>().Select(l => l.TryGetValue<string>(out var path) ? path : "").Where(p => p.Length > 0).ToArray(),
                MetadataBeside.Keeps(x["LibraryOptions"] as JsonObject))).ToList();
    }
    /// <summary>
    /// Every film and series library keeps its metadata beside the files (<see cref="MetadataBeside.Kept"/>), their other
    /// options sent back as Jellyfin gave them. False when refused (only an administrator may).
    /// </summary>
    public async Task<bool> KeepMetadataBesideAsync(CancellationToken ct = default)
    {
        if (await LibraryOptionsAsync(MetadataBeside.Kinds, ct) is not { } libraries) return false;
        foreach (var (id, options) in libraries)
        {
            if (options is null || MetadataBeside.Kept(options) is not { } changed) continue;
            using var response = await _http.PostAsJsonAsync("Library/VirtualFolders/LibraryOptions", new JsonObject { ["Id"] = id, ["LibraryOptions"] = changed }, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
            await CheckAsync(response);
        }
        return true;
    }
    /// <summary>The films, series, seasons and episodes of one library with their file or folder, <paramref name="limit"/> from <paramref name="start"/>.</summary>
    public Task<ItemsResult> LibraryFilesAsync(string libraryId, int start, int limit, CancellationToken ct = default) => GetAsync<ItemsResult>(
        $"Items?parentId={Uri.EscapeDataString(libraryId)}&recursive=true&includeItemTypes=Movie,Series,Season,Episode&fields=Path&enableImages=false&enableUserData=false" +
        $"&sortBy=SortName&startIndex={start}&limit={limit}", ct);
    /// <summary>A title's images as Jellyfin keeps them: type, index (several backdrops) and the file it reads.</summary>
    public async Task<List<ItemImage>> ItemImagesAsync(string itemId, CancellationToken ct = default) =>
        await GetAsync<List<ItemImage>>($"Items/{Uri.EscapeDataString(itemId)}/Images", ct);
    /// <summary>
    /// One of a title's images given again to Jellyfin, as it is: saved again where its library says (beside the files,
    /// with SaveLocalMetadata), the old file deleted by Jellyfin. A backdrop is added after the others: the old one is
    /// for the caller to remove (<see cref="RemoveImageAsync"/>). False when Jellyfin no longer has it.
    /// </summary>
    public async Task<bool> SaveImageAgainAsync(string itemId, ItemImage image, CancellationToken ct = default)
    {
        var path = $"Items/{Uri.EscapeDataString(itemId)}/Images/{Uri.EscapeDataString(image.ImageType)}";
        using var read = await _http.GetAsync(path + $"/{image.ImageIndex ?? 0}", ct);
        if (read.StatusCode == HttpStatusCode.NotFound) return false;
        await CheckAsync(read);
        var type = read.Content.Headers.ContentType?.MediaType is { } media && media.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ? media : "image/jpeg";
        // Jellyfin reads an image sent to it as base64.
        using var content = new StringContent(Convert.ToBase64String(await read.Content.ReadAsByteArrayAsync(ct)), Encoding.ASCII);
        content.Headers.ContentType = new(type);
        using var saved = await _http.PostAsync(image.ImageType == "Backdrop" ? path : path + "/0", content, ct);
        await CheckAsync(saved);
        return true;
    }
    /// <summary>Removes one of a title's images (Jellyfin deletes its file).</summary>
    public async Task RemoveImageAsync(string itemId, string type, int index, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync($"Items/{Uri.EscapeDataString(itemId)}/Images/{Uri.EscapeDataString(type)}/{index}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return;
        await CheckAsync(response);
    }
    /// <summary>
    /// « Rechercher les métadonnées manquantes », as Jellyfin's dashboard asks it (a series with its seasons and
    /// episodes): what is known is kept, corrections by hand included, only what is missing is fetched, then the title
    /// is saved (its NFO, with SaveLocalMetadata). Queued: Jellyfin answers at once.
    /// </summary>
    public Task FillMissingMetadataAsync(string itemId, CancellationToken ct = default) => FullRefreshAsync(itemId, images: false, ct);
    /// <summary>The libraries of these kinds with their options, as Jellyfin's dashboard reads them; null when refused (not an administrator).</summary>
    private async Task<List<(string Id, JsonObject? Options)>?> LibraryOptionsAsync(string[] kinds, CancellationToken ct)
    {
        using var response = await _http.GetAsync("Library/VirtualFolders", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        await CheckAsync(response);
        var folders = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonArray ?? [];
        return folders.OfType<JsonObject>().Where(x => x["CollectionType"] is JsonValue type && type.TryGetValue<string>(out var kind) && kinds.Contains(kind) && x["ItemId"] is JsonValue)
            .Select(x => ((string)x["ItemId"]!, x["LibraryOptions"] as JsonObject)).ToList();
    }
    /// <summary>
    /// The kind of hardware Jellyfin converts with (HardwareAccelerationType: none, nvenc, qsv, amf…). Null when
    /// unreadable: not an administrator, or a Jellyfin without the setting.
    /// </summary>
    public async Task<string?> HardwareAccelerationAsync(CancellationToken ct = default) =>
        await EncodingSettingsAsync(ct) is { } encoding && encoding["HardwareAccelerationType"] is JsonValue value && value.TryGetValue<string>(out var kind) ? kind : null;
    /// <summary>
    /// Has Jellyfin convert with that kind of hardware, its encoder included, every other setting kept as it was
    /// (which codecs it decodes there among them: H.264 and VC-1 by default). False when refused.
    /// </summary>
    public async Task<bool> SetHardwareAccelerationAsync(string kind, CancellationToken ct = default)
    {
        if (await EncodingSettingsAsync(ct) is not { } encoding) return false;
        encoding["HardwareAccelerationType"] = kind;
        if (kind != GpuEncoding.None) encoding["EnableHardwareEncoding"] = true;
        using var content = new StringContent(encoding.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync("System/Configuration/encoding", content, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
        await CheckAsync(response);
        return true;
    }
    /// <summary>
    /// Whether Jellyfin converts a title with its settings as they are: the start of a film or an episode, made again
    /// in H.264 360p (never copied), read until <paramref name="enough"/> bytes, then stopped. A hardware it cannot open
    /// answers 500 at once (checked on 12.1 with nvenc and no card); one that gives up midway ends the stream short.
    /// Null when there is nothing to convert. An H.264 file is taken first: the card then decodes it too.
    /// </summary>
    public async Task<bool?> ConversionWorksAsync(TimeSpan limit, int enough = 256 * 1024, CancellationToken ct = default)
    {
        var result = await GetAsync<JsonElement>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Movie,Episode&mediaTypes=Video&sortBy=DateCreated&sortOrder=Descending&limit=20&fields=MediaStreams&enableImages=false&enableUserData=false", ct);
        if (!result.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Array) return null;
        var titles = items.EnumerateArray().Where(x => x.TryGetProperty("Id", out var id) && id.ValueKind == JsonValueKind.String).ToList();
        if (titles.Count == 0) return null;
        static bool H264(JsonElement item) => item.TryGetProperty("MediaStreams", out var streams) && streams.ValueKind == JsonValueKind.Array
            && streams.EnumerateArray().Any(s => s.TryGetProperty("Type", out var type) && type.ValueEquals("Video") && s.TryGetProperty("Codec", out var codec) && codec.ValueEquals("h264"));
        var title = titles.FirstOrDefault(H264) is { ValueKind: JsonValueKind.Object } h264 ? h264 : titles[0];
        var session = Guid.NewGuid().ToString("N");
        var stop = $"Videos/ActiveEncodings?deviceId={Uri.EscapeDataString(Connection.DeviceId)}&playSessionId={session}";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(limit);
        var answered = false;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"Videos/{title.GetProperty("Id").GetString()}/stream.ts?static=false&videoCodec=h264&audioCodec=aac&maxHeight=360&videoBitRate=1000000&audioBitRate=128000&maxAudioChannels=2&allowVideoStreamCopy=false&allowAudioStreamCopy=false&deviceId={Uri.EscapeDataString(Connection.DeviceId)}&playSessionId={session}");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            // FFmpeg failed to start. Anything else (starting, refused, session ended) is not the hardware's doing.
            if (response.StatusCode == HttpStatusCode.InternalServerError) return false;
            await CheckAsync(response);
            answered = true;
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var buffer = new byte[81920]; var read = 0;
            while (read < enough)
            {
                var count = await stream.ReadAsync(buffer, timeout.Token);
                if (count == 0) return false;
                read += count;
            }
            return true;
        }
        // Too slow to give its first bytes: not worth keeping. HttpClient's own limit lands here as well.
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
        // The stream cut once begun: FFmpeg stopped. Jellyfin out of reach before answering is not the card's doing.
        catch (Exception ex) when (answered && ex is HttpRequestException or IOException) { return false; }
        finally
        {
            try { using var stopped = await _http.DeleteAsync(stop, CancellationToken.None); }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }
        }
    }
    /// <summary>
    /// Jellyfin's version (« 12.1.0 »), from its public information (camelCase while it starts); null when it does not say.
    /// </summary>
    /// <summary>
    /// The server's own id (<see cref="Connection.ServerId"/>), for a session signed in before Mira kept it: read once
    /// from its public information, then kept in <see cref="Connection"/>. Null when it does not say.
    /// </summary>
    public async Task<string?> LearnServerIdAsync(CancellationToken ct = default)
    {
        if (Connection.ServerId is { Length: > 0 } known) return known;
        var info = await GetAsync<JsonElement>("System/Info/Public", ct);
        if (info.ValueKind != JsonValueKind.Object || !(info.TryGetProperty("Id", out var id) || info.TryGetProperty("id", out id)) || id.ValueKind != JsonValueKind.String || id.GetString() is not { Length: > 0 } text) return null;
        Connection = Connection with { ServerId = text };
        return text;
    }
    /// <summary>The server's name (ServerName of its public information), for a short home link that has none; null when it does not say.</summary>
    public async Task<string?> ServerNameAsync(CancellationToken ct = default)
    {
        var info = await GetAsync<JsonElement>("System/Info/Public", ct);
        if (info.ValueKind != JsonValueKind.Object || !(info.TryGetProperty("ServerName", out var name) || info.TryGetProperty("serverName", out name)) || name.ValueKind != JsonValueKind.String) return null;
        return name.GetString() is { Length: > 0 } text ? text.Trim() : null;
    }
    /// <summary>
    /// This account's proof key (<see cref="Connection.ServerProof"/>, <see cref="ServerProof"/>), given by Mira's
    /// extension to its session, then kept in <see cref="Connection"/>: without it, Jellyfin found at another address is
    /// never taken (ServerMove). Null when the extension does not give one (not installed, older than 0.9.15).
    /// </summary>
    public async Task<string?> LearnServerProofAsync(CancellationToken ct = default)
    {
        if (Connection.ServerProof is { Length: > 0 } known) return known;
        using var response = await _http.GetAsync("Mira/proof/key", ct);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 4096) return null;
        string? key;
        try
        {
            var answer = await response.Content.ReadFromJsonAsync<JsonElement>(Json.Options, ct);
            key = answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("key", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            if (key is null || Convert.FromBase64String(key).Length != 32) return null;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or NotSupportedException) { return null; }
        Connection = Connection with { ServerProof = key };
        return key;
    }
    public async Task<string?> ServerVersionAsync(CancellationToken ct = default)
    {
        var info = await GetAsync<JsonElement>("System/Info/Public", ct);
        return info.ValueKind == JsonValueKind.Object && (info.TryGetProperty("Version", out var version) || info.TryGetProperty("version", out version))
            && version.ValueKind == JsonValueKind.String && version.GetString() is { Length: > 0 } text ? text : null;
    }
    /// <summary>
    /// Who plays what on Jellyfin right now (<see cref="Viewers"/>): every session for an administrator, this account's
    /// own otherwise.
    /// </summary>
    public async Task<List<Viewer>> ViewersAsync(CancellationToken ct = default) =>
        Viewers.Parse(await GetAsync<JsonElement>("Sessions?activeWithinSeconds=960", ct), Connection.DeviceId);
    /// <summary>The titles played on Jellyfin right now, paused ones too, by id: every session's for an administrator.</summary>
    public async Task<HashSet<string>> PlayingIdsAsync(CancellationToken ct = default)
    {
        var sessions = await GetAsync<JsonElement>("Sessions?activeWithinSeconds=960", ct);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (sessions.ValueKind != JsonValueKind.Array) return ids;
        foreach (var session in sessions.EnumerateArray())
            if (session.TryGetProperty("NowPlayingItem", out var item) && item.ValueKind == JsonValueKind.Object && item.TryGetProperty("Id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } text)
                ids.Add(text);
        return ids;
    }
    /// <summary>
    /// Asks a session to stop (Jellyfin's Playstate Stop): only one whose WebSocket takes commands (CanStop) does,
    /// Mira web among them while it plays. False when refused.
    /// </summary>
    public async Task<bool> StopViewerAsync(string sessionId, CancellationToken ct = default)
    {
        using var response = await _http.PostAsync($"Sessions/{Uri.EscapeDataString(sessionId)}/Playing/Stop", null, ct);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return false;
        await CheckAsync(response);
        return true;
    }
    /// <summary>
    /// Your party: the link that brings anyone into this account's group (GET Mira/party; POST Mira/party/new with
    /// <paramref name="fresh"/>, the old one stopped). Null when the extension is older than it.
    /// </summary>
    public async Task<PartyLink?> PartyAsync(bool fresh = false, CancellationToken ct = default)
    {
        using var response = fresh ? await _http.PostAsync("Mira/party/new", null, ct) : await _http.GetAsync("Mira/party", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckInvitesAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<PartyLink>(ct) ?? throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin."));
    }
    /// <summary>
    /// Whose party a code is on this Jellyfin (GET Mira/party/&lt;code&gt;, JSON): their name, or null when it is not one
    /// of this server's (another Jellyfin's, or made anew since).
    /// </summary>
    public async Task<string?> PartyHostAsync(string code, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"Mira/party/{Uri.EscapeDataString(code)}");
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckAsync(response);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return body.RootElement.ValueKind == JsonValueKind.Object && body.RootElement.TryGetProperty("host", out var host) && host.ValueKind == JsonValueKind.String && host.GetString() is { Length: > 0 } name ? name : null;
    }
    /// <summary>
    /// A party of another Jellyfin, joined without an account there (POST Mira/guest/open; this client at that
    /// Jellyfin's address, with no session): a guest of its own for this device, named <paramref name="guest"/> in the
    /// group (« Invité » when empty). Its session reaches only the extension's gateway (<see cref="Together.GuestServer"/>):
    /// the host's groups, their title and its playback. The extension's refusal (link taken back, party full, too many
    /// tries) is a <see cref="RelayRefusedException"/> in its own words.
    /// </summary>
    public async Task<PartyGuest> OpenPartyAsync(string code, string guest, CancellationToken ct = default)
    {
        if (!Together.IsPartyCode(code)) throw new UserInputException(L("Ce lien de party n’est pas complet.", "This party link isn’t complete."));
        var body = new JsonObject { ["party"] = code, ["device"] = Connection.DeviceId, ["name"] = DeviceName, ["guest"] = guest.Trim() };
        using var response = await _http.PostAsync("Mira/guest/open", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        // An older extension, or none: no gateway, nothing of this Jellyfin opens without an account.
        if (response.StatusCode == HttpStatusCode.NotFound && response.Content.Headers.ContentType?.MediaType != "application/json")
            throw new NoGuestGatewayException(L("Ce Jellyfin n’accueille pas encore d’invités : la personne qui t’invite doit mettre Mira à jour.", "This Jellyfin doesn’t welcome guests yet: whoever invites you needs to update Mira."));
        await CheckInvitesAsync(response, ct);
        using var answer = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var root = answer.RootElement;
        string? Text(string name) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (Text("token") is not { Length: > 0 } token || Text("userId") is not { Length: > 0 } userId)
            throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin."));
        var connection = new Connection(Together.GuestServer(Connection.Server), userId, Text("userName") ?? guest, token, Connection.DeviceId);
        return new PartyGuest(connection, Text("host") ?? "");
    }
    /// <summary>« Inviter par lien » (an administrator): the links made, and the address they start with (GET Mira/invites).</summary>
    public async Task<GuestLinkList> GuestLinksAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Mira/invites", ct);
        await CheckInvitesAsync(response, ct);
        var list = await response.Content.ReadFromJsonAsync<GuestLinkList>(ct) ?? throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin."));
        return list with { Invites = list.Invites ?? [] };
    }
    /// <summary>A link taken back: its guest out at once, their account deleted. False when it was gone already.</summary>
    public async Task<bool> RemoveGuestLinkAsync(string id, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync($"Mira/invites/{Uri.EscapeDataString(id)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        await CheckInvitesAsync(response, ct);
        return true;
    }
    /// <summary>The address the links start with (Funnel's, https://…), or none: the list as it stands then.</summary>
    public async Task<GuestLinkList> SetGuestAddressAsync(string? address, CancellationToken ct = default)
    {
        using var response = await _http.PutAsJsonAsync("Mira/invites/address", new { address }, ct);
        await CheckInvitesAsync(response, ct);
        var list = await response.Content.ReadFromJsonAsync<GuestLinkList>(ct) ?? throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin."));
        return list with { Invites = list.Invites ?? [] };
    }
    /// <summary>
    /// « Sous-titres automatiques » (an administrator): the extension's settings (secrets said only as set), its journal
    /// in this Mira's language, the titles waiting (GET Mira/subtitles). Null when the extension is older than it.
    /// </summary>
    public async Task<AutoSubtitleState?> AutoSubtitlesAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Mira/subtitles", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckInvitesAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<AutoSubtitleState>(ct) ?? throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin."));
    }
    /// <summary>Changes the settings (the fields given; a secret given empty is cleared, one not given is kept): them as kept.</summary>
    public async Task<AutoSubtitleSettings> SetAutoSubtitlesAsync(System.Text.Json.Nodes.JsonObject changes, CancellationToken ct = default)
    {
        using var content = new StringContent(changes.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        using var response = await _http.PutAsync("Mira/subtitles/settings", content, ct);
        await CheckInvitesAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<AutoSubtitleSettings>(ct) ?? throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin."));
    }
    /// <summary>« Essayer les sources »: a search of each source turned on, and its account when one is set.</summary>
    public async Task<IReadOnlyList<AutoSubtitleSourceTry>> TestAutoSubtitlesAsync(CancellationToken ct = default)
    {
        using var response = await _http.PostAsync("Mira/subtitles/test", null, ct);
        await CheckInvitesAsync(response, ct);
        var answer = await response.Content.ReadFromJsonAsync<AutoSubtitleTries>(ct);
        return answer?.Sources ?? [];
    }
    /// <summary>« Chercher aussi pour ce qui est déjà là »: every title waits once per language; how many were added, how many wait.</summary>
    public async Task<(int Added, int Waiting)> QueueAutoSubtitlesAsync(CancellationToken ct = default)
    {
        using var response = await _http.PostAsync("Mira/subtitles/library", null, ct);
        await CheckInvitesAsync(response, ct);
        var answer = await response.Content.ReadFromJsonAsync<AutoSubtitleQueued>(ct);
        return (answer?.Added ?? 0, answer?.Waiting ?? 0);
    }
    /// <summary>The extension's refusals, in its words ({ error }, in this Mira's language), or in Mira's.</summary>
    private async Task CheckInvitesAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        string? error = null;
        try
        {
            using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (body.RootElement.ValueKind == JsonValueKind.Object && body.RootElement.TryGetProperty("error", out var value) && value.ValueKind == JsonValueKind.String) error = value.GetString();
        }
        catch (JsonException) { }
        if (!string.IsNullOrWhiteSpace(error)) throw new RelayRefusedException(error, response.StatusCode);
        if (GuestLinks.Refused(response.StatusCode) is { } refused) throw new RelayRefusedException(refused, response.StatusCode);
        await CheckAsync(response);
    }
    /// <summary>
    /// « Télécharger sur le PC serveur »: Mira for Windows' visit to the relay of the extension (POST Mira/torlink/agent),
    /// its report sent, its work back. No work with the status when the relay refuses: 403 (not an administrator) or
    /// 404 (an extension older than this Mira).
    /// </summary>
    public async Task<(AgentWork? Work, HttpStatusCode Status)> TorLinkExchangeAsync(AgentReport report, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Mira/torlink/agent", report, RemoteProtocol.Json, ct);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return (null, response.StatusCode);
        await CheckAsync(response);
        return (await response.Content.ReadFromJsonAsync<AgentWork>(RemoteProtocol.Json, ct) ?? throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin.")), response.StatusCode);
    }
    /// <summary>
    /// « Télécharger sur le PC serveur » from another PC (an administrator): what the PC of Jellyfin has under way, as
    /// Mira web reads it (GET Mira/torlink). The relay's refusals, in Mira's words: <see cref="RelayRefusedException"/>.
    /// </summary>
    /// <summary>
    /// The server PC as the relay last said, whichever screen asked (null before): « Play » and « Watch now » go as soon as any
    /// of them reads that Mira is closed there.
    /// </summary>
    public RelayAgent? ServerAgent { get; private set; }

    public async Task<RelayStatus> TorLinkStatusAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Mira/torlink", ct);
        await CheckRelayAsync(response, ct);
        var status = await response.Content.ReadFromJsonAsync<RelayStatus>(RemoteProtocol.Json, ct) ?? throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin."));
        // Its relay forgets the server PC when Jellyfin restarts, never the series that PC follows: Mira was opened there.
        ServerAgent = status.Agent ?? (status.Follows is { Count: > 0 } ? new RelayAgent("", false, default, false, null) : null);
        return status with
        {
            Agent = ServerAgent,
            Requests = status.Requests ?? [],
            Controls = status.Controls ?? [],
            Downloads = status.Downloads ?? [],
            Placed = [.. (status.Placed ?? []).Select(x => x with { Title = RemoteLines.PlacedTitle(x.Title) })]
        };
    }
    /// <summary>
    /// « Watch now » (<see cref="WatchNow"/>): results of <paramref name="search"/> to try in turn, an episode of a pack, the
    /// film's length when Jellyfin knows it: the id to follow with <see cref="LiveStateAsync"/>. Refused in Mira's words
    /// (<see cref="RelayRefusedException"/> or <see cref="JellyfinException"/>): no Mira with qBittorrent on the PC of Jellyfin.
    /// </summary>
    public async Task<string> LiveStartAsync(string search, IReadOnlyList<string> hits, int? season, int? episode, long? runtime, string? seriesId, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Mira/live", new { search, hits, season, episode, runtime, seriesId }, RemoteProtocol.Json, ct);
        return await RelayIdAsync(response, ct);
    }
    /// <summary>A « Watch now » of releases found on the PC of Jellyfin itself (an administrator's Mira there, its magnets in hand).</summary>
    public async Task<string> LiveStartAsync(IReadOnlyList<LiveRelease> releases, int? season, int? episode, long? runtime, string? seriesId, string? kind, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Mira/live", new { releases, season, episode, runtime, seriesId, kind }, RemoteProtocol.Json, ct);
        return await RelayIdAsync(response, ct);
    }
    /// <summary>
    /// A « Watch now » of a download already under way on the PC of Jellyfin (its info hash, as the downloads list gives it);
    /// an episode of a pack: <paramref name="season"/>, <paramref name="episode"/>.
    /// </summary>
    public async Task<string> LiveStartDownloadAsync(string download, int? season, int? episode, long? runtime, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Mira/live", new { download, season, episode, runtime }, RemoteProtocol.Json, ct);
        return await RelayIdAsync(response, ct);
    }
    /// <summary>Where a « Watch now » stands; null once the relay forgot it (Jellyfin restarted).</summary>
    public async Task<LiveState?> LiveStateAsync(string id, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"Mira/live/{Uri.EscapeDataString(id)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckRelayAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<LiveState>(RemoteProtocol.Json, ct);
    }
    /// <summary>
    /// next (the following release), stop (given up before it played), keep (it downloads on into the library) or delete
    /// (<see cref="LiveDeleteAsync"/>); false when it can't any more, or when the extension doesn't know that order.
    /// </summary>
    public async Task<bool> LiveOrderAsync(string id, string action, CancellationToken ct = default)
    {
        using var response = await _http.PostAsync($"Mira/live/{Uri.EscapeDataString(id)}/{action}", null, ct);
        if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NotFound) return false;
        await CheckRelayAsync(response, ct);
        return true;
    }
    /// <summary>« Stop and delete »: removed with its files, whoever added it. An extension up to 0.9.34 only knows « stop ».</summary>
    public async Task<bool> LiveDeleteAsync(string id, CancellationToken ct = default) => await LiveOrderAsync(id, "delete", ct) || await LiveOrderAsync(id, "stop", ct);
    /// <summary>The address mpv reads a « Watch now » from (with <see cref="AuthorizationHeader"/>): only what has arrived.</summary>
    public Uri LiveFileUri(string id) => new(_http.BaseAddress!, $"Mira/live/{Uri.EscapeDataString(id)}/file");
    /// <summary>Mira for Windows on the PC of Jellyfin: its « Watch now » report out, the work back; null when the relay refuses (an older extension, not an administrator).</summary>
    public async Task<LiveAgentWork?> LiveExchangeAsync(LiveAgentReport report, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Mira/live/agent", report, RemoteProtocol.Json, ct);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed) return null;
        await CheckAsync(response);
        return await response.Content.ReadFromJsonAsync<LiveAgentWork>(RemoteProtocol.Json, ct);
    }
    /// <summary>A search the PC of Jellyfin runs with TorLink: its id, to follow with <see cref="TorLinkSearchStateAsync"/>.</summary>
    public async Task<string> TorLinkSearchAsync(string query, string category, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Mira/torlink/search", new { query, category }, RemoteProtocol.Json, ct);
        return await RelayIdAsync(response, ct);
    }
    /// <summary>Where a search stands (waiting, running, done with its results, failed); null once the relay forgot it.</summary>
    public async Task<RelaySearch?> TorLinkSearchStateAsync(string id, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"Mira/torlink/search/{Uri.EscapeDataString(id)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckRelayAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<RelaySearch>(RemoteProtocol.Json, ct);
    }
    /// <summary>
    /// A result of a search, sent to the PC of Jellyfin (its magnet link stays with the relay): the request's id.
    /// <paramref name="replace"/>: the film or episode whose file it replaces (« Remplacer par une meilleure version »).
    /// </summary>
    public async Task<string> TorLinkRequestAsync(string search, RelayHit hit, CancellationToken ct = default, string? replace = null)
    {
        using var response = await _http.PostAsJsonAsync("Mira/torlink/requests", new { search, result = hit.Id, name = hit.Name, size = hit.Size, replace }, RemoteProtocol.Json, ct);
        return await RelayIdAsync(response, ct);
    }
    /// <summary>
    /// A result asked from a series' page (« Télécharger les manquants »): placed in that series, the season and episodes given
    /// (none: the whole season). The request's id; refused by an extension or a Mira on the PC of Jellyfin of 0.9.7 or before.
    /// </summary>
    public async Task<string> TorLinkMissingAsync(string search, RelayHit hit, MissingPlace missing, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Mira/torlink/requests", new { search, result = hit.Id, name = hit.Name, size = hit.Size, missing }, RemoteProtocol.Json, ct);
        return await RelayIdAsync(response, ct);
    }
    /// <summary>A .torrent (a private tracker's), sent to the qBittorrent of the PC of Jellyfin: the request's id.</summary>
    public async Task<string> TorLinkTorrentAsync(byte[] torrent, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Mira/torlink/requests", new { torrent = Convert.ToBase64String(torrent) }, RemoteProtocol.Json, ct);
        return await RelayIdAsync(response, ct);
    }
    /// <summary>
    /// A pasted magnet link, sent to the PC of Jellyfin: the request's id. <paramref name="files"/>: of a link read before
    /// (<see cref="TorLinkLookAsync"/>), the indexes of the files to download; null: all of them.
    /// </summary>
    public async Task<string> TorLinkRequestAsync(string magnet, CancellationToken ct = default, IReadOnlyList<int>? files = null)
    {
        using var response = files is null
            ? await _http.PostAsJsonAsync("Mira/torlink/requests", new { magnet }, RemoteProtocol.Json, ct)
            : await _http.PostAsJsonAsync("Mira/torlink/requests", new { magnet, files }, RemoteProtocol.Json, ct);
        return await RelayIdAsync(response, ct);
    }
    /// <summary>
    /// « Coller un lien magnet »: the PC of Jellyfin reads what a pasted link holds (its qBittorrent asks the link's peers),
    /// nothing downloaded yet: the reading's id, to follow with <see cref="TorLinkLookStateAsync"/>. Refused (a
    /// <see cref="JellyfinException"/>) when no Mira there knows how: the window then proposes from the link's name alone.
    /// </summary>
    public async Task<string> TorLinkLookAsync(string magnet, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Mira/torlink/look", new { magnet }, RemoteProtocol.Json, ct);
        return await RelayIdAsync(response, ct);
    }
    /// <summary>Where a reading stands: waiting, running, done (name, files, place), silent or failed; null once forgotten.</summary>
    public async Task<RelayLook?> TorLinkLookStateAsync(string id, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"Mira/torlink/look/{Uri.EscapeDataString(id)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckRelayAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<RelayLook>(RemoteProtocol.Json, ct);
    }
    /// <summary>A request not yet taken by the PC, withdrawn: true; false when the PC has it already; null when it is gone.</summary>
    public async Task<bool?> TorLinkCancelAsync(string id, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync($"Mira/torlink/requests/{Uri.EscapeDataString(id)}", ct);
        if (response.StatusCode == HttpStatusCode.Conflict) return false;
        if (response.StatusCode == HttpStatusCode.NotFound && await HasRelayAsync(ct)) return null;
        await CheckRelayAsync(response, ct);
        return true;
    }
    /// <summary>pause, resume or delete (its files with it) a download TorLink has on the PC of Jellyfin.</summary>
    public async Task TorLinkControlAsync(string id, string action, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Mira/torlink/control", new { id, action }, RemoteProtocol.Json, ct);
        await RelayIdAsync(response, ct);
    }
    /// <summary>« Suivre une série »: the series followed (GET Mira/torlink/follows), what the PC of Jellyfin found and chose for each.</summary>
    public async Task<List<RelayFollow>> TorLinkFollowsAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Mira/torlink/follows", ct);
        await CheckRelayAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<List<RelayFollow>>(RemoteProtocol.Json, ct) ?? [];
    }
    /// <summary>A series of Jellyfin followed, or its name searched changed (<paramref name="query"/> null: its own): the follow's id.</summary>
    public async Task<string> TorLinkFollowAsync(string seriesId, string name, string? query, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync("Mira/torlink/follows", new { seriesId, name, query }, RemoteProtocol.Json, ct);
        return await RelayIdAsync(response, ct);
    }
    /// <summary>No longer followed: its releases not yet sent go too.</summary>
    public async Task TorLinkUnfollowAsync(string id, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync($"Mira/torlink/follows/{Uri.EscapeDataString(id)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound && await HasRelayAsync(ct)) return;
        await CheckRelayAsync(response, ct);
    }
    /// <summary>« Chercher maintenant »: checked at the next visit of the PC of Jellyfin.</summary>
    public async Task TorLinkCheckFollowAsync(string id, CancellationToken ct = default)
    {
        using var response = await _http.PostAsync($"Mira/torlink/follows/{Uri.EscapeDataString(id)}/check", null, ct);
        await CheckRelayAsync(response, ct);
    }
    private async Task<string> RelayIdAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await CheckRelayAsync(response, ct);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return body.RootElement.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } text ? text : throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin."));
    }
    /// <summary>
    /// Whether this account reaches TorLink's relay (GET Mira/torlink): an administrator, or an account an administrator
    /// let download (« Can download »). False when Jellyfin refuses it (403) or has no relay (404); null otherwise.
    /// </summary>
    public async Task<bool?> CanUseRelayAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Mira/torlink", ct);
        return response.IsSuccessStatusCode ? true : response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound ? false : null;
    }
    /// <summary>
    /// Whether this account has the download options (ogsas, 2026-12-01: « Can download » gives every one of them): an
    /// administrator, or an account TorLink's relay answers. Null when Jellyfin does not say.
    /// </summary>
    public async Task<bool?> CanDownloadAsync(CancellationToken ct = default) => await IsAdministratorAsync(ct) switch
    {
        true => true,
        false => await CanUseRelayAsync(ct),
        null => null,
    };
    /// <summary>A 404 of a request is the request gone, not the relay missing, when the relay itself answers.</summary>
    private async Task<bool> HasRelayAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync("Mira/torlink", ct);
        return response.IsSuccessStatusCode;
    }
    /// <summary>
    /// 403 (not an administrator: never « session expirée ») and 404 (an extension without the relay) in Mira's words;
    /// 400 with the relay's own reason; the rest as any answer of Jellyfin.
    /// </summary>
    private async Task CheckRelayAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (RemoteLines.Refused(response.StatusCode) is { } refused) throw new RelayRefusedException(refused, response.StatusCode);
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            string? error = null;
            try
            {
                using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                if (body.RootElement.ValueKind == JsonValueKind.Object && body.RootElement.TryGetProperty("error", out var value) && value.ValueKind == JsonValueKind.String) error = value.GetString();
            }
            catch (JsonException) { }
            throw new RelayRefusedException(string.IsNullOrWhiteSpace(error) ? L("Le PC serveur a refusé cette demande.", "The server PC refused this request.") : error, response.StatusCode);
        }
        await CheckAsync(response);
    }
    /// <summary>
    /// The « Lecture impossible » reports Mira web left in Jellyfin's logs (<see cref="PlaybackFailures"/>), the latest
    /// first; null when this account may not read the logs (an administrator only).
    /// </summary>
    public async Task<List<PlaybackFailure>?> PlaybackFailuresAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("System/Logs", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return null;
        await CheckAsync(response);
        var files = await response.Content.ReadFromJsonAsync<List<LogFile>>(Json.Options, ct) ?? [];
        var found = new List<PlaybackFailure>();
        foreach (var file in files.Where(x => PlaybackFailures.IsMira(x.Name) && x.Size <= PlaybackFailures.MaxSize).OrderByDescending(x => x.DateModified).Take(PlaybackFailures.Shown))
        {
            using var log = await _http.GetAsync($"System/Logs/Log?name={Uri.EscapeDataString(file.Name)}", ct);
            // Gone meanwhile (Jellyfin deletes its old logs): the others still show.
            if (log.StatusCode == HttpStatusCode.NotFound) continue;
            await CheckAsync(log);
            if (PlaybackFailures.Parse(await log.Content.ReadAsStringAsync(ct)) is { } failure) found.Add(failure);
        }
        return found;
    }
    private async Task<JsonObject?> EncodingSettingsAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync("System/Configuration/encoding", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return null;
        await CheckAsync(response);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonObject;
    }
    /// <summary>The ffmpeg Jellyfin converts with, as its settings name it (an administrator); null when unknown.</summary>
    public async Task<string?> EncoderPathAsync(CancellationToken ct = default)
    {
        if (await EncodingSettingsAsync(ct) is not { } encoding) return null;
        foreach (var name in new[] { "EncoderAppPathDisplay", "EncoderAppPath" })
            if (encoding[name] is JsonValue value && value.TryGetValue<string>(out var path) && path.Length > 0) return path;
        return null;
    }
    /// <summary>Jellyfin's accounts, the hidden ones too, as an administrator sees them; null when this account may not.</summary>
    public async Task<List<AuthUser>?> UsersAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Users", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        await CheckAsync(response);
        return await response.Content.ReadFromJsonAsync<List<AuthUser>>(Json.Options, ct) ?? [];
    }
    /// <summary>
    /// « Ajouter un ami »: a new account with its own password, which sees only <paramref name="folders"/> and
    /// downloads nothing (Friends.Policy). Never left as Jellyfin makes it (every library, downloads): removed again
    /// when its policy cannot be set. A name Jellyfin refuses (taken, or a sign it does not take) is said in words.
    /// </summary>
    public async Task<AuthUser> CreateFriendAsync(string name, string password, IReadOnlyCollection<string> folders, CancellationToken ct = default)
    {
        if (folders.Count == 0) throw new UserInputException(L("Choisis au moins une bibliothèque à partager.", "Choose at least one library to share."));
        using var created = await _http.PostAsJsonAsync("Users/New", new { Name = name, Password = password }, ct);
        if (created.StatusCode == HttpStatusCode.BadRequest)
            throw new UserInputException(L($"Jellyfin refuse le nom « {name} » : il est déjà pris, ou contient un signe qu’il n’accepte pas.", $"Jellyfin refuses the name “{name}”: it’s already taken, or has a character it doesn’t accept."));
        await CheckAsync(created);
        var user = await created.Content.ReadFromJsonAsync<AuthUser>(Json.Options, ct) ?? throw new IOException(L("Jellyfin n’a pas donné le compte créé.", "Jellyfin didn’t return the account it made."));
        try
        {
            using var read = await _http.GetAsync($"Users/{Uri.EscapeDataString(user.Id)}", ct);
            await CheckAsync(read);
            var policy = (JsonNode.Parse(await read.Content.ReadAsStringAsync(ct)) as JsonObject)?["Policy"] as JsonObject
                ?? throw new IOException(L("Jellyfin n’a pas donné les droits du compte créé.", "Jellyfin didn’t return the new account’s permissions."));
            using var content = new StringContent(Friends.Policy(policy, folders).ToJsonString(), Encoding.UTF8, "application/json");
            using var set = await _http.PostAsync($"Users/{Uri.EscapeDataString(user.Id)}/Policy", content, ct);
            // A policy written (the new account's, never this one's): what was kept of Users/Me goes all the same.
            ForgetMe();
            await CheckAsync(set);
        }
        catch
        {
            // Even when Mira is closing: an account that sees everything must not stay behind.
            try { using var removed = await _http.DeleteAsync($"Users/{Uri.EscapeDataString(user.Id)}", CancellationToken.None); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { }
            throw;
        }
        return user;
    }
    /// <summary>
    /// Mira's display preferences of this account, where « Tes choix gardés sur ton Jellyfin » are kept
    /// (<see cref="AccountChoices"/>): Jellyfin's whole answer, sent back whole with the change (it keeps only what it is sent).
    /// </summary>
    public async Task<JsonObject> ChoicesAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(ChoicesPath, ct);
        await CheckAsync(response);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonObject ?? throw new IOException(L("Réponse Jellyfin vide.", "Empty answer from Jellyfin."));
    }
    public async Task SaveChoicesAsync(JsonObject preferences, CancellationToken ct = default)
    {
        using var content = new StringContent(preferences.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(ChoicesPath, content, ct);
        await CheckAsync(response);
    }
    /// <summary>
    /// Mira's preferences read, changed by <paramref name="change"/> (false: nothing to send) and sent back whole, one change
    /// at a time on this client: two changes crossing each other (« Not my kind » twice quickly, a collection's choice while
    /// the choices are synced) each sent back what it had read, and the second erased the first (C1-3). Two devices writing
    /// at the same instant still can: Jellyfin has no conditional write.
    /// </summary>
    public async Task ChangeChoicesAsync(Func<JsonObject, bool> change, CancellationToken ct = default)
    {
        await _choicesGate.WaitAsync(ct);
        try
        {
            var preferences = await ChoicesAsync(ct);
            if (change(preferences)) await SaveChoicesAsync(preferences, ct);
        }
        finally { _choicesGate.Release(); }
    }
    private readonly SemaphoreSlim _choicesGate = new(1, 1);
    private string ChoicesPath => $"DisplayPreferences/{AccountChoices.DisplayPreferences}?userId={Uri.EscapeDataString(Connection.UserId)}&client={AccountChoices.DisplayPreferences}";
    // —— This account as Jellyfin says it (Users/Me): its rights, its photo ——
    /// <summary>How long one answer of Users/Me serves every reader (<see cref="MeAsync"/>).</summary>
    public TimeSpan MeKept { get; init; } = TimeSpan.FromSeconds(30);
    private readonly object _meGate = new();
    private Task<MeAnswer>? _me;
    /// <summary>An answer of Users/Me: <paramref name="Refused"/> as <see cref="RefusesDevice"/> says; <paramref name="At"/> in <see cref="Environment.TickCount64"/>.</summary>
    private sealed record MeAnswer(HttpStatusCode Status, bool Refused, string Body, long At)
    {
        public bool Ok => (int)Status is >= 200 and <= 299;
    }
    /// <summary>
    /// Users/Me, asked once for all its readers (rights to collections and subtitles, administrator, photo: 4 to 8 times in
    /// the first seconds before 2026-12-06): one request at a time, a good answer kept <see cref="MeKept"/>. An error is
    /// never kept; a 401, a sign-in, a photo or a policy changed drop what was. <paramref name="exact"/>: asked again
    /// whatever was kept (the session's check, the security page, a right just given). The request is not bound to one
    /// reader: each waits with its own token, and the client's disposal ends it.
    /// </summary>
    private Task<MeAnswer> MeAsync(CancellationToken ct, bool exact = false)
    {
        Task<MeAnswer> asked;
        lock (_meGate)
        {
            if (exact || _me is not { } kept || kept.IsFaulted || kept.IsCanceled
                || kept.IsCompletedSuccessfully && (!kept.Result.Ok || Environment.TickCount64 - kept.Result.At >= MeKept.TotalMilliseconds))
            {
                _me = ReadMeAsync();
                // Its readers may all have stopped waiting: a failure nobody awaits is not a fault to write down.
                _ = _me.ContinueWith(static failed => failed.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            asked = _me;
        }
        return asked.WaitAsync(ct);
    }
    private async Task<MeAnswer> ReadMeAsync()
    {
        var session = AuthorizationHeader;
        using var response = await _http.GetAsync("Users/Me").ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized) { Volatile.Write(ref _overSaid, Environment.TickCount64); _over = session; }
        else if (response.IsSuccessStatusCode) _over = null;
        return new(response.StatusCode, RefusesDevice(response), await response.Content.ReadAsStringAsync().ConfigureAwait(false), Environment.TickCount64);
    }
    private void ForgetMe() { lock (_meGate) _me = null; }
    /// <summary>
    /// Whether Jellyfin still knows this session's token: false only on its 401 to Users/Me, which any account may ask
    /// (a 403 elsewhere is a right this account lacks, not a session that ended). Always asked now.
    /// </summary>
    public async Task<bool> SessionValidAsync(CancellationToken ct = default) => (await MeAsync(ct, exact: true)).Status != HttpStatusCode.Unauthorized;
    /// <summary>
    /// Whether Jellyfin serves its pages: false while it starts (its 503 to all but its ping, 9 s after its WebSocket opens
    /// on 10.10 and 10.11). A refusal is an answer. Always asked now.
    /// </summary>
    public async Task<bool> ReadyAsync(CancellationToken ct = default) => (await MeAsync(ct, exact: true)).Status != HttpStatusCode.ServiceUnavailable;
    /// <summary>
    /// The account's new name when Jellyfin's administrator renamed it, given to <see cref="Connection"/> with it; null
    /// while it is the same, or when Jellyfin does not say. The session stays good under its old name, and « Watch
    /// together » looked for this account by that name in its own group.
    /// </summary>
    public async Task<string?> RenamedAsync(CancellationToken ct = default)
    {
        var me = await MeAsync(ct);
        if (!me.Ok) return null;
        using var user = JsonDocument.Parse(me.Body); var root = user.RootElement;
        static string? Text(JsonElement json, string name) => json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (root.ValueKind != JsonValueKind.Object || Text(root, "Id") != Connection.UserId || Text(root, "Name") is not { Length: > 0 } name || name == Connection.UserName) return null;
        Connection = Connection with { UserName = name };
        return name;
    }
    /// <summary>
    /// Whether this account administers Jellyfin (its policy): only an administrator installs Mira web or lets
    /// Tailscale in. Null when Jellyfin does not say.
    /// </summary>
    /// <param name="exact">Asked of Jellyfin now, never what <see cref="MeAsync"/> kept: the security page.</param>
    public async Task<bool?> IsAdministratorAsync(CancellationToken ct = default, bool exact = false)
    {
        var me = await MeAsync(ct, exact);
        if (!me.Ok) return null;
        using var user = JsonDocument.Parse(me.Body);
        return user.RootElement.ValueKind == JsonValueKind.Object && user.RootElement.TryGetProperty("Policy", out var policy) && policy.ValueKind == JsonValueKind.Object
            && policy.TryGetProperty("IsAdministrator", out var admin) && admin.ValueKind is JsonValueKind.True or JsonValueKind.False ? admin.GetBoolean() : null;
    }
    /// <summary>
    /// Whether Jellyfin lets in devices on Tailscale: its access from elsewhere is on, or Tailscale's range counts as
    /// local. Null when its network settings cannot be read (not an administrator).
    /// </summary>
    public async Task<bool?> TailnetAllowedAsync(CancellationToken ct = default)
    {
        if (await NetworkSettingsAsync(ct) is not { } network) return null;
        return network["EnableRemoteAccess"] is JsonValue remote && remote.TryGetValue<bool>(out var on) && on || Subnets(network).Contains(LocalNetwork.TailnetRange, StringComparer.OrdinalIgnoreCase);
    }
    /// <summary>
    /// Counts Tailscale's range as local in Jellyfin's network settings, every other setting kept as it was: devices
    /// on Tailscale connect, the Internet stays refused. Applied at once, without restarting Jellyfin (checked on 12.1).
    /// False when this account may not change them.
    /// </summary>
    public async Task<bool> AllowTailnetAsync(CancellationToken ct = default)
    {
        if (await NetworkSettingsAsync(ct) is not { } network) return false;
        network["LocalNetworkSubnets"] = new JsonArray(LocalNetwork.WithTailnet(Subnets(network)).Select(x => (JsonNode?)x).ToArray());
        using var content = new StringContent(network.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync("System/Configuration/network", content, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
        await CheckAsync(response);
        return true;
    }
    /// <summary>
    /// Whether Jellyfin answers: false when it does not (restarting, stopped), or not yet (System/Info/Public alone at
    /// first). Not that it is ready: the rest may still say 503 a while after its ping answers, 9 s on Jellyfin 10.10 and
    /// 10.11 (2026-12-25; <see cref="StreamRecovery.Starting"/>).
    /// </summary>
    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync("System/Ping", ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException) { return false; }
    }
    /// <summary>
    /// Whether Mira's extension is on this Jellyfin: true when it answers, false when Jellyfin says it has no such page
    /// (404: most Jellyfin servers, on Linux, a NAS or in Docker), null when Jellyfin did not answer as it should.
    /// </summary>
    public async Task<bool?> HasExtensionAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync("Mira/manifest.webmanifest", ct);
            return response.IsSuccessStatusCode ? true : response.StatusCode == HttpStatusCode.NotFound ? false : null;
        }
        catch (HttpRequestException) { return null; }
    }
    /// <summary>Whether this server serves Mira web at /Mira (its plugin installed and loaded).</summary>
    public async Task<bool> WebAppAvailableAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync("Mira/manifest.webmanifest", ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException) { return false; }
    }
    /// <summary>
    /// Installs Mira web on Jellyfin as its dashboard would, from <paramref name="repository"/>: the repository of one
    /// release, which Mira checked against its signed manifest (<see cref="MiraWebRelease"/>). It replaces any other
    /// repository of Mira's (the others are kept), the plugin is installed from it, then Jellyfin restarted to load it,
    /// and waited for until /Mira answers (checked on 12.1, which restarts within its own process). Needs an administrator account.
    /// </summary>
    public async Task<WebAppInstall> InstallWebAppAsync(string repository, TimeSpan? restartLimit = null, CancellationToken ct = default)
    {
        if (await InstallFromAsync(repository, ct) is { } refused) return refused;
        return await RestartForWebAppAsync(restartLimit, ct);
    }
    /// <summary>
    /// The first half of <see cref="InstallWebAppAsync"/>: Mira web installed from <paramref name="repository"/> (checked
    /// by Mira), Jellyfin not restarted, so that the caller restarts it only once nobody watches anything. Null once
    /// Jellyfin has it (served after its next restart); otherwise why not.
    /// </summary>
    public Task<WebAppInstall?> AddWebAppAsync(string repository, CancellationToken ct = default) => InstallFromAsync(repository, ct);
    /// <summary>The second half: Jellyfin restarted, then waited for until /Mira answers.</summary>
    public async Task<WebAppInstall> RestartForWebAppAsync(TimeSpan? restartLimit = null, CancellationToken ct = default)
    {
        await RestartAsync(ct);
        // Jellyfin stops answering while it restarts, then serves the plugin's pages.
        var limit = DateTime.UtcNow + (restartLimit ?? TimeSpan.FromSeconds(90));
        await Task.Delay(TimeSpan.FromSeconds(2), ct);
        while (DateTime.UtcNow < limit)
        {
            if (await WebAppAvailableAsync(ct)) return WebAppInstall.Ready;
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
        return WebAppInstall.Restarting;
    }
    /// <summary>
    /// Mira's extension waiting for Jellyfin to restart (<see cref="MiraWeb.AwaitsRestart"/>), with who watches now (none:
    /// it may restart). Null when nothing waits, or when this account may not read the plugins (not an administrator); and
    /// when it was just disabled in Jellyfin's dashboard: listed « Restart » too until Jellyfin restarts, but it replaces
    /// none and still answers (12.4), where one just installed does not answer yet. That restart is not Mira's to make:
    /// it would wait 90 s for an extension that will not be served.
    /// </summary>
    public async Task<(Version Waiting, List<Viewer> Viewers)?> WebAppAwaitingRestartAsync(CancellationToken ct = default)
    {
        if (await WebAppVersionsAsync(ct) is not { Waiting: { } waiting } versions || !MiraWeb.AwaitsRestart(versions)) return null;
        if (versions.Alone && await WebAppAvailableAsync(ct)) return null;
        return (waiting, await ViewersAsync(ct));
    }
    /// <summary>
    /// Jellyfin restarted (administrator), then waited for until it serves Mira's extension <paramref name="version"/> or
    /// newer: the version it serves then, or null past <paramref name="limit"/> (still restarting).
    /// </summary>
    public async Task<Version?> RestartToLoadWebAppAsync(Version version, TimeSpan? limit = null, CancellationToken ct = default)
    {
        await RestartAsync(ct);
        var deadline = DateTime.UtcNow + (limit ?? TimeSpan.FromSeconds(90));
        await Task.Delay(TimeSpan.FromSeconds(2), ct);
        while (DateTime.UtcNow < deadline)
        {
            // While it restarts, Jellyfin doesn't answer, or answers 503.
            try { if (await WebAppVersionsAsync(ct) is { Serving: { } serving } && serving >= version) return serving; }
            catch (Exception ex) when (!ct.IsCancellationRequested && ExpectedErrors.Are(ex)) { }
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
        return null;
    }
    /// <summary>
    /// The same for another plugin just installed (TheTVDB, Intro Skipper): waited for until <paramref name="state"/> says
    /// Jellyfin loaded it. Never on Jellyfin's ping alone: it answers « Healthy » seconds before the rest does, which says 503
    /// until then (10.10, 10.11, 12.4). False past <paramref name="limit"/>.
    /// </summary>
    public async Task<bool> RestartToLoadAsync(Func<CancellationToken, Task<TvdbExtension.State?>> state, TimeSpan? limit = null, CancellationToken ct = default)
    {
        await RestartAsync(ct);
        var deadline = DateTime.UtcNow + (limit ?? TimeSpan.FromSeconds(90));
        await Task.Delay(TimeSpan.FromSeconds(2), ct);
        while (DateTime.UtcNow < deadline)
        {
            try { if (await state(ct) == TvdbExtension.State.Active) return true; }
            catch (Exception ex) when (!ct.IsCancellationRequested && ExpectedErrors.Are(ex)) { }
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
        return false;
    }
    /// <summary>
    /// After Mira updated itself (<see cref="ExtensionUpkeep"/>): Jellyfin's repository of Mira web moves forward to
    /// <paramref name="version"/>, the repository <paramref name="verified"/> gives once it has checked that release.
    /// Nothing is installed or restarted here: Jellyfin's own update task then installs the new version as it does any
    /// update, so a plugin the administrator uninstalled, disabled or keeps from updating stays so. Never backwards:
    /// nothing changes while Mira's repository already offers this version or a newer one (the latest release's, added by
    /// hand, while this Mira is not updated yet), or while Jellyfin has this version or a newer one (another PC's Mira,
    /// more recent, is in charge). Only where Mira's repository is registered and enabled (by the guide, a Mac or by
    /// hand), and for an administrator. True once Jellyfin is where it should be; false when Mira has nothing to do on
    /// this server for now (no such repository, or not allowed), to look again at the next opening.
    /// </summary>
    public async Task<bool> KeepWebAppCurrentAsync(Version version, Func<Task<string>> verified, CancellationToken ct = default)
    {
        if (await RepositoriesAsync(ct) is not { } repositories) return false;
        var mira = repositories.Where(RepositoryEnabled).Select(RepositoryUrl).Where(MiraWeb.IsRepository).ToList();
        if (mira.Count == 0) return false;
        if (mira.Any(url => MiraWeb.PinnedVersion(url) is { } pinned && pinned >= version)) return true;
        if (await WebAppVersionAsync(ct) is { } installed && installed >= version) return true;
        // The latest release's repository: what it offers, only Jellyfin knows. Not said in time (another repository of its
        // that doesn't answer), or nothing offered (Jellyfin without Internet for now: 404 on 12.4), it stays: Jellyfin's
        // own update task follows it, and this version's repository would be out of its reach just as much.
        if (mira.Any(url => MiraWeb.PinnedVersion(url) is null))
            try
            {
                if (await OfferedWebAppAsync(ct) is not { } offered) return false;
                if (offered > version) return true;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ExpectedErrors.Are(ex)) { return false; }
        return await PinAsync(repositories, await verified(), ct) is null;
    }
    /// <summary>The newest version of Mira's plugin that Jellyfin's repositories offer it, read by Jellyfin itself; null when none does, or when it can't reach them.</summary>
    private async Task<Version?> OfferedWebAppAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync($"Packages/{Uri.EscapeDataString(MiraWeb.PluginName)}?assemblyGuid={MiraWeb.PluginId}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckAsync(response);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) is JsonObject package && package["versions"] is JsonArray versions
            ? versions.Select(x => x is JsonObject one && one["version"] is JsonValue listed && listed.TryGetValue<string>(out var number) && Version.TryParse(number, out var found)
                // Jellyfin writes four numbers (0.7.5.0), Mira three.
                ? new Version(found.Major, found.Minor, Math.Max(found.Build, 0)) : null).Max()
            : null;
    }
    /// <summary>Jellyfin's backups (<see cref="JellyfinBackups"/>), newest first; null when this account may not read them, or Jellyfin has none to give (before 10.11).</summary>
    public async Task<IReadOnlyList<JellyfinBackup>?> BackupsAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Backup", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return null;
        await CheckAsync(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return JellyfinBackups.Parse(json.RootElement);
    }
    /// <summary>
    /// Has Jellyfin back itself up (<see cref="JellyfinBackups.Options"/>): it answers once its archive is written, which
    /// may take minutes (<see cref="JellyfinBackups.Limit"/>, beyond this client's usual one). Null when refused (not an
    /// administrator, or a Jellyfin before 10.11).
    /// </summary>
    public async Task<JellyfinBackup?> CreateBackupAsync(CancellationToken ct = default)
    {
        using var http = new HttpClient(_handler ?? TailnetNetwork.Default.Handler, disposeHandler: false);
        http.BaseAddress = _http.BaseAddress; http.Timeout = JellyfinBackups.Limit;
        foreach (var header in _http.DefaultRequestHeaders) http.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);
        using var response = await http.PostAsJsonAsync("Backup/Create", JellyfinBackups.Options, Json.Options, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return null;
        await CheckAsync(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return JellyfinBackups.Parse(json.RootElement).FirstOrDefault() ?? throw new IOException(L("Jellyfin n’a pas dit où il a rangé sa sauvegarde.", "Jellyfin didn’t say where it put its backup."));
    }
    /// <summary>Jellyfin restarted, as its dashboard does (administrator): it stops answering for a few seconds.</summary>
    public async Task RestartAsync(CancellationToken ct = default)
    {
        using var restart = await _http.PostAsync("System/Restart", null, ct);
        await CheckAsync(restart);
    }
    /// <summary>
    /// The virtual episodes of every series this account sees (TheTVDB's « Missing Episode Fetcher », <see cref="TvdbExtension"/>),
    /// with their air date, for <see cref="EpisodeCalendar"/>. Asked across the libraries: Jellyfin leaves them out of a
    /// series' recursive children and of Shows/{id}/Episodes (checked on 12.1). Empty without the plugin. All of them,
    /// page after page: sorted by air day, one page of a large library (long series with a few seasons kept) left out
    /// the newest, those coming first (checked on 12.1 with 5,057: none past 2020 in the first 5,000).
    /// </summary>
    public async Task<List<MediaItem>> VirtualEpisodesAsync(CancellationToken ct = default)
    {
        const int page = 5000;
        var all = new List<MediaItem>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var start = 0;
        while (true)
        {
            var result = await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Episode&locationTypes=Virtual&fields=PremiereDate"
                + $"&sortBy=PremiereDate,SeriesSortName,ParentIndexNumber,IndexNumber&enableImageTypes=Primary&imageTypeLimit=1&enableUserData=false&startIndex={start}&limit={page}", ct);
            start += result.Items.Count;
            var fresh = result.Items.Where(x => seen.Add(x.Id)).ToList(); all.AddRange(fresh);
            // The last page, or a server that gives the same page again: nothing more to ask.
            if (result.Items.Count < page || fresh.Count == 0 || start >= result.TotalRecordCount) return await NamedBySeasonAsync(all, ct);
        }
    }

    /// <summary>
    /// <paramref name="episodes"/> with their season's own name: a virtual episode keeps the « Season 17 » it was made
    /// with when its season was named later (Monogatari's « Nademonogatari », JoJo's « Stone Ocean » on the Dell,
    /// 2026-12-10), the season item is right (<see cref="EpisodePages.NamedBySeason"/>). One request for every virtual
    /// season; the episodes as they are when it fails.
    /// </summary>
    private async Task<List<MediaItem>> NamedBySeasonAsync(List<MediaItem> episodes, CancellationToken ct)
    {
        if (episodes.Count == 0) return episodes;
        try
        {
            var seasons = await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Season&locationTypes=Virtual&enableImages=false&enableUserData=false&limit=10000", ct);
            return EpisodePages.NamedBySeason(episodes, seasons.Items);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException && !ct.IsCancellationRequested) { return episodes; }
    }
    /// <summary>
    /// Every film and episode with its file, ids and quality (Path, ProviderIds, MediaSources), and every series with its
    /// ids, for the rescue catalog (<see cref="RescueCatalog.Build"/>): read by pages, as this account sees them.
    /// </summary>
    public async Task<(List<MediaItem> Titles, List<MediaItem> Series)> CatalogItemsAsync(CancellationToken ct = default)
    {
        async Task<List<MediaItem>> All(string types, string fields)
        {
            var all = new List<MediaItem>(); var seen = new HashSet<string>();
            for (var start = 0; ;)
            {
                const int page = 300;
                var result = await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes={types}&fields={fields}&isMissing=false"
                    + $"&sortBy=SortName&enableImages=false&enableUserData=true&startIndex={start}&limit={page}", ct);
                start += result.Items.Count;
                var fresh = result.Items.Where(x => seen.Add(x.Id)).ToList(); all.AddRange(fresh);
                if (result.Items.Count < page || fresh.Count == 0 || start >= result.TotalRecordCount) return all;
            }
        }
        return (await All("Movie,Episode", "Path,ProviderIds,MediaSources,ProductionYear"), await All("Series", "ProviderIds"));
    }
    /// <summary>Intro Skipper on this server (<see cref="IntroSkipperExtension.Read"/>); null when this account may not read the plugins.</summary>
    public async Task<TvdbExtension.State?> IntroSkipperStateAsync(CancellationToken ct = default) =>
        await PluginsAsync(ct) is { } plugins ? IntroSkipperExtension.Read(plugins) : null;
    /// <summary>
    /// Intro Skipper installed from its catalog for this Jellyfin (<see cref="IntroSkipperExtension.RepositoryFor"/>,
    /// added to the repositories unless one of its catalogs is there already, the others kept). Jellyfin loads it at its
    /// next restart. False when refused (only an administrator may), for a Jellyfin it has no catalog for, or when the
    /// catalog doesn't offer it.
    /// </summary>
    public async Task<bool> InstallIntroSkipperAsync(CancellationToken ct = default)
    {
        if (await PluginsAsync(ct) is { } plugins && IntroSkipperExtension.Read(plugins) is TvdbExtension.State.Active or TvdbExtension.State.Restart) return true;
        if (await RepositoriesAsync(ct) is not { } repositories) return false;
        var repository = IntroSkipperExtension.RepositoryFor(await ServerVersionAsync(ct));
        if (repository is null) return false;
        if (!repositories.OfType<JsonObject>().Any(x => x["Url"] is JsonValue url && url.TryGetValue<string>(out var text) && IntroSkipperExtension.IsRepository(text)))
        {
            repositories.Add(new JsonObject { ["Name"] = IntroSkipperExtension.PluginName, ["Url"] = repository, ["Enabled"] = true });
            using var content = new StringContent(repositories.ToJsonString(), Encoding.UTF8, "application/json");
            using var saved = await _http.PostAsync("Repositories", content, ct);
            if (saved.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
            await CheckAsync(saved);
        }
        // Without repositoryUrl: Jellyfin takes it from whichever registered catalog offers it (one added by hand included).
        using var installed = await _http.PostAsync($"Packages/Installed/{Uri.EscapeDataString(IntroSkipperExtension.PluginName)}?assemblyGuid={IntroSkipperExtension.PluginId}", null, ct);
        if (installed.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return false;
        await CheckAsync(installed);
        return true;
    }
    /// <summary>Intro Skipper's analysis started now (it otherwise runs each night); false when refused or missing (the plugin not loaded).</summary>
    public async Task<bool> AnalyzeIntrosAsync(CancellationToken ct = default)
    {
        if (await ScheduledTaskAsync(IntroSkipperExtension.AnalysisTask, ct) is not { Id: { } id } task) return false;
        if (task.Running) return true;
        using var started = await _http.PostAsync($"ScheduledTasks/Running/{Uri.EscapeDataString(id)}", null, ct);
        if (started.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
        await CheckAsync(started);
        return true;
    }
    /// <summary>How far Intro Skipper's analysis is (0 to 1), or null when it isn't running.</summary>
    public async Task<double?> IntroAnalysisProgressAsync(CancellationToken ct = default) =>
        await ScheduledTaskAsync(IntroSkipperExtension.AnalysisTask, ct) is { Running: true } task ? task.Progress ?? 0 : null;
    /// <summary>TheTVDB's plugin on this server (<see cref="TvdbExtension.Read"/>); null when this account may not read the plugins.</summary>
    public async Task<TvdbExtension.State?> TvdbStateAsync(CancellationToken ct = default) =>
        await PluginsAsync(ct) is { } plugins ? TvdbExtension.Read(plugins) : null;
    /// <summary>
    /// TheTVDB's plugin installed from Jellyfin's own repository (added if missing, the others kept), first source of
    /// the series' names, its pictures off and its « Missing Episode Fetcher » on (<see cref="UseTvdbForSeriesAsync"/>). Jellyfin loads it at its next restart. False when refused (only
    /// an administrator may) or when the repository doesn't offer it.
    /// </summary>
    public async Task<bool> InstallTvdbAsync(CancellationToken ct = default)
    {
        if (await RepositoriesAsync(ct) is not { } repositories) return false;
        var repository = TvdbExtension.OfficialRepository(repositories);
        if (repository is null)
        {
            repositories.Add(new JsonObject { ["Name"] = "Jellyfin Stable", ["Url"] = repository = TvdbExtension.Repository, ["Enabled"] = true });
            using var content = new StringContent(repositories.ToJsonString(), Encoding.UTF8, "application/json");
            using var saved = await _http.PostAsync("Repositories", content, ct);
            if (saved.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
            await CheckAsync(saved);
        }
        if (!await UseTvdbForSeriesAsync(ct)) return false;
        if (await PluginsAsync(ct) is { } plugins && TvdbExtension.Read(plugins) is TvdbExtension.State.Active or TvdbExtension.State.Restart) return true;
        using var installed = await _http.PostAsync($"Packages/Installed/{Uri.EscapeDataString(TvdbExtension.PluginName)}?assemblyGuid={TvdbExtension.PluginId}&repositoryUrl={Uri.EscapeDataString(repository)}", null, ct);
        if (installed.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return false;
        await CheckAsync(installed);
        return true;
    }
    /// <summary>
    /// TheTVDB first source of the names of series, seasons and episodes, in the server settings and each series library
    /// (<see cref="TvdbExtension.ForSeries"/>, <see cref="TvdbExtension.ForSeriesLibrary"/>), and its seasons named
    /// (<see cref="TvdbExtension.NameSeasons"/>) once the plugin is loaded; each sent back whole. False when refused.
    /// </summary>
    public async Task<bool> UseTvdbForSeriesAsync(CancellationToken ct = default)
    {
        using (var read = await _http.GetAsync("System/Configuration", ct))
        {
            if (read.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
            await CheckAsync(read);
            if (JsonNode.Parse(await read.Content.ReadAsStringAsync(ct)) is JsonObject configuration && TvdbExtension.ForSeries(configuration))
            {
                using var content = new StringContent(configuration.ToJsonString(), Encoding.UTF8, "application/json");
                using var saved = await _http.PostAsync("System/Configuration", content, ct);
                if (saved.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
                await CheckAsync(saved);
            }
        }
        if (await LibraryOptionsAsync(["tvshows"], ct) is not { } libraries) return false;
        foreach (var (id, options) in libraries)
        {
            if (options is null) continue;
            var changed = (JsonObject)options.DeepClone();
            if (!TvdbExtension.ForSeriesLibrary(changed)) continue;
            using var response = await _http.PostAsJsonAsync("Library/VirtualFolders/LibraryOptions", new JsonObject { ["Id"] = id, ["LibraryOptions"] = changed }, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
            await CheckAsync(response);
        }
        // Before Jellyfin loads the plugin (installed, waiting for its restart), it has no settings to read yet.
        var plugin = $"Plugins/{TvdbExtension.PluginId:N}/Configuration";
        using var own = await _http.GetAsync(plugin, ct);
        if (own.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
        if (!own.IsSuccessStatusCode) return true;
        if (JsonNode.Parse(await own.Content.ReadAsStringAsync(ct)) is JsonObject settings && TvdbExtension.NameSeasons(settings))
        {
            using var content = new StringContent(settings.ToJsonString(), Encoding.UTF8, "application/json");
            using var saved = await _http.PostAsync(plugin, content, ct);
            if (saved.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
            await CheckAsync(saved);
        }
        return true;
    }
    private async Task<JsonArray?> PluginsAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync("Plugins", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        await CheckAsync(response);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonArray ?? [];
    }
    /// <summary>Mira web as Jellyfin serves it and as it waits for a restart (<see cref="MiraWeb.Installed"/>); null when this account may not read the plugins.</summary>
    public async Task<MiraWeb.Versions?> WebAppVersionsAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Plugins", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        await CheckAsync(response);
        return MiraWeb.Installed(JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonArray ?? []);
    }
    /// <summary>
    /// Jellyfin's « Update Plugins » task (PluginUpdates, which it runs at its start and every 24 hours) run now, as its
    /// dashboard does, then waited for until it ends (a few seconds on 12.1). It updates every plugin under its own
    /// rules: one kept from updating stays as it is. False when refused, missing, or not over within <paramref name="limit"/>.
    /// </summary>
    public async Task<bool> UpdatePluginsNowAsync(TimeSpan? limit = null, CancellationToken ct = default)
    {
        if (await ScheduledTaskAsync("PluginUpdates", ct) is not { Id: { } id } before) return false;
        if (!before.Running)
        {
            using var started = await _http.PostAsync($"ScheduledTasks/Running/{Uri.EscapeDataString(id)}", null, ct);
            if (started.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return false;
            await CheckAsync(started);
        }
        // Over once it no longer runs and its last run is another one than before.
        var deadline = DateTime.UtcNow + (limit ?? TimeSpan.FromMinutes(3));
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
            if (await ScheduledTaskAsync("PluginUpdates", ct) is { Running: false, Ended: { } ended } && ended != before.Ended) return true;
        }
        return false;
    }
    /// <summary>The newest version of Mira's plugin Jellyfin lists (one waiting for a restart included); null without one.</summary>
    private async Task<Version?> WebAppVersionAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync("Plugins", ct);
        await CheckAsync(response);
        var plugins = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonArray ?? [];
        Version? newest = null;
        foreach (var plugin in plugins.OfType<JsonObject>())
        {
            if (plugin["Id"] is not JsonValue id || !id.TryGetValue<string>(out var text) || !Guid.TryParse(text, out var guid) || guid != MiraWeb.PluginId) continue;
            // Jellyfin writes four numbers (0.7.5.0), Mira three.
            if (plugin["Version"] is JsonValue listed && listed.TryGetValue<string>(out var number) && Version.TryParse(number, out var found)
                && new Version(found.Major, found.Minor, Math.Max(found.Build, 0)) is var three && (newest is null || three > newest)) newest = three;
        }
        return newest;
    }
    /// <summary>
    /// <paramref name="repository"/> made Mira's only repository in Jellyfin, then the plugin installed from it. Null once
    /// Jellyfin has it; otherwise why not.
    /// </summary>
    private async Task<WebAppInstall?> InstallFromAsync(string repository, CancellationToken ct)
    {
        if (await RepositoriesAsync(ct) is not { } repositories) return WebAppInstall.NotAllowed;
        if (await PinAsync(repositories, repository, ct) is { } refused) return refused;
        var install = $"Packages/Installed/{Uri.EscapeDataString(MiraWeb.PluginName)}?assemblyGuid={MiraWeb.PluginId}&repositoryUrl={Uri.EscapeDataString(repository)}";
        using var installed = await _http.PostAsync(install, null, ct);
        if (installed.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return WebAppInstall.NotAllowed;
        if (installed.StatusCode == HttpStatusCode.NotFound) return WebAppInstall.Unavailable;
        await CheckAsync(installed);
        return null;
    }
    /// <summary>
    /// <paramref name="repository"/> made Mira's only repository in <paramref name="repositories"/> (Jellyfin's list), the
    /// others kept, and saved if that changed anything. Null once saved; otherwise why not.
    /// </summary>
    private async Task<WebAppInstall?> PinAsync(JsonArray repositories, string repository, CancellationToken ct)
    {
        // Jellyfin merges the versions every repository offers for a plugin and installs the newest: another repository
        // of Mira's, the latest release's above all, would bring back a version nobody checked.
        var mira = repositories.Where(x => MiraWeb.IsRepository(RepositoryUrl(x))).ToList();
        if (mira is [var only] && RepositoryUrl(only) == repository && RepositoryEnabled(only)) return null;
        foreach (var entry in mira) repositories.Remove(entry);
        repositories.Add(new JsonObject { ["Name"] = MiraWeb.RepositoryName, ["Url"] = repository, ["Enabled"] = true });
        using var content = new StringContent(repositories.ToJsonString(), Encoding.UTF8, "application/json");
        using var saved = await _http.PostAsync("Repositories", content, ct);
        if (saved.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return WebAppInstall.NotAllowed;
        await CheckAsync(saved);
        return null;
    }
    /// <summary>Jellyfin's plugin repositories, as it lists them; null when this account may not read them.</summary>
    private async Task<JsonArray?> RepositoriesAsync(CancellationToken ct)
    {
        using var listed = await _http.GetAsync("Repositories", ct);
        if (listed.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        await CheckAsync(listed);
        return JsonNode.Parse(await listed.Content.ReadAsStringAsync(ct)) as JsonArray ?? [];
    }
    private static string? RepositoryUrl(JsonNode? entry) => entry is JsonObject repository && repository["Url"] is JsonValue url && url.TryGetValue<string>(out var text) ? text : null;
    // Jellyfin counts a repository without "Enabled" as enabled.
    private static bool RepositoryEnabled(JsonNode? entry) => entry is JsonObject repository && (repository["Enabled"] is not JsonValue enabled || !enabled.TryGetValue<bool>(out var on) || on);
    private async Task<JsonObject?> NetworkSettingsAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync("System/Configuration/network", ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null;
        await CheckAsync(response);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonObject;
    }
    private static List<string> Subnets(JsonObject network) =>
        network["LocalNetworkSubnets"] is JsonArray list ? list.Select(x => x is JsonValue value && value.TryGetValue<string>(out var text) ? text : null).OfType<string>().ToList() : [];
    private sealed record ScheduledTask(string? Key, string? State, double? CurrentProgressPercentage, ScheduledTaskResult? LastExecutionResult);
    private sealed record ScheduledTaskResult(DateTimeOffset? EndTimeUtc);
    private sealed record MediaUpdate(string Path, string UpdateType);
    private sealed record MediaUpdates(MediaUpdate[] Updates);
    /// <summary>
    /// The titles owning these files once Jellyfin has indexed them, among its 100 latest films and episodes, in one
    /// request: file path → the film, or the series of an episode (the episode itself when <paramref name="itself"/>).
    /// Paths must match exactly the ones the server sees.
    /// </summary>
    public async Task<Dictionary<string, string>> FindIndexedAsync(IReadOnlyCollection<string> files, CancellationToken ct = default, bool itself = false)
    {
        var wanted = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (wanted.Count == 0) return found;
        var result = await GetAsync<JsonElement>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Movie,Episode&sortBy=DateCreated&sortOrder=Descending&limit=100&fields=Path&enableImages=false&enableUserData=false", ct);
        if (!result.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Array) return found;
        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("Path", out var path) || path.ValueKind != JsonValueKind.String || path.GetString() is not { } value || !wanted.Contains(value) || found.ContainsKey(value)) continue;
            var owner = !itself && item.TryGetProperty("SeriesId", out var series) && series.ValueKind == JsonValueKind.String && series.GetString() is { Length: > 0 } seriesId ? seriesId
                : item.TryGetProperty("Id", out var own) && own.ValueKind == JsonValueKind.String ? own.GetString() : null;
            if (owner is not null) found[value] = owner;
        }
        return found;
    }
    /// <summary>The most episodes one look reads past the mark (Mira closed for long, or a whole library added).</summary>
    public const int MostRecentEpisodes = 2000;
    /// <summary>
    /// The episodes Jellyfin added lately, watched or not, newest first, and their series with what this account watched
    /// of them (RecursiveItemCount gives the share watched): what <see cref="NewEpisodes"/> picks from. Read page by page
    /// down to <see cref="NewEpisodes.Floor"/> of the mark <paramref name="since"/> (of the newest episode on the first
    /// look), <see cref="MostRecentEpisodes"/> at most: a whole season of another series added at once never hides the
    /// episode of a followed one, and the next look knows every episode there (<see cref="NewEpisodes.Known"/>). Whole:
    /// listed down to there, not stopped at the most. Backdrops and thumbnails asked too: the series' backdrop
    /// (ParentBackdropItemId) is the notice's picture when spoilers are hidden, and Jellyfin 12.1 looks up the parents'
    /// images only when a thumbnail or a logo is asked (Primary,Backdrop alone: none).
    /// </summary>
    public async Task<(List<MediaItem> Episodes, Dictionary<string, MediaItem> Series, bool Whole)> RecentEpisodesAsync(DateTimeOffset? since = null, CancellationToken ct = default)
    {
        const int first = 50, page = 200;
        var episodes = new List<MediaItem>(); var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var start = 0; var asked = first;
        var floor = since is { } mark ? NewEpisodes.Floor(mark) : (DateTimeOffset?)null; var whole = false;
        while (true)
        {
            var result = await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&recursive=true&includeItemTypes=Episode&isMissing=false" +
                $"&sortBy=DateCreated&sortOrder=Descending&startIndex={start}&limit={asked}&fields=DateCreated&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1", ct);
            start += result.Items.Count;
            var fresh = result.Items.Where(x => listed.Add(x.Id)).ToList(); episodes.AddRange(fresh);
            // Without a mark yet, down to a week before the newest episode: the next look must know them all.
            floor ??= episodes.Count > 0 && episodes[0].DateCreated is { } newest ? NewEpisodes.Floor(newest) : null;
            // Down to the floor or the end of the list, else enough.
            if (result.Items.Count < asked || start >= result.TotalRecordCount || floor is null) { whole = true; break; }
            if (result.Items[^1].DateCreated is not { } last || fresh.Count == 0 || episodes.Count >= MostRecentEpisodes) break;
            if (last <= floor) { whole = true; break; }
            asked = Math.Min(page, MostRecentEpisodes - episodes.Count);
        }
        // A hundred series a request: a few thousand characters of address, where Jellyfin's server takes 8 KB.
        var series = new Dictionary<string, MediaItem>();
        foreach (var ids in episodes.Select(x => x.SeriesId).OfType<string>().Distinct().Chunk(100))
        {
            var found = await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&ids={string.Join(',', ids.Select(Uri.EscapeDataString))}&fields=RecursiveItemCount&enableImages=false", ct);
            foreach (var item in found.Items) if (item.Type == "Series") series.TryAdd(item.Id, item);
        }
        return (episodes, series, whole);
    }
    /// <summary>These titles with their pictures' tags, the poster and the wide ones (the Downloads page shows them), a hundred a request; those this account cannot see are left out.</summary>
    public async Task<List<MediaItem>> PostersAsync(IReadOnlyCollection<string> ids, CancellationToken ct = default)
    {
        var found = new List<MediaItem>();
        foreach (var chunk in ids.Chunk(100))
            found.AddRange((await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&ids={string.Join(',', chunk.Select(Uri.EscapeDataString))}&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1&enableUserData=false", ct)).Items);
        return found;
    }
    /// <summary>What Jellyfin knows now of these titles for this account: where they were left, watched, favourite; those it no longer has are left out (<see cref="LastPlace"/>).</summary>
    public async Task<Dictionary<string, UserData>> PlacesAsync(IEnumerable<string> ids, CancellationToken ct = default)
    {
        var places = new Dictionary<string, UserData>(StringComparer.Ordinal);
        foreach (var chunk in ids.Distinct().Chunk(100))
            foreach (var item in (await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&ids={string.Join(',', chunk.Select(Uri.EscapeDataString))}&enableUserData=true&enableImages=false&enableTotalRecordCount=false", ct)).Items)
                places[item.Id] = item.UserData;
        return places;
    }
    /// <summary>
    /// The episode Jellyfin would play next for one series (resumable first, then the following one); one without a number
    /// only once the numbered ones are watched (<see cref="EpisodePages.Next"/>), its episodes asked for then.
    /// </summary>
    public async Task<MediaItem?> NextEpisodeAsync(string seriesId, CancellationToken ct = default)
    {
        var next = (await GetAsync<ItemsResult>($"Shows/NextUp?userId={Connection.UserId}&seriesId={Uri.EscapeDataString(seriesId)}&limit=1&enableResumable=true&fields=Overview", ct)).Items.FirstOrDefault();
        return next is not null && EpisodePages.Unnumbered(next) ? EpisodePages.Next(next, (await EpisodesAsync(seriesId, ct)).Items) : next;
    }
    /// <summary>The thumbnail tag of each of these seasons, null when it has none: one request for all of them.</summary>
    public async Task<Dictionary<string, string?>> SeasonThumbsAsync(IReadOnlyCollection<string> seasonIds, CancellationToken ct = default)
    {
        var found = new Dictionary<string, string?>();
        if (seasonIds.Count == 0) return found;
        var result = await GetAsync<ItemsResult>($"Items?userId={Connection.UserId}&ids={string.Join(',', seasonIds.Select(Uri.EscapeDataString))}" +
            "&enableImageTypes=Thumb&imageTypeLimit=1&enableUserData=false&fields=", ct);
        foreach (var id in seasonIds) found[id] = null;
        foreach (var season in result.Items) if (found.ContainsKey(season.Id)) found[season.Id] = season.ImageTags.GetValueOrDefault("Thumb");
        return found;
    }
    public async Task SetFavoriteAsync(string id, bool favorite, CancellationToken ct = default)
    {
        var path = $"UserFavoriteItems/{Uri.EscapeDataString(id)}?userId={Connection.UserId}";
        using var response = favorite ? await _http.PostAsync(path, null, ct) : await _http.DeleteAsync(path, ct);
        await CheckAsync(response);
    }
    public async Task<byte[]> ImageAsync(string id, string type, int width, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"Items/{Uri.EscapeDataString(id)}/Images/{type}?maxWidth={width}&quality=85", ct);
        await CheckAsync(response);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
    // —— This account's photo (Réglages, the rail): Jellyfin keeps one picture per account, shown on every device ——
    /// <summary>This account's photo, at most <paramref name="width"/> pixels wide; null when it has none.</summary>
    public async Task<byte[]?> PhotoAsync(int width, CancellationToken ct = default)
    {
        var me = await MeAsync(ct);
        if (Failure(me.Status, me.Refused) is { } failure) throw failure;
        var tag = JsonNode.Parse(me.Body)?["PrimaryImageTag"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        if (string.IsNullOrEmpty(tag)) return null;
        using var response = await _http.GetAsync($"Users/{Uri.EscapeDataString(Connection.UserId)}/Images/Primary?maxWidth={width}&tag={Uri.EscapeDataString(tag)}&quality=90", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckAsync(response);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
    /// <summary>
    /// A new photo for this account: a JPEG, sent in base64 as Jellyfin takes it (the route of 10.9, still answered by
    /// 12.1, checked; any account may change its own).
    /// </summary>
    public async Task SetPhotoAsync(byte[] jpeg, CancellationToken ct = default)
    {
        using var content = new StringContent(Convert.ToBase64String(jpeg), Encoding.ASCII, "image/jpeg");
        content.Headers.ContentType = new("image/jpeg");
        using var response = await _http.PostAsync($"Users/{Uri.EscapeDataString(Connection.UserId)}/Images/Primary", content, ct);
        // Its tag changes: the photo shown next is read from a new Users/Me.
        ForgetMe();
        await CheckAsync(response);
    }
    public async Task RemovePhotoAsync(CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync($"Users/{Uri.EscapeDataString(Connection.UserId)}/Images/Primary", ct);
        ForgetMe();
        if (response.StatusCode != HttpStatusCode.NotFound) await CheckAsync(response);
    }
    // « Regarder ensemble », Jellyfin's SyncPlay (Together): Unauthorized when Jellyfin does not let this account use it.
    public async Task<(long Sent, long Received, long ServerIn, long ServerOut)?> UtcTimeAsync(CancellationToken ct = default)
    {
        var sent = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var answer = await GetAsync<JsonElement>("GetUtcTime", ct);
        var received = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return Together.ServerTime(answer.TryGetProperty("RequestReceptionTime", out var a) ? a.GetString() : null) is { } serverIn
            && Together.ServerTime(answer.TryGetProperty("ResponseTransmissionTime", out var b) ? b.GetString() : null) is { } serverOut ? (sent, received, serverIn, serverOut) : null;
    }
    public async Task<List<Together.Group>> SyncGroupsAsync(CancellationToken ct = default) =>
        (await GetAsync<JsonElement>("SyncPlay/List", ct)) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray().Select(Together.ParseGroup).OfType<Together.Group>().ToList() : [];
    // From the list: `SyncPlay/{id}` answers 404 on Jellyfin 10.9 and 10.10.
    public async Task<Together.Group?> SyncGroupAsync(string groupId, CancellationToken ct = default) =>
        (await SyncGroupsAsync(ct)).FirstOrDefault(g => Together.SameGroup(g.GroupId, groupId));
    /// <summary>The apps in this device's group and their versions, as Mira's extension says them (<see cref="GroupVersions"/>):
    /// empty without the extension or with an older one, which answers /Mira/… with its page.</summary>
    public async Task<List<GroupVersions.App>> GroupAppsAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("Mira/group", ct);
        return response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType == "application/json"
            ? GroupVersions.Parse(await response.Content.ReadFromJsonAsync<JsonElement>(ct)) : [];
    }
    public Task SyncNewAsync(string name, CancellationToken ct = default) => SyncSendAsync("New", new JsonObject { ["GroupName"] = name }, ct);
    public Task SyncJoinAsync(string groupId, CancellationToken ct = default) => SyncSendAsync("Join", new JsonObject { ["GroupId"] = groupId }, ct);
    public Task SyncLeaveAsync(CancellationToken ct = default) => SyncSendAsync("Leave", null, ct);
    public Task SyncQueueAsync(string itemId, long startTicks, CancellationToken ct = default) =>
        SyncSendAsync("SetNewQueue", new JsonObject { ["PlayingQueue"] = new JsonArray(itemId), ["PlayingItemPosition"] = 0, ["StartPositionTicks"] = Math.Max(0, startTicks) }, ct);
    /// <summary>Pause, Unpause, Seek ({ PositionTicks }), Buffering and Ready ({ When, PositionTicks, IsPlaying, PlaylistItemId }), Ping.</summary>
    public async Task SyncSendAsync(string what, JsonObject? body, CancellationToken ct = default)
    {
        using var content = new StringContent(body?.ToJsonString() ?? "{}", Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync("SyncPlay/" + what, content, ct);
        await CheckAsync(response);
    }
    /// <param name="listening">Told true once the WebSocket is open, false when it closes: while it is closed, library
    /// changes go unheard and the page needs refreshing more often.</param>
    /// <param name="syncPlay">« Regarder ensemble »: Jellyfin's SyncPlayGroupUpdate and SyncPlayCommand, with their Data.</param>
    /// <param name="remote">Jellyfin's remote control (<see cref="RemoteControl"/>): with it, the session says what it
    /// takes each time the socket opens, and each command it is sent comes here; without it (a party's guest, the
    /// checks), the session cannot be steered from elsewhere.</param>
    /// <param name="library">Titles or libraries added, changed or gone, said before <paramref name="changed"/>: what is
    /// asked once per connection (the libraries, their genres and years) is to ask again. Never for a mere place or
    /// « watched », which comes every few seconds while someone plays.</param>
    /// <param name="titles">The ids of the titles Jellyfin read again: the one playing may have a subtitle file more, or
    /// less (<see cref="NewSubtitles"/>).</param>
    public async Task ListenAsync(Action changed, CancellationToken ct, Action<bool>? listening = null, Action<string, JsonElement>? syncPlay = null, Action<RemoteCommand>? remote = null, Action? library = null, Action<IReadOnlyList<string>>? titles = null)
    {
        var delay = 2;
        while (!ct.IsCancellationRequested)
        {
            // The session is over (below): not opened with it anymore, until another one takes its place or Jellyfin takes it again.
            if (SessionOver)
            {
                await Task.Delay(OverAskedAgain < TimeSpan.FromSeconds(5) ? OverAskedAgain : TimeSpan.FromSeconds(5), ct);
                if (SessionOver && Environment.TickCount64 - Volatile.Read(ref _overSaid) >= OverAskedAgain.TotalMilliseconds)
                    try { await SessionValidAsync(ct); }
                    catch (Exception ex) when (!ct.IsCancellationRequested && ExpectedErrors.Are(ex)) { }
                continue;
            }
            var session = AuthorizationHeader; var refused = false;
            try
            {
                using var socket = new ClientWebSocket();
                socket.Options.CollectHttpResponseDetails = true;
                // The session goes in the Authorization header, as for every other request. Jellyfin 10.11 and later
                // refuse an "api_key" in the address unless legacy authorization is turned on ("Token is required").
                socket.Options.SetRequestHeader("Authorization", session);
                var b = new UriBuilder(new Uri(_http.BaseAddress!, "socket")) { Scheme = _http.BaseAddress!.Scheme == "https" ? "wss" : "ws" };
                // The way requests go (Mira's Tailscale node for a device of the tailnet); the tests' own handler serves no WebSocket.
                try
                {
                    if (_handler is null) await socket.ConnectAsync(b.Uri, TailnetNetwork.Default.Invoker, ct);
                    else await socket.ConnectAsync(b.Uri, ct);
                }
                catch (WebSocketException) { refused = socket.HttpStatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden; throw; }
                using var heartbeatStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var heartbeat = KeepAliveAsync(socket, heartbeatStop.Token);
                var buffer = new byte[8192];
                try
                {
                    listening?.Invoke(true);
                    // Jellyfin forgets the capabilities when it restarts, which also closes the socket: told at each opening,
                    // and told again until Jellyfin takes them (a Jellyfin still starting answers 503 to all but a few routes).
                    if (remote is not null) _ = TellCapabilitiesWhileOpenAsync(heartbeatStop.Token);
                    while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
                    {
                        using var message = new MemoryStream();
                        WebSocketReceiveResult part;
                        do
                        {
                            part = await socket.ReceiveAsync(buffer, ct);
                            if (part.MessageType == WebSocketMessageType.Close) break;
                            message.Write(buffer, 0, part.Count);
                            if (message.Length > 1_000_000) throw new IOException(L("Message trop volumineux.", "Message too large."));
                        } while (!part.EndOfMessage);
                        if (part.MessageType == WebSocketMessageType.Close) break;
                        // Only a socket that actually talks resets the back-off: one closed right after opening keeps waiting longer.
                        delay = 2;
                        using var doc = JsonDocument.Parse(message.ToArray());
                        // Any other shape is ignored: an exception here would end the listening for the whole session.
                        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("MessageType", out var type) || type.ValueKind != JsonValueKind.String) continue;
                        if (type.GetString() is "LibraryChanged" or "UserDataChanged")
                        {
                            if (type.GetString() == "LibraryChanged")
                            {
                                library?.Invoke();
                                if (titles is not null && Updated(doc.RootElement) is { Count: > 0 } updated) titles(updated);
                            }
                            changed();
                        }
                        else if (type.GetString() is "SyncPlayGroupUpdate" or "SyncPlayCommand" && syncPlay is not null && doc.RootElement.TryGetProperty("Data", out var data))
                            syncPlay(type.GetString()!, data.Clone());
                        else if (type.GetString() is "Play" or "Playstate" or "GeneralCommand" && remote is not null && doc.RootElement.TryGetProperty("Data", out var command)
                            && RemoteControl.Read(type.GetString()!, command) is { } heard)
                            remote(heard);
                    }
                }
                finally
                {
                    listening?.Invoke(false);
                    heartbeatStop.Cancel();
                    try { await heartbeat; } catch (OperationCanceledException) { } catch (WebSocketException) { }
                }
            }
            catch (Exception ex) when (ex is WebSocketException or HttpRequestException or IOException or JsonException) { }
            // Its 403 may be a right this account lacks: Users/Me says whether the session is over (a password changed), and its
            // 401 tells the app (SessionRefused). A Mira left open there asked again every 30 s for hours, refused each time and
            // each time an error in Jellyfin's log, with nobody told (2026-12-24).
            if (refused)
                try { if (!await SessionValidAsync(ct)) continue; }
                catch (Exception ex) when (!ct.IsCancellationRequested && ExpectedErrors.Are(ex)) { }
            await Task.Delay(TimeSpan.FromSeconds(delay), ct);
            delay = Math.Min(30, delay * 2);
        }
    }
    /// <summary>The titles a « LibraryChanged » says changed (ItemsUpdated); none for any other shape.</summary>
    private static List<string> Updated(JsonElement message) =>
        message.TryGetProperty("Data", out var data) && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("ItemsUpdated", out var items) && items.ValueKind == JsonValueKind.Array
            ? [.. items.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)] : [];
    /// <summary>The waits between two tries of <see cref="TellCapabilitiesAsync"/> while the WebSocket stays open: once told
    /// and refused (Jellyfin restarting), the session was no longer offered to play on, and nothing said so.</summary>
    public static readonly TimeSpan[] CapabilityRetries = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)];
    /// <summary>Tells the capabilities, then again after each wait of <see cref="CapabilityRetries"/> (the last one repeating)
    /// until Jellyfin takes them or <paramref name="open"/> ends with the WebSocket. Never throws.</summary>
    public async Task<bool> TellCapabilitiesWhileOpenAsync(CancellationToken open, TimeSpan[]? waits = null)
    {
        waits ??= CapabilityRetries;
        try
        {
            for (var attempt = 0; !open.IsCancellationRequested; attempt++)
            {
                if (await TellCapabilitiesAsync(open)) return true;
                await Task.Delay(waits[Math.Min(attempt, waits.Length - 1)], open);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException) { }
        return false;
    }
    /// <summary>What this session takes from Jellyfin's remote control (<see cref="RemoteControl.Capabilities"/>); a refusal changes nothing else.</summary>
    public async Task<bool> TellCapabilitiesAsync(CancellationToken ct = default)
    {
        try
        {
            using var content = new StringContent(RemoteControl.Capabilities().ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync("Sessions/Capabilities/Full", content, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested) { return false; }
    }
    /// <summary>The devices this account can play on or steer (<see cref="RemoteControl.Targets"/>).</summary>
    public async Task<List<RemoteTarget>> RemoteTargetsAsync(CancellationToken ct = default) =>
        RemoteControl.Targets(await GetAsync<JsonElement>($"Sessions?controllableByUserId={Uri.EscapeDataString(Connection.UserId)}&activeWithinSeconds=960", ct), Connection.DeviceId);
    /// <summary>« Lire sur… »: plays a title on another session, from <paramref name="startTicks"/>.</summary>
    public async Task RemotePlayAsync(string sessionId, string itemId, long startTicks, CancellationToken ct = default)
    {
        using var response = await _http.PostAsync($"Sessions/{Uri.EscapeDataString(sessionId)}/Playing?playCommand=PlayNow&itemIds={Uri.EscapeDataString(itemId)}&startPositionTicks={Math.Max(0, startTicks)}", null, ct);
        await CheckAsync(response);
    }
    /// <summary>A Playstate command to another session: Pause, Unpause, PlayPause, Stop, NextTrack, PreviousTrack, Rewind, FastForward, Seek (with <paramref name="seekTicks"/>).</summary>
    public async Task RemoteStateAsync(string sessionId, string command, long? seekTicks = null, CancellationToken ct = default)
    {
        var path = $"Sessions/{Uri.EscapeDataString(sessionId)}/Playing/{Uri.EscapeDataString(command)}" + (seekTicks is { } ticks ? $"?seekPositionTicks={Math.Max(0, ticks)}" : "");
        using var response = await _http.PostAsync(path, null, ct);
        await CheckAsync(response);
    }
    /// <summary>A general command to another session (SetVolume with { Volume }, ToggleMute, DisplayMessage with { Header, Text, TimeoutMs }…).</summary>
    public async Task RemoteCommandAsync(string sessionId, string name, IReadOnlyDictionary<string, string>? arguments = null, CancellationToken ct = default)
    {
        var body = new JsonObject { ["Name"] = name, ["Arguments"] = new JsonObject((arguments ?? new Dictionary<string, string>()).Select(x => KeyValuePair.Create(x.Key, (JsonNode?)x.Value))) };
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync($"Sessions/{Uri.EscapeDataString(sessionId)}/Command", content, ct);
        await CheckAsync(response);
    }
    private static async Task KeepAliveAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var message = Encoding.UTF8.GetBytes("{\"MessageType\":\"KeepAlive\"}");
        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            await socket.SendAsync(message, WebSocketMessageType.Text, true, ct);
            await Task.Delay(TimeSpan.FromSeconds(25), ct);
        }
    }
    private Task CheckAsync(HttpResponseMessage response)
    {
        // The session ended: what was kept of this account goes with it.
        if (response.StatusCode == HttpStatusCode.Unauthorized) ForgetMe();
        if (Failure(response.StatusCode, RefusesDevice(response)) is { } failure) throw failure;
        return Task.CompletedTask;
    }
    /// <summary>Throws what Jellyfin's 401 would, without asking it, while <see cref="SessionOver"/>.</summary>
    internal void RefuseIfOver() { if (SessionOver && Failure(HttpStatusCode.Unauthorized, false) is { } refused) throw refused; }
    /// <summary>What <see cref="CheckAsync"/> throws for an answer: null when Jellyfin did what was asked.</summary>
    private Exception? Failure(HttpStatusCode status, bool refusesDevice) =>
        // A profile of the home: never a Jellyfin account to sign in to again, which the family does not have.
        status is (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) && Family.HomeStart.IsProfileSession(Connection)
            ? new JellyfinRefusedException(status == HttpStatusCode.Forbidden ? AccountRefused : Family.HomeText.ProfileEnded, status)
            : status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? new JellyfinRefusedException(L("Connexion refusée ou session expirée. Reconnecte ton compte Jellyfin ; si Jellyfin refuse encore, son administrateur a peut-être limité ce compte (horaires, compte désactivé).", "Sign-in refused or session expired. Sign in to your Jellyfin account again; if Jellyfin still refuses, its administrator may have limited this account (allowed hours, account disabled)."), status)
            : (int)status is < 200 or > 299 ? new HttpRequestException(refusesDevice ? DeviceRefused : StatusMessage(status), null, status) : null;
    /// <summary>The right password, an account Jellyfin won't let in at this time: allowed hours, disabled, too many sessions.</summary>
    public static string AccountRefused => L("Jellyfin refuse ce compte pour l’instant (heures permises, compte désactivé ou trop de sessions ouvertes) : vois avec l’administrateur du serveur.",
        "Jellyfin won’t let this account in right now (allowed hours, account disabled or too many sessions): check with the server’s administrator.");
    /// <summary>
    /// Jellyfin's 503 with nothing in it: it refuses this device's address (« Allow remote connections » off, or an address
    /// outside its local networks, Tailscale's 100.x for one; checked on 12.4). While it starts, its 503 is a page (HTML).
    /// </summary>
    public static bool RefusesDevice(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.ServiceUnavailable && response.Content.Headers.ContentType?.MediaType?.Contains("html", StringComparison.OrdinalIgnoreCase) != true
        && response.Content.Headers.ContentLength is null or 0;
    public static string DeviceRefused => L("Jellyfin refuse les connexions de cet appareil : dans son tableau de bord, Réseau, active « Autoriser les connexions à distance », ou ajoute l’adresse de cet appareil à ses réseaux locaux (100.64.0.0/10 pour Tailscale).",
        "Jellyfin refuses connections from this device: in its dashboard, Networking, turn on “Allow remote connections”, or add this device’s address to its local networks (100.64.0.0/10 for Tailscale).");
    /// <summary>What an error answer of Jellyfin means, in words: it is starting, it failed, or it refused.</summary>
    public static string StatusMessage(HttpStatusCode status) => (int)status switch
    {
        // Jellyfin answers 503 to everything but its public information until it has started.
        503 => L("Jellyfin démarre : réessaie dans un instant.", "Jellyfin is starting: try again in a moment."),
        404 => L("Jellyfin ne trouve pas ce qui est demandé : le titre a peut-être été retiré de la bibliothèque.", "Jellyfin can’t find what was asked for: the title may have been removed from the library."),
        >= 500 => L($"Jellyfin a rencontré une erreur (code {(int)status}). Réessaie dans un instant ; si ça continue, son journal en dit plus (Tableau de bord → Journaux).", $"Jellyfin ran into an error (code {(int)status}). Try again in a moment; if it keeps happening, its log says more (Dashboard → Logs)."),
        _ => L($"Jellyfin a refusé la demande (code {(int)status}).", $"Jellyfin refused the request (code {(int)status}).")
    };
    public void Dispose() => _http.Dispose();
}
/// <summary>What Jellyfin said of a code approved for another device (Quick Connect).</summary>
public enum CodeApproval { Approved, Unknown, Disabled }
