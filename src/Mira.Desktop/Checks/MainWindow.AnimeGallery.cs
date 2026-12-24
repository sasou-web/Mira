using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>The extension's answers for the gallery, made here: no server, no account, neither AniList nor MyAnimeList.</summary>
    private sealed class AnimeStand : HttpMessageHandler
    {
        public AnimePage? Page; public AnimeOnTitle? Title; public bool Down; public readonly List<string> Asked = [];
        public List<AnimeTitle> Found = [];
        /// <summary>Held back until then: the list's answer for a title, and what this account may do.</summary>
        public Task TitleLater = Task.CompletedTask, RightsLater = Task.CompletedTask;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            Asked.Add(request.Method + " " + path + (request.Content is null ? "" : " " + await request.Content.ReadAsStringAsync(ct)));
            static HttpResponseMessage Json(object? body) => body is null ? new(HttpStatusCode.NoContent) : new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body, AnimeWire.Json), Encoding.UTF8, "application/json") };
            if (path.EndsWith("/lists/page", StringComparison.Ordinal)) return Down ? new(HttpStatusCode.BadGateway) { Content = new StringContent("{\"problem\":\"Down\"}", Encoding.UTF8, "application/json") } : Json(Page);
            if (path.Contains("/lists/title/", StringComparison.Ordinal)) { var title = Title; await TitleLater; return Json(title); }
            // An account that may add subtitles, on a server with Mira's extension: a season's « ⋮ » has its sync and its subtitles.
            if (path.EndsWith("/Users/Me", StringComparison.Ordinal)) { await RightsLater; return Json(new { Id = "gallery", Name = "Alex", Policy = new { EnableSubtitleManagement = true } }); }
            if (path.EndsWith("/Mira/manifest.webmanifest", StringComparison.Ordinal)) return Json(new { });
            if (path.EndsWith("/lists/search", StringComparison.Ordinal)) return Json(new { found = Found });
            if (path.EndsWith("/lists/entry", StringComparison.Ordinal)) return Json(new { failed = Array.Empty<string>() });
            if (path.Contains("/lists/", StringComparison.Ordinal) && request.Method != HttpMethod.Get) return new(HttpStatusCode.NoContent);
            return new(HttpStatusCode.NotFound);
        }
    }

    /// <summary>
    /// « Anime lists » in the public gallery (31-anime…), every state of the mock-ups, from fictional titles: Réglages (none,
    /// one, two lists, one that asks to sign in again), « My list » in Discover (loading, whole, empty, out of reach), the
    /// line of a title's page (a series': <see cref="CheckSeasonLineAsync"/>, and its first screen, <see cref="CheckSeriesFrontAsync"/>), its menu, the chooser. Checks what each holds, that a change is sent once and together, and
    /// that « My list » leaves with the last list.
    /// </summary>
    private async Task<string> CheckAnimeGalleryAsync(string output)
    {
        var now = DateTimeOffset.Now; var id = 0;
        AnimeCard Card(string name, AnimeStatus? status = null, int progress = 0, int? episodes = 12, int score = 0, bool here = false) =>
            new(new AnimeTitle(AnimeSites.AniList, ++id, name, null, episodes == 1 ? "MOVIE" : "TV", 2020 + id % 6, episodes, null, 7 + id % 20 / 10d, 24, true, 1000 + id),
                status is { } s ? new AnimeEntry(s, progress, score, Updated: now.AddDays(-1)) : null, here ? "i" + id : null, here ? "p" + id : null, here && episodes != 1 ? 1 : null);
        var page = new AnimePage(AnimeSites.AniList, "alex_watches", AnimeRules.Ten,
            [Card("The Last Mage", AnimeStatus.Watching, 17, 28, 90, true), Card("Blue Orchestra", AnimeStatus.Watching, 9, 26, here: true), Card("Spirit Rail", AnimeStatus.Planning, here: true), Card("Moon Garden", AnimeStatus.Planning, episodes: 1, here: true)],
            [Card("Harbour Lights", AnimeStatus.Planning, episodes: 1), Card("Iron Valley", AnimeStatus.Planning, episodes: 24), Card("Paper Moon", AnimeStatus.Planning, episodes: 13)],
            [Card("Blue Orchestra 2nd Season", episodes: 26), Card("Glass City: Final Season", episodes: 10)],
            [Card("Glass City", AnimeStatus.Completed, 12, 12, 80, true), Card("Night Drive", AnimeStatus.Completed, 12)], 4, 23, 112, now.AddMinutes(-2));
        AnimeSiteState Site(string site, string name) => new(site, true, true, name, AnimeRules.Ten, Watching: 4, Planning: 23, Completed: 112, Synced: now.AddMinutes(-2));
        AnimeSiteState off = new(AnimeSites.AniList, true, false), offMal = new(AnimeSites.Mal, true, false), anilist = Site(AnimeSites.AniList, "alex_watches"), mal = Site(AnimeSites.Mal, "alexwatches");
        AnimeSent Sent(string name, string kind, int from, int to, int days, params string[] sites) => new("s" + ++id, now.AddDays(-days), kind, name, from, to, sites, AnimeStatus.Planning);
        AnimeSent[] sent = [Sent("The Last Mage", "tick", 17, 17, 0, AnimeSites.AniList, AnimeSites.Mal), Sent("Blue Orchestra", "tick", 8, 9, 1, AnimeSites.AniList, AnimeSites.Mal), Sent("Moon Garden", "add", 0, 0, 3, AnimeSites.AniList)];
        AnimeListsState none = new([off, offMal], new(), [], []), one = new([anilist, offMal], new(), sent, []), two = new([anilist, mal], new(), sent, [new("k", "i", "Tidal Hearts", 2, 1)]);

        var stand = new AnimeStand { Page = page };
        // What the account may do asked each time, never kept from the part before: it comes late in the seasons' line (RightsLater).
        using var client = new JellyfinClient(new Connection("http://127.0.0.1:9/", "gallery", "Alex", "", "gallery"), stand) { MeKept = TimeSpan.Zero };
        var (was, demo, lifetime) = (_client, _demo, _connectionLifetime); var drawn = 0;
        // What is not as it should be, said together at the end: every picture is drawn meanwhile.
        var wrong = new List<string>();
        async Task Draw(string name, (FrameworkElement Element, Point At)? popup = null) { await CaptureAsync(output, "31-anime-" + name, popup: popup); drawn++; }
        async Task Until(Func<bool> there, string what) { for (var i = 0; i < 100 && !there(); i++) await Task.Delay(50); UpdateLayout(); if (!there()) wrong.Add($"{what} ({Descendants<AnimePoster>(DiscoverRows).Count()} posters, {_myListError?.GetType().Name ?? "no error"}{(_myListBusy ? ", still asking" : "")}): {Words(DiscoverRows)}"); }
        string Words(DependencyObject root) => string.Join(" | ", Descendants<TextBlock>(root).Where(x => x.IsVisible).Select(x => new System.Windows.Documents.TextRange(x.ContentStart, x.ContentEnd).Text));
        void Holds(DependencyObject root, string where, params string[] texts) { var words = Words(root); foreach (var text in texts) if (!words.Contains(text, StringComparison.Ordinal)) wrong.Add($"{where}: « {text} » is not there: {words}"); }
        async Task DrawMenu(string name)
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            if (_animePopup is not { IsOpen: true, Child: FrameworkElement body, PlacementTarget: FrameworkElement anchor }) throw new InvalidOperationException($"Anime lists: the menu {name} is not open.");
            var root = (FrameworkElement)Content; var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(root); var from = anchor.TransformToAncestor(root).Transform(new Point(0, 0));
            var offset = MissingMenuPlace(anchor, new Size(body.ActualWidth * dpi.DpiScaleX, body.ActualHeight * dpi.DpiScaleY));
            var place = new Rect(from.X + offset.X / dpi.DpiScaleX, from.Y + offset.Y / dpi.DpiScaleY, body.ActualWidth, body.ActualHeight);
            await Draw(name, (body, place.TopLeft));
            if (place.Left < 0 || place.Right > root.ActualWidth + 1 || place.Bottom > root.ActualHeight + 1) wrong.Add($"the menu {name} leaves the window: {place} in {root.ActualWidth:0} × {root.ActualHeight:0}.");
        }
        try
        {
            // The demo has no connection, its lifetime is over: one for the answers made here.
            _client = client; _demo = false; _connectionLifetime = new(); Width = 1440; Height = 900;
            SettingsOverlay.Visibility = Visibility.Visible; SettingsOverlay.Opacity = 1;
            TakeAnimeLists(none); SelectSettingsTab("anime", animate: false); await Draw("settings-none");
            Holds(AnimePage, "no list", "AniList", "MyAnimeList", AnimeText.OfferTitle, AnimeText.OfferAbout, AnimeText.ConnectTo(AnimeSites.AniList), AnimeText.Learns);
            TakeAnimeLists(one); foreach (var fold in Descendants<SettingFold>(AnimePage)) fold.IsExpanded = true;
            await Draw("settings-one"); Holds(AnimePage, "sent lately, open", AnimeText.Undo);
            TakeAnimeLists(one); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); if (!Descendants<SettingFold>(AnimePage).Any(x => x.IsExpanded)) wrong.Add("« Sent lately » folds back as the page is drawn again.");
            Holds(AnimePage, "one list", "alex_watches", AnimeText.ConnectToo, SettingTexts.Of("anime-tick").Name, SettingTexts.Of("anime-private").Name, SettingTexts.Of("anime-sent").Name);
            if (Words(AnimePage).Contains(SettingTexts.Of("anime-follows").Name, StringComparison.Ordinal)) throw new InvalidOperationException("Anime lists: « My list follows » shows with one list.");
            TakeAnimeLists(two with { Differ = 14 }); await Draw("settings-two"); Holds(AnimePage, "two lists", "alexwatches", SettingTexts.Of("anime-follows").Name, AnimeText.SecondText(14), AnimeText.UnsureTitle);
            var refused = mal with { Problem = AnimeProblem.Refused, Waiting = 2 };
            var asking = new AnimeListsState([anilist with { Problem = AnimeProblem.SignIn, Ends = now.AddDays(-1), Waiting = 3 }, refused], new(), [], []) { Admin = true };
            TakeAnimeLists(asking);
            await Draw("settings-asks"); SettingsScroll.ScrollToEnd(); await Draw("settings-asks-end"); Holds(AnimePage, "both ask", AnimeText.SignInAgain, SettingTexts.Of("anime-client").Name);
            // Nothing connected, MyAnimeList waiting for a Client ID: its line, found first, has nothing to press, and « Connect AniList » was not looked for (Dell, 2026-12-22).
            TakeAnimeLists(new([off, offMal with { Offered = false }], new(), [], []) { Admin = true });
            SettingsSearchBox.Text = "client id"; await Draw("settings-client-found"); OpenFirstSetting(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            if (FoldAt()?.Title != SettingTexts.Of("anime-client").Name) wrong.Add("Enter in the settings' search, no list connected, does not go to the Client ID: " + FocusManager.GetFocusedElement(this));
            TakeAnimeLists(asking);
            // Entrée in the search: on the line found, though the page is drawn again as it opens, and once more by Jellyfin's answer before the keyboard gets there. Then Tab, from the Client ID to its button (Dell, 2026-12-22).
            SettingsSearchBox.Text = "client id"; OpenFirstSetting(); DrawAnimePage(); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            SettingFold? FoldAt() { var at = FocusManager.GetFocusedElement(this) as DependencyObject; while (at is not null and not SettingFold) at = System.Windows.Media.VisualTreeHelper.GetParent(at); return at as SettingFold; }
            if (FoldAt() is not { } clientFold || clientFold.Title != SettingTexts.Of("anime-client").Name) wrong.Add("Enter in the settings' search does not go to the Client ID: " + FocusManager.GetFocusedElement(this));
            else
            {
                clientFold.IsExpanded = true; UpdateLayout();
                var box = Descendants<TextBox>(clientFold).First(); box.Text = "0123456789abcdef"; box.Focus(); await Draw("settings-client");
                box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                if (FocusManager.GetFocusedElement(this) is not Button save || System.Windows.Automation.AutomationProperties.GetAutomationId(save) != "client-save") wrong.Add("Tab from the Client ID does not go to its button: " + FocusManager.GetFocusedElement(this));
            }
            Width = 1000; Height = 700; TakeAnimeLists(two); SettingsScroll.ScrollToTop(); await Draw("settings-two-small"); Width = 1440; Height = 900;
            SettingsOverlay.Visibility = Visibility.Collapsed;

            // Discover → « My list ».
            DiscoverOverlay.Visibility = Visibility.Visible; DiscoverOverlay.Opacity = 1; DiscoverOverlay.IsHitTestVisible = true; _discoverTitle = null;
            ShowDiscoverHead(null); ShowMyListChoice();
            RadioButton? Choice() => DiscoverKinds.Children.OfType<RadioButton>().FirstOrDefault(x => Equals(x.Tag, MyListTag));
            if (Choice() is not { } choice) throw new InvalidOperationException("Discover has no « My list » with two lists connected.");
            _myList = null; _myListBusy = true; choice.IsChecked = true; await Draw("mylist-loading");
            ForgetMyList(); await Until(() => Descendants<AnimePoster>(DiscoverRows).Count() == 11, "« My list » does not come");
            await Draw("mylist"); Holds(DiscoverOverlay, "« My list »", MyList.ReadyTitle, MyList.ToGetTitle, MyList.NextTitle, MyList.FinishedTitle, AnimeText.PlayNext(page.Ready[0]), AnimeText.AddToPlanning, "alex_watches");
            SmoothScroll.Jump(DiscoverScroll, 900); await Draw("mylist-more"); SmoothScroll.Jump(DiscoverScroll);
            var finished = Descendants<AnimePoster>(DiscoverRows).First(x => x.Card.Title.Name == "Glass City");
            finished.BringIntoView(); UpdateLayout(); finished.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await DrawMenu("mylist-menu"); CloseAnimeMenu();
            SmoothScroll.Jump(DiscoverScroll); stand.Page = page with { Problem = AnimeProblem.Down, Synced = now.AddHours(-3) }; ForgetMyList();
            await Until(() => Words(DiscoverRows).Contains(AnimeText.Again, StringComparison.Ordinal), "the banner of a site out of reach does not come"); await Draw("mylist-down");
            stand.Page = page with { Ready = [], ToGet = [], Next = [], Finished = [], Watching = 0, Planning = 0, Completed = 0 }; ForgetMyList();
            await Until(() => Words(DiscoverRows).Contains(AnimeText.EmptyTitle, StringComparison.Ordinal), "the empty list does not say so"); await Draw("mylist-empty");
            stand.Down = true; ForgetMyList(); await Until(() => _myListError is not null, "a list that cannot be read does not say so"); await Draw("mylist-error"); stand.Down = false; stand.Page = page;
            TakeAnimeLists(two with { Choices = new(Discover: false) });
            if (Choice() is not null || _myListOpen) throw new InvalidOperationException("« My list » stays in Discover once it is turned off.");
            DiscoverOverlay.Visibility = Visibility.Collapsed;

            // A title's page: a film's right column, a series' line of seasons, the menu, the chooser.
            var film = _demoItems!.First(x => x.Type == "Movie"); var series = _demoItems!.First(x => x.Type == "Series");
            var anime = new AnimeTitle(AnimeSites.AniList, 77, "The Last Mage", null, "TV", 2023, 28, null, 8.8, 24, true, 1077);
            AnimeOnTitle linked = new(AnimeOnTitle.Linked, "k", 1, [new(AnimeSites.AniList, anime, new(AnimeStatus.Watching, 17, 90), AnimeRules.Ten), new(AnimeSites.Mal, anime with { Site = AnimeSites.Mal, Id = 1077, Other = 77 }, new(AnimeStatus.Watching, 12, 90), AnimeRules.Ten)], AnimeSites.AniList) { Ticked = 3 };
            TakeAnimeLists(two);
            async Task Page(MediaItem item, AnimeOnTitle on, string name, Panel? parent)
            {
                _demo = true; await ShowDetailsAsync(item); _demo = false; stand.Title = on; UpdateLayout();
                if (item.Type == "Series") { _seasonBusy = true; SeasonSelector.Items.Clear(); SeasonSelector.Items.Add(new ComboBoxItem { Tag = new EpisodePage(1, 0, 28, "Season 1"), IsSelected = true }); _seasonBusy = false; }
                await ShowAnimeLineAsync(); UpdateLayout(); await Draw(name);
                if (parent is null) { if (!SeasonList.IsVisible || _animeLine is { IsVisible: true } || !ReferenceEquals((_animeAnchor as FrameworkElement)?.Parent, SeasonList)) wrong.Add($"the line of {name} is not beside its season's counter."); }
                else if (_animeLine is not { IsVisible: true } line || !ReferenceEquals(line.Parent, parent) || SeasonList.IsVisible) wrong.Add($"the line of {name} is not at its place ({(_animeLine?.Parent as FrameworkElement)?.Name ?? "nowhere"}).");
            }
            await Page(film, linked with { Season = null, Sites = [linked.Sites![0] with { Title = anime with { Episodes = 1, Format = "MOVIE" }, Entry = null }] }, "title-film-add", FilmColumn ? DetailAside : DetailHeroText);
            await Page(series, linked with { State = AnimeOnTitle.Unsure, Sites = null }, "title-unsure", null);
            await Page(series, linked, "title-series", null);
            OpenAnimeMenu(_animeAnchor!, new(anime, linked.Main!.Entry, AnimeRules.Ten), null, linked, AnimeAsked()); await DrawMenu("title-menu");
            Holds(_animePopup!.Child, "the menu", AnimeText.Status, "17", "★ 9", AnimeText.NotThisOne, AnimeText.Both(linked));
            // Two presses in a row: shown at once, sent once, together, the menu closing or not.
            stand.Asked.Clear();
            foreach (var plus in Descendants<Button>(_animePopup.Child).Where(x => System.Windows.Automation.AutomationProperties.GetName(x).EndsWith(" +", StringComparison.Ordinal)).ToList()) plus.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Holds(_animePopup.Child, "the menu after + and +", MyList.Progress(18, 28), "★ 10"); CloseAnimeMenu();
            await Until(() => stand.Asked.Any(x => x.StartsWith("PUT", StringComparison.Ordinal)), "a change of the menu is not sent"); await Task.Delay(900);
            if (stand.Asked.Where(x => x.StartsWith("PUT", StringComparison.Ordinal)).ToList() is not [var change] || !change.Contains("\"progress\":18", StringComparison.Ordinal) || !change.Contains("\"score\":100", StringComparison.Ordinal) || !change.Contains("\"mal\":1077", StringComparison.Ordinal))
                throw new InvalidOperationException("Anime lists: + and + were sent as " + string.Join(" ; ", stand.Asked));
            stand.Found = [anime, anime with { Id = 78, Name = "The Last Mage 2nd Season", Year = 2026, Episodes = 10 }, anime with { Id = 79, Name = "The Last Mage: Little Spells", Format = "ONA", Episodes = 12 }];
            OpenAnimeChooser(_animeAnchor!, AnimeAsked()!, linked); var chooser = _animePopup!.Child;
            await Until(() => Descendants<RadioButton>(chooser).Count() == 3, "the chooser does not find"); Descendants<RadioButton>(chooser).ElementAt(1).IsChecked = true; await DrawMenu("title-chooser");
            var link = Descendants<Button>(chooser).First(x => System.Windows.Automation.AutomationProperties.GetAutomationId(x) == "link");
            // The buttons under the list are in sight, whatever the window's height.
            if (link.TransformToAncestor(chooser).Transform(new Point(0, link.ActualHeight)).Y is var foot && foot > chooser.RenderSize.Height)
                throw new InvalidOperationException($"Anime lists: « Link it » is out of sight in the chooser ({foot:0} of {chooser.RenderSize.Height:0}).");
            link.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await DrawMenu("title-move");
            Holds(chooser, "a wrong anime", AnimeText.MoveTitle, AnimeText.Move(3)); CloseAnimeMenu();
            Width = 1000; Height = 720; UpdateLayout(); await Draw("title-series-small"); Width = 1440; Height = 900;
            await AtAnySizeAsync(async () => { await CheckSeasonLineAsync(stand, series, linked, wrong, name => Draw(name)); await CheckSeriesFrontAsync(stand, series, linked, wrong, name => Draw(name)); }); TakeAnimeLists(two);
            ForgetAnimeLists(); if (_animeLine is { IsVisible: true } || SeasonList.IsVisible) throw new InvalidOperationException("Anime lists: the line stays once the list is gone.");
            if (wrong.Count > 0) throw new InvalidOperationException("Anime lists: " + string.Join(Environment.NewLine, wrong));
            return $"31-anime: {drawn} views of Réglages, « My list » and a title's page";
        }
        catch (Exception ex) when (wrong.Count > 0 && ex is not InvalidOperationException { Message: ['A', 'n', 'i', 'm', 'e', ..] })
        {
            throw new InvalidOperationException("Anime lists: " + string.Join(Environment.NewLine, wrong), ex);
        }
        finally
        {
            _connectionLifetime.Dispose(); _connectionLifetime = lifetime;
            CloseAnimeMenu(); _client = client; ForgetAnimeLists(); (_client, _demo) = (was, demo);
            SettingsOverlay.Visibility = DiscoverOverlay.Visibility = DetailOverlay.Visibility = Visibility.Collapsed; _detail = null; Width = 1440; Height = 900;
        }
    }
}
