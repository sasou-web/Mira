using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using Mira.Core;
using Mira.Desktop.Views;
using static Mira.Core.Lang;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// What Mira says, at the window's top (« La capsule », 2026-12-25; MainWindow.Notice.cs): in the middle, small, the longest one
    /// whole in the smallest window, never over « Offline » nor the window's buttons, pressed there rather than dragging the
    /// window, and still there until someone is.
    /// </summary>
    private async Task<string> CheckNoticesAsync(string output)
    {
        void Fail(string what) => throw new InvalidOperationException("Notice: " + what);
        const string brief = "Link copied.", over = "“The Cartographer of Lost Tides” keeps downloading. It goes into your library.";
        const string length = "The subtitles of this episode could not be kept: Jellyfin has no room left on the disk of its library. Free some space there, then try again from the player's menu.";
        var root = (FrameworkElement)Content;
        Rect Box(FrameworkElement of) => of.TransformToAncestor(root).TransformBounds(new Rect(of.RenderSize));
        async Task<Rect> SayAsync(Action notice, string? picture)
        {
            HideNotice(); await Task.Delay(320); notice(); await Task.Delay(420); UpdateLayout();
            if (!NoticeShown) Fail("not shown.");
            if (picture is not null) await CaptureAsync(output, picture);
            var box = Box(Notice);
            if (Math.Abs(box.X + box.Width / 2 - root.ActualWidth / 2) > 1 || box.Width > 641 || box.Right > root.ActualWidth - 3 * 46) Fail($"not in the middle, or too wide: {box} in {root.ActualWidth:0}.");
            // In the title bar's strip, a press belongs to it: it does not drag the window.
            var middle = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
            if (root.InputHitTest(middle) is not DependencyObject hit || !Notice.IsAncestorOf(hit) || !WindowChrome.GetIsHitTestVisibleInChrome((IInputElement)hit)) Fail("a press on it goes to the page or drags the window.");
            var unringed = Accessible.WithoutFocusRing(Notice, (Style)FindResource("KeyboardFocus"));
            if (unringed.Count > 0) Fail("no keyboard ring on " + Accessible.Describe(unringed[0]));
            return box;
        }
        try
        {
            Width = 1440; Height = 900; RenderDemo(); SmoothScroll.Jump(LibraryScroll); await _heroReady; UpdateLayout();
            var small = await SayAsync(() => SetDone(brief), "24c-notice");
            if (small.Y != NoticePlace.Top || Math.Abs(small.Height - 36) > .6 || small.Width > 220) Fail($"the short one: {small}.");
            var acts = await SayAsync(() => SetNotice(over, "Stop and delete", () => { }), "24c-notice-button");
            if (acts.Y != NoticePlace.Top || acts.Height > 60) Fail($"with a button: {acts}.");
            Width = 960; Height = 600; await Task.Delay(300);
            var large = await SayAsync(() => SetError(length), "24c-notice-error");
            if (large.Y != NoticePlace.Top || large.Height > 90) Fail($"the long one: {large}.");
            // « Offline » comes in the same strip: the long one goes under it, a short one stays beside it.
            HideNotice(); ShowOffline(true, L("○  Hors connexion · cache local", "○  Offline · local cache")); await Task.Delay(400);
            var under = await SayAsync(() => SetError(length), "24c-notice-offline"); var badge = Box(OfflineBadge);
            var beside = await SayAsync(() => SetNotice(brief), null);
            if (badge.Width < 40 || under.IntersectsWith(badge) || beside.IntersectsWith(badge) || beside.Y != NoticePlace.Top) Fail($"« Offline » {badge}, a long one {under}, a short one {beside}.");
            ShowOffline(false, ""); HideNotice(); await Task.Delay(320);
            // Nobody there: it stays, its time stopped; a key pressed, and it runs.
            _noticesWait = true; SetNotice(brief); await Task.Delay(600);
            if (!NoticeShown || _noticeTimer.IsEnabled) Fail("its time runs with nobody there.");
            Press(Key.LeftShift);
            if (!_noticeTimer.IsEnabled) Fail("its time does not run once a key is pressed.");
            HideNotice(); await Task.Delay(320);
            if (NoticeShown || Notice.Visibility == Visibility.Visible || _noticeTimer.IsEnabled) Fail("closed, it stays.");
            return $"24c: a notice in the middle of the window's top, {small.Width:0} × {small.Height:0} for a short one, {large.Width:0} × {large.Height:0} for the longest, under « Offline » ({badge.Bottom:0}) at {under.Y:0}";
        }
        finally { _noticesWait = false; if (_offlineShown) ShowOffline(false, ""); HideNotice(); Width = 1440; Height = 900; }
    }
}
