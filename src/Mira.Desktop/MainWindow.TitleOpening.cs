using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// A title's page opened (decision of 2026-12-25, « a simple animation »; times in Core: TitleOpening): the whole page is
// there from the first frame, only its words come, one line after the other; « Back », and it is gone at once.
public partial class MainWindow
{
    private TitleOpening? _titleOpening;
    private TimeSpan? _titleLast;

    /// <summary>The page, filled, over the library at once, its words one after the other.</summary>
    private void OpenTitle()
    {
        if (Motion.Reduced) { Motion.Show(DetailOverlay); return; }
        // The library's rows still rising (a page just changed): nothing moves under the page.
        StopCrossing();
        using (FrameProbe.Time("title: laid out")) { Motion.Show(DetailOverlay); DetailOverlay.UpdateLayout(); }
        _titleLast = null; _titleOpening = new TitleOpening(); CompositionTarget.Rendering += TitleFrame;
        ShowTitleFrame(_titleOpening);
    }

    /// <summary>« Back » on the page: gone at once. Ends once the library is there alone.</summary>
    private async Task CloseTitleAsync()
    {
        if (DetailOverlay.Visibility != Visibility.Visible) return;
        DetailOverlay.IsHitTestVisible = false;
        EndTitle();
        // The library drawn first, still hidden by the page: gone before that, its first frame would come late.
        var page = _detailPage;
        UncoverLibrary(DetailOverlay);
        if (!Motion.Reduced) await Motion.DrawnAsync();
        if (page == _detailPage && !DetailOverlay.IsHitTestVisible) Motion.Hide(DetailOverlay);
    }

    /// <summary>Its words in their place, wherever they were.</summary>
    private void EndTitle()
    {
        if (_titleOpening is null) return;
        _titleOpening = null; CompositionTarget.Rendering -= TitleFrame;
        // Those hidden meanwhile too: they would come back half seen.
        foreach (FrameworkElement line in new FrameworkElement[] { DetailAside, DetailBody }.Concat(DetailHeroText.Children.Cast<FrameworkElement>())) { line.ClearValue(OpacityProperty); line.ClearValue(RenderTransformProperty); }
        DetailBack.ClearValue(OpacityProperty); DetailTopShade.Opacity = TopShade;
        if (TitleRing is { } ring) ring.ClearValue(OpacityProperty);
    }

    private void TitleFrame(object? sender, EventArgs e)
    {
        if (_titleOpening is not { } opening) return;
        // Another page took its place, or the player: nothing left to move.
        if (DetailOverlay.Visibility != Visibility.Visible) { EndTitle(); return; }
        // WPF may raise it more than once for one frame.
        if (e is not RenderingEventArgs { RenderingTime: var time } || time == _titleLast) return;
        if (_titleLast is { } last) opening.Advance((time - last).TotalMilliseconds);
        _titleLast = time;
        if (opening.Done) EndTitle(); else ShowTitleFrame(opening);
    }

    /// <summary>What the opening shows at its clock's time.</summary>
    private void ShowTitleFrame(TitleOpening opening)
    {
        foreach (var (line, rank) in TitleLines())
        {
            // A line still fading in by itself (« My list », come late) holds its own opacity over what is set here.
            if (line.HasAnimatedProperties) line.BeginAnimation(OpacityProperty, null);
            line.Opacity = opening.Line(rank);
            if (line.RenderTransform is not TranslateTransform move || move.IsFrozen) line.RenderTransform = move = new TranslateTransform();
            move.Y = opening.Lowered(rank);
        }
        DetailBack.Opacity = opening.Arrow; DetailTopShade.Opacity = TopShade * opening.Arrow;
        // The keyboard's ring comes with the button it is on.
        if (TitleRing is { } ring) { ring.Opacity = DetailActions.Opacity; if (Accessible.GetFocusRingShown(DetailPlay)) ring.Update(); }
    }

    /// <summary>
    /// How the page's picture is scaled. The best way makes a picture again, away from the graphics card, at each size it is
    /// shown smaller: kept for a window much smaller than it. Otherwise the two look alike, and a large screen need not wait for it.
    /// </summary>
    private void ScaleBackdrop()
    {
        var pixels = DetailHero.ActualWidth * VisualTreeHelper.GetDpi(this).DpiScaleX * _zoom;
        foreach (var picture in new[] { DetailBackdrop, DetailBackdropPrevious })
            RenderOptions.SetBitmapScalingMode(picture, picture.Source is BitmapSource { PixelWidth: var wide } && pixels > 0 && wide > 1.3 * pixels ? BitmapScalingMode.HighQuality : BitmapScalingMode.Linear);
    }

    /// <summary>The page's lines that come one after the other: those over its picture, its right column with the third, all that is below last.</summary>
    private IEnumerable<(FrameworkElement Line, int Rank)> TitleLines()
    {
        var rank = 0;
        foreach (FrameworkElement line in DetailHeroText.Children) if (line.Visibility == Visibility.Visible) yield return (line, rank++);
        yield return (DetailAside, 2);
        yield return (DetailBody, 5);
    }
    private double TopShade => Math.Clamp(DetailScroll.VerticalOffset / 160, 0, 1);
    private AdornerLayer? TitleRing => AdornerLayer.GetAdornerLayer(DetailPlay);
}
