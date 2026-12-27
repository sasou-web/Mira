using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Mira.Core.TorLink;

/// <summary>
/// « Télécharger sur le PC serveur », Mira for Windows' side (MainWindow.TorLinkRemote runs it): a search is TorLink's
/// own « torlnk search » (JSON on its output), a download goes to TorLink without a window, « torlnk serve » (its
/// HTTP API on 127.0.0.1 only, behind a token, <see cref="TorLinkServeClient"/>), which keeps the same queue as the
/// TorLink of the page. Decided here, so that the tests check every case.
/// </summary>
public static class TorLinkRemote
{
    /// <summary>A search that has not answered by then is stopped: TorLink's sources answer in a few seconds.</summary>
    public static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(60);
    /// <summary>What a search may print; beyond it, it is stopped and refused.</summary>
    public const int MaxSearchOutput = 4 * 1024 * 1024;
    /// <summary>What one « torlnk search » gives at most: as many as a whole search keeps (<see cref="TorrentSearch.MaxHits"/>).</summary>
    public const int MaxHits = TorrentSearch.MaxHits;
    /// <summary>
    /// What the finished searches of one report may weigh as sent: the relay refuses a report over 2 MB (TorLinkController),
    /// and the downloads and the rest come with them.
    /// </summary>
    public const int ReportBudget = 1_500_000;
    /// <summary>TorLink without a window stops once nothing has downloaded nor been shared for this long.</summary>
    public static readonly TimeSpan IdleStop = TimeSpan.FromMinutes(3);
    /// <summary>How long TorLink without a window gets to answer after its start.</summary>
    public static readonly TimeSpan ServeStart = TimeSpan.FromSeconds(30);

    /// <summary>
    /// « torlnk search » for one of <see cref="RemoteDownloads.Categories"/>, the query last and in one argument: TorLink
    /// reads an argument starting with « -- » as an option, which <see cref="RemoteDownloads.CleanQuery"/> never leaves.
    /// </summary>
    public static IReadOnlyList<string> SearchArguments(string entry, string query, string category) => [entry, "search", "--category", category, query];
    /// <summary>« torlnk serve » on the loopback address only; its token goes in TORLINK_API_TOKEN, not on the command line.</summary>
    public static IReadOnlyList<string> ServeArguments(string entry, int port) => [entry, "serve", "--host", "127.0.0.1", "--port", port.ToString(CultureInfo.InvariantCulture)];
    public const string TokenVariable = "TORLINK_API_TOKEN";

    /// <summary>
    /// The oldest TorLink these commands and its HTTP API work with (the version Mira pins). Before 1.4 TorLink knows neither
    /// « search » nor « serve »: it prints its usage and quits, and the last line of it (« tip: quote magnet links… ») looked
    /// like its error.
    /// </summary>
    public static readonly Version MinimumVersion = new(1, 9, 0);
    /// <summary>A TorLink version (package.json, « 1.10.0 », « 2.0.0-beta.1 ») at least <see cref="MinimumVersion"/>; an unknown one is not.</summary>
    public static bool Supports(string? version)
    {
        var plain = version?.Trim().Split('-', '+')[0];
        return Version.TryParse(plain, out var parsed) && parsed >= MinimumVersion;
    }

    /// <summary>
    /// The finished searches one report carries: in order, while together they weigh no more than <see cref="ReportBudget"/>,
    /// and at least the first; the others go at the next visit. With up to 150 results a category, a few searches finished
    /// between two visits could pass the relay's limit: refused, the same report would come again, and be refused again.
    /// </summary>
    public static List<AgentSearchOutcome> ReportOf(IReadOnlyList<AgentSearchOutcome> finished)
    {
        var sent = new List<AgentSearchOutcome>(); long weight = 0;
        foreach (var outcome in finished)
        {
            var size = JsonSerializer.SerializeToUtf8Bytes(outcome, RemoteProtocol.Json).Length;
            if (sent.Count > 0 && weight + size > ReportBudget) break;
            sent.Add(outcome); weight += size;
        }
        return sent;
    }

