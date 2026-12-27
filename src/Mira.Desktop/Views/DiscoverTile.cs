using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Mira.Core;
using Mira.Desktop.Services;

namespace Mira.Desktop.Views;

/// <summary>
/// A picture across on « Discover » (« La une », ogsas, 2026-12-10): a TMDB backdrop in Mira's squircle, darkened from the
/// left and the bottom where its words sit (a small kicker in capitals, a name, a line, anything under them), a ring for
/// the hover and the keyboard as on the posters, no motion. A click opens what it shows. Its words are laid at once; the
/// picture comes when the server relayed it, on the card's plain fill until then.
/// </summary>
public sealed class DiscoverTile : Button
{
    private readonly Image _image;
    private readonly Squircle _ring;
    private readonly string? _file;
    private readonly double _width;
    public StackPanel Words { get; }

    /// <param name="width">The width it is shown at, for the picture's size (its height is set by its place).</param>
    public DiscoverTile(string? backdrop, string kicker, string name, string? line, double width, double nameSize = 24)
    {
        _file = backdrop; _width = width;
        Style = (Style)Application.Current.FindResource("Quiet");
        Background = Brushes.Transparent; Padding = new Thickness(0); BorderThickness = new Thickness(0);
        HorizontalContentAlignment = HorizontalAlignment.Stretch; VerticalContentAlignment = VerticalAlignment.Stretch;
        // The buttons' template centres its content up and down: a tile fills its place, so its own bare presenter.
        Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        System.Windows.Automation.AutomationProperties.SetName(this, line is { Length: > 0 } ? $"{name}, {line}" : name);
        var radius = (CornerRadius)Application.Current.FindResource("RadiusCard");
        radius = new CornerRadius(radius.TopLeft + 6);
        _image = new Image { Stretch = Stretch.UniformToFill, Opacity = 0, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        var picture = new Grid();
        picture.Children.Add(_image);
        picture.Children.Add(Shade());
        var root = new Grid();
        root.Children.Add(new Squircle { CornerRadius = radius, Background = Palette.Get("Raised") });
        root.Children.Add(new Squircle { CornerRadius = radius, ClipContent = true, Child = picture });
        Words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 24, 20) };
        if (kicker.Length > 0) Words.Children.Add(Kicker(kicker));
        Words.Children.Add(new TextBlock { Text = name, FontSize = nameSize, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Text"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) });
        // On two lines where one is too short (« No. 1 this week among titles you don’t have » at 960 × 600: Dell, 2026-12-27).
        if (line is { Length: > 0 }) Words.Children.Add(new TextBlock { Text = line, FontSize = 13, LineHeight = 18, MaxHeight = 36, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextSecondary"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) });
        root.Children.Add(Words);
        _ring = new Squircle { CornerRadius = radius, BorderThickness = new Thickness(2), BorderBrush = Palette.Get("Text"), Opacity = 0, IsHitTestVisible = false };
        root.Children.Add(_ring);
        Content = root;
        FocusVisualStyle = null; Accessible.SetOwnFocusRing(this, true);
        MouseEnter += (_, _) => _ring.Opacity = 1; MouseLeave += (_, _) => { if (!IsKeyboardFocused) _ring.Opacity = 0; };
        GotKeyboardFocus += (_, _) => { if (IsMouseOver || Accessible.GetFocusRingShown(this)) _ring.Opacity = 1; }; LostKeyboardFocus += (_, _) => { if (!IsMouseOver) _ring.Opacity = 0; };
    }

    /// <summary>The words' side darkened (left and bottom), the rest of the picture left as it is: a gradient, the content's own.</summary>
    public static FrameworkElement Shade()
    {
        var shade = new Grid { IsHitTestVisible = false };
        var across = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        across.GradientStops.Add(new GradientStop(Color.FromArgb(0xE6, 0, 0, 0), 0)); across.GradientStops.Add(new GradientStop(Color.FromArgb(0x8C, 0, 0, 0), 0.38)); across.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.72));
        var down = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        down.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.5)); down.GradientStops.Add(new GradientStop(Color.FromArgb(0xB3, 0, 0, 0), 1));
        across.Freeze(); down.Freeze();
        shade.Children.Add(new Border { Background = across }); shade.Children.Add(new Border { Background = down });
        return shade;
    }

    /// <summary>The small line in capitals over a name (« A SAGA TO COMPLETE »), spaced a little, as the page's.</summary>
    public static TextBlock Kicker(string text, double size = 12) => new()
    {
        Text = text.ToUpper(Lang.Culture), FontSize = size, FontWeight = FontWeights.Bold, Foreground = Palette.Get("TextSecondary"),
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>Its backdrop, through the server (never from TMDB), decoded at the width shown. False when it has one and it did not come.</summary>
    public async Task<bool> LoadImageAsync(ImageCache images)
    {
        var bitmap = await images.TmdbAsync(_file, images.Pixels(_width));
        if (bitmap is null) return _file is not { Length: > 0 };
        _image.Source = bitmap; Motion.Arrive(_image);
        return true;
    }
}
