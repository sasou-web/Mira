using System.Windows;
using System.Windows.Media;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// One page of the rail replaced by another (mock-up C « The frame stays », chosen by ogsas on 2026-12-10, then without
/// its still: values in <see cref="PageCrossing"/>). Before, the library was emptied and the new page came out of black
/// (opacity 0 over the window's #000): a black flash at each change, then the whole page rising as one block. Now the
/// new page replaces the old one at once, opaque, and its rows below the top of the page rise into place, three shared
/// movements for all of them; the top of the page (title, Films and Séries' tools, genres) does not move. The old page
/// kept as a still while the new one was drawn, faded over it, cost 25 to 40 ms on the interface's thread at each click
/// on the Dell (PrintWindow or the screen's pixels alike) and the first changed frame came 120 to 190 ms later, both
/// pages seen together for 1 to 3 frames: given up (decision of 2026-12-10). « Reduce motion »: the page changes at once.
/// Discover and Downloads, pages over the library, come and go the same way (2026-12-22): faded in from nothing, they
/// let the library's page under them, most often Home, show through their first frames.
/// </summary>
public partial class MainWindow
{
    /// <summary>Each crossing's turn: a newer one, or a page shown otherwise, stops the one under way.</summary>
    private int _crossingTurn;
    /// <summary>The rows moved, with the transform each had before (its local value, or <see cref="DependencyProperty.UnsetValue"/>).</summary>
    private readonly List<(FrameworkElement Row, object Was)> _crossingRows = [];

    /// <summary>The full, opaque pages over the library, from the lowest to the topmost (their order in MainWindow.xaml).</summary>
    private FrameworkElement[] FullPages => [TorLinkOverlay, ShelfOverlay, DiscoverOverlay, DetailOverlay];
    /// <summary>The full page that hides everything under it now, if any; one still coming in or already fading does not.</summary>
    private FrameworkElement? FullPageShown => FullPages.LastOrDefault(x => x.IsVisible && x.Opacity >= .995);
    /// <summary>Another full page (a title's, a collection's) is open over <paramref name="page"/>, whose button in the rail then leads back to it.</summary>
    private bool Covered(FrameworkElement page) => FullPages.SkipWhile(x => x != page).Skip(1).Any(Shown);
    /// <summary>The pages hidden under <paramref name="over"/> gone at once: fading, they would show once it goes.</summary>
    private void HideFullPagesUnder(FrameworkElement? over)
    {
        if (over is not null) foreach (var page in FullPages.TakeWhile(x => x != over)) if (page.IsVisible) Motion.Hide(page);
    }

    /// <summary>
    /// The library alone on screen, or under <paramref name="over"/> alone (which goes as the new page shows), after the
    /// opening, with motion: the new page's rows can rise. A sheet, the player over everything or a page fading away still
    /// go as they did (<see cref="RevealLibrary"/>).
    /// </summary>
    private bool CanCrossLibrary(FrameworkElement? over) => !Motion.Reduced && _startupComplete && (over is not null || !_libraryCovered) && WindowState != WindowState.Minimized
        && LibraryShell.IsVisible && LibraryScroll.IsVisible && LibraryScroll.ActualWidth > 0 && _libraryCovers.All(x => x == over || !x.IsVisible)
        && !(PlayerShell.IsVisible && !_miniPlayer);

    /// <summary>
    /// The new page, just laid out in the library, comes in: its rows lowered now, so that the first frame that shows it
    /// shows them lowered, then rising (<see cref="RaiseRows"/>).
    /// </summary>
    private void CrossLibrary()
    {
        StopCrossing();
        var turn = _crossingTurn;
        // A reveal left from elsewhere (back from the player) stops: the page is opaque and in place.
        Motion.Show(LibraryScroll);
        LibraryShell.UpdateLayout();
        MediaCard.QuietUntil = Environment.TickCount64 + 600 + PageCrossing.Landed;
        RaiseRows(turn, LowerRows(PageRows(), LibraryScroll, LibraryScroll.ViewportHeight));
    }

