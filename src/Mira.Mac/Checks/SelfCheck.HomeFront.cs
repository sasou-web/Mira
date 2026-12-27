using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// Home's first screen (« The picture down to the bottom », 2026-12-24), as Windows' <c>CheckHomeFrontAsync</c>, at Mira's
    /// smallest window, at ogsas's, at a usual one and at a very wide one: « Continue watching » whole on the picture, a whole
    /// number of cards, everything where HomeFront puts it; the banner at its usual height when that row is not the first one;
    /// a long name without a logo; the facts readable over a white picture; the keyboard's way from « Play » to the first card.
    /// </summary>
    private static async Task HomeFrontAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        const string what = "accueil, premier écran : ";
        var (wide, high, rows) = (window.Width, window.Height, window.Settings.HomeRows);
        async Task<HomePage?> Home(double width, double height, int resume, string saved)
        {
            mock.ResumeTitles = resume; window.Settings.HomeRows = saved; window.Width = width; window.Height = height;
            window.Go("home"); if (!await Until(() => window.Current is HomePage, 5) || window.Current is not HomePage page) return null;
            page.ScrollToHome(); await window.RefreshPagesAsync(); await Until(() => page.Continue.Count(x => x.Resumable) == resume, 8); await Task.Delay(700); page.UpdateLayout();
            // The rows still rise under a busy machine: measured once at rest.
            var was = double.NaN; await Until(() => { var now = At(page, page.FrontForCheck.Row?.Cards.Children.FirstOrDefault()).Bottom; var still = now == was; was = now; return still; }, 3);
            return page;
        }
        Rect At(HomePage page, Control? control) => control?.TranslatePoint(default, page) is { } from ? new Rect(from, control.Bounds.Size) : default;
        try
        {
            foreach (var (width, height, name) in new[] { (960d, 600d, "small"), (1347d, 851d, "his"), (1440d, 900d, "usual"), (2194d, 1234d, "wide") })
            {
                var at = $" ({width:0} × {height:0})"; List<string> wrong = [];
                if (await Home(width, height, 8, "") is not { } page) { check(false, what + "l’Accueil s’ouvre" + at, window.Current?.GetType().Name ?? ""); continue; }
                Placed(page, wrong, true, "avec sa rangée"); WholeRow(page, wrong); capture(window, output, "02b-home-" + name);
                await Home(width, height, 0, "-continue"); Placed(page, wrong, false, "sans « Reprendre »"); if (name == "his") capture(window, output, "02b-home-fresh");
                await Home(width, height, 8, "favorites,continue"); Placed(page, wrong, false, "« Reprendre » en deuxième"); if (name == "his") capture(window, output, "02b-home-second");
                check(wrong.Count == 0, what + "tout à sa place" + at, wrong.Count == 0 ? $"rangée à {page.FrontForCheck.Place.RowTop:0}" : string.Join(" ; ", wrong));
            }
            List<string> hard = [];
            foreach (var (width, height, name) in new[] { (960d, 600d, "small"), (1347d, 851d, "his") })
            {
                if (await Home(width, height, 8, "") is not { } page) { hard.Add("l’Accueil ne s’ouvre pas"); continue; }
                page.ShowTitleForCheck(new MediaItem { Id = "none-" + name, Type = "Movie", Name = "The Extraordinary and Entirely True Adventures of the Last Lighthouse Keeper", ProductionYear = 2024, RunTimeTicks = TimeSpan.FromMinutes(119).Ticks, CommunityRating = 8.4f, Genres = ["Science Fiction & Fantasy", "Action & Adventure", "Documentary"] });
                await Task.Delay(900); page.UpdateLayout(); Placed(page, hard, true, $"avec un nom long, {width:0} × {height:0}");
                if (page.FrontForCheck.Name is not TextBlock title || title.TextLayout.TextLines.Count > 2) hard.Add($"le nom n’est pas écrit sur deux lignes au plus ({width:0})");
                capture(window, output, "02b-home-name-" + name);
                // The worst picture there is: white everywhere, read as a picture that came is.
                using var paper = new MemoryStream();
                using (var sheet = new WriteableBitmap(new PixelSize(1920, 1080), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul))
                {
                    using (var frame = sheet.Lock()) { var line = new byte[1920 * 4]; Array.Fill(line, (byte)255); for (var y = 0; y < 1080; y++) System.Runtime.InteropServices.Marshal.Copy(line, 0, frame.Address + y * frame.RowBytes, line.Length); }
                    sheet.Save(paper);
                }
                paper.Position = 0; var white = new Bitmap(paper);
                await page.ShowPictureForCheck(white); await Task.Delay(900);
                var contrast = Contrast(page); if (contrast < 4.5) hard.Add($"sur une image blanche, les infos ont un contraste de {contrast:0.00} ({width:0})");
                if (name == "his") capture(window, output, "02b-home-white");
                await page.ShowPictureForCheck(null);
            }
            check(hard.Count == 0, what + "un nom long sans logo, une image blanche", string.Join(" ; ", hard));

            // ↓ from « Play »: the first card, the page where it was; the banner still while the keyboard is in that row.
            if (await Home(1347, 851, 8, "") is { } keys && keys.HeroButtonForCheck("hero play") is { } play)
            {
                play.Focus(NavigationMethod.Tab); await Task.Delay(100); List<string> wrong = []; var order = new List<string>();
                string Where() => TopLevel.GetTopLevel(keys)?.FocusManager?.GetFocusedElement() is Control on ? on.Tag as string ?? (keys.FrontForCheck.Row!.IsVisualAncestorOf(on) ? "la rangée" : on.GetType().Name) : "rien";
                for (var i = 0; i < 20 && Where() != "la rangée"; i++)
                {
                    order.Add(Where()); if (TopLevel.GetTopLevel(keys)?.FocusManager?.GetFocusedElement() is not Control on || KeyboardNavigationHandler.GetNext(on, NavigationDirection.Next) is not Control next) break;
                    next.Focus(NavigationMethod.Tab);
                }
                await Task.Delay(400);
                if (Where() != "la rangée") wrong.Add("Tab passe par " + string.Join(" → ", order));
                if (keys.FrontForCheck.Scroll.Offset.Y > .5) wrong.Add($"la page a défilé de {keys.FrontForCheck.Scroll.Offset.Y:0.#}");
                if (keys.Turning) wrong.Add("le bandeau tourne pendant que le clavier est dans la rangée");
                check(wrong.Count == 0, what + "au clavier, des boutons à la rangée sans défiler", wrong.Count == 0 ? string.Join(" → ", order) : string.Join(" ; ", wrong));
                TopLevel.GetTopLevel(keys)?.FocusManager?.ClearFocus();
            }
            else check(false, what + "au clavier", "pas de bouton « Lecture »");
        }
        finally { mock.ResumeTitles = null; window.Settings.HomeRows = rows; window.Width = wide; window.Height = high; window.Go("home"); if (window.Current is HomePage page) page.ScrollToHome(); await window.RefreshPagesAsync(); await Task.Delay(500); }

        void Placed(HomePage page, List<string> wrong, bool row, string when)
        {
            var front = page.FrontForCheck; var place = front.Place; double width = page.Bounds.Width, height = page.Bounds.Height;
            void Wrong(bool bad, string said) { if (bad) wrong.Add($"{said}, {when}"); }
            Wrong(place.Row != row, row ? "la rangée n’est pas sur l’image" : "la rangée est sur l’image");
            Rect hero = At(page, front.Hero), facts = At(page, front.Facts), name = At(page, front.Name), play = At(page, page.HeroButtonForCheck("hero play")), heart = At(page, page.HeroButtonForCheck("hero heart"));
            Wrong(Math.Abs(hero.Height - (row ? height : Math.Clamp(height * .7, 440, 760))) > 1, $"le bandeau fait {hero.Height:0.#} de haut");
            Wrong(Math.Abs(play.Bottom - (place.Height - place.Foot)) > 1 || Math.Abs(play.Height - HomeFront.Buttons) > .6, $"les boutons vont de {play.Top:0.#} à {play.Bottom:0.#} pour {place.Height - place.Foot:0.#}");
            Wrong(Math.Abs(facts.Top - place.FactsTop) > 1, $"les infos sont à {facts.Top:0.#} pour {place.FactsTop:0.#}");
            Wrong(name.Top < HomeFront.Top - 7, $"le nom commence à {name.Top:0.#}");
            Wrong(name.Bottom > facts.Top - 10, $"le nom finit à {name.Bottom:0.#}, les infos sont à {facts.Top:0.#}");
            Wrong(front.Facts is null || front.Facts.DesiredSize.Width > front.Text.Width + 1 || string.IsNullOrEmpty(front.Facts.Tag as string), "les infos sont coupées ou absentes");
            if (front.Dots.Children.Count > 1)
            {
                Rect first = At(page, front.Dots.Children[0]), last = At(page, front.Dots.Children[^1]);
                Wrong(Math.Abs(last.Right - 5 - (width - 56)) > 1, $"les barres finissent à {last.Right - 5:0.#}");
                Wrong(Math.Abs(first.Center.Y - play.Center.Y) > 1 || first.Left < heart.Right, "les barres ne sont pas à côté des boutons");
            }
            if (row || front.Continue is null) return;
            Wrong(At(page, front.Continue).Top < hero.Bottom - 1, "la rangée est sur le bandeau");
        }
        void WholeRow(HomePage page, List<string> wrong)
        {
            if (page.FrontForCheck.Row is not { } row || row.Cards.Children.Count == 0) { wrong.Add("pas de rangée"); return; }
            double width = page.Bounds.Width, height = page.Bounds.Height; var cards = row.Cards.Children; var first = At(page, cards[0]); var (columns, card) = HomeFront.Cards(width - MainWindow.RailWidth - 112);
            if (Math.Abs(first.Bottom - (height - HomeFront.RowFoot)) > 1.5) wrong.Add($"la rangée finit à {first.Bottom:0.#} dans une page de {height:0.#}");
            if (Math.Abs(first.Width - card) > .6) wrong.Add($"une carte fait {first.Width:0.#} de large pour {card:0.#}");
            if (cards.Count >= columns && At(page, cards[columns - 1]).Right is var right && (right > width - 55 || right < width - 56 - columns)) wrong.Add($"{columns} cartes finissent à {right:0.#} pour {width - 56:0.#}");
            if (row.ArrowsShown != cards.Count > columns) wrong.Add($"flèches montrées : {row.ArrowsShown}, {cards.Count} cartes pour {columns}");
        }
        // The least contrast (all but one point in a hundred) of the facts over what is drawn under them, the words taken away.
        double Contrast(HomePage page)
        {
            var front = page.FrontForCheck; front.Text.Opacity = 0; page.UpdateLayout(); var facts = At(page, front.Facts); double wideFacts = Math.Min(front.Facts!.DesiredSize.Width, front.Text.Width);
            using var drawn = new RenderTargetBitmap(new PixelSize((int)front.Hero.Bounds.Width, (int)front.Hero.Bounds.Height), new Vector(96, 96)); drawn.Render(front.Hero); front.Text.Opacity = 1;
            int across = (int)wideFacts, down = (int)facts.Height; var pixels = new byte[across * down * 4];
            unsafe { fixed (byte* start = pixels) drawn.CopyPixels(new PixelRect((int)facts.X, (int)facts.Y, across, down), (nint)start, pixels.Length, across * 4); }
            static double Light(double r, double g, double b) { static double Line(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); return .2126 * Line(r) + .7152 * Line(g) + .0722 * Line(b); }
            var under = Enumerable.Range(0, across * down).Select(i => Light(pixels[4 * i] / 255d, pixels[4 * i + 1] / 255d, pixels[4 * i + 2] / 255d)).Order().ToList(); const double grey = 0xE0 / 255d;
            return (Light(grey, grey, grey) + .05) / (under[(int)(.99 * (under.Count - 1))] + .05);
        }
    }
}
