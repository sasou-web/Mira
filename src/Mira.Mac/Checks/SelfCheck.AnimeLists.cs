using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Core.Discover;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// « Anime lists » in every state of the mock-ups, from fictional titles, as Windows' public gallery (31-anime…):
    /// Réglages, « My list » in Discover, the line of a title's page, its menu and the chooser. A change is sent once and
    /// together; « My list » leaves with the last list. The window is left on Home, no list connected.
    /// </summary>
    private static async Task AnimeListsAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        var now = DateTimeOffset.Now; var id = 0; var before = mock.Lists;
        AnimeCard Card(string name, AnimeStatus? status = null, int progress = 0, int? episodes = 12, int score = 0, string? item = null) =>
            new(new AnimeTitle(AnimeSites.AniList, ++id, name, null, episodes == 1 ? "MOVIE" : "TV", 2020 + id % 6, episodes, null, 7 + id % 20 / 10d, 24, true, 1000 + id),
                status is { } s ? new AnimeEntry(s, progress, score, Updated: now.AddDays(-1)) : null, item, item is null ? null : item == "series-1" ? "series-1-e2" : item, item is not null && episodes != 1 ? 1 : null);
        var page = new AnimePage(AnimeSites.AniList, "alex_watches", AnimeRules.Ten,
            [Card("The Last Mage", AnimeStatus.Watching, 17, 28, 90, "series-1"), Card("Blue Orchestra", AnimeStatus.Watching, 9, 26, item: "series-2"), Card("Moon Garden", AnimeStatus.Planning, episodes: 1, item: "movie-2")],
            [Card("Harbour Lights", AnimeStatus.Planning, episodes: 1), Card("Iron Valley", AnimeStatus.Planning, episodes: 24), Card("Paper Moon", AnimeStatus.Planning, episodes: 13)],
            [Card("Blue Orchestra 2nd Season", episodes: 26), Card("Glass City: Final Season", episodes: 10)],
            [Card("Glass City", AnimeStatus.Completed, 12, 12, 80, "series-3"), Card("Night Drive", AnimeStatus.Completed, 12)], 4, 23, 112, now.AddMinutes(-2));
        AnimeSiteState Site(string site, string name) => new(site, true, true, name, AnimeRules.Ten, Watching: 4, Planning: 23, Completed: 112, Synced: now.AddMinutes(-2));
        AnimeSiteState offMal = new(AnimeSites.Mal, true, false), anilist = Site(AnimeSites.AniList, "alex_watches"), mal = Site(AnimeSites.Mal, "alexwatches");
        AnimeSent Sent(string name, string kind, int from, int to, int days, params string[] sites) => new("s" + ++id, now.AddDays(-days), kind, name, from, to, sites, AnimeStatus.Planning);
        AnimeSent[] sent = [Sent("The Last Mage", "tick", 17, 17, 0, AnimeSites.AniList, AnimeSites.Mal), Sent("Blue Orchestra", "tick", 8, 9, 1, AnimeSites.AniList, AnimeSites.Mal), Sent("Moon Garden", "add", 0, 0, 3, AnimeSites.AniList)];
        AnimeListsState one = new([anilist, offMal], new(), sent, []), two = new([anilist, mal], new(), sent, [new("k", "i", "Tidal Hearts", 2, 1)]);

        async Task Take(AnimeListsState state) { mock.Lists = state; await window.ReadAnimeListsAsync(); await Task.Delay(250); window.UpdateLayout(); }
        static string Words(Visual? root) => root is null ? "" : string.Join(" | ", root.GetSelfAndVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible)
            .Select(x => x.Text ?? string.Concat(x.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(y => y.Text) ?? [])));
        void Holds(string name, Visual? root, params string[] texts) { var words = Words(root); var missing = texts.Where(x => !words.Contains(x, StringComparison.Ordinal)).ToList(); check(missing.Count == 0, "listes d’anime : " + name, missing.Count == 0 ? "" : "« " + string.Join(" », « ", missing) + " » n’est pas dans : " + words); }
        async Task Menu(string name)
        {
            await Task.Delay(500);
            if (AnimeMenu.ContentForCheck is not { } content || TopLevel.GetTopLevel(content) is not { } root || root.Bounds.Width < 1) { check(false, "listes d’anime : le menu s’ouvre (" + name + ")", ""); return; }
            var unnamed = root == window ? [] : Unnamed(root);
            check(unnamed.Count == 0, $"VoiceOver : tout est nommé ({name})", string.Join(", ", unnamed.Take(8)));
            var scaling = root.RenderScaling;
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)(root.Bounds.Width * scaling), (int)(root.Bounds.Height * scaling)), new Vector(96 * scaling, 96 * scaling));
            bitmap.Render(root); bitmap.Save(Path.Combine(output, name + ".png"));
        }
        static Button? Named(Visual? root, string automationId) => root?.GetSelfAndVisualDescendants().OfType<Button>().FirstOrDefault(x => AutomationProperties.GetAutomationId(x) == automationId);
        static void Tap(Button? button) => button?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        List<string> Changes() { lock (mock.ListChanges) return [.. mock.ListChanges]; }

        // Réglages.
        window.Go("settings");
        if (window.Current is SettingsPage settings)
        {
            await Take(before); settings.Show("anime"); await Task.Delay(400); capture(window, output, "31-anime-settings-none");
            Holds("Réglages, aucune liste", settings, "AniList", "MyAnimeList", AnimeText.OfferTitle, AnimeText.OfferAbout, AnimeText.ConnectTo(AnimeSites.AniList), AnimeText.Learns);
            await Take(one);
            // « Sent lately » unfolds in place, and stays so as the page is drawn again.
            foreach (var fold in settings.GetVisualDescendants().OfType<SettingFold>().Where(x => x.IsEffectivelyVisible)) fold.IsExpanded = true;
            await Take(one); capture(window, output, "31-anime-settings-one");
            Holds("Réglages, une liste", settings, "alex_watches", AnimeText.ConnectToo, SettingTexts.Of("anime-tick").Name, SettingTexts.Of("anime-private").Name, SettingTexts.Of("anime-sent").Name);
            await Take(two with { Differ = 14 }); capture(window, output, "31-anime-settings-two");
            Holds("Réglages, deux listes", settings, "alexwatches", SettingTexts.Of("anime-follows").Name, AnimeText.SecondText(14), AnimeText.UnsureTitle);
            await Take(new AnimeListsState([anilist with { Problem = AnimeProblem.SignIn, Ends = now.AddDays(-1), Waiting = 3 }, mal with { Problem = AnimeProblem.Refused, Waiting = 2 }], new(), [], []) { Admin = true });
            capture(window, output, "31-anime-settings-asks");
            Holds("Réglages, les deux redemandent", settings, AnimeText.SignInAgain, SettingTexts.Of("anime-client").Name);
            // Nothing connected, MyAnimeList waiting for a Client ID: its line, found first, has nothing to press, and « Connect AniList » was not looked for (Dell, 2026-12-22).
            var asking = mock.Lists!;
            await Take(new AnimeListsState([new(AnimeSites.AniList, true, false), new(AnimeSites.Mal, false, false)], new(), [], []) { Admin = true });
            settings.SearchFor("client id"); await Task.Delay(300); settings.OpenFoundForCheck(); await Task.Delay(600);
            var reached = TopLevel.GetTopLevel(settings)?.FocusManager?.GetFocusedElement() as Visual;
            check(reached?.FindAncestorOfType<SettingFold>()?.Title == SettingTexts.Of("anime-client").Name, "listes d’anime : sans liste, Entrée dans la recherche va au Client ID", $"{reached?.GetType().Name} {(reached is Control to ? AutomationProperties.GetName(to) : "")}");
            await Take(asking);
            // Entrée in the search: on the line found, though the page is drawn again as it opens, and once more by Jellyfin's answer before the keyboard gets there. Then Tab, from the Client ID to its button (Dell, 2026-12-22).
            settings.SearchFor("client id"); settings.OpenFoundForCheck(); settings.ShowAnimeForCheck(); await Task.Delay(600);
            var client = settings.GetVisualDescendants().OfType<SettingFold>().FirstOrDefault(x => x.IsEffectivelyVisible && x.Title == SettingTexts.Of("anime-client").Name);
            var focused = TopLevel.GetTopLevel(settings)?.FocusManager?.GetFocusedElement() as Visual;
            check(client is not null && focused is not null && client.IsVisualAncestorOf(focused), "listes d’anime : Entrée dans la recherche va au Client ID", $"{focused?.GetType().Name} {(focused is Control on ? AutomationProperties.GetName(on) : "")}");
            if (client is not null)
            {
                client.IsExpanded = true; await Task.Delay(300);
                var box = client.GetVisualDescendants().OfType<TextBox>().First(); box.Text = "0123456789abcdef"; await Task.Delay(50);
                check(Avalonia.Input.KeyboardNavigationHandler.GetNext(box, Avalonia.Input.NavigationDirection.Next) is Button { } next && AutomationProperties.GetAutomationId(next) == "client-save", "listes d’anime : Tab va du Client ID à Enregistrer", "");
                capture(window, output, "31-anime-settings-client");
            }
        }

        // Discover → « My list ».
        await Take(two); mock.ListPage = page; mock.SlowList = TimeSpan.FromSeconds(2);
        window.Go("discover");
        if (window.Current is Views.DiscoverPage discover)
        {
            await Until(() => discover.BlocksShown.Count > 0, 10);
            discover.ListForCheck(); await Task.Delay(500); capture(window, output, "31-anime-mylist-loading"); mock.SlowList = default;
            check(await Until(() => discover.ListRowsShown.Count == 4, 10), "listes d’anime : « My list » dans Découvrir, ses quatre rangées", string.Join(" | ", discover.ListRowsShown));
            await Task.Delay(900); capture(window, output, "31-anime-mylist");
            Holds("« My list »", discover, MyList.ReadyTitle, MyList.ToGetTitle, MyList.NextTitle, MyList.FinishedTitle, AnimeText.PlayNext(page.Ready[0]), AnimeText.AddToPlanning, "alex_watches");
            var finished = discover.GetVisualDescendants().OfType<Button>().LastOrDefault(x => x.IsEffectivelyVisible && AutomationProperties.GetName(x)?.StartsWith("Glass City,", StringComparison.Ordinal) == true);
            finished?.BringIntoView(); await Task.Delay(500); capture(window, output, "31-anime-mylist-more");
            Tap(finished); await Menu("31-anime-mylist-menu"); AnimeMenu.Close();
            // The other tabs and back: what is known is drawn again.
            discover.KindForCheck(DiscoverKind.All); var all = !discover.ListShown && discover.BlocksShown.Count > 0;
            discover.ListForCheck(); check(all && discover.ListRowsShown.Count == 4, "listes d’anime : d’un onglet à l’autre", string.Join(" | ", discover.ListRowsShown));
            mock.ListPage = page with { Problem = AnimeProblem.Down, Synced = now.AddHours(-3) }; window.ForgetAnimePage();
            check(await Until(() => Words(discover).Contains(AnimeText.Again, StringComparison.Ordinal), 10), "listes d’anime : le site ne répond pas, la dernière liste reste", ""); await Task.Delay(300); capture(window, output, "31-anime-mylist-down");
            mock.ListPage = page with { Ready = [], ToGet = [], Next = [], Finished = [], Watching = 0, Planning = 0, Completed = 0 }; window.ForgetAnimePage();
            check(await Until(() => Words(discover).Contains(AnimeText.EmptyTitle, StringComparison.Ordinal), 10), "listes d’anime : une liste vide le dit", ""); check(Words(discover).Split(AnimeText.EmptyTitle).Length == 2, "listes d’anime : la page n’est dessinée qu’une fois", Words(discover)); await Task.Delay(300); capture(window, output, "31-anime-mylist-empty");
            mock.ListDown = true; window.ForgetAnimePage();
            check(await Until(() => Words(discover).Contains(Lang.L("Ta liste n’a pas pu être lue", "Your list couldn’t be read"), StringComparison.Ordinal), 10), "listes d’anime : une liste illisible le dit", ""); await Task.Delay(300); capture(window, output, "31-anime-mylist-error");
            mock.ListDown = false; mock.ListPage = page;
            // Gone to another page and back: read again, not left as it failed until Mira is restarted.
            window.Go("home"); await Until(() => window.Current is Views.HomePage, 5); await Task.Delay(300);
            window.Go("discover");
            check(await Until(() => ReferenceEquals(window.Current, discover) && discover.ListRowsShown.Count == 4, 10), "listes d’anime : relue en revenant sur la page après un échec", Words(discover));
            await Take(two with { Choices = new(Discover: false) });
            check(!discover.ListShown && discover.BlocksShown.Count > 0 && !Words(discover).Contains(MyList.Tab, StringComparison.Ordinal), "listes d’anime : l’interrupteur coupé, « My list » part de Découvrir", "");
        }

        // A title's page: a film's right column, a series' wide and narrow page, the menu, the chooser.
        var anime = new AnimeTitle(AnimeSites.AniList, 77, "The Last Mage", null, "TV", 2023, 28, null, 8.8, 24, true, 1077);
        AnimeOnTitle linked = new(AnimeOnTitle.Linked, "k", 1, [new(AnimeSites.AniList, anime, new(AnimeStatus.Watching, 17, 90), AnimeRules.Ten), new(AnimeSites.Mal, anime with { Site = AnimeSites.Mal, Id = 1077, Other = 77 }, new(AnimeStatus.Watching, 12, 0), AnimeRules.Ten)], AnimeSites.AniList) { Ticked = 3 };
        await Take(two);
        async Task<DetailPage?> Title(string item, AnimeOnTitle on, string name)
        {
            mock.ListTitles[item] = on; window.Go("home"); window.Open(await window.Session!.ItemAsync(item));
            var there = await Until(() => window.Current is DetailPage { AnimeLineShown: not null }, 10);
            check(there, "listes d’anime : la ligne d’une fiche (" + name + ")", (window.Current as DetailPage)?.AnimeLineShown ?? "absente");
            await Task.Delay(1200); capture(window, output, name);
            return window.Current as DetailPage;
        }
        await Title("movie-2", linked with { Season = null, Sites = [linked.Sites![0] with { Title = anime with { Episodes = 1, Format = "MOVIE" }, Entry = null }] }, "31-anime-title-film-add");
        await Title("series-3", linked with { State = AnimeOnTitle.Unsure, Sites = null }, "31-anime-title-unsure");
        if (await Title("series-1", linked, "31-anime-title-series") is { } detail)
        {
            detail.OpenAnimeForCheck(); await Menu("31-anime-title-menu");
            var menu = AnimeMenu.ContentForCheck;
            Holds("le menu d’une fiche", menu, AnimeText.Status, "17", "★ 9", AnimeText.NotThisOne, AnimeText.Both(linked));
            // Two presses in a row: shown at once, sent once, together.
            lock (mock.ListChanges) mock.ListChanges.Clear();
            Tap(Named(menu, "episodes-up")); Tap(Named(menu, "score-up")); window.UpdateLayout();
            // Couch mode: ↓ goes below the steppers, never one episode less.
            if (Named(menu, "episodes-up") is { } plus)
            {
                window.Settings.CouchMode = true; plus.Focus();
                plus.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Down });
                window.Settings.CouchMode = false;
            }
            var below = TopLevel.GetTopLevel(menu)?.FocusManager?.GetFocusedElement() is Control under ? AutomationProperties.GetAutomationId(under) : null;
            check(below is "wrong" or "site", "listes d’anime : canapé, ↓ sous les épisodes va aux boutons du bas", below ?? "rien");
            Holds("+ et + se voient aussitôt", menu, MyList.Progress(18, 28), "★ 10");
            AnimeMenu.Close(); await Until(() => Changes().Count > 0, 5); await Task.Delay(900);
            var changes = Changes();
            check(changes is [var change] && change.StartsWith("PUT entry", StringComparison.Ordinal) && change.Contains("\"progress\":18", StringComparison.Ordinal) && change.Contains("\"score\":100", StringComparison.Ordinal), "listes d’anime : + et + envoyés une fois, ensemble", string.Join(" ; ", changes));
            mock.ListFound = [anime, anime with { Id = 78, Name = "The Last Mage 2nd Season", Year = 2026, Episodes = 10 }, anime with { Id = 79, Name = "The Last Mage: Little Spells", Format = "ONA", Episodes = 12 }];
            detail.OpenAnimeForCheck(); await Task.Delay(300); Tap(Named(AnimeMenu.ContentForCheck, "wrong"));
            RadioButton[] Found() => [.. AnimeMenu.ContentForCheck?.GetVisualDescendants().OfType<RadioButton>() ?? []];
            check(await Until(() => Found().Length == 3, 5), "listes d’anime : « Ce n’est pas le bon ? » cherche", $"{Found().Length}");
            if (Found() is [_, var second, ..]) second.IsChecked = true;
            await Menu("31-anime-title-chooser");
            // The buttons under the list are in sight, however little room the menu has: a low window, its button in the middle.
            var tall = window.Height; window.Height = window.MinHeight + 1; await Task.Delay(300);
            if (detail.AnimeAnchorForCheck is { } line && line.FindAncestorOfType<ScrollViewer>() is { } scroller && line.TranslatePoint(default, window) is { } at) scroller.Offset = new(0, scroller.Offset.Y + at.Y - window.MinHeight / 2);
            window.Height = window.MinHeight; await Task.Delay(700); await Menu("31-anime-title-chooser-low");
            check(AnimeMenu.ContentForCheck is { } body && Named(body, "link") is { } link && link.TranslatePoint(new Point(0, link.Bounds.Height), body) is { } foot && foot.Y <= body.Bounds.Height, "listes d’anime : « Relier » sous la liste, sans défiler",
                AnimeMenu.ContentForCheck is { } shown ? $"{Named(shown, "link")?.TranslatePoint(default, shown)} in {shown.Bounds.Size}, window {window.Bounds.Height}, most {shown.MaxHeight}" : "closed");
            window.Height = tall; await Task.Delay(300);
            Tap(Named(AnimeMenu.ContentForCheck, "link")); await Menu("31-anime-title-move");
            Holds("un autre anime choisi", AnimeMenu.ContentForCheck, AnimeText.MoveTitle, AnimeText.Move(3)); AnimeMenu.Close();
            var (wide, high) = (window.Width, window.Height);
            window.Width = 1500; await Task.Delay(700); capture(window, output, "31-anime-title-series-wide");
            window.Width = 1024; window.Height = 700; await Task.Delay(700); capture(window, output, "31-anime-title-series-small");
            window.Width = wide; window.Height = high;
        }
        await Take(before);
        check((window.Current as DetailPage)?.AnimeLineShown is null, "listes d’anime : sans liste, plus de ligne", "");
        mock.ListTitles.Clear(); mock.ListPage = null; window.Go("home");
        await Until(() => window.Current is HomePage, 5);
    }
}
