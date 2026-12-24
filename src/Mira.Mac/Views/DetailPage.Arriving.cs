using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// The seasons still downloading, on the page of their series, as on Windows (MainWindow.ArrivingSeasons.cs there; maquette A
/// « Dans les pastilles », chosen by ogsas on 2026-12-24; <see cref="ArrivingShows"/> of Core): each at its place in the line
/// of the seasons, how far it is on its pill, how many episodes are ready and how long is left at the right of the line, and
/// its episodes as tiles: those that are whole play at once, the one that comes shows its bar. A series the library doesn't
/// have yet has the same page, with what TMDB says of it, until Jellyfin lists it. Read with « Get season 2 »
/// (DetailPage.Missing.cs), every 3 s while it moves.
/// </summary>
public sealed partial class DetailPage
{
    /// <summary>The page's seasons still coming, by number.</summary>
    private SortedDictionary<int, ArrivingSeason> _coming = [];
    private readonly List<Action> _comingPills = [];
    /// <summary>The tiles drawn of episodes still coming, kept while the season's episodes are the same.</summary>
    private readonly List<(int Season, int Number, Action<ArrivingEpisode> Show)> _comingTiles = [];
    /// <summary>« 4 of 12 ready · 15 min left », its ring before it, « Resume » or « Try again » after it: at the right of the line.</summary>
    private readonly StackPanel _seasonComing = new() { Orientation = Orientation.Horizontal, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private (int Season, ArrivingStage Stage, bool Alone, Action<ArrivingSeason> Show)? _comingLine;
    private bool _comingBusy;

    /// <summary>A page of a series the library doesn't have: only its downloads, and TMDB's words.</summary>
    private bool Unseen => _item.Coming is { Series: null };
    /// <summary>The season shown, when the library has none of it and it is on its way.</summary>
    private ArrivingSeason? ComingOnPage => (_seasons.SelectedItem as ComboBoxItem)?.Tag is EpisodePage { Absent: true } page ? _coming.GetValueOrDefault(page.Season) : null;

    /// <summary>What comes for the page, from what the relay said last and the episodes known now.</summary>
    private void ReadComing() => _coming = Series && _episodesRead ? ArrivingShows.Seasons(Shell.Arrivals.Of(_item), _allEpisodes, ShelfVirtuals) : [];

    /// <summary>The relay answered: the pills, the line and the tiles follow; drawn again only when what they are changed.</summary>
    private async Task ShowComingAsync(Session session, RelayStatus status)
    {
        try
        {
            await Shell.Arrivals.ReadAsync(session.Client, status, session.Lifetime);
            if (!ReferenceEquals(session, Shell.Session)) return;
            await FollowComingAsync(session);
            if (ReferenceEquals(session, Shell.Session) && await Shell.Arrivals.NameAsync(session.Client, session.Lifetime) && ReferenceEquals(session, Shell.Session)) await FollowComingAsync(session);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }

    private async Task FollowComingAsync(Session session)
    {
        // Jellyfin has it now: the same page becomes its own.
        if (Unseen && Shell.Arrivals.Now(_item) is { } real) { _item = real; _artStarted = false; _artChanged = true; _targetFile = null; await RefreshAsync(); return; }
        if (!_episodesRead) return;
        var before = _coming;
        ReadComing();
        // One was placed: its episodes are read before its tiles go, for the season to stay under the eyes.
        if (before.Any(x => x.Value.Stage == ArrivingStage.Adding && !_coming.ContainsKey(x.Key)))
        {
            await LookForPlacedEpisodesAsync(session);
            if (!ReferenceEquals(session, Shell.Session)) return;
            ReadComing();
        }
        DrawComing(before);
    }

    private void DrawComing(SortedDictionary<int, ArrivingSeason> before)
    {
        if (ArrivingShows.Outline(before) != ArrivingShows.Outline(_coming)) { FillSeasons(); RenderEpisodes(); }
        else
        {
            foreach (var show in _comingPills) show();
            ShowComingLine();
            foreach (var (season, number, show) in _comingTiles) if (_coming.GetValueOrDefault(season)?.Episodes.GetValueOrDefault(number) is { } episode) show(episode);
        }
        if (Unseen) ShowActions();
    }

    // ───────── the pill

    /// <summary>What a season's pill adds while it comes: a ring in its own ink and « 37% », « waiting », « paused », « failed », « adding ».</summary>
    private StackPanel ComingPillNote(EpisodePage page, Button pill, bool last)
    {
        var ring = new ShareRing(14, 3) { VerticalAlignment = VerticalAlignment.Center };
        var text = new TextBlock { FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.62 };
        var note = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(2, 0, 0, 0), Children = { ring, text } };
        void Show()
        {
            // An episode or two of a season the library has: their tiles say it, not the whole season's pill.
            var season = _coming.GetValueOrDefault(page.Season) is { } its && last && (page.Absent || its.Pack) ? its : null;
            note.IsVisible = season is not null;
            AutomationProperties.SetHelpText(pill, season?.Pill);
            if (season is null) return;
            ring.IsVisible = season.Stage is not (ArrivingStage.Waiting or ArrivingStage.Failed);
            ring.Show(season.Percent / 100.0, season.Stage == ArrivingStage.Adding);
            text.Text = season.Pill;
        }
        _comingPills.Add(Show); Show();
        return note;
    }

    // ───────── the right of the line

    /// <summary>In place of the counter of a season the library has.</summary>
    private void ShowComingLine()
    {
        if (ComingOnPage is not { } season) { _comingLine = null; _seasonComing.Children.Clear(); _seasonComing.IsVisible = false; return; }
        // The only season of the page has no pill to say its percent.
        var alone = !Strip.IsVisible;
        if (alone) _episodeHeading.Text = season.Heading;
        if (_comingLine is not { } line || line.Season != season.Season || line.Stage != season.Stage || line.Alone != alone || _seasonComing.Children.Count == 0)
        {
            var focused = _seasonComing.IsKeyboardFocusWithin;
            _comingLine = line = (season.Season, season.Stage, alone, BuildComingLine(season, alone));
            if (focused) Dispatcher.UIThread.Post(() => _seasonMore.Focus(), DispatcherPriority.Input);
        }
        line.Show(season);
        _seasonComing.IsVisible = true; ShowSeasonMore();
    }

    private Action<ArrivingSeason> BuildComingLine(ArrivingSeason built, bool alone)
    {
        _seasonComing.Children.Clear();
        ShareRing? ring = null;
        if (built.Stage == ArrivingStage.Failed) _seasonComing.Children.Add(new Icon("warning", 18) { Foreground = Ui.Warning, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        else if (built.Stage != ArrivingStage.Waiting) _seasonComing.Children.Add(ring = new ShareRing(20) { Foreground = Ui.Ink, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        var main = new Run { FontWeight = built.Stage == ArrivingStage.Waiting ? FontWeight.Normal : FontWeight.SemiBold, Foreground = built.Stage == ArrivingStage.Waiting ? Ui.Muted : Ui.Ink };
        var more = new Run { Foreground = Ui.Muted };
        var words = new TextBlock { FontSize = 13, MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, VerticalAlignment = VerticalAlignment.Center };
        words.Inlines!.AddRange([main, more]);
        _seasonComing.Children.Add(words);
        if (built.Stage is ArrivingStage.Paused or ArrivingStage.Failed && built.Control is var (_, label, icon))
        {
            var said = new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var act = new Button { Classes = { "quiet" }, Padding = new Thickness(10, 6), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Content = built.Stage == ArrivingStage.Paused ? Ui.Row(7, new Icon(icon, 12) { VerticalAlignment = VerticalAlignment.Center }, said) : said };
            AutomationProperties.SetName(act, label);
            act.Click += (_, _) => { if (ComingOnPage is { } now) _ = ControlComingAsync(now); };
            _seasonComing.Children.Add(act);
        }
        return season =>
        {
            var (first, rest) = alone ? season.WordsAlone : season.Words;
            main.Text = first; more.Text = rest.Length == 0 ? "" : season.Stage == ArrivingStage.Paused ? " " + rest : "  ·  " + rest;
            // The end of a long reason is cut: its bubble says it whole.
            ToolTip.SetTip(words, season.Stage == ArrivingStage.Failed ? main.Text + more.Text : null);
            ring?.Show(season.Percent / 100.0, season.Stage == ArrivingStage.Adding);
        };
    }

    // ───────── its « ⋮ »

    private void AddComingActions(ContextMenu menu, ArrivingSeason season)
    {
        if (season.Control is var (_, label, icon)) menu.Items.Add(Ui.Entry(label, icon, () => _ = ControlComingAsync(season)));
        menu.Items.Add(Shell.ShowInDownloads());
    }

    /// <summary>Paused, resumed or tried again, on the PC of Jellyfin: said at once, then as it says it.</summary>
    private async Task ControlComingAsync(ArrivingSeason season)
    {
        if (_comingBusy || season.Control is not var (action, _, _) || Shell.Session is not { } session) return;
        _comingBusy = true;
        try
        {
            foreach (var download in season.Controlled.ToList())
            {
                await session.Client.TorLinkControlAsync(download.Id, action, session.Lifetime);
                if (!ReferenceEquals(session, Shell.Session)) return;
                Shell.Arrivals.Expect(download.Id, action == "pause" ? "paused" : "downloading");
            }
        }
        catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
        finally { _comingBusy = false; }
        if (!ReferenceEquals(session, Shell.Session)) return;
        var before = _coming;
        ReadComing(); DrawComing(before); WatchMissing();
    }

    // ───────── the tiles

    /// <summary>
    /// An episode still coming: its number large and faint in place of a picture. Whole, a white play disc and « Ready »; on its
    /// way, its percent and its bar; not begun, an outline. A click plays any of them: the server PC then takes it first.
    /// </summary>
    private Button ArrivingEpisodeTile(MediaItem episode, int season, DateOnly today)
    {
        var number = episode.IndexNumber ?? 0; var day = EpisodeCalendar.AirDay(episode);
        var figure = new TextBlock { Text = number.ToString(Lang.Culture), FontSize = 88, FontWeight = FontWeight.ExtraBold, LineHeight = 88, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 14, 10), IsHitTestVisible = false };
        // Only drawn: the title under it says the number.
        AutomationProperties.SetAccessibilityView(figure, AccessibilityView.Raw);
        var bar = new ProgressLine { Track = Ui.ProgressTrackPage, Height = 4, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 10, 10) };
        var percent = new TextBlock { FontSize = 11, FontWeight = FontWeight.ExtraBold, Foreground = Ui.OnAccent, VerticalAlignment = VerticalAlignment.Center };
        var pill = new Border { Background = Ui.Ink, CornerRadius = new CornerRadius(11), Height = 22, Padding = new Thickness(8, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(9), Child = percent };
        var ready = Disc(Ui.Ink, Ui.OnAccent);
        // The others play too: their disc, dark, under the pointer or the keyboard.
        var play = Disc(Ui.SheetScrim, Brushes.White); play.Opacity = 0;
        var ring = Cards.Ring(10);
        var picture = new Squircle { CornerRadius = Ui.RadiusControl, ClipToBounds = true, BorderThickness = new Thickness(1), Child = new Grid { Children = { figure, bar, pill, play, ready, ring } } };
        var title = TileTitle(episode, EpisodeShelf.Name(episode));
        var date = day is { } aired ? EpisodeShelf.ShortDay(aired, today) : "";
        var state = new Run(); var when = new Run { Foreground = Ui.Muted };
        var under = new TextBlock { FontSize = 13, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 };
        under.Inlines!.AddRange([state, when]);
        var button = SlidingText.Zone(new Button { Content = new StackPanel { Background = Brushes.Transparent, Children = { picture, title, under } }, Classes = { "card" }, VerticalContentAlignment = VerticalAlignment.Top });
        var shown = _coming[season].Episodes[number]; var may = false;
        Cards.Hover(button, ring, [], up => play.Opacity = up && may && !shown.Ready ? 1 : 0);
        void Show(ArrivingEpisode its)
        {
            shown = its; may = its.Playable && Shell.CanPlayDownloads;
            var there = its.Ready || its.Arriving;
            picture.Background = there ? Ui.Raised : Ui.Black; picture.BorderBrush = there ? Brushes.Transparent : Ui.Raised2;
            figure.Foreground = there ? Ui.Line : Ui.Raised;
            ready.IsVisible = its.Ready && may;
            pill.IsVisible = bar.IsVisible = its.Arriving; percent.Text = L($"{its.Percent} %", $"{its.Percent}%");
            bar.Value = Math.Clamp((its.Percent ?? 0) / 100.0, 0, 1); bar.InvalidateVisual();
            TextElement.SetForeground(title, there ? Ui.Ink : Ui.TextTertiary);
            state.Text = its.Under; state.Foreground = its.Ready ? Ui.Ink : Ui.Muted;
            when.Text = its.Under.Length > 0 && date.Length > 0 ? " · " + date : date;
            button.Cursor = may ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            AutomationProperties.SetName(button, string.Join(", ", new[] { $"{L("Épisode", "Episode")} {number}", episode.Name, its.Under, its.Arriving ? percent.Text : "", date }.Where(x => x.Length > 0)));
        }
        Show(shown);
        button.Click += (_, _) => _ = PlayComingAsync(shown);
        _comingTiles.Add((season, number, Show));
        return Tile(button, picture);

        static Border Disc(IBrush back, IBrush ink) => new()
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = back, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12),
            Child = new Icon("play", 15) { Foreground = ink, Margin = new Thickness(2, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
    }

    /// <summary>« Watch now » of an episode still coming, under its series' name.</summary>
    private async Task PlayComingAsync(ArrivingEpisode episode)
    {
        if (!episode.Playable || !Shell.CanPlayDownloads) return;
        await Shell.WatchDownloadAsync(episode.Download, episode.Play with { Title = _item.Name, Year = _item.ProductionYear ?? episode.Play.Year }, episode.File);
    }

    // ───────── a series the library doesn't have yet

    /// <summary>Its page as Jellyfin's, from its downloads and what TMDB says of it (asked by the extension, as its poster): nothing is asked of Jellyfin about it.</summary>
    private async Task ReadUnseenAsync(Session session)
    {
        _episodesRead = _detailsRead = true;
        await Shell.TitleLandedAsync(this);
        FillSeasons(); RenderEpisodes(); RenderTop();
        _ = LoadMissingAsync(session);
        if (_artStarted || _item.Coming is not { } show) return;
        _artStarted = true;
        if (await DownloadPosters.TitleAsync(session.Client, show.Parts[0].Play) is not { } found || !ReferenceEquals(session, Shell.Session) || !Unseen) return;
        _item = ArrivingShows.Card(show, found) with { Id = _item.Id }; RenderTop();
        if (await session.Images.TmdbAsync(found.Backdrop, 1280, first: true) is not { } art || !Unseen) return;
        _backdrop.Source = art; _backdrop.Opacity = 1;
        _ = SoftenBackdropAsync(art); MeasureShade();
    }

    /// <summary>« Watch · S01 E01 »: its first episode still coming that can be played.</summary>
    private string UnseenPlayLabel => ArrivingShows.First(_coming) is { } first
        ? $"{L("Regarder", "Watch")} · {ArrivingShows.WatchCode(_coming.First(x => x.Value.Episodes.ContainsValue(first)).Key, first)}" : L("Regarder", "Watch");
    private Task PlayUnseenAsync() => ArrivingShows.First(_coming) is { } first ? PlayComingAsync(first) : Task.CompletedTask;

    /// <summary>For the self-check: what comes, what the line says, its button, and a pill's own words.</summary>
    internal IReadOnlyDictionary<int, ArrivingSeason> ComingForCheck => _coming;
    internal StackPanel ComingLineForCheck => _seasonComing;
    internal IReadOnlyList<Control> TilesForCheck => [.. _tiles.Select(x => x.Tile)];
    internal Task LookForCheck() => LookAtMissingAsync();
}
