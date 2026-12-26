using System.Net;
using System.Text.Json;

namespace Mira.Core.Family;

/// <summary>
/// A home whose Jellyfin the router gave another address, or that is reached through Tailscale for now: the same home.
/// The address kept with it on this device (<see cref="HomeMembership.Server"/>) follows the session that found Jellyfin
/// again (<see cref="ServerMove"/>), never to the Tailscale address used meanwhile (<see cref="Connection.Home"/>); and
/// « Who's watching? », silent at that address, looks for Jellyfin elsewhere as an open session does, by the same proof
/// (<see cref="ServerProof"/>), never another server. Windows and the Mac; the iPhone's session keeps the address it was
/// signed in at and finds its way by itself (Way).
/// </summary>
public static class HomeMove
{
    /// <summary>
    /// Whether a session is on the home's Jellyfin, wherever each of the two reaches it: by the server's id (another
    /// Jellyfin may have taken the address the home's had) or, when one of them does not say it, at the same address,
    /// signed in there before it moved or going back to it from Tailscale.
    /// </summary>
    public static bool SameJellyfin(HomeMembership home, Connection session) => session.ServerId is { Length: > 0 } && home.ServerId is { Length: > 0 }
        ? ServerMove.SameId(session.ServerId, home.ServerId)
        : HomeStart.SameServer(session.Server, home.Server) || HomeStart.SameServer(session.Home ?? "", home.Server) || HomeStart.SameServer(session.Origin ?? "", home.Server);

    /// <summary>Where to ask the home's Jellyfin first: its Tailscale address while the session goes through it, otherwise the home's own.</summary>
    public static string Address(HomeMembership home, Connection? session) =>
        !home.ThroughTailnet && session is { Home: not null } && SameJellyfin(home, session) ? session.Server : home.Server;

    /// <summary>
    /// The home at the address its Jellyfin has now, when the session kept on this device knows a newer one: a profile's
    /// session that followed it there, or an account of one's own signed in at the home's address before it moved. The same
    /// home otherwise, and always for one joined from a link (its address on the tailnet does not change).
    /// <paramref name="before"/>: the session as it was when it just moved, an account of one's own then going from the
    /// home's address whichever it first signed in at.
    /// </summary>
    public static HomeMembership Follow(HomeMembership home, Connection session, Connection? before = null)
    {
        var now = session.Home ?? session.Server;
        if (home.ThroughTailnet || !SameJellyfin(home, session) || HomeStart.SameServer(now, home.Server) || !AtHome(now)) return home;
        if (!HomeStart.IsProfileSession(session) && !HomeStart.SameServer(session.Origin ?? "", home.Server) && !HomeStart.SameServer(before?.Home ?? before?.Server ?? "", home.Server)) return home;
        return home with { Server = now, ServerId = home.ServerId ?? session.ServerId };
    }
    /// <summary>
    /// Where a router's change of address can lead (<see cref="ServerMove"/>): the home network, or this computer. An
    /// account known here from the home's address may sign in again at a public address or a Tailscale name
    /// (<see cref="KnownAccounts"/>): the home stays where it is.
    /// </summary>
    private static bool AtHome(string server) => ServerMove.HomeAddress(server) is not null || Uri.TryCreate(server, UriKind.Absolute, out var uri) && uri.IsLoopback;

    /// <summary>An address of Tailscale's network (100.64.0.0/10): one device's, never moved by a router.</summary>
    internal static bool OnTailscale(string server) => Uri.TryCreate(server, UriKind.Absolute, out var uri) && LocalNetwork.IsTailnet(uri.Host);

    /// <summary>
    /// A profile's session just opened, at the home's address or, for now, through Tailscale: its home address then kept
    /// to go back to, and to name its data on this device (as <see cref="ServerMove.Away"/> does for an open session).
    /// </summary>
    public static Connection Opened(HomeMembership home, Connection session)
    {
        session = session with { ServerId = session.ServerId ?? home.ServerId };
        return home.ThroughTailnet || HomeStart.SameServer(session.Server, home.Server) ? session : session with { Home = home.Server, Origin = home.Server };
    }

    /// <summary>A session kept on this device whose home address was the home's, at the address Jellyfin was found at; any other as it is.</summary>
    public static Connection Moved(HomeMembership home, Connection session, string address)
    {
        if (!SameJellyfin(home, session) || !HomeStart.SameServer(session.Home ?? session.Server, home.Server)) return session;
        address = JellyfinClient.NormalizeServer(address);
        return session with { Server = address, Home = null, Origin = session.Account == address ? null : session.Account };
    }

