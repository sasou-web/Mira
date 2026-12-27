using System.Runtime.CompilerServices;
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
/// A film's first screen, « La une allégée » (ogsas, 2026-12-10; a series' is in MainWindow.SeriesFront.cs, an episode's page is as it was): its
/// directors and year in spaced capitals over its logo, a larger tagline, its facts without the year or the file,
/// « Ends at » in Lecture; on a wide window a column on the right (summary, three of its cast, its copy) under a shade
/// dosed for its picture; soft veils and a fine grain against banding; the picture 68 px short of the window.
/// Values: Core's <see cref="FilmFront"/>.
/// </summary>
public partial class MainWindow
{
    /// <summary>The open page is a film's, laid out as « La une ».</summary>
    private bool FilmPage => _detail?.Type == "Movie";
    /// <summary>A film's page wide enough for its right column (<see cref="FilmFront.ColumnWidth"/>).</summary>
    private bool FilmColumn => FilmPage && DetailPageWidth >= FilmFront.ColumnWidth;
    private double DetailPageWidth => DetailScroll.ActualWidth > 0 ? DetailScroll.ActualWidth : ActualWidth;
    private double DetailPageHeight => DetailScroll.ActualHeight > 0 ? DetailScroll.ActualHeight : LayoutHeight;
    /// <summary>An episode's look of the shared elements, read from MainWindow.xaml once, to put back after a film or a series.</summary>
    private (Thickness Text, Thickness Logo, double LogoHeight, double LogoWidth, double Tagline, double TaglineLine, Brush TaglineInk, double TaglineWidth, Thickness TaglineMargin, Thickness Actions, Thickness Overview, double OverviewWidth)? _plainFront;
    /// <summary>The shade under a film's right column and under a series' text, as strong as the picture shown needs (<see cref="FilmFront.Strength"/>, <see cref="SeriesFront.Strength"/>).</summary>
    private Border? _filmShade, _seriesShade;
    /// <summary>The shade under a film's facts and summary when the page is too narrow for the right column (<see cref="FilmLeftShade"/>).</summary>
    private Border? _filmLeftShade;
    /// <summary>The soft slopes and the grain over a page's picture: one picture, the size it was drawn for, and when.</summary>
    /// <param name="place">What else than its size it is drawn for (Home: where its first row starts).</param>
    private sealed class VeilLayer(Func<int, int, double, byte[]> draw, Func<double>? place = null)
    {
        public Border Layer { get; } = new();
        public Func<int, int, double, byte[]> Draw => draw;
        public double Place => place?.Invoke() ?? 0;
        public (int Width, int Height, double Scale, double Place)? Size;
        public long At;
        /// <summary>Its last drawing asked during a resize, made once the window rests.</summary>
        public DispatcherTimer? Later;
    }
    private VeilLayer? _filmVeils, _seriesVeils;

