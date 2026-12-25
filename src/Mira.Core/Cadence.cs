namespace Mira.Core;

/// <summary>How often Mira asks Jellyfin and tells it: no more often than a person could notice.</summary>
public static class Cadence
{
    /// <summary>
    /// The background refresh of the page on screen. Jellyfin's WebSocket says when the library changes; while it is
    /// down those changes are missed, so the page is refreshed every 45 s, otherwise only every 5 min, in case a
    /// notification was lost.
    /// </summary>
    public static readonly TimeSpan RefreshUnheard = TimeSpan.FromSeconds(45), RefreshListening = TimeSpan.FromMinutes(5);
    /// <summary>A timer tick a little early still counts.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(5);
    /// <param name="listening">Jellyfin's WebSocket is open.</param>
    /// <param name="lastRefresh">When the last refresh that reached Jellyfin started.</param>
    /// <param name="offline">Mira says « Offline »: the short pace, WebSocket open or not. Jellyfin, back from a restart, opens it
    /// before it answers the pages: « Offline » stayed up to 5 min 27 s on a page Jellyfin could serve (Dell, 2026-12-25).</param>
    public static bool RefreshDue(bool listening, DateTimeOffset lastRefresh, DateTimeOffset now, bool offline = false) =>
        now - lastRefresh >= (listening && !offline ? RefreshListening : RefreshUnheard) - Slack;
    /// <summary>
    /// Jellyfin answered that it is still starting (its 503): asked again this soon, <see cref="StartingTries"/> times at
    /// most (a minute), then at the pace of <see cref="RefreshDue"/>, for a Jellyfin that says it to this device for good.
    /// </summary>
    public static readonly TimeSpan StartingRetry = TimeSpan.FromSeconds(3);
    public const int StartingTries = 20;
    /// <summary>Progress told to Jellyfin while a video plays (as jellyfin-web does).</summary>
    public static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(10);
    /// <summary>
    /// Whether to report progress now: at once when playback pauses or resumes, or when asked (a seek, playback
    /// restarted, written as <see cref="DateTimeOffset.MinValue"/>); every <see cref="ProgressInterval"/> while it plays,
    /// never while it stays paused (the position does not move).
    /// </summary>
    public static bool ProgressDue(bool pauseChanged, bool paused, DateTimeOffset lastReport, DateTimeOffset now) =>
        pauseChanged || lastReport == DateTimeOffset.MinValue || !paused && now - lastReport >= ProgressInterval;
    /// <summary>
    /// Reports still waiting after <paramref name="failures"/> failed deliveries are tried again after 3 s, then less
    /// and less often, up to every 30 s; a new report, or Jellyfin answering again, tries them at once.
    /// </summary>
    public static TimeSpan RetryDelay(int failures) =>
        TimeSpan.FromSeconds(Math.Min(30, 3 * Math.Pow(2, Math.Clamp(failures - 1, 0, 10))));
}

/// <summary>The status line under the library: offline first, then what is waiting to be sent, then the last delivery.</summary>
public static class SyncStatus
{
    /// <param name="offlineSince">When a refresh last failed to reach Jellyfin; null once one has reached it again.</param>
    /// <returns>The text, and whether it is a warning.</returns>
    public static (string Text, bool Warning) Describe(int pending, string? error, DateTimeOffset? lastSynced, DateTimeOffset? offlineSince)
    {
        var waiting = pending > 0 ? L($"{pending} envoi{(pending > 1 ? "s" : "")} en attente", $"{pending} {(pending > 1 ? "updates" : "update")} waiting") : null;
        // A report delivered after the failure proves Jellyfin answers again.
        if (Offline(lastSynced, offlineSince)) return (L("○  Hors connexion · ", "○  Offline · ") + (waiting ?? L("cache local", "local cache")), true);
        if (waiting is not null) return ("◌  " + waiting + (error is not null ? " · " + error : ""), true);
        // A local storage failure matters even with nothing waiting: the next reports will not be kept.
        if (error is not null) return ("◌  " + error, true);
        return (lastSynced is { } t ? L($"●  Synchronisé à {t.ToLocalTime():HH:mm:ss}", "●  Synced at " + t.ToLocalTime().ToString("T", Culture)) : L("●  Connecté à Jellyfin", "●  Connected to Jellyfin"), false);
    }
    public static bool Offline(DateTimeOffset? lastSynced, DateTimeOffset? offlineSince) => offlineSince is { } since && !(lastSynced > since);
}
