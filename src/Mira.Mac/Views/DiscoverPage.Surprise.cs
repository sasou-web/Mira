using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Core.Discover;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

// « Surprise me », as on Windows (MainWindow.DiscoverSurprise.cs; ogsas, 2026-12-10, vues/S-surprise-*.jpg): about a
// second of posters going by (« Picking one for you… », among how many, the filters), then the title drawn across the
// page: why, its name, facts and summary, « Get », « Watch now », the trailer, « More info »; « Another one » (Space),
// « Not my kind » (N: kept on Jellyfin for the account, « Undo » on the notice), the earlier draws. Escape: back to the
// page. The page's ScrollViewer gives its place to the layer while it is open (Content), and takes it back after.
public sealed partial class DiscoverPage
{
    private DiscoverKind _surpriseKind = DiscoverKind.All;
    private SurpriseLength _surpriseLength = SurpriseLength.Any;
    private SurpriseDraw? _surpriseShown;
    private DiscoverDetail? _surpriseDetail;
    private IReadOnlyList<SurpriseDraw> _surpriseEarlier = [];
    private List<int>? _surpriseRefused;
    private int _surpriseVersion;
    private Button? _surpriseButton;
    private Grid? _surprise, _surpriseDrawing, _surpriseResult;
    private Image? _surpriseBackdrop;
    private StackPanel? _surpriseReel, _surpriseFilters, _surpriseActions, _surpriseEarlierRow;
    private Border? _surpriseFiltersHost, _surpriseFiltersTop;
    private TextBlock? _surpriseHeading, _surpriseAmong, _surpriseWhy, _surpriseName, _surpriseFacts, _surpriseOverview;
    private Button? _surpriseAnother;

    /// <summary>Under the bar at the top (back, the filters).</summary>
    private const double Top = 96;

    public bool SurpriseOpen => _surprise is not null && ReferenceEquals(Content, _surprise);
    /// <summary>For the self-check: the title drawn, the earlier draws, whether a draw is going.</summary>
    public string? SurpriseShown => SurpriseOpen && _surpriseResult?.IsVisible == true ? _surpriseShown?.Title.Name : null;
    public int SurpriseEarlierCount => _surpriseEarlier.Count;
    public Task SurpriseForCheckAsync() => OpenSurpriseAsync();
    public Task AnotherForCheckAsync() => DrawSurpriseAsync();

    /// <summary>« Surprise me » beside the tabs of the page's heading.</summary>
    private Button SurpriseButton()
    {
        var button = Ui.Action(Surprise.Button, "dice", "", () => _ = OpenSurpriseAsync());
        button.VerticalAlignment = VerticalAlignment.Center; button.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(button, Dock.Right);
        return _surpriseButton = button;
    }

    private async Task OpenSurpriseAsync()
    {
        if (_page is not { } page || Shell.Session is not { } session) return;
        BuildSurprise();
        _surpriseEarlier = []; _surpriseShown = null;
        Content = _surprise;
        Motion.Reveal(_surprise!, Motion.Normal, 0);
        if (_surpriseRefused is null)
        {
            try { _surpriseRefused = await session.Client.NotMyKindAsync(session.Lifetime); }
            catch (Exception ex) when (ex is OperationCanceledException || Errors.Expected(ex) || ex is System.Text.Json.JsonException) { _surpriseRefused = []; }
            if (!ReferenceEquals(session, Shell.Session) || !SurpriseOpen || !ReferenceEquals(page, _page)) return;
        }
        await DrawSurpriseAsync();
    }

    /// <summary>Back to the page, where it was (Escape, « Discover » at the top).</summary>
    public void CloseSurprise()
    {
        ++_surpriseVersion;
        if (!SurpriseOpen) return;
        Content = _scroll;
        _surpriseBackdrop!.Source = null;
        _surpriseButton?.Focus();
    }