    /// <summary>The page's shared elements shaped for a film (wide or narrow, tall or short), for a series, or as they are for an episode.</summary>
    private void ShapeDetailFront()
    {
        _plainFront ??= (DetailHeroText.Margin, DetailLogo.Margin, DetailLogo.MaxHeight, DetailLogo.MaxWidth, DetailTagline.FontSize, DetailTagline.LineHeight, DetailTagline.Foreground, DetailTagline.MaxWidth, DetailTagline.Margin, DetailActions.Margin, DetailOverview.Margin, DetailOverview.MaxWidth);
        var plain = _plainFront.Value;
        var film = FilmPage; var column = FilmColumn; var small = film && DetailPageHeight < FilmFront.ShortHeight;
        var soft = film || SeriesPage;
        PlainVeilLeft.Visibility = PlainVeilBottom.Visibility = soft ? Visibility.Collapsed : Visibility.Visible;
        SoftVeils.Visibility = soft ? Visibility.Visible : Visibility.Collapsed;
        if (soft) { BuildSoftVeils(); PaintVeils(); }
        if (_filmShade is not null) _filmShade.Visibility = column ? Visibility.Visible : Visibility.Collapsed;
        if (_filmLeftShade is not null) _filmLeftShade.Visibility = film && !column ? Visibility.Visible : Visibility.Collapsed;
        DetailAside.Visibility = column ? Visibility.Visible : Visibility.Collapsed;
        DetailKicker.Visibility = film && DetailKicker.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DetailKicker.Margin = new Thickness(0, 0, 0, small ? 12 : 16);
        DetailLogo.Margin = film ? new Thickness(0) : plain.Logo;
        DetailLogo.MaxHeight = !film ? plain.LogoHeight : small ? 92 : 112;
        DetailLogo.MaxWidth = !film ? plain.LogoWidth : small ? 520 : 640;
        // The tagline: 24/32 in Text over three lines at most (18/25 over two on a short window); an episode's as it was.
        DetailTagline.FontSize = !film ? plain.Tagline : small ? 18 : 24;
        DetailTagline.LineHeight = !film ? plain.TaglineLine : small ? 25 : 32;
        DetailTagline.Foreground = film ? Palette.Get("Text") : plain.TaglineInk;
        DetailTagline.MaxWidth = film ? 610 : plain.TaglineWidth;
        DetailTagline.MaxHeight = film ? (small ? 2 * 25 : 3 * 32) : double.PositiveInfinity;
        DetailTagline.TextTrimming = film ? TextTrimming.WordEllipsis : TextTrimming.None;
        DetailTagline.Margin = film ? new Thickness(0, small ? 16 : 24, 0, 0) : plain.TaglineMargin;
        DetailMeta.Margin = new Thickness(1, 16, 0, 0);
        // A series' facts keep their line's height whatever font draws the « ★ » (Nunito has none).
        DetailMeta.LineHeight = SeriesPage ? SeriesFront.FactsLine : double.NaN; DetailMeta.LineStackingStrategy = SeriesPage ? LineStackingStrategy.BlockLineHeight : LineStackingStrategy.MaxHeight;
        // A name on two lines: without this, WPF gives a line the font's own height, and the second did not hold (Dell, 2026-12-27).
        DetailTitle.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        DetailActions.Margin = film ? new Thickness(0, 24, 0, 0) : plain.Actions;
        if (SeriesPage) { ShapeSeriesFront(plain.Text); return; }
        DetailBody.Margin = new Thickness(DetailBody.Margin.Left, 0, DetailBody.Margin.Right, DetailBody.Margin.Bottom);
        DetailOverview.Margin = plain.Overview; DetailOverview.MaxWidth = plain.OverviewWidth; DetailOverview.TextTrimming = TextTrimming.WordEllipsis;
        // The summary under the facts: an episode's as it was, a narrow film's on two lines, none beside a film's column.
        DetailOverview.Visibility = column ? Visibility.Collapsed : Visibility.Visible;
        DetailOverview.MaxHeight = OverviewClamp;
        if (column) DetailOverviewMore.Visibility = Visibility.Collapsed;
        PlaceAnimeLine();
        ShowOverviewMore();
    }
    /// <summary>
    /// Where the two columns sit: the buttons' bottom on the right column's, 44 px above the picture's (the progress line
    /// under them when it shows); the left column kept clear of the right one.
    /// </summary>
    private void PlaceFilmFront()
    {
        // A series' places come all together from the page's size (LaySeries).
        if (_plainFront is not { } plain || SeriesPage) return;
        if (!FilmPage) { DetailHeroText.Margin = plain.Text; SizePlainName(); return; }
        var progress = DetailProgress.Visibility == Visibility.Collapsed ? 0 : DetailProgress.Margin.Top + DetailProgress.Height;
        var right = FilmColumn ? FilmFront.AsideMargin + FilmFront.AsideWidth + 40 : plain.Text.Right;
        DetailHeroText.Margin = new Thickness(plain.Text.Left, 0, right, Math.Max(0, FilmFront.AsideMargin - progress));
        SizePlainName();
    }

