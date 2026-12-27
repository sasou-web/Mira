using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Windows;
using Microsoft.Win32;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// Private trackers (C411 and the like) through qBittorrent: their torrents never reach TorLink's WebTorrent (qBittorrent
/// won't give a private torrent's metadata to a magnet link, and these trackers only allow known clients). On the PC of
/// Jellyfin, Mira installs qBittorrent when asked (its official installer, checked), runs it under a profile of its own
/// (<see cref="QBittorrentHost"/>), hands it pasted magnet links and .torrent files, shows its downloads beside TorLink's,
/// and places the finished ones in the library by hard link or copy (<see cref="ImportMode.Share"/>): qBittorrent goes on
/// sharing them, for the account's ratio.
/// </summary>
public partial class MainWindow
{
    private QBittorrentHost? _qbHost;
    private QBittorrentHost QbHost => _qbHost ??= new(_profile.DirectoryPath);
    private bool _qbInstalling;
    private DateTime _qbPlacedAt = DateTime.MinValue;
    /// <summary>Links being read or shown in this PC's window right now: never tidied away under it.</summary>
    private readonly HashSet<string> _linksRead = [];
    /// <summary>Downloads seen failing while their drive was unplugged: checked again and started once it is back.</summary>
    private readonly HashSet<string> _qbAwaitingDisk = [];
    /// <summary>What the downloads page last said of a qBittorrent that can't start: said once, not at every read of the list.</summary>
    private string? _qbSaid;
    /// <summary>How far the downloads that came whole are in being checked, look after look.</summary>
    private readonly PieceCheck _qbChecks = new();

    /// <summary>qBittorrent is installed on this PC (Mira's or the person's own).</summary>
    private static bool QBittorrentInstalled() => QBittorrentHost.Program() is not null;

    /// <summary>
    /// Mira has handed qBittorrent something already: its profile exists. Until then Mira never starts it, even when
    /// the person has qBittorrent for themselves.
    /// </summary>
    private bool QBittorrentUsed() => Directory.Exists(QbHost.ProfileDirectory);

    /// <summary>
    /// Where it downloads: chosen beside the library the first time, then kept (qBittorrent shares from there), until the
    /// library sits on another volume (a drive mounted in its folder): new downloads go beside it then, said once.
    /// </summary>
    private string QBittorrentFolder()
    {
        if (_torlink is { } torlink && QBittorrentHistory.FolderToUse(_settings.QBittorrentFolder, torlink.Libraries) is var folder
            && !string.Equals(folder, _settings.QBittorrentFolder, StringComparison.OrdinalIgnoreCase))
        {
            if (_settings.QBittorrentFolder.Length > 0)
                SetNotice(L($"qBittorrent télécharge maintenant dans « {folder} », sur le disque de ta bibliothèque. Ce qu’il partage déjà reste où il est.", $"qBittorrent now downloads to “{folder}”, on your library’s drive. What it already shares stays where it is."));
            _settings.QBittorrentFolder = folder;
            TrySaveSettings();
        }
        return _settings.QBittorrentFolder.Length > 0 ? _settings.QBittorrentFolder : QBittorrentHistory.DownloadFolder(new(null, null, null));
    }

    /// <summary>
    /// qBittorrent answering Mira, started when needed; null with why not. <paramref name="adding"/>: something new goes
    /// into its download folder, refused with the reason while that folder's drive is unplugged. <paramref name="now"/>
    /// false (the list read every few seconds): a start that just failed isn't tried again at once.
    /// </summary>
    private async Task<(QBittorrentClient? Client, string? Problem)> QBittorrentAsync(CancellationToken ct, bool adding = true, bool now = true)
    {
        if (_demo) return (null, L("Pas de qBittorrent dans la démo.", "No qBittorrent in the demo."));
        if (QbHost.Client is null)
        {
            if (!QBittorrentInstalled()) return (null, L("qBittorrent n’est pas installé sur le PC serveur : installe-le dans la page Téléchargements de Mira, sur ce PC.", "qBittorrent isn’t installed on the server PC: install it from Mira’s Downloads page, on that PC."));
            if (await QbHost.StartAsync(QBittorrentFolder(), ct, now) is { } problem) return (null, problem);
        }
        if (QbHost.Client is not { } client) return (null, L("qBittorrent ne répond pas à Mira.", "qBittorrent isn’t answering Mira."));
        await BindVpnAsync(client, ct);
        if (adding && QBittorrentFolder() is var folder && !await Task.Run(() => QBittorrentDownloads.Reachable(folder, make: true), ct))
            return (null, QBittorrentDownloads.FolderUnreachable(folder));
        return (client, null);
    }

