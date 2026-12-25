using System.Text.Json;
using Mira.Core.Family;

namespace Mira.Core;

/// <summary>
/// The accounts this computer had open before the one it has now, without their tokens or names: for each, the address
/// that names its data here (<see cref="Connection.Account"/>), its home address while it went through Tailscale, and
/// its proof key (<see cref="ServerProof"/>). An account signed in again on the same Jellyfin, at whatever address, goes
/// on with them (<see cref="Continue"/>): its titles kept on this computer, its progress not sent yet and its recent
/// searches would otherwise stay on the disk under the address of before, never shown again. Kept beside the session by
/// each app (accounts.protected on Windows, accounts.json on the Mac); an older Mira never reads it.
/// </summary>
public static class KnownAccounts
{
    /// <summary>The most accounts remembered, the latest first.</summary>
    public const int Most = 32;

    /// <summary>
    /// The same account on the same Jellyfin: the user, and the server by its id, the same at every address; by its
    /// address when one of the two does not say its id.
    /// </summary>
    public static bool Same(Connection a, Connection b) => a.UserId.Length > 0 && a.UserId == b.UserId
        && (a.ServerId is { Length: > 0 } && b.ServerId is { Length: > 0 } ? ServerMove.SameId(a.ServerId, b.ServerId) : HomeStart.SameServer(a.Server, b.Server));

    /// <summary>
    /// The session just opened, going on with what the last one of the same account left (the first of
    /// <paramref name="before"/> that is this account on this Jellyfin): the address that names its data, the server's
    /// proof key, and its home address when Jellyfin is reached through Tailscale again. Another account or another
    /// server: nothing taken. At an address of the home network the key is learned again as soon as Jellyfin answers
    /// (LearnServerIdAsync of each app, only without one): the one of before, kept, would stay for good once the
    /// extension was installed anew, and Jellyfin never be found again.
    /// </summary>
    public static Connection Continue(Connection opened, IEnumerable<Connection?> before)
    {
        if (before.FirstOrDefault(x => x is not null && Same(x, opened)) is not { } last) return opened;
        return opened with
        {
            ServerId = opened.ServerId ?? last.ServerId,
            ServerProof = opened.ServerProof ?? (ServerMove.HomeAddress(opened.Server) is null ? last.ServerProof : null),
            Origin = last.Account == opened.Server ? null : last.Account,
            Home = opened.Home ?? (last.Home is { } home && !HomeStart.SameServer(home, opened.Server) && ThroughTailscale(opened, last) ? home : null),
        };
    }
    /// <summary>At the address the last session went away through, or at another one of Tailscale's; anywhere else is where the person signs in now.</summary>
    private static bool ThroughTailscale(Connection opened, Connection last) => HomeStart.SameServer(opened.Server, last.Server) || HomeMove.OnTailscale(opened.Server);

    /// <summary><paramref name="left"/> no longer open on this computer: first of <paramref name="known"/>, without its token.</summary>
    public static IReadOnlyList<Connection> With(IReadOnlyList<Connection> known, Connection left) =>
        left.UserId.Length == 0 ? known : [.. known.Where(x => !Same(x, left)).Prepend(Kept(left)).Take(Most)];
    /// <summary>Its data erased from this computer: nothing of it remembered either.</summary>
    public static IReadOnlyList<Connection> Without(IReadOnlyList<Connection> known, Connection erased) => [.. known.Where(x => !Same(x, erased))];
    /// <summary>
    /// The profiles of a home whose Jellyfin just left the address of <paramref name="home"/>: opened until now at that
    /// address, it names their data here. One already known keeps its own.
    /// </summary>
    public static IReadOnlyList<Connection> With(IReadOnlyList<Connection> known, HomeMembership home) =>
        [.. known.Concat(home.Profiles.Select(x => new Connection(home.Server, x.Id, "", "", "") { ServerId = home.ServerId }).Where(x => !known.Any(k => Same(k, x)))).Take(Most)];
    /// <summary>As each app keeps them; one without its user or its server is left out.</summary>
    public static IReadOnlyList<Connection> Read(byte[] json) =>
        [.. (JsonSerializer.Deserialize<List<Connection?>>(json, Json.Options) ?? []).OfType<Connection>().Where(x => x is { UserId: not null, Server: not null })];
    public static byte[] Write(IReadOnlyList<Connection> known) => JsonSerializer.SerializeToUtf8Bytes(known, Json.Options);
    private static Connection Kept(Connection x) =>
        new(x.Server, x.UserId, "", "", "") { ServerId = x.ServerId, Origin = x.Origin, Home = x.Home, ServerProof = x.ServerProof };
}
