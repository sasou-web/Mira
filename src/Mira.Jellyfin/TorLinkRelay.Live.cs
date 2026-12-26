using Mira.Core.TorLink;

namespace Mira.Jellyfin;

/// <summary>
/// « Watch now » (<see cref="WatchNow"/>): an app asks for a film or an episode the library lacks, with results of a search
/// the relay keeps the magnets of; the agent (Mira for Windows on the PC of Jellyfin, with its qBittorrent) takes it on its
/// own short exchange (/Mira/live/agent, every second or two: no request held open), downloads it in order and reports each
/// second its state and which pieces of the file have arrived; <see cref="LiveController"/> serves those bytes only.
/// Kept in memory: a Jellyfin restarted forgets them, the agent then lets its downloads go on as plain ones.
/// </summary>
public sealed partial class TorLinkRelay
{
    /// <summary>The agent took no « Watch now » work within this long: it isn't there (Mira closed, or too old).</summary>
    public static readonly TimeSpan LiveOnline = TimeSpan.FromSeconds(15);
    /// <summary>A « Watch now » whose agent hasn't reported within this long: its bytes aren't served (its state says why).</summary>
    public static readonly TimeSpan LiveSilent = TimeSpan.FromSeconds(20);
    /// <summary>A failed or forgotten « Watch now » stays this long after its last look, then goes.</summary>
    public static readonly TimeSpan LiveKept = TimeSpan.FromHours(6);
    /// <summary>One whose file is all there: a film paused in the evening goes on the next day (counted from « Play », it stopped 6 hours later).</summary>
    public static readonly TimeSpan LiveDoneKept = TimeSpan.FromHours(48);
    public const int MaxLive = 4;

    private readonly List<Live> _live = [];
    private DateTimeOffset _liveSeen = DateTimeOffset.MinValue;
    private string? _liveDevice;
    /// <summary>The agent plays a download already under way (<see cref="LiveWork.Download"/>), as it last said.</summary>
    private bool _liveHandover;
    /// <summary>The agent knows the order « delete », as it last said; otherwise it is told « stop ».</summary>
    private bool _liveDeletes;

    /// <summary>Whether a « Watch now » can be asked now: an agent that reads them came lately.</summary>
    public bool LiveReady
    {
        get { lock (_gate) return _now() - _liveSeen < LiveOnline; }
    }

    /// <summary>
    /// A « Watch now » of results of <paramref name="searchId"/>, best first (<see cref="WatchNow.Candidates"/>), for
    /// <paramref name="user"/>; an episode of a pack: <paramref name="season"/>, <paramref name="episode"/>.
    /// </summary>
    public (string? Id, string? Error) LiveStart(string? user, string? searchId, IReadOnlyList<string>? hits, int? season, int? episode, long? runtime, string? seriesId)
    {
        lock (_gate)
        {
            var now = _now();
            _watched = now;
            if (string.IsNullOrEmpty(user) || hits is not { Count: > 0 and <= WatchNow.Tries } || hits.Distinct().Count() != hits.Count
                || season is < 0 or > 1000 || episode is < 0 or > 100_000 || runtime is < 0 || seriesId is not null && !RemoteDownloads.IsItemId(seriesId))
                return (null, "Demande inconnue.");
            if (now - _liveSeen >= LiveOnline)
                return (null, "« Regarder maintenant » a besoin de Mira ouvert sur le PC de Jellyfin, avec qBittorrent.");
            if (_searches.FirstOrDefault(x => x.Id == searchId) is not { } search) return (null, "Ce résultat n’est plus là : cherche de nouveau.");
            // Its own results first, then those of the other searches kept (an episode found under the season's name).
            var found = Units(search).SelectMany(x => x.Results).Concat(_searches.Where(x => x != search).SelectMany(Units).SelectMany(x => x.Results)).ToList();
            var releases = new List<LiveRelease>();
            foreach (var id in hits)
            {
                if (found.FirstOrDefault(x => x.Id == id) is not { } hit) return (null, "Ce résultat n’est plus là : cherche de nouveau.");
                releases.Add(new LiveRelease(hit.Magnet, hit.Name, hit.Size, hit.Seeders, hit.Source));
            }
            // Found among anime, only among films, or among shows: the library it goes to once finished, as « Get ».
            var kind = RemoteDownloads.KindOf(_searches.SelectMany(Units).Where(x => x.Results.Any(r => r.Id == hits[0])).Select(x => x.Category));
            return Begin(user, releases, season, episode, runtime, seriesId, kind, now);
        }
    }

