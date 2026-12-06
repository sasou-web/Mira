namespace Mira.Core;

/// <summary>
/// Jellyfin saying the library or a title's progress changed (its WebSocket: LibraryChanged, UserDataChanged) while
/// Mira's window is out of sight (by the clock, minimized, started at sign-in): the page is only marked stale, and
/// refreshed once when the window shows again (Windows, smoothness lot 5, 2026-12-06). Before, each message refreshed
/// the whole page nobody saw: every few seconds while the account watched on another device, which reports its progress.
/// What else the message starts (TorLink's titles, the new episodes) is not this rule's: it goes on as before.
/// </summary>
public sealed class HiddenRefresh
{
    /// <summary>Something changed while the window was out of sight, not refreshed yet.</summary>
    public bool Stale { get; private set; }
    /// <summary>Jellyfin said something changed: true to refresh the page now; out of sight, false, the page marked stale.</summary>
    public bool Changed(bool hidden)
    {
        Stale = hidden;
        return !hidden;
    }
    /// <summary>The window shows again: true, once, when something changed while it was out of sight.</summary>
    public bool Shown()
    {
        var due = Stale;
        Stale = false;
        return due;
    }
    /// <summary>Another account, or none: what the previous one missed is not this one's to refresh.</summary>
    public void Forget() => Stale = false;
}
