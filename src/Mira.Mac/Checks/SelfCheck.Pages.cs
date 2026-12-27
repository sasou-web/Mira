using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Core.Family;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The pages kept in step with what was just done (bug hunt of 2026-12-24, lot B): a collection changed shows at once in
    /// the library, a film asked twice plays once, an episode's tile keeps the keyboard when the grid is drawn again, Home's
    /// rows survive libraries not read, the friends' lines and a home link follow Jellyfin, the sign-in form scrolls.
    /// Called on Home; the window is left there.
    /// </summary>
    private static async Task PagesAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        await CollectionsShownAsync(window, mock, check);
        await PlayedOnceAsync(window, mock, check);
        await TileKeyboardAsync(window, mock, check);
        await SettingsKeptAsync(window, mock, check);
        await FileFiltersAsync(window, check);
        await NarrowHeadsAsync(window, output, check, capture);
        await MarksHeldAsync(window, check);
        // « On this Mac »: a series' episodes under the same poster, each with its number and its name.
        var copy = Cards.Poster(new MediaItem { Id = "copy", Type = "Episode", SeriesName = "Dark", Name = "Part three", ParentIndexNumber = 2, IndexNumber = 3 }, null, _ => { });
        var said = AutomationProperties.GetName(copy) ?? "";
        check(said.Contains("Part three") && copy.GetLogicalDescendants().OfType<TextBlock>().Any(x => x.Text?.EndsWith("3 · Part three") == true), "cartes : un épisode montre son numéro et son nom", said);
        await LoginReachedAsync(window, mock, output, check, capture);
    }

    /// <summary>
    /// In French, « ? », « : » or « » » never start a line alone, nor does « « » end one: every line of Settings in the
    /// smallest window, and any text of <see cref="Lang.L"/>. Nothing to see in English.
    /// </summary>
    private static async Task MarksHeldAsync(MainWindow window, Action<bool, string, string> check)
    {
        var size = (window.Width, window.Height); var alone = new List<string>(); var read = 0;
        window.Width = 960; window.Height = 600; window.OpenSheet(); await Until(() => window.Current is SettingsPage, 5);
        if (window.Current is SettingsPage page)
            foreach (var tab in SettingsList.Pages.Select(x => x.Tag))
            {
                page.Show(tab); await Task.Delay(300);
                foreach (var text in page.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible && x.TextLayout.TextLines.Count > 1))
                {
                    var whole = text.Inlines is { Count: > 0 } runs ? runs.Text ?? "" : text.Text ?? ""; read++;
                    foreach (var line in text.TextLayout.TextLines)
                    {
                        var said = whole.Substring(Math.Min(whole.Length, line.FirstTextSourceIndex), Math.Clamp(whole.Length - line.FirstTextSourceIndex, 0, line.Length)).Trim(' ');
                        if (said.Length > 0 && (said[0] is '?' or '!' or ':' or ';' or '»' or '%' || said[^1] == '«')) alone.Add($"{tab} : « {said[..Math.Min(40, said.Length)]} »");
                    }
                }
            }
        window.Back(); await Until(() => window.Current is not SettingsPage, 5); (window.Width, window.Height) = size; await Task.Delay(300);
        var held = Lang.L("« Oui ? »", "");
        check(read > 0 && alone.Count == 0 && !held.Contains(' '), "textes : en français, une ponctuation ne passe jamais seule à la ligne", $"{read} textes lus ; {string.Join(" ; ", alone)} ; « {held} »");
    }

    /// <summary>Jellyfin before 12 (the stand-in is a 10.10) does not see the files of a series' episodes: « Picture » and « Subtitles » filter the films' page alone.</summary>
    private static async Task FileFiltersAsync(MainWindow window, Action<bool, string, string> check)
    {
        async Task<string> OfferedAsync(string page)
        {
            window.Go(page); await Until(() => window.Current is BrowsePage { Items.Count: > 0 }, 10); await Task.Delay(600);
            return string.Join(", ", new[] { Lang.L("Image", "Picture"), Lang.L("Note", "Rating"), Lang.L("Langue audio", "Audio language"), Lang.L("Sous-titres", "Subtitles") }
                .Where(name => window.Current!.GetLogicalDescendants().OfType<ComboBox>().FirstOrDefault(x => AutomationProperties.GetName(x) == name)?.Parent is Control { IsVisible: true }));
        }
        var films = await OfferedAsync("Movie"); var series = await OfferedAsync("Series");
        check(films == string.Join(", ", Lang.L("Image", "Picture"), Lang.L("Note", "Rating"), Lang.L("Sous-titres", "Subtitles")) && series == Lang.L("Note", "Rating"),
            "filtres : avant Jellyfin 12, l’image et les sous-titres se filtrent sur les films, pas sur les séries", $"Films : {films} ; Séries : {series}");
        window.Go("home"); await Until(() => window.Current is HomePage, 5);
    }

    /// <summary>
    /// The head of a page in the smallest window: the filters chosen on Films, each whole with the ✕ that removes it, beside
    /// or under its buttons, and what Discover is picked from, never cut short (tour of the pages, 2026-12-27).
    /// </summary>
    private static async Task NarrowHeadsAsync(MainWindow window, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        var size = (window.Width, window.Height);
        window.Go("Movie"); await Until(() => window.Current is BrowsePage { Items.Count: > 0 }, 10); await Task.Delay(600);
        var page = (BrowsePage)window.Current!;
        ComboBox Box(string name) => page.GetLogicalDescendants().OfType<ComboBox>().First(x => AutomationProperties.GetName(x) == name);
        List<Button> Named(params string[] names) => [.. page.GetVisualDescendants().OfType<Button>().Where(x => x.IsEffectivelyVisible && names.Contains(AutomationProperties.GetName(x)))];
        List<Button> Chips() => [.. page.GetVisualDescendants().OfType<Button>().Where(x => x.IsEffectivelyVisible && AutomationProperties.GetName(x) is { } name
            && (name.StartsWith("Retirer le filtre ", StringComparison.Ordinal) || name.StartsWith("Remove the ", StringComparison.Ordinal)))];
        List<Button> Beside() => Named(RandomTitle.Label, Lang.L("Favoris", "Favorites"), Lang.L("Actualiser la bibliothèque", "Refresh the library"));
        Rect Place(Control control) => new(control.TranslatePoint(default, window) ?? default, control.Bounds.Size);
        bool Words() => Beside().All(x => x.GetVisualDescendants().OfType<TextBlock>().Any(y => y.IsEffectivelyVisible));
        // The end of a chip is where its ✕ is, or its last letter: both must be what the pointer finds there.
        string Wrong() => string.Join(" ; ", Chips().Select(chip => (Chip: chip, At: Place(chip)))
            .Where(x => Beside().Any(y => Place(y).Intersects(x.At)) || x.At.Right > window.Bounds.Width || new[] { x.At.X + 10, x.At.Right - 10 }.Any(at => (window.InputHitTest(new Point(at, x.At.Center.Y)) as Visual)?.FindAncestorOfType<Button>(includeSelf: true) != x.Chip))
            .Select(x => $"{AutomationProperties.GetName(x.Chip)} {x.At}"));
        try
        {
            window.Width = 1440; window.Height = 900; await Task.Delay(400);
            Box(Lang.L("Progression", "Progress")).SelectedIndex = 1; await Task.Delay(500);
            check(Chips().Count == 1 && Wrong().Length == 0 && Beside().Count == 3 && Words(), "films : dans une grande fenêtre, un filtre choisi à côté des boutons, avec leurs mots", $"{Chips().Count} filtre(s), {Beside().Count} boutons, mots {Words()} {Wrong()}");
            window.Width = 960; window.Height = 600; await Task.Delay(500);
            // Settled for good: a bar that asks to be laid out again each time it is would never be.
            var settled = Chips().FirstOrDefault()?.FindAncestorOfType<CatalogBar>()?.IsMeasureValid == true;
            check(Chips().Count == 1 && Wrong().Length == 0 && settled, "films : dans une petite fenêtre, un filtre choisi reste entier", $"{Wrong()} posée {settled}");
            Box(Lang.L("Note", "Rating")).SelectedIndex = 1; Box(Lang.L("Sous-titres", "Subtitles")).SelectedIndex = 1; await Task.Delay(700);
            capture(window, output, "31-pages-narrow-filters");
            check(Chips().Count == 3 && Wrong().Length == 0 && Beside().Count == 3, "films : dans une petite fenêtre, trois filtres choisis restent entiers", $"{Chips().Count} filtre(s), {Beside().Count} boutons ; {Wrong()}");
            foreach (var name in new[] { Lang.L("Progression", "Progress"), Lang.L("Note", "Rating"), Lang.L("Sous-titres", "Subtitles") }) Box(name).SelectedIndex = 0;
            window.Go("discover"); await Until(() => window.Current is DiscoverPage { BlocksShown.Count: > 0 }, 15); await Task.Delay(500);
            var week = Mira.Core.Discover.Magazine.WeekOf(DateOnly.FromDateTime(DateTime.Now)); var cut = new List<string>();
            foreach (var width in new[] { 1180, 960 })
            {
                window.Width = width; await Task.Delay(400); capture(window, output, $"31-pages-discover-{width}");
                var line = window.Current!.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(x => x.IsEffectivelyVisible && x.Text?.StartsWith(week, StringComparison.Ordinal) == true);
                if (line is null || line.TextLayout.TextLines.Any(x => x.HasCollapsed)) cut.Add($"{width} : {line?.Text ?? "absente"}");
            }
            check(cut.Count == 0, "découvrir : la phrase sous le titre entière dans une petite fenêtre", string.Join(" ; ", cut));
            // What is said of the week's number one, whole in the smallest window; the pick's four buttons side by side in a wide one.
            var side = window.Current!.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(x => x.IsEffectivelyVisible && x.Text == Mira.Core.Discover.Magazine.TrendingSide);
            check(side is not null && !side.TextLayout.TextLines.Any(x => x.HasCollapsed), "découvrir : ce qui est dit sous un titre se lit en entier dans une petite fenêtre", side is null ? "absent" : $"{side.Bounds.Width:0} px, {side.TextLayout.TextLines.Count} ligne(s)");
            window.Width = 1440; window.Height = 900; await Task.Delay(500); capture(window, output, "31-pages-discover-1440");
            var more = window.Current!.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.IsEffectivelyVisible && x.GetVisualDescendants().OfType<TextBlock>().Any(y => y.Text == Lang.L("Plus d’infos", "More info")));
            // All four, « Watch now » too, which a server that does not hand over what comes hides.
            var beside = more?.FindAncestorOfType<WrapPanel>()?.Children.ToList() ?? []; var hidden = beside.Where(x => !x.IsVisible).ToList();
            foreach (var button in hidden) button.IsVisible = true;
            await Task.Delay(300);
            var tops = beside.Select(x => Math.Round(x.Bounds.Y)).ToList(); foreach (var button in hidden) button.IsVisible = false;
            check(tops is { Count: 4 } && tops.Distinct().Count() == 1, "découvrir : les boutons de la une côte à côte dans une grande fenêtre", $"{tops.Count} boutons, à {string.Join(", ", tops)}");
            // The two cards beside the pick, their pictures there, no taller than it: 466 px for its 440 (Windows, 2026-12-24).
            var lead = more?.GetVisualAncestors().OfType<Grid>().FirstOrDefault(x => x.ColumnDefinitions.Count == 2);
            if (lead?.Children is [{ } pick, Grid { Children: [{ } first, .., { } last] } cards])
            {
                await Until(() => cards.GetVisualDescendants().OfType<Image>().All(x => x.Source is not null), 10); await Task.Delay(300);
                var (from, to) = (cards.Bounds.Y + first.Bounds.Y, cards.Bounds.Y + last.Bounds.Bottom);
                check(cards.GetVisualDescendants().OfType<Image>().All(x => x.Source is not null) && Math.Abs(from - pick.Bounds.Y) < 1 && Math.Abs(to - pick.Bounds.Bottom) < 1, "découvrir : la une aussi haute que les deux cartes à côté",
                    $"la une de {pick.Bounds.Y:0.#} à {pick.Bounds.Bottom:0.#}, les cartes de {from:0.#} à {to:0.#}");
            }
            else check(false, "découvrir : la une aussi haute que les deux cartes à côté", "deux cartes attendues");
        }
        finally { (window.Width, window.Height) = size; await Task.Delay(300); }
        await LongNameAsync(window, output, check, capture);
        window.Go("home"); await Until(() => window.Current is HomePage, 5);
    }

    /// <summary>
    /// A film without a logo whose name is long (48 letters): on two lines at most, whole, in every window, and what is over it
    /// on the page. At its full size it took three and four lines (the Dell's second trial on Windows, 2026-12-27).
    /// </summary>
    private static async Task LongNameAsync(MainWindow window, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        var size = (window.Width, window.Height); var wrong = new List<string>(); var seen = new List<string>();
        try
        {
            window.Open(await window.Session!.Client.ItemAsync("long-film")); await Until(() => window.Current is DetailPage { TitleShownForCheck.Opacity: 1 }, 10);
            foreach (var (width, height) in new[] { (1440, 900), (1280, 800), (1024, 768), (960, 600) })
            {
                window.Width = width; window.Height = height; await Task.Delay(700); capture(window, output, $"31-pages-long-name-{width}");
                var page = (DetailPage)window.Current!; var name = page.TitleShownForCheck; var lines = name.TextLayout.TextLines;
                var over = page.TitleKickerForCheck?.TranslatePoint(default, page)?.Y ?? 0;
                seen.Add($"{width} : {name.FontSize:0} px, {lines.Count} ligne(s), au-dessus à {over:0}");
                if (lines.Count > 2 || lines.Any(x => x.HasCollapsed) || lines.Sum(x => x.Length) < name.Text!.Length || over < 0) wrong.Add(seen[^1]);
            }
            check(wrong.Count == 0, "fiche : le long nom d’un film sans logo tient sur deux lignes, entier, dans chaque fenêtre", string.Join(" ; ", seen));
        }
        finally { (window.Width, window.Height) = size; await Task.Delay(300); }
    }

    /// <summary>A saga's card in Films, then its titles: deleted, renamed, one taken out and put back.</summary>
    private static async Task CollectionsShownAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        const string what = "collections : ";
        List<string> Films() => window.Current is BrowsePage page ? [.. page.Items.Select(x => x.Name).Order(StringComparer.Ordinal)] : [];
        string Said() => $"{window.Current?.GetType().Name} : {string.Join(", ", Films())}";
        async Task<MediaItem?> CardAsync()
        {
            window.ForgetGrouping(); window.Go("home"); await Until(() => window.Current is HomePage, 5);
            window.Go("Movie");
            await Until(() => window.Current is BrowsePage page && page.Items.Any(x => x.Type == "BoxSet"), 10);
            return (window.Current as BrowsePage)?.Items.FirstOrDefault(x => x.Type == "BoxSet");
        }

        mock.Saga = new();
        var box = await CardAsync();
        check(box is not null && Films().Count == 1, what + "une saga groupe ses films dans une carte", Said());
        if (box is null) { mock.Saga = null; return; }

        // One film taken out from the saga's page, then « Undo ».
        window.Open(box);
        await Until(() => window.Current is ShelfPage { TitlesRead: true }, 10);
        var film = await window.Session!.Client.ItemAsync("movie-3");
        var entry = window.Menu(film).Items.OfType<MenuItem>().FirstOrDefault(x => x.Header as string == Lang.L("Retirer de la collection", "Remove from collection"));
        entry?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(() => !mock.Saga.Titles.Contains("movie-3") && window.NoticeText is not null, 5); await Task.Delay(500);
        window.Go("Movie"); await Until(() => window.Current is BrowsePage { Items.Count: > 0 }, 10);
        check(await Until(() => Films().Contains("Ciel ouvert"), 4), what + "un film retiré revient dans Films", Said());
        window.PressNotice();
        await Until(() => mock.Saga.Titles.Contains("movie-3"), 5);
        check(await Until(() => Films().Count == 1, 4), what + "« Annuler » le remet dans la carte", Said());

        // Deleted from its card's menu: its films come back out.
        box = await CardAsync();
        window.AskDeleteCollection(box!); window.PressNotice();
        await Until(() => mock.Saga is null, 5);
        check(await Until(() => Films().Count == 3, 4), what + "supprimée, ses films reviennent dans Films", Said());
        mock.Saga = null; window.ForgetGrouping(); window.HideNotice();
        window.Go("home"); await Until(() => window.Current is HomePage, 5);
    }

    /// <summary>A film small in the corner, another asked by a double click while the page under it is read again: one film plays, and closing it leaves none.</summary>
    private static async Task PlayedOnceAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        const string what = "lecture demandée deux fois : ";
        async Task<bool> PlaysAsync(string id) => await Until(() => window.Player is { PlayingAt: > 0.2 } player && player.Now is not null && Told("start", id) > 0, 20);
        int Told(string kind, string id) { lock (mock.Reports) return mock.Reports.Count(x => x.Kind == kind && x.Body.GetProperty("ItemId").GetString() == id); }
        var first = await window.Session!.Client.ItemAsync("movie-1"); var second = await window.Session.Client.ItemAsync("movie-2");
        lock (mock.Reports) mock.Reports.Clear();
        await window.PlayAsync(first);
        var under = await PlaysAsync("movie-1");
        window.Player?.SetMini(true); await Task.Delay(1200);
        // Away from home: each answer takes its time, the page's own too.
        mock.SlowResume = TimeSpan.FromMilliseconds(700);
        var one = window.PlayAsync(second); await Task.Delay(80); var two = window.PlayAsync(second);
        await Task.WhenAll(one, two);
        mock.SlowResume = default;
        var plays = await PlaysAsync("movie-2"); await Task.Delay(1500);
        var started = Told("start", "movie-2");
        await window.StopPlaybackAsync(); await Task.Delay(1500);
        check(under && plays && started == 1 && Told("stop", "movie-2") == 1, what + "un seul film, rien ne joue une fois le lecteur fermé", $"premier film {under}, second {plays}, commencés {started}, finis {Told("stop", "movie-2")}");
    }

    /// <summary>The keyboard on an episode's tile: there after the grid is drawn again (watched elsewhere), and back from the player in couch mode.</summary>
    private static async Task TileKeyboardAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        const string what = "vignettes des épisodes : ";
        Control? Focused() => window.FocusManager?.GetFocusedElement() as Control;
        string On() => Focused() is { } control ? AutomationProperties.GetName(control) ?? control.GetType().Name : "rien";
        Button? Tile(int number) => window.Current?.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => AutomationProperties.GetName(x)?.StartsWith($"{Lang.L("Épisode", "Episode")} {number}, ", StringComparison.Ordinal) == true);
        bool OnTile(int number) => On().StartsWith($"{Lang.L("Épisode", "Episode")} {number}, ", StringComparison.Ordinal);
        var size = (window.Width, window.Height);
        try
        {
            window.Open(await window.Session!.Client.ItemAsync("series-2"));
            await Until(() => Tile(9) is not null, 10); await Task.Delay(500);
            Tile(9)!.Focus(NavigationMethod.Directional); await Task.Delay(300);
            var scroll = Tile(9)!.FindAncestorOfType<ScrollViewer>()!; var at = scroll.Offset.Y;
            mock.Places["series-2-e4"] = (0, true, DateTimeOffset.UtcNow);
            var old = Tile(9);
            await window.RefreshPagesAsync(); await Until(() => Tile(9) is { } fresh && fresh != old, 5); await Task.Delay(400);
            check(Tile(9) != old && OnTile(9) && Focused()!.Classes.Contains(":focus-visible"), what + "un épisode vu ailleurs, le clavier reste sur la sienne", On());
            check(Math.Abs(scroll.Offset.Y - at) < 2, what + "la page ne bouge pas", $"{at:0} → {scroll.Offset.Y:0}");

            // Focused by a click or by the page (no ring): given back without one.
            Tile(5)!.Focus(); mock.Places["series-2-e4"] = (0, false, DateTimeOffset.UtcNow); old = Tile(9);
            await window.RefreshPagesAsync(); await Until(() => Tile(9) is { } fresh && fresh != old, 5); await Task.Delay(400);
            check(OnTile(5) && !Focused()!.Classes.Contains(":focus-visible"), what + "sans contour s’il n’en avait pas", On());

            // A small screen (GitHub's Macs), where couch mode does not enlarge: the ring on a tile below the window's bottom made
            // the pages taller, the tile lower, and so on until Mira closed.
            window.Width = 1024; window.Height = 768; await Task.Delay(500);
            window.SetCouchMode(true); await Task.Delay(1200);
            var below = 0d;
            foreach (var number in new[] { 1, 9, 10, 14 }) { below = Math.Max(below, Tile(number)!.TranslatePoint(default, window)!.Value.Y); Tile(number)!.Focus(NavigationMethod.Directional); await Task.Delay(300); }
            check(OnTile(14) && Math.Abs(window.Current!.Bounds.Height - window.ClientSize.Height / window.CouchZoom) < 1, "mode canapé : petit écran, l’anneau sur un épisode sous le bas de la fenêtre laisse la page à sa taille",
                $"épisode à {below:0}, page de {window.Current!.Bounds.Height:0}, fenêtre de {window.ClientSize.Height:0} (zoom {window.CouchZoom:0.00})");

            // Couch mode: an episode watched from its tile, then the player closed; the next arrow starts from that tile.
            Tile(10)!.Focus(NavigationMethod.Directional); await Task.Delay(300);
            Press(window, Avalonia.Input.Key.Enter);
            await Until(() => window.Player is { PlayingAt: > 0.2 }, 20);
            mock.Places["series-2-e10"] = (2 * TimeSpan.TicksPerSecond, false, DateTimeOffset.UtcNow);
            await window.StopPlaybackAsync(); await Task.Delay(1500);
            var back = OnTile(10); var where = On();
            Press(window, Avalonia.Input.Key.Right); await Task.Delay(400);
            check(back && OnTile(11), "mode canapé : le lecteur fermé, le clavier revient sur l’épisode regardé, → va au suivant", $"au retour : {where}, puis → : {On()}");
        }
        finally
        {
            window.SetCouchMode(false); mock.Places.Clear(); await Task.Delay(800);
            await Until(() => window.WindowState != WindowState.FullScreen, 3); (window.Width, window.Height) = size;
            window.Go("home"); await Until(() => window.Current is HomePage, 5);
        }
    }

    /// <summary>Settings: Home's rows while Jellyfin gives no library, the friends' lines through a cut, a home link once it was used.</summary>
    private static async Task SettingsKeptAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        var (rows, home) = (window.Settings.HomeRows, mock.HomeOn);
        try
        {
            const string films = HomeLayout.LibraryPrefix + "view-movies", series = HomeLayout.LibraryPrefix + "view-series";
            window.Settings.HomeRows = $"{HomeLayout.Continue},{films},{series},{HomeLayout.Latest},{HomeLayout.Favorites},{HomeLayout.Collections}";
            mock.ViewsDown = true; mock.HomeOn = true;
            window.Go("settings"); await Until(() => window.Current is SettingsPage, 5);
            var page = (SettingsPage)window.Current!;
            page.Show("library"); await Task.Delay(300);
            foreach (var fold in page.GetLogicalDescendants().OfType<SettingFold>().Where(x => x.Title == Lang.L("Rangées de l’accueil", "Home rows")).ToList()) fold.IsExpanded = true;
            await Task.Delay(500);
            var name = HomeLayout.Rows(window.Settings.HomeRows, []).First(x => x.Key == HomeLayout.Favorites).Title;
            var favorites = page.GetLogicalDescendants().OfType<ToggleSwitch>().FirstOrDefault(x => AutomationProperties.GetName(x) == Lang.L($"Afficher « {name} »", $"Show “{name}”"));
            if (favorites is not null) favorites.IsChecked = false;
            var kept = window.Settings.HomeRows.Split(',');
            check(favorites is not null && kept.Contains("-" + HomeLayout.Favorites) && kept.Contains(films) && kept.Contains(series), "réglages : une rangée de l’accueil coupée, celles des bibliothèques pas encore lues restent", $"rangée trouvée {favorites is not null} : {window.Settings.HomeRows}");
            mock.ViewsDown = false;

            // The friends' lines: one answer that does not come changes nothing, and the reading goes on.
            mock.FriendKnocking = true;
            page.Show("sharing");
            var knocks = await Until(() => page.Friend.Lines.IsVisible && page.Friend.LinesText.Any(x => x.Contains(FriendText.LetIn)), 10);
            mock.FriendsDown = true; await page.Friend.ShowLinesAsync();
            check(knocks && page.Friend.Lines.IsVisible && page.Friend.LinesText.Any(x => x.Contains(FriendText.LetIn)) && page.Friend.LinesWatching, "réglages : une réponse de Jellyfin manquée, les amis restent affichés",
                $"avant {knocks}, visibles {page.Friend.Lines.IsVisible}, relues {page.Friend.LinesWatching} : {string.Join(" / ", page.Friend.LinesText)}");
            mock.FriendsDown = false; mock.FriendKnocking = false;
            check(await Until(() => page.Friend.LinesText.Any(x => x.Contains(FriendText.RemoveDevice)) && !page.Friend.LinesText.Any(x => x.Contains(FriendText.LetIn)), 9), "réglages : les amis se relisent seuls ensuite", string.Join(" / ", page.Friend.LinesText));

            // A home link waits for its device: shown again until one came in, then another is made.
            int Made() { lock (mock.HomeAdmin) return mock.HomeAdmin.Count(x => x == "POST Mira/home/link"); }
            page.Show("family"); await Until(() => page.Family.Section.IsVisible && page.Family.Said.Contains("Alex"), 10);
            async Task OpenLinkAsync() { page.Family.SendLinkForCheck(); await Task.Delay(700); await Until(() => page.Family.LinkShown, 5); Press(window, Avalonia.Input.Key.Escape); await Task.Delay(400); }
            var before = Made(); await OpenLinkAsync(); await OpenLinkAsync();
            check(Made() == before + 1, "réglages : le lien du foyer pas encore utilisé est montré à nouveau", $"{Made() - before} liens faits");
            mock.HomeJoined = true; await OpenLinkAsync();
            check(Made() == before + 2, "réglages : un appareil est entré, un nouveau lien du foyer est fait", $"{Made() - before} liens faits");
        }
        finally
        {
            mock.ViewsDown = mock.FriendsDown = mock.HomeJoined = false; mock.FriendKnocking = true; mock.HomeOn = home; window.Settings.HomeRows = rows;
            window.Go("home"); await Until(() => window.Current is HomePage, 5);
        }
    }

    /// <summary>The sign-in form in the smallest window, with all it can say: « Sign in » can be scrolled to.</summary>
    private static async Task LoginReachedAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        var (session, high) = (window.Session!.Connection, window.Height);
        window.Height = window.MinHeight;
        window.ShowLogin(string.Join('\n', Enumerable.Repeat(Lang.L("Mira n’a trouvé aucun Jellyfin sur ce réseau.", "Mira found no Jellyfin on this network."), 16)));
        await Until(() => window.Login is not null, 5); await Task.Delay(1200);
        var login = window.Login!;
        var connect = login.GetVisualDescendants().OfType<Button>().First(x => x.Classes.Contains("primary"));
        connect.BringIntoView(); await Task.Delay(500);
        capture(window, output, "01c-login-low");
        var bottom = connect.TranslatePoint(new Point(0, connect.Bounds.Height), window)?.Y ?? double.NaN;
        check(bottom <= window.ClientSize.Height, "connexion : dans une petite fenêtre, « Se connecter » s’atteint en défilant", $"bas du bouton à {bottom:0}, fenêtre {window.ClientSize.Height:0}");
        window.Height = high;
        await window.ActivateAsync(session, mock); await Until(() => window.Current is HomePage, 10);
    }
}
