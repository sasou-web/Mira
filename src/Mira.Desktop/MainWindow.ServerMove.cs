using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.Tailscale;
using Mira.Desktop.Services;

namespace Mira.Desktop;

/// <summary>
/// Jellyfin silent at its address on the home network: looked for at another one, by its id (<see cref="ServerMove"/>),
/// before « Hors connexion » is said; found, the account moves there without asking for its password again, its cache,
/// artwork and copies kept. Away from home, through Tailscale (the app's or « Tailscale intégré »), as the iPhone does,
/// back to the home address as soon as it answers again (each change of network, and once at opening). The id of a
/// session signed in before Mira kept it is read once Jellyfin answers.
/// </summary>
public partial class MainWindow
{
    private DateTimeOffset _moveSearched = DateTimeOffset.MinValue;
    private bool _moveSearching;
    /// <summary>Searches in a row that found nothing (<see cref="ServerMove.After"/>); none once Jellyfin answers.</summary>
    private int _moveFruitless;

    /// <summary>
    /// True when Jellyfin was found at another address and this account opened there (what failed is then not said).
    /// Not while something plays (a title kept on this PC): looked for at the next refresh that fails instead.
    /// </summary>
    private async Task<bool> FindMovedServerAsync(JellyfinClient client)
    {
        if (_demo || InParty || _playing || _moveSearching || !ServerMove.Searchable(client.Connection) || DateTimeOffset.UtcNow - _moveSearched < ServerMove.After(_moveFruitless)) return false;
        _moveSearching = true; _moveSearched = DateTimeOffset.UtcNow;
        try
        {
            var lifetime = _connectionLifetime.Token;
            var tailnet = await TailnetDevicesAsync();
            var moved = await ServerMove.FindAsync(client.Connection, tailnet: tailnet, ct: lifetime);
            if (moved is null) _moveFruitless++;
            // Answered at its own address meanwhile (_offlineSince forgotten): it stays there.
            if (moved is null || _offlineSince is null || !ReferenceEquals(client, _client) || _playing || InParty) return false;
            await OpenMovedAsync(client.Connection, moved);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) when (IsExpected(ex)) { return false; }
        finally { _moveSearching = false; }
    }

