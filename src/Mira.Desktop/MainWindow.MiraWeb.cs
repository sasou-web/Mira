using Mira.Core;
using Mira.Core.Updates;

namespace Mira.Desktop;

/// <summary>
/// Mira web on Jellyfin follows this Mira: the guide installs it, and after Mira updates itself, the next start moves
/// Jellyfin's repository of Mira web forward to the new version, asks Jellyfin to install it at once, then offers to
/// restart Jellyfin once nobody watches; and whenever Jellyfin holds a newer extension than it serves, it is restarted
/// once nobody watches (<see cref="WatchMiraWebAsync"/>). Jellyfin is only ever pointed at a release that Mira checked
/// against its signed manifest.
/// </summary>
public partial class MainWindow
{
    /// <summary>The repository of Mira web for this Mira, checked on GitHub; an <see cref="UpdateException"/> says plainly why not.</summary>
    private static async Task<string> VerifiedMiraWebAsync()
    {
        var version = ReleaseFeed.ParseVersion(JellyfinClient.AppVersion) ?? throw new UpdateException(L("Cette copie de Mira n’a pas de numéro de version : l’extension Mira ne peut pas être vérifiée.", "This copy of Mira has no version number: Mira’s extension can’t be checked."));
        using var github = new UpdateClient(version, UpdateKeys.Trusted);
        return await MiraWebRelease.VerifyAsync(github, version);
    }

