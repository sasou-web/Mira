using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// A title's page, as Windows': it opens on its picture (the whole window for a film, most of it for a series), its logo
/// or name, catchphrase, facts and summary on it, then a large Lecture and the round buttons beside it; under the picture,
/// the cast with their photos, the genres, direction and studios (each one leads to its titles), the episodes of a series
/// by season (a season marked watched at once), its saga, its studio's other titles and similar titles.
/// </summary>
public sealed partial class DetailPage : Page
{
    private MediaItem _item;
    private readonly Image _backdrop = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
    /// <summary>Jellyfin's BlurHash of the backdrop, under it from the first frame: never black while it comes (2026-11-18).</summary>
    private readonly Image _blur = new() { Stretch = Stretch.UniformToFill };
    /// <summary>The backdrop and the logo asked (once a page, again after « Identifier… »).</summary>
    private bool _artStarted;
    /// <summary>
    /// A title with a logo keeps its name hidden while the logo comes, its place kept (the text sits on the bottom of the
    /// picture: nothing under it moves); its name after <see cref="LogoWait"/> ms without it, as on Windows.
    /// </summary>
    private bool _logoPending;
    private const int LogoWait = 700;
    private readonly Grid _header = new() { ClipToBounds = true, Height = 600 };
    /// <summary>What sits on the picture, at its bottom left: kind, logo or name, catchphrase, facts, summary, buttons.</summary>
    private readonly StackPanel _top = new() { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(56 + MainWindow.RailWidth, 0, 56, 56) };
    private readonly StackPanel _body = new() { Spacing = 36, Margin = new Thickness(56, 8, 56, 64) };
    private readonly ComboBox _seasons = new() { MinWidth = 200 };
    private readonly StackPanel _episodes = new() { Spacing = 0 };
    /// <summary>The seasons as pills (EpisodeTiles): two to ten pages; more, the list.</summary>
    private readonly SeasonRow _pills = new() { IsVisible = false };
    /// <summary>The pills' line, stopping under « ⋮ » and fading (maquette A « Le fondu »): its width set by the buttons above (<see cref="Actions"/>).</summary>
    private SeasonStrip Strip => _strip ??= new SeasonStrip(_pills) { IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private SeasonStrip? _strip;
    /// <summary>The tiles of the season shown (stills, hollow ones for those the library lacks), sized again with the page.</summary>
    private readonly List<(Control Tile, Control Picture)> _tiles = [];
    private WrapPanel? _tileGrid;
    private double _tileWidth;
    private readonly TextBlock _episodeHeading = new() { FontSize = 24, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    /// <summary>Its logo from Jellyfin once loaded: it takes the place of its name.</summary>
    private Avalonia.Media.Imaging.Bitmap? _logo;
    /// <summary>The summary's lines before « Lire la suite ».</summary>
    private const int OverviewLines = 3;
    /// <summary>Whether « Lire la suite » shows, for the summary on screen: measured again when the page's width changes (the window, couch mode's zoom).</summary>
    private Action? _measureOverview;
    /// <summary>The height of the page on screen: the picture's own follows it.</summary>
    private double _viewport;
    /// <summary>« Marquer la saison comme vue », beside the season list when the series has another season.</summary>
    private readonly Button _seasonMark = new() { Classes = { "counter" }, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private bool _marking;
    private List<MediaItem> _allEpisodes = [];
    private MediaItem? _next;
    /// <summary>The file of the episode Lecture plays on a series: its picture shows in the page (« 1080p »).</summary>
    private (string Id, MediaSource? Source)? _targetFile;
    private bool _filling;
    /// <summary>Jellyfin gave the series' episodes (none is an answer too: bonus alone); until then, their shapes.</summary>
    private bool _episodesRead;
    /// <summary>Why Jellyfin gave no episodes on the first try: said with « Réessayer » in their place.</summary>
    private Exception? _episodesError;
    /// <summary>The title's details read from Jellyfin, not just its card's: « Aucun résumé » can be said.</summary>
    private bool _detailsRead;
    /// <summary>« Identifier… » applied: the BlurHash of the new picture, under the former until it comes.</summary>
    private bool _artChanged;
    /// <summary>An episode a search found: the series' page opens at its season, the episode set apart.</summary>
    /// <summary>The episode the page was opened for, whose season shows first, and that same one when a search found it.</summary>
    private readonly MediaItem? _at, _found;
    /// <summary>Whether the episode found has been brought into view once: never again, the person scrolls on their own.</summary>
    private bool _foundShown;
    /// <summary>« Suivre une série »: known once the relay answered for an administrator; the series as it follows it, null when it does not.</summary>
    private bool _followKnown;
    private RelayFollow? _follow;
    // This series' episodes from TheTVDB (EpisodeShelf): missing and coming ones at their place; the lines opened.
    private List<MediaItem> _virtuals = [];
    // Those the library holds under a number from the series' start (« S02E26 » for S02E01) left out: not missing.
    private List<MediaItem> ShelfVirtuals => AbsoluteNumbers.Unheld(_virtuals, _allEpisodes);
    private readonly HashSet<string> _shelfOpen = [];
    public override string Rail => "";
    public MediaItem Item => _item;
    public IReadOnlyList<MediaItem> Episodes => _allEpisodes;
    /// <summary>The series' episodes the library lacks (TheTVDB's, through Jellyfin), once read.</summary>
    public IReadOnlyList<MediaItem> Missing => ShelfVirtuals;
    /// <summary>For the self-check: the list of episodes on the page, as many rows as the season shown.</summary>
    /// <summary>For the self-check: the title's details read from Jellyfin and drawn.</summary>
    public bool DetailsRead => _detailsRead;
    public bool EpisodesShown => _episodesRead && TopLevel.GetTopLevel(_episodes) is not null && _episodes.Children.Count > 0;
    /// <summary>For the self-check: the seasons as pills, the tiles of the season shown, the top of the grid brought into view.</summary>
    public bool PillsShown => _pills.IsVisible && _pills.Children.Count > 1;
    /// <summary>For the self-check: where the white pill of the seasons goes, and where it stands now.</summary>
    public (double Target, double At) SeasonPillForCheck => (_pills.PillTarget, _pills.PillAt);
    /// <summary>For the self-check: where the white pill stood <paramref name="seconds"/> after the season was chosen.</summary>
    public double SeasonPillAfterShown(double seconds) => _pills.PillAfterShown(seconds);
    public int TilesShown => _tiles.Count;
    /// <summary>For the self-check: the first episode tile and the cast's row, the same controls while nothing changed.</summary>
    public (Control? Tile, Control? Cast) DrawnForCheck => (_tiles.Count > 0 ? _tiles[0].Tile : null, _cast);
    /// <summary>The episodes' heading scrolled into view, with <paramref name="below"/> points under it (a gallery shows the grid too).</summary>
    public void ShowEpisodesForCheck(double below = 0) => Avalonia.Threading.Dispatcher.UIThread.Post(() => _seasonBar.BringIntoView(new Rect(0, 0, _seasonBar.Bounds.Width, _seasonBar.Bounds.Height + below)), Avalonia.Threading.DispatcherPriority.Background);
    public IEnumerable<string> SeasonLabels => _seasons.Items.OfType<ComboBoxItem>().Select(x => x.Content as string ?? "");

    public DetailPage(MainWindow shell, MediaItem item, MediaItem? atEpisode = null, bool searched = false) : base(shell, underRail: true)
    {
        _item = item; _at = atEpisode; _found = searched ? atEpisode : null;
        _backdrop.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Banner) }];
        _pictures.Children.Add(new Border { Background = Ui.Brush("#0F0F0F") });
        _pictures.Children.Add(_blur); _pictures.Children.Add(_backdrop);
        _header.Children.Add(_pictures); _header.Children.Add(_veils);
        // Shaded from the left and the bottom, where the text and the buttons sit, as on Windows; a film's veils are its own (« La une »), a series' too (« Droit aux épisodes »).
        if (Film) AddFilmVeils();
        else if (Series) AddSeriesVeils();
        else
        {
            _veils.Children.Add(new Border { Background = Gradient(0, 0.5, 1, 0.5, ("#F0000000", 0), ("#C4000000", 0.3), ("#40000000", 0.62), ("#00000000", 0.86)) });
            _veils.Children.Add(new Border { Background = Gradient(0.5, 0, 0.5, 1, ("#66000000", 0), ("#00000000", 0.2), ("#00000000", 0.5), ("#A6000000", 0.8), ("#FF000000", 1)) });
        }
        var back = _back = Ui.IconButton("back", L("Retour · Échap", "Back · Esc"), () => Shell.Back(), "icon", 24);
        back.HorizontalAlignment = HorizontalAlignment.Left; back.VerticalAlignment = VerticalAlignment.Top; back.Margin = new Thickness(44 + MainWindow.RailWidth, 30 + shell.TitleBarInset, 0, 0);
        back.Width = back.Height = 46;
        _header.Children.Add(_top); _header.Children.Add(_aside); _header.Children.Add(back);
        var page = new StackPanel();
        // The picture runs under the rail, as on Windows; the text keeps clear of it.
        _body.Margin += new Thickness(MainWindow.RailWidth, 0, 0, 0);
        page.Children.Add(_header); page.Children.Add(_body);
        Scroll.Content = page; _stage.Children.Add(Scroll); Content = _stage;
        SizeChanged += (_, e) => { _page = e.NewSize; _viewport = e.NewSize.Height; SizeHero(); FitFilmFront(e.NewSize); LaySummary(); };
        FollowSummaryCard();
        _aside.SizeChanged += (_, e) => { if (e.HeightChanged) MeasureShade(); };
        FollowFilmClock(); FollowAnimeLists();
        _top.SizeChanged += (_, e) => { if (e.HeightChanged) SizeHero(); if (e.WidthChanged) _measureOverview?.Invoke(); };
        _seasons.SelectionChanged += (_, _) => { if (!_filling) { RenderEpisodes(); ShowOffline(); } };
        _episodes.SizeChanged += (_, e) =>
        {
            // The bonus show a row of each kind: another count of columns draws them again.
            if (e.WidthChanged && ExtrasShown && EpisodeTiles.Columns(e.NewSize.Width) != _extrasColumns) { RenderEpisodes(); return; }
            if (e.WidthChanged && _tiles.Count > 0 && EpisodeTiles.Width(e.NewSize.Width) != _tileWidth) LayoutTiles();
        };
        // « Garder sur ce Mac »: the button and the episodes follow the copies as they come.
        void OfflineUpdated() { ShowOffline(); if (_item.Type == "Series" && _allEpisodes.Count > 0) RenderEpisodes(); }
        void OfflineProgressed() => ShowOffline();
        AttachedToVisualTree += (_, _) => { Shell.OfflineUpdated += OfflineUpdated; Shell.OfflineProgressed += OfflineProgressed; };
        DetachedFromVisualTree += (_, _) => { Shell.OfflineUpdated -= OfflineUpdated; Shell.OfflineProgressed -= OfflineProgressed; };
        _seasonMark.Click += (_, _) => _ = MarkSeasonAsync();
        BuildSeasonBar();
        Avalonia.Automation.AutomationProperties.SetName(_seasons, L("Saison", "Season"));
    }
    private static LinearGradientBrush Gradient(double x1, double y1, double x2, double y2, params (string Color, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new RelativePoint(x1, y1, RelativeUnit.Relative), EndPoint = new RelativePoint(x2, y2, RelativeUnit.Relative) };
        foreach (var (color, offset) in stops) brush.GradientStops.Add(new GradientStop(Color.Parse(color), offset));
        return brush;
    }
    /// <summary>
    /// The picture as tall as the window but 68 px for a film, what its first row of episodes leaves for a series
    /// (<see cref="LaySeries"/>), the whole window for an episode; never shorter than what sits on it (a small window).
    /// </summary>
    private void SizeHero()
    {
        if (Series) { LaySeries(); return; }
        var view = _viewport > 0 ? _viewport : 760;
        // A film's picture stops 68 short of the window, for the next section's title to show (« La une », 2026-12-10).
        var wanted = Film ? Math.Max(470, view - FilmFront.PeekHeight) : Math.Max(470, view);
        _header.Height = Math.Max(wanted, _top.Bounds.Height + _top.Margin.Bottom + 110 + Shell.TitleBarInset);
    }

