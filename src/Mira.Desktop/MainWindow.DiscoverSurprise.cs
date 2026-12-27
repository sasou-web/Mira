using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mira.Core;
using Mira.Core.Discover;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « Surprise me » on « Discover » (ogsas, 2026-12-10, /mnt/project-files/decouvrir-v2/vues/S-surprise-*.jpg): a title drawn
// (its movement, the wall of posters: MainWindow.SurpriseWall.cs), then shown across the whole page: why, its name, facts
// and summary, « Get », « Watch now », the trailer, « More info »; under them « Another one » (Space), « Not my kind »
// (N: kept on Jellyfin for the account, never offered again, « Undo » on the notice) and the earlier draws (the last
// four, a click shows one again). Escape goes back to the page. Everything is drawn from what the page already read
// (Surprise.Pool, Core): only the drawn title's page is asked, as « More info » does.
public partial class MainWindow
{
    private DiscoverKind _surpriseKind = DiscoverKind.All;
    private SurpriseLength _surpriseLength = SurpriseLength.Any;
    private SurpriseDraw? _surpriseShown;
    private DiscoverDetail? _surpriseDetail;
    private IReadOnlyList<SurpriseDraw> _surpriseEarlier = [];
    private List<int>? _surpriseRefused;
    private int _surpriseVersion;
    private Button? _surpriseOpen;
    // Built once: the layer's pieces.
    private Image? _surpriseBackdrop;
    private Grid? _surpriseResult;
    private StackPanel? _surpriseHead, _surpriseFilters, _surpriseActions, _surpriseEarlierRow;
    private TextBlock? _surpriseHeading, _surpriseAmong, _surpriseWhy, _surpriseName, _surpriseFacts, _surpriseOverview;
    private Button? _surpriseAnother, _surpriseRefuse;

    /// <summary>The page's edges (as DiscoverRows': past the rail), and under the bar at the top.</summary>
    private const double SurpriseLeft = 112, SurpriseRight = 44, SurpriseTop = 96;

    private bool SurpriseOpen => SurpriseLayer.Visibility == Visibility.Visible;