    /// <summary>
    /// Whether it is another Jellyfin that refused, the router having given it the address the home's had: its id says so.
    /// « No longer in the home » or « no home here » is then not the home's word, only its silence.
    /// </summary>
    public static async Task<bool> RefusedElsewhereAsync(HomeMembership home, HomeRefusedException refusal, JellyfinClient asked, CancellationToken ct = default)
    {
        if (refusal.Kind is not (HomeRefusal.OutOfHome or HomeRefusal.NoHome) || home.ServerId is not { Length: > 0 }) return false;
        try { return await asked.LearnServerIdAsync(ct).ConfigureAwait(false) is { } there && !ServerMove.SameId(there, home.ServerId); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Whether the home was turned off: its Jellyfin, asked where it just refused this device, says it has none. Only
    /// when it is the home's by its id: another Jellyfin at that address has no home either, and never makes this one forgotten.
    /// </summary>
    public static async Task<bool> TurnedOffAsync(HomeMembership home, JellyfinClient asked, CancellationToken ct = default)
    {
        try { return await asked.HomeOnAsync(ct).ConfigureAwait(false) == false && (home.ServerId is not { Length: > 0 } || ServerMove.SameId(await asked.LearnServerIdAsync(ct).ConfigureAwait(false), home.ServerId)); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// The home joined again (<paramref name="before"/>: as this device knew it), at Tailscale's address of its Jellyfin
    /// while away: it keeps its own, where it is found again at home.
    /// </summary>
    public static HomeMembership Rejoined(HomeMembership joined, HomeMembership? before) =>
        before is { ThroughTailnet: false } && !joined.ThroughTailnet && OnTailscale(joined.Server) && !OnTailscale(before.Server) && ServerMove.SameId(joined.ServerId, before.ServerId)
            ? joined with { Server = before.Server } : joined;

    /// <summary>Whether the home's Jellyfin may be looked for elsewhere: at an address of the home network, not joined from a link.</summary>
    public static bool Searchable(HomeMembership home) => !home.ThroughTailnet && ServerMove.HomeAddress(home.Server) is not null;

    /// <summary>Where the home's Jellyfin was found, and whether only through Tailscale: the home's own address then stays.</summary>
    public sealed record Found(string Address, bool ThroughTailnet);

    /// <summary>
    /// The home's Jellyfin, silent at <paramref name="asked"/>, looked for elsewhere as an open session's is
    /// (<see cref="ServerMove.FindAsync"/>, same parameters): the proof is that of an account opened on it from this device
    /// (<paramref name="known"/>, the first that has its key). Without one, the home network is not searched, only the
    /// person's own Tailscale devices. Null: not found, or not <see cref="Searchable"/>.
    /// </summary>
    public static async Task<Found?> FindAsync(HomeMembership home, string asked, IEnumerable<Connection?> known, HttpMessageHandler? handler = null,
        Func<CancellationToken, Task<IReadOnlyList<ServerSearch.Found>>>? search = null, IReadOnlyList<(IPAddress Address, int Prefix)>? own = null,
        IReadOnlyList<string>? tailnet = null, CancellationToken ct = default)
    {
        if (!Searchable(home)) return null;
        var here = known.OfType<Connection>().Where(x => SameJellyfin(home, x)).ToList();
        var witness = here.FirstOrDefault(x => x.ServerProof is { Length: > 0 } && ServerProof.PlainId(x.UserId) is not null);
        var sought = new Connection(home.Server, witness?.UserId ?? "", "", "", home.DeviceId)
        {
            ServerId = home.ServerId ?? here.Select(x => x.ServerId).FirstOrDefault(x => x is { Length: > 0 }), ServerProof = witness?.ServerProof,
        };
        if (!ServerMove.Searchable(sought)) return null;
        // Asked through Tailscale, now silent: back home, maybe.
        if (!HomeStart.SameServer(asked, home.Server) && await ServerMove.HomeAgainAsync(sought with { Server = asked, Home = home.Server }, handler, search, ct).ConfigureAwait(false) is { } back)
            return new(back.Server, false);
        return await ServerMove.FindAsync(sought, handler, search, own, tailnet, ct).ConfigureAwait(false) is { } found ? new(found.Server, found.Home is not null) : null;
    }
}
