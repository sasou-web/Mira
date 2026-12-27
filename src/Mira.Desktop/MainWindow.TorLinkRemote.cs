using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.TorLink;

namespace Mira.Desktop;

/// <summary>
/// « Télécharger sur le PC serveur »: on the PC of Jellyfin, Mira takes the searches and downloads that Jellyfin's
/// administrators send from Mira web, through the relay of the extension (<c>Mira/torlink</c>), and runs them with its
/// TorLink: a search by « torlnk search », a download by TorLink without a window (<see cref="TorLinkHeadless"/>),
/// placed in the library like any other. The page's TorLink hands over when nobody is at it, and takes back when it is
/// shown: never two TorLink on the same queue.
/// </summary>
public partial class MainWindow
{
    private readonly TorLinkHeadless _torlinkHeadless = new();
    /// <summary>Mira's own search sites, beside TorLink's (« Plus de sources de recherche », SearchSources).</summary>
    private readonly SearchSourceClient _searchSources = new();
    private readonly DispatcherTimer _remoteTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly List<AgentSearchOutcome> _remoteSearchOutcomes = [];
    private readonly List<AgentOutcome> _remoteRequestOutcomes = [], _remoteControlOutcomes = [];
    private readonly HashSet<string> _remoteSearching = [];
    private readonly List<AgentLookOutcome> _remoteLookOutcomes = [];
    private readonly HashSet<string> _remoteLooking = [];
    private bool _remoteVisiting, _remoteAgain;
    /// <summary>What Réglages → TorLink says of it.</summary>
    private string _remoteState = "";
    /// <summary>The page's TorLink handed its queue over (<see cref="StartHeadlessAsync"/>), shown again when TorLink without a window stops.</summary>
    private bool _torlinkHandedOff;
    /// <summary>When TorLink without a window last had nothing to download nor share.</summary>
    private DateTime? _headlessIdleSince;
    /// <summary>A TorLink outside Mira was found when one was needed: said for a minute, then looked for again.</summary>
    private DateTime _remoteElsewhereAt = DateTime.MinValue;
    /// <summary>Nobody has touched this PC for this long: TorLink's page in front is not being used.</summary>
    private static readonly TimeSpan NobodyAtScreen = TimeSpan.FromMinutes(2);

    private void StartTorLinkRemote()
    {
        _remoteTimer.Tick += async (_, _) => await VisitRelayAsync();
        _remoteTimer.Start();
    }

    /// <summary>Back to the relay at once (a search finished, an option changed).</summary>
    private void VisitRelaySoon()
    {
        if (_remoteVisiting) { _remoteAgain = true; return; }
        _remoteTimer.Stop(); _remoteTimer.Interval = TimeSpan.FromMilliseconds(300); _remoteTimer.Start();
    }

    private async Task VisitRelayAsync()
    {
        if (_remoteVisiting) return;
        _remoteVisiting = true; _remoteAgain = false;
        var next = TimeSpan.FromSeconds(30);
        try { next = await VisitRelayCoreAsync(); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            next = TimeSpan.FromSeconds(15);
        }
        finally
        {
            _remoteVisiting = false;
            if (!_closing)
            {
                _remoteTimer.Stop(); _remoteTimer.Interval = _remoteAgain ? TimeSpan.FromMilliseconds(300) : next; _remoteTimer.Start();
            }
            if (SettingsOverlay.Visibility == Visibility.Visible) DescribeTorLinkRemote();
        }
    }

