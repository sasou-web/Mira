using System.Windows;
using System.Windows.Media;
using Mira.Core;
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
/// </summary>
public partial class MainWindow
{
    /// <summary>Each crossing's turn: a newer one, or a page shown otherwise, stops the one under way.</summary>
    private int _crossingTurn;
    /// <summary>The rows moved, with the transform each had before (its local value, or <see cref="DependencyProperty.UnsetValue"/>).</summary>
    private readonly List<(FrameworkElement Row, object Was)> _crossingRows = [];

    /// <summary>
    /// The library alone on screen, after the opening, with motion: the new page's rows can rise. A title's page, a sheet,
    /// the player over everything or a page fading away still go as they did (<see cref="RevealLibrary"/>).
    /// </summary>
    private bool CanCrossLibrary => !Motion.Reduced && _startupComplete && LibraryOnScreen && !_libraryCovered && WindowState != WindowState.Minimized
        && LibraryShell.IsVisible && LibraryScroll.IsVisible && LibraryScroll.ActualWidth > 0 && _libraryCovers.All(x => !x.IsVisible)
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
        RaiseRows(turn, LowerRows());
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
    private List<(int Rank, TranslateTransform Move)> LowerRows()
    {
        PutRowsBack();
        var moves = new List<(int Rank, TranslateTransform Move)>();
        var height = LibraryScroll.ViewportHeight > 0 ? LibraryScroll.ViewportHeight : LibraryScroll.ActualHeight;
        var rank = 0;
        foreach (var row in PageRows())
        {
            Rect bounds;
            try { bounds = row.TransformToAncestor(LibraryScroll).TransformBounds(new Rect(row.RenderSize)); }
            catch (InvalidOperationException) { continue; }
            // A row still empty (its titles come with Jellyfin's answer) rises with the others: only a row above the screen is left.
            if (bounds.Bottom <= 0 && bounds.Height > 0) continue;
            if (bounds.Top >= height) break;
            rank = Math.Min(rank + 1, PageCrossing.Rows);
            var local = row.ReadLocalValue(RenderTransformProperty);
            if (local is Transform own && (own.HasAnimatedProperties || !own.Value.IsIdentity)) continue;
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