    /// <summary>
    /// A « Watch now » of releases an administrator's Mira found itself (searched on the PC of Jellyfin, its magnets kept
    /// there): the same trust as a pasted magnet link, never anyone else's.
    /// </summary>
    public (string? Id, string? Error) LiveStartReleases(string? user, bool administrator, IReadOnlyList<LiveRelease>? releases, int? season, int? episode, long? runtime, string? seriesId, string? kind = null)
    {
        lock (_gate)
        {
            var now = _now();
            _watched = now;
            if (!administrator || string.IsNullOrEmpty(user) || releases is not { Count: > 0 and <= WatchNow.Tries }
                || releases.Any(x => x is null || x.Magnet is not { Length: <= RemoteDownloads.MaxMagnet } || RemoteDownloads.InfoHash(x.Magnet) is null || Text(x.Name) is null)
                || releases.Select(x => RemoteDownloads.InfoHash(x.Magnet)).Distinct().Count() != releases.Count
                || season is < 0 or > 1000 || episode is < 0 or > 100_000 || runtime is < 0 || seriesId is not null && !RemoteDownloads.IsItemId(seriesId))
                return (null, "Demande inconnue.");
            if (now - _liveSeen >= LiveOnline)
                return (null, "« Regarder maintenant » a besoin de Mira ouvert sur le PC de Jellyfin, avec qBittorrent.");
            var clean = releases.Select(x => new LiveRelease(x.Magnet, Text(x.Name)!, Math.Max(0, x.Size), Math.Max(0, x.Seeders), Text(x.Source) ?? "")).ToList();
            return Begin(user, clean, season, episode, runtime, seriesId, RemoteDownloads.KindOf(kind is null ? [] : [kind]), now);
        }
    }

    /// <summary>
    /// A « Watch now » of a download already under way on the PC of Jellyfin (« Play » on it, in Downloads or in the library):
    /// one the agent lists now, by its info hash; the agent hands it over to qBittorrent when TorLink has it. Its magnet link
    /// is the one asked through the relay when it still has it (with its trackers), otherwise the hash alone (the agent may
    /// know a fuller one). For the same accounts as the downloads list itself.
    /// </summary>
    public (string? Id, string? Error) LiveStartDownload(string? user, string? hash, int? season, int? episode, long? runtime)
    {
        lock (_gate)
        {
            var now = _now();
            _watched = now;
            if (string.IsNullOrEmpty(user) || !RemoteDownloads.IsInfoHash(hash) || season is < 0 or > 1000 || episode is < 0 or > 100_000 || runtime is < 0)
                return (null, "Demande inconnue.");
            if (now - _liveSeen >= LiveOnline)
                return (null, "« Regarder maintenant » a besoin de Mira ouvert sur le PC de Jellyfin, avec qBittorrent.");
            if (!_liveHandover) return (null, "Mets à jour Mira sur le PC de Jellyfin pour lire un téléchargement en cours.");
            var id = hash!.ToLowerInvariant();
            if (_agent?.Downloads.FirstOrDefault(x => x.Id == id) is not { } download) return (null, "Ce téléchargement n’est plus en cours.");
            var magnet = _requests.LastOrDefault(x => x.InfoHash == id && x.Magnet.Length <= RemoteDownloads.MaxMagnet)?.Magnet
                ?? $"magnet:?xt=urn:btih:{id}&dn={Uri.EscapeDataString(download.Name)}";
            var release = new LiveRelease(magnet, download.Name, download.Size, 0, "");
            var started = Begin(user, [release], season, episode, runtime, null, null, now);
            if (started.Id is { } liveId && _live.FirstOrDefault(x => x.Id == liveId) is { } live && live.Work.Download is null)
                live.Work = live.Work with { Download = id };
            return started;
        }
    }

