using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The line of a series' seasons with an anime's list on it, as Windows' <c>CheckSeasonLineAsync</c> (« Droit aux
    /// épisodes », 2026-12-24), at ogsas's window and at Mira's smallest: each part at its place and none over another, the ▶
    /// on the season to go on with; nothing moves as the list and the rights come late, as another season is shown or as the
    /// counter is pressed; the list of a season never stays beside another; its « ⋮ »; a season the library lacks, a single one.
    /// </summary>
    private static async Task SeasonLineAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        const string what = "ligne des saisons : ";
        var before = mock.Lists; var (wide, high) = (window.Width, window.Height); var now = DateTimeOffset.Now;
        AnimeSiteState Site(string site, string name) => new(site, true, true, name, AnimeRules.Ten, Synced: now);
        AnimeOnTitle On(AnimeStatus status, int progress, int score, int episodes) => new(AnimeOnTitle.Linked, "k", 1,
            [new(AnimeSites.AniList, new(AnimeSites.AniList, 77, "The Last Mage", null, "TV", 2023, episodes, null, 8.8, 24, true, 1077), new(status, progress, score), AnimeRules.Ten)], AnimeSites.AniList);
        async Task Take(AnimeListsState state) { mock.Lists = state; await window.ReadAnimeListsAsync(); }
        await Take(new([Site(AnimeSites.AniList, "alex_watches"), new(AnimeSites.Mal, true, false)], new(), [], []));
        try
        {
            foreach (var (width, height, name) in new[] { (1347d, 851d, "his"), (960d, 600d, "small") })
            {
                var at = $" ({width:0} × {height:0})"; List<string> wrong = [];
                window.Go("home"); await Until(() => window.Current is HomePage, 5);
                window.Width = width; window.Height = height; await Task.Delay(400);
                mock.StartSeasonLine(); DetailPage.ForgetRightsForCheck(); window.Session!.Forget(); window.Session.ForgetVirtualEpisodes();
                // The list and the rights late: the counter stays where it is, « ⋮ » has its room from the start.
                mock.SlowTitle = TimeSpan.FromSeconds(2.5); mock.SlowRights = TimeSpan.FromSeconds(3.5); mock.ListTitles["line-1"] = On(AnimeStatus.Watching, 5, 0, 12);
                window.Open(new MediaItem { Id = "line-1", Name = "The Last Mage", Type = "Series" });
                if (!await Until(() => window.Current is DetailPage { TilesShown: > 0, DetailsRead: true }, 15) || window.Current is not DetailPage page) { capture(window, output, "31-season-line-" + name); check(false, what + "la fiche s’ouvre" + at, window.Current is DetailPage late ? $"{late.TilesShown} tuiles, fiche lue : {late.DetailsRead}, {window.NoticeText}" : $"{window.Current?.GetType().Name}"); continue; }
                // Its lines risen into place first.
                var line = page.SeasonLineForCheck; await Task.Delay(1200); page.UpdateLayout();
                Rect At(Control control) => control.TranslatePoint(default, line.Bar) is { } from ? new Rect(from, control.Bounds.Size) : default;
                Button Pill(int season) => line.Seasons.GetVisualDescendants().OfType<Button>().First(x => x.Tag is EpisodePage of && of.Season == season);
                Button? List() => line.List.IsVisible ? line.List.GetVisualDescendants().OfType<Button>().FirstOrDefault() : null;
                string Said() => List() is { } list ? AutomationProperties.GetName(list) ?? "" : "rien";
                bool Same(Rect a, Rect b) => Math.Abs(a.Right - b.Right) < .6 && Math.Abs(a.Top - b.Top) < .6;
                double Tile() => page.DrawnForCheck.Tile is { } tile && tile.TranslatePoint(default, page) is { } point ? point.Y + page.Scroll.Offset.Y : -1;
                void Placed(string when)
                {
                    page.UpdateLayout();
                    if (List() is not { } shown) { wrong.Add("pas de liste " + when); return; }
                    var (list, counter, more) = (At(shown), At(line.Counter), At(line.More)); var edge = line.Bar.Bounds.Width; var room = SeasonBar.GetRoom(line.Counter);
                    if (Math.Abs(line.Bar.Bounds.Height - SeasonLine.Height) > .5) wrong.Add($"{line.Bar.Bounds.Height:0} de haut {when}");
                    if (Math.Abs(more.Right - 11 - edge) > 1) wrong.Add($"« ⋮ » finit à {more.Right:0}, les vignettes à {edge:0} {when}");
                    if (Math.Abs(more.Left + 8 - SeasonLine.Gap - counter.Right) > 1) wrong.Add($"le compteur finit à {counter.Right:0}, « ⋮ » commence à {more.Left:0} {when}");
                    if (room < counter.Width - .5) wrong.Add($"le compteur fait {counter.Width:0} dans une place de {room:0} {when}");
                    if (Math.Abs(counter.Right - room - SeasonLine.Gap - (list.Right - 10)) > 1) wrong.Add($"la liste finit à {list.Right - 10:0}, la place du compteur commence à {counter.Right - room:0} {when}");
                    if (line.Seasons.IsVisible && At(line.Seasons).Right > list.Left + 10 - SeasonLine.Gap + 1) wrong.Add($"les saisons finissent à {At(line.Seasons).Right:0}, la liste commence à {list.Left + 10:0} {when}");
                }
                if (line.More.IsVisible || SeasonBar.GetAwaited(line.More) <= 0) wrong.Add("« ⋮ » ne garde pas sa place avant la réponse de Jellyfin");
                var counterAt = At(line.Counter); var row = Tile();
                if (!await Until(() => List() is not null, 6)) wrong.Add("la liste ne vient pas");
                if (!await Until(() => line.More.IsVisible, 6)) wrong.Add("« ⋮ » ne vient pas");
                await Task.Delay(500); mock.SlowTitle = mock.SlowRights = default; page.UpdateLayout();
                if (!Same(counterAt, At(line.Counter)) || Math.Abs(row - Tile()) > .5) wrong.Add($"la liste et les droits, venus après, bougent le compteur ou les épisodes ({counterAt} puis {At(line.Counter)}, {row:0} puis {Tile():0})");
                Placed("sur la saison à reprendre");
                if (Said() != MyList.Tab + " · " + MyList.Line(mock.ListTitles["line-1"].Main!)) wrong.Add($"VoiceOver dit « {Said()} »");
                var next = line.Seasons.GetVisualDescendants().OfType<Button>().Where(x => x.Tag is EpisodePage && AutomationProperties.GetName(x)?.EndsWith(EpisodeTiles.PillSaid("", true), StringComparison.Ordinal) == true).ToList();
                if (next is not [var only] || only != Pill(3)) wrong.Add("le ▶ n’est pas sur la saison 3 seule");
                var pill = Pill(3).TranslatePoint(default, line.Seasons) is { } left ? new Rect(left, Pill(3).Bounds.Size) : default;
                if (pill.Left < -.5 || pill.Right > line.Seasons.Bounds.Width + .5) wrong.Add($"la saison affichée est coupée : {pill} dans {line.Seasons.Bounds.Width:0}");
                async Task Look(string picture) { page.ShowEpisodesForCheck(height * .5); await Task.Delay(400); capture(window, output, picture); }
                await Look("31-season-line-" + name);

                // Another season: the list of this one goes at once, its room stays; the other's comes; back, it is there at once.
                var (counterBefore, moreBefore) = (At(line.Counter), At(line.More)); mock.SlowTitle = TimeSpan.FromSeconds(1); mock.ListTitles["line-1"] = On(AnimeStatus.Completed, 24, 90, 24);
                Tap(Pill(2)); await Task.Delay(150); page.UpdateLayout();
                if (List() is not null || SeasonBar.GetAwaited(line.List) <= 0) wrong.Add($"la liste de la saison 3 reste à côté de la saison 2 ({Said()})");
                if (!await Until(() => Said().Contains(AnimeRules.Name(AnimeStatus.Completed), StringComparison.Ordinal), 5)) wrong.Add($"la liste de la saison 2 ne vient pas ({Said()})");
                await Task.Delay(400); Placed("sur une saison pas vue ici"); await Look("31-season-line-" + name + "-other");
                if (!Same(counterBefore, At(line.Counter)) || !Same(moreBefore, At(line.More))) wrong.Add("le compteur ou « ⋮ » bouge d’une saison à l’autre");
                Tap(Pill(3)); await Task.Delay(60); page.UpdateLayout();
                if (!Said().Contains(AnimeRules.Name(AnimeStatus.Watching), StringComparison.Ordinal)) wrong.Add($"de retour sur la saison 3 : {Said()}");
                Tap(Pill(2)); await Task.Delay(200); mock.SlowTitle = default; page.UpdateLayout();

                // The counter pressed: « 24 episodes », then « All 24 watched », and nothing beside it moves.
                var parts = (At(line.List), At(line.Counter), At(line.More));
                if (AutomationProperties.GetHelpText(line.Counter) != EpisodeTiles.Counter(0, 24)) wrong.Add($"le compteur dit « {AutomationProperties.GetHelpText(line.Counter)} »");
                Tap(line.Counter);
                if (!await Until(() => AutomationProperties.GetHelpText(line.Counter) == EpisodeTiles.Counter(24, 24), 6)) wrong.Add("le compteur ne marque pas la saison vue");
                await Task.Delay(600); page.UpdateLayout();
                if (!Same(parts.Item1, At(line.List)) || !Same(parts.Item2, At(line.Counter)) || !Same(parts.Item3, At(line.More))) wrong.Add($"un clic sur le compteur bouge la ligne : {parts} puis {(At(line.List), At(line.Counter), At(line.More))}");
                Tap(line.Counter); await Until(() => AutomationProperties.GetHelpText(line.Counter) == EpisodeTiles.Counter(0, 24), 6);

                // Along it by the keyboard: the season, the list, the counter, « ⋮ »; ← and → among the seasons, ↓ to the episodes.
                Control?[] stops = [Pill(2), List(), line.Counter, line.More]; Control? on = stops[0]; on!.Focus(NavigationMethod.Tab);
                for (var i = 1; i < stops.Length; i++) { on = on is null ? null : KeyboardNavigationHandler.GetNext(on, NavigationDirection.Next) as Control; if (on != stops[i]) { wrong.Add($"Tab, {i} : {on?.GetType().Name} {(on is null ? "" : AutomationProperties.GetName(on))}"); break; } }
                Press(window, Avalonia.Input.Key.Right); await Task.Delay(50); var beside = window.FocusManager?.GetFocusedElement();
                if (beside != Pill(3)) wrong.Add("→ ne va pas à la saison suivante");
                Press(window, Avalonia.Input.Key.Down); await Task.Delay(50);
                if (page.DrawnForCheck.Tile is not { } first || window.FocusManager?.GetFocusedElement() is not Visual reached || !(reached == first || first.IsVisualAncestorOf(reached))) wrong.Add($"↓ ne va pas au premier épisode : {window.FocusManager?.GetFocusedElement()}");
                // On the couch: from a season to the next, then the list; ← from there comes back among the seasons.
                foreach (var (from, way, to) in new[] { (Pill(2), Mira.Core.CardGrid.Direction.Left, Pill(1)), (Pill(2), Mira.Core.CardGrid.Direction.Right, Pill(3)), (Pill(3), Mira.Core.CardGrid.Direction.Right, List()) })
                {
                    from.Focus(NavigationMethod.Tab); window.Move(way); await Task.Delay(50);
                    if (window.FocusManager?.GetFocusedElement() is not Control got || got != to) wrong.Add($"mode canapé, {way} depuis {AutomationProperties.GetName(from)} : {(window.FocusManager?.GetFocusedElement() is Control other ? AutomationProperties.GetName(other) : "rien")}");
                }

                // Its « ⋮ »: what it is about, its sync, its subtitles.
                string[] holds = [EpisodeTiles.SeasonFacts(page.Episodes, (EpisodePage)Pill(2).Tag!, page.SizesForCheck), SeasonSubtitleSync.Heading(2), SeasonSubtitles.ButtonName(2)];
                if (!page.SeasonMenuForCheck.SequenceEqual(holds)) wrong.Add("« ⋮ » : " + string.Join(" | ", page.SeasonMenuForCheck));
                Tap(line.More); await Task.Delay(500); capture(window, output, "31-season-line-" + name + "-more");
                page.CloseSeasonMenuForCheck(); await Task.Delay(200);

                // The words too long are cut, whole in their bubble; not on the list, added from here; a season the library lacks: nothing of a season.
                mock.ListTitles["line-1"] = On(AnimeStatus.Watching, 0, 0, 24) with { State = AnimeOnTitle.Unsure, Sites = null }; await window.ReadAnimeListsAsync();
                if (!await Until(() => Said() == AnimeText.Which(2), 5)) wrong.Add($"saison incertaine : {Said()}");
                Placed("sur une saison incertaine"); await Look("31-season-line-" + name + "-unsure");
                Tap(Pill(1)); await Task.Delay(300); page.UpdateLayout();
                if (List() is not null || line.Counter.IsVisible || line.More.IsVisible) wrong.Add("une saison absente a une liste, un compteur ou un « ⋮ »");
                await Look("31-season-line-" + name + "-absent");
                check(wrong.Count == 0, what + "chaque chose à sa place, rien ne bouge" + at, string.Join(" ; ", wrong));
            }
            // A single season: its title in place of the pills.
            mock.ListTitles["series-1"] = On(AnimeStatus.Watching, 7, 80, 12); window.Go("home"); window.Open(await window.Session!.ItemAsync("series-1"));
            var single = await Until(() => window.Current is DetailPage { TilesShown: > 0, AnimeLineShown: not null }, 15);
            await Task.Delay(400);
            var title = (window.Current as DetailPage)?.SeasonLineForCheck.Title;
            check(single && title is { IsEffectivelyVisible: true } && title.Text == EpisodeTiles.Heading(0, 3), what + "une seule saison a son titre", title?.Text ?? "absent");
            if (window.Current is DetailPage one) { one.ShowEpisodesForCheck(300); await Task.Delay(300); capture(window, output, "31-season-line-single"); }
        }
        finally
        {
            mock.SlowTitle = mock.SlowRights = default; mock.StartSeasonLine(over: true); window.Session?.ForgetVirtualEpisodes(); mock.ListTitles.Clear(); window.Width = wide; window.Height = high;
            await Take(before); window.Go("home"); await Until(() => window.Current is HomePage, 5);
        }

        static void Tap(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}
