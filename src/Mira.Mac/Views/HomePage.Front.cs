using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Mira.Core;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

/// <summary>
/// Home's first screen, « The picture down to the bottom » (ogsas, 2026-12-24), as on Windows (MainWindow.HomeFront.cs):
/// when « Continue watching » comes first, the banner's picture fills the window and that row lies on it, whole. Otherwise
/// the banner keeps its height, with the same texts. Values and places: Core's <see cref="HomeFront"/>.
/// </summary>
public sealed partial class HomePage
{
    /// <summary>The banner's height when no row lies on it: 70 % of the window, between these two.</summary>
    private const double HeroLeast = 440, HeroMost = 760;
    /// <summary>The page's side margins, beside the rail.</summary>
    private const double Side = 56;
    private HomeFront.Place _place = HomeFront.Lay(1280, 800, 0, HeroLeast, HeroMost);
    private readonly Panel _heroVeils = new() { IsHitTestVisible = false };
    private Border _leftVeil = null!, _heroShade = null!, _downVeil = null!;
    private Rectangle _heroGrain = null!;
    private TextBlock? _heroName, _heroFacts;
    private Image? _heroLogo;
    /// <summary>What the line of facts is about: fitted again when the window changes.</summary>
    private (MediaItem Item, MediaItem? Series)? _factsOf;
    /// <summary>« Continue watching », when it is the first row; whether it lies on the picture: <see cref="_place"/>.</summary>
    private CardRow? _firstRow;

    private double FrontWidth => Bounds.Width > 0 ? Bounds.Width : Shell.ClientSize.Width > 0 ? Shell.ClientSize.Width : 1280;
    private double FrontHeight => Bounds.Height > 0 ? Bounds.Height : Shell.ClientSize.Height > 0 ? Shell.ClientSize.Height : 760;
    private static double RowRoom(double width) => width - MainWindow.RailWidth - 2 * Side;
    private double WideCard => HomeFront.Cards(RowRoom(FrontWidth)).Width;
    /// <summary>A row's posters as wide as the grid's below (at its own size, before a pinch).</summary>
    private double PosterWidth => CardGrid.ItemWidth(RowRoom(FrontWidth), LatestMinWidth);

