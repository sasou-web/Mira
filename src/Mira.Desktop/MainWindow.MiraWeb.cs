using Mira.Core;
using Mira.Core.Updates;

namespace Mira.Desktop;

/// <summary>
/// Mira web on Jellyfin follows this Mira: the guide installs it, and after Mira updates itself, the next opening of an
/// administrator's account moves Jellyfin's repository of Mira web forward to the new version, asks Jellyfin to install
/// it at once, then restarts Jellyfin once nobody watches; and whenever Jellyfin holds a newer extension than it serves,
/// it is restarted once nobody watches (<see cref="WatchMiraWebAsync"/>). Jellyfin is only ever pointed at a release that
/// Mira checked against its signed manifest.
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

    private ExtensionUpkeep? _extensionUpkeep;
    /// <summary>
    /// Each time an account opens (at Mira's start, from « Who's watching? », the sign-in form): the extension moves to this
    /// version where this account manages Jellyfin's plugins, once per version and server (<see cref="ExtensionUpkeep"/>),
    /// then Jellyfin is restarted by Mira itself once nobody watches anything on it, this PC included (a few seconds:
    /// <see cref="RestartForMiraWebAsync"/>, then <see cref="WatchMiraWebAsync"/> every five minutes), and Mira says so.
    /// </summary>
    private Task KeepMiraWebCurrentAsync()
    {
        if (_demo || ValidationRun || IsCheckRun || OwnClient is not { } client || ReleaseFeed.ParseVersion(JellyfinClient.AppVersion) is not { } version) return Task.CompletedTask;
        _extensionUpkeep ??= new(_settings, () => _profile.SaveSettings(_settings), VerifiedMiraWebAsync);
        return _extensionUpkeep.FollowAsync(client, version, () => _closing ? Task.CompletedTask : RestartForMiraWebAsync(client), _connectionLifetime.Token);
    }

    /// <summary>The account closes (another profile, signed out): « Restart now » was its administrator's, and nobody waits for Jellyfin any more to say it is back.</summary>
    private void ForgetMiraWebNotices()
    {
        if (_miraWebOffer is { } offer) { WithdrawNotice(offer); _miraWebOffer = null; }
        foreach (var asked in new[] { false, true }) WithdrawNotice(MiraWeb.Restarting(asked));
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
            // Jellyfin not answering, or the account closed meanwhile and its client with it: the next look.
            catch (Exception ex) when (IsExpected(ex) || ex is ObjectDisposedException && !ReferenceEquals(client, OwnClient)) { }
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
            catch (Exception ex) when (IsExpected(ex) || ex is ObjectDisposedException && !ReferenceEquals(client, OwnClient))
            {
                // The account closed meanwhile, and its client with it: what was said left too (ForgetMiraWebNotices).
                if (!ReferenceEquals(client, OwnClient)) return;
                if (asked) SetError(Friendly(ex)); else if (said) WithdrawNotice(MiraWeb.Restarting(asked));
                return;
            }
            if (!ReferenceEquals(client, OwnClient)) return;
            // « Offline », from a page asked while Jellyfin restarted: gone before what it restarted for is said.
            if (_offlineSince is not null && !_playing)
            {
                await RefreshAsync(quiet: true);
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            }
            if (ReferenceEquals(client, OwnClient)) SetNotice(MiraWeb.Restarted(serving));
        }
        finally { _miraWebRestarting = false; }
    }
}
