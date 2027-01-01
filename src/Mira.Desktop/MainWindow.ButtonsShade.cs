using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// The window's buttons over the picture a page opens on (a title's, a collection's, a title's of Discover): a shade dosed
/// for that picture, none over a dark one. Values: Core's <see cref="ButtonsShade"/>. Once the page has gone down, its own
/// shade (DetailTopShade, DiscoverTopShade) takes over.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<Border, (bool Waiting, int Turn)> _buttonsDoses = [];
    private (Border Shade, Image Picture, Func<double, double> Veil) ButtonsOver(FrameworkElement hero) =>
        hero == DetailHero ? (DetailButtonsShade, DetailBackdrop, FilmPage || SeriesPage ? FilmFront.VerticalVeil : ButtonsShade.PlainVeil(.2))
        : hero == DiscoverHero ? (DiscoverButtonsShade, DiscoverBackdrop, ButtonsShade.PlainVeil(.22))
        : (ShelfButtonsShade, ShelfBackdrop, ButtonsShade.PlainVeil(.22));
    private void PageHero_SizeChanged(object sender, SizeChangedEventArgs e) => ShadeButtons((FrameworkElement)sender);

    /// <summary>The shade worked out again (a new picture, a new size), once the layout settles.</summary>
    /// <param name="fade">How long it takes to change, in milliseconds: its picture's own fade.</param>
    private void ShadeButtons(FrameworkElement hero, int fade = 0)
    {
        var shade = ButtonsOver(hero).Shade; var dose = _buttonsDoses.GetValueOrDefault(shade);
        if (dose.Waiting) return;
        _buttonsDoses[shade] = (true, dose.Turn + 1);
        _ = Dispatcher.BeginInvoke(() => DoseButtons(hero, fade), DispatcherPriority.Background);
    }
    /// <summary>Worked out away from the window's thread for a frozen picture (the cache's), as the shades under the texts.</summary>
    private async void DoseButtons(FrameworkElement hero, int fade)
    {
        var (shade, image, veil) = ButtonsOver(hero); var turn = _buttonsDoses[shade].Turn; _buttonsDoses[shade] = (false, turn);
        var source = image.Source; double width = hero.ActualWidth, height = hero.ActualHeight;
        double Measure()
        {
            if (source is not BitmapSource picture) return 0;
            try { var pixels = Pixels(picture); return ButtonsShade.Strength(pixels.Bgra, pixels.Width, pixels.Height, width, height, veil); }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or System.IO.IOException) { return 0; }
        }
        var strength = source is BitmapSource { IsFrozen: true } ? await Task.Run(Measure) : Measure();
        // A newer measure or another picture since: theirs counts.
        if (turn != _buttonsDoses[shade].Turn || !ReferenceEquals(image.Source, source)) return;
        if (shade.Tag is double set && Math.Abs(strength - set) < .005) return;
        shade.Tag = strength;
        Motion.Fade(shade, strength, fade, null, Motion.Soft);
    }
}
