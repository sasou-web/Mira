using System.Security.Cryptography;
using Mira.Core;
using Mira.Core.TorLink;

namespace Mira.Jellyfin;

/// <summary>
/// « Télécharger sur le PC serveur »: Mira web of an administrator asks here for a search or a download, and Mira for
/// Windows on the PC of Jellyfin (the agent) comes for them, runs them with its TorLink, and reports. The relay keeps
/// all of it in memory, nothing on disk: a restart of Jellyfin forgets what was still waiting; only the series followed
/// are kept in a file (TorLinkRelay.Follows.cs). The agent asks again every few seconds (<see cref="Exchange"/>), never
/// holding a request open: Jellyfin would log each one as slow. Free of ASP.NET (<see cref="TorLinkController"/> serves
/// it), so that the tests check every case.
/// </summary>
public sealed partial class TorLinkRelay
{
    private static readonly ReadOnce<TorLinkRelay> One = new(() => new(() => DateTimeOffset.UtcNow, FollowsFile));

    /// <summary>Where the plugin keeps the series followed (set by Plugin, beside the plugins' settings).</summary>
    public static string? FollowsFile { get; set; }

    public static TorLinkRelay Shared => One.Value;

    /// <summary>An agent heard from within this long is « online ».</summary>
    public static readonly TimeSpan Online = TimeSpan.FromSeconds(45);
    /// <summary>Someone looked at the screen within this long: the agent comes back every <see cref="Hurry"/> seconds.</summary>
    public static readonly TimeSpan Watched = TimeSpan.FromMinutes(2);
    /// <summary>Work handed to the agent and not reported within this long is handed out again (Mira closed meanwhile).</summary>
    public static readonly TimeSpan Claim = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan SearchLife = TimeSpan.FromMinutes(15);
    /// <summary>A request done or refused stays listed this long, a control this long too.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromMinutes(15);
    public const int Hurry = 2, Idle = 10, Busy = 30;
    public const int MaxWaiting = 30, MaxSearches = 20, MaxResults = 150, MaxDownloads = 60, MaxPlaced = 20, MaxControls = 20, MaxLooks = 10;

    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _now;
    private readonly List<Lookup> _searches = [];
    private readonly List<Ask> _requests = [];
    private readonly List<Order> _controls = [];
    private readonly List<Reading> _looks = [];
    private Agent? _agent;
    private DateTimeOffset _watched = DateTimeOffset.MinValue;

    public TorLinkRelay(Func<DateTimeOffset> now, string? followsFile = null)
    {
        _now = now;
        _followsFile = followsFile;
        LoadFollows();
    }

    // ---- Mira web ------------------------------------------------------------------------------------

    /// <summary>The screen of Mira web: the agent, the requests, TorLink's downloads and what was placed in the library.</summary>
    public RelayStatus Status()
    {
        lock (_gate)
        {
            var now = _now();
            _watched = now;
            Prune(now);
            var agent = _agent is { } a ? new RelayAgent(a.Name, now - a.Seen < Online, a.Seen, a.Accepting, a.Problem, a.Follows, a.Replaces, a.QBittorrent, a.Seasons, a.Free, a.Looks, now - _liveSeen < LiveOnline, now - _liveSeen < LiveOnline && _liveHandover) : null;
            // An episode of a series followed shows with its series (Follows), not among the requests.
            return new RelayStatus(agent,
                _requests.Where(x => x.FollowId is null).OrderByDescending(x => x.Created).Select(x => new RelayRequest(x.Id, x.Name, x.Size, x.InfoHash, x.State, x.Error, x.Created, x.Replace)).ToList(),
                _controls.Where(x => x.State is "waiting" or "claimed").Select(x => new RelayControl(x.Id, x.Target, x.Action, x.State)).ToList(),
                agent is { Online: false } ? [.. _agent!.Downloads.Select(Still)] : _agent?.Downloads ?? [], _agent?.Placed ?? [], FollowList(now), MissingList(), Streams: true, Sorting: _agent?.Sorting);
        }
    }

    /// <summary>
    /// A download as an agent no longer there left it: how far it was stays (qBittorrent may even go on without Mira), its
    /// speed and the time left are of a moment gone by.
    /// </summary>
    private static RelayDownload Still(RelayDownload x) => x.Status == "downloading" ? x with { Speed = 0, Eta = null } : x;

