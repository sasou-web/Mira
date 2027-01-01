using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    private bool _seasonBusy;
    private IInputElement? _detailOrigin;
    private (string Id, bool Favorite)? _favoriteOverride;
    private MediaItem? _detailNext;
    /// <summary>The open page, apart from its versions: a page read again (Vu) is still the page that was opened.</summary>
    private int _detailPage;
    /// <summary>Its picture and its similar titles arrived: a page read again before then asks for them again.</summary>
    private bool _detailArtDone, _similarDone, _seasonMarkBusy;
    /// <summary>The file of the episode Lecture plays on a series, once asked for: its picture shows in the page (« 1080p »).</summary>
    private (string Id, MediaSource? Source)? _detailFile;
    private List<MediaItem> _similar = [];
    private async void DetailPlay_Click(object sender, RoutedEventArgs e)
    { if (Unseen(_detail)) await PlayUnseenAsync(); else if (DetailTarget() is { } target) await PlayAsync(target, chosen: true); }
    /// <summary>« Depuis le début », beside « Reprendre »: the same title, from its first second (as on Mac and in Mira web).</summary>
    private async void DetailRestart_Click(object sender, RoutedEventArgs e)
    { if (DetailTarget() is { } target) await PlayAsync(target, fromStart: true, chosen: true); }
    /// <summary>What Lecture plays: the film, or the episode the series picks up at.</summary>
    private MediaItem? DetailTarget() => _detailNext is { } next && _detail?.Type == "Series" ? next : _detail;
    private async void CloseDetails_Click(object sender, RoutedEventArgs e) => await BackFromDetailsAsync();
    /// <summary>The title pages left for a similar title, the saga or the studio, to come back to.</summary>
    private readonly TitleTrail _detailTrail = new();
    /// <summary>« Retour » on a title page: the page it was opened from (a similar title…), where it was scrolled; else it closes.</summary>
    private async Task BackFromDetailsAsync()
    {
        if (_detailTrail.Back() is { } page) await ShowDetailsAsync(page.Item, returnTo: page.Offset);
        else await CloseDetailsAsync();
    }
    private async Task CloseDetailsAsync()
    {
        ++_detailVersion; _returnToDetail = null; _detailTrail.Clear();
        await CloseTitleAsync();
        // Another title opened meanwhile.
        if (DetailOverlay.Visibility == Visibility.Visible) return;
        UpdateHeroClock();
        // Back to the card that opened the page, so keyboard users keep their place.
        if (_detailOrigin is UIElement { IsVisible: true } origin) origin.Focus();
        _detailOrigin = null;
    }
    /// <summary>An episode a search found, on its series' page: its season shows, and the page scrolls to it once.</summary>
    private MediaItem? _detailEpisode;
    private bool _detailEpisodeShown;
    /// <summary>The page's version whose keyboard the episode a search found took (<see cref="HoldFoundEpisode"/>).</summary>
    private int _detailFocusTaken = -1;
    /// <summary>A search found that episode: « YOUR SEARCH » on its tile, never from the player, a group or a sync's « See ».</summary>
    private bool _detailEpisodeFound;
    /// <summary>Something of the page (its details, its episodes, its similar titles) found Jellyfin silent: read again as it answers.</summary>
    private bool _detailMissed;
    /// <param name="atEpisode">The series' page opened at this episode.</param>
    /// <param name="found">A search found it.</param>
    /// <param name="returnTo">Coming back to this page with « Retour » (<see cref="_detailTrail"/>): scrolled back there once it is drawn.</param>
    private async Task ShowDetailsAsync(MediaItem item, MediaItem? atEpisode = null, double? returnTo = null, bool found = false)
    {
        // From here to the page's first frame, the window's thread is held: measured from its start (MIRA_FRAME_PROBE).
        if (DetailOverlay.Visibility != Visibility.Visible) FrameProbe.Begin("title opening", 1400);
        EndTitle(); EndSummary();
        // A result opened from Recherche: its words kept among the recent searches.
        if (DetailOverlay.Visibility != Visibility.Visible) RememberSearch();
        var version = ++_detailVersion; var page = ++_detailPage; (_detailEpisode, _detailEpisodeShown, _detailEpisodeFound, _detailMissed) = (atEpisode, false, found, false);
        var previewArt = _hoverCard?.Item.Id == item.Id ? _hoverCard.ImageSource : null;
        var left = returnTo is null ? null : _detail;
        if (DetailOverlay.Visibility != Visibility.Visible) _detailOrigin = Keyboard.FocusedElement;
        // A page opened from the open one (similar title, saga, studio) keeps it to come back to; a page opened anew starts the trail again.
        if (returnTo is null)
        {
            if (DetailOverlay.Visibility == Visibility.Visible && DetailOverlay.IsHitTestVisible && _detail is { } current) _detailTrail.Leave(current, DetailScroll.VerticalOffset, item);
            else _detailTrail.Clear();
        }
        // Pictures of cards hovered before and not fetched yet: dropped, this page's backdrop and logo go first.
        ClosePreview(); _images?.DropWarming();
        // Its details already there (its card hovered): the page is written once, not twice before its words come.
        var known = !Unseen(item) && _metadata?.ItemAsync(item.Id) is { IsCompletedSuccessfully: true } answer ? answer.Result : item;
        _detail = known; _detailSettled = null; _overview = ""; _episodes = []; _detailNext = null; _detailFile = null; _favoriteOverride = null; _similar = []; _saga = null; _sagaPlaced = false; _studioTitles = null;
        _detailArtDone = _similarDone = false; _detailSize = null; _episodeSizes = null; _episodeMeta.Clear();
        SimilarCards.Children.Clear(); SimilarSection.Visibility = Visibility.Collapsed; SagaCards.Children.Clear(); SagaSection.Visibility = Visibility.Collapsed;
        SagaScroll.ScrollToHorizontalOffset(0); StudioScroll.ScrollToHorizontalOffset(0); SimilarScroll.ScrollToHorizontalOffset(0);
        StudioCards.Children.Clear(); StudioSection.Visibility = Visibility.Collapsed; HideSeasonTools();
        _extras = []; _extrasOpen.Clear(); ExtrasCards.Children.Clear(); ExtrasSection.Visibility = Visibility.Collapsed;
        // Over Settings or Help (a notification, the mini player's title): the page is what was asked for.
        AutoSaveSettings(); _ = Motion.HideAsync(SettingsOverlay); _ = Motion.HideAsync(GuideOverlay); SmoothScroll.Jump(DetailScroll);
        DetailBackdropPrevious.Source = null; DetailLogo.Source = null; DetailLogo.Visibility = Visibility.Collapsed; DetailTitle.Visibility = Visibility.Visible;
        WaitForDetailLogo(item);
        // Never black while the backdrop comes: the banner's own picture, else Jellyfin's BlurHash of the backdrop, which
        // the backdrop then fades over (2026-11-18: the page opened black, its picture 0.5 s later).
        var heroArt = _hero?.Id == item.Id || _hero?.SeriesId == item.Id ? HeroImage.Source : null;
        SetDetailBackdrop(heroArt ?? DetailBlur(item) ?? previewArt, animate: false);
        if (_demo) SetDetailBackdrop(DemoLibrary.Artwork(Math.Max(0, _catalog.Items.FindIndex(x => x.Id == item.Id)), true), animate: false);
        using (FrameProbe.Time("title: its words")) RenderDetailText(known);
        EpisodesPanel.Children.Clear(); _seriesVirtuals = []; _shelfOpen.Clear(); _episodesRead = false;
        _coming = []; ShowComingLine();
        _seasonBusy = true; SeasonSelector.Items.Clear(); _seasonBusy = false; _ = ShowAnimeLineAsync();
        // The previous series' seasons go with it (its pills stayed under a film's buttons); this one's come with its episodes (FillSeasons).
        _tiles.Clear(); ForgetEpisodeTiles(); FillSeasonPills([]);
        EpisodesHead.Visibility = item.Type == "Series" ? Visibility.Visible : Visibility.Collapsed; EpisodeHeading.Visibility = Visibility.Collapsed;
        // The facts and the cast after a series' episodes, a little apart from them.
        EpisodesPanel.Margin = new Thickness(0, 0, 0, item.Type == "Series" ? 30 : 0);
        if (item.Type == "Series") ShowEpisodeShapes();
        // From a page already there (a similar title, the saga, Retour): its content fades in over the page's black, not the
        // whole page from 0, which let the library show through it for 300 ms (audit, 2026-11-19).
        if (DetailOverlay.Visibility == Visibility.Visible && DetailOverlay.IsHitTestVisible) Motion.Reveal(DetailScroll, Motion.Slow, 14);
        else OpenTitle();
        UpdateHeroClock();
        // Focus moves into the page: Enter plays, Tab stays inside, Escape goes back.
        // Not when the episode a search found already took it (HoldFoundEpisode): « Resume » would scroll the page back to its top.
        _ = Dispatcher.BeginInvoke(() => { if (version == _detailVersion && _detailFocusTaken != version) DetailPlay.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
        var tasks = new List<Task>();
        var unseen = Unseen(item);
        if (_images is not null && !unseen) { tasks.Add(LoadDetailBackdropAsync(item, version)); tasks.Add(LoadDetailLogoAsync(item, version)); }
        if (unseen) tasks.Add(ShowUnseenAsync(item, version));
        else if (_metadata is not null)
        {
            tasks.Add(LoadDetailMetadataAsync(item, version));
            if (item.Type == "Series") { tasks.Add(LoadDetailEpisodesAsync(item, version)); tasks.Add(LoadCalendarAsync(item, version)); }
            tasks.Add(LoadSimilarAsync(item, version));
        }
        else if (_demo)
        {
            if (item.Type == "Series") { EpisodesPanel.Children.Clear(); EpisodesPanel.Children.Add(new TextBlock { Text = L("Les épisodes de ta bibliothèque apparaîtront ici après connexion à Jellyfin.", "The episodes of your library will show here once you’re connected to Jellyfin."), Foreground = Palette.Get("Muted"), TextWrapping = TextWrapping.Wrap }); }
            _similar = (_demoItems ?? DemoLibrary.Items()).Where(x => x.Id != item.Id && x.Genres.Intersect(item.Genres).Any()).ToList(); RenderSimilar();
        }
        await Task.WhenAll(tasks);
        // Still this page (a click on Vu meanwhile reads it again, under a new version): back to where it was scrolled.
        if (returnTo is { } offset && page == _detailPage) await Dispatcher.InvokeAsync(() => ReturnToPlace(_detailVersion, offset, left), System.Windows.Threading.DispatcherPriority.Loaded);
    }
    /// <summary>
    /// A title's page written and laid out once out of sight, while nothing happens: its templates, and the shades of a
    /// series' and a film's picture at the window's size, made then and not at the click that opens the first title, which
    /// waited for them (ten times what the next pages take).
    /// </summary>
    private async Task RehearseDetailAsync()
    {
        // The library just came: whatever still moves there ends first.
        await Task.Delay(1000);
        foreach (var kind in new[] { "Series", "Movie" })
        {
            await Dispatcher.InvokeAsync(() => Rehearse(kind), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        void Rehearse(string kind)
        {
            // A page opened meanwhile, or a window not there yet (Mira started at sign-in): nothing left, or nothing to size it by.
            if (_detail is not null || DetailOverlay.Visibility != Visibility.Collapsed || !IsVisible || WindowState == WindowState.Minimized) return;
            DetailOverlay.Visibility = Visibility.Hidden;
            try
            {
                // Nobody's title, that Jellyfin has not (Unseen): nothing is asked for it.
                _detail = new MediaItem
                {
                    Type = kind, Name = "Mira", Overview = "Mira", Genres = ["Mira"], RunTimeTicks = TimeSpan.TicksPerHour, ProductionYear = 2026,
                    People = [new PersonInfo { Name = "Mira", Type = "Actor" }], Coming = new(null, "Mira", null, [])
                };
                if (kind == "Series") ShapeDetailFront(); else RenderDetailText(_detail);
                DetailOverlay.UpdateLayout();
            }
            finally { DetailOverlay.Visibility = Visibility.Collapsed; _detail = null; _overview = ""; }
        }
    }
    /// <summary>
    /// Back on a page left for another: where it was scrolled, and the keyboard on the card that was opened from it
    /// (Enter would open it again). Neither if the person already moved while the rows came in.
    /// </summary>
    private void ReturnToPlace(int version, double offset, MediaItem? left)
    {
        if (version != _detailVersion || DetailOverlay.Visibility != Visibility.Visible) return;
        if (DetailScroll.VerticalOffset < 1 && offset > 0) { SmoothScroll.Jump(DetailScroll, offset); DetailScroll.UpdateLayout(); }
        if (left is null || !ReferenceEquals(Keyboard.FocusedElement, DetailPlay) || !Accessible.ByKeys) return;
        var card = SagaCards.Children.OfType<MediaCard>().Concat(StudioCards.Children.OfType<MediaCard>()).Concat(SimilarCards.Children.OfType<MediaCard>())
            .FirstOrDefault(x => x.Item.Id == left.Id || x.Item.Id == left.SeriesId);
        card?.Focus();
    }
    /// <summary>
    /// Jellyfin said something changed (a film stopped on the iPhone, an episode that arrived) under an open title page or
    /// collection: read again and drawn where it is when what it shows did. Left as it was, « Resume » went on from the
    /// minute of the evening before and sent it to Jellyfin over the iPhone's (B1-5). Left alone when nothing it shows
    /// changed: Jellyfin speaks for the whole library, and a page being read must not blink for another title.
    /// </summary>
    private async Task RefreshOpenPageAsync()
    {
        if (_metadata is not { } metadata || _client is not { } client) return;
        List<MediaItem> Placed(List<MediaItem> titles) { if (_store is { } store) TryCache(() => store.ApplyLocalProgress(titles)); return titles; }
        try
        {
            if (DetailOverlay.Visibility == Visibility.Visible && _detail is { } item && !Unseen(item) && (item.Type != "Series" || _episodesRead))
            {
                var version = _detailVersion;
                var full = await metadata.ItemAsync(item.Id);
                var episodes = item.Type == "Series" ? await metadata.EpisodesAsync(item.Id) : null;
                var read = episodes is null ? [] : _catalog.WithoutTrashed(episodes.Items); await Task.Run(() => Placed(read));
                // The page left, or already read again for a gesture of the person.
                if (version == _detailVersion && _detail is { } shown && !_playing
                    && LastPlace.Marks([full, .. read]) != LastPlace.Marks(episodes is null ? [shown] : [shown, .. _episodes])) await RefreshDetailAsync(read: true);
            }
            // Its cards being put in order: what the person is doing first.
            if (ShelfOverlay.Visibility == Visibility.Visible && _shelfBox is { } box && !_shelfEditing)
            {
                var version = _shelfVersion;
                var titles = _catalog.WithoutTrashed(await client.CollectionTitlesAsync(box.Id, _connectionLifetime.Token)); await Task.Run(() => Placed(titles));
                if (version != _shelfVersion || _shelfEditing || _playing || LastPlace.Marks(titles) == LastPlace.Marks(_shelfTitles)) return;
                // The keyboard back on its title's card, drawn again.
                var held = ShelfCards.Children.OfType<MediaCard>().FirstOrDefault(x => x.IsKeyboardFocusWithin)?.Item.Id;
                await RefreshShelfAsync();
                if (held is not null && ShelfCards.Children.OfType<MediaCard>().FirstOrDefault(x => x.Item.Id == held) is { } card) card.Focus();
            }
        }
        // Not asked by anyone: nothing to say, the page stays as it was.
        catch (Exception ex) when (IsExpected(ex)) { }
    }
    /// <summary>Reloads progress and watched marks of the open page (after playback) without moving it.</summary>
    /// <param name="read">Jellyfin's answers were just asked for (<see cref="RefreshOpenPageAsync"/>): those serve.</param>
    private async Task RefreshDetailAsync(bool read = false)
    {
        if (_detail is not { } item || DetailOverlay.Visibility != Visibility.Visible || Unseen(item)) return;
        var version = ++_detailVersion; _detailMissed = false; if (!read) _metadata?.Clear();
        if (_metadata is null) { RenderDetailText(item); if (_episodes.Count > 0) RenderEpisodes(); return; }
        var tasks = new List<Task> { LoadDetailMetadataAsync(item, version) };
        if (item.Type == "Series") { tasks.Add(LoadDetailEpisodesAsync(item, version)); tasks.Add(LoadCalendarAsync(item, version)); }
        // What the page's opening was still waiting for, which this new version would drop: its picture would stay a blur,
        // « Titres similaires » never come (a click on Vu in the page's first second).
        if (_images is not null && !_detailArtDone) { tasks.Add(LoadDetailBackdropAsync(item, version)); tasks.Add(LoadDetailLogoAsync(item, version)); }
        if (!_similarDone) tasks.Add(LoadSimilarAsync(item, version));
        await Task.WhenAll(tasks);
    }
    /// <summary>Its logo from Jellyfin in place of its name, when it has one of its own (a film's, a series').</summary>
    private async Task LoadDetailLogoAsync(MediaItem item, int version)
    {
        if (_images is not { } cache || !item.ImageTags.ContainsKey("Logo") || DetailLogo.Source is not null) return;
        var request = cache.LogoAsync(item);
        // Already decoded (the card was hovered, or the page seen before): there at once, no fade.
        var ready = request.IsCompleted;
        var logo = await request;
        // Its name already shown (the logo came after DetailLogoWait): it stays, never replaced under the reader's eyes.
        if (version != _detailVersion || DetailLogo.Source is not null || _detailNameShown) return;
        if (logo is null) { ShowDetailTitle(item.Id); return; }
        // A logo too dark for the black veils under it: its nearly black parts lightened, their colour kept.
        if (DarkLogo(logo)) logo = LiftedLogo(logo);
        DetailLogo.Source = logo; AutomationProperties.SetName(DetailLogo, item.DisplayTitle);
        DetailLogo.Visibility = Visibility.Visible; DetailTitle.Visibility = Visibility.Collapsed;
        Motion.Fade(DetailLogo, 1, ready ? 0 : 320, ready ? null : 0, Motion.Soft); LaySummary();
    }
    /// <summary>How long a title with a logo keeps its place empty before its name shows instead.</summary>
    private const int DetailLogoWait = 700;
    /// <summary>
    /// A title with a logo keeps its name hidden while the logo comes, its place kept (the text sits on the bottom of the
    /// picture: nothing under it moves); never its name first, then the logo over it (2026-11-18, ogsas's video). The name
    /// after <see cref="DetailLogoWait"/> without the logo, or at once when Jellyfin has none.
    /// </summary>
    private void WaitForDetailLogo(MediaItem item)
    {
        var waits = _images is not null && item.ImageTags.ContainsKey("Logo");
        _detailNameShown = !waits;
        DetailTitle.BeginAnimation(OpacityProperty, null); DetailTitle.Opacity = waits ? 0 : 1;
        if (waits) _ = ShowDetailTitleLaterAsync(item.Id);
    }
    private async Task ShowDetailTitleLaterAsync(string id) { await Task.Delay(DetailLogoWait); ShowDetailTitle(id); }
    private void ShowDetailTitle(string id)
    {
        if (_detail?.Id != id || DetailLogo.Source is not null || DetailTitle.Opacity >= 1) return;
        _detailNameShown = true;
        Motion.Fade(DetailTitle, 1, Motion.Normal);
    }
    /// <summary>The open page shows its name in place of its logo: a logo that comes later is not put over it.</summary>
    private bool _detailNameShown;
    /// <summary>Jellyfin's BlurHash of the page's backdrop, drawn at once: null without one.</summary>
    private static ImageSource? DetailBlur(MediaItem item) =>
        BlurHash.Of(item, Artwork.Backdrop(item, ownPage: true)) is { } hash ? MediaCard.Blur(hash, 16 / 9d) : null;
    /// <summary>
    /// The picture as tall as the window but 68 px for a film, what its first row of episodes leaves for a series
    /// (<see cref="LaySeries"/>), the whole window for an episode; never shorter than what sits on it (a narrow
    /// window).
    /// </summary>
    private void SizeDetailHero()
    {
        if (SeriesPage) { LaySeries(); return; }
        var view = DetailScroll.ActualHeight > 0 ? DetailScroll.ActualHeight : LayoutHeight;
        // A film's picture stops 68 px short of the window, for the next section's title to show (« La une », 2026-12-10).
        var wanted = FilmPage ? Math.Max(470, view - FilmFront.PeekHeight) : Math.Max(470, view);
        DetailHero.Height = Math.Max(wanted, DetailHeroText.ActualHeight + DetailHeroText.Margin.Bottom + 110);
    }
    private void DetailScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged || SeriesPage) SizeDetailHero();
        // A wider or narrower page (the window, couch mode's zoom): the summary may now fit, or no longer; a film's
        // right column may come or go, its shade measured again.
        if (e.WidthChanged) ShowOverviewMore();
        if (FilmPage) ShapeDetailFront(); else if (e.WidthChanged) SizePlainName();
        ScaleBackdrop(); MeasureShade(); LaySummary();
    }
    /// <summary>The shade under the window's buttons: what the picture needs at the top, whole once the page has gone 160 px down (MainWindow.ButtonsShade.cs).</summary>
    /// <remarks>Tiles of episodes may now be near the screen: their stills asked (<see cref="LoadVisibleStills"/>).</remarks>
    private void DetailScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        ShowTopShade(DetailHero);
        if (e.VerticalChange != 0 || e.ViewportHeightChange != 0 || e.ExtentHeightChange != 0) ScheduleStills();
    }
    private void DetailHeroText_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.HeightChanged) return;
        SizeDetailHero();
        // A narrow film page: the shade under its summary goes with it.
        if (FilmPage && !FilmColumn) MeasureShade();
    }
    /// <summary>An episode's summary: three lines; a film's under its facts (a window too narrow for its right column), two.</summary>
    private double OverviewClamp => (FilmPage ? 2 : 3) * DetailOverview.LineHeight;
    /// <summary>A film's summary in its right column: four lines.</summary>
    private double AsideClamp => 4 * DetailAsideOverview.LineHeight;
    /// <summary>
    /// « Lire la suite » only when the three lines cut the summary: the whole text measured at the width it has, as the
    /// iPhone's ClampedText does (2026-12-02: a short summary in two paragraphs was cut without it, a long one that fit
    /// got a button that changed nothing). It opens the card (<see cref="OpenSummary"/>).
    /// </summary>
    private void ShowOverviewMore()
    {
        // A series' says it at the end of its second line (DrawSeriesSummary).
        if (SeriesPage) { DetailOverviewMore.Visibility = DetailAsideMore.Visibility = Visibility.Collapsed; return; }
        if (DetailOverview.Parent is not FrameworkElement host || host.ActualWidth < 1) { ShowOverviewMoreLater(); return; }
        var width = Math.Min(DetailOverview.MaxWidth, host.ActualWidth - DetailOverview.Margin.Left - DetailOverview.Margin.Right);
        var whole = new TextBlock
        {
            Text = _overview, TextWrapping = DetailOverview.TextWrapping, FontFamily = DetailOverview.FontFamily, FontSize = DetailOverview.FontSize, FontWeight = DetailOverview.FontWeight,
            FontStyle = DetailOverview.FontStyle, FontStretch = DetailOverview.FontStretch, LineHeight = DetailOverview.LineHeight, LineStackingStrategy = DetailOverview.LineStackingStrategy,
        };
        whole.Measure(new Size(Math.Max(1, width), double.PositiveInfinity));
        DetailOverviewMore.Visibility = DetailOverview.Visibility == Visibility.Visible && whole.DesiredSize.Height > OverviewClamp + 1 ? Visibility.Visible : Visibility.Collapsed;
        // A film's right column: its four lines, measured the same way.
        whole.Measure(new Size(DetailAside.Width, double.PositiveInfinity));
        DetailAsideMore.Visibility = DetailAside.Visibility == Visibility.Visible && whole.DesiredSize.Height > AsideClamp + 1 ? Visibility.Visible : Visibility.Collapsed;
        MarkSummary();
    }
    private bool _overviewMoreWaiting;
    /// <summary>A page not laid out yet (opening): measured once it is.</summary>
    private void ShowOverviewMoreLater()
    {
        if (_overviewMoreWaiting) return;
        _overviewMoreWaiting = true;
        _ = Dispatcher.BeginInvoke(() => { _overviewMoreWaiting = false; if (DetailOverview.Parent is FrameworkElement { ActualWidth: >= 1 }) ShowOverviewMore(); }, DispatcherPriority.Loaded);
    }
    /// <summary>The open page's whole summary.</summary>
    private string _overview = "";
    private static string ReadMore => L("Lire la suite", "Read more");
    /// <summary>New artwork fades in over the previous one instead of flashing through black.</summary>
    private void SetDetailBackdrop(ImageSource? image, bool animate)
    {
        if (ReferenceEquals(DetailBackdrop.Source, image)) return;
        var previous = DetailBackdrop.Source; DetailBackdrop.Source = image;
        ScaleBackdrop();
        if (!animate || previous is null && image is null) { Motion.Fade(DetailBackdrop, 1, 0); MeasureShade(); DoseButtons(DetailHero); return; }
        DetailBackdropPrevious.Source = previous;
        Motion.Fade(DetailBackdrop, 1, Motion.Banner, 0, Motion.Soft);
        // The shade under its text dosed for this picture, with its fade.
        MeasureShade(fade: true); DoseButtons(DetailHero);
    }
    private async Task LoadDetailBackdropAsync(MediaItem item, int version)
    {
        if (_images is not { } cache) return;
        var request = cache.PageBackdropAsync(item);
        // Already decoded (seen a moment ago): the page opens on it, without a fade from its blur.
        var ready = request.IsCompleted;
        // To download: a small one first (640 px, quick), over the blur, until the whole one sharpens it.
        if (!ready && !await cache.PageBackdropKeptAsync(item))
        {
            var preview = cache.PageBackdropPreviewAsync(item);
            await Task.WhenAny(request, preview);
            if (!request.IsCompleted && await preview is { } small && version == _detailVersion && !request.IsCompleted) SetDetailBackdrop(small, animate: true);
        }
        var bitmap = await request;
        if (version != _detailVersion) return;
        // None came though it has one (Jellyfin silent): asked again with the rest of the page.
        _detailArtDone = bitmap is not null || Artwork.Backdrop(item, ownPage: true).ItemId.Length == 0;
        if (bitmap is not null) SetDetailBackdrop(bitmap, animate: !ready);
    }
    private async Task LoadDetailMetadataAsync(MediaItem item, int version)
    {
        try
        {
            var full = await _metadata!.ItemAsync(item.Id); if (version != _detailVersion) return;
            // A favourite toggled while this request was in flight wins over the older server answer.
            if (_favoriteOverride is { } pending && pending.Id == full.Id) full.UserData.IsFavorite = pending.Favorite;
            if (!ReferenceEquals(_detail, full)) { _detail = full; RenderDetailText(full); }
            UpdateDetailPlayLabel();
            _ = LoadDetailLogoAsync(full, version);
            if (full.Type != "Series") _ = LoadDetailSizeAsync(full, version);
            await Task.WhenAll(LoadExtrasAsync(full, version), LoadStudioTitlesAsync(full, version));
        }
        catch (Exception ex) when (IsExpected(ex)) { if (version == _detailVersion) { _detailMissed |= Unanswered(ex); SetError(Friendly(ex)); } }
    }
    /// <summary>A film's « Bonus » row (making-of, deleted scenes), played from their card; a series' bonus behind its pill « Extras ». Optional, as the similar titles.</summary>
    private async Task LoadExtrasAsync(MediaItem item, int version)
    {
        var extras = new List<MediaItem>();
        if (item.SpecialFeatureCount is > 0 && _client is { } client)
        {
            try { extras = await client.ExtrasAsync(item.Id); }
            catch (Exception ex) when (IsExpected(ex)) { }
            if (version != _detailVersion) return;
        }
        _extras = extras;
        ExtrasCards.Children.Clear();
        // A series' bonus: the pill « Extras » after its seasons (MainWindow.SeriesExtras.cs), no row under its facts.
        if (item.Type == "Series")
        {
            ExtrasSection.Visibility = Visibility.Collapsed; SimilarSection.Margin = new Thickness(0, 36, 0, 0);
            if (_episodesRead && extras.Count > 0) { FillSeasons(); RenderEpisodes(); }
            return;
        }
        foreach (var extra in extras)
        {
            var card = new MediaCard(extra, true, 0, _settings, _demo);
            card.Click += async (_, _) => await PlayAsync(extra, chosen: true);
            card.HoverEntered += x => x.SetHover(true); card.FocusEntered += x => x.SetHover(true); card.HoverLeft += x => x.SetHover(false);
            ExtrasCards.Children.Add(card); _ = card.LoadImageAsync(_images, true);
        }
        ExtrasSection.Margin = new Thickness(0, 0, 0, 36);
        ExtrasSection.Visibility = extras.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SimilarSection.Margin = new Thickness(0);
    }
    private List<MediaItem> _extras = [];
    /// <summary>« Du même studio · Studio Ghibli »: its studio's other titles, those of its saga's row left out when drawn.</summary>
    private (StudioInfo Studio, List<MediaItem> Items)? _studioTitles;
    private async Task LoadStudioTitlesAsync(MediaItem item, int version)
    {
        if (_client is not { } client || item.Studios.Count == 0) return;
        try
        {
            var found = await client.StudioTitlesAsync(item, new HashSet<string>());
            if (version != _detailVersion || found is not { } titles) return;
            if (_store is { } store) { await Task.Run(() => store.ApplyLocalProgress(titles.Items)); if (version != _detailVersion) return; }
            _studioTitles = titles; RenderSimilar();
        }
        // Optional, as the similar titles: without an answer the page is complete as it is.
        catch (Exception ex) when (IsExpected(ex)) { }
    }
    private async void StudioAll_Click(object sender, RoutedEventArgs e)
    { if (_studioTitles is { Studio.Id: { } id } titles) await ShowStudioAsync(id, titles.Studio.Name); }
    private async Task LoadDetailEpisodesAsync(MediaItem item, int version)
    {
        try
        {
            var result = await _metadata!.EpisodesAsync(item.Id);
            var next = _client is { } client ? await NextEpisodeAsync(client, item.Id) : null;
            if (version != _detailVersion) return;
            // Put in the Recycle Bin from Mira a moment ago: Jellyfin lists them until its folder monitor has seen it,
            // a few minutes (4 for two seasons of JoJo, 2026-11-19), and the page would bring them back meanwhile.
            _episodes = _catalog.WithoutTrashed(result.Items);
            var trashedSeasons = result.Items.Select(x => x.ParentIndexNumber).Distinct().Count() - _episodes.Select(x => x.ParentIndexNumber).Distinct().Count();
            if (trashedSeasons > 0 && _detail is { Type: "Series", ChildCount: > 0 } series && series.Id == item.Id) _detail = series with { ChildCount = Math.Max(0, series.ChildCount.Value - trashedSeasons) };
            if (next is not null && _catalog.WithoutTrashed([next]).Count == 0) next = null;
            if (_store is { } store) { var episodes = _episodes; await Task.Run(() => store.ApplyLocalProgress(episodes)); if (version != _detailVersion) return; }
            _detailNext = next is null ? null : _episodes.FirstOrDefault(x => x.Id == next.Id) ?? next;
            UpdateDetailPlayLabel();
            _episodesRead = true; FillSeasons();
            RenderEpisodes(); UpdateDetailPlayLabel(); RenderDetailMeta(); ShowOfflineButton();
            // The relay most often answered before the episodes were there to say what comes (ShowMissingDownloadsAsync): what
            // they show now is followed from here, or its percent stayed the one of the page's opening (Dell, 2026-12-25).
            WatchMissing();
            _ = LoadEpisodeSizesAsync(item, version);
            if (_detailNext is { } target && _detailFile?.Id != target.Id) await LoadDetailFileAsync(target, version);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (version != _detailVersion) return;
            _detailMissed |= Unanswered(ex);
            EpisodesPanel.Children.Clear(); EpisodeHeading.Text = EpisodeTiles.Heading(0, 0); EpisodeHeading.Visibility = SeasonStrip.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            EpisodesPanel.Children.Add(new TextBlock { Text = Friendly(ex), Foreground = Palette.Get("Danger"), TextWrapping = TextWrapping.Wrap });
            var retry = new Button { Content = L("Réessayer", "Try again"), Style = (Style)FindResource("Quiet"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            // The whole page: its cast, its studio, its picture and its similar titles found Jellyfin silent too.
            retry.Click += async (_, _) => { ShowEpisodeShapes(); await RefreshDetailAsync(); };
            EpisodesPanel.Children.Add(retry);
        }
    }
    private async Task LoadDetailFileAsync(MediaItem episode, int version)
    {
        try
        {
            var full = await _metadata!.ItemAsync(episode.Id); if (version != _detailVersion) return;
            _detailFile = (episode.Id, full.OwnSource); RenderDetailMeta();
        }
        // Only a detail of the page: without it, the rest is complete.
        catch (Exception ex) when (IsExpected(ex)) { }
    }
    /// <summary>
    /// The room the title takes on the server (TitleStorage), in the line of facts once Jellyfin answered: never waited
    /// for, kept for the next time (TitleSizes).
    /// </summary>
    private long? _detailSize;
    /// <summary>A series' episodes' sizes by id, once known: the series' total, the season's at the head of its « ⋮ », each tile's.</summary>
    private Dictionary<string, long>? _episodeSizes;
    /// <summary>The line under each tile's title, said again with its size when the sizes arrive (the grid is not redrawn).</summary>
    private readonly Dictionary<string, (TextBlock Text, MediaItem Episode)> _episodeMeta = [];
    private async Task LoadDetailSizeAsync(MediaItem item, int version)
    {
        if (_sizes is not { } sizes) return;
        try
        {
            var size = await sizes.FilmAsync(item);
            if (version != _detailVersion || _detail?.Id != item.Id) return;
            _detailSize = size; RenderDetailMeta();
        }
        // Only a detail of the page: without it, the rest is complete.
        catch (Exception ex) when (IsExpected(ex)) { }
    }
    private async Task LoadEpisodeSizesAsync(MediaItem series, int version)
    {
        if (_sizes is not { } sizes) return;
        try
        {
            var found = await sizes.EpisodesAsync(series.Id, _episodes.Count);
            if (version != _detailVersion || _detail?.Id != series.Id) return;
            _episodeSizes = found; _detailSize = TitleStorage.Sum(_episodes, found); RenderDetailMeta();
            ShowSeasonMore();
            var today = EpisodeCalendar.Today();
            foreach (var (text, episode) in _episodeMeta.Values) text.Text = EpisodeTiles.Meta(episode, today, found.TryGetValue(episode.Id, out var size) ? size : null);
        }
        catch (Exception ex) when (IsExpected(ex)) { }
    }
    /// <summary>
    /// The collection's row, then the similar titles: a title of the collection is not shown again among them. Optional:
    /// without an answer the page is complete as it is.
    /// </summary>
    private async Task LoadSimilarAsync(MediaItem item, int version)
    {
        var saga = await CollectionRowAsync(item);
        if (version != _detailVersion) return;
        try
        {
            var result = await _metadata!.SimilarAsync(item.Id); if (version != _detailVersion) return;
            var similar = result.Items.Where(x => x.Id != item.Id && saga?.Items.Any(s => s.Id == x.Id) != true).ToList();
            if (_store is { } store) { await Task.Run(() => { if (saga is not null) store.ApplyLocalProgress(saga.Items); store.ApplyLocalProgress(similar); }); if (version != _detailVersion) return; }
            _similar = similar; _saga = saga; _similarDone = true; RenderSimilar();
        }
        catch (Exception ex) when (IsExpected(ex)) { if (version == _detailVersion) { _similarDone = !Unanswered(ex); _detailMissed |= !_similarDone; if (saga is not null) { _saga = saga; RenderSimilar(); } } }
    }
    /// <summary>
    /// The collection of a film or a series (CollectionShelf.RowOf): the one the library groups it under, with its titles,
    /// without asking; else the one Jellyfin names (none before 12.1). All its titles in the order chosen on its page, this one at its place.
    /// </summary>
    private async Task<Mira.Core.CollectionRow?> CollectionRowAsync(MediaItem item)
    {
        if (item.Type is not ("Movie" or "Series")) return null;
        var known = _grouping is { } grouping && ReferenceEquals(grouping.Client, _client) ? grouping.Choices : null;
        var grouped = _catalog.Grouping.Of(item.Id);
        Saga? asked = null;
        if (grouped is null)
        {
            try { asked = await _metadata!.SagaAsync(item.Id); }
            catch (Exception ex) when (IsExpected(ex)) { }
            if (asked is null) return null;
        }
        if (known is null && !_demo && _client is { } client)
        {
            // The order alone: without it, the order they came out.
            try { known = await client.ShelfChoicesAsync(_connectionLifetime.Token); }
            catch (Exception ex) when (ex is OperationCanceledException || IsExpected(ex)) { }
        }
        var row = CollectionShelf.RowOf(item.Id, grouped, asked, known);
        // The collection's page then opens with its titles at once when the library knows them.
        return grouped is { } shelf && row is not null ? row with { Box = CollectionShelf.Card(shelf) } : row;
    }
    /// <summary>« See all », or the row's name: the collection's page, its titles in the order chosen there.</summary>
    private async void SagaAll_Click(object sender, RoutedEventArgs e)
    { if (_saga is { } saga) await ShowShelfAsync(saga.Box with { Type = "BoxSet" }); }
    private Mira.Core.CollectionRow? _saga;
    /// <summary>The collection's row opened once on this page's title (a title before it): not again when it is drawn again.</summary>
    private bool _sagaPlaced;
    /// <summary>
    /// The collection's row, the studio's and the similar titles': posters sized like the library grid, as many across as
    /// the page is wide, the rest a glide away (the arrows of Home's rows, the keyboard, couch mode).
    /// </summary>
    private void RenderSimilar()
    {
        PrepareDetailRows();
        var available = EpisodesPanel.ActualWidth > 200 ? EpisodesPanel.ActualWidth : Math.Max(600, DetailScroll.ActualWidth - 100);
        var (columns, width) = PosterLayout(available);
        FillSaga(width);
        SagaSection.Visibility = SagaCards.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Fill(StudioCards, _studioTitles?.Items.Where(x => _saga is null || _saga.Items.All(s => s.Id != x.Id)).ToList() ?? []);
        StudioTitle.Text = _studioTitles is { } studio ? L($"Du même studio · {studio.Studio.Name}", $"More from {studio.Studio.Name}") : "";
        StudioSection.Visibility = StudioCards.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Fill(SimilarCards, _similar);
        SimilarSection.Margin = new Thickness(0, _detail?.Type == "Series" ? 36 : 0, 0, 0);
        SimilarSection.Visibility = SimilarCards.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _similarColumns = columns;
        void Fill(Panel cards, List<MediaItem> items)
        {
            cards.Children.Clear();
            foreach (var (shown, index) in items.Select((x, i) => (x, i)))
            {
                var card = new MediaCard(shown, false, _demo ? Math.Max(0, (_demoItems ?? []).FindIndex(x => x.Id == shown.Id)) : index, _settings, _demo);
                card.Resize(width);
                card.Click += async (_, _) => await ShowDetailsAsync(shown);
                // The library's hover tracking stops under an open page: these cards light up on their own.
                card.HoverEntered += x => x.SetHover(true); card.FocusEntered += x => x.SetHover(true); card.HoverLeft += x => x.SetHover(false);
                card.ContextMenu = CardMenu(card, false);
                cards.Children.Add(card); _ = card.LoadImageAsync(_images, false);
            }
        }
    }
    /// <summary>
    /// The collection's row (point 7, mock-up A « The row in order »): the whole collection with its page's numbered cards,
    /// this title at its place under « THIS TITLE », a card that does not open; « Miyazaki · 4 of 9 » over it; opened on
    /// the title, one before it.
    /// </summary>
    private void FillSaga(double width)
    {
        SagaCards.Children.Clear(); SagaTitle.Inlines.Clear(); SagaTitle.ToolTip = L("Voir la collection", "View collection");
        if (_saga is not { } row) return;
        SagaTitle.Inlines.Add(new Run(row.Name));
        if (row.Place.Length > 0) SagaTitle.Inlines.Add(new Run("  ·  " + row.Place) { Foreground = Palette.Get("Muted"), FontWeight = FontWeights.Normal });
        AutomationProperties.SetName(SagaTitle, row.Said);
        var upNext = row.UpNext;
        for (var i = 0; i < row.Items.Count; i++)
        {
            var title = row.Items[i]; var isThis = row.IsThis(i);
            var card = new MediaCard(title, false, _demo ? Math.Max(0, (_demoItems ?? []).FindIndex(x => x.Id == title.Id)) : i, _settings, _demo, CollectionShelf.Number(i), CollectionShelf.TitleLine(title), upNext: i == upNext, isThis: isThis);
            card.Resize(width);
            if (isThis) AutomationProperties.SetName(card, $"{CollectionShelf.Number(i)}, {title.DisplayTitle}{Mira.Core.CollectionRow.ThisSaid}");
            else
            {
                card.Click += async (_, _) => await ShowDetailsAsync(title);
                // The library's hover tracking stops under an open page: these cards light up on their own.
                card.HoverEntered += x => x.SetHover(true); card.FocusEntered += x => x.SetHover(true); card.HoverLeft += x => x.SetHover(false);
                card.ContextMenu = CardMenu(card, false);
            }
            SagaCards.Children.Add(card); _ = card.LoadImageAsync(_images, false);
        }
        if (_sagaPlaced) return;
        _sagaPlaced = true;
        // No motion: the row is already there, its first card the one before this title (nothing when it is the first or all fit).
        var first = row.First; var page = _detailVersion;
        if (first > 0) _ = Dispatcher.BeginInvoke(() => { if (page == _detailVersion && SagaCards.Children.Count > first && SagaCards.Children[first] is FrameworkElement card) SagaScroll.ScrollToHorizontalOffset(Math.Min(SagaScroll.ScrollableWidth, card.TranslatePoint(default, SagaCards).X)); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
    private int _similarColumns;
    private bool _detailRowsReady;
    /// <summary>Once: each row's arrows before its « See all », the collection's name a link to its page.</summary>
    private void PrepareDetailRows()
    {
        if (_detailRowsReady) return;
        _detailRowsReady = true;
        SagaTools.Children.Insert(0, RowArrows(SagaScroll)); StudioTools.Children.Insert(0, RowArrows(StudioScroll)); SimilarTools.Children.Add(RowArrows(SimilarScroll));
        SagaTitle.MouseLeftButtonUp += (_, e) => { e.Handled = true; SagaAll_Click(SagaTitle, e); };
    }
    private void SimilarSection_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || _similar.Count == 0 && _saga is null && _studioTitles is null) return;
        var (columns, width) = PosterLayout(EpisodesPanel.ActualWidth);
        if (columns != _similarColumns) { RenderSimilar(); return; }
        foreach (var card in SimilarCards.Children.OfType<MediaCard>().Concat(SagaCards.Children.OfType<MediaCard>()).Concat(StudioCards.Children.OfType<MediaCard>())) card.Resize(width);
    }
    private async Task<MediaItem?> NextEpisodeAsync(JellyfinClient client, string seriesId)
    {
        try
        {
            var next = await client.NextEpisodeAsync(seriesId);
            if (next is not null && _store is { } store) await Task.Run(() => store.ApplyLocalProgress([next]));
            // Jellyfin may still return the episode whose watched report is queued locally.
            return next?.UserData.Played == true ? null : next;
        }
        catch (Exception ex) when (IsExpected(ex)) { return null; }
    }
    /// <summary>"Reprendre · S01 E07" or "Regarder · S02 E01": the button says which episode it opens.</summary>
    private void UpdateDetailPlayLabel()
    {
        if (_detail?.Type != "Series") return;
        if (Unseen(_detail)) { ShowUnseenPlay(); return; }
        // A series watched again: the episode after the one watched last (EpisodePages.Again), as Lecture plays it.
        var target = _detailNext ?? EpisodePages.Unfinished(_episodes) ?? EpisodePages.Again(_episodes);
        KeepPlayWidth();
        DescribeSeriesPlay(target);
        if (target is null) { DetailPlay.Content = SeriesPlayLabel(_episodes.Count > 0 ? L("Revoir", "Watch again") : L("Regarder", "Watch"), null); ShowRestart(false); return; }
        var resume = target.Resumable && _settings.RememberPosition;
        // An episode without a number (an OVA): « Regarder » alone, its name in the bubble.
        var code = target.EpisodeCode; var verb = resume ? L("Reprendre", "Resume") : L("Regarder", "Watch");
        DetailPlay.Content = SeriesPlayLabel(GroupPlayLabel(target, code) ?? (code.Length > 0 ? $"{verb} · {code}" : verb),
            resume && !InGroup ? MediaQuality.Left(target) : null);
        ShowRestart(resume);
        _detailNext ??= target;
    }
    /// <summary>
    /// A series' Lecture: what it plays, the episode's time left beside it; never narrower than « Reprendre · S01 E01 »,
    /// held by a hidden copy, so that its words changing after a click (Vu: « Revoir ») move nothing beside it.
    /// </summary>
    private static Grid SeriesPlayLabel(string label, string? detail)
    {
        var room = ActionLabel("play", L("Reprendre · S01 E01", "Resume · S01 E01")); room.Visibility = Visibility.Hidden;
        return new Grid { Children = { room, ActionLabel("play", label, detail) } };
    }
    /// <summary>
    /// The title whose page a click changed (Favori, Vu…): from then on, until another title or the player, its page keeps
    /// where everything is. Words and glyphs change, never places: « Depuis le début » stays (it still plays from the
    /// start), the progress line fades out keeping its room, Lecture never gets narrower.
    /// </summary>
    private string? _detailSettled;
    private bool DetailSettled => _detailSettled is { } id && _detail?.Id == id && DetailOverlay.Visibility == Visibility.Visible;
    /// <summary>On a settled page, Lecture keeps at least the width it has on screen, whatever its new words.</summary>
    private void KeepPlayWidth()
    {
        if (DetailSettled && DetailPlay.ActualWidth > DetailPlay.MinWidth) DetailPlay.MinWidth = DetailPlay.ActualWidth;
    }
    /// <summary>« Depuis le début », beside Lecture when it picks up; on a settled page, it stays where it is.</summary>
    private void ShowRestart(bool resume) =>
        DetailRestart.Visibility = resume || DetailSettled && DetailRestart.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>How far the film was watched; on a settled page, a line that goes fades out and keeps its room.</summary>
    private void ShowDetailProgress(MediaItem item, bool resume)
    {
        if (resume)
        {
            DetailProgress.Progress = item.Progress;
            if (DetailProgress.Visibility != Visibility.Visible || DetailProgress.Opacity < 1) { DetailProgress.Visibility = Visibility.Visible; Motion.Fade(DetailProgress, 1, DetailSettled ? 200 : 0); }
            PlaceFilmFront();
            return;
        }
        if (DetailProgress.Visibility == Visibility.Collapsed) return;
        if (!DetailSettled) { DetailProgress.Visibility = Visibility.Collapsed; PlaceFilmFront(); return; }
        if (DetailProgress.Visibility == Visibility.Hidden) return;
        _ = HideKeepingRoomAsync(DetailProgress);
    }
    private static async Task HideKeepingRoomAsync(FrameworkElement element)
    {
        Motion.Fade(element, 0, Motion.Normal); await Task.Delay(Motion.Reduced ? 0 : 230);
        if (element.Opacity < .01) element.Visibility = Visibility.Hidden;
    }
    /// <summary>
    /// A film's page leads with its Lecture: a large button (what it plays, then the time left under it) and the
    /// progress, 300 wide, under it. A series keeps its row as it is, its episodes doing the leading.
    /// </summary>
    private void ShapeDetailPlay(bool film)
    {
        DetailPlay.Padding = film ? new Thickness(32, 15, 36, 15) : new Thickness(25, 13, 25, 13);
        // A series': as tall as the buttons beside it, which its first screen counts on.
        DetailPlay.Height = SeriesPage ? ActionRow.Round : double.NaN;
        SizeDetailHero();
        var floor = DetailSettled ? DetailPlay.MinWidth : 0;
        DetailPlay.MinWidth = Math.Max(film ? 250 : 0, floor);
        // The same corners as the buttons beside it (they were 11 for a film, 6 for a series: tighter than the rest).
        Motion.SetRadius(DetailPlay, ActionRow.Corners);
        // 300 wide under the buttons, a film's too (« La une »: as wide as the page, it ran under its right column).
        DetailProgress.Width = 300; DetailProgress.HorizontalAlignment = HorizontalAlignment.Left;
    }
    private static StackPanel FilmPlayLabel(string label, string? detail)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal }; panel.Children.Add(new Icon { Kind = "play", Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center });
        var text = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = label, FontSize = 18, FontWeight = FontWeights.Bold });
        if (detail is not null) text.Children.Add(new TextBlock { Text = detail, FontSize = 12, FontWeight = FontWeights.SemiBold, Opacity = .72, Margin = new Thickness(0, 1, 0, 0) });
        panel.Children.Add(text); return panel;
    }
    /// <summary>Lecture's label: what it plays, or, in a group, that it starts it for everyone (or joins its title).</summary>
    private void ShowDetailPlayLabel(MediaItem item)
    {
        KeepPlayWidth(); ShapeDetailPlay(item.Type == "Movie");
        if (item.Type == "Series") { DetailProgress.Visibility = Visibility.Collapsed; UpdateDetailPlayLabel(); return; }
        DetailPlay.ToolTip = null; DetailPlay.ClearValue(AutomationProperties.HelpTextProperty);
        var resume = item.Resumable && _settings.RememberPosition;
        // A film: when it would end, rather than its length again (it is in the facts); a film begun, its time left.
        _filmPlayDetail = item.Type == "Movie" ? FilmPlayDetail(item) : null;
        DetailPlay.Content = FilmPlayLabel(GroupPlayLabel(item, "") ?? (resume ? L("Reprendre", "Resume") : item.UserData.Played ? L("Revoir", "Watch again") : L("Regarder", "Watch")),
            item.Type == "Movie" ? _filmPlayDetail : resume && !InGroup ? MediaQuality.Left(item) : item.DurationLabel is { Length: > 0 } length ? length : null);
        ShowRestart(resume); ShowDetailProgress(item, resume);
    }
    /// <summary>« Lancer pour le groupe », « Reprendre pour le groupe à 42 min », « Regarder avec le groupe » (Together.GroupPlayLabel); null outside a group.</summary>
    private string? GroupPlayLabel(MediaItem target, string code) =>
        InGroup ? Together.GroupPlayLabel(code, PlaybackSession.StartAt(target, remember: _settings.RememberPosition), _groupQueue?.ItemId == target.Id) : null;
    private void RenderDetailText(MediaItem item)
    {
        DetailTitle.Text = item.DisplayTitle;
        RenderDetailMeta();
        var overview = OverviewText.Plain(item.Overview ?? L("Aucun résumé disponible pour ce titre.", "No summary available for this title."));
        if (_overview != overview)
        {
            _overview = DetailAsideOverview.Text = overview;
            if (!SeriesPage) ShowPlainSummary(overview);
            DetailOverview.MaxHeight = OverviewClamp; DetailAsideOverview.MaxHeight = AsideClamp;
        }
        ShowOverviewMore();
        var tagline = item.Taglines?.Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0);
        DetailTagline.Text = tagline ?? ""; DetailTagline.Visibility = tagline is null ? Visibility.Collapsed : Visibility.Visible;
        RenderFilmFront(item); ShapeDetailFront(); PlaceDetailFacts(item); FollowFilmClock(); LaySummary();
        ShowGenres(item); ShowCast(item);
        ShowPeople(DetailDirectors, item.DirectorPeople, true); DetailDirectorsBlock.Visibility = item.Directors.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var studios = item.Studios.Where(x => x.Name.Trim().Length > 0).Take(3).ToList();
        ShowLinks(DetailStudios, studios.Select(x => (x.Name, L($"Les titres {Elision.De(x.Name)} dans ta bibliothèque", $"Titles from {x.Name} in your library"),
            x.Id is { Length: > 0 } id ? () => ShowStudioAsync(id, x.Name) : (Func<Task>?)null)).ToList());
        DetailStudiosBlock.Visibility = studios.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowDetailPlayLabel(item);
        DetailRestart.Content ??= ActionLabel("refresh", L("Depuis le début", "From the beginning"));
        // Nothing to mark of a series the library doesn't have yet.
        FavoriteButton.Visibility = WatchedButton.Visibility = Unseen(item) ? Visibility.Collapsed : Visibility.Visible; DetailPlay.IsEnabled = true;
        ShowFavorite(item.UserData.IsFavorite); ShowWatched(item, item.UserData.Played);
        ShowTogetherButton(); ShowOfflineButton(); ShowTrailerButton(item); _ = ShowFilesButtonAsync(item); _ = ShowFollowAsync(item); _ = ShowMissingDownloadsAsync(item);
    }
    private void ShowFavorite(bool favorite) => ShowState(FavoriteButton, "favorite", favorite, favorite ? L("Favori", "Favorite") : L("Ajouter aux favoris", "Add to favorites"),
        favorite ? L("Dans tes favoris. Clique pour le retirer", "In your favorites. Click to remove it") : L("Ajouter aux favoris", "Add to favorites"));
    private void ShowWatched(MediaItem item, bool played)
    {
        var name = played ? item.Type == "Series" ? L("Vue", "Watched") : L("Vu", "Watched")
            : item.Type == "Series" ? L("Marquer la série comme vue", "Mark show as watched") : L("Marquer comme vu", "Mark as watched");
        // « Watched on November 3 » in its bubble and its name, once Jellyfin kept the day (a film or an episode).
        if (played && TitleDates.WatchedOn(item) is { } day) name = day;
        ShowState(WatchedButton, "watched", played, name, played ? name + L(". Clique pour le marquer comme non vu", ". Click to mark it as unwatched") : name);
    }
    /// <summary>A button's icon and label changed where they are (<see cref="ActionRow.Relabel"/>), or its first content.</summary>
    private static void SetActionLabel(Button button, string icon, string label)
    {
        if (!ActionRow.Relabel(button, icon, label)) button.Content = ActionLabel(icon, label);
    }
    /// <summary>An episode's length and ratings, then the picture of its file and when it ends; a film's and a series' lines are their own (<see cref="RenderFilmFacts"/>, <see cref="RenderSeriesFacts"/>).</summary>
    private void RenderDetailMeta()
    {
        if (_detail is not { } item) return;
        // A film: genres, length, rating and age; its year went into the line over its logo, its file into « Your copy ».
        if (item.Type == "Series") { RenderSeriesFacts(item); return; }
        DetailFilesBlock.Visibility = Visibility.Collapsed;
        if (item.Type == "Movie") { RenderFilmFacts(item); return; }
        var resume = item.Resumable && _settings.RememberPosition;
        // The facts say the type and the year once, the year first (no kicker above the logo): « 2021 · S01 · E03 — Name »;
        // the cards keep item.Subtitle (« 2021 · Series »).
        DetailMeta.Text = string.Join("  ·  ", TitleDates.Years(item).Concat(new[] { item.Type == "Episode" ? item.Subtitle : item.DurationLabel, item.CommunityRating is { } rating and > 0 ? $"★ {Number(rating, "0.0")}" : "", item.OfficialRating ?? "",
            TitleStorage.Text(_detailSize) ?? "", MediaQuality.Label(item) ?? "", MediaQuality.EndsAt(item, DateTime.Now, resume) ?? "" }).Where(x => x.Length > 0));
    }
    /// <summary>
    /// A state button of the page (Favori, Vu, Suivre, Garder sur ce PC): the same rounded square on or off, its glyph
    /// alone telling which (<see cref="StateIcon"/>: an outline off, solid white on, a short pop between the two). Never
    /// a word that comes, an outline or a new width: a click on the page moves nothing.
    /// </summary>
    /// <param name="name">What the Narrator calls it, its state included (« Favori », « Ajouter aux favoris »).</param>
    /// <param name="tip">Its tooltip, also read as its help: what it is and what a click does.</param>
    /// <param name="progress">How far a copy is, drawn as a ring, while it comes.</param>
    private static void ShowState(Button button, string kind, bool on, string name, string tip, double? progress = null)
    {
        if (button.Content is not StateIcon glyph) button.Content = glyph = new StateIcon(kind);
        glyph.Show(kind, on, progress);
        button.ToolTip = tip;
        AutomationProperties.SetName(button, name);
        if (tip == name) button.ClearValue(AutomationProperties.HelpTextProperty); else AutomationProperties.SetHelpText(button, tip);
    }
    /// <summary>A green dot: on and live (a group, a series followed).</summary>
    private static System.Windows.Shapes.Ellipse LiveDot() => new() { Width = 8, Height = 8, Fill = Palette.Get("Success"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    /// <summary>The cast in one row of photos after the episodes and the facts; each one their titles in the library.</summary>
    private void ShowCast(MediaItem item)
    {
        // The same people drawn again (the page refreshed after « Vu ») keep their cards and photos.
        var cast = string.Join("|", item.CastPeople.Select(x => $"{x.Id}/{x.Name}/{x.Role}/{x.PrimaryImageTag}"));
        if (cast == _castShown && DetailCastCards.Children.Count > 0) return;
        _castShown = cast;
        DetailCastCards.Children.Clear();
        SmoothScroll.Cancel(CastScroll); CastScroll.ScrollToHorizontalOffset(0);
        foreach (var person in item.CastPeople)
        {
            var photo = person.PrimaryImageTag is { } tag ? new Dictionary<string, string> { ["Primary"] = tag } : [];
            var card = new PersonCard(new MediaItem { Id = person.Id ?? "", Name = person.Name, Type = "Person", ImageTags = photo }, person.Role, PersonCard.Small) { Margin = new Thickness(0, 0, 18, 4) };
            if (person.Id is { Length: > 0 }) card.Click += async (_, _) => await ShowPersonAsync(person, false);
            else { card.Focusable = false; card.IsHitTestVisible = false; }
            DetailCastCards.Children.Add(card);
            if (_images is { } images && person.Id is { Length: > 0 }) _ = card.LoadImageAsync(images);
        }
        DetailCastSection.Visibility = DetailCastCards.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    /// <summary>The cast row's arrows only when it goes past the window, the one at an end dimmed (as « Continuer à regarder »).</summary>
    private void CastScroll_Changed(object sender, ScrollChangedEventArgs e)
    {
        CastArrows.Visibility = CastScroll.ScrollableWidth > 1 ? Visibility.Visible : Visibility.Collapsed;
        CastPreviousButton.IsEnabled = CastScroll.HorizontalOffset > 1; CastNextButton.IsEnabled = CastScroll.HorizontalOffset < CastScroll.ScrollableWidth - 1;
    }
    private void CastPrevious_Click(object sender, RoutedEventArgs e) => SmoothScroll.By(CastScroll, -624, true);
    private void CastNext_Click(object sender, RoutedEventArgs e) => SmoothScroll.By(CastScroll, 624, true);
    /// <param name="detail">Said lighter after the label: « 1 h 27 restantes » beside Reprendre.</param>
    private static StackPanel ActionLabel(string icon, string label, string? detail = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal }; panel.Children.Add(new Icon { Kind = icon, Width = 18, Height = 18 });
        var text = new TextBlock { Text = label, Margin = new Thickness(9, 0, 0, 0) };
        if (detail is not null) text.Inlines.Add(new System.Windows.Documents.Run("  ·  " + detail) { FontWeight = FontWeights.Normal, FontSize = 12 });
        panel.Children.Add(text); return panel;
    }
    private void Season_Changed(object sender, SelectionChangedEventArgs e) { if (!_seasonBusy) { RenderEpisodes(); ShowOfflineButton(); Motion.Reveal(EpisodesPanel, Motion.Normal, 7); } }
    private void RenderEpisodes()
    {
        var held = FocusManager.GetFocusedElement(this) is Button { Tag: MediaItem on } tile && EpisodesPanel.IsAncestorOf(tile) ? (Tile: tile, on.Id) : default;
        DrawEpisodes();
        // The tile that had the keyboard was made again (its episode watched, or under way): the new one takes it.
        if (held.Tile is null || EpisodesPanel.IsAncestorOf(held.Tile) || EpisodeTileOf(held.Id) is not { } same) return;
        // Without the page going back to it, scrolled elsewhere meanwhile.
        static void Still(object sender, RequestBringIntoViewEventArgs e) => e.Handled = true;
        same.RequestBringIntoView += Still; same.Focus(); FocusManager.SetFocusedElement(this, same); same.RequestBringIntoView -= Still;
    }
    private Button? EpisodeTileOf(string id) => _tiles.Select(x => x.Tile).OfType<Button>().FirstOrDefault(x => x.Tag is MediaItem episode && episode.Id == id);
    private void DrawEpisodes()
    {
        _episodeCopyLabels.Clear(); _tiles.Clear(); _episodeMeta.Clear(); _missingViews.RemoveAll(x => !x.Pill);
        // The tiles drawn last, to keep those that would be drawn the same (EpisodeTiles.Key); the others go with this drawing.
        // Another connection meanwhile: its pictures come from another cache, none kept.
        var kept = ReferenceEquals(_episodeTileImages, _images) ? _episodeTilePool : []; _episodeTilePool = []; _episodeTileImages = _images;
        if (ExtrasShown) { ForgetEpisodeTiles(); EpisodesPanel.Children.Clear(); UpdateSeasonPills(ExtrasPage); RenderExtras(); return; }
        var page = (SeasonSelector.SelectedItem as ComboBoxItem)?.Tag as EpisodePage;
        UpdateSeasonPills(page); _ = ShowAnimeLineAsync(again: false);
        if (page is { Absent: true } && ComingOnPage is null) { ShowComingLine(); ForgetEpisodeTiles(); EpisodesPanel.Children.Clear(); RenderAbsentSeason(page); return; }
        var episodes = page is null ? [] : EpisodePages.Episodes(_episodes, page);
        // The title of a single season (the pills have the place otherwise), with its count.
        var (seen, total) = page is null ? (0, 0) : EpisodePages.SeasonCount(_episodes, page.Season);
        EpisodeHeading.Text = EpisodeTiles.Heading(seen, total);
        ShowSeasonMark(page); _ = ShowSeasonToolsAsync(page); ShowComingLine();
        if (episodes.Count == 0 && ComingOnPage is null) { ForgetEpisodeTiles(); EpisodesPanel.Children.Clear(); EpisodesPanel.Children.Add(new TextBlock { Text = Unseen(_detail) ? L("Ce téléchargement n’est plus en cours.", "This download is no longer under way.") : L("Aucun épisode disponible dans cette bibliothèque.", "No episodes available in this library."), Foreground = Palette.Get("Muted") }); return; }
        // A grid of stills (EpisodeTiles); those the library lacks at their place (TheTVDB's, EpisodeShelf), hollow.
        var today = EpisodeCalendar.Today();
        var last = page!.Skip + page.Take >= _episodes.Count(x => EpisodePages.Season(x) == page.Season);
        var tiles = new List<FrameworkElement>();
        var lines = _coming.GetValueOrDefault(page.Season) is { } arriving ? Core.TorLink.ArrivingShows.Lines(arriving, episodes, ShelfVirtuals, page.Season, today, _settings.ShowMissingEpisodes, page.Skip == 0, last, _episodes)
            : EpisodeShelf.Lines(episodes, ShelfVirtuals, page.Season, page.Skip == 0, last, today, _settings.ShowMissingEpisodes, _episodes);
        foreach (var line in lines)
            AddTiles(tiles, line, today, kept);
        PlaceEpisodeGrid(tiles);
        LayoutTiles(); ScheduleStills();
    }
    private List<EpisodePage> SeasonPages() => SeasonSelector.Items.OfType<ComboBoxItem>().Select(x => x.Tag).OfType<EpisodePage>().ToList();
    /// <summary>
    /// The season's counter over its episodes, « 2 of 6 watched » beside a ring (maquette B, ogsas 2026-11-18): a click
    /// marks the whole season watched, or unwatched once all its episodes are, as its tooltip and its name say. On every
    /// season, one alone too; never on a season the library lacks. It keeps the room of its widest words for the season
    /// (<see cref="EpisodeTiles.CounterWidth"/>): a click on it does not move the list at its left.
    /// </summary>
    private void ShowSeasonMark(EpisodePage? page)
    {
        var (seen, total) = page is null || page.Absent ? (0, 0) : EpisodePages.SeasonCount(_episodes, page.Season);
        if (total == 0) { SeasonMarkButton.Visibility = Visibility.Collapsed; return; }
        var played = seen >= total;
        var action = played ? L("Marquer la saison comme non vue", "Mark season as unwatched") : L("Marquer la saison comme vue", "Mark season as watched");
        var words = EpisodeTiles.Counter(seen, total);
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        // The number lit while the season is under way, as on the maquette: « 2 of 6 watched ».
        var lead = CounterLead(words, seen, total);
        if (lead > 0) { text.Inlines.Add(new System.Windows.Documents.Run(words[..lead]) { FontWeight = FontWeights.Bold }); text.Inlines.Add(new System.Windows.Documents.Run(words[lead..])); }
        else text.Text = words;
        var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(new SeasonRing(seen, total)); row.Children.Add(text);
        SeasonMarkButton.Content = row; SeasonBar.SetRoom(SeasonMarkButton, CounterRoom(total));
        AutomationProperties.SetName(SeasonMarkButton, action); AutomationProperties.SetHelpText(SeasonMarkButton, words);
        SeasonMarkButton.Tag = (page!.Season, !played); SeasonMarkButton.Visibility = Visibility.Visible; ShowSeasonMore();
    }
    private static int CounterLead(string words, int seen, int total) => seen > 0 && seen < total ? words.IndexOf(' ') : 0;
    private readonly Dictionary<(int Total, string Language), double> _counterRooms = [];
    /// <summary>The counter's room for a season of <paramref name="total"/> episodes: its ring, then its widest words, their number in bold as it is drawn.</summary>
    private double CounterRoom(int total)
    {
        var key = (total, Culture.Name);
        if (_counterRooms.TryGetValue(key, out var room)) return room;
        var face = new Typeface(SeasonMarkButton.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal); var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        return _counterRooms[key] = 20 + 10 + Math.Ceiling(EpisodeTiles.CounterWidth(total, (words, seen) =>
        {
            var text = new FormattedText(words, Culture, FlowDirection.LeftToRight, face, SeasonMarkButton.FontSize, Brushes.White, dpi);
            if (CounterLead(words, seen, total) is > 0 and var lead) text.SetFontWeight(FontWeights.Bold, 0, lead);
            return text.WidthIncludingTrailingWhitespace;
        }));
    }
    /// <summary>A whole season watched or not: Jellyfin is told (the season in one call, else each episode), then the page follows it.</summary>
    private async void SeasonMark_Click(object sender, RoutedEventArgs e)
    {
        if (_seasonMarkBusy || SeasonMarkButton.Tag is not (int season, bool played) || _detail is not { } series) return;
        // Busy, not disabled: a disabled button would lose the keyboard's focus.
        _seasonMarkBusy = true;
        try
        {
            var episodes = _episodes.Where(x => EpisodePages.Season(x) == season).ToList();
            if (_client is { } client) foreach (var id in EpisodePages.SeasonMark(_episodes, season).Ids) await client.SetPlayedAsync(id, played);
            else if (!_demo) return;
            await MarkHereAsync([.. episodes.Select(x => x.Id)], played);
            foreach (var episode in episodes) { episode.UserData.Played = played; episode.UserData.PlaybackPositionTicks = 0; }
            _metadata?.Clear();
            // Another page opened meanwhile (a similar title): it is not this series' to draw.
            if (_detail?.Id != series.Id) { await RefreshAsync(quiet: true); return; }
            RenderEpisodes();
            if (!_demo) { await RefreshDetailAsync(); await RefreshAsync(quiet: true); }
        }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); if (_detail?.Id == series.Id) await RefreshDetailAsync(); }
        finally { _seasonMarkBusy = false; }
    }
    /// <summary>
    /// A tile's right-click menu, made when it opens from the tile's episode then (as the posters', CardMenu): a grid of
    /// tiles no longer makes a whole menu for each of them.
    /// </summary>
    private ContextMenu EpisodeMenu(Button tile)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) => { if (tile.Tag is MediaItem episode) FillEpisodeMenu(menu, episode); };
        menu.Items.Add(new MenuItem { Header = "…" }); // replaced when opened
        return menu;
    }
    private void FillEpisodeMenu(ContextMenu menu, MediaItem episode)
    {
        menu.Items.Clear();
        var resume = episode.Resumable && _settings.RememberPosition;
        menu.Items.Add(MenuAction(resume ? L("Reprendre", "Resume") : L("Regarder", "Watch"), "play", async () => await PlayAsync(episode, chosen: true)));
        if (resume) menu.Items.Add(MenuAction(L("Lire depuis le début", "Play from the beginning"), "refresh", async () => await PlayAsync(episode, fromStart: true, chosen: true)));
        menu.Items.Add(MenuAction(episode.UserData.Played ? L("Marquer comme non vu", "Mark as unwatched") : L("Marquer comme vu", "Mark as watched"), episode.UserData.Played ? "refresh" : "check", async () => { await SetPlayedAsync(episode, !episode.UserData.Played); await RefreshDetailAsync(); }));
        if (OfflineMenuItem(episode) is { } offline) menu.Items.Add(offline);
        // An administrator's or « Can download »'s, once Jellyfin said (asked by the series' page).
        if (UpgradeMenuItem(episode) is { } upgrade)
        {
            var line = new Separator();
            menu.Items.Add(line); menu.Items.Add(upgrade);
            line.Visibility = upgrade.Visibility = MayDownload ? Visibility.Visible : Visibility.Collapsed;
        }
        AddEpisodeFileActions(menu, episode);
    }
    private async Task LoadEpisodeImageAsync(Image image, MediaItem item, double width = ImageCache.EpisodeWidth)
    {
        if (_images is not { } cache) return;
        var task = cache.EpisodeAsync(item, width);
        var cached = task.IsCompletedSuccessfully;
        image.Source = await task;
        // Thumbnails downloaded now fade in; cached ones appear at once.
        if (!cached && image.Source is not null) Motion.Fade(image, 1, Motion.Slow, 0, Motion.Soft);
    }
    /// <summary>Each name a link to this person's titles in the library.</summary>
    /// <param name="first">How many are named at first; « +N » then names the others.</param>
    private void ShowPeople(TextBlock target, IReadOnlyList<PersonInfo> people, bool directed, int first = int.MaxValue)
    {
        ShowLinks(target, people.Take(first).Select(person => (person.Name,
            L((directed ? "Les titres réalisés par " : "Les titres avec ") + person.Name + " dans ta bibliothèque", (directed ? "Titles directed by " : "Titles with ") + person.Name + " in your library"),
            person.Id is { Length: > 0 } ? () => ShowPersonAsync(person, directed) : (Func<Task>?)null)).ToList());
        if (people.Count <= first) return;
        var more = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run($"  +{people.Count - first}"))
        {
            Foreground = Palette.Get("Muted"), TextDecorations = null, Cursor = Cursors.Hand,
            ToolTip = L("Voir toute la distribution", "See the whole cast"), FocusVisualStyle = (Style)FindResource("KeyboardFocus")
        };
        System.Windows.Automation.AutomationProperties.SetName(more, L($"{people.Count - first} de plus : voir toute la distribution", $"{people.Count - first} more: see the whole cast"));
        more.Click += (_, _) => ShowPeople(target, people, directed);
        target.Inlines.Add(more);
    }
    /// <summary>Its genres, each one Films or Séries (as the title is) filtered on it, as in Mira web.</summary>
    private void ShowGenres(MediaItem item)
    {
        if (item.Genres.Length == 0) { DetailGenres.Inlines.Clear(); DetailGenres.Text = L("Non renseignés", "Not listed"); return; }
        var films = item.Type == "Series" ? L("séries", "shows") : L("films", "movies");
        List<(string, string, Func<Task>?)> links = [.. item.Genres.Select(genre => (genre, L($"Les {films} « {genre} » de ta bibliothèque", $"The {genre} {films} of your library"),
            (Func<Task>)(() => ShowGenreAsync(genre, item.Type))))];
        ShowLinks(DetailGenres, links);
    }
    /// <summary>
    /// Names separated by a dot; each one that can be opened is a link (underlined under the pointer, reachable with Tab
    /// and Enter): a person's, a studio's or a genre's titles in the library.
    /// </summary>
    private void ShowLinks(TextBlock target, IReadOnlyList<(string Name, string Tip, Func<Task>? Open)> links)
    {
        target.Inlines.Clear();
        for (var i = 0; i < links.Count; i++)
        {
            var (name, tip, open) = links[i];
            if (i > 0) target.Inlines.Add(new System.Windows.Documents.Run("  ·  "));
            if (_demo || open is null) { target.Inlines.Add(new System.Windows.Documents.Run(name)); continue; }
            var link = PageLink(name, target.Foreground); link.ToolTip = tip;
            link.Click += async (_, _) => await open();
            target.Inlines.Add(link);
        }
    }
    /// <summary>
    /// Words of the page that open something: underlined under the pointer and with the keyboard focus, ringed like the
    /// other controls (WPF's own ring is a black dotted line, unseen on this page).
    /// </summary>
    private System.Windows.Documents.Hyperlink PageLink(string words, Brush ink)
    {
        var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(words)) { Foreground = ink, TextDecorations = null, Cursor = Cursors.Hand, FocusVisualStyle = (Style)FindResource("KeyboardFocus") };
        void Underline() => link.TextDecorations = link.IsMouseOver || link.IsKeyboardFocused ? TextDecorations.Underline : null;
        link.MouseEnter += (_, _) => Underline(); link.MouseLeave += (_, _) => Underline();
        link.GotKeyboardFocus += (_, _) => Underline(); link.LostKeyboardFocus += (_, _) => Underline();
        return link;
    }
    /// <returns>False when Jellyfin refused it (said by the notice).</returns>
    private async Task<bool> ToggleFavoriteAsync(MediaItem item)
    {
        try
        {
            var favorite = !item.UserData.IsFavorite;
            if (_client is not null) await _client.SetFavoriteAsync(item.Id, favorite);
            else if (!_demo) return false;
            item.UserData.IsFavorite = favorite; _favoriteOverride = (item.Id, favorite);
            // In the favourites view, a removed title leaves the list.
            var left = _catalog.MarkFavorite(item, favorite, _similar);
            if (_detail is { } open && open.Id == item.Id) open.UserData.IsFavorite = favorite;
            // Its copy kept on this PC too: « On this PC », read again, drew the heart as it was the day it was kept (B1-7).
            var copies = _offline.ToList(); _ = Task.Run(() => OfflineCopies.Mark(copies, item.Id, favorite: favorite));
            // The series kept for the banner and the menus of its episodes' cards.
            if (_heroSeries.TryGetValue(item.Id, out var kept) && kept.IsCompletedSuccessfully && kept.Result is { } series) series.UserData.IsFavorite = favorite;
            _metadata?.Clear();
            if (left) RenderLibrary();
            return true;
        }
        catch (Exception ex) when (IsExpected(ex)) { SetError(Friendly(ex)); return false; }
    }
    // Favori and Vu change at the click, before Jellyfin answers (their glyph alone: the page does not move); a refusal
    // puts them back. Never disabled while waiting: a disabled button fades to 35 %, a flash.
    private string? _castShown;
    private bool _favoriteBusy, _watchedBusy;
    private async void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } item || _favoriteBusy) return; _favoriteBusy = true;
        try
        {
            var want = !item.UserData.IsFavorite;
            _detailSettled = item.Id; ShowFavorite(want);
            await ToggleFavoriteAsync(item);
            if (_detail is { } shown && shown.Id == item.Id && shown.UserData.IsFavorite != want) ShowFavorite(shown.UserData.IsFavorite);
        }
        finally { _favoriteBusy = false; }
    }
    private async void Watched_Click(object sender, RoutedEventArgs e)
    {
        if (_detail is not { } item || _watchedBusy) return; _watchedBusy = true;
        try
        {
            var want = !item.UserData.Played;
            _detailSettled = item.Id; ShowWatched(item, want);
            var done = await SetPlayedAsync(item, want);
            if (_detail is not { } shown || shown.Id != item.Id) return;
            if (shown.UserData.Played != want) ShowWatched(shown, shown.UserData.Played);
            // A series' episodes and the one Lecture picks up at come from Jellyfin; a film has nothing more to ask.
            if (done && item.Type == "Series") await RefreshDetailAsync();
        }
        finally { _watchedBusy = false; }
    }
}
