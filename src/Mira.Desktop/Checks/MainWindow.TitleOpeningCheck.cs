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
    /// A title's page opened from its card and closed back into it (MainWindow.TitleOpening.cs), its clock moved by hand:
    /// the first frame is the library as it was, the last one the page at rest, « Back » in full movement starts from what
    /// shows; then played for real, twice, « Back » included. Drawn at each instant (<c>25-title-opening-*</c>), for review.
    /// </summary>
    private async Task<List<string>> CheckTitleOpeningAsync(string output)
    {
        void Require(bool value, string message) { if (!value) throw new InvalidOperationException("A title's page opened from its card: " + message); }
        var found = new List<string>();
        SmoothScroll.Jump(LibraryScroll, 0); await Task.Delay(120);
        SmoothScroll.Jump(LibraryScroll, Math.Max(0, PosterCards.TransformToVisual(LibraryScroll).Transform(new Point()).Y - 160)); await Task.Delay(500);
        // The posters rise as Movies comes; a PC drawing few frames (the Dell, off screen) still moved them two seconds later.
        for (var i = 0; i < 100 && _crossingRows.Count > 0; i++) await Task.Delay(50);
        var card = PosterCards.Children.OfType<MediaCard>().Where(x => CardPlace(x) is { } at && TitleOpening.Shows((at.X, at.Y, at.Width, at.Height), ActualWidth, ActualHeight - 100)).ElementAtOrDefault(2);
        Require(card is not null, "no poster of the grid shows whole."); ClosePreview();
        // The machine's pointer may rest over a card: it would light up and grow once the page is gone.
        PosterCards.IsHitTestVisible = false;
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await CaptureAsync(output, "25-title-opening-library"); var library = Pixels();
        void Hold() { Require(_titleTicking, "nothing moves."); _titleTicking = false; CompositionTarget.Rendering -= TitleFrame; }
        void To(double ms)
        {
            for (; ms > 0 && _titleOpening is { } x; ms -= 10) { x.Advance(Math.Min(10, ms)); if (x.Done) { EndTitle(); return; } if (x.Landed) SettleTitlePicture(); ShowTitleFrame(x); }
        }

        // The way in, by hand.
        card!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Hold();
        Require(_titleOpening is { Card: true, Grown: 0 } && LibraryShell.Opacity == 1, "it does not start from the card, over the library.");
        var first = Different(library, Pixels()); found.Add($"PASS title opening: its first frame is the library as it was ({first} pixels apart)");
        Require(first < 400, $"its first frame differs from the library by {first} pixels.");
        var at = 0;
        foreach (var next in new[] { 40, 85, 110, 160, 240, 340 }) { To(next - at); at = next; await CaptureAsync(output, $"25-title-opening-{next:000}"); }
        Require(LibraryShell.Opacity == 0, "the library is still drawn once hidden.");
        To(1000); Require(_titleOpening is null && DetailArt.Clip is null && DetailHeroText.Children.Cast<UIElement>().All(x => x.Opacity == 1) && DetailBody.Opacity == 1, "the page is not at rest at the end.");
        await CaptureAsync(output, "25-title-opening-rest"); var rest = Pixels();

        // The way back, by hand.
        var closing = CloseDetailsAsync(); Hold();
        Require(_titleOpening is { Closing: true, Card: true }, "the page does not go back to its card.");
        var last = Different(rest, Pixels()); found.Add($"PASS title opening: « Back » starts from the page at rest ({last} pixels apart)");
        Require(last < 4000, $"the first frame of « Back » differs from the page at rest by {last} pixels.");
        at = 0;
        foreach (var next in new[] { 60, 140, 200, 260, 340 }) { To(next - at); at = next; await CaptureAsync(output, $"25-title-opening-back-{next:000}"); }
        To(419 - at); await CaptureAsync(output, "25-title-opening-back-419"); var ended = Pixels(); var end = Different(library, ended);
        Require(end < 400, $"the last frame of « Back » differs from the library by {end} pixels, {Where(library, ended)}."); found.Add($"PASS title opening: « Back » ends on the library as it was ({end} pixels apart)");
        To(100); await closing;
        Require(!DetailOverlay.IsVisible && LibraryShell.Opacity == 1 && DetailArt.Clip is null, "the library is not there alone after « Back ».");

        // For real: opened, then « Back » in full movement; opened again to its end, closed.
        var clock = Stopwatch.StartNew();
        card.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        while (_titleOpening is { Grown: < .3 } && clock.ElapsedMilliseconds < 5000) await Task.Delay(5);
        Require(_titleOpening is { Closing: false }, "it was over before « Back » could be pressed.");
        await BackFromDetailsAsync();
        Require(!DetailOverlay.IsVisible && DifferentFrom(library) < 400, "« Back » in full movement does not give the library back.");
        clock.Restart(); card.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        while (_titleOpening is not null && clock.ElapsedMilliseconds < 8000) await Task.Delay(10);
        var opened = clock.ElapsedMilliseconds; Require(_titleOpening is null && DetailOverlay.IsVisible, "it never ends.");
        clock.Restart(); await BackFromDetailsAsync(); found.Add($"PASS title opening: played in {opened} ms, back in {clock.ElapsedMilliseconds} ms");
        // Its card scrolled away meanwhile: the page goes at once.
        await ShowDetailsAsync(card.Item, from: card); EndTitle(); SmoothScroll.Jump(LibraryScroll, 0); LibraryScroll.UpdateLayout();
        if (ReturnCard() is null) { await BackFromDetailsAsync(); Require(!DetailOverlay.IsVisible, "a page whose card is out of the window does not close."); }
        else await BackFromDetailsAsync();
        // Without movement: there and gone at once.
        var reduced = Motion.Reduced; Motion.Reduced = true;
        await ShowDetailsAsync(card.Item, from: card); Require(_titleOpening is null && DetailOverlay is { IsVisible: true, Opacity: 1 } && LibraryShell.Opacity == 0, "« Reduce motion » still moves it.");
        await BackFromDetailsAsync(); Require(!DetailOverlay.IsVisible && LibraryShell.Opacity == 1, "« Reduce motion » does not give the library back."); Motion.Reduced = reduced;
        PosterCards.IsHitTestVisible = true;
        return found;

        int DifferentFrom(byte[] before) => Different(before, Pixels());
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
