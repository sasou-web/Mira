using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.TorLink;

namespace Mira.Desktop;

/// <summary>
/// This PC kept awake while another device plays from the Jellyfin on it (<see cref="ServerSleep.KeepAwake"/>), or while
/// it downloads, as long as Mira runs, even minimized: read every minute from Jellyfin's sessions and from qBittorrent.
/// Only idle sleep is held off: closing the lid, or sleep asked for, still sleeps.
/// </summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _awakeTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private bool _keptAwake, _readingPlayback;
    /// <summary>qBittorrent had something to do at the last look it answered.</summary>
    private bool _qbWorking;
    /// <summary>The server last judged, and whether it runs on this PC.</summary>
    private (string Server, bool Local)? _awakeServer;

    private void StartKeepingAwake()
    {
        _awakeTimer.Tick += async (_, _) => await ReadRemotePlaybackAsync();
        _awakeTimer.Start();
    }

    private async Task ReadRemotePlaybackAsync()
    {
        if (_readingPlayback) return;
        _readingPlayback = true;
        var awake = false;
        try
        {
            if (!_demo && OwnClient is { } client)
            {
                var here = await JellyfinOnThisPcAsync(client);
                // Mira back by itself after a restart, while this PC holds the Jellyfin (MainWindow.SignIn.cs).
                KeepSignInStart(here);
                if (here) awake = ServerSleep.KeepAwake(await client.ViewersAsync());
            }
        }
        catch (Exception ex) when (IsExpected(ex)) { }
        try { await ReadQBittorrentWorkAsync(); }
        finally { _readingPlayback = false; }
        // Downloading keeps it awake too, for another device (« Télécharger sur le PC serveur ») or for this one, until the title is placed.
        KeepAwake(awake || HeadlessDownloading() || _qbWorking || _torlink?.Importer.Entries.Any(x => x.State == TorLinkImportState.Importing) == true);
    }

    /// <summary>
    /// What qBittorrent has to do (<see cref="QBittorrentDownloads.Working"/>): Windows only knew of TorLink's downloads and
    /// put the PC to sleep in the middle of a pasted link, a .torrent or a title being watched. Never started for this; one
    /// that doesn't answer in time (its drive busy) is taken as it was, one that quit has nothing to do.
    /// </summary>
    private async Task ReadQBittorrentWorkAsync()
    {
        if (_demo || _qbHost?.Client is not { } client) { _qbWorking = false; return; }
        try { _qbWorking = QBittorrentDownloads.Working(await client.TorrentsAsync(_torlinkLifetime.Token)); }
        catch (Exception ex) when (ex is HttpRequestException or QBittorrentException or OperationCanceledException) { }
    }

    /// <summary>Jellyfin on this PC (its address is this PC's), judged once per server.</summary>
    /// <summary>
    /// Jellyfin known to run on this PC (as <see cref="JellyfinOnThisPcAsync"/> last found it): its texts say « ce PC »,
    /// never « le PC serveur ».
    /// </summary>
    private bool JellyfinHere => !_demo && _client is { } client && _awakeServer is { Local: true } known && known.Server == client.Connection.Server;

    private async Task<bool> JellyfinOnThisPcAsync(JellyfinClient client)
    {
        if (_awakeServer is { } known && known.Server == client.Connection.Server) return known.Local;
        if (!Uri.TryCreate(client.Connection.Server, UriKind.Absolute, out var uri)) return false;
        var local = uri.IsLoopback || await Task.Run(() => LocalNetwork.IsThisPc(uri.Host));
        _awakeServer = (client.Connection.Server, local);
        return local;
    }

    /// <summary>
    /// From the interface's thread, which lives as long as Mira: Windows ties the request to the thread that made it,
    /// and drops it when Mira ends.
    /// </summary>
    private void KeepAwake(bool awake)
    {
        if (awake == _keptAwake) return;
        if (SetThreadExecutionState(awake ? EsContinuous | EsSystemRequired : EsContinuous) != 0) _keptAwake = awake;
    }

    private const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001;
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);
}