    /// <summary>
    /// The name of a film or an episode without a logo: 68/70 (53/56 on a short window), smaller only when two lines cannot
    /// hold it at the text's width, where its end was cut (48 letters at 1280 × 800: Dell, 2026-12-27). A series' follows its page.
    /// </summary>
    private void SizePlainName()
    {
        if (SeriesPage) return;
        var small = FilmPage && DetailPageHeight < FilmFront.ShortHeight;
        DetailTitle.FontSize = small ? 53 : 68; DetailTitle.LineHeight = small ? 56 : 70; DetailTitle.MaxHeight = small ? 115 : 145;
        // A pixel to spare: at 125 or 150 % the page gives its texts a rounded width.
        var width = Math.Min(DetailTitle.MaxWidth, DetailPageWidth - DetailHeroText.Margin.Left - DetailHeroText.Margin.Right) - 1;
        if (width <= 0 || string.IsNullOrEmpty(DetailTitle.Text)) return;
        var copy = Copy(DetailTitle, DetailTitle.Text); copy.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; copy.Measure(new Size(width, double.PositiveInfinity));
        if (copy.DesiredSize.Height > DetailTitle.MaxHeight) SizeName(DetailTitle, DetailTitle.MaxHeight, width, DetailTitle.FontSize, SeriesFront.FilmLeast);
    }

    /// <summary>
    /// Genres, direction and studio after a film's cast, whose title then shows under its picture; after a series'
    /// episodes, before its cast, as they were.
    /// </summary>
    private void PlaceDetailFacts(MediaItem item)
    {
        if (DetailFacts.Parent is not Panel parent) return;
        var after = item.Type == "Movie" ? DetailCastSection : (UIElement)EpisodesPanel;
        if (parent.Children.IndexOf(DetailFacts) == parent.Children.IndexOf(after) + 1) return;
        parent.Children.Remove(DetailFacts);
        parent.Children.Insert(parent.Children.IndexOf(after) + 1, DetailFacts);
    }

