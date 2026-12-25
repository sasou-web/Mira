using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// A title's page opened from its card (MainWindow.TitleOpening.cs), its clock moved by hand: the page is there whole
    /// from the first frame, then its words one after the other, then at rest; « Back », and the library is as it was. Then
    /// played for real, « Back » before its words are there included. Drawn at each instant (<c>25-title-opening-*</c>), for review.
    /// </summary>
    private async Task<List<string>> CheckTitleOpeningAsync(string output)
    {
        void Require(bool value, string message) { if (!value) throw new InvalidOperationException("A title's page opened: " + message); }
        var found = new List<string>();
        SmoothScroll.Jump(LibraryScroll, 0); await Task.Delay(120);
        SmoothScroll.Jump(LibraryScroll, Math.Max(0, PosterCards.TransformToVisual(LibraryScroll).Transform(new Point()).Y - 160)); await Task.Delay(500);
        // The posters rise as Movies comes; a PC drawing few frames (the Dell, off screen) still moved them two seconds later.
        for (var i = 0; i < 100 && _crossingRows.Count > 0; i++) await Task.Delay(50);
        var card = PosterCards.Children.OfType<MediaCard>().ElementAtOrDefault(2);
        Require(card is not null, "no poster in the grid."); ClosePreview();
        // The machine's pointer may rest over a card: it would light up and grow once the page is gone.
        PosterCards.IsHitTestVisible = false;
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await CaptureAsync(output, "25-title-opening-library"); var library = Pixels();
        void Click() => card!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        async Task BackAsync(string when)
        {
            await BackFromDetailsAsync(); var now = Pixels(); var apart = Different(library, now);
            Require(!DetailOverlay.IsVisible && LibraryShell.Opacity == 1 && _titleOpening is null && apart < 400, $"« Back » {when} does not give the library back as it was ({apart} pixels apart, {Where(library, now)}).");
        }
        bool AtRest() => _titleOpening is null && DetailOverlay is { IsVisible: true, Opacity: 1 } && LibraryShell.Opacity == 0 && TitleLines().All(x => x.Line.Opacity == 1) && DetailBack.Opacity == 1;

        // By hand.
        Click(); Require(_titleOpening is not null, "nothing moves."); CompositionTarget.Rendering -= TitleFrame;
        Require(DetailOverlay is { IsVisible: true, Opacity: 1 } && LibraryShell.Opacity == 0 && DetailBackdrop.Source is not null && DetailHeroText.Opacity == 1 && TitleLines().All(x => x.Line.Opacity == 0), "its first frame is not the whole page without its words.");
        var at = 0;
        foreach (var next in new[] { 0, 60, 120, 240, 360 })
        {
            for (; at < next; at += 10) _titleOpening!.Advance(10);
            ShowTitleFrame(_titleOpening!); await CaptureAsync(output, $"25-title-opening-{next:000}");
        }
        EndTitle(); Require(AtRest(), "it is not at rest at the end."); await CaptureAsync(output, "25-title-opening-rest");
        await BackAsync("at rest"); found.Add("PASS title opening: the page at once, its words one after the other, then the library as it was");

        // For real: « Back » before its words are there; opened again to its end, closed.
        var clock = Stopwatch.StartNew(); Click();
        while (_titleOpening is not null && _titleOpening.Line(0) < .3 && clock.ElapsedMilliseconds < 5000) await Task.Delay(5);
        Require(_titleOpening is not null, "it was over before « Back » could be pressed.");
        await BackAsync("while its words come");
        clock.Restart(); Click();
        while (_titleOpening is not null && clock.ElapsedMilliseconds < 8000) await Task.Delay(10);
        var opened = clock.ElapsedMilliseconds; Require(AtRest(), "it never ends.");
        clock.Restart(); await BackAsync("a second time"); found.Add($"PASS title opening: played in {opened} ms, back in {clock.ElapsedMilliseconds} ms");
        // Without movement: there and gone at once.
        var reduced = Motion.Reduced; Motion.Reduced = true;
        Click(); Require(AtRest(), "« Reduce motion » still moves it.");
        await BackAsync("with « Reduce motion »"); Motion.Reduced = reduced;
        PosterCards.IsHitTestVisible = true;
        return found;
    }
    /// <summary>What the window shows, but the video.</summary>
    private byte[] Pixels()
    {
        UpdateLayout(); var visual = (FrameworkElement)Content;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth), (int)Math.Ceiling(visual.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual); var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4]; bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0); return pixels;
    }
    /// <summary>The rectangle that holds the pixels far enough apart for the eye.</summary>
    private string Where(byte[] a, byte[] b)
    {
        var width = (int)Math.Ceiling(((FrameworkElement)Content).ActualWidth); int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (var i = 0; i < Math.Min(a.Length, b.Length); i += 4)
        {
            if (!Apart(a, b, i)) continue;
            int x = i / 4 % width, y = i / 4 / width; left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x); bottom = Math.Max(bottom, y);
        }
        return $"from {left},{top} to {right},{bottom}";
    }
    private static bool Apart(byte[] a, byte[] b, int i) => Math.Abs(a[i] - b[i]) > 24 || Math.Abs(a[i + 1] - b[i + 1]) > 24 || Math.Abs(a[i + 2] - b[i + 2]) > 24;
    /// <summary>How many pixels are far enough apart for the eye.</summary>
    private static int Different(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return int.MaxValue;
        var count = 0;
        for (var i = 0; i < a.Length; i += 4) if (Apart(a, b, i)) count++;
        return count;
    }
}
