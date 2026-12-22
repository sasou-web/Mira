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
/// A film's first screen, « La une allégée » (ogsas, 2026-12-10, films only: a series' page is as it was): its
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
    /// <summary>A series' look of the shared elements, read from MainWindow.xaml once, to put back after a film.</summary>
    private (Thickness Text, Thickness Logo, double LogoHeight, double LogoWidth, double Tagline, double TaglineLine, Brush TaglineInk, double TaglineWidth, Thickness TaglineMargin, Thickness Actions)? _seriesFront;
    private Border? _filmShade;
    private Border? _filmVeils;
    private (int Width, int Height, double Scale)? _filmVeilsSize;
    private long _filmVeilsAt;
    private DispatcherTimer? _filmVeilsLater;
    /// <summary>The shade's strength for the picture shown (<see cref="FilmFront.Strength"/>).</summary>
    private double _filmShadeStrength = FilmFront.DefaultStrength;

    /// <summary>The page's shared elements shaped for a film (wide or narrow, tall or short) or as they are for a series.</summary>
    private void ShapeDetailFront()
    {
        _seriesFront ??= (DetailHeroText.Margin, DetailLogo.Margin, DetailLogo.MaxHeight, DetailLogo.MaxWidth, DetailTagline.FontSize, DetailTagline.LineHeight, DetailTagline.Foreground, DetailTagline.MaxWidth, DetailTagline.Margin, DetailActions.Margin);
        var series = _seriesFront.Value;
        var film = FilmPage; var column = FilmColumn; var small = film && DetailPageHeight < FilmFront.ShortHeight;
        SeriesVeilLeft.Visibility = SeriesVeilBottom.Visibility = film ? Visibility.Collapsed : Visibility.Visible;
        FilmVeils.Visibility = film ? Visibility.Visible : Visibility.Collapsed;
        if (film) BuildFilmVeils();
        if (_filmShade is not null) _filmShade.Visibility = column ? Visibility.Visible : Visibility.Collapsed;
        DetailAside.Visibility = column ? Visibility.Visible : Visibility.Collapsed;
        DetailKicker.Visibility = film && DetailKicker.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DetailKicker.Margin = new Thickness(0, 0, 0, small ? 12 : 16);
        DetailLogo.Margin = film ? new Thickness(0) : series.Logo;
        DetailLogo.MaxHeight = !film ? series.LogoHeight : small ? 92 : 112;
        DetailLogo.MaxWidth = !film ? series.LogoWidth : small ? 520 : 640;
        DetailTitle.FontSize = small ? 53 : 68; DetailTitle.LineHeight = small ? 56 : 70; DetailTitle.MaxHeight = small ? 115 : 145;
        // The tagline: 24/32 in Text over three lines at most (18/25 over two on a short window); a series' as it was.
        DetailTagline.FontSize = !film ? series.Tagline : small ? 18 : 24;
        DetailTagline.LineHeight = !film ? series.TaglineLine : small ? 25 : 32;
        DetailTagline.Foreground = film ? Palette.Get("Text") : series.TaglineInk;
        DetailTagline.MaxWidth = film ? 610 : series.TaglineWidth;
        DetailTagline.MaxHeight = film ? (small ? 2 * 25 : 3 * 32) : double.PositiveInfinity;
        DetailTagline.TextTrimming = film ? TextTrimming.WordEllipsis : TextTrimming.None;
        DetailTagline.Margin = film ? new Thickness(0, small ? 16 : 24, 0, 0) : series.TaglineMargin;
        DetailMeta.Margin = new Thickness(1, 16, 0, 0);
        // The summary under the facts: a series' as it was, a narrow film's on two lines, none beside a film's column.
        DetailOverview.Visibility = column ? Visibility.Collapsed : Visibility.Visible;
        if (!double.IsPositiveInfinity(DetailOverview.MaxHeight)) DetailOverview.MaxHeight = OverviewClamp;
        if (column) DetailOverviewMore.Visibility = Visibility.Collapsed;
        DetailActions.Margin = film ? new Thickness(0, 24, 0, 0) : series.Actions;
        PlaceAnimeLine();
        ShowOverviewMore();
    }
    /// <summary>
    /// Where the two columns sit: the buttons' bottom on the right column's, 44 px above the picture's (the progress line
    /// under them when it shows); the left column kept clear of the right one.
    /// </summary>
    private void PlaceFilmFront()
    {
        if (_seriesFront is not { } series) return;
        // A series' name and summary stop before the line « My list » when it has the right side (MainWindow.AnimeTitle.cs).
        if (!FilmPage) { DetailHeroText.Margin = SeriesListColumn ? new Thickness(series.Text.Left, series.Text.Top, FilmFront.AsideMargin + FilmFront.AsideWidth + 40, series.Text.Bottom) : series.Text; return; }
        var progress = DetailProgress.Visibility == Visibility.Collapsed ? 0 : DetailProgress.Margin.Top + DetailProgress.Height;
        var right = FilmColumn ? FilmFront.AsideMargin + FilmFront.AsideWidth + 40 : series.Text.Right;
        DetailHeroText.Margin = new Thickness(series.Text.Left, 0, right, Math.Max(0, FilmFront.AsideMargin - progress));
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
        DetailAsideOverview.Text = DetailOverview.Text;
        // Three of its cast, one a line, each to their page.
        var cast = item.CastPeople.Take(3).ToList();
        DetailStarring.Children.Clear();
        foreach (var person in cast)
        {
            var name = new Button
            {
                Style = (Style)FindResource("Quiet"), Content = person.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Text"),
                HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0), ToolTip = L($"Les titres de {person.Name} dans ta bibliothèque", $"Titles with {person.Name} in your library"),
            };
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
    /// A film's veils, made once: the shade under the column, then the soft slopes from the left and from the top and
    /// bottom with the grain over them, one picture at the screen's own pixels (FilmFront.Veils). Gradients of 97 stops
    /// made every title page of the session cost ~100 ms more on the window's thread, and each full layer over the picture
    /// (a slope stretched, the grain tiled) cost a software renderer ~30 ms more (smoothness check, 2026-12-10).
    /// </summary>
    private void BuildFilmVeils()
    {
        if (_filmShade is not null) return;
        var corner = new ImageBrush(Corner(FilmFront.ShadeVeil, FilmFront.ShadeWidth / 4, FilmFront.ShadeHeight / 4)) { Stretch = Stretch.Fill };
        corner.Freeze();
        _filmShade = new Border { Background = corner, Width = FilmFront.ShadeWidth, Height = FilmFront.ShadeHeight, Opacity = _filmShadeStrength, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        RenderOptions.SetBitmapScalingMode(_filmShade, BitmapScalingMode.Linear);
        FilmVeils.Children.Add(_filmShade);
        _filmVeils = new Border();
        RenderOptions.SetBitmapScalingMode(_filmVeils, BitmapScalingMode.NearestNeighbor);
        FilmVeils.Children.Add(_filmVeils);
        FilmVeils.SizeChanged += (_, _) => PaintFilmVeils();
        DpiChanged += (_, _) => PaintFilmVeils();
    }
    /// <summary>
    /// The veils' picture at the page's size in pixels of the screen, made again when that size changes: during a resize,
    /// the last one stretched to fit, made again at most every 150 ms and once the window rests.
    /// </summary>
    private void PaintFilmVeils()
    {
        if (_filmVeils is null || FilmVeils.ActualWidth < 1 || FilmVeils.ActualHeight < 1) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var size = ((int)Math.Round(FilmVeils.ActualWidth * dpi.DpiScaleX), (int)Math.Round(FilmVeils.ActualHeight * dpi.DpiScaleY), dpi.DpiScaleX);
        if (_filmVeilsSize == size) return;
        if (_filmVeilsSize is not null && Environment.TickCount64 - _filmVeilsAt < 150)
        {
            _filmVeilsLater ??= new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => { _filmVeilsLater!.Stop(); PaintFilmVeils(); }, Dispatcher);
            _filmVeilsLater.Stop(); _filmVeilsLater.Start(); return;
        }
        _filmVeilsLater?.Stop(); _filmVeilsAt = Environment.TickCount64; _filmVeilsSize = size;
        var (width, height, _) = size;
        var picture = BitmapSource.Create(width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32, null, FilmFront.Veils(width, height), width * 4);
        picture.Freeze();
        var brush = new ImageBrush(picture) { Stretch = Stretch.Fill };
        brush.Freeze();
        _filmVeils.Background = brush;
    }
    /// <summary>The shade: black around the bottom right corner, its alpha by the distance to that corner (1 at the box's edges).</summary>
    private static BitmapSource Corner(Func<double, double> veil, double width, double height)
    {
        int w = (int)width, h = (int)height; var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                double u = 1 - (x + .5) / w, v = 1 - (y + .5) / h;
                pixels[(y * w + x) * 4 + 3] = (byte)Math.Round(Math.Clamp(veil(Math.Min(1, Math.Sqrt(u * u + v * v))), 0, 1) * 255);
            }
        var picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
        picture.Freeze(); return picture;
    }
    private static readonly ConditionalWeakTable<BitmapSource, StrongBox<bool>> DarkLogos = new();
    /// <summary>A film's logo too dark for its black veils (FilmFront.DarkLogo), read on a copy at most 256 wide, once per logo.</summary>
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
    private bool _filmShadeWaiting;
    /// <summary>The shade's strength measured again (a new picture, a new size of the page or of the column), once the layout settles.</summary>
    private void MeasureFilmShade(bool fade = false)
    {
        if (!FilmPage || _filmShadeWaiting) return;
        _filmShadeWaiting = true;
        _ = Dispatcher.BeginInvoke(() => { _filmShadeWaiting = false; ApplyFilmShade(fade); }, DispatcherPriority.Background);
    }
    private int _filmShadeTurn;
    /// <summary>
    /// The picture's pixels read and the shade's strength worked out away from the window's thread (a frozen picture: the
    /// cache's), so that a film's page opens without waiting for it; the shade fades to it when it is known.
    /// </summary>
    private async void ApplyFilmShade(bool fade)
    {
        if (!FilmPage || _filmShade is null || DetailBackdrop.Source is not BitmapSource picture || DetailHero.ActualWidth < 1) return;
        double width = DetailHero.ActualWidth, height = DetailBackdrop.ActualHeight > 0 ? DetailBackdrop.ActualHeight : DetailHero.ActualHeight;
        var aside = DetailAside.ActualHeight > 0 ? DetailAside.ActualHeight : 320;
        double right = width - FilmFront.AsideMargin, bottom = DetailHero.ActualHeight - FilmFront.AsideMargin;
        double Measure()
        {
            try
            {
                var pixels = MeasuredPictures.GetValue(picture, image =>
                {
                    var scale = Math.Min(1, FilmFront.MeasureWidth / (double)image.PixelWidth);
                    BitmapSource small = scale < 1 ? new TransformedBitmap(image, new ScaleTransform(scale, scale)) : image;
                    var formatted = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
                    var bytes = new byte[formatted.PixelWidth * formatted.PixelHeight * 4]; formatted.CopyPixels(bytes, formatted.PixelWidth * 4, 0);
                    return new FilmPixels(bytes, formatted.PixelWidth, formatted.PixelHeight);
                });
                return FilmFront.Strength(pixels.Bgra, pixels.Width, pixels.Height, width, height, right - FilmFront.AsideWidth, bottom - aside, right, bottom);
            }
            catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or System.IO.IOException) { return FilmFront.DefaultStrength; }
        }
        var turn = ++_filmShadeTurn;
        var strength = picture.IsFrozen ? await Task.Run(Measure) : Measure();
        // A newer measure, another page or another picture since: theirs counts.
        if (turn != _filmShadeTurn || !FilmPage || !ReferenceEquals(DetailBackdrop.Source, picture)) return;
        if (Math.Abs(strength - _filmShadeStrength) < .005 && Math.Abs(_filmShade.Opacity - strength) < .005) return;
        _filmShadeStrength = strength;
        Motion.Fade(_filmShade, strength, fade ? Motion.Banner : 0, null, Motion.Soft);
    }
    private void DetailAside_SizeChanged(object sender, SizeChangedEventArgs e) { if (e.HeightChanged) MeasureFilmShade(); }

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
