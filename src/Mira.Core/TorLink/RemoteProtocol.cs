using System.Text.Json;

namespace Mira.Core.TorLink;

// « Télécharger sur le PC serveur »: what Mira for Windows on the PC of Jellyfin and the extension's relay
// (Mira.Jellyfin/TorLinkRelay, which compiles this file) exchange at each visit, POST /Mira/torlink/agent.

/// <summary>The JSON of these exchanges: camelCase, read whatever the case.</summary>
public static class RemoteProtocol
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}

/// <summary>
/// The agent's report: its name, whether its TorLink can take downloads now (<paramref name="Accepting"/>), or why not
/// (<paramref name="Problem"/>), TorLink's downloads and the latest titles placed in the library, and the outcome of
/// the work it took. <paramref name="Follows"/>: the outcome of the series it checked (« Suivre une série », after 0.8.4);
/// an older agent leaves it out, and the relay hands it no series. <paramref name="Replaces"/>: it puts a better version
/// in a title's place (« Remplacer par une meilleure version », after 0.8.5); the relay hands an older one no such download.
/// <paramref name="QBittorrent"/>: its qBittorrent takes pasted magnet links and .torrent files now, TorLink ready or not
/// (private trackers, after 0.9.0); its downloads are among <paramref name="Downloads"/>. <paramref name="Seasons"/>: it places a
/// download asked from a series' page in that series' folder, a season pack included (« Télécharger les manquants », after 0.9.7).
/// <paramref name="Sorting"/>: the info hashes of the finished downloads Mira is placing (or waits for the files of), not in
/// <paramref name="Placed"/> yet (after 0.9.7): what a series' page asked shows « Adding to your library » meanwhile.
/// <paramref name="Free"/>: the bytes left on the disks of its libraries (after 0.9.8; null when it cannot tell), shown at the
/// top of the Downloads page. It stays between the PC of Jellyfin, Jellyfin and Mira.
/// <paramref name="Looks"/>: it reads what a pasted link holds before it is downloaded, through its qBittorrent, and downloads
/// only the files chosen (« Coller un lien magnet », after 0.9.12); <paramref name="Looked"/>: what it read.
/// </summary>
public sealed record AgentReport(string? Name, bool Accepting, string? Problem, List<RelayDownload>? Downloads, List<RelayPlaced>? Placed,
    List<AgentSearchOutcome>? Searches, List<AgentOutcome>? Requests, List<AgentOutcome>? Controls, List<AgentFollowOutcome>? Follows = null, bool Replaces = false,
    bool QBittorrent = false, bool Seasons = false, List<string>? Sorting = null, long? Free = null, bool Looks = false, List<AgentLookOutcome>? Looked = null);
/// <summary>
/// A download in TorLink: its info hash, TorLink's status (downloading, queued, paused, failed), percent, bytes per second,
/// its size and what it has of it (0 when unknown), and the seconds TorLink still expects (null when it cannot tell).
/// The last three came after 0.7.9: an older agent leaves them out. <paramref name="Error"/>: why TorLink gave up a failed one,
/// in its words (after 0.8.2). <paramref name="Episodes"/>: what each of its episodes has, when it comes through qBittorrent
/// (after 0.9.34; TorLink only says the whole's: null). <paramref name="Checked"/>: the percent of its pieces the downloader
/// has checked, once all of them came (after 0.9.34; null before, and when it cannot tell); <paramref name="Eta"/> is then
/// what the check still needs. <paramref name="Holds"/>: the episodes its files are, when nothing says how much of each is
/// there (TorLink; after 0.9.35), so <paramref name="Episodes"/> is null.
/// </summary>
public sealed record RelayDownload(string Id, string Name, string Status, int Progress, long Speed, int Peers, long Size = 0, long Downloaded = 0, long? Eta = null, string? Error = null,
    List<RelayEpisode>? Episodes = null, int? Checked = null, List<RelayNumber>? Holds = null);