    /// <summary>The downloads at the last look, and when the empty folders of those that went are removed (qBittorrent deletes their files a moment after they leave its list).</summary>
    private HashSet<string>? _qbHashes;
    private DateTime? _qbTidyAt;
    private async Task TidyFoldersAsync(IEnumerable<QBittorrentTorrent> torrents)
    {
        var hashes = torrents.Select(x => x.Hash).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_qbHashes is null || !_qbHashes.IsSubsetOf(hashes)) _qbTidyAt = DateTime.UtcNow.AddSeconds(20);
        _qbHashes = hashes;
        if (_qbTidyAt is not { } due || DateTime.UtcNow < due) return;
        _qbTidyAt = null;
        var folder = QBittorrentFolder();
        await Task.Run(() => QBittorrentDownloads.RemoveLeftFolders(folder, hashes));
    }

    private readonly TorrentEpisodes _qbEpisodes = new();
    /// <summary>Those that finished a moment ago, gone from the downloads and not placed yet: said with those being placed.</summary>
    private List<string> _qbFinished = [];

    /// <summary>
    /// Its downloads in Mira's category, in the words of the downloads page; the finished ones are placed in the library
    /// at most every 15 seconds. Empty when Mira never used it, or when it doesn't answer.
    /// </summary>
    private async Task<List<RelayDownload>> QBittorrentDownloadsAsync(CancellationToken ct)
    {
        if (_demo || !QBittorrentUsed() || !QBittorrentInstalled()) return [];
        var (client, problem) = await QBittorrentAsync(ct, adding: false, now: false);
        if (client is null)
        {
            // Nothing in its column says why it's empty: said once on the page (a port taken, a start refused…).
            if (problem is not null && problem != _qbSaid && _serverScreen && _serverLocal) SetNotice(problem);
            _qbSaid = problem; _qbFinished = [];
            return [];
        }
        _qbSaid = null;
        try
        {
            var torrents = await client.TorrentsAsync(ct);
            // A drive unplugged under a download (a USB disk): said so, and once it's back, checked again and started.
            var reachable = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in torrents.Where(x => QBittorrentDownloads.Status(x.State) == "failed").Select(x => x.SavePath).Distinct(StringComparer.OrdinalIgnoreCase))
                reachable[path] = await Task.Run(() => QBittorrentDownloads.Reachable(path), ct);
            foreach (var torrent in torrents)
            {
                switch (QBittorrentDownloads.AfterDisk(torrent, reachable.GetValueOrDefault(torrent.SavePath, true), _qbAwaitingDisk.Contains(torrent.Hash)))
                {
                    case "wait": _qbAwaitingDisk.Add(torrent.Hash); break;
                    case "recheck":
                        _qbAwaitingDisk.Remove(torrent.Hash);
                        try { await client.ControlAsync(torrent.Hash, "recheck", ct); await client.ControlAsync(torrent.Hash, "resume", ct); }
                        catch (HttpRequestException) { }
                        break;
                }
            }
            _qbAwaitingDisk.IntersectWith(torrents.Select(x => x.Hash));
            await TidyFoldersAsync(torrents);
            // A season whose one episode is there, its others still to come: qBittorrent says « finished », it isn't.
            bool Coming(QBittorrentTorrent torrent) => _liveAgent?.Unfinished(torrent.Hash) == true;
            // A public download stops sharing once finished; a private one when qBittorrent's own limit says (72 h).
            foreach (var done in torrents.Where(x => QBittorrentDownloads.StopsSharing(x) && !Coming(x)))
            {
                try { await client.ControlAsync(done.Hash, "pause", ct); }
                catch (HttpRequestException) { }
            }
            if (DateTime.UtcNow - _qbPlacedAt > TimeSpan.FromSeconds(15)) { _qbPlacedAt = DateTime.UtcNow; _ = PlaceQBittorrentAsync(client, torrents.Where(x => !Coming(x)).ToList()); await TidyLinksAsync(client, ct); }
            _qbFinished = QBittorrentDownloads.JustFinished(torrents.Where(x => !Coming(x)), DateTimeOffset.UtcNow);
            // A finished one is in the library: listed there (placed), not as a download.
            var downloads = torrents.Where(x => !QBittorrentDownloads.Finished(x) || Coming(x)).Select(x => QBittorrentDownloads.Download(x, !reachable.GetValueOrDefault(x.SavePath, true))).ToList();
            // What each episode of a season has, for the page of its series (ArrivingShows), then how far a check is.
            downloads = await _qbEpisodes.AddAsync(client, downloads, hash => _liveAgent?.Held(hash) ?? [], ct);
            return await _qbChecks.AddAsync(client, downloads, DateTimeOffset.UtcNow, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or QBittorrentException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            // Quit by the person, or restarted: started again at the next look.
            QbHost.Lost(); _qbFinished = [];
            return [];
        }
    }

    /// <summary>The finished downloads not placed yet, placed: hard link where the drive allows it, a copy otherwise.</summary>
    private async Task PlaceQBittorrentAsync(QBittorrentClient client, List<QBittorrentTorrent> torrents)
    {
        if (_torlink is not { Ready: true } torlink || !torrents.Any(QBittorrentDownloads.Finished)) return;
        var ct = _torlinkLifetime.Token;
        try
        {
            // Its journal held by another program: nothing is known of what was placed, so nothing is (B4-10).
            if (!await Task.Run(torlink.Importer.Readable, ct)) return;
            var history = await QBittorrentHistory.ReadAsync(torrents, client.FilesAsync, torlink.Importer, torlink.Libraries, ct);
            // A better version of a title, watched while it came: it finished here and not in TorLink, and takes its place all the same.
            await ReplaceDueAsync(history, ImportMode.Share);
            var fresh = history.ReadHistory()!.Select(x => x.Id).Where(x => torlink.Importer.Find(x) is null).ToList();
            if (await torlink.Importer.ProcessAsync(history, torlink.Libraries, ImportMode.Share, automatic: false, fresh, ct) == 0) return;
            RenderTorLinkImports();
            if (_client is { } jellyfin && !_demo) await torlink.NotifyAsync(jellyfin, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or QBittorrentException or IOException || ex is OperationCanceledException && !ct.IsCancellationRequested) { }
        catch (OperationCanceledException) { }
    }

    /// <summary>« Réessayer » on a download of qBittorrent: its line says how it went, a message why nothing could be tried.</summary>
    private async Task PlaceQBittorrentAgainAsync(TorLinkPlacement torlink, string id)
    {
        var ct = _torlinkLifetime.Token;
        try
        {
            var (client, problem) = await QBittorrentAsync(ct, adding: false);
            if (client is not null) problem = await torlink.PlaceAgainAsync(client, id, ct);
            // A better version of a title: at the next look at qBittorrent, now rather than in 15 seconds.
            _qbPlacedAt = default;
            RenderTorLinkImports();
            if (problem is not null) SetNotice(problem);
            else if (_client is { } jellyfin && !_demo) await torlink.NotifyAsync(jellyfin, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (QBittorrentException ex) { SetNotice(ex.Message); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { QbHost.Lost(); SetNotice(L("qBittorrent ne répond pas à Mira.", "qBittorrent isn’t answering Mira.")); }
        catch (IOException) { RenderTorLinkImports(); }
    }

    /// <summary>A magnet link or a .torrent into qBittorrent: null once it has it, otherwise why not.</summary>
    private async Task<string?> AddToQBittorrentAsync(string? magnet, byte[]? torrent)
    {
        var ct = _torlinkLifetime.Token;
        var (client, problem) = await QBittorrentAsync(ct);
        if (client is null) return problem ?? L("qBittorrent ne répond pas à Mira.", "qBittorrent isn’t answering Mira.");
        try
        {
            var hash = torrent is not null ? Bencode.ReadFile(torrent)?.InfoHash : RemoteDownloads.InfoHash(magnet);
            if (!await client.AddAsync(magnet, torrent, QBittorrentDownloads.FolderFor(QBittorrentFolder(), hash), ct))
            {
                // « Fails. »: it has it already, or it isn't a torrent.
                if (hash is null || await client.TorrentAsync(hash, ct) is not { } there) return L("qBittorrent a refusé ce téléchargement.", "qBittorrent refused this download.");
                return await TakeAsync(client, there, null, ct);
            }
            return null;
        }
        catch (QBittorrentException ex) { return ex.Message; }
        catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException && !ct.IsCancellationRequested) { QbHost.Lost(); return L("qBittorrent ne répond pas à Mira.", "qBittorrent isn’t answering Mira."); }
    }

    // ---- A pasted link, read before it is downloaded (« Coller un lien magnet ») -------------------------------

    /// <summary>
    /// What a link holds, read by qBittorrent: added under <see cref="MagnetLinks.LookCategory"/>, stopped as soon as its
    /// metadata comes (nothing of its files downloaded), then its files and where Mira will put them. Nobody sharing it for
    /// <see cref="MagnetLinks.Patience"/>: « silent », taken out again. Never shown among the downloads.
    /// </summary>
    private async Task<AgentLookOutcome> LookWithQBittorrentAsync(string id, string magnet, CancellationToken ct)
    {
        if (RemoteDownloads.InfoHash(magnet) is not { } hash) return new(id, "failed", null, null, null, MagnetLinks.NotMagnet);
        var (client, problem) = await QBittorrentAsync(ct);
        if (client is null) return new(id, "failed", null, null, null, problem ?? L("qBittorrent ne répond pas à Mira.", "qBittorrent isn’t answering Mira."));
        try
        {
            var existing = await client.TorrentAsync(hash, ct);
            if (existing is null && !await client.AddAsync(magnet, null, QBittorrentDownloads.FolderFor(QBittorrentFolder(), hash), ct, look: true) && await client.TorrentAsync(hash, ct) is null)
                return new(id, "failed", null, null, null, L("qBittorrent a refusé ce lien.", "qBittorrent refused this link."));
            var until = DateTime.UtcNow + MagnetLinks.Patience;
            while (true)
            {
                if (await client.ReadAsync(hash, ct) is { Count: > 0 } files)
                {
                    var name = RemoteDownloads.CleanName((await client.TorrentAsync(hash, ct))?.Name) ?? hash;
                    var place = _torlink is { } torlink ? MagnetLinks.Place(name, files, torlink.Libraries, MediaPlanner.KnownShows(torlink.Importer.Entries)) : null;
                    return new(id, "done", name, RemoteDownloads.LinkFiles(files), place, null);
                }
                if (DateTime.UtcNow > until)
                {
                    // Read for this window only: taken out (a download already there stays).
                    if (existing is null || existing.Category == MagnetLinks.LookCategory) await client.ControlAsync(hash, "delete", ct);
                    return new(id, "silent", null, null, null, null);
                }
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
        catch (QBittorrentException ex) { return new(id, "failed", null, null, null, ex.Message); }
        catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException && !ct.IsCancellationRequested) { QbHost.Lost(); return new(id, "failed", null, null, null, L("qBittorrent ne répond pas à Mira.", "qBittorrent isn’t answering Mira.")); }
    }

    /// <summary>
    /// A link read before, downloaded: only <paramref name="files"/> (null: all of it). Its reading is gone (15 min, or never
    /// read): read again first, the choice applied once its metadata comes. Under way or finished already, these files are
    /// added to the ones it had (<see cref="LiveAgent.WantAsync"/>). Null once qBittorrent has it, otherwise why not.
    /// </summary>
    private async Task<string?> DownloadLinkAsync(string magnet, IReadOnlyCollection<int>? files)
    {
        var ct = _torlinkLifetime.Token;
        if (RemoteDownloads.InfoHash(magnet) is not { } hash) return MagnetLinks.NotMagnet;
        var (client, problem) = await QBittorrentAsync(ct);
        if (client is null) return problem ?? L("qBittorrent ne répond pas à Mira.", "qBittorrent isn’t answering Mira.");
        try
        {
            var torrent = await client.TorrentAsync(hash, ct);
            if (torrent is not null) return await TakeAsync(client, torrent, files, ct);
            if (files is null) return await AddToQBittorrentAsync(magnet, null);
            var read = await LookWithQBittorrentAsync("", magnet, ct);
            if (read.State != "done") return read.Error ?? MagnetLinks.Silent;
            await client.ChooseAsync(hash, files, ct);
            return null;
        }
        catch (QBittorrentException ex) { return ex.Message; }
        catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException && !ct.IsCancellationRequested) { QbHost.Lost(); return L("qBittorrent ne répond pas à Mira.", "qBittorrent isn’t answering Mira."); }
    }

    /// <summary>
    /// A download qBittorrent has, these files of it wanted (null: all): its first choice when it was only read, more of it
    /// otherwise. One added in qBittorrent by hand is left alone, and said: Mira would never place it. Null once done, otherwise why not.
    /// </summary>
    private async Task<string?> TakeAsync(QBittorrentClient client, QBittorrentTorrent torrent, IReadOnlyCollection<int>? files, CancellationToken ct)
    {
        if (torrent.Category == MagnetLinks.LookCategory) await client.ChooseAsync(torrent.Hash, files, ct);
        else if (torrent.Category != QBittorrentSettings.Category) return L("qBittorrent a déjà ce téléchargement, ajouté sans Mira.", "qBittorrent already has this download, added without Mira.");
        else
        {
            if (_liveAgent is { } agent) await agent.WantAsync(client, torrent.Hash, files, ct);
            await SortAgainAsync(torrent.Hash);
        }
        return null;
    }

    /// <summary>A download qBittorrent has already, asked for again: what the library lost of it since is sorted again, at the next look rather than in 15 seconds.</summary>
    private async Task SortAgainAsync(string hash)
    {
        if (_torlink is not { } torlink) return;
        var libraries = torlink.Libraries;
        await Task.Run(() => torlink.Importer.AskedAgain(hash, libraries));
        _qbPlacedAt = default;
    }

    /// <summary>A link read and closed without downloading it: taken out of qBittorrent at once (otherwise after 15 minutes).</summary>
    private async Task ForgetLinkAsync(string hash)
    {
        if (_demo || QbHost.Client is not { } client) return;
        try
        {
            if (await client.TorrentAsync(hash, CancellationToken.None) is { Category: MagnetLinks.LookCategory }) await client.ControlAsync(hash, "delete", CancellationToken.None);
        }
        catch (Exception ex) when (ex is HttpRequestException or QBittorrentException or OperationCanceledException) { }
    }

    /// <summary>Links read more than 15 minutes ago and never downloaded: taken out of qBittorrent.</summary>
    private async Task TidyLinksAsync(QBittorrentClient client, CancellationToken ct)
    {
        foreach (var (hash, added) in await client.LooksAsync(ct))
            if (DateTimeOffset.UtcNow - added > MagnetLinks.Kept && !_linksRead.Contains(hash)) await client.ControlAsync(hash, "delete", ct);
    }

    /// <summary>
    /// A pause, a resume or a cancel (its files with it) of a download under way in qBittorrent: null when qBittorrent
    /// hasn't it under way (TorLink's, then), "" once done, otherwise why not.
    /// </summary>
    private async Task<string?> ControlQBittorrentAsync(string id, string action)
    {
        if (_demo || !QBittorrentUsed() || QbHost.Client is not { } client) return null;
        var ct = _torlinkLifetime.Token;
        try
        {
            if ((await client.TorrentsAsync(ct)).FirstOrDefault(x => x.Hash == id) is not { } torrent) return null;
            if (QBittorrentDownloads.Finished(torrent))
            {
                // Finished: « pause » stops its sharing, « delete » removes qBittorrent's copy (the library has its own link or
                // copy), never when that copy is in a library folder; nothing else.
                if (TorLinkRemote.Finished(action, torlink: false) is not { } done) return TorLinkRemote.FinishedRefused(inLibrary: false);
                if (done == "delete" && (_torlink is not { } torlink || TorLinkRemote.InLibrary(torrent.ContentPath ?? Path.Combine(torrent.SavePath, torrent.Name), torlink.Libraries)))
                    return TorLinkRemote.FinishedRefused(inLibrary: true);
                action = done;
            }
            await client.ControlAsync(id, action, ct);
            return "";
        }
        catch (QBittorrentException ex) { return ex.Message; }
        catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException && !ct.IsCancellationRequested) { QbHost.Lost(); return L("qBittorrent ne répond pas à Mira.", "qBittorrent isn’t answering Mira."); }
    }

    /// <summary>When qBittorrent's adapter was last chosen (<see cref="BindVpnAsync"/>): once a minute at most.</summary>
    private DateTime _qbVpnAt = DateTime.MinValue;
    /// <summary>The VPN qBittorrent waits for (off, or its adapter gone), null when it doesn't wait: said once on the page.</summary>
    private string? _qbVpnWaiting;

    /// <summary>
    /// qBittorrent through the VPN only, when this PC has one (<see cref="QBittorrentNetwork.Choose"/>): its adapter set
    /// in qBittorrent (« current_network_interface »), read again once a minute, so that a VPN turned on later is taken
    /// and one turned off makes qBittorrent wait instead of downloading in the clear. Said on the page when it waits,
    /// with « Download without the VPN ».
    /// </summary>
    private async Task BindVpnAsync(QBittorrentClient client, CancellationToken ct)
    {
        if (DateTime.UtcNow - _qbVpnAt < TimeSpan.FromMinutes(1)) return;
        _qbVpnAt = DateTime.UtcNow;
        try
        {
            var adapters = await Task.Run(() => NetworkInterface.GetAllNetworkInterfaces()
                .Select(x => new NetworkAdapter(x.Name, x.Description, x.OperationalStatus == OperationalStatus.Up)).ToList(), ct);
            var (bind, remember, waiting) = QBittorrentNetwork.Choose(adapters, _settings.QBittorrentVpn, _settings.QBittorrentVpnOff);
            if (remember != _settings.QBittorrentVpn) { _settings.QBittorrentVpn = remember; TrySaveSettings(); }
            // Not listed by qBittorrent (the VPN's adapter went with it): what qBittorrent has stays, which is that adapter.
            if (QBittorrentNetwork.Value(await client.NetworkInterfacesAsync(ct), bind) is { } value && await client.NetworkInterfaceAsync(ct) is { } current && current != value)
                await client.SetPreferencesAsync(new Dictionary<string, object> { ["current_network_interface"] = value, ["current_interface_address"] = "" }, ct);
            var was = _qbVpnWaiting;
            _qbVpnWaiting = waiting ? bind : null;
            if (_qbVpnWaiting is { } vpn && was is null && _serverScreen && _serverLocal)
                SetNotice(L($"qBittorrent attend {vpn} : il ne télécharge que par ton VPN. Rallume-le, ou télécharge sans lui.", $"qBittorrent is waiting for {vpn}: it only downloads through your VPN. Turn it back on, or download without it."),
                    L("Télécharger sans le VPN", "Download without the VPN"), () => SetQBittorrentVpn(off: true), sticky: false);
            if (was != _qbVpnWaiting) DescribeQBittorrent();
        }
        catch (Exception ex) when (ex is HttpRequestException or QBittorrentException or NetworkInformationException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            // Asked again at the next look.
            _qbVpnAt = DateTime.MinValue;
        }
    }

    /// <summary>« Download without the VPN », or back to the VPN only: chosen again at once.</summary>
    private void SetQBittorrentVpn(bool off)
    {
        _settings.QBittorrentVpnOff = off;
        TrySaveSettings();
        _qbVpnAt = DateTime.MinValue;
        _qbVpnWaiting = null;
        DescribeQBittorrent();
        if (QbHost.Client is { } client) _ = BindVpnAsync(client, _torlinkLifetime.Token);
    }

    private void QBittorrentVpn_Click(object sender, RoutedEventArgs e) => SetQBittorrentVpn(!_settings.QBittorrentVpnOff);

    /// <summary>What the magnet row says of qBittorrent, and whether its install button shows (on the PC of Jellyfin only).</summary>
    private void DescribeQBittorrent()
    {
        var installed = QBittorrentInstalled();
        QBittorrentInstallButton.Visibility = _serverLocal && !installed && !_qbInstalling ? Visibility.Visible : Visibility.Collapsed;
        QBittorrentLine.Text = !_serverLocal
            ? L("Un lien d’un tracker privé, ou un fichier .torrent : le qBittorrent du PC serveur le télécharge. Il arrête de le partager dès la fin, ou après 72 h pour un tracker privé.", "A link from a private tracker, or a .torrent file: the server PC’s qBittorrent downloads it. It stops sharing it once finished, or after 72 hours for a private tracker.")
            : _qbInstalling ? L("Installation de qBittorrent… Windows demande ton autorisation.", "Installing qBittorrent… Windows asks for your permission.")
            : installed ? L("qBittorrent le télécharge sur ce PC (trackers privés compris) et Mira le range dans ta bibliothèque. Le partage s’arrête dès la fin, ou après 72 h pour un tracker privé.", "qBittorrent downloads it on this PC (private trackers included) and Mira sorts it into your library. Sharing stops once it’s finished, or after 72 hours for a private tracker.")
            : L("Pour un tracker privé, il faut qBittorrent : ces trackers refusent TorLink. Mira installe la version officielle, vérifiée, et la pilote pour toi.", "A private tracker needs qBittorrent: these trackers refuse TorLink. Mira installs the official version, checked, and drives it for you.");
        // Through the VPN only: said beside, with the way out (or back).
        var vpn = _settings.QBittorrentVpn;
        if (_serverLocal && installed && vpn.Length > 0)
        {
            QBittorrentLine.Text += " " + (_settings.QBittorrentVpnOff ? L($"Il ne passe pas par {vpn} : tu as choisi de télécharger sans le VPN.", $"It doesn’t go through {vpn}: you chose to download without the VPN.")
                : _qbVpnWaiting is not null ? L($"Il attend {vpn} : il ne télécharge que par ton VPN.", $"It’s waiting for {vpn}: it only downloads through your VPN.")
                : L($"Il ne passe que par {vpn} : VPN coupé, il attend.", $"It only goes through {vpn}: with the VPN off, it waits."));
            QBittorrentVpnButton.Content = _settings.QBittorrentVpnOff ? L("Passer par le VPN", "Use the VPN") : L("Télécharger sans le VPN", "Download without the VPN");
            QBittorrentVpnButton.Visibility = Visibility.Visible;
        }
        else QBittorrentVpnButton.Visibility = Visibility.Collapsed;
    }

    private async void QBittorrentInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_qbInstalling) return;
        _qbInstalling = true; DescribeQBittorrent();
        try
        {
            var problem = await QbHost.InstallAsync(null, _torlinkLifetime.Token);
            SetNotice(problem ?? L("qBittorrent est installé : colle un lien ou ajoute un .torrent.", "qBittorrent is installed: paste a link or add a .torrent."));
        }
        catch (OperationCanceledException) { }
        finally { _qbInstalling = false; DescribeQBittorrent(); }
    }

    // ---- A .torrent file ------------------------------------------------------------------------------

    private async void ServerTorrent_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = L("Choisir un fichier .torrent", "Choose a .torrent file"), Filter = L("Fichiers torrent|*.torrent|Tous les fichiers|*.*", "Torrent files|*.torrent|All files|*.*") };
        if (dialog.ShowDialog(this) == true) await SendTorrentFileAsync(dialog.FileName);
    }

    private void ServerDownloads_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = TorrentDropped(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void ServerDownloads_Drop(object sender, DragEventArgs e)
    {
        if (TorrentDropped(e) is not { } path) return;
        e.Handled = true;
        await SendTorrentFileAsync(path);
    }

    private static string? TorrentDropped(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files && files[0].EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) ? files[0] : null;

    /// <summary>A .torrent, read and checked here, then into this PC's qBittorrent or sent to the server PC's.</summary>
    private async Task SendTorrentFileAsync(string path)
    {
        if (!_serverScreen) return;
        byte[] bytes;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > RemoteDownloads.MaxTorrent) { SetNotice(L("Ce fichier est trop gros pour un .torrent.", "This file is too big for a .torrent.")); return; }
            bytes = await File.ReadAllBytesAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { SetNotice(L("Mira n’a pas pu lire ce fichier.", "Mira couldn’t read this file.")); return; }
        if (Bencode.ReadFile(bytes) is not { } torrent) { SetNotice(L("Ce n’est pas un fichier .torrent.", "That’s not a .torrent file.")); return; }
        try
        {
            if (_serverLocal)
            {
                if (await AddToQBittorrentAsync(null, bytes) is { } refused) { SetNotice(refused); return; }
            }
            else if (_client is { } client) await client.TorLinkTorrentAsync(bytes, _connectionLifetime.Token);
            else return;
            if (_serverLocal) VisitRelaySoon();
            // Its row at the top of the right column says it.
            SmoothScroll.Jump(_serverSearchShown ? ServerQueueScroll : ServerRestScroll);
            await LoadServerDownloadsAsync();
        }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(ServerError(ex)); }
    }
}
