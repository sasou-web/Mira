using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

/// <summary>
/// One page of the rail replaced by another: « The frame stays », as on Windows (MainWindow.Crossing.cs there; values and
/// curves in <see cref="PageCrossing"/>). The pages are kept in the window (<see cref="Host"/>), so the old one needs no
/// picture: it stays shown under a black veil that darkens it out in 90 ms, while the new one, opaque, comes in over
/// both as one piece (one opacity), its rows below the top of the page rising into place. Films and Séries' tools and
/// « All » chip, where they stand and look the same on both pages, have no veil: the two pages hold the same pixels there,
/// which do not move. Starts once the new page has been laid out and drawn (one frame). « Reduce motion »: at once.
/// </summary>
public sealed partial class MainWindow
{
    private readonly Avalonia.Controls.Shapes.Path _crossingVeil = new() { Fill = Ui.Black, IsHitTestVisible = false, IsVisible = false };
    private int _crossingTurn;
    private (Page Old, Page New, IBrush? Background)? _crossing;
    private readonly List<(Control Row, ITransform? Was, TranslateTransform Move, int Rank)> _crossingRows = [];
    /// <summary>A crossing's frames, counted (the self-check reads them).</summary>
    internal int CrossingFrames { get; private set; }
    /// <summary>
    /// The old page fading out under the new one: off unless MIRA_CROSSING_STILL=1, as on Windows, where its still cost
    /// 25 to 40 ms at each click and both pages showed for 1 to 3 frames (Dell, 2026-12-10). Without it the old page goes
    /// as the new one shows, opaque, its rows lowered, and they rise: never black either.
    /// </summary>
    private static readonly bool Fades = Environment.GetEnvironmentVariable("MIRA_CROSSING_STILL") == "1";

    /// <summary>The page shown can hand over to <paramref name="page"/> this way: both pages of the window, on screen, with motion.</summary>
    private bool CanCross(Page page) => !MacMotion.Reduced && Current is { IsVisible: true } shown && shown != page && shown is not SettingsPage && page is not SettingsPage
        && _host.IsVisible && !UnderPlayer && !Away && _host.Bounds.Width > 0;

    /// <summary>
    /// <paramref name="page"/> shown over the one before it (<see cref="Host"/> has made it current, <paramref name="old"/>
    /// kept shown under it): the veil between them, the new page transparent and its rows lowered until the first frame
    /// that has drawn it, then the crossing, frame by frame.
    /// </summary>
    private void Cross(Page old, Page page)
    {
        EndCrossing();
        var turn = ++_crossingTurn;
        _crossing = (old, page, page.Background);
        if (!_host.Children.Contains(_crossingVeil)) _host.Children.Add(_crossingVeil);
        old.IsHitTestVisible = false; old.ZIndex = 0; _crossingVeil.ZIndex = 1; page.ZIndex = 2;
        // The new page opaque under its own opacity: the old one never shows between its rows.
        page.Background = Ui.Black;
        // A reveal left on the page (its transitions would smooth each frame's value): none while it crosses.
        page.Transitions = null; page.RenderTransform = null; page.Opacity = 0;
        _crossingVeil.Opacity = 0; _crossingVeil.IsVisible = true;
        _crossingVeil.Data = new RectangleGeometry(new Rect(_host.Bounds.Size));
        var oldKept = old.CrossingKept().ToList();
        CrossingFrames = 0;
        System.Diagnostics.Stopwatch? clock = null; var ms = 0.0; var then = 0.0;
        // Once Avalonia has laid the new page out (never forced in the click: Films' first layout doubled its time there,
        // measured under Linux), where its rows and tools stand; then a frame draws it, still transparent, and the clock
        // starts with the next one.
        Dispatcher.UIThread.Post(() =>
        {
            if (turn != _crossingTurn) return;
            if (Fades) _crossingVeil.Data = Veil(oldKept, page.CrossingKept().ToList());
            else { page.Opacity = 1; _crossingVeil.IsVisible = false; if (_crossing is { Old: var gone }) PutAway(gone); }
            LowerRows(page);
            RequestAnimationFrame(_ => { if (turn == _crossingTurn) RequestAnimationFrame(Frame); });
        }, DispatcherPriority.Loaded);
        void Frame(TimeSpan _)
        {
            if (turn != _crossingTurn) return;
            // A clock that moves at most 20 ms between two frames (as on Windows): a long frame never eats the movement.
            clock ??= System.Diagnostics.Stopwatch.StartNew();
            var now = clock.Elapsed.TotalMilliseconds; ms += Math.Min(now - then, 20); then = now; CrossingFrames++;
            if (Fades) { page.Opacity = PageCrossing.New(ms); _crossingVeil.Opacity = PageCrossing.Dark(ms); }
            foreach (var row in _crossingRows) row.Move.Y = PageCrossing.Lowered(row.Rank, ms);
            // Nothing of the old page shows any more: it goes, and the veil with it.
            if (ms >= PageCrossing.Crossed && _crossing is { Old: var gone } && gone.IsVisible) { PutAway(gone); _crossingVeil.IsVisible = false; }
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
        _crossingVeil.IsVisible = false; _crossingVeil.Data = null;
        if (_crossing is not var (old, page, background)) return;
        _crossing = null;
        page.Opacity = 1; page.Background = background; page.ZIndex = 0; old.ZIndex = 0; old.IsHitTestVisible = true;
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
    /// <summary>The veil over all the pages, but where the old page's tools (and « All » chip) stand as the new one's do, looking the same.</summary>
    private Geometry Veil(List<(Control Part, string Look)> old, List<(Control Part, string Look)> now)
    {
        var whole = new RectangleGeometry(new Rect(_host.Bounds.Size));
        var veil = new GeometryGroup { FillRule = FillRule.EvenOdd, Children = { whole } };
        for (var i = 0; i < Math.Min(old.Count, now.Count); i++)
        {
            if (old[i].Look != now[i].Look || Place(old[i].Part) is not { } was || Place(now[i].Part) is not { } place) continue;
            if (Math.Abs(was.X - place.X) < .5 && Math.Abs(was.Y - place.Y) < .5 && Math.Abs(was.Width - place.Width) < .5 && Math.Abs(was.Height - place.Height) < .5)
                veil.Children.Add(new RectangleGeometry(place));
        }
        return veil.Children.Count == 1 ? whole : veil;
    }
    private Rect? Place(Control part) => part.IsEffectivelyVisible && part.TranslatePoint(new Point(0, 0), _host) is { } at ? new Rect(at, part.Bounds.Size) : null;
}
