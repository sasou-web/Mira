using System.IO;
using Mira.Core;
using static TestSupport;

/// <summary>What opens over Mira's window stays in it (MenuFit.Keep), shared by Windows and the Mac.</summary>
internal static class MenuFitTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        static MenuFit.Box Pointer(double x, double y) => new(x, y, 0, 0);

        await Test("Menus : le clic droit s'ouvre au pointeur, au-dessus ou à gauche près des bords de la fenêtre", () =>
        {
            MenuFit.Place At(double x, double y, double width = 268, double height = 256) => MenuFit.Keep(1347, 851, new(x, y, width, height), Pointer(x, y));
            Assert(At(400, 300) == new MenuFit.Place(400, 300, false), "Room: where it is asked: " + At(400, 300));
            // ogsas's screenshot (2026-12-24): a card of « Continue watching » at the bottom of the Home page, the menu 155 px
            // under the window, over Discord.
            Assert(At(663, 746) == new MenuFit.Place(663, 746 - 256, true), "Above the pointer: " + At(663, 746));
            Assert(At(1200, 300) == new MenuFit.Place(1200 - 268, 300, false), "Left of the pointer: " + At(1200, 300));
            Assert(At(1300, 800) == new MenuFit.Place(1300 - 268, 800 - 256, true), "The corner: both: " + At(1300, 800));
            // Neither side is high enough: along the edge, whole.
            var tall = At(400, 420, height: 600);
            Assert(tall.Y is >= 12 and <= 851 - 12 - 600, "Whole in the window: " + tall);
            Assert(At(400, 700, height: 827).Y == 12, "As tall as the window allows: " + At(400, 700, height: 827));
            // Too close to an edge for the margin.
            Assert(At(3, 5) == new MenuFit.Place(12, 12, false), "Margin kept: " + At(3, 5));
            return Task.CompletedTask;
        });

        await Test("Menus : ceux d'un bouton passent de l'autre côté du bouton, jamais dessus tant qu'il y a la place", () =>
        {
            // Under its button, its left edge on the button's.
            var low = new MenuFit.Box(1200, 780, 120, 40);
            var place = MenuFit.Keep(1347, 851, new(1200, 826, 268, 200), low);
            Assert(place == new MenuFit.Place(1320 - 268, 780 - 6 - 200, true), "Above, the same 6 px away, right-aligned: " + place);
            // Its right edge on the button's (a ⋯ at the end of a row), at the left of the window.
            var left = new MenuFit.Box(20, 100, 40, 40);
            place = MenuFit.Keep(1347, 851, new(60 - 268, 146, 268, 200), left);
            Assert(place == new MenuFit.Place(20, 146, false), "Left-aligned: " + place);
            // Beside a button of the rail, its top on the button's.
            var rail = new MenuFit.Box(10, 700, 48, 48);
            place = MenuFit.Keep(1347, 851, new(66, 700, 268, 200), rail);
            Assert(place == new MenuFit.Place(66, 851 - 12 - 200, false), "Slid up beside it: " + place);
            // Above its button (the player's), no room there: under it.
            var high = new MenuFit.Box(300, 60, 120, 40);
            place = MenuFit.Keep(1347, 851, new(300, 60 - 10 - 200, 268, 200), high);
            Assert(place == new MenuFit.Place(300, 110, false), "Below: " + place);
            // Too long for either side (a series' ⋮ in the smallest window, on the Dell, 2026-12-24): beside it, not on it with
            // a line under the pointer. To the side it opens towards first.
            var middle = new MenuFit.Box(420, 300, 44, 44);
            place = MenuFit.Keep(960, 600, new(420, 350, 320, 400), middle);
            Assert(place == new MenuFit.Place(464 + 6, 600 - 12 - 400, false), "Beside it, on its right: " + place);
            place = MenuFit.Keep(960, 600, new(464 - 320, 350, 320, 400), middle);
            Assert(place == new MenuFit.Place(420 - 6 - 320, 600 - 12 - 400, false), "Right-aligned, on its left: " + place);
            place = MenuFit.Keep(960, 600, new(700, 350, 320, 400), middle with { Left = 700 });
            Assert(place == new MenuFit.Place(700 - 6 - 320, 600 - 12 - 400, false), "No room on its right: " + place);
            return Task.CompletedTask;
        });

        await Test("Menus : quoi qu'on ouvre, où qu'on clique, rien ne sort de la fenêtre", () =>
        {
            foreach (var (w, h) in new[] { (960.0, 600.0), (1347.0, 851.0), (2560.0, 1440.0) })
                foreach (var (width, height) in new[] { (232.0, 120.0), (268.0, 256.0), (560.0, 480.0), (320.0, MenuFit.Tallest(h)) })
                    for (var x = 0.0; x <= w; x += w / 16)
                        for (var y = 0.0; y <= h; y += h / 16)
                            foreach (var anchor in new[] { Pointer(x, y), new MenuFit.Box(x, y, 160, 44) })
                                foreach (var wanted in new[] { new MenuFit.Box(anchor.Left, anchor.Bottom, width, height), new MenuFit.Box(anchor.Right - width, anchor.Bottom + 6, width, height), new MenuFit.Box(anchor.Right + 8, anchor.Top, width, height), new MenuFit.Box(anchor.Left, anchor.Top - 10 - height, width, height) })
                                {
                                    var at = MenuFit.Keep(w, h, wanted, anchor);
                                    Assert(at.X >= 12 && at.Y >= 12 && at.X + width <= w - 12 + 1e-6 && at.Y + height <= h - 12 + 1e-6, $"{wanted} from {anchor} in {w} × {h}: {at}");
                                    var over = at.X < anchor.Right - 1 && at.X + width > anchor.Left + 1 && at.Y < anchor.Bottom - 1 && at.Y + height > anchor.Top + 1;
                                    var room = Math.Max(anchor.Left, w - anchor.Right) - 12 - 8 >= width || Math.Max(anchor.Top, h - anchor.Bottom) - 12 - 8 >= height;
                                    Assert(!over || !room || anchor.Width == 0 || wanted.Left >= anchor.Right, $"{wanted} covers {anchor} in {w} × {h}, with room beside it: {at}");
                                }
            return Task.CompletedTask;
        });

        await Test("Menus : sous Windows, chaque fenêtre volante faite à la main suit une règle de la fenêtre", () =>
        {
            // The right-click menus and the tooltips are kept in the window for every page at once (WindowRoom.Register); a
            // Popup made by hand has to ask, or it runs over the apps behind.
            var root = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            var seen = 0;
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src", "Mira.Desktop"), "*.cs", SearchOption.AllDirectories).Where(x => !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
            {
                var text = File.ReadAllText(file); var from = -1;
                while ((from = text.IndexOf("new Popup ", from + 1, StringComparison.Ordinal)) >= 0)
                {
                    seen++;
                    var after = text[from..Math.Min(text.Length, from + 2000)];
                    var callback = after.IndexOf("CustomPopupPlacementCallback", StringComparison.Ordinal);
                    var line = callback < 0 ? "" : after[callback..].Split('\n')[0];
                    Assert(line.Contains("MissingMenuPlace(") || line.Contains("WindowRoom.At("), $"{Path.GetFileName(file)}: a Popup placed without MissingMenuPlace nor WindowRoom.At");
                }
            }
            Assert(seen > 0, "No Popup found: the test reads nothing");
            return Task.CompletedTask;
        });
    }
}
