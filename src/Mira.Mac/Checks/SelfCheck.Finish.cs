using System.Net;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Core.Family;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The small defects of the 2026-12-24 bug hunt, before 1.0: what a page keeps while Jellyfin is silent and asks again
    /// after, the mini-player between two titles, « Back » and the menu bar over a card, texts that fit. Called on Home; the
    /// window is left there (<c>29-finish-*</c>).
    /// </summary>
    private static async Task FinishAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        try
        {
            TextsEnd(window, check);
            Regions(check);
            await RailRoomAsync(window, output, check, capture);
            await SilentPagesAsync(window, mock, output, check, capture);
            await HomeWhileBusyAsync(window, mock, output, check, capture);
            await TitleWhileBusyAsync(window, mock, output, check, capture);
            await MiniBetweenTitlesAsync(window, mock, output, check, capture);
            await OwnSubtitlesAsync(window, mock, check);
            await LivePlaceAsync(window, mock, check);
            await CardInFrontAsync(window, mock, check);
            await SettingsFinishAsync(window, output, check, capture);
            await GenreNamesAsync(window, mock, output, check, capture);
            await KeptCardsAsync(window, mock, check);
            await SeasonSyncLeftAsync(window, mock, check);
            await ScreenGivenBackAsync(window, mock, check);
            await SettingsRefusedAsync(window, mock, output, check, capture);
            await DiskRefusedAsync(window, output, check, capture);
            await SignedOutAsync(window, mock, check);
        }
        finally { mock.Instead = null; mock.Rewrite = null; mock.Late = null; }
    }

    private static string Written(TextBlock text) => string.Concat(text.TextLayout.TextLines.SelectMany(x => x.TextRuns).Select(x => x.Text.ToString()));
    private static HttpResponseMessage Status(HttpStatusCode code) => new(code);

    /// <summary>
    /// A card a refresh keeps as it is knows its title as the page does now: marked watched on its page, then not, its menu
    /// offered « Mark as unwatched » (seen on Windows, 2026-12-27). An episode found by a search and marked from its card is
    /// drawn again.
    /// </summary>
    private static async Task KeptCardsAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        Button? Card(string id) => window.Current!.GetLogicalDescendants().OfType<Button>().FirstOrDefault(x => Cards.FaceOf(x)?.Item.Id == id);
        async Task KeptAsync(string where, string id)
        {
            await Until(() => Card(id) is not null, 10); await Task.Delay(300);
            if (Card(id) is not { } card) { check(false, where, "aucune carte"); return; }
            // As its page left the title the card was made with; Jellyfin says « not watched ».
            Cards.FaceOf(card)!.Item.UserData.Played = true;
            await window.RefreshPagesAsync(fromServer: true); await Task.Delay(700);
            check(ReferenceEquals(Card(id), card) && !Cards.FaceOf(card)!.Item.UserData.Played, where, $"même carte {ReferenceEquals(Card(id), card)}, vu {Cards.FaceOf(card)?.Item.UserData.Played}");
        }
        window.Go("Movie"); await KeptAsync("films : le menu d’une affiche gardée dit ce qu’elle montre", "movie-3");
        window.Go("home"); await KeptAsync("accueil : le menu d’une affiche gardée dit ce qu’elle montre", "movie-2");
        var seen = false;
        mock.Instead = (_, query) => query["includeItemTypes"] != "Episode" || query["searchTerm"] is null ? null : MockJellyfin.Answer(new
        {
            Items = new[] { new { Id = "series-1-e2", Name = "Épisode 2", Type = "Episode", SeriesId = "series-1", SeriesName = "Petite série", ParentIndexNumber = 1, IndexNumber = 2, UserData = new { PlaybackPositionTicks = 0L, Played = seen, IsFavorite = false } } },
            TotalRecordCount = 1
        });
        window.Go("search"); await Until(() => window.Current is BrowsePage, 5);
        var page = (BrowsePage)window.Current!; page.Search("Épisode");
        await Until(() => page.FoundEpisodes.Count > 0 && Card(page.FoundEpisodes[0].Id) is not null, 10); await Task.Delay(300);
        var (found, before) = (page.FoundEpisodes.FirstOrDefault(), page.FoundEpisodes.Count > 0 ? Card(page.FoundEpisodes[0].Id) : null);
        seen = true;
        if (before is not null) await window.SetPlayedAsync(Cards.FaceOf(before)!.Item, true);
        await Until(() => found is null || !ReferenceEquals(Card(found.Id), before), 5);
        check(found is not null && Card(found.Id) is { } after && !ReferenceEquals(after, before), "recherche : un épisode marqué vu depuis sa carte est redessiné", $"{page.FoundEpisodes.Count} épisodes, même carte {found is not null && ReferenceEquals(Card(found.Id), before)}");
        mock.Instead = null; page.Search(""); await Task.Delay(300); window.Go("home"); await window.RefreshPagesAsync(fromServer: true); await Task.Delay(300);
    }

    /// <summary>A text cut at its last line says so; one that fits is left whole.</summary>
    private static void TextsEnd(MainWindow window, Action<bool, string, string> check)
    {
        var bad = new List<string>();
        foreach (var name in new[] { "The Lord of the Rings: The Return of the King", "Everything Everywhere All at Once and Then Some More of It", "Donaudampfschifffahrtsgesellschaftskapitänsmützenabzeichen Deux", "Ciel ouvert" })
        {
            var card = Cards.Poster(new MediaItem { Id = "long", Type = "Movie", Name = name }, null, _ => { });
            var title = card.GetLogicalDescendants().OfType<TextBlock>().First(x => x.MaxLines == 2);
            for (var width = 110; width <= 190; width += 20)
            {
                title.Measure(new Size(width, double.PositiveInfinity));
                var written = Written(title); var whole = written.Trim() == name;
                if (!whole && !written.TrimEnd().EndsWith('…') || title.TextLayout.TextLines.Count > 2) bad.Add($"{width} : « {written} »");
            }
        }
        check(bad.Count == 0, "textes : un titre coupé à sa deuxième ligne finit par « … »", string.Join(" / ", bad.Take(4)));
    }

    /// <summary>
    /// The rail with all it can hold (Downloads, On this Mac, a group, a season being synced), in the smallest window then in a
    /// MacBook's: no button over another, none past the window; the usual spacing back with the room.
    /// </summary>
    private static async Task RailRoomAsync(MainWindow window, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        var (width, height) = (window.Width, window.Height); var hidden = window.RailButtonsForCheck.Where(x => !x.IsVisible).ToList(); var bad = new List<string>();
        // Named by what it syncs, once it does.
        foreach (var button in hidden) if (Avalonia.Automation.AutomationProperties.GetName(button) is not { Length: > 0 }) Avalonia.Automation.AutomationProperties.SetName(button, Lang.L("Synchronisation", "Sync"));
        // Only the heights this screen can hold: macOS refuses a taller window (GitHub's Macs: 681 points at most), and Avalonia
        // then keeps the page laid out at the height asked for, which no one can bring about by hand.
        var heights = new SortedSet<int>();
        try
        {
            foreach (var all in new[] { false, true })
                foreach (var tall in new[] { 600, 650, 700, 800, 1000 })
                {
                    foreach (var button in hidden) button.IsVisible = all;
                    window.Width = 960; window.Height = tall;
                    if (!await Until(() => Math.Abs(window.ClientSize.Height - tall) < 1, 3)) break;
                    await Task.Delay(300); heights.Add(tall);
                    var places = window.RailPlacesForCheck;
                    foreach (var (above, below) in places.Zip(places.Skip(1))) if (below.Place.Y < above.Place.Bottom - .5) bad.Add($"{tall} : « {below.Name} » sur « {above.Name} »");
                    if (places[^1].Place.Bottom > window.ClientSize.Height) bad.Add($"{tall} : « {places[^1].Name} » dépasse");
                    if (tall == 1000 && places.Any(x => x.Place.Height != 46)) bad.Add($"{tall} : boutons tassés pour rien");
                    if (all && tall == 600) capture(window, output, "21r-rail-smallest");
                }
        }
        finally { foreach (var button in hidden) button.IsVisible = false; (window.Width, window.Height) = (width, height); await Task.Delay(300); }
        check(bad.Count == 0 && heights.Contains(600), "barre de gauche : rien ne se recouvre dans une fenêtre basse, même avec tous ses boutons", $"{string.Join(", ", heights)} : {(bad.Count == 0 ? "rien" : string.Join(" / ", bad.Take(6)))}");
    }

    /// <summary>A Mac set to another region: Mira in English writes and compares as English does, never by that region's calendar or signs.</summary>
    private static void Regions(Action<bool, string, string> check)
    {
        var language = Lang.Code; var bad = new List<string>();
        try
        {
            foreach (var name in (string[])["ar-SA", "fa-IR", "sv-SE", "tr-TR"])
            {
                var region = System.Globalization.CultureInfo.GetCultureInfo(name); System.Globalization.CultureInfo.CurrentCulture = region;
                Services.SystemLanguage.Apply("en", region);
                var (date, code, signs) = (new DateTime(2026, 12, 26).ToString("yyyy-MM-dd"), $"({-13})", "INTÉGRALE".ToLower());
                if (date != "2026-12-26" || code != "(-13)" || signs != "intégrale") bad.Add($"{name} : {date} {code} {signs}");
            }
        }
        finally { Services.SystemLanguage.Apply(language); }
        check(bad.Count == 0, "langue : un Mac réglé sur une autre région, Mira écrit comme dans sa langue", string.Join(" / ", bad));
    }

    /// <summary>Films and Search while Jellyfin gives nothing: never another list's titles, then what was missed comes by itself.</summary>
    private static async Task SilentPagesAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        const string what = "Jellyfin muet : ";
        window.Go("Movie"); await Until(() => window.Current is BrowsePage { Items.Count: > 2 }, 10); await Task.Delay(400);
        var page = (BrowsePage)window.Current!;
        var genre = page.GetLogicalDescendants().OfType<ComboBox>().First(x => AutomationProperties.GetName(x) == Lang.L("Genre", "Genre"));
        mock.Instead = (path, query) => path == "Items" && query["genres"] is not null ? MockJellyfin.Silence() : null;
        genre.SelectedItem = Lang.L("Comédie", "Comedy");
        await Task.Delay(1500);
        string Texts() => string.Join(" | ", page.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible && x.Text is { Length: > 0 }).Select(x => x.Text).Take(14));
        capture(window, output, "29-finish-genre-silent");
        check(page.Items.Count == 0 && page.GetVisualDescendants().OfType<Button>().Any(x => x.IsEffectivelyVisible && (x.Content as string == Lang.L("Réessayer", "Try again") || AutomationProperties.GetName(x) == Lang.L("Réessayer", "Try again"))),
            what + "un genre jamais lu, la page le dit au lieu de garder les films d’avant", $"{page.Items.Count} titres : {Texts()}");
        // « All titles », then what is wrong with the list, as on Windows: the heading stood alone under it.
        var heading = page.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(x => x.IsEffectivelyVisible && x.Text == Lang.L("Tous les titres", "All titles"));
        var under = heading?.TranslatePoint(new Point(0, heading.Bounds.Height), page.Empty)?.Y ?? double.NaN;
        check(page.Empty.IsEffectivelyVisible && under <= 0, what + "le message sous le titre de la grille", $"le bas du titre à {under:0} px du haut du message");
        mock.Instead = null; genre.SelectedIndex = 0;
        check(await Until(() => page.Items.Count > 2, 8), what + "la liste revient avec lui", $"{page.Items.Count} titres");

        // A title of a new genre arrives: the filters are asked again as Jellyfin says its library changed, and only then.
        var asked = 0; mock.Instead = (path, _) => { if (path == "Items/Filters2") Interlocked.Increment(ref asked); return null; };
        mock.MoreGenres = 1; await window.RefreshPagesAsync(); await Task.Delay(300); var early = asked;
        window.Session!.LibraryChanged(); await window.RefreshPagesAsync();
        check(await Until(() => genre.Items.Contains("Science fiction 1"), 5) && early == 0, "filtres : un genre arrivé avec un nouveau titre y est", $"demandés {early} fois sans changement, {asked} après ; {string.Join(", ", genre.Items)}");
        mock.MoreGenres = 0; window.Session.LibraryChanged(); await window.RefreshPagesAsync(); mock.Instead = null;

        // The big card of Films: its picture did not come, then Jellyfin answers; a title renamed is written again.
        // Pictures this Mac never had: another tag.
        const string tags = "\"(p|b)(movie-\\d)\"";
        string Fresh(string json) => System.Text.RegularExpressions.Regex.Replace(json, tags, "\"$1new-$2\"");
        mock.Rewrite = (_, json) => Fresh(json);
        mock.Instead = (path, _) => path.Contains("/Images/") ? Status(HttpStatusCode.ServiceUnavailable) : null;
        window.Go("home"); await Until(() => window.Current is HomePage, 5);
        window.Go("Movie"); await Until(() => window.Current is BrowsePage { PickUpForCheck: not null }, 10); await Task.Delay(1500);
        page = (BrowsePage)window.Current!;
        List<Image> Missing() => [.. page.GetVisualDescendants().OfType<Image>().Where(x => x.IsEffectivelyVisible && x.Source is null)];
        var before = Missing().Count;
        mock.Instead = null;
        await window.RefreshPagesAsync(fromServer: true);
        check(before > 1 && await Until(() => Missing().Count == 0, 8), what + "les images manquées reviennent dès qu’il répond, sans quitter la page", $"{before} sans image, puis {Missing().Count}");
        capture(window, output, "29-finish-pictures-back");
        // The card holds what Jellyfin lists: a film the checks before played here a moment ago stands first, under the name
        // this Mac noted then.
        if (window.Session?.Store is { } store) foreach (var played in store.RecentPlayback()) store.ForgetProgress(played.Id);
        await window.RefreshPagesAsync(fromServer: true);
        var held = page.PickUpForCheck?.Name ?? "?";
        mock.Rewrite = (_, json) => Fresh(json).Replace(held, "Les heures d’or");
        await window.RefreshPagesAsync(fromServer: true); await Task.Delay(600);
        check(page.PickUpForCheck?.Name == "Les heures d’or" && page.GetVisualDescendants().OfType<TextBlock>().Count(x => x.IsEffectivelyVisible && x.Text == "Les heures d’or") > 1, "films : le titre à reprendre, renommé sur Jellyfin, change de nom", Texts());
        mock.Rewrite = null; await window.RefreshPagesAsync(fromServer: true);
        window.Go("home"); await Until(() => window.Current is HomePage, 5);
    }

    /// <summary>Home while Jellyfin is busy for one of its rows, without any picture, and with a black logo.</summary>
    private static async Task HomeWhileBusyAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        var rows = window.Settings.HomeRows; var home = (HomePage)window.Current!;
        List<string> Titles() => [.. home.GetVisualDescendants().OfType<CardRow>().Where(x => x.IsEffectivelyVisible).Select(x => x.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text is { Length: > 0 }).Text!)];
        try
        {
            window.Settings.HomeRows = $"{HomeLayout.Continue},{HomeLayout.LibraryPrefix}view-movies,{HomeLayout.Latest},{HomeLayout.Favorites},-{HomeLayout.Collections}";
            await window.RefreshPagesAsync(); await Task.Delay(500);
            var whole = Titles();
            mock.Instead = (path, query) => path == "Items" && query["parentId"] == "view-movies" ? Status(HttpStatusCode.InternalServerError) : null;
            await window.RefreshPagesAsync(); await Task.Delay(500); var busy = Titles();
            mock.Instead = (path, _) => path == "UserViews" ? Status(HttpStatusCode.ServiceUnavailable) : null;
            await window.RefreshPagesAsync(); await Task.Delay(500); var unread = Titles();
            mock.Instead = (path, query) => path == "Items" && query["parentId"] == "view-movies" ? Status(HttpStatusCode.BadRequest) : null;
            await window.RefreshPagesAsync(); await Task.Delay(500); var refused = Titles();
            check(whole.Count > 2 && busy.SequenceEqual(whole) && unread.SequenceEqual(whole), "accueil : une rangée que Jellyfin tarde à donner reste", $"{string.Join(", ", whole)} ; occupé : {string.Join(", ", busy)} ; bibliothèques : {string.Join(", ", unread)}");
            check(refused.Count == whole.Count - 1, "accueil : une bibliothèque supprimée, sa rangée part", string.Join(", ", refused));
        }
        finally { mock.Instead = null; window.Settings.HomeRows = rows; await window.RefreshPagesAsync(); }

        // No picture anywhere, nothing in progress: no banner, the first row below the strip that moves the window.
        mock.Rewrite = (path, json) => System.Text.RegularExpressions.Regex.Replace(path == "UserItems/Resume" || path == "Shows/NextUp" ? """{"Items":[],"TotalRecordCount":0}""" : json, "\"(Parent)?BackdropImageTags\":\\[[^\\]]*\\]", "\"BackdropImageTags\":[]");
        await window.RefreshPagesAsync(); await Task.Delay(700);
        var first = home.GetVisualDescendants().OfType<CardRow>().Where(x => x.IsEffectivelyVisible).Select(x => x.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text is { Length: > 0 }).TranslatePoint(default, window)!.Value.Y).DefaultIfEmpty(-1).Min();
        capture(window, output, "29-finish-home-bare");
        check(first >= 40 + window.TitleBarInset, "accueil sans bandeau : la première rangée commence sous la barre de titre", $"à {first:0}");

        // A logo all black, as Jellyfin has for some films: read on the banner's black veils.
        var black = Logo();
        mock.Instead = (path, _) => path.Contains("/Images/Logo") ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(black) } : null;
        mock.Rewrite = (_, json) => json.Replace("\"ImageTags\":{\"Primary\":\"pmovie-1\"}", "\"ImageTags\":{\"Primary\":\"pmovie-1\",\"Logo\":\"black\"}").Replace("\"ImageTags\":{\"Primary\":\"pseries-1\"}", "\"ImageTags\":{\"Primary\":\"pseries-1\",\"Logo\":\"black\"}");
        await window.RefreshPagesAsync(); var film = await window.Session!.Client.ItemAsync("movie-1");
        home.ShowTitleForCheck(film);
        await Until(() => home.FrontForCheck.Name is Image, 5); await Task.Delay(300); capture(window, output, "29-finish-black-logo");
        var lit = home.FrontForCheck.Name is Image { Source: Bitmap logo } ? Brightest(logo) : -1;
        check(film.ImageTags.ContainsKey("Logo") && lit > 90, "accueil : un logo noir se lit sur la bannière", $"clarté {lit}");
        window.Open(await window.Session.Client.ItemAsync("series-1"));
        Bitmap? Shown() => window.Current is DetailPage page ? page.GetVisualDescendants().OfType<Image>().FirstOrDefault(x => AutomationProperties.GetName(x) == "Petite série")?.Source as Bitmap : null;
        await Until(() => Shown() is not null, 5); await Task.Delay(300); capture(window, output, "29-finish-black-logo-series");
        lit = Shown() is { } own ? Brightest(own) : -1;
        check(lit > 90, "fiche d’une série : un logo noir se lit sur son image", $"clarté {lit}");
        window.Back(); await Until(() => window.Current == home, 5);
        mock.Instead = null; mock.Rewrite = null; await window.RefreshPagesAsync();
    }
    private static byte[] Logo()
    {
        var text = new Border { Width = 400, Height = 120, Child = new TextBlock { Text = "NOIR", FontSize = 90, FontWeight = Avalonia.Media.FontWeight.Black, Foreground = Avalonia.Media.Brushes.Black } };
        text.Measure(new Size(400, 120)); text.Arrange(new Rect(0, 0, 400, 120));
        using var bitmap = new RenderTargetBitmap(new PixelSize(400, 120)); bitmap.Render(text);
        using var stream = new MemoryStream(); bitmap.Save(stream); return stream.ToArray();
    }
    /// <summary>The lightest opaque pixel of a picture, 0 to 255.</summary>
    private static int Brightest(Bitmap picture)
    {
        var (width, height) = (picture.PixelSize.Width, picture.PixelSize.Height); var pixels = new byte[width * height * 4];
        unsafe { fixed (byte* start = pixels) picture.CopyPixels(new PixelRect(0, 0, width, height), (nint)start, pixels.Length, width * 4); }
        var most = 0;
        for (var i = 0; i < pixels.Length; i += 4) if (pixels[i + 3] > 250) most = Math.Max(most, Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])));
        return most;
    }

    /// <summary>A film's page: two answers that cross, names longer than their column, faces at one height.</summary>
    private static async Task TitleWhileBusyAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        const string longName = "Christopher Bartholomew Featherstonehaugh-Cholmondeley III", studio = "Tokyo Metropolitan Television Broadcasting Corporation of Greater Tokyo";
        mock.Rewrite = (path, json) => path != "Items/movie-3" ? json : json.Replace("Jeanne Essai", longName)
            .Replace("\"OfficialRating\"", $"\"Studios\":[{{\"Name\":\"{studio}\",\"Id\":\"s1\"}},{{\"Name\":\"{studio} 2\",\"Id\":\"s2\"}}],\"OfficialRating\"");
        var size = (window.Width, window.Height); (window.Width, window.Height) = (1440, 900); await Task.Delay(300);
        window.Open(await window.Session!.Client.ItemAsync("movie-3"));
        await Until(() => window.Current is DetailPage, 5); await Task.Delay(1500);
        var page = (DetailPage)window.Current!;
        // Each name of a person or a studio: its text within its button, and the button within the page. The wide window has
        // « Starring » beside the title, the narrow one its cast and its studios below.
        var cut = Long(); var over = Over();
        for (var i = 0; i < cut.Count; i++) { cut[i].Button.BringIntoView(); await Task.Delay(200); capture(window, output, $"29-finish-names-wide-{i}"); }
        (window.Width, window.Height) = (960, 600); await Task.Delay(1000);
        var narrow = Long(); over.AddRange(Over());
        if (narrow.Count > 0) { narrow[^1].Button.BringIntoView(); await Task.Delay(300); capture(window, output, "29-finish-names-narrow"); }
        List<(Button Button, TextBlock Text)> Long() => page.GetVisualDescendants().OfType<Button>().Where(x => x.IsEffectivelyVisible && (x.Classes.Contains("link") || x.Classes.Contains("quiet")))
            .SelectMany(x => x.GetVisualDescendants().OfType<TextBlock>().Take(1).Select(text => (Button: x, Text: text)))
            .Where(x => x.Text.Text is { Length: > 40 }).ToList();
        List<string> Over() => Long().Where(x => x.Text.TextLayout.WidthIncludingTrailingWhitespace > x.Text.Bounds.Width + .5 || !Written(x.Text).EndsWith('…') && Written(x.Text) != x.Text.Text || x.Button.TranslatePoint(new Point(x.Button.Bounds.Width, 0), page)!.Value.X > page.Bounds.Width)
            .Select(x => $"« {Written(x.Text)} » {x.Text.TextLayout.WidthIncludingTrailingWhitespace:0} dans {x.Text.Bounds.Width:0}").ToList();
        check(cut.Count >= 2 && narrow.Count >= 2 && over.Count == 0, "fiche : un nom plus long que sa colonne finit par « … »", $"{cut.Count} et {narrow.Count} noms longs ; {string.Join(" / ", over)}");
        var faces = page.GetVisualDescendants().OfType<Button>().Where(x => x.IsEffectivelyVisible && x.Classes.Contains("card") && AutomationProperties.GetName(x) is { } said && (said.Contains(longName) || said.Contains("Paul Témoin") || said.Contains("Réa Lisatrice")))
            .Select(x => x.GetVisualDescendants().OfType<Border>().First().TranslatePoint(default, page)!.Value.Y).ToList();
        check(faces.Count > 1 && faces.Max() - faces.Min() < 1, "fiche : les portraits de la distribution à la même hauteur", string.Join(", ", faces.Select(x => $"{x:0}")));
        mock.Rewrite = null; (window.Width, window.Height) = size;

        // ♥ then ✓, the first one's reading late: it never takes the second one back.
        var watched = false; var reads = 0;
        mock.Rewrite = (path, json) => path == "Items/movie-3" && watched && reads != 1 ? json.Replace("\"Played\":false", "\"Played\":true") : json;
        window.Go("home"); await Until(() => window.Current is HomePage, 5);
        window.Open(await window.Session.Client.ItemAsync("movie-3")); await Until(() => window.Current is DetailPage, 5); await Task.Delay(1200);
        page = (DetailPage)window.Current!;
        // Answered as it was asked (not watched yet), 1.5 s later.
        mock.Late = path => path == "Items/movie-3" && ++reads == 1 ? Task.Delay(1500) : Task.CompletedTask;
        Button? Act(params string[] names) => page.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.IsEffectivelyVisible && names.Contains(AutomationProperties.GetName(x)));
        var heart = Act(Lang.L("Ajouter aux favoris", "Add to favorites"), Lang.L("Favori", "Favorite")); var mark = Act(Lang.L("Marquer comme vu", "Mark as watched"));
        heart?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(250);
        watched = true; mark?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(2500);
        check(heart is not null && mark is not null && reads > 1 && Act(Lang.L("Marquer comme vu", "Mark as watched")) is null, "fiche : « Vu » reste allumé quand une lecture d’avant arrive après",
            $"♥ {heart is not null}, ✓ {mark is not null}, {reads} lectures : {string.Join(", ", page.GetVisualDescendants().OfType<Button>().Where(x => x.IsEffectivelyVisible).Select(AutomationProperties.GetName).Take(12))}");
        mock.Late = null; mock.Rewrite = null;
        window.Go("home"); await Until(() => window.Current is HomePage, 5);
    }

    /// <summary>The mini-player from one title to the next: its name, its pill and its cross.</summary>
    private static async Task MiniBetweenTitlesAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        const string what = "mini-lecteur : ";
        var (first, second) = (await window.Session!.Client.ItemAsync("movie-1"), await window.Session.Client.ItemAsync("movie-2"));
        await window.PlayAsync(first, fromStart: true); var player = window.Player!;
        player.SetMini(true);
        var early = player.MiniTitleText;
        await Until(() => player is { IsFileLoaded: true, RisesFromBlack: false }, 20); await Task.Delay(500);
        check(early == first.Name && player.MiniTitleText == first.Name, what + "réduit pendant l’ouverture, il a déjà son titre", $"« {early} », puis « {player.MiniTitleText} »");
        player.PassageForCheck(SkipKind.Outro, 40, new MediaItem { Id = "next", Type = "Episode", Name = "Suite", IndexNumber = 4, RunTimeTicks = TimeSpan.FromMinutes(40).Ticks }); await Task.Delay(400);
        var pill = player.MiniSkip.Shown;
        mock.Late = path => path.EndsWith("/PlaybackInfo", StringComparison.Ordinal) ? Task.Delay(900) : Task.CompletedTask;
        var next = player.PlayAgainForCheck(second); await Task.Delay(300);
        var stays = player.MiniSkip.Shown;
        await next; mock.Late = null;
        await Until(() => window.Player is { IsFileLoaded: true } now && now.Item?.Id == "movie-2", 20); await Task.Delay(300);
        check(pill && !stays, what + "la pastille « Épisode suivant » part avec le titre fini", $"avant {pill}, pendant l’ouverture {stays}");
        check(window.Player?.MiniTitleText == second.Name, what + "le titre suivant porte son nom", $"« {window.Player?.MiniTitleText} »");

        // A link opened while a film fills the window: its card is seen, the film goes on small.
        window.Player!.SetMini(false); await Task.Delay(900);
        window.OpenLink($"mira://party/{MockJellyfin.PartyCode}?server={Uri.EscapeDataString(MockJellyfin.FriendServer)}");
        await Until(() => window.Player is { IsMini: true }, 5); await Task.Delay(900);
        capture(window, output, "29-finish-party-over-film");
        check(window.Player is { IsMini: true }, "lien de party ouvert pendant un film : le film se réduit, la question se voit", $"réduit {window.Player?.IsMini}");
        await window.StopPlaybackAsync(); await Task.Delay(300);
        var page = window.Current; Press(window, Avalonia.Input.Key.Escape); await Task.Delay(500);
        check(window.Party?.Parent is null && window.Current == page, "lien de party : Échap ferme la question, la page dessous reste", $"question {window.Party?.Parent is not null}, {window.Current?.GetType().Name}");
    }

    /// <summary>A subtitle file of this Mac stays when the stream is opened again: the Mac woke up, another quality.</summary>
    private static async Task OwnSubtitlesAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        const string what = "sous-titres chargés depuis ce Mac : ";
        using var streams = await Task.Run(() => StreamServer.TryStart(mock));
        if (streams is null) { check(false, what + "le Jellyfin du contrôle sert ses vidéos", $"{StreamServer.Prefix} déjà pris"); return; }
        var file = Path.Combine(Path.GetTempPath(), $"Mira-check-{Environment.ProcessId}.own.srt");
        await File.WriteAllTextAsync(file, "1\n00:00:00,000 --> 00:01:50,000\nLe fichier de ce Mac.\n");
        var keep = window.Settings.KeepLoadedSubtitles; window.Settings.KeepLoadedSubtitles = false; mock.StreamOverHttp = true;
        try
        {
            await window.PlayAsync(await window.Session!.Client.ItemAsync("movie-1"), fromStart: true); var player = window.Player!;
            string? Shown() => player.Engine?.Get("current-tracks/sub/external-filename");
            int Tracks() => player.Engine?.Tracks().Count(x => x.Type == "sub") ?? 0;
            await Until(() => player is { IsFileLoaded: true, ReopeningForCheck: false }, 30);
            var none = Tracks();
            await player.LoadSubtitleAsync(file); await Task.Delay(300);
            var loaded = Shown() == file;
            async Task<bool> WakeAsync() { player.SleepForCheck(); await Task.Delay(200); player.WakeForCheck(); await Task.Delay(300); return await Until(() => player is { IsFileLoaded: true, ReopeningForCheck: false, TracksDueForCheck: false }, 30); }
            var woke = await WakeAsync(); await Task.Delay(500);
            check(loaded && woke && Shown() == file && Tracks() == none + 1, what + "là au réveil du Mac", $"chargé {loaded}, rouvert {woke} : « {Shown() ?? "aucun"} », {Tracks()} pistes");
            player.ToggleSubtitlesForCheck(); await Task.Delay(200);
            woke = await WakeAsync(); await Task.Delay(500); var hidden = Shown();
            player.ToggleSubtitlesForCheck(); await Task.Delay(300);
            check(woke && hidden is null && Shown() == file, what + "cachés par C, ils le restent, puis C les remet", $"au réveil « {hidden ?? "aucun"} », C : « {Shown() ?? "aucun"} »");
        }
        finally { mock.StreamOverHttp = false; window.Settings.KeepLoadedSubtitles = keep; await window.StopPlaybackAsync(); File.Delete(file); }
    }

    /// <summary>« Watch now » closed on the way, then asked again: where it was left, unless it was deleted.</summary>
    private static async Task LivePlaceAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        const string what = "« Watch now » fermé en route : ";
        using var streams = await Task.Run(() => StreamServer.TryStart(mock));
        if (streams is null) { check(false, what + "le Jellyfin du contrôle sert ses vidéos", $"{StreamServer.Prefix} déjà pris"); return; }
        try
        {
            mock.Live = new("live-1", Mira.Core.TorLink.LivePhase.Ready, 80, 20, 4_000_000, 12, 9_000_000_000, 7_200_000_000, null, "1080p", 1, 1, null, Edge: 7_200_000_000);
            async Task<double> StartAsync(bool leave)
            {
                _ = window.WatchNowAsync(new Mira.Core.TorLink.WatchNowTarget("Brume basse", 2024, false));
                if (!await Until(() => window.Player is { IsFileLoaded: true, Live: not null }, 30)) return -1;
                await Task.Delay(800); var at = window.Player!.Engine!.Number("time-pos", -1);
                if (leave) { window.Player.Engine.Set("time-pos", "60"); await Task.Delay(800); }
                await window.StopPlaybackAsync(); await Task.Delay(300);
                return at;
            }
            var first = await StartAsync(leave: true); var again = await StartAsync(leave: false);
            check(first is >= 0 and < 5 && again is > 45 and < 65, what + "redemandé, il repart où il en était", $"la première fois {first:0.0} s, ensuite {again:0.0} s");
            var delete = window.NoticeAction == Mira.Core.TorLink.WatchNow.StopAndDelete;
            window.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.Content as string == Mira.Core.TorLink.WatchNow.StopAndDelete && x.IsEffectivelyVisible)?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(500); var anew = await StartAsync(leave: false);
            check(delete && anew is >= 0 and < 5, what + "supprimé puis redemandé, il part du début", $"message {delete}, ensuite {anew:0.0} s");
        }
        finally { mock.Live = null; await window.StopPlaybackAsync(); window.HideNotice(); }
    }

    /// <summary>A question open over a page: « Back » (⌘[, the mouse, the trackpad) closes it, and Settings do not open behind it.</summary>
    private static async Task CardInFrontAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        window.Go("home"); await Until(() => window.Current is HomePage, 5); window.Go("Movie"); await Until(() => window.Current is BrowsePage, 5);
        window.Open(await window.Session!.Client.ItemAsync("movie-3")); await Until(() => window.Current is DetailPage, 5); await Task.Delay(600);
        var asked = window.ConfirmAsync("Contrôle ?", "Une carte ouverte.", "Oui", "Non"); await Task.Delay(400);
        window.OpenSheet(); await Task.Delay(300);
        check(window.Current is DetailPage && window.CurrentSheet is not null, "une carte ouverte : ⌘, n’ouvre pas les réglages derrière elle", window.Current?.GetType().Name ?? "");
        if (window.Current is SettingsPage) { window.Back(); await Task.Delay(600); }
        var back = window.CanGo(-1); window.Back(); await Task.Delay(600);
        check(!back && window.Current is DetailPage && window.CurrentSheet is null && asked.IsCompletedSuccessfully && !asked.Result, "une carte ouverte : « Retour » la ferme, la page reste", $"{window.Current?.GetType().Name}, carte {window.CurrentSheet is not null}");
        window.Go("home"); await Until(() => window.Current is HomePage, 5);
    }

    /// <summary>Settings: the shortcuts beside their keys in a small window, the recap's two periods.</summary>
    private static async Task SettingsFinishAsync(MainWindow window, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        var size = (window.Width, window.Height);
        window.Width = 960; window.Height = 600; await Task.Delay(400);
        window.OpenSheet("keys"); await Until(() => window.Current is SettingsPage, 5); await Task.Delay(900);
        var page = (SettingsPage)window.Current!;
        capture(window, output, "29-finish-shortcuts");
        var over = new List<string>(); var lines = 0;
        foreach (var (keys, text) in MainWindow.Shortcuts.SelectMany(x => x.Lines))
        {
            var name = string.Join(" ", keys) + Lang.L(" : ", ": ") + text;
            if (page.GetVisualDescendants().OfType<Panel>().FirstOrDefault(x => AutomationProperties.GetName(x) == name) is not { } line) continue;
            lines++;
            var said = line.GetVisualDescendants().OfType<TextBlock>().First(x => x.Text == text);
            var end = said.TranslatePoint(new Point(said.TextLayout.Width, said.TextLayout.Height), line)!.Value;
            if (end.X > line.Bounds.Width + 1 || end.Y > line.Bounds.Height + 1) over.Add($"« {text} » {end.X:0} × {end.Y:0} dans {line.Bounds.Width:0} × {line.Bounds.Height:0}");
        }
        check(lines > 20 && over.Count == 0, "raccourcis dans une petite fenêtre : chaque texte dans sa colonne", $"{lines} lignes ; {string.Join(" / ", over.Take(4))}");

        page.Show("server"); await Task.Delay(300);
        foreach (var fold in page.GetLogicalDescendants().OfType<SettingFold>().Where(x => x.Title == Lang.L("Ton bilan", "Your recap"))) fold.IsExpanded = true;
        await Task.Delay(1200);
        Button? Period(string name) => page.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.IsEffectivelyVisible && (x.Content as string == name || AutomationProperties.GetName(x) == name));
        var (month, year) = (Lang.L("Ce mois-ci", "This month"), Lang.L("Cette année", "This year"));
        Period(year)?.BringIntoView(); await Task.Delay(300);
        var (was, high) = (Period(year)?.Bounds ?? default, Period(month)?.Bounds.Height ?? 0);
        Period(year)?.Focus(NavigationMethod.Tab); Press(window, Avalonia.Input.Key.Space); await Task.Delay(700);
        capture(window, output, "29-finish-recap");
        check(was.Width > 0 && Math.Abs(high - was.Height) < 1 && Period(year)?.Bounds == was && window.FocusManager?.GetFocusedElement() == Period(year), "bilan : « Cette année » choisi au clavier garde sa place, sa taille et le clavier",
            $"{was} → {Period(year)?.Bounds}, l’autre {high:0} de haut, focus {(window.FocusManager?.GetFocusedElement() as Control) switch { { } control => AutomationProperties.GetName(control) ?? control.GetType().Name, _ => "rien" }}");
        window.Back(); await Until(() => window.Current is not SettingsPage, 5);
        (window.Width, window.Height) = size; await Task.Delay(400);
    }

    /// <summary>
    /// Settings closed and accounts left are given back to the Mac: one style of App.axaml kept every page ever shown, and
    /// with it the account's whole session, until Mira was closed (2026-12-26).
    /// </summary>
    private static async Task LetGoAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        var (pages, sessions) = (new List<WeakReference>(), new List<WeakReference>());
        for (var i = 0; i < 4; i++)
        {
            window.OpenSheet(); await Until(() => window.Current is SettingsPage, 5); await Task.Delay(500);
            Note(pages, window.Current); window.Back(); await Until(() => window.Current is not SettingsPage, 5); await Task.Delay(400);
        }
        // The account the checks began with stays: their own list of its Home holds it.
        await AgainAsync();
        for (var i = 0; i < 4; i++)
        {
            Note(sessions, window.Session);
            window.Go("Movie"); await Until(() => window.Current is BrowsePage { Items.Count: > 0 }, 10);
            await AgainAsync();
        }
        async Task AgainAsync() { await window.ActivateAsync(window.Session!.Connection, mock); await Until(() => window.Current is HomePage, 10); await Task.Delay(500); }
        int Alive(List<WeakReference> seen) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); return seen.Count(x => x.IsAlive); }
        // A page's own clock (BrowsePage.Arriving, 20 s) ends by itself; the last account's requests may still be on their way.
        var gone = await Until(() => Alive(pages) <= 1 && Alive(sessions) <= 1, 40);
        check(gone, "mémoire : les réglages fermés et les comptes quittés sont libérés", $"{Alive(pages)} réglages sur {pages.Count}, {Alive(sessions)} comptes sur {sessions.Count} encore là");
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Note(List<WeakReference> seen, object? thing) => seen.Add(new(thing));
    }

    /// <summary>A library read in two languages: one line for each genre, and the titles kept under either name.</summary>
    private static async Task GenreNamesAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        const string what = "genres en deux langues : ";
        var asked = new List<string>();
        mock.Instead = (path, query) => { if (path == "Items" && query["genres"] is { } genres) asked.Add(genres); return null; };
        // The lists come after the titles, as from a real Jellyfin.
        mock.Late = path => path == "Items/Filters2" ? Task.Delay(700) : Task.CompletedTask;
        mock.Rewrite = (path, json) => path == "Items/Filters2" ? """{"Genres":[{"Name":"Drama"},{"Name":"Comédie"},{"Name":"Aventure"},{"Name":"Comedy"},{"Name":"Drame"}]}""" : json;
        // From a title's page, under the one name it has: the other one is learnt with the lists, whatever was opened before.
        window.Session!.Genres.Clear();
        window.OpenGenre("Comédie", "Movie");
        await Until(() => window.Current is BrowsePage { ChoicesPending: false, Items.Count: > 0 } && asked.Contains("Comedy|Comédie"), 10); await Task.Delay(500);
        var page = (BrowsePage)window.Current!;
        var list = page.GetLogicalDescendants().OfType<ComboBox>().First(x => AutomationProperties.GetName(x) == Lang.L("Genre", "Genre"));
        capture(window, output, "29-finish-genres");
        check(asked.FirstOrDefault() == "Comédie" && asked.LastOrDefault() == "Comedy|Comédie" && list.SelectedItem as string == Lang.L("Comédie", "Comedy"), what + "ouvert depuis une fiche, les titres rangés sous les deux noms", $"demandé {string.Join(", ", asked)} ; choisi {list.SelectedItem}");
        var lines = list.Items.OfType<string>().Skip(1).ToList();
        check(lines.SequenceEqual([Lang.L("Aventure", "Adventure"), Lang.L("Comédie", "Comedy"), Lang.L("Drame", "Drama")]), what + "une ligne par genre, dans la langue de Mira", string.Join(", ", lines));
        asked.Clear(); list.SelectedItem = Lang.L("Drame", "Drama"); await Until(() => asked.Count > 0, 5);
        check(asked.LastOrDefault() == "Drama|Drame", what + "choisi dans la liste, les deux noms demandés", string.Join(", ", asked));
        mock.Instead = null; mock.Late = null; mock.Rewrite = null; window.Go("home"); await Until(() => window.Current is HomePage, 5);
    }

    /// <summary>Settings Jellyfin refuses or does not answer: said on the page pressed, the switches back to what holds.</summary>
    private static async Task SettingsRefusedAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        var kept = new AutoSubtitleState(new(false, ["eng"], null, false, true, null, null), [], 0, null);
        var gone = new HashSet<string>();
        mock.Instead = (path, _) => gone.Contains(path) ? MockJellyfin.Silence() : path switch
        {
            "Mira/subtitles" => MockJellyfin.Answer(kept),
            "Mira/subtitles/settings" => Status(HttpStatusCode.InternalServerError),
            _ => null,
        };
        var size = (window.Width, window.Height); window.Width = 960; window.Height = 600;
        window.Go("settings"); await Until(() => window.Current is SettingsPage, 5); var page = (SettingsPage)window.Current!; page.Show("care"); await Task.Delay(1200);
        page.Subtitles.Section.IsExpanded = true; await Task.Delay(300);
        string Texts() => string.Join(" | ", page.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible && x.Text is { Length: > 0 }).Select(x => x.Text));

        var searches = page.GetLogicalDescendants().OfType<ToggleSwitch>().FirstOrDefault(x => AutomationProperties.GetName(x)?.Contains(Lang.L("Chercher tout seul", "Search automatically")) == true);
        if (searches is not null) searches.IsChecked = true;
        await Task.Delay(700);
        var now = page.GetLogicalDescendants().OfType<ToggleSwitch>().FirstOrDefault(x => AutomationProperties.GetName(x)?.Contains(Lang.L("Chercher tout seul", "Search automatically")) == true);
        check(searches is not null && now?.IsChecked == false, "sous-titres automatiques : refusé par Jellyfin, l’interrupteur revient", $"trouvé {searches is not null}, allumé {now?.IsChecked}");
        // In a small window, its reason was under the window's edge: the switch went back without a word.
        var reason = page.Subtitles.Said; var shown = reason.TranslatePoint(new Point(0, reason.Bounds.Height), page.PageScroll)?.Y ?? -1;
        capture(window, output, "29-finish-subtitles-refused");
        check(reason is { IsEffectivelyVisible: true, Text.Length: > 0 } && shown > 0 && shown <= page.PageScroll.Bounds.Height, "sous-titres automatiques : refusé dans une petite fenêtre, la raison se voit", $"« {reason.Text} » à {shown:0} sur {page.PageScroll.Bounds.Height:0}");
        (window.Width, window.Height) = size; await Task.Delay(300);

        page.Show("security"); var read = await Until(() => window.Security is not null, 10); await Task.Delay(400);
        gone.Add("Users"); await window.ReadSecurityAsync(again: true); await Task.Delay(400);
        var why = window.SecurityProblem; capture(window, output, "29-finish-security-again");
        check(read && why.Length > 0 && Texts().Contains(why), "sécurité : « Vérifier à nouveau » sans réponse, la page le dit", $"lue {read}, « {why} »");
        gone.Clear(); await window.ReadSecurityAsync(again: true); await Task.Delay(300);
        check(window.SecurityProblem.Length == 0 && why.Length > 0 && !Texts().Contains(why), "sécurité : la réponse revenue, plus rien n’est dit", "");

        page.Show("away"); await Task.Delay(900);
        gone.Add("Mira/home/settings"); page.Family.StartGuide(); await Task.Delay(700);
        capture(window, output, "29-finish-guide-silent");
        var again = page.Family.Away.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.IsEffectivelyVisible && AutomationProperties.GetName(x) == Lang.L("Réessayer", "Try again") || x.Content as string == Lang.L("Réessayer", "Try again"));
        check(page.Family.Away.IsEffectivelyVisible && again is not null, "guide du foyer : Jellyfin muet, dit là où le bouton a été pressé, avec « Réessayer »", $"visible {page.Family.Away.IsEffectivelyVisible}, bouton {again is not null}");
        gone.Clear(); again?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(await Until(() => page.Family.Away.IsEffectivelyVisible && !page.Family.Away.GetVisualDescendants().OfType<Button>().Any(x => ReferenceEquals(x, again)), 5), "guide du foyer : « Réessayer » le montre une fois Jellyfin revenu", page.Family.Said);
        mock.Instead = null; window.Back(); await Until(() => window.Current is not SettingsPage, 5);
    }

    /// <summary>« Sync the season », then Back while Jellyfin answers: its menu never opens over the page shown by then.</summary>
    private static async Task SeasonSyncLeftAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        mock.Instead = (path, _) => path == "Mira/subtitles/sync/kept" ? MockJellyfin.Answer(new { }) : null;
        async Task<DetailPage> SeriesAsync()
        {
            window.Open(await window.Session!.Client.ItemAsync("series-1"));
            await Until(() => window.Current is DetailPage, 8); await Task.Delay(1200);
            return (DetailPage)window.Current!;
        }
        var page = await SeriesAsync();
        var (asked, open) = page.SyncSeasonForCheck(); await asked; await Task.Delay(200); var opens = open();
        window.Go("home"); await Until(() => window.Current is HomePage, 5);
        page = await SeriesAsync();
        // Answered as the page leaves, still drawn while it does.
        var answer = new TaskCompletionSource(); mock.Late = path => path == "Mira/subtitles/sync/kept" ? answer.Task : Task.CompletedTask;
        (asked, open) = page.SyncSeasonForCheck(); await Task.Delay(100); window.Go("home"); answer.SetResult();
        await asked; var over = open(); await Until(() => window.Current is HomePage, 5); await Task.Delay(300); over |= open();
        check(opens && !over && window.Current is HomePage, "« Synchroniser la saison » puis Retour : le menu ne s’ouvre pas sur la page suivante", $"sur la fiche {opens}, après Retour {over}");
        mock.Late = null; mock.Instead = null;
    }

    /// <summary>Jellyfin gone during a film: the display kept on for a while, then macOS's again, and kept again once the film goes on.</summary>
    private static async Task ScreenGivenBackAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        var kept = PlayerPage.ScreenKeptFor;
        try
        {
            await window.PlayAsync(await window.Session!.Client.ItemAsync("movie-2"), fromStart: true);
            var playing = await Until(() => window.Player is { IsFileLoaded: true } && Services.SleepGuard.Awake, 20);
            PlayerPage.ScreenKeptFor = TimeSpan.FromSeconds(3);
            mock.Instead = (_, _) => MockJellyfin.Silence();
            window.Player?.CutForCheck(); await Task.Delay(1500); var held = Services.SleepGuard.Awake;
            var given = await Until(() => !Services.SleepGuard.Awake, 6);
            mock.Instead = null;
            var back = await Until(() => Services.SleepGuard.Awake, 20);
            check(playing && held && given && back, "Jellyfin éteint pendant un film : l’écran rendu au Mac après un moment, repris avec le film", $"lecture {playing}, tenu au début {held}, rendu {given}, repris {back}");
        }
        finally { mock.Instead = null; PlayerPage.ScreenKeptFor = kept; await window.StopPlaybackAsync(); }
    }

    /// <summary>The disk refuses Mira's settings (full, no right to write): a film still ends whole, and it is said once.</summary>
    private static async Task DiskRefusedAsync(MainWindow window, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        // A folder where the file being written goes: refused to anyone, the checks' administrator on Linux too.
        var refused = Path.Combine(window.Profile.DirectoryPath, "settings.json.tmp");
        window.HideNotice();
        await window.PlayAsync(await window.Session!.Client.ItemAsync("movie-2"), fromStart: true); await Until(() => window.Player is { IsFileLoaded: true }, 20);
        Directory.CreateDirectory(refused); string? trouble = null; var again = "";
        try
        {
            try { await window.StopPlaybackAsync(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { trouble = ex.GetType().Name; }
            await Until(() => window.NoticeText is not null, 3); var said = window.NoticeText ?? "rien";
            check(trouble is null && window.Player is null && said == MainWindow.SettingsNotSavedText, "disque plein : le film se ferme en entier, Mira dit que les réglages ne sont pas enregistrés", $"{trouble ?? "sans erreur"}, « {said} »");
            window.HideNotice(); window.Profile.SaveSettings(window.Settings); await Task.Delay(300); again = window.NoticeText ?? "";
        }
        finally { Directory.Delete(refused); }
        check(again.Length == 0 && window.Profile.SaveSettings(window.Settings), "disque plein : dit une seule fois, puis enregistré dès qu’il y a de la place", again);

        var start = new StartRefused("/Users/alex/Library/Application Support/Mira"); start.Show(); await Task.Delay(500);
        capture(start, output, "29-finish-start-refused");
        check(start.GetVisualDescendants().OfType<Button>().Any(x => x.IsFocused) && start.Bounds.Height is > 150 and < 400, "dossier de Mira refusé : une fenêtre le dit, « Quitter » sous le clavier", $"{start.Bounds.Width:0} × {start.Bounds.Height:0}");
        start.Close();
    }

    /// <summary>Signing out while Jellyfin is silent or Home still loads, the menu bar with no library, and what is read of an account as it opens.</summary>
    private static async Task SignedOutAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        var connection = window.Session!.Connection;
        List<NativeMenuItem> Items() => [.. NativeMenu.GetMenu(window)!.Items.OfType<NativeMenuItem>().SelectMany(x => x.Menu?.Items.OfType<NativeMenuItem>() ?? [])];
        bool On(string name) => Items().First(x => x.Header == name).IsEnabled;
        string[] pages = [Lang.L("Accueil", "Home"), Lang.L("Films", "Movies"), Lang.L("Séries", "Shows"), Lang.L("Toute la bibliothèque", "Whole library"), Lang.L("Raccourcis clavier", "Keyboard Shortcuts")];
        var inside = pages.All(On);

        mock.Instead = (path, _) => path.StartsWith("Mira/home", StringComparison.Ordinal) ? MockJellyfin.Silence() : null; mock.Unreachable = true;
        await window.RefreshPagesAsync(fromServer: true); var offline = await Until(() => window.OfflineBadgeText is not null, 5);
        await window.SignOutAsync(); await Until(() => window.Login is not null, 5); await Task.Delay(300);
        check(offline && window.OfflineBadgeText is null, "déconnexion pendant que Jellyfin est muet : « Offline » part avec le compte", window.OfflineBadgeText ?? "rien");
        check(inside && pages.All(x => !On(x)), "menus du Mac : les pages grisées tant qu’aucun compte n’est ouvert", $"compte ouvert {inside}, sans : {string.Join(", ", pages.Where(On))}");
        check(window.Administrator is null, "déconnexion : le menu du profil ne garde rien du compte d’avant", $"administrateur {window.Administrator}");
        mock.Unreachable = false;

        // Read again at the opening of the account, the home not answering: nothing is said of it, then it is known once it does.
        await window.ActivateAsync(connection, mock); await Until(() => window.Current is HomePage, 10); await Task.Delay(1000);
        var known = window.AwayKnown; mock.Instead = null;
        await window.RefreshPagesAsync(fromServer: true);
        check(!known && await Until(() => window.AwayKnown && window.Administrator == true, 5), "compte ouvert : ce que le menu du profil dit est lu tout seul, et relu quand Jellyfin répond", $"su d’abord {known}, puis {window.AwayKnown}, administrateur {window.Administrator}");

        // Signed out while Home's answers are on their way.
        Exception? error = null; mock.SlowResume = TimeSpan.FromSeconds(1.5);
        await window.SignOutAsync(); await Until(() => window.Login is not null, 5);
        var opening = window.ActivateAsync(connection, mock); await Task.Delay(600); await window.SignOutAsync();
        try { await opening; } catch (Exception ex) { error = ex; }
        await Until(() => window.Login is not null, 5);
        check(error is null && window.Session is null, "déconnexion pendant que l’accueil charge : sans erreur", error?.ToString().Split('\n')[0] ?? "");
        mock.SlowResume = default;
        await window.ActivateAsync(connection, mock); await Until(() => window.Current is HomePage, 10);
    }
}
