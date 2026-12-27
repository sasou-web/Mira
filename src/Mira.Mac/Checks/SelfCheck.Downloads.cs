using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The Downloads page at rest (« En images », 2026-12-24), each state at three sizes: the queue only with a line, whole
    /// wide pictures and one row of posters, « Search » only with words, where the server PC stands on one line; then the
    /// window of « Search name… » and the arrows of couch mode from a series to its « ⋮ ».
    /// </summary>
    private static async Task CheckDownloadsAtRestAsync(MainWindow window, DownloadsPage downloads, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        var (wide, high) = (window.Width, window.Height);
        async Task State(string server) { mock.DownloadsState = server; await downloads.RefreshAsync(); await Until(() => downloads.RestLayout.Follows.All(x => x.Pictured), 4); await Task.Delay(300); }
        foreach (var (width, height, name) in new[] { (1347d, 851d, "07a-downloads-quiet"), (960d, 600d, "07a-downloads-quiet-small"), (1900d, 1000d, "07a-downloads-quiet-large") })
        {
            window.Width = width; window.Height = height; await Task.Delay(300);
            await State("rest");
            var rest = downloads.RestLayout; var page = rest.Follows.Count > 0 ? rest.Follows[0].FindAncestorOfType<CardRow>()!.Bounds.Width : 0;
            var (columns, card) = RemoteBoard.FollowRow(page);
            var last = columns * (card + RemoteBoard.FollowGap) - RemoteBoard.FollowGap;
            check(!rest.Queue && rest.Follows.Count == 5 && rest.Follows.All(x => x.Pictured && Math.Abs(x.Bounds.Width - card) < 1) && last <= page + 1 && last > page - columns && rest.Posters == 2 * columns && rest.PosterRows == 1 && !rest.Line && rest.Next.Length > 0,
                $"téléchargements : rien en cours, des images entières et une rangée d’affiches ({width:0})", $"page {page:0} px, {columns} images de {card:0} jusqu’à {last:0}, {rest.Posters} affiches sur {rest.PosterRows} rangée(s), « {rest.Head} », « {rest.Next} », {rest.Follows.Count(x => x.Pictured)} images reçues");
            var bare = downloads.SearchLayout;
            check(!bare.Search && bare.Add, $"téléchargements : « Chercher » seulement avec du texte, « + » toujours là ({width:0})", "");
            capture(window, output, name);
        }
        window.Width = 1347; window.Height = 851; await Task.Delay(300);
        await State("closed");
        var closed = downloads.RestLayout;
        check(!downloads.Ready && closed.Head.StartsWith("SALON-PC ", StringComparison.Ordinal) && closed.Next.Length == 0 && !closed.Line && !closed.Queue, "téléchargements : Mira fermé là-bas, dit en une ligne", closed.Head);
        capture(window, output, "07a-downloads-closed");
        await State("never");
        var never = downloads.RestLayout;
        check(!downloads.Ready && never.Posters == 0 && !never.Queue && downloads.ResultsHint.Shown, "téléchargements : Mira jamais ouvert là-bas, la page dit quoi faire", never.Head);
        capture(window, output, "07a-downloads-never");
        // Received whole, its pieces still checked: how far and how long, never a still « 100 % » when the server PC says it.
        await State("coming");
        var playing = downloads.QueueSeenForCheck.Count(x => x.Contains(DownloadPlays.Play, StringComparison.Ordinal));
        await State("checking");
        var still = downloads.QueueSeenForCheck.Count(x => x.Contains(DownloadPlays.Play, StringComparison.Ordinal));
        check(playing == 2 && still == 2, "téléchargements : « Lire » reste sur la ligne pendant la vérification (ce qui est vérifié se lit)", $"{playing} puis {still}");
        var lines = downloads.QueueLinesForCheck;
        check(lines is [{ Bar: > .299 and < .301 } first, { Bar: > .999 } second] && first.Words == Lang.L("30 % | 53 Go | Vérification… | reste 1 h 05 | ", "30% | 53 GB | Checking… | 1 hr 5 min left | ") && second.Words == Lang.L("100 % | 83 Go | Vérification… |  | ", "100% | 83 GB | Checking… |  | "),
            "téléchargements : tout est reçu, la ligne dit où en est la vérification et le temps restant", string.Join(" ; ", lines.Select(x => $"« {x.Words} » barre {x.Bar:0.00}")));
        capture(window, output, "07a-downloads-checking");
        var seasons = downloads.QueueEpisodesForCheck;
        check(seasons is { Lines: 2, Cut.Count: 0 }, "téléchargements : une série que « Lire » accompagne garde sa saison dans son nom", $"{seasons.Lines} lignes ; {string.Join(" ; ", seasons.Cut)}");
        window.Width = 960; window.Height = 600; await Task.Delay(400);
        var seen = downloads.QueueSeenForCheck;
        check(seen.Count == 2 && seen[0].Contains(Lang.L("30 % | Vérification… | reste 1 h 05", "30% | Checking… | 1 hr 5 min left"), StringComparison.Ordinal), "téléchargements : le temps restant se lit dans une petite fenêtre aussi", string.Join(" ; ", seen));
        capture(window, output, "07a-downloads-checking-small");
        check(downloads.QueueCutForCheck.Count == 0 && seen[1].Contains(Lang.L("100 %", "100%"), StringComparison.Ordinal), "téléchargements : « 100 % » se lit en entier dans une petite fenêtre", $"coupé : {string.Join(" ; ", downloads.QueueCutForCheck)}");
        // A queue of one series: which episode is what tells its lines apart, and how it goes is said whole, at rest and beside a search.
        var hidden = new List<string>(); var cutHere = new List<string>(); var named = new List<int>();
        void Read(string where) { var (lines, cut) = downloads.QueueEpisodesForCheck; named.Add(lines); hidden.AddRange(cut.Select(x => $"{where} : {x}")); cutHere.AddRange(downloads.QueueCutForCheck.Select(x => $"{where} : {x}")); }
        await State("episodes");
        foreach (var (width, height) in new[] { (1347d, 851d), (960d, 600d) })
        {
            window.Width = width; window.Height = height; await Task.Delay(400); Read($"{width:0}"); capture(window, output, $"07a-downloads-episodes-{width:0}");
        }
        await downloads.SearchAsync("Brume basse"); await Task.Delay(300);
        foreach (var (width, height) in new[] { (960d, 600d), (1152d, 676d), (1440d, 900d) })
        {
            window.Width = width; window.Height = height; await Task.Delay(400); Read($"{width:0}, à côté d’une recherche"); capture(window, output, $"07a-downloads-episodes-beside-{width:0}");
        }
        downloads.ClearForCheck(); await Task.Delay(300);
        check(hidden.Count == 0 && named.All(x => x == 4), "téléchargements : dans une file d’une même série, chaque ligne dit son épisode ou sa saison", $"{string.Join(", ", named)} lignes ; {string.Join(" ; ", hidden)}");
        check(cutHere.Count == 0, "téléchargements : le débit, le temps restant et l’état de chaque ligne se lisent en entier", string.Join(" ; ", cutHere));
        window.Width = 1347; window.Height = 851; await Task.Delay(300);
        // « Search name… », a small window under the series; Escape gives the keyboard back.
        await State("rest");
        if (downloads.RestLayout.Follows is [var one, ..])
        {
            downloads.SearchNameForCheck(one);
            var opened = await Until(() => AnimeMenu.IsOpen && AnimeMenu.ContentForCheck?.GetVisualDescendants().OfType<TextBox>().Any(x => x.IsFocused) == true, 4);
            check(opened, "téléchargements : « Nom cherché… » s’ouvre sous la série, prêt à écrire", "");
            await Task.Delay(400); ScreenColour(Path.Combine(output, "07a-downloads-name-screen.png"));
            AnimeMenu.Close(); await Task.Delay(300);
            // Couch mode's arrows: ↓ from a series to its « ⋮ », ← back, → the next series.
            one.Card.Focus(Avalonia.Input.NavigationMethod.Directional); await Task.Delay(100);
            window.Move(Core.CardGrid.Direction.Down); var more = one.More.IsFocused && one.More.Opacity == 1;
            window.Move(Core.CardGrid.Direction.Left); var back = one.Card.IsFocused;
            window.Move(Core.CardGrid.Direction.Right); var next = downloads.RestLayout.Follows[1].Card.IsFocused;
            check(more && back && next, "téléchargements : aux flèches, d’une série à son « ⋮ », retour, puis la suivante", $"⋮ {more}, retour {back}, suivante {next}");
        }
        // Nothing coming as a search starts: the results over the whole page; what comes since is said over them.
        mock.DownloadsState = "rest"; await downloads.RefreshAsync(); await downloads.SearchAsync("Brume basse"); await Task.Delay(300);
        var alone = downloads.SearchLayout; capture(window, output, "07-downloads-alone");
        mock.DownloadsState = ""; await downloads.RefreshAsync(); await Task.Delay(300);
        var since = downloads.SearchLayout; capture(window, output, "07-downloads-since");
        downloads.QueueBesideForCheck(); await Task.Delay(300);
        var asked = downloads.SearchLayout; var cutAside = downloads.QueueCutForCheck;
        check(alone is { Beside: false, Queue: "", Search: true } && since is { Beside: false, Queue.Length: > 0 } && Math.Abs(since.Across - alone.Across) < 1 && asked is { Beside: true, Queue: "" } && asked.Across < alone.Across - 200,
            "téléchargements : une recherche sans rien en cours prend toute la page, la file vient à la demande", $"{alone.Across:0} px, puis « {since.Queue} » {since.Across:0} px, puis {asked.Across:0} px et la file");
        window.Width = 960; window.Height = 600; await Task.Delay(300);
        var fold = downloads.PlacedFoldForCheck("15"); capture(window, output, "07-downloads-beside-small");
        cutAside.AddRange(downloads.QueueCutForCheck);
        check(cutAside.Count == 0, "téléchargements : à côté d’une recherche, ce que fait la file se lit en entier, dans une grande et une petite fenêtre", $"coupé : {string.Join(" ; ", cutAside)}");
        check(fold.Whole, "téléchargements : à côté d’une recherche dans la plus petite fenêtre, le nombre de titres rangés est entier", $"une ligne de {fold.Wide:0} px");
        check(fold.Named, "téléchargements : à côté d’une recherche dans la plus petite fenêtre, le titre de ce qui est rangé se lit en entier, à côté d’un nombre à trois chiffres", $"« {fold.Title} »");
        downloads.ClearForCheck();
        window.Width = wide; window.Height = high; await State("");
        await Until(() => downloads.RestLayout.Queue, 5); await Task.Delay(300);
    }
}
