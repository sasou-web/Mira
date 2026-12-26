using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    private readonly CarouselTimeline _carouselTime = new(6.5);
    private readonly SolidColorBrush _heroAccent = new(Color.FromRgb(245, 245, 245));
    private readonly List<CarouselProgress> _heroSegments = [];
    private readonly Dictionary<string, Task<MediaItem?>> _heroSeries = [];
    private Task _heroReady = Task.CompletedTask;
    private bool _heroClockAttached;
    /// <summary>
    /// The title whose name and buttons the banner shows: what « Watch », « More info » and the heart act on. Not the slide
    /// (_hero), known only once its picture came: an account opened for the first time had buttons that did nothing meanwhile.
    /// </summary>
    private MediaItem? _heroNamed;
    /// <summary>The name and the buttons are leaving for the next title's, to rise again with it.</summary>
    private bool _heroCopyAway;
    /// <param name="pictures">Another account: the pictures go too, they stayed behind its first title until its own came. The same one elsewhere (home again) keeps them.</param>
    private void ForgetHero(bool pictures = false)
    {
        _hero = _heroNamed = null; if (!pictures) return;
        HeroImage.Source = HeroPreviousImage.Source = HeroLogo.Source = null;
    }
    /// <summary>The slide loading (the banner still meanwhile), the newest winning; left behind by another account (<see cref="HeroLoads"/>).</summary>
    private readonly HeroLoads _heroLoads = new();
    /// <summary>
    /// The carousel's clock: 30 times a second, enough for a 42-unit bar filled over 6.5 s. Not CompositionTarget.Rendering,
    /// which calls back on every frame (60 to 144 Hz) and keeps WPF drawing them; stopped while the carousel is paused.
    /// </summary>
    private readonly System.Windows.Threading.DispatcherTimer _heroClock = new(System.Windows.Threading.DispatcherPriority.Render) { Interval = TimeSpan.FromSeconds(1 / 30d) };
    private long _heroLastFrame;
    private void RenderHero(MediaItem item) => _heroReady = SelectHeroAsync(item);
    /// <summary>
    /// The page's slide in the banner: the one shown if it still is a candidate, else the first. Drawn now, or once the
    /// slide under way is in (<see cref="HeroLoads.Ask"/>).
    /// </summary>
    private void ShowHeroCandidate()
    {
        if ((_heroCandidates.FirstOrDefault(x => x.Id == _heroSelectedId) ?? _heroCandidates.FirstOrDefault()) is { } candidate) RenderHero(candidate);
    }
    private async Task SelectHeroAsync(MediaItem item)
    {
        var version = _heroLoads.Begin();
        try
        {
            var changed = _hero?.Id != item.Id; var first = _hero is null;
            ImageSource? image = _demo ? DemoLibrary.Artwork(Math.Max(0, _catalog.Items.FindIndex(x => x.Id == item.Id)), true) : null;
            ImageSource? logo = null; MediaItem? info = null;
            if (_hero is null) UpdateHeroCopy(item, null, null);
            if (_images is { } cache)
            {
                var imageTask = cache.GetAsync(item, true); var logoTask = cache.LogoAsync(item);
                var infoTask = _client is not { } client ? Task.FromResult<MediaItem?>(null) : item.SeriesId is { } id ? LoadHeroSeriesAsync(client, id) : HeroSeasonsAsync(client, item);
                await Task.WhenAll(imageTask, logoTask, infoTask);
                image = imageTask.Result; logo = await ReadableLogoAsync(logoTask.Result); info = infoTask.Result;
            }
            // The accent sampling decodes a thumbnail: do it off the UI thread so the crossfade starts on time.
            var shade = HeroStrengthAsync(image, HeroFactsLine(item, info).Width);
            var accent = image is Freezable { IsFrozen: false } ? ArtworkAccent.From(image) : await Task.Run(() => ArtworkAccent.From(image));
            // As the accent, known before the crossfade: the texts are readable from the picture's first frame.
            var strength = await shade;
            if (!_heroLoads.Current(version)) return;
            _hero = item; _heroSelectedId = item.Id;
            _heroAccent.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(accent, TimeSpan.FromMilliseconds(Motion.Reduced ? 0 : 650)));
            if (changed)
            {
                FrameProbe.Mark("hero changes");
                HeroPreviousImage.BeginAnimation(OpacityProperty, null); HeroPreviousImage.Opacity = 1;
                HeroPreviousImage.Source = HeroImage.Source; HeroImage.Source = image;
                if (image is not null) Motion.Fade(HeroImage, 1, 650, HeroPreviousImage.Source is null ? .2 : 0, Motion.Soft);
                // No artwork for this title: let the previous one fade away rather than sit under the new name.
                else Motion.Fade(HeroPreviousImage, 0, 500);
                _heroShadeTurn++; ShadeHero(strength, first ? 0 : 650);
                _carouselTime.Reset(); BuildHeroDots();
                // Text leaves briefly, then the new title rises in: no hard cut between two titles.
                if (HeroCopy.Opacity > .01 && !Motion.Reduced && !first)
                {
                    _heroCopyAway = true; Motion.Fade(HeroCopy, 0, Motion.Quick);
                    await Task.Delay(140); if (!_heroLoads.Current(version)) return;
                }
                UpdateHeroCopy(item, info, logo); _heroCopyAway = false; Motion.Reveal(HeroCopy, Motion.Slow, 9);
                if (logo is not null) Motion.Fade(HeroLogo, 1, Motion.Banner, 0, Motion.Soft);
            }
            else
            {
                // The same title drawn again (Jellyfin back): its picture and logo, missing when they were first asked, come in.
                if (HeroImage.Source is null && image is not null) { HeroImage.Source = image; Motion.Fade(HeroImage, 1, 650, 0, Motion.Soft); ShadeHero(strength, 650); }
                if (HeroLogo.Source is null && logo is not null) Motion.Fade(HeroLogo, 1, Motion.Banner, 0, Motion.Soft);
                // Its facts may be longer than when its shade was measured (its series known since).
                var line = _heroFactsWidth; UpdateHeroCopy(item, info, logo); if (_heroFactsWidth > line) MeasureHeroShade();
                // Its bar clicked twice: the first click's text was leaving when this one took over, and nothing brought it back.
                if (_heroCopyAway) { _heroCopyAway = false; Motion.Reveal(HeroCopy, Motion.Slow, 9); }
            }
            foreach (var candidate in _heroCandidates) _ = WarmHeroAsync(candidate);
        }
        finally
        {
            // Shown, failed or given up, the banner is free again; a page drawn meanwhile draws its slide again (Jellyfin
            // back: the picture and series that could not come). A load left behind by another account holds nothing.
            if (_heroLoads.Current(version))
            {
                if (_heroLoads.End(version) && _catalog.View == "home") ShowHeroCandidate();
                UpdateHeroClock();
            }
        }
    }
    private void UpdateHeroCopy(MediaItem item, MediaItem? series, ImageSource? logo)
    {
        _heroNamed = item;
        HeroTitle.Text = item.DisplayTitle; HeroTitle.Visibility = logo is null ? Visibility.Visible : Visibility.Collapsed;
        HeroLogo.Source = logo; HeroLogo.Visibility = logo is null ? Visibility.Collapsed : Visibility.Visible;
        HeroPlayText.Text = item.Resumable && _settings.RememberPosition ? L("Reprendre", "Resume") : L("Regarder", "Watch");
        ShowHeroFacts(item, series);
        var favorite = (series ?? item).UserData.IsFavorite;
        // A full heart, not only a tint close to white, says the title is a favourite.
        HeroFavorite.Foreground = favorite ? _heroAccent : Brushes.White; HeroFavoriteIcon.Kind = favorite ? "heart-fill" : "heart";
        HeroFavorite.ToolTip = favorite ? L("Retirer des favoris", "Remove from favorites") : L("Ajouter aux favoris", "Add to favorites");
        System.Windows.Automation.AutomationProperties.SetName(HeroFavorite, (string)HeroFavorite.ToolTip);
    }
    private void BuildHeroDots()
    {
        HeroDots.Children.Clear(); _heroSegments.Clear();
        for (var i = 0; i < _heroCandidates.Count; i++)
        {
            var candidate = _heroCandidates[i];
            var track = new CarouselProgress { Width = 34, Height = 5, Accent = _heroAccent }; _heroSegments.Add(track);
            var button = new Button { Content = track, Style = (Style)FindResource("Quiet"), Width = 44, Height = 32, Padding = new Thickness(5, 13, 5, 14), BorderThickness = new Thickness(0) };
            // The bar alone, no wash or tooltip under the pointer (ogsas, 2026-11-12): its title is in the banner already.
            Motion.SetInteractive(button, false);
            System.Windows.Automation.AutomationProperties.SetName(button, L("À l’affiche : ", "Featured: ") + candidate.DisplayTitle);
            button.Click += (_, _) => { _heroReady = SelectHeroAsync(candidate); }; HeroDots.Children.Add(button);
        }
        UpdateHeroSegments();
    }
    private void UpdateHeroSegments()
    {
        var active = _heroCandidates.FindIndex(x => x.Id == _hero?.Id);
        var animated = _settings.HeroAutoPlay && !Motion.Reduced && _heroCandidates.Count > 1;
        for (var i = 0; i < _heroSegments.Count; i++) _heroSegments[i].Progress = animated ? i < active ? 1 : i == active ? _carouselTime.Progress : 0 : i == active ? 1 : 0;
    }
    /// <summary>
    /// Runs the carousel's clock only while it advances: on the home page, window active, and not paused. Called again
    /// by everything that pauses or resumes it (pointer over the banner, keyboard focus in it, page scrolled past it).
    /// </summary>
    private void UpdateHeroClock()
    {
        UpdateHeroSegments();
        var enabled = !_closing && IsActive && _catalog.View == "home" && LibraryShell.IsVisible && DetailOverlay.Visibility != Visibility.Visible && ShelfOverlay.Visibility != Visibility.Visible && SettingsOverlay.Visibility != Visibility.Visible && TorLinkOverlay.Visibility != Visibility.Visible && DiscoverOverlay.Visibility != Visibility.Visible && LoginOverlay.Visibility != Visibility.Visible && PartyOverlay.Visibility != Visibility.Visible
            && GuideOverlay.Visibility != Visibility.Visible && WelcomeOverlay.Visibility != Visibility.Visible && WhatsNewOverlay.Visibility != Visibility.Visible && !_playing && _settings.HeroAutoPlay && !Motion.Reduced && _heroCandidates.Count > 1
            && !HeroPaused;
        if (enabled == _heroClockAttached) return;
        _heroClockAttached = enabled;
        if (enabled) { _heroLastFrame = Stopwatch.GetTimestamp(); _heroClock.Start(); }
        else _heroClock.Stop();
    }
    /// <summary>
    /// The banner holds still while it is read or used, the row lying on its picture included (a picture that changes
    /// behind the card one aims at gets in the way), and while the page is scrolled past it.
    /// </summary>
    private bool HeroPaused => _heroLoads.Busy || HeroCopy.IsMouseOver || HeroDots.IsMouseOver || (_homePlace.Row && ResumeSection.IsMouseOver)
        || (_keyboardNavigation && (Hero.IsKeyboardFocusWithin || (_homePlace.Row && ResumeSection.IsKeyboardFocusWithin)))
        || LibraryScroll.VerticalOffset > HomeFront.StillAfter(HomeHeight, HeroLeast, HeroMost);
    private void InitializeHeroClock()
    {
        _heroClock.Tick += HeroFrame;
        foreach (var part in new UIElement[] { HeroCopy, HeroDots, ResumeSection }) { part.MouseEnter += (_, _) => UpdateHeroClock(); part.MouseLeave += (_, _) => UpdateHeroClock(); }
        Hero.IsKeyboardFocusWithinChanged += (_, _) => UpdateHeroClock(); ResumeSection.IsKeyboardFocusWithinChanged += (_, _) => UpdateHeroClock();
        BuildHeroVeils();
    }
    private async void HeroFrame(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp(); var elapsed = Math.Min(.1, (now - _heroLastFrame) / (double)Stopwatch.Frequency); _heroLastFrame = now;
        var paused = HeroPaused;
        var next = _carouselTime.Advance(elapsed, paused); UpdateHeroSegments();
        // Paused by something no event reported: the clock stops until one resumes it.
        if (paused) UpdateHeroClock();
        if (next && !_heroLoads.Busy && _heroCandidates.Count > 1)
        {
            var index = _heroCandidates.FindIndex(x => x.Id == _hero?.Id);
            _heroReady = SelectHeroAsync(_heroCandidates[(index + 1) % _heroCandidates.Count]); await _heroReady;
        }
    }
    private async Task WarmHeroAsync(MediaItem item)
    {
        if (_images is not { } cache) return;
        var logo = cache.LogoAsync(item);
        await Task.WhenAll(cache.GetAsync(item, true), logo); await ReadableLogoAsync(logo.Result);
    }
    /// <summary>The seasons of the series featured, counted without their specials, by series and Jellyfin's own count.</summary>
    private readonly Dictionary<(string Id, int Count), int> _heroSeasons = [];
    /// <summary>
    /// A series featured with its seasons as its page names them: « 2 seasons » for a season and its specials was Jellyfin's
    /// count. Null for a film, a series of one season, or without an answer: what the list said stays.
    /// </summary>
    private async Task<MediaItem?> HeroSeasonsAsync(JellyfinClient client, MediaItem item)
    {
        if (item is not { Type: "Series", ChildCount: > 1 and var count }) return null;
        if (!_heroSeasons.TryGetValue((item.Id, count), out var seasons))
        {
            try { _heroSeasons[(item.Id, count)] = seasons = await client.SeasonCountAsync(item.Id); }
            catch (Exception ex) when (IsExpected(ex)) { return null; }
        }
        return item with { ChildCount = seasons };
    }
    private Task<MediaItem?> LoadHeroSeriesAsync(JellyfinClient client, string id)
    {
        if (_heroSeries.TryGetValue(id, out var task)) return task;
        Task<MediaItem?>? fetch = null;
        async Task<MediaItem?> Fetch()
        {
            try { return _metadata is { } cache ? await cache.ItemAsync(id) : await client.ItemAsync(id); }
            catch (Exception ex) when (IsExpected(ex))
            {
                // A failure is not kept (as the filters' choices): the next hero, page or heart asks Jellyfin again,
                // instead of the episode's own heart and a bare series page until the library changes.
                if (fetch is not null && _heroSeries.TryGetValue(id, out var kept) && ReferenceEquals(kept, fetch)) _heroSeries.Remove(id);
                return null;
            }
        }
        fetch = Fetch();
        return fetch.IsCompletedSuccessfully && fetch.Result is null ? fetch : _heroSeries[id] = fetch;
    }
}