    /// <summary>A draw: the posters go by about a second while the title drawn is read (its length, for « Under 2 hr »), then it fills the page.</summary>
    private async Task DrawSurpriseAsync(SurpriseDraw? again = null)
    {
        if (_page is not { } page || Shell.Session is not { } session) return;
        var version = ++_surpriseVersion;
        var pool = Surprise.Pool(page, _surpriseKind, new HashSet<int>(_surpriseRefused ?? []), Today, _surpriseLength);
        // Under 2 hr, films only: « Among 40 films ».
        _surpriseHeading!.Text = Surprise.Picking;
        _surpriseAmong!.Text = Surprise.Among(pool.Count, _surpriseLength == SurpriseLength.Short && _surpriseKind == DiscoverKind.All ? DiscoverKind.Movies : _surpriseKind);
        ShowSurpriseStage(drawing: true);
        _surpriseShown = null;
        if (pool.Count == 0 && again is null) { ShowSurpriseNothing(); return; }
        var reel = Task.Delay(MacMotion.Reduced ? 250 : 1000);
        _ = SpinReelAsync(session, Surprise.Reel(pool, page, _surpriseLength), version);
        var drawn = again;
        DiscoverDetail? detail = null;
        var recent = _surpriseEarlier.Select(x => x.Title.Key).ToList();
        var aside = new HashSet<int>();
        for (var i = 0; drawn is null && i < Surprise.Tries; i++)
        {
            var candidate = Surprise.Draw(pool.Where(x => !aside.Contains(x.Title.Key)).ToList(), recent, Random.Shared);
            if (candidate is null) break;
            detail = await DetailAsync(session, candidate.Title);
            if (version != _surpriseVersion) return;
            if (Surprise.Fits(detail, _surpriseLength)) drawn = candidate; else aside.Add(candidate.Title.Key);
        }
        if (again is not null) detail = await DetailAsync(session, again.Title);
        await reel;
        if (version != _surpriseVersion) return;
        if (drawn is null) { ShowSurpriseNothing(); return; }
        _surpriseShown = drawn; _surpriseDetail = detail;
        _surpriseEarlier = Surprise.Remember(_surpriseEarlier, drawn);
        await ShowSurpriseTitleAsync(session, drawn, version);
    }

    private static async Task<DiscoverDetail?> DetailAsync(Session session, DiscoverTitle title)
    {
        try { return await DiscoverLoader.DetailAsync(session.Client, title.Id, session.Lifetime, title.Show); }
        catch (Exception ex) when (ex is OperationCanceledException || Errors.Expected(ex) || ex is System.Text.Json.JsonException) { return null; }
    }

    /// <summary>Five posters of the pool, the middle one large and ringed, changing every tenth of a second while the draw lasts.</summary>
    private async Task SpinReelAsync(Session session, IReadOnlyList<SurpriseDraw> pool, int version)
    {
        var posters = pool.Where(x => x.Title.Poster is not null).OrderBy(_ => Random.Shared.Next()).Take(14).ToList();
        if (posters.Count == 0) return;
        var shown = _surpriseReel!.Children.OfType<Border>().Select(x => (Image)x.Child!).ToList();
        for (var turn = 0; version == _surpriseVersion && SurpriseOpen; turn++)
        {
            for (var i = 0; i < shown.Count; i++)
            {
                var bitmap = await session.Images.TmdbAsync(posters[(turn + i) % posters.Count].Title.Poster, i == 2 ? 640 : 400);
                if (version != _surpriseVersion) return;
                shown[i].Source = bitmap;
            }
            await Task.Delay(MacMotion.Reduced ? 400 : 110);
        }
    }

    private async Task ShowSurpriseTitleAsync(Session session, SurpriseDraw draw, int version)
    {
        var title = draw.Title;
        _surpriseWhy!.Text = (Surprise.Kicker + "  ·  " + draw.Why).ToUpper(Lang.Culture);
        _surpriseName!.Text = title.Name;
        _surpriseFacts!.Text = Discovery.Facts(title, _surpriseDetail, Today);
        _surpriseOverview!.Text = title.Overview ?? "";
        SurpriseActions(title);
        ShowSurpriseEarlier(session);
        _surpriseBackdrop!.Opacity = 0;
        ShowSurpriseStage(drawing: false);
        Motion.Reveal(_surpriseResult!);
        _surpriseAnother!.Focus();
        if (await session.Images.TmdbAsync(title.Backdrop, 1920, first: true) is { } bitmap && version == _surpriseVersion)
        {
            _surpriseBackdrop.Source = bitmap; _surpriseBackdrop.Opacity = 1;
        }
    }

