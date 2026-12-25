using Avalonia;
using Avalonia.Threading;
using Mira.Core;

namespace Mira.Mac.Views;

/// <summary>
/// A title's page opened, as on Windows (MainWindow.TitleOpening.cs there; times in Core: <see cref="TitleOpening"/>): the
/// whole page is there at once, only its words come (DetailPage.Opening.cs). « Back »: gone at once, as any page.
/// « Reduce motion »: nothing moves.
/// </summary>
public sealed partial class MainWindow
{
    private TitleOpening? _title;
    /// <summary>The page whose words come, and the page before it, shown until this one is laid out.</summary>
    private (DetailPage Page, Page Old)? _titlePages;
    private int _titleTurn;
    /// <summary>For the self-check: the opening under way, its frames counted, its clock moved by hand (<see cref="StepTitle"/>).</summary>
    internal TitleOpening? TitleShown => _title;
    internal int TitleFrames { get; private set; }
    internal bool TitleHeld { get; set; }
    internal void StepTitle(double ms)
    {
        for (; ms > 0 && _title is { } opening && _titlePages is { } pages; ms -= 10) { opening.Advance(Math.Min(10, ms)); if (opening.Done) EndTitle(); else pages.Page.ShowOpening(opening); }
    }

    /// <summary><paramref name="page"/> (<see cref="Host"/> has made it current, <paramref name="old"/> kept shown) takes its place at once, its words one after the other.</summary>
    private void OpenTitle(Page old, DetailPage page)
    {
        var turn = ++_titleTurn; _titlePages = (page, old); TitleFrames = 0;
        page.Transitions = null; page.RenderTransform = null; page.Opacity = 0;
        // Once laid out, as a page of the rail (Cross).
        Dispatcher.UIThread.Post(() =>
        {
            if (turn != _titleTurn) return;
            page.Opacity = 1; PutAway(old);
            var opening = _title = new TitleOpening(); page.ShowOpening(opening);
            System.Diagnostics.Stopwatch? clock = null; var then = 0.0;
            RequestAnimationFrame(Frame);
            // A window put away draws no frame: the page does not wait for it.
            DispatcherTimer.RunOnce(() => { if (turn == _titleTurn && !TitleHeld) EndTitle(); }, TimeSpan.FromSeconds(4));
            void Frame(TimeSpan _)
            {
                if (turn != _titleTurn || TitleHeld) return;
                if (UnderPlayer || Away || !_host.IsVisible) { EndTitle(); return; }
                if (clock is null) clock = System.Diagnostics.Stopwatch.StartNew();
                else { var now = clock.Elapsed.TotalMilliseconds; opening.Advance(now - then); then = now; }
                TitleFrames++;
                if (opening.Done) { EndTitle(); return; }
                page.ShowOpening(opening);
                RequestAnimationFrame(Frame);
            }
        }, DispatcherPriority.Loaded);
    }
    /// <summary>The page at rest, wherever its words were.</summary>
    internal void EndTitle()
    {
        ++_titleTurn;
        if (_titlePages is not var (page, old)) return;
        _title = null; _titlePages = null;
        page.EndOpening(); page.Opacity = 1; PutAway(old);
    }

    /// <summary>
    /// The page of <paramref name="title"/> gives its picture to the player opening on it (PlayerPage.HouseLights.cs): it goes
    /// over the player, its words and veils leaving. Null: another page, or its picture scrolled away.
    /// </summary>
    internal DetailPage? LendPage(MediaItem title, out Rect place)
    {
        EndTitle(); place = default;
        _host.IsHitTestVisible = _rail.IsHitTestVisible = false;
        if (UnderPlayer || CurrentSheet is not null || Current is not DetailPage page || !page.Holds(title) || page.LitPlace(_host) is not { } at) return null;
        page.EndSummary(); place = at; _overlay.ZIndex = -1; return page;
    }
    /// <summary>The page left, as it was: under the player, or shown again.</summary>
    internal void TakeBackPage(DetailPage? page)
    {
        page?.TakeBack(); _overlay.ZIndex = 0;
        _host.IsHitTestVisible = _rail.IsHitTestVisible = true; _rail.ClearValue(OpacityProperty);
    }
    internal void DimRail(double opacity) => _rail.Opacity = opacity;
    /// <summary>The room of the pages and the player: the whole window.</summary>
    internal Size StageSize => _root.Bounds.Size;
}
