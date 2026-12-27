using Mira.Core;
using Mira.Core.Tailscale;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

// Jellyfin silent at its address on the home network, as on Windows (MainWindow.ServerMove.cs of Mira.Desktop): looked
// for at another one by its id (ServerMove) before « Hors connexion » is said; found, the account moves there without
// asking for its password again, its cache, artwork and copies kept. Away from home, through Tailscale (the app's or
// « Tailscale intégré »), back to the home address as soon as it answers (each change of network, and at opening). The
// id of a session signed in before Mira kept it is read once Jellyfin answers.
public sealed partial class MainWindow
{
    private DateTimeOffset _moveSearched = DateTimeOffset.MinValue;
    private bool _moveSearching;
    /// <summary>Searches in a row that found nothing (<see cref="ServerMove.After"/>); none once Jellyfin answers.</summary>
    private int _moveFruitless;
    /// <summary>For the self-check, whose Jellyfin is a stand-in: what the search finds, instead of asking the network.</summary>
    internal Func<Connection, Task<Connection?>>? MoveForCheck { get; set; }
    /// <summary>Jellyfin asked as the network changes (<see cref="JellyfinSilence"/>); the self-check gives it less time.</summary>
    internal JellyfinSilence Silence { get; set; } = new();
    /// <summary>The session whose server id was asked (once each).</summary>
    private Session? _idAsked;

    /// <summary>
    /// True when Jellyfin was found at another address and this account opened there (what failed is then not said).
    /// Not while something plays (a title kept on this Mac), nor during the checks (their Jellyfin is a stand-in).
    /// </summary>
    /// <param name="now">« Réessayer »: without the wait between two searches (<see cref="ServerMove.After"/>), never two at once.</param>
    private async Task<bool> FindMovedServerAsync(Session session, bool now = false)
    {
        // Already looked for by one of Mira's own tries: the end of that search awaited, before « toujours pas » is said.
        if (now && _moveSearching) { while (_moveSearching && ReferenceEquals(session, Session)) await Task.Delay(100); return !ReferenceEquals(session, Session); }
        if (InParty || Player is not null || MoveForCheck is null && (IsCheckRun || _handler is not null) || _moveSearching || !ServerMove.Searchable(session.Connection)
            || !now && DateTimeOffset.UtcNow - _moveSearched < ServerMove.After(_moveFruitless)) return false;
        _moveSearching = true; _moveSearched = DateTimeOffset.UtcNow;
        try
        {
            var moved = MoveForCheck is { } check ? await check(session.Connection)
                : await ServerMove.FindAsync(session.Connection, tailnet: await TailnetDevicesAsync(), ct: session.Lifetime);
            if (moved is null) _moveFruitless++;
            // Answered at its own address meanwhile (_offlineSince forgotten): it stays there.
            if (moved is null || _offlineSince is null || !ReferenceEquals(session, Session) || Player is not null || InParty) return false;
            await OpenMovedAsync(session.Connection, moved);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) when (Errors.Expected(ex)) { return false; }
        finally { _moveSearching = false; }
    }

