using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Mira.Core.Discover;
using Mira.Desktop.Services;

namespace Mira.Desktop.Views;

/// <summary>
/// A film the library lacks, on « Discover »: its TMDB poster in Mira's squircle (its name on a plain card until the
/// picture comes, or without one), its name and its year (or when it comes out) under it. A ring for the hover and the
/// keyboard, as on the library's posters; no motion (still buttons, ogsas, 2026-11-12). A click opens the film.
/// </summary>
public sealed class DiscoverCard : Button
{
    public const double Width2 = 160;
    public DiscoverTitle Title { get; }
    private readonly Image _image;
    private readonly Squircle _ring;
    public DiscoverCard(DiscoverTitle title, string line)
    {
        Title = title;
        Style = (Style)Application.Current.FindResource("Quiet");
        Background = Brushes.Transparent; Padding = new Thickness(0); BorderThickness = new Thickness(0);
        Width = Width2; Margin = new Thickness(0, 0, 18, 4); VerticalAlignment = VerticalAlignment.Top; VerticalContentAlignment = VerticalAlignment.Top; HorizontalContentAlignment = HorizontalAlignment.Stretch;
        System.Windows.Automation.AutomationProperties.SetName(this, line.Length > 0 ? $"{title.Name}, {line}" : title.Name);
        var radius = new CornerRadius(MediaCard.PosterRadius);
        _image = new Image { Stretch = Stretch.UniformToFill, Opacity = 0, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        var placeholder = new TextBlock { Text = title.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12) };
        var poster = new Grid { Height = Width2 * 1.5 };
        poster.Children.Add(new Squircle { CornerRadius = radius, Background = Palette.Get("Raised") });
        poster.Children.Add(placeholder);
        poster.Children.Add(new Squircle { CornerRadius = radius, ClipContent = true, Child = _image });
        _ring = new Squircle { CornerRadius = radius, BorderThickness = new Thickness(2), BorderBrush = Palette.Get("Text"), Opacity = 0, IsHitTestVisible = false };
        poster.Children.Add(_ring);
        var root = new StackPanel();
        root.Children.Add(poster);
        root.Children.Add(new TextBlock { Text = title.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Text"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(1, 10, 0, 0) });
        if (line.Length > 0) root.Children.Add(new TextBlock { Text = line, FontSize = 12, Foreground = Palette.Get("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(1, 2, 0, 0) });
        Content = root;
        ToolTip = title.Name;
        FocusVisualStyle = null; Accessible.SetOwnFocusRing(this, true);
        MouseEnter += (_, _) => _ring.Opacity = 1; MouseLeave += (_, _) => { if (!IsKeyboardFocused) _ring.Opacity = 0; };
        GotKeyboardFocus += (_, _) => { if (IsMouseOver || Accessible.GetFocusRingShown(this)) _ring.Opacity = 1; }; LostKeyboardFocus += (_, _) => { if (!IsMouseOver) _ring.Opacity = 0; };
    }
    /// <summary>Its poster, through the server (never from TMDB), decoded at the size shown. False when it has one and it did not come.</summary>
    public async Task<bool> LoadImageAsync(ImageCache images)
    {
        var bitmap = await images.TmdbAsync(Title.Poster, images.Pixels(Width2));
        if (bitmap is null) return Title.Poster is not { Length: > 0 };
        _image.Source = bitmap; Motion.Arrive(_image);
        return true;
    }
}