    /// <summary>
    /// The results of « torlnk search » ({query, category, count, sources, results}), best shared first as TorLink sorts
    /// them, or why there are none. A result without a valid magnet link for its own info hash is left out.
    /// </summary>
    public static (List<AgentHit> Hits, string? Error) ParseSearch(string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output.Trim());
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return ([], Unreadable);
            var hits = new List<AgentHit>();
            if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
                foreach (var item in results.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object || Text(item, "magnet") is not { } magnet || RemoteDownloads.InfoHash(magnet) is not { } hash) continue;
                    if (Text(item, "infoHash") is { } id && !string.Equals(id, hash, StringComparison.OrdinalIgnoreCase)) continue;
                    hits.Add(new(hash, RemoteDownloads.CleanName(Text(item, "name")) ?? hash, Number(item, "sizeBytes"), (int)Math.Min(int.MaxValue, Number(item, "seeders")),
                        (int)Math.Min(int.MaxValue, Number(item, "leechers")), RemoteDownloads.CleanName(Text(item, "source")) ?? "", magnet, item.TryGetProperty("added", out var added) && added.ValueKind == JsonValueKind.Number && added.TryGetInt64(out var at) ? at : null));
                }
            hits = hits.DistinctBy(x => x.Id).Take(MaxHits).ToList();
            if (hits.Count > 0) return (hits, null);
            // No result: said differently when no source answered at all (no network, or every site down).
            var sources = root.TryGetProperty("sources", out var s) && s.ValueKind == JsonValueKind.Object ? s.EnumerateObject().Select(x => x.Value).ToList() : [];
            var answered = sources.Any(x => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True);
            return ([], sources.Count > 0 && !answered ? L("Aucune source de TorLink n’a répondu au PC serveur : vérifie sa connexion à Internet.", "None of TorLink’s sources answered the server PC: check its Internet connection.") : null);
        }
        catch (JsonException) { return ([], Unreadable); }
    }
    private static string Unreadable => L("TorLink n’a pas répondu comme prévu.", "TorLink didn’t answer as expected.");

    /// <summary>TorLink's downloads from its API (GET /downloads: {downloads, seeds}); the finished ones are the placed titles.</summary>
    public static List<RelayDownload> ParseDownloads(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("downloads", out var downloads) && downloads.ValueKind == JsonValueKind.Array
            ? downloads.EnumerateArray().Select(Download).OfType<RelayDownload>().DistinctBy(x => x.Id).Take(60).ToList() : [];

    /// <summary>The same from queue.json, which TorLink writes at each change: no speed nor peers while it is closed.</summary>
    public static List<RelayDownload> ParseQueue(string json, bool running) => Saved(json).Take(60).Select(x => x.Line with { Name = ChosenName.Of(x.Line.Name, x.Chosen) })
        .Select(x => running ? x : x with { Speed = 0, Peers = 0, Eta = null, Status = x.Status is "downloading" or "queued" ? "stopped" : x.Status }).ToList();

    /// <summary>The downloads of queue.json, each with the name its link gives it.</summary>
    private static List<(RelayDownload Line, string? Chosen)> Saved(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().Select(x => (Line: Download(x)!, Chosen: x.ValueKind == JsonValueKind.Object ? RemoteDownloads.DisplayName(Text(x, "magnet")) : null)).Where(x => x.Line is not null).DistinctBy(x => x.Line.Id).ToList()
                : [];
        }
        catch (JsonException) { return []; }
    }

    private static RelayDownload? Download(JsonElement item) =>
        item.ValueKind == JsonValueKind.Object && Text(item, "id") is { } id && RemoteDownloads.IsInfoHash(id.ToLowerInvariant())
            ? new(id.ToLowerInvariant(), RemoteDownloads.CleanName(Text(item, "name")) ?? id, Text(item, "status") ?? "", (int)Math.Clamp(Number(item, "progress"), 0, 100),
                Number(item, "speed"), (int)Math.Min(int.MaxValue, Number(item, "peers")), Number(item, "totalBytes"), Number(item, "downloadedBytes"),
                Number(item, "eta") is > 0 and var eta && Text(item, "status") == "downloading" ? Math.Min(eta, RemoteDownloads.MaxEta) : null,
                Text(item, "status") == "failed" ? RemoteDownloads.CleanName(Text(item, "error")) : null)
            : null;

    /// <summary>
    /// <paramref name="live"/>, from TorLink's API, with what it leaves out and queue.json says: why a download failed, its
    /// size (what came and the time left then follow from the percent and the speed; queue.json keeps both at 0 while it
    /// downloads), the name chosen (<see cref="ChosenName"/>).
    /// </summary>
    public static List<RelayDownload> WithQueue(List<RelayDownload> live, string? queue)
    {
        if (queue is null || live.Count == 0) return live;
        var saved = Saved(queue).ToDictionary(x => x.Line.Id);
        return live.Select(x =>
        {
            if (!saved.TryGetValue(x.Id, out var known)) return x;
            var size = x.Size > 0 ? x.Size : known.Line.Size;
            return x with
            {
                Name = ChosenName.Of(x.Name, known.Chosen),
                Error = x.Status == "failed" ? x.Error ?? known.Line.Error : x.Error,
                Size = size,
                Downloaded = x.Size > 0 || x.Downloaded > 0 ? x.Downloaded : (long)(size / 100.0 * x.Progress)
            };
        }).ToList();
    }

    /// <summary>queue.json, as TorLink left it, has downloads that were under way: they go on once it runs, never what the person paused.</summary>
    public static bool LeftUnderWay(string? queue) => queue is not null && ParseQueue(queue, running: false).Any(x => x.Status == "stopped");

    /// <summary>
    /// Of <paramref name="wanted"/> (<see cref="TorLinkImporter.SeedsToStop"/>), what TorLink without a window shares now,
    /// to stop (« stop-seed »), and what is settled as it is: shared no more, or not TorLink's. One TorLink still downloads
    /// (taken up again after someone watched it through qBittorrent) waits until it is finished.
    /// </summary>
    public static (List<string> Stop, List<string> Settled) Sharing(JsonElement root, IReadOnlyCollection<string> wanted)
    {
        var downloading = ParseDownloads(root).Select(x => x.Id).ToHashSet();
        var seeds = Seeds(root);
        var (stop, settled) = (new List<string>(), new List<string>());
        foreach (var id in wanted.Select(x => x.ToLowerInvariant()).Distinct())
        {
            if (seeds.TryGetValue(id, out var status) && status == "seeding") stop.Add(id);
            else if (!downloading.Contains(id)) settled.Add(id);
        }
        return (stop, settled);
    }

    /// <summary>TorLink's finished downloads (GET /downloads: « seeds »), shared or not, with their status.</summary>
    public static Dictionary<string, string> Seeds(JsonElement root)
    {
        var seeds = new Dictionary<string, string>();
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("seeds", out var items) || items.ValueKind != JsonValueKind.Array) return seeds;
        foreach (var item in items.EnumerateArray())
            if (item.ValueKind == JsonValueKind.Object && Text(item, "id") is { } id && RemoteDownloads.IsInfoHash(id.ToLowerInvariant()))
                seeds.TryAdd(id.ToLowerInvariant(), Text(item, "status") ?? "");
        return seeds;
    }

    /// <summary>
    /// What a command from another device does to a finished download (TorLink's or qBittorrent's): « pause » stops its
    /// sharing, « delete » removes it with its files (<see cref="InLibrary"/> first); anything else is refused (a public
    /// download is never shared again).
    /// </summary>
    public static string? Finished(string action, bool torlink) => action switch { "pause" => torlink ? "stop-seed" : "pause", "delete" => "delete", _ => null };

    /// <summary>Why a finished download's command is refused (<see cref="Finished"/>, <see cref="InLibrary"/>).</summary>
    public static string FinishedRefused(bool inLibrary) => inLibrary
        ? L("Ses fichiers sont dans ta bibliothèque : Mira ne les supprime pas d’ici.", "Its files are in your library: Mira doesn’t delete them from here.")
        : L("Ce téléchargement est fini : il n’est plus partagé.", "This download is finished: it isn’t shared any more.");

    /// <summary>
    /// A download's own files (its folder, or its single file) inside a library folder, or holding one: never deleted
    /// from another device. Placed titles are links or copies elsewhere; this guards a download folder set in the library.
    /// </summary>
    public static bool InLibrary(string path, MediaLibraries libraries)
    {
        string Full(string x) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(x.Trim()));
        string full;
        try { full = Full(path); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return true; }
        foreach (var root in new[] { libraries.Movies, libraries.Series, libraries.Anime }.OfType<string>().Where(x => x.Trim().Length > 0))
        {
            string library;
            try { library = Full(root); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (string.Equals(full, library, StringComparison.OrdinalIgnoreCase) || full.StartsWith(library + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || library.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>Something still downloads, waits its turn, or is shared: TorLink without a window keeps running.</summary>
    public static bool Working(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return false;
        bool Any(string list, params string[] statuses) => root.TryGetProperty(list, out var items) && items.ValueKind == JsonValueKind.Array
            && items.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.Object && Text(x, "status") is { } status && statuses.Contains(status));
        return Any("downloads", "downloading", "queued") || Any("seeds", "seeding");
    }

    /// <summary>
    /// The latest titles Mira placed, for the Downloads page of every device: in Mira's words, with their title in Jellyfin
    /// once it has them. Those deleted from the library since are left out here, as a page can't tell them without a title.
    /// </summary>
    public static List<RelayPlaced> Placed(IEnumerable<TorLinkImportEntry> entries) => entries
        .Where(x => !x.Gone && x.State is not (TorLinkImportState.Ignored or TorLinkImportState.Waiting or TorLinkImportState.Importing) && RemoteDownloads.IsInfoHash(x.Id)).Take(20)
        .Select(x => new RelayPlaced(x.Id, TorLinkPlacement.TitleOf(x), TorLinkPlacement.StatusOf(x), x.JellyfinId is { } item ? item.Replace("-", "") : null,
            x.State is TorLinkImportState.Imported or TorLinkImportState.Partial))
        .ToList();

    /// <summary>
    /// The finished downloads Mira is placing, or waits for the files of: not placed yet, neither placed nor failed (a series'
    /// page shows « Adding to your library » for them, not the button again). <paramref name="finished"/>: those that finished
    /// a moment ago (<see cref="QBittorrentDownloads.JustFinished"/>), Mira looking at them only every few seconds: gone from the
    /// downloads and said by nobody meanwhile, a fast one was taken for cancelled and its season left the page.
    /// </summary>
    public static List<string> Sorting(IEnumerable<TorLinkImportEntry> entries, IEnumerable<string>? finished = null)
    {
        var known = entries.ToList();
        var ids = known.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return known.Where(x => x.State is TorLinkImportState.Waiting or TorLinkImportState.Importing).Select(x => x.Id)
            .Concat((finished ?? []).Where(x => !ids.Contains(x))).Where(RemoteDownloads.IsInfoHash).Take(60).ToList();
    }

    /// <summary>
    /// What the agent says when it cannot take downloads now (Mira web shows it); null when it can.
    /// <paramref name="onScreen"/>: TorLink's page is in front on this PC, where someone may be using it. <paramref name="recent"/>:
    /// its version is at least <see cref="MinimumVersion"/>.
    /// </summary>
    public static string? Problem(bool installed, bool confirmed, bool elsewhere, bool onScreen, bool recent = true) =>
        !installed ? L("TorLink n’est pas activé dans Mira sur le PC serveur.", "TorLink isn’t turned on in Mira on the server PC.")
        : !confirmed ? L("Sur le PC serveur, confirme d’abord dans Mira que ce TorLink est le tien.", "On the server PC, first confirm in Mira that this TorLink is yours.")
        : !recent ? L($"Le TorLink du PC serveur est trop ancien (il faut la {MinimumVersion} ou plus) : installe celui de Mira dans sa page Téléchargements.", $"The server PC’s TorLink is too old (version {MinimumVersion} or later is needed): install Mira’s from its Downloads page.")
        : elsewhere ? L("TorLink est ouvert dans une autre fenêtre du PC serveur : tes demandes partent quand il est fermé.", "TorLink is open in another window of the server PC: your requests go once it’s closed.")
        : onScreen ? L("TorLink est à l’écran sur le PC serveur : tes demandes partent dès qu’on quitte sa page.", "TorLink is on screen on the server PC: your requests go as soon as someone leaves its page.")
        : null;

    private static string? Text(JsonElement item, string name) => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static long Number(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? (value.TryGetInt64(out var whole) ? Math.Max(0, whole) : value.TryGetDouble(out var real) && real > 0 ? (long)Math.Min(real, long.MaxValue) : 0) : 0;
}

/// <summary>
/// TorLink's HTTP API (« torlnk serve »), on 127.0.0.1 only and behind its token: add a magnet link, act on a download,
/// read the downloads. Never through a proxy: the address is this PC's.
/// </summary>
public sealed class TorLinkServeClient : IDisposable
{
    private readonly HttpClient _http;
    public TorLinkServeClient(int port, string token, HttpMessageHandler? handler = null)
    {
        _http = new HttpClient(handler ?? new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(10) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    /// <summary>True once TorLink answers (GET /health, the only address without the token).</summary>
    public async Task<bool> HealthyAsync(CancellationToken ct)
    {
        try { using var response = await _http.GetAsync("health", ct); return response.IsSuccessStatusCode; }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
    }

    /// <summary>« added », or « duplicate » when TorLink has it already; null with TorLink's reason when it refuses.</summary>
    public async Task<(string? Outcome, string? Error)> AddAsync(string magnet, CancellationToken ct)
    {
        using var response = await _http.PostAsJsonAsync("add", new { magnet }, ct);
        var body = await ReadAsync(response, ct);
        if (response.IsSuccessStatusCode) return (body is { } ok && ok.TryGetProperty("outcome", out var outcome) && outcome.ValueKind == JsonValueKind.String ? outcome.GetString() : "added", null);
        return (null, body is { } refused && refused.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String ? error.GetString() : L($"TorLink a répondu avec une erreur ({(int)response.StatusCode}).", $"TorLink answered with an error ({(int)response.StatusCode})."));
    }

    /// <summary>pause, resume, delete (its files with it: TorLink's own « delete »), stop-seed…: false when TorLink does not have that download.</summary>
    public async Task<bool> ControlAsync(string id, string action, CancellationToken ct)
    {
        using var response = await _http.PostAsJsonAsync("control", new { id, action }, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        if (!response.IsSuccessStatusCode) throw new HttpRequestException(L($"TorLink a répondu avec une erreur ({(int)response.StatusCode}).", $"TorLink answered with an error ({(int)response.StatusCode})."));
        return true;
    }

    /// <summary>GET /downloads: {downloads, seeds}.</summary>
    public async Task<JsonElement> DownloadsAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync("downloads", ct);
        response.EnsureSuccessStatusCode();
        return await ReadAsync(response, ct) ?? throw new HttpRequestException(L("TorLink a répondu sans liste.", "TorLink answered without a list."));
    }

    private static async Task<JsonElement?> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException) { return null; }
    }

    public void Dispose() => _http.Dispose();
}
