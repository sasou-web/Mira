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
                var infoTask = item.SeriesId is { } id && _client is { } client ? LoadHeroSeriesAsync(client, id) : Task.FromResult<MediaItem?>(null);
                await Task.WhenAll(imageTask, logoTask, infoTask);
                image = imageTask.Result; logo = logoTask.Result; info = infoTask.Result;
            }
            // The accent sampling decodes a thumbnail: do it off the UI thread so the crossfade starts on time.
            var accent = image is Freezable { IsFrozen: false } ? ArtworkAccent.From(image) : await Task.Run(() => ArtworkAccent.From(image));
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
                _carouselTime.Reset(); BuildHeroDots();
                // Text leaves briefly, then the new title rises in: no hard cut between two titles.
                if (HeroCopy.Opacity > .01 && !Motion.Reduced && !first)
                {
                    Motion.Fade(HeroCopy, 0, Motion.Quick); Motion.Fade(HeroSynopsis, 0, Motion.Quick);
                    await Task.Delay(140); if (!_heroLoads.Current(version)) return;
                }
                UpdateHeroCopy(item, info, logo); Motion.Reveal(HeroCopy, Motion.Slow, 9); Motion.Reveal(HeroSynopsis, Motion.Banner, 6);
                if (logo is not null) Motion.Fade(HeroLogo, 1, Motion.Banner, 0, Motion.Soft);
                HeroSynopsis.Visibility = LayoutWidth >= 1380 ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                // The same title drawn again (Jellyfin back): its picture and logo, missing when they were first asked, come in.
                if (HeroImage.Source is null && image is not null) { HeroImage.Source = image; Motion.Fade(HeroImage, 1, 650, 0, Motion.Soft); }
                if (HeroLogo.Source is null && logo is not null) Motion.Fade(HeroLogo, 1, Motion.Banner, 0, Motion.Soft);
                UpdateHeroCopy(item, info, logo);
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
        HeroTitle.Text = item.DisplayTitle; HeroTitle.Visibility = logo is null ? Visibility.Visible : Visibility.Collapsed;
        HeroLogo.Source = logo; HeroLogo.Visibility = logo is null ? Visibility.Collapsed : Visibility.Visible;
        var overview = OverviewText.Plain(string.IsNullOrWhiteSpace(item.Overview) || Spoilers.Hides(item, _settings.HideSpoilers) ? series?.Overview : item.Overview, flat: true);
        FittedText.Set(HeroOverview, overview); FittedText.Set(HeroSmallOverview, overview);
        HeroPlayText.Text = item.Resumable && _settings.RememberPosition ? L("Reprendre", "Resume") : L("Regarder", "Watch");
        HeroMetaPills.Children.Clear();
        if (item.ProductionYear is { } year) AddPill(HeroMetaPills, year.ToString());
        AddPill(HeroMetaPills, item.Type switch { "Series" => L("Série", "Series"), "Episode" => $"S{item.ParentIndexNumber ?? 1:00} · E{item.IndexNumber ?? 1:00}", _ => L("Film", "Movie") });
        if (item.DurationLabel.Length > 0) AddPill(HeroMetaPills, item.DurationLabel);
        if (item.Type != "Episode" && item.CommunityRating is { } rating and > 0) AddPill(HeroMetaPills, $"★  {Number(rating, "0.0")}", "Success");
        HeroGenrePills.Children.Clear(); foreach (var genre in (series ?? item).Genres.Take(3)) AddPill(HeroGenrePills, genre);
        foreach (var pill in HeroMetaPills.Children.OfType<Squircle>().Concat(HeroGenrePills.Children.OfType<Squircle>())) if (pill.Child is TextBlock label) label.Foreground = _heroAccent;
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
    /// <summary>The banner holds still while it is read or used, and while the page is scrolled past it.</summary>
    private bool HeroPaused => _heroLoads.Busy || HeroCopy.IsMouseOver || HeroSynopsis.IsMouseOver || HeroDots.IsMouseOver || (_keyboardNavigation && Hero.IsKeyboardFocusWithin) || LibraryScroll.VerticalOffset > Hero.ActualHeight * .65;
    private void InitializeHeroClock()
    {
        _heroClock.Tick += HeroFrame;
        foreach (var part in new UIElement[] { HeroCopy, HeroSynopsis, HeroDots }) { part.MouseEnter += (_, _) => UpdateHeroClock(); part.MouseLeave += (_, _) => UpdateHeroClock(); }
        Hero.IsKeyboardFocusWithinChanged += (_, _) => UpdateHeroClock();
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
        await Task.WhenAll(cache.GetAsync(item, true), cache.LogoAsync(item));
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
