using Mira.Core;

namespace Mira.Desktop;

public partial class MainWindow
{
    private Task RememberCurrentPlaybackAsync()
    {
        // The row on screen is already right: a cache that cannot be written only loses it for the next start.
        if (RecentSnapshot() is not { } snapshot || _demo || _store is not { } store) return Task.CompletedTask;
        // One after the other, in the order asked: the title stopped, then the next one, whose start may come before the
        // stop's write is done (StopPlaybackAsync's writes beside the next title, smoothness lot 7).
        var before = _remembering;
        return _remembering = Task.Run(async () => { await before.ContinueWith(_ => { }, TaskScheduler.Default); TryCache(() => store.RememberPlayback(snapshot)); });
    }
    private Task _remembering = Task.CompletedTask;
    /// <summary>The same, waited for <paramref name="limit"/> at most: Mira is closing with Windows (see SessionEnding).</summary>
    private void RememberCurrentPlaybackNow(TimeSpan limit)
    {
        if (RecentSnapshot() is { } snapshot && !_demo && _store is { } store) Task.Run(() => TryCache(() => store.RememberPlayback(snapshot))).Wait(limit);
    }
    /// <summary>The title playing, put first in the recent list and in « Continuer à regarder »; null when nothing plays.</summary>
    private MediaItem? RecentSnapshot()
    {
        // A « Watch now » isn't in Jellyfin yet: nothing to remember of it in the lists.
        if (_session.Item is not { } item || !_loaded || LivePlaying is not null) return null;
        // A later part of a title in several files, hidden from the library: its title in the lists.
        if (_parts is { } parts && parts.Holds(item.Id)) item = parts.Title;
        var at = DateTimeOffset.UtcNow; item.UserData.LastPlayedDate = at;
        var snapshot = item with { UserData = item.UserData with { } };
        _seasonThumbs.Apply([snapshot]);
        _catalog.Remember(snapshot);
        // The position of the last watched title is predictable on returning to the home row.
        SmoothResumeToStart();
        return snapshot;
    }
    private void SmoothResumeToStart()
    { Views.SmoothScroll.Cancel(ResumeScroll); ResumeScroll.ScrollToHorizontalOffset(0); }
    /// <summary>Season thumbnails already asked for, by season: one request per new season, not per refresh.</summary>
    private readonly SeasonThumbs _seasonThumbs = new();
    private async Task RefreshMiniResumeAsync()
    {
        var generation = _playGeneration;
        await RememberCurrentPlaybackAsync();
        if (!_closing && _miniPlayer && generation == _playGeneration) RenderLibrary();
    }
}
