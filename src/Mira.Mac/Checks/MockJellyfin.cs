using System.Net;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Mira.Mac.Checks;

/// <summary>
/// A stand-in Jellyfin for the self-check on a Mac without a server (GitHub's build Macs): a small library of films and
/// series whose videos are local files, artwork drawn on the fly, and every playback report recorded.
/// </summary>
public sealed partial class MockJellyfin : HttpMessageHandler
{
    public const string Server = "http://127.0.0.1:8096/", UserId = "check-user";
    /// <summary>A friend's Jellyfin, with Mira's extension: its party (<see cref="PartyCode"/>, Sam's) and the gateway of its guests.</summary>
    public const string FriendServer = "http://127.0.0.1:8097/", PartyCode = "samsam-party-link-0001";
    /// <summary>The friend's party link was taken back: its page and its gateway answer 404.</summary>
    public bool PartyGone { get; set; }
    /// <summary>« Le foyer » (/Mira/home): on, with its password; Sam's profile open to all, Alex's behind a PIN.</summary>
    public bool HomeOn { get; set; }
    /// <summary>Whether « Make these changes » was asked: until then the tailnet's policy is the default « * ».</summary>
    public bool PolicyFixed { get; set; }
    public const string HomePassword = "maison-du-controle", HomeToken = "home-token", AlexPin = "1234";
    /// <summary>The home's Jellyfin out of reach (its node, the network): every family request fails.</summary>
    public bool HomeDown { get; set; }
    /// <summary>The home knows this device no more (its password changed, or removed) until it joins again.</summary>
    public bool HomeForgot { get; set; }
    /// <summary>Where the router put Jellyfin's PC on the home network (192.168.1.57): silent everywhere else; null, answering at every address.</summary>
    public string? RouterGave { get; set; }
    /// <summary>Another Jellyfin, with Mira's extension and no word of this home, at the address this one had; null: nobody there.</summary>
    public string? AnotherAt { get; set; }
    /// <summary>The account of Sam's profile: a real id for the checks of its proof (<see cref="Mira.Core.ServerProof"/>), signed with <see cref="ProofSecret"/>.</summary>
    public string HomeUser { get; set; } = UserId;
    public static readonly byte[] ProofSecret = [.. Enumerable.Range(1, 32).Select(x => (byte)x)];
    /// <summary>What the administrator's side of the home was asked: « PUT Mira/home/password »…</summary>
    public List<string> HomeAdmin { get; } = [];
    private int _pinLeft = 5;
    /// <summary>The profile this device last opened, as the extension says it in Mira/home/profiles.</summary>
    private string? _homeCurrent;
    /// <summary>Asked by a profile of the home, which signs in as the home's own device: the stand-in has one account for all.</summary>
    private static bool Profiled(HttpRequestMessage request) => request.Headers.TryGetValues("Authorization", out var said) && said.Any(x => x.Contains("DeviceId=\"mira-home-", StringComparison.Ordinal));
    /// <summary>Marc's device at the door (« Laisser entrer »): until the check lets it in.</summary>
    public bool FriendKnocking { get; set; } = true;
    /// <summary>What the extension says of the group this Mac is in (GET Mira/group).</summary>
    public List<Mira.Core.GroupVersions.App> GroupApps { get; set; } = [];
    /// <summary>A Jellyfin without Mira's extension (most of them): every Mira/… path answers 404.</summary>
    public bool NoExtension { get; set; }
    /// <summary>What each account's Mira last wrote in its display preferences (« Tes choix gardés sur ton Jellyfin »), given back when it asks; null: nothing is kept.</summary>
    public Dictionary<string, string>? Preferences { get; set; }
    /// <summary>An account whose preferences Jellyfin takes long to give: not before this ends.</summary>
    public (string User, Task Until)? SlowPreferences { get; set; }
    /// <summary>The account's session ended on Jellyfin: every request of it answered 401.</summary>
    public bool Expired { get; set; }
    /// <summary>The account refused for now, its session kept (403): a child's allowed hours.</summary>
    public bool Refusing { get; set; }
    /// <summary>Jellyfin back from a restart: its ping and its public page answer, 503 to the rest until it has started.</summary>
    public bool Starting { get; set; }
    /// <summary>Genres besides the library's own three, for their row to be longer than the window.</summary>
    public int MoreGenres { get; set; }
    /// <summary>Where the « Watch now » under way stands (the PC of Jellyfin's Mira says it); null: the relay forgot it.</summary>
    public Mira.Core.TorLink.LiveState? Live { get; set; }
    /// <summary>What was ordered of it (« stop », « keep », « delete »).</summary>
    public System.Collections.Concurrent.ConcurrentQueue<string> LiveOrders { get; } = new();
    /// <summary>Someone plays something on this Jellyfin (« En ce moment sur Jellyfin »): a friend's iPhone.</summary>
    public bool Watching { get; set; } = true;
    /// <summary>« Extension Mira sur Jellyfin »: Jellyfin was asked to install the plugin from Mira's checked repository.</summary>
    public bool PluginInstalled { get; private set; }
    /// <summary>Every request to the friend's Jellyfin, « POST Mira/guest/open ».</summary>
    public List<string> FriendCalls { get; } = [];
    /// <summary>
    /// The length of the test film (--media, made by mac.yml): long enough that no check of a playback reaches its end on
    /// a slow runner (at 30 s, the picture-in-picture checks did, and the player rightly closed under them).
    /// </summary>
    public const long FilmSeconds = 120;
    private readonly string _media, _short;
    private readonly List<object> _movies, _series;
    private readonly object _cardFilm, _longFilm;
    private readonly Dictionary<string, List<object>> _episodes = [];
    private readonly Dictionary<string, byte[]> _images = [];
    /// <summary>Every request, « GET Items/… ».</summary>
    public List<string> Calls { get; } = [];
    /// <summary>The subtitle files beside every title, by their path on the server (« Delete this file? »).</summary>
    public List<string> SubtitlesBeside { get; } = [];
    public List<(string Kind, JsonElement Body)> Reports { get; } = [];
    /// <summary>Each resume point put on Jellyfin, in the order it came: « Retirer de Continuer à regarder » and its « Annuler ».</summary>
    public List<(string Id, long Ticks)> Positions { get; } = [];
    /// <summary>A Jellyfin far away (Built-in Tailscale, a phone's connection): « Continuer à regarder » comes this late.</summary>
    public TimeSpan SlowResume { get; set; }
    /// <summary>How many films are under way, eight at most: « Continue watching » longer than the window (HomeFrontAsync).</summary>
    public int? ResumeTitles { get; set; }
    private readonly object[] _underWay;
    /// <summary>What « Téléchargements » sent to the PC of Jellyfin: the names of its requests.</summary>
    public List<string> Requests { get; } = [];
    /// <summary>When Jellyfin added a new episode of « Petite série », a favourite: none until the check says so.</summary>
    public DateTimeOffset? NewEpisodeAt { get; set; }
    /// <summary>
    /// « Ajoutés récemment » of a large library: this many films more after the library's titles, served a page at a
    /// time as Jellyfin does (startIndex, limit). None until the check says so.
    /// </summary>
    public int Fillers { get; set; }
    /// <summary>Collections of Jellyfin (« Collection 01 »…), by name, a page at a time: Home's « Collections » row and its « See all ».</summary>
    public int BoxSets { get; set; }
    /// <summary>With <see cref="Fillers"/>: a film just added, on top of « Ajoutés récemment ».</summary>
    public bool LatestAdded { get; set; }
    /// <summary>A grid's next page (startIndex past 0) answered « 502 » this many times: Jellyfin asleep, a tunnel cut for a moment.</summary>
    public int FailNextPages { get; set; }