/// <summary>An episode by its file's name alone: its season (null: numbered since the show's beginning, or the download's own) and its number.</summary>
public sealed record RelayNumber(int? Season, int Episode);
/// <summary>
/// An episode of a download, by its file: the season its name says (null: numbered since the show's beginning, or the
/// download's own), its number, and how much of it is there (100: whole, it plays at once).
/// </summary>
public sealed record RelayEpisode(int? Season, int Episode, int Progress)
{
    /// <summary>The most a download lists: more (a whole long series), and only its total is said, never a part of the list.</summary>
    public const int Most = 300;
}
/// <summary>A finished download as Mira placed it, in Mira's words (TorLinkPlacement.StatusOf); its title in Jellyfin once indexed.</summary>
public sealed record RelayPlaced(string Id, string Title, string Status, string? ItemId, bool Ok);
/// <summary>
/// <paramref name="State"/>: done (its results) or failed (why). <paramref name="Names"/>: the other names it was searched
/// under too (an anime's, from AniList), which name some of the results (after 0.9.8; an older agent leaves them out).
/// </summary>
public sealed record AgentSearchOutcome(string Id, string State, List<AgentHit>? Results, string? Error, List<string>? Names = null);
public sealed record AgentHit(string Id, string Name, long Size, int Seeders, int Leechers, string Source, string Magnet, long? Added);
/// <summary><paramref name="State"/>: sent (in TorLink now, new or already there) or done for a control; failed otherwise, with why.</summary>
public sealed record AgentOutcome(string Id, string State, string? Error);

/// <summary>
/// What the agent leaves with, and in how many seconds it comes back. <paramref name="Busy"/>: another Mira has the role.
/// <paramref name="Follows"/>: the series to check now (« Suivre une série »). <paramref name="Looks"/>: the pasted links to read
/// (<see cref="WorkLook"/>).
/// </summary>
public sealed record AgentWork(List<WorkSearch> Searches, List<WorkRequest> Requests, List<WorkControl> Controls, int Next, string? Busy, List<WorkFollow>? Follows = null,
    List<WorkLook>? Looks = null);
public sealed record WorkSearch(string Id, string Query, string Category);
/// <summary>
/// <paramref name="Place"/>: an episode of a followed series, placed in its folder whatever its release calls it.
/// <paramref name="Replace"/>: the film or episode of Jellyfin (its id) whose file this download replaces once checked.
/// <paramref name="Torrent"/>: a .torrent someone gave (base64), for qBittorrent only; <paramref name="Magnet"/> is then its
/// info hash's magnet link, for the name and the hash. <paramref name="Pasted"/>: a magnet link someone pasted (not a
/// search result): qBittorrent takes it when it is ready (a private tracker's, often). <paramref name="Files"/>: of a pasted link
/// read before (<see cref="WorkLook"/>), the files to download, by their index in qBittorrent; null: all of them.
/// <paramref name="Kind"/>: of a search result, what the searches that found it say it is (<see cref="RemoteDownloads.KindOf"/>).
/// </summary>
public sealed record WorkRequest(string Id, string Magnet, string Name, FollowPlace? Place = null, string? Replace = null, string? Torrent = null, bool Pasted = false,
    List<int>? Files = null, string? Kind = null);
/// <summary>
/// « Coller un lien magnet »: a pasted link whose files the agent reads (its qBittorrent joins the people who share it until
/// it has the list, then stops), for the window that proposes what to download of it.
/// </summary>
public sealed record WorkLook(string Id, string Magnet);
/// <summary>A file of a link as qBittorrent lists it: its index there, its path inside the link, its size.</summary>
public sealed record LinkFile(int Index, string Path, long Size);
/// <summary>
/// Where Mira would place a link on the PC of Jellyfin: the library folder's name (« SERIES ») and the title's folder in it
/// (« Severance », « Millennium Actress (2001) »), <paramref name="Exists"/> when that folder is there already.
/// </summary>
public sealed record LinkPlace(string Root, string Folder, bool Exists);
/// <summary>
/// A link read: <paramref name="State"/> done (its name and files, and where it would go), silent (nobody shared it in time,
/// <see cref="MagnetLinks.Patience"/>) or failed (why, in the agent's words).
/// </summary>
public sealed record AgentLookOutcome(string Id, string State, string? Name, List<LinkFile>? Files, LinkPlace? Place, string? Error);
public sealed record WorkControl(string Id, string Target, string Action);

// « Suivre une série »: the series whose new episodes the agent fetches by itself, kept by the relay on the server
// (TorLinkRelay.Follows), checked by the agent (SeriesFollowing chooses the releases).

/// <summary>An episode as Jellyfin numbers it: its season (1 and up) and its number in that season.</summary>
public sealed record FollowEpisode(int Season, int Episode);
/// <summary>What a release taken was (its group, languages, picture): the next episode is looked for the same.</summary>
public sealed record FollowRelease(string? Group, List<string>? Languages, int? Resolution);
/// <summary>
/// A series for the agent to check: what Jellyfin calls it, the name to search instead (<paramref name="Query"/>), its
/// folder and other names learned before, the latest episode known, those taken (whatever the library has since) and the
/// releases refused (cancelled, or failed in TorLink), and what the previous one taken was.
/// </summary>
public sealed record WorkFollow(string Id, string SeriesId, string Name, string? Query, string? Folder, List<string>? Names,
    FollowEpisode? Latest, List<FollowEpisode>? Taken, List<string>? Refused, FollowRelease? Prefer);
