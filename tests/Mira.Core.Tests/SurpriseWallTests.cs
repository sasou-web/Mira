using Mira.Core;
using Mira.Core.Discover;

/// <summary>« Surprise me »'s wall (decision of 2026-12-21, mock-up C « Le mur »): <see cref="SurpriseWall"/> and <see cref="SurpriseRun"/>.</summary>
internal static class SurpriseWallTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    private static SurpriseDraw D(int id, bool show = false, string? poster = "/p.jpg") => new(new(id, "t" + id, null, new DateOnly(2020, 1, 1), "Summary", poster, "/b.jpg", 7, 900, 10, [], "en", show), "why");
    private static List<SurpriseDraw> Many(int count) => Enumerable.Range(1, count).Select(x => D(x)).ToList();
    private static int[] Keys(WallSeating wall) => [.. wall.Seats.OfType<SurpriseDraw>().Select(x => x.Title.Key)];

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        await test("Surprends-moi, le mur : 30 affiches en 10 × 3 de 110 × 163 dans la fenêtre de la maquette, moins de titres = plus grandes, toujours dedans", () =>
        {
            var full = SurpriseWall.Grid(30, 1226, 517);
            Assert(full is { Columns: 10, Rows: 3 } && Math.Abs(full.Width - 110) < .5 && Math.Abs(full.Height - 163) < .8, full.ToString());
            var last = 0.0;
            for (var count = 30; count >= 1; count--)
                foreach (var (across, down, gap) in new[] { (1226.0, 517.0, 14.0), (700, 260, 14), (2300, 1100, 14), (362, 420, 8) })
                {
                    var grid = SurpriseWall.Grid(count, across, down, gap);
                    Assert(grid.Across <= across + .01 && grid.Down <= down + .01 && grid.Columns * grid.Rows >= count && grid.Width <= SurpriseWall.Widest, $"{count} in {across} x {down}: {grid}");
                    var seats = Enumerable.Range(0, count).Select(grid.Seat).ToList();
                    Assert(seats.Distinct().Count() == count && seats.All(s => Math.Abs(s.X) + grid.Width / 2 <= across / 2 + .01 && Math.Abs(s.Y) + grid.Height / 2 <= down / 2 + .01), $"{count} in {across} x {down}: a seat outside");
                    Assert(Math.Abs(seats.Skip((grid.Rows - 1) * grid.Columns).Sum(s => s.X)) < .01, $"{count}: last row off centre");
                    if (across == 1226) { Assert(grid.Width >= last - .01, $"{count}: smaller than with more titles"); last = grid.Width; }
                    // The first row may grow without going under the filters.
                    var (placed, top) = SurpriseWall.Place(count, across, down, gap);
                    Assert(top - placed.Height * SurpriseRun.Grown / 2 >= 3.9 && top + placed.Down <= down + .01, $"{count} in {across} x {down}: {placed} from {top}");
                }
            Assert(SurpriseWall.Grid(1, 1226, 517) is { Columns: 1, Rows: 1 } one && one.Seat(0) == (0, 0), "one title, in the middle");
            return Task.CompletedTask;
        });
        await test("Surprends-moi, le mur : chaque titre une seule fois, 30 au plus, la place du titre tiré gardée, celui d’avant retrouve la sienne", () =>
        {
            for (var seed = 0; seed < 200; seed++)
            {
                var random = new Random(seed);
                var pool = Many(1 + seed % 45);
                var drawn = pool[random.Next(pool.Count)];
                var before = seed % 3 == 0 ? null : pool.FirstOrDefault(x => x != drawn);
                var wall = SurpriseWall.Seating(pool, [drawn], before, random);
                var keys = Keys(wall);
                Assert(wall.Seats.Count == Math.Min(pool.Count, SurpriseWall.Most) && keys.Distinct().Count() == keys.Length && !keys.Contains(drawn.Title.Key), $"seed {seed}: {string.Join(",", keys)}");
                Assert(wall.Seats[wall.Drawn] is null && wall.Out.Count == wall.Seats.Count - 1 && !wall.Out.Contains(wall.Drawn) && wall.Out.Distinct().Count() == wall.Out.Count, $"seed {seed}: who goes out");
                Assert(before is null ? wall.Before is null : wall.Seats[wall.Before!.Value] == before, $"seed {seed}: the title before");
            }
            // Refused, or out of the new filter: still there to close into, the first to go out.
            var gone = D(99);
            for (var seed = 0; seed < 20; seed++)
            {
                var wall = SurpriseWall.Seating(Many(40), [D(3)], gone, new Random(seed));
                Assert(wall.Seats.Count == SurpriseWall.Most && wall.Seats[wall.Before!.Value] == gone && wall.Out[0] == wall.Before, "a title refused goes out first");
            }
            var bare = SurpriseWall.Seating([.. Many(40), D(50, poster: null)], [D(1)], null, new Random(1));
            Assert(Keys(bare).All(x => x != 50), "a title without a poster while others have one");
            return Task.CompletedTask;
        });
        await test("Surprends-moi, moins de 2 h : on essaie les titres un à un jusqu’au premier qu’on sait court, aucun trop long sur le mur", () =>
        {
            var pool = Many(12); pool.AddRange([D(20), D(21)]);
            var page = new DiscoverPage(null, null, [], new HashSet<int>()) { Moods = [new DiscoverMood("short", "Under 100 minutes", [pool[12].Title, pool[13].Title])] };
            for (var seed = 0; seed < 100; seed++)
            {
                var tried = SurpriseWall.Candidates(pool, page, SurpriseLength.Short, [], new Random(seed));
                Assert(tried.Count is >= 1 and <= Surprise.Tries && tried.DistinctBy(x => x.Title.Key).Count() == tried.Count, "tried twice");
                Assert(tried.SkipLast(1).All(x => x.Title.Key < 20) && (tried.Count == Surprise.Tries || tried[^1].Title.Key >= 20), "goes on past a film known to be short");
                var wall = SurpriseWall.Seating(Surprise.Reel(pool, page, SurpriseLength.Short), tried, null, new Random(seed));
                Assert(Keys(wall).All(x => x >= 20), "a film of unknown length on the wall");
                Assert(SurpriseWall.Candidates(pool, page, SurpriseLength.Any, [], new Random(seed)).Count == 1, "any length: the first one");
            }
            Assert(SurpriseWall.Candidates([pool[0]], page, SurpriseLength.Any, [1], new Random(1)).Count == 0, "the only title is the one shown: nothing left");
            return Task.CompletedTask;
        });
        await test("Surprends-moi : le mur reste allumé tant que le titre n’est pas lu, puis s’éteint par vagues jusqu’au dernier, dont l’image s’ouvre", () =>
        {
            var wall = SurpriseWall.Seating(Many(40), [D(1)], null, new Random(4));
            var run = new SurpriseRun(wall, SurpriseStart.First);
            for (var i = 0; i < 400; i++) run.Advance(1000.0 / 60);
            Assert(Enumerable.Range(0, 30).All(x => run.Poster(x, 1) == 1) && !run.Opening && run.Heading == 1, "the wall went out before the title was known");
            run.Ready = true;
            var frames = 0; var lit = 30; var opened = 0.0;
            while (!run.Done)
            {
                run.Advance(1000.0 / 60); frames++;
                var now = Enumerable.Range(0, 30).Count(x => run.Poster(x, 1) > .5);
                Assert(now <= lit && run.Poster(wall.Drawn, 1) == 1, "a poster came back, or the drawn one went out"); lit = now;
                Assert(!run.Opening || run.Opened >= opened, "the picture closed again"); opened = run.Opened;
                Assert(run.Opened == 0 || lit == 1, "the picture opens while others are lit");
            }
            Assert(lit == 1 && opened == 1 && Math.Abs(run.Scale - 1.12) < .001 && run.Ring == 1 && run.Heading == 0, "the end");
            Assert(Enumerable.Range(0, SurpriseRun.Words).All(x => run.Word(x) == 1 && run.Lowered(x) == 0) && run.Clock is > 1950 and < 2300, $"the words in place at {run.Clock} ms");
            Assert(frames is > 90 and < 120, $"{frames} frames at 60 Hz");
            return Task.CompletedTask;
        });
        await test("Surprends-moi, « Un autre » : le titre d’avant se referme pendant que le mur s’allume, jamais de noir ; Espace pendant le tirage va au résultat", () =>
        {
            var pool = Many(40);
            var wall = SurpriseWall.Seating(pool, [D(1)], pool[4], new Random(2));
            var run = new SurpriseRun(wall, SurpriseStart.Again) { Ready = true };
            Assert(run.Before == 1 && run.WordsBefore == 1 && run.Heading == 0 && !run.Closed, "at the click");
            for (var ms = 0; ms < 300; ms += 10)
            {
                run.Advance(10);
                Assert(run.Before > .3 || run.Poster(wall.Drawn, 1) > .5, $"black at {run.Clock} ms");
            }
            Assert(run.Before == 0 && run.Closed && run.WordsBefore == 0, "closed");
            while (!run.Done) run.Advance(10);
            Assert(run.Clock is > 1550 and < 1850, $"done at {run.Clock} ms");
            var hurried = new SurpriseRun(wall, SurpriseStart.Again); hurried.Hurry();
            for (var ms = 0; ms < 1000; ms += 10) hurried.Advance(10);
            Assert(!hurried.Opening && hurried.Poster(wall.Drawn, 1) == 1, "hurried before the title is known");
            hurried.Ready = true; var steps = 0;
            while (!hurried.Opening) { hurried.Advance(10); steps++; }
            Assert(steps * 10 is > 300 and < 500, $"Space: {steps * 10} ms to the picture");
            var cut = new SurpriseRun(wall, SurpriseStart.Restart);
            Assert(cut.OldWall == 1 && cut.Closed && cut.Heading == 1 && cut.Before == 0, "a filter during the draw: the wall before under the new one");
            cut.Finish(); Assert(cut.Done && cut.Opened == 1, "finished at once");
            return Task.CompletedTask;
        });
        await test("Surprends-moi : un titre déjà tiré se rouvre tout droit, sans mur ; un seul titre s’ouvre sans attendre d’extinction", () =>
        {
            var straight = SurpriseRun.Straight();
            for (var i = 0; i < 50; i++) straight.Advance(16);
            Assert(straight.Clock == 0 && straight.WordsBefore == 1, "the title before stays until the other is there");
            straight.Loaded = true;
            for (var i = 0; i < 50; i++) straight.Advance(16);
            Assert(straight.Clock == SurpriseRun.WordsOut && straight.WordsBefore == 0 && straight.Closed && !straight.Opening, "its words gone before the next ones are laid out");
            straight.Ready = true;
            while (!straight.Done) { straight.Advance(16); Assert(straight.Heading == 0 && straight.Ring == 0 && straight.Before == 0, "a wall for a title one has chosen"); }
            Assert(straight.Clock < 850, $"{straight.Clock} ms");
            var alone = new SurpriseRun(SurpriseWall.Seating([D(1)], [D(1)], null, new Random(1)), SurpriseStart.First) { Ready = true };
            while (!alone.Opening) alone.Advance(16);
            Assert(alone.Clock is > 550 and < 650 && alone.Poster(0, 0) == 1, $"alone, opened at {alone.Clock} ms");
            var half = SurpriseRun.Between((10, 20, 100, 160), (0, 0, 1440, 900), .5);
            Assert(half == (5, 10, 770, 530), half.ToString());
            return Task.CompletedTask;
        });
    }
}
