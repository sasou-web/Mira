using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The seasons still downloading in their series, as Windows' <c>CheckArrivingGalleryAsync</c> (« Dans les pastilles »,
    /// 2026-12-24): one card a series in Séries; on its page, at ogsas's window and at Mira's smallest, the pills, the line and
    /// the tiles in every state; more of a download makes no tile again; « Resume » asks for what it says; a series the library
    /// doesn't have, then in it.
    /// </summary>
    private static async Task ArrivingAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        const string what = "saisons en route : ", S2 = "a1", S3 = "a2", New = "a3";
        var (wide, high) = (window.Width, window.Height);
        static string Said(TextBlock text) => text.Inlines is { Count: > 0 } parts ? string.Concat(parts.OfType<Avalonia.Controls.Documents.Run>().Select(x => x.Text)) : text.Text ?? "";
        static string Words(Visual root) => string.Join(" | ", root.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible).Select(Said).Where(x => x.Length > 0));
        static void Tap(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        List<RelayEpisode> Files(int season, int count, int ready, int going) => [.. Enumerable.Range(1, count).Select(x => new RelayEpisode(season, x, x <= ready ? 100 : x == ready + 1 ? going : 0))];
        RelayDownload Second(string status, int progress) => new(S2, "Paper.Lanterns.S02.1080p.BluRay.x265-MIRA", status, progress, status == "downloading" ? 7_000_000 : 0, 12, 82_700_000_000, 0, status == "downloading" ? 10_200 : null, status == "failed" ? "no one is sharing it" : null, Files(2, 23, 3, 40));
        RelayDownload Third(int progress, int going) => new(S3, "Paper.Lanterns.S03.1080p.WEB-DL.x265-MIRA", "downloading", progress, 24_000_000, 30, 53_200_000_000, 0, 900, null, Files(3, 12, 4, going));
        var unseen = new RelayDownload(New, "Harbour.Lights.S01.1080p.WEB-DL.x265-MIRA", "downloading", 12, 19_000_000, 20, 41_000_000_000, 0, 1_860, null, Files(1, 28, 3, 62));
        try
        {
            // Séries: one card for its two seasons, one for the series the library doesn't have.
            mock.Coming = [Second("downloading", 11), Third(37, 27), unseen]; window.Session!.Forget(); window.Session.ForgetVirtualEpisodes();
            window.Go("home"); await Until(() => window.Current is HomePage, 5); window.Go("Series");
            List<string> wrong = [];
            if (!await Until(() => window.Current is BrowsePage { Items: var items } && items.Count(x => x.Coming is not null) == 2 && items.Any(x => x.Name == "Harbour Lights"), 10) || window.Current is not BrowsePage grid)
            { check(false, what + "les cartes de Séries", window.Current is BrowsePage shown ? string.Join(", ", shown.Items.Select(x => x.Name)) : $"{window.Current}"); return; }
            await Task.Delay(700); grid.UpdateLayout();
            Button? Card(string name) => grid.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.Classes.Contains("card") && AutomationProperties.GetName(x)?.Contains(name, StringComparison.Ordinal) == true);
            var show = window.Arrivals.Shows.First(x => x.Series is not null);
            if (grid.Items.Count(x => x.Name == "Paper Lanterns") != 1) wrong.Add("plusieurs cartes d’une série");
            if (Card("Paper Lanterns") is not { } its || !Words(its).Contains(show.Pill, StringComparison.Ordinal) || !Words(its).Contains(show.Line, StringComparison.Ordinal)) wrong.Add("sa carte ne dit pas ce qui arrive : " + (Card("Paper Lanterns") is { } bad ? Words(bad) : "absente"));
            if (!Words(grid).Contains(ArrivingShows.CountLine(window.Arrivals.Shows), StringComparison.Ordinal)) wrong.Add("le nombre de titres ne le dit pas");
            capture(window, output, "33-arriving-grid"); check(wrong.Count == 0, what + "une affiche par série", string.Join(" ; ", wrong));

            // A library with nothing but a title on its way isn't empty; it is once that one is gone, and says so (2026-12-27).
            wrong = []; mock.Coming = [unseen]; mock.Instead = (path, query) => path == "Items" && query["includeItemTypes"] == "Series" && query["fields"] != "ProviderIds,OriginalTitle" ? MockJellyfin.Nothing() : null;
            window.Session.Forget(); window.Arrivals.Clear(); window.Go("home"); await Until(() => window.Current is HomePage, 5); window.Go("Series");
            if (!await Until(() => window.Current is BrowsePage { Items.Count: 0, Empty.IsVisible: true }, 10) || window.Current is not BrowsePage lone) wrong.Add("la bibliothèque n’est pas vide : " + string.Join(", ", (window.Current as BrowsePage)?.Items.Select(x => x.Name) ?? []));
            else
            {
                await lone.ArrivingForCheck();
                if (lone.Items is not [{ Name: "Harbour Lights" }]) wrong.Add("sa carte n’est pas seule : " + string.Join(", ", lone.Items.Select(x => x.Name)));
                if (lone.Empty.IsVisible) wrong.Add("« rien à afficher » sous la carte de ce qui arrive");
                mock.Coming = []; window.Arrivals.Forget(New); await lone.ArrivingForCheck();
                if (lone.Items.Count > 0 || !lone.Empty.IsVisible || string.IsNullOrEmpty(lone.Empty.Title)) wrong.Add($"annulé, la page reste muette ({lone.Items.Count} titres, « {lone.Empty.Title} »)");
                capture(window, output, "33-arriving-none");
                mock.Coming = [unseen]; await lone.ArrivingForCheck();
                if (lone.Items.Count != 1 || lone.Empty.IsVisible) wrong.Add("repris, le message reste sous sa carte");
            }
            mock.Instead = null; check(wrong.Count == 0, what + "une bibliothèque où rien d’autre n’arrive", string.Join(" ; ", wrong));

            foreach (var (width, height, name) in new[] { (1347d, 851d, "his"), (960d, 600d, "small") })
            {
                var at = $" ({width:0} × {height:0})"; wrong = [];
                window.Width = width; window.Height = height; mock.Coming = [Second("downloading", 11), Third(37, 27)]; window.Session.Forget();
                window.Go("home"); await Until(() => window.Current is HomePage, 5); window.Open(new MediaItem { Id = "lanterns-1", Name = "Paper Lanterns", Type = "Series", ProductionYear = 2020 });
                if (!await Until(() => window.Current is DetailPage { TilesShown: > 0, DetailsRead: true, ComingForCheck.Count: 2 }, 15) || window.Current is not DetailPage page) { capture(window, output, "33-arriving-" + name); check(false, what + "la fiche" + at, $"{(window.Current as DetailPage)?.ComingForCheck.Count} saisons"); continue; }
                await Task.Delay(1200); page.UpdateLayout();
                var line = page.SeasonLineForCheck; var side = page.ComingLineForCheck;
                Button Pill(int season) => line.Seasons.GetVisualDescendants().OfType<Button>().First(x => x.Tag is EpisodePage of && of.Season == season);
                Rect At(Control control) => control.TranslatePoint(default, line.Bar) is { } from ? new Rect(from, control.Bounds.Size) : default;
                async Task Tell(params RelayDownload[] downloads) { mock.Coming = [.. downloads]; await page.LookForCheck(); await Task.Delay(100); page.UpdateLayout(); }
                async Task Look(string picture) { page.ShowEpisodesForCheck(height * .6); await Task.Delay(400); capture(window, output, "33-arriving-" + name + picture); }
                if (!Words(Pill(2)).EndsWith(page.ComingForCheck[2].Pill, StringComparison.Ordinal) || !Words(Pill(3)).EndsWith(page.ComingForCheck[3].Pill, StringComparison.Ordinal) || Words(Pill(1)).Contains('%')) wrong.Add("les pastilles disent " + Words(line.Seasons));
                if (side.IsVisible || !line.Counter.IsVisible) wrong.Add("la saison 1 a perdu son compteur");
                capture(window, output, "33-arriving-" + name + "-open");

                Tap(Pill(3)); await Task.Delay(400); page.UpdateLayout();
                var words = page.ComingForCheck[3].Words;
                if (page.TilesShown != 12 || line.Counter.IsVisible || !line.More.IsVisible || Words(side) != $"{words.Main}  ·  {words.More}") wrong.Add($"la saison 3 a {page.TilesShown} vignettes et dit « {Words(side)} »");
                var (said, more) = (At(side), At(line.More));
                if (said.Left < At(line.Seasons).Right || said.Right > more.Left + 9 || Math.Abs(more.Right - 11 - line.Bar.Bounds.Width) > 1 || Math.Abs(line.Bar.Bounds.Height - SeasonLine.Height) > .5) wrong.Add($"la ligne passe sur une autre partie : {At(line.Seasons)} {said} {more} dans {line.Bar.Bounds}");
                await Look("-season");

                // More of it came: the same tiles, only their words.
                var tiles = page.TilesForCheck; await Tell(Second("downloading", 12), Third(41, 90));
                if (!tiles.SequenceEqual(page.TilesForCheck) || !Words(tiles[4]).Contains(Lang.L("90 %", "90%"), StringComparison.Ordinal)) wrong.Add("la suite de la saison 3 refait ses vignettes, ou dit " + Words(tiles[4]));

                // All of it came: the share checked and the time the check still needs, on the same tiles.
                await Tell(Second("downloading", 12), Third(100, 60) with { Speed = 0, Checked = 30 }); words = page.ComingForCheck[3].Words;
                if (!tiles.SequenceEqual(page.TilesForCheck) || !Words(Pill(3)).EndsWith(Lang.L("30 %", "30%"), StringComparison.Ordinal) || Words(side) != $"{words.Main}  ·  {words.More}" || !words.More.StartsWith(Lang.L("vérification, ", "checking, "), StringComparison.Ordinal)) wrong.Add($"la vérification dit « {Words(side)} », sa pastille « {Words(Pill(3))} »");
                (said, more) = (At(side), At(line.More));
                if (said.Left < At(line.Seasons).Right || said.Right > more.Left + 9) wrong.Add($"la vérification passe sur une autre partie : {At(line.Seasons)} {said} {more}");
                await Look("-checking");

                Tap(Pill(2)); await Task.Delay(300);
                foreach (var status in new[] { "queued", "paused", "failed" })
                {
                    await Tell(Second(status, 11), Third(41, 90)); var now = page.ComingForCheck[2];
                    if (!Words(side).StartsWith(now.Words.Main, StringComparison.Ordinal) || !Words(Pill(2)).EndsWith(now.Pill, StringComparison.Ordinal)) wrong.Add($"{status} dit « {Words(side)} », sa pastille « {Words(Pill(2))} »");
                    if (side.GetVisualDescendants().OfType<Button>().Any() != status is "paused" or "failed") wrong.Add(status + " a un bouton de trop, ou aucun");
                    await Look("-" + status);
                }
                await Tell(Second("paused", 11), Third(41, 90)); lock (mock.ComingAsked) mock.ComingAsked.Clear();
                if (side.GetVisualDescendants().OfType<Button>().FirstOrDefault() is { } resume) Tap(resume);
                if (!await Until(() => page.ComingForCheck[2].Stage == ArrivingStage.Downloading, 3) || !mock.ComingAsked.SequenceEqual(["resume " + S2])) wrong.Add("« Resume » demande " + string.Join(", ", mock.ComingAsked));
                var holds = new[] { page.ComingForCheck[2].Facts, page.ComingForCheck[2].Control!.Value.Label, Lang.L("Voir dans Téléchargements", "Show in Downloads") };
                if (!page.SeasonMenuForCheck.SequenceEqual(holds)) wrong.Add("« ⋮ » : " + string.Join(" | ", page.SeasonMenuForCheck));
                check(wrong.Count == 0, what + "les saisons dans la fiche" + at, string.Join(" ; ", wrong));
            }

            // The whole page of a series the library doesn't have, from its card; then Jellyfin has it.
            wrong = []; window.Width = 1347; window.Height = 851; mock.Coming = [unseen]; lock (mock.ComingAsked) mock.ComingAsked.Clear();
            await window.Arrivals.ReadAsync(window.Session.Client, await window.Session.Client.TorLinkStatusAsync(), CancellationToken.None);
            window.Open(ArrivingShows.Card(window.Arrivals.Shows[0]));
            if (!await Until(() => window.Current is DetailPage { TilesShown: 28 }, 10) || window.Current is not DetailPage alone) { check(false, what + "une série que la bibliothèque n’a pas", $"{(window.Current as DetailPage)?.TilesShown} vignettes"); return; }
            await Task.Delay(1500); alone.UpdateLayout(); var front = alone.FrontForCheck;
            capture(window, output, "33-arriving-unseen");
            if (!Words(front.Play).Contains("S01 E01", StringComparison.Ordinal) || !front.Play.IsEnabled) wrong.Add("Lecture dit " + Words(front.Play));
            if (front.Favorite.IsVisible || alone.MenuForCheck.Count != 1) wrong.Add("on peut la marquer, ou son « ⋮ » a " + string.Join(" | ", alone.MenuForCheck));
            if (alone.SeasonLineForCheck.Title.Text != alone.ComingForCheck[1].Heading || front.Facts.Text?.Contains("2023", StringComparison.Ordinal) != true) wrong.Add($"elle dit « {alone.SeasonLineForCheck.Title.Text} », « {front.Facts.Text} »");
            if (mock.ComingAsked.Count > 0) wrong.Add("Jellyfin est interrogé sur un titre qu’il n’a pas : " + string.Join(", ", mock.ComingAsked));
            mock.HarbourPlaced = true; mock.Coming = [unseen with { Status = "completed", Progress = 100 }]; await alone.LookForCheck();
            // Read again only every few seconds while it is placed.
            if (!await Until(() => { _ = alone.LookForCheck(); return alone.Item.Id == "harbour-1" && alone.FrontForCheck.Favorite.IsVisible && alone.TilesShown > 0; }, 25)) wrong.Add($"la fiche ne devient pas celle de Jellyfin ({alone.Item.Id}, {alone.TilesShown} vignettes)");
            await Task.Delay(800); capture(window, output, "33-arriving-placed");
            check(wrong.Count == 0, what + "une série que la bibliothèque n’a pas", string.Join(" ; ", wrong));
        }
        finally
        {
            mock.Coming = null; mock.HarbourPlaced = false; window.Arrivals.Clear(); window.Session?.Forget(); window.Session?.ForgetVirtualEpisodes(); window.Width = wide; window.Height = high;
            window.Go("home"); await Until(() => window.Current is HomePage, 5);
        }
    }
}
