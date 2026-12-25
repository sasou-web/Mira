using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// What Mira says, at the window's top (« La capsule », 2026-12-25), as Windows' check (MainWindow.NoticeCheck.cs there): in the
    /// middle, small, the longest one whole in the smallest window, never over « Offline », and still there until someone is.
    /// </summary>
    private static async Task NoticesAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check)
    {
        var (width, height) = (window.Width, window.Height); window.HideNotice();
        const string brief = "Link copied.", over = "“The Cartographer of Lost Tides” keeps downloading. It goes into your library.";
        const string length = "The subtitles of this episode could not be kept: Jellyfin has no room left on the disk of its library. Free some space there, then try again from the player's menu.";
        string At(Rect? box) => box is { } b ? $"{b.X:0.#}, {b.Y:0.#}, {b.Width:0.#} × {b.Height:0.#}" : "rien";
        bool Middle(Rect? box) => box is { } b && Math.Abs(b.Center.X - window.ClientSize.Width / 2) < 1 && b.Left >= 12 && b.Right <= window.ClientSize.Width - 12;
        async Task<Rect?> Say(Action notice) { window.HideNotice(); await Task.Delay(320); notice(); await Task.Delay(420); return window.NoticeBox; }
        try
        {
            window.Go("home"); await Until(() => window.Current is HomePage, 5);
            var small = await Say(() => window.Notice(brief, tone: NoticeTone.Done)); CaptureWindow(window, output, "27-notice");
            check(Middle(small) && small is { Height: 36, Y: NoticePlace.Top, Width: < 220 }, "avis : une petite capsule, en haut au milieu", At(small));
            var acts = await Say(() => window.Notice(over, "Stop and delete", () => { })); CaptureWindow(window, output, "27-notice-button");
            check(Middle(acts) && acts is { Y: NoticePlace.Top, Width: <= 640, Height: <= 60 }, "avis : avec un bouton, deux lignes au plus", At(acts));

            window.Width = 960; window.Height = 600; await Task.Delay(300);
            var large = await Say(() => window.Notice(length, tone: NoticeTone.Error)); CaptureWindow(window, output, "27-notice-error");
            check(Middle(large) && large is { Y: NoticePlace.Top, Width: <= 640, Height: < 90 }, "avis : une longue erreur entière dans la plus petite fenêtre", At(large));

            // « Offline » comes in the same strip: the long one goes under it, a short one stays beside it.
            mock.Unreachable = true; await window.RefreshPagesAsync(fromServer: true); await Until(() => window.OfflineBadgeBox is { Width: > 40 }, 5); await Task.Delay(400);
            var under = await Say(() => window.Notice(length, tone: NoticeTone.Error)); var badge = window.OfflineBadgeBox; CaptureWindow(window, output, "27-notice-offline");
            var beside = await Say(() => window.Notice(brief));
            check(Middle(under) && Middle(beside) && badge is { } b && under is { } u && beside is { } s && !u.Intersects(b) && !s.Intersects(b) && s.Y == NoticePlace.Top,
                "avis : jamais par-dessus « Hors connexion »", $"pastille {At(badge)}, long {At(under)}, court {At(beside)}");
            mock.Unreachable = false; await window.RetryForCheck(); await Until(() => window.OfflineBadgeBox is null, 5);

            // Nobody there: it stays, its time stopped; a key pressed, and it runs.
            window.HideNotice(); window.NoticesWait = true; window.Notice(brief); await Task.Delay(600); var waits = window.NoticeText == brief && !window.NoticeLeaving;
            Press(window, Avalonia.Input.Key.LeftShift); var runs = window.NoticeLeaving;
            check(waits && runs, "avis : il attend quelqu’un avant de compter son temps", $"attend {waits}, puis compte {runs}");
            window.HideNotice(); await Task.Delay(320);
            check(window.NoticeText is null && window.NoticeBox is null && !window.NoticeLeaving, "avis : fermé, il s’en va", window.NoticeText ?? "");
        }
        finally { mock.Unreachable = false; window.NoticesWait = false; window.HideNotice(); window.Width = width; window.Height = height; await Task.Delay(300); }
    }
}