    /// <summary>For the self-check: what answers at the home address, instead of asking the network.</summary>
    internal Func<Connection, Task<Connection?>>? HomeForCheck { get; set; }
    /// <summary>
    /// Through Tailscale for now: back at the home address once it answers (full quality). Never while something plays: asked
    /// again when it closes (<see cref="CloseOverlayPlayerAsync"/>), the way home done with a film open.
    /// </summary>
    internal async Task ComeHomeAsync()
    {
        if (InParty || Player is not null || HomeForCheck is null && (IsCheckRun || _handler is not null) || _moveSearching || Session is not { Connection.Home: not null } session) return;
        _moveSearching = true;
        try
        {
            var back = HomeForCheck is { } check ? await check(session.Connection) : await ServerMove.HomeAgainAsync(session.Connection, ct: session.Lifetime);
            if (back is null || !ReferenceEquals(session, Session) || Player is not null || InParty) return;
            await OpenMovedAsync(session.Connection, back);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        finally { _moveSearching = false; }
    }
    /// <summary>The account opened at the address found, kept for the next time; said when it is something the screen does not show.</summary>
    private async Task OpenMovedAsync(Connection before, Connection moved)
    {
        _moveFruitless = 0;
        await Task.Run(() => Profile.SaveConnection(moved));
        // A profile of the home: the home is at that address too, for its hall and its other profiles.
        await FollowHomeAsync(moved, before);
        await ActivateAsync(moved, _handler);
        // Through Tailscale: the quality may be lower. Back home: nothing to say, it simply works as before.
        if (moved.Home is not null && before.Home is null) AddNotice(ServerMove.SaidAway);
        else if (moved.Home is null && before.Home is null) AddNotice(ServerMove.Said(before.Server, moved.Server));
    }
    /// <summary>
    /// The network changed (BuiltInTailscale hears it): home again when it answers. Jellyfin still silent is asked again at
    /// once, then looked for elsewhere, rather than at Mira's next try; so is the page when Jellyfin now leaves a ping without
    /// an answer, as on Windows. Never while something plays.
    /// </summary>
    internal async Task NetworkChangedAsync()
    {
        _moveSearched = DateTimeOffset.MinValue; _moveFruitless = 0;
        if (Session is not { } session) return;
        if (session.Connection.Home is not null) await ComeHomeAsync();
        bool Same() => ReferenceEquals(session, Session) && Player is null && !InParty;
        if (!Same()) return;
        if (_offlineShown) await RetryJellyfinAsync(saysStill: false);
        else if (await Silence.NetworkChangedAsync(session.Client.PingAsync, session.Lifetime) && Same()) await RefreshPagesAsync(fromServer: true);
    }
    /// <summary>The devices of the tailnet that may run Jellyfin: the Tailscale app's when it is connected here, otherwise « Tailscale intégré »'s.</summary>
    private async Task<IReadOnlyList<string>> TailnetDevicesAsync()
    {
        try
        {
            var (app, devices) = await Task.Run(() => (LocalNetwork.ThisPcOnTailnet() is not null, ServerSearch.TailnetDevices(TailscaleCli.Status())));
            // The app's say, else the node's: another VPN's address may pass for the app's (LocalNetwork.TailnetIPv4), whose command line then says none.
            if ((!app || devices.Count == 0) && Tailnet.Current?.Node is { Helper: TailnetHelper.Running } node) devices = ServerSearch.NodeDevices(node.Status);
            return devices;
        }
        catch (Exception ex) when (Errors.Expected(ex) || ex is System.Net.Sockets.SocketException or System.Net.NetworkInformation.NetworkInformationException) { return []; }
    }

    /// <summary>
    /// The server's id and this account's proof key (<see cref="ServerProof"/>), read once it answers and kept with the
    /// session (signed in before Mira kept them, or before the extension gave a key).
    /// </summary>
    private async Task LearnServerIdAsync(Session session)
    {
        if (ReferenceEquals(_idAsked, session) || InParty || _handler is not null || ServerMove.HomeAddress(session.Connection.Server) is null) return;
        _idAsked = session;
        try
        {
            if (await session.Client.LearnServerIdAsync(session.Lifetime) is not { } id || !ReferenceEquals(session, Session)) return;
            var key = await session.Client.LearnServerProofAsync(session.Lifetime);
            if (!ReferenceEquals(session, Session)) return;
            await KeepWithSessionAsync(session.Connection, saved => saved with { ServerId = id, ServerProof = key ?? saved.ServerProof });
        }
        catch (Exception ex) when (Errors.Expected(ex) || ex is OperationCanceledException) { }
    }

    /// <summary>
    /// Renamed on Jellyfin since it signed in here, as on Windows: its new name on the rail and in Réglages, and kept with the
    /// session. « Watch together » looks for this account by its name among the group's, and never found itself under the old one.
    /// </summary>
    private async Task LearnNameAsync(Session session)
    {
        if (ReferenceEquals(_nameAsked, session) || InParty) return;
        _nameAsked = session;
        try
        {
            if (await session.Client.RenamedAsync(session.Lifetime) is not { } name || !ReferenceEquals(session, Session)) return;
            _avatar.Text = name[..1].ToUpperInvariant(); SyncChanged();
            await KeepWithSessionAsync(session.Connection, saved => saved with { UserName = name });
        }
        catch (Exception ex) when (Errors.Expected(ex) || ex is OperationCanceledException) { }
    }
    /// <summary>
    /// What was learned of the account, written with its saved session; only over the same one: another account signed in
    /// meanwhile keeps its own. One at a time: its server's key and its new name come at the same moment.
    /// </summary>
    private Task KeepWithSessionAsync(Connection open, Func<Connection, Connection> learned) => Task.Run(() =>
    {
        lock (_sessionFile)
            if (Profile.LoadConnection() is { } saved && saved.Server == open.Server && saved.UserId == open.UserId && saved.Token == open.Token) Profile.SaveConnection(learned(saved));
    });
    private readonly Lock _sessionFile = new();
    /// <summary>The session whose name was asked already: once per opening, as soon as Jellyfin answers.</summary>
    private Session? _nameAsked;
    /// <summary>For the self-check: the letter of the account on the rail.</summary>
    internal string? AccountLetterForCheck => _avatar.Text;
}
