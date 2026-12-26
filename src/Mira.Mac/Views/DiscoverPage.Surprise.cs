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

// « Surprise me », as on Windows (MainWindow.DiscoverSurprise.cs; ogsas, 2026-12-10, vues/S-surprise-*.jpg): a title drawn
// (its movement, the wall of posters: DiscoverPage.SurpriseWall.cs), then shown across the page: why, its name, facts and
// summary, « Get », « Watch now », the trailer, « More info »; « Another one » (Space), « Not my kind » (N: kept on
// Jellyfin for the account, « Undo » on the notice), the earlier draws. Escape: back to the page. The page's ScrollViewer
// gives its place to the layer while it is open (Content), and takes it back after.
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
    private Grid? _surprise, _surpriseResult;
    private Image? _surpriseBackdrop;
    private StackPanel? _surpriseHead, _surpriseFilters, _surpriseActions, _surpriseEarlierRow;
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
        ClearSurprise(); _surpriseEarlier = [];
        _surpriseHeading!.Text = Surprise.Picking; _surpriseAmong!.Text = "";
        Content = _surprise;
        Motion.Reveal(_surprise!, Motion.Normal, 0);
        UpdateLayout(); PlaceSurpriseWall();
        // Space and N answer from the first draw on, before any button of it shows.
        _surprise!.Focus();
        if (_surpriseRefused is null)
        {
            try { _surpriseRefused = await session.Client.NotMyKindAsync(session.Lifetime); }
            // Not read this once: left unknown, so asked again at the next opening rather than taken for « none refused ».
            catch (Exception ex) when (ex is OperationCanceledException || Errors.Expected(ex) || ex is System.Text.Json.JsonException) { }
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
        ClearSurprise();
        _surpriseButton?.Focus();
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

    /// <summary>
    /// The last draws, the newest last and ringed while it is the one shown; a click shows one again. From the first draw on
    /// (its poster lands there), named once there are two. Returns the shown one's poster (<paramref name="shown"/>).
    /// </summary>
    private Border? ShowSurpriseEarlier(Session session, IReadOnlyList<SurpriseDraw> earlier, SurpriseDraw shown)
    {
        Border? slot = null;
        _surpriseEarlierRow!.Children.Clear();
        if (earlier.Count > 1) _surpriseEarlierRow.Children.Add(new TextBlock { Text = Surprise.EarlierDraws, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        foreach (var draw in earlier)
        {
            var current = draw.Title.Key == shown.Title.Key;
            var image = new Image { Stretch = Stretch.UniformToFill };
            var face = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = Ui.Raised, Child = image };
            var frame = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), BorderBrush = current ? Ui.Ink : Brushes.Transparent, Padding = new Thickness(2), Width = 54, Height = 78, Child = face };
            var button = new Button { Content = frame, Classes = { "card" }, Padding = new Thickness(0) };
            ToolTip.SetTip(button, draw.Title.Name);
            Avalonia.Automation.AutomationProperties.SetName(button, draw.Title.Name);
            if (current) slot = face; else button.Click += (_, _) => _ = ShowSurpriseAgainAsync(draw, face);
            _surpriseEarlierRow.Children.Add(button);
            // Asked at once: laid out out of sight, they stayed plain with Ui.LoadWhenVisible.
            _ = LoadAsync(image, draw.Title.Poster);
        }
        return slot;

        async Task LoadAsync(Image image, string? poster) { if (await session.Images.TmdbAsync(poster, 100) is { } bitmap) image.Source = bitmap; }
    }

    /// <summary>« Not my kind »: kept on Jellyfin for this account, another title drawn at once; « Undo » on the notice takes it back.</summary>
    private async Task RefuseSurpriseAsync()
    {
        if (_surpriseShown is not { } shown || Shell.Session is not { } session) return;
        var key = shown.Title.Key;
        _surpriseRefused = [.. (_surpriseRefused ?? []).Where(x => x != key), key];
        _surpriseEarlier = _surpriseEarlier.Where(x => x.Title.Key != key).ToList();
        // Said once the next title is there: during the draw it would cover its words (Dell, 2026-12-21).
        var drawing = DrawSurpriseAsync();
        try
        {
            _surpriseRefused = await session.Client.SetNotMyKindAsync(key, refused: true, session.Lifetime);
            await drawing;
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

    /// <summary>The layer's pieces, built the first time it opens.</summary>
    private void BuildSurprise()
    {
        if (_surprise is not null) return;
        var left = Edge + MainWindow.RailWidth;
        _surprise = new Grid { Background = Ui.Black, Focusable = true, FocusAdorner = null };
        BuildSurpriseWall(_surprise);

        // The draw: « Picking one for you… » and among how many, under the wall (PlaceSurpriseWall).
        _surpriseHead = new StackPanel { VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        _surpriseHead.Children.Add(_surpriseHeading = new TextBlock { Text = Surprise.Picking, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 900, FontSize = 32, FontWeight = FontWeight.ExtraBold, HorizontalAlignment = HorizontalAlignment.Center });
        _surpriseHead.Children.Add(_surpriseAmong = new TextBlock { FontSize = 16, Foreground = Ui.TextSecondary, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 640, Margin = new Thickness(0, 12, 0, 0) });
        _surprise.Children.Add(_surpriseHead);

        // The title drawn: its words at the bottom left, « Another one », « Not my kind », the earlier draws under them.
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 900 };
        _surpriseWhy = Kicker("");
        _surpriseWhy.FontSize = 13;
        var kicker = Ui.Row(10, new Icon { Kind = "dice", Width = 16, Height = 16, Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center }, _surpriseWhy);
        words.Children.Add(kicker);
        words.Children.Add(_surpriseName = new ClampedText { FontSize = 76, FontWeight = FontWeight.ExtraBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 12, 0, 16) });
        words.Children.Add(_surpriseFacts = new TextBlock { FontSize = 18, Foreground = Ui.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(_surpriseOverview = new ClampedText { FontSize = 18, LineHeight = 28, Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap, MaxLines = 2, MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(0, 12, 0, 0) });
        words.Children.Add(_surpriseActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 24, 0, 0) });

        var bar = new DockPanel { Margin = new Thickness(0, 40, 0, 0), LastChildFill = false };
        _surpriseAnother = new Button { Content = Labelled("dice", Surprise.Another, L("Espace", "Space"), 18), Padding = new Thickness(24, 12, 16, 12) };
        _surpriseAnother.Click += (_, _) => AnotherSurprise();
        Avalonia.Automation.AutomationProperties.SetName(_surpriseAnother, Surprise.Another);
        var refuse = new Button { Content = Labelled(null, Surprise.NotMyKind, "N", 16), Classes = { "quiet" }, Padding = new Thickness(16, 12, 12, 12), Margin = new Thickness(16, 0, 0, 0) };
        refuse.Click += (_, _) => _ = RefuseSurpriseAsync();
        Avalonia.Automation.AutomationProperties.SetName(refuse, Surprise.NotMyKind);
        _surpriseEarlierRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_surpriseEarlierRow, Dock.Right);
        bar.Children.Add(_surpriseAnother); bar.Children.Add(refuse); bar.Children.Add(_surpriseEarlierRow);
        _surpriseResult = new Grid { Margin = new Thickness(left, Top + Shell.TitleBarInset, Edge, 40), IsVisible = false, Children = { new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { words, bar } } } };
        _surprise.Children.Add(_surpriseResult);
        _surpriseLines = [kicker, _surpriseName, _surpriseFacts, _surpriseOverview, _surpriseActions, bar];
        foreach (var line in _surpriseLines) line.RenderTransform = new TranslateTransform();
        _surprise.Children.Add(_surpriseFlight = new SurpriseFlight { IsVisible = false });

        // At the top: back to « Discover » (Esc), the filters, which never move.
        var back = new Button { Content = Labelled("back", Magazine.Title, L("Échap", "Esc"), 18), Classes = { "quiet" }, Padding = new Thickness(8) };
        ToolTip.SetTip(back, L("Retour à Découvrir · Échap", "Back to Discover · Esc"));
        Avalonia.Automation.AutomationProperties.SetName(back, L("Retour à Découvrir", "Back to Discover"));
        back.Click += (_, _) => CloseSurprise();
        var top = new DockPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(left - 8, 32 + Shell.TitleBarInset, Edge, 0), LastChildFill = false };
        _surpriseFilters = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        DockPanel.SetDock(_surpriseFilters, Dock.Right);
        top.Children.Add(back); top.Children.Add(_surpriseFilters);
        _surprise.Children.Add(top);

        _surpriseFilters.Children.Add(Track("discover.surprise.kind", Enum.GetValues<DiscoverKind>().Select(k => (Surprise.Kind(k), (object)k)).ToList(), _surpriseKind, v => _surpriseKind = (DiscoverKind)v));
        _surpriseFilters.Children.Add(Track("discover.surprise.length", Enum.GetValues<SurpriseLength>().Select(k => (Surprise.Length(k), (object)k)).ToList(), _surpriseLength, v => _surpriseLength = (SurpriseLength)v));

        _surprise.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.None || e.Source is TextBox) return;
            if (e.Key == Key.Space && (_surpriseRun is not null || _surpriseShown is not null)) { e.Handled = true; AnotherSurprise(); }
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
