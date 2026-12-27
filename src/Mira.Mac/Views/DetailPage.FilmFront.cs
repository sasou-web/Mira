using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Mira.Core;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// A film's first screen, « La une allégée », as on Windows (MainWindow.FilmFront.cs; ogsas, 2026-12-10; a series' is in DetailPage.SeriesFront.cs, an episode's page is as it was):
/// its directors and year in spaced capitals over its logo, a larger tagline, its facts without the year or the file,
/// « Ends at » in Lecture; on a wide window a column on the right (summary, three of its cast, its copy) under a shade
/// dosed for its picture; soft veils and a fine grain against banding; the picture 68 px short of the window.
/// </summary>
public sealed partial class DetailPage
{
    /// <summary>This page is a film's, laid out as « La une ».</summary>
    internal bool Film => _item.Type == "Movie";
    /// <summary>Wide enough for the right column (<see cref="FilmFront.ColumnWidth"/>), as laid out last.</summary>
    private bool _column;
    /// <summary>Lower than <see cref="FilmFront.ShortHeight"/>: a smaller logo, title and tagline.</summary>
    private bool _short;
    private Border? _shade;
    /// <summary>A film's shade under its facts and its summary, when the page is too narrow for the right column (<see cref="FilmLeftShade"/>).</summary>
    private Border? _leftShade;
    /// <summary>A film's line of facts, the top of what <see cref="_leftShade"/> keeps readable.</summary>
    private Control? _filmFacts;
    private Rectangle? _grain;
    private readonly StackPanel _aside = new()
    {
        Width = FilmFront.AsideWidth, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, FilmFront.AsideMargin, FilmFront.AsideMargin), IsVisible = false, Effect = Ui.ShadowText,
    };
    /// <summary>For the self-check: the right column on screen.</summary>
    public bool FilmColumnShown => _aside.IsVisible;
    /// <summary>The line the page shows first, over a film's title (« A FILM BY … · 1976 »): what the self-check reads.</summary>
    public string? FilmKickerShown => Film && _top.Children.FirstOrDefault() is TextBlock { IsVisible: true } first ? first.Text : null;

    /// <summary>A film's veils over its picture: soft slopes from the left and from the top and bottom, the shade under the column, the grain.</summary>
    private void AddFilmVeils()
    {
        _veils.Children.Add(new Border { Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = Stops(FilmFront.LeftVeil) }, IsHitTestVisible = false });
        _shade = new Border
        {
            Width = FilmFront.ShadeWidth, Height = FilmFront.ShadeHeight, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, IsVisible = false, Opacity = FilmFront.DefaultStrength,
            Background = new RadialGradientBrush
            {
                Center = new RelativePoint(1, 1, RelativeUnit.Relative), GradientOrigin = new RelativePoint(1, 1, RelativeUnit.Relative),
                RadiusX = RelativeScalar.Parse("100%"), RadiusY = RelativeScalar.Parse("100%"), GradientStops = Stops(FilmFront.ShadeVeil),
            },
            Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Banner) }],
        };
        _veils.Children.Add(_shade);
        _leftShade = new Border
        {
            Width = FilmLeftShade.Width, Height = FilmLeftShade.Height, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, IsVisible = false, Opacity = 0,
            Background = new RadialGradientBrush { RadiusX = RelativeScalar.Parse("50%"), RadiusY = RelativeScalar.Parse("50%"), GradientStops = Stops(FilmLeftShade.Veil) },
            Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Banner) }],
        };
        _veils.Children.Add(_leftShade);
        _veils.Children.Add(new Border { Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = Stops(FilmFront.VerticalVeil) }, IsHitTestVisible = false });
        AddGrain();
    }
    /// <summary>A slope as black of more or less, by its place along the gradient.</summary>
    internal static GradientStops Stops(Func<double, double> veil)
    {
        var stops = new GradientStops();
        foreach (var (offset, alpha) in FilmFront.Stops(veil)) stops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(alpha * 255), 0, 0, 0), offset));
        return stops;
    }
    private void AddGrain()
    {
        _grain = new Rectangle { IsHitTestVisible = false };
        RenderOptions.SetBitmapInterpolationMode(_grain, BitmapInterpolationMode.None);
        _veils.Children.Add(_grain);
        AttachedToVisualTree += (_, _) => PaintGrain();
    }
    /// <summary>The grain's tile at the screen's own pixels: one grain pixel to one pixel of the screen.</summary>
    private void PaintGrain()
    {
        if (_grain is not null) _grain.Fill = GrainTile(TopLevel.GetTopLevel(this)?.RenderScaling ?? 2);
    }
    internal static ImageBrush GrainTile(double scale)
    {
        const int size = 256;
        var pixels = FilmFront.Grain(size);
        var tile = new WriteableBitmap(new PixelSize(size, size), new Vector(96 * scale, 96 * scale), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var frame = tile.Lock())
            for (var row = 0; row < size; row++) System.Runtime.InteropServices.Marshal.Copy(pixels, row * size * 4, frame.Address + row * frame.RowBytes, size * 4);
        return new ImageBrush(tile) { TileMode = TileMode.Tile, Stretch = Stretch.None, DestinationRect = new RelativeRect(0, 0, size / scale, size / scale, RelativeUnit.Absolute) };
    }

    /// <summary>The page's layout for its size, drawn again when a film crosses a threshold (its column comes or goes, a short window).</summary>
    private void FitFilmFront(Size size)
    {
        if (!Film) return;
        var column = size.Width >= FilmFront.ColumnWidth; var low = size.Height > 0 && size.Height < FilmFront.ShortHeight;
        if (column != _column || low != _short) { _column = column; _short = low; RenderTop(); }
        MeasureShade();
    }

    /// <summary>The name of a film or an episode without a logo, at its largest.</summary>
    private double PlainNameMost => Film && _short ? 53 : 68;
    /// <summary>
    /// That name on two lines at most, as on Windows: smaller only when they cannot hold it at the text's width (48 letters at
    /// 1280 × 800 took three). A series' follows its page (<see cref="SizeTitle"/>).
    /// </summary>
    private void SizePlainName()
    {
        if (_titleShown?.Children.FirstOrDefault() is not TextBlock name) return;
        var wide = Math.Min(name.MaxWidth, Math.Max(1, PageWidth - _top.Margin.Left - _top.Margin.Right));
        name.FontSize = SeriesFront.NameSize(double.PositiveInfinity, size =>
        {
            var copy = new TextBlock { Text = name.Text, FontFamily = _top.GetValue(TextElement.FontFamilyProperty), FontSize = size, FontWeight = name.FontWeight, TextWrapping = TextWrapping.Wrap };
            copy.Measure(new Size(wide, double.PositiveInfinity)); return (copy.TextLayout.TextLines.Count, copy.DesiredSize.Height);
        }, PlainNameMost);
    }

    /// <summary>« A FILM BY MARTIN SCORSESE · 1976 »: 12 Bold, spaced 0.14 em; null without a director nor a year.</summary>
    private Control? FilmKicker() => FilmFront.Kicker(_item) is { } kicker
        ? new TextBlock { Text = kicker.ToUpper(Lang.Culture), FontSize = 12, FontWeight = FontWeight.Bold, LetterSpacing = 12 * .14, Foreground = Ui.Ink, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, _short ? 12 : 16) }
        : null;
    /// <summary>A film's tagline (24/32 in Ink, three lines at most; 18/25 over two on a short window) and its facts.</summary>
    private void AddFilmWords(Action<Control> add)
    {
        if (_item.Taglines?.Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) is { } tagline)
            add(new ClampedText { Text = tagline, FontSize = _short ? 18 : 24, LineHeight = _short ? 25 : 32, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, TextWrapping = TextWrapping.Wrap, MaxLines = _short ? 2 : 3, TextTrimming = TextTrimming.WordEllipsis, MaxWidth = 610, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, _short ? 16 : 24, 0, 0) });
        var facts = FilmFront.Facts(_item);
        var line = new TextBlock { FontSize = 14, Foreground = Ui.TextSecondary, Margin = new Thickness(1, 16, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        void Dot() { if (line.Inlines!.Count > 0) line.Inlines.Add(new Run("  ·  ") { Foreground = Ui.Muted }); }
        if (facts.Genres is { } genres) { Dot(); line.Inlines!.Add(new Run(genres)); }
        if (facts.Length is { } length) { Dot(); line.Inlines!.Add(new Run(length)); }
        if (facts.Rating is { } rating) { Dot(); line.Inlines!.Add(new Run("★ " + rating)); }
        if (facts.Age is { } age) { Dot(); line.Inlines!.Add(new InlineUIContainer(FactTag(age, default)) { BaselineAlignment = BaselineAlignment.Center }); }
        add(line); _filmFacts = line;
    }
    /// <summary>A small outlined tag (« FR-12 », « 4K », « 5.1 »), as Windows'.</summary>
    private static Border FactTag(string text, Thickness margin) => new()
    {
        BorderBrush = Ui.HairlineStrong, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusSmall, Padding = new Thickness(4, 0, 4, 0), Margin = margin, VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeight.Bold, Foreground = Ui.TextSecondary },
    };
    /// <summary>« STARRING », « YOUR COPY »: 11 Bold capitals, spaced as the line over the logo.</summary>
    private static TextBlock AsideLabel(string text) => new() { Text = text, FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 11 * .14, Foreground = Ui.TextSecondary };
    private static Border AsideRule() => new() { Height = 1, Background = Ui.Hairline, Margin = new Thickness(0, 16, 0, 12) };

    /// <summary>The right column: its summary on four lines (« Read more »), three of its cast, its copy; hidden on a narrow window.</summary>
    private void RenderAside(string summary, bool none)
    {
        _aside.Children.Clear();
        _aside.IsVisible = Film && _column;
        if (Film && _shade is not null && _leftShade is not null) (_shade.IsVisible, _leftShade.IsVisible) = (_aside.IsVisible, !_aside.IsVisible);
        if (!_aside.IsVisible) return;
        const int lines = 4;
        var overview = new ClampedText { Text = summary, Opacity = none && !_detailsRead ? 0 : 1, FontSize = 16, LineHeight = 26, Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap, MaxLines = lines, TextTrimming = TextTrimming.WordEllipsis };
        _aside.Children.Add(overview); OpensSummary(overview);
        var more = MoreButton(new Thickness(0, 4, 0, 0));
        var whole = new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, FontSize = 16, LineHeight = 26 };
        var clamped = new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, FontSize = 16, LineHeight = 26, MaxLines = lines };
        whole.Measure(new Size(FilmFront.AsideWidth, double.PositiveInfinity)); clamped.Measure(new Size(FilmFront.AsideWidth, double.PositiveInfinity));
        more.IsVisible = whole.DesiredSize.Height > clamped.DesiredSize.Height + 1; MarkSummary(overview);
        _aside.Children.Add(more);
        var cast = _item.CastPeople.Take(3).ToList();
        if (cast.Count > 0)
        {
            _aside.Children.Add(AsideRule()); _aside.Children.Add(AsideLabel(L("AVEC", "STARRING")));
            var names = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            foreach (var person in cast)
            {
                var name = new Button { Classes = { "quiet" }, Content = new TextBlock { Text = person.Name, TextTrimming = TextTrimming.CharacterEllipsis }, [Avalonia.Automation.AutomationProperties.NameProperty] = person.Name, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = person.Id is { Length: > 0 } };
                ToolTip.SetTip(name, L($"Les titres avec {person.Name} dans ta bibliothèque", $"Titles with {person.Name} in your library"));
                name.Click += (_, _) => Shell.OpenPerson(person, false);
                names.Children.Add(name);
            }
            _aside.Children.Add(names);
        }
        var copy = FilmFront.Copy(_item.OwnSource);
        var labels = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var label in copy.Labels) labels.Children.Add(FactTag(label, new Thickness(0, 0, 4, 0)));
        if (TitleStorage.Text(_size) is { } size) labels.Children.Add(new TextBlock { Text = size, FontSize = 13, Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(copy.Labels.Count > 0 ? 4 : 0, 0, 0, 0) });
        var languages = new TextBlock { FontSize = 13, LineHeight = 20, Foreground = Ui.TextSecondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, labels.Children.Count > 0 ? 8 : 0, 0, 0) };
        void Line(string label, IReadOnlyList<string> names)
        {
            if (names.Count == 0) return;
            if (languages.Inlines!.Count > 0) languages.Inlines.Add(new LineBreak());
            languages.Inlines!.Add(new Run(label + " "));
            languages.Inlines.Add(new Run(FilmFront.Languages(names)) { Foreground = Ui.TextBody, FontWeight = FontWeight.SemiBold });
        }
        Line(L("Audio", "Audio"), copy.Audio); Line(L("Sous-titres", "Subtitles"), copy.Subtitles);
        if (labels.Children.Count == 0 && languages.Inlines!.Count == 0) return;
        _aside.Children.Add(AsideRule()); _aside.Children.Add(AsideLabel(L("TON FICHIER", "YOUR COPY")));
        if (labels.Children.Count > 0) _aside.Children.Add(labels);
        if (languages.Inlines!.Count > 0) _aside.Children.Add(languages);
    }
    /// <summary>The left column's bottom: the buttons' on the right column's, 44 above the picture's, the progress line under them when it shows.</summary>
    private Thickness FilmTopMargin()
    {
        var progress = _progressLine is { IsVisible: true } line ? line.Margin.Top + line.Height : 0;
        return new Thickness(_top.Margin.Left, 0, _column ? FilmFront.AsideMargin + FilmFront.AsideWidth + 40 : FilmFront.AsideMargin, Math.Max(0, FilmFront.AsideMargin - progress));
    }

    /// <summary>« Ends at 23:12 » under a film's Lecture, which follows the clock while the page is open.</summary>
    private string? FilmEnds() { _endsShown = MediaQuality.EndsAt(_item, DateTime.Now, resume: false) ?? (_item.DurationLabel is { Length: > 0 } length ? length : null); return _endsShown; }
    private string? _endsShown;
    private Avalonia.Threading.DispatcherTimer? _filmClock;
    /// <summary>The clock read every 20 s while a film's page is on screen; Lecture's words changed only when the minute did.</summary>
    private void FollowFilmClock()
    {
        if (!Film) return;
        _filmClock = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _filmClock.Tick += (_, _) => { if (_line is not null && !Resumes(_item) && MediaQuality.EndsAt(_item, DateTime.Now, resume: false) != _endsShown) ShowActions(); };
        AttachedToVisualTree += (_, _) => _filmClock.Start();
        DetachedFromVisualTree += (_, _) => _filmClock.Stop();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Bitmap, System.Runtime.CompilerServices.StrongBox<bool>> DarkLogos = new();
    /// <summary>The logo as it reads over the black veils of a title's page and of Home's banner: lightened where it is nearly black.</summary>
    internal static Bitmap Readable(Bitmap logo) => DarkLogo(logo) ? LiftedLogo(logo) : logo;
    /// <summary>A film's logo too dark for its black veils (FilmFront.DarkLogo), read on a copy at most 256 wide, once per logo.</summary>
    private static bool DarkLogo(Bitmap logo) => DarkLogos.GetValue(logo, image =>
    {
        try
        {
            var scale = Math.Min(1, 256d / image.PixelSize.Width);
            var width = Math.Max(1, (int)(image.PixelSize.Width * scale)); var height = Math.Max(1, (int)(image.PixelSize.Height * scale));
            using var small = image.CreateScaledBitmap(new PixelSize(width, height), BitmapInterpolationMode.MediumQuality);
            var stride = width * 4; var pixels = new byte[stride * height];
            unsafe { fixed (byte* start = pixels) small.CopyPixels(new PixelRect(0, 0, width, height), (nint)start, pixels.Length, stride); }
            if (small.Format is { } format && format == PixelFormat.Rgba8888)
                for (var i = 0; i + 3 < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            return new(FilmFront.DarkLogo(pixels, width, height, premultiplied: small.AlphaFormat != AlphaFormat.Unpremul));
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException) { return new(false); }
    }).Value;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Bitmap, Bitmap> LiftedLogos = new();
    /// <summary>The logo with its nearly black parts lightened, their colour kept (FilmFront.LiftDark), once per logo.</summary>
    private static Bitmap LiftedLogo(Bitmap logo) => LiftedLogos.GetValue(logo, image =>
    {
        try
        {
            int width = image.PixelSize.Width, height = image.PixelSize.Height, stride = width * 4; var pixels = new byte[stride * height];
            unsafe { fixed (byte* start = pixels) image.CopyPixels(new PixelRect(0, 0, width, height), (nint)start, pixels.Length, stride); }
            var premultiplied = image.AlphaFormat != AlphaFormat.Unpremul; var rgba = image.Format is { } format && format == PixelFormat.Rgba8888;
            if (rgba) for (var i = 0; i + 3 < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            FilmFront.LiftDark(pixels, premultiplied);
            if (rgba) for (var i = 0; i + 3 < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            unsafe { fixed (byte* start = pixels) return new Bitmap(image.Format ?? PixelFormat.Bgra8888, premultiplied ? AlphaFormat.Premul : AlphaFormat.Unpremul, (nint)start, image.PixelSize, image.Dpi, stride); }
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException) { return image; }
    });
    /// <summary>The shade's strength measured for the picture shown and the place of the text over it, once laid out.</summary>
    private void MeasureShade() => Avalonia.Threading.Dispatcher.UIThread.Post(ApplyShade, Avalonia.Threading.DispatcherPriority.Background);
    /// <summary>A small copy of a picture, 4 bytes a pixel (BGRA), for its shade to be measured on.</summary>
    internal static (byte[] Bgra, int Width, int Height) SmallPixels(Bitmap picture)
    {
        var scale = Math.Min(1, FilmFront.MeasureWidth / (double)picture.PixelSize.Width);
        var width = Math.Max(1, (int)(picture.PixelSize.Width * scale)); var height = Math.Max(1, (int)(picture.PixelSize.Height * scale));
        using var small = picture.CreateScaledBitmap(new PixelSize(width, height), BitmapInterpolationMode.MediumQuality);
        var stride = width * 4; var pixels = new byte[stride * height];
        unsafe { fixed (byte* start = pixels) small.CopyPixels(new PixelRect(0, 0, width, height), (nint)start, pixels.Length, stride); }
        // FilmFront reads BGRA: swap red and blue of an RGBA picture.
        if (small.Format is { } format && format == PixelFormat.Rgba8888)
            for (var i = 0; i + 3 < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        return (pixels, width, height);
    }
    private Bitmap? _measured;
    private (byte[] Bgra, int Width, int Height)? _measuredPixels;
    private void ApplyShade()
    {
        if (_shade is null || (Series ? _place is null : !Film) || _backdrop.Source is not Bitmap picture || _header.Bounds.Width < 1) return;
        // A narrow film page: its summary is on the left, and so is its shade, over the buttons.
        var narrow = Film && !_aside.IsVisible;
        if (narrow && (_leftShade is null || _filmFacts is null || _line is null)) return;
        var strength = Series ? SeriesFront.ShadeLeast : narrow ? 0 : FilmFront.DefaultStrength;
        try
        {
            if (!ReferenceEquals(picture, _measured) || _measuredPixels is null)
            {
                _measuredPixels = SmallPixels(picture); _measured = picture;
            }
            var (bgra, w, h) = _measuredPixels.Value;
            double heroWidth = _header.Bounds.Width, heroHeight = _header.Bounds.Height;
            var aside = _aside.Bounds.Height > 0 ? _aside.Bounds.Height : 320;
            double right = heroWidth - FilmFront.AsideMargin, bottom = heroHeight - FilmFront.AsideMargin;
            double left = _top.Margin.Left, facts = narrow ? _top.Bounds.Y + _filmFacts!.Bounds.Y : 0, buttons = narrow ? _top.Bounds.Y + _line!.Bounds.Y : 0;
            if (narrow) _leftShade!.Margin = new Thickness(FilmLeftShade.Left(left), FilmLeftShade.Top(buttons), 0, 0);
            strength = narrow ? FilmLeftShade.Strength(bgra, w, h, heroWidth, heroHeight, left, facts, buttons - _line!.Margin.Top, buttons)
                : Series && _place is { } place
                ? SeriesFront.Strength(bgra, w, h, heroWidth, heroHeight, _top.Margin.Left, _words.Top, _words.Bottom, place.Buttons, middle: true)
                : FilmFront.Strength(bgra, w, h, heroWidth, heroHeight, right - FilmFront.AsideWidth, bottom - aside, right, bottom);
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException) { }
        (narrow ? _leftShade! : _shade).Opacity = strength;
    }
}
