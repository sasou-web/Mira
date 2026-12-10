using Mira.Core;

/// <summary>One page of the rail replaced by another (« The frame stays », mock-up C, 2026-12-10): <see cref="PageCrossing"/>.</summary>
internal static class PageCrossingTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        await test("Changement d’onglet : jamais de noir (74 % de lumière au pire, vers 80 ms), l’ancienne page partie à 90 ms, la nouvelle entière à 160 ms", () =>
        {
            var darkest = 1.0; var at = 0.0;
            for (var ms = 0.0; ms <= PageCrossing.Crossed; ms += .5) { var light = PageCrossing.Light(ms); if (light < darkest) (darkest, at) = (light, ms); }
            Assert(darkest > .72 && darkest < .76 && at is > 70 and < 90, $"light {darkest:P1} at {at} ms");
            Assert(PageCrossing.Old(0) == 1 && PageCrossing.New(0) == 0 && PageCrossing.New(PageCrossing.Wait) == 0, "the old page whole at first, the new one waits");
            Assert(PageCrossing.Old(PageCrossing.Out) == 0, "the old page still shows at 90 ms");
            Assert(PageCrossing.New(PageCrossing.Crossed) == 1 && PageCrossing.Crossed == 160, "the new page not whole at 160 ms");
            // Two pages read one over the other only briefly (ogsas, 2026-12-10: « on voit le changement »).
            var both = 0.0;
            for (var ms = 0.0; ms <= PageCrossing.Crossed; ms += .5) if (PageCrossing.Old(ms) > .2 && PageCrossing.New(ms) > .2) both += .5;
            Assert(both <= 40, $"both pages readable for {both} ms");
            return Task.CompletedTask;
        });
        await test("Changement d’onglet : l’ancienne page posée sur la nouvelle (Windows) donne la même image qu’avec la nouvelle par-dessus (le voile)", () =>
        {
            for (var ms = 0.0; ms <= PageCrossing.Crossed + 10; ms += 1)
            {
                var old = PageCrossing.Old(ms); var veil = PageCrossing.Veil(ms);
                Assert(veil is >= 0 and <= 1, $"{ms} ms: veil {veil}");
                // What shows of the new page under the old one's picture and the black.
                var shown = (1 - old) * (1 - veil);
                Assert(Math.Abs(shown - PageCrossing.New(ms)) < 1e-9, $"{ms} ms: new page at {shown}, {PageCrossing.New(ms)} wanted");
            }
            Assert(PageCrossing.Veil(0) == 1 && PageCrossing.Veil(PageCrossing.Crossed) == 0, "black at first, gone at 160 ms");
            return Task.CompletedTask;
        });
        await test("Changement d’onglet : les rangées partent ensemble (15, 22, 29 unités), se posent de haut en bas (290, 340, 390 ms), au-delà de la 3e comme la 3e", () =>
        {
            Assert(PageCrossing.Distance(1) == 15 && PageCrossing.Distance(2) == 22 && PageCrossing.Distance(3) == 29 && PageCrossing.Distance(7) == 29, "distances");
            Assert(PageCrossing.Duration(1) == 290 && PageCrossing.Duration(2) == 340 && PageCrossing.Duration(3) == 390 && PageCrossing.Duration(9) == 390, "durations");
            Assert(PageCrossing.Landed == 410, "landed at " + PageCrossing.Landed);
            for (var row = 1; row <= 3; row++)
            {
                Assert(PageCrossing.Lowered(row, 0) == PageCrossing.Distance(row) && PageCrossing.Lowered(row, PageCrossing.Wait) == PageCrossing.Distance(row), $"row {row} moved before 20 ms");
                Assert(PageCrossing.Lowered(row, PageCrossing.Wait + PageCrossing.Duration(row)) == 0, $"row {row} not in place");
                var last = double.MaxValue;
                for (var ms = 0.0; ms <= PageCrossing.Landed; ms += 4) { var y = PageCrossing.Lowered(row, ms); Assert(y <= last, $"row {row} went back down at {ms} ms"); last = y; }
            }
            // Each lower row stays below the one above it all along: they land from top to bottom.
            for (var ms = 0.0; ms < PageCrossing.Landed; ms += 4)
                Assert(PageCrossing.Lowered(2, ms) >= PageCrossing.Lowered(1, ms) && PageCrossing.Lowered(3, ms) >= PageCrossing.Lowered(2, ms), $"rows out of order at {ms} ms");
            return Task.CompletedTask;
        });
    }
}
