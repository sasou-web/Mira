using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// The window's buttons on a page that opens on its picture (<see cref="ButtonsShade"/>): over a white picture, what is
    /// drawn under their glyphs keeps 4.5:1 with them, at the top and as the page goes down; over a dark one, nothing is added at the top.
    /// </summary>
    private async Task CheckButtonsShadeAsync(FrameworkElement hero, string page, List<string> wrong)
    {
        var (scroll, shade, image, _) = ButtonsOver(hero); var before = image.Source; var whole = (FrameworkElement)scroll.Parent;
        async Task Under(byte light, Func<bool> done)
        {
            var bytes = new byte[640 * 360 * 3]; Array.Fill(bytes, light);
            var picture = BitmapSource.Create(640, 360, 96, 96, PixelFormats.Bgr24, null, bytes, 640 * 3); picture.Freeze();
            image.BeginAnimation(OpacityProperty, null); image.Opacity = 1; image.Source = picture; DoseButtons(hero);
            // Worked out away from the window's thread: waited for by what it is for.
            for (var i = 0; i < 60 && !done(); i++) await Task.Delay(50);
        }
        SmoothScroll.Jump(scroll); UpdateLayout(); await Under(255, () => shade.Opacity > .01);
        foreach (var down in new[] { 0, 30, 75, 110, 150 })
        {
            SmoothScroll.Jump(scroll, down); UpdateLayout(); await Task.Delay(20);
            if (scroll.VerticalOffset < down) break;
            var glyphs = new Int32Rect((int)(hero.ActualWidth - ButtonsShade.Width), (int)ButtonsShade.Top, (int)ButtonsShade.Width, (int)(ButtonsShade.Bottom - ButtonsShade.Top));
            var ratio = LeastContrast(whole, glyphs, ((SolidColorBrush)Palette.Get("Text")).Color);
            if (ratio < 4.5) wrong.Add($"{page}, {down} px down: over a white picture the window's buttons have {ratio:0.00}:1, their shade at {shade.Opacity:0.00}.");
        }
        SmoothScroll.Jump(scroll); UpdateLayout(); await Under(40, () => shade.Opacity < .01);
        if (shade.Opacity > .01) wrong.Add($"{page}: over a dark picture the window's buttons still have a shade, at {shade.Opacity:0.00}.");
        image.Source = before; DoseButtons(hero); await AtRestAsync();
    }

    /// <summary>The least contrast (all but one point in a hundred) of <paramref name="ink"/> over what <paramref name="page"/> draws in an area of it.</summary>
    private static double LeastContrast(FrameworkElement page, Int32Rect area, Color ink)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(page.ActualWidth), (int)Math.Ceiling(page.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(page);
        var pixels = new byte[area.Width * area.Height * 4]; bitmap.CopyPixels(area, pixels, area.Width * 4, 0);
        static double Light(double r, double g, double b) { static double Line(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); return .2126 * Line(r) + .7152 * Line(g) + .0722 * Line(b); }
        var under = Enumerable.Range(0, area.Width * area.Height).Select(i => Light(pixels[4 * i + 2] / 255d, pixels[4 * i + 1] / 255d, pixels[4 * i] / 255d)).Order().ToList();
        return (Light(ink.R / 255d, ink.G / 255d, ink.B / 255d) + .05) / (under[(int)(.99 * (under.Count - 1))] + .05);
    }
}