    /// <summary>One visit: the report, then the work it brings back. Returns when to come back.</summary>
    private async Task<TimeSpan> VisitRelayCoreAsync()
    {
        await TidyHeadlessAsync();
        _servingRelay = false;
        if (!_torlinkEnabled || _demo || _closing || OwnClient is not { } client || _torlink is not { } torlink) { _remoteState = ""; return TimeSpan.FromSeconds(30); }
        if (!await JellyfinOnThisPcAsync(client))
        {
            _remoteState = L("Jellyfin tourne sur un autre PC : TorLink n’est proposé que là-bas, à côté de ta bibliothèque. La page Téléchargements de ce PC lui envoie tes recherches et tes téléchargements.",
                "Jellyfin runs on another PC: TorLink is only offered there, next to your library. This PC’s Downloads page sends it your searches and downloads.");
            return TimeSpan.FromMinutes(5);
        }
        _servingRelay = _settings.TorLinkRemote;
        if (!_settings.TorLinkRemote) { _remoteState = ""; return TimeSpan.FromSeconds(30); }
        // TorLink off: still said to Mira web, which explains it rather than « Mira n'est pas ouvert ».
        var active = TorLinkActive();
        var installation = active ? _torlinkInstallation ??= TorLinkInstallation.Locate(_settings.TorLinkPath, _profile.DirectoryPath) : null;
        var ct = _connectionLifetime.Token;

        var problem = TorLinkRemote.Problem(installation is { HasRuntime: true }, installation is { Detected: false },
            DateTime.UtcNow - _remoteElsewhereAt < TimeSpan.FromMinutes(1), !_torlinkHeadless.Running && TorLinkInUse(), installation is { Outdated: false });
        var (searches, requests, controls, follows) = (TorLinkRemote.ReportOf(_remoteSearchOutcomes), _remoteRequestOutcomes.ToList(), _remoteControlOutcomes.ToList(), _remoteFollowOutcomes.ToList());
        // A link's files (up to 2000 lines): one reading a visit, beside the rest.
        var looked = _remoteLookOutcomes.Take(1).ToList();
        // Follows, even empty: this Mira checks the series followed (MainWindow.Follows.cs); it replaces titles (MainWindow.Upgrades.cs).
        // qBittorrent (private trackers) takes pasted links and .torrent files, whatever TorLink's state; its downloads are listed with TorLink's.
        List<RelayDownload> downloads = await AllDownloadsAsync(ct);
        var report = new AgentReport(Environment.MachineName, problem is null, problem, downloads, TorLinkRemote.Placed(torlink.Importer.Entries), searches, requests, controls, follows, Replaces: true,
            QBittorrent: !_demo && QBittorrentInstalled(), Seasons: true, Sorting: TorLinkRemote.Sorting(torlink.Importer.Entries, _qbFinished), Free: await MediaFreeAsync(),
            Looks: !_demo && QBittorrentInstalled(), Looked: looked.Count > 0 ? looked : null);
        var (work, status) = await client.TorLinkExchangeAsync(report, ct);
        if (!ReferenceEquals(client, _client)) return TimeSpan.FromSeconds(5);
        if (work is null)
        {
            _remoteState = status == HttpStatusCode.Forbidden
                ? L("Ton compte Jellyfin n’est pas administrateur : tes autres appareils ne peuvent pas envoyer de téléchargement ici.", "Your Jellyfin account isn’t an administrator: your other devices can’t send downloads here.")
                : L("L’extension Mira de ton serveur est plus ancienne que ce Mira : elle se met à jour avec lui, au prochain redémarrage de Jellyfin.", "Your server’s Mira extension is older than this Mira: it updates along with it, the next time Jellyfin restarts.");
            return TimeSpan.FromMinutes(5);
        }
        // Delivered: what the relay has now is not sent again.
        _remoteSearchOutcomes.RemoveAll(searches.Contains); _remoteRequestOutcomes.RemoveAll(requests.Contains); _remoteControlOutcomes.RemoveAll(controls.Contains); _remoteFollowOutcomes.RemoveAll(follows.Contains);
        _remoteLookOutcomes.RemoveAll(looked.Contains);
        if (_remoteLookOutcomes.Count > 0) _remoteAgain = true;
        // Searches left for a lighter report (TorLinkRemote.ReportOf), or finished meanwhile: back at once.
        if (_remoteSearchOutcomes.Count > 0) _remoteAgain = true;
        if (work.Busy is { } other) { _remoteState = L($"Un autre Mira reçoit déjà les téléchargements de tes appareils : {other}.", $"Another Mira already receives your devices’ downloads: {other}."); return TimeSpan.FromSeconds(Math.Clamp(work.Next, 10, 120)); }
        _remoteState = !active ? L("Active TorLink dans la page Téléchargements : tes autres appareils pourront y lancer un téléchargement.", "Turn TorLink on in the Downloads page: your other devices will be able to start a download there.")
            : problem ?? (_torlinkHeadless.Running ? L("Prêt. TorLink travaille en ce moment sans fenêtre, pour un autre appareil.", "Ready. TorLink is working without a window right now, for another device.") : L("Prêt : tes autres appareils peuvent lancer un téléchargement ici.", "Ready: your other devices can start a download here."));

        foreach (var search in work.Searches) _ = RunRemoteSearchAsync(installation, search);
        foreach (var follow in work.Follows ?? []) _ = RunFollowCheckAsync(installation, follow);
        foreach (var look in work.Looks ?? []) _ = RunRemoteLookAsync(look);
        if (work.Requests.Count > 0 || work.Controls.Count > 0) { await RunRemoteDownloadsAsync(installation, work.Requests, work.Controls); _remoteAgain = true; }
        return TimeSpan.FromSeconds(Math.Clamp(work.Next, 1, 60));
    }

