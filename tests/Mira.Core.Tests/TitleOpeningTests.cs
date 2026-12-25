using Mira.Core;

/// <summary>A title's page opened (decision of 2026-12-25, « a simple animation »): <see cref="TitleOpening"/>.</summary>
internal static class TitleOpeningTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Run(TitleOpening x, double ms) { for (; ms > 1e-9; ms -= 10) x.Advance(Math.Min(10, ms)); }

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        await test("Fiche ouverte : ses textes l’un après l’autre, tous en place à la fin", () =>
        {
            var opening = new TitleOpening();
            Assert(!opening.Done && opening.Arrow == 0 && Enumerable.Range(0, 9).All(x => opening.Line(x) == 0 && opening.Lowered(x) == TitleOpening.Rise), "a word is there before its turn");
            Run(opening, 100); Assert(opening.Line(0) > opening.Line(1) && opening.Line(1) > opening.Line(2) && opening.Line(2) > 0 && opening.Line(5) == 0, "the lines do not come one after the other");
            Assert(opening.Arrow == opening.Line(0), "« Back » does not come with the first line");
            // No line changes by more than a tenth in 4 ms (250 Hz), nor ever goes back.
            for (var last = Enumerable.Range(0, 12).Select(opening.Line).ToArray(); !opening.Done;)
            {
                opening.Advance(4); var now = Enumerable.Range(0, 12).Select(opening.Line).ToArray();
                for (var i = 0; i < now.Length; i++) Assert(now[i] >= last[i] && now[i] - last[i] < .1, $"line {i} jumps from {last[i]:0.00} to {now[i]:0.00}");
                last = now;
            }
            Assert(Enumerable.Range(0, 20).All(x => opening.Line(x) == 1 && opening.Lowered(x) == 0), "a line is not in place at the end");
            return Task.CompletedTask;
        });
        await test("Fiche ouverte : une première image longue ne mange rien, un PC lent ne traîne pas", () =>
        {
            var opening = new TitleOpening(); opening.Advance(300);
            Assert(opening.Line(0) < .2 && opening.Line(1) == 0, "a first frame of 300 ms ate the movement");
            var frames = 1; while (!opening.Done) { opening.Advance(80); frames++; }
            Assert(frames <= 12, $"opened in {frames} frames of 80 ms");
            return Task.CompletedTask;
        });
    }
}