    /// <summary>« Surprise me » beside the tabs of the page's heading.</summary>
    private Button SurpriseButton()
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new Icon { Kind = "dice", Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) });
        content.Children.Add(new TextBlock { Text = Surprise.Button, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Content = content };
        // Left of the tabs on screen, so first for Tab too (recette W-c, the Dell, 2026-12-19: it came after Anime).
        DockPanel.SetDock(button, Dock.Right); KeyboardNavigation.SetTabIndex(button, 0);
        button.Click += (_, _) => _ = OpenSurpriseAsync();
        return _surpriseOpen = button;
    }

    private async Task OpenSurpriseAsync()
    {
        if (_discover is not { } known) return;
        BuildSurprise();
        ClearSurprise(); _surpriseEarlier = [];
        _surpriseHeading!.Text = Surprise.Picking; _surpriseAmong!.Text = "";
        SurpriseLayer.Visibility = Visibility.Visible;
        Motion.Reveal(SurpriseLayer, Motion.Normal, 0);
        SurpriseLayer.UpdateLayout(); PlaceSurpriseWall();
        // Space and N answer from the first draw on, before any button of it shows.
        SurpriseLayer.Focus();
        if (_surpriseRefused is null && _client is { } client)
        {
            try { _surpriseRefused = await client.NotMyKindAsync(_connectionLifetime.Token); }
            catch (Exception ex) when (ex is OperationCanceledException || IsExpected(ex) || ex is System.Text.Json.JsonException) { /* Asked again the next time: kept empty, the titles refused came back for the whole session. */ }
            if (!ReferenceEquals(client, _client) || !SurpriseOpen || !ReferenceEquals(known.Page, _discover?.Page)) return;
        }
        await DrawSurpriseAsync();
    }

    /// <summary>Back to the page (Escape, « Discover » at the top), where it was.</summary>
    private async Task CloseSurpriseAsync()
    {
        var version = ++_surpriseVersion;
        StopSurpriseRun(fading: true);
        if (SurpriseLayer.IsKeyboardFocusWithin) _surpriseOpen?.Focus();
        await Motion.HideAsync(SurpriseLayer, Motion.Normal);
        if (version == _surpriseVersion) ClearSurprise();
    }

    private void SurpriseActions(DiscoverTitle title)
    {
        _surpriseActions!.Children.Clear();
        if (_torlinkEnabled && _downloadsOffered && MayDownload)
        {
            var get = ActionButton("Primary", "download", L("Obtenir", "Get"));
            get.Click += async (_, _) => { await CloseSurpriseAsync(); await GetDiscoveredAsync(title); };
            _surpriseActions.Children.Add(get);
            if (WatchNowAvailable && !title.Show)
            {
                var watch = ActionButton("PlayerPill", "play", L("Regarder maintenant", "Watch now"));
                watch.ToolTip = L("Lu pendant qu’il arrive sur le PC de Jellyfin", "Plays while it arrives on Jellyfin’s PC");
                watch.Click += async (_, _) => { if (MayDownload && WatchNowAvailable) await WatchNowAsync(Discovery.WatchTarget(title, _surpriseDetail)); };
                _surpriseActions.Children.Add(watch);
            }
        }
        if (Discovery.TrailerLink(_surpriseDetail?.Trailer) is { } link)
        {
            var trailer = ActionButton("PlayerPill", "trailer", L("Bande-annonce", "Trailer"));
            trailer.ToolTip = L("S’ouvre sur YouTube, dans ton navigateur", "Opens YouTube in your browser");
            trailer.Click += (_, _) => OpenWebPage(link.AbsoluteUri);
            _surpriseActions.Children.Add(trailer);
        }
        var more = ActionButton("PlayerPill", "info", L("Plus d’infos", "More info"));
        more.Click += async (_, _) =>
        {
            await CloseSurpriseAsync();
            var row = _discover?.Page.Rows.FirstOrDefault(r => r.Titles.Any(x => x.Key == title.Key));
            await OpenDiscoveredAsync(title, row?.Title ?? Surprise.Kicker, row?.Why ?? "", row?.Titles ?? [title]);
        };
        _surpriseActions.Children.Add(more);
    }

    /// <summary>
    /// The last draws, the newest last and ringed while it is the one shown; a click shows one again. From the first draw on
    /// (its poster lands there), named once there are two. Returns the shown one's poster (<paramref name="shown"/>).
    /// </summary>
    private Squircle? ShowSurpriseEarlier(IReadOnlyList<SurpriseDraw> earlier, SurpriseDraw shown)
    {
        Squircle? slot = null;
        _surpriseEarlierRow!.Children.Clear();
        if (earlier.Count > 1) _surpriseEarlierRow.Children.Add(new TextBlock { Text = Surprise.EarlierDraws, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextSecondary"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
        foreach (var draw in earlier)
        {
            var current = draw.Title.Key == shown.Title.Key;
            var image = new Image { Stretch = Stretch.UniformToFill };
            var radius = new CornerRadius(8);
            var face = new Squircle { CornerRadius = radius, ClipContent = true, Background = Palette.Get("Raised"), Child = image };
            var frame = new Squircle { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), BorderBrush = current ? Palette.Get("Text") : Brushes.Transparent, Padding = new Thickness(2), Child = face };
            var button = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(0), Margin = new Thickness(8, 0, 0, 0), Width = 54, Height = 78, Content = frame, ToolTip = draw.Title.Name, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
            button.Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
            System.Windows.Automation.AutomationProperties.SetName(button, draw.Title.Name);
            if (current) slot = face; else button.Click += (_, _) => _ = ShowSurpriseAgainAsync(draw, face);
            _surpriseEarlierRow.Children.Add(button);
            if (_images is { } images) _ = Load(images, image, draw.Title.Poster);
        }
        return slot;

        static async Task Load(Services.ImageCache images, Image image, string? poster) { if (await images.TmdbAsync(poster, images.Pixels(50)) is { } bitmap) image.Source = bitmap; }
    }

    /// <summary>« Not my kind »: kept on Jellyfin for this account, another title drawn at once; « Undo » on the notice takes it back.</summary>
    private async Task RefuseSurpriseAsync()
    {
        if (_surpriseShown is not { } shown || _client is not { } client) return;
        var key = shown.Title.Key;
        _surpriseRefused = [.. (_surpriseRefused ?? []).Where(x => x != key), key];
        _surpriseEarlier = _surpriseEarlier.Where(x => x.Title.Key != key).ToList();
        // Said once the next title is there: during the draw it would cover its words (Dell, 2026-12-21).
        var drawing = DrawSurpriseAsync();
        try
        {
            _surpriseRefused = await client.SetNotMyKindAsync(key, refused: true, _connectionLifetime.Token);
            await drawing;
            SetNotice(Surprise.Refused(shown.Title.Name), Surprise.Undo, () => _ = ForgiveSurpriseAsync(client, key));
        }
        catch (Exception ex) when (ex is OperationCanceledException || IsExpected(ex) || ex is System.Text.Json.JsonException)
        {
            SetError(L("Jellyfin n’a pas pu garder ce refus : ce titre pourra revenir.", "Jellyfin couldn’t keep this: the title may come back."));
        }
    }

    private async Task ForgiveSurpriseAsync(JellyfinClient client, int key)
    {
        try { _surpriseRefused = await client.SetNotMyKindAsync(key, refused: false, _connectionLifetime.Token); }
        catch (Exception ex) when (ex is OperationCanceledException || IsExpected(ex) || ex is System.Text.Json.JsonException) { SetError(L("Jellyfin n’a pas répondu.", "Jellyfin didn’t answer.")); }
    }

    /// <summary>The layer's pieces, built the first time it opens (in the language of the time).</summary>
    private void BuildSurprise()
    {
        if (_surpriseBackdrop is not null) return;
        SurpriseLayer.Focusable = true; SurpriseLayer.FocusVisualStyle = null;
        BuildSurpriseWall();

        // The draw: « Picking one for you… » and among how many, under the wall (PlaceSurpriseWall).
        _surpriseHead = new StackPanel { VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        _surpriseHead.Children.Add(_surpriseHeading = new TextBlock { Text = Surprise.Picking, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 900, FontSize = 32, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Text"), HorizontalAlignment = HorizontalAlignment.Center });
        _surpriseHead.Children.Add(_surpriseAmong = new TextBlock { FontSize = 16, Foreground = Palette.Get("TextSecondary"), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 640, Margin = new Thickness(0, 12, 0, 0) });
        SurpriseLayer.Children.Add(_surpriseHead);

        // The title drawn: its words at the bottom left, « Another one », « Not my kind », the earlier draws under them.
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 900 };
        var kicker = new StackPanel { Orientation = Orientation.Horizontal };
        kicker.Children.Add(new Icon { Kind = "dice", Width = 16, Height = 16, Foreground = Palette.Get("TextSecondary"), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        kicker.Children.Add(_surpriseWhy = DiscoverTile.Kicker("", 13));
        words.Children.Add(kicker);
        words.Children.Add(_surpriseName = new TextBlock { FontSize = 80, LineHeight = 88, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Text"), TextWrapping = TextWrapping.Wrap, MaxHeight = 180, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 12, 0, 16) });
        words.Children.Add(_surpriseFacts = new TextBlock { FontSize = 18, Foreground = Palette.Get("TextSecondary"), TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(_surpriseOverview = new TextBlock { FontSize = 18, LineHeight = 28, Foreground = Palette.Get("TextBody"), TextWrapping = TextWrapping.Wrap, MaxHeight = 56, MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 12, 0, 0) });
        words.Children.Add(_surpriseActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 24, 0, 0) });

        var bar = new DockPanel { Margin = new Thickness(0, 48, 0, 0), LastChildFill = false };
        _surpriseAnother = new Button { Style = (Style)FindResource("PlayerPill"), Padding = new Thickness(24, 12, 16, 12), Content = Labelled("dice", Surprise.Another, "Space", 18) };
        _surpriseAnother.Click += (_, _) => AnotherSurprise();
        System.Windows.Automation.AutomationProperties.SetName(_surpriseAnother, Surprise.Another);
        _surpriseRefuse = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(16, 12, 12, 12), Margin = new Thickness(16, 0, 0, 0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Content = Labelled(null, Surprise.NotMyKind, "N", 16) };
        _surpriseRefuse.Click += (_, _) => _ = RefuseSurpriseAsync();
        System.Windows.Automation.AutomationProperties.SetName(_surpriseRefuse, Surprise.NotMyKind);
        bar.Children.Add(_surpriseAnother); bar.Children.Add(_surpriseRefuse);
        _surpriseEarlierRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_surpriseEarlierRow, Dock.Right);
        bar.Children.Add(_surpriseEarlierRow);
        var bottom = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        bottom.Children.Add(words); bottom.Children.Add(bar);
        _surpriseResult = new Grid { Margin = new Thickness(SurpriseLeft, SurpriseTop, SurpriseRight, 40), Visibility = Visibility.Collapsed };
        _surpriseResult.Children.Add(bottom);
        SurpriseLayer.Children.Add(_surpriseResult);
        _surpriseLines = [kicker, _surpriseName, _surpriseFacts, _surpriseOverview, _surpriseActions, bar];
        foreach (var line in _surpriseLines) line.RenderTransform = new TranslateTransform();
        SurpriseLayer.Children.Add(_surpriseFlight = new SurpriseFlight { Visibility = Visibility.Collapsed });

        // At the top: back to « Discover » (Esc), the filters, which never move.
        var back = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(8), Background = Brushes.Transparent, BorderThickness = new Thickness(0), ToolTip = L("Retour à Découvrir · Échap", "Back to Discover · Esc") };
        var backContent = new StackPanel { Orientation = Orientation.Horizontal };
        backContent.Children.Add(new Icon { Kind = "back", Width = 18, Height = 18, Margin = new Thickness(0, 0, 12, 0) });
        backContent.Children.Add(new TextBlock { Text = Magazine.Title, FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        backContent.Children.Add(Keycap(L("Échap", "Esc"), 13));
        back.Content = backContent;
        System.Windows.Automation.AutomationProperties.SetName(back, L("Retour à Découvrir", "Back to Discover"));
        back.Click += (_, _) => _ = CloseSurpriseAsync();
        var top = new DockPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(SurpriseLeft - 8, 40, SurpriseRight, 0), LastChildFill = false };
        top.Children.Add(back);
        _surpriseFilters = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 48, 0) };
        DockPanel.SetDock(_surpriseFilters, Dock.Right);
        top.Children.Add(_surpriseFilters);
        SurpriseLayer.Children.Add(top);

        _surpriseFilters.Children.Add(Track("SurpriseKind", Enum.GetValues<DiscoverKind>().Select(k => (Surprise.Kind(k), (object)k)).ToList(), _surpriseKind, value => _surpriseKind = (DiscoverKind)value, L("Quoi tirer", "What to draw")));
        _surpriseFilters.Children.Add(Track("SurpriseLength", Enum.GetValues<SurpriseLength>().Select(k => (Surprise.Length(k), (object)k)).ToList(), _surpriseLength, value => _surpriseLength = (SurpriseLength)value, L("Durée", "Length")));

        SurpriseLayer.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is TextBox) return;
            // Held down, a key draws once.
            if (e.Key == Key.Space && (_surpriseRun is not null || _surpriseShown is not null)) { e.Handled = true; if (!e.IsRepeat) AnotherSurprise(); }
            else if (e.Key == Key.N && _surpriseShown is not null) { e.Handled = true; if (!e.IsRepeat) _ = RefuseSurpriseAsync(); }
        };

        Border Track(string group, IReadOnlyList<(string Text, object Value)> parts, object chosen, Action<object> choose, string name)
        {
            var track = new ChoiceTrack();
            System.Windows.Automation.AutomationProperties.SetName(track, name);
            foreach (var (text, value) in parts)
            {
                var choice = new ChoiceButton { Style = (Style)FindResource("PlayerSpeedChoice"), GroupName = group, Content = text, MinWidth = 76, FontSize = 14, MinHeight = 40, IsChecked = Equals(value, chosen) };
                choice.Checked += (_, _) =>
                {
                    choose(value);
                    if (SurpriseOpen) _ = DrawSurpriseAsync();
                };
                track.Children.Add(choice);
            }
            return new Border { Style = (Style)FindResource("PlayerSlider"), Margin = new Thickness(8, 0, 0, 0), Child = track };
        }
    }

    /// <summary>The page darkened where the words sit: from the left, from the bottom, and a little at the top for the bar.</summary>
    private static FrameworkElement Shades()
    {
        var shade = new Grid { IsHitTestVisible = false, Background = Brushes.Transparent };
        var across = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        across.GradientStops.Add(new GradientStop(Color.FromArgb(0xD9, 0, 0, 0), 0)); across.GradientStops.Add(new GradientStop(Color.FromArgb(0x66, 0, 0, 0), 0.45)); across.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.8));
        var down = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        down.GradientStops.Add(new GradientStop(Color.FromArgb(0x80, 0, 0, 0), 0)); down.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.2));
        down.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.45)); down.GradientStops.Add(new GradientStop(Color.FromArgb(0xE6, 0, 0, 0), 1));
        across.Freeze(); down.Freeze();
        shade.Children.Add(new Border { Background = across }); shade.Children.Add(new Border { Background = down });
        return shade;
    }

    /// <summary>A button's words with the key that does the same beside them (« Another one  Space »).</summary>
    private static StackPanel Labelled(string? icon, string text, string key, double size)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        if (icon is not null) content.Children.Add(new Icon { Kind = icon, Width = size + 2, Height = size + 2, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(Keycap(key, 13));
        return content;
    }

    /// <summary>A key's name in a small raised cap (« Esc », « Space », « N »).</summary>
    private static Border Keycap(string key, double size) => new()
    {
        Background = Palette.Get("Raised2"), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 4), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = key, FontSize = size, FontWeight = FontWeights.Bold, Foreground = Palette.Get("Text") },
    };
}
