using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// Home's first screen, « The picture down to the bottom » (ogsas, 2026-12-24): when « Continue watching » comes first,
/// the banner's picture fills the window and that row lies on it, whole. Otherwise the banner keeps its height, with the
/// same texts. Values and places: Core's <see cref="HomeFront"/>.
/// </summary>
public partial class MainWindow
{
    /// <summary>The banner's height when no row lies on it: 70 % of the window, between these two.</summary>
    private const double HeroLeast = 490, HeroMost = 800;
    private HomeFront.Place _homePlace = HomeFront.Lay(1480, 930, 0, HeroLeast, HeroMost);
    private VeilLayer? _heroVeils;
    private Border? _heroShade;
    /// <summary>How far the arrows of « Continue watching » move it: every card shown but one.</summary>
    private double _resumeStep = 624;
    /// <summary>What is said of the title shown, kept to be fitted again when the window changes.</summary>
    private (MediaItem Item, MediaItem? Series)? _heroFacts;

    /// <summary>« Continue watching » comes first under the banner: neither another row nor a disk in trouble before it.</summary>
    private bool RowOnPicture => Hero.Visibility == Visibility.Visible && HomeDisk.Visibility != Visibility.Visible
        && ReferenceEquals(HomeShelves.Children.OfType<FrameworkElement>().FirstOrDefault(x => x.Visibility == Visibility.Visible), ResumeSection);
    private double HomeWidth => LibraryScroll.ActualWidth > 0 ? LibraryScroll.ActualWidth : LayoutWidth;
    private double HomeHeight => LibraryScroll.ActualHeight > 0 ? LibraryScroll.ActualHeight : LayoutHeight;

    /// <summary>
    /// The banner, its texts and the first row put in their places, from the window's size and the row as it measures (a
    /// larger text, a zoom). Called at each drawing of the page, each change of size, and when the row's height changes:
    /// always before the screen is drawn, so nothing is seen moving.
    /// </summary>
    private void PlaceHomeFront()
    {
        if (Hero is null || ResumeCards is null) return;
        double width = HomeWidth, height = HomeHeight;
        if (width < 200 || height < 200) return;
        var (columns, card) = HomeFront.Cards(width - HomeFront.Sides);
        _resumeStep = Math.Max(1, columns - 1) * (card + HomeFront.Gap);
        foreach (var one in ResumeCards.Children.OfType<MediaCard>()) one.Resize(card);
        var row = 0d;
        if (RowOnPicture)
        {
            ResumeSection.Measure(new Size(width - HomeFront.Sides, double.PositiveInfinity));
            row = ResumeSection.DesiredSize.Height - ResumeSection.Margin.Bottom - ResumeCards.Children.OfType<MediaCard>().Select(x => x.Margin.Bottom).FirstOrDefault();
        }
        var place = _homePlace = HomeFront.Lay(width, height, row, HeroLeast, HeroMost);
        Hero.Height = place.Height;
        if (Hero.Visibility == Visibility.Visible) LibraryRows.Margin = new Thickness(LibraryRows.Margin.Left, place.Row ? place.RowTop - place.Height : 0, LibraryRows.Margin.Right, LibraryRows.Margin.Bottom);
        HeroCopy.Margin = new Thickness(HeroCopy.Margin.Left, 0, 0, place.Foot);
        HeroCopy.Width = Math.Clamp(width * .47, 490, 710);
        // Their middle on the buttons', the last bar's end at the edge: each bar has 5 of room around it.
        HeroDots.Margin = new Thickness(0, 0, HomeFront.BarsEdge - 5, place.Foot + (HomeFront.Buttons - 32) / 2);
        HeroLogo.MaxHeight = place.Logo;
        // Without a logo, the name on two lines at most, smaller in a low window.
        var size = width > 1700 ? 62d : width > 1200 ? 53 : 44;
        while (size > 30 && 2 * NameLine(size) > place.Room) size--;
        HeroTitle.FontSize = size; HeroTitle.LineHeight = NameLine(size); HeroTitle.MaxHeight = 2 * NameLine(size) + 1;
        if (_heroFacts is { } facts) ShowHeroFacts(facts.Item, facts.Series);
        if (_heroShade is { } shade) { shade.Margin = ShadePlace(place); MeasureHeroShade(); }
        PaintHeroVeils();
        static double NameLine(double size) => Math.Round(size * 57 / 53);
    }