/// <summary>
/// A check: <paramref name="State"/> done or failed, what it found to say, the series' folder and kind (anime or tv), the
/// other names its releases gave, the latest episode of the library, and the releases chosen. <paramref name="Airing"/>: the
/// episodes TheTVDB dates that the library lacks (Jellyfin's virtual ones), for <see cref="FollowSchedule"/>; an agent of
/// 0.8.5 or before, or one whose Jellyfin hasn't TheTVDB's plugin, leaves it out. <paramref name="Kept"/>: the latest episode
/// the library ever had, the one kept before read again (<see cref="WorkFollow.Latest"/>, « S02E37 » since renamed S02E09); an
/// agent of 0.9.35 or before leaves it out.
/// </summary>
public sealed record AgentFollowOutcome(string Id, string State, FollowNote? Note, string? Folder, string? Category, List<string>? Names, FollowEpisode? Latest, List<FollowPick>? Picks,
    List<FollowAiring>? Airing = null, FollowEpisode? Kept = null);
/// <summary>An episode TheTVDB dates (<paramref name="Day"/>: midnight UTC of its air date, as Jellyfin keeps it).</summary>
public sealed record FollowAiring(int Season, int Episode, DateTimeOffset Day);
/// <summary>
/// What a check found, for each screen to say in its language (RemoteLines.Note, torlink.js: noteText): <paramref name="Kind"/>
/// nothing (nothing after <paramref name="Episode"/>), found, held (<paramref name="Episode"/> found but not taken, for
/// <paramref name="Reason"/>: pack, language, health, size), unknown (no release under these names), missing (the series is
/// gone from Jellyfin) or failed (<paramref name="Detail"/>: why, in the agent's words).
/// </summary>
public sealed record FollowNote(string Kind, string? Episode = null, string? Reason = null, string? Detail = null);
/// <summary>A release the agent chose for an episode: held a while by the relay, for « Annuler », then downloaded.</summary>
public sealed record FollowPick(int Season, int Episode, string Name, string Magnet, long Size, int Seeders, string Source, string? Group, List<string>? Languages, int? Resolution);
/// <summary>
/// Where a followed episode goes: the series' folder, as Jellyfin has it, and the episode's season and number. An episode
/// or season asked from the series' page (« Télécharger les manquants ») has no folder: the agent reads it from
/// <paramref name="SeriesId"/> in its Jellyfin; <paramref name="Episode"/> 0 is a whole season, each file under its own number.
/// </summary>
public sealed record FollowPlace(string Folder, int Season, int Episode, string? SeriesId = null);
/// <summary>
/// Episodes asked from a series' page (« Télécharger les manquants »): the series (its id in Jellyfin), the season, and the
/// episodes this download brings; empty for a whole season.
/// </summary>
public sealed record MissingPlace(string SeriesId, int Season, IReadOnlyList<int> Episodes);

// What Mira web (and Mira for Windows or Mac away from the PC of Jellyfin) reads (GET /Mira/torlink, GET /Mira/torlink/search/{id}).
/// <summary>
/// <paramref name="Follows"/>: the series followed; an extension of 0.8.4 or before leaves it out. <paramref name="Missing"/>: the
/// downloads asked from a series' page, until placed (an extension of 0.9.7 or before leaves it out). <paramref name="Streams"/>:
/// this extension makes a stream of a title still arriving that an iPhone plays (after 0.9.33). <paramref name="Sorting"/>:
/// the info hashes of the finished downloads the agent is placing (<see cref="AgentReport"/>; after 0.9.34).
/// </summary>
public sealed record RelayStatus(RelayAgent? Agent, List<RelayRequest> Requests, List<RelayControl> Controls, List<RelayDownload> Downloads, List<RelayPlaced> Placed, List<RelayFollow>? Follows = null,
    List<RelayMissing>? Missing = null, bool Streams = false, List<string>? Sorting = null);