    private void SurpriseActions(DiscoverTitle title)
    {
        _surpriseActions!.Children.Clear();
        if (Shell.Offers("downloads") && _downloader)
        {
            _surpriseActions.Children.Add(Ui.Action(L("Obtenir", "Get"), "download", "primary", () => { CloseSurprise(); Shell.SearchDownloads(Discovery.Query(title)); }));
            if (Shell.WatchNowAvailable && !title.Show)
            {
                var watch = Ui.Action(WatchNow.Button, "play", "", () => { if (_downloader && Shell.WatchNowAvailable) _ = Shell.WatchNowAsync(Discovery.WatchTarget(title, _surpriseDetail)); });
                ToolTip.SetTip(watch, L("Lu pendant qu’il arrive sur le PC de Jellyfin", "Plays while it arrives on Jellyfin’s PC"));
                _surpriseActions.Children.Add(watch);
            }
        }
        if (Discovery.TrailerLink(_surpriseDetail?.Trailer) is { } link)
        {
            var trailer = Ui.Action(L("Bande-annonce", "Trailer"), "play", "", () => Updates.Open(link));
            ToolTip.SetTip(trailer, L("S’ouvre sur YouTube, dans ton navigateur", "Opens YouTube in your browser"));
            _surpriseActions.Children.Add(trailer);
        }
        _surpriseActions.Children.Add(Ui.Action(L("Plus d’infos", "More info"), "info", "", () =>
        {
            CloseSurprise();
            var row = _page?.Rows.FirstOrDefault(r => r.Titles.Any(x => x.Key == title.Key));
            OpenFrom(title, row?.Title ?? Surprise.Kicker, row?.Why ?? "", row?.Titles ?? [title]);
        }));
    }