    /// <summary>TorLink's terminal is in front, and someone used this PC lately: it may be in use, it is not taken away. Mira's screen runs on TorLink without a window.</summary>
    private bool TorLinkInUse() => TorLinkOverlay.Visibility == Visibility.Visible && !_serverScreen && WindowState != WindowState.Minimized && IsActive && UserIdle() < NobodyAtScreen;

    /// <summary>TorLink's downloads: live from TorLink without a window, otherwise from the queue it last saved.</summary>
    private async Task<List<RelayDownload>> RemoteDownloadsAsync(CancellationToken ct)
    {
        if (_torlinkHeadless.Client is { } serve)
        {
            try
            {
                var live = TorLinkRemote.ParseDownloads(await serve.DownloadsAsync(ct));
                var known = _torlinkState;
                return TorLinkRemote.WithQueue(live, await Task.Run(() => known.ReadQueue()));
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested) { }
        }
        var state = _torlinkState; var running = _torlinkTerminal?.Running == true;
        return await Task.Run(() => state.ReadQueue() is { } queue ? TorLinkRemote.ParseQueue(queue, running) : []);
    }

    private async Task RunRemoteSearchAsync(TorLinkInstallation? installation, WorkSearch search)
    {
        if (!_remoteSearching.Add(search.Id)) return;
        try
        {
            var query = RemoteDownloads.CleanQuery(search.Query);
            var (hits, error, names) = query is null || !RemoteDownloads.IsCategory(search.Category) ? ([], L("Recherche refusée.", "Search refused."), [])
                : installation is not { Headless: true } ? ([], TorLinkRemote.Problem(installation is { HasRuntime: true }, installation is { Detected: false }, false, false, installation is { Outdated: false }) ?? L("TorLink n’est pas prêt sur le PC serveur.", "TorLink isn’t ready on the server PC."), [])
                : await SearchTorrentsAsync(installation, query, search.Category, _torlinkLifetime.Token);
            _remoteSearchOutcomes.Add(new(search.Id, error is null ? "done" : "failed", hits, error, names.Count > 0 ? names : null));
            VisitRelaySoon();
        }
        catch (OperationCanceledException) { }
        finally { _remoteSearching.Remove(search.Id); }
    }

    /// <summary>« Coller un lien magnet » on another device: the link read by this PC's qBittorrent, its files sent back.</summary>
    private async Task RunRemoteLookAsync(WorkLook look)
    {
        if (!_remoteLooking.Add(look.Id)) return;
        try
        {
            _remoteLookOutcomes.Add(await LookWithQBittorrentAsync(look.Id, look.Magnet, _torlinkLifetime.Token));
            VisitRelaySoon();
        }
        catch (OperationCanceledException) { }
        finally { _remoteLooking.Remove(look.Id); }
    }

    /// <summary>
    /// A search on this PC, in one category: TorLink's, and Mira's own sites beside it unless turned off in TorLink's
    /// settings, each in every form of the search (TorrentSearch: « JoJo's » and « JoJos », « Shōgun » and « Shogun »), an
    /// anime under its other names too (AniList's: <c>Names</c>).
    /// </summary>
    private Task<(List<AgentHit> Hits, string? Error, List<string> Names)> SearchTorrentsAsync(TorLinkInstallation installation, string query, string category, CancellationToken ct) =>
        TorrentSearch.RunAsync((form, token) => _torlinkHeadless.SearchAsync(installation, form, category, token), _settings.TorLinkMoreSources ? _searchSources : null, query, category, ct);