    private void BuildFront()
    {
        _leftVeil = new Border(); _downVeil = new Border();
        _heroShade = new Border
        {
            Width = 2 * HomeFront.ShadeAcross, Height = 2 * HomeFront.ShadeDown, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Opacity = HomeFront.DefaultStrength,
            Background = new RadialGradientBrush { RadiusX = RelativeScalar.Parse("50%"), RadiusY = RelativeScalar.Parse("50%"), GradientStops = DetailPage.Stops(HomeFront.ShadeVeil) },
            Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Banner) }],
        };
        _heroGrain = new Rectangle(); RenderOptions.SetBitmapInterpolationMode(_heroGrain, BitmapInterpolationMode.None);
        foreach (var veil in new Control[] { _leftVeil, _heroShade, _downVeil, _heroGrain }) _heroVeils.Children.Add(veil);
        _heroVeils.AttachedToVisualTree += (_, _) => _heroGrain.Fill = DetailPage.GrainTile(TopLevel.GetTopLevel(this)?.RenderScaling ?? 2);
        SizeChanged += (_, _) => PlaceFront();
        PlaceFront();
    }
    /// <summary>
    /// Without a banner (no title has a picture, nothing in progress), the rows start where the other pages do, clear of
    /// the strip that moves the window.
    /// </summary>
    private double RowsTop => 44 + Shell.TitleBarInset - _page.Spacing;
    /// <summary>
    /// The banner, its texts and the first row put in their places, from the window's size and the row as it measures.
    /// Called at each drawing of the page, each change of size, and when the row's height or the group's chip changes.
    /// </summary>
    private void PlaceFront()
    {
        double width = FrontWidth, height = FrontHeight, left = Side + MainWindow.RailWidth;
        var (columns, card) = HomeFront.Cards(RowRoom(width));
        foreach (var row in _rows.Children.OfType<CardRow>())
        {
            var first = ReferenceEquals(row, _continueRow);
            foreach (var one in row.Cards.Children) if (first) Cards.Resize(one, card); else one.Width = PosterWidth;
            if (first) row.Reach = Math.Max(1, columns - 1) * (card + HomeFront.Gap);
        }
        _firstRow = _hero.IsVisible && _rows.Children.FirstOrDefault(x => x.IsVisible) is CardRow found && ReferenceEquals(found, _continueRow) ? found : null;
        var tall = 0d;
        if (_firstRow is { } on) { on.Measure(new Size(width - MainWindow.RailWidth, double.PositiveInfinity)); tall = on.DesiredSize.Height - on.Cards.Margin.Bottom; }
        var place = HomeFront.Lay(width, height, tall, HeroLeast, HeroMost);
        var moved = place != _place || _leftVeil.Background is null || Math.Abs(width - _veiledWidth) > .5; _place = place;
        _hero.Height = place.Height;
        // The page's own spacing under the banner taken back: the row's top where it is meant.
        _rows.Margin = new Thickness(MainWindow.RailWidth, _hero.IsVisible ? place.Row ? place.RowTop - place.Height - _page.Spacing : 0 : _groupChip.IsVisible ? 0 : RowsTop, 0, 56);
        _heroText.Width = Math.Clamp(width * .47, 490, 710); _heroText.Margin = new Thickness(left, 0, 0, place.Foot);
        // Their middle on the buttons', the last bar's end at the page's edge: each bar has 5 of room around it.
        _dots.Margin = new Thickness(0, 0, Side - (44 - BarWidth) / 2, place.Foot + (HomeFront.Buttons - 32) / 2);
        SizeHeroName(); FitHeroFacts();
        if (!moved) return;
        _veiledWidth = width;
        _leftVeil.Background = DetailPage.Slope(1, 0, x => HomeFront.LeftVeil(x, width));
        _downVeil.Background = DetailPage.Slope(0, 1, y => HomeFront.VerticalVeil(y * place.Height, place.Height, place.RowTop));
        // None of it where the picture is black: nothing shows where the page goes on.
        _heroGrain.OpacityMask = DetailPage.Slope(0, 1, y => 1 - FilmFront.Smooth(place.RowTop - 40, Math.Min(place.RowTop + 130, place.Height - 8), y * place.Height));
        _heroShade.Margin = new Thickness(left + HomeFront.ShadeRight - HomeFront.ShadeAcross, place.FactsTop + HomeFront.FactsLine / 2 - HomeFront.ShadeDown, 0, 0);
        MeasureHeroShade();
    }
    private double _veiledWidth;
    private CardRow? _continueRow;

    /// <summary>The name or its logo at the size its room lets it be, the name on two lines at most.</summary>
    private void SizeHeroName()
    {
        if (_heroLogo is { } logo) logo.MaxHeight = _place.Logo;
        if (_heroName is not { } name) return;
        // Avalonia leaves the font's own room around a line: 1.364 of its size, a part of it taken back above and below.
        double width = FrontWidth, size = width > 1700 ? 62 : width > 1200 ? 53 : 44;
        while (size > 30 && 2 * size * 1.364 - 12 > _place.Room) size--;
        name.FontSize = size;
    }
    private void SetHeroFacts(MediaItem item, MediaItem? series) { _factsOf = (item, series); FitHeroFacts(); }
    /// <summary>The line under the name, with as many genres as it holds.</summary>
    private void FitHeroFacts()
    {
        if (_heroFacts is not { } line || _factsOf is not var (item, series)) return;
        var face = new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, line.FontWeight);
        double Wide(IReadOnlyList<string> parts) { using var text = new TextLayout(string.Join(HomeFront.Dot, parts), face, line.FontSize, Brushes.White); return text.WidthIncludingTrailingWhitespace; }
        var facts = HomeFront.Facts(item, series, parts => Wide(parts) <= _heroText.Width);
        var said = string.Join(HomeFront.Dot, facts);
        if (line.Tag as string == said) return;
        line.Tag = said; line.Inlines!.Clear(); var was = Math.Max(HomeFront.FactsWidth, _factsWidth); _factsWidth = Wide(facts);
        if (Math.Max(HomeFront.FactsWidth, _factsWidth) > was + .5) MeasureHeroShade();
        foreach (var fact in facts)
        {
            if (line.Inlines.Count > 0) line.Inlines.Add(new Run(HomeFront.Dot) { Foreground = Ui.Faint });
            line.Inlines.Add(new Run(fact));
        }
    }

    // —— The shade under the texts, dosed for the picture ——

    private int _shadeTurn;
    private double _factsWidth;
    private void MeasureHeroShade() => _ = ShadeHeroAsync(_heroImage.Source as Bitmap);
    /// <summary>The shade <paramref name="picture"/> needs under the texts, read away from the window's thread; the last one asked counts.</summary>
    private async Task ShadeHeroAsync(Bitmap? picture)
    {
        var turn = ++_shadeTurn;
        if (picture is null) return;
        // A window being resized asks many times.
        if (_measuredHero is { } known && ReferenceEquals(known.Picture, picture)) await Task.Delay(80);
        if (turn != _shadeTurn) return;
        (byte[] Bgra, int Width, int Height) pixels;
        try { pixels = _measuredHero is { } kept && ReferenceEquals(kept.Picture, picture) ? kept.Pixels : await Task.Run(() => DetailPage.SmallPixels(picture)); }
        catch (Exception error) when (error is NotSupportedException or InvalidOperationException or ArgumentException or ObjectDisposedException) { if (turn == _shadeTurn) _heroShade.Opacity = HomeFront.DefaultStrength; return; }
        if (turn != _shadeTurn) return;
        _measuredHero = (picture, pixels);
        var place = _place; double width = FrontWidth, wide = _factsWidth;
        var strength = await Task.Run(() => HomeFront.Strength(pixels.Bgra, pixels.Width, pixels.Height, width, place, Side + MainWindow.RailWidth, wide));
        if (turn == _shadeTurn) _heroShade.Opacity = strength;
    }
    private (Bitmap Picture, (byte[] Bgra, int Width, int Height) Pixels)? _measuredHero;

    /// <summary>For the self-check: where everything is, and what draws it.</summary>
    internal (HomeFront.Place Place, Panel Hero, StackPanel Text, Control? Name, TextBlock? Facts, StackPanel Dots, CardRow? Row, CardRow? Continue, ScrollViewer Scroll) FrontForCheck => (_place, _hero, _heroText, _heroLogo is not null ? _heroLogo : _heroName, _heroFacts, _dots, _firstRow, _continueRow, _scroll);
    /// <summary>For the self-check: the banner showing this title alone.</summary>
    internal void ShowTitleForCheck(MediaItem item) { _heroItems = [item]; ShowHero(0, animate: false); PlaceFront(); }
    /// <summary>For the self-check: another picture in the banner, its shade measured.</summary>
    internal async Task ShowPictureForCheck(Bitmap? picture) { _heroVersion++; _heroImage.Source = picture; _heroImage.Opacity = picture is null ? 0 : 1; await ShadeHeroAsync(picture); }
}
