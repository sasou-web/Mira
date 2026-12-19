using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Mira.Core;
using Mira.Core.Discover;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « Surprise me » on « Discover » (ogsas, 2026-12-10, /mnt/project-files/decouvrir-v2/vues/S-surprise-*.jpg): about a second
// of posters going by (« Picking one for you… », among how many, the draw's filters), then the title drawn across the whole
// page: why, its name, facts and summary, « Get », « Watch now », the trailer, « More info »; under them « Another one »
// (Space), « Not my kind » (N: kept on Jellyfin for the account, never offered again, « Undo » on the notice) and the
// earlier draws (the last four, a click shows one again). Escape goes back to the page. Everything is drawn from what
// the page already read (Surprise.Pool, Core): only the drawn title's page is asked, as « More info » does.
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
    private Grid? _surpriseDrawing, _surpriseResult;
    private StackPanel? _surpriseReel, _surpriseFilters, _surpriseActions, _surpriseEarlierRow;
    private Border? _surpriseFiltersHost, _surpriseFiltersTop;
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
        _surpriseEarlier = []; _surpriseShown = null;
        SurpriseLayer.Visibility = Visibility.Visible;
        Motion.Reveal(SurpriseLayer, Motion.Normal, 0);
        if (_surpriseRefused is null && _client is { } client)
        {
            try { _surpriseRefused = await client.NotMyKindAsync(_connectionLifetime.Token); }
            catch (Exception ex) when (ex is OperationCanceledException || IsExpected(ex) || ex is System.Text.Json.JsonException) { _surpriseRefused = []; }
            if (!ReferenceEquals(client, _client) || !SurpriseOpen || !ReferenceEquals(known.Page, _discover?.Page)) return;
        }
        await DrawSurpriseAsync();
    }

    /// <summary>Back to the page (Escape, « Discover » at the top), where it was.</summary>
    private async Task CloseSurpriseAsync()
    {
        ++_surpriseVersion;
        if (SurpriseLayer.IsKeyboardFocusWithin) _surpriseOpen?.Focus();
        await Motion.HideAsync(SurpriseLayer, Motion.Normal);
        _surpriseBackdrop!.Source = null;
    }

    /// <summary>
    /// A draw: the posters go by about a second while the title drawn is read (its length, for « Under 2 hr »: a film too
    /// long is put aside and another drawn, a few times at most), then it fills the page.
    /// </summary>
    private async Task DrawSurpriseAsync(SurpriseDraw? again = null)
    {
        if (_discover is not { } known) return;
        var client = known.Client;
        var version = ++_surpriseVersion;
        var pool = Surprise.Pool(known.Page, _surpriseKind, new HashSet<int>(_surpriseRefused ?? []), DiscoverToday, _surpriseLength);
        // Under 2 hr, films only: « Among 40 films ».
        _surpriseHeading!.Text = Surprise.Picking;
        _surpriseAmong!.Text = Surprise.Among(pool.Count, _surpriseLength == SurpriseLength.Short && _surpriseKind == DiscoverKind.All ? DiscoverKind.Movies : _surpriseKind);
        ShowSurpriseStage(drawing: true);
        _surpriseShown = null;
        if (pool.Count == 0 && again is null) { ShowSurpriseNothing(); return; }
        var reel = Task.Delay(Motion.Reduced ? 250 : 1000);
        // The reel turns while this draw lasts, never behind its result: it asked for five posters every tenth of a
        // second for as long as the page stayed open (GPT-C06).
        using var spinning = new CancellationTokenSource();
        _ = SpinReelAsync(Surprise.Reel(pool, known.Page, _surpriseLength), version, spinning.Token);
        try
        {
            SurpriseDraw? drawn = again;
            DiscoverDetail? detail = null;
            var recent = _surpriseEarlier.Select(x => x.Title.Key).ToList();
            var aside = new HashSet<int>();
            for (var i = 0; drawn is null && i < Surprise.Tries; i++)
            {
                var candidate = Surprise.Draw(pool.Where(x => !aside.Contains(x.Title.Key)).ToList(), recent, Random.Shared);
                if (candidate is null) break;
                detail = await SurpriseDetailAsync(client, candidate.Title);
                if (version != _surpriseVersion) return;
                if (Surprise.Fits(detail, _surpriseLength)) drawn = candidate; else aside.Add(candidate.Title.Key);
            }
            if (again is not null) detail = await SurpriseDetailAsync(client, again.Title);
            await reel;
            if (version != _surpriseVersion) return;
            spinning.Cancel();
            if (drawn is null) { ShowSurpriseNothing(); return; }
            _surpriseShown = drawn; _surpriseDetail = detail;
            _surpriseEarlier = Surprise.Remember(_surpriseEarlier, drawn);
            await ShowSurpriseTitleAsync(drawn, version);
        }
        finally { spinning.Cancel(); }
    }

    private async Task<DiscoverDetail?> SurpriseDetailAsync(JellyfinClient client, DiscoverTitle title)
    {
        try { return await DiscoverLoader.DetailAsync(client, title.Id, _connectionLifetime.Token, title.Show); }
        catch (Exception ex) when (ex is OperationCanceledException || IsExpected(ex) || ex is System.Text.Json.JsonException) { return null; }
    }

    /// <summary>Five posters of the pool, the middle one large and ringed, changing every tenth of a second while the draw lasts.</summary>
    private async Task SpinReelAsync(IReadOnlyList<SurpriseDraw> pool, int version, CancellationToken stop)
    {
        if (_images is not { } images || pool.Count == 0) return;
        var posters = pool.Where(x => x.Title.Poster is not null).OrderBy(_ => Random.Shared.Next()).Take(14).ToList();
        if (posters.Count == 0) return;
        var shown = _surpriseReel!.Children.OfType<FrameworkElement>().Select(x => (Image)((Grid)((Squircle)x).Child).Children[0]).ToList();
        for (var turn = 0; version == _surpriseVersion && SurpriseOpen && !stop.IsCancellationRequested; turn++)
        {
            for (var i = 0; i < shown.Count; i++)
            {
                var poster = posters[(turn + i) % posters.Count].Title.Poster;
                var bitmap = await images.TmdbAsync(poster, i == 2 ? 320 : 200);
                if (version != _surpriseVersion || stop.IsCancellationRequested) return;
                shown[i].Source = bitmap;
            }
            await Task.Delay(Motion.Reduced ? 400 : 110);
        }
    }

    /// <summary>The title drawn across the page: its backdrop, why, its name, facts and summary, its actions, the earlier draws.</summary>
    private async Task ShowSurpriseTitleAsync(SurpriseDraw draw, int version)
    {
        var title = draw.Title;
        _surpriseWhy!.Text = (Surprise.Kicker + "  ·  " + draw.Why).ToUpper(Lang.Culture);
        _surpriseName!.Text = title.Name;
        _surpriseFacts!.Text = Discovery.Facts(title, _surpriseDetail, DiscoverToday);
        _surpriseOverview!.Text = title.Overview ?? "";
        SurpriseActions(title);
        ShowSurpriseEarlier();
        _surpriseBackdrop!.Opacity = 0;
        ShowSurpriseStage(drawing: false);
        Motion.Reveal(_surpriseResult!, Motion.Normal, 12);
        _surpriseAnother!.Focus();
        if (_images is { } images && await images.TmdbAsync(title.Backdrop, 1920, first: true) is { } bitmap && version == _surpriseVersion)
        {
            _surpriseBackdrop.Source = bitmap; Motion.Fade(_surpriseBackdrop, 1, Motion.Slow, 0, Motion.Soft);
        }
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

    /// <summary>The last draws, the newest last and ringed while it is the one shown; a click shows one again.</summary>
    private void ShowSurpriseEarlier()
    {
        _surpriseEarlierRow!.Children.Clear();
        if (_surpriseEarlier.Count < 2) { _surpriseEarlierRow.Visibility = Visibility.Collapsed; return; }
        _surpriseEarlierRow.Visibility = Visibility.Visible;
        _surpriseEarlierRow.Children.Add(new TextBlock { Text = Surprise.EarlierDraws, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextSecondary"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
        foreach (var draw in _surpriseEarlier)
        {
            var current = draw.Title.Key == _surpriseShown?.Title.Key;
            var image = new Image { Stretch = Stretch.UniformToFill };
            var radius = new CornerRadius(8);
            var face = new Squircle { CornerRadius = radius, ClipContent = true, Background = Palette.Get("Raised"), Child = image };
            var frame = new Squircle { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), BorderBrush = current ? Palette.Get("Text") : Brushes.Transparent, Padding = new Thickness(2), Child = face };
            var button = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(0), Margin = new Thickness(8, 0, 0, 0), Width = 54, Height = 78, Content = frame, ToolTip = draw.Title.Name, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
            button.Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
            System.Windows.Automation.AutomationProperties.SetName(button, draw.Title.Name);
            if (!current) button.Click += (_, _) => _ = DrawSurpriseAsync(draw);
            _surpriseEarlierRow.Children.Add(button);
            if (_images is { } images) _ = Load(images, image, draw.Title.Poster);
        }

        static async Task Load(Services.ImageCache images, Image image, string? poster) => image.Source = await images.TmdbAsync(poster, images.Pixels(50));
    }

    /// <summary>« Not my kind »: kept on Jellyfin for this account, another title drawn at once; « Undo » on the notice takes it back.</summary>
    private async Task RefuseSurpriseAsync()
    {
        if (_surpriseShown is not { } shown || _client is not { } client) return;
        var key = shown.Title.Key;
        _surpriseRefused = [.. (_surpriseRefused ?? []).Where(x => x != key), key];
        _surpriseEarlier = _surpriseEarlier.Where(x => x.Title.Key != key).ToList();
        _ = DrawSurpriseAsync();
        try
        {
            _surpriseRefused = await client.SetNotMyKindAsync(key, refused: true, _connectionLifetime.Token);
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

    private void ShowSurpriseStage(bool drawing)
    {
        _surpriseDrawing!.Visibility = drawing ? Visibility.Visible : Visibility.Collapsed;
        _surpriseResult!.Visibility = drawing ? Visibility.Collapsed : Visibility.Visible;
        _surpriseReel!.Visibility = Visibility.Visible;
        // The filters: under the reel while drawing, at the top once a title fills the page.
        var host = drawing ? _surpriseFiltersHost! : _surpriseFiltersTop!;
        if (_surpriseFilters!.Parent is Border from && !ReferenceEquals(from, host)) from.Child = null;
        host.Child = _surpriseFilters;
        _surpriseFiltersTop!.Visibility = drawing ? Visibility.Collapsed : Visibility.Visible;
        if (drawing) { _surpriseBackdrop!.Source = null; _surpriseAmong!.Visibility = Visibility.Visible; }
    }

    /// <summary>Nothing left with these filters: said in place of « Picking one for you… », the filters still there (Dell, 2026-12-18: the heading stayed).</summary>
    private void ShowSurpriseNothing()
    {
        ++_surpriseVersion;
        _surpriseReel!.Visibility = Visibility.Collapsed;
        var (title, text) = Surprise.Nothing(_surpriseKind, _surpriseLength);
        _surpriseHeading!.Text = title;
        _surpriseAmong!.Text = text;
    }

    /// <summary>The layer's pieces, built the first time it opens (in the language of the time).</summary>
    private void BuildSurprise()
    {
        if (_surpriseBackdrop is not null) return;
        _surpriseBackdrop = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(_surpriseBackdrop, BitmapScalingMode.HighQuality);
        SurpriseLayer.Children.Add(_surpriseBackdrop);
        SurpriseLayer.Children.Add(Shades());

        // The draw: the reel, « Picking one for you… », among how many, the filters.
        _surpriseReel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        for (var i = 0; i < 5; i++)
        {
            var middle = i == 2;
            var width = middle ? 320 : i is 1 or 3 ? 240 : 150;
            var image = new Image { Stretch = Stretch.UniformToFill };
            var picture = new Grid(); picture.Children.Add(image);
            var poster = new Squircle
            {
                CornerRadius = new CornerRadius(16), ClipContent = !middle, Background = Palette.Get("Raised"), Width = width, Height = width * 1.48, Margin = new Thickness(middle ? 24 : 12, 0, middle ? 24 : 12, 0),
                VerticalAlignment = VerticalAlignment.Center, Child = picture, BorderBrush = middle ? Palette.Get("Text") : null, BorderThickness = middle ? new Thickness(2) : new Thickness(0),
                Opacity = middle ? 1 : i is 1 or 3 ? 0.7 : 0.35,
            };
            if (middle) poster.ClipContent = true;
            else poster.Effect = new BlurEffect { Radius = i is 1 or 3 ? 6 : 12 };
            _surpriseReel.Children.Add(poster);
        }
        _surpriseAmong = new TextBlock { FontSize = 16, Foreground = Palette.Get("TextSecondary"), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 640, Margin = new Thickness(0, 12, 0, 0) };
        _surpriseFiltersHost = new Border { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 32, 0, 0) };
        var drawing = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        drawing.Children.Add(_surpriseReel);
        drawing.Children.Add(_surpriseHeading = new TextBlock { Text = Surprise.Picking, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 900, FontSize = 32, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("Text"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 56, 0, 0) });
        drawing.Children.Add(_surpriseAmong);
        drawing.Children.Add(_surpriseFiltersHost);
        _surpriseDrawing = new Grid { Margin = new Thickness(SurpriseLeft, SurpriseTop, SurpriseRight, 40) };
        // A small window: the whole draw scaled down to fit, never cut (the reel alone is 1,100 px wide and 470 tall).
        _surpriseDrawing.Children.Add(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = drawing });
        SurpriseLayer.Children.Add(_surpriseDrawing);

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
        _surpriseAnother.Click += (_, _) => _ = DrawSurpriseAsync();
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

        // At the top: back to « Discover » (Esc), the filters once a title is shown.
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
        _surpriseFiltersTop = new Border { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 48, 0) };
        DockPanel.SetDock(_surpriseFiltersTop, Dock.Right);
        top.Children.Add(_surpriseFiltersTop);
        SurpriseLayer.Children.Add(top);

        _surpriseFilters = new StackPanel { Orientation = Orientation.Horizontal };
        _surpriseFilters.Children.Add(Track("SurpriseKind", Enum.GetValues<DiscoverKind>().Select(k => (Surprise.Kind(k), (object)k)).ToList(), _surpriseKind, value => _surpriseKind = (DiscoverKind)value, L("Quoi tirer", "What to draw")));
        _surpriseFilters.Children.Add(Track("SurpriseLength", Enum.GetValues<SurpriseLength>().Select(k => (Surprise.Length(k), (object)k)).ToList(), _surpriseLength, value => _surpriseLength = (SurpriseLength)value, L("Durée", "Length")));

        SurpriseLayer.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is TextBox) return;
            if (e.Key == Key.Space && _surpriseResult.Visibility == Visibility.Visible) { e.Handled = true; _ = DrawSurpriseAsync(); }
            else if (e.Key == Key.N && _surpriseShown is not null) { e.Handled = true; _ = RefuseSurpriseAsync(); }
        };

        Border Track(string group, IReadOnlyList<(string Text, object Value)> parts, object chosen, Action<object> choose, string name)
        {
            var track = new ChoiceTrack();
            System.Windows.Automation.AutomationProperties.SetName(track, name);
            foreach (var (text, value) in parts)
            {
                var choice = new RadioButton { Style = (Style)FindResource("PlayerSpeedChoice"), GroupName = group, Content = text, MinWidth = 76, FontSize = 14, MinHeight = 40, IsChecked = Equals(value, chosen) };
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