    /// <summary>
    /// A search for the agent; refused without an agent online, who alone can run it. In every category
    /// (<see cref="RemoteDownloads.All"/>): one search of TorLink for each, handed to the agent as three (an agent
    /// before 0.8.3 knows only those), their results mixed here.
    /// </summary>
    public (string? Id, string? Error) Search(string? query, string? category)
    {
        var clean = RemoteDownloads.CleanQuery(query);
        if (clean is null) return (null, "Écris ce que tu cherches.");
        if (!RemoteDownloads.IsSearchCategory(category)) return (null, "Choisis Films, Séries ou Animes.");
        lock (_gate)
        {
            var now = _now();
            _watched = now;
            if (_agent is not { } agent || now - agent.Seen >= Online) return (null, "Mira est fermé ou déconnecté sur le PC serveur : c’est lui qui cherche, avec TorLink.");
            var search = new Lookup(NewId(), clean, category!, now);
            if (category == RemoteDownloads.All) search.Parts.AddRange(RemoteDownloads.Categories.Select(x => new Lookup(NewId(), clean, x, now)));
            _searches.Add(search);
            if (_searches.Count > MaxSearches) _searches.RemoveAt(0);
            return (search.Id, null);
        }
    }

    /// <summary>Where a search is: waiting, running, done (its results, without their magnet links) or failed.</summary>
    public RelaySearch? SearchState(string id)
    {
        lock (_gate)
        {
            _watched = _now();
            if (_searches.FirstOrDefault(x => x.Id == id) is not { } s) return null;
            var (state, hits, error) = Outcome(s);
            var names = state == "done" ? Units(s).SelectMany(x => x.Names).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxNames).ToList() : [];
            return new RelaySearch(s.Id, s.Query, s.Category, state, hits.Select(x => new RelayHit(x.Hit.Id, x.Hit.Name, x.Hit.Size, x.Hit.Seeders, x.Hit.Leechers, x.Hit.Source, x.Hit.Added, x.Category)).ToList(), error,
                names.Count > 0 ? names : null);
        }
    }

    /// <summary>
    /// A download for the agent: a result of one of its searches (<paramref name="searchId"/> and <paramref name="hitId"/>,
    /// its magnet kept here), or a pasted magnet link. Waits for the agent when it is not online. <paramref name="replace"/>:
    /// the film or episode (its id in Jellyfin) whose file it replaces once checked, only for an agent that knows how.
    /// <paramref name="torrent"/>: a .torrent (base64) instead, for the agent's qBittorrent (a private tracker's).
    /// <paramref name="missing"/>: episodes or a season asked from a series' page, placed in that series (TorLinkRelay.Missing.cs).
    /// </summary>
    public (string? Id, string? Error) Request(string? magnet, string? searchId, string? hitId, string? name, long? size, string? replace = null, string? torrent = null, MissingPlace? missing = null,
        List<int>? files = null)
    {
        lock (_gate)
        {
            var now = _now();
            _watched = now;
            // Files chosen of a pasted link read before: only for an agent that reads them (it downloads through qBittorrent).
            if (files is not null)
            {
                if (searchId is not null || hitId is not null || torrent is not null || replace is not null || missing is not null
                    || files.Count is 0 or > RemoteDownloads.MaxLinkFiles || files.Any(x => x is < 0 or > 1_000_000) || files.Distinct().Count() != files.Count) return (null, "Demande inconnue.");
                if (_agent is not { Looks: true }) return (null, "Mira sur le PC serveur ne sait pas encore choisir les fichiers d’un lien : mets-le à jour.");
            }
            if (missing is not null && MissingProblem(missing, replace, torrent, searchId) is { } problem) return (null, problem);
            if (replace is not null)
            {
                if (!RemoteDownloads.IsItemId(replace)) return (null, "Demande inconnue.");
                // An older Mira on the PC of Jellyfin would place it beside the title, as a second version.
                if (_agent is not { Replaces: true }) return (null, "Mira sur le PC serveur ne sait pas encore remplacer un titre : mets-le à jour.");
            }
            if (torrent is not null)
            {
                if (replace is not null || searchId is not null || hitId is not null) return (null, "Demande inconnue.");
                if (TorrentOf(torrent) is not { } file) return (null, "Ce n’est pas un fichier .torrent.");
                // Only qBittorrent takes it: an older Mira, or one without qBittorrent, would leave it waiting for nothing.
                if (_agent is not { QBittorrent: true }) return (null, "Le PC serveur n’a pas encore qBittorrent : installe-le dans la page Téléchargements de Mira, sur ce PC.");
                (magnet, name, size) = ($"magnet:?xt=urn:btih:{file.InfoHash}&dn={Uri.EscapeDataString(file.Name)}", file.Name, file.Size);
            }
            var pasted = searchId is null && hitId is null;
            string? kind = null;
            if (searchId is not null || hitId is not null)
            {
                if (_searches.FirstOrDefault(x => x.Id == searchId) is not { } search || Units(search).SelectMany(x => x.Results).FirstOrDefault(x => x.Id == hitId) is not { } hit)
                    return (null, "Ce résultat n’est plus là : cherche de nouveau.");
                (magnet, name, size) = (hit.Magnet, hit.Name, hit.Size);
                // Found among anime, only among films, or among shows: the library it goes to, once finished.
                kind = RemoteDownloads.KindOf(Units(search).Where(x => x.Results.Any(r => r.Id == hitId)).Select(x => x.Category));
            }
            if (RemoteDownloads.InfoHash(magnet) is not { } hash) return (null, "Ce n’est pas un lien magnet (« magnet:?xt=urn:btih:… »).");
            if (_requests.FirstOrDefault(x => x.InfoHash == hash && x.State is "waiting" or "claimed" && x.FollowId is null) is { } same)
            {
                if (same.Replace != replace?.ToLowerInvariant()) return (null, "Ce fichier est déjà demandé au PC serveur.");
                // All of it asked already, or these very files.
                if (same.Files is null || files is not null && files.All(same.Files.Contains)) return (same.Id, null);
                // Other files of the same link: too late once the PC took it (said, never dropped); until then, added to those chosen before.
                if (same.State != "waiting") return (null, "Ce fichier est déjà demandé au PC serveur.");
                var both = New(same.Id, same.Created, files?.Union(same.Files));
                _requests[_requests.IndexOf(same)] = both;
                if (both.Missing is not null) Watch(both);
                return (both.Id, null);
            }
            // One better version of a title at a time: the second would only replace the first.
            if (replace is not null && _requests.Any(x => x.Replace == replace.ToLowerInvariant() && x.State is "waiting" or "claimed"))
                return (null, "Une meilleure version de ce titre est déjà demandée.");
            if (_requests.Count(x => x.State is "waiting" or "claimed" && x.FollowId is null) >= MaxWaiting) return (null, "Trop de demandes attendent déjà le PC serveur.");
            var ask = New(NewId(), now, files);
            _requests.Add(ask);
            if (ask.Missing is not null) Watch(ask);
            return (ask.Id, null);

            Ask New(string id, DateTimeOffset created, IEnumerable<int>? chosen) =>
                new(id, magnet!.Trim(), RemoteDownloads.CleanName(name) ?? RemoteDownloads.DisplayName(magnet) ?? hash, Math.Max(0, size ?? 0), hash, created)
                { Replace = replace?.ToLowerInvariant(), Torrent = torrent, Pasted = pasted, Missing = Clean(missing), Files = chosen?.Order().ToList(), Kind = kind };
        }
    }

    /// <summary>
    /// True: removed before the agent took it; false: it has it already; null: unknown. An episode chosen for a series
    /// followed, cancelled before it went: that release is never taken again (another one of the episode may be).
    /// </summary>
    public bool? Cancel(string id)
    {
        lock (_gate)
        {
            if (_requests.FirstOrDefault(x => x.Id == id) is not { } ask) return null;
            if (ask.State is not ("waiting" or "failed" or "sent")) return false;
            _requests.Remove(ask);
            _missing.RemoveAll(x => x.Id == ask.Id);
            if (ask.State == "waiting" && FollowOf(ask) is { } follow) { Refuse(follow, ask.InfoHash); SaveFollows(); }
            return true;
        }
    }

    /// <summary>Cancel (delete), pause or resume a download TorLink has: done by the agent, through TorLink.</summary>
    public (string? Id, string? Error) Control(string? target, string? action)
    {
        if (!RemoteDownloads.IsInfoHash(target) || !RemoteDownloads.IsAction(action)) return (null, "Demande inconnue.");
        lock (_gate)
        {
            var now = _now();
            _watched = now;
            if (_controls.FirstOrDefault(x => x.Target == target && x.Action == action && x.State is "waiting" or "claimed") is { } same) return (same.Id, null);
            if (_controls.Count(x => x.State is "waiting" or "claimed") >= MaxControls) return (null, "Trop de demandes attendent déjà le PC serveur.");
            var order = new Order(NewId(), target!, action!, now);
            _controls.Add(order);
            return (order.Id, null);
        }
    }

    /// <summary>
    /// « Coller un lien magnet »: a pasted link for the agent to read (its files, through its qBittorrent), before the person
    /// chooses what to download of it. Refused without an agent online that knows how (<see cref="RelayAgent.Looks"/>): the
    /// window then proposes from the link's name alone.
    /// </summary>
    public (string? Id, string? Error) Look(string? magnet)
    {
        if (RemoteDownloads.InfoHash(magnet) is not { } hash || magnet!.Length > RemoteDownloads.MaxMagnet) return (null, "Ce n’est pas un lien magnet (« magnet:?xt=urn:btih:… »).");
        lock (_gate)
        {
            var now = _now();
            _watched = now;
            if (_agent is not { Looks: true } agent || now - agent.Seen >= Online) return (null, "Mira sur le PC serveur ne sait pas encore choisir les fichiers d’un lien : mets-le à jour.");
            // The same link read again (the window opened twice): the same reading, unless it ended without a list.
            if (_looks.FirstOrDefault(x => x.InfoHash == hash && x.State is "waiting" or "running" or "done") is { } same) return (same.Id, null);
            var look = new Reading(NewId(), magnet.Trim(), hash, now);
            _looks.Add(look);
            if (_looks.Count > MaxLooks) _looks.RemoveAt(0);
            return (look.Id, null);
        }
    }

    /// <summary>Where a reading is: waiting, running, done (the link's name, files and where Mira would put it), silent or failed.</summary>
    public RelayLook? LookState(string id)
    {
        lock (_gate)
        {
            _watched = _now();
            return _looks.FirstOrDefault(x => x.Id == id) is { } l ? new RelayLook(l.Id, l.State, l.Name, l.Files, l.Place, l.Error) : null;
        }
    }

    // ---- Mira for Windows --------------------------------------------------------------------------------

    /// <summary>What each episode of a download has, as the agent read it in qBittorrent: possible numbers only, all of them or none.</summary>
    private static List<RelayEpisode>? Episodes(List<RelayEpisode>? episodes) => episodes is not { Count: > 0 and <= RelayEpisode.Most } ? null
        : episodes.Where(x => x is { Episode: > 0 and < 100_000 }).Select(x => new RelayEpisode(x.Season is >= 0 and < 10_000 ? x.Season : null, x.Episode, Math.Clamp(x.Progress, 0, 100))).ToList() is { Count: > 0 } kept ? kept : null;

    /// <summary>The episodes TorLink's file list says a download holds: the same bounds.</summary>
    private static List<RelayNumber>? Holds(List<RelayNumber>? numbers) =>
        Episodes(numbers is { Count: <= RelayEpisode.Most } ? [.. numbers.OfType<RelayNumber>().Select(x => new RelayEpisode(x.Season, x.Episode, 0))] : null)?.ConvertAll(x => new RelayNumber(x.Season, x.Episode));

    /// <summary>
    /// The agent's visit: what it reports (its state, then the outcome of what it took) is kept, and it leaves with new
    /// work, at most a few of each, and when to come back. Downloads and controls are handed out only while it accepts
    /// them (its TorLink can take them now). Another Mira online already keeps the role: this one gets nothing.
    /// </summary>
    public AgentWork Exchange(string device, AgentReport report)
    {
        lock (_gate)
        {
            var now = _now();
            if (_agent is { } current && current.Device != device && now - current.Seen < Online) return new([], [], [], Busy, current.Name);
            _agent = new Agent(device, Text(report.Name) ?? "PC serveur", now, report.Accepting, Text(report.Problem), report.Follows is not null, report.Replaces, report.QBittorrent, report.Seasons, report.Free is >= 0 ? report.Free : null,
                report.Looks && report.QBittorrent,
                (report.Sorting ?? []).Where(RemoteDownloads.IsInfoHash).Take(MaxDownloads).ToList(),
                (report.Downloads ?? []).Where(x => RemoteDownloads.IsInfoHash(x.Id)).Take(MaxDownloads)
                    .Select(x => x with { Name = Text(x.Name) ?? x.Id, Status = Text(x.Status) ?? "", Progress = Math.Clamp(x.Progress, 0, 100), Speed = Math.Max(0, x.Speed), Peers = Math.Max(0, x.Peers), Size = Math.Max(0, x.Size), Downloaded = Math.Clamp(x.Downloaded, 0, x.Size > 0 ? x.Size : long.MaxValue), Eta = x.Eta is > 0 and <= RemoteDownloads.MaxEta ? x.Eta : null, Error = x.Status == "failed" ? Text(x.Error) : null, Episodes = Episodes(x.Episodes), Holds = Holds(x.Holds), Checked = x.Checked is { } share ? Math.Clamp(share, 0, 100) : null }).ToList(),
                (report.Placed ?? []).Where(x => RemoteDownloads.IsInfoHash(x.Id)).Take(MaxPlaced)
                    .Select(x => x with { Title = Text(x.Title) ?? x.Id, Status = Text(x.Status) ?? "", ItemId = x.ItemId is { Length: 32 } item && item.All(Uri.IsHexDigit) ? item : null }).ToList());

            foreach (var outcome in report.Searches ?? [])
                if (_searches.SelectMany(Units).FirstOrDefault(x => x.Id == outcome.Id && x.Device == device && x.State == "running") is { } search)
                {
                    search.State = outcome.State == "done" ? "done" : "failed";
                    search.Error = search.State == "failed" ? Text(outcome.Error) ?? "La recherche n’a pas abouti." : null;
                    search.Results = search.State == "done" ? (outcome.Results ?? []).Where(x => RemoteDownloads.InfoHash(x.Magnet) == x.Id).DistinctBy(x => x.Id).Take(MaxResults)
                        .Select(x => x with { Name = Text(x.Name) ?? x.Id, Source = Text(x.Source) ?? "", Size = Math.Max(0, x.Size), Seeders = Math.Max(0, x.Seeders), Leechers = Math.Max(0, x.Leechers) }).ToList() : [];
                    search.Names = search.State == "done" ? (outcome.Names ?? []).Select(Text).OfType<string>().Where(x => x.Length <= RemoteDownloads.MaxQuery).Take(MaxNames).ToList() : [];
                }
            foreach (var outcome in report.Requests ?? [])
                if (_requests.FirstOrDefault(x => x.Id == outcome.Id && x.Device == device && x.State == "claimed") is { } ask)
                {
                    (ask.State, ask.Error, ask.Done) = outcome.State == "sent" ? ("sent", null, now) : ("failed", Text(outcome.Error) ?? "TorLink a refusé ce téléchargement.", now);
                    Settled(ask, now);
                    if (ask.State == "sent") Took(ask, now);
                }
            ReportFollows(device, report, now);
            foreach (var outcome in report.Looked ?? [])
                if (_looks.FirstOrDefault(x => x.Id == outcome.Id && x.Device == device && x.State == "running") is { } look)
                {
                    look.State = outcome.State is "done" or "silent" ? outcome.State : "failed";
                    look.Error = look.State == "failed" ? Text(outcome.Error) ?? "Le PC serveur n’a pas pu lire ce lien." : null;
                    look.Name = look.State == "done" ? Text(outcome.Name) : null;
                    look.Files = look.State == "done" ? RemoteDownloads.LinkFiles((outcome.Files ?? []).Where(x => x.Index >= 0 && x.Size >= 0 && Text(x.Path) is not null).DistinctBy(x => x.Index)) : null;
                    look.Place = look.State == "done" && outcome.Place is { } place && Text(place.Root) is { } root && Text(place.Folder) is { } folder ? new LinkPlace(root, folder, place.Exists) : null;
                    look.Done = now;
                }
            foreach (var outcome in report.Controls ?? [])
                if (_controls.FirstOrDefault(x => x.Id == outcome.Id && x.Device == device && x.State == "claimed") is { } order)
                    (order.State, order.Done) = (outcome.State == "done" ? "done" : "failed", now);
            // Sent and now in TorLink's list (or placed): Mira web shows it there, and no longer once it is cancelled.
            var listed = _agent.Downloads.Select(x => x.Id).Concat(_agent.Placed.Select(x => x.Id)).ToHashSet();
            _requests.RemoveAll(x => x.State == "sent" && listed.Contains(x.InfoHash));
            Prune(now);

            bool Free(string state, string? owner, DateTimeOffset? claimed) => state == "waiting" || state is "claimed" or "running" && (owner != device || now - claimed >= Claim);
            // Three: a search in every category goes in one visit.
            var searches = _searches.SelectMany(Units).Where(x => Free(x.State, x.Device, x.Claimed)).Take(3).ToList();
            // A replacement goes only to a Mira that knows how: another would place it beside the title; so does what a series' page asked.
            // A pasted magnet or a .torrent goes to its qBittorrent, which takes them whatever TorLink's state; a .torrent to nothing else.
            bool Takes(Ask x) => x.Torrent is not null || x.Files is not null ? report.QBittorrent : report.Accepting || report.QBittorrent && x.Pasted && x.Replace is null && x.FollowId is null;
            var requests = _requests.Where(x => Free(x.State, x.Device, x.Claimed) && !(x.NotBefore > now) && (x.Replace is null || report.Replaces) && (x.Missing is null || report.Seasons) && Takes(x)).Take(5).ToList();
            var controls = report.Accepting || report.QBittorrent ? _controls.Where(x => Free(x.State, x.Device, x.Claimed)).Take(10).ToList() : [];
            foreach (var s in searches) (s.State, s.Device, s.Claimed) = ("running", device, now);
            foreach (var r in requests) (r.State, r.Device, r.Claimed) = ("claimed", device, now);
            foreach (var c in controls) (c.State, c.Device, c.Claimed) = ("claimed", device, now);
            // A reading goes only to a Mira that reads with its qBittorrent; one at a time is enough (a person pastes one link).
            var looks = report.Looks && report.QBittorrent ? _looks.Where(x => Free(x.State, x.Device, x.Claimed)).Take(2).ToList() : [];
            foreach (var l in looks) (l.State, l.Device, l.Claimed) = ("running", device, now);
            var follows = report.Follows is not null && report.Accepting ? DueFollows(device, now) : null;
            var hurry = now - _watched < Watched || _searches.SelectMany(Units).Any(x => x.State == "waiting") || _looks.Any(x => x.State == "waiting") || (report.Accepting || report.QBittorrent) && (_requests.Any(x => x.State == "waiting" && !(x.NotBefore > now)) || _controls.Any(x => x.State == "waiting"));
            return new(searches.Select(x => new WorkSearch(x.Id, x.Query, x.Category)).ToList(),
                requests.Select(x => new WorkRequest(x.Id, x.Magnet, x.Name, PlaceOf(x), x.Replace, x.Torrent, x.Pasted, x.Files, x.Kind)).ToList(),
                controls.Select(x => new WorkControl(x.Id, x.Target, x.Action)).ToList(), hurry ? Hurry : Idle, null, follows,
                looks.Count > 0 ? looks.Select(x => new WorkLook(x.Id, x.Magnet)).ToList() : null);
        }
    }

    private void Prune(DateTimeOffset now)
    {
        _searches.RemoveAll(x => now - x.Created > SearchLife);
        _requests.RemoveAll(x => x.Done is { } done && now - done > Kept);
        _controls.RemoveAll(x => x.Done is { } done && now - done > Kept);
        _looks.RemoveAll(x => now - x.Created > SearchLife);
        PruneMissing(now);
    }

    /// <summary>What the agent runs of a search: itself, or its search in each category.</summary>
    private static IEnumerable<Lookup> Units(Lookup search) => search.Parts.Count > 0 ? search.Parts : [search];

    /// <summary>
    /// Where a search is for Mira web: one in every category is done once each of its searches is (with the results of
    /// those that went through, mixed by <see cref="RemoteDownloads.Combine{T}"/>), failed when all of them failed.
    /// </summary>
    private static (string State, List<(string Category, AgentHit Hit)> Hits, string? Error) Outcome(Lookup search)
    {
        var units = Units(search).ToList();
        if (units.Any(x => x.State is "waiting" or "running")) return (units.Any(x => x.State == "running") ? "running" : "waiting", [], null);
        var (hits, error) = RemoteDownloads.Combine<AgentHit>(units.Select(x => (x.Category, (IReadOnlyList<AgentHit>)x.Results, x.State == "failed" ? x.Error ?? "La recherche n’a pas abouti." : null)).ToList(), x => x.Id);
        return error is null ? ("done", hits, null) : ("failed", [], error);
    }

    private static string? Text(string? value) => RemoteDownloads.CleanName(value);

    /// <summary>A .torrent in base64, read as Mira's agent will: null when it isn't one, or is over <see cref="RemoteDownloads.MaxTorrent"/>.</summary>
    private static TorrentFile? TorrentOf(string base64)
    {
        if (base64.Length > (RemoteDownloads.MaxTorrent + 2) / 3 * 4) return null;
        try { return Bencode.ReadFile(Convert.FromBase64String(base64)); }
        catch (FormatException) { return null; }
    }
    private static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

    /// <summary><paramref name="Follows"/>: the agent checks series followed (after 0.8.4); <paramref name="Replaces"/>: it replaces a title's file (after 0.8.5).</summary>
    /// <summary><paramref name="Seasons"/>: it places what a series' page asks (after 0.9.7); <paramref name="Sorting"/>: the finished downloads it is placing.</summary>
    private sealed record Agent(string Device, string Name, DateTimeOffset Seen, bool Accepting, string? Problem, bool Follows, bool Replaces, bool QBittorrent, bool Seasons, long? Free, bool Looks,
        List<string> Sorting, List<RelayDownload> Downloads, List<RelayPlaced> Placed);
    /// <summary>A pasted link the agent reads (« Coller un lien magnet »).</summary>
    private sealed class Reading(string id, string magnet, string infoHash, DateTimeOffset created)
    {
        public string Id { get; } = id; public string Magnet { get; } = magnet; public string InfoHash { get; } = infoHash; public DateTimeOffset Created { get; } = created;
        public string State { get; set; } = "waiting"; public string? Device { get; set; }
        public DateTimeOffset? Claimed { get; set; }
        public DateTimeOffset? Done { get; set; }
        public string? Name { get; set; }
        public List<LinkFile>? Files { get; set; }
        public LinkPlace? Place { get; set; }
        public string? Error { get; set; }
    }
    private sealed class Lookup(string id, string query, string category, DateTimeOffset created)
    {
        public string Id { get; } = id; public string Query { get; } = query; public string Category { get; } = category; public DateTimeOffset Created { get; } = created;
        public string State { get; set; } = "waiting"; public string? Device { get; set; }
        public DateTimeOffset? Claimed { get; set; }
        public List<AgentHit> Results { get; set; } = []; public string? Error { get; set; }
        /// <summary>The other names the agent searched under (an anime's, from AniList).</summary>
        public List<string> Names { get; set; } = [];
        /// <summary>A search in every category: its search in each, which the agent runs; empty otherwise.</summary>
        public List<Lookup> Parts { get; } = [];
    }
    private sealed class Ask(string id, string magnet, string name, long size, string infoHash, DateTimeOffset created)
    {
        public string Id { get; } = id; public string Magnet { get; } = magnet; public string Name { get; } = name; public long Size { get; } = size;
        public string InfoHash { get; } = infoHash; public DateTimeOffset Created { get; } = created;
        public string State { get; set; } = "waiting"; public string? Error { get; set; }
        public string? Device { get; set; }
        public DateTimeOffset? Claimed { get; set; }
        public DateTimeOffset? Done { get; set; }
        /// <summary>An episode chosen for a series followed: the series, the episode, and when it goes (« Annuler » until then).</summary>
        public string? FollowId { get; init; }
        public FollowEpisode? Episode { get; init; }
        public DateTimeOffset? NotBefore { get; init; }
        public FollowRelease? Release { get; init; }
        /// <summary>« Remplacer par une meilleure version »: the title of Jellyfin whose file it replaces.</summary>
        public string? Replace { get; init; }
        /// <summary>A .torrent someone gave (base64), for qBittorrent; kept until the request goes.</summary>
        public string? Torrent { get; init; }
        /// <summary>A magnet link someone pasted, or a .torrent: not a search result.</summary>
        public bool Pasted { get; init; }
        /// <summary>Episodes or a season asked from a series' page (« Télécharger les manquants »).</summary>
        public MissingPlace? Missing { get; init; }
        /// <summary>Of a pasted link read before, the files chosen (their index in qBittorrent); null: all of them.</summary>
        public List<int>? Files { get; init; }
        /// <summary>Of a search result, what its searches say it is (<see cref="RemoteDownloads.KindOf"/>).</summary>
        public string? Kind { get; init; }
    }
    private sealed class Order(string id, string target, string action, DateTimeOffset created)
    {
        public string Id { get; } = id; public string Target { get; } = target; public string Action { get; } = action; public DateTimeOffset Created { get; } = created;
        public string State { get; set; } = "waiting"; public string? Device { get; set; }
        public DateTimeOffset? Claimed { get; set; }
        public DateTimeOffset? Done { get; set; }
    }
}