    /// <summary>Downloads into TorLink without a window, started for them; controls on downloads it has under way.</summary>
    private async Task RunRemoteDownloadsAsync(TorLinkInstallation? installation, List<WorkRequest> requests, List<WorkControl> controls)
    {
        var ct = _torlinkLifetime.Token;
        // A .torrent, or a pasted link once qBittorrent is installed: qBittorrent's (a private tracker's, often), never TorLink's.
        var qbittorrent = QBittorrentInstalled();
        var theirs = requests.Where(x => x.Torrent is not null || x.Files is not null || x.Pasted && qbittorrent && x.Place is null && x.Replace is null).ToList();
        foreach (var request in theirs)
        {
            byte[]? file = null;
            if (request.Torrent is { } encoded)
            {
                try { file = Convert.FromBase64String(encoded); } catch (FormatException) { }
                if (file is null || Bencode.ReadFile(file) is null) { _remoteRequestOutcomes.Add(new(request.Id, "failed", L("Ce n’est pas un fichier .torrent.", "That’s not a .torrent file."))); continue; }
            }
            // A pasted link: read before (its reading may still be in qBittorrent), only the files chosen.
            var declined = file is null ? await DownloadLinkAsync(request.Magnet, request.Files) : await AddToQBittorrentAsync(null, file);
            _remoteRequestOutcomes.Add(new(request.Id, declined is null ? "sent" : "failed", declined));
        }
        requests = requests.Except(theirs).ToList();
        var left = new List<WorkControl>();
        foreach (var control in controls)
        {
            var handled = RemoteDownloads.IsInfoHash(control.Target) && RemoteDownloads.IsAction(control.Action) ? await ControlQBittorrentAsync(control.Target, control.Action) : null;
            if (handled is null) left.Add(control);
            else _remoteControlOutcomes.Add(new(control.Id, handled.Length == 0 ? "done" : "failed", handled.Length == 0 ? null : handled));
        }
        controls = left;
        if (requests.Count == 0 && controls.Count == 0) return;
        if (await StartHeadlessAsync(installation) is { } refused)
        {
            _remoteRequestOutcomes.AddRange(requests.Select(x => new AgentOutcome(x.Id, "failed", refused)));
            _remoteControlOutcomes.AddRange(controls.Select(x => new AgentOutcome(x.Id, "failed", refused)));
            return;
        }
        var serve = _torlinkHeadless.Client!;
        foreach (var request in requests)
        {
            if (RemoteDownloads.InfoHash(request.Magnet) is not { } hash) { _remoteRequestOutcomes.Add(new(request.Id, "failed", L("Ce n’est pas un lien magnet.", "That’s not a magnet link."))); continue; }
            // An episode of a series followed, or what a series' page asked: placed in its series' folder once finished, never anywhere else.
            if (request.Place is { } place)
            {
                if (await FollowTargetAsync(place, ct) is not { } target || _torlink is not { } torlink)
                {
                    _remoteRequestOutcomes.Add(new(request.Id, "failed", L("Le dossier de cette série n’est dans aucune bibliothèque de séries de Jellyfin sur ce PC.", "This series’ folder isn’t in any Jellyfin shows library on this PC.")));
                    continue;
                }
                torlink.Importer.Expect(hash, target);
            }
            // A better version of a title: noted first, so that it takes the title's place rather than being placed beside it.
            else if (request.Replace is { } replace && await ExpectReplacementAsync(hash, replace, ct) is { } refusal)
            {
                _remoteRequestOutcomes.Add(new(request.Id, "failed", refusal));
                continue;
            }
            // A search result: found among anime, only among films or among shows, the library it goes to once finished.
            if (request.Place is null && request.Replace is null && MediaPlanner.HintOf(request.Kind) is { } hinted) _torlink?.Importer.Hint(hash, hinted);
            try
            {
                var (outcome, error) = await serve.AddAsync(request.Magnet, ct);
                if (outcome is not null) KeepTorLinkMagnet(request.Magnet);
                _remoteRequestOutcomes.Add(new(request.Id, outcome is null ? "failed" : "sent", outcome == "duplicate" ? L("TorLink l’avait déjà.", "TorLink already had it.") : error));
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested) { _remoteRequestOutcomes.Add(new(request.Id, "failed", L("TorLink n’a pas répondu.", "TorLink didn’t answer."))); }
        }
        if (controls.Count == 0) return;
        try
        {
            var listed = await serve.DownloadsAsync(ct);
            var current = TorLinkRemote.ParseDownloads(listed).Select(x => x.Id).ToHashSet();
            var finished = TorLinkRemote.Seeds(listed);
            foreach (var control in controls)
                _remoteControlOutcomes.Add(!RemoteDownloads.IsInfoHash(control.Target) || !RemoteDownloads.IsAction(control.Action) ? new(control.Id, "failed", L("Demande inconnue.", "Unknown request."))
                    : current.Contains(control.Target) ? await serve.ControlAsync(control.Target, control.Action, ct) ? new(control.Id, "done", null) : new(control.Id, "failed", L("TorLink n’a plus ce téléchargement.", "TorLink no longer has this download."))
                    : finished.ContainsKey(control.Target) ? await ControlFinishedAsync(serve, control, ct)
                    : new(control.Id, "failed", L("Ce téléchargement n’est plus en cours.", "This download is no longer under way.")));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            _remoteControlOutcomes.AddRange(controls.Where(x => !_remoteControlOutcomes.Any(o => o.Id == x.Id)).Select(x => new AgentOutcome(x.Id, "failed", L("TorLink n’a pas répondu.", "TorLink didn’t answer."))));
        }
        _headlessIdleSince = null;
    }

