using Mira.Core;

/// <summary>A title's page opened from its card and closed back into it (decision of 2026-12-23): <see cref="TitleOpening"/>, <see cref="SoftPicture"/>.</summary>
internal static class TitleOpeningTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    /// <summary>What the rectangle, its layers, the library's black and the first words show.</summary>
    private static double[] Shown(TitleOpening x) => [x.Grown, x.Dark, x.Arrow, .. Enumerable.Range(0, 9).Select(x.Line), Seen(x, 0), Seen(x, 1), Seen(x, 2), Seen(x, 3)];
    /// <summary>How much of a layer reaches the eye: 0 the sharp picture, 1 its soft one, 2 the card's face, 3 its soft poster.</summary>
    private static double Seen(TitleOpening x, int layer)
    {
        var under = 1 - x.Haze;
        return layer switch { 3 => x.Haze, 2 => x.Face ? under : 0, 1 => x.Face ? 0 : under * (1 - x.Sharp), _ => x.Face ? 0 : under * x.Sharp };
    }
    private static void Run(TitleOpening x, double ms) { for (; ms > 1e-9; ms -= 10) x.Advance(Math.Min(10, ms)); }

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        await test("Fiche ouverte depuis son affiche : part de l’affiche seule, finit sur l’image seule et tous les textes en place", () =>
        {
            var opening = TitleOpening.FromCard();
            Assert(opening is { Grown: 0, Dark: 0, Face: true, Haze: 0, Arrow: 0, Landed: false, Done: false } && opening.Line(0) == 0 && opening.Lowered(0) == 12, "the first frame is not the card as it was");
            Run(opening, TitleOpening.Words); Assert(opening.Grown > .9 && opening.Line(0) == 0 && opening is { Sharp: 1, Haze: 0, Face: false, Dark: 1 }, "the words come before the picture is nearly in place");
            Run(opening, TitleOpening.Open - TitleOpening.Words); Assert(opening is { Grown: 1, Landed: true, Done: false }, "the picture is not in place at 480 ms");
            Run(opening, TitleOpening.Opened - TitleOpening.Open); Assert(opening is { Done: true, Arrow: 1 } && Enumerable.Range(0, 20).All(x => opening.Line(x) == 1 && opening.Lowered(x) == 0), "a line is not in place at the end");
            return Task.CompletedTask;
        });
        await test("Fiche ouverte depuis son affiche : jamais deux images nettes l’une dans l’autre, à l’aller, au retour, et « Retour » en plein mouvement", () =>
        {
            void Never(TitleOpening x, string when) => Assert(Math.Min(Seen(x, 0), Seen(x, 2)) == 0, "the poster and the picture, both sharp, " + when);
            foreach (var turn in new double[] { -1, 10, 60, 84, 86, 110, 144, 180, 239, 300, 479, 600 })
            {
                var opening = turn < 0 ? TitleOpening.ToCard() : TitleOpening.FromCard();
                for (var ms = 0; ms < turn; ms += 2) { Never(opening, $"at {ms} ms"); opening.Advance(2); }
                opening.Back();
                for (var ms = 0; !opening.Done; ms += 2) { Never(opening, $"{ms} ms after Back at {turn} ms"); opening.Advance(2); }
            }
            return Task.CompletedTask;
        });
        await test("Fiche refermée : « Retour » à tout moment repart de ce qui se voit, sans saut, et finit sur l’affiche seule", () =>
        {
            for (var turn = 0; turn <= TitleOpening.Opened; turn += 5)
            {
                var opening = TitleOpening.FromCard(); Run(opening, turn); var before = Shown(opening);
                opening.Back(); var after = Shown(opening);
                for (var i = 0; i < before.Length; i++) Assert(Math.Abs(before[i] - after[i]) < 1e-9, $"layer {i} jumps from {before[i]:0.00} to {after[i]:0.00} on Back at {turn} ms");
                // No layer changes by more than a fifth in 4 ms (250 Hz) on the way back.
                for (var last = after; !opening.Done; last = after)
                {
                    opening.Advance(4); after = Shown(opening);
                    for (var i = 0; i < after.Length; i++) Assert(Math.Abs(last[i] - after[i]) < .2, $"layer {i} jumps from {last[i]:0.00} to {after[i]:0.00} after Back at {turn} ms");
                }
                Assert(opening is { Grown: 0, Dark: 0, Face: true, Haze: 0, Arrow: 0 } && opening.Line(0) == 0, $"not the card alone after Back at {turn} ms");
            }
            var rest = TitleOpening.ToCard();
            Assert(rest is { Grown: 1, Dark: 1, Sharp: 1, Haze: 0, Face: false, Arrow: 1 } && rest.Line(3) == 1 && rest.Lowered(3) == 0, "a page at rest does not start from what it shows");
            return Task.CompletedTask;
        });
        await test("Fiche ouverte sans affiche (recherche, lien) : la page tout de suite, ses textes l’un après l’autre", () =>
        {
            var opening = TitleOpening.AtOnce();
            Assert(opening is { Grown: 1, Dark: 1, Sharp: 1, Face: false, Haze: 0, Landed: true } && opening.Line(0) == 0, "the page is not there at once");
            Run(opening, 100); Assert(opening.Line(0) > opening.Line(1) && opening.Line(1) > opening.Line(2) && opening.Line(2) > 0 && opening.Line(5) == 0, "the lines do not come one after the other");
            Run(opening, 400); Assert(opening.Done && opening.Line(8) == 1, "not done at 480 ms");
            return Task.CompletedTask;
        });
        await test("Fiche ouverte depuis son affiche : une première image longue ne mange rien, un PC lent ne traîne pas", () =>
        {
            var opening = TitleOpening.FromCard(); opening.Advance(300);
            Assert(opening.Grown < .02 && opening.Face, "a first frame of 300 ms ate the movement");
            var closing = TitleOpening.ToCard(); var frames = 0;
            while (!closing.Done) { closing.Advance(80); frames++; }
            Assert(frames <= 10, $"closed in {frames} frames of 80 ms");
            return Task.CompletedTask;
        });
        await test("Fiche ouverte depuis son affiche : la courbe est celle des KeySpline, une affiche presque sortie n’en reprend pas", () =>
        {
            Assert(Math.Abs(TitleOpening.Spline(.25, .1, .25, 1, .5) - .8024) < .001, "CSS « ease » at its half: " + TitleOpening.Spline(.25, .1, .25, 1, .5));
            Assert(TitleOpening.Shows((110, 524, 196, 290), 1440, 900) && !TitleOpening.Shows((110, 800, 196, 290), 1440, 900) && !TitleOpening.Shows((-150, 524, 196, 290), 1440, 900) && !TitleOpening.Shows((110, -400, 196, 290), 1440, 900), "a card out of the window takes the page back");
            return Task.CompletedTask;
        });
        await test("Image floue de l’ouverture : une couleur unie reste la même jusqu’au bord, un bord net s’adoucit sans rien assombrir", () =>
        {
            const int width = 24, height = 16; var flat = new byte[width * height * 4]; Array.Fill(flat, (byte)200);
            SoftPicture.Soften(flat, width, height, 2.6); Assert(flat.All(x => x == 200), "a plain colour changed");
            var edge = new byte[width * height * 4];
            for (var i = 0; i < edge.Length; i++) edge[i] = i % 4 == 3 || i / 4 % width >= width / 2 ? (byte)255 : (byte)0;
            SoftPicture.Soften(edge, width, height, 2.6);
            var row = Enumerable.Range(0, width).Select(x => (int)edge[(5 * width + x) * 4]).ToList();
            Assert(row.Zip(row.Skip(1)).All(x => x.Second >= x.First && x.Second - x.First < 60) && row[0] < 5 && row[^1] > 250, "the edge stays sharp: " + string.Join(" ", row));
            Assert(Enumerable.Range(0, width * height).All(i => edge[i * 4 + 3] == 255), "the picture lets what is under it show");
            Assert(SoftPicture.Height(48, 1000, 1500) == 72 && SoftPicture.Height(96, 1920, 1080) == 54, "the small picture's shape");
            return Task.CompletedTask;
        });
    }
}