    /// <summary>A film's own words on its first screen: the line in capitals, the right column's summary, cast and copy.</summary>
    private void RenderFilmFront(MediaItem item)
    {
        if (item.Type != "Movie") { DetailKicker.Text = ""; return; }
        DetailKicker.Text = FilmFront.Kicker(item)?.ToUpper(Lang.Culture) ?? "";
        DetailAsideOverview.Text = _overview;
        // Three of its cast, one a line, each to their page.
        var cast = item.CastPeople.Take(3).ToList();
        DetailStarring.Children.Clear();
        foreach (var person in cast)
        {
            var name = new Button
            {
                // A name longer than its column ends with « … », rather than cut.
                Style = (Style)FindResource("Quiet"), Content = new TextBlock { Text = person.Name, TextTrimming = TextTrimming.CharacterEllipsis }, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Text"),
                HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0), ToolTip = L($"Les titres {Elision.De(person.Name)} dans ta bibliothèque", $"Titles with {person.Name} in your library"),
            };
            System.Windows.Automation.AutomationProperties.SetName(name, person.Name);
            if (person.Id is { Length: > 0 }) name.Click += async (_, _) => await ShowPersonAsync(person, false);
            else name.IsEnabled = false;
            DetailStarring.Children.Add(name);
        }
        DetailStarringBlock.Visibility = cast.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RenderFilmCopy(item);
    }
    /// <summary>« Your copy »: the file's labels and size, then its tracks' languages; nothing while the file is not known.</summary>
    private void RenderFilmCopy(MediaItem item)
    {
        var copy = FilmFront.Copy(item.OwnSource);
        DetailCopyLabels.Children.Clear();
        foreach (var label in copy.Labels) DetailCopyLabels.Children.Add(FactTag(label, new Thickness(0, 0, 4, 0)));
        if (TitleStorage.Text(_detailSize) is { } size)
            DetailCopyLabels.Children.Add(new TextBlock { Text = size, FontSize = 13, Foreground = Palette.Get("TextSecondary"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(copy.Labels.Count > 0 ? 4 : 0, 0, 0, 0) });
        DetailCopyLabels.Visibility = DetailCopyLabels.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DetailCopyLanguages.Inlines.Clear();
        void Line(string label, IReadOnlyList<string> names)
        {
            if (names.Count == 0) return;
            if (DetailCopyLanguages.Inlines.Count > 0) DetailCopyLanguages.Inlines.Add(new LineBreak());
            DetailCopyLanguages.Inlines.Add(new Run(label + " "));
            DetailCopyLanguages.Inlines.Add(new Run(FilmFront.Languages(names)) { Foreground = Palette.Get("TextBody"), FontWeight = FontWeights.SemiBold });
        }
        Line(L("Audio", "Audio"), copy.Audio); Line(L("Sous-titres", "Subtitles"), copy.Subtitles);
        DetailCopyLanguages.Visibility = DetailCopyLanguages.Inlines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DetailCopyLanguages.Margin = new Thickness(0, DetailCopyLabels.Visibility == Visibility.Visible ? 8 : 0, 0, 0);
        DetailCopyBlock.Visibility = DetailCopyLabels.Visibility == Visibility.Visible || DetailCopyLanguages.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
    }
    /// <summary>A film's line of facts: genres · length · ★ rating · its age in a small outlined tag.</summary>
    private void RenderFilmFacts(MediaItem item)
    {
        var facts = FilmFront.Facts(item);
        DetailMeta.Inlines.Clear();
        void Dot() { if (DetailMeta.Inlines.Count > 0) DetailMeta.Inlines.Add(new Run("  ·  ") { Foreground = Palette.Get("Muted") }); }
        if (facts.Genres is { } genres) { Dot(); DetailMeta.Inlines.Add(new Run(genres)); }
        if (facts.Length is { } length) { Dot(); DetailMeta.Inlines.Add(new Run(length)); }
        if (facts.Rating is { } rating) { Dot(); DetailMeta.Inlines.Add(new Run("★ " + rating)); }
        if (facts.Age is { } age) { Dot(); DetailMeta.Inlines.Add(new InlineUIContainer(FactTag(age, new Thickness(0))) { BaselineAlignment = BaselineAlignment.Center }); }
        RenderFilmCopy(item);
    }
    /// <summary>A small outlined tag (« FR-12 », « 4K », « 5.1 »).</summary>
    private static Border FactTag(string text, Thickness margin) => new()
    {
        BorderBrush = Palette.Get("HairlineStrong"), BorderThickness = new Thickness(1), CornerRadius = Palette.Small, Padding = new Thickness(4, 0, 4, 0), Margin = margin,
        VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true,
        Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Palette.Get("TextSecondary") },
    };

    /// <summary>
    /// The veils of a film and of a series, made once: the shade under its text, then the soft slopes from the left and from
    /// the top and bottom with the grain over them, one picture at the screen's own pixels (FilmFront.Veils). Gradients of 97 stops
    /// made every title page of the session cost ~100 ms more on the window's thread, and each full layer over the picture
    /// (a slope stretched, the grain tiled) cost a software renderer ~30 ms more (smoothness check, 2026-12-10).
    /// </summary>
    private void BuildSoftVeils()
    {
        if (_filmVeils is not null) return;
        _filmShade = ShadeLayer(Corner(FilmFront.ShadeVeil, FilmFront.ShadeWidth / 4, FilmFront.ShadeHeight / 4), FilmFront.ShadeWidth, FilmFront.ShadeHeight, FilmFront.DefaultStrength);
        _filmShade.HorizontalAlignment = HorizontalAlignment.Right; _filmShade.VerticalAlignment = VerticalAlignment.Bottom;
        _seriesShade = ShadeLayer(Oval(SeriesFront.ShadeVeil, SeriesFront.ShadeAcross / 2, SeriesFront.ShadeDown / 2), 2 * SeriesFront.ShadeAcross, 2 * SeriesFront.ShadeDown, SeriesFront.ShadeLeast);
        _seriesShade.HorizontalAlignment = HorizontalAlignment.Left; _seriesShade.VerticalAlignment = VerticalAlignment.Top;
        _filmLeftShade = ShadeLayer(Oval(FilmLeftShade.Veil, FilmLeftShade.Width / 4, FilmLeftShade.Height / 4), FilmLeftShade.Width, FilmLeftShade.Height, 0);
        _filmLeftShade.HorizontalAlignment = HorizontalAlignment.Left; _filmLeftShade.VerticalAlignment = VerticalAlignment.Top; _filmLeftShade.Visibility = Visibility.Collapsed;
        _filmVeils = new((width, height, _) => FilmFront.Veils(width, height));
        _seriesVeils = new((width, height, scale) => SeriesFront.Veils(width, height, width / scale));
        foreach (var veils in new[] { _filmVeils, _seriesVeils }) { RenderOptions.SetBitmapScalingMode(veils.Layer, BitmapScalingMode.NearestNeighbor); SoftVeils.Children.Add(veils.Layer); }
        SoftVeils.SizeChanged += (_, _) => PaintVeils();
        DpiChanged += (_, _) => PaintVeils();
        SoftVeils.Children.Insert(0, _filmShade); SoftVeils.Children.Insert(1, _seriesShade); SoftVeils.Children.Insert(2, _filmLeftShade);
    }
    private static Border ShadeLayer(BitmapSource picture, double width, double height, double strength)
    {
        var ink = new ImageBrush(picture) { Stretch = Stretch.Fill }; ink.Freeze();
        var shade = new Border { Background = ink, Width = width, Height = height, Opacity = strength, Tag = strength, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(shade, BitmapScalingMode.Linear);
        return shade;
    }
    /// <summary>
    /// The veils' picture at the page's size in pixels of the screen, made again when that size changes: during a resize,
    /// the last one stretched to fit, made again at most every 150 ms and once the window rests. A film's and a series' are
    /// each kept: from one page to the other, nothing to draw again.
    /// </summary>
    private void PaintVeils()
    {
        if (_filmVeils is null || _seriesVeils is null) return;
        var veils = SeriesPage ? _seriesVeils : _filmVeils;
        _filmVeils.Layer.Visibility = SeriesPage ? Visibility.Collapsed : Visibility.Visible;
        _seriesVeils.Layer.Visibility = _seriesShade!.Visibility = SeriesPage ? Visibility.Visible : Visibility.Collapsed;
        Paint(veils, SoftVeils);
    }
    /// <summary>One page's veils at the size of <paramref name="room"/>, the picture they lie on.</summary>
    private void Paint(VeilLayer veils, FrameworkElement room)
    {
        if (room.ActualWidth < 1 || room.ActualHeight < 1) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var size = ((int)Math.Round(room.ActualWidth * dpi.DpiScaleX), (int)Math.Round(room.ActualHeight * dpi.DpiScaleY), dpi.DpiScaleX, veils.Place);
        if (veils.Size == size) return;
        if (veils.Size is not null && Environment.TickCount64 - veils.At < 150)
        {
            veils.Later ??= new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => { veils.Later!.Stop(); Paint(veils, room); }, Dispatcher);
            veils.Later.Stop(); veils.Later.Start(); return;
        }
        veils.Later?.Stop(); veils.At = Environment.TickCount64; veils.Size = size;
        var (width, height, scale, _) = size;
        var picture = BitmapSource.Create(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32, null, veils.Draw(width, height, scale), width * 4);
        picture.Freeze();
        var brush = new ImageBrush(picture) { Stretch = Stretch.Fill };
        brush.Freeze();
        veils.Layer.Background = brush;
    }
    /// <summary>A film's shade: black around the bottom right corner, its alpha by the distance to that corner (1 at the box's edges).</summary>
    private static BitmapSource Corner(Func<double, double> veil, double width, double height) => Shadow(veil, width, height, (x, y) => (1 - x, 1 - y));
    /// <summary>A series' shade: a black oval, its alpha by the distance to its centre (1 at the box's edges).</summary>
    private static BitmapSource Oval(Func<double, double> veil, double width, double height) => Shadow(veil, width, height, (x, y) => (2 * x - 1, 2 * y - 1));
    private static BitmapSource Shadow(Func<double, double> veil, double width, double height, Func<double, double, (double X, double Y)> from)
    {
        int w = (int)width, h = (int)height; var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var (u, v) = from((x + .5) / w, (y + .5) / h);
                pixels[(y * w + x) * 4 + 3] = (byte)Math.Round(Math.Clamp(veil(Math.Min(1, Math.Sqrt(u * u + v * v))), 0, 1) * 255);
            }
        var picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
        picture.Freeze(); return picture;
    }
    private static readonly ConditionalWeakTable<BitmapSource, StrongBox<bool>> DarkLogos = new();
    /// <summary>The logo as it can be read over a dark picture (the banner's), worked out off the window's thread: a black one went on it.</summary>
    private static Task<BitmapSource?> ReadableLogoAsync(BitmapSource? logo) =>
        logo is not { IsFrozen: true } ? Task.FromResult(logo) : Task.Run(() => (BitmapSource?)(DarkLogo(logo) ? LiftedLogo(logo) : logo));
    /// <summary>A logo too dark for the black veils under it (FilmFront.DarkLogo), read on a copy at most 256 wide, once per logo.</summary>
    private static bool DarkLogo(BitmapSource logo) => DarkLogos.GetValue(logo, image =>
    {
        try
        {
            var scale = Math.Min(1, 256d / image.PixelWidth);
            BitmapSource small = scale < 1 ? new TransformedBitmap(image, new ScaleTransform(scale, scale)) : image;
            var formatted = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            var bytes = new byte[formatted.PixelWidth * formatted.PixelHeight * 4]; formatted.CopyPixels(bytes, formatted.PixelWidth * 4, 0);
            return new StrongBox<bool>(FilmFront.DarkLogo(bytes, formatted.PixelWidth, formatted.PixelHeight, premultiplied: false));
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or System.IO.IOException) { return new StrongBox<bool>(false); }
    }).Value;
    private static readonly ConditionalWeakTable<BitmapSource, BitmapSource> LiftedLogos = new();
    /// <summary>The logo with its nearly black parts lightened, their colour kept (FilmFront.LiftDark), once per logo.</summary>
    private static BitmapSource LiftedLogo(BitmapSource logo) => LiftedLogos.GetValue(logo, image =>
    {
        try
        {
            var formatted = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
            int width = formatted.PixelWidth, height = formatted.PixelHeight; var bytes = new byte[width * height * 4];
            formatted.CopyPixels(bytes, width * 4, 0);
            FilmFront.LiftDark(bytes, premultiplied: true);
            var white = BitmapSource.Create(width, height, image.DpiX, image.DpiY, PixelFormats.Pbgra32, null, bytes, width * 4);
            white.Freeze(); return white;
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or System.IO.IOException) { return image; }
    });

    private sealed record FilmPixels(byte[] Bgra, int Width, int Height);
    private static readonly ConditionalWeakTable<BitmapSource, FilmPixels> MeasuredPictures = new();
    /// <summary>The small copy of a picture its shade is measured on, once per picture.</summary>
    private static FilmPixels Pixels(BitmapSource picture) => MeasuredPictures.GetValue(picture, image =>
    {
        var scale = Math.Min(1, FilmFront.MeasureWidth / (double)image.PixelWidth);
        BitmapSource small = scale < 1 ? new TransformedBitmap(image, new ScaleTransform(scale, scale)) : image;
        var formatted = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[formatted.PixelWidth * formatted.PixelHeight * 4]; formatted.CopyPixels(bytes, formatted.PixelWidth * 4, 0);
        return new FilmPixels(bytes, formatted.PixelWidth, formatted.PixelHeight);
    });
    private bool _shadeWaiting;
    /// <summary>The shade's strength measured again (a new picture, a new size of the page, of a film's column or of a series' text), once the layout settles.</summary>
    private void MeasureShade(bool fade = false)
    {
        if (!FilmPage && !SeriesPage || _shadeWaiting) return;
        _shadeWaiting = true;
        _ = Dispatcher.BeginInvoke(() => { _shadeWaiting = false; ApplyShade(fade); }, DispatcherPriority.Background);
    }
    private int _shadeTurn;
    /// <summary>
    /// The picture's pixels read and the shade's strength worked out away from the window's thread (a frozen picture: the
    /// cache's), so that the page opens without waiting for it; the shade fades to it when it is known.
    /// </summary>
    private async void ApplyShade(bool fade)
    {
        // A narrow film page: its summary is on the left, and so is its shade, over the buttons.
        var narrow = FilmPage && !FilmColumn;
        var place = SeriesPage ? _seriesPlace : null; var shade = place is not null ? _seriesShade : narrow ? _filmLeftShade : FilmPage ? _filmShade : null;
        if (shade is null || DetailBackdrop.Source is not BitmapSource picture || DetailHero.ActualWidth < 1) return;
        double width = DetailHero.ActualWidth, height = DetailBackdrop.ActualHeight > 0 ? DetailBackdrop.ActualHeight : DetailHero.ActualHeight;
        var aside = DetailAside.ActualHeight > 0 ? DetailAside.ActualHeight : 320;
        double right = width - FilmFront.AsideMargin, bottom = DetailHero.ActualHeight - FilmFront.AsideMargin;
        var words = _seriesWords; var left = narrow ? DetailHeroText.Margin.Left : DetailBody.Margin.Left;
        // Where its lines are laid, whatever slides them in as the page opens.
        double At(Visual line) => VisualTreeHelper.GetOffset(DetailHeroText).Y + VisualTreeHelper.GetOffset(line).Y;
        double facts = At(DetailMeta), buttons = At(DetailActions), over = DetailActions.Margin.Top;
        if (narrow) shade.Margin = new Thickness(FilmLeftShade.Left(left), FilmLeftShade.Top(buttons), 0, 0);
        double Measure()
        {
            try
            {
                var pixels = Pixels(picture);
                // A series' picture keeps its top left corner in its place: WPF centres none of it.
                if (place is not null) return SeriesFront.Strength(pixels.Bgra, pixels.Width, pixels.Height, width, DetailHero.ActualHeight, left, words.Top, words.Bottom, place.Buttons, middle: false);
                if (narrow) return FilmLeftShade.Strength(pixels.Bgra, pixels.Width, pixels.Height, width, height, left, facts, buttons - over, buttons);
                return FilmFront.Strength(pixels.Bgra, pixels.Width, pixels.Height, width, height, right - FilmFront.AsideWidth, bottom - aside, right, bottom);
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or System.IO.IOException) { return place is not null ? SeriesFront.ShadeLeast : narrow ? 0 : FilmFront.DefaultStrength; }
        }
        var turn = ++_shadeTurn;
        var strength = picture.IsFrozen ? await Task.Run(Measure) : Measure();
        // A newer measure, another page or another picture since: theirs counts.
        if (turn != _shadeTurn || (place is not null ? !SeriesPage : !FilmPage || narrow == FilmColumn) || !ReferenceEquals(DetailBackdrop.Source, picture)) return;
        if (shade.Tag is double set && Math.Abs(strength - set) < .005 && Math.Abs(shade.Opacity - strength) < .005) return;
        shade.Tag = strength;
        Motion.Fade(shade, strength, fade ? Motion.Banner : 0, null, Motion.Soft);
    }
    private void DetailAside_SizeChanged(object sender, SizeChangedEventArgs e) { if (e.HeightChanged) MeasureShade(); }

    /// <summary>« Ends at 23:12 » in Lecture follows the clock while a film's page is open.</summary>
    private DispatcherTimer? _filmClock;
    private void FollowFilmClock()
    {
        _filmClock ??= CreateFilmClock();
        if (FilmPage) _filmClock.Start(); else _filmClock.Stop();
    }
    private DispatcherTimer CreateFilmClock()
    {
        var clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
        clock.Tick += (_, _) =>
        {
            if (!FilmPage || DetailOverlay.Visibility != Visibility.Visible) { clock.Stop(); return; }
            if (_detail is { } item && FilmPlayDetail(item) != _filmPlayDetail) ShowDetailPlayLabel(item);
        };
        return clock;
    }
    /// <summary>What Lecture says under its word last time: drawn again only when the minute changed.</summary>
    private string? _filmPlayDetail;
    /// <summary>Under Lecture: the time left of a film begun, else when it would end (its length when that is not known).</summary>
    private string? FilmPlayDetail(MediaItem item)
    {
        var resume = item.Resumable && _settings.RememberPosition;
        if (resume && !InGroup) return MediaQuality.Left(item);
        if (resume) return item.DurationLabel is { Length: > 0 } length ? length : null;
        return MediaQuality.EndsAt(item, DateTime.Now, resume: false) ?? (item.DurationLabel is { Length: > 0 } whole ? whole : null);
    }
}
