using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « MY LIST » on an anime's page (ogsas, 2026-12-22, /mnt/project-files/anilist/2-fiche.jpg): its status, its episodes and
/// its score, for the season shown; a click opens the menu that changes them (<see cref="OpenAnimeMenu"/>), and « Not this
/// one? » the chooser of the anime a season is (<see cref="OpenAnimeChooser"/>). Only while a list is connected, only on an
/// anime: the server says so. In a film's right column under « Your copy », above its buttons on a narrower page; on a
/// series, at the right of its seasons, beside the counter of the one it speaks of (« Droit aux épisodes », ogsas,
/// 2026-12-24, /mnt/project-files/fiche-anime/: above the buttons, it stood in the middle of the page).
/// </summary>
public partial class MainWindow
{
    /// <summary>What the page asks about: the title and, for a series, the season shown and the episode to come in it (a season may be cut in two anime).</summary>
    private sealed record AnimeAsk(MediaItem Item, int? Season, int Episode);
    private StackPanel? _animeLine;
    private FrameworkElement? _animeAnchor;
    private (JellyfinClient Client, AnimeAsk Ask, DateTimeOffset At)? _animeAsked;
    private AnimeOnTitle? _animeOnTitle;
    private int _animeLineVersion;
    private bool _animeLineLate;
    /// <summary>What the list said of each season shown since the page opened: the one come back to says it at once.</summary>
    private Dictionary<(int? Season, int Episode), (AnimeOnTitle On, DateTimeOffset At)> _animeSeasons = [];
    private static readonly TimeSpan AnimeFresh = TimeSpan.FromSeconds(30);

    private AnimeAsk? AnimeAsked()
    {
        if (_detail is not { } item) return null;
        if (item.Type == "Movie") return new(item, null, 1);
        if (item.Type != "Series" || ExtrasShown || (SeasonSelector.SelectedItem as ComboBoxItem)?.Tag is not EpisodePage { Absent: false } page) return null;
        var episodes = EpisodePages.Episodes(_episodes, page);
        var next = _detailNext is { } to && episodes.Any(x => x.Id == to.Id) ? to : episodes.FirstOrDefault();
        return new(item, page.Season, next?.IndexNumber ?? page.Skip + 1);
    }

    /// <summary>The line for what the page shows now. <paramref name="again"/>: asked to the server even when it just was.</summary>
    private async Task ShowAnimeLineAsync(bool again = true)
    {
        if (!AnimeConnected || OwnClient is not { } client || AnimeAsked() is not { } ask) { ++_animeLineVersion; _animeAsked = null; _animeOnTitle = null; if (again) _animeSeasons = []; DrawAnimeLine(null); return; }
        var here = _animeAsked is { } last && ReferenceEquals(last.Client, client) && last.Ask.Item.Id == ask.Item.Id;
        var same = here && _animeAsked!.Value.Ask.Season == ask.Season && _animeAsked.Value.Ask.Episode == ask.Episode;
        if (same && !again && DateTimeOffset.UtcNow - _animeAsked!.Value.At < AnimeFresh) { DrawAnimeLine(ask); return; }
        // Only now: the page drawn again while the answer is on its way still wants that answer.
        var version = ++_animeLineVersion;
        if (again) _animeSeasons = [];
        var known = _animeSeasons; var season = (ask.Season, ask.Episode);
        if (!same)
        {
            // Another season of the title, its answer had before: at once, asked again behind when it is no longer fresh.
            if (known.TryGetValue(season, out var kept))
            {
                _animeAsked = (client, ask, kept.At); _animeOnTitle = kept.On; DrawAnimeLine(ask);
                if (DateTimeOffset.UtcNow - kept.At < AnimeFresh) return;
            }
            // Else nothing of the season (or the title) before: beside this one's counter, it would lie. A season's keeps its room.
            else { _animeOnTitle = null; if (here && SeasonList.Visibility != Visibility.Collapsed) SeasonList.Visibility = Visibility.Hidden; else DrawAnimeLine(null); }
        }
        _animeAsked = (client, ask, DateTimeOffset.UtcNow);
        try
        {
            var on = await client.AnimeOnTitleAsync(ask.Item.Id, ask.Season, ask.Episode, _connectionLifetime.Token);
            if (on is not null) known[season] = (on, DateTimeOffset.UtcNow);
            if (version != _animeLineVersion || !ReferenceEquals(client, _client)) return;
            var first = _animeOnTitle is null;
            _animeOnTitle = on; if (SeasonList.Visibility == Visibility.Hidden) SeasonList.Visibility = Visibility.Collapsed;
            DrawAnimeLine(ask);
            if (first && (ask.Season is null ? _animeLine : (FrameworkElement)SeasonList) is { Visibility: Visibility.Visible } line) Motion.Fade(line, 1, Motion.Normal, 0, Motion.Soft);
        }
        // The page says nothing of a list it could not read: the list's own state is in Réglages and « My list ».
        catch (Exception ex) when (IsExpected(ex)) { if (version == _animeLineVersion) { _animeAsked = null; if (SeasonList.Visibility == Visibility.Hidden) DrawAnimeLine(null); } }
    }

