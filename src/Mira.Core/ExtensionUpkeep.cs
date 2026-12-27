using Mira.Core.Updates;

namespace Mira.Core;

/// <summary>
/// Mira's extension on Jellyfin follows this Mira, on Windows and on Mac (<c>MainWindow.MiraWeb.cs</c>,
/// <c>MainWindow.Extension.cs</c>). Looked at each time an account opens, not only at Mira's start: a home that asks
/// « Who's watching? », a child's profile open first or a first sign-in have no administrator's account at that moment,
/// and up to 0.9.34 Jellyfin then kept the extension of the version before (a Mac never moved it at all).
/// </summary>
/// <param name="settings">Where <see cref="PlayerSettings.MiraWebUpdated"/> and <see cref="PlayerSettings.MiraWebServed"/> are kept.</param>
/// <param name="save">Writes those settings.</param>
/// <param name="verified">This Mira's release checked on GitHub (<see cref="MiraWebRelease"/>): the repository Jellyfin may use.</param>
public sealed class ExtensionUpkeep(PlayerSettings settings, Action save, Func<Task<string>> verified)
{
    /// <summary>Jellyfin or GitHub not answering yet: 1, 2 and 5 minutes, then every quarter of an hour.</summary>
    public static TimeSpan Retry(int attempt) => TimeSpan.FromMinutes(attempt switch { 0 => 1, 1 => 2, 2 => 5, _ => 15 });
    /// <summary>How long before each new try (the tests').</summary>
    public Func<int, TimeSpan> Wait { get; init; } = Retry;
    /// <summary>
    /// The versions and servers seen to the end since Mira started, whatever came of it: a plugin kept from updating
    /// doesn't have Jellyfin's update task run again at each profile chosen, nor two servers opened in turn.
    /// </summary>
    private readonly HashSet<string> _seen = [];

    /// <summary>
    /// Where Jellyfin has Mira's repository and this account manages its plugins: the repository moves forward to this
    /// version's checked one, never back (<see cref="JellyfinClient.KeepWebAppCurrentAsync"/>), then the new version is
    /// brought the same day (<see cref="BringAsync"/>). Silent, and once per version and server: any other account, a
    /// friend's Jellyfin included, changes nothing and leaves it to the administrator's. Not published or not signed, it
    /// is tried again at the next opening; Jellyfin or GitHub not answering, a little later (<see cref="Retry"/>): on Jellyfin's PC,
    /// Mira starts at sign-in before Jellyfin's service does (the Dell, 2026-11-26: Mira at 13:24, Jellyfin at 13:25), and
    /// that PC's Mira rarely starts again, so Jellyfin kept 0.9.16 of the extension under Mira 0.9.17 for days.
    /// </summary>
    /// <param name="restart">Jellyfin restarted once nobody watches, or its administrator told who does: the app's own way.</param>
    /// <param name="ct">Ends with the account: whatever comes after it is left alone.</param>
    public async Task FollowAsync(JellyfinClient client, Version version, Func<Task> restart, CancellationToken ct)
    {
        // The address signed in at, not the Tailscale one or the new one Jellyfin is reached at now: the same server.
        var key = $"{version.ToString(3)} {client.Connection.Account}";
        for (var attempt = 0; !_seen.Contains(key); attempt++)
        {
            try
            {
                if (settings.MiraWebUpdated != key)
                {
                    if (!await client.KeepWebAppCurrentAsync(version, verified, ct)) return;
                    settings.MiraWebUpdated = key; save();
                }
                if (settings.MiraWebServed != key && !await BringAsync(client, version, key, restart, ct)) return;
                _seen.Add(key);
                return;
            }
            catch (UpdateException ex) when (!ex.Passing) { return; }
            // GitHub out of reach (this PC signs in before its Internet is there), limiting requests or down: as Jellyfin's silence.
            catch (UpdateException) { }
            // Another account opened meanwhile, this one's client closed under it.
            catch (Exception ex) when (ct.IsCancellationRequested && ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (Exception ex) when (ExpectedErrors.Are(ex)) { }
            try { await Task.Delay(Wait(attempt), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>
    /// The same day rather than after Jellyfin's next restart: where Jellyfin serves an older extension, its « Update
    /// Plugins » task is run now (it installs the new version beside the served one, which then waits for a restart), then
    /// <paramref name="restart"/>. Jellyfin's rules stand: a plugin uninstalled, disabled or kept from updating gets nothing.
    /// False when this account may not read the plugins: the repository already moved by the administrator, whose account
    /// closed before the end, a child's profile opened next says nothing of the server.
    /// </summary>
    private async Task<bool> BringAsync(JellyfinClient client, Version version, string key, Func<Task> restart, CancellationToken ct)
    {
        if (await client.WebAppVersionsAsync(ct) is not { } versions) return false;
        if (versions.Serving is not { } serving) return true;
        if (serving >= version) { settings.MiraWebServed = key; save(); return true; }
        if (versions.Waiting is not { } waiting || waiting < version)
        {
            if (!await client.UpdatePluginsNowAsync(ct: ct)) return true;
            if ((await client.WebAppVersionsAsync(ct))?.Waiting is not { } installed || installed < version) return true;
        }
        ct.ThrowIfCancellationRequested();
        await restart();
        return true;
    }
}
