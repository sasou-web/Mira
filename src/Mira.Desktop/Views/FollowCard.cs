using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.Services;

namespace Mira.Desktop.Views;

/// <summary>A tile whose card takes the arrow keys for it (<see cref="Accessible.ArrowKeysProperty"/>), its other buttons staying on Tab.</summary>
public interface IHoldsCard { FrameworkElement Card { get; } }

/// <summary>
/// A series followed on the Downloads page (« En images », 2026-12-24): its wide picture as « Continue watching » draws one,
/// the bar of the episode coming on it, its name on one line, then one line (<see cref="RemoteBoard.Tile"/>). A press opens
/// the series; « ⋮ » beside the name under the pointer or the focus. Kept between reads, its words changed in place.
/// </summary>
public sealed class FollowCard : Grid, IHoldsCard
{
    /// <summary>From the picture to the name, and the height of the name's line.</summary>
    private const double NameGap = 12, NameLine = 22, MoreSize = 32, Inset = 10;
    public Button Card { get; }
    FrameworkElement IHoldsCard.Card => Card;
    public Button More { get; }
    /// <summary>The series as last read: what its menu acts on.</summary>
    public RelayFollow Follow { get; private set; }
    /// <summary>Its menu is open: « ⋮ » stays, though the pointer is in the menu.</summary>
    public bool MenuOpen { set { _menuOpen = value; Light(); } }
    /// <summary>Its line, for the checks.</summary>
    internal string Line => _line.Text;
    private bool _menuOpen;
    private readonly Grid _picture = new() { Background = Palette.Get("Raised"), ClipToBounds = true };
    private readonly Icon _icon = new() { Kind = "tv", Width = 30, Height = 30, Foreground = Palette.Get("Faint"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Image _blur = new() { Stretch = Stretch.Fill, IsHitTestVisible = false }, _image = new() { Stretch = Stretch.UniformToFill, SnapsToDevicePixels = false, UseLayoutRounding = false };
    private readonly ScaleTransform _zoom = new(1, 1);
    private readonly Squircle _ring = new() { BorderBrush = Palette.Get("Text"), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(MediaCard.PosterRadius), Opacity = 0, IsHitTestVisible = false };
    private readonly Border _track, _bar;
    private readonly TextBlock _name, _line;
    private int? _progress;
    private string? _shown;
    private int _pixels;

    public FollowCard(RelayFollow follow)
    {
        Follow = follow;
        Background = Brushes.Transparent; VerticalAlignment = VerticalAlignment.Top;
        SlidingText.Zone(this);
        _image.RenderTransformOrigin = new Point(.5, .5); _image.RenderTransform = _zoom;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality); RenderOptions.SetBitmapScalingMode(_blur, BitmapScalingMode.Linear);
        _track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(Inset, 0, Inset, Inset), VerticalAlignment = VerticalAlignment.Bottom, Background = Palette.Get("ProgressTrack"), Visibility = Visibility.Collapsed };
        _bar = new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(Inset, 0, Inset, Inset), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Background = Palette.Get("Accent"), Visibility = Visibility.Collapsed };
        foreach (var part in new UIElement[] { _icon, _blur, _image, _track, _bar, _ring }) _picture.Children.Add(part);
        _name = new TextBlock { FontSize = 16, FontWeight = FontWeights.Bold, LineHeight = NameLine, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextTrimming = TextTrimming.CharacterEllipsis };
        _line = new TextBlock { FontSize = 12, LineHeight = 17, TextWrapping = TextWrapping.Wrap, MaxHeight = 34, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
        var words = new StackPanel();
        words.Children.Add(_picture);
        // Room at its right for « ⋮ », shown or not: the name does not move under the pointer.
        var name = SlidingText.Wrap(_name); name.Margin = new Thickness(0, NameGap, MoreSize + 4, 0); name.HorizontalAlignment = HorizontalAlignment.Left;
        words.Children.Add(name); words.Children.Add(_line);
        Card = new Button
        {
            Style = (Style)Application.Current.FindResource("Quiet"), Template = MediaCard.Plain, Background = Brushes.Transparent, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top, Content = words, FocusVisualStyle = null
        };
        Accessible.SetOwnFocusRing(Card, true);
        More = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButton"), Width = MoreSize, Height = MoreSize, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Foreground = Palette.Get("Text"), Content = new Icon { Kind = "more", Width = 18, Height = 18 }, Opacity = 0
        };
        Motion.SetRadius(More, Palette.Small);
        Children.Add(Card); Children.Add(More);
        MouseEnter += (_, _) => Light(); MouseLeave += (_, _) => Light(); MouseMove += (_, _) => Light();
        IsKeyboardFocusWithinChanged += (_, _) => Light();
        Card.GotKeyboardFocus += (_, _) => Light(); Card.LostKeyboardFocus += (_, _) => Light();
    }

    private bool _lit;
    /// <summary>The light ring and the gentle zoom of Mira's cards, and « ⋮ », at once under the pointer or the focus.</summary>
    private void Light()
    {
        var keys = Accessible.ByKeys && IsKeyboardFocusWithin;
        More.Opacity = IsMouseOver || keys || _menuOpen ? 1 : 0;
        var lit = IsMouseOver || keys && Card.IsKeyboardFocused;
        if (lit == _lit) return;
        _lit = lit;
        var (ring, zoom) = lit ? (1d, MediaCard.HoverZoom) : (0d, 1d);
        Motion.Fade(_ring, ring, 160, null, Motion.Soft);
        if (Motion.Reduced) zoom = 1;
        Motion.Animate(_zoom, ScaleTransform.ScaleXProperty, zoom, 160, null, Motion.Soft); Motion.Animate(_zoom, ScaleTransform.ScaleYProperty, zoom, 160, null, Motion.Soft);
    }

    public void Resize(double width)
    {
        if (Math.Abs(Width - width) < .01) return;
        Width = width; _picture.Width = width; _picture.Height = Math.Round(width * 9 / 16);
        _picture.Clip = Squircle.Geometry(new Rect(0, 0, width, _picture.Height), MediaCard.PosterRadius);
        More.Margin = new Thickness(0, _picture.Height + NameGap + (NameLine - MoreSize) / 2, 0, 0);
        Fill();
    }
    private void Fill() { if (_progress is { } share) _bar.Width = Math.Max(4, (Width - 2 * Inset) * share / 100); }

    /// <summary>What it says now; <paramref name="item"/> the series as Jellyfin has it, null until it answered.</summary>
    public void Show(RelayFollow follow, FollowTile tile, MediaItem? item, ImageCache? images)
    {
        Follow = follow;
        if (_name.Text != follow.Name) { _name.Text = follow.Name; AutomationProperties.SetName(More, L($"Plus d’actions pour « {follow.Name} »", $"More for “{follow.Name}”")); }
        if (_line.Text != tile.Line) { _line.Text = tile.Line; _line.ToolTip = tile.Line; }
        _line.Foreground = Palette.Get(tile.Warning ? "WarningText" : "Muted");
        AutomationProperties.SetName(Card, L("Ouvrir ", "Open ") + follow.Name + ", " + tile.Line + (tile.Said.Length > 0 ? ". " + tile.Said : ""));
        _progress = tile.Progress;
        _track.Visibility = _bar.Visibility = tile.Progress is null ? Visibility.Collapsed : Visibility.Visible;
        _bar.Opacity = tile.Paused ? .55 : 1;
        Fill();
        if (item is null || images is null || Artwork.Wide(item) is not { ItemId.Length: > 0 } wide) return;
        // Asked again in a wider window, where it would show soft.
        var pixels = images.Pixels(Width); var key = $"{wide.ItemId}-{wide.Type}-{wide.Tag}";
        if (_shown == key && pixels <= _pixels * 1.25) return;
        if (_shown != key && BlurHash.Of(item, wide) is { } hash) { _blur.Source = MediaCard.Blur(hash, 16 / 9d); _icon.Visibility = Visibility.Collapsed; }
        _shown = key; _pixels = pixels;
        _ = LoadAsync(key, images.LandscapeAsync(item, pixels));
    }
    private async Task LoadAsync(string key, Task<System.Windows.Media.Imaging.BitmapSource?> asked)
    {
        var cached = asked.IsCompletedSuccessfully;
        var bitmap = await asked;
        if (_shown != key) return;
        // Not received: asked again at the next read.
        if (bitmap is null) { _shown = null; return; }
        var first = _image.Source is null; _image.Source = bitmap; _icon.Visibility = Visibility.Collapsed;
        if (first && IsVisible && !cached) Motion.Fade(_image, 1, Motion.Normal, 0, Motion.Soft);
    }
}