    /// <summary>
    /// A finished TorLink download, from another device: « pause » stops its sharing, « delete » removes it with its files
    /// (a title already in the library, which Mira left in TorLink's folder), never when those files are in a library folder.
    /// </summary>
    private async Task<AgentOutcome> ControlFinishedAsync(TorLinkServeClient serve, WorkControl control, CancellationToken ct)
    {
        if (TorLinkRemote.Finished(control.Action, torlink: true) is not { } action) return new(control.Id, "failed", TorLinkRemote.FinishedRefused(inLibrary: false));
        if (action == "delete")
        {
            // Where TorLink keeps it: its history, which every finished download of TorLink has.
            if (_torlink is not { } torlink || await Task.Run(torlink.State.ReadHistory, ct) is not { } history) return new(control.Id, "failed", L("TorLink n’a pas répondu.", "TorLink didn’t answer."));
            if (history.FirstOrDefault(x => x.Id == control.Target) is not { } done || TorLinkRemote.InLibrary(Path.Combine(done.Directory, done.Name), torlink.Libraries))
                return new(control.Id, "failed", TorLinkRemote.FinishedRefused(inLibrary: true));
        }
        return await serve.ControlAsync(control.Target, action, ct) ? new(control.Id, "done", null) : new(control.Id, "failed", L("TorLink n’a plus ce téléchargement.", "TorLink no longer has this download."));
    }

    /// <summary>
    /// TorLink without a window, running and answering; null when it is, otherwise why not. The page's TorLink hands
    /// over first when nobody is at it (its queue saved, started again when the page shows).
    /// </summary>
    private async Task<string?> StartHeadlessAsync(TorLinkInstallation? installation)
    {
        if (_torlinkHeadless.Client is not null) return null;
        if (installation is not { Headless: true }) return TorLinkRemote.Problem(installation is { HasRuntime: true }, installation is { Detected: false }, false, false, installation is { Outdated: false });
        if (TorLinkInUse()) return TorLinkRemote.Problem(true, true, false, true);
        if (_torlinkTerminal?.Running == true)
        {
            await _torlinkTerminal.StopAsync(idle: true);
            _torlinkHandedOff = true;
            if (TorLinkOverlay.Visibility == Visibility.Visible && !_serverScreen) SetTorLinkBlocker("remote");
        }
        if (await Task.Run(() => installation.RunningOutside(_torlinkHeadless.ProcessIds)) is not null)
        {
            _remoteElsewhereAt = DateTime.UtcNow;
            return TorLinkRemote.Problem(true, true, true, false);
        }
        installation = await TakePreparedTorLinkAsync(installation);
        // Never used here yet: Windows asks about Node.js as soon as it listens. Once TorLink has a queue, it has asked already.
        if (!File.Exists(_torlinkState.QueueFile) && !File.Exists(_torlinkState.HistoryFile)) _nodeAsksUntil = DateTime.UtcNow + TimeSpan.FromMinutes(10);
        PrepareTorLinkStart();
        if (!await _torlinkHeadless.StartAsync(installation, _torlinkLifetime.Token)) { await HeadlessStoppedAsync(); return _torlinkHeadless.Problem ?? L("TorLink n’a pas pu démarrer sur le PC serveur.", "TorLink couldn’t start on the server PC."); }
        _headlessIdleSince = null; UpdateTorLinkState();
        _ = RefreshTorLinkAsync(installation);
        return null;
    }

