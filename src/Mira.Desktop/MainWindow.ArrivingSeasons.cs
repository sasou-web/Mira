using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// The seasons still downloading, on the page of their series (maquette A « Dans les pastilles », chosen by ogsas on
/// 2026-12-24; <see cref="ArrivingShows"/> of Core): each at its place in the line of the seasons, how far it is on its pill,
/// how many episodes are ready and how long is left at the right of the line, and its episodes as tiles: those that are whole
/// play at once, the one that comes shows its bar. A series the library doesn't have yet has the same page, with what TMDB
/// says of it, until Jellyfin lists it. Read with « Get season 2 » (MainWindow.MissingDownloads.cs), every 3 s while it moves.
/// </summary>
public partial class MainWindow
{
    /// <summary>The open page's seasons still coming, by number; empty on any other page.</summary>
    private SortedDictionary<int, ArrivingSeason> _coming = [];
    private string? _comingFor;
    private readonly List<(int Season, Action Show)> _comingPills = [];
    private readonly Dictionary<(int Season, int Number, string Name, DateOnly? Day), ArrivingTile> _comingTiles = [];
    private (int Season, ArrivingStage Stage, bool Alone, Action<ArrivingSeason> Show)? _comingLine;
    private bool _comingBusy;
    private sealed record ArrivingTile(Button Button, Grid Picture, Action<ArrivingEpisode> Show);

    /// <summary>A page of a series the library doesn't have: only its downloads, and TMDB's words.</summary>
    private static bool Unseen(MediaItem? item) => item?.Coming is { Series: null };
    /// <summary>The season shown, when the library has none of it and it is on its way.</summary>
    private ArrivingSeason? ComingOnPage => (SeasonSelector.SelectedItem as ComboBoxItem)?.Tag is EpisodePage { Absent: true } page ? _coming.GetValueOrDefault(page.Season) : null;

    /// <summary>What comes for the open page, from what the relay said last and the episodes known now.</summary>
    private void ReadComing()
    {
        if (_detail is not { Type: "Series" } series || !ArrivingIsOurs || _demo && !_playsForCheck) { _coming = []; _comingFor = null; return; }
        if (_comingFor != series.Id) { _comingFor = series.Id; _comingTiles.Clear(); _comingLine = null; }
        _coming = ArrivingShows.Seasons(_arrivals.Of(series), _episodes, ShelfVirtuals);
    }

    /// <summary>The relay answered: the pills, the line and the tiles follow; drawn again only when what they are changed.</summary>
    private async Task ShowComingAsync(JellyfinClient client, MediaItem series, RelayStatus status)
    {
        if (!ReferenceEquals(client, _arrivingClient)) { _arrivingClient = client; _arriving = []; _arrivals.Clear(); }
        _arrivingAgent = status.Agent;
        try
        {
            await _arrivals.ReadAsync(client, status, _connectionLifetime.Token);
            if (_detail?.Id != series.Id || !ReferenceEquals(client, _client)) return;
            await FollowComingAsync(client, series);
            if (_detail?.Id == series.Id && await _arrivals.NameAsync(client, _connectionLifetime.Token) && _detail?.Id == series.Id) await FollowComingAsync(client, series);
        }
        catch (Exception ex) when (IsExpected(ex)) { }
    }

    private async Task FollowComingAsync(JellyfinClient client, MediaItem series)
    {
        // Jellyfin has it now: its own page, where this one was.
        if (Unseen(_detail) && _arrivals.Now(_detail!) is { } real) { await ShowDetailsAsync(real, returnTo: DetailScroll.VerticalOffset); return; }
        if (!_episodesRead) return;
        var before = _coming;
        ReadComing();
        // One was placed: its episodes are read before its tiles go, for the season to stay under the eyes.
        if (before.Any(x => x.Value.Stage == ArrivingStage.Adding && !_coming.ContainsKey(x.Key)))
        {
            await LookForPlacedEpisodesAsync(client, series);
            if (_detail?.Id != series.Id) return;
            ReadComing();
        }
        DrawComing(before);
    }

    private void DrawComing(SortedDictionary<int, ArrivingSeason> before)
    {
        if (ArrivingShows.Outline(before) != ArrivingShows.Outline(_coming)) { FillSeasons(); RenderEpisodes(); }
        else
        {
            foreach (var (_, show) in _comingPills) show();
            ShowComingLine();
            foreach (var ((season, number, _, _), tile) in _comingTiles) if (_coming.GetValueOrDefault(season)?.Episodes.GetValueOrDefault(number) is { } episode) tile.Show(episode);
        }
        if (Unseen(_detail)) UpdateDetailPlayLabel();
    }

