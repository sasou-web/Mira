using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// A series followed on the Downloads page (« En images », 2026-12-24), as on Windows (Views/FollowCard.cs there): its wide
/// picture as « Continue watching » draws one, the bar of the episode coming on it, its name on one line, then one line
/// (<see cref="RemoteBoard.Tile"/>). A press opens the series; « ⋮ » beside the name under the pointer or the focus. Kept
/// between reads, its words changed in place.
/// </summary>
public sealed class FollowCard : Grid
{
    /// <summary>From the picture to the name, and the height of the name's line.</summary>
    private const double NameGap = 12, NameLine = 22, MoreSize = 32, Inset = 10;
    private static readonly ITransform Lifted = TransformOperations.Parse("scale(1.025)"), Resting = TransformOperations.Parse("scale(1)");
    public Button Card { get; }
    public Button More { get; }
    /// <summary>The series as last read: what its menu acts on.</summary>
    public RelayFollow Follow { get; private set; }
    /// <summary>Its menu is open: « ⋮ » stays, though the pointer is in the menu.</summary>
    public bool MenuOpen { set { _menuOpen = value; Light(); } }
    /// <summary>For the self-check: its line, and whether its picture came.</summary>
    internal string Line => _line.Text ?? "";
    internal bool Pictured => _image.Source is not null;
    private bool _menuOpen, _over, _keys, _lit;
    private readonly Squircle _picture;
    private readonly Icon _icon = new("tv", 30) { Foreground = Ui.Faint, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Image _blur = new() { Stretch = Stretch.Fill, IsHitTestVisible = false }, _image = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
    private readonly Border _ring = Cards.Ring(Ui.RadiusCard.TopLeft);
    private readonly ProgressLine _bar = new() { VerticalAlignment = VerticalAlignment.Bottom, Height = 4, Margin = new Thickness(Inset, 0, Inset, Inset), IsVisible = false };
    private readonly TextBlock _name, _line;
    private string? _shown;
    private int _pixels;

    public FollowCard(RelayFollow follow)
    {
        Follow = follow;
        Background = Brushes.Transparent; VerticalAlignment = VerticalAlignment.Top;
        SlidingText.Zone(this);
        foreach (var picture in new Control[] { _blur, _image })
        {
            picture.RenderTransform = Resting;
            picture.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(Motion.Quick) }];
        }
        RenderOptions.SetBitmapInterpolationMode(_blur, BitmapInterpolationMode.HighQuality);
        _picture = new Squircle { CornerRadius = Ui.RadiusCard, ClipToBounds = true, Background = Ui.Raised, Child = new Grid { ClipToBounds = true, Children = { _icon, _blur, _image, _bar, _ring } } };
        _name = new TextBlock { FontSize = 16, FontWeight = FontWeight.Bold, LineHeight = NameLine, TextTrimming = TextTrimming.CharacterEllipsis };
        _line = new ClampedText { FontSize = 12, FontWeight = FontWeight.Normal, LineHeight = 17, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
        // Room at its right for « ⋮ », shown or not: the name does not move under the pointer.
        var name = SlidingText.Wrap(_name); name.Margin = new Thickness(0, NameGap, MoreSize + 4, 0); name.HorizontalAlignment = HorizontalAlignment.Left;
        Card = new Button { Classes = { "card" }, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, Content = new StackPanel { Children = { _picture, name, _line } } };
        More = new Button
        {
            Classes = { "icon" }, Width = MoreSize, Height = MoreSize, CornerRadius = Ui.RadiusSmall, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Foreground = Ui.Ink, Content = new Icon("more", 18), Opacity = 0
        };
        Children.Add(Card); Children.Add(More);
        PointerEntered += (_, _) => { _over = true; Light(); }; PointerExited += (_, _) => { _over = false; Light(); };
        PointerMoved += (_, _) => { if (!_lit) Light(); };
        AddHandler(GotFocusEvent, (_, e) => { _keys = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional; Light(); }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        PropertyChanged += (_, e) => { if (e.Property == IsKeyboardFocusWithinProperty) { if (!IsKeyboardFocusWithin) _keys = false; Light(); } };
    }

    /// <summary>The light ring and the slight zoom of Mira's cards, and « ⋮ », under the pointer (not while the page scrolls by) or the focus.</summary>
    private void Light()
    {
        More.Opacity = _over || _keys || _menuOpen ? 1 : 0;
        var lit = _over && !Ui.Scrolling || _keys && Card.IsFocused;
        if (lit == _lit) return;
        _lit = lit; _ring.Opacity = lit ? 1 : 0;
        // « Reduce motion »: the ring alone says it.
        _image.RenderTransform = _blur.RenderTransform = lit && !MacMotion.Reduced ? Lifted : Resting;
    }

    public void Resize(double width)
    {
        if (Math.Abs(Width - width) < .01) return;
        Width = width; _picture.Height = Math.Round(width * 9 / 16);
        More.Margin = new Thickness(0, _picture.Height + NameGap + (NameLine - MoreSize) / 2, 0, 0);
    }

    /// <summary>What it says now; <paramref name="item"/> the series as Jellyfin has it, null until it answered.</summary>
    public void Show(RelayFollow follow, FollowTile tile, MediaItem? item, Images? images)
    {
        Follow = follow;
        if (_name.Text != follow.Name) { _name.Text = follow.Name; AutomationProperties.SetName(More, L($"Plus d’actions pour « {follow.Name} »", $"More for “{follow.Name}”")); }
        if (_line.Text != tile.Line) { _line.Text = tile.Line; ToolTip.SetTip(_line, tile.Line); }
        _line.Foreground = tile.Warning ? Ui.WarningText : Ui.Muted;
        AutomationProperties.SetName(Card, L("Ouvrir ", "Open ") + follow.Name + ", " + tile.Line + (tile.Said.Length > 0 ? ". " + tile.Said : ""));
        _bar.IsVisible = tile.Progress is not null; _bar.Opacity = tile.Paused ? .55 : 1;
        if (tile.Progress is { } share && _bar.Value != share / 100.0) { _bar.Value = share / 100.0; _bar.InvalidateVisual(); }
        if (item is null || images is null || Artwork.Wide(item) is not { ItemId.Length: > 0 } wide) return;
        // Asked again in a wider window, where it would show soft.
        var pixels = (int)(Width * 2); var key = $"{wide.ItemId}-{wide.Type}-{wide.Tag}";
        if (_shown == key && pixels <= _pixels * 1.25) return;
        if (_shown != key && BlurHash.Of(item, wide) is { } hash) { _blur.Source = Cards.Blur(hash, 16 / 9d); _icon.IsVisible = false; }
        _shown = key; _pixels = pixels;
        _ = LoadAsync(key, images.LandscapeAsync(item, pixels));
    }
    private async Task LoadAsync(string key, Task<Bitmap?> asked)
    {
        var cached = asked.IsCompletedSuccessfully;
        var bitmap = await asked;
        if (_shown != key) return;
        // Not received: asked again at the next read.
        if (bitmap is null) { _shown = null; return; }
        if (_image.Source is null && !cached && !MacMotion.Reduced)
            _image.Transitions!.Add(new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Normal) });
        _image.Source = bitmap; _image.Opacity = 1; _icon.IsVisible = false;
    }
}
