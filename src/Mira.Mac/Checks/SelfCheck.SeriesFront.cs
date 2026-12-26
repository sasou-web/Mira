using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// A series' first screen (« Droit aux épisodes », 2026-12-24), as Windows' <c>CheckSeriesFrontAsync</c>, at ogsas's
    /// window, at Mira's smallest and at a usual one: its first row of episodes whole, to its date, as the page opens;
    /// everything where SeriesFront puts it; nothing moves as its logo, its list and its rights come late; its summary on two
    /// lines, « Read more » (<see cref="SummaryCardAsync"/>); its facts and its summary readable over a white picture; a long
    /// name without a logo; what its « ⋮ » holds.
    /// </summary>
    private static async Task SeriesFrontAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        const string what = "fiche d’une série, premier écran : ";
        const string summary = "Decades after her party brought peace to the land, the last mage of the old kingdom sets out again on the road they once took together. On the way she meets the people her friends left behind, and learns what the years she never counted meant to them. A quiet journey to the north, one village at a time, with a student who has everything to learn and a promise made long ago to keep.";
        var before = mock.Lists; var (wide, high) = (window.Width, window.Height); string more = Lang.L("Lire la suite", "Read more");
        mock.Lists = new([new(AnimeSites.AniList, true, true, "alex_watches", AnimeRules.Ten, Synced: DateTimeOffset.Now), new(AnimeSites.Mal, true, false)], new(), [], []); await window.ReadAnimeListsAsync();
        mock.ListTitles["line-1"] = new(AnimeOnTitle.Linked, "k", 1, [new(AnimeSites.AniList, new(AnimeSites.AniList, 77, "The Last Mage", null, "TV", 2023, 12, null, 8.8, 24, true, 1077), new(AnimeStatus.Watching, 7, 0), AnimeRules.Ten)], AnimeSites.AniList);
        async Task<DetailPage?> Open(double width, double height, (string, string, string?) front)
        {
            window.Go("home"); await Until(() => window.Current is HomePage, 5); window.Width = width; window.Height = height; await Task.Delay(300);
            mock.LineFront = front; mock.StartSeasonLine(); DetailPage.ForgetRightsForCheck(); window.Session!.Forget(); window.Session.ForgetVirtualEpisodes();
            window.Open(new MediaItem { Id = "line-1", Name = front.Item1, Type = "Series" });
            if (!await Until(() => window.Current is DetailPage { TilesShown: > 0, DetailsRead: true }, 15) || window.Current is not DetailPage page) return null;
            // Its lines risen into place first, later on a busy machine.
            await Task.Delay(1000); var still = 0; double was = -1;
            for (var i = 0; i < 60 && still < 4; i++) { await Task.Delay(80); page.UpdateLayout(); var now = At(page, page.FrontForCheck.Facts).Top; still = Math.Abs(now - was) < .1 ? still + 1 : 0; was = now; }
            return page;
        }
        Rect At(DetailPage page, Control? control) => control?.TranslatePoint(default, page) is { } from ? new Rect(from.X, from.Y + page.Scroll.Offset.Y, control.Bounds.Width, control.Bounds.Height) : default;
        Dictionary<string, double> Places(DetailPage page)
        {
            var front = page.FrontForCheck;
            return new() { ["la place du logo"] = At(page, front.Title).Bottom, ["les infos"] = At(page, front.Facts).Top, ["le résumé"] = At(page, front.Summary).Top, ["Lecture"] = At(page, front.Play).Bottom, ["♥"] = At(page, front.Favorite).Left, ["les saisons"] = At(page, front.Line).Top, ["les épisodes"] = At(page, front.Picture).Top, ["l’image"] = At(page, front.Hero).Bottom };
        }
        try
        {
            foreach (var (width, height, name) in new[] { (1347d, 851d, "his"), (960d, 600d, "small"), (1440d, 900d, "usual") })
            {
                var at = $" ({width:0} × {height:0})"; List<string> wrong = [];
                mock.SlowTitle = TimeSpan.FromSeconds(2.5); mock.SlowRights = TimeSpan.FromSeconds(3.5);
                if (await Open(width, height, ("The Last Mage", summary, null)) is not { } page) { check(false, what + "la fiche s’ouvre" + at, window.Current?.GetType().Name ?? ""); continue; }
                void Still(Dictionary<string, double> was, string when) { page.UpdateLayout(); foreach (var (line, now) in Places(page)) if (was.TryGetValue(line, out var then) && Math.Abs(now - then) > .6) wrong.Add($"{line} passe de {then:0.#} à {now:0.#} {when}"); }
                Placed(page, wrong, "à l’ouverture");
                var front = page.FrontForCheck; string Said() => string.Concat(front.Summary.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(x => x.Text));
                if (front.Facts.Text != SeriesFront.Facts(page.Item) || front.Facts.Text!.Contains(Lang.L("saison", "season"), StringComparison.Ordinal)) wrong.Add($"les infos disent « {front.Facts.Text} »");
                if (Math.Abs(front.Summary.Bounds.Height - 52) > 1 || front.More is null || !Said().EndsWith("… " + more.Replace(' ', '\u00A0'), StringComparison.Ordinal)) wrong.Add($"le résumé fait {front.Summary.Bounds.Height:0.#} de haut et se lit « {Said()} »");
                if (AutomationProperties.GetName(front.Summary) != summary) wrong.Add("VoiceOver n’entend pas tout le résumé");
                // The list, the rights, a logo as wide as they come, after the page.
                var was = Places(page);
                if (!await Until(() => page.SeasonLineForCheck.List.IsVisible && page.SeasonLineForCheck.More.IsVisible, 8)) wrong.Add("la liste ou les droits ne viennent pas");
                await Until(() => page.MenuForCheck.Contains(Lang.L("Suivre…", "Follow…")), 8); await Task.Delay(300); mock.SlowTitle = mock.SlowRights = default; Still(was, "quand la liste et les droits arrivent");
                was.Remove("la place du logo"); page.ShowLogoForCheck(Plain(1040, 260, Color.FromRgb(0xF2, 0xF2, 0xF2))); await Task.Delay(100); Still(was, "quand le logo arrive");
                Placed(page, wrong, "avec un logo"); capture(window, output, "31-series-front-" + name);
                if (page.CopyForCheck.Length == 0) wrong.Add("« tes fichiers » est vide");

                await SummaryCardAsync(window, page, "avec un logo", false, wrong, name == "usual" ? null : () => capture(window, output, "31-summary-card-" + name));

                // A white picture: the shade is dosed for it, and what is drawn under the facts and the summary keeps 4.5:1 with their grey.
                page.ShowBackdropForCheck(Plain(960, 540, Colors.White)); await Task.Delay(900 + Motion.Banner); var ratio = Contrast(page);
                if (ratio < 4.5) wrong.Add($"sur une image blanche, le texte a {ratio:0.0}:1 (ombre à {front.Shade.Opacity:0.00})");
                if (name != "usual") capture(window, output, "31-series-front-white-" + name);
                if (name == "his") await SummaryCardAsync(window, page, "sur une image blanche", false, wrong, () => capture(window, output, "31-summary-card-white"));
                check(wrong.Count == 0, what + "la première rangée entière, rien ne bouge" + at, wrong.Count == 0 ? $"{ratio:0.0}:1 sur une image blanche" : string.Join(" ; ", wrong));
            }

            // Without a logo: a long name on two lines at most, a tagline only where the row stays whole.
            List<string> names = [];
            foreach (var (width, height, name) in new[] { (1347d, 851d, "his"), (960d, 600d, "small") })
            {
                if (await Open(width, height, ("The Last Mage and the Seven Lanterns of the Northern Road", "A short one.", "The journey starts where the story ended.")) is not { } page) { names.Add("la fiche ne s’ouvre pas"); continue; }
                Placed(page, names, $"avec un nom long, {width:0} × {height:0}"); var front = page.FrontForCheck; var title = front.Title.GetVisualDescendants().OfType<TextBlock>().First();
                if (title.TextLayout.TextLines.Count > 2 || title.FontSize < SeriesFront.NameLeast || title.TextLayout.TextLines.Any(x => x.HasCollapsed)) names.Add($"le nom tient en {title.TextLayout.TextLines.Count} lignes de {title.FontSize:0} ({width:0} × {height:0})");
                var tagline = page.GetVisualDescendants().OfType<TextBlock>().Any(x => x.IsEffectivelyVisible && x.Text == "The journey starts where the story ended.");
                if (tagline != height > 700) names.Add($"l’accroche : {tagline} ({width:0} × {height:0})"); if (front.More is not null) names.Add($"« {more} » après un résumé entier");
                capture(window, output, "31-series-front-name-" + name);
            }
            check(names.Count == 0, what + "un nom long sans logo", string.Join(" ; ", names));

            // A summary longer than the window, without a logo: it scrolls alone. A film's, from its right column and from under its facts.
            List<string> longs = [];
            foreach (var (width, height, name) in new[] { (1347d, 851d, "his"), (960d, 600d, "small") })
            {
                if (await Open(width, height, ("The Last Mage", string.Join("\n\n", Enumerable.Repeat(summary, 6)), null)) is { } page) await SummaryCardAsync(window, page, "très long", true, longs, () => capture(window, output, "31-summary-card-long-" + name));
                else longs.Add("la fiche ne s’ouvre pas");
                // Too long for the largest letters, not for smaller ones: it takes them rather than scroll.
                if (await Open(width, height, ("The Last Mage", summary + "\n\n" + summary, null)) is { } twice) await SummaryCardAsync(window, twice, "deux paragraphes", false, longs, () => capture(window, output, "31-summary-card-twice-" + name));
                window.Go("home"); await Until(() => window.Current is HomePage, 5);
                window.Open(new MediaItem { Id = "card-film", Name = "The Lanterns of the Northern Road", Type = "Movie" });
                if (!await Until(() => window.Current is DetailPage { Film: true, DetailsRead: true }, 15) || window.Current is not DetailPage film) { longs.Add("le film ne s’ouvre pas"); continue; }
                await Task.Delay(1200); await SummaryCardAsync(window, film, "film", false, longs, () => capture(window, output, "31-summary-card-film-" + name));
                if (name != "small") continue;
                // Too narrow for its right column: the summary over the middle of the picture, whose shade is dosed for a white
                // one (its end had 1.2:1), and not drawn where the picture is dark enough.
                List<string> pale = []; var left = film.FilmLeftForCheck;
                film.ShowBackdropForCheck(Plain(960, 540, Colors.White)); await Task.Delay(900 + Motion.Banner);
                if (left.Facts is TextBlock facts && left.Summary is { } words && left.Shade is { } shade)
                {
                    var over = ContrastOf(left.Words, facts, words); if (over < 4.5) pale.Add($"sur une image blanche, le résumé a {over:0.0}:1 (ombre à {shade.Opacity:0.00})");
                    capture(window, output, "31-film-narrow-white");
                    film.ShowBackdropForCheck(Plain(960, 540, Color.FromRgb(0x18, 0x18, 0x18))); await Task.Delay(900 + Motion.Banner); if (shade.Opacity > 0) pale.Add($"sur une image sombre, l’ombre est à {shade.Opacity:0.00}");
                    check(pale.Count == 0, "fiche d’un film étroite : son résumé se lit sur une image blanche", pale.Count == 0 ? $"{over:0.0}:1" : string.Join(" ; ", pale));
                }
                else check(false, "fiche d’un film étroite : son résumé se lit sur une image blanche", "pas de résumé sous les infos");
            }
            check(longs.Count == 0, "résumé entier, « le carton » : un très long, un film", string.Join(" ; ", longs));

            // Couch mode: Return on « Read more » opens it, ↓ reads it, Escape (the controller's B) closes it alone.
            if (await Open(1347, 851, ("The Last Mage", string.Join("\n\n", Enumerable.Repeat(summary, 12)), null)) is { } couched)
            {
                window.SetCouchMode(true); await Task.Delay(1200); couched.UpdateLayout(); var link = couched.SummaryForCheck.More;
                link?.Focus(Avalonia.Input.NavigationMethod.Tab); Press(window, Avalonia.Input.Key.Enter); await Task.Delay(500); var opened = couched.SummaryOpen && couched.SummaryForCheck.Back is { IsFocused: true };
                Press(window, Avalonia.Input.Key.Down); await Task.Delay(300); var read = couched.SummaryForCheck.Scroll.Offset.Y; capture(window, output, "31-summary-card-couch");
                Press(window, Avalonia.Input.Key.Escape); await Task.Delay(500); var closed = !couched.SummaryOpen && window.Current == couched && couched.SummaryForCheck.More is { IsFocused: true };
                check(opened && read > 50 && closed, "résumé entier, « le carton » : au mode canapé", $"ouvert {opened}, ↓ de {read:0} px, refermé seul {closed}, le clavier sur {window.FocusManager?.GetFocusedElement()}");
                window.SetCouchMode(false); await Task.Delay(800);
            }

            // Its « ⋮ », in the order of the mock-ups, then opened; no button left for what it holds; what Lecture plays, in its bubble.
            if (await Open(1347, 851, ("The Last Mage", summary, null)) is { } last)
            {
                await Until(() => last.MenuForCheck.Contains(Lang.L("Suivre…", "Follow…")), 8); List<string> wrong = [];
                string[] first = [Lang.L("Suivre…", "Follow…"), Lang.L("Garder la saison 3 sur ce Mac", "Keep season 3 on this Mac"), Trailers.Tip(last.Item), "—"];
                if (!last.MenuForCheck.Take(4).SequenceEqual(first)) wrong.Add("« ⋮ » : " + string.Join(" | ", last.MenuForCheck));
                if (last.ActionButtons().Any(x => first.Contains(x.Name))) wrong.Add("boutons : " + string.Join(", ", last.ActionButtons().Select(x => x.Name)));
                var play = last.FrontForCheck.Play; play.Focus(Avalonia.Input.NavigationMethod.Tab); var bubble = ToolTip.GetTip(play) as string;
                if (bubble is null || !bubble.StartsWith("Part 8 · ", StringComparison.Ordinal)) wrong.Add($"la bulle de Lecture dit « {bubble} »");
                last.OpenMenuForCheck(); await Task.Delay(500); Menu(last, "31-series-front-more");
                // « Follow… » asks once the menu is closed; followed, it has a tick, and what following says is under the same « ⋮ ».
                last.ChooseForCheck(first[0]); if (!await Until(() => window.Asking, 5) || !window.AnswerConfirm(true)) wrong.Add("« Suivre… » ne demande rien");
                if (!await Until(() => last.MenuForCheck.FirstOrDefault() == "✓ " + Lang.L("Suivie", "Following"), 8)) wrong.Add("une fois suivie : " + string.Join(" | ", last.MenuForCheck));
                await Task.Delay(300); last.OpenMenuForCheck(); await Task.Delay(500); Menu(last, "31-series-front-followed"); last.CloseMenuForCheck();
                check(wrong.Count == 0, what + "son « ⋮ » et la bulle de Lecture", wrong.Count == 0 ? bubble! : string.Join(" ; ", wrong));
            }
            else check(false, what + "son « ⋮ »", "la fiche ne s’ouvre pas");
        }
        finally
        {
            mock.SlowTitle = mock.SlowRights = default; mock.LineFront = null; mock.LineFollowed = false; mock.StartSeasonLine(over: true); window.Session?.ForgetVirtualEpisodes(); mock.ListTitles.Clear(); window.Width = wide; window.Height = high;
            mock.Lists = before; await window.ReadAnimeListsAsync(); window.Go("home"); await Until(() => window.Current is HomePage, 5);
        }

        void Placed(DetailPage page, List<string> wrong, string when)
        {
            page.UpdateLayout(); var front = page.FrontForCheck; var place = front.Place!; double height = page.Scroll.Viewport.Height, row = At(page, front.Tile).Bottom, text = At(page, front.Words).Top;
            // Under the Mac's own bar, the smallest window may leave the names of the row under its edge, never its pictures (SeriesFront: the text is at its shortest there).
            if (row > height + window.TitleBarInset + .5) wrong.Add($"la première rangée finit à {row:0.#}, la fenêtre à {height:0.#} {when}");
            foreach (var (name, found, wanted) in new[] { ("les boutons finissent", At(page, front.Play).Bottom, place.Buttons), ("les saisons sont", At(page, front.Line).Top, place.Line), ("les épisodes sont", At(page, front.Picture).Top, place.Tiles), ("l’image finit", At(page, front.Hero).Bottom, place.Hero), ("une vignette est haute", At(page, front.Picture).Height, place.Still) })
                if (Math.Abs(found - wanted) > 1) wrong.Add($"{name} à {found:0.#} pour {wanted:0.#} {when}");
            if (text < SeriesFront.Top - .6) wrong.Add($"le texte commence à {text:0.#}, sur la flèche de retour {when}");
        }
        // A menu is a window of its own: drawn from there.
        void Menu(DetailPage page, string name)
        {
            if (page.MenuShownForCheck?.GetVisualRoot() is not Visual root) return;
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)root.Bounds.Width * 2, (int)root.Bounds.Height * 2), new Vector(192, 192)); bitmap.Render(root); bitmap.Save(Path.Combine(output, name + ".png"));
        }
        // Through a file, as the pictures of Jellyfin come: one drawn here cannot be made smaller, as the shade asks.
        static Bitmap Plain(int width, int height, Color color)
        {
            using var drawn = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96)); using (var context = drawn.CreateDrawingContext()) context.FillRectangle(new SolidColorBrush(color), new Rect(0, 0, width, height));
            using var file = new MemoryStream(); drawn.Save(file); file.Position = 0; return new Bitmap(file);
        }
        // The least contrast (all but one point in a hundred) of the facts' grey over what is drawn under them, their words taken away.
        double Contrast(DetailPage page)
        {
            var front = page.FrontForCheck; return ContrastOf(front.Words, front.Facts, front.Summary);
        }
        double ContrastOf(Control words, TextBlock facts, Control summary)
        {
            words.Opacity = 0; var pixels = WindowPixels(window); words.Opacity = 1; var across = (int)window.Bounds.Width;
            var from = facts.TranslatePoint(default, window)!.Value; var to = summary.TranslatePoint(new Point(summary.Bounds.Width, summary.Bounds.Height), window)!.Value;
            static double Light(double r, double g, double b) { static double Line(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); return .2126 * Line(r) + .7152 * Line(g) + .0722 * Line(b); }
            var under = new List<double>();
            for (var y = (int)from.Y; y < (int)to.Y; y++) for (var x = (int)from.X; x < (int)to.X; x++) { var i = 4 * (y * across + x); under.Add(Light(pixels[i + 2] / 255d, pixels[i + 1] / 255d, pixels[i] / 255d)); }
            under.Sort(); var grey = ((ISolidColorBrush)facts.Foreground!).Color;
            return (Light(grey.R / 255d, grey.G / 255d, grey.B / 255d) + .05) / (under[(int)(.99 * (under.Count - 1))] + .05);
        }
    }
}
