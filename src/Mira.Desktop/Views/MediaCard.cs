using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Mira.Core;
using Mira.Desktop.Services;

namespace Mira.Desktop.Views;

public sealed class MediaCard : Button
{
    /// <summary>A poster's corners: Mira's squircle, rounder than the 5 they were so a poster reads as an object rather than a crop.</summary>
    public const double PosterRadius = 11;
    /// <summary>A soft shadow under the corner badges: they stay legible on a light poster.</summary>
    private static System.Windows.Media.Effects.Effect? BadgeShadow => Services.Trial.NoShadow ? null : Palette.ShadowPill;
    public MediaItem Item { get; }
    public string RenderKey { get; }
    public ImageSource? ImageSource => _image.Source;
    public Task ImageReady { get; private set; } = Task.CompletedTask;
    public event Action<MediaCard>? HoverEntered;
    public event Action<MediaCard>? FocusEntered;
    public event Action<MediaCard>? HoverLeft;
    private readonly Image _image;
    private readonly Grid _hover;
    private readonly ScaleTransform _zoom = new(1, 1);
    private static readonly DependencyProperty HoverAmountProperty = DependencyProperty.Register(nameof(HoverAmount), typeof(double), typeof(MediaCard),
        new PropertyMetadata(0d, (sender, e) => ((MediaCard)sender).ApplyHover((double)e.NewValue)));
    internal double HoverAmount => (double)GetValue(HoverAmountProperty);
    internal double ArtworkZoom => _zoom.ScaleX;
    internal double HighlightOpacity => _hover.Opacity;
    public bool HoverVisible { get; private set; }
    private readonly Grid _visual;
    /// <summary>A title still downloading: its name and quality as type, until its poster comes (<see cref="ShowArrivingPoster"/>).</summary>
    private Grid? _arrivingFace;
    /// <summary>
    /// The artwork as one picture (<see cref="RenderCache"/>): a poster going by under the wheel is drawn as a picture,
    /// not as its rounded corners, its badge's shadow and its layers again at each frame. Around <see cref="_visual"/>,
    /// not on it: WPF lays a picture's own clip again at every frame, a parent's is in the picture.
    /// </summary>
    private readonly Decorator _artwork;
    /// <summary>Its picture as it is drawn, badges and corners with it: what a title's page opens from (MainWindow.TitleOpening.cs).</summary>
    internal FrameworkElement Face => _visual;
    /// <summary>Its picture is on its way to its title's page or back: its place is empty meanwhile.</summary>
    internal bool Away { set => _artwork.Opacity = value ? 0 : 1; }
    /// <summary>Its BlurHash, when its poster has not come.</summary>
    internal BitmapSource? Placeholder => Blur(Item, _wide);
    /// <summary>
    /// The cards in the window, for <c>MainWindow.UpdateCardPictures</c>: each keeps its picture near the screen and lets
    /// it go far from it (a picture takes memory, 0.7 MB for a poster at 175 %; WPF makes one only for a card drawn).
    /// </summary>
    internal static readonly HashSet<MediaCard> Live = [];
    /// <summary>Its artwork kept as a picture (near the screen), or not (far from it, or its page put away).</summary>
    internal bool Pictured
    {
        get => _artwork.CacheMode is not null;
        set { var picture = value && !Services.Trial.NoCache ? RenderCache.Picture : null; if (!ReferenceEquals(_artwork.CacheMode, picture)) { _artwork.CacheMode = picture; FrameEvents.Pictures++; } }
    }
    /// <summary>
    /// Its template: the content alone. The default button's rounded background, invisible on a card, was still a shape
    /// drawn at each frame for every card in view.
    /// </summary>
    internal static readonly ControlTemplate Plain = MakePlain();
    private static ControlTemplate MakePlain()
    {
        var template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        template.Seal(); return template;
    }
    private readonly bool _wide;
    /// <summary>A landscape card (Continuer à regarder, episodes) rather than a poster.</summary>
    internal bool Wide => _wide;
    /// <summary>How far the progress capsule floats from the picture's edges.</summary>
    private double Inset => _wide ? 10 : 8;
    /// <summary>Made for the results of a search: its click opens the episode's series or the saga's titles.</summary>
    /// <remarks>So a screen reader says « Open », never « Watch »: nothing plays from it.</remarks>
    internal bool Found
    {
        get;
        init { field = value; if (value) System.Windows.Automation.AutomationProperties.SetName(this, L("Ouvrir ", "Open ") + Item.DisplayTitle + FoundEpisodeSaid(Item)); }
    }
    /// <summary>An episode found by a search: its number and name after its series', which alone said nothing of which one.</summary>
    private static string FoundEpisodeSaid(MediaItem item) =>
        item.Type != "Episode" ? "" : $", S{item.ParentIndexNumber ?? 1:00} E{item.IndexNumber ?? 0:00}" + (item.Name is { Length: > 0 } name && name != item.DisplayTitle ? " " + name : "");
    /// <summary>Counts the times the card was put away: an image that arrives for an earlier time is not kept.</summary>
    private int _shelved;
    private readonly Border? _progress;
    /// <summary>The share of its bar when it is not a title's position (a collection, a series in a collection's titles).</summary>
    private readonly double? _share;
    /// <summary>The two slices of a collection's pile, behind its poster.</summary>
    private readonly Border[] _pile = [];
    /// <param name="number">« 01 », its place in a collection's watch order (<see cref="CollectionShelf"/>), before its name.</param>
    /// <param name="line">The line under its name, in place of its year and kind.</param>
    /// <param name="upNext">« UP NEXT » and a play disc: the title a collection's « Resume » takes up.</param>
    /// <param name="isThis">The title of the page the card is on (its collection's row): « THIS TITLE » where « UP NEXT » goes, nothing to open.</param>
    public MediaCard(MediaItem item, bool wide, int index, PlayerSettings settings, bool demo, string? number = null, string? line = null, bool upNext = false, bool isThis = false)
    {
        Item = item; _wide = wide; RenderKey = Key(item, settings);
        Style = (Style)Application.Current.FindResource("Quiet"); Template = Plain;
        Background = Brushes.Transparent; Padding = new Thickness(0);
        BorderThickness = new Thickness(0); HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Top; Margin = new Thickness(0, 0, 22, wide ? 5 : 30);
        System.Windows.Automation.AutomationProperties.SetName(this, (wide ? item.Resumable ? L("Reprendre ", "Resume ") : L("Regarder ", "Watch ") : L("Ouvrir ", "Open ")) + item.DisplayTitle + (item.UserData.Played && !item.Resumable ? L(", vu", ", watched") : item.EpisodesToWatchText is { } toWatch ? ", " + toWatch : ""));
        // Transparent, not empty: the whole card answers the pointer, as the template's background did.
        var root = new StackPanel { Background = Brushes.Transparent };
        _visual = new Grid { Background = Palette.Get("Raised"), ClipToBounds = true };
        var placeholder = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20) };
        placeholder.Children.Add(new Icon { Kind = wide ? "play" : "film", Width = 30, Height = 30, Foreground = new SolidColorBrush(Color.FromRgb(80, 80, 80)), Margin = new Thickness(0, 0, 0, 15) });
        placeholder.Children.Add(new TextBlock { Text = item.DisplayTitle, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Palette.Get("Faint"), FontSize = 13 });
        _visual.Children.Add(placeholder);
        // Jellyfin's BlurHash of the image, until the image itself fades in over it (as on Mira web and the iPhone).
        if (!demo && Blur(item, wide) is { } blur)
        {
            placeholder.Visibility = Visibility.Collapsed;
            var soft = new Image { Source = blur, Stretch = Stretch.Fill, SnapsToDevicePixels = false, UseLayoutRounding = false, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(soft, BitmapScalingMode.Linear); _visual.Children.Add(soft);
        }
        _image = new Image
        {
            Source = demo ? DemoLibrary.Artwork(index, wide) : null, Stretch = Stretch.UniformToFill,
            SnapsToDevicePixels = false, UseLayoutRounding = false
        };
        _image.RenderTransformOrigin = new Point(.5, .5); _image.RenderTransform = _zoom;
        RenderOptions.SetBitmapScalingMode(_image, Services.Trial.Linear ? BitmapScalingMode.Linear : BitmapScalingMode.HighQuality); _visual.Children.Add(_image);
        // Watched and begun again: its time left and bar say where it is, not a check beside them (the Dell, 2026-11-14).
        // A series with seasons on their way (Coming): how far they are has that corner.
        if (item.UserData.Played && !item.Resumable && item.Coming is null)
        {
            // Watched: the light pill of the episode count with a check in it, as on the web and the Mac.
            _visual.Children.Add(new Border
            {
                Background = Palette.Get("Accent"), CornerRadius = new CornerRadius(12.5), Width = 25, Height = 25, Effect = BadgeShadow,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(9),
                Child = new Icon { Kind = "check", Width = 14, Height = 14, Foreground = Palette.Get("OnAccent") }
            });
        }
        // A series under way: how many episodes are left, so that new ones show from the library.
        else if (item.EpisodesToWatchBadge is { } count && item.Coming is null)
        {
            _visual.Children.Add(new Border
            {
                Background = Palette.Get("Accent"), CornerRadius = new CornerRadius(12.5), MinWidth = 25, Effect = BadgeShadow, Height = 25, Padding = new Thickness(7, 0, 7, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(9),
                Child = new TextBlock { Text = count, FontSize = 12, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("OnAccent"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            });
        }
        // Hover: a light ring and a gentle zoom. Posters open their page on click, so no caption is needed;
        // resume cards also show the play button they trigger.
        _hover = new Grid { Opacity = 0, IsHitTestVisible = false };
        if (wide)
        {
            _hover.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(90, 0, 0, 0), 90) });
            _hover.Children.Add(new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(21), Background = Palette.Get("Accent"), Child = new Icon { Kind = "play", Width = 19, Height = 19, Foreground = Brushes.Black } });
        }
        _hover.Children.Add(new Squircle { BorderBrush = new SolidColorBrush(Color.FromArgb(235, 245, 245, 245)), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(PosterRadius) });
        _visual.Children.Add(_hover);
        FocusVisualStyle = null; Accessible.SetOwnFocusRing(this, true); // the ring above is the focus indicator
        MouseEnter += (_, _) => HoverEntered?.Invoke(this);
        MouseMove += (_, _) => HoverEntered?.Invoke(this);
        MouseLeave += (_, _) => HoverLeft?.Invoke(this);
        // Focus from a mouse click must not leave a highlight behind once the pointer moves on.
        GotKeyboardFocus += (_, _) => { if (Accessible.ByKeys && Accessible.GetFocusRingShown(this)) FocusEntered?.Invoke(this); };
        LostKeyboardFocus += (_, _) => { if (!IsMouseOver) HoverLeft?.Invoke(this); };
        // « UP NEXT » in a collection's titles: its label and a white play disc, as the episode to watch next of a series.
        if (upNext)
        {
            _visual.Children.Add(new Border
            {
                Background = Palette.Get("Text"), CornerRadius = Palette.Small, Padding = new Thickness(7, 3, 7, 3), Effect = BadgeShadow,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(9),
                Child = new TextBlock { Text = L("À SUIVRE", "UP NEXT"), FontSize = 11, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("OnAccent") }
            });
            _visual.Children.Add(new Border
            {
                Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Background = Palette.Get("Text"), Effect = BadgeShadow, IsHitTestVisible = false,
                Child = new Icon { Kind = "play", Width = 18, Height = 18, Foreground = Palette.Get("OnAccent"), Margin = new Thickness(2, 0, 0, 0) }
            });
        }
        // The page's own title in its collection's row: a dark tag, and a card that neither lights, points nor stops the keyboard.
        if (isThis)
        {
            _visual.Children.Add(new Border
            {
                Background = Palette.Get("Raised2"), BorderBrush = Palette.Get("LineStrong"), BorderThickness = new Thickness(1), CornerRadius = Palette.Small, Padding = new Thickness(6, 2, 6, 2), Effect = BadgeShadow,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(9),
                Child = new TextBlock { Text = CollectionRow.This, FontSize = 11, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Text") }
            });
            Focusable = false; IsTabStop = false; Cursor = Cursors.Arrow;
        }
        // Still downloading to the server PC (maquette D, 2026-12-19): no picture yet, its name in large type, how far it is
        // in a pill, a play disc (it plays while it comes), and the share of it here on its bar.
        if (item.Arriving is { } arriving)
        {
            placeholder.Visibility = Visibility.Collapsed; ImageRequested = true;
            _visual.Background = Palette.Get("Raised");
            var type = new Grid { Margin = new Thickness(12) };
            type.Children.Add(new TextBlock { Text = Core.TorLink.ReleaseRanking.QualityLine(Core.TorLink.ReleaseRanking.Parse(arriving.Name)), FontSize = 11, Foreground = Palette.Get("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 56, 0) });
            var bottom = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 48, 12) };
            bottom.Children.Add(new TextBlock { Text = item.DisplayTitle, FontSize = 18, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Text"), TextWrapping = TextWrapping.Wrap, LineHeight = 23, MaxHeight = 92, TextTrimming = TextTrimming.CharacterEllipsis });
            if (item.ProductionYear is { } year) bottom.Children.Add(new TextBlock { Text = year.ToString(Lang.Culture), FontSize = 12, Foreground = Palette.Get("TextSecondary"), Margin = new Thickness(0, 4, 0, 0) });
            type.Children.Add(bottom);
            _visual.Children.Add(type); _arrivingFace = type;
            _visual.Children.Insert(_visual.Children.IndexOf(_hover), new Border
            {
                Background = Palette.Get("Text"), CornerRadius = new CornerRadius(11), Height = 22, Padding = new Thickness(8, 0, 8, 0), Effect = BadgeShadow,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8),
                Child = new TextBlock { Text = Core.TorLink.DownloadPlays.Pill(arriving), FontSize = 11, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("OnAccent"), VerticalAlignment = VerticalAlignment.Center }
            });
            _visual.Children.Insert(_visual.Children.IndexOf(_hover), new Border
            {
                Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = Palette.Get("Text"), Effect = BadgeShadow, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 12, 20),
                Child = new Icon { Kind = "play", Width = 15, Height = 15, Foreground = Palette.Get("OnAccent"), Margin = new Thickness(2, 0, 0, 0) }
            });
            _share = Math.Clamp(arriving.Progress, 1, 99) / 100.0;
            System.Windows.Automation.AutomationProperties.SetName(this, L($"Lire {item.DisplayTitle}, en cours de téléchargement, {arriving.Progress} %", $"Play {item.DisplayTitle}, still downloading, {arriving.Progress}%"));
        }
        // A series with seasons still downloading (« Dans les pastilles », 2026-12-24): its own poster, what comes in a pill and
        // on its bar; one the library doesn't have yet, its name in large type until TMDB's poster. A press opens its page.
        if (item.Coming is { } show)
        {
            if (show.Series is null)
            {
                placeholder.Visibility = Visibility.Collapsed; ImageRequested = true;
                var type = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 12, 28) };
                type.Children.Add(new TextBlock { Text = item.DisplayTitle, FontSize = 18, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Text"), TextWrapping = TextWrapping.Wrap, LineHeight = 23, MaxHeight = 92, TextTrimming = TextTrimming.CharacterEllipsis });
                if (item.ProductionYear is { } year) type.Children.Add(new TextBlock { Text = year.ToString(Lang.Culture), FontSize = 12, Foreground = Palette.Get("TextSecondary"), Margin = new Thickness(0, 4, 0, 0) });
                _arrivingFace = new Grid { Children = { type } }; _visual.Children.Add(_arrivingFace);
            }
            var pill = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            pill.Children.Add(new Icon { Kind = "download", Width = 12, Height = 12, Foreground = Palette.Get("OnAccent"), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            pill.Children.Add(new TextBlock { Text = show.Pill, FontSize = 11, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("OnAccent"), VerticalAlignment = VerticalAlignment.Center });
            _visual.Children.Insert(_visual.Children.IndexOf(_hover), new Border
            {
                Background = Palette.Get("Text"), CornerRadius = new CornerRadius(11), Height = 22, Padding = new Thickness(7, 0, 8, 0), Effect = BadgeShadow, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8), Child = pill
            });
            System.Windows.Automation.AutomationProperties.SetName(this, L($"Ouvrir {item.DisplayTitle}, {show.Line}, {show.Pill}", $"Open {item.DisplayTitle}, {show.Line}, {show.Pill}"));
        }
        // A collection's card, and a series in a collection's titles: how far it is, from its titles or episodes.
        var share = item.Shelf is { } shelf ? CollectionShelf.Share(shelf.ToList()) : number is not null && item.Type == "Series" && !item.UserData.Played ? CollectionShelf.Progress(item) : 0;
        if (share is > 0 and < 1) _share = share;
        if (item.Arriving is { } coming) _share = Math.Clamp(coming.Progress, 1, 99) / 100.0;
        if (item.Coming is { } seasons) _share = Math.Clamp(seasons.Percent, 1, 99) / 100.0;
        // Always, since « Progression sur les affiches » left the settings (2026-11-14).
        if (item.Resumable || _share is not null)
        {
            // A 4 px capsule floating 10 px from the edges (8 on a poster), as on the Mac and the iPhone (point 19 C, 2026-12-02).
            var inset = new Thickness(Inset, 0, Inset, Inset);
            _visual.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = inset, VerticalAlignment = VerticalAlignment.Bottom, Background = Palette.Get("ProgressTrack") });
            _progress = new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = inset, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Background = Palette.Get("Accent") }; _visual.Children.Add(_progress);
        }
        _artwork = new Decorator { Child = _visual, CacheMode = Services.Trial.NoCache ? null : RenderCache.Picture };
        if (item.Shelf is not null)
        {
            // A pile: two slices of posters behind the first, a little narrower each, showing above it (maquette A).
            _pile = [Slice(2), Slice(1)];
            var stack = new Grid();
            foreach (var slice in _pile) stack.Children.Add(slice);
            stack.Children.Add(_artwork); root.Children.Add(stack);
            static Border Slice(int depth) => new()
            {
                Background = Palette.Get(depth == 1 ? "Raised2" : "Raised"), BorderBrush = Palette.Get("Line"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(PosterRadius), VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                RenderTransform = new TranslateTransform(0, -5 * depth), Opacity = depth == 1 ? .9 : .7,
            };
        }
        else root.Children.Add(_artwork);
        Loaded += (_, _) => Live.Add(this); Unloaded += (_, _) => Live.Remove(this);
        // The year and kind sit right under the title, one line or two: a box of the two lines' height keeps every card
        // of a row as tall, and a one-line title no longer leaves its details a line below (2026-11-14).
        var words = new StackPanel { Height = (wide ? 23 : 42) + 7 + 17, Margin = new Thickness(0, 12, 0, 0) };
        root.Children.Add(words);
        words.Children.Add(TruncationTip.Attach(new TextBlock { Text = number is null ? item.DisplayTitle : number + "  " + item.DisplayTitle, FontSize = 16, FontWeight = FontWeights.ExtraBold, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = 22, MaxHeight = wide ? 23 : 42, Margin = new Thickness(0, 0, 3, 0), Foreground = Brushes.White }));
        // Resume cards say how much is left, which is what matters when picking something to finish.
        var remaining = wide && item.Resumable ? MediaQuality.Left(item) : null;
        var meta = line ?? (item.Shelf is { } titles ? CollectionShelf.CardLine(titles.Count) : null) ?? (wide && item.Type == "Episode"
            ? string.Join("  ·  ", new[] { $"S{item.ParentIndexNumber ?? 1:00} E{item.IndexNumber ?? 1:00}", remaining, item.Name }.Where(x => !string.IsNullOrEmpty(x)))
            : remaining ?? string.Join("   ·   ", new[] { item.ExtraType is not null ? PlayerText.ExtraKind(item.ExtraType) : item.ProductionYear?.ToString(), item.Type == "Series" ? L("Série", "Series") : item.Type == "BoxSet" ? L("Collection", "Collection") : item.DurationLabel }.Where(x => !string.IsNullOrEmpty(x))));
        words.Children.Add(new TextBlock { Text = meta, Foreground = Palette.Get("Muted"), FontSize = 12, FontWeight = FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 7, 0, 0) });
        Content = root; Resize(wide ? 290 : 185);
    }
    public const double HoverZoom = 1.025;
    /// <summary>One clock drives the highlight and artwork. Reversals start at the displayed value.</summary>
    public void SetHover(bool active)
    {
        if (HoverVisible == active) return;
        HoverVisible = active; FrameEvents.Hover++;
        var current = HoverAmount; var target = active ? 1d : 0d;
        if (Motion.Reduced) { BeginAnimation(HoverAmountProperty, null); SetValue(HoverAmountProperty, target); return; }
        // A new WPF clock begins on the next frame. Keep the displayed value underneath it,
        // otherwise reversing exposes the destination for one frame before interpolation starts.
        SetValue(HoverAmountProperty, current);
        BeginAnimation(HoverAmountProperty, new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(160))
        { EasingFunction = Motion.Soft }, HandoffBehavior.SnapshotAndReplace);
    }
    private void ApplyHover(double value)
    { _hover.Opacity = value; _zoom.ScaleX = _zoom.ScaleY = 1 + (Motion.Reduced ? 0 : HoverZoom - 1) * value; }
    public void Resize(double width)
    {
        if (Math.Abs(Width - width) < .01 && _visual.Clip is not null) return;
        Width = width; _visual.Width = width; _visual.Height = _wide ? width * 9 / 16 : width * 1.48;
        _visual.Clip = Squircle.Geometry(new Rect(0, 0, width, _visual.Height), PosterRadius);
        if (_progress is not null) _progress.Width = Math.Max(4, (width - 2 * Inset) * (_share ?? Item.Progress));
        for (var i = 0; i < _pile.Length; i++) { var inset = 7 * (_pile.Length - i); _pile[i].Margin = new Thickness(inset, 0, inset, 0); _pile[i].Height = _visual.Height; }
    }
    /// <summary>
    /// A poster <paramref name="width"/> wide from its row's top to the next one's: its picture, the box of its two lines
    /// under it and their gap above (12 + 42 + 7 + 17), its margin below (30), as the constructor lays it out.
    /// </summary>
    internal static double PosterPitch(double width) => width * 1.48 + 12 + 42 + 7 + 17 + 30;
    /// <summary>Its artwork was asked for (posters of the grid wait until they come near the visible part of the page).</summary>
    public bool ImageRequested { get; private set; }
    /// <summary>The poster TMDB has for a title still downloading (asked by the extension): it takes the place of its type.</summary>
    internal void ShowArrivingPoster(ImageSource poster)
    {
        _image.Source = poster; FrameEvents.Images++;
        if (_arrivingFace is { } face) face.Visibility = Visibility.Collapsed;
    }
    /// <summary>Its artwork was asked for and did not come: its BlurHash stays until <see cref="RetryImage"/>.</summary>
    public bool ImageMissed { get; private set; }
    /// <summary>A picture that did not come is to be asked for again (Jellyfin answers again). True when it was one.</summary>
    internal bool RetryImage()
    {
        if (!ImageMissed) return false;
        ImageMissed = false; ImageRequested = false; ImageReady = Task.CompletedTask;
        return true;
    }
    public Task LoadImageAsync(ImageCache? images, bool wide)
    {
        if (images is null) return Task.CompletedTask;
        ImageRequested = true; ImageMissed = false; return ImageReady = LoadArtworkAsync(images, wide);
    }
    private async Task LoadArtworkAsync(ImageCache images, bool wide)
    {
        // Decoded at the size shown (on the sharpest screen), never larger.
        var width = images.Pixels(Width); var shelved = _shelved;
        var request = wide ? images.LandscapeAsync(Item, width) : images.GetAsync(Item, false, width); var cached = request.IsCompletedSuccessfully;
        var bitmap = await request;
        if (shelved != _shelved) return;
        // Asked but not received (Jellyfin out of reach): asked again once it answers (W1-5), never at each scroll. A title
        // without a picture to ask for answers at once, and is not asked again.
        if (bitmap is null) { ImageMissed = !cached; return; }
        // Coming with a page: set with the others, without a fade of its own.
        if (!cached && Environment.TickCount64 < QuietUntil) { await ArrivalsAsync(); if (shelved != _shelved) return; cached = true; }
        var initial = _image.Source is null; _image.Source = bitmap; FrameEvents.Images++;
        if (initial && IsVisible && !cached && !HoverVisible) Motion.Fade(_image, 1, Motion.Normal, 0, Motion.Soft);
    }
    /// <summary>
    /// Until then (<see cref="Environment.TickCount64"/>), a page is coming in (MainWindow.RevealLibrary): the images that
    /// arrive come with it, set together at most every 50 ms, rather than each fading in on its own. A poster fading draws
    /// its picture again at each refresh, and each change draws the page's again: dozens at once held a page coming in, on
    /// a 4K screen at 240 Hz, to a third of its refreshes (more with the badges' shadow, on Séries).
    /// </summary>
    internal static long QuietUntil;
    private static TaskCompletionSource? _arrivals;
    /// <summary>The next time the images held meanwhile are set, all in one frame.</summary>
    private static Task ArrivalsAsync()
    {
        if (_arrivals is { } waiting) return waiting.Task;
        var next = _arrivals = new TaskCompletionSource();
        _ = SetAsync(Math.Clamp(QuietUntil - Environment.TickCount64, 0, 50));
        return next.Task;
        async Task SetAsync(long ms) { await Task.Delay((int)ms); _arrivals = null; next.SetResult(); }
    }
    /// <summary>
    /// Put away by the window, to come back with its page (Films, then Séries, then Films again): made anew, the posters
    /// of a page held the window's thread for some 60 ms. It lets go of its highlight and of its artwork, which the image
    /// cache keeps within its budget: a card put away must not keep it beyond. Asked for again when the card comes back.
    /// </summary>
    internal void Shelve()
    {
        if (HoverVisible) { HoverVisible = false; BeginAnimation(HoverAmountProperty, null); SetValue(HoverAmountProperty, 0d); }
        Release();
    }
    /// <summary>
    /// Lets go of its decoded artwork (a poster of the grid two windows from the screen, <see cref="CardReach.Releases"/>,
    /// or a card put away): its BlurHash shows under it again, and it is asked for again as it comes near the screen
    /// (MainWindow.LoadVisibleArtwork). An image still on its way for it is not set. True when it held one.
    /// </summary>
    internal bool Release()
    {
        _shelved++;
        // A title still coming keeps its poster: it is no Jellyfin picture to ask for again.
        if (!ImageRequested || Item.Arriving is not null || Item.Coming is { Series: null }) return false;
        _image.BeginAnimation(OpacityProperty, null); _image.ClearValue(OpacityProperty); _image.Source = null;
        ImageRequested = false; ImageMissed = false; ImageReady = Task.CompletedTask;
        return true;
    }
    /// <summary>Decoded placeholders, kept by hash: the same poster comes back on every page, and each takes a few kilobytes.</summary>
    private static readonly Dictionary<string, BitmapSource> Blurs = [];
    private static BitmapSource? Blur(MediaItem item, bool wide)
    {
        if (BlurHash.Of(item, wide ? Artwork.Landscape(item) : Artwork.Poster(item)) is not { } hash) return null;
        return Blur(hash, wide ? 16 / 9d : 1 / 1.48);
    }
    /// <summary>A BlurHash decoded for a picture of this aspect (width over height), kept with the cards': also the hidden still of an episode (<see cref="Spoilers"/>).</summary>
    /// <summary>The progress of an episode's or an extra's picture: a 4 px capsule <paramref name="inset"/> px from the edges, a dark track, at least 4 px of white.</summary>
    internal static FrameworkElement ProgressCapsule(double share, double inset)
    {
        var bar = new Grid { Height = 4, Margin = new Thickness(inset, 0, inset, inset), VerticalAlignment = VerticalAlignment.Bottom };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) }); bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - share, GridUnitType.Star) });
        var track = new Border { CornerRadius = new CornerRadius(2), Background = Palette.Get("ProgressTrack") }; Grid.SetColumnSpan(track, 2); bar.Children.Add(track);
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), MinWidth = 4, Background = Palette.Get("Accent") });
        return bar;
    }
    public static BitmapSource? Blur(string hash, double aspect)
    {
        var (width, height) = BlurHash.Size(aspect);
        var key = $"{hash}|{width}|{height}";
        if (Blurs.TryGetValue(key, out var known)) return known;
        if (BlurHash.Decode(hash, width, height) is not { } pixels) return null;
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4); bitmap.Freeze();
        if (Blurs.Count >= 600) Blurs.Clear();
        return Blurs[key] = bitmap;
    }
    /// <summary>
    /// What a card shows and keeps (its item, for the preview): a card is made again when it changes. The summary counts
    /// by its hash, not its text: the key of every title is made at each page the grid adds (a summary of 2 KB each made
    /// a thousand-title library throw away megabytes as it scrolled).
    /// </summary>
    public static string Key(MediaItem item, PlayerSettings settings) => string.Join('|', item.Id, item.Name, item.Overview?.GetHashCode(StringComparison.Ordinal), item.ProductionYear, item.Subtitle, item.UserData.Played, item.EpisodesToWatch, item.UserData.IsFavorite, item.UserData.PlaybackPositionTicks, string.Join(',', item.ImageTags.Values), string.Join(',', item.BackdropImageTags), item.SeasonThumbImageTag, settings.ShowProgress, settings.HideSpoilers, item.Shelf?.Count, item.UserData.PlayedPercentage, item.Arriving?.Status, item.Arriving?.Progress, item.Arriving?.Speed > 0, item.Arriving?.Eta, item.Coming?.Pill, item.Coming?.Line, item.Coming?.Percent);
}