    // ───────── the pill

    /// <summary>What a season's pill adds while it comes: a ring in its own ink and « 37% », « waiting », « paused », « failed », « adding ».</summary>
    private FrameworkElement ComingPillNote(EpisodePage page, Button pill, bool last)
    {
        var ring = new ShareRing(14, 3) { Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        ring.SetBinding(ShareRing.ForegroundProperty, new Binding(nameof(Foreground)) { Source = pill });
        var text = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.62 };
        var note = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(9, 0, 0, 0), Children = { ring, text } };
        void Show()
        {
            // An episode or two of a season the library has: their tiles say it, not the whole season's pill.
            var season = _coming.GetValueOrDefault(page.Season) is { } its && last && (page.Absent || its.Pack) ? its : null;
            note.Visibility = season is null ? Visibility.Collapsed : Visibility.Visible;
            if (season is null) { AutomationProperties.SetHelpText(pill, ""); return; }
            ring.Visibility = season.Stage is ArrivingStage.Waiting or ArrivingStage.Failed ? Visibility.Collapsed : Visibility.Visible;
            ring.Show(season.Percent / 100.0, season.Stage == ArrivingStage.Adding);
            text.Text = season.Pill; AutomationProperties.SetHelpText(pill, season.Pill);
        }
        _comingPills.Add((page.Season, Show)); Show();
        return note;
    }

    // ───────── the right of the line

    /// <summary>« 4 of 12 ready · 15 min left », its ring before it, « Resume » or « Try again » after it: in place of the counter of a season the library has.</summary>
    private void ShowComingLine()
    {
        if (ComingOnPage is not { } season) { _comingLine = null; SeasonComing.Children.Clear(); SeasonComing.Visibility = Visibility.Collapsed; return; }
        // The only season of the page has no pill to say its percent.
        var alone = SeasonStrip.Visibility != Visibility.Visible;
        if (alone) EpisodeHeading.Text = season.Heading;
        if (_comingLine is not { } line || line.Season != season.Season || line.Stage != season.Stage || line.Alone != alone || SeasonComing.Children.Count == 0)
        {
            var focused = SeasonComing.IsKeyboardFocusWithin;
            _comingLine = line = (season.Season, season.Stage, alone, BuildComingLine(season, alone));
            if (focused) _ = Dispatcher.BeginInvoke(() => SeasonMoreButton.Focus(), DispatcherPriority.Input);
        }
        line.Show(season);
        SeasonComing.Visibility = Visibility.Visible; ShowSeasonMore();
    }

    private Action<ArrivingSeason> BuildComingLine(ArrivingSeason built, bool alone)
    {
        SeasonComing.Children.Clear();
        ShareRing? ring = null;
        if (built.Stage == ArrivingStage.Failed) SeasonComing.Children.Add(new Icon { Kind = "warning", Width = 18, Height = 18, Foreground = Palette.Get("Warning"), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        else if (built.Stage != ArrivingStage.Waiting) SeasonComing.Children.Add(ring = new ShareRing(20) { Foreground = Palette.Get("Text"), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        var main = new Run { FontWeight = built.Stage == ArrivingStage.Waiting ? FontWeights.Normal : FontWeights.SemiBold, Foreground = Palette.Get(built.Stage == ArrivingStage.Waiting ? "Muted" : "Text") };
        var more = new Run { Foreground = Palette.Get("Muted") };
        SeasonComing.Children.Add(TruncationTip.Attach(new TextBlock { FontSize = 13, MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Inlines = { main, more } }));
        if (built.Stage is ArrivingStage.Paused or ArrivingStage.Failed && built.Control is var (_, label, icon))
        {
            var act = new Button { Style = (Style)FindResource("Quiet"), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var words = new StackPanel { Orientation = Orientation.Horizontal };
            if (built.Stage == ArrivingStage.Paused) words.Children.Add(new Icon { Kind = icon, Width = 12, Height = 12, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            words.Children.Add(new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeights.SemiBold });
            act.Content = words; AutomationProperties.SetName(act, label);
            act.Click += async (_, _) => { if (ComingOnPage is { } now) await ControlComingAsync(now); };
            SeasonComing.Children.Add(act);
        }
        return season =>
        {
            var (first, rest) = alone ? season.WordsAlone : season.Words;
            main.Text = first; more.Text = rest.Length == 0 ? "" : season.Stage == ArrivingStage.Paused ? " " + rest : "  ·  " + rest;
            ring?.Show(season.Percent / 100.0, season.Stage == ArrivingStage.Adding);
        };
    }

    // ───────── its « ⋮ »

    private void AddComingActions(ContextMenu menu, ArrivingSeason season)
    {
        if (season.Control is var (_, label, icon)) menu.Items.Add(MenuAction(label, icon, () => ControlComingAsync(season)));
        menu.Items.Add(ShowInDownloads());
    }

    /// <summary>Paused, resumed or tried again, on the PC of Jellyfin: said at once, then as it says it.</summary>
    private async Task ControlComingAsync(ArrivingSeason season)
    {
        if (_comingBusy || season.Control is not var (action, _, _) || OwnClient is not { } client) return;
        _comingBusy = true;
        try
        {
            foreach (var download in season.Controlled.ToList())
            {
                if (LiveAgentHere) { if (await ControlHereAsync(download.Id, action) is { } refused) { SetNotice(refused); return; } }
                else await client.TorLinkControlAsync(download.Id, action, _connectionLifetime.Token);
                _arrivals.Expect(download.Id, action == "pause" ? "paused" : "downloading");
            }
        }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(ServerError(ex)); }
        finally { _comingBusy = false; }
        if (_detail?.Id != _comingFor) return;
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
        var key = (season, number, episode.Name, day);
        var now = _coming[season].Episodes[number];
        if (_comingTiles.TryGetValue(key, out var kept)) { kept.Show(now); _tiles.Add((kept.Button, kept.Picture)); SizeTile(kept.Button, kept.Picture); return kept.Button; }
        var button = SlidingText.Zone(new Button { Style = (Style)FindResource("Quiet"), Template = TileTemplate, Background = Brushes.Transparent, Padding = new Thickness(0), BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch });
        var picture = new Grid { ClipToBounds = true };
        var back = new Border { CornerRadius = Palette.Control, BorderThickness = new Thickness(1) };
        // Only drawn: the title under it says the number.
        var figure = new TextBlock { Text = number.ToString(Lang.Culture), FontSize = 88, FontWeight = FontWeights.ExtraBold, LineHeight = 88, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 14, -8), IsHitTestVisible = false };
        var foot = new Grid { VerticalAlignment = VerticalAlignment.Bottom };
        var percent = new TextBlock { FontSize = 11, FontWeight = FontWeights.ExtraBold, Foreground = Palette.Get("OnAccent"), VerticalAlignment = VerticalAlignment.Center };
        var pill = new Border { Background = Palette.Get("Text"), CornerRadius = new CornerRadius(11), Height = 22, Padding = new Thickness(8, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(9), Child = percent };
        var ready = Disc("Text", "OnAccent");
        // The others play too: their disc, dark, under the pointer or the keyboard.
        var play = Disc(null, null); play.Visibility = Visibility.Hidden;
        picture.Children.Add(back); picture.Children.Add(figure); picture.Children.Add(foot); picture.Children.Add(pill); picture.Children.Add(play); picture.Children.Add(ready);
        Hover(button, picture, new ScaleTransform(1, 1), play, false);
        var root = new StackPanel { Background = Brushes.Transparent }; root.Children.Add(picture);
        var title = new TextBlock { FontSize = 14, LineHeight = 19, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 11, 0, 0) };
        if (EpisodeTiles.Number(episode) is { Length: > 0 } said) title.Inlines.Add(new Run(said + "  ") { FontWeight = FontWeights.SemiBold, Foreground = Palette.Get("Muted") });
        title.Inlines.Add(new Run(EpisodeShelf.Name(episode)));
        root.Children.Add(SlidingText.Wrap(title));
        var state = new Run(); var date = day is { } aired ? EpisodeShelf.ShortDay(aired, today) : "";
        var when = new Run { Foreground = Palette.Get("Muted") };
        root.Children.Add(new TextBlock { FontSize = 12, LineHeight = 16, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, FontWeight = FontWeights.Normal, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Inlines = { state, when } });
        button.Content = root;
        ArrivingEpisode shown = now; double? bar = null;
        void Show(ArrivingEpisode its)
        {
            shown = its;
            var there = its.Ready || its.Arriving; var may = its.Playable && CanPlayDownloads;
            back.Background = there ? Palette.Get("Raised") : Palette.Get("Bg"); back.BorderBrush = there ? Brushes.Transparent : Palette.Get("Raised2");
            figure.Foreground = Palette.Get(there ? "Line" : "Raised");
            ready.Visibility = its.Ready && may ? Visibility.Visible : Visibility.Collapsed; play.Opacity = may ? 1 : 0;
            pill.Visibility = its.Arriving ? Visibility.Visible : Visibility.Collapsed; percent.Text = L($"{its.Percent} %", $"{its.Percent}%");
            double? share = its.Arriving ? its.Percent / 100.0 : null;
            if (share != bar) { bar = share; foot.Children.Clear(); if (share is { } part) foot.Children.Add(MediaCard.ProgressCapsule(part, 10)); }
            title.Foreground = Palette.Get(there ? "Text" : "TextTertiary");
            state.Text = its.Under; state.Foreground = Palette.Get(its.Ready ? "Text" : "Muted");
            when.Text = its.Under.Length > 0 && date.Length > 0 ? " · " + date : date;
            button.Cursor = may ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
            AutomationProperties.SetName(button, string.Join(", ", new[] { $"{L("Épisode", "Episode")} {number}", episode.Name, its.Under, its.Arriving ? percent.Text : "", date }.Where(x => x.Length > 0)));
        }
        Show(now);
        button.Click += async (_, _) => await PlayComingAsync(shown);
        _comingTiles[key] = new(button, picture, Show);
        return Tile(button, picture);

        static Border Disc(string? back, string? ink) => new()
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = back is null ? PlayShade : Palette.Get(back), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12),
            Child = new Icon { Kind = "play", Width = 15, Height = 15, Foreground = ink is null ? Brushes.White : Palette.Get(ink), Margin = new Thickness(2, 0, 0, 0) }
        };
    }

    /// <summary>« Watch now » of an episode still coming, under its series' name.</summary>
    private async Task PlayComingAsync(ArrivingEpisode episode)
    {
        if (!episode.Playable || !CanPlayDownloads || _detail is not { } series) return;
        await WatchDownloadAsync(episode.Download, episode.Play with { Title = series.Name, Year = series.ProductionYear ?? episode.Play.Year }, episode.File);
    }

    // ───────── a series the library doesn't have yet

    /// <summary>Its page as Jellyfin's, from its downloads and what TMDB says of it (asked by the extension, as its poster): nothing is asked of Jellyfin about it.</summary>
    private async Task ShowUnseenAsync(MediaItem item, int version)
    {
        _detailArtDone = _similarDone = true;
        await TitleLandedAsync(); if (version != _detailVersion) return;
        _episodesRead = true; FillSeasons(); RenderEpisodes(); UpdateDetailPlayLabel();
        if (OwnClient is not { } client || item.Coming is not { } show) return;
        try
        {
            if (await DownloadPosters.TitleAsync(client, show.Parts[0].Play) is not { } found || version != _detailVersion) return;
            _detail = ArrivingShows.Card(show, found) with { Id = item.Id }; RenderDetailText(_detail); UpdateDetailPlayLabel();
            if (_images is { } images && await images.TmdbAsync(found.Backdrop, 1280, first: true) is { } picture && version == _detailVersion) SetDetailBackdrop(picture, animate: true);
        }
        catch (Exception ex) when (IsExpected(ex)) { }
    }

    /// <summary>« Watch · S01 E01 »: its first episode still coming that can be played.</summary>
    private void ShowUnseenPlay()
    {
        var first = ArrivingShows.First(_coming);
        DescribeSeriesPlay(null); ShowRestart(false);
        DetailPlay.Content = SeriesPlayLabel(first is null ? L("Regarder", "Watch") : $"{L("Regarder", "Watch")} · {ArrivingShows.WatchCode(_coming.First(x => x.Value.Episodes.ContainsValue(first)).Key, first)}", null);
        DetailPlay.IsEnabled = first is not null && CanPlayDownloads;
    }
    private Task PlayUnseenAsync() => ArrivingShows.First(_coming) is { } first ? PlayComingAsync(first) : Task.CompletedTask;
}
