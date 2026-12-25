using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Mira.Core.AnimeLists;
using Mira.Desktop.Services;

namespace Mira.Desktop.Views;

/// <summary>
/// AniList's or MyAnimeList's sign, drawn as its letters on its own colour (no logo file, no picture asked to the site):
/// the brand's colours, so the only ones here that are not Mira's palette. Named for screen readers only when alone.
/// </summary>
public sealed class SiteMark : Border
{
    private static readonly Brush AniList = Ink(0x0B, 0x16, 0x22), AniListL = Ink(0x3D, 0xB4, 0xF2), Mal = Ink(0x2E, 0x51, 0xA2);
    private static SolidColorBrush Ink(byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromRgb(r, g, b)); brush.Freeze(); return brush; }

    public SiteMark(string site, double size)
    {
        Width = Height = size; CornerRadius = new CornerRadius(size * .24); VerticalAlignment = VerticalAlignment.Center;
        Background = site == AnimeSites.Mal ? Mal : AniList;
        // The whole word on a large mark; one or two letters stay readable on a small one.
        var text = new TextBlock { FontSize = site == AnimeSites.Mal ? size * .35 : size * .5, FontWeight = FontWeights.ExtraBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (site == AnimeSites.Mal) text.Text = "MAL";
        else { text.Inlines.Add(new System.Windows.Documents.Run("A")); text.Inlines.Add(new System.Windows.Documents.Run("L") { Foreground = AniListL }); }
        Child = text; SnapsToDevicePixels = true;
        AutomationProperties.SetName(this, AnimeSites.Name(site));
    }

    /// <summary>The marks of <paramref name="sites"/>, side by side.</summary>
    public static StackPanel Row(IEnumerable<string> sites, double size)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var site in sites) row.Children.Add(new SiteMark(site, size) { Margin = new Thickness(row.Children.Count == 0 ? 0 : size * .22, 0, 0, 0) });
        return row;
    }
}

/// <summary>
/// An anime of « My list »: its cover (its site's, through the Jellyfin server), how much of it was watched along its
/// bottom, its name and one line under it. The look and the size of <see cref="DiscoverCard"/>, a ring for the hover and
/// the keyboard, no motion.
/// </summary>
public sealed class AnimePoster : Button
{
    public AnimeCard Card { get; }
    private readonly Image _image;
    public AnimePoster(AnimeCard card, string line)
    {
        Card = card;
        var name = card.Title.Name;
        Style = (Style)Application.Current.FindResource("Quiet");
        Background = Brushes.Transparent; Padding = new Thickness(0); BorderThickness = new Thickness(0);
        Width = DiscoverCard.Width2; Margin = new Thickness(0, 0, 20, 4); VerticalAlignment = VerticalAlignment.Top; VerticalContentAlignment = VerticalAlignment.Top; HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(this, line.Length > 0 ? $"{name}, {line}" : name);
        var radius = new CornerRadius(MediaCard.PosterRadius);
        _image = new Image { Stretch = Stretch.UniformToFill, Opacity = 0, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        var poster = new Grid { Height = DiscoverCard.Width2 * 1.5 };
        poster.Children.Add(new Squircle { CornerRadius = radius, Background = Palette.Get("Raised") });
        poster.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12) });
        poster.Children.Add(new Squircle { CornerRadius = radius, ClipContent = true, Child = _image });
        if (MyList.Share(card) is > 0 and < 1 and var share) poster.Children.Add(new CarouselProgress { Progress = share, Height = 4, Margin = new Thickness(8, 0, 8, 8), VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false });
        var ring = new Squircle { CornerRadius = radius, BorderThickness = new Thickness(2), BorderBrush = Palette.Get("Text"), Opacity = 0, IsHitTestVisible = false };
        poster.Children.Add(ring);
        var root = new StackPanel();
        root.Children.Add(poster);
        root.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Text"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(1, 12, 0, 0) });
        if (line.Length > 0) root.Children.Add(new TextBlock { Text = line, FontSize = 12, Foreground = Palette.Get("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(1, 2, 0, 0) });
        Content = root; ToolTip = name;
        FocusVisualStyle = null; Accessible.SetOwnFocusRing(this, true);
        MouseEnter += (_, _) => ring.Opacity = 1; MouseLeave += (_, _) => { if (!IsKeyboardFocused) ring.Opacity = 0; };
        GotKeyboardFocus += (_, _) => { if (IsMouseOver || Accessible.GetFocusRingShown(this)) ring.Opacity = 1; }; LostKeyboardFocus += (_, _) => { if (!IsMouseOver) ring.Opacity = 0; };
    }
    /// <summary>Its cover, through the server (never from the site itself), decoded at the size shown. False when it has one and it did not come.</summary>
    public async Task<bool> LoadImageAsync(ImageCache images)
    {
        if (await images.AnimeAsync(Card.Title.Cover, images.Pixels(DiscoverCard.Width2)) is not { } bitmap) return Card.Title.Cover is not { Length: > 0 };
        _image.Source = bitmap; Motion.Arrive(_image);
        return true;
    }
}