    private double _heroFactsWidth;
    /// <summary>The line under the name (<see cref="HomeFront.Facts(MediaItem, MediaItem?, int)"/>), with as many genres as it holds.</summary>
    private void ShowHeroFacts(MediaItem item, MediaItem? series)
    {
        _heroFacts = (item, series); var (line, wide) = HeroFactsLine(item, series); _heroFactsWidth = wide;
        if (HeroFacts.Tag as string == string.Join(HomeFront.Dot, line)) return;
        HeroFacts.Tag = string.Join(HomeFront.Dot, line); HeroFacts.Inlines.Clear();
        foreach (var fact in line)
        {
            if (HeroFacts.Inlines.Count > 0) HeroFacts.Inlines.Add(new Run(HomeFront.Dot) { Foreground = Palette.Get("Faint") });
            HeroFacts.Inlines.Add(new Run(fact));
        }
    }
    /// <summary>What that line says for <paramref name="item"/>, and how wide it is.</summary>
    private (IReadOnlyList<string> Facts, double Width) HeroFactsLine(MediaItem item, MediaItem? series)
    {
        var face = new Typeface(HeroFacts.FontFamily, HeroFacts.FontStyle, HeroFacts.FontWeight, HeroFacts.FontStretch); var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double Wide(IReadOnlyList<string> parts) => new FormattedText(string.Join(HomeFront.Dot, parts), Lang.Culture, FlowDirection.LeftToRight, face, HeroFacts.FontSize, Brushes.White, dpi).WidthIncludingTrailingWhitespace;
        var facts = HomeFront.Facts(item, series, parts => Wide(parts) <= HeroCopy.Width);
        return (facts, Wide(facts));
    }

    // —— The veils over the picture, and the shade dosed for it ——

    private Thickness ShadePlace(HomeFront.Place place) =>
        new(HeroCopy.Margin.Left + HomeFront.ShadeRight - HomeFront.ShadeAcross, place.FactsTop + HomeFront.FactsLine / 2 - HomeFront.ShadeDown, 0, 0);
    private void BuildHeroVeils()
    {
        if (_heroVeils is not null) return;
        _heroShade = ShadeLayer(Oval(HomeFront.ShadeVeil, HomeFront.ShadeAcross / 2, HomeFront.ShadeDown / 2), 2 * HomeFront.ShadeAcross, 2 * HomeFront.ShadeDown, HomeFront.DefaultStrength);
        _heroShade.HorizontalAlignment = HorizontalAlignment.Left; _heroShade.VerticalAlignment = VerticalAlignment.Top; _heroShade.Margin = ShadePlace(_homePlace);
        _heroVeils = new((width, height, scale) => HomeFront.Veils(width, height, scale, _homePlace.RowTop), () => _homePlace.RowTop);
        RenderOptions.SetBitmapScalingMode(_heroVeils.Layer, BitmapScalingMode.NearestNeighbor);
        HeroVeils.Children.Add(_heroShade); HeroVeils.Children.Add(_heroVeils.Layer);
        HeroVeils.SizeChanged += (_, _) => PaintHeroVeils();
        HeroVeils.IsVisibleChanged += (_, _) => PaintHeroVeils();
        DpiChanged += (_, _) => PaintHeroVeils();
        // The row grows or shrinks with its text (a language, the font once loaded): the texts over it follow.
        ResumeSection.SizeChanged += (_, e) => { if (e.HeightChanged && _homePlace.Row) PlaceHomeFront(); };
        LibraryScroll.SizeChanged += (_, _) => PlaceHomeFront();
    }
    private void PaintHeroVeils() { if (_heroVeils is { } veils && HeroVeils.IsVisible) Paint(veils, HeroVeils); }

    /// <summary>The shade <paramref name="picture"/> needs under the texts, read away from the window's thread.</summary>
    private Task<double> HeroStrengthAsync(ImageSource? picture, double line)
    {
        if (picture is not BitmapSource bitmap) return Task.FromResult(HomeFront.DefaultStrength);
        var place = _homePlace; double width = HomeWidth, left = HeroCopy.Margin.Left;
        double Measure()
        {
            try { var pixels = Pixels(bitmap); return HomeFront.Strength(pixels.Bgra, pixels.Width, pixels.Height, width, place, left, line); }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or System.IO.IOException) { return HomeFront.DefaultStrength; }
        }
        return bitmap.IsFrozen ? Task.Run(Measure) : Task.FromResult(Measure());
    }
    private void ShadeHero(double strength, int milliseconds)
    {
        if (_heroShade is not { } shade || shade.Tag is double set && Math.Abs(set - strength) < .005) return;
        shade.Tag = strength; Motion.Fade(shade, strength, milliseconds, null, Motion.Soft);
    }
    private int _heroShadeTurn;
    /// <summary>Another size of the window, the same picture: its shade measured again.</summary>
    private async void MeasureHeroShade()
    {
        var turn = ++_heroShadeTurn; var picture = HeroImage.Source;
        if (picture is null) return;
        // A window being resized asks many times: the last one counts.
        await Task.Delay(120);
        if (turn != _heroShadeTurn || !ReferenceEquals(HeroImage.Source, picture)) return;
        var strength = await HeroStrengthAsync(picture, _heroFactsWidth);
        if (turn == _heroShadeTurn && ReferenceEquals(HeroImage.Source, picture)) ShadeHero(strength, 0);
    }
}
