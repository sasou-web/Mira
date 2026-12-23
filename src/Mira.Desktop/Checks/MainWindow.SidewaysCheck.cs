using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Two fingers sideways over a row of Home (MainWindow.Sideways.cs), with the message Windows sends: the row moves that
    /// way, eased, and comes back; the page does not move, and nothing moves away from a row.
    /// </summary>
    private async Task<List<string>> CheckSidewaysAsync()
    {
        void Require(bool value, string message) { if (!value) throw new InvalidOperationException("Two fingers sideways: " + message); }
        var width = Width; var view = _catalog.View;
        // Two titles of the demo are being watched: the row fits in the window. All of them for this check.
        var begun = (_demoItems ?? []).Where(x => x.UserData.PlaybackPositionTicks == 0).ToList();
        foreach (var title in begun) title.UserData.PlaybackPositionTicks = TimeSpan.FromMinutes(12).Ticks;
        Width = 960; _catalog.View = "home"; ResetFilters(); await RefreshAsync(); await SettleVisualAsync(); await Task.Delay(500); ClosePreview();
        var row = Rows(LibraryScroll).FirstOrDefault(x => x != LibraryScroll && x.IsVisible && x.ScrollableWidth > 60);
        Require(row is not null, $"no row of Home is wider than the window ({ActualWidth:0}; {ResumeCards.Children.Count} titles to continue, {ResumeScroll.ScrollableWidth:0} px hidden).");
        SmoothScroll.Jump(LibraryScroll, Math.Max(0, LibraryScroll.VerticalOffset + row!.TransformToVisual(LibraryScroll).Transform(new Point()).Y - 200)); await Task.Delay(300);
        row.ScrollToHorizontalOffset(0); await Task.Delay(50); var page = LibraryScroll.VerticalOffset;
        // A trackpad's own steps: many, small.
        for (var i = 0; i < 12; i++) { Send(row, 12); await Task.Delay(8); }
        var started = row.HorizontalOffset; await Task.Delay(600); var moved = row.HorizontalOffset;
        Require(moved > 30 && started < moved && LibraryScroll.VerticalOffset == page, $"the row went from {started:0} to {moved:0}, the page from {page:0} to {LibraryScroll.VerticalOffset:0}.");
        for (var i = 0; i < 20; i++) Send(row, -12);
        await Task.Delay(700); Require(row.HorizontalOffset < 1, $"the row did not come back: {row.HorizontalOffset:0}.");
        Send(row, -120); Send(TitleBar, 120); await Task.Delay(300);
        Require(row.HorizontalOffset < 1 && LibraryScroll.VerticalOffset == page, "something moved at the row's end or away from it.");
        foreach (var title in begun) title.UserData.PlaybackPositionTicks = 0;
        Width = width; _catalog.View = view; await RefreshAsync(); await SettleVisualAsync();
        return [$"PASS two fingers sideways move the row under them ({moved:0} px) and nothing else"];

        void Send(FrameworkElement over, int delta)
        {
            var at = over.PointToScreen(new Point(over.ActualWidth / 2, over.ActualHeight / 2));
            SendMessage(new WindowInteropHelper(this).Handle, WM_MOUSEHWHEEL, new IntPtr(delta << 16), new IntPtr((int)at.Y << 16 | (int)at.X & 0xFFFF));
        }
        static IEnumerable<ScrollViewer> Rows(DependencyObject from)
        {
            if (from is ScrollViewer viewer) yield return viewer;
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(from); i++)
                foreach (var under in Rows(System.Windows.Media.VisualTreeHelper.GetChild(from, i))) yield return under;
        }
    }
}