    private (string? Id, string? Error) Begin(string user, List<LiveRelease> releases, int? season, int? episode, long? runtime, string? seriesId, string? kind, DateTimeOffset now)
    {
        {
            // Its agent stopped reporting it (Mira closed or restarted on the PC of Jellyfin): it is over, not under way.
            foreach (var lost in _live.Where(x => Active(x) && x.State is not null && now - x.Reported >= LiveSilent))
                (lost.Phase, lost.State) = (LivePhase.Failed, lost.State! with { Phase = LivePhase.Failed, Failure = LiveFailure.Agent, Error = null });
            // The same release asked again (a second click, another device of the same account): the same « Watch now ».
            // Never one let go (closed on the way, it downloads on as a plain download), never another episode of the pack.
            var first = RemoteDownloads.InfoHash(releases[0].Magnet);
            if (_live.FirstOrDefault(x => x.User == user && Active(x) && RemoteDownloads.InfoHash(x.Work.Releases[0].Magnet) == first && x.Work.Season == season && x.Work.Episode == episode) is { } same)
                return (same.Id, null);
            if (_live.Count(Active) >= MaxLive) return (null, "Trop de « Regarder maintenant » en cours sur le PC de Jellyfin.");
            var live = new Live(NewId() + NewId(), user, new LiveWork("", releases, season, episode, runtime, seriesId?.ToLowerInvariant(), kind), now);
            live.Work = live.Work with { Id = live.Id };
            _live.Add(live);
            return (live.Id, null);
        }
    }

    /// <summary>A « Watch now » as its app reads it; null when unknown or another account's.</summary>
    public LiveState? LiveStateOf(string id, string? user, bool administrator)
    {
        lock (_gate)
        {
            var now = _now();
            if (Find(id, user, administrator) is not { } live) return null;
            live.Read = now;
            if (live.State is null) return new LiveState(live.Id, LivePhase.Waiting, 0, null, 0, 0, 0, 0, live.Work.Releases[0].Name, null, 1, live.Work.Releases.Count, null);
            // The agent silent while it was working on it: said, its bytes no longer served.
            if (live.State.Phase is not (LivePhase.Done or LivePhase.Failed) && now - live.Reported >= LiveSilent)
                return live.State with { Phase = LivePhase.Failed, Failure = LiveFailure.Agent, Error = null, Edge = 0 };
            // How far the file can be read from its start: where the player can go without waiting.
            return live.State with { Edge = live.Pieces?.Available(0) ?? 0 };
        }
    }

    /// <summary>
    /// next (the following release), stop (given up before it played), keep (closed on the way: it downloads on into the
    /// library), delete (« Stop and delete »: removed with its files, whoever added it).
    /// </summary>
    public bool? LiveOrder(string id, string? user, bool administrator, string? action)
    {
        if (action is not ("next" or "stop" or "keep" or "delete")) return false;
        lock (_gate)
        {
            if (Find(id, user, administrator) is not { } live) return null;
            if (live.Phase is LivePhase.Failed || live.Phase is LivePhase.Done && action is not ("stop" or "delete")) return false;
            var stops = action is "stop" or "delete";
            live.Orders.Add(stops && !_liveDeletes ? "stop" : action);
            // Let go: a plain download from now on, no longer a « Watch now » (asked again, it is a new one).
            if (action == "keep") live.Kept = true;
            // Stopping: asked again before its agent said so, it is a new one too (the old one closed the curtain a second later).
            if (stops) live.Stopped = true;
            if (stops && live.State is null) { live.Phase = LivePhase.Failed; live.State = Cancelled(live); }
            return true;
        }
    }

    /// <summary>The file to serve: its path and which pieces have arrived; null when unknown, another account's, or the agent is silent.</summary>
    public (string Path, LivePieces Pieces)? LiveFile(string id, string? user, bool administrator)
    {
        lock (_gate)
        {
            if (Find(id, user, administrator) is not { Path: { } path, Pieces: { } pieces } live) return null;
            return pieces.Whole || _now() - live.Reported < LiveSilent ? (path, pieces) : null;
        }
    }

    /// <summary>A « Watch now » nothing more comes of: unknown, stopped or failed. A silent agent may come back: not over. Asking doesn't count as reading it.</summary>
    public bool LiveOver(string id)
    {
        lock (_gate) return _live.FirstOrDefault(x => x.Id == id) is not { } live || live.Phase == LivePhase.Failed;
    }