    /// <summary>The last draws, the newest last and ringed while it is the one shown; a click shows one again.</summary>
    private void ShowSurpriseEarlier(Session session)
    {
        _surpriseEarlierRow!.Children.Clear();
        _surpriseEarlierRow.IsVisible = _surpriseEarlier.Count >= 2;
        if (!_surpriseEarlierRow.IsVisible) return;
        _surpriseEarlierRow.Children.Add(new TextBlock { Text = Surprise.EarlierDraws, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        foreach (var draw in _surpriseEarlier)
        {
            var current = draw.Title.Key == _surpriseShown?.Title.Key;
            var image = new Image { Stretch = Stretch.UniformToFill };
            var face = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = Ui.Raised, Child = image };
            var frame = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), BorderBrush = current ? Ui.Ink : Brushes.Transparent, Padding = new Thickness(2), Width = 54, Height = 78, Child = face };
            var button = new Button { Content = frame, Classes = { "card" }, Padding = new Thickness(0) };
            ToolTip.SetTip(button, draw.Title.Name);
            Avalonia.Automation.AutomationProperties.SetName(button, draw.Title.Name);
            if (!current) button.Click += (_, _) => _ = DrawSurpriseAsync(draw);
            _surpriseEarlierRow.Children.Add(button);
            Ui.LoadWhenVisible(button, image, () => session.Images.TmdbAsync(draw.Title.Poster, 100));
        }
    }

    /// <summary>« Not my kind »: kept on Jellyfin for this account, another title drawn at once; « Undo » on the notice takes it back.</summary>
    private async Task RefuseSurpriseAsync()
    {
        if (_surpriseShown is not { } shown || Shell.Session is not { } session) return;
        var key = shown.Title.Key;
        _surpriseRefused = [.. (_surpriseRefused ?? []).Where(x => x != key), key];
        _surpriseEarlier = _surpriseEarlier.Where(x => x.Title.Key != key).ToList();
        _ = DrawSurpriseAsync();
        try
        {
            _surpriseRefused = await session.Client.SetNotMyKindAsync(key, refused: true, session.Lifetime);
            Shell.Notice(Surprise.Refused(shown.Title.Name), Surprise.Undo, () => _ = ForgiveAsync());
        }
        catch (Exception ex) when (ex is OperationCanceledException || Errors.Expected(ex) || ex is System.Text.Json.JsonException)
        {
            Shell.Notice(L("Jellyfin n’a pas pu garder ce refus : ce titre pourra revenir.", "Jellyfin couldn’t keep this: the title may come back."), tone: NoticeTone.Error);
        }

        async Task ForgiveAsync()
        {
            try { _surpriseRefused = await session.Client.SetNotMyKindAsync(key, refused: false, session.Lifetime); }
            catch (Exception ex) when (ex is OperationCanceledException || Errors.Expected(ex) || ex is System.Text.Json.JsonException) { Shell.Notice(L("Jellyfin n’a pas répondu.", "Jellyfin didn’t answer."), tone: NoticeTone.Error); }
        }
    }

    private void ShowSurpriseStage(bool drawing)
    {
        _surpriseDrawing!.IsVisible = drawing; _surpriseResult!.IsVisible = !drawing; _surpriseReel!.IsVisible = true;
        // The filters: under the reel while drawing, at the top once a title fills the page.
        var host = drawing ? _surpriseFiltersHost! : _surpriseFiltersTop!;
        if (_surpriseFilters!.Parent is Border from && !ReferenceEquals(from, host)) from.Child = null;
        host.Child = _surpriseFilters;
        _surpriseFiltersTop!.IsVisible = !drawing;
        if (drawing) _surpriseBackdrop!.Source = null;
    }

    private void ShowSurpriseNothing()
    {
        ++_surpriseVersion;
        _surpriseReel!.IsVisible = false;
        var (title, text) = Surprise.Nothing(_surpriseKind, _surpriseLength);
        _surpriseHeading!.Text = title;
        _surpriseAmong!.Text = text;
    }

    /// <summary>The layer's pieces, built the first time it opens.</summary>
    private void BuildSurprise()
    {
        if (_surprise is not null) return;
        var left = Edge + MainWindow.RailWidth;
        _surprise = new Grid { Background = Ui.Black };
        _surpriseBackdrop = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false, Opacity = 0 };
        _surpriseBackdrop.Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Banner) }];
        _surprise.Children.Add(_surpriseBackdrop);
        _surprise.Children.Add(new Grid
        {
            IsHitTestVisible = false,
            Children =
            {
                new Border { Background = Gradient(0, 0.5, 1, 0.5, ("#D9000000", 0), ("#66000000", 0.45), ("#00000000", 0.8)) },
                new Border { Background = Gradient(0.5, 0, 0.5, 1, ("#80000000", 0), ("#00000000", 0.2), ("#00000000", 0.45), ("#E6000000", 1)) },
            }
        });

        // The draw: the reel, « Picking one for you… », among how many, the filters.
        _surpriseReel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        for (var i = 0; i < 5; i++)
        {
            var middle = i == 2;
            double width = middle ? 300 : i is 1 or 3 ? 220 : 140;
            var poster = new Border
            {
                CornerRadius = new CornerRadius(16), ClipToBounds = true, Background = Ui.Raised, Width = width, Height = width * 1.48, Margin = new Thickness(middle ? 24 : 12, 0),
                VerticalAlignment = VerticalAlignment.Center, BorderBrush = middle ? Ui.Ink : null, BorderThickness = new Thickness(middle ? 2 : 0),
                Opacity = middle ? 1 : i is 1 or 3 ? 0.7 : 0.35, Child = new Image { Stretch = Stretch.UniformToFill },
            };
            if (!middle) poster.Effect = new BlurEffect { Radius = i is 1 or 3 ? 6 : 12 };
            _surpriseReel.Children.Add(poster);
        }
        _surpriseAmong = new TextBlock { FontSize = 16, Foreground = Ui.TextSecondary, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 640, Margin = new Thickness(0, 12, 0, 0) };
        _surpriseFiltersHost = new Border { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 32, 0, 0) };
        var drawing = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        drawing.Children.Add(_surpriseReel);
        drawing.Children.Add(_surpriseHeading = new TextBlock { Text = Surprise.Picking, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 900, FontSize = 32, FontWeight = FontWeight.ExtraBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 48, 0, 0) });
        drawing.Children.Add(_surpriseAmong);
        drawing.Children.Add(_surpriseFiltersHost);
        // A small window: the whole draw scaled down to fit, never cut (the reel alone is 1,000 px wide).
        _surpriseDrawing = new Grid { Margin = new Thickness(left, Top + Shell.TitleBarInset, Edge, 40), Children = { new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = drawing } } };
        _surprise.Children.Add(_surpriseDrawing);

        // The title drawn: its words at the bottom left, « Another one », « Not my kind », the earlier draws under them.
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 900 };
        _surpriseWhy = Kicker("");
        _surpriseWhy.FontSize = 13;
        words.Children.Add(Ui.Row(10, new Icon { Kind = "dice", Width = 16, Height = 16, Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center }, _surpriseWhy));
        words.Children.Add(_surpriseName = new TextBlock { FontSize = 76, FontWeight = FontWeight.ExtraBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 12, 0, 16) });
        words.Children.Add(_surpriseFacts = new TextBlock { FontSize = 18, Foreground = Ui.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(_surpriseOverview = new TextBlock { FontSize = 18, LineHeight = 28, Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap, MaxLines = 2, MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 12, 0, 0) });
        words.Children.Add(_surpriseActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 24, 0, 0) });

        var bar = new DockPanel { Margin = new Thickness(0, 40, 0, 0), LastChildFill = false };
        _surpriseAnother = new Button { Content = Labelled("dice", Surprise.Another, L("Espace", "Space"), 18), Padding = new Thickness(24, 12, 16, 12) };
        _surpriseAnother.Click += (_, _) => _ = DrawSurpriseAsync();
        Avalonia.Automation.AutomationProperties.SetName(_surpriseAnother, Surprise.Another);
        var refuse = new Button { Content = Labelled(null, Surprise.NotMyKind, "N", 16), Classes = { "quiet" }, Padding = new Thickness(16, 12, 12, 12), Margin = new Thickness(16, 0, 0, 0) };
        refuse.Click += (_, _) => _ = RefuseSurpriseAsync();
        Avalonia.Automation.AutomationProperties.SetName(refuse, Surprise.NotMyKind);
        _surpriseEarlierRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_surpriseEarlierRow, Dock.Right);
        bar.Children.Add(_surpriseAnother); bar.Children.Add(refuse); bar.Children.Add(_surpriseEarlierRow);
        _surpriseResult = new Grid { Margin = new Thickness(left, Top + Shell.TitleBarInset, Edge, 40), IsVisible = false, Children = { new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { words, bar } } } };
        _surprise.Children.Add(_surpriseResult);

        // At the top: back to « Discover » (Esc), the filters once a title is shown.
        var back = new Button { Content = Labelled("back", Magazine.Title, L("Échap", "Esc"), 18), Classes = { "quiet" }, Padding = new Thickness(8) };
        ToolTip.SetTip(back, L("Retour à Découvrir · Échap", "Back to Discover · Esc"));
        Avalonia.Automation.AutomationProperties.SetName(back, L("Retour à Découvrir", "Back to Discover"));
        back.Click += (_, _) => CloseSurprise();
        var top = new DockPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(left - 8, 32 + Shell.TitleBarInset, Edge, 0), LastChildFill = false };
        _surpriseFiltersTop = new Border { IsVisible = false };
        DockPanel.SetDock(_surpriseFiltersTop, Dock.Right);
        top.Children.Add(back); top.Children.Add(_surpriseFiltersTop);
        _surprise.Children.Add(top);

        _surpriseFilters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        _surpriseFilters.Children.Add(Track("discover.surprise.kind", Enum.GetValues<DiscoverKind>().Select(k => (Surprise.Kind(k), (object)k)).ToList(), _surpriseKind, v => _surpriseKind = (DiscoverKind)v));
        _surpriseFilters.Children.Add(Track("discover.surprise.length", Enum.GetValues<SurpriseLength>().Select(k => (Surprise.Length(k), (object)k)).ToList(), _surpriseLength, v => _surpriseLength = (SurpriseLength)v));

        _surprise.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.None || e.Source is TextBox) return;
            if (e.Key == Key.Space && _surpriseResult.IsVisible) { e.Handled = true; _ = DrawSurpriseAsync(); }
            else if (e.Key == Key.N && _surpriseShown is not null) { e.Handled = true; _ = RefuseSurpriseAsync(); }
        }, RoutingStrategies.Tunnel);

        Squircle Track(string name, IReadOnlyList<(string Text, object Value)> parts, object chosen, Action<object> choose)
        {
            var track = new ChoiceTrack(0, name);
            var chips = new List<Button>();
            foreach (var (text, value) in parts)
            {
                var index = track.Count;
                var chip = new Button { Content = text, Classes = { "menuchip" }, MinWidth = 76, Tag = value };
                chip.Classes.Set("on", Equals(value, chosen));
                chip.Click += (_, _) =>
                {
                    track.Select(index);
                    foreach (var other in chips) other.Classes.Set("on", ReferenceEquals(other, chip));
                    choose(value);
                    if (SurpriseOpen) _ = DrawSurpriseAsync();
                };
                chips.Add(chip); track.Add(chip, Equals(value, chosen));
            }
            return new Squircle { Background = Ui.Inset, BorderBrush = Ui.Rule, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusCard, Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Center, Child = track };
        }
    }

    /// <summary>A button's words with the key that does the same beside them (« Another one  Space »).</summary>
    private static StackPanel Labelled(string? icon, string text, string key, double size)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        if (icon is not null) content.Children.Add(new Icon { Kind = icon, Width = size + 2, Height = size + 2, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = text, FontSize = size, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new Border
        {
            Background = Ui.Raised2, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 4), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = key, FontSize = 13, FontWeight = FontWeight.Bold },
        });
        return content;
    }
}