    public override async Task LoadAsync()
    {
        // The card's item already names its pictures (a bare series opened from an episode does not: then after its details);
        // one the library doesn't have yet has none of Jellyfin's.
        var named = Unseen || _item.ImageTags.Count > 0 || _item.BackdropImageTags.Length > 0;
        if (BlurHash.Of(_item, Artwork.Backdrop(_item, ownPage: true)) is { } hash) _blur.Source = Cards.Blur(hash, 16 / 9d);
        // A bare item (a series whose details could not be read before its page opened) names no picture yet: its name
        // waits for them too, rather than showing in text and giving way to its logo (audit 2026-11-19, M5).
        _logoPending = Shell.Session is not null && (!named || _item.ImageTags.ContainsKey("Logo"));
        _nameShown = !_logoPending;
        RenderTop();
        if (named && !Unseen && Shell.Session is { } session) _ = LoadArtAsync(session);
        else if (_logoPending) _ = ShowTitleLaterAsync();
        // As on Windows, the keyboard on Lecture: Return plays, Tab goes on from it (M9); its ring only after keys.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (IsShowing && Shell.Current == this && Shell.Player is not { IsMini: false } && !IsKeyboardFocusWithin && _play is { IsEffectivelyVisible: true } play) play.Focus(Shell.KeysLast ? Avalonia.Input.NavigationMethod.Tab : Avalonia.Input.NavigationMethod.Unspecified); }, Avalonia.Threading.DispatcherPriority.Loaded);
        // A series: the shapes of its episodes under its picture until Jellyfin gives them, as on Windows (M4).
        if (_item.Type == "Series") _body.Children.Add(_episodeBlock = EpisodeSection());
        await ReadAsync(opening: true);
    }
    /// <summary>
    /// The title read again (its page opened or come back to, Favori, the player closed, every 45 s). Asked together, as on
    /// Windows (MainWindow.Details.cs): its details, a series' episodes and next one, TheTVDB's episodes, then its rows as
    /// soon as its details are in (2026-12-06: one after the other, a series' page waited for the sum of them). Episodes in
    /// before the details are drawn at once; each part of the page is drawn again only when what it shows changed
    /// (<see cref="RenderBody"/>).
    /// </summary>
    public override Task RefreshAsync() => ReadAsync(opening: false);
    /// <param name="opening">
    /// The page just opened: what a hovered card already asked (<see cref="Session.WarmDetailsAsync"/>) or the same title
    /// opened moments ago is taken as it is, as Windows' MetadataCache. A read again (Favori, the player closed, the
    /// 45 s refresh, « Try again ») asks Jellyfin afresh.
    /// </param>
    private async Task ReadAsync(bool opening)
    {
        if (Shell.Session is not { } session) return;
        if (Unseen) { await ReadUnseenAsync(session); return; }
        if (!opening) session.Forget();
        var started = DateTimeOffset.UtcNow; var turn = ++_reads;
        var series = _item.Type == "Series";
        var reading = session.ItemAsync(_item.Id);
        var episodes = series ? ReadEpisodesAsync(session, _item.Id) : null;
        if (series) _ = LoadCalendarAsync(session);
        var applied = false;
        if (episodes is not null && await Task.WhenAny(reading, episodes) == episodes && !reading.IsCompleted)
        {
            applied = true;
            if (ApplyEpisodes(episodes.Result, turn)) { FillSeasons(); RenderEpisodes(); }
        }
        MediaItem full;
        try { full = await reading; }
        catch (Exception ex) when (Errors.Expected(ex) && series && !_episodesRead)
        {
            // Never read: « Réessayer » in place of the episodes, the window saying why (offline, refused…).
            _episodesError = ex; RenderEpisodes();
            throw;
        }
        Shell.Reached(started);
        await Task.Run(() => Errors.TryCache(() => session.Store.ApplyLocalProgress([full])));
        // Asked before the one shown and answered after it: older, it would put « Watched » back to what it was.
        if (turn < _itemRead) return;
        _itemRead = turn; _item = full; _detailsRead = true;
        if (!_artStarted)
        {
            // Its BlurHash under the picture from its details when the card had none (a bare series, a title identified again).
            if (BlurHash.Of(_item, Artwork.Backdrop(_item, ownPage: true)) is { } hash && (_blur.Source is null || _artChanged)) _blur.Source = Cards.Blur(hash, 16 / 9d);
            _artChanged = false;
            _logoPending = _logoPending && _item.ImageTags.ContainsKey("Logo");
            _ = LoadArtAsync(session);
        }
        else
        {
            if (_backdropMissed) { _backdropMissed = false; _ = LoadBackdropAsync(session); }
            // Its details name a logo the card did not.
            if (_logo is null && !_logoPending && _item.ImageTags.ContainsKey("Logo")) _ = LoadLogoAsync(session);
        }
        // Its rows (collection, studio, bonus, similar) asked now, beside a series' episodes still coming.
        _ = LoadSimilarAsync(session);
        if (episodes is not null && !applied) ApplyEpisodes(await episodes, turn);
        RenderTop(); RenderBody(session);
        _ = LoadSizeAsync(session);
        if (series) { _ = LoadFollowAsync(session); _ = LoadMissingAsync(session); }
        if (!_admin) _ = CheckAdministratorAsync(session);
        if (_item.Type == "Series" && SeriesTarget is { } target && _targetFile?.Id != target.Id) await LoadTargetFileAsync(session, target);
    }
    /// <summary>A series' episodes and next one as Jellyfin gave them (with this Mac's progress), or why it did not.</summary>
    private sealed record EpisodesRead(List<MediaItem> Episodes, MediaItem? Next, Exception? Error, string Said);
    /// <summary>The episodes and the next one, asked together; never fails (<see cref="EpisodesRead.Error"/> says why).</summary>
    private static async Task<EpisodesRead> ReadEpisodesAsync(Session session, string id)
    {
        var next = session.NextEpisodeAsync(id);
        try
        {
            var episodes = await session.EpisodesAsync(id);
            // What the episodes show, worded off the interface's thread: the page compares it with what it drew (RenderBody).
            var said = await Task.Run(() => { Errors.TryCache(() => session.Store.ApplyLocalProgress(episodes.Items)); return Said(episodes.Items); });
            return new(episodes.Items, await next, null, said);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { await next; return new([], null, ex, ""); }
    }
    /// <summary>
    /// The episodes read put on the page (not drawn). Jellyfin refused them, or did not answer: as on Windows, why and
    /// « Réessayer » in their place, the rest of the page complete (M4: an empty page under the picture). Read before:
    /// the page keeps them as they were. True when they were taken.
    /// </summary>
    private bool ApplyEpisodes(EpisodesRead read, int turn)
    {
        if (turn < _episodesTurn) return false;
        if (read.Error is { } ex)
        {
            if (!_episodesRead) _episodesError = ex;
            Shell.Unreached(ex);
            return false;
        }
        _episodesTurn = turn; _allEpisodes = read.Episodes; _next = read.Next; _episodesRead = true; _episodesError = null; _episodesSaid = read.Said;
        if (_next is not null) _next = _allEpisodes.FirstOrDefault(x => x.Id == _next.Id) ?? _next;
        return true;
    }
    /// <summary>The page's readings, counted; the one whose details and whose episodes show: an older one never replaces it.</summary>
    private int _reads, _itemRead, _episodesTurn;
    /// <summary>The episodes as Jellyfin gave them, everything a tile shows included, in a few bytes: their JSON's hash.</summary>
    private static string Said(List<MediaItem> items) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(items)));
    /// <summary>The episodes read (<see cref="Said"/>), and what the section showed when last drawn (<see cref="EpisodesSignature"/>).</summary>
    private string _episodesSaid = "", _episodesDrawn = "";
    /// <summary>
    /// Everything the episodes' section shows, but what changes it from elsewhere (a season chosen, a copy kept on this Mac,
    /// the bonus opened, the sizes): those draw it themselves.
    /// </summary>
    private string EpisodesSignature() => string.Join('|', _episodesRead, _episodesError?.Message, _episodesSaid, _next?.Id, VirtualsSaid(_virtuals), string.Join(',', _seriesExtras.Select(x => x.Id)),
        Shell.Settings.ShowMissingEpisodes, Shell.Settings.HideSpoilers, EpisodeCalendar.Today(), _missingOffered);
    private static string VirtualsSaid(List<MediaItem> episodes) => string.Join('\n', episodes.Select(x => $"{x.Id}|{x.ParentIndexNumber}|{x.IndexNumber}|{x.IndexNumberEnd}|{x.PremiereDate:O}|{x.Name}"));
    private static string FavoriteLabel(bool on) => on ? L("Favori", "Favorite") : L("Ajouter aux favoris", "Add to favorites");
    private static string FavoriteTip(bool on) => on ? L("Dans tes favoris. Clique pour le retirer", "In your favorites. Click to remove it") : FavoriteLabel(false);
    // « Watched on November 3 » once Jellyfin kept the day (a film or an episode), in its bubble and its name, as on Windows.
    private string WatchedLabel(bool on) => on ? on == _item.UserData.Played && TitleDates.WatchedOn(_item) is { } day ? day : _item.Type == "Series" ? L("Vue", "Watched") : L("Vu", "Watched")
        : _item.Type == "Series" ? L("Marquer la série comme vue", "Mark show as watched") : L("Marquer comme vu", "Mark as watched");
    private string WatchedTip(bool on) => on ? WatchedLabel(true) + L(". Clique pour le marquer comme non vu", ". Click to mark it as unwatched") : WatchedLabel(false);
    /// <summary>
    /// A state button of the page (Favori, Vu, Suivre, Garder sur ce Mac), as on Windows: the same rounded square on or
    /// off, its glyph alone telling which (<see cref="StateIcon"/>: an outline off, solid white on, swapped at once).
    /// Never a word that comes, an outline or a new width: a click on the page moves nothing.
    /// </summary>
    /// <param name="name">What VoiceOver calls it, its state included (« Favori », « Ajouter aux favoris »).</param>
    /// <param name="tip">Its tooltip, also its help for VoiceOver: what it is and what a click does.</param>
    /// <param name="progress">How far a copy is, drawn as a ring, while it comes.</param>
    private static void ShowState(Button button, string kind, bool on, string name, string tip, double? progress = null)
    {
        if (button.Content is not StateIcon glyph) button.Content = glyph = new StateIcon(kind) { VerticalAlignment = VerticalAlignment.Center };
        glyph.Show(kind, on, progress);
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        Avalonia.Automation.AutomationProperties.SetHelpText(button, tip != name ? tip : null);
    }
    /// <summary>A state button of the line: its glyph alone, in a rounded square (<see cref="ActionLine"/>).</summary>
    private static Button StateButton(string kind, Action click)
    {
        var button = new Button { Content = new StateIcon(kind) { VerticalAlignment = VerticalAlignment.Center }, Classes = { "state" }, VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => click();
        return button;
    }
    /// <summary>A button of the line with words: its icon, its words beside it (hidden while it is round).</summary>
    private static Button LineButton(string icon, string label, Action click)
    {
        var button = new Button { Content = Words(icon, label, false), Classes = { "state" }, VerticalAlignment = VerticalAlignment.Center };
        button.Click += (_, _) => click();
        return button;
    }
    /// <summary>An icon, its words beside it, and a green dot when on and live (a group).</summary>
    private static StackPanel Words(string icon, string label, bool dot)
    {
        var content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 9 };
        content.Children.Add(new Icon(icon, 18) { VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        if (dot) content.Children.Add(new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, Fill = Ui.Success, Margin = new Thickness(1, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return content;
    }
    private void ShowFavorite(bool on) => ShowState(_favorite!, "favorite", on, FavoriteLabel(on), FavoriteTip(on));
    private void ShowWatched(bool on) => ShowState(_watched!, "watched", on, WatchedLabel(on), WatchedTip(on));
    // Favori and Vu change at the click, before Jellyfin answers (their glyph alone: the page does not move); a refusal
    // puts them back.
    // What a click asked while Jellyfin has not answered: a page drawn again meanwhile (the other button's answer reads the
    // title again) shows it, not the state Jellyfin had before (M7: Favori then Vu quickly, Vu's glyph went back and forth).
    private bool? _favoriteWant, _watchedWant;
    private async Task FlipFavoriteAsync()
    {
        if (_favoriteWant is not null) return;
        var item = _item; var want = !item.UserData.IsFavorite;
        try
        {
            _settled = true; _favoriteWant = want; ShowFavorite(want);
            await Shell.SetFavoriteAsync(item, want);
        }
        finally { _favoriteWant = null; if (_item.Id == item.Id) ShowFavorite(_item.UserData.IsFavorite); }
    }
    private async Task FlipWatchedAsync()
    {
        if (_watchedWant is not null) return;
        var item = _item; var want = !item.UserData.Played;
        try
        {
            _settled = true; _watchedWant = want; ShowWatched(want);
            await Shell.SetPlayedAsync(item, want);
        }
        finally { _watchedWant = null; if (_item.Id == item.Id) ShowWatched(_item.UserData.Played); }
    }
    /// <summary>
    /// The room the title takes on the server (TitleStorage), in the line of facts once Jellyfin answered: never waited
    /// for, kept for the next time (TitleSizes). A series': its episodes', then the season's after its count, each tile's.
    /// </summary>
    private long? _size;
    private Dictionary<string, long>? _episodeSizes;
    /// <summary>The line under each tile's title, said again with its size when the sizes arrive (the grid is not redrawn).</summary>
    private readonly Dictionary<string, (TextBlock Text, MediaItem Episode)> _episodeMeta = [];
    private async Task LoadSizeAsync(Session session)
    {
        var item = _item;
        try
        {
            if (item.Type != "Series")
            {
                var size = await session.Sizes.FilmAsync(item);
                if (_item.Id != item.Id) return;
                _size = size; RenderTop();
                return;
            }
            var episodes = _allEpisodes;
            var found = await session.Sizes.EpisodesAsync(item.Id, episodes.Count);
            if (_item.Id != item.Id || !ReferenceEquals(episodes, _allEpisodes)) return;
            _episodeSizes = found; _size = TitleStorage.Sum(episodes, found); RenderTop();
            ShowSeasonMore();
            var today = EpisodeCalendar.Today();
            foreach (var (text, episode) in _episodeMeta.Values) text.Text = EpisodeTiles.Meta(episode, today, found.TryGetValue(episode.Id, out var known) ? known : null);
        }
        // Only a detail of the page: without it, the rest is complete.
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }
    private async Task LoadTargetFileAsync(Session session, MediaItem episode)
    {
        try
        {
            var full = await session.ItemAsync(episode.Id);
            if (SeriesTarget?.Id != episode.Id) return;
            _targetFile = (episode.Id, full.OwnSource); RenderTop();
        }
        // Only a detail of the page: without it, the rest is complete.
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }
    /// <summary>The backdrop and the logo at the same time, each in place as it comes (they waited for each other before).</summary>
    private async Task LoadArtAsync(Session session)
    {
        _artStarted = true;
        // Pictures of cards hovered before and not fetched yet: dropped, this page's backdrop and logo go first.
        session.Images.DropWarming();
        if (_logoPending) _ = ShowTitleLaterAsync();
        await Task.WhenAll(LoadBackdropAsync(session), LoadLogoAsync(session));
    }
    private bool _backdropMissed;
    private async Task LoadBackdropAsync(Session session)
    {
        var request = session.Images.BackdropAsync(_item, Images.PageBackdropWidth, ownPage: true);
        // Already decoded (seen a moment ago): the page opens on it, without a fade from its blur.
        var ready = request.IsCompleted;
        // To download: a small one first (640 px, quick), over the blur, until the whole one sharpens it.
        if (!ready && !await session.Images.PageBackdropKeptAsync(_item))
        {
            var preview = session.Images.PageBackdropPreviewAsync(_item);
            await Task.WhenAny(request, preview);
            if (!request.IsCompleted && await preview is { } small && !request.IsCompleted) { _backdrop.Source = small; _backdrop.Opacity = 1; }
        }
        if (await request is not { } art)
        {
            // Did not come (Jellyfin away a moment): asked again with the page, once it answers.
            _backdropMissed = Artwork.Backdrop(_item, ownPage: true).ItemId.Length > 0;
            return;
        }
        _backdropMissed = false;
        var fade = _backdrop.Transitions;
        if (ready) _backdrop.Transitions = null;
        _backdrop.Source = art; _backdrop.Opacity = 1;
        if (ready) _backdrop.Transitions = fade;
        MeasureShade();
    }
    private async Task LoadLogoAsync(Session session)
    {
        var logo = await session.Images.LogoAsync(_item);
        _logoPending = false;
        // Its name already shown (the logo came after LogoWait): it stays, never replaced under the reader's eyes (as on Windows).
        if (_nameShown && _logo is null) return;
        // After « Identifier… » the former logo stays until this one is known (M10): never the name in between.
        if (logo is null && _logo is null) { _title.Opacity = 1; return; }
        _logo = logo;
        if (_titleShown is not null) { _titleShown.Children.Clear(); _titleShown.Children.Add(MakeTitle()); if (Series) SizeTitle(); LaySummary(); }
    }
    private async Task ShowTitleLaterAsync()
    {
        await Task.Delay(LogoWait);
        if (!_logoPending) return;
        _logoPending = false; _nameShown = true; _title.Opacity = 1;
    }
    /// <summary>The page shows its name in place of its logo: a logo that comes later is not put over it.</summary>
    private bool _nameShown;
    /// <summary>Its name in large type, the page's heading; its logo instead once Jellyfin gave one.</summary>
    private TextBlock _title = new();
    /// <summary>What stands for the title in the page now: its logo or its name.</summary>
    private Panel? _titleShown;
    /// <summary>In a panel of its own: the name waits unseen for the logo, whatever the page's opening does with the line.</summary>
    private Control Title() => _titleShown = new Panel { Children = { MakeTitle() } };
    private Control MakeTitle()
    {
        if (_logo is { } logo)
        {
            // A film's: 112 × 640 at most (92 × 520 on a short window), as on Windows.
            // A logo too dark for the page's black veils: its nearly black parts lightened, their colour kept, whatever the title.
            var image = new Image { Source = Readable(logo), MaxWidth = !Film || _short ? 520 : 640, MaxHeight = Series ? _place?.Logo ?? SeriesFront.LogoUsual : !Film ? 160 : _short ? 92 : 112, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform, Margin = Film || Series ? new Thickness(0) : new Thickness(0, 2, 0, 4) };
            Avalonia.Automation.AutomationProperties.SetName(image, _item.DisplayTitle);
            Avalonia.Automation.AutomationProperties.SetHeadingLevel(image, 1);
            return image;
        }
        // Its own line height: a tighter one (Windows' 70) cuts the letters that go below the line (« g », « p »).
        _title = new TextBlock { Text = _item.DisplayTitle, FontSize = Film && _short ? 53 : 68, FontWeight = FontWeight.ExtraBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, -10, 0, -12), Opacity = _logoPending ? 0 : 1 };
        _title.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Normal) }];
        Avalonia.Automation.AutomationProperties.SetHeadingLevel(_title, 1);
        return _title;
    }

    /// <summary>The episode Lecture opens on a series: Jellyfin's next one, else one in progress, else the first unwatched.</summary>
    private MediaItem? SeriesTarget => _next ?? EpisodePages.Start(_allEpisodes);

    /// <summary>Lecture picks up where it stopped: started, not finished, and Mira set to remember.</summary>
    private bool Resumes(MediaItem item) => item.Resumable && Shell.Settings.RememberPosition;

    /// <summary>
    /// A click changed the page (Favori, Vu): from then on, until the player opens, it keeps where everything is, as on
    /// Windows. Words and glyphs change, never places: « Depuis le début » stays (it still plays from the start), the
    /// progress line fades out keeping its room, Lecture never gets narrower.
    /// </summary>
    private bool _settled;
    /// <summary>The line of buttons, made once for the page and changed where it is, its buttons too: a click never rebuilds it.</summary>
    private ActionLine? _line;
    private Button? _play, _restart, _together, _favorite, _watched, _trailer, _fix;
    /// <summary>What « Depuis le début » plays: the film, or the episode Lecture picks up.</summary>
    private MediaItem? _restartFrom;
    private string? _togetherShown;
    private ProgressLine? _progressLine;

    /// <summary>
    /// Kind, logo or name, catchphrase, facts and summary drawn again; the line of buttons and the progress line under it
    /// stay where they are, changed in place.
    /// </summary>
    private void RenderTop()
    {
        var line = _line ??= Actions();
        foreach (var child in _top.Children.Where(x => !ReferenceEquals(x, line) && !ReferenceEquals(x, _progressLine) && !ReferenceEquals(x, _animeLine) && !ReferenceEquals(x, _summaryBox)).ToList()) _top.Children.Remove(child);
        var at = 0;
        void Add(Control control) => _top.Children.Insert(at++, control);
        // No kicker above a series' logo (« SERIES · 2021 »): its facts below say the type and the year once, the year
        // first. A film's directors and year over its logo (« La une », 2026-12-10).
        if (Film && FilmKicker() is { } kicker) Add(kicker);
        Add(Title());
        if (Series) AddSeriesWords(Add);
        else
        {
            if (Film) AddFilmWords(Add); else AddEpisodeWords(Add);
            RenderOverview(Add);
        }
        if (line.Parent is null) _top.Children.Add(line);
        if (Film) line.Margin = new Thickness(0, 24, 0, 0);
        ShowActions(); ShowProgress();
        if (Series) ShowSeriesCopy();
        if (Film) _top.Margin = FilmTopMargin();
        PlaceAnimeLine();
        SizeHero(); LaySummary();
        if (_opening is { } opening) ShowWords(opening);
    }
    /// <summary>An episode's tagline and facts: year, length, rating, age, size, its file and when it ends.</summary>
    private void AddEpisodeWords(Action<Control> add)
    {
        if (_item.Taglines?.Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) is { } tagline)
            add(new TextBlock { Text = tagline, FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(1, 12, 0, 0) });
        var meta = new List<string>();
        meta.AddRange(TitleDates.Years(_item));
        if (_item.DurationLabel.Length > 0) meta.Add(_item.DurationLabel);
        if (_item.CommunityRating is { } rating and > 0) meta.Add("★ " + Number(rating, "0.0"));
        if (!string.IsNullOrWhiteSpace(_item.OfficialRating)) meta.Add(_item.OfficialRating!);
        if (TitleStorage.Text(_size) is { } size) meta.Add(size);
        // The picture of its file and when it ends.
        if (MediaQuality.Label(_item) is { } file) meta.Add(file);
        if (MediaQuality.EndsAt(_item, DateTime.Now, Resumes(_item)) is { } end) meta.Add(end);
        add(new TextBlock { Text = string.Join("  ·  ", meta), FontSize = 14, Foreground = Ui.TextSecondary, Margin = new Thickness(1, 16, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
    }
    /// <summary>
    /// The summary on three lines over the picture, « Lire la suite » for the rest; a film's in its right column (four
    /// lines), or under its facts on two lines when the window is too narrow for the column.
    /// </summary>
    private void RenderOverview(Action<Control> add)
    {
        // « Aucun résumé » only once its details said so: a bare item has none yet (M5); its line kept, unseen, meanwhile.
        var none = string.IsNullOrWhiteSpace(_item.Overview);
        var summary = OverviewText.Plain(none ? L("Aucun résumé disponible pour ce titre.", "No summary available for this title.") : _item.Overview);
        _summaryText = summary; RenderAside(summary, none);
        if (Film && _column) { _measureOverview = null; return; }
        var lines = Film ? 2 : OverviewLines;
        var overview = new ClampedText { Text = summary, FontSize = 16, LineHeight = 26, Foreground = none && !_detailsRead ? Brushes.Transparent : Ui.TextSecondary, TextWrapping = TextWrapping.Wrap, MaxWidth = 660, HorizontalAlignment = HorizontalAlignment.Left, MaxLines = lines, TextTrimming = TextTrimming.WordEllipsis, Margin = new Thickness(1, 16, 0, 0) };
        add(overview); OpensSummary(overview);
        // « Lire la suite » only when the three lines cut it, measured at the width it has (as the iPhone's ClampedText):
        // a short summary in two paragraphs was cut without one, a long one that fit got one that changed nothing.
        var more = MoreButton(new Thickness(1, 4, 0, 0));
        void Measure()
        {
            if (overview.Parent is not Control host || host.Bounds.Width < 1) return;
            var width = Math.Max(1, Math.Min(overview.MaxWidth, host.Bounds.Width - overview.Margin.Left - overview.Margin.Right));
            var whole = new TextBlock { Text = overview.Text, TextWrapping = overview.TextWrapping, FontFamily = overview.FontFamily, FontSize = overview.FontSize, FontWeight = overview.FontWeight, FontStyle = overview.FontStyle, LineHeight = overview.LineHeight };
            var clamped = new TextBlock { Text = overview.Text, TextWrapping = overview.TextWrapping, FontFamily = overview.FontFamily, FontSize = overview.FontSize, FontWeight = overview.FontWeight, FontStyle = overview.FontStyle, LineHeight = overview.LineHeight, MaxLines = lines };
            whole.Measure(new Size(width, double.PositiveInfinity)); clamped.Measure(new Size(width, double.PositiveInfinity));
            more.IsVisible = whole.DesiredSize.Height > clamped.DesiredSize.Height + 1; MarkSummary(overview);
        }
        add(more);
        // Measured once laid out, then each time the page gets wider or narrower (_top's SizeChanged).
        _measureOverview = Measure;
        Avalonia.Threading.Dispatcher.UIThread.Post(Measure, Avalonia.Threading.DispatcherPriority.Loaded);
    }
    /// <summary>
    /// How far the film was watched, under its buttons, 300 wide, as on Windows; on a settled page, a line
    /// that goes fades out and keeps its room.
    /// </summary>
    private void ShowProgress()
    {
        if (_item.Type != "Series" && Resumes(_item))
        {
            if (_progressLine is null)
            {
                _progressLine = new ProgressLine { Track = Ui.ProgressTrackPage, Height = 5, Width = Film ? 300 : double.NaN, HorizontalAlignment = Film ? HorizontalAlignment.Left : HorizontalAlignment.Stretch, Margin = new Thickness(2, 18, 0, 0), Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Normal) }] };
                _top.Children.Add(_progressLine);
            }
            _progressLine.Value = _item.Progress; _progressLine.IsVisible = true; _progressLine.Opacity = 1; _progressLine.InvalidateVisual();
            return;
        }
        if (_progressLine is not { IsVisible: true } line) return;
        if (_settled) line.Opacity = 0; else line.IsVisible = false;
    }

    /// <summary>
    /// Lecture, then « Depuis le début », « Regarder ensemble », Favori, Vu, « Garder sur ce Mac », « Bande-annonce » (both in
    /// the « ⋮ » of a series, with « Suivre… ») and « ⋮ », in Windows' order, made once for the page: Lecture and « Regarder ensemble » with their words, the others the
    /// same rounded squares on or off, their words in their tooltip (<see cref="ShowActions"/> sets what each shows).
    /// </summary>
    private ActionLine Actions()
    {
        var line = new ActionLine { Margin = new Thickness(0, 22, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        _play = new Button { Classes = { "primary" }, VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, CornerRadius = ActionLine.Corners };
        _play.Click += (_, _) =>
        {
            _settled = false;
            if (Unseen) _ = PlayUnseenAsync();
            else if (_item.Type == "Series" && SeriesTarget is { } episode) _ = Shell.PlayAsync(episode); else _ = Shell.PlayAsync(_item);
        };
        _play.PointerEntered += (_, _) => ShowPlayTip(); _play.GotFocus += (_, _) => ShowPlayTip();
        line.Children.Add(_play);
        _restart = LineButton("refresh", L("Depuis le début", "From the beginning"), () => { _settled = false; if (_restartFrom is { } from) _ = Shell.PlayAsync(from, fromStart: true); });
        ToolTip.SetTip(_restart, L("Depuis le début", "From the beginning"));
        line.Children.Add(_restart);
        Button? together = null;
        together = _together = LineButton("users", L("Regarder ensemble", "Watch together"), () => _ = TogetherMenuAsync(together!));
        ActionLine.SetKeep(together, true); ActionLine.SetShrink(together, 5);
        line.Children.Add(together);
        _favorite = StateButton("favorite", () => _ = FlipFavoriteAsync()); line.Children.Add(_favorite);
        _watched = StateButton("watched", () => _ = FlipWatchedAsync()); line.Children.Add(_watched);
        _offlineButton = StateButton("offline", OfflineClicked); line.Children.Add(_offlineButton);
        // « Bande-annonce »: kept on the server, it plays in Mira; on the web, it opens in the browser, its tooltip saying so before the click.
        _trailer = Ui.IconButton("trailer", Trailers.Label, () => _ = TrailerAsync(), "state", 18, Trailers.Label);
        _trailer.VerticalAlignment = VerticalAlignment.Center; _trailer.IsVisible = false;
        line.Children.Add(_trailer);
        // « ⋮ » as on Windows: what an administrator rarely needs stays out of the row of buttons.
        Button? fix = null;
        fix = _fix = Ui.IconButton("more", L("Identifier le titre, actualiser ses informations", "Identify the title, refresh its details"), () => FixMenu(fix!), "state", 18, L("Plus d’actions sur ce titre", "More actions for this title"));
        fix.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(fix);
        return line;
    }
    /// <summary>What each button of the line shows now, changed where it is.</summary>
    private void ShowActions()
    {
        var inGroup = Shell.Group.Active;
        var play = _play!;
        // On a settled page, Lecture keeps at least the width it has on screen, whatever its new words.
        var floor = _settled ? Math.Max(play.MinWidth, play.Bounds.Width) : 0;
        MediaItem? restart = null;
        if (_item.Type == "Series")
        {
            // « Reprendre · S01 E07 · 12 min restantes »: the button says which episode it opens.
            var target = SeriesTarget;
            // An episode without a number (an OVA): « Regarder » alone, its name in the bubble.
            var code = target?.EpisodeCode ?? "";
            var resume = target is not null && Resumes(target); var verb = resume ? L("Reprendre", "Resume") : L("Regarder", "Watch");
            var label = Unseen ? UnseenPlayLabel : target is null ? verb : GroupPlayLabel(target, code) ?? (code.Length > 0 ? $"{verb} · {code}" : verb);
            var detail = resume && !inGroup ? MediaQuality.Left(target) : null;
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            if (detail is not null) text.Inlines!.Add(new Avalonia.Controls.Documents.Run("  ·  " + detail) { FontWeight = FontWeight.Normal, FontSize = 12 });
            // Never narrower than « Reprendre · S01 E01 », held by an invisible copy: new words after a click move nothing beside it.
            var room = new TextBlock { Text = L("Reprendre · S01 E01", "Resume · S01 E01"), Opacity = 0, VerticalAlignment = VerticalAlignment.Center };
            play.Content = Ui.Row(9, new Icon("play", 18) { VerticalAlignment = VerticalAlignment.Center }, new Grid { Children = { room, text } });
            play.Height = ActionLine.Round; play.Padding = new Thickness(25, 0); play.MinWidth = floor;
            Avalonia.Automation.AutomationProperties.SetName(play, detail is null ? label : $"{label}, {detail}"); ShowPlayTip();
            if (resume) restart = target;
            play.IsEnabled = !Unseen || Shell.CanPlayDownloads && ArrivingShows.First(_coming) is not null;
        }
        else
        {
            // A film's page leads with its Lecture: large, what it plays, then the time left (or its length) under it.
            var resume = Resumes(_item);
            var label = GroupPlayLabel(_item, "") ?? (resume ? L("Reprendre", "Resume") : _item.UserData.Played ? L("Revoir", "Watch again") : L("Regarder", "Watch"));
            // A film: when it would end rather than its length again (it is in the facts); begun, its time left.
            var detail = resume && !inGroup ? MediaQuality.Left(_item) : !resume && Film ? FilmEnds() : _item.DurationLabel is { Length: > 0 } length ? length : null;
            var text = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = label, FontSize = 18, FontWeight = FontWeight.Bold });
            if (detail is not null) text.Children.Add(new TextBlock { Text = detail, FontSize = 12, FontWeight = FontWeight.SemiBold, Opacity = .72, Margin = new Thickness(0, 1, 0, 0) });
            var content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal };
            content.Children.Add(new Icon("play", 24) { VerticalAlignment = VerticalAlignment.Center }); content.Children.Add(text);
            play.Content = content; play.Padding = new Thickness(32, 15, 36, 15); play.MinWidth = Math.Max(250, floor);
            Avalonia.Automation.AutomationProperties.SetName(play, detail is null ? label : $"{label}, {detail}");
            if (resume) restart = _item;
        }
        // « Depuis le début » beside Lecture when it picks up; on a settled page, it stays where it is.
        var restartButton = _restart!;
        restartButton.IsVisible = restart is not null || _settled && restartButton.IsVisible;
        _restartFrom = restart ?? (restartButton.IsVisible ? _restartFrom : null);
        Avalonia.Automation.AutomationProperties.SetName(restartButton, L("Depuis le début", "From the beginning"));
        // « Regarder ensemble » keeps its words beside Lecture; in a group, its count and a live dot.
        var group = inGroup ? Shell.Group.Group : null;
        var togetherLabel = group is null ? L("Regarder ensemble", "Watch together") : L("En groupe · ", "In a group · ") + Together.People(Math.Max(1, group.Participants.Count));
        var together = _together!;
        if (_togetherShown != togetherLabel + (group is null ? "" : "·")) { together.Content = Words("users", togetherLabel, group is not null); _togetherShown = togetherLabel + (group is null ? "" : "·"); }
        var togetherTip = group is null
            ? L("Regarder ce titre au même moment que d’autres comptes de ce Jellyfin, chacun chez soi", "Watch this title at the same moment as other accounts on this Jellyfin, each at home")
            : L($"En groupe · {Together.GroupText(group)}. Clique pour inviter ou quitter le groupe", $"In a group · {Together.GroupText(group)}. Click to invite or leave the group");
        ToolTip.SetTip(together, togetherTip);
        Avalonia.Automation.AutomationProperties.SetName(together, group is null ? togetherLabel : togetherTip);
        Avalonia.Automation.AutomationProperties.SetHelpText(together, group is null ? togetherTip : null);
        ShowFavorite(_favoriteWant ?? _item.UserData.IsFavorite); ShowWatched(_watchedWant ?? _item.UserData.Played);
        // Nothing to mark of a series the library doesn't have yet, nor to watch in a group.
        _favorite!.IsVisible = _watched!.IsVisible = together.IsVisible = !Unseen;
        ShowOffline();
        var trailer = _trailer!;
        trailer.IsVisible = !Series && Trailers.Source(_item) != TrailerSource.None;
        if (trailer.IsVisible) { ToolTip.SetTip(trailer, Trailers.Tip(_item)); Avalonia.Automation.AutomationProperties.SetName(trailer, Trailers.Tip(_item)); }
        ShowMore();
    }
    /// <summary>« ⋮ » once it holds something: the last of its row, it moves nothing when it comes late.</summary>
    private void ShowMore()
    {
        if (_fix is not { } more) return;
        if (Unseen) { more.IsVisible = true; ToolTip.SetTip(more, L("Plus d’actions", "More")); return; }
        more.IsVisible = _admin && _item.Type is "Movie" or "Series" || OffersBetter || Shell.DiscordHideable(_item) || HasSeriesActions;
        if (Series) ToolTip.SetTip(more, L("Suivre la série, garder une saison sur ce Mac, sa bande-annonce", "Follow the show, keep a season on this Mac, its trailer"));
    }
    /// <summary>What following does, or how it goes for a series followed.</summary>
    private string FollowTip() => _follow is null
        ? L("Suivre les nouveaux épisodes : le PC serveur les cherche et les télécharge tout seul, avec TorLink", "Follow new episodes: the server PC looks for them and downloads them on its own, with TorLink")
        : string.Join(" · ", new[] { L("Suivie", "Following"), RemoteLines.FollowNote(_follow.Note), RemoteLines.Follow(_follow, DateTimeOffset.UtcNow) }.Where(x => x.Length > 0));
    /// <summary>For the self-check: Lecture.</summary>
    public Button? PlayButton => _play;
    /// <summary>For the self-check: the buttons beside Lecture, whether each shows its words, and whether a state button is on.</summary>
    public IEnumerable<(string Name, bool Words, bool On)> ActionButtons() => (_line?.Children.OfType<Button>().Skip(1) ?? [])
        .Where(x => x.IsVisible).Select(x => (Avalonia.Automation.AutomationProperties.GetName(x) ?? "", ActionLine.ShowsWords(x), x.Content is StateIcon { On: true }));
    /// <summary>For the self-check: where Lecture, each button and the words over the picture are, in the page.</summary>
    public IReadOnlyDictionary<string, Rect> TopPlaces()
    {
        var places = new Dictionary<string, Rect>();
        var index = 0;
        foreach (var control in _top.Children.Where(x => x.IsVisible && !ReferenceEquals(x, _line) && !ReferenceEquals(x, _progressLine)))
            if (control.TranslatePoint(new Point(), this) is { } at) places[$"{control.GetType().Name} {++index}"] = new Rect(at, control.Bounds.Size);
        foreach (var button in _line?.Children.OfType<Button>().Where(x => x.IsVisible) ?? [])
            if (button.TranslatePoint(new Point(), this) is { } at) places[Avalonia.Automation.AutomationProperties.GetName(button) is { Length: > 0 } name && !ReferenceEquals(button, _play) ? button.Content is StateIcon icon ? icon.Kind : name : "Lecture"] = new Rect(at, button.Bounds.Size);
        return places;
    }
    /// <summary>For the self-check: a click on Favori or Vu, as the pointer makes it.</summary>
    public void ClickForCheck(string kind) => (kind == "favorite" ? _favorite : _watched)?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    /// <summary>For the self-check: the picture's height, and the cast shown under it.</summary>
    public double HeroHeight => _header.Bounds.Height;
    public int CastShown => _castCount;
    public void ShowCastForCheck() => _cast?.BringIntoView();
    /// <summary>For the self-check: a season of the list shown, and the end of its episodes brought into view.</summary>
    public bool ShowSeasonForCheck(string label)
    {
        if (_seasons.Items.OfType<ComboBoxItem>().FirstOrDefault(x => x.Content as string == label) is not { } item) return false;
        _seasons.SelectedItem = item;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => (_tileGrid?.Children.OfType<Control>().LastOrDefault() ?? _episodes.Children.OfType<Control>().LastOrDefault())?.BringIntoView(), Avalonia.Threading.DispatcherPriority.Background);
        return true;
    }

    // —— « Garder sur ce Mac », as Windows' « Garder sur ce PC » ——
    private Button? _offlineButton;
    /// <summary>What the button acts on: the film, or every episode of the season shown (not only a slice of a long one).</summary>
    private List<MediaItem> OfflineTargets()
    {
        if (_item.Type == "Series")
        {
            var season = ((_seasons.SelectedItem as ComboBoxItem)?.Tag as EpisodePage)?.Season ?? 1;
            return _allEpisodes.Where(x => (x.ParentIndexNumber ?? 1) == season && MainWindow.CanKeep(x)).ToList();
        }
        return MainWindow.CanKeep(_item) ? [_item] : [];
    }
    private int SeasonShown() => ((_seasons.SelectedItem as ComboBoxItem)?.Tag as EpisodePage)?.Season ?? 1;
    /// <summary>A film's or an episode's button: keep it, how far it is, or remove it; a series' is in its « ⋮ » (<see cref="AddSeriesActions"/>).</summary>
    private void ShowOffline()
    {
        if (_offlineButton is not { } button) return;
        var state = Series ? null : OfflineState();
        button.IsVisible = state is not null;
        if (state is { } kept) ShowState(button, "offline", kept.On, kept.Name, kept.Tip, kept.Progress);
        else if (Series) ShowMore();
    }
    /// <summary>What the page may keep on this Mac and how far it is: off, an arrow in a circle; coming, a ring (its words in the tooltip); kept, a solid disc. Null for nothing to keep.</summary>
    private (string Name, string Tip, bool On, double? Progress)? OfflineState()
    {
        var targets = OfflineTargets(); if (targets.Count == 0 || Shell.Session is null) return null;
        var copies = targets.Select(x => Shell.CopyOf(x.Id)).OfType<OfflineCopy>().ToList(); var season = SeasonShown();
        var complete = copies.Count(x => x.Complete); var size = OfflineCopies.SizeText(copies.Sum(x => x.TotalSize));
        if (copies.Count == 0)
        {
            if (!Series) { var keep = L("Garder ce film sur ce Mac, pour le regarder sans connexion", "Keep this movie on this Mac, to watch it offline"); return (keep, keep, false, null); }
            var episodes = Lang.Count(targets.Count, "épisode", "épisodes", "episode", "episodes");
            return (season == 0 ? L("Garder les épisodes spéciaux sur ce Mac", "Keep the specials on this Mac") : L($"Garder la saison {season} sur ce Mac", $"Keep season {season} on this Mac"), L($"{episodes}, à regarder sans connexion", $"{episodes}, to watch offline"), false, null);
        }
        if (complete == targets.Count)
            return (Series ? L($"Sur ce Mac · {size}", $"On this Mac · {size}") : L("Sur ce Mac", "On this Mac"),
                Series ? L("Pour la retirer de ce Mac", "To remove it from this Mac") : L($"Sur ce Mac · {size}. Clique pour le retirer", $"On this Mac · {size}. Click to remove it"), true, null);
        var running = copies.FirstOrDefault(x => !x.Complete && Shell.CopyState(x.Item.Id) is { } state && state.Any(char.IsDigit));
        var label = Series ? $"{complete}/{targets.Count}" + (running is null ? "" : " · " + Shell.CopyState(running.Item.Id)) : Shell.CopyState(_item.Id) ?? "";
        return (L($"Arrive sur ce Mac · {label}", $"Coming to this Mac · {label}"), Series ? L("Pour l’arrêter", "To stop it") : L($"Arrive sur ce Mac · {label}. Clique pour l’arrêter", $"Coming to this Mac · {label}. Click to stop it"),
            false, targets.Sum(x => Shell.CopyDone(x.Id)) / targets.Count);
    }
    private void OfflineClicked()
    {
        if ((Series ? _fix : _offlineButton) is not { } button) return;
        var targets = OfflineTargets(); if (targets.Count == 0) return;
        var copies = targets.Select(x => Shell.CopyOf(x.Id)).OfType<OfflineCopy>().ToList();
        if (copies.Count == 0) { _ = Shell.KeepOfflineAsync(targets); return; }
        var menu = new ContextMenu();
        void Add(string label, string icon, Action action) => menu.Items.Add(Ui.Entry(label, icon, action));
        var missing = targets.Count - copies.Count;
        if (missing > 0) Add(L($"Garder {(missing == 1 ? "l’épisode qui manque" : $"les {missing} épisodes qui manquent")}", $"Keep {(missing == 1 ? "the missing episode" : $"the {missing} missing episodes")}"), "download", () => _ = Shell.KeepOfflineAsync(targets));
        var paused = copies.Where(x => Shell.CopyPaused(x.Item.Id)).ToList();
        if (paused.Count > 0) Add(L("Reprendre", "Resume"), "download", () => Shell.ResumeOffline(paused));
        var whole = _item.Type == "Series" ? L("la saison", "the season") : L("le film", "the movie");
        Add(copies.All(x => x.Complete) ? L($"Retirer {whole} de ce Mac · {OfflineCopies.SizeText(copies.Sum(x => x.TotalSize))}", $"Remove {whole} from this Mac · {OfflineCopies.SizeText(copies.Sum(x => x.TotalSize))}") : L("Arrêter et retirer de ce Mac", "Stop and remove from this Mac"), "close", () => _ = Shell.ForgetOfflineAsync(copies));
        Ui.OpenUnder(menu, button);
    }

    /// <summary>
    /// « Bande-annonce » (<see cref="Trailers"/>): the trailer kept on the server in Mira's player, from Jellyfin alone;
    /// one on the web in the browser, never in Mira.
    /// </summary>
    private async Task TrailerAsync()
    {
        var item = _item;
        switch (Trailers.Source(item))
        {
            case TrailerSource.Jellyfin:
                if (Shell.Session is not { } session) return;
                try
                {
                    var trailers = await session.Client.LocalTrailersAsync(item.Id, session.Lifetime);
                    if (trailers.FirstOrDefault() is { } trailer) await Shell.PlayAsync(trailer);
                    else Shell.Notice(L("Jellyfin ne trouve plus la bande-annonce de ce titre.", "Jellyfin can no longer find this title’s trailer."));
                }
                catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
                break;
            case TrailerSource.Web when Trailers.WebLink(item) is { } link:
                Updates.Open(link);
                break;
        }
    }

    /// <summary>« Nouveaux épisodes »: for an administrator or « Can download », when the extension follows series.</summary>
    private async Task LoadFollowAsync(Session session)
    {
        try
        {
            if (await session.Client.CanDownloadAsync(session.Lifetime) != true) return;
            var follows = await session.Client.TorLinkFollowsAsync(session.Lifetime);
            if (!ReferenceEquals(session, Shell.Session)) return;
            _follow = follows.FirstOrDefault(x => string.Equals(x.SeriesId, _item.Id, StringComparison.OrdinalIgnoreCase));
            _followKnown = true;
            RenderTop();
        }
        // An extension without it, or a hiccup: the page is complete without the button.
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }

    /// <summary>
    /// As on Windows: following downloads on its own from then on, so it is asked first, saying what happens; once
    /// followed, « Chercher maintenant », the Downloads page, or « Ne plus suivre… », asked again.
    /// </summary>
    private async void FollowMenu(Button button)
    {
        if (Shell.Session is not { } session) return;
        // Said, for the page shows none of it: it is in its « ⋮ ».
        async Task Run(Func<Task> action, string? done)
        {
            try { await action(); if (done is not null) Shell.Notice(done); }
            catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); return; }
            await LoadFollowAsync(session);
        }
        var item = _item;
        if (_follow is not { } follow)
        {
            if (await Shell.ConfirmAsync(L($"Suivre « {item.Name} » ?", $"Follow “{item.Name}”?"),
                L("Le PC serveur cherchera ses nouveaux épisodes toutes les 6 h et les téléchargera avec TorLink. Chacun attend 10 min dans Téléchargements, le temps de l’annuler.",
                    "The server PC will look for its new episodes every 6 hours and download them with TorLink. Each one waits 10 min in Downloads, time to cancel it."),
                L("Suivre la série", "Follow the series"), L("Annuler", "Cancel")) && ReferenceEquals(session, Shell.Session) && _item.Id == item.Id)
                await Run(() => session.Client.TorLinkFollowAsync(item.Id, item.Name, null, session.Lifetime), L($"« {item.Name} » est suivie.", $"“{item.Name}” is followed."));
            return;
        }
        var menu = new ContextMenu();
        void Add(string label, string icon, Action action) => menu.Items.Add(Ui.Entry(label, icon, action));
        Add(L("Chercher maintenant", "Search now"), "refresh", () => _ = Run(() => session.Client.TorLinkCheckFollowAsync(follow.Id, session.Lifetime), L($"Le PC serveur cherche les nouveaux épisodes de « {follow.Name} ».", $"The server PC is looking for new episodes of “{follow.Name}”.")));
        Add(L("Voir dans Téléchargements", "See in Downloads"), "download", () => Shell.Go("downloads"));
        Add(L("Ne plus suivre…", "Stop following…"), "close", () => _ = UnfollowAsync());
        Ui.OpenUnder(menu, button);
        // Asked once more: the episodes already there stay.
        async Task UnfollowAsync()
        {
            if (!await Shell.ConfirmAsync(L($"Ne plus suivre « {item.Name} » ?", $"Stop following “{item.Name}”?"),
                L("Le PC serveur ne cherchera plus ses nouveaux épisodes. Ceux déjà dans ta bibliothèque restent.", "The server PC will stop looking for its new episodes. Those already in your library stay."),
                L("Ne plus suivre", "Stop following"), L("Continuer à suivre", "Keep following"))) return;
            await Run(() => session.Client.TorLinkUnfollowAsync(follow.Id, session.Lifetime), L($"« {item.Name} » n’est plus suivie.", $"“{item.Name}” is no longer followed."));
        }
    }
    /// <summary>An administrator of Jellyfin: « ⋮ » offers « Identifier… » and « Actualiser les métadonnées ».</summary>
    private bool _admin;
    private async Task CheckAdministratorAsync(Session session)
    {
        try { if (await session.Client.IsAdministratorAsync(session.Lifetime) != true) return; }
        catch (Exception ex) when (Errors.Expected(ex)) { return; }
        if (!ReferenceEquals(session, Shell.Session) || _admin) return;
        _admin = true; RenderTop();
    }
    /// <summary>
    /// « Chercher une meilleure version » of a film wherever Téléchargements is offered: the rail already asked Jellyfin
    /// (an administrator or « Can download », with the extension, <see cref="MainWindow.Offers"/>), as an episode's menu
    /// does. A second question of its own hid the entry from an account let download while the rail showed (2026-12-05).
    /// </summary>
    private bool OffersBetter => _item.Type == "Movie" && Shell.Offers("downloads");
    /// <summary>For the self-check.</summary>
    public bool OffersBetterVersion => OffersBetter;
    private void FixMenu(Button button) { if (TitleMenu() is { } menu) { _titleMenu = menu; Ui.OpenUnder(menu, button); } }
    private ContextMenu? _titleMenu;
    private ContextMenu? TitleMenu()
    {
        if (Shell.Session is not { } session) return null;
        var menu = new ContextMenu();
        if (Unseen) { menu.Items.Add(Shell.ShowInDownloads()); return menu; }
        if (HasSeriesActions) AddSeriesActions(menu);
        async Task IdentifyAsync()
        {
            var sheet = new IdentifySheet(session, _item);
            await sheet.ShowAsync(Shell);
            if (sheet.Said is { } said) Shell.Notice(said);
            // The picture and the logo it had stay until the new ones come, each in place (M10: black, then the name, then the logo).
            if (sheet.Applied && ReferenceEquals(session, Shell.Session) && Shell.Current == this) { _artStarted = false; _artChanged = true; _logoPending = false; _nameShown = false; await RefreshAsync(); }
        }
        async Task RefreshMetadataAsync()
        {
            try
            {
                await session.Client.RefreshMetadataAsync(_item.Id, session.Lifetime);
                Shell.Notice(L($"Jellyfin relit « {_item.Name} » : la fiche se met à jour dans un moment.", $"Jellyfin is reading “{_item.Name}” again: the page updates in a moment."));
                // Queued by Jellyfin: a film takes a few seconds, a series longer.
                await Task.Delay(TimeSpan.FromSeconds(8), session.Lifetime);
                if (ReferenceEquals(session, Shell.Session) && Shell.Current == this) await RefreshAsync();
            }
            catch (OperationCanceledException) when (session.Lifetime.IsCancellationRequested) { }
            catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
        }
        if (_admin && _item.Type is "Movie" or "Series")
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            menu.Items.Add(Ui.Entry(L("Identifier…", "Identify…"), "search", () => _ = IdentifyAsync()));
            menu.Items.Add(Ui.Entry(L("Actualiser les métadonnées", "Refresh metadata"), "refresh", () => _ = RefreshMetadataAsync()));
        }
        if (OffersBetter)
            menu.Items.Add(Ui.Entry(L("Chercher une meilleure version", "Find a better version"), "sparkle", () => Shell.FindBetter(_item)));
        // « Hide on Discord » (MainWindow.Discord.cs): a film or a series never on the card.
        if (Shell.DiscordHideable(_item))
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var item = _item; var hidden = Shell.HiddenOnDiscord(item);
            menu.Items.Add(Ui.Entry(hidden ? L("Montrer sur Discord", "Show on Discord") : L("Masquer sur Discord", "Hide on Discord"), hidden ? "eye" : "eye-off", () => Shell.HideOnDiscord(item, !hidden)));
        }
        return menu.Items.Count > 0 ? menu : null;
    }
    /// <summary>« Lancer pour le groupe », « Reprendre pour le groupe à 42 min », « Regarder avec le groupe » (Together.GroupPlayLabel); null outside a group.</summary>
    private string? GroupPlayLabel(MediaItem target, string code) =>
        Shell.Group.Active ? Together.GroupPlayLabel(code, PlaybackSession.StartAt(target, remember: Shell.Settings.RememberPosition), Shell.Group.Queue?.ItemId == target.Id) : null;
    /// <summary>The group changed, or the rail's Téléchargements: the buttons say so.</summary>
    public void ShowTogether() => RenderTop();
    /// <summary>« Regarder ensemble »: the group this Mac is in and « Quitter », or the groups to join and « Créer un groupe ».</summary>
    private Task CreateGroupAsync() => Shell.Group.EnterAsync((client, ct) => client.SyncNewAsync(Together.GroupName(client.Connection.UserName), ct), invite: true, made: true);
    private static readonly TimeSpan TogetherWait = TimeSpan.FromSeconds(5);
    private async Task TogetherMenuAsync(Button button)
    {
        if (Shell.Session is not { } session) return;
        var watch = Shell.Group;
        var menu = new ContextMenu();
        void Add(string label, string icon, Action? action) => menu.Items.Add(Ui.Entry(label, icon, action));
        if (watch.Active && watch.Group is { } group)
        {
            Add(Together.GroupText(group) + (group.Participants.Count > 0 ? L(" : ", ": ") + string.Join(", ", group.Participants) : ""), "users", null);
            Add(L("Inviter quelqu’un…", "Invite someone…"), "link", () => _ = watch.InviteAsync());
            Add(L("Quitter le groupe", "Leave the group"), "close", () => _ = watch.LeaveAsync());
        }
        else
        {
            List<Together.Group> groups;
            // A few seconds at most: with Jellyfin silent (away from home, Tailscale off) the click said nothing until the
            // request ran out of time, and the menu then opened over whatever app was in front by then.
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(session.Lifetime);
            wait.CancelAfter(TogetherWait);
            try { groups = await session.Client.SyncGroupsAsync(wait.Token); }
            catch (UnauthorizedAccessException) { Shell.Notice(WatchGroup.NoSyncPlay); return; }
            catch (Exception ex) when (Errors.Expected(ex)) { if (!session.Lifetime.IsCancellationRequested) Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); return; }
            if (!ReferenceEquals(session, Shell.Session) || Shell.Current != this || !Shell.IsActive) return;
            // Nothing to join: still the menu, with its one line, as on Windows: a click never makes a group the others see by itself.
            foreach (var g in groups)
                Add(L($"Rejoindre « {g.GroupName} »", $"Join “{g.GroupName}”") + $" · {Together.People(Math.Max(1, g.Participants.Count))}", "users", () => _ = watch.EnterAsync((client, ct) => client.SyncJoinAsync(g.GroupId, ct)));
            if (groups.Count > 0) menu.Items.Add(new Separator());
            Add(L("Créer un groupe et inviter…", "Create a group and invite…"), "plus", () => _ = CreateGroupAsync());
        }
        Ui.OpenUnder(menu, button);
    }

    /// <summary>The cast's row after the episodes and the facts, null without a cast.</summary>
    private CardRow? _cast;
    private int _castCount;
    /// <summary>The episodes' section, made once with the page; the facts; and what the facts and the cast were drawn from.</summary>
    private Control? _episodeBlock, _facts;
    private string? _factsShown, _castShown;
    /// <summary>
    /// A series' episodes first, right under its buttons; then the facts, two by two, and the cast in one row of smaller
    /// photos, as on Windows (under the buttons, the cast stood in the way of the episodes). Each drawn again only when what
    /// it shows changed (2026-12-06: a page read again, back on a title, Favori, the player closed, every 45 s, made all
    /// three again, the cast's photos and the season's tiles included), and kept in its place. The rows after them (saga,
    /// studio, bonus, similar) stay as they were until LoadSimilarAsync brings others: taken away meanwhile, the page lost
    /// its height and its scroll went up with it (M1, M2).
    /// </summary>
    private void RenderBody(Session session)
    {
        var parts = new List<Control>();
        if (_item.Type == "Series")
        {
            if (_episodeBlock is null) _episodeBlock = EpisodeSection();
            else if (EpisodesSignature() != _episodesDrawn) { FillSeasons(); RenderEpisodes(); }
            parts.Add(_episodeBlock);
        }
        var facts = string.Join('\n', _item.Type, string.Join('|', _item.Genres), string.Join('|', _item.DirectorPeople.Select(x => x.Id + ":" + x.Name)), string.Join('|', _item.Studios.Select(x => x.Id + ":" + x.Name)));
        if (facts != _factsShown) { _factsShown = facts; _facts = Facts(); }
        var cast = string.Join('\n', _item.CastPeople.Select(x => $"{x.Id}|{x.Name}|{x.Role}|{x.PrimaryImageTag}"));
        if (cast != _castShown) { _castShown = cast; _cast = Cast(session); }
        // A film's cast first, its title showing under the picture (« La une »); a series' facts, then its cast.
        if (Film && _cast is not null) parts.Add(_cast);
        if (_facts is not null) parts.Add(_facts);
        if (!Film && _cast is not null) parts.Add(_cast);
        foreach (var gone in _body.Children.Where(x => !_rows.Contains(x) && !parts.Contains(x)).ToList()) _body.Children.Remove(gone);
        // Moved only when out of place: a control taken out and put back is styled again by Avalonia, as a new one is made.
        for (var i = 0; i < parts.Count; i++)
            if (_body.Children.IndexOf(parts[i]) != i) { _body.Children.Remove(parts[i]); _body.Children.Insert(i, parts[i]); }
    }
    /// <summary>Genres, direction and studios, each one leading to its titles; null when the title names none.</summary>
    private Control? Facts()
    {
        var left = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 40, 0) };
        var right = new StackPanel { Spacing = 10 }; Grid.SetColumn(right, 1);
        // Each genre: Films or Séries (as the title is) filtered on it, as in Mira web.
        if (_item.Genres.Length > 0) left.Children.Add(Fact("GENRES", Links(_item.Genres.Select<string, (string, string, Action?)>(genre => (genre,
            L($"Les {(_item.Type == "Series" ? "séries" : "films")} « {genre} » de ta bibliothèque", $"The {genre} {(_item.Type == "Series" ? "shows" : "movies")} of your library"),
            () => Shell.OpenGenre(genre, _item.Type))))));
        if (_item.DirectorPeople.Length > 0) left.Children.Add(Fact(L("RÉALISATION", "DIRECTED BY"), People(_item.DirectorPeople, director: true)));
        var studios = _item.Studios.Where(x => x.Name.Trim().Length > 0).Take(3).ToList();
        if (studios.Count > 0) right.Children.Add(Fact("STUDIO", Links(studios.Select(studio => (studio.Name, L($"Les titres de {studio.Name} dans ta bibliothèque", $"Titles from {studio.Name} in your library"),
            studio.Id is { Length: > 0 } ? () => Shell.OpenStudio(studio) : (Action?)null)))));
        // A series' seasons, picture and size, which stood among its facts on the first screen.
        if (Series) { (_copyText.Parent as Panel)?.Children.Remove(_copyText); right.Children.Add(_copyRow = Fact(SeriesFront.CopyLabel, _copyText)); ShowSeriesCopy(); }
        if (left.Children.Count + right.Children.Count == 0) return null;
        var facts = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        facts.Children.Add(left); facts.Children.Add(right);
        return facts;
    }
    /// <summary>The cast with their photos, each one leading to their titles; null without a cast.</summary>
    private CardRow? Cast(Session session)
    {
        _castCount = 0;
        if (_item.CastPeople.Length == 0) return null;
        var cards = new List<Control>();
        foreach (var person in _item.CastPeople)
        {
            var photo = person.PrimaryImageTag is { } tag ? new Dictionary<string, string> { ["Primary"] = tag } : [];
            var known = person.Id is { Length: > 0 };
            var card = Cards.Person(new MediaItem { Id = person.Id ?? "", Name = person.Name, Type = "Person", ImageTags = photo }, known ? session.Images : null, _ => Shell.OpenPerson(person, false), person.Role, 72);
            if (known) ToolTip.SetTip(card, L($"Les titres avec {person.Name} dans ta bibliothèque", $"Titles with {person.Name} in your library"));
            else { card.IsHitTestVisible = false; card.Focusable = false; }
            cards.Add(card);
        }
        _castCount = cards.Count;
        return new CardRow(L("Distribution", "Cast"), cards, sidePadding: 0, people: true);
    }
    /// <summary>The rows under the cast (saga, studio, bonus, similar), and what they showed, to keep them when nothing changed.</summary>
    private readonly List<Control> _rows = [];
    private string _rowsShown = "";
    /// <summary>« GENRES   Aventure · Animation »: a small label in its column, the names beside it.</summary>
    private static Control Fact(string title, Control content)
    {
        var row = new DockPanel();
        var label = new TextBlock { Text = title, Width = 110, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Ui.Faint, Margin = new Thickness(0, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(label, Dock.Left);
        row.Children.Add(label); row.Children.Add(content);
        return row;
    }
    /// <summary>Names as links to their titles in the library; plain text for a person Jellyfin gave no id.</summary>
    private Control People(IEnumerable<PersonInfo> people, bool director) => Links(people.Select(person => (person.Name,
        director ? L($"Les titres réalisés par {person.Name}", $"Titles directed by {person.Name}") : L($"Les titres avec {person.Name}", $"Titles with {person.Name}"),
        person.Id is { Length: > 0 } ? () => Shell.OpenPerson(person, director) : (Action?)null)));
    /// <summary>Names as links (a person's, a studio's, a genre's titles), separated by « · » as on Windows; plain text when there is nothing to open.</summary>
    private static Control Links(IEnumerable<(string Name, string Tip, Action? Open)> links)
    {
        var panel = new WrapPanel { ItemSpacing = 4, LineSpacing = 6 };
        var list = links.ToList(); var names = new List<(Control Name, double Dot)>();
        // A name longer than its column ends with « … », the dot after it kept on its line: it went on under the next column.
        panel.SizeChanged += (_, e) => { if (e.WidthChanged) foreach (var (name, dot) in names) name.MaxWidth = Math.Max(1, e.NewSize.Width - dot); };
        for (var i = 0; i < list.Count; i++)
        {
            var (text, tip, open) = list[i]; var last = i == list.Count - 1;
            Control name;
            if (open is not null)
            {
                var link = new Button { Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis }, [Avalonia.Automation.AutomationProperties.NameProperty] = text, Classes = { "link" }, FontSize = 14, Foreground = Ui.TextSecondary };
                ToolTip.SetTip(link, tip);
                link.Click += (_, _) => open();
                name = link;
            }
            else name = new TextBlock { Text = text, FontSize = 14, Foreground = Ui.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis };
            names.Add((name, last ? 0 : 20));
            panel.Children.Add(last ? name : Ui.Row(0, name, new TextBlock { Text = "·", FontSize = 14, Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) }));
        }
        return panel;
    }

    private Control EpisodeSection()
    {
        FillSeasons();
        RenderEpisodes();
        // Kept from one refresh to the next (after the player, a title marked watched): each leaves the section it was in,
        // or adding it again throws and the page is left without its episodes, nothing to scroll.
        foreach (var kept in new Control[] { _seasonBar, _episodes }) (kept.Parent as Panel)?.Children.Remove(kept);
        // The room between the two: SeriesFront's (LaySeries).
        return Ui.Column(0, _seasonBar, _episodes);
    }
    /// <summary>
    /// The season list: the library's seasons (slices of a long one), then those it has none of (« Saison 1 · absente »);
    /// the page shown before a refresh, else the one of the episode found by a search, of the next episode, of an episode
    /// in progress, of the first unwatched.
    /// </summary>
    private void FillSeasons()
    {
        var previous = (_seasons.SelectedItem as ComboBoxItem)?.Tag as EpisodePage; var extras = ExtrasShown;
        var own = EpisodePages.From(_allEpisodes);
        // Before the episodes, no season: TheTVDB's alone would show pills over the episodes' shapes.
        // Those still downloading at their place too (DetailPage.Arriving.cs).
        ReadComing();
        IReadOnlyList<EpisodePage> pages = _episodesRead ? ArrivingShows.Pages(EpisodeShelf.Pages(own, _allEpisodes, ShelfVirtuals, EpisodeCalendar.Today(), Shell.Settings.ShowMissingEpisodes), _allEpisodes, ShelfVirtuals, _coming) : [];
        _filling = true;
        _seasons.Items.Clear();
        foreach (var page in pages) _seasons.Items.Add(new ComboBoxItem { Content = page.Label, Tag = page });
        if (_seriesExtras.Count > 0) _seasons.Items.Add(new ComboBoxItem { Content = SeriesExtras.Name, Tag = ExtrasPage });
        // Two pages or more: pills; one: the title « Episodes · 12 » in their place, once they are read. The list itself is
        // never shown: it only holds the choice. With bonus videos (SeriesExtras), pills for a single season too, « Extras » after it.
        FillPills(SeriesExtras.Pills(pages, _seriesExtras.Count) ? pages : [], _seriesExtras.Count > 0);
        _episodeHeading.IsVisible = !Strip.IsVisible && (_episodesRead || _episodesError is not null);
        // Among the pages shown, not `own`: with a season missing they are made again (EpisodeShelf.Pages), and a series
        // whose first season is missing opened on that one.
        var resume = (previous is null ? null : pages.FirstOrDefault(x => x.Season == previous.Season && x.Skip == previous.Skip && x.Absent == previous.Absent)
            // The season shown came into the library meanwhile: it stays.
            ?? (previous.Absent ? pages.FirstOrDefault(x => x.Season == previous.Season) : null))
            ?? EpisodePages.Holding(pages, _allEpisodes, _allEpisodes.FirstOrDefault(x => x.Id == _at?.Id))
            ?? EpisodePages.Holding(pages, _allEpisodes, SeriesTarget);
        var shown = extras && _seriesExtras.Count > 0 ? ExtrasPage : resume;
        _seasons.SelectedItem = _seasons.Items.OfType<ComboBoxItem>().FirstOrDefault(x => ReferenceEquals(x.Tag, shown)) ?? _seasons.Items.OfType<ComboBoxItem>().FirstOrDefault();
        _filling = false;
    }
    /// <summary>The episodes drawn again; while an episode's menu shows, once it closes (<see cref="Menus.WhenClosed"/>).</summary>
    private void RenderEpisodes() => Menus.WhenClosed(() =>
    {
        // The tiles are made again: the keyboard goes back on the same episode's, its ring as it was, the page where it is.
        var held = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Button;
        if (held?.Tag is not MediaItem on || !_episodes.IsVisualAncestorOf(held)) { DrawEpisodes(); return; }
        var ring = held.Classes.Contains(":focus-visible");
        DrawEpisodes();
        if (_episodes.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.Tag is MediaItem episode && episode.Id == on.Id) is not { } same) return;
        Scroll?.UpdateLayout();
        same.Focus(ring ? NavigationMethod.Directional : NavigationMethod.Unspecified);
    });
    private void DrawEpisodes()
    {
        _episodes.Children.Clear(); _tiles.Clear(); _tileGrid = null; _episodeMeta.Clear(); _comingTiles.Clear();
        _missingViews.RemoveAll(x => !x.Pill);
        if (Shell.Session is not { } session) return;
        _episodesDrawn = EpisodesSignature();
        if (!_episodesRead) { DrawEpisodesComing(); return; }
        // « MY LIST » says the season shown; the bonus are none.
        _ = ShowAnimeLineAsync(again: false);
        if (ExtrasShown) { ShowComingLine(); UpdatePills(ExtrasPage); DrawExtras(session); return; }
        var page = (_seasons.SelectedItem as ComboBoxItem)?.Tag as EpisodePage;
        UpdatePills(page);
        var today = EpisodeCalendar.Today(); var showMissing = Shell.Settings.ShowMissingEpisodes;
        var grid = TileGrid();
        if (page is { Absent: true } && ComingOnPage is null)
        {
            ShowComingLine();
            // A season the library has none of: a calm card for its aired episodes (their tiles on demand), then those coming.
            _episodeHeading.Text = EpisodeTiles.Heading(0, 0); HideSeasonTools();
            foreach (var line in EpisodeShelf.Lines([], ShelfVirtuals, page.Season, true, true, today, showMissing))
            {
                if (line.Kind != ShelfKind.Missing) { AddTiles(session, grid, line, today); continue; }
                var key = "season-" + line.First.Id;
                _episodes.Children.Add(AbsentSeasonCard(page.Season, line.Episodes, today, key));
                if (_shelfOpen.Contains(key)) foreach (var episode in line.Episodes) grid.Children.Add(HollowTile(episode, today));
            }
            if (grid.Children.Count > 0) _episodes.Children.Add(grid);
            LayoutTiles();
            return;
        }
        var episodes = page is null ? [] : EpisodePages.Episodes(_allEpisodes, page);
        // The title of a single season (the pills have the place otherwise), with its count.
        var (seen, total) = page is null ? (0, 0) : EpisodePages.SeasonCount(_allEpisodes, page.Season);
        _episodeHeading.Text = EpisodeTiles.Heading(seen, total);
        ShowSeasonMark(page); _ = ShowSeasonToolsAsync(page); ShowComingLine();
        if (episodes.Count == 0 && ComingOnPage is null) { _episodes.Children.Add(new TextBlock { Text = Unseen ? L("Ce téléchargement n’est plus en cours.", "This download is no longer under way.") : L("Aucun épisode disponible dans cette bibliothèque.", "No episodes available in this library."), Foreground = Ui.Muted }); return; }
        // A grid of stills (EpisodeTiles); those the library lacks at their place (TheTVDB's, EpisodeShelf), hollow.
        var last = page!.Skip + page.Take >= _allEpisodes.Count(x => EpisodePages.Season(x) == page.Season);
        foreach (var line in _coming.GetValueOrDefault(page.Season) is { } arriving ? ArrivingShows.Lines(arriving, episodes, ShelfVirtuals, page.Season, today, showMissing, page.Skip == 0, last, _allEpisodes)
            : EpisodeShelf.Lines(episodes, ShelfVirtuals, page.Season, page.Skip == 0, last, today, showMissing, _allEpisodes))
            AddTiles(session, grid, line, today);
        _episodes.Children.Add(grid);
        LayoutTiles();
    }
    /// <summary>
    /// Before Jellyfin gave the episodes, as on Windows: the shapes of two rows of tiles; refused or out of reach, why, and
    /// « Réessayer » (M4: nothing under the picture, nothing to do).
    /// </summary>
    private void DrawEpisodesComing()
    {
        // Its line stays empty until then: the seasons, or the title of a single one.
        _episodeHeading.Text = EpisodeTiles.Heading(0, 0); _episodeHeading.IsVisible = _episodesError is not null && !Strip.IsVisible; HideSeasonTools();
        if (_episodesError is not { } error)
        {
            var width = _episodes.Bounds.Width > 200 ? _episodes.Bounds.Width : Math.Max(600, Shell.Bounds.Width - 112 - MainWindow.RailWidth);
            var shapes = TileGrid(); _tileWidth = EpisodeTiles.Width(width);
            for (var i = 0; i < EpisodeTiles.Columns(width) * 2; i++) { var shape = new SkeletonCard(16 / 9d); shapes.Children.Add(Tile(shape, shape.Picture)); }
            _episodes.Children.Add(shapes);
            return;
        }
        _episodes.Children.Add(new TextBlock { Text = Errors.Friendly(error), Foreground = Ui.Danger, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        var retry = new Button { Content = L("Réessayer", "Try again"), Classes = { "quiet" }, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        retry.Click += (_, _) => _ = RetryEpisodesAsync();
        _episodes.Children.Add(retry);
    }
    private async Task RetryEpisodesAsync()
    {
        _episodesError = null; RenderEpisodes();
        try { await RefreshAsync(); }
        catch (Exception ex) when (Errors.Expected(ex)) { if (!Shell.Unreached(ex)) Shell.Say(ex); }
    }
    /// <summary>For the self-check: the page's scroll, and the cards of the rows under the cast (saga, studio, similar).</summary>
    public ScrollViewer Scroll { get; } = new();
    public IReadOnlyList<Button> RowCards => _rows.SelectMany(x => x.GetVisualDescendants()).OfType<Button>().Where(x => x.Classes.Contains("card")).ToList();
    public int RowsShown => _rows.Count(x => x.Parent == _body);
    /// <summary>For the self-check: « Réessayer » in place of the episodes Jellyfin refused.</summary>
    public bool EpisodesRetryShown => _episodes.Children.OfType<Button>().Any(x => x.Content as string == L("Réessayer", "Try again"));
    public void RetryEpisodesForCheck() => _ = RetryEpisodesAsync();
    private async Task LoadCalendarAsync(Session session)
    {
        List<MediaItem> found;
        try { found = (await session.VirtualEpisodesAsync()).Where(x => x.SeriesId == _item.Id).ToList(); }
        // Optional, as the similar titles: the episodes say it when Jellyfin is out of reach. Failed, those already drawn
        // stay (a page starts with none): never gone then back at the next refresh.
        catch (Exception ex) when (Errors.Expected(ex)) { return; }
        // The same as those drawn (kept a minute by the session, or unchanged on Jellyfin): the episodes stay as they are.
        if (VirtualsSaid(found) == VirtualsSaid(_virtuals)) return;
        _virtuals = found;
        FillSeasons(); RenderEpisodes(); WatchMissing();
    }
    private static readonly IBrush ShelfBorder = Ui.Brush("#2B2B2B");
    // The tiles' panel: as wide as the page plus one gap, each tile followed by its gap.
    private WrapPanel TileGrid() => _tileGrid = new WrapPanel { Margin = new Thickness(0, 0, -EpisodeTiles.Gap, 0) };
    private void AddTiles(Session session, WrapPanel grid, ShelfLine line, DateOnly today)
    {
        switch (line.Kind)
        {
            case ShelfKind.Episode: grid.Children.Add(EpisodeTile(session, line.First)); break;
            case ShelfKind.Arriving: grid.Children.Add(ArrivingEpisodeTile(line.First, line.First.ParentIndexNumber ?? 1, today)); break;
            case ShelfKind.Coming: grid.Children.Add(HollowTile(line.First, today)); break;
            default:
                grid.Children.Add(GapTile(line, today));
                if (_shelfOpen.Contains(line.First.Id)) foreach (var episode in line.Episodes) grid.Children.Add(HollowTile(episode, today));
                break;
        }
    }
    /// <summary>The tiles at the page's width: <see cref="EpisodeTiles.Columns"/> a row, pictures in 16:9.</summary>
    private void LayoutTiles()
    {
        var width = _episodes.Bounds.Width;
        if (width <= 0 || _tiles.Count == 0) return;
        _tileWidth = EpisodeTiles.Width(width);
        foreach (var (tile, picture) in _tiles) SizeTile(tile, picture);
    }
    private void SizeTile(Control tile, Control picture)
    {
        var width = _tileWidth > 0 ? _tileWidth : 300;
        tile.Width = width; picture.Width = width; picture.Height = Math.Round(width * 9 / 16);
    }
    private T Tile<T>(T tile, Control picture) where T : Control
    {
        tile.Margin = new Thickness(0, 0, EpisodeTiles.Gap, EpisodeTiles.RowGap); tile.VerticalAlignment = VerticalAlignment.Top;
        _tiles.Add((tile, picture)); SizeTile(tile, picture);
        return tile;
    }
    /// <summary>An episode's name in its tile: cut short, it slides to show its end under the pointer (its tile is the zone).</summary>
    private static SlidingText TileTitle(MediaItem episode, string name, IBrush? ink = null)
    {
        var title = new TextBlock { FontSize = 16, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1, Margin = new Thickness(0, 11, 0, 0) };
        if (ink is not null) title.Foreground = ink;
        if (EpisodeTiles.Number(episode) is { Length: > 0 } number) title.Inlines!.Add(new Avalonia.Controls.Documents.Run(number + "  ") { FontWeight = FontWeight.SemiBold, Foreground = Ui.Muted });
        title.Inlines!.Add(new Avalonia.Controls.Documents.Run(name));
        return SlidingText.Wrap(title);
    }
    // An episode the library lacks: no picture to play, its name and its day (the next to come out, or one of an opened run).
    private StackPanel HollowTile(MediaItem episode, DateOnly today)
    {
        var picture = new Squircle { CornerRadius = Ui.RadiusControl, Background = Ui.OnAccent, BorderBrush = ShelfBorder, BorderThickness = new Thickness(1), Child = new Icon("calendar", 26) { Foreground = Ui.Faint } };
        var (_, when) = EpisodeShelf.Entry(episode, today);
        var tile = new StackPanel { Background = Brushes.Transparent, [SlidingText.ZoneProperty] = true, Children = { picture, TileTitle(episode, EpisodeShelf.Name(episode), Ui.TextTertiary), new TextBlock { Text = when, FontSize = 13, Foreground = Ui.Muted, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 } } };
        Avalonia.Automation.AutomationProperties.SetName(tile, $"{EpisodeShelf.Code([episode])} {EpisodeShelf.Name(episode)}, {when}");
        return Tile(tile, picture);
    }
    // « É5 · Pas dans ta bibliothèque · Sorti le 8 nov. » or « É8–12 · À venir », the size of a picture; it opens its episodes.
    private Button GapTile(ShelfLine line, DateOnly today)
    {
        var key = line.First.Id; var open = _shelfOpen.Contains(key);
        var (first, second) = EpisodeTiles.GapLines(line, today);
        var copy = Ui.Column(0,
            new TextBlock { Text = EpisodeShelf.Heading(line.Episodes), FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Ui.TextTertiary, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 },
            new TextBlock { Text = first, FontSize = 13, Foreground = Ui.Muted, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 },
            new TextBlock { Text = second, FontSize = 13, Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 },
            Ui.Row(5, new TextBlock { Text = EpisodeShelf.Show(line.Episodes.Count, open), FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextSecondary, VerticalAlignment = VerticalAlignment.Center }, new Icon(open ? "up" : "down", 12) { Foreground = Ui.TextSecondary }));
        var show = (Control)copy.Children[^1];
        show.Margin = new Thickness(0, 10, 0, 0);
        // A single episode: its name is on the tile already, nothing to open.
        if (!EpisodeShelf.Opens(line.Episodes)) copy.Children.Remove(show);
        copy.VerticalAlignment = VerticalAlignment.Center; copy.Margin = new Thickness(20, 0);
        // « Télécharger É6–9 » (DetailPage.Missing): its part above « Voir », its progress bar along the tile's foot.
        var inside = new Grid { Children = { copy } };
        if (MissingTilePart(line) is var (part, bar)) { show.Margin = new Thickness(0, 8, 0, 0); if (copy.Children.Contains(show)) copy.Children.Insert(copy.Children.IndexOf(show), part); else copy.Children.Add(part); inside.Children.Add(bar); }
        var picture = new Squircle { CornerRadius = Ui.RadiusControl, BorderBrush = ShelfBorder, BorderThickness = new Thickness(1), ClipToBounds = true, Child = inside };
        var button = new Button { Content = picture, Classes = { "card" }, VerticalContentAlignment = VerticalAlignment.Top };
        var text = line.Kind == ShelfKind.Later ? EpisodeShelf.LaterText(line.Episodes, today) : EpisodeShelf.MissingText(line.Episodes, today);
        // A single episode: its name is said too, as it shows on the tile.
        if (!EpisodeShelf.Opens(line.Episodes) && line.First.Name.Length > 0) text += " · " + line.First.Name;
        Avalonia.Automation.AutomationProperties.SetName(button, text);
        if (EpisodeShelf.Opens(line.Episodes)) { Avalonia.Automation.AutomationProperties.SetHelpText(button, EpisodeShelf.Show(line.Episodes.Count, open)); button.Click += (_, _) => Toggle(key); }
        return Tile(button, picture);
    }
    // « La saison 1 n’est pas dans ta bibliothèque », how many and when, where they come from; its episodes on demand.
    private Squircle AbsentSeasonCard(int season, IReadOnlyList<MediaItem> run, DateOnly today, string key)
    {
        var open = _shelfOpen.Contains(key);
        var label = EpisodeShelf.ShowSeason(run.Count, open);
        var show = new Button { Content = Ui.Row(6, new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, new Icon(open ? "up" : "down", 12)), Classes = { "link" }, FontSize = 13, Foreground = Ui.TextSecondary, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        Avalonia.Automation.AutomationProperties.SetName(show, label);
        show.Click += (_, _) => Toggle(key);
        var copy = Ui.Column(4,
            new TextBlock { Text = EpisodeShelf.SeasonTitle(season), FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = EpisodeShelf.SeasonText(run, today), FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap, LineHeight = 19 },
            show);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        grid.Children.Add(new Icon("calendar", 26) { Margin = new Thickness(0, 2, 18, 0), VerticalAlignment = VerticalAlignment.Top, Foreground = Ui.Faint });
        Grid.SetColumn(copy, 1); grid.Children.Add(copy);
        if (MissingSeasonPart(season, run) is { } get) { Grid.SetColumn(get, 2); grid.Children.Add(get); }
        return new Squircle { Child = grid, BorderBrush = ShelfBorder, BorderThickness = new Thickness(1), CornerRadius = Ui.RadiusControl, Padding = new Thickness(22), Margin = new Thickness(0, 0, 0, EpisodeTiles.RowGap) };
    }
    /// <summary>
    /// The seasons as pills, each by its whole name; a click shows that one (the hidden list stays the source). One line that
    /// stops short of the season's list and counter and fades, scrolling (<see cref="SeasonStrip"/>, maquette A « Le fondu »,
    /// as on Windows: the names past ten seasons too, instead of « Les numéros »). A ▶ before the name of the season to go
    /// on with (<see cref="UpdatePills"/>), which took a line of its own over the episodes.
    /// </summary>
    private void FillPills(IReadOnlyList<EpisodePage> pages, bool extras = false)
    {
        _pills.Children.Clear(); _pills.IsVisible = Strip.IsVisible = pages.Count > 0;
        Strip.Reset();
        _missingViews.RemoveAll(x => x.Pill); _comingPills.Clear();
        _pills.Compact = false;
        foreach (var page in pages)
        {
            var (name, note) = EpisodeTiles.Pill(page);
            var label = Ui.Row(7, new Icon("play", 11) { Margin = new Thickness(-3, 0, -1, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false }, new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            if (note is not null) label.Children.Add(new TextBlock { Text = note, FontSize = 12, FontWeight = FontWeight.SemiBold, Opacity = 0.62, VerticalAlignment = VerticalAlignment.Center });
            if (MissingPillNote(page) is { } coming) label.Children.Add(coming);
            // « chip season »: no body of its own, the row draws it and the white pill of the one shown (SeasonRow).
            var pill = new Button { Content = label, Classes = { "chip", "season" }, Padding = new Thickness(16, 8), CornerRadius = new CornerRadius(18), Tag = page };
            label.Children.Add(ComingPillNote(page, pill, !pages.Any(x => x.Season == page.Season && x.Skip > page.Skip)));
            Avalonia.Automation.AutomationProperties.SetName(pill, page.Label);
            pill.Click += (_, _) => _seasons.SelectedItem = _seasons.Items.OfType<ComboBoxItem>().FirstOrDefault(x => ReferenceEquals(x.Tag, page)) ?? _seasons.SelectedItem;
            _pills.Children.Add(pill);
        }
        // « Extras » after the last season (SeriesExtras), also after a single one.
        if (extras && pages.Count > 0) AddExtrasPill(false);
    }
    private void UpdatePills(object? shown)
    {
        var index = -1;
        var goesOn = EpisodePages.Holding([.. _seasons.Items.OfType<ComboBoxItem>().Select(x => x.Tag).OfType<EpisodePage>()], _allEpisodes, SeriesTarget);
        foreach (var pill in _pills.Children.OfType<Button>())
        {
            var on = ReferenceEquals(pill.Tag, shown);
            if (on) { index = _pills.Children.IndexOf(pill); KeyboardNavigation.SetTabOnceActiveElement(_pills, pill); }
            if (pill is { Tag: EpisodePage season, Content: StackPanel { Children: [Icon play, ..] } })
            {
                play.IsVisible = ReferenceEquals(season, goesOn);
                Avalonia.Automation.AutomationProperties.SetName(pill, EpisodeTiles.PillSaid(season.Label, play.IsVisible));
            }
            if (pill.Tag is not EpisodePage page || pill.Content is not SeasonRow.Face) continue;
            // A cut pill: its number quieter for a season watched to its end or one the library lacks, and its bubble.
            _pills.SetQuiet(pill, page.Absent || EpisodeTiles.Watched(page, _allEpisodes));
            var (name, note) = EpisodeTiles.Tip(page, _allEpisodes);
            var tip = Ui.Row(8, new TextBlock { Text = name });
            if (note.Length > 0) tip.Children.Add(new TextBlock { Text = note, Foreground = Ui.Muted });
            ToolTip.SetTip(pill, on ? null : tip);
            Avalonia.Automation.AutomationProperties.SetHelpText(pill, note);
        }
        // The row's white pill goes there as a jelly (at once the first time, and without motion), the line brought to it.
        _pills.Show(index, animate: true);
        Strip.Reveal(index);
    }
    private void Toggle(string key)
    {
        if (!_shelfOpen.Remove(key)) _shelfOpen.Add(key);
        RenderEpisodes();
    }
    /// <summary>
    /// The season's counter over its episodes, « 2 of 6 watched » beside a ring (maquette B, ogsas 2026-11-18), as on
    /// Windows: a click marks the whole season watched, or unwatched once all are, as its tooltip and its name say. On
    /// every season, one alone too; never on a season the library lacks. It keeps the room of its widest words for the
    /// season (<see cref="EpisodeTiles.CounterWidth"/>): a click on it does not move the list at its left.
    /// </summary>
    private void ShowSeasonMark(EpisodePage? page)
    {
        var (seen, total) = page is null || page.Absent ? (0, 0) : EpisodePages.SeasonCount(_allEpisodes, page.Season);
        _seasonMark.IsVisible = total > 0;
        if (total == 0) return;
        var played = seen >= total;
        var action = played ? L("Marquer la saison comme non vue", "Mark season as unwatched") : L("Marquer la saison comme vue", "Mark season as watched");
        var words = EpisodeTiles.Counter(seen, total);
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        // The number lit while the season is under way, as on the maquette: « 2 of 6 watched ».
        var lead = CounterLead(words, seen, total);
        if (lead > 0) { text.Inlines = [new Run(words[..lead]) { FontWeight = FontWeight.Bold }, new Run(words[lead..])]; }
        else text.Text = words;
        _seasonMark.Content = Ui.Row(10, new SeasonRing(seen, total), text); SeasonBar.SetRoom(_seasonMark, CounterRoom(total));
        ToolTip.SetTip(_seasonMark, action);
        Avalonia.Automation.AutomationProperties.SetName(_seasonMark, action); Avalonia.Automation.AutomationProperties.SetHelpText(_seasonMark, words);
        _seasonMark.Tag = (page!.Season, !played); _seasonMark.IsEnabled = !_marking;
        ShowSeasonMore();
    }
    private static int CounterLead(string words, int seen, int total) => seen > 0 && seen < total ? words.IndexOf(' ') : 0;
    private static readonly Dictionary<(int Total, string Language), double> CounterRooms = [];
    /// <summary>The counter's room for a season of <paramref name="total"/> episodes: its ring, then its widest words, their number in bold as it is drawn.</summary>
    private static double CounterRoom(int total)
    {
        if (CounterRooms.TryGetValue((total, Culture.Name), out var room)) return room;
        var face = new Typeface(new FontFamily("avares://Mira/Assets/Fonts#Nunito"));
        return CounterRooms[(total, Culture.Name)] = 20 + 10 + Math.Ceiling(EpisodeTiles.CounterWidth(total, (words, seen) =>
        {
            var text = new FormattedText(words, Culture, FlowDirection.LeftToRight, face, 14, Brushes.White);
            if (CounterLead(words, seen, total) is > 0 and var lead) text.SetFontWeight(FontWeight.Bold, 0, lead);
            return text.WidthIncludingTrailingWhitespace;
        }));
    }
    /// <summary>A whole season watched or not: Jellyfin is told (the season in one call, else each episode), then the page follows it.</summary>
    private async Task MarkSeasonAsync()
    {
        if (_marking || _seasonMark.Tag is not (int season, bool played) || Shell.Session is not { } session) return;
        _marking = true; _seasonMark.IsEnabled = false;
        try
        {
            foreach (var id in EpisodePages.SeasonMark(_allEpisodes, season).Ids) await session.Client.SetPlayedAsync(id, played);
            var episodes = _allEpisodes.Where(x => EpisodePages.Season(x) == season).ToList();
            await Task.Run(() => { foreach (var episode in episodes) session.Store.ForgetProgress(episode.Id); });
        }
        catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
        finally { _marking = false; _seasonMark.IsEnabled = true; }
        await Shell.RefreshPagesAsync();
    }
    private Button EpisodeTile(Session session, MediaItem episode)
    {
        var isNext = _next?.Id == episode.Id;
        // « Cacher les spoilers »: an episode not started shows Jellyfin's BlurHash of its still, the still never fetched.
        var hidden = Spoilers.Hides(episode, Shell.Settings.HideSpoilers);
        var image = new Image { Stretch = Stretch.UniformToFill };
        if (hidden) image.Source = BlurHash.Of(episode, Spoilers.Still(episode)) is { } hash ? Cards.Blur(hash, 16 / 9d) : null;
        var still = new Grid();
        still.Children.Add(new Border { Background = Ui.Brush("#232323") });
        still.Children.Add(image);
        var progress = episode.UserData.Played ? 1 : episode.Resumable ? episode.Progress : 0;
        if (progress > 0)
        {
            var bar = new Grid { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, Background = Ui.Brush("#38FFFFFF"), ColumnDefinitions = new ColumnDefinitions($"{progress.ToString(System.Globalization.CultureInfo.InvariantCulture)}*,{(1 - progress).ToString(System.Globalization.CultureInfo.InvariantCulture)}*") };
            bar.Children.Add(new Border { Background = Ui.Ink });
            still.Children.Add(bar);
        }
        if (episode.UserData.Played)
            still.Children.Add(new Squircle { Width = 22, Height = 22, CornerRadius = Ui.RadiusCard, Background = Ui.Brush("#A0000000"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0), Child = new Icon("check", 13) { Foreground = Brushes.White } });
        // Play: always on the one to watch, white as the page's Lecture; on the others, dark, under the pointer.
        var play = new Squircle { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = isNext ? Ui.Ink : Ui.SheetScrim, Child = new Icon("play", 20) { Foreground = isNext ? Ui.OnAccent : Brushes.White, Margin = new Thickness(3, 0, 0, 0) }, Opacity = isNext ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        still.Children.Add(play);
        // « UP NEXT », then « YOUR SEARCH » on the episode a search found (point 10, mock-up B), as on Windows.
        var found = _found?.Id == episode.Id;
        if (EpisodeTiles.Tags(isNext, found) is { Count: > 0 } tags)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 10, 0, 0) };
            foreach (var tag in tags) row.Children.Add(TileTagView(tag));
            still.Children.Add(row);
        }
        // The posters' light ring under the pointer (Cards.Hover), the one to watch included: no frame of its own, so the two never look alike.
        var ring = Cards.Ring(10);
        still.Children.Add(ring);
        var picture = new Squircle { CornerRadius = Ui.RadiusControl, ClipToBounds = true, Child = still };
        var root = new StackPanel { Background = Brushes.Transparent, Children = { picture, TileTitle(episode, episode.Name) } };
        long? size = _episodeSizes is { } sizes && sizes.TryGetValue(episode.Id, out var known) ? known : null;
        var meta = new TextBlock { Text = EpisodeTiles.Meta(episode, EpisodeCalendar.Today(), size), FontSize = 13, Foreground = Ui.Muted, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 };
        root.Children.Add(meta); _episodeMeta[episode.Id] = (meta, episode);
        var overview = hidden ? Spoilers.HiddenSummary : OverviewText.Plain(episode.Overview, flat: true);
        if (overview.Length > 0)
            root.Children.Add(new ClampedText { Text = overview, FontSize = 13, FontStyle = hidden ? FontStyle.Italic : FontStyle.Normal, Foreground = Ui.Faint, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.WordEllipsis, LineHeight = 19, Margin = new Thickness(0, 6, 0, 0) });
        // « Sur ce Mac », « 42 % », « En attente »: a copy kept on this Mac.
        if (Shell.CopyState(episode.Id) is { } kept) root.Children.Add(new TextBlock { Text = kept, FontSize = 12, Foreground = Ui.Brush("#DCDCDC"), Margin = new Thickness(0, 6, 0, 0) });
        var button = SlidingText.Zone(new Button { Content = root, Classes = { "card" }, VerticalContentAlignment = VerticalAlignment.Top, Tag = episode });
        // As a poster: the still zooms inside its rounded frame (its marks stay still), the ring and play come.
        Cards.Hover(button, ring, [image], up => { if (!isNext) play.Opacity = up ? 1 : 0; });
        button.Click += (_, _) => _ = Shell.PlayAsync(episode);
        Ui.MenuOn(button, () => Shell.EpisodeMenu(episode));
        Avalonia.Automation.AutomationProperties.SetName(button, $"{L("Épisode", "Episode")} {episode.IndexNumber}, {episode.Name}, {episode.DurationLabel}{(episode.UserData.Played ? L(", vu", ", watched") : isNext ? L(", à suivre", ", up next") : "")}{(found ? EpisodeTiles.FoundSaid : "")}");
        if (!hidden) Ui.LoadWhenVisible(button, image, () => session.Images.EpisodeAsync(episode, 420));
        var tile = Tile(button, picture);
        // The episode found by a search comes into view the first time its season shows, as on Windows: the page
        // opened at its top, under a picture taller than the window, never showed it.
        if (found && !_foundShown) BringFoundIntoView(tile, button);
        return tile;
    }
    /// <summary>A white tag on a tile's picture: « UP NEXT », or « YOUR SEARCH » after a magnifier (its left inset 1 px less, so the glass does not float).</summary>
    private static Squircle TileTagView(TileTag tag)
    {
        var words = new TextBlock { Text = EpisodeTiles.Text(tag), FontSize = 11, FontWeight = FontWeight.ExtraBold, Foreground = Ui.OnAccent, VerticalAlignment = VerticalAlignment.Center };
        Control child = tag == TileTag.Found ? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { new Icon("search-tag", 11) { Foreground = Ui.OnAccent, VerticalAlignment = VerticalAlignment.Center }, words } } : words;
        return new Squircle { CornerRadius = Ui.RadiusSmall, Background = Ui.Ink, Padding = new Thickness(tag == TileTag.Found ? 8 : 9, 3, 9, 3), Child = child };
    }
    /// <summary>
    /// Once the tile is on the page and laid out (a grid drawn before the page is shown waits for it), the page scrolls
    /// to put it in the middle of the window, once: a grid drawn again later moves nothing.
    /// </summary>
    private void BringFoundIntoView(Control tile, Button button)
    {
        void Try(object? sender, EventArgs e)
        {
            if (_foundShown) { tile.LayoutUpdated -= Try; return; }
            if (Scroll is not { Content: Visual body } scroll || scroll.Viewport.Height < 1 || tile.Bounds.Height < 1 || tile.TranslatePoint(default, body) is not { } at) return;
            tile.LayoutUpdated -= Try;
            _foundShown = true;
            var most = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
            var top = Math.Clamp(at.Y - (scroll.Viewport.Height - tile.Bounds.Height) / 2, 0, most);
            if (at.Y + tile.Bounds.Height > scroll.Offset.Y + scroll.Viewport.Height || at.Y < scroll.Offset.Y)
            {
                scroll.Offset = new Vector(scroll.Offset.X, top);
                // The page laid out there before the tile takes the keyboard: Avalonia brings what takes it into view, from
                // the place it had before this scroll, and moved the page as far again, past the tile (A4-1).
                scroll.UpdateLayout();
            }
            // The keyboard on it instead of « Resume » (Enter plays the one searched for), its ring not shown: unless it went elsewhere meanwhile.
            if (Shell.Current == this && (!IsKeyboardFocusWithin || _play?.IsFocused == true)) button.Focus(Avalonia.Input.NavigationMethod.Unspecified);
        }
        tile.LayoutUpdated += Try;
    }

    /// <summary>The collection's row, then the similar titles: a title of the collection is not shown again among them.</summary>
    private async Task LoadSimilarAsync(Session session)
    {
        // The four asked together, as on Windows (2026-12-06: one after the other): the collection's titles are left out
        // of the studio's and the similar ones once it is known.
        var item = _item;
        var sagaAsked = CollectionRowAsync(session);
        // Bonus videos (making-of, deleted scenes, textless credits): played from their card (a film's row, a series' pill), they have no page.
        var extrasAsked = item.SpecialFeatureCount is > 0 ? Optional(() => session.Client.ExtrasAsync(item.Id)) : Task.FromResult<List<MediaItem>?>(null);
        // « Du même studio »: its studio's other titles, but those of its saga.
        var studioAsked = Optional(() => session.Client.StudioTitlesAsync(item, SagaTitlesAsync(sagaAsked)));
        var similarAsked = Optional(() => session.SimilarAsync(item.Id));
        var saga = await sagaAsked;
        var extras = await extrasAsked ?? [];
        var studio = await studioAsked;
        var similar = (await similarAsked)?.Items.Where(x => x.Id != item.Id && saga?.Items.Any(s => s.Id == x.Id) != true).ToList() ?? [];
        static async Task<IReadOnlySet<string>> SagaTitlesAsync(Task<CollectionRow?> saga) => (await saga)?.Items.Select(x => x.Id).ToHashSet() ?? [];
        // Only parts of the page: without them, the rest is complete.
        static async Task<T?> Optional<T>(Func<Task<T>> ask)
        {
            try { return await ask(); }
            catch (Exception ex) when (Errors.Expected(ex)) { return default; }
        }
        // A series' bonus: the pill « Extras » after its seasons (DetailPage.SeriesExtras.cs), no row of cards.
        if (_item.Type == "Series") { if (extras.Count > 0 || _seriesExtras.Count > 0) ShowSeriesExtras(extras); extras = []; }
        if (saga is null && studio is null && extras.Count == 0 && similar.Count == 0) return;
        try { await Task.Run(() => { if (saga is not null) session.Store.ApplyLocalProgress(saga.Items); if (studio is { } found) session.Store.ApplyLocalProgress(found.Items); session.Store.ApplyLocalProgress(similar); }); }
        catch (Exception ex) when (Errors.Expected(ex)) { }
        // The same titles in the same state (a refresh): the rows stay as they are, cards and pictures, the scroll with them.
        static string Said(IEnumerable<MediaItem> items) => string.Join(",", items.Select(x => $"{x.Id}:{x.UserData.Played}:{x.UserData.IsFavorite}:{x.UserData.PlaybackPositionTicks}"));
        var shown = string.Join("|", saga?.Box.Id, saga?.Name, Said(saga?.Items ?? []), studio?.Studio.Name, Said(studio?.Items ?? []), Said(extras), Said(similar));
        if (shown == _rowsShown && _rows.All(x => x.Parent == _body)) return;
        CardRow Row(string title, List<MediaItem> items) => new(title, items.Select(x => { var card = Cards.Poster(x, session.Images, Shell.Open, Shell.Menu); card.Width = 168; return (Control)card; }), sidePadding: 0);
        var rows = new List<Control>();
        if (saga is not null)
        {
            var box = saga.Box with { Type = "BoxSet" };
            // The whole collection with its page's numbered cards, this title at its place (point 7, mock-up A « The row in order »).
            var upNext = saga.UpNext;
            rows.Add(new CardRow(saga.Name, saga.Items.Select((x, i) => { var card = Cards.Poster(x, session.Images, Shell.Open, Shell.Menu, number: CollectionShelf.Number(i), line: CollectionShelf.TitleLine(x), upNext: i == upNext, isThis: saga.IsThis(i)); card.Width = 168; return (Control)card; }), sidePadding: 0, all: () => Shell.Open(box), place: saga.Place, first: saga.First));
        }
        if (studio is { } titles) rows.Add(Row(L($"Du même studio · {titles.Studio.Name}", $"More from {titles.Studio.Name}"), titles.Items));
        if (extras.Count > 0) rows.Add(new CardRow(L("Bonus", "Extras"), extras.Select(x => (Control)Cards.Wide(x, session.Images, extra => _ = Shell.PlayAsync(extra))), sidePadding: 0));
        if (similar.Count > 0) rows.Add(Row(L("Titres similaires", "More like this"), similar));
        // The new rows put in before the old ones go: the page never gets shorter in between.
        var at = _rows.FirstOrDefault(x => x.Parent == _body) is { } first ? _body.Children.IndexOf(first) : _body.Children.Count;
        _body.Children.InsertRange(at, rows);
        foreach (var old in _rows) _body.Children.Remove(old);
        _rows.Clear(); _rows.AddRange(rows); _rowsShown = shown;
    }
    /// <summary>
    /// The collection of a film or a series (CollectionShelf.RowOf), as on Windows: the one the library groups it under,
    /// with its titles, without asking; else the one Jellyfin names (none before 12.1). All its titles in the order chosen
    /// on its page, this one at its place; « See all » and its name open that page.
    /// </summary>
    private async Task<CollectionRow?> CollectionRowAsync(Session session)
    {
        if (_item.Type is not ("Movie" or "Series")) return null;
        var (grouped, choices) = Shell.KnownShelf(session, _item.Id);
        Saga? asked = null;
        if (grouped is null)
        {
            try { asked = await session.SagaAsync(_item.Id); }
            catch (Exception ex) when (Errors.Expected(ex)) { }
            if (asked is null) return null;
        }
        if (choices is null)
        {
            // The order alone: without it, the order they came out.
            try { choices = await session.Client.ShelfChoicesAsync(session.Lifetime); }
            catch (Exception ex) when (ex is OperationCanceledException || Errors.Expected(ex)) { }
        }
        var row = CollectionShelf.RowOf(_item.Id, grouped, asked, choices);
        // The collection's page then opens with its titles at once.
        return grouped is { } shelf && row is not null ? row with { Box = CollectionShelf.Card(shelf) } : row;
    }
}