    /// <summary>
    /// Discover or Downloads (<paramref name="page"/>) in place of what is on screen, at once and opaque, the other full
    /// pages gone under or over it. True when it comes: once filled, its rows rise (<see cref="RaiseFullPage"/>).
    /// </summary>
    private bool ShowFullPage(FrameworkElement page)
    {
        var comes = page.Visibility != Visibility.Visible || !page.IsHitTestVisible;
        if (comes) { if (!FrameProbe.Measuring) FrameProbe.Begin("rail page", 1500); StopCrossing(); Motion.Show(page); }
        // After it: between the two, the library would be drawn again for nothing.
        foreach (var other in FullPages) if (other != page && other.IsVisible) Motion.Hide(other);
        return comes;
    }
    /// <summary>The page <see cref="ShowFullPage"/> has just shown, filled: its rows under its top rise into place, as the library's.</summary>
    private void RaiseFullPage(FrameworkElement page, FrameworkElement view, IEnumerable<FrameworkElement> rows)
    {
        if (Motion.Reduced || WindowState == WindowState.Minimized || !page.IsVisible || !page.IsHitTestVisible) return;
        StopCrossing();
        page.UpdateLayout();
        RaiseRows(_crossingTurn, LowerRows(rows, view, view.ActualHeight));
    }

    /// <summary>
    /// The rows rising frame by frame, on a clock that moves at most a frame and a bit between two (<see cref="PageCrossing.Advance"/>):
    /// one started after the page was drawn (<see cref="Motion.DrawnAsync"/>) held them still for 2 or 3 frames first.
    /// </summary>
    private void RaiseRows(int turn, List<(int Rank, TranslateTransform Move)> rows)
    {
        var at = 0.0; var last = TimeSpan.MinValue; var first = true;
        void Frame(object? sender, EventArgs e)
        {
            if (turn != _crossingTurn) { CompositionTarget.Rendering -= Frame; return; }
            if (e is RenderingEventArgs { RenderingTime: var time }) { if (time == last) return; if (!first) at = PageCrossing.Advance(at, (time - last).TotalMilliseconds); last = time; }
            first = false;
            foreach (var (rank, move) in rows) move.Y = PageCrossing.Lowered(rank, at);
            if (at < PageCrossing.Landed) return;
            CompositionTarget.Rendering -= Frame; PutRowsBack();
        }
        CompositionTarget.Rendering += Frame;
    }

    /// <summary>The crossing under way, if any, ended where it is: every row in its place.</summary>
    private void StopCrossing()
    {
        ++_crossingTurn;
        PutRowsBack();
    }

    /// <summary>
    /// The rows below the top of the page that show, ranked from 1 from the first on screen (<see cref="PageCrossing.Distance"/>),
    /// each lowered by its rank's movement: one transform per rank, shared by its rows. A row whose own transform moves it
    /// already (the empty page's own reveal) is left alone.
    /// </summary>
    private List<(int Rank, TranslateTransform Move)> LowerRows(IEnumerable<FrameworkElement> rows, FrameworkElement view, double height)
    {
        PutRowsBack();
        var moves = new List<(int Rank, TranslateTransform Move)>();
        if (height <= 0) height = view.ActualHeight;
        var rank = 0;
        foreach (var row in rows)
        {
            Rect bounds;
            try { bounds = row.TransformToAncestor(view).TransformBounds(new Rect(row.RenderSize)); }
            catch (InvalidOperationException) { continue; }
            // A row still empty (its titles come with Jellyfin's answer) rises with the others: only a row above the screen is left.
            if (bounds.Bottom <= 0 && bounds.Height > 0) continue;
            if (bounds.Top >= height) break;
            var local = row.ReadLocalValue(RenderTransformProperty);
            if (local is Transform own && (own.HasAnimatedProperties || !own.Value.IsIdentity)) continue;
            // Ranked once it is known to rise: a row left alone would leave the next one without its rank's movement.
            rank = Math.Min(rank + 1, PageCrossing.Rows);
            if (moves.Count < rank) moves.Add((rank, new TranslateTransform(0, PageCrossing.Distance(rank))));
            _crossingRows.Add((row, local));
            row.RenderTransform = moves[rank - 1].Move;
        }
        return moves;
    }
    /// <summary>Every row back in its place, with the transform it had.</summary>
    private void PutRowsBack()
    {
        foreach (var (row, was) in _crossingRows)
            if (was == DependencyProperty.UnsetValue) row.ClearValue(RenderTransformProperty); else row.RenderTransform = (Transform)was;
        _crossingRows.Clear();
    }
    /// <summary>The page's rows under its top (Accueil's banner, a list's title, tools and genres): Accueil's shelves one by one.</summary>
    private IEnumerable<FrameworkElement> PageRows()
    {
        foreach (var child in LibraryRows.Children.OfType<FrameworkElement>())
        {
            if (child.Visibility != Visibility.Visible) continue;
            if (child == HomeShelves) { foreach (var shelf in HomeShelves.Children.OfType<FrameworkElement>()) if (shelf.Visibility == Visibility.Visible) yield return shelf; continue; }
            yield return child;
        }
    }
}
