using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Core.Discover;
using Mira.Core.Family;
using Mira.Core.Updates;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    private const double ShotScale = 2.5;

    /// <summary>
    /// The presentation video's pictures (--demo-shots &lt;folder&gt;), for a montage that scrolls, zooms and plays them
    /// at 60 frames a second: each page of the real window (1440 × 810, signed in as --readme-gallery) drawn whole at
    /// two and a half times its size (the scrolled content in tiles; the rail and the title bar apart, with
    /// transparency), cards under the pointer, the search field as it is typed, « Surprise me » frame by frame, and the
    /// player's controls over a real film (the film itself comes from its file). Positions in shots-*.json, in units of
    /// the window. MIRA_SHOTS_ONLY: the parts to make, all of them when empty. TEMPORARY, never merged.
    /// </summary>
    private async Task RunDemoShotsAsync()
    {
        var output = Path.GetFullPath(_args[Array.IndexOf(_args, "--demo-shots") + 1]); Directory.CreateDirectory(output);
        var failed = new List<string>(); var done = new List<string>();
        var only = (Environment.GetEnvironmentVariable("MIRA_SHOTS_ONLY") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        void Write(string name, object value) => File.WriteAllText(Path.Combine(output, $"shots-{name}.json"), JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
        // Each part on its own: a failure is written down and the rest goes on.
        async Task Part(string name, Func<Task<object>> shots, int seconds = 240)
        {
            if (only.Length > 0 && !only.Contains(name)) return;
            try { Write(name, await shots().WaitAsync(TimeSpan.FromSeconds(seconds))); done.Add(name); }
            catch (Exception ex) { failed.Add($"{name}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
            await File.WriteAllTextAsync(Path.Combine(output, "progress.txt"), string.Join("\n", done.Concat(failed)));
        }
        try
        {
            var server = Environment.GetEnvironmentVariable("MIRA_GALLERY_SERVER"); var user = Environment.GetEnvironmentVariable("MIRA_GALLERY_USER");
            var password = Environment.GetEnvironmentVariable("MIRA_GALLERY_PASSWORD");
            if (_demo || string.IsNullOrEmpty(server) || string.IsNullOrEmpty(user) || password is null || !_args.Contains("--data"))
                throw new InvalidOperationException("The shots need MIRA_GALLERY_SERVER, _USER and _PASSWORD, an isolated --data profile and no demo.");
            _fallbackRefresh.Stop(); _searchTimer.Stop(); _artworkScale = ShotScale; _settings.HeroAutoPlay = false; Motion.FollowsWindows = false;
            TitleStorage.Shown = false;
            Connection connection;
            using (var client = new JellyfinClient(new(server, "", user, "", _profile.DeviceId))) connection = await client.LoginAsync(user, password);
            _profile.SaveConnection(connection);
            await ActivateConnectionAsync(connection);
            WhatsNewOverlay.Visibility = WelcomeOverlay.Visibility = GuideOverlay.Visibility = LoginOverlay.Visibility = Visibility.Collapsed;
            WindowState = WindowState.Normal; Left = 0; Top = 0; Width = 1440; Height = 810; Activate();
            SetCursorPos(1919, 1079); await Task.Delay(1500); await ArtworkAsync(); CloseNoticeForGallery();
            var root = (FrameworkElement)Content;
            Write("window", new { width = root.ActualWidth, height = root.ActualHeight, scale = ShotScale,
                nav = new { home = Rounded(Box(HomeNav, root)), search = Rounded(Box(SearchNav, root)), movies = Rounded(Box(MoviesNav, root)), series = Rounded(Box(SeriesNav, root)), discover = Descendants<FrameworkElement>(NavigationRail).Where(x => x.Name.EndsWith("Nav", StringComparison.Ordinal)).Select(x => new { x.Name, rect = Rounded(Box(x, root)) }).ToList() } });
            async Task Clean()
            {
                if (_playing) { await StopPlaybackAsync(); await Task.Delay(1000); }
                foreach (var page in FullPages) page.Visibility = Visibility.Collapsed;
                DetailOverlay.Visibility = SettingsOverlay.Visibility = GuideOverlay.Visibility = WhatsNewOverlay.Visibility = FamilyOverlay.Visibility = SurpriseLayer.Visibility = InviteOverlay.Visibility = Visibility.Collapsed;
                SetCursorPos(1919, 1079); CloseNoticeForGallery(); UpdateLayout(); UpdateLibraryCover();
            }

            await Part("hall", () => HallShotsAsync(output, server));
            await Clean();
            await Part("home", async () =>
            {
                await BrowseAsync("home");
                var home = await PageShotAsync(output, "home", LibraryScroll, 14, [HeroPlay]);
                var content = (FrameworkElement)LibraryScroll.Content; var banners = new List<object>();
                for (var i = 1; i < Math.Min(6, _heroCandidates.Count); i++)
                {
                    RenderHero(_heroCandidates[i]); await _heroReady; await Task.Delay(1600);
                    banners.Add(new { name = _hero?.Name, file = SaveShot(output, $"home-banner-{i}.jpg", RenderArea(content, Box(Hero, content), Background)) });
                }
                RenderHero(_heroCandidates[0]); await _heroReady; await Task.Delay(1200);
                home["banners"] = banners; home["banner"] = Rounded(Box(Hero, content)); home["hero"] = _hero?.Name ?? "";
                // A group open on Jellyfin, offered on the banner.
                _homeGroups = (_client, [new Together.Group("demo", Together.GroupName("Sam"), ["Sam", "Noa"], "Playing")]); ShowHomeGroup();
                await Task.Delay(900); UpdateLayout(); home["group"] = WindowShot(output, "home-group"); home["groupRect"] = Rounded(Box(HomeGroup, root));
                _homeGroups = (_client, []); ShowHomeGroup(); await Task.Delay(400);
                return home;
            });
            await Clean();
            await Part("films", async () =>
            {
                await BrowseAsync("Movie");
                var films = await PageShotAsync(output, "films", LibraryScroll, 18);
                var library = (FrameworkElement)LibraryScroll.Content;
                FiltersToggle_Click(this, new()); await Task.Delay(900); library.UpdateLayout();
                films["filters"] = new { file = WindowShot(output, "films-filters"), panel = Rounded(Box(CatalogFilters, root)), toggle = Rounded(Box(FiltersToggle, root)) };
                CloseFilters(); await Task.Delay(500);
                IReadOnlyList<CollectionShelf.Shelf> shelves = _client is { } client ? (await GroupingAsync(client)).Shelves : [];
                if (shelves.FirstOrDefault() is { } shelf)
                {
                    await ShowShelfAsync(CollectionShelf.Card(shelf)); await Task.Delay(1500); await ArtworkAsync();
                    films["shelf"] = new { file = WindowShot(output, "shelf"), name = shelf.Box.Name };
                    ShelfOverlay.Visibility = Visibility.Collapsed;
                }
                return films;
            }, 300);
            await Clean();
            await Part("titles", async () =>
            {
                var pages = new Dictionary<string, object>();
                foreach (var (key, name, whole) in new[] { ("akira", "Akira", true), ("blade", "Blade Runner 2049", true), ("verse", "Across the Spider-Verse", true), ("perfect", "Perfect Blue", false), ("mononoke", "Princess Mononoke", false), ("killbill", "Kill Bill", false), ("ghost", "Ghost in the Shell", false), ("drive", "Drive", false) })
                    try
                    {
                        await ShowDetailsAsync(await GalleryTitleAsync(name, "Movie")); await DetailsAsync(); await Task.Delay(700);
                        pages[key] = whole ? await PageShotAsync(output, "film-" + key, DetailScroll, 0, [DetailPlay]) : new { window = WindowShot(output, "film-" + key) };
                        if (whole) ((Dictionary<string, object>)pages[key])["window"] = WindowShot(output, "film-" + key);
                        await CloseDetailsAsync();
                    }
                    catch (InvalidOperationException ex) { failed.Add($"titles/{key}: {ex.Message}"); }
                return pages;
            }, 420);
            await Clean();
            await Part("shows", async () =>
            {
                var pages = new Dictionary<string, object>();
                foreach (var (key, name, whole) in new[] { ("arcane", "Arcane", true), ("edgerunners", "Cyberpunk: Edgerunners", true), ("bebop", "Cowboy Bebop", true), ("samurai", "Blue Eye Samurai", false), ("frieren", "Frieren: Beyond Journey's End", false), ("champloo", "Samurai Champloo", false), ("severance", "Severance", false) })
                    try
                    {
                        await ShowDetailsAsync(await GalleryTitleAsync(name, "Series")); await DetailsAsync(); await Task.Delay(700);
                        var page = whole ? await PageShotAsync(output, "show-" + key, DetailScroll, 0, [DetailPlay, .. Descendants<Button>(EpisodesPanel).Where(x => x.IsVisible && x.ActualWidth > 200).Take(4)]) : [];
                        page["window"] = WindowShot(output, "show-" + key);
                        DetailScroll.UpdateLayout(); SmoothScroll.Jump(DetailScroll, Math.Max(0, EpisodesHead.TranslatePoint(new Point(0, 0), DetailScroll).Y + DetailScroll.VerticalOffset - 90)); await DetailsAsync();
                        page["episodes"] = WindowShot(output, $"show-{key}-episodes"); page["episodesAt"] = DetailScroll.VerticalOffset;
                        if (key == "arcane" && SeasonSelector.Items.Count > 1)
                        {
                            // The other season's episodes, by its pill.
                            page["pills"] = SeasonPills.Children.OfType<FrameworkElement>().Select(x => Rounded(Box(x, root))).ToList();
                            SeasonSelector.SelectedIndex = SeasonSelector.SelectedIndex == 0 ? 1 : 0; await Task.Delay(1500); await DetailsAsync();
                            page["otherSeason"] = WindowShot(output, "show-arcane-other");
                        }
                        pages[key] = page; await CloseDetailsAsync();
                    }
                    catch (InvalidOperationException ex) { failed.Add($"shows/{key}: {ex.Message}"); }
                return pages;
            }, 420);
            await Clean();
            await Part("search", async () =>
            {
                SearchNav_Click(this, new()); await Task.Delay(1500); await ArtworkAsync();
                var content = (FrameworkElement)LibraryScroll.Content; var field = Box(SearchField, content);
                var search = new Dictionary<string, object> { ["empty"] = WindowShot(output, "search-empty"), ["field"] = Rounded(Box(SearchField, root)) };
                const string query = "mad max"; var typing = new List<object>();
                for (var length = 1; length <= query.Length; length++)
                {
                    SearchBox.Text = query[..length]; SearchBox.CaretIndex = length; content.UpdateLayout();
                    typing.Add(new { text = SearchBox.Text, file = SaveShot(output, $"search-type-{length}.jpg", RenderArea(content, field, Background)) });
                }
                await Task.Delay(2500); await ArtworkAsync();
                search["typing"] = typing; search["page"] = await PageShotAsync(output, "search", LibraryScroll, 4); search["window"] = WindowShot(output, "search");
                SearchBox.Text = "ghost"; await Task.Delay(2500); await ArtworkAsync(); search["ghost"] = WindowShot(output, "search-ghost");
                SearchBox.Text = ""; return search;
            });
            await Clean();
            await Part("discover", () => DiscoverShotsAsync(output), 420);
            await Clean();
            await Part("mylist", () => MyListShotsAsync(output));
            await Clean();
            await Part("settings", async () =>
            {
                await BrowseAsync("home"); Settings_Click(this, new()); await Task.Delay(1100);
                var tabs = new List<object>();
                foreach (var tab in new[] { "general", "playback", "subtitles", "appearance", "privacy", "discord" })
                    try
                    {
                        SelectSettingsTab(tab, animate: false); await Task.Delay(900); SmoothScroll.Jump(SettingsScroll); UpdateLayout();
                        tabs.Add(new { tab, file = WindowShot(output, "settings-" + tab), scroll = Rounded(Box(SettingsScroll, root)) });
                    }
                    catch (Exception ex) { failed.Add($"settings/{tab}: {ex.Message}"); }
                await CloseSettingsAnimatedAsync(); await Task.Delay(500);
                return tabs;
            });
            await Clean();
            await Part("whatsnew", async () =>
            {
                ShowWhatsNew(WhatsNew.Recent(ReleaseFeed.ParseVersion(JellyfinClient.AppVersion) ?? new Version(0, 0, 0))); await Task.Delay(1500); UpdateLayout();
                object shot = new { window = WindowShot(output, "whatsnew"), card = SaveShot(output, "whatsnew-card.png", RenderArea(WhatsNewCard, new Rect(WhatsNewCard.RenderSize), null)), rect = Rounded(Box(WhatsNewCard, root)) };
                return shot;
            });
            await Clean();
            await Part("couch", async () =>
            {
                await BrowseAsync("home"); await Task.Delay(800); UpdateLibraryCover();
                SetCouchMode(true); await Task.Delay(2200); CloseNoticeForGallery(); await ArtworkAsync(); UpdateLayout(); UpdateLibraryCover(); await Task.Delay(500);
                var shots = new List<string>(); var screen = (FrameworkElement)Content;
                string Screen(string file) => SaveShot(output, file, RenderArea(screen, new Rect(screen.RenderSize), Background, 3840 / Math.Max(1, screen.ActualWidth)));
                // The same another way (the check's), kept beside: one of the two was all black.
                async Task Again(string name)
                {
                    await CaptureAsync(output, name, 2); var png = Path.Combine(output, name + ".png");
                    using (var from = File.OpenRead(png)) SaveShot(output, name + ".jpg", BitmapFrame.Create(from, BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
                    File.Delete(png);
                }
                FocusFirst(); await Task.Delay(700); shots.Add(Screen("couch-00.jpg")); await Again("couchb-00");
                for (var i = 1; i <= 6; i++)
                {
                    Do(i is 1 or 5 ? Couch.Action.Down : Couch.Action.Right); await Task.Delay(800); await ArtworkAsync(); CloseNoticeForGallery();
                    shots.Add(Screen($"couch-{i:00}.jpg")); await Again($"couchb-{i:00}");
                }
                Do(Couch.Action.Select); await Task.Delay(2500); await DetailsAsync(); shots.Add(Screen("couch-title.jpg")); await Again("couchb-title");
                object shot = new { files = shots, zoom = _zoom, width = screen.ActualWidth, height = screen.ActualHeight, seen = Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(screen)).Select(i => VisualTreeHelper.GetChild(screen, i)).OfType<FrameworkElement>().Where(x => x.IsVisible).Select(x => new { type = x.GetType().Name, x.Name, x.Opacity, rect = Rounded(Box(x, screen)) }).ToList() };
                SetCouchMode(false); await Task.Delay(1200);
                return shot;
            });
            await Clean();
            await Part("player", () => PlayerShotsAsync(output, failed), 420);
            await File.WriteAllTextAsync(Path.Combine(output, "demo-shots-result.txt"), (failed.Count == 0 ? "PASS" : "PARTIAL") + $": {done.Count} parts, {failed.Count} failures.\n" + string.Join("\n", failed));
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(output, "demo-shots-result.txt"), $"FAIL: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            Environment.ExitCode = 1;
        }
        finally { Close(); }
    }

    /// <summary>« Who's watching? », the home turned on by the administrator (as <see cref="FamilyShotAsync"/>), the account signed in left as it is.</summary>
    private async Task<object> HallShotsAsync(string output, string server)
    {
        const string password = "mira-gallery-home";
        var name = Environment.GetEnvironmentVariable("MIRA_GALLERY_OWNER") ?? "owner"; var secret = Environment.GetEnvironmentVariable("MIRA_GALLERY_OWNER_PASSWORD") ?? "";
        Connection own; using (var first = new JellyfinClient(new(server, "", name, "", _profile.DeviceId + "o"))) own = await first.LoginAsync(name, secret);
        using var admin = new JellyfinClient(own);
        await admin.HomeSetPasswordAsync(password);
        var settings = await admin.HomeSettingsAsync() ?? throw new InvalidOperationException("No home: is Mira's extension in Jellyfin's plugins?");
        var accounts = settings.Profiles.Where(x => !x.Admin && !x.Disabled).ToList();
        foreach (var account in accounts) await admin.HomeOfferAsync(account.Id, true);
        using var client = HomeClient(admin.Connection.Server);
        var joined = await client.HomeJoinAsync(password, _profile.DeviceId, "Mira · Living room");
        var order = new[] { "Alex", "Lina", "Sam", "Noa" };
        _home = new HomeMembership { Server = admin.Connection.Server, Name = "Alex", Token = joined.Token, DeviceId = joined.DeviceId, Profiles = [.. joined.Profiles.OrderBy(x => Array.IndexOf(order, x.Name) is var i and >= 0 ? i : order.Length)] };
        try
        {
            ShowHall(); await Task.Delay(3000); Keyboard.ClearFocus(); await Task.Delay(400);
            var root = (FrameworkElement)Content;
            return new { window = WindowShot(output, "hall"), tiles = Descendants<Button>(FamilyOverlay).Where(x => x.IsVisible).Select(x => new { name = AutomationProperties.GetName(x), rect = Rounded(Box(x, root)) }).ToList() };
        }
        finally { FamilyOverlay.Visibility = Visibility.Collapsed; _home = null; _familyFaces.Clear(); }
    }

    /// <summary>« Discover » as this Jellyfin and TMDB fill it, then « Surprise me », its clock stepped a sixtieth of a second at a time.</summary>
    private async Task<object> DiscoverShotsAsync(string output)
    {
        var root = (FrameworkElement)Content;
        await ShowDiscoverAsync();
        for (var i = 0; i < 240 && (_discover is null || DiscoverRows.Children.Count < 3); i++) await Task.Delay(250);
        if (_discover is not { } known) throw new InvalidOperationException("Discover stayed empty: is Mira's extension in Jellyfin's plugins, and TMDB in reach?");
        await Task.Delay(6000); await ArtworkAsync();
        var page = await PageShotAsync(output, "discover", DiscoverScroll, 0);
        page["window"] = WindowShot(output, "discover");
        var rows = (FrameworkElement)DiscoverScroll.Content;
        page["blocks"] = DiscoverRows.Children.OfType<FrameworkElement>().Select(x => new { type = x.GetType().Name, rect = Rounded(Box(x, rows)), words = Descendants<TextBlock>(x).Select(t => t.Text).Where(t => t.Length > 0).Take(3).ToList() }).ToList();
        page["surpriseButton"] = _surpriseOpen is { IsVisible: true } open ? Rounded(Box(open, root)) : "";
        var draws = new List<object>(); _surpriseRefused = [];
        foreach (var kind in new[] { DiscoverKind.All, DiscoverKind.Anime })
        {
            var first = kind == DiscoverKind.All;
            // The run is taken from WPF's clock as soon as it starts: its posters come, then each frame is drawn at its time.
            _surpriseKind = kind;
            var drawing = first ? OpenSurpriseAsync() : DrawSurpriseAsync();
            for (var i = 0; i < 200 && _surpriseRun is null; i++) await Task.Delay(10);
            if (_surpriseRun is not { } run) throw new InvalidOperationException("Surprise me draws nothing.");
            CompositionTarget.Rendering -= SurpriseFrame;
            for (var i = 0; i < 80 && !run.Loaded; i++) await Task.Delay(250);
            await Task.Delay(3500);
            var files = new List<string>(); object? place = null; double clock = 0;
            for (var i = 0; i < 260 && ReferenceEquals(_surpriseRun, run); i++)
            {
                if (i > 0) { run.Advance(1000d / 60); clock += 1000d / 60; }
                if (run is { Loaded: true, Ready: false, Closed: true } && _surpriseFill is { } fill) { _surpriseFill = null; fill(); run.Ready = true; await Task.Delay(2500); }
                if (run.Opening && _surpriseNext is { } next) { _surpriseNext = null; ShowSurpriseDrawn(next); }
                if (_surpriseSeating is { } seating && place is null) place = Rounded(SeatPlace(seating.Drawn));
                if (run.Done) SettleSurprise(); else ShowSurpriseFrame(run);
                UpdateLayout(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                files.Add(SaveShot(output, $"surprise-{draws.Count}-{i:000}.jpg", RenderArea(root, new Rect(root.RenderSize), Background, 1920 / root.ActualWidth), 90));
                if (run.Done) break;
            }
            await Task.WhenAny(drawing, Task.Delay(5000)); await Task.Delay(1500); UpdateLayout();
            draws.Add(new { kind = kind.ToString(), title = _surpriseShown?.Title.Name, why = _surpriseShown?.Why, frames = files.Count, clock, seat = place, window = WindowShot(output, $"surprise-{draws.Count}") });
        }
        page["surprise"] = draws;
        return page;
    }

    /// <summary>The extension's answers about the lists, made here (no account, neither AniList nor MyAnimeList); everything else goes to Jellyfin.</summary>
    private sealed class ShotStand : DelegatingHandler
    {
        public AnimePage? Page;
        public ShotStand() : base(new HttpClientHandler()) { }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (!path.Contains("/lists/", StringComparison.Ordinal)) return base.SendAsync(request, ct);
            if (path.EndsWith("/lists/image", StringComparison.Ordinal))
            {
                var id = Uri.UnescapeDataString(request.RequestUri.Query).Split('/')[^1];
                return base.SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri(request.RequestUri, $"/Items/{id}/Images/Primary?maxWidth=700&quality=95")), ct);
            }
            return Task.FromResult(path.EndsWith("/lists/page", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(Page, AnimeWire.Json), Encoding.UTF8, "application/json") } : new(HttpStatusCode.NoContent));
        }
    }
    /// <summary>« My list » in Discover, of the library's own anime: their posters are this Jellyfin's, the list a demonstration's.</summary>
    private async Task<object> MyListShotsAsync(string output)
    {
        var now = DateTimeOffset.Now; var id = 0; var root = (FrameworkElement)Content;
        ResetFilters(); _catalog.View = "Series"; await NavigateLibraryAsync(); var all = _catalog.Items.ToList();
        ResetFilters(); _catalog.View = "Movie"; await NavigateLibraryAsync(); all.AddRange(_catalog.Items);
        AnimeCard Card(string name, int year, int episodes, AnimeStatus status, int progress = 0, int score = 0)
        {
            var item = all.FirstOrDefault(x => x.Name.Contains(name, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException($"No title named {name}.");
            return new(new AnimeTitle(AnimeSites.AniList, ++id, item.Name, null, episodes == 1 ? "MOVIE" : "TV", year, episodes, "https://s4.anilist.co/" + item.Id, 8.4, episodes == 1 ? 100 : 24, true, 1000 + id),
                new AnimeEntry(status, progress, score, Updated: now.AddDays(-1)), item.Id, item.Id, episodes == 1 ? null : 1, episodes == 1 ? null : progress + 1);
        }
        var page = new AnimePage(AnimeSites.AniList, "alex_watches", AnimeRules.Ten,
            [Card("Frieren", 2023, 28, AnimeStatus.Watching, 4, 90), Card("Edgerunners", 2022, 10, AnimeStatus.Watching, 2), Card("Cowboy Bebop", 1998, 26, AnimeStatus.Watching, 3), Card("Samurai Champloo", 2004, 26, AnimeStatus.Planning), Card("Perfect Blue", 1997, 1, AnimeStatus.Planning), Card("Paprika", 2006, 1, AnimeStatus.Planning)],
            [], [], [Card("Akira", 1988, 1, AnimeStatus.Completed, 1, 100), Card("Ghost in the Shell", 1995, 1, AnimeStatus.Completed, 1, 90), Card("Your Name", 2016, 1, AnimeStatus.Completed, 1, 80), Card("Princess Mononoke", 1997, 1, AnimeStatus.Completed, 1, 100), Card("Suzume", 2022, 1, AnimeStatus.Completed, 1, 80), Card("Whisper of the Heart", 1995, 1, AnimeStatus.Completed, 1, 90)], 3, 12, 87, now.AddMinutes(-2));
        AnimeSiteState Site(string site, string name) => new(site, true, true, name, AnimeRules.Ten, Watching: 3, Planning: 12, Completed: 87, Synced: now.AddMinutes(-2));
        AnimeSent Sent(string name, string kind, int from, int to, int days) => new("s" + ++id, now.AddDays(-days), kind, name, from, to, [AnimeSites.AniList, AnimeSites.Mal], AnimeStatus.Planning);
        var lists = new AnimeListsState([Site(AnimeSites.AniList, "alex_watches"), Site(AnimeSites.Mal, "alexwatches")], new(), [Sent("Frieren: Beyond Journey’s End", "tick", 3, 4, 0), Sent("Cowboy Bebop", "tick", 2, 3, 1), Sent("Paprika", "add", 0, 0, 3)], []);
        var was = _client!; using var client = new JellyfinClient(was.Connection, new ShotStand { Page = page });
        try
        {
            _client = client; TakeAnimeLists(lists);
            Settings_Click(this, new()); await Task.Delay(800); SelectSettingsTab("anime", animate: false); await Task.Delay(1200);
            var settings = WindowShot(output, "settings-anime"); SettingsOverlay.Visibility = Visibility.Collapsed;
            await ShowDiscoverAsync(); await Task.Delay(2500); TakeAnimeLists(lists); ShowMyListChoice();
            var choice = DiscoverKinds.Children.OfType<RadioButton>().FirstOrDefault(x => Equals(x.Tag, MyListTag)) ?? throw new InvalidOperationException("Discover has no « My list ».");
            choice.IsChecked = true;
            for (var i = 0; i < 60 && Descendants<AnimePoster>(DiscoverRows).Count() < 6; i++) await Task.Delay(250);
            await Task.Delay(4000); await ArtworkAsync();
            var shot = await PageShotAsync(output, "mylist", DiscoverScroll, 0); shot["window"] = WindowShot(output, "mylist"); shot["settings"] = settings; shot["choice"] = Rounded(Box(choice, root));
            return shot;
        }
        finally { _client = was; _myListOpen = false; }
    }

    /// <summary>The player's surface and its buttons' row (a window of its own), over nothing: the film goes under it at the montage.</summary>
    private BitmapSource RenderPlayer(Size size)
    {
        PlayerSurface.UpdateLayout(); PlayerTransport.UpdateLayout();
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(new VisualBrush(PlayerSurface) { Viewbox = new Rect(size), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill }, null, new Rect(size));
            if (PlayerTransport.IsVisible && PlayerTransport.Opacity > 0)
            {
                var at = InSurface(PlayerTransport, new Point());
                context.DrawRectangle(new VisualBrush(PlayerTransport) { Viewbox = new Rect(PlayerTransport.RenderSize), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill }, null, new Rect(at, PlayerTransport.RenderSize));
            }
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * ShotScale), (int)Math.Ceiling(size.Height * ShotScale), 96 * ShotScale, 96 * ShotScale, PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Freeze(); return bitmap;
    }
    /// <summary>The player on a real film: its controls each second as it plays, along the timeline as the pointer scrubs, its menus, the group's chips, then small.</summary>
    private async Task<object> PlayerShotsAsync(string output, List<string> failed)
    {
        var film = await GalleryTitleAsync(Environment.GetEnvironmentVariable("MIRA_GALLERY_PLAYING") ?? "Charge", "Movie");
        await ShowDetailsAsync(film); await DetailsAsync(); await Task.Delay(500);
        var shots = new Dictionary<string, object> { ["title"] = WindowShot(output, "film-playing") };
        await PlayAsync(film, chosen: true);
        for (var i = 0; i < 240 && !_loaded; i++) await Task.Delay(250);
        if (!_loaded || _mpv is not { } mpv) throw new InvalidOperationException("The film did not play within 60 s.");
        var root = (FrameworkElement)Content;
        Activate(); SetCursorPos(700, 400); await Task.Delay(1200);
        var size = new Size(PlayerSurface.ActualWidth, PlayerSurface.ActualHeight); shots["surface"] = new { w = size.Width, h = size.Height };
        async Task<object> Controls(string file, double? fraction = null)
        {
            OpenPlayerSurface(); _lastPlayerInteraction = DateTimeOffset.UtcNow.AddMinutes(5);
            if (!_controlsVisible) { _controlsVisible = true; SetPlayerPanels(true, 0); }
            await Task.Delay(240);
            return new { file = SaveShot(output, file, RenderPlayer(size)), position = mpv.Number("time-pos"), fraction };
        }
        async Task Extra(string name, Func<Task<object>> make)
        {
            try { shots[name] = await make().WaitAsync(TimeSpan.FromSeconds(90)); } catch (Exception ex) { failed.Add($"player/{name}: {ex.GetType().Name}: {ex.Message}"); }
        }
        async Task Seek(double seconds) { TryCommand("seek", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture), "absolute+exact"); await Task.Delay(1500); }
        await Seek(55);
        await Extra("playing", async () => { var list = new List<object>(); for (var i = 0; i < 6; i++) { list.Add(await Controls($"player-{i:00}.png")); await Task.Delay(700); } return list; });
        await Extra("buttons", () => Task.FromResult<object>(Descendants<Button>(PlayerTransport).Concat(Descendants<Button>(PlayerSurface)).Where(x => x.IsVisible && x.ActualWidth > 0)
            .Select(x => new { x.Name, label = AutomationProperties.GetName(x), rect = Rounded(new Rect(InSurface(x, new Point()), x.RenderSize)) }).ToList()));
        await Extra("scrub", async () =>
        {
            await Seek(62);
            var list = new List<object>();
            for (var i = 0; i <= 20; i++)
            {
                var fraction = .12 + (.86 - .12) * i / 20; var point = ScreenAt(SeekBar, fraction, .5);
                SetCursorPos((int)point.X, (int)point.Y); await Task.Delay(i == 0 ? 900 : 450);
                list.Add(await Controls($"player-scrub-{i:00}.png", fraction));
            }
            return new { bar = Rounded(new Rect(InSurface(SeekBar, new Point()), SeekBar.RenderSize)), list };
        });
        SetCursorPos(700, 300); await Seek(88);
        foreach (var (key, button) in new[] { ("tracks", PlayerTracksButton), ("more", PlayerMoreButton) })
            await Extra(key, async () =>
            {
                TogglePlayerMenu(button); await Task.Delay(1000); PlayerMenu.UpdateLayout();
                var from = root.PointToScreen(new Point(0, 0)); var at = PlayerMenu.PointToScreen(new Point(0, 0)); var dpi = VisualTreeHelper.GetDpi(root);
                var place = new Rect((at.X - from.X) / dpi.DpiScaleX, (at.Y - from.Y) / dpi.DpiScaleY, PlayerMenu.ActualWidth, PlayerMenu.ActualHeight);
                var under = await Controls($"player-{key}-under.png");
                var menu = SaveShot(output, $"player-{key}.png", RenderArea(PlayerMenu, new Rect(PlayerMenu.RenderSize), null));
                object? look = null;
                if (key == "tracks" && SubtitleLookButton.IsVisible)
                {
                    SubtitleLook_Click(this, new()); await Task.Delay(700); PlayerMenu.UpdateLayout();
                    look = new { file = SaveShot(output, "player-look.png", RenderArea(PlayerMenu, new Rect(PlayerMenu.RenderSize), null)), w = PlayerMenu.ActualWidth, h = PlayerMenu.ActualHeight };
                }
                PlayerOptionsPopup.IsOpen = false; await Task.Delay(400);
                return new { file = menu, under, place = Rounded(place), look };
            });
        await Extra("paused", async () => { mpv.Set("pause", "yes"); await Task.Delay(900); var shot = await Controls("player-paused.png"); mpv.Set("pause", "no"); await Task.Delay(700); return shot; });
        await Extra("group", async () =>
        {
            await Seek(76);
            _group = new Together.Group("demo", Together.GroupName("Alex"), ["Alex", "Sam", "Noa", "Lina"], "Playing"); UpdateGroupChips(); await Task.Delay(900);
            _group ??= new Together.Group("demo", Together.GroupName("Alex"), ["Alex", "Sam", "Noa", "Lina"], "Playing"); UpdateGroupChips(); await Task.Delay(300);
            var shot = new { controls = await Controls("player-group.png"), chips = Rounded(new Rect(InSurface(GroupChipsPanel, new Point()), GroupChipsPanel.RenderSize)) };
            _group = null; UpdateGroupChips(); await Task.Delay(500);
            return shot;
        });
        await Extra("mini", async () =>
        {
            mpv.Set("pause", "yes"); _miniPointerForCheck = () => true; _catalog.View = "home"; _catalog.ParentId = null; DetailOverlay.Visibility = Visibility.Collapsed; await NavigateLibraryAsync();
            SetMiniPlayer(true); await Task.Delay(1800); await ArtworkAsync(); UpdateLayout(); ShowPlayerControls(); _lastPlayerInteraction = DateTimeOffset.UtcNow.AddMinutes(5); await Task.Delay(500);
            var small = new Size(PlayerSurface.ActualWidth, PlayerSurface.ActualHeight);
            object shot = new { window = WindowShot(output, "mini-window"), frame = Rounded(Box(MiniFrame, root)), shell = Rounded(Box(PlayerShell, root)), controls = SaveShot(output, "mini-controls.png", RenderPlayer(small)), w = small.Width, h = small.Height };
            return shot;
        });
        await Extra("pip", async () =>
        {
            mpv.Set("pause", "no"); EnterPip(); await Task.Delay(1800);
            var pip = _pip ?? throw new InvalidOperationException("No small window.");
            pip.ShowControls(); await Task.Delay(800);
            var controls = pip.Controls.Child as FrameworkElement ?? throw new InvalidOperationException("No controls in the small window.");
            controls.UpdateLayout(); var bounds = pip.Bounds();
            object shot = new { controls = SaveShot(output, "pip-controls.png", RenderArea(controls, new Rect(controls.RenderSize), null)), w = controls.ActualWidth, h = controls.ActualHeight, bounds = new { x = bounds.Left, y = bounds.Top, w = bounds.Width, h = bounds.Height } };
            ReturnFromPip(); await Task.Delay(1200);
            return shot;
        });
        _miniPointerForCheck = null;
        return shots;
    }

    private async Task BrowseAsync(string view)
    {
        _catalog.View = view; _catalog.ParentId = null; ResetFilters(); _filtersOpen = false;
        await NavigateLibraryAsync(); await Task.Delay(1200); await ArtworkAsync(); CloseNoticeForGallery();
    }
    private async Task DetailsAsync() { await Task.Delay(500); await ArtworkAsync(); }
    /// <summary>The window as it is.</summary>
    private string WindowShot(string output, string name) { CloseNoticeForGallery(); UpdateLayout(); var root = (FrameworkElement)Content; return SaveShot(output, name + ".jpg", RenderArea(root, new Rect(root.RenderSize), Background)); }
    /// <summary>
    /// A page: its content in tiles of a window's height (the lists keep only the rows near the screen), the window without
    /// it (rail and title bar, transparent), its cards' places, and each target under the real pointer, drawn alone.
    /// </summary>
    private async Task<Dictionary<string, object>> PageShotAsync(string output, string name, ScrollViewer scroll, int hovers, IEnumerable<FrameworkElement>? first = null)
    {
        for (var offset = 0d; offset < scroll.ExtentHeight; offset += scroll.ViewportHeight * .7)
        {
            SmoothScroll.Jump(scroll, offset); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded); await Task.Delay(250);
        }
        await ArtworkAsync();
        var root = (FrameworkElement)Content; var content = (FrameworkElement)scroll.Content; var tiles = new List<object>();
        for (double y = 0; y < content.ActualHeight - 1 && tiles.Count < 14; y += scroll.ViewportHeight)
        {
            SmoothScroll.Jump(scroll, Math.Min(y, scroll.ScrollableHeight)); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded); await ArtworkAsync();
            var area = new Rect(0, y, content.ActualWidth, Math.Min(scroll.ViewportHeight, content.ActualHeight - y));
            tiles.Add(new { y, h = area.Height, file = SaveShot(output, $"{name}-tile-{tiles.Count:00}.jpg", RenderArea(content, area, Background)) });
        }
        SmoothScroll.Jump(scroll); await Task.Delay(500); await ArtworkAsync();
        var page = new Dictionary<string, object>
        {
            ["tiles"] = tiles, ["width"] = content.ActualWidth, ["height"] = content.ActualHeight, ["viewport"] = Rounded(Box(scroll, root)),
            ["chrome"] = SaveShot(output, $"{name}-chrome.png", RenderChrome(root, scroll == DetailScroll, scroll == DiscoverScroll)),
            ["cards"] = Descendants<MediaCard>(content).Where(x => x.IsVisible && x.ActualWidth > 1).Select(x => new { name = x.Item.Name, type = x.Item.Type, rect = Rounded(Box(x, content)) }).ToList()
        };
        var shots = new List<object>(); var bounds = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
        // A button under the real pointer (its hover is WPF's own), where it shows without scrolling.
        foreach (var target in first ?? [])
        {
            var place = Box(target, content);
            SmoothScroll.Jump(scroll, Math.Clamp(place.Y + place.Height / 2 - scroll.ViewportHeight / 2, 0, scroll.ScrollableHeight));
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            var center = ScreenAt(target, .5, .5);
            if (center.X < 80 || center.X > 1430 || center.Y < 40 || center.Y > 800) continue;
            SetCursorPos((int)center.X, (int)center.Y); await Task.Delay(700);
            var area = Rect.Inflate(place, 12, 12); area.Intersect(bounds);
            shots.Add(new { name = AutomationProperties.GetName(target) is { Length: > 0 } label ? label : target.Name, rect = Rounded(area), scrolled = scroll.VerticalOffset, file = SaveShot(output, $"{name}-hover-{shots.Count:00}.jpg", RenderArea(content, area, Background)) });
        }
        SetCursorPos(1919, 1079); SmoothScroll.Jump(scroll); await Task.Delay(500);
        // A card lit as under the pointer (its ring and its zoom are its own animation), the page at its top.
        if (hovers > 0)
        foreach (var card in Descendants<MediaCard>(content).Where(x => x.IsVisible && x.ActualWidth > 1).OrderBy(x => Box(x, content).Y).ThenBy(x => Box(x, content).X).ToList())
        {
            if (shots.Count >= hovers + (first?.Count() ?? 0)) break;
            var place = Box(card, content);
            if (place.Right > content.ActualWidth - 30) continue;
            card.SetHover(true); await Task.Delay(330);
            var area = Rect.Inflate(place, 12, 12); area.Intersect(bounds);
            shots.Add(new { name = card.Item.Name, rect = Rounded(area), scrolled = 0d, file = SaveShot(output, $"{name}-hover-{shots.Count:00}.jpg", RenderArea(content, area, Background)) });
            card.SetHover(false);
        }
        await Task.Delay(300);
        page["hovers"] = shots;
        return page;
    }
    /// <summary>The window without the page's scrolled content: the rail and the title bar over nothing.</summary>
    private BitmapSource RenderChrome(FrameworkElement root, bool details, bool discover = false)
    {
        var hidden = discover ? new UIElement[] { DiscoverScroll, LibraryShell } : details ? new UIElement[] { DetailScroll, LibraryShell } : new UIElement[] { LibraryScroll };
        var background = DetailOverlay.ReadLocalValue(Panel.BackgroundProperty); var under = DiscoverOverlay.ReadLocalValue(Panel.BackgroundProperty);
        foreach (var element in hidden) element.Visibility = Visibility.Hidden;
        if (details) DetailOverlay.Background = null; if (discover) DiscoverOverlay.Background = null;
        try { root.UpdateLayout(); return RenderArea(root, Box(root, root), null); }
        finally
        {
            foreach (var element in hidden) element.Visibility = Visibility.Visible;
            if (details) DetailOverlay.SetValue(Panel.BackgroundProperty, background); if (discover) DiscoverOverlay.SetValue(Panel.BackgroundProperty, under);
        }
    }
    private static Point ScreenAt(FrameworkElement element, double x, double y) => element.PointToScreen(new Point(element.ActualWidth * x, element.ActualHeight * y));
    /// <summary>A real click where the pointer is.</summary>
    private async Task ClickAsync()
    {
        await Task.Delay(120);
        SendShotInput(1, [new ShotInput { Type = 0, Mouse = new() { Flags = 0x0002 } }], System.Runtime.InteropServices.Marshal.SizeOf<ShotInput>()); await Task.Delay(90);
        SendShotInput(1, [new ShotInput { Type = 0, Mouse = new() { Flags = 0x0004 } }], System.Runtime.InteropServices.Marshal.SizeOf<ShotInput>());
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background); await Task.Delay(500);
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct ShotMouse { public int X, Y; public int Data; public uint Flags; public uint Time; public IntPtr Extra; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 40)] private struct ShotInput { [System.Runtime.InteropServices.FieldOffset(0)] public uint Type; [System.Runtime.InteropServices.FieldOffset(8)] public ShotMouse Mouse; }
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendInput", SetLastError = true)] private static extern uint SendShotInput(uint count, ShotInput[] inputs, int size);
    private static object Rounded(Rect rect) => new { x = Math.Round(rect.X, 1), y = Math.Round(rect.Y, 1), w = Math.Round(rect.Width, 1), h = Math.Round(rect.Height, 1) };
    private static Rect Box(FrameworkElement element, FrameworkElement ancestor) =>
        element == ancestor ? new Rect(element.RenderSize) : element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));
    /// <summary>
    /// A part of an element at twice its size, over a backdrop or transparent. The brush draws the element where its
    /// parent puts it (a page scrolled is drawn moved up): the area is moved the same way. Without the posters' pictures
    /// (RenderCache): made at the window's scale, they would be stretched.
    /// </summary>
    private static BitmapSource RenderArea(FrameworkElement element, Rect area, Brush? backdrop, double scale = ShotScale)
    {
        var visual = new DrawingVisual(); var target = new Rect(0, 0, area.Width, area.Height);
        var moved = VisualTreeHelper.GetOffset(element); var from = area; from.Offset(moved.X, moved.Y);
        using (var context = visual.RenderOpen())
        {
            if (backdrop is not null) context.DrawRectangle(backdrop, null, target);
            context.DrawRectangle(new VisualBrush(element) { Viewbox = from, ViewboxUnits = BrushMappingMode.Absolute, Viewport = target, ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill }, null, target);
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(area.Width * scale), (int)Math.Ceiling(area.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var pictured = MediaCard.Live.Where(x => x.Pictured).ToList();
        foreach (var card in pictured) card.Pictured = false;
        // Whatever else is kept as one picture at the window's scale: drawn again at this one.
        var kept = Descendants<UIElement>(element).Where(x => x.CacheMode is not null).Select(x => (x, x.CacheMode)).ToList();
        foreach (var (item, _) in kept) item.CacheMode = null;
        try { bitmap.Render(visual); }
        finally { foreach (var (item, mode) in kept) item.CacheMode = mode; foreach (var card in pictured) card.Pictured = true; }
        bitmap.Freeze(); return bitmap;
    }
    private static string SaveShot(string folder, string file, BitmapSource bitmap, int quality = 92)
    {
        BitmapEncoder encoder = file.EndsWith(".png", StringComparison.Ordinal) ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = quality };
        encoder.Frames.Add(BitmapFrame.Create(encoder is PngBitmapEncoder ? bitmap : new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0)));
        using var stream = File.Create(Path.Combine(folder, file)); encoder.Save(stream);
        return file;
    }
}