    public MockJellyfin(string media, string shortMedia)
    {
        _media = media; _short = shortMedia;
        object Person(string id, string name, string type, string role = "") => new { Id = id, Name = name, Type = type, Role = role };
        // Jellyfin's BlurHash of each poster (samples of blurha.sh): the cards' soft placeholder until the poster comes.
        string[] hashes = ["LEHV6nWB2yk8pyo0adR*.7kCMdnj", "LGF5]+Yk^6#M@-5c,1J5@[or[Q6.", "L6PZfSi_.AyE_3t7t7R**0o#DgR4", "LKN]Rv%2Tw=w]~RBVZRi};RPxuwH"];
        object Blurs(string id) => new Dictionary<string, Dictionary<string, string>> { ["Primary"] = new() { ["p" + id] = hashes[Math.Abs(id.Sum(x => x)) % hashes.Length] }, ["Backdrop"] = new() { ["b" + id] = hashes[Math.Abs(id.Sum(x => x) + 1) % hashes.Length] } };
        object Movie(string id, string name, int year, double progress, string overview) => new
        {
            Id = id, Name = name, Type = "Movie", ProductionYear = year, RunTimeTicks = FilmSeconds * TimeSpan.TicksPerSecond, CommunityRating = 7.8,
            Overview = overview, Genres = new[] { "Aventure", "Animation" }, ImageTags = new Dictionary<string, string> { ["Primary"] = "p" + id }, ImageBlurHashes = Blurs(id),
            BackdropImageTags = new[] { "b" + id }, OfficialRating = "Tous publics",
            // « Bande-annonce »: « Ciel ouvert » keeps one beside it on the server, « Brume basse » has one on the web only.
            LocalTrailerCount = id == "movie-3" ? 1 : 0,
            RemoteTrailers = id == "movie-2" ? new object[] { new { Url = "https://www.youtube.com/watch?v=mira-check", Name = "Trailer" } } : Array.Empty<object>(), Taglines = id == "movie-1" ? new[] { "Quand le jour tombe, la forêt s’allume." } : [],
            People = new[] { Person("actor-1", "Jeanne Essai", "Actor", "Lina"), Person("actor-2", "Paul Témoin", "Actor", "Le passeur"), Person("director-1", "Réa Lisatrice", "Director") },
            // « Ciel ouvert » is part of a saga: Discover's card of one to complete.
            ProviderIds = id == "movie-3" ? new Dictionary<string, string> { ["TmdbCollection"] = "4343" } : [],
            UserData = new { PlaybackPositionTicks = (long)(progress * FilmSeconds * TimeSpan.TicksPerSecond), Played = false, IsFavorite = id == "movie-2", LastPlayedDate = progress > 0 ? DateTimeOffset.UtcNow.AddHours(-2) : (DateTimeOffset?)null }
        };
        _movies =
        [
            Movie("movie-1", "Les heures bleues", 2025, 0.4, "Sur une île oubliée, deux voyageurs suivent les lumières d’une forêt qui ne s’éveille qu’à la tombée du jour."),
            Movie("movie-2", "Brume basse", 2024, 0, "Un phare, une tempête, et le gardien qui n’avait jamais quitté son rocher."),
            Movie("movie-3", "Ciel ouvert", 2023, 0, "Trois amis traversent le pays en planeur, d’un aérodrome à l’autre.")
        ];
        // Two paragraphs, longer than its page shows (« Read more »).
        _cardFilm = Movie("card-film", "The Lanterns of the Northern Road", 2024, 0, "Decades after her party brought peace to the land, the last mage of the old kingdom sets out again on the road they once took together. On the way she meets the people her friends left behind, and learns what the years she never counted meant to them.\n\nA quiet journey to the north, one village at a time, with a student who has everything to learn and a promise made long ago to keep. Winter closes the passes behind them, and the lanterns that should have guided them home have not been lit for eighty years.");
        // A name that does not hold on two lines at its full size, without a logo.
        _longFilm = Movie("long-film", "Cedar Harbor and the Last Signal Station by Night", 2024, 0, "Un phare, une tempête, et le gardien qui n’avait jamais quitté son rocher.");
        _underWay = [.. Enumerable.Range(1, 8).Select(i => Movie($"way-{i}", $"Le voyage {i}", 2010 + i, .1 * i, ""))];
        object Series(string id, string name, int seasons) => new
        {
            Id = id, Name = name, Type = "Series", ProductionYear = 2022, ChildCount = seasons,
            // « 2022 – 2024 · Ended » on the first one's page, « Since 2022 · Continuing » on the second's (TitleDates); the third has none.
            Status = id switch { "series-1" => "Ended", "series-2" => "Continuing", _ => null }, EndDate = id == "series-1" ? new DateTimeOffset(2024, 5, 1, 12, 0, 0, TimeSpan.Zero) : (DateTimeOffset?)null,
            Overview = $"{name}, la série de démonstration du contrôle de Mira pour Mac.",
            Genres = new[] { "Comédie" }, ImageTags = new Dictionary<string, string> { ["Primary"] = "p" + id }, ImageBlurHashes = Blurs(id), BackdropImageTags = new[] { "b" + id },
            People = new[] { Person("actor-1", "Jeanne Essai", "Actor") }, UserData = new { PlaybackPositionTicks = 0L, Played = false, IsFavorite = false }
        };
        // « Série-fleuve »: fourteen seasons, as Monogatari: past ten the pills are cut to their numbers (« Les numéros »).
        _series = [Series("series-1", "Petite série", 1), Series("series-2", "Longue série", 1), Series("series-3", "Série-fleuve", 14)];
        _episodes["series-1"] = Enumerable.Range(1, 3).Select(i => Episode("series-1", "Petite série", i, 6)).ToList();
        _episodes["series-2"] = Enumerable.Range(1, 130).Select(i => Episode("series-2", "Longue série", i, 6)).ToList();
        _episodes["series-3"] = Enumerable.Range(1, 14).SelectMany(season => Enumerable.Range(1, 2).Select(i => Episode("series-3", "Série-fleuve", i, 6, season))).ToList();
    }
    private static object Episode(string series, string seriesName, int number, int seconds, int season = 1) => new
    {
        Id = season == 1 ? $"{series}-e{number}" : $"{series}-s{season}e{number}", Name = $"Épisode {number}", Type = "Episode", SeriesId = series, SeriesName = seriesName, SeasonId = $"{series}-s{season}",
        ParentIndexNumber = season, IndexNumber = number, RunTimeTicks = seconds * TimeSpan.TicksPerSecond, Overview = $"L’épisode {number}.",
        ImageTags = new Dictionary<string, string> { ["Primary"] = $"p{series}{number}" }, ParentBackdropItemId = series, ParentBackdropImageTags = new[] { "b" + series },
        UserData = new { PlaybackPositionTicks = 0L, Played = false, IsFavorite = false }
    };

    /// <summary>
    /// The friend's Jellyfin as its extension answers a guest: the party's page names its host, Mira/guest/open makes the
    /// guest, its gateway gives the host's group (« Sam's group »), joined or left; its WebSocket is the check's to play.
    /// </summary>
    private async Task<HttpResponseMessage> FriendAsync(HttpRequestMessage request, string path, CancellationToken ct)
    {
        lock (FriendCalls) FriendCalls.Add($"{request.Method} {path}");
        if (PartyGone) return path == "Mira/guest/open" ? Json(new { error = "Ce lien de party n’existe plus." }, HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.NotFound);
        if (path == "Mira/party/" + PartyCode) return Json(new { host = "Sam" });
        if (request.Method == HttpMethod.Post && path == "Mira/guest/open")
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var name = body.RootElement.GetProperty("guest").GetString();
            return Json(new { token = "guest-token", userId = "guest-1", userName = name, serverId = "friend-server", host = "Sam" });
        }
        if (path == "Mira/guest/SyncPlay/List") return Json(new object[] { new { GroupId = "party-group", GroupName = "Sam's group", Participants = new[] { "Sam" }, State = "Idle" } });
        if (request.Method == HttpMethod.Post && (path.StartsWith("Mira/guest/SyncPlay/") || path == "Mira/guest/Sessions/Logout")) return new HttpResponseMessage(HttpStatusCode.NoContent);
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private IEnumerable<object> All => _movies.Concat(_series);
    private object? Find(string id) => All.Concat(_episodes.Values.SelectMany(x => x)).Append(PartsTitle()).Append(PartTwo()).Append(_cardFilm).Append(_longFilm).FirstOrDefault(x => Id(x) == id);

    /// <summary>
    /// « Deux bobines », a film in two files (« cd1 », « cd2 ») as Jellyfin 12.1 gives it, out of the lists: the title
    /// is its first part (PartCount), the second comes from Videos/parts-1/AdditionalParts, an item of its own.
    /// </summary>
    /// <summary>Jellyfin does not answer (its PC off, the network gone): every request of this server fails, as a refused connection does.</summary>
    public bool Unreachable { get; set; }
    /// <summary>The name an administrator gave the account since it signed in.</summary>
    public string? Renamed { get; set; }
    public bool PartsWatched { get; set; }
    /// <summary>Where the second part of « Deux bobines » was left, in ticks (0: never started).</summary>
    public long PartTwoTicks { get; set; }
    private object PartsTitle() => new
    {
        Id = "parts-1", Name = "Deux bobines", Type = "Movie", ProductionYear = 2019, PartCount = 2, RunTimeTicks = 6 * TimeSpan.TicksPerSecond,
        ImageTags = new Dictionary<string, string> { ["Primary"] = "pparts-1" },
        UserData = new { PlaybackPositionTicks = 0L, Played = PartsWatched, IsFavorite = false, LastPlayedDate = PartsWatched ? DateTimeOffset.UtcNow.AddHours(-3) : (DateTimeOffset?)null }
    };
    private object PartTwo() => new
    {
        Id = "parts-1-b", Name = "Deux bobines", Type = "Video", RunTimeTicks = 6 * TimeSpan.TicksPerSecond,
        UserData = new { PlaybackPositionTicks = PartTwoTicks, Played = false, IsFavorite = false, LastPlayedDate = PartTwoTicks > 0 ? DateTimeOffset.UtcNow.AddHours(-2) : (DateTimeOffset?)null }
    };
    private static string Id(object item) => (string)item.GetType().GetProperty("Id")!.GetValue(item)!;
    private static string Name(object item) => (string)item.GetType().GetProperty("Name")!.GetValue(item)!;
    private static string Type(object item) => (string)item.GetType().GetProperty("Type")!.GetValue(item)!;