    private void DrawAnimeLine(AnimeAsk? ask)
    {
        // The season's answer on its way: its room stays (ShowAnimeLineAsync).
        if (ask?.Season is not null && _animeOnTitle is null && SeasonList.Visibility == Visibility.Hidden) return;
        var on = ask is null ? null : _animeOnTitle;
        var season = ask?.Season is { } number && EpisodePages.SeasonCount(_episodes, number) is var (seen, total) ? MyList.SeasonLine(on, number, seen, total) : null;
        var shown = ask is { Season: null } && on is not null && (on.State == AnimeOnTitle.Unsure || on.State == AnimeOnTitle.None && on.Chosen || on.State == AnimeOnTitle.Linked && on.Main is not null);
        // Its menu open over it: drawn once that one closes, the menu keeps its place.
        if ((shown || season is not null) && _animePopup is { IsOpen: true }) { _animeLineLate = true; return; }
        _animeLineLate = false; _animeAnchor = null;
        DrawSeasonList(season, on, ask);
        if (!shown) { if (_animeLine is { Visibility: Visibility.Visible }) { _animeLine.Visibility = Visibility.Collapsed; PlaceAnimeLine(); } return; }
        var line = _animeLine ??= new StackPanel();
        var held = AnimeHeld(line);
        line.Children.Clear(); line.Visibility = Visibility.Visible;
        line.Children.Add(new Border { Height = 1, Background = Palette.Get("Hairline"), Margin = new Thickness(0, 16, 0, 12) });
        var marks = SiteMark.Row(_animeLists!.Connected.Select(x => x.Site), 16); marks.Margin = new Thickness(0, 0, 8, 0);
        line.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { marks, new SpacedText { Text = AnimeText.LineHeading, FontSize = 11, Foreground = Palette.Get("TextSecondary"), VerticalAlignment = VerticalAlignment.Center } } });
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        line.Children.Add(row);
        if (on!.State != AnimeOnTitle.Linked)
        {
            var unsure = on.State == AnimeOnTitle.Unsure;
            var choose = AnimeButton("PlayerPill", null, AnimeText.Choose, "choose", () => { OpenAnimeChooser(_animeAnchor!, ask!, on); return Task.CompletedTask; }, AnimeText.Which(ask!.Season));
            choose.Padding = new Thickness(16, 8, 16, 8); _animeAnchor = choose;
            row.Children.Add(DockRight(choose));
            if (unsure) row.Children.Add(DockLeft(new Icon { Kind = "warning", Width = 16, Height = 16, Foreground = Palette.Get("Warning"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) }));
            row.Children.Add(new TextBlock { Text = unsure ? AnimeText.Unsure : AnimeText.NotLinked, FontSize = 13, Foreground = Palette.Get("TextSecondary"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        }
        else
        {
            var main = on.Main!; var said = MyList.Line(main);
            if (main.Entry is null)
            {
                var (anilist, mal) = AnimeEditing.Ids(main.Title);
                var add = AnimeButton("PlayerPill", "plus", AnimeText.Add, "add", () => ChangeMyListAsync(client => client.AnimeChangeAsync(anilist, mal, on.Key, AnimeStatus.Planning, ct: _connectionLifetime.Token)), main.Title.Name);
                add.Padding = new Thickness(16, 8, 16, 8); add.Margin = new Thickness(8, 0, 0, 0);
                row.Children.Add(DockRight(add));
            }
            var words = new TextBlock { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var cut = main.Entry is null ? -1 : said.IndexOf(" · ", StringComparison.Ordinal);
            words.Inlines.Add(new Run(cut < 0 ? said : said[..cut]) { FontWeight = main.Entry is null ? FontWeights.Normal : FontWeights.SemiBold, Foreground = Palette.Get(main.Entry is null ? "TextSecondary" : "Text") });
            if (cut >= 0) words.Inlines.Add(new Run("  ·  " + said[(cut + 3)..].Replace(" · ", "  ·  ")) { Foreground = Palette.Get("TextSecondary") });
            var open = new Button
            {
                Style = (Style)FindResource("PlayerPill"), Padding = new Thickness(16, 8, 16, 8), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new DockPanel { Children = { DockRight(new Icon { Kind = "down", Width = 12, Height = 12, Foreground = Palette.Get("TextSecondary"), Margin = new Thickness(12, 0, 0, 0) }), words } }
            };
            AutomationProperties.SetName(open, MyList.Tab + " · " + said); AutomationProperties.SetAutomationId(open, "line");
            open.Click += (_, _) => OpenAnimeMenu(open, new(main.Title, main.Entry, main.Format), null, on, ask);
            row.Children.Add(open); _animeAnchor = open;
        }
        PlaceAnimeLine();
        AnimeHold(line, held);
    }

    /// <summary>
    /// On a series, beside the counter of the season shown (<see cref="SeasonBar"/>): « Completed · ★ 9 », without a box.
    /// What it says and when is <see cref="MyList.SeasonLine"/>'s; a screen reader hears all of it, however little is written.
    /// </summary>
    private void DrawSeasonList(AnimeSeasonLine? line, AnimeOnTitle? on, AnimeAsk? ask)
    {
        if (line is null || on is null || ask is null) { SeasonList.Children.Clear(); SeasonList.Visibility = Visibility.Collapsed; return; }
        var held = AnimeHeld(SeasonList);
        FrameworkElement sign = line.Kind == AnimeSeasonKind.Unsure ? new Icon { Kind = "warning", Width = 16, Height = 16, Foreground = Palette.Get("Warning"), VerticalAlignment = VerticalAlignment.Center } : SiteMark.Row(_animeLists!.Connected.Select(x => x.Site), 16);
        sign.Margin = new Thickness(0, 0, 8, 0);
        var words = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        words.Inlines.Add(new Run(line.Lead) { FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Text") });
        if (line.Rest.Length > 0) words.Inlines.Add(new Run("  ·  " + line.Rest.Replace(" · ", "  ·  ")));
        var row = new DockPanel { Children = { DockLeft(sign) } };
        if (line.Kind != AnimeSeasonKind.Add) row.Children.Add(DockRight(new Icon { Kind = "down", Width = 11, Height = 11, Foreground = Palette.Get("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }));
        row.Children.Add(words);
        var button = new Button { Style = (Style)FindResource("SeasonList"), Content = row };
        AutomationProperties.SetName(button, line.Said); AutomationProperties.SetAutomationId(button, line.Kind switch { AnimeSeasonKind.Entry => "line", AnimeSeasonKind.Add => "add", _ => "choose" });
        // The anime it would add; else its own words, only where they are cut short.
        if (line.Kind == AnimeSeasonKind.Add) button.ToolTip = on.Main!.Title.Name;
        else button.SizeChanged += (_, _) => button.ToolTip = EpisodesHead.ListCut ? line.Whole : null;
        var adding = false;
        button.Click += async (_, _) =>
        {
            if (line.Kind == AnimeSeasonKind.Entry && on.Main is { } main) OpenAnimeMenu(button, new(main.Title, main.Entry, main.Format), null, on, ask);
            else if (line.Kind != AnimeSeasonKind.Add) OpenAnimeChooser(button, ask, on);
            else if (!adding)
            {
                adding = true;
                try { var (anilist, mal) = AnimeEditing.Ids(on.Main!.Title); await ChangeMyListAsync(client => client.AnimeChangeAsync(anilist, mal, on.Key, AnimeStatus.Planning, ct: _connectionLifetime.Token)); }
                finally { adding = false; }
            }
        };
        SeasonList.Children.Clear(); SeasonList.Children.Add(button); SeasonList.Visibility = Visibility.Visible; _animeAnchor = button;
        AnimeHold(SeasonList, held);
    }

    /// <summary>Where a film's line sits, for the page and its width.</summary>
    private void PlaceAnimeLine()
    {
        if (_animeLine is { } line)
        {
            Panel parent = FilmColumn ? DetailAside : DetailHeroText;
            if (!ReferenceEquals(line.Parent, parent))
            {
                (line.Parent as Panel)?.Children.Remove(line);
                if (parent == DetailHeroText) parent.Children.Insert(parent.Children.IndexOf(DetailActions), line); else parent.Children.Add(line);
            }
            line.Width = parent == DetailHeroText ? 380 : double.NaN;
            line.HorizontalAlignment = parent == DetailAside ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
            line.VerticalAlignment = VerticalAlignment.Top;
            // Its rule only under something of the same column.
            line.Children[0].Visibility = parent == DetailAside ? Visibility.Visible : Visibility.Collapsed;
            if (line.Children.Count > 1) ((FrameworkElement)line.Children[1]).Margin = new Thickness(0, parent == DetailHeroText ? 16 : 0, 0, 0);
        }
        PlaceFilmFront();
    }

    /// <summary>A season Mira could not tell, from a notice or Réglages: its page, then the chooser on it.</summary>
    private async Task OpenUnsureAsync(AnimeUnsure season)
    {
        if (OwnClient is not { } client) return;
        try
        {
            var item = await client.ItemAsync(season.ItemId, _connectionLifetime.Token);
            if (!ReferenceEquals(client, _client)) return;
            await ShowDetailsAsync(item);
            if (_detail?.Id != item.Id || !ReferenceEquals(client, _client)) return;
            UpdateLayout();
            OpenAnimeChooser(_animeAnchor is { IsVisible: true } line ? line : DetailPlay, new(item, season.Season, season.Episode), null);
        }
        catch (Exception ex) when (IsExpected(ex)) { if (ReferenceEquals(client, _client)) SetError(Friendly(ex)); }
    }

    // ——— The menu ———

    private const double AnimeListHeight = 252;
    /// <summary>Kept inside what scrolls, which cuts at its edges, for the keyboard's outline (3 around a button).</summary>
    private const double RingRoom = 4;
    /// <summary>On the sides, also for a quiet button whose words, not its edge, are in line with the rest (8 further out).</summary>
    private const double RingSide = 12;
    private Popup? _animePopup;
    private void CloseAnimeMenu() { if (_animePopup is { IsOpen: true } open) open.IsOpen = false; }
    /// <summary>The keyboard back where the menu was opened from; the line drawn again meanwhile has another button there.</summary>
    private void FocusAnime(FrameworkElement anchor) { if (anchor.IsVisible) anchor.Focus(); else if (_animeAnchor is { IsVisible: true } line) line.Focus(); }
    /// <summary>A menu under <paramref name="anchor"/>, inside the window, following it; Escape closes it and gives the keyboard back. In a low window <paramref name="list"/> gives way, so that the buttons under it stay in sight.</summary>
    private Popup OpenAnimePopup(FrameworkElement anchor, double width, StackPanel content, Action? closed = null, ScrollViewer? list = null)
    {
        CloseAnimeMenu();
        var scroll = new ScrollViewer { Style = (Style)FindResource(typeof(ScrollViewer)), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = content };
        var body = new Squircle { Style = (Style)FindResource("PopoverWindow"), Width = width, Padding = new Thickness(20 - RingSide, 16 - RingRoom, 20 - RingSide, 16 - RingRoom), Child = scroll };
        content.Margin = new Thickness(RingSide, RingRoom, RingSide, RingRoom);
        TextElement.SetFontFamily(body, (FontFamily)FindResource("AppFont")); TextElement.SetForeground(body, Palette.Get("Text"));
        KeyboardNavigation.SetTabNavigation(body, KeyboardNavigationMode.Cycle);
        void Fit()
        {
            if (MissingMenuArea(anchor) is not { } area) return;
            var bounds = MenuFit.Size(area.Width, area.Height, area.Anchor, width); body.Width = bounds.Width; body.MaxHeight = bounds.MaxHeight;
            if (list is null || !content.Children.Contains(list)) return;
            // The menu's own padding and border.
            content.Measure(new Size(Math.Max(0, bounds.Width - 2 * (20 - RingSide) - 2), double.PositiveInfinity));
            var rest = content.DesiredSize.Height - list.Height + 2 * (16 - RingRoom) + 2;
            body.MaxHeight = MenuFit.WithList(area.Height, bounds.MaxHeight, rest);
            list.Height = MenuFit.List(body.MaxHeight, rest, AnimeListHeight);
        }
        Fit();
        var popup = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Custom, StaysOpen = false, AllowsTransparency = true, Child = body, PopupAnimation = PopupAnimation.None };
        popup.CustomPopupPlacementCallback = (size, _, _) => [new CustomPopupPlacement(MissingMenuPlace(anchor, size), PopupPrimaryAxis.None)];
        void Refit(object? sender, EventArgs e) { if (!popup.IsOpen) return; Fit(); NudgeMissingMenu(popup); }
        ScrollChangedEventHandler scrolled = (sender, e) => { if (!ReferenceEquals(e.OriginalSource, scroll) && !ReferenceEquals(e.OriginalSource, list)) Refit(sender, e); };
        SizeChanged += Refit; AddHandler(ScrollViewer.ScrollChangedEvent, scrolled);
        popup.Closed += (_, _) =>
        {
            SizeChanged -= Refit; RemoveHandler(ScrollViewer.ScrollChangedEvent, scrolled);
            if (ReferenceEquals(_animePopup, popup)) _animePopup = null;
            closed?.Invoke();
            if (_animeLineLate && _animePopup is null) DrawAnimeLine(AnimeAsked());
        };
        body.KeyDown += (_, e) => { if (e.Key == Key.Escape) { popup.IsOpen = false; e.Handled = true; FocusAnime(anchor); } };
        // The season's line keeps its light while its menu is open.
        if (anchor is Button from && ReferenceEquals(from.Parent, SeasonList)) { Motion.SetHeld(from, true); popup.Closed += (_, _) => Motion.SetHeld(from, false); }
        _animePopup = popup; popup.IsOpen = true;
        return popup;
    }

    /// <summary>
    /// The entry changed: its status, its episodes, its score. Each press shows at once and goes to the lists a moment after
    /// the last one, or as the menu closes. From a title's page, what the season is linked to, and its correction.
    /// </summary>
    private void OpenAnimeMenu(FrameworkElement anchor, AnimeEditing edit, AnimeCard? card, AnimeOnTitle? on = null, AnimeAsk? ask = null)
    {
        if (OwnClient is not { } client) return;
        var content = new StackPanel();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        var sending = Task.CompletedTask;
        TextBlock? episodesText = null, scoreText = null;
        var both = _animeLists is { Connected.Count: > 1 };
        if (card is not null)
        {
            content.Children.Add(new TextBlock { Text = edit.Title.Name, FontSize = 16, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = edit.Title.Facts, FontSize = 12, Foreground = Palette.Get("Muted"), Margin = new Thickness(0, 2, 0, 16) });
        }
        TextBlock Label(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextSecondary"), Margin = new Thickness(0, 0, 0, 8) };

        // Its status.
        content.Children.Add(Label(AnimeText.Status));
        var track = new ChoiceTrack(); AutomationProperties.SetName(track, AnimeText.Status);
        var drawing = false; var parts = new Dictionary<AnimeStatus, RadioButton>();
        foreach (var status in Enum.GetValues<AnimeStatus>())
        {
            var part = new RadioButton { Style = (Style)FindResource("PlayerSpeedChoice"), GroupName = "anime-status", Content = AnimeRules.Name(status), FontSize = 12, Padding = new Thickness(8, 0, 8, 0) };
            part.Checked += (_, _) => { if (drawing) return; edit.Choose(status); Changed(); };
            parts[status] = part; track.Children.Add(part);
        }
        content.Children.Add(new Border { Style = (Style)FindResource("PlayerSlider"), Margin = new Thickness(0), Child = track });

        // Its episodes and its score, a press at a time (↑ ↓ too, but in couch mode, where they go to the control above or below).
        var film = edit.Title.Episodes is 1;
        var steps = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        steps.ColumnDefinitions.Add(new ColumnDefinition()); if (!film) steps.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); if (!film) steps.ColumnDefinitions.Add(new ColumnDefinition());
        (var episodes, episodesText) = Stepper(AnimeText.Watched, edit.Episodes); (var score, scoreText) = Stepper(AnimeText.YourScore, edit.Score);
        if (!film) { steps.Children.Add(episodes); Grid.SetColumn(score, 2); }
        steps.Children.Add(score);
        content.Children.Add(steps);

        // What it is linked to (a title's page), or where else it is.
        content.Children.Add(new Border { Height = 1, Background = Palette.Get("Hairline"), Margin = new Thickness(0, 16, 0, 12) });
        var foot = new DockPanel();
        var links = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, -8, 0) };
        if (on is not null && ask is not null) links.Children.Add(Small(8, AnimeButton("Quiet", null, AnimeText.NotThisOne, "wrong", () => { OpenAnimeChooser(anchor, ask, on); return Task.CompletedTask; }, edit.Title.Name)));
        else if (card is { ItemId: not null } or { Tmdb: not null }) links.Children.Add(Small(8, AnimeButton("Quiet", "info", AnimeText.OpenPage, "page", () => { CloseAnimeMenu(); return OpenMyListAsync(card); }, edit.Title.Name)));
        links.Children.Add(Small(8, AnimeButton("Quiet", "external", AnimeText.Open, "site", () => { OpenWebPage(AnimeSites.Page(edit.Title.Site, edit.Title.Id)); return Task.CompletedTask; }, AnimeSites.Name(edit.Title.Site))));
        foot.Children.Add(DockRight(links));
        if (on is not null)
        {
            var linked = new TextBlock { FontSize = 12, LineHeight = 18, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            linked.Inlines.Add(new Run(AnimeText.LinkedTo)); linked.Inlines.Add(new Run(edit.Title.Name) { FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("TextBody") });
            linked.Inlines.Add(new LineBreak()); linked.Inlines.Add(new Run(edit.Title.Facts));
            foot.Children.Add(linked);
        }
        else foot.Children.Add(new Border());
        content.Children.Add(foot);
        if (both)
        {
            var marks = SiteMark.Row(_animeLists!.Connected.Select(x => x.Site), 16); marks.Margin = new Thickness(0, 0, 12, 0);
            content.Children.Add(new DockPanel { Margin = new Thickness(0, 12, 0, 0), Children = { DockLeft(marks), new TextBlock { Text = on is null ? AnimeText.ChangesGoToBoth : AnimeText.Both(on), FontSize = 12, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center } } });
        }

        timer.Tick += (_, _) => { timer.Stop(); _ = SendAsync(); };
        Draw();
        OpenAnimePopup(anchor, 440, content, closed: () => { timer.Stop(); _ = SendAsync(closing: true); });
        Dispatcher.BeginInvoke(() => (track.Children.OfType<RadioButton>().FirstOrDefault(x => x.IsChecked == true) ?? track.Children.OfType<RadioButton>().First()).Focus(), DispatcherPriority.Input);

        void Changed() { Draw(); timer.Stop(); timer.Start(); }
        void Draw()
        {
            drawing = true;
            foreach (var (status, part) in parts) part.IsChecked = edit.Now?.Status == status;
            drawing = false;
            episodesText!.Text = MyList.Progress(edit.Now?.Progress ?? 0, edit.Title.Episodes);
            scoreText!.Text = AnimeRules.Score(edit.Now?.Score ?? 0, edit.Format) is { Length: > 0 } given ? "★ " + given : "–";
        }
        // One at a time, in the order of the presses; the page behind follows once the menu is closed.
        async Task SendAsync(bool closing = false)
        {
            var before = sending; var done = new TaskCompletionSource(); sending = done.Task;
            await before;
            try
            {
                if (edit.Changed)
                {
                    var (status, progress, given) = edit.Take(); var (anilist, mal) = AnimeEditing.Ids(edit.Title);
                    _animeEdited = true;
                    var failed = await client.AnimeChangeAsync(anilist, mal, on?.Key, status, progress, given, _connectionLifetime.Token);
                    if (failed.Count > 0 && ReferenceEquals(client, _client)) SetError(AnimeText.NotTaken(failed));
                }
            }
            catch (Exception ex) when (IsExpected(ex)) { if (ReferenceEquals(client, _client)) SetError(AnimeText.Failed(ex, edit.Title.Site)); }
            finally { done.SetResult(); }
            if (!closing || !_animeEdited || !ReferenceEquals(client, _client)) return;
            _animeEdited = false; ForgetMyList(keep: true); await ReadAnimeListsAsync();
        }
        (Border Box, TextBlock Text) Stepper(string name, Action<bool> step)
        {
            var text = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
            Button Press(string icon, bool up)
            {
                var button = new Button { Style = (Style)FindResource("IconButton"), Width = 36, Height = 34, Content = new Icon { Kind = icon, Width = 14, Height = 14 } };
                AutomationProperties.SetName(button, name + (up ? " +" : " −"));
                button.Click += (_, _) => { step(up); Changed(); Accessible.Say(text); };
                return button;
            }
            var row = new DockPanel { Children = { DockLeft(Press("minus", false)), DockRight(Press("plus", true)), text } };
            var frame = new Border { Style = (Style)FindResource("PlayerSlider"), Margin = new Thickness(0), Child = row };
            frame.PreviewKeyDown += (_, e) => { if (e.Key is not (Key.Up or Key.Down) || InCouchMode) return; step(e.Key == Key.Up); Changed(); Accessible.Say(text); e.Handled = true; };
            return (new Border { Child = new StackPanel { Children = { Label(name), frame } } }, text);
        }
        static Button Small(double side, Button button) { button.Padding = new Thickness(side, 8, side, 8); button.FontSize = 12; return button; }
    }
    private bool _animeEdited;

    // ——— Which anime a season is ———

    /// <summary>« Which anime is Season 2? »: looked up on the list followed, chosen, linked for everyone on this server.</summary>
    private void OpenAnimeChooser(FrameworkElement anchor, AnimeAsk ask, AnimeOnTitle? on)
    {
        if (OwnClient is not { } client) return;
        var content = new StackPanel();
        AnimeTitle? chosen = null; var searches = 0; CancellationTokenSource? wait = null;
        content.Children.Add(new TextBlock { Text = AnimeText.Which(ask.Season), FontSize = 16, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = AnimeText.WhichAbout, FontSize = 12, LineHeight = 18, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) });
        var box = new TextBox { Height = 40, FontSize = 14, MaxLength = 100, Padding = new Thickness(40, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center, Text = ask.Item.Name };
        AutomationProperties.SetName(box, AnimeText.SearchHint);
        content.Children.Add(new Grid { Children = { box, new Icon { Kind = "search", Width = 15, Height = 15, Foreground = Palette.Get("Muted"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 0, 0, 0), IsHitTestVisible = false } } });
        var found = new StackPanel { Margin = new Thickness(RingRoom) };
        var list = new ScrollViewer { Style = (Style)FindResource(typeof(ScrollViewer)), Height = AnimeListHeight, Margin = new Thickness(-RingRoom, 12 - RingRoom, -RingRoom, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = found };
        content.Children.Add(list);
        content.Children.Add(new Border { Height = 1, Background = Palette.Get("Hairline"), Margin = new Thickness(0, 12, 0, 12) });
        var link = AnimeButton("Primary", null, AnimeText.LinkIt(ask.Season), "link", () => PickAsync(chosen, auto: false)); link.IsEnabled = false;
        var cancel = AnimeButton(null, null, AnimeText.Cancel, "cancel", () => { CloseAnimeMenu(); FocusAnime(anchor); return Task.CompletedTask; }); cancel.Margin = new Thickness(0, 0, 8, 0);
        var none = AnimeButton("Quiet", null, AnimeText.NotInThisList, "none", () => PickAsync(null, auto: false)); none.Margin = new Thickness(-8, 0, 0, 0);
        var left = new WrapPanel { Children = { none } };
        // Chosen by hand before: Mira's own answer can come back.
        if (on is { Chosen: true }) left.Children.Add(AnimeButton("Quiet", null, AnimeText.LetMiraChoose, "auto", () => PickAsync(null, auto: true)));
        content.Children.Add(new DockPanel { Children = { DockRight(new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Children = { cancel, link } }), left } });
        foreach (var button in new[] { link, cancel, none }.Concat(left.Children.OfType<Button>())) { button.Padding = new Thickness(button == none ? 8 : 12, 8, button == none ? 8 : 12, 8); button.FontSize = 12; }

        box.TextChanged += (_, _) => _ = SearchAsync(TimeSpan.FromMilliseconds(400));
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { _ = SearchAsync(TimeSpan.Zero); e.Handled = true; } else if (e.Key == Key.Down && found.Children.OfType<RadioButton>().FirstOrDefault() is { } first) { first.Focus(); e.Handled = true; } };
        OpenAnimePopup(anchor, 460, content, closed: () => { ++searches; wait?.Cancel(); }, list);
        Dispatcher.BeginInvoke(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
        _ = SearchAsync(TimeSpan.Zero);

        void Say(string text, Button? action = null)
        {
            found.Children.Clear();
            found.Children.Add(new TextBlock { Text = text, FontSize = 13, Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 16, 4, 12) });
            if (action is not null) { action.HorizontalAlignment = HorizontalAlignment.Left; found.Children.Add(action); }
        }
        async Task SearchAsync(TimeSpan after)
        {
            var search = ++searches; var text = box.Text.Trim();
            wait?.Cancel(); wait = CancellationTokenSource.CreateLinkedTokenSource(_connectionLifetime.Token); var ct = wait.Token;
            try
            {
                if (after > TimeSpan.Zero) await Task.Delay(after, ct);
                if (text.Length < 2) { chosen = null; link.IsEnabled = false; found.Children.Clear(); return; }
                if (found.Children.OfType<RadioButton>().FirstOrDefault() is null) Say(L("Recherche…", "Searching…"));
                var titles = await client.AnimeSearchAsync(text, ct);
                if (search != searches) return;
                chosen = null; link.IsEnabled = false; found.Children.Clear();
                if (titles.Count == 0) { Say(AnimeText.NoneFound); return; }
                foreach (var title in titles) found.Children.Add(Choice(title));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex) when (IsExpected(ex))
            {
                if (search == searches) Say(AnimeText.Failed(ex, _animeLists?.Followed?.Site), AnimeButton(null, "refresh", AnimeText.Again, "again", () => SearchAsync(TimeSpan.Zero)));
            }
        }
        RadioButton Choice(AnimeTitle title)
        {
            var cover = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
            var picture = new Grid { Width = 40, Height = 56, Margin = new Thickness(0, 0, 12, 0), Children = { new Squircle { CornerRadius = new CornerRadius(6), Background = Palette.Get("Raised") }, new Squircle { CornerRadius = new CornerRadius(6), ClipContent = true, Child = cover } } };
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = title.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, new TextBlock { Text = title.Facts, FontSize = 12, FontWeight = FontWeights.Normal, Foreground = Palette.Get("Muted"), TextTrimming = TextTrimming.CharacterEllipsis } } };
            var choice = new RadioButton { Style = (Style)FindResource("PopoverRadio"), GroupName = "anime-choice", ToolTip = title.Name, Content = new DockPanel { Children = { DockLeft(picture), words } }, IsChecked = false };
            AutomationProperties.SetName(choice, title.Name + ", " + title.Facts);
            // Brought whole into view by the arrows, its outline too.
            choice.GotKeyboardFocus += (_, _) => choice.BringIntoView(new Rect(-RingRoom, -RingRoom, choice.ActualWidth + 2 * RingRoom, choice.ActualHeight + 2 * RingRoom));
            choice.Checked += (_, _) => { chosen = title; link.IsEnabled = true; };
            if (_images is { } images) _ = ShowPictureAsync(cover, images.AnimeAsync(title.Cover, images.Pixels(40)));
            return choice;
        }
        // Mira ticked episodes on the anime it was linked to: moved with it, or left there.
        async Task PickAsync(AnimeTitle? anime, bool auto)
        {
            if (on is not { Ticked: > 0 } || auto || anime?.Id == on.Main?.Title.Id && anime?.Site == on.Main?.Title.Site) { await LinkAsync(anime, move: false, auto); return; }
            content.Children.Clear();
            content.Children.Add(new TextBlock { Text = AnimeText.MoveTitle, FontSize = 16, FontWeight = FontWeights.Bold });
            content.Children.Add(new TextBlock { Text = AnimeText.MoveText(on.Ticked, _animeLists is { Connected.Count: > 1 }), FontSize = 13, LineHeight = 19, Foreground = Palette.Get("TextSecondary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 16) });
            var move = AnimeButton("Primary", null, AnimeText.Move(on.Ticked), "move", () => LinkAsync(anime, move: true, auto: false));
            var leave = AnimeButton("Quiet", null, AnimeText.Leave, "leave", () => LinkAsync(anime, move: false, auto: false)); leave.Margin = new Thickness(0, 0, 8, 0);
            content.Children.Add(new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { leave, move } });
            _ = Dispatcher.BeginInvoke(() => move.Focus(), DispatcherPriority.Input);
        }
        async Task LinkAsync(AnimeTitle? anime, bool move, bool auto)
        {
            if (!await AnimeAsync(c => c.AnimeLinkAsync(ask.Item.Id, ask.Season, ask.Episode, anime, move, auto, _connectionLifetime.Token))) return;
            ForgetMyList(keep: true); CloseAnimeMenu(); FocusAnime(anchor);
        }
    }
}