    /// <summary>The agent's exchange: its reports in, the new « Watch now » and the orders out, and which ones someone still reads.</summary>
    public LiveAgentWork LiveExchange(string device, LiveAgentReport report)
    {
        lock (_gate)
        {
            var now = _now();
            if (_liveDevice is { } other && other != device && now - _liveSeen < LiveOnline) return new([], [], [], Busy);
            (_liveDevice, _liveSeen, _liveHandover, _liveDeletes) = (device, now, report.Handover, report.Deletes);
            foreach (var r in report.Reports ?? [])
            {
                if (r?.State is not { } state || _live.FirstOrDefault(x => x.Id == state.Id) is not { } live) continue;
                if (live.Device is not null && live.Device != device) continue;
                live.Device = device;
                live.Reported = now;
                live.Phase = state.Phase;
                live.State = state with
                {
                    Percent = Math.Clamp(state.Percent, 0, 100),
                    Speed = Math.Max(0, state.Speed),
                    Peers = Math.Max(0, state.Peers),
                    Size = Math.Max(0, state.Size),
                    Arrived = Math.Clamp(state.Arrived, 0, Math.Max(0, state.Size)),
                    Eta = state.Eta is >= 0 and <= RemoteDownloads.MaxEta ? state.Eta : null,
                    Name = Text(state.Name),
                    Quality = Text(state.Quality),
                    Error = Text(state.Error),
                    Source = Math.Clamp(state.Source, 1, WatchNow.Tries),
                    Sources = Math.Clamp(state.Sources, 1, WatchNow.Tries),
                    ItemId = state.ItemId is { Length: 32 } item && item.All(Uri.IsHexDigit) ? item.ToLowerInvariant() : null,
                };
                // Where the file is and what of it has arrived: the agent's word (an administrator), checked only for shape.
                if (r.Path is { Length: > 0 and < 1024 } path && System.IO.Path.IsPathFullyQualified(path) && state.Size > 0
                    && LivePieces.FromBits(r.PieceSize, r.FileOffset, state.Size, r.Bits) is { } pieces)
                    (live.Path, live.Pieces) = (path, pieces);
                else if (state.Phase is LivePhase.Connecting or LivePhase.Failed)
                    (live.Path, live.Pieces) = (null, null);
            }
            _live.RemoveAll(x => now - x.Read > (x.Phase == LivePhase.Done ? LiveDoneKept : LiveKept));
            // Handed out and never reported (the answer that carried it was lost on the way): handed out again.
            foreach (var lost in _live.Where(x => x.Handed && !x.Kept && x.State is null && now - x.Reported >= LiveSilent))
                (lost.Handed, lost.Device) = (false, null);
            var starts = _live.Where(x => x.Device is null && x.Phase == LivePhase.Waiting && !x.Handed && !x.Kept).ToList();
            foreach (var s in starts) { s.Handed = true; s.Device = device; s.Reported = now; }
            var orders = _live.Where(x => x.Device == device && x.Orders.Count > 0).SelectMany(x => x.Orders.Select(o => new LiveControl(x.Id, o))).ToList();
            foreach (var l in _live) l.Orders.Clear();
            // Let go and told to its agent: nothing more to keep of it.
            _live.RemoveAll(x => x.Kept && (x.Device == device || x.Device is null));
            var read = _live.Where(x => x.Device == device && now - x.Read < WatchNow.Forgotten).Select(x => x.Id).ToList();
            var busy = _live.Any(x => x.Device == device && (Active(x) || x.Stopped && x.Phase != LivePhase.Failed));
            return new(starts.Select(x => x.Work).ToList(), orders, read, busy ? 1 : Hurry);
        }
    }

    /// <summary>Still a « Watch now »: neither finished, failed, let go nor stopping.</summary>
    private static bool Active(Live live) => live.Phase is not (LivePhase.Failed or LivePhase.Done) && !live.Kept && !live.Stopped;

    private Live? Find(string id, string? user, bool administrator) =>
        _live.FirstOrDefault(x => x.Id == id && (x.User == user || administrator));

    private static LiveState Cancelled(Live live) => new(live.Id, LivePhase.Failed, 0, null, 0, 0, 0, 0, live.Work.Releases[0].Name, null, 1, live.Work.Releases.Count, null, LiveFailure.Cancelled);

    private sealed class Live(string id, string user, LiveWork work, DateTimeOffset created)
    {
        public string Id { get; } = id; public string User { get; } = user; public DateTimeOffset Created { get; } = created;
        public LiveWork Work { get; set; } = work;
        public LivePhase Phase { get; set; } = LivePhase.Waiting;
        public LiveState? State { get; set; }
        public string? Device { get; set; }
        public bool Handed { get; set; }
        /// <summary>Closed on the way (« keep »): a plain download once its agent has the order.</summary>
        public bool Kept { get; set; }
        /// <summary>« stop » or « delete » asked: over, until its agent says so.</summary>
        public bool Stopped { get; set; }
        public DateTimeOffset Reported { get; set; }
        public DateTimeOffset Read { get; set; } = created;
        public List<string> Orders { get; } = [];
        public string? Path { get; set; }
        public LivePieces? Pieces { get; set; }
    }
}
