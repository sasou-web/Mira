using Mira.Core;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

/// <summary>
/// Mira's extension that Jellyfin installed but doesn't serve yet, as on Windows (MainWindow.MiraWeb.cs): every five
/// minutes while an account is open, an administrator's Mira restarts Jellyfin once nobody watches anything on it, this
/// Mac included; while someone does, it says so once, with « Restart now ». Whoever installed it (Mira, another
/// computer's Mira, Jellyfin's own daily « Update Plugins » task), Jellyfin loads it only once it restarts, and says so
/// only in its log (the Dell, 2026-12-01: 0.9.18 waited from 13:50 to 16:26).
/// </summary>
public partial class MainWindow
{
    /// <summary>How often Jellyfin is asked.</summary>
    public static TimeSpan ExtensionWatch { get; set; } = TimeSpan.FromMinutes(5);
    private bool _extensionRestarting;
    /// <summary>The version and server whose « Restart now » was offered (once each), and that message, withdrawn once it no longer holds.</summary>
    private string? _extensionOffered, _extensionOffer;

    private async Task WatchExtensionAsync(Session session)
    {
        while (ReferenceEquals(session, Session) && !session.Lifetime.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(ExtensionWatch, session.Lifetime);
                await RestartForExtensionAsync(session);
            }
            catch (OperationCanceledException) when (session.Lifetime.IsCancellationRequested) { return; }
            // Jellyfin not answering: the next look.
            catch (Exception ex) when (Errors.Expected(ex)) { }
        }
    }

    /// <summary>Jellyfin restarted when it holds a newer extension than it serves and nobody watches; otherwise said once. Silent when nothing waits, or for an account that may not read the plugins.</summary>
    private async Task RestartForExtensionAsync(Session session)
    {
        if (_extensionRestarting) return;
        var awaiting = await session.Client.WebAppAwaitingRestartAsync(session.Lifetime);
        if (!ReferenceEquals(session, Session)) return;
        if (awaiting is not { } waits)
        {
            // Restarted meanwhile (its dashboard, another computer's Mira): « Restart now » no longer holds.
            if (_extensionOffer is { } stale) { WithdrawNotice(stale); _extensionOffer = null; }
            return;
        }
        if (waits.Viewers.Count == 0) { await RestartJellyfinForExtensionAsync(session, waits.Waiting, asked: false); return; }
        var offered = $"{waits.Waiting.ToString(3)} {session.Connection.Server}";
        if (_extensionOffered == offered) return;
        _extensionOffered = offered; _extensionOffer = MiraWeb.RestartWaits(waits.Waiting, waits.Viewers);
        Notice(_extensionOffer, MiraWeb.RestartNow, () => _ = RestartJellyfinForExtensionAsync(session, waits.Waiting, asked: true));
    }

    /// <summary>
    /// Jellyfin restarted for the extension <paramref name="waiting"/>, then waited for until it serves it. By Mira alone
    /// (<paramref name="asked"/> false): not if someone started watching since, and silent when refused; by « Restart
    /// now »: whoever watches, and a failure said.
    /// </summary>
    private async Task RestartJellyfinForExtensionAsync(Session session, Version waiting, bool asked)
    {
        if (_extensionRestarting) return;
        _extensionRestarting = true;
        try
        {
            Version? serving; var said = false;
            try
            {
                if (!asked && (await session.Client.ViewersAsync(session.Lifetime)).Count > 0) return;
                if (_extensionOffer is { } offer) { WithdrawNotice(offer); _extensionOffer = null; }
                Notice(MiraWeb.Restarting(asked), sticky: true); said = true;
                serving = await session.Client.RestartToLoadWebAppAsync(waiting, ct: session.Lifetime);
            }
            catch (OperationCanceledException) when (session.Lifetime.IsCancellationRequested) { return; }
            catch (Exception ex) when (Errors.Expected(ex))
            {
                if (asked) Notice(Errors.Friendly(ex), tone: NoticeTone.Error); else if (said) WithdrawNotice(MiraWeb.Restarting(asked));
                return;
            }
            if (ReferenceEquals(session, Session)) Notice(MiraWeb.Restarted(serving));
        }
        finally { _extensionRestarting = false; }
    }
}
