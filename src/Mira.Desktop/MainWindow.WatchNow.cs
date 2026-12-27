using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « Watch now » (<see cref="WatchNow"/>): a film or an episode the library lacks, played while qBittorrent on the PC of
/// Jellyfin downloads it in order. On that PC, <see cref="LiveAgent"/> takes them from the extension and makes way for
/// them (the other downloads paused, no slowing for playback); on any Mira, the curtain (maquette A, 2026-12-04) says each
/// step until the start is here, then the player reads /Mira/live/{id}/file, the part already here shown on its bar
/// (as in B). Closed on the way, it downloads on into the library; « Stop and delete » is the only thing that deletes.
/// </summary>
public partial class MainWindow
{
    // ───────── the agent, on the PC of Jellyfin

    private LiveAgent? _liveAgent;
    private readonly DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _liveStepping, _liveWasBusy;
    private DateTime _liveExchanged = DateTime.MinValue;
    /// <summary>Mira's downloads paused to make way for a « Watch now », started again after.</summary>
    private readonly HashSet<string> _livePaused = [];

    private void StartLiveAgent()
    {
        // Paused by a « Watch now » when Mira last closed (qBittorrent too slow to answer, or a crash): started again.
        try
        {
            if (File.Exists(LivePausedFile))
                foreach (var line in File.ReadAllLines(LivePausedFile))
                    if (line.Trim() is { Length: 40 } hash && hash.All(Uri.IsHexDigit)) _livePaused.Add(hash.ToLowerInvariant());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        // From the start, before the first look at the downloads: it knows the seasons whose other episodes still wait.
        _liveAgent = new LiveAgent(async token => (await QBittorrentAsync(token)).Client, async (report, token) =>
        {
            if (OwnClient is not { } client) return null;
            var work = await client.LiveExchangeAsync(report, token);
            if (work is not null) _liveExchanged = DateTime.UtcNow;
            return work;
        }, QBittorrentFolder, adding: LiveAddingAsync, handover: HandOverAsync, handedBack: HandedBackAsync,
            ledger: new LiveLedger(_demo ? null : Path.Combine(_profile.DirectoryPath, "live-torrents.json")), again: hash => _torlink?.Importer.Reopen(hash));
        _liveTimer.Tick += async (_, _) => await LiveStepAsync();
        _liveTimer.Start();
    }

    /// <summary>This PC's agent took « Watch now » lately: the relay offers it.</summary>
    private bool LiveAgentHere => DateTime.UtcNow - _liveExchanged < TimeSpan.FromSeconds(15);
    /// <summary>A « Watch now » coming to this PC: its downloads make way, qBittorrent is never slowed for playback.</summary>
    private bool LiveBusy => _liveAgent?.Busy == true;

    private async Task LiveStepAsync()
    {
        if (_liveStepping || _closing) return;
        _liveStepping = true;
        var next = TimeSpan.FromSeconds(10);
        try
        {
            if (_demo || _liveAgent is null || !JellyfinHere || OwnClient is null || !QBittorrentInstalled()) { next = TimeSpan.FromSeconds(30); return; }
            var ct = _connectionLifetime.Token;
            next = TimeSpan.FromSeconds(await _liveAgent.StepAsync(ct));
            await MakeWayAsync(ct);
        }
        catch (Exception ex) when (IsExpected(ex) || ex is HttpRequestException or QBittorrentException) { }
        finally
        {
            _liveStepping = false;
            if (!_closing) { _liveTimer.Stop(); _liveTimer.Interval = next; _liveTimer.Start(); }
        }
    }

    /// <summary>
    /// While a « Watch now » comes, Mira's other downloads wait (paused), then start again; once it is all here, it is
    /// placed in the library at once (and a public one stops sharing), not at the next look at the downloads.
    /// </summary>
    private async Task MakeWayAsync(CancellationToken ct)
    {
        if (_qbHost?.Client is not { } qb) return;
        var busy = LiveBusy;
        if (busy)
        {
            var watched = _liveAgent!.Hashes.ToHashSet();
            foreach (var torrent in await qb.TorrentsAsync(ct))
            {
                if (watched.Contains(torrent.Hash) || QBittorrentDownloads.Status(torrent.State) is not ("downloading" or "queued")) continue;
                await qb.ControlAsync(torrent.Hash, "pause", ct);
                _livePaused.Add(torrent.Hash);
                SaveLivePaused();
            }
        }
        else if (_livePaused.Count > 0)
        {
            foreach (var hash in _livePaused.ToList())
            {
                try { await qb.ControlAsync(hash, "resume", ct); }
                catch (Exception ex) when (ex is HttpRequestException or QBittorrentException) { }
                _livePaused.Remove(hash);
            }
            SaveLivePaused();
        }
        if (_liveWasBusy && !busy) _ = QBittorrentDownloadsAsync(ct);
        _liveWasBusy = busy;
    }

    /// <summary>Closing Mira on the PC of Jellyfin: what it paused goes on, and the rest of a season being watched (qBittorrent keeps running).</summary>
    private async Task ResumeMadeWayAsync()
    {
        if (_qbHost?.Client is not { } qb) return;
        // Not sure they all went on (qBittorrent slow, or one refused): still in the profile, started again at the next start.
        if (!await LiveAgent.CloseAsync(qb, [.. _livePaused], _liveAgent, TimeSpan.FromSeconds(2)) || _livePaused.Count == 0) return;
        _livePaused.Clear();
        SaveLivePaused();
    }

    /// <summary>The downloads a « Watch now » paused, kept in the profile until they go on again (GPT-L07).</summary>
    private string LivePausedFile => Path.Combine(_profile.DirectoryPath, "live-paused.txt");

    private void SaveLivePaused()
    {
        try
        {
            if (_livePaused.Count == 0) File.Delete(LivePausedFile);
            else File.WriteAllLines(LivePausedFile, _livePaused);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// A « Watch now » release about to download: sorted as « Get » sorts it once finished (W4-4), an episode into its
    /// series' folder in Jellyfin, the rest into the library of where it was found (anime, films, shows).
    /// </summary>
    private async Task LiveAddingAsync(LiveWork work, string hash, CancellationToken ct)
    {
        if (_torlink is not { } torlink) return;
        try
        {
            if (work is { SeriesId: { } seriesId, Season: int season and >= 1, Episode: int episode and >= 1 }
                && await FollowTargetAsync(new FollowPlace("", season, episode, seriesId), ct) is { } target)
                torlink.Importer.Expect(hash, target);
            else if (MediaPlanner.HintOf(work.Kind) is { } kind) torlink.Importer.Hint(hash, kind);
        }
        catch (Exception ex) when (IsExpected(ex) && !ct.IsCancellationRequested) { }
    }

    /// <summary>The magnet links this PC gave TorLink lately, by info hash: their trackers go with a download handed over.</summary>
    private readonly Dictionary<string, string> _torlinkMagnets = [];

    private void KeepTorLinkMagnet(string magnet)
    {
        if (RemoteDownloads.InfoHash(magnet) is not { } hash) return;
        if (_torlinkMagnets.Count > 500) _torlinkMagnets.Clear();
        _torlinkMagnets[hash] = magnet;
    }

    /// <summary>
    /// Someone watches a download TorLink has under way: TorLink pauses it (it can't say which pieces it has) while
    /// qBittorrent takes it in order; null when TorLink doesn't run without a window or doesn't have it.
    /// </summary>
    private async Task<LiveHandover?> HandOverAsync(string hash, CancellationToken ct)
    {
        var magnet = _torlinkMagnets.GetValueOrDefault(hash) ?? _liveMagnets.Values.Concat(_localMagnets.Values).FirstOrDefault(x => RemoteDownloads.InfoHash(x) == hash);
        if (_torlinkHeadless.Client is not { } serve) return new(false, magnet);
        if (TorLinkRemote.ParseDownloads(await serve.DownloadsAsync(ct)).FirstOrDefault(x => x.Id == hash) is not { } listed) return new(false, magnet);
        var paused = await serve.ControlAsync(hash, "pause", ct);
        _headlessIdleSince = null;
        return new(paused, magnet, listed.Progress);
    }

    /// <summary>
    /// What became of a download handed over: qBittorrent's copy played (TorLink's copy and its files go, qBittorrent's
    /// goes on to the library), or it never did (TorLink takes it up again). Throws when TorLink can't be reached: asked again.
    /// </summary>
    private async Task HandedBackAsync(string hash, bool keep, CancellationToken ct)
    {
        if (_torlinkHeadless.Client is null && await StartHeadlessAsync(_torlinkInstallation ??= TorLinkInstallation.Locate(_settings.TorLinkPath, _profile.DirectoryPath)) is not null)
            throw new IOException("TorLink isn’t running.");
        if (_torlinkHeadless.Client is not { } serve) throw new IOException("TorLink isn’t running.");
        // false: TorLink no longer has it (deleted by hand, or gone with TorLink's queue): nothing to undo.
        await serve.ControlAsync(hash, keep ? "delete" : "resume", ct);
        _headlessIdleSince = null;
    }

    // ───────── watching, from any Mira

    private sealed class LiveWatch(WatchNowTarget target, JellyfinClient client) : ILiveWatch
    {
        public WatchNowTarget Target { get; } = target;
        public JellyfinClient Client { get; } = client;
        public CancellationTokenSource Lifetime { get; } = new();
        public WatchNowFound? Found { get; set; }
        /// <summary>A download still coming, played from its card or its row: the PC of Jellyfin hands it to qBittorrent in order.</summary>
        public bool Download { get; init; }
        /// <summary>The download it is an episode of, in words (« Frieren · Season 1 »): what « Stop and delete » deletes; null: this very title.</summary>
        public string? Whole { get; init; }
        public string Name => Whole ?? (Target.Series ? $"{Target.Title} · {MissingDownloads.EpisodeLabel(Target.Episode ?? 0)}" : Target.Title);
        public string? Id { get; set; }
        public LiveState? State { get; set; }
        public (string Title, string Detail)? Failure { get; set; }
        public MediaItem? Item { get; set; }
        public bool Playing { get; set; }
        /// <summary>
        /// The player stops this very title only to open it again: another source, a cut, or closed a moment ago, the session
        /// still naming it. Not a close; over once the player has it (<see cref="LiveOpened"/>).
        /// </summary>
        public bool Reopening { get; set; }
        public bool Switching { get; set; }
        public double ResumeAt { get; set; }
        /// <summary>The player closed on the way: it downloads on into the library, never reopened on its own.</summary>
        public bool Ended { get; set; }
        public bool Over => Failure is not null || Lifetime.IsCancellationRequested;
        /// <summary>Each close, so that the « keep » of an earlier one doesn't end a watch taken up again.</summary>
        public int Closes { get; set; }
        /// <summary>The stall said on screen, withdrawn once it moves again.</summary>
        public string? StalledNotice { get; set; }
    }

    /// <summary>The one under way, and the one still playing in the mini-player while another is asked.</summary>
    private readonly LiveWatches<LiveWatch> _lives = new();
    /// <summary>The magnets of searches made on this very PC, by « search/hit », as the relay keeps its own.</summary>
    private readonly Dictionary<string, string> _liveMagnets = [];
    private int _liveSearches;

    /// <summary>« Watch now » can be offered: Mira with qBittorrent on the PC of Jellyfin takes it (this PC, or as the relay last said).</summary>
    public bool WatchNowAvailable => _playsForCheck || !_demo && OwnClient is not null && (LiveAgentHere || _serverAgent is { Online: true, Live: true } || _missingStatus?.Agent is { Online: true, Live: true });

    /// <summary>The title playing is a « Watch now ».</summary>
    private LiveWatch? LivePlaying => _session.Item is { } item ? _lives.Find(x => x.Playing && x.Item?.Id == item.Id) : null;

    /// <summary>
    /// The releases of a title on the PC of Jellyfin (one search, as « Get »: on this PC with its TorLink, otherwise
    /// through the relay), those that are this very title, best first (<see cref="WatchNow.Choose"/>). Opens nothing.
    /// </summary>
    public async Task<WatchNowFound> FindReleasesAsync(WatchNowTarget target, CancellationToken ct)
    {
        var client = OwnClient ?? throw new IOException(L("Pas de serveur Jellyfin.", "No Jellyfin server."));
        var category = target.Anime ? "anime" : target.Series ? "tv" : "movies";
        var query = RemoteDownloads.CleanQuery(WatchNow.Query(target)) ?? throw new IOException(L("Ce titre n’a pas de nom à chercher.", "This title has no name to search for."));
        if (JellyfinHere && (_torlinkInstallation ??= TorLinkInstallation.Locate(_settings.TorLinkPath, _profile.DirectoryPath)) is { Headless: true } installation)
        {
            var (hits, error, _) = await SearchTorrentsAsync(installation, query, category, ct);
            if (hits.Count == 0 && error is not null) throw new IOException(error);
            var id = $"here-live-{++_liveSearches}";
            if (_liveMagnets.Count > 2000) _liveMagnets.Clear();
            foreach (var hit in hits) _liveMagnets[id + "/" + hit.Id] = hit.Magnet;
            return new(id, WatchNow.Choose(target, hits.Select(x => new RelayHit(x.Id, x.Name, x.Size, x.Seeders, x.Leechers, x.Source, x.Added, category)), _settings.PrefersFrench, _settings.SpokenLanguages));
        }
        var searchId = await client.TorLinkSearchAsync(query, category, ct);
        var started = DateTime.UtcNow;
        while (true)
        {
            await Task.Delay(1000, ct);
            if (DateTime.UtcNow - started > ServerSearchWait) throw new IOException(L("Le PC de Jellyfin n’a pas répondu à temps.", "Your Jellyfin PC didn’t answer in time."));
            RelaySearch? state;
            try { state = await client.TorLinkSearchStateAsync(searchId, ct); }
            catch (Exception ex) when (IsExpected(ex) && !ct.IsCancellationRequested && ex is not RelayRefusedException) { continue; }
            if (state is null) throw new IOException(L("Cette recherche a été perdue.", "This search was lost."));
            if (state.State == "failed") throw new IOException(string.IsNullOrEmpty(state.Error) ? L("La recherche n’a pas abouti.", "The search didn’t go through.") : state.Error);
            if (state.State == "done") return new(searchId, WatchNow.Choose(target, state.Results ?? [], _settings.PrefersFrench, _settings.SpokenLanguages));
        }
    }

    /// <summary>A release found by <see cref="FindReleasesAsync"/>, simply downloaded (as « Download »): null, or why not.</summary>
    public async Task<string?> GetReleaseAsync(WatchNowFound found, RankedRelease release)
    {
        if (OwnClient is not { } client) return L("Pas de serveur Jellyfin.", "No Jellyfin server.");
        try
        {
            if (found.SearchId is { } id && id.StartsWith("here-", StringComparison.Ordinal))
            {
                if (!_liveMagnets.TryGetValue(id + "/" + release.Hit.Id, out var magnet)) return L("Ce résultat n’est plus là : cherche de nouveau.", "This result is gone: search again.");
                return await DownloadHereAsync(magnet, MediaPlanner.HintOf(release.Hit.Category));
            }
            if (found.SearchId is null) return L("Ce résultat n’est plus là : cherche de nouveau.", "This result is gone: search again.");
            await client.TorLinkRequestAsync(found.SearchId, release.Hit, _connectionLifetime.Token);
            return null;
        }
        catch (Exception ex) when (IsExpected(ex)) { return ServerError(ex); }
    }

    /// <summary>« Watch now » of a title: searched on the PC of Jellyfin, then as from a result.</summary>
    public async Task WatchNowAsync(WatchNowTarget target)
    {
        if (OwnClient is not { } client) return;
        if (Running(target) is { } running) { ShowAgain(running); return; }
        var live = _lives.Start(new LiveWatch(target, client));
        ShowCurtain(live);
        try
        {
            var found = live.Found = await FindReleasesAsync(target, live.Lifetime.Token);
            if (found.Releases.Count == 0) { live.Failure = WatchNow.NothingFound; RenderCurtain(live); return; }
            await StartLiveAsync(live, found.SearchId, found.Releases);
        }
        catch (OperationCanceledException) when (live.Lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { live.Failure = (L("Impossible de le lancer", "Couldn’t start it"), ex is IOException ? ex.Message : ServerError(ex)); RenderCurtain(live); }
    }

    /// <summary>« Watch now » of a title found in Downloads: its versions that fit, tried in turn.</summary>
    private async Task WatchGroupAsync(string searchId, ReleaseGroup group)
    {
        if (OwnClient is not { } client) return;
        var release = group.Release;
        var target = new WatchNowTarget(WatchNow.TitleOf(group.Title, release.Year), release.Year, release.Episode is not null, release.Season, release.Episode, Anime: group.Category == "anime");
        if (Running(target) is { } running) { ShowAgain(running); return; }
        var releases = WatchNow.Candidates(group);
        var live = _lives.Start(new LiveWatch(target, client) { Found = new(searchId, releases) });
        ShowCurtain(live);
        if (releases.Count == 0) { live.Failure = WatchNow.NothingFound; RenderCurtain(live); return; }
        try { await StartLiveAsync(live, searchId, releases); }
        catch (OperationCanceledException) when (live.Lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { live.Failure = (L("Impossible de le lancer", "Couldn’t start it"), ServerError(ex)); RenderCurtain(live); }
    }

    /// <summary>
    /// The « Watch now » under way that a new ask meets: this very title, taken up again even closed on the way (still
    /// downloading into the library for a minute). Another title goes on: it plays in the mini-player until the new one opens,
    /// or downloads on into the library (<see cref="LiveWatches{T}"/>).
    /// </summary>
    private LiveWatch? Running(WatchNowTarget target)
    {
        var (again, letGo) = _lives.Ask(target);
        if (letGo is not null) _ = LetGoAsync(letGo);
        return again;
    }

    /// <summary>Asked again: its player back over the window when it plays, otherwise its curtain.</summary>
    private void ShowAgain(LiveWatch live)
    {
        if (LivePlaying == live) SetMiniPlayerSmoothly(false);
        else ShowCurtain(live);
    }

    private async Task LetGoAsync(LiveWatch live)
    {
        ForgetLive(live);
        if (live.Id is not { } id) return;
        try { await live.Client.LiveOrderAsync(id, "keep", CancellationToken.None); }
        // Nobody reads it any more: the PC of Jellyfin lets it go on its own.
        catch (Exception ex) when (IsExpected(ex)) { }
    }

    private async Task StartLiveAsync(LiveWatch live, string? searchId, List<RankedRelease> releases)
    {
        var target = live.Target; var ct = live.Lifetime.Token;
        if (searchId is { } id && id.StartsWith("here-", StringComparison.Ordinal))
        {
            // Searched by « Watch now » itself, or on the Downloads page of this PC.
            var mine = releases.Select(x => _liveMagnets.TryGetValue(id + "/" + x.Hit.Id, out var magnet) || _localMagnets.TryGetValue(id + "/" + x.Hit.Id, out magnet) ? new LiveRelease(magnet, x.Hit.Name, x.Hit.Size, x.Hit.Seeders, x.Hit.Source) : null)
                .OfType<LiveRelease>().ToList();
            if (mine.Count == 0) throw new IOException(L("Ce résultat n’est plus là : cherche de nouveau.", "This result is gone: search again."));
            live.Id = await live.Client.LiveStartAsync(mine, target.Season, target.Episode, target.RuntimeTicks, target.SeriesId, WatchNow.Category(target), ct);
        }
        else live.Id = await live.Client.LiveStartAsync(searchId ?? "", [.. releases.Select(x => x.Hit.Id)], target.Season, target.Episode, target.RuntimeTicks, target.SeriesId, ct);
        RenderCurtain(live);
        await FollowLiveAsync(live);
    }

    /// <summary>Its state every second while someone watches it or waits for it: the curtain, then the player's bar.</summary>
    private async Task FollowLiveAsync(LiveWatch live)
    {
        var ct = live.Lifetime.Token;
        var misses = 0;
        while (!ct.IsCancellationRequested && live.Id is { } id)
        {
            LiveState? state;
            try { state = await live.Client.LiveStateAsync(id, ct); misses = 0; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) when (IsExpected(ex))
            {
                // A hiccup of the connection: said only when it lasts.
                if (++misses < 10) { await Task.Delay(1000, ct).ConfigureAwait(true); continue; }
                state = null;
            }
            if (!_lives.Has(live)) return;
            if (state is null) { live.Failure = WatchNow.Lost; EndLive(live, show: true); return; }
            live.State = state;
            switch (state.Phase)
            {
                case LivePhase.Failed when state.Failure == LiveFailure.Cancelled: EndLive(live, show: false); return;
                case LivePhase.Failed: live.Failure = WatchNow.Words(state); EndLive(live, show: true); return;
                // Closed on the way, it downloads on into the library: never opened again on its own. Cut in the mini-player while
                // another title is on its way: not over that one's curtain.
                case LivePhase.Ready or LivePhase.Done when !live.Ended && (!live.Playing || live.Switching) && _lives.Current == live:
                    await OpenLiveAsync(live);
                    break;
                case LivePhase.Stalled when live.Playing && !live.Switching:
                    // Said once each time it stalls (with « Switch and continue » when there is a next release), not every second.
                    var (title, detail) = WatchNow.Words(state);
                    var stalled = $"{title}. {detail}";
                    if (live.StalledNotice != stalled)
                    {
                        live.StalledNotice = stalled;
                        SetNotice(stalled, state.Next is not null ? WatchNow.SwitchAndContinue : null, state.Next is null ? null : () => _ = SwitchLiveAsync(live), sticky: true, tone: NoticeTone.Error);
                    }
                    break;
            }
            // It came back (or switched): the stall no longer holds.
            if (state.Phase != LivePhase.Stalled && live.StalledNotice is { } said) { WithdrawNotice(said); live.StalledNotice = null; }
            if (!live.Playing) RenderCurtain(live);
            else ShowLiveBar(live);
            // All here and no longer watched: nothing more to follow.
            if (state.Phase == LivePhase.Done && (!live.Playing || live.Ended)) { if (live.Ended) ForgetLive(live); return; }
            await Task.Delay(1000, ct).ConfigureAwait(true);
        }
    }

    /// <summary>The part already here on the player's bar, in seconds of the film.</summary>
    private void ShowLiveBar(LiveWatch live)
    {
        if (LivePlaying != live || live.State is not { } state) return;
        SeekBar.SetArrived(state.Phase == LivePhase.Done ? null : LiveEdge(state));
    }

    /// <summary>How far the film can be watched without waiting, in seconds (the bytes from its start that are here).</summary>
    private double LiveEdge(LiveState state) =>
        state.Phase == LivePhase.Done || state.Size <= 0 || _session.Duration <= 0 ? _session.Duration : _session.Duration * Math.Clamp(state.Edge / (double)state.Size, 0, 1);

    /// <summary>
    /// A jump past what has arrived (« seek » to an absolute time): the play head stays a few seconds inside the edge, and
    /// « Not here yet » says how long until there. Every seek of the player goes through <see cref="TryCommand"/>.
    /// </summary>
    private string[] ClampLiveSeek(string[] arguments)
    {
        if (LivePlaying is not { State: { } state } || state.Phase == LivePhase.Done || arguments is not ["seek", var at, ..] || arguments.Length < 3 || !arguments[2].StartsWith("absolute", StringComparison.Ordinal)
            || !double.TryParse(at, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds)) return arguments;
        var edge = Math.Max(0, LiveEdge(state) - 5);
        if (seconds <= edge) return arguments;
        // Seconds of film still to come before that point, at the speed it arrives.
        var bytesPerSecond = _session.Duration > 0 ? state.Size / _session.Duration : 0;
        TimeSpan? wait = state.Speed > 0 && bytesPerSecond > 0 ? TimeSpan.FromSeconds((seconds - edge) * bytesPerSecond / state.Speed) : null;
        var (title, detail) = WatchNow.NotHereYet(wait);
        ShowPlayerStatus($"{title} · {detail}", 4);
        var clamped = (string[])arguments.Clone();
        clamped[1] = edge.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return clamped;
    }

    /// <summary>Ready: the player on the file as it arrives (again at the same minute after a switch).</summary>
    private async Task OpenLiveAsync(LiveWatch live)
    {
        if (live.Id is null || _lives.Current != live) return;
        var target = live.Target;
        live.Item ??= new MediaItem
        {
            Id = "live-" + live.Id,
            Type = target.Series ? "Episode" : "Movie",
            Name = target.Series ? L($"Épisode {target.Episode}", $"Episode {target.Episode}") : target.Title,
            SeriesName = target.Series ? target.Title : null,
            ParentIndexNumber = target.Series ? target.Season : null,
            IndexNumber = target.Series ? target.Episode : null,
            ProductionYear = target.Year,
        };
        // Closed on the way, then asked again: where it was left, as any title (it started over).
        live.ResumeAt = live.Playing ? _session.Position : _lives.PlaceOf(target, live.State, _settings.RememberPosition, _settings.ResumeBack);
        live.Reopening = _session.Item?.Id == live.Item.Id;
        live.Switching = false;
        HideCurtain();
        live.Playing = true;
        try { await PlayAsync(live.Item, fromStart: live.ResumeAt <= 0); }
        finally { live.Reopening = false; }
        ShowLiveBar(live);
    }

    /// <summary>
    /// The player has this title now, by itself or by « Retry »: from here a stop is a close, with « Stop and delete ». Opened
    /// again within the minute, it was taken for closed by the stop before it: no notice at its real close (Dell, 2026-12-25).
    /// </summary>
    private void LiveOpened(MediaItem item)
    {
        if (_lives.Find(x => x.Item?.Id == item.Id) is not { } live) return;
        (live.Reopening, live.Playing, live.Ended) = (false, true, false);
    }

    /// <summary>« Switch and continue »: the next release, picked up at the same minute once its start is here.</summary>
    private async Task SwitchLiveAsync(LiveWatch live)
    {
        if (live.Id is not { } id) return;
        try
        {
            if (!await live.Client.LiveOrderAsync(id, "next", live.Lifetime.Token)) return;
            live.Switching = true; live.ResumeAt = _session.Position;
            ShowPlayerStatus(WatchNow.Words(live.State! with { Phase = LivePhase.Connecting }).Title);
        }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(ServerError(ex)); }
    }

    /// <summary>
    /// The player opened on a « Watch now » (<see cref="PlayAsync"/>): its file as far as it has arrived, read with the
    /// account's token; never reported to Jellyfin (the title isn't there yet).
    /// </summary>
    private (string Location, string Authorization)? LiveLocation(MediaItem item) =>
        _lives.Find(x => x.Id is not null && x.Item?.Id == item.Id) is { Id: { } id } live ? (live.Client.LiveFileUri(id).AbsoluteUri, live.Client.AuthorizationHeader) : null;

    /// <summary>
    /// mpv ended the file before its end: the server gave up waiting for a piece (the source slowed down): opened again at
    /// the same minute once it is there. True when handled.
    /// </summary>
    private bool LiveCut(bool eof)
    {
        if (LivePlaying is not { } live || live.State?.Phase == LivePhase.Done || !eof || _session.Duration <= 0 || _session.Position >= _session.Duration - 15) return false;
        live.ResumeAt = _session.Position; live.Switching = true;
        ShowPlayerStatus(WatchNow.NotHereYet(null).Title);
        return true;
    }

    /// <summary>
    /// The player closed on a « Watch now »: watched to the end, it simply ends; otherwise it downloads on into the library,
    /// said with « Stop and delete », the only thing that deletes. A minute later, nobody follows it any more.
    /// </summary>
    private void LiveClosed(LiveWatch live, bool completed)
    {
        if (live.Reopening) return;
        live.Ended = true; live.Playing = false; live.Switching = false;
        var close = ++live.Closes;
        SeekBar.SetArrived(null);
        if (live.StalledNotice is { } said) { WithdrawNotice(said); live.StalledNotice = null; }
        if (completed || live.State?.Phase == LivePhase.Done || live.Failure is not null || live.Id is not { } id) { ForgetLive(live); return; }
        var stopped = false;
        SetNotice($"{WatchNow.KeepsDownloading(live.Name)}. {WatchNow.IntoLibrary}", WatchNow.StopAndDelete, () =>
        {
            stopped = true; _lives.Left(live.Target, 0, 0);
            _ = live.Client.LiveDeleteAsync(id, CancellationToken.None).ContinueWith(_ => { }, TaskScheduler.Default);
            // Asked once more, it starts anew; asked again already, its curtain hears it was stopped.
            if (live.Ended) ForgetLive(live);
        }, sticky: false);
        _ = Task.Delay(TimeSpan.FromMinutes(1)).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
        {
            // Watched again meanwhile (the same title asked once more): still its own, nothing to let go.
            if (live.Closes != close || !live.Ended) return;
            // Nobody follows it any more: its message could stop nothing.
            WithdrawNotice($"{WatchNow.KeepsDownloading(live.Name)}. {WatchNow.IntoLibrary}");
            if (!stopped) _ = live.Client.LiveOrderAsync(id, "keep", CancellationToken.None).ContinueWith(_ => { }, TaskScheduler.Default);
            ForgetLive(live);
        }), TaskScheduler.Default);
    }

    private void ForgetLive(LiveWatch live)
    {
        live.Lifetime.Cancel();
        _lives.Forget(live);
    }

    /// <summary>Failed or cancelled: said on the curtain (or over the player when it already plays).</summary>
    private void EndLive(LiveWatch live, bool show)
    {
        if (live.Playing && show && live.Failure is { } failure) { SetNotice($"{failure.Title}. {failure.Detail}", null, null, sticky: true, tone: NoticeTone.Error); live.Lifetime.Cancel(); return; }
        if (show) RenderCurtain(live);
        else { HideCurtain(); ForgetLive(live); }
    }

    // ───────── the curtain (maquette A)

    private void ShowCurtain(LiveWatch live)
    {
        RememberFocus(ref _watchNowOrigin, WatchNowOverlay);
        WatchNowOverlay.Visibility = Visibility.Visible;
        RenderCurtain(live);
        Dispatcher.BeginInvoke(() => WatchNowOverlay.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)), DispatcherPriority.Input);
    }

