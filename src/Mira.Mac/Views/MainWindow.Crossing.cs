using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

/// <summary>
/// One page of the rail replaced by another, as on Windows (MainWindow.Crossing.cs there; values in <see cref="PageCrossing"/>):
/// the new page replaces the old one at once, opaque, and its rows below the top of the page rise into place; the top
/// does not move. The old page stays shown until Avalonia has laid the new one out (never a black frame meanwhile), then
/// goes as the new one shows with its rows lowered. Mock-up C faded the old page out over 90 ms: given up with Windows'
/// still (decision of 2026-12-10). « Reduce motion »: at once.
/// </summary>
public sealed partial class MainWindow
{
    private int _crossingTurn;
    private (Page Old, Page New)? _crossing;
    private readonly List<(Control Row, ITransform? Was, TranslateTransform Move, int Rank)> _crossingRows = [];
    /// <summary>A crossing's frames, counted (the self-check reads them).</summary>
    internal int CrossingFrames { get; private set; }

    /// <summary>The page shown can hand over to <paramref name="page"/> this way: both pages of the window, on screen, with motion.</summary>
    private bool CanCross(Page page) => !MacMotion.Reduced && Current is { IsVisible: true } shown && shown != page && shown is not SettingsPage && page is not SettingsPage
        && _host.IsVisible && !UnderPlayer && !Away && _host.Bounds.Width > 0;

    /// <summary>
    /// <paramref name="page"/> shown in place of the one before it (<see cref="Host"/> has made it current, <paramref name="old"/>
    /// kept shown under it): once laid out, the old page goes, the new one shows with its rows lowered, and they rise frame
    /// by frame.
    /// </summary>
    private void Cross(Page old, Page page)
    {
        EndCrossing();
        var turn = ++_crossingTurn;
        _crossing = (old, page);
        old.IsHitTestVisible = false;
        // A reveal left on the page (its transitions would smooth each frame's value): none while it comes. Transparent
        // until laid out: the old page shows meanwhile.
        page.Transitions = null; page.RenderTransform = null; page.Opacity = 0;
        CrossingFrames = 0;
        System.Diagnostics.Stopwatch? clock = null; var ms = 0.0; var then = 0.0;
        // Once Avalonia has laid the new page out (never forced in the click: Films' first layout doubled its time there,
        // measured under Linux): the old page goes, the new one shows, its rows lowered.
        Dispatcher.UIThread.Post(() =>
        {
            if (turn != _crossingTurn) return;
            page.Opacity = 1; PutAway(old); old.IsHitTestVisible = true;
            LowerRows(page);
            RequestAnimationFrame(Frame);
        }, DispatcherPriority.Loaded);
        void Frame(TimeSpan _)
        {
            if (turn != _crossingTurn) return;
            // A clock that moves at most a frame and a bit between two (PageCrossing.Advance): a long frame never eats the movement.
            if (clock is null) clock = System.Diagnostics.Stopwatch.StartNew();
            else { var now = clock.Elapsed.TotalMilliseconds; ms = PageCrossing.Advance(ms, now - then); then = now; }
            CrossingFrames++;
            foreach (var row in _crossingRows) row.Move.Y = PageCrossing.Lowered(row.Rank, ms);
            if (ms >= PageCrossing.Landed) { EndCrossing(); return; }
            RequestAnimationFrame(Frame);
        }
    }
    /// <summary>The crossing under way, if any, ended where it is: the old page put away, the new one opaque, its rows in place.</summary>
    private void EndCrossing()
    {
        ++_crossingTurn;
        foreach (var (row, was, _, _) in _crossingRows) row.RenderTransform = was;
        _crossingRows.Clear();
        if (_crossing is not var (old, page)) return;
        _crossing = null;
        page.Opacity = 1; old.IsHitTestVisible = true;
        if (old != Current) PutAway(old);
    }
    /// <summary>The old page hidden, then out of the window unless it may come back (as <see cref="Host"/> does).</summary>
    private void PutAway(Page old)
    {
        if (old == Current) return;
        old.IsVisible = false; old.IsHitTestVisible = true;
        if (old != _underSheet && old != _leaving && !_kept.ContainsValue(old) && !_history.Contains(old) && !_forward.Contains(old)) _host.Children.Remove(old);
    }
    /// <summary>The new page's rows that show, ranked from 1 from the first on screen, each lowered by its rank's distance.</summary>
    private void LowerRows(Page page)
    {
        var rank = 0; var height = page.Bounds.Height;
        foreach (var row in page.CrossingRows())
        {
            if (!row.IsVisible || row.TranslatePoint(new Point(0, 0), page) is not { } at) continue;
            if (at.Y + row.Bounds.Height <= 0 || row.Bounds.Height <= 0) continue;
            if (at.Y >= height) break;
            rank = Math.Min(rank + 1, PageCrossing.Rows);
            var move = new TranslateTransform(0, PageCrossing.Distance(rank));
            _crossingRows.Add((row, row.RenderTransform, move, rank));
            row.RenderTransform = move;
        }
    }
}
