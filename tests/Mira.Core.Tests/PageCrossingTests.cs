using Mira.Core;

/// <summary>One page of the rail replaced by another (decision of 2026-12-10, from mock-up C): <see cref="PageCrossing"/>.</summary>
internal static class PageCrossingTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        await test("Changement d’onglet : les rangées partent ensemble (15, 22, 29 unités), se posent de haut en bas (290, 340, 390 ms), au-delà de la 3e comme la 3e", () =>
        {
            Assert(PageCrossing.Distance(1) == 15 && PageCrossing.Distance(2) == 22 && PageCrossing.Distance(3) == 29 && PageCrossing.Distance(7) == 29, "distances");
            Assert(PageCrossing.Duration(1) == 290 && PageCrossing.Duration(2) == 340 && PageCrossing.Duration(3) == 390 && PageCrossing.Duration(9) == 390, "durations");
            Assert(PageCrossing.Landed == 390, "landed at " + PageCrossing.Landed);
            for (var row = 1; row <= 3; row++)
            {
                Assert(PageCrossing.Lowered(row, 0) == PageCrossing.Distance(row), $"row {row} moved at 0 ms");
                Assert(PageCrossing.Lowered(row, PageCrossing.Duration(row)) == 0, $"row {row} not in place");
                var last = double.MaxValue;
                for (var ms = 0.0; ms <= PageCrossing.Landed; ms += 4) { var y = PageCrossing.Lowered(row, ms); Assert(y <= last, $"row {row} went back down at {ms} ms"); last = y; }
            }
            // Each lower row stays below the one above it all along: they land from top to bottom.
            for (var ms = 0.0; ms < PageCrossing.Landed; ms += 4)
                Assert(PageCrossing.Lowered(2, ms) >= PageCrossing.Lowered(1, ms) && PageCrossing.Lowered(3, ms) >= PageCrossing.Lowered(2, ms), $"rows out of order at {ms} ms");
            return Task.CompletedTask;
        });
        await test("Changement d’onglet : une première image longue (147 ms sur le Dell) ne mange pas la montée, chaque image en montre un pas", () =>
        {
            // Frames as Films' first opening gave them on the Dell: one long, then 60 Hz.
            var at = PageCrossing.Advance(0, 147);
            Assert(at == PageCrossing.Step, $"clock at {at} ms after the long frame");
            Assert(PageCrossing.Lowered(1, at) > PageCrossing.Distance(1) * .6, $"row 1 already at {PageCrossing.Lowered(1, at):0.0} units");
            var frames = 1;
            while (at < PageCrossing.Landed) { at = PageCrossing.Advance(at, 1000.0 / 60); frames++; }
            Assert(frames is >= 22 and <= 26, $"{frames} frames to land at 60 Hz");
            Assert(PageCrossing.Advance(10, -5) == 10, "a clock that went back");
            return Task.CompletedTask;
        });
    }
}