    private void HideCurtain() { WatchNowOverlay.Visibility = Visibility.Collapsed; GiveFocusBack(ref _watchNowOrigin); }

    private void RenderCurtain(LiveWatch live)
    {
        if (_lives.Current != live || WatchNowOverlay.Visibility != Visibility.Visible) return;
        var panel = WatchNowPanel; panel.Children.Clear();
        var target = live.Target;
        panel.Children.Add(new TextBlock { Text = WatchNow.Eyebrow, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Palette.Get("Muted"), HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = target.Title, FontSize = 44, FontWeight = FontWeights.Bold, Foreground = Palette.Get("Text"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
        var under = target.Series ? $"S{target.Season ?? 1} · E{target.Episode}" : target.Year?.ToString(Lang.Culture) ?? "";
        if (under.Length > 0) panel.Children.Add(new TextBlock { Text = under, FontSize = 18, Foreground = Palette.Get("TextSecondary"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });

        if (live.Failure is { } failure)
        {
            var box = new StackPanel { Margin = new Thickness(0, 34, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 520 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            head.Children.Add(new Icon { Kind = "warning", Width = 18, Height = 18, Foreground = Palette.Get("Warning"), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = failure.Title, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Text"), TextWrapping = TextWrapping.Wrap });
            box.Children.Add(head);
            if (failure.Detail.Length > 0) box.Children.Add(new TextBlock { Text = failure.Detail, FontSize = 14, Foreground = Palette.Get("TextSecondary"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
            panel.Children.Add(box);
            Accessible.Say(box);
            CurtainButtons(live, (L("Retour", "Back"), () => { HideCurtain(); ForgetLive(live); }));
            return;
        }

        var state = live.State;
        var steps = new StackPanel { Margin = new Thickness(0, 34, 0, 0), Width = 520 };
        // 1 · the source.
        if (live.Found is null) steps.Children.Add(Step("active", WatchNow.Looking, ""));
        else
        {
            var facts = state?.Quality is { } quality ? string.Join(" · ", new[] { quality, state.Peers > 0 ? L($"{state.Peers} en partage", $"{state.Peers} sharing") : "" }.Where(x => x.Length > 0)) : live.Download ? "" : WatchNow.FoundCount(live.Found.Releases.Count);
            steps.Children.Add(Step("done", live.Download ? DownloadPlays.InOrder : WatchNow.Found, facts));
        }
        // 2 · connected.
        var connected = state?.Phase is LivePhase.Loading or LivePhase.Slow or LivePhase.Ready or LivePhase.Done;
        if (connected) steps.Children.Add(Step("done", WatchNow.Connected, state!.Speed > 0 ? WatchNow.Speed(state.Speed) : ""));
        else if (state is { Source: > 1 }) steps.Children.Add(Step("retry", WatchNow.TryingNext, WatchNow.SourceOf(state.Source, state.Sources)));
        else steps.Children.Add(Step(live.Found is null ? "pending" : "active", state is null ? L("Connexion…", "Connecting…") : WatchNow.Words(state).Title, ""));
        // 3 · the start.
        steps.Children.Add(Step(connected ? "loading" : "pending", WatchNow.LoadingStart, connected ? $"{state!.Percent} %" : ""));
        if (connected)
        {
            var bar = new Grid { Height = 4, Margin = new Thickness(36, 10, 0, 0) };
            bar.Children.Add(new Border { Background = Palette.Get("Raised"), CornerRadius = new CornerRadius(2) });
            bar.Children.Add(new Border { Background = Palette.Get("Text"), CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 484 * Math.Clamp(state!.Percent, 0, 100) / 100.0 });
            steps.Children.Add(bar);
        }
        panel.Children.Add(steps);
        var note = state switch
        {
            { Phase: LivePhase.Slow } => WatchNow.Words(state).Detail,
            { Phase: LivePhase.Loading } => WatchNow.StartsIn(state.Eta is { } eta ? TimeSpan.FromSeconds(eta) : null),
            { Source: > 1 } => state.Name ?? "",
            _ => "",
        };
        if (note.Length > 0) panel.Children.Add(new TextBlock { Text = note, FontSize = 14, Foreground = Palette.Get("TextSecondary"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 22, 0, 0) });
        (string, Action) cancel = (L("Annuler", "Cancel"), () => _ = CancelLiveAsync(live));
        if (live.Id is null) CurtainButtons(live, cancel); else CurtainButtons(live, cancel, (WatchNow.JustDownload, () => _ = JustDownloadAsync(live)));
    }

    /// <summary>
    /// The curtain's buttons, kept while they stay the same: the text above is written again every second, and made again
    /// with it they lost the keyboard's place (the Dell, 2026-12-23), a click begun just before, and the Narrator said them over
    /// and over. A button that leaves gives its place to the first one.
    /// </summary>
    private void CurtainButtons(LiveWatch live, params (string Text, Action Click)[] wanted)
    {
        // The button itself: a row still says it has the focus just after the button that had it left.
        var row = WatchNowButtons; var focused = Keyboard.FocusedElement as Button; var held = focused is not null && row.Children.Contains(focused);
        if (!ReferenceEquals(row.Tag, live)) { row.Children.Clear(); row.Tag = live; }
        foreach (var gone in row.Children.OfType<Button>().Where(x => !wanted.Any(w => w.Text == x.Content as string)).ToList()) row.Children.Remove(gone);
        for (var i = 0; i < wanted.Length; i++)
            if (i >= row.Children.Count || (row.Children[i] as Button)?.Content as string != wanted[i].Text) row.Children.Insert(i, CurtainButton(wanted[i].Text, raised: i == 0, wanted[i].Click));
        if (held && !row.Children.Contains(focused)) row.Children[0].Focus();
    }

    /// <summary>A step: done (a check in a white disc), active, loading, another source tried, or still to come.</summary>
    private static Grid Step(string kind, string text, string detail)
    {
        var row = new Grid { Margin = new Thickness(0, 8, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        FrameworkElement mark = kind == "done"
            ? new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Palette.Get("Text"), Child = new Icon { Kind = "check", Width = 14, Height = 14, Foreground = Palette.Get("Bg") } }
            : new Icon { Kind = kind == "retry" ? "refresh" : kind == "active" ? "search" : "download", Width = 16, Height = 16, Foreground = Palette.Get(kind == "retry" ? "Warning" : kind == "pending" ? "Faint" : "Text"), Margin = new Thickness(4, 0, 0, 0) };
        mark.HorizontalAlignment = HorizontalAlignment.Left; mark.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(mark);
        var label = new TextBlock { Text = text, FontSize = 18, FontWeight = kind is "active" or "retry" or "loading" ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Palette.Get(kind == "pending" ? "Faint" : "Text"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(label, 1); row.Children.Add(label);
        var said = new TextBlock { Text = detail, FontSize = 14, FontWeight = kind == "loading" ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Palette.Get("TextSecondary"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        Grid.SetColumn(said, 2); row.Children.Add(said);
        AutomationProperties.SetName(row, detail.Length > 0 ? $"{text}, {detail}" : text);
        return row;
    }

    private Button CurtainButton(string text, bool raised, Action click)
    {
        var button = new Button { Style = (Style)FindResource("Quiet"), Content = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Padding = new Thickness(22, 0, 22, 0), Height = 46, Margin = new Thickness(6, 0, 6, 0) };
        if (raised) button.Background = Palette.Get("Raised");
        button.Click += (_, _) => click();
        return button;
    }

    private async Task CancelLiveAsync(LiveWatch live)
    {
        HideCurtain();
        // Played already, closed then asked again: it downloads on, as when its player closes. Only « Stop and delete » deletes.
        if (WatchNow.HasPlayed(live.Closes, live.State))
        {
            LiveClosed(live, completed: false);
            if (_lives.Aside is not null) _lives.Forget(live);
            return;
        }
        ForgetLive(live);
        if (live.Id is not { } id) return;
        try { await live.Client.LiveOrderAsync(id, "stop", CancellationToken.None); }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(ServerError(ex)); }
    }

    private async Task JustDownloadAsync(LiveWatch live)
    {
        HideCurtain(); ForgetLive(live);
        if (live.Id is not { } id) return;
        try
        {
            await live.Client.LiveOrderAsync(id, "keep", CancellationToken.None);
            SetNotice($"{WatchNow.KeepsDownloading(live.Whole ?? live.Target.Title)}. {WatchNow.IntoLibrary}");
        }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(ServerError(ex)); }
    }

    private void WatchNowOverlay_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && WatchNowBack()) e.Handled = true;
    }

    /// <summary>One step back on the curtain: a failure closed, otherwise « Watch now » cancelled.</summary>
    private bool WatchNowBack()
    {
        if (_lives.Current is not { } live) return false;
        if (live.Failure is not null) { HideCurtain(); ForgetLive(live); }
        else _ = CancelLiveAsync(live);
        return true;
    }
}