    private async Task<HttpResponseMessage> RespondAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath.TrimStart('/');
        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
        if (request.RequestUri.Port == 8097) return await FriendAsync(request, path, cancellationToken);
        // Jellyfin's PC off, or the network gone: no answer at all. Its pictures still come, from where they were kept:
        // the captures after this check show the posters.
        if (Unreachable && !path.Contains("/Images/")) throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused (check-server:8096)");
        if (AnotherAt == request.RequestUri.Host)
            return path == "System/Info/Public" ? Json(new { ServerName = "Un autre", Version = "12.4.0", ProductName = "Jellyfin Server", Id = "another-server" })
                : Json(new { error = "This device is no longer in the home: enter its password again." }, HttpStatusCode.Unauthorized);
        if (RouterGave is { } host && request.RequestUri.Host != host) throw new HttpRequestException(HttpRequestError.ConnectionError, "No route to host");
        lock (Calls) Calls.Add($"{request.Method} {path}");
        if (path == "Mira/proof") return Json(new { proof = Mira.Core.ServerProof.Prove(Mira.Core.ServerProof.Key(ProofSecret, query["user"]!), query["nonce"]!, request.RequestUri.Authority) });
        if (await ExtensionAsync(request, path, cancellationToken) is { } extension) return extension;
        if (request.Method == HttpMethod.Post && path.StartsWith("Sessions/Playing"))
        {
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement.Clone();
            lock (Reports) Reports.Add((path switch { "Sessions/Playing" => "start", "Sessions/Playing/Progress" => "progress", _ => "stop" }, body));
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        // Reached over a network (TailnetBench: through Mira's Tailscale node): the sign-in, and the file as it is streamed.
        if (path == "System/Info/Public") return Json(new { Id = "check-server", ServerName = "Jellyfin du contrôle", Version = "10.10.7", ProductName = "Jellyfin Server" });
        if (path == "System/Ping") return Json("Jellyfin Server");
        if (Starting) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        if (request.Method == HttpMethod.Post && path == "Users/AuthenticateByName") return Json(new { AccessToken = "check-token", ServerId = "check-server", User = new { Id = UserId, Name = "Contrôle" } });
        // Jellyfin forgot this session's token (signed out from its dashboard): every request of the account refused.
        // The home's own answers take no session: the home token alone.
        if (Expired && path is not ("Sessions/Logout" or "Mira/home" or "Mira/home/join" or "Mira/home/profiles" or "Mira/home/open" or "Mira/home/close" or "Mira/home/leave")) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        if (Refusing && !path.StartsWith("Mira/home", StringComparison.Ordinal)) return new HttpResponseMessage(HttpStatusCode.Forbidden);
        if (await PagesAsync(request, path, query, cancellationToken) is { } paged) return paged;
        if (await SeasonLineAsync(request, path, query, cancellationToken) is { } line) return line;
        if (await ArrivingAsync(request, path, query, cancellationToken) is { } arriving) return arriving;
        if (path == "Playback/BitrateTest") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[Math.Clamp(int.TryParse(query["size"], out var size) ? size : 0, 0, 10_000_000)]) };
        if (path.StartsWith("Videos/") && path.EndsWith("/stream")) return await FileAsync(request, Short(path.Split('/')[1]) ? _short : _media, cancellationToken);
        if (path == "Videos/parts-1/AdditionalParts") return Items([PartTwo()]);
        // An administrator, whose PC of Jellyfin runs Mira for Windows: « Téléchargements » through the relay of the extension.
        if (path == "Users/Me") return Json(new { Id = UserId, Name = Renamed ?? (Profiled(request) ? _homeCurrent == "user-alex" ? "Alex" : "Sam" : "Contrôle"), Policy = new { IsAdministrator = true } });
        // « Ajouter un ami »: two libraries to share, an account made and limited, codes allowed.
        if (path == "Library/VirtualFolders") return Json(new object[] { new { Name = "Films", CollectionType = "movies", Locations = new[] { "/media/films" }, ItemId = "view-movies" }, new { Name = "Séries", CollectionType = "tvshows", Locations = new[] { "/media/series" }, ItemId = "view-series" } });
        // « Sécurité »: an administrator, an account without a password (the extension's word), the devices.
        if (path == "Users" && request.Method == HttpMethod.Get) return Json(new object[] { new { Id = UserId, Name = "Contrôle", Policy = new { IsAdministrator = true } }, new { Id = "noa-1", Name = "Noa", Policy = new { IsAdministrator = false } } });
        if (path == "Devices") return Json(new { Items = new object[] { new { Id = "check-mac", Name = "Mac du contrôle", AppName = "Mira for Mac", AppVersion = "0.9.16", LastUserId = UserId, LastUserName = "Contrôle", DateLastActivity = DateTimeOffset.UtcNow }, new { Id = "old-tv", Name = "Télé du salon", AppName = "Jellyfin Android TV", LastUserId = "noa-1", LastUserName = "Noa", DateLastActivity = DateTimeOffset.UtcNow.AddDays(-130) } } });
        // « Ton serveur »: Jellyfin left open to the whole Internet.
        if (path == "System/Configuration/network" && request.Method == HttpMethod.Get) return Json(new { EnableRemoteAccess = true, LocalNetworkSubnets = Array.Empty<string>(), RemoteIPFilter = Array.Empty<string>(), IsRemoteIPFilterBlacklist = false });
        if (path == "Mira/home/security" && !NoExtension) return Json(new { known = true, open = new[] { "noa-1" }, guests = Array.Empty<string>() });
        if (request.Method == HttpMethod.Post && path == "Users/New") return Json(new { Id = "friend-1", Name = "Marc" });
        if (path == "Users/friend-1") return Json(new { Id = "friend-1", Name = "Marc", Policy = new { IsAdministrator = false, EnableAllFolders = true, EnableContentDownloading = true } });
        if (request.Method == HttpMethod.Post && path == "Users/friend-1/Policy") { FriendPolicy = await request.Content!.ReadAsStringAsync(cancellationToken); return new HttpResponseMessage(HttpStatusCode.NoContent); }
        if (path == "QuickConnect/Enabled") return Json(true);
        if (path.StartsWith("Mira/") && NoExtension) return new HttpResponseMessage(HttpStatusCode.NotFound);
        if (path.StartsWith("Mira/home")) return await HomeAsync(request, path, cancellationToken);
        if (path.StartsWith("Mira/friend")) return FriendLinks(request, path);
        if (path == "Mira/manifest.webmanifest") return Json(new { name = "Mira" });
        if (path.StartsWith("Mira/torlink")) return await RelayAsync(request, path, cancellationToken);
        // « Watch now »: taken, then where it stands, as the check says it.
        if (path == "Mira/live") return Json(new { id = "live-1" });
        if (path == "Mira/live/live-1" && Live is { } live) return new(HttpStatusCode.OK) { Content = System.Net.Http.Json.JsonContent.Create(live, options: Mira.Core.TorLink.RemoteProtocol.Json) };
        if (path.StartsWith("Mira/live/live-1/")) { LiveOrders.Enqueue(path["Mira/live/live-1/".Length..]); return Json(new { }); }
        if (path.StartsWith("Mira/discover")) return await DiscoverAsync(path, query);
        if (path.StartsWith("Mira/lists")) return await ListsAsync(request, path, cancellationToken);
        // « Regarder ensemble »: each one's app and version, to the members of the group.
        if (path == "Mira/group") return Json(new { apps = GroupApps.Select(x => new { name = x.Name, client = x.Client, version = x.Version }) });
        // Discover asks Jellyfin who directed the library's films, for their TMDB id.
        if (Uri.UnescapeDataString(path) == "Persons/Réa Lisatrice") return Json(new { Id = "director-1", Name = "Réa Lisatrice", Type = "Person", ProviderIds = new { Tmdb = "4242" } });
        // « Extension Mira sur Jellyfin »: its repositories, the plugin installed from Mira's, a restart.
        if (path == "Repositories" && request.Method == HttpMethod.Get) return Json(new object[] { new { Name = "Jellyfin Stable", Url = "https://repo.jellyfin.org/files/plugin/manifest.json", Enabled = true } });
        if (path == "Repositories" && request.Method == HttpMethod.Post) return new HttpResponseMessage(HttpStatusCode.NoContent);
        if (path == "Packages/Installed/Mira" && request.Method == HttpMethod.Post) { PluginInstalled = query["repositoryUrl"] == Mira.Core.MiraWeb.RepositoryFor(Mira.Mac.Services.Updates.Current); return new HttpResponseMessage(HttpStatusCode.NoContent); }
        if (path == "System/Restart" && request.Method == HttpMethod.Post) return new HttpResponseMessage(HttpStatusCode.NoContent);
        // « Retirer de Continuer à regarder »: the resume point taken back.
        if (request.Method == HttpMethod.Post && path.StartsWith("UserItems/") && path.EndsWith("/UserData"))
        {
            using var told = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            if (told.RootElement.TryGetProperty("PlaybackPositionTicks", out var position)) lock (Positions) Positions.Add((path.Split('/')[1], position.GetInt64()));
            return Json(new { });
        }
        if (path.StartsWith("UserPlayedItems/") || path.StartsWith("UserFavoriteItems/")) return Json(new { });
        if (request.Method == HttpMethod.Post && path == "Sessions/Logout") return new HttpResponseMessage(HttpStatusCode.NoContent);
        // « En ce moment sur Jellyfin »: a friend's iPhone, converted, that takes « Arrêter ».
        if (path == "Sessions" && !Watching) return Json(Array.Empty<object>());
        if (path == "Sessions") return Json(new object[]
        {
            new
            {
                Id = "session-phone", UserName = "Marc", DeviceName = "iPhone", Client = "Mira", DeviceId = "phone", RemoteEndPoint = "100.101.102.103", SupportsRemoteControl = true,
                NowPlayingItem = new { Type = "Movie", Name = "Brume basse", RunTimeTicks = 6_000_000_000L },
                PlayState = new { PositionTicks = 1_200_000_000L, IsPaused = false, PlayMethod = "Transcode" },
                TranscodingInfo = new { IsVideoDirect = false, IsAudioDirect = true, VideoCodec = "h264", AudioCodec = "aac", Bitrate = 4_000_000, TranscodeReasons = new[] { "ContainerBitrateExceedsLimit" }, HardwareAccelerationType = "videotoolbox" }
            }
        });
        if (PlacesAnswer(path, query) is { } places) return places;
        if (path.Contains("/Images/") || path == "Items") await Task.Delay(Slow, cancellationToken);
        if (path.Contains("/Images/")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(await ImageAsync(path)) };
        if (path == "UserItems/Resume") { await Task.Delay(SlowResume, cancellationToken); return Items(ResumeTitles is { } many ? _underWay.Take(many) : _movies.Where(x => Id(x) == "movie-1")); }
        if ((path.StartsWith("Items/") && path.Split('/').Length == 2) || path == "Shows/NextUp" || (path.StartsWith("Shows/") && path.EndsWith("/Episodes"))) await Task.Delay(SlowDetails, cancellationToken);
        if (path == "Shows/NextUp") return Items(query["seriesId"] is { } series ? _episodes.GetValueOrDefault(series)?.Take(1) ?? [] : _episodes["series-1"].Take(1));
        if (path is "Items/Filters2" or "Years") await Task.Delay(SlowChoices, cancellationToken);
        if (path == "Items/Filters2") return Json(new { Genres = new[] { "Aventure", "Animation", "Comédie" }.Concat(Enumerable.Range(1, MoreGenres).Select(n => $"Science fiction {n}")).Select(name => new { Name = name }) });
        if (path == "UserViews") return Items(new object[] { new { Id = "view-movies", Name = "Films", CollectionType = "movies" }, new { Id = "view-series", Name = "Séries", CollectionType = "tvshows" } });
        if (path == "Years") return Items(new object[] { new { Id = "y1", Name = "2025" }, new { Id = "y2", Name = "2024" } });
        if (path.StartsWith("Shows/") && path.EndsWith("/Episodes") && RefuseEpisodes) return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        if (path.StartsWith("Shows/") && path.EndsWith("/Episodes")) return Items(_episodes.GetValueOrDefault(path.Split('/')[1]) ?? []);
        // This account's choices in Jellyfin (a collection's watch order…): none kept, a change taken; kept for each account while a check asks for it.
        if (path.StartsWith("DisplayPreferences/") && Preferences is { } kept && query["userId"] is { } whose)
        {
            if (SlowPreferences is { } slow && slow.User == whose) await slow.Until.WaitAsync(cancellationToken);
            if (request.Method != HttpMethod.Get) { kept[whose] = await request.Content!.ReadAsStringAsync(cancellationToken); return new HttpResponseMessage(HttpStatusCode.NoContent); }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(kept.GetValueOrDefault(whose, """{"CustomPrefs":{}}"""), Encoding.UTF8, "application/json") };
        }
        if (path.StartsWith("DisplayPreferences/")) return request.Method == HttpMethod.Get ? Json(new { CustomPrefs = new Dictionary<string, string>() }) : new HttpResponseMessage(HttpStatusCode.NoContent);
        // Items/{id}/LocalTrailers of Jellyfin 12.1: the trailer of « Ciel ouvert », a short video of its own.
        // « Brume basse » in a collection of the three films (a title page's collection row, point 7 of 2026-12-02).
        if (path == "Items/movie-2/Collections") return Items([new { Id = "box-trio", Name = "Trilogie du large", Type = "BoxSet", ImageTags = new Dictionary<string, string>() }]);
        if (path.EndsWith("/Collections")) return Items([]);
        if (path.EndsWith("/LocalTrailers"))
            return Json(path.Split('/')[1] == "movie-3" ? new object[] { new { Id = "trailer-3", Name = "Bande-annonce", Type = "Trailer", ExtraType = "Trailer", MediaType = "Video", RunTimeTicks = 6 * TimeSpan.TicksPerSecond, UserData = new { PlaybackPositionTicks = 0L, Played = false } } } : Array.Empty<object>());
        if (path.EndsWith("/Similar")) await Task.Delay(SlowSimilar, cancellationToken);
        if (path.EndsWith("/Similar")) return Items(_movies.Where(x => !path.Contains(Id(x))));
        if (path.EndsWith("/PlaybackInfo"))
        {
            // « Lecture impossible »: a title Jellyfin has no stream for.
            if (RefusePlayback) return Json(new { PlaySessionId = "refused", MediaSources = Array.Empty<object>() });
            var id = path.Split('/')[1];
            var file = Short(id) ? _short : _media;
            // Its conversion, the same film: the subtitles beside it under the numbers they have now (one may have been deleted).
            if (StreamOverHttp && StreamConverted) return Json(new
            {
                PlaySessionId = $"session-{id}-{++_sessions}", MediaSources = new[] { new { Id = "source-" + id, Protocol = "File", Path = file, SupportsDirectPlay = false, TranscodingUrl = $"/Videos/{id}/stream?PlaySessionId={_sessions}&AudioStreamIndex={StreamSubtitles.Count(x => SubtitlesBeside.Contains(x.File))}",
                MediaStreams = StreamSubtitles.Where(x => SubtitlesBeside.Contains(x.File)).Select((x, i) => (object)new { Index = i, Type = "Subtitle", Codec = "subrip", x.Language, IsExternal = true, IsTextSubtitleStream = true, DeliveryMethod = "External", DeliveryUrl = $"/Videos/{id}/source-{id}/Subtitles/{i}/0/Stream.srt", Path = x.File }).Append(new { Index = StreamSubtitles.Count(x => SubtitlesBeside.Contains(x.File)), Type = "Audio", Codec = "aac", Language = "jpn" }).ToArray() } }
            });
            // Over the network (StreamServer): no file of this Mac, the address of Jellyfin's stream instead.
            if (StreamOverHttp) return Json(new
            {
                PlaySessionId = $"session-{id}-{++_sessions}", MediaSources = new[] { new { Id = "source-" + id, Protocol = "Http", Path = "",
                MediaStreams = StreamSubtitles.Select((x, i) => (object)new { Index = i, Type = "Subtitle", Codec = "subrip", x.Language, IsExternal = true, IsTextSubtitleStream = true, DeliveryMethod = "External", DeliveryUrl = $"/Videos/{id}/source-{id}/Subtitles/{i}/0/Stream.srt", Path = x.File }).ToArray() } }
            });
            return Json(new { PlaySessionId = "session-" + id, MediaSources = new[] { new { Id = "source-" + id, Protocol = "File", Path = file, MediaStreams = Array.Empty<object>() } } });
        }
        if (path.StartsWith("MediaSegments/")) return Json(new { Items = Array.Empty<object>() });
        // « Chercher des sous-titres… »: an extension, and what it finds.
        if (path == "Libraries/AvailableOptions") return Json(new { SubtitleFetchers = new[] { new { Name = "Open Subtitles" } } });
        if (path.StartsWith("Items/") && path.Contains("/RemoteSearch/Subtitles/"))
            return Json(new object[] { new { Id = "sub-1", Name = "Les.heures.bleues.2025.1080p.WEB", ProviderName = "Open Subtitles", Format = "srt", ThreeLetterISOLanguageName = path.Split('/')[^1], DownloadCount = 1200, IsHashMatch = true }, new { Id = "sub-2", Name = "Les heures bleues (2025)", ProviderName = "Open Subtitles", Format = "srt", ThreeLetterISOLanguageName = path.Split('/')[^1], DownloadCount = 40 } });
        // « Delete this file? »: by its number in what Items/{id} lists now, as Jellyfin; the folder of « read-only » files is one it may only read.
        if (request.Method == HttpMethod.Delete && path.StartsWith("Videos/") && path.Contains("/Subtitles/") && int.TryParse(path.Split('/')[^1], out var number) && number < SubtitlesBeside.Count)
        {
            if (SubtitlesBeside[number].StartsWith("/read-only/", StringComparison.Ordinal)) return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            SubtitlesBeside.RemoveAt(number); return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        // « Garder sur Jellyfin »: the file kept beside the film, listed before the others, which all change number.
        if (request.Method == HttpMethod.Post && path.StartsWith("Videos/") && path.EndsWith("/Subtitles"))
        {
            StreamSubtitles = [(KeptSubtitle, "fre"), .. StreamSubtitles.Where(x => x.File != KeptSubtitle)]; SubtitlesBeside.Remove(KeptSubtitle); SubtitlesBeside.Insert(0, KeptSubtitle);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        // « Identifier… »: what Jellyfin's metadata sources propose; « Ajouter à une collection »: a new one made.
        if (request.Method == HttpMethod.Post && path is "Items/RemoteSearch/Movie" or "Items/RemoteSearch/Series")
            return Json(new object[] { new { Name = "Les Heures bleues", ProductionYear = 2025, SearchProviderName = "TheMovieDb", Overview = "Une ville, une nuit, deux inconnus.", ProviderIds = new { Tmdb = "101" } }, new { Name = "Les Heures bleues", ProductionYear = 1998, SearchProviderName = "TheMovieDb", ProviderIds = new { Tmdb = "202" } } });
        if (request.Method == HttpMethod.Post && path == "Collections") { CollectionMade = query["name"]; return Json(new { Id = "collection-1" }); }
        if (path == "Persons")
        {
            var people = new[] { ("actor-1", "Jeanne Essai"), ("actor-2", "Paul Témoin"), ("director-1", "Réa Lisatrice") };
            return Items(people.Where(x => x.Item2.Contains(query["searchTerm"] ?? "", StringComparison.CurrentCultureIgnoreCase))
                .Select(x => (object)new { Id = x.Item1, Name = x.Item2, Type = "Person", ImageTags = new Dictionary<string, string> { ["Primary"] = "p" + x.Item1 } }));
        }
        // A title alone comes with its file, as Jellyfin gives it (« Garder sur ce Mac » reads its size).
        if (path.StartsWith("Items/") && path.Split('/').Length == 2)
        {
            if (Find(path.Split('/')[1]) is not { } item) return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (Type(item) is not ("Movie" or "Episode")) return Json(item);
            var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(Placed(item)))!.AsObject();
            var file = Id(item).StartsWith("series") ? _short : _media;
            node["MediaSources"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["Id"] = "source-" + Id(item), ["Container"] = Path.GetExtension(file).TrimStart('.'), ["Size"] = new FileInfo(file).Length, ["Protocol"] = "File", ["Path"] = file, ["MediaStreams"] = new System.Text.Json.Nodes.JsonArray([.. SubtitlesBeside.Select((x, i) => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject { ["Index"] = i, ["Type"] = "Subtitle", ["Codec"] = "subrip", ["Language"] = StreamSubtitles.FirstOrDefault(s => s.File == x).Language ?? "fre", ["IsExternal"] = true, ["Path"] = x }).Concat(StreamConverted ? [new System.Text.Json.Nodes.JsonObject { ["Index"] = SubtitlesBeside.Count, ["Type"] = "Audio", ["Codec"] = "aac", ["Language"] = "jpn" }] : [])]) });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json") };
        }
        if (path.StartsWith("Items/") && path.EndsWith("/Download")) return await FileAsync(request, path.Split('/')[1].StartsWith("series") ? _short : _media, cancellationToken);
        if (path == "Items")
        {
            if (query["parentId"] == "box-trio") return Items(_movies);
            IEnumerable<object> items = All;
            // TheTVDB's episodes, as its plugin adds them (EpisodeShelf): « Longue série » lacks its last episodes of season 1,
            // aired, and has the next ones coming; it has no season 2, aired, nor its season 3, coming.
            if (query["locationTypes"] == "Virtual")
            {
                Interlocked.Increment(ref _virtualAsked);
                var today = DateTime.UtcNow.Date;
                object Virtual(int season, int number, int days) => new { Id = $"series-2-v{season}-{number}", Name = "", Type = "Episode", LocationType = "Virtual", SeriesId = "series-2", SeriesName = "Longue série", ParentIndexNumber = season, IndexNumber = number, PremiereDate = today.AddDays(days).ToString("yyyy-MM-ddT00:00:00.0000000Z", System.Globalization.CultureInfo.InvariantCulture) };
                return Items([Virtual(1, 131, -9), Virtual(1, 132, -2), Virtual(1, 133, 3), Virtual(1, 134, 10), Virtual(1, 135, 17), Virtual(2, 1, -30), Virtual(2, 2, -23), Virtual(2, 3, -16), Virtual(3, 1, 5)]);
            }
            // « Nouvel épisode »: Jellyfin's newest episodes not watched yet, and the series they belong to (a favourite).
            if (query["includeItemTypes"] == "Episode" && query["sortBy"] == "DateCreated")
                return Items(NewEpisodeAt is { } added ? [new { Id = "series-1-e4", Name = "Le retour", Type = "Episode", SeriesId = "series-1", SeriesName = "Petite série", ParentIndexNumber = 1, IndexNumber = 4, DateCreated = added, ImageTags = new Dictionary<string, string>(), UserData = new { Played = false } }] : []);
            // The Downloads page: the posters and wide pictures of what it shows (JellyfinClient.PostersAsync).
            if (query["enableImageTypes"] == "Primary,Backdrop,Thumb" && query["ids"] is { } shown)
                return Items(shown.Split(',').Select(x => (object)new { Id = x, Name = x, Type = x[0] == 'a' ? "Series" : "Movie", ImageTags = new Dictionary<string, string> { ["Primary"] = "p" + x }, BackdropImageTags = new[] { "b" + x } }));
            if (query["ids"] == "series-1") return Items([new { Id = "series-1", Name = "Petite série", Type = "Series", UserData = new { IsFavorite = true, Played = false } }]);
            if (query["ids"] is { } ids) return Items(ids.Split(',').Select(x => (object)new { Id = x, Name = "Saison 1", Type = "Season", ImageTags = new Dictionary<string, string>() }));
            if (query["includeItemTypes"] == "BoxSet" && BoxSets > 0)
            {
                var boxes = Enumerable.Range(1, BoxSets).Select(i => (object)new
                {
                    Id = $"box-{i}", Name = $"Collection {i:00}", Type = "BoxSet", ChildCount = 3, ImageTags = new Dictionary<string, string>(), BackdropImageTags = Array.Empty<string>(),
                    UserData = new { PlaybackPositionTicks = 0L, Played = false, IsFavorite = false }
                }).ToList();
                var from = int.TryParse(query["startIndex"], out var skip) ? skip : 0;
                var most = int.TryParse(query["limit"], out var take) ? take : boxes.Count;
                return Json(new { Items = boxes.Skip(from).Take(most).ToList(), TotalRecordCount = boxes.Count });
            }
            if (query["includeItemTypes"] is { } types) items = items.Where(x => types.Split(',').Contains(Type(x)));
            if (query["searchTerm"] is { } search) items = items.Where(x => Name(x).Contains(search, StringComparison.CurrentCultureIgnoreCase));
            if (query["isFavorite"] == "true") items = items.Where(x => Id(x) == "movie-2");
            if (query["personIds"] is { } person) items = items.Where(x => person.StartsWith("actor") || Type(x) == "Movie");
            // « Ajoutés récemment » of a large library (Fillers): the newest first, one page asked at a time.
            if (Fillers > 0 && query["includeItemTypes"] == "Movie,Series" && query["sortBy"]?.StartsWith("DateCreated") == true
                && new[] { "parentId", "searchTerm", "isFavorite", "personIds", "studioIds", "genres", "years" }.All(x => query[x] is null))
            {
                object Filler(int i, string name) => new
                {
                    Id = $"filler-{i}", Name = name, Type = "Movie", ProductionYear = 2020, RunTimeTicks = FilmSeconds * TimeSpan.TicksPerSecond,
                    ImageTags = new Dictionary<string, string>(), BackdropImageTags = Array.Empty<string>(), UserData = new { PlaybackPositionTicks = 0L, Played = false, IsFavorite = false }
                };
                var latest = (LatestAdded ? [Filler(0, "Arrivé à l’instant")] : new List<object>()).Concat(items).Concat(Enumerable.Range(1, Fillers).Select(i => Filler(i, $"Titre {i}"))).ToList();
                var start = int.TryParse(query["startIndex"], out var first) ? first : 0;
                if (start > 0 && FailNextPages > 0) { FailNextPages--; return new HttpResponseMessage(HttpStatusCode.BadGateway); }
                var limit = int.TryParse(query["limit"], out var most) ? most : latest.Count;
                return Json(new { Items = latest.Skip(start).Take(limit).ToList(), TotalRecordCount = latest.Count });
            }
            return Items(items);
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }
    /// <summary>« Discover » of Mira's extension (Mira/discover), with TMDB's answers as the server relays them.</summary>
    public List<string> DiscoverAsked { get; } = [];
    private async Task<HttpResponseMessage> DiscoverAsync(string path, System.Collections.Specialized.NameValueCollection query)
    {
        if (path == "Mira/discover") return Json(new { version = 1 });
        if (path == "Mira/discover/image")
        {
            if (Mira.Core.Discover.TmdbPaths.Image(query["path"]) is not { } picture) return new HttpResponseMessage(HttpStatusCode.BadRequest);
            var bytes = await ImageAsync($"Items/tmdb{picture.Split('/')[^1].Split('.')[0]}/Images/{(picture.Contains("/b") ? "Backdrop" : "Primary")}");
            var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            answer.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            return answer;
        }
        if (path != "Mira/discover/api") return new HttpResponseMessage(HttpStatusCode.NotFound);
        var asked = query["path"] ?? "";
        lock (DiscoverAsked) DiscoverAsked.Add(asked);
        var today = DateTime.UtcNow.Date;
        object Film(int id, string title, int days, int votes = 400, string? job = null) => new
        {
            id, title, original_title = title, release_date = today.AddDays(days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            overview = $"{title} : un film que la bibliothèque du contrôle n’a pas.", poster_path = $"/p{id}.jpg", backdrop_path = $"/b{id}.jpg",
            vote_average = 7.4, vote_count = votes, popularity = 50.0 + id % 7, genre_ids = new[] { 12, 16 }, original_language = "fr", job
        };
        return asked switch
        {
            "/3/person/4242/movie_credits" => Json(new { cast = Array.Empty<object>(), crew = new[] { Film(9001, "Le Grand Large", -800, 4000, "Director"), Film(9002, "Les Îles", -1600, job: "Director"), Film(9003, "Après la pluie", 60, 0, "Director"), Film(9004, "Le Monteur", -400, job: "Editor") } }),
            "/3/collection/4343" => Json(new { id = 4343, name = "La saga du ciel", backdrop_path = "/b4343.jpg", parts = new[] { Film(9401, "Ciel couvert", -700) } }),
            // The week's trends: the number one beside the pick, the Top 10 under it (« La une », its outlined ranks).
            "/3/trending/all/week" => Json(new { results = Enumerable.Range(9301, 6).Select(id => (object)Film(id, $"Tendance {id - 9300}", -200 - id % 9 * 30)).ToArray() }),
            "/3/movie/upcoming" => Json(new { results = new[] { Film(9101, "Bientôt l’hiver", 30, 0), Film(9102, "Le Retour du phare", 90, 0) } }),
            // The genre's row (and the moods'): three left once « Le Grand Large », in the director's row already, is out.
            "/3/discover/movie" => Json(new { results = new[] { Film(9201, "Les Cerfs-volants", -300), Film(9202, "La Ligne claire", -500), Film(9203, "Un été au port", -900), Film(9001, "Le Grand Large", -800) } }),
            "/3/movie/9001" => Json(new
            {
                id = 9001, title = "Le Grand Large", original_title = "Le Grand Large", release_date = today.AddDays(-800).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                overview = "Le Grand Large : un film que la bibliothèque du contrôle n’a pas.", poster_path = "/p9001.jpg", backdrop_path = "/b9001.jpg", vote_average = 7.4, vote_count = 4000, popularity = 51.0,
                runtime = 104, tagline = "La mer, encore.", imdb_id = "tt0000001", genres = new[] { new { id = 12, name = "Aventure" } },
                videos = new { results = new[] { new { site = "YouTube", type = "Trailer", key = "mira-check-1", official = true } } },
                release_dates = new { results = new[] { new { iso_3166_1 = "FR", release_dates = new[] { new { certification = "U" } } } } },
            }),
            _ => Json(new { status_message = "not found" }, HttpStatusCode.NotFound),
        };
    }
    /// <summary>The short video: an episode, or a trailer.</summary>
    private static bool Short(string id) => id.StartsWith("series") || id.StartsWith("trailer") || id.StartsWith("parts");
    /// <summary>The time the library's lists and pictures take: the cards' shapes and soft placeholders while they come.</summary>
    public TimeSpan Slow { get; set; }
    /// <summary>The time the genres and years take: the grid of Films comes without waiting for them.</summary>
    public TimeSpan SlowChoices { get; set; }
    /// <summary>The times TheTVDB's episodes (the virtual ones) were asked for: kept a minute by the session.</summary>
    public int VirtualAsked => Volatile.Read(ref _virtualAsked);
    private int _virtualAsked;
    /// <summary>The time the similar titles take: the rows under a title's page while the page is read again.</summary>
    public TimeSpan SlowSimilar { get; set; }
    /// <summary>A Jellyfin far away for a title page: its details, a series' episodes and next one each come this late.</summary>
    public TimeSpan SlowDetails { get; set; }
    /// <summary>A series' episodes refused (500) while true: « Réessayer » in their place.</summary>
    public bool RefuseEpisodes { get; set; }
    /// <summary>The name of the collection « Ajouter à une collection » made.</summary>
    public string? CollectionMade { get; private set; }
    /// <summary>No stream for any title while true: the player's « Lecture impossible ».</summary>
    public bool RefusePlayback { get; set; }
    /// <summary>The titles come over the network while true, from <see cref="StreamServer"/>, never as files of this Mac.</summary>
    public bool StreamOverHttp { get; set; }
    /// <summary>With <see cref="StreamOverHttp"/>: Jellyfin converts, the text subtitles of <see cref="SubtitlesBeside"/> beside its video.</summary>
    public bool StreamConverted { get; set; }
    /// <summary>The subtitle files beside a film over the network: their path on the server and their language.</summary>
    public IReadOnlyList<(string File, string Language)> StreamSubtitles { get; set; } = [];
    /// <summary>Where a subtitle file sent to this Jellyfin is kept.</summary>
    public const string KeptSubtitle = "/media/Film.0.fre.srt";
    private int _sessions;
    /// <summary>« Get season 2 » of « Longue série » finds three packs while true, nothing of it otherwise.</summary>
    public bool MissingPacks { get; set; } = true;
    /// <summary>The video of a title.</summary>
    public string FileOf(string id) => Short(id) ? _short : _media;
    /// <summary>The policy « Ajouter un ami » sent for the friend's account.</summary>
    public string? FriendPolicy { get; private set; }
    private async Task<HttpResponseMessage> RelayAsync(HttpRequestMessage request, string path, CancellationToken ct)
    {
        const long GiB = 1L << 30, MiB = 1L << 20;
        // « Get season 2 » of « Longue série »: four packs of it while MissingPacks, otherwise another title's results.
        if (request.Method == HttpMethod.Post && path == "Mira/torlink/search")
        {
            var asked = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
            var query = asked.TryGetProperty("query", out var q) ? q.GetString() ?? "" : "";
            return Json(new { id = MissingPacks && Mira.Core.TorLink.ReleaseRanking.TitleKey(query).StartsWith("longueserie", StringComparison.Ordinal) ? "search-2" : "search-1" });
        }
        if (path == "Mira/torlink/search/search-2")
        {
            object Pack(string id, string name, double gib, int seeders) => new { id, name, size = (long)(gib * GiB), seeders, leechers = seeders / 10, source = "1337x", added = (long?)null };
            return Json(new
            {
                id = "search-2", query = "Longue série S02", category = "tv", state = "done", error = (string?)null,
                results = new[]
                {
                    Pack("p1", "Longue.Serie.S02.1080p.WEB-DL.AV1.MULTI-GRP", 4.2, 24),
                    Pack("p2", "Longue.Serie.S02.2160p.WEB-DL.HDR.HEVC.MULTI-GRP", 11.8, 61),
                    Pack("p3", "Longue.Serie.S02.720p.WEB-DL.x264.VOSTFR-GRP", 1.1, 9),
                    Pack("p4", "Longue.Serie.S02.1080p.WEB-DL.x264.VOSTFR-GRP", 2.3, 18),
                }
            });
        }
        if (path == "Mira/torlink/search/search-1")
        {
            object Hit(string id, string name, double gib, int seeders, string source) => new { id, name, size = (long)(gib * GiB), seeders, leechers = seeders / 10, source, added = (long?)null };
            return Json(new
            {
                id = "search-1", query = "Brume basse", category = "movies", state = "done", error = (string?)null,
                results = new[]
                {
                    Hit("h1", "Brume.Basse.2024.720p.WEBRip.x264-YTS", 1.1, 900, "YTS"),
                    Hit("h2", "Brume.Basse.2024.MULTI.1080p.BluRay.x264-NOTAG", 8.9, 140, "1337x"),
                    Hit("h3", "Brume.Basse.2024.FRENCH.1080p.WEB-DL.H264-GRP", 3.1, 320, "1337x"),
                    Hit("h4", "Brume.Basse.2024.2160p.WEB-DL.HDR.HEVC-GRP", 15.2, 80, "1337x")
                }
            });
        }
        // « Coller un lien magnet »: the server PC reads the link (a season of « Longue série », its sample).
        if (request.Method == HttpMethod.Post && path == "Mira/torlink/look") return Json(new { id = "look-1" });
        if (path == "Mira/torlink/look/look-1")
        {
            const string season = "Longue.Serie.S02.1080p.WEB-DL.x264-GRP";
            var files = Enumerable.Range(1, 12).Select(n => new { index = n - 1, path = $"{season}/Longue.Serie.S02E{n:00}.1080p.WEB-DL.x264-GRP.mkv", size = 14 * GiB / 10 + n * 31 * MiB })
                .Append(new { index = 12, path = $"{season}/Sample/sample.mkv", size = 60 * MiB });
            return Json(new { id = "look-1", state = "done", name = season, files, place = new { root = "Séries", folder = "Longue série", exists = true }, error = (string?)null });
        }
        if (request.Method == HttpMethod.Post && path == "Mira/torlink/requests")
        {
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
            // A link read, its files chosen: « magnet » and how many of them.
            if (body.TryGetProperty("files", out var chosen) && chosen.ValueKind == JsonValueKind.Array) { lock (Requests) Requests.Add($"magnet:{chosen.GetArrayLength()}"); return Json(new { id = "request-" + Requests.Count }); }
            lock (Requests) Requests.Add(body.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "magnet");
            return Json(new { id = "request-" + Requests.Count });
        }
        if (request.Method != HttpMethod.Get || path != "Mira/torlink") return new HttpResponseMessage(HttpStatusCode.NotFound);
        List<string> sent; lock (Requests) sent = [.. Requests];
        if (DownloadsState != "") return Json(ServerAtRest());
        return Json(new
        {
            agent = new { name = "SALON-PC", online = true, seen = DateTimeOffset.UtcNow, accepting = true, problem = (string?)null, seasons = true, free = 54 * (1L << 40) / 10, looks = true },
            requests = sent.Select((name, i) => new { id = $"request-{i + 1}", name, size = 3 * GiB, infoHash = "", state = "waiting", error = (string?)null, created = DateTimeOffset.UtcNow }),
            controls = Array.Empty<object>(),
            downloads = new[]
            {
                new { id = "download-1", name = "Ciel.Ouvert.2023.MULTI.1080p.WEB-DL.x264-GRP", status = "downloading", progress = 41, speed = 2 * MiB, peers = 12, size = 29 * GiB / 10, downloaded = 12 * GiB / 10, eta = 750L },
                // A name too long for its column: cut short, it slides under the pointer.
                new { id = "download-2", name = "La.Tres.Longue.Traversee.Des.Heures.Bleues.Au.Bout.Du.Monde.2024.MULTI.1080p.BluRay.x265-GRP", status = "paused", progress = 8, speed = 0L, peers = 0, size = 9 * GiB, downloaded = 7 * GiB / 10, eta = 0L }
            },
            placed = new[] { new { id = "placed-1", title = "Les heures bleues", status = "rangé dans Films", itemId = "movie-1", ok = true } },
            // « Suivre une série »: its next episode chosen and waiting its turn, its latest taken, the one coming.
            follows = new[]
            {
                new
                {
                    id = "follow-1", seriesId = "series-2", name = "Longue série", query = (string?)null, created = DateTimeOffset.UtcNow.AddDays(-10), @checked = DateTimeOffset.UtcNow.AddHours(-1),
                    next = DateTimeOffset.UtcNow.AddHours(5), checking = false, note = (object?)null, latest = "S01E130",
                    taken = new[] { new { episode = "S01E130", name = "Longue.Serie.S01E130.1080p.WEB.x264-GRP", at = DateTimeOffset.UtcNow.AddDays(-2) } },
                    picks = new[] { new { id = "pick-1", episode = "S01E131", name = "Longue.Serie.S01E131.1080p.WEB.x264-GRP", size = GiB, state = "waiting", sendAt = DateTimeOffset.UtcNow.AddMinutes(6), error = (string?)null } },
                    airs = new { episode = "S01E133", day = DateTimeOffset.UtcNow.Date.AddDays(3) }
                }
            }
        });
    }
    /// <summary>The server PC as the Downloads page asks for it: "" busy (above), « rest » nothing coming, five series followed and a shelf of titles placed, « closed » the same with Mira closed there, « never » Mira never opened there.</summary>
    public string DownloadsState { get; set; } = "";
    private object ServerAtRest()
    {
        var now = DateTimeOffset.UtcNow; var closed = DownloadsState == "closed"; var going = DownloadsState is "coming" or "checking" or "episodes";
        if (DownloadsState == "never") return new { agent = (object?)null, requests = Array.Empty<object>(), controls = Array.Empty<object>(), downloads = Array.Empty<object>(), placed = Array.Empty<object>(), follows = Array.Empty<object>() };
        return new
        {
            agent = new { name = "SALON-PC", online = !closed, seen = closed ? now.AddHours(-3) : now, accepting = !closed, problem = (string?)null, seasons = true, free = 54 * (1L << 40) / 10, looks = true, live = going, handover = going },
            requests = Array.Empty<object>(), controls = Array.Empty<object>(),
            // « coming »: two seasons about to be whole. « checking »: whole, the server PC reading their pieces back; the second from an agent that doesn't say how far.
            // « episodes »: a queue of one series, whose names only their end tells apart.
            downloads = !going ? Array.Empty<object>() : DownloadsState == "episodes" ?
            [
                .. Enumerable.Range(4, 3).Select(i => (object)new { id = $"download-{i}", name = $"Une.Serie.Au.Nom.Assez.Long.S01E{i:00}.1080p.WEB-DL.MULTI.x265-GRP", status = "downloading", progress = 62, speed = 114L << 20, peers = 128, size = 5L << 30, downloaded = 3L << 30, eta = i == 4 ? 38100L : i == 5 ? 17L : 300L }),
                new { id = "download-7", name = "Une.Serie.Au.Nom.Assez.Long.S03.1080p.WEB-DL.MULTI.x265-GRP", status = "queued", progress = 0, speed = 0L, peers = 0, size = 53L << 30, downloaded = 0L }
            ] : DownloadsState == "coming" ?
            [
                new { id = "download-1", name = "Longue.Serie.S03.1080p.BluRay.MULTI.x265-GRP", status = "downloading", progress = 99, speed = 60L << 20, peers = 14, size = 53L << 30, downloaded = 52L << 30, eta = 17L },
                new { id = "download-2", name = "Longue.Serie.S02.1080p.BluRay.MULTI.x265-GRP", status = "downloading", progress = 99, speed = 60L << 20, peers = 9, size = 83L << 30, downloaded = 82L << 30, eta = 17L }
            ] :
            [
                new { id = "download-1", name = "Longue.Serie.S03.1080p.BluRay.MULTI.x265-GRP", status = "downloading", progress = 100, speed = 0L, peers = 14, size = 53L << 30, downloaded = 53L << 30, eta = 3900L, @checked = 30 },
                new { id = "download-2", name = "Longue.Serie.S02.1080p.BluRay.MULTI.x265-GRP", status = "downloading", progress = 100, speed = 0L, peers = 9, size = 83L << 30, downloaded = 83L << 30 }
            ],
            placed = Enumerable.Range(1, 16).Select(i => new { id = $"placed-{i}", title = i == 1 ? "Les heures bleues" : $"Film rangé {i}", status = "rangé dans Films", itemId = "b" + i.ToString("x31"), ok = true }),
            follows = Enumerable.Range(1, 5).Select(i => new
            {
                id = $"follow-{i}", seriesId = "a" + i.ToString("x31"), name = i == 2 ? "Longue série" : $"Série suivie {i}, au nom assez long pour être coupé dans une petite fenêtre", query = i == 3 ? "Shirizu" : null, created = now.AddDays(-10), @checked = now.AddHours(-1),
                next = now.AddHours(4 + i), checking = false, note = new { kind = i == 4 ? "unknown" : "nothing", episode = "S01E01" }, latest = "S01E01", taken = Array.Empty<object>(), picks = Array.Empty<object>(),
                airs = i == 5 ? null : new { episode = $"S01E{i + 1:00}", day = now.Date.AddDays(i) }
            })
        };
    }
    /// <summary>A video as Jellyfin streams the file as it is (Videos/{id}/stream?static=true): whole, or the range mpv asks for.</summary>
    private static async Task<HttpResponseMessage> FileAsync(HttpRequestMessage request, string file, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(file, ct);
        HttpResponseMessage response;
        if (request.Headers.Range?.Ranges.FirstOrDefault() is not { } range) response = new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
        else
        {
            // « bytes=a-b », « bytes=a- », or the last n bytes (« bytes=-n »).
            long from = range.From ?? Math.Max(0, bytes.Length - (range.To ?? 0)), to = range.From is not null && range.To is { } end ? Math.Min(end, bytes.Length - 1) : bytes.Length - 1;
            if (from >= bytes.Length || from > to) return new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable);
            response = new(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(bytes, (int)from, (int)(to - from + 1)) };
            response.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(from, to, bytes.Length);
        }
        response.Content.Headers.ContentType = new("video/x-matroska");
        response.Headers.AcceptRanges.Add("bytes");
        return response;
    }
    private HttpResponseMessage Items(IEnumerable<object> items) { var list = items.Select(Placed).ToList(); return Json(new { Items = list, TotalRecordCount = list.Count }); }
    /// <summary>
    /// « Le foyer » as the extension answers it (HomeController of Mira.Jellyfin): the family's side by the home token in
    /// X-Mira-Home, its refusals by status (401 wrong password or out of the home, 403 a PIN, with what is left), then the
    /// administrator's side. Each profile opens a session of the check's account, under the home's device id.
    /// </summary>
    private async Task<HttpResponseMessage> HomeAsync(HttpRequestMessage request, string path, CancellationToken ct)
    {
        // Sam's profile is the stand-in's own account (UserId), as a profile's id is its Jellyfin account's: Mira opened
        // again resumes it (HomeStart.Resumes compares the two).
        object[] Profiles() => [new { id = HomeUser, name = "Sam", imageTag = (string?)null, pin = false }, new { id = "user-alex", name = "Alex", imageTag = (string?)null, pin = true }];
        var body = request.Content is null ? default : JsonDocument.Parse(await request.Content.ReadAsStringAsync(ct) is { Length: > 0 } text ? text : "{}").RootElement.Clone();
        string? Field(string name) => body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var token = request.Headers.TryGetValues(Mira.Core.JellyfinClient.HomeHeader, out var tokens) ? tokens.FirstOrDefault() : null;
        if (path == "Mira/home") return Json(new { home = HomeOn });
        if (path is "Mira/home/join" or "Mira/home/profiles" or "Mira/home/open" && HomeDown) throw new HttpRequestException("Connexion refusée (contrôle).");
        if (request.Method == HttpMethod.Post && path == "Mira/home/join")
        {
            if (!HomeOn) return Json(new { error = "This Jellyfin has no home." }, HttpStatusCode.NotFound);
            if (Field("password") != HomePassword) return Json(new { error = "Wrong password." }, HttpStatusCode.Unauthorized);
            _homeCurrent = null; HomeForgot = false;
            return Json(new { token = HomeToken, profiles = Profiles(), deviceId = "mira-home-check" });
        }
        if (path is "Mira/home/profiles" or "Mira/home/open" or "Mira/home/close" or "Mira/home/leave" && (token != HomeToken || !HomeOn || HomeForgot))
            return Json(new { error = "This device is no longer in the home." }, HttpStatusCode.Unauthorized);
        if (path == "Mira/home/profiles") return Json(new { profiles = Profiles(), current = _homeCurrent, deviceId = "mira-home-check" });
        if (request.Method == HttpMethod.Post && path == "Mira/home/open")
        {
            var profile = Field("profile");
            if (profile == "user-alex")
            {
                var pin = Field("pin");
                if (string.IsNullOrEmpty(pin)) return Json(new { error = "This profile has a PIN.", pin = true }, HttpStatusCode.Forbidden);
                if (pin != AlexPin) { _pinLeft--; return Json(new { error = "Wrong PIN.", pin = true, left = _pinLeft }, HttpStatusCode.Forbidden); }
                _pinLeft = 5;
            }
            else if (profile != HomeUser) return Json(new { error = "This profile is no longer in the home." }, HttpStatusCode.NotFound);
            _homeCurrent = profile;
            return Json(new { accessToken = "check-token", userId = profile == "user-alex" ? UserId : HomeUser, userName = profile == "user-alex" ? "Alex" : "Sam", deviceId = "mira-home-check", serverId = "check-server" });
        }
        if (request.Method == HttpMethod.Post && path is "Mira/home/close" or "Mira/home/leave") { lock (Calls) Calls.Add("POST " + path); return new HttpResponseMessage(HttpStatusCode.NoContent); }
        // The administrator's side.
        if (path == "Mira/home/settings")
            return Json(new
            {
                home = HomeOn, changed = HomeOn ? DateTimeOffset.UtcNow.AddDays(-3) : (DateTimeOffset?)null, minPassword = 8,
                profiles = new object[]
                {
                    new { id = UserId, name = "Contrôle", imageTag = (string?)null, admin = true, disabled = false, offered = false, pin = false, allLibraries = true, maxRating = (string?)null },
                    new { id = "user-sam", name = "Sam", imageTag = (string?)null, admin = false, disabled = false, offered = true, pin = false, allLibraries = true, maxRating = (string?)null },
                    new { id = "user-alex", name = "Alex", imageTag = (string?)null, admin = false, disabled = false, offered = true, pin = true, allLibraries = false, maxRating = "FR-12" },
                },
                devices = HomeOn ? (HomeJoined ? new object[] { new { id = "device-3", name = "Mira on Alex’s Mac", joined = DateTimeOffset.UtcNow, seen = DateTimeOffset.UtcNow, profile = (string?)null, profileName = (string?)null, waiting = false } } : []).Concat(new object[] { new { id = "device-1", name = "Mira on MAISON-PC", joined = DateTimeOffset.UtcNow.AddDays(-2), seen = DateTimeOffset.UtcNow.AddHours(-1), profile = "user-sam", profileName = "Sam", waiting = false }, new { id = "device-2", name = "Mira on iPhone de Sam", joined = DateTimeOffset.UtcNow.AddDays(-9), seen = DateTimeOffset.UtcNow.AddDays(-4), profile = (string?)null, profileName = (string?)null, waiting = true } }) : [],
            });
        if (path == "Mira/home/tailnet" && request.Method == HttpMethod.Get)
            return PolicyFixed
                ? Json(new { connected = true, connectedAt = DateTimeOffset.UtcNow.AddDays(-1), clientId = "k-check", server = "100.88.12.34", port = 8096, policy = "ok", open = Array.Empty<object>(), undoUntil = DateTimeOffset.UtcNow.AddMinutes(10), devices = Array.Empty<object>() })
                : Json(new
                {
                    connected = true, connectedAt = DateTimeOffset.UtcNow.AddDays(-1), clientId = "k-check", server = "100.88.12.34", port = 8096, policy = "too-open",
                    open = new[] { new { section = "grants", number = 1, sources = new[] { "*" } } },
                    fix = new object[] { new { kind = "narrow", section = "grants", number = 1, sources = new[] { "autogroup:member", "autogroup:shared" } }, new { kind = "grant", section = (string?)null, number = 0, sources = (string[]?)null } },
                    devices = Array.Empty<object>(),
                });
        if (request.Method == HttpMethod.Post && path == "Mira/home/tailnet/fix")
        {
            lock (HomeAdmin) HomeAdmin.Add("POST " + path);
            PolicyFixed = true;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        if (request.Method == HttpMethod.Post && path == "Mira/home/link")
        {
            lock (HomeAdmin) HomeAdmin.Add("POST " + path);
            var data = JsonSerializer.SerializeToUtf8Bytes(new { v = 1, name = "Jellyfin du contrôle", id = "check-server", url = "http://100.88.12.34:8096", key = "tskey-auth-check", until = DateTimeOffset.UtcNow.AddHours(48).ToUnixTimeSeconds() });
            return Json(new { link = Mira.Core.Family.HomeLink.Page + Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_'), expires = DateTimeOffset.UtcNow.AddHours(48) });
        }
        if (request.Method == HttpMethod.Put || request.Method == HttpMethod.Delete)
        {
            lock (HomeAdmin) HomeAdmin.Add(request.Method.Method + " " + path);
            if (path == "Mira/home/password") HomeOn = Field("password") is not null;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// « Inviter un ami » by a link, the administrator's side (FriendController of Mira.Jellyfin): Marc's link used by a
    /// device that waits at the door until « Let in », then in.
    /// </summary>
    private HttpResponseMessage FriendLinks(HttpRequestMessage request, string path)
    {
        if (path == "Mira/friend" && request.Method == HttpMethod.Get)
            return Json(new
            {
                tailnet = "ok", tag = "tag:mira-friend",
                invites = new object[] { new { id = "invite-1", user = "friend-1", name = "Marc", created = DateTimeOffset.UtcNow.AddHours(-1), until = DateTimeOffset.UtcNow.AddHours(47), used = DateTimeOffset.UtcNow.AddMinutes(-5), state = "used" } },
                devices = new object[] { new { id = "friend-device-1", user = "friend-1", name = "Mira on Sam’s Mac", joined = DateTimeOffset.UtcNow.AddMinutes(-5), tailnet = true, lastSeen = (DateTimeOffset?)null, waiting = FriendKnocking } },
            });
        if (request.Method == HttpMethod.Post && path == "Mira/friend/devices/friend-device-1/approve")
        {
            lock (HomeAdmin) HomeAdmin.Add("POST " + path);
            FriendKnocking = false;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

    /// <summary>Artwork drawn by Avalonia: a tone per title and its name, in the requested shape.</summary>
    private async Task<byte[]> ImageAsync(string path)
    {
        lock (_images) if (_images.TryGetValue(path, out var hit)) return hit;
        var id = path.Split('/')[1]; var type = path.Split('/')[3];
        var name = Find(id) is { } item ? Name(item) : id;
        var bytes = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var (width, height) = type == "Primary" && !id.Contains("-e") ? (400, 600) : (960, 540);
            var hue = Math.Abs(id.GetHashCode() % 360);
            var tone = new Avalonia.Media.HsvColor(1, hue, 0.45, 0.45).ToRgb();
            var art = new Border
            {
                Width = width, Height = height,
                Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(tone, 0), new GradientStop(Color.Parse("#101014"), 1) } },
                Child = new TextBlock { Text = name, FontSize = width / 11.0, FontWeight = FontWeight.Bold, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24) }
            };
            art.Measure(new Size(width, height)); art.Arrange(new Rect(0, 0, width, height));
            using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
            bitmap.Render(art);
            using var stream = new MemoryStream(); bitmap.Save(stream);
            return stream.ToArray();
        });
        lock (_images) _images[path] = bytes;
        return bytes;
    }
}