/// <summary>
/// A download asked from a series' page: its series, season and episodes (empty: the whole season), the release, its info
/// hash (to find it among TorLink's downloads and what was placed), and the request's state while the relay has it
/// (waiting, claimed, sent, failed with why). After 0.9.7: <paramref name="Listed"/>, TorLink listed it once;
/// <paramref name="Finished"/>, it finished downloading (Mira places it); <paramref name="PlacedAt"/>, when Mira placed it in
/// the series (Jellyfin then adds it: the page says so until the episode is there).
/// </summary>
public sealed record RelayMissing(string Id, string SeriesId, int Season, IReadOnlyList<int> Episodes, string Name, long Size, string InfoHash, string State, string? Error, DateTimeOffset Created,
    bool Listed = false, bool Finished = false, DateTimeOffset? PlacedAt = null);
/// <summary>
/// <paramref name="Follows"/>: its Mira checks the series followed (an agent of 0.8.4 or before does not).
/// <paramref name="Replaces"/>: it replaces a title's file by a better version (an agent of 0.8.5 or before does not).
/// <paramref name="QBittorrent"/>: its qBittorrent takes pasted magnet links and .torrent files (an agent of 0.9.0 or before does not).
/// <paramref name="Seasons"/>: it places what a series' page asks in that series (an agent of 0.9.7 or before does not).
/// <paramref name="Free"/>: the bytes left on the disks of its libraries, as it last said (null: an agent of 0.9.8 or before, or it cannot tell).
/// <paramref name="Looks"/>: it reads a pasted link's files and downloads only those chosen (an agent of 0.9.12 or before does not).
/// <paramref name="Live"/>: it takes « Watch now » (<see cref="WatchNow"/>) right now: qBittorrent beside it, its exchange lately.
/// <paramref name="Handover"/>: with <paramref name="Live"/>, it also plays a download already under way (« Play » on it; after 0.9.30).
/// </summary>
public sealed record RelayAgent(string Name, bool Online, DateTimeOffset Seen, bool Accepting, string? Problem, bool Follows = false, bool Replaces = false, bool QBittorrent = false,
    bool Seasons = false, long? Free = null, bool Looks = false, bool Live = false, bool Handover = false);
/// <summary>A pasted link being read (GET /Mira/torlink/look/{id}): waiting, running, then as <see cref="AgentLookOutcome"/> says.</summary>
public sealed record RelayLook(string Id, string State, string? Name, List<LinkFile>? Files, LinkPlace? Place, string? Error);
/// <summary><paramref name="Replace"/>: the title (its id in Jellyfin) whose file this download is to replace.</summary>
public sealed record RelayRequest(string Id, string Name, long Size, string InfoHash, string State, string? Error, DateTimeOffset Created, string? Replace = null);
public sealed record RelayControl(string Id, string Target, string Action, string State);
/// <summary><paramref name="Names"/>: the other names the agent searched under (<see cref="AgentSearchOutcome.Names"/>); an extension of 0.9.8 or before leaves them out.</summary>
public sealed record RelaySearch(string Id, string Query, string Category, string State, List<RelayHit> Results, string? Error, List<string>? Names = null);
/// <summary><paramref name="Category"/>: the search of TorLink that found it (movies, tv, anime); an extension before 0.8.3 leaves it out.</summary>
public sealed record RelayHit(string Id, string Name, long Size, int Seeders, int Leechers, string Source, long? Added, string? Category = null);
/// <summary>
/// A series followed: its name and the name searched instead, when it was last checked and when it is next
/// (<paramref name="Next"/> null: at the agent's next visit), <paramref name="Checking"/> while the agent searches, what the
/// last check found, the latest episode known (« S01E12 »), the latest taken and the releases chosen not yet sent;
/// <paramref name="Airs"/>: the next episode TheTVDB dates (<see cref="FollowSchedule.Coming"/>), when known.
/// </summary>
public sealed record RelayFollow(string Id, string SeriesId, string Name, string? Query, DateTimeOffset Created, DateTimeOffset? Checked, DateTimeOffset? Next, bool Checking,
    FollowNote? Note, string? Latest, List<RelayTaken> Taken, List<RelayPick> Picks, RelayAiring? Airs = null);
/// <summary>An episode coming (« S01E13 ») and its air date (midnight UTC).</summary>
public sealed record RelayAiring(string Episode, DateTimeOffset Day);
public sealed record RelayTaken(string Episode, string Name, DateTimeOffset At);
/// <summary>
/// A release chosen for an episode (« S01E13 »): <paramref name="State"/> waiting (it goes at <paramref name="SendAt"/>,
/// « Annuler » until then), claimed (on its way to TorLink) or failed (<paramref name="Error"/>: why).
/// </summary>
public sealed record RelayPick(string Id, string Episode, string Name, long Size, string State, DateTimeOffset SendAt, string? Error);