    /// <summary>
    /// At startup, where this Jellyfin has Mira's repository (from the guide, or added by hand) and this account manages
    /// its plugins: the repository moves forward to this version's checked one, never back, and nothing is installed or
    /// restarted (<see cref="JellyfinClient.KeepWebAppCurrentAsync"/>). Jellyfin's own update task installs the new
    /// version, under its own rules: a plugin uninstalled, disabled or kept from updating by the administrator stays so.
    /// Silent: not allowed or not published, it is tried again at the next start; Jellyfin not answering, a little later
    /// (<see cref="MiraWebRetry"/>); once done, not again for this
    /// version and this server. Then the new version brought the same day (<see cref="BringMiraWebNowAsync"/>).
    /// </summary>
    private async Task KeepMiraWebCurrentAsync()
    {
        if (_demo || OwnClient is not { } client || ReleaseFeed.ParseVersion(JellyfinClient.AppVersion) is not { } version) return;
        var done = $"{version.ToString(3)} {client.Connection.Server}";
        // Jellyfin not answering yet is tried again while this account stays signed in: on Jellyfin's PC, Mira starts
        // at sign-in before Jellyfin's service does (the Dell, 2026-11-26: Mira at 13:24, Jellyfin at 13:25), and that
        // PC's Mira rarely starts again, so Jellyfin kept 0.9.16 of the extension under Mira 0.9.17 for days.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (_settings.MiraWebUpdated != done)
                {
                    if (!await client.KeepWebAppCurrentAsync(version, VerifiedMiraWebAsync)) return;
                    _settings.MiraWebUpdated = done; _profile.SaveSettings(_settings);
                }
                if (_settings.MiraWebServed != done) await BringMiraWebNowAsync(client, version, done);
                return;
            }
            // Not published or not checked: the next start.
            catch (UpdateException) { return; }
            catch (Exception ex) when (IsExpected(ex)) { }
            await Task.Delay(MiraWebRetry(attempt));
            if (_closing || !ReferenceEquals(client, _client)) return;
        }
    }
    /// <summary>1, 2 and 5 minutes, then every quarter of an hour.</summary>
    internal static TimeSpan MiraWebRetry(int attempt) => TimeSpan.FromMinutes(attempt switch { 0 => 1, 1 => 2, 2 => 5, _ => 15 });

    /// <summary>
    /// The same day rather than after Jellyfin's next restart: where Jellyfin serves an older Mira web, its « Update
    /// Plugins » task is run now (it installs the new version beside the served one, which then waits for a restart),
    /// then Jellyfin is restarted by Mira itself once nobody watches anything on it, this PC included (a few seconds:
    /// <see cref="RestartForMiraWebAsync"/>, then <see cref="WatchMiraWebAsync"/> every five minutes), and Mira says so.
    /// Jellyfin's rules stand: a plugin disabled or kept from updating gets nothing.
    /// </summary>
    private async Task BringMiraWebNowAsync(JellyfinClient client, Version version, string done)
    {
        if (await client.WebAppVersionsAsync() is not { Serving: { } serving } versions) return;
        if (serving >= version) { Served(done); return; }
        var waiting = versions.Waiting;
        if (waiting is null || waiting < version)
        {
            if (!await client.UpdatePluginsNowAsync() || !ReferenceEquals(client, _client)) return;
            waiting = (await client.WebAppVersionsAsync())?.Waiting;
            if (waiting is null || waiting < version) return;
        }
        await RestartForMiraWebAsync(client);
    }

    /// <summary>
    /// Every five minutes while Mira runs, for whichever account is open: Mira's extension that Jellyfin installed but
    /// doesn't serve yet, whoever installed it (this Mira, another PC's, Jellyfin's own daily « Update Plugins » task),
    /// brought in by <see cref="RestartForMiraWebAsync"/>. Up to 0.9.18 this was only looked at as Mira started after
    /// updating itself, with the account of that start: on the Dell, 2026-12-01, the extension 0.9.18 waited from 13:50
    /// to 16:26 for a restart by hand, and a friend went without a season's subtitles meanwhile.
    /// </summary>
    private async Task WatchMiraWebAsync()
    {
        while (!_closing)
        {
            await Task.Delay(MiraWebWatch);
            if (_demo || _closing || OwnClient is not { } client) continue;
            try { await RestartForMiraWebAsync(client); }
            // Jellyfin not answering: the next look.
            catch (Exception ex) when (IsExpected(ex)) { }
        }
    }
    internal static readonly TimeSpan MiraWebWatch = TimeSpan.FromMinutes(5);
    private bool _miraWebRestarting;
    /// <summary>The version and server whose « Restart now » was offered (once each), and that message, withdrawn once it no longer holds.</summary>
    private string? _miraWebOffered, _miraWebOffer;

    /// <summary>
    /// Jellyfin restarted when it holds a newer Mira's extension than it serves and nobody watches anything on it, this
    /// PC included. While someone watches, the administrator is told once, with « Restart now », and Mira looks again
    /// five minutes later. Silent when nothing waits, or when this account may not read the plugins.
    /// </summary>
    private async Task RestartForMiraWebAsync(JellyfinClient client)
    {
        if (_miraWebRestarting) return;
        var awaiting = await client.WebAppAwaitingRestartAsync();
        if (!ReferenceEquals(client, OwnClient)) return;
        if (awaiting is not { } waits)
        {
            // Restarted meanwhile (its dashboard, another PC's Mira): « Restart now » no longer holds.
            if (_miraWebOffer is { } stale) { WithdrawNotice(stale); _miraWebOffer = null; }
            return;
        }
        if (waits.Viewers.Count == 0) { await RestartJellyfinForMiraWebAsync(client, waits.Waiting, asked: false); return; }
        var offered = $"{waits.Waiting.ToString(3)} {client.Connection.Server}";
        if (_miraWebOffered == offered) return;
        _miraWebOffered = offered; _miraWebOffer = MiraWeb.RestartWaits(waits.Waiting, waits.Viewers);
        SetReminder(_miraWebOffer, MiraWeb.RestartNow, () => _ = RestartJellyfinForMiraWebAsync(client, waits.Waiting, asked: true));
    }

    /// <summary>
    /// Jellyfin restarted for Mira's extension <paramref name="waiting"/>, then waited for until it serves it. By Mira
    /// alone (<paramref name="asked"/> false): not if someone started watching since, and silent when refused (looked at
    /// again later); by the administrator's « Restart now »: whoever watches, and a failure said.
    /// </summary>
    private async Task RestartJellyfinForMiraWebAsync(JellyfinClient client, Version waiting, bool asked)
    {
        if (_miraWebRestarting) return;
        _miraWebRestarting = true;
        try
        {
            Version? serving; var said = false;
            try
            {
                if (!asked && (await client.ViewersAsync()).Count > 0) return;
                if (_miraWebOffer is { } offer) { WithdrawNotice(offer); _miraWebOffer = null; }
                SetNotice(MiraWeb.Restarting(asked), null, null, sticky: true); said = true;
                serving = await client.RestartToLoadWebAppAsync(waiting);
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                if (asked) SetError(Friendly(ex)); else if (said) WithdrawNotice(MiraWeb.Restarting(asked));
                return;
            }
            if (ReferenceEquals(client, OwnClient)) SetNotice(MiraWeb.Restarted(serving));
        }
        finally { _miraWebRestarting = false; }
    }

    private void Served(string done) { _settings.MiraWebServed = done; _profile.SaveSettings(_settings); }
}