    /// <summary>When the home address was last asked for; never, when something playing kept it from being asked.</summary>
    private DateTimeOffset _homeAsked = DateTimeOffset.MinValue;
    private static readonly TimeSpan HomeAskedEvery = TimeSpan.FromMinutes(5);
    /// <summary>
    /// Asked again while the account still goes through Tailscale: home again with a film open, or before Jellyfin
    /// answered there, it stayed on Tailscale until the network changed. Only from Home itself, nothing over it: the
    /// account opens afresh, and would close the page being read.
    /// </summary>
    private void ComeHomeWhenQuiet()
    {
        if (_client?.Connection.Home is null || DateTimeOffset.UtcNow - _homeAsked < HomeAskedEvery || OutOfSight) return;
        if (_catalog.View != "home" || !LibraryShell.IsVisible || LibraryScroll.VerticalOffset > 1) return;
        if (FullPages.Concat([CollectionOverlay, ConfirmOverlay, FamilyOverlay, GuideOverlay, IdentifyOverlay, InviteOverlay, LoginOverlay, PartyOverlay, SettingsOverlay, WatchNowOverlay, WelcomeOverlay, WhatsNewOverlay]).Any(x => x.IsVisible)) return;
        _ = ComeHomeAsync();
    }
    /// <summary>
    /// Through Tailscale for now: back at the home address once it answers (full quality). Each change of network, once as
    /// the account opens, then now and then from Home (<see cref="ComeHomeWhenQuiet"/>); never while something plays.
    /// </summary>
    private async Task ComeHomeAsync()
    {
        if (_playing) _homeAsked = DateTimeOffset.MinValue;
        if (_demo || InParty || _playing || _moveSearching || _client is not { Connection.Home: not null } client) return;
        _moveSearching = true; _homeAsked = DateTimeOffset.UtcNow;
        try
        {
            var back = await ServerMove.HomeAgainAsync(client.Connection, ct: _connectionLifetime.Token);
            if (back is null || !ReferenceEquals(client, _client) || _playing || InParty) return;
            await OpenMovedAsync(client.Connection, back);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex)) { }
        finally { _moveSearching = false; }
    }
    /// <summary>The account opened at the address found, kept for the next time; said when it is something the screen does not show.</summary>
    private async Task OpenMovedAsync(Connection before, Connection moved)
    {
        _moveFruitless = 0;
        _profile.SaveConnection(moved);
        // A profile of the home: the home is at that address too, for its hall and its other profiles.
        FollowHome(moved, before);
        await ActivateConnectionAsync(moved);
        // Through Tailscale: the quality may be lower. Back home: nothing to say, it simply works as before.
        if (moved.Home is not null && before.Home is null) AddNotice(ServerMove.SaidAway);
        else if (moved.Home is null && before.Home is null) AddNotice(ServerMove.Said(before.Server, moved.Server));
    }
    /// <summary>The devices of the tailnet that may run Jellyfin: the Tailscale app's when it is connected here, otherwise « Tailscale intégré »'s.</summary>
    private async Task<IReadOnlyList<string>> TailnetDevicesAsync()
    {
        try
        {
            var (app, devices) = await Task.Run(() => LocalNetwork.ThisPcOnTailnet() is null ? (false, (IReadOnlyList<string>)[]) : (true, ServerSearch.TailnetDevices(TailscaleCli.Status())));
            if (!app && _tailnet?.Node is { Helper: TailnetHelper.Running } node) devices = ServerSearch.NodeDevices(node.Status);
            return devices;
        }
        catch (Exception ex) when (IsExpected(ex) || ex is SocketException or NetworkInformationException) { return []; }
    }

    /// <summary>
    /// The network changed (another Wi-Fi, a cable, back home), as the Mac does: « Tailscale intégré » looks at it afresh,
    /// Jellyfin is asked again at once, and an account through Tailscale goes back to its home address when it answers. A
    /// burst of changes counts once, 2 s after the last.
    /// </summary>
    private readonly DispatcherTimer _networkSettled = new() { Interval = TimeSpan.FromSeconds(2) };
    private void WatchNetwork()
    {
        _networkSettled.Tick += (_, _) =>
        {
            _networkSettled.Stop();
            if (_closing) return;
            _ = RebindTailnetAsync();
            _moveSearched = DateTimeOffset.MinValue; _moveFruitless = 0;
            _ = AskOnNewNetworkAsync();
        };
        try { NetworkChange.NetworkAddressChanged += (_, _) => Dispatcher.BeginInvoke(() => { _networkSettled.Stop(); _networkSettled.Start(); }); }
        catch (PlatformNotSupportedException) { }
    }

    private readonly JellyfinSilence _silence = new();
    /// <summary>
    /// On another network: home again when the account goes through Tailscale; else the page asked again at once when
    /// Jellyfin was silent, or when it now leaves a ping without an answer: a laptop opened elsewhere showed its Home as if
    /// nothing had happened, and never went through Tailscale. Answered, nothing more is asked.
    /// </summary>
    private async Task AskOnNewNetworkAsync()
    {
        if (_client is not { } client || _demo || InParty) return;
        if (client.Connection.Home is not null) await ComeHomeAsync();
        if (!ReferenceEquals(client, _client)) return;
        // While something plays, the page waits for the way back to it: its time-out will count then.
        try { if (!NotAnswering && (!await _silence.NetworkChangedAsync(client.PingAsync, _connectionLifetime.Token) || _playing)) return; }
        // The account closed meanwhile.
        catch (Exception ex) when (IsExpected(ex) || ex is ObjectDisposedException) { return; }
        if (ReferenceEquals(client, _client)) await RefreshAsync(quiet: true);
    }

    /// <summary>The failures to reach Jellyfin so far, the one whose words are on screen, and those words.</summary>
    private int _unansweredTurn, _unansweredSaidTurn;
    private string? _unansweredSaid;
    /// <summary>
    /// A refresh found Jellyfin silent: at another address, it opens there; otherwise said once, as it stops answering,
    /// and again only when Tailscale now says why in other words (its PC seen off after a time-out said first). An older
    /// failure, slower to look for Jellyfin elsewhere, says nothing over a later one's words, nor once Jellyfin answered.
    /// </summary>
    private async Task UnansweredAsync(JellyfinClient client, Exception error, bool wasOffline)
    {
        var turn = ++_unansweredTurn;
        if (await FindMovedServerAsync(client) || _offlineSince is null || !ReferenceEquals(client, _client) || turn < _unansweredSaidTurn) return;
        if (wasOffline && (FriendSays(client.Connection, error) is not null || TailnetSays(client.Connection.Server, error) is not { } now || now.Text == _unansweredSaid)) return;
        _unansweredSaidTurn = turn;
        await SayUnansweredAsync(client, error, Friendly(error) + L(" Les informations déjà chargées restent disponibles.", " What’s already loaded stays available."));
        if (ReferenceEquals(client, _client)) _unansweredSaid = NoticeText.Text;
    }

    /// <summary>
    /// The server's id and this account's proof key (<see cref="ServerProof"/>), read once it answers and kept with the
    /// session (signed in before Mira kept them, or before the extension gave a key).
    /// </summary>
    private async Task LearnServerIdAsync(JellyfinClient client)
    {
        if (_demo || InParty || client.Connection is { ServerId.Length: > 0, ServerProof.Length: > 0 } || ServerMove.HomeAddress(client.Connection.Server) is null) return;
        try
        {
            if (await client.LearnServerIdAsync(_connectionLifetime.Token) is null || !ReferenceEquals(client, _client)) return;
            var key = await client.LearnServerProofAsync(_connectionLifetime.Token);
            if (!ReferenceEquals(client, _client)) return;
            // Only over the same session: another account signed in meanwhile keeps its own.
            if (_profile.LoadConnection() is { } saved && saved.Server == client.Connection.Server && saved.UserId == client.Connection.UserId && saved.Token == client.Connection.Token)
                _profile.SaveConnection(saved with { ServerId = client.Connection.ServerId, ServerProof = key ?? saved.ServerProof });
        }
        catch (Exception ex) when (IsExpected(ex) || ex is OperationCanceledException) { }
    }

    /// <summary>
    /// Renamed on Jellyfin since it signed in here: its new name in the rail and in Réglages, and kept with the session.
    /// « Watch together » looks for this account by its name among the group's, and never found itself under the old one.
    /// </summary>
    private async Task LearnNameAsync(JellyfinClient client)
    {
        if (_demo || InParty) return;
        try
        {
            if (await client.RenamedAsync(_connectionLifetime.Token) is not { } name || !ReferenceEquals(client, _client)) return;
            if (_profile.LoadConnection() is { } saved && saved.Server == client.Connection.Server && saved.UserId == client.Connection.UserId && saved.Token == client.Connection.Token)
                _profile.SaveConnection(saved with { UserName = name });
            AccountLine.Title = name; AvatarLetter.Text = PhotoLetter.Text = name[..1].ToUpperInvariant();
            if (SettingsOverlay.Visibility == System.Windows.Visibility.Visible) ShowAccount();
        }
        catch (Exception ex) when (IsExpected(ex) || ex is OperationCanceledException) { }
    }
}
