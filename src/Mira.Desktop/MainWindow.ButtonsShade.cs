using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mira.Core;

namespace Mira.Desktop;

/// <summary>
/// The shade under the window's buttons on a page that opens on its picture (a title's, a collection's, a title's of
/// Discover): at the top, what that picture needs, nothing for a dark one; whole once the page has gone down. Values: Core's
/// <see cref="ButtonsShade"/>.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<FrameworkElement, (bool Waiting, int Turn, double Strength)> _buttonsDoses = [];
    private (ScrollViewer Page, Border Shade, Image Picture, Func<double, double> Veil) ButtonsOver(FrameworkElement hero) =>
        hero == DetailHero ? (DetailScroll, DetailTopShade, DetailBackdrop, FilmPage || SeriesPage ? FilmFront.VerticalVeil : ButtonsShade.PlainVeil(.2))
        : hero == DiscoverHero ? (DiscoverScroll, DiscoverTopShade, DiscoverBackdrop, ButtonsShade.PlainVeil(.22))
        : (ShelfScroll, ShelfTopShade, ShelfBackdrop, ButtonsShade.PlainVeil(.22));

    /// <summary>The shade where the page is now; a page that shows no picture (Discover's own) has none at its top.</summary>
    private double TopShadeOf(FrameworkElement hero) =>
        ButtonsShade.At(hero.Visibility == Visibility.Visible ? _buttonsDoses.GetValueOrDefault(hero).Strength : 0, ButtonsOver(hero).Page.VerticalOffset);
    private void ShowTopShade(FrameworkElement hero)
    {
        // A title's page opening, or leaving for its playback, draws its own at each frame.
        if (hero == DetailHero && (_titleOpening is not null || _litWords is not null)) return;
        ButtonsOver(hero).Shade.Opacity = TopShadeOf(hero);
    }
    private void PageHero_SizeChanged(object sender, SizeChangedEventArgs e) => DoseButtons((FrameworkElement)sender);
    private void PageHero_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => ShowTopShade((FrameworkElement)sender);

    /// <summary>What the picture needs worked out again (a new picture, a new size), once the layout settles.</summary>
    private void DoseButtons(FrameworkElement hero)
    {
        var dose = _buttonsDoses.GetValueOrDefault(hero); if (dose.Waiting) return;
        _buttonsDoses[hero] = (true, dose.Turn + 1, dose.Strength);
        _ = Dispatcher.BeginInvoke(() => MeasureButtons(hero), DispatcherPriority.Background);
    }
    /// <summary>Away from the window's thread for a frozen picture (the cache's), as the shades under the texts.</summary>
    private async void MeasureButtons(FrameworkElement hero)
    {
        var (_, _, image, veil) = ButtonsOver(hero); var dose = _buttonsDoses[hero]; _buttonsDoses[hero] = dose with { Waiting = false };
        var source = image.Source; double width = hero.ActualWidth, height = hero.ActualHeight;
        double Measure()
        {
            if (source is not BitmapSource picture) return 0;
            try { var pixels = Pixels(picture); return ButtonsShade.Strength(pixels.Bgra, pixels.Width, pixels.Height, width, height, veil); }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or System.IO.IOException) { return 0; }
        }
        var strength = source is BitmapSource { IsFrozen: true } ? await Task.Run(Measure) : Measure();
        // A newer measure or another picture since: theirs counts.
        if (dose.Turn != _buttonsDoses[hero].Turn || !ReferenceEquals(image.Source, source)) return;
        _buttonsDoses[hero] = _buttonsDoses[hero] with { Strength = strength }; ShowTopShade(hero);
    }
}
