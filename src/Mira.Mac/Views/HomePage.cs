using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// Accueil: a banner of titles to (re)start, then Continuer à regarder, the latest additions, the favourites and the
/// latest titles of a library, in the order chosen in the settings (« Accueil à ta main », <see cref="HomeLayout"/>).
/// A « Regarder ensemble » group open on Jellyfin is a line under the banner, to join it, while this Mac is in none.
/// </summary>
public sealed partial class HomePage : Page
{
    public override string Rail => "home";
    private readonly StackPanel _rows = new() { Spacing = 38, Margin = new Thickness(0, 0, 0, 56) };
    /// <summary>Nothing at all to show: where videos go, and a way to look again once they are there.</summary>
    private readonly EmptyState _empty = new() { Margin = new Thickness(56, 120, 56, 60) };
    private readonly Grid _hero = new() { ClipToBounds = true };
    private readonly StackPanel _page;
    /// <summary>Its rows under the banner, which stays still as Accueil comes from the rail: an empty Accueil's words, each row (without a banner, the group's chip).</summary>
    internal override IEnumerable<Control> CrossingRows() => [.. _page.Children.Where(x => x != _hero && x != _rows && x.IsVisible), .. _rows.Children.Where(x => x.IsVisible)];
    /// <summary>Nothing to show yet (a first start, an emptied cache) while Jellyfin answers: a turning arc on the banner, as Windows' library loading.</summary>
    private readonly Playback.LoadingArc _loading = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(MainWindow.RailWidth, 0, 0, 0), IsHitTestVisible = false };
    private readonly Image _heroImage = new() { Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
    private readonly StackPanel _heroText = new() { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, Spacing = 0, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly DispatcherTimer _rotate = new();
    /// <summary>As on Windows: 6.5 s a title, counted only while the banner turns, the bar of the title shown filling under it.</summary>
    private readonly CarouselTimeline _heroTime = new(6.5);
    private readonly System.Diagnostics.Stopwatch _heroRun = new();
    private Border? _heroFill;
    /// <summary>The bar of the title shown moved on, one pixel of the screen at a time (<see cref="RunFill"/>).</summary>
    private readonly DispatcherTimer _filling = new(DispatcherPriority.Render);
    private const double BarWidth = 34;
    /// <summary>The banner picture's tint (ArtworkTint), on its facts, genres, heart and bars, as on Windows and the iPhone; the main button stays white (point 17 B).</summary>
    private readonly SolidColorBrush _heroTint = new(ArtworkTint.Neutral);
    private string? _heroShownId;
    private readonly ScrollViewer _scroll;
    private List<MediaItem> _heroItems = [];
    // Jellyfin's groups, read at each refresh of Home and when this Mac leaves a group, and the chip of the one shown:
    // the player's, top right of the banner, with its button (« La pastille », 2026-12-21).
    private readonly Squircle _groupChip;
    private readonly StackPanel _groupFaces = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _groupText = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, Margin = new Thickness(8, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _groupJoin;
    private List<Together.Group> _groups = [];
    private string? _groupFor, _groupShown;
    private bool _groupBusy;
    private readonly KeyHandover _groupKeys = new();
    private int _heroIndex, _heroVersion;
    /// <summary>Titles shown, for the self-check.</summary>
    public IReadOnlyList<MediaItem> Continue { get; private set; } = [];
    public IReadOnlyList<MediaItem> Latest { get; private set; } = [];
    /// <summary>For the start check: the arc turning while Jellyfin answers, nothing shown yet.</summary>
    public bool Loading => _loading.IsVisible;

    public HomePage(MainWindow shell) : base(shell, underRail: true)
    {
        _heroImage.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(Motion.Banner) }];
        _hero.Children.Add(new Border { Background = Ui.Brush("#0F0F0F") });
        _hero.Children.Add(_heroImage);
        _hero.Children.Add(_heroVeils); _hero.Children.Add(_heroText); _hero.Children.Add(_dots); _hero.Children.Add(_loading);
        // Held still while it is read or used, as on Windows: the pointer on its words or its bars, the keyboard in it, the page scrolled past it.
        foreach (var part in new Control[] { _heroText, _dots }) { part.PointerEntered += (_, _) => UpdateClock(); part.PointerExited += (_, _) => UpdateClock(); }
        _hero.GotFocus += (_, _) => UpdateClock(); _hero.LostFocus += (_, _) => Dispatcher.UIThread.Post(() => UpdateClock());
        // Its time up: the next title, from the start of its own time.
        _filling.Tick += (_, _) => { if (_heroFill is { } fill && _heroRun.IsRunning) { fill.RenderTransform = Fill(HeroElapsed / _heroTime.Duration); HeroFillSteps++; } else _filling.Stop(); };
        _rotate.Tick += (_, _) => { if (Turns) { _heroShownId = null; ShowHero(_heroIndex + 1); } else UpdateClock(); };
        _groupJoin = Ui.Action(L("Rejoindre", "Join"), null, "primary", () => _ = JoinGroupAsync());
        _groupJoin.Height = 28; _groupJoin.Padding = new Thickness(12, 0); _groupJoin.CornerRadius = new CornerRadius(14); _groupJoin.FontSize = 13; _groupJoin.VerticalAlignment = VerticalAlignment.Center; _groupJoin.Classes.Add("round");
        DockPanel.SetDock(_groupJoin, Dock.Right);
        _groupChip = new Squircle
        {
            IsVisible = false, Height = 36, MaxWidth = 460, Padding = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Top,
            CornerRadius = new CornerRadius(18), Background = Ui.Pill, BorderBrush = Ui.Hairline, BorderThickness = new Thickness(1),
            Child = new DockPanel { Children = { _groupFaces, _groupJoin, _groupText } }
        };
        _groupFor = Shell.Group.Active ? Shell.Group.Group?.GroupId : null;
        // The banner runs under the rail; the rest of the page starts beside it.
        _empty.Margin += new Thickness(MainWindow.RailWidth, 0, 0, 0);
        var page = new StackPanel { Spacing = 8 };
        page.Children.Add(_hero); page.Children.Add(_empty); page.Children.Add(_rows);
        _scroll = new ScrollViewer { Content = page };
        Content = _scroll;
        _page = page;
        // Space presses on its release, even one whose press was taken: both are read.
        AddHandler(KeyDownEvent, (_, e) => { if (_groupKeys.Ignores(e.Key is Key.Enter or Key.Space, Environment.TickCount64)) e.Handled = true; }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => { if (e.Key is Key.Enter or Key.Space && _groupKeys.Ignores(true, Environment.TickCount64)) e.Handled = true; }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        PlaceGroupChip();
        BuildFront();
        // The banner turns only while Accueil shows (kept hidden behind another page, it waits).
        Showing += _ => UpdateClock();
        _scroll.ScrollChanged += (_, _) => { if (_heroRun.IsRunning != Runs) UpdateClock(); CheckLatest(); };
    }
    // The window's activation is heard only while the page is in it: a page left behind by a change of account is not kept alive by it.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Shell.Activated += ActiveChanged; Shell.Deactivated += ActiveChanged; UpdateClock(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); Shell.Activated -= ActiveChanged; Shell.Deactivated -= ActiveChanged; }
    // Read once the window's own state has followed the event.
    private void ActiveChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() => UpdateClock());
    /// <summary>
    /// The banner turns by itself: more than one title, « Animer l’accueil » on (Réglages → Apparence, as on Windows) and
    /// the Mac's « Réduire les animations » off.
    /// </summary>
    private bool Turns => _heroItems.Count > 1 && Shell.Settings.HeroAutoPlay && !MacMotion.Reduced;
    /// <summary>For the self-check: whether the banner is turning now.</summary>
    public bool Turning => _rotate.IsEnabled;
    /// <summary>For the self-check: the time the title shown has had so far, in seconds.</summary>
    public double HeroElapsed => _heroTime.Elapsed + _heroRun.Elapsed.TotalSeconds;
    /// <summary>For the self-check: how many times the bar moved on, how long it is (0 to 1), and whether a transition runs it.</summary>
    internal int HeroFillSteps { get; private set; }
    internal (double Share, bool Transition) HeroFill => (_heroFill?.RenderTransform?.Value.M11 ?? 0, _heroFill?.Transitions is { Count: > 0 });
    /// <summary>For the self-check: the banner's bars, and its titles.</summary>
    public (int Bars, int Titles) HeroBars => (_dots.Children.Count, _heroItems.Count);
    /// <summary>For the self-check: the page scrolled to <paramref name="y"/>.</summary>
    public void ScrollForCheck(double y) => _scroll.Offset = new Vector(0, Math.Clamp(y, 0, Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height)));
    /// <summary>Turning now: Accueil shown, Mira the app in front (Windows' <c>IsActive</c>), nobody reading or using the banner, the page not scrolled past it.</summary>
    private bool Runs => Turns && IsShowing && _hero.IsVisible && !Held && InFront;
    /// <summary>
    /// Mira's window in front (Windows' <c>IsActive</c>): behind another app, the bar no longer draws frames
    /// for nobody. Off macOS (the self-check under Xvfb, without a window manager) no window is ever active: taken as in front.
    /// </summary>
    private bool InFront => Shell.IsActive || !OperatingSystem.IsMacOS();
    /// <summary>The row lying on the picture: a picture that changes behind the card one aims at gets in the way.</summary>
    private CardRow? RowHeld => _place.Row ? _firstRow : null;
    private bool Held => _heroText.IsPointerOver || _dots.IsPointerOver || RowHeld is { IsPointerOver: true } || _scroll.Offset.Y > HomeFront.StillAfter(FrontHeight, HeroLeast, HeroMost)
        || TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control focused && (_hero.IsVisualAncestorOf(focused) || RowHeld?.IsVisualAncestorOf(focused) == true) && focused.Classes.Contains(":focus-visible");
    /// <summary>
    /// The banner's clock started or held, as Windows' <c>UpdateHeroClock</c>: the time already counted kept (a pointer that
    /// passes does not give the title its 6.5 s again), the bar moving on to its end, or held where it is.
    /// <paramref name="bars"/>: the bars were just made again, their fill to set even when the clock does not change.
    /// </summary>
    private void UpdateClock(bool bars = false)
    {
        var run = Runs;
        if (!bars && run == _heroRun.IsRunning && run == _rotate.IsEnabled) return;
        if (_heroRun.IsRunning) { _heroTime.Advance(_heroRun.Elapsed.TotalSeconds, paused: false); _heroRun.Reset(); }
        _rotate.Stop();
        var left = TimeSpan.FromSeconds(Math.Max(.05, _heroTime.Duration - _heroTime.Elapsed));
        if (run) { _rotate.Interval = left; _rotate.Start(); _heroRun.Start(); }
        RunFill(run);
    }
    private static ITransform Fill(double share) => TransformOperations.Parse(FormattableString.Invariant($"scaleX({Math.Clamp(share, 0, 1):0.####})"));
    /// <summary>
    /// The bar of the title shown, where its time is, then on to its end while <paramref name="run"/>: a step each time it
    /// is one pixel of the screen longer, about ten a second on a Retina screen. Not a transition: it has the window drawn
    /// again at every refresh for as long as Home is open (60 to 120 times a second), most of them the same picture.
    /// </summary>
    private void RunFill(bool run)
    {
        _filling.Stop();
        if (_heroFill is not { } fill) return;
        fill.RenderTransform = Fill(Turns ? _heroTime.Progress : 1);
        if (!run) return;
        _filling.Interval = TimeSpan.FromSeconds(_heroTime.Duration / (BarWidth * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1)));
        _filling.Start();
    }

    public override Task LoadAsync() => RefreshAsync();
    private int _refreshes;
    public override async Task RefreshAsync()
    {
        if (Shell.Session is not { } session) return;
        // Only the last refresh asked draws the page: one before it that Jellyfin answers later never puts back older rows (M8).
        var version = ++_refreshes;
        _ = LoadGroupsAsync(session);
        var store = session.Store;
        // The last known home first, so the page never opens empty; then Jellyfin's answer.
        if (_heroItems.Count == 0 && await Task.Run(() => Errors.TryCache(() => (store.Load<ItemsResult>("home"), store.Load<List<MediaItem>>("resume")))) is ({ } cachedHome, var cachedResume) && version == _refreshes)
            Render(session, cachedResume ?? [], cachedHome.Items, [], [], []);
        _loading.IsVisible = _drawn.Count == 0 && _heroItems.Count == 0 && !_empty.IsVisible;
        var client = session.Client; var started = DateTimeOffset.UtcNow;
        var resume = client.ResumeAsync(); var next = client.NextUpAsync();
        // What this account played lately on any device (the iPhone, a TV…): where each film or series stands in « Continuer à regarder ».
        var played = TryAsync(() => client.HistoryAsync());
        // Every title « Ajoutés récemment » shows, not just its first 30: the grid stays as long under the reader. Home's rows
        // list every film, even in a collection, on a server that groups them (Films and Séries follow it).
        var latest = client.BrowseAsync(limit: Math.Max(LatestPage, _latestShown), everyTitle: true);
        // The rows read only their titles, one more than shown (« See all »): Jellyfin counts nothing for them (counted: false).
        var favorites = client.BrowseAsync(Catalog.FavoriteTypes, favorites: true, limit: RowShown + 1, everyTitle: true, counted: false);
        var libraries = RowAsync("libraries", () => client.LibrariesAsync());
        // The collections only while their row is shown.
        var collections = HomeLayout.Rows(Shell.Settings.HomeRows, []).Any(x => x.Key == HomeLayout.Collections && x.Shown)
            ? RowAsync(HomeLayout.Collections, () => client.CollectionsAsync(RowShown)) : Task.FromResult<List<MediaItem>?>(null);
        try { await Task.WhenAll(resume, next, latest, favorites, libraries, collections, played); }
        // Jellyfin not answering: said by the window (Unreached); the arc does not turn on forever.
        catch { if (version == _refreshes) _loading.IsVisible = false; throw; }
        Shell.Reached(started);
        // « Nouveau dans Animes »: only the libraries whose row is shown are asked.
        var views = libraries.Result ?? [];
        var wanted = HomeLayout.Rows(Shell.Settings.HomeRows, views).Where(x => x.Shown && x.LibraryId is not null).Select(x => x.LibraryId!).ToList();
        var lists = await Task.WhenAll(wanted.Select(id => RowAsync(id, async () => (await client.BrowseAsync(parentId: id, limit: RowShown + 1, everyTitle: true, counted: false)).Items)));
        var shelves = wanted.Zip(lists).ToDictionary(x => x.First, x => x.Second ?? []);
        if (collections.Result is { } found) shelves[HomeLayout.Collections] = found;
        var seasons = Artwork.Seasons(resume.Result.Items.Concat(next.Result.Items)).ToList();
        var thumbs = seasons.Count > 0 ? await TryAsync(() => client.SeasonThumbsAsync(seasons)) ?? [] : [];
        var (merged, history, hidden) = await Task.Run(() =>
        {
            // Without the cache (full disk, locked database), Jellyfin's answer as it is.
            var history = Errors.TryCache(store.RecentPlayback) ?? [];
            var merged = Errors.TryCache(() => store.MergeResume(resume.Result.Items, history)) ?? resume.Result.Items;
            foreach (var item in merged.Concat(next.Result.Items))
                if (item.Type == "Episode" && item.SeasonId is { } season && thumbs.TryGetValue(season, out var tag)) item.SeasonThumbImageTag = tag;
            Errors.TryCache(() =>
            {
                store.ApplyLocalProgress(merged); store.ApplyLocalProgress(next.Result.Items); store.ApplyLocalProgress(latest.Result.Items); store.ApplyLocalProgress(favorites.Result.Items);
                foreach (var shelf in shelves.Values) store.ApplyLocalProgress(shelf);
                store.Save("home", latest.Result); store.Save("resume", merged);
            });
            return (merged, ContinueWatching.History(history.Concat(played.Result ?? [])), Errors.TryCache(store.HiddenFromResume) ?? []);
        });
        if (version != _refreshes || !ReferenceEquals(session, Shell.Session)) return;
        var row = ContinueWatching.WithoutHidden(ContinueWatching.Order(merged, next.Result.Items, history), hidden, history);
        _latestTotal = latest.Result.TotalRecordCount;
        Render(session, row, latest.Result.Items, favorites.Result.Items, views, shelves);
    }
    /// <summary>The titles a row shows: one more is asked, to know whether « See all » goes beside its title.</summary>
    private const int RowShown = 30;
    /// <summary>
    /// « See all » of a row (point 16): « Your favorites » = Library with Favorites on, a library's row = Library with that
    /// library chosen, « Collections » = every collection; Home kept under them, « Back » returns to it where it was.
    /// </summary>
    private Action SeeAll(HomeLayout.Row row) => () => _ = Shell.NavigateAsync(new BrowsePage(Shell, BrowseKind.All, library: row.LibraryId,
        favorites: row.Key == HomeLayout.Favorites, collections: row.Key == HomeLayout.Collections));
    /// <summary>
    /// A row's titles, or the list of libraries. No answer in time, or an error of Jellyfin's (5xx): what the row last showed
    /// stays, it went without a word until the next reading while Jellyfin was busy. Refused (a library removed, or no
    /// longer this account's): empty, the row goes.
    /// </summary>
    private async Task<List<T>?> RowAsync<T>(string key, Func<Task<List<T>>> load) where T : class
    {
        try { var read = await load(); _read[key] = read; return read; }
        catch (Exception ex) when (MainWindow.NoAnswer(ex) || ex is HttpRequestException { StatusCode: >= System.Net.HttpStatusCode.InternalServerError }) { return _read.GetValueOrDefault(key) as List<T>; }
        catch (Exception ex) when (Errors.Expected(ex)) { _read.Remove(key); return null; }
    }
    private readonly Dictionary<string, object> _read = [];
    private static async Task<T?> TryAsync<T>(Func<Task<T>> load) where T : class
    {
        try { return await load(); } catch (Exception ex) when (Errors.Expected(ex)) { return null; }
    }

    /// <summary>
    /// The rows drawn, by what they show: a refresh that brings the same (Accueil come back to, Jellyfin's answer after
    /// the last known home) keeps them as they are, cards and pictures, instead of drawing the page again whole.
    /// </summary>
    private Dictionary<string, Control> _drawn = [];
    /// <summary>A card of « Continuer à regarder » picks up its title where it stopped, as on Windows (M6: its page opened instead).</summary>
    private void Resume(MediaItem item) => _ = Shell.PlayAsync(item);
    private void Render(Session session, List<MediaItem> resume, List<MediaItem> latest, List<MediaItem> favorites, List<LibrarySection> libraries, Dictionary<string, List<MediaItem>> shelves)
    {
        Continue = resume; Latest = latest; _loading.IsVisible = false;
        var rows = new List<Control>(); var drawn = new Dictionary<string, Control>(); _continueRow = null;
        Control Poster(MediaItem x) => Sized(Cards.Poster(x, session.Images, Shell.Open, Shell.Menu));
        void Add(string key, Func<Control> make, IReadOnlyList<MediaItem>? items = null)
        {
            if (!_drawn.TryGetValue(key, out var control) || !drawn.TryAdd(key, control)) drawn[key] = control = make();
            else if (items is not null) Cards.Give(control, items);
            rows.Add(control);
        }
        foreach (var row in HomeLayout.Rows(Shell.Settings.HomeRows, libraries).Where(x => x.Shown))
        {
            var received = row.Key switch
            {
                HomeLayout.Continue => resume,
                HomeLayout.Latest => latest,
                HomeLayout.Favorites => favorites,
                HomeLayout.Collections => shelves.GetValueOrDefault(HomeLayout.Collections) ?? [],
                _ => shelves.GetValueOrDefault(row.LibraryId ?? "") ?? []
            };
            // « Ajoutés récemment » is the grid under the rows, as on Windows: it goes on as the page scrolls.
            if (received.Count == 0 || row.Key == HomeLayout.Latest) continue;
            var items = row.Key == HomeLayout.Continue || received.Count <= RowShown ? received : received.GetRange(0, RowShown);
            // « See all » where the row does not show everything (HomeLayout.SeeAll), as on Windows.
            var all = HomeLayout.SeeAll(row.Key, received.Count, RowShown) ? SeeAll(row) : null;
            Add(row.Key + "|" + row.Title + "|" + (all is null ? "" : "all") + "|" + string.Join('\n', items.Select(Cards.Key)),
                () => MakeRow(new CardRow(row.Title, row.Key == HomeLayout.Continue ? items.Select(x => (Control)Cards.Wide(x, session.Images, Resume, WideCard, x => Shell.Menu(x, resume: true))) : items.Select(Poster), all: all, allTip: L("Tout voir", "See all")), row.Key == HomeLayout.Continue), items);
            if (row.Key == HomeLayout.Continue) _continueRow = rows[^1] as CardRow;
        }
        // « Ajoutés récemment » made once per account, its titles given again at each refresh: only the cards that changed
        // are made again (CardGrid.Show), not the whole grid for a title watched or a favorite (M1-1).
        if (latest.Count > 0 && HomeLayout.Rows(Shell.Settings.HomeRows, libraries).Any(x => x.Key == HomeLayout.Latest && x.Shown))
        {
            _latestItems = [.. latest];
            Add("latest|" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(session), () => LatestGrid(session));
            _latestShow?.Invoke();
        }
        _drawn = drawn;
        Ui.Place(_rows, rows);
        if (resume.Count == 0 && latest.Count == 0 && favorites.Count == 0 && shelves.Values.All(x => x.Count == 0))
            _empty.Show("folder", L("Ta bibliothèque est vide", "Your library is empty"), L("Range tes films et séries dans les dossiers de Jellyfin : ils apparaîtront ici.", "Put your movies and shows in Jellyfin’s folders: they’ll show up here."),
                L("Actualiser", "Refresh"), () => _ = Shell.RefreshPagesAsync());
        else _empty.Hide();
        // The banner, as on Windows (Catalog.Banner): the latest addition with a backdrop first, then by turns a title
        // being watched and an addition.
        var heroes = Catalog.Banner(resume, latest, x => x.BackdropImageTags.Length > 0);
        if (heroes.Select(x => x.Id).SequenceEqual(_heroItems.Select(x => x.Id)) && heroes.Count > 0) { _heroItems = heroes; ShowHero(_heroIndex, animate: false); PlaceFront(); Shell.HomeDrawn(); return; }
        _heroItems = heroes; ShowHero(0); PlaceFront();
        Shell.HomeDrawn();
    }
    /// <summary>
    /// The latest titles in a grid of posters that goes on by itself, as Windows' grid (GridHasMore, ScheduleMoreCheck):
    /// the next 30 asked as its end comes within a screen below the window, a row of the cards' shapes while they come,
    /// and when they do not, « More titles couldn't be loaded » and « Try again » under it (BrowsePage's state), scrolling
    /// then asking nothing until that button does.
    /// </summary>
    private Control LatestGrid(Session session)
    {
        // As Films and Séries: as tall as every title, the cards near the screen only (CardGrid.Show, GridWindow).
        var grid = new CardGrid { MinItemWidth = LatestMinWidth };
        var title = new DockPanel { Margin = new Thickness(0, 0, 6, 22) };
        var count = new TextBlock { FontSize = 12, Foreground = Ui.Faint, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
        int Shown() => _latestItems.Count;
        void Counted() => count.Text = Lang.Count(Math.Max(_latestTotal, Shown()), "titre", "titres", "title", "titles");
        void Show()
        {
            grid.Show(_latestItems, "latest", item => Cards.Poster(item, session.Images, Shell.Open, Shell.Menu, CardGrid.Pixels));
            _latestShown = Shown(); Counted();
        }
        _latestShow = Show;
        DockPanel.SetDock(count, Dock.Right); title.Children.Add(count); title.Children.Add(Ui.SectionTitle(L("Ajoutés récemment", "Recently added")));
        bool loading = false, failed = false;
        StackPanel? error = null;
        error = Ui.MoreFailed(() => { failed = false; error!.IsVisible = false; _ = MoreAsync(); });
        async Task MoreAsync()
        {
            if (loading || failed || Shown() >= _latestTotal || !ReferenceEquals(session, Shell.Session)) return;
            loading = true; grid.Skeleton(1);
            var asked = _latestItems;
            try
            {
                var next = await session.Client.BrowseAsync(start: Shown(), limit: LatestPage, ct: session.Lifetime, everyTitle: true);
                await Task.Run(() => Errors.TryCache(() => session.Store.ApplyLocalProgress(next.Items)));
                grid.Skeleton(0);
                // A refresh came meanwhile with the titles anew: this page would go after the wrong ones.
                if (!ReferenceEquals(asked, _latestItems)) return;
                _latestItems = [.. asked, .. next.Items];
                _latestTotal = next.Items.Count == 0 ? asked.Count : next.TotalRecordCount;
                Show();
            }
            catch (OperationCanceledException) when (session.Lifetime.IsCancellationRequested) { }
            catch (Exception ex) when (Errors.Expected(ex)) { failed = true; error!.IsVisible = true; }
            finally
            {
                loading = false; grid.Skeleton(0);
                // The grid's end is now where it stays: the next page, if the window is near it again (a tall screen).
                if (!failed) Dispatcher.UIThread.Post(CheckLatest, DispatcherPriority.Loaded);
            }
        }
        _latestMore = MoreAsync;
        var section = Ui.Column(0, title, grid, error);
        section.Margin = new Thickness(56, 0, 56, 0);
        _latestGrid = grid;
        Dispatcher.UIThread.Post(CheckLatest, DispatcherPriority.Loaded);
        return section;
    }
    /// <summary>« Ajoutés récemment » shown: its grid and the request of its next page.</summary>
    private CardGrid? _latestGrid;
    private Func<Task>? _latestMore;
    /// <summary>As BrowsePage.CheckMore: the grid's end within a screen below the window asks for its next titles.</summary>
    private void CheckLatest()
    {
        if (_latestGrid is not { Parent: not null } grid || _latestMore is not { } more || !grid.IsEffectivelyVisible) return;
        if (grid.TranslatePoint(new Point(0, grid.Bounds.Height), _scroll) is not { } end || end.Y > _scroll.Viewport.Height * 2) return;
        _ = more();
    }
    /// <summary>For the self-check: « Ajoutés récemment »'s state after a next page that did not come, and its « Try again ».</summary>
    public bool LatestMoreFailed => _latestGrid?.Parent is Panel section && section.Children.OfType<StackPanel>().Any(x => x.IsEffectivelyVisible && x.Classes.Contains("more-failed"));
    private int _latestTotal;
    /// <summary>« Ajoutés récemment » at first, and each next page asked as the grid's end comes near.</summary>
    private const int LatestPage = 30;
    /// <summary>
    /// The titles « Ajoutés récemment » shows, 30 more at each page come by scrolling: a refresh (Home come back to,
    /// the player closed, a change on the server) asks for all of them again, as Windows' grid keeps every page loaded.
    /// Asked for the first 30 only, a new title or a mark changed among them drew the grid again with those 30: it
    /// shrank under the reader, who lost their place.
    /// </summary>
    private int _latestShown;
    /// <summary>The titles « Ajoutés récemment » has, the pages come by scrolling included; its grid holds cards for those near the screen only.</summary>
    private List<MediaItem> _latestItems = [];
    /// <summary>The grid of « Ajoutés récemment » given <see cref="_latestItems"/> again.</summary>
    private Action? _latestShow;
    /// <summary>For the self-check: the titles « Ajoutés récemment » has (its cards are only those near the screen).</summary>
    public int LatestShown => _latestItems.Count;
    /// <summary>Down to the grid (the self-check's capture).</summary>
    public void ScrollToEnd() => _scroll.ScrollToEnd();
    public void ScrollToHome() => _scroll.ScrollToHome();

    private async Task LoadGroupsAsync(Session session)
    {
        if (await Shell.Group.OpenGroupsAsync(session) is not { } groups || !ReferenceEquals(session, Shell.Session)) return;
        _groups = groups; ShowGroupChip();
    }
    /// <summary>Joined or left a group (<see cref="WatchGroup.Changed"/>): the chip goes, or comes back with the groups as they are now.</summary>
    public void GroupChanged()
    {
        var current = Shell.Group.Active ? Shell.Group.Group?.GroupId : null;
        ShowGroupChip();
        if (current == _groupFor) return;
        _groupFor = current;
        if (current is null && Shell.Session is { } session) _ = LoadGroupsAsync(session);
    }
    /// <summary>« Regarder avec Marc » with « Rejoindre » (<see cref="GroupChips.Home"/>): a group open on Jellyfin, none while in one.</summary>
    private void ShowGroupChip()
    {
        var me = Shell.Session?.Connection.UserName;
        var open = Shell.Session is null ? null : Together.HomeGroup(_groups, Shell.Group.Active ? Shell.Group.Group?.GroupId : null, me);
        // The chip goes with the keyboard on it (« Rejoindre », pressed): the banner's first button takes it.
        if (open is null && _groupJoin.Classes.Contains(":focus-visible")) { _groupKeys.Begin(Environment.TickCount64); FocusHero("hero play"); }
        var shown = _groupChip.IsVisible;
        _groupChip.IsVisible = open is not null;
        // Without a banner, the chip stands over the rows, which leave it their room.
        if (shown != _groupChip.IsVisible) PlaceFront();
        _groupShown = open?.GroupId;
        if (open is null) return;
        var chip = GroupChips.Home(open, me);
        _groupFaces.Children.Clear();
        foreach (var letter in chip.Faces) _groupFaces.Children.Add(PlayerPage.Face(letter, _groupFaces.Children.Count > 0));
        _groupText.Text = chip.Text;
        if (_groupJoin.Content is Panel { Children: [TextBlock label] }) label.Text = chip.Join;
        Avalonia.Automation.AutomationProperties.SetName(_groupJoin, chip.Name);
    }
    /// <summary>On the banner, where the player's chips are; without one, a line of its own above the rows, clear of the window's buttons.</summary>
    private void PlaceGroupChip()
    {
        Panel place = _hero.IsVisible ? _hero : _page;
        _groupChip.HorizontalAlignment = _hero.IsVisible ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        _groupChip.Margin = _hero.IsVisible ? new Thickness(0, 20 + Shell.TitleBarInset, 56, 0) : new Thickness(56 + MainWindow.RailWidth, 44 + Shell.TitleBarInset, 56, 32);
        if (ReferenceEquals(_groupChip.Parent, place)) return;
        (_groupChip.Parent as Panel)?.Children.Remove(_groupChip);
        if (_hero.IsVisible) _hero.Children.Add(_groupChip); else _page.Children.Insert(1, _groupChip);
    }
    internal Button GroupJoinForCheck => _groupJoin;
    /// <summary>For the self-check: groups as Jellyfin would list them, the chip they give and where it is.</summary>
    internal (string Text, string? Join, bool OnBanner, Rect Bounds) GroupChipForCheck(List<Together.Group> groups)
    {
        _groups = groups; ShowGroupChip(); UpdateLayout();
        var at = _groupChip.TranslatePoint(default, this) ?? default;
        return (_groupChip.IsVisible ? _groupText.Text ?? "" : "", Avalonia.Automation.AutomationProperties.GetName(_groupJoin), ReferenceEquals(_groupChip.Parent, _hero), new Rect(at, _groupChip.Bounds.Size));
    }
    /// <summary>The group joined, and its title put on here once it plays one (<see cref="WatchGroup"/>).</summary>
    private async Task JoinGroupAsync()
    {
        if (_groupBusy || Shell.Session is not { } session || _groupShown is not { } id) return;
        // Busy, not disabled: a disabled button would lose the keyboard's focus.
        _groupBusy = true;
        try
        {
            // It may have ended since Home read it: Jellyfin would answer a join with nothing to say.
            List<Together.Group> groups;
            try { groups = await session.Client.SyncGroupsAsync(session.Lifetime); }
            catch (UnauthorizedAccessException) { Shell.Notice(WatchGroup.NoSyncPlay); return; }
            catch (Exception ex) when (Errors.Expected(ex)) { Shell.Notice(Errors.Friendly(ex), tone: NoticeTone.Error); return; }
            if (!ReferenceEquals(session, Shell.Session)) return;
            _groups = groups; ShowGroupChip();
            if (groups.FirstOrDefault(g => Together.SameGroup(g.GroupId, id)) is not { } group) { Shell.Notice(L("Ce groupe n’existe plus.", "This group no longer exists.")); return; }
            await Shell.Group.EnterAsync((client, ct) => client.SyncJoinAsync(group.GroupId, ct));
        }
        finally { _groupBusy = false; }
    }
    private const double LatestMinWidth = 180;
    private Control Sized(Control card) { card.Width = PosterWidth; return card; }
    /// <summary>A row of Home: its cards as far apart as the grid's; « Continue watching » holds the banner still while it lies on it.</summary>
    private CardRow MakeRow(CardRow row, bool first)
    {
        row.Cards.Spacing = HomeFront.Gap;
        if (!first) return row;
        // Seen by the pointer between its cards too.
        row.Background = Brushes.Transparent;
        row.PointerEntered += (_, _) => UpdateClock(); row.PointerExited += (_, _) => UpdateClock();
        row.GotFocus += (_, _) => UpdateClock(); row.LostFocus += (_, _) => Dispatcher.UIThread.Post(() => UpdateClock());
        // Its text grows or shrinks (the font once loaded, a name): the texts over it follow.
        row.SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Height - e.PreviousSize.Height) > .5 && ReferenceEquals(row, _continueRow)) PlaceFront(); };
        return row;
    }

    /// <summary>The banner's button that has the keyboard, by its role (« play », « info », « heart », « dot 2 »): none when the keyboard is elsewhere.</summary>
    private string? HeroFocus()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Control focused || !_hero.IsVisualAncestorOf(focused)) return null;
        for (Control? at = focused; at is not null && at != _hero; at = at.Parent as Control)
            if (at.Tag is string role && role.StartsWith("hero ", StringComparison.Ordinal)) return role;
        return null;
    }
    /// <summary>
    /// The banner drawn again (a refresh, a favourite, the next title): the keyboard goes back to the button of the same
    /// role, rather than to the window's top, and couch mode's ring stays on it (M1-3).
    /// </summary>
    private void FocusHero(string role) => Dispatcher.UIThread.Post(() =>
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager is not { } focus || focus.GetFocusedElement() is Control now and not TopLevel && !_hero.IsVisualAncestorOf(now) && now.IsEffectivelyVisible) return;
        if (_hero.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => Equals(x.Tag, role) && x.IsEffectivelyVisible) is { } button) button.Focus(NavigationMethod.Tab);
    }, DispatcherPriority.Loaded);

    /// <summary>For the self-check: a button of the banner by its role.</summary>
    internal Button? HeroButtonForCheck(string role) => _hero.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => Equals(x.Tag, role));

    private void ShowHero(int index, bool animate = true)
    {
        if (Shell.Session is not { } session) return;
        if (HeroFocus() is { } focused) FocusHero(focused);
        _heroText.Children.Clear(); _dots.Children.Clear();
        _hero.IsVisible = _heroItems.Count > 0; PlaceGroupChip();
        if (_heroItems.Count == 0) { _heroImage.Source = null; return; }
        _heroIndex = (index % _heroItems.Count + _heroItems.Count) % _heroItems.Count;
        var item = _heroItems[_heroIndex];
        // Another title: its 6.5 s from the start. The same one drawn again (a refresh of Accueil): its time goes on.
        if (item.Id != _heroShownId) { _heroShownId = item.Id; _heroTime.Reset(); _heroRun.Reset(); _rotate.Stop(); }
        var version = ++_heroVersion;
        if (animate) _heroImage.Opacity = 0;
        _ = LoadHeroArtAsync(session, item, version);

        // Its own line height: a tighter one cuts the letters that go below the line (« g », « p »).
        _heroLogo = null; _heroName = new ClampedText { Text = item.DisplayTitle, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Effect = Ui.ShadowText, Margin = new Thickness(0, -6, 0, HomeFront.UnderName - 6) };
        _heroFacts = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, LineHeight = HomeFront.FactsLine, Height = HomeFront.FactsLine, Foreground = Ui.TextBody, Effect = Ui.ShadowText, Margin = new Thickness(0, 0, 0, HomeFront.UnderFacts) };
        SizeHeroName(); _heroText.Children.Add(_heroName); _heroText.Children.Add(_heroFacts);
        var resume = item.Resumable;
        // An episode (Continuer à regarder) stands for its series: its heart is the series', as on Windows (HeroFavorite_Click).
        var series = ContinueWatching.FavoriteGoesToSeries(item) ? session.ItemAsync(item.SeriesId!) : null;
        bool Favorite() => series is null ? item.UserData.IsFavorite : series.IsCompletedSuccessfully && series.Result.UserData.IsFavorite;
        var heart = Ui.IconButton(Favorite() ? "heart-filled" : "heart", ContinueWatching.FavoriteLabel(series is not null, Favorite()),
            () => _ = series is null ? Shell.SetFavoriteAsync(item, !item.UserData.IsFavorite) : Shell.FavoriteSeriesAsync(series), "icon", 24);
        heart.Width = heart.Height = 46; heart.Tag = "hero heart";
        // A full heart, not only a tint close to white, says the title is a favourite (Windows).
        if (Favorite()) heart.Foreground = _heroTint;
        if (series is { IsCompleted: false }) _ = series.ContinueWith(_ => Dispatcher.UIThread.Post(() =>
        {
            if (version != _heroVersion) return;
            heart.Content = new Icon(Favorite() ? "heart-filled" : "heart", 24); if (Favorite()) heart.Foreground = _heroTint;
            var tip = ContinueWatching.FavoriteLabel(true, Favorite());
            ToolTip.SetTip(heart, tip); Avalonia.Automation.AutomationProperties.SetName(heart, tip);
        }), TaskScheduler.Default);
        var play = Ui.Action(resume ? L("Reprendre", "Resume") : L("Lecture", "Play"), "play", "primary", () => _ = Shell.PlayAsync(item));
        var info = Ui.Action(L("Plus d’infos", "More info"), "info", "", () => Shell.Open(item));
        play.Tag = "hero play"; info.Tag = "hero info"; play.Height = info.Height = HomeFront.Buttons;
        info.Background = Ui.Brush("#9E3B3B3B");
        _heroText.Children.Add(Ui.Row(12, play, info, heart));
        // An episode's genres are its series': read again when Jellyfin sends the series.
        SetHeroFacts(item, series is { IsCompletedSuccessfully: true } ? series.Result : null);
        if (series is { IsCompleted: false }) _ = series.ContinueWith(x => Dispatcher.UIThread.Post(() => { if (version == _heroVersion && x.IsCompletedSuccessfully) SetHeroFacts(item, x.Result); }), TaskScheduler.Default);
        for (var i = 0; i < _heroItems.Count && _heroItems.Count > 1; i++)
        {
            var target = i;
            // Windows' bars (CarouselProgress): those before the title shown full, its own filling with its time, the next ones empty.
            var fill = new Border { CornerRadius = new CornerRadius(2.5), Background = _heroTint, RenderTransformOrigin = new RelativePoint(0, .5, RelativeUnit.Relative), RenderTransform = Fill(i < _heroIndex && Turns || i == _heroIndex ? 1 : 0) };
            if (i == _heroIndex) _heroFill = fill;
            var bar = new Grid { Width = BarWidth, Height = 5, IsHitTestVisible = false, Children = { new Border { CornerRadius = new CornerRadius(2.5), Background = Ui.Brush("#73B2B2B2") }, fill } };
            var dot = new Button { Width = 44, Height = 32, Padding = new Thickness(0), Background = Brushes.Transparent, Content = bar, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Tag = "hero dot " + i };
            // The bar alone, no wash or tooltip under the pointer, as on Windows.
            dot.Classes.Add("bare");
            Avalonia.Automation.AutomationProperties.SetName(dot, L($"Afficher « {_heroItems[i].DisplayTitle} »{(i == _heroIndex ? ", affiché" : "")}", $"Show “{_heroItems[i].DisplayTitle}”{(i == _heroIndex ? ", shown" : "")}"));
            // The pointer is still on the bars: the title chosen stays until it leaves them.
            dot.Click += (_, _) => ShowHero(target);
            _dots.Children.Add(dot);
        }
        if (_heroItems.Count < 2) _heroFill = null;
        UpdateClock(bars: true);
    }
    private async Task LoadHeroArtAsync(Session session, MediaItem item, int version)
    {
        var art = await session.Images.BackdropAsync(item, 1920);
        if (version != _heroVersion) return;
        _heroImage.Source = art; _heroImage.Opacity = art is null ? 0 : 1;
        _ = ShadeHeroAsync(art);
        var tint = ArtworkTint.From(art);
        if (version != _heroVersion) return;
        _heroTint.Color = tint;
        var logo = await session.Images.LogoAsync(item);
        if (version != _heroVersion || logo is null || _heroText.Children.FirstOrDefault() is not TextBlock title) return;
        _heroText.Children[0] = _heroLogo = new Image { Source = DetailPage.Readable(logo), MaxHeight = _place.Logo, MaxWidth = HomeFront.LogoWidth, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, HomeFront.UnderName) };
        Avalonia.Automation.AutomationProperties.SetName(_heroText.Children[0], title.Text ?? "");
    }
}