    /// <summary>
    /// While TorLink runs without a window: the downloads Mira is done with stop being shared (what PrepareStart does
    /// while TorLink is closed; one still downloading waits until it is finished), and it stops once nothing has downloaded nor been shared for a while.
    /// </summary>
    private async Task TidyHeadlessAsync()
    {
        if (_torlinkHeadless.Client is not { } serve)
        {
            // Ended on its own (an error): its port and token go with it.
            if (_torlinkHeadless.Ended) { await _torlinkHeadless.StopAsync(); await HeadlessStoppedAsync(); }
            return;
        }
        var ct = _torlinkLifetime.Token;
        try
        {
            if (_torlink?.Importer is { } importer && importer.SeedsToStop(_settings.TorLinkKeepShared) is { Count: > 0 } done)
            {
                var (stop, settled) = TorLinkRemote.Sharing(await serve.DownloadsAsync(ct), done);
                foreach (var id in stop) if (await serve.ControlAsync(id, "stop-seed", ct)) settled.Add(id);
                importer.MarkSeedPaused(settled);
            }
            // A download paused while qBittorrent takes it for someone watching: TorLink stays to take it back, or delete it.
            var working = TorLinkRemote.Working(await serve.DownloadsAsync(ct)) || _remoteRequestOutcomes.Count > 0 || _liveAgent?.Handing == true;
            if (working) _headlessIdleSince = null;
            else if (_headlessIdleSince is null) _headlessIdleSince = DateTime.UtcNow;
            else if (DateTime.UtcNow - _headlessIdleSince >= TorLinkRemote.IdleStop) { await _torlinkHeadless.StopAsync(); await HeadlessStoppedAsync(); }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested) { }
    }

    /// <summary>Downloading for another device: this PC stays awake (only idle sleep is held off).</summary>
    private bool HeadlessDownloading() => _torlinkHeadless.Running && _headlessIdleSince is null;

    /// <summary>Before the page's TorLink starts: TorLink without a window hands its queue back.</summary>
    private async Task TakeBackFromHeadlessAsync()
    {
        _torlinkHandedOff = false;
        if (!_torlinkHeadless.Running && !_torlinkHeadless.Ended) return;
        await _torlinkHeadless.StopAsync();
        _headlessIdleSince = null;
        UpdateTorLinkState();
    }

    /// <summary>
    /// TorLink without a window stopped (nothing left to do, or an error): the page's TorLink, which handed its queue over,
    /// opens again where it was shown; otherwise at the next visit of the page, as usual.
    /// </summary>
    private async Task HeadlessStoppedAsync()
    {
        _headlessIdleSince = null;
        var handedOff = _torlinkHandedOff; _torlinkHandedOff = false;
        if (_closing) return;
        if (handedOff && TorLinkOverlay.Visibility == Visibility.Visible && !_serverScreen && TorLinkActive()) await StartTorLinkAsync(restart: true);
        else { if (_torlinkBlocker == "remote") _torlinkBlocker = null; UpdateTorLinkState(); }
    }

    private void DescribeTorLinkRemote()
    {
        var elsewhere = _client is not null && !_demo && _awakeServer is { Local: false } known && known.Server == _client.Connection.Server;
        TorLinkRemoteStatus.Text = _settings.TorLinkRemote || elsewhere ? _remoteState : "";
        TorLinkRemoteStatus.Visibility = TorLinkRemoteStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        TorLinkRemoteOpenButton.Visibility = elsewhere ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>From a PC that is not the server: the Downloads page, which sends to it.</summary>
    private async void TorLinkRemoteOpen_Click(object sender, RoutedEventArgs e) => await ShowTorLinkAsync();

    private static TimeSpan UserIdle()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time)) : TimeSpan.Zero;
    }
    [StructLayout(LayoutKind.Sequential)] private struct LastInputInfo { public uint Size; public uint Time; }
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetLastInputInfo(ref LastInputInfo info);
}
