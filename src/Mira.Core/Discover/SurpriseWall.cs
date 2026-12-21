namespace Mira.Core.Discover;

/// <summary>The wall's grid: how many columns and rows, a poster's size, the gap between two; in units (WPF's, Avalonia's).</summary>
public sealed record WallGrid(int Count, int Columns, int Rows, double Width, double Height, double Gap)
{
    /// <summary>The whole wall's size.</summary>
    public double Across => Columns * Width + (Columns - 1) * Gap;
    public double Down => Rows * Height + (Rows - 1) * Gap;
    /// <summary>The middle of a seat, from the wall's own middle; a last row with fewer posters is centred.</summary>
    public (double X, double Y) Seat(int seat)
    {
        var row = seat / Columns;
        var inRow = Math.Min(Columns, Count - row * Columns);
        return ((seat % Columns - (inRow - 1) / 2.0) * (Width + Gap), (row - (Rows - 1) / 2.0) * (Height + Gap));
    }
    /// <summary>How far a seat is from the wall's middle, 0 to 1 at its corner.</summary>
    public double Far(int seat)
    {
        var (x, y) = Seat(seat); var corner = Math.Sqrt(Across * Across + Down * Down) / 2;
        return corner <= 0 ? 0 : Math.Min(1, Math.Sqrt(x * x + y * y) / corner);
    }
}

/// <summary>Who sits where: the drawn title's seat is empty (null) until it is known; the losers in the order they go out.</summary>
/// <param name="Before">The seat of the title shown before, which closes back to it; null on a first draw.</param>
public sealed record WallSeating(IReadOnlyList<SurpriseDraw?> Seats, int Drawn, int? Before, IReadOnlyList<int> Out);

/// <summary>
/// « Surprise me »'s draw as a wall of posters (decision of 2026-12-21, mock-up C « Le mur »,
/// /mnt/project-files/surprise-animation): every title of the draw is there, once; they go out in waves, then one by one,
/// down to the last, whose picture opens from its place to the whole window. No picture is ever shown twice, nothing
/// passes through black, no picture fades over another. The same values on Windows and the Mac; the iPhone has them in
/// `Library/SurpriseWall.swift`.
/// </summary>
public static class SurpriseWall
{
    /// <summary>Posters on the wall at most; a poster's height over its width; its widest, however few they are.</summary>
    public const int Most = 30;
    public const double Shape = 163.0 / 110, Widest = 220;

    /// <summary>
    /// The grid that makes <paramref name="count"/> posters the largest in the room given (30 in 1,226 × 517: 10 × 3 of
    /// 110 × 163), the fullest rows when two are as large.
    /// </summary>
    public static WallGrid Grid(int count, double across, double down, double gap = 14, double widest = Widest)
    {
        count = Math.Max(1, count);
        WallGrid? best = null;
        for (var columns = 1; columns <= count; columns++)
        {
            var rows = (count + columns - 1) / columns;
            var width = Math.Min(widest, Math.Min((across - (columns - 1) * gap) / columns, (down - (rows - 1) * gap) / rows / Shape));
            width = Math.Max(1, width);
            if (best is null || width > best.Width + .5 || width > best.Width - .5 && columns * rows < best.Columns * best.Rows)
                best = new WallGrid(count, columns, rows, width, width * Shape, gap);
        }
        return best!;
    }

    /// <summary>
    /// The grid in the room between the filters and the words, and how far under the room's top it starts: a little above
    /// the middle, and low enough for a poster of the first row to grow without going under the filters (Dell, 2026-12-21).
    /// </summary>
    public static (WallGrid Grid, double Top) Place(int count, double across, double down, double gap = 14)
    {
        static double Rise(WallGrid grid) => grid.Height * SurpriseRun.Grown / 2 + 4;
        var grid = Grid(count, across, down, gap);
        if (down - grid.Down < Rise(grid)) grid = Grid(count, across, down - Rise(grid), gap);
        return (grid, Math.Max(Rise(grid), (down - grid.Down) / 4));
    }

    /// <summary>
    /// The titles to try, in order. Any length: one, drawn at once. Under 2 hr: a film whose length the page does not know
    /// is tried only until its own page is read, so they follow one another up to the first one known to be short.
    /// </summary>
    public static IReadOnlyList<SurpriseDraw> Candidates(IReadOnlyList<SurpriseDraw> pool, DiscoverPage page, SurpriseLength length, IReadOnlyCollection<int> recent, Random random)
    {
        var tried = new List<SurpriseDraw>();
        var aside = new HashSet<int>();
        var known = Surprise.KnownShort(page);
        while (tried.Count < Surprise.Tries && Surprise.Draw(pool.Where(x => !aside.Contains(x.Title.Key)).ToList(), recent, random) is { } next)
        {
            tried.Add(next); aside.Add(next.Title.Key);
            if (length == SurpriseLength.Any || known.Contains(next.Title.Key)) break;
        }
        return tried;
    }

    /// <summary>
    /// The wall of a draw: <paramref name="reel"/>'s titles at random (none of the <paramref name="candidates"/>: the drawn
    /// one has its seat, a film too long is never shown under « Under 2 hr »), the title shown <paramref name="before"/>,
    /// <see cref="Most"/> at most, each once. A title before that is no longer in the draw (refused, another filter) goes out first.
    /// </summary>
    public static WallSeating Seating(IReadOnlyList<SurpriseDraw> reel, IReadOnlyList<SurpriseDraw> candidates, SurpriseDraw? before, Random random)
    {
        var apart = candidates.Select(x => x.Title.Key).ToHashSet();
        if (before is not null) apart.Add(before.Title.Key);
        var others = reel.Where(x => !apart.Contains(x.Title.Key)).DistinctBy(x => x.Title.Key).OrderBy(x => x.Title.Poster is null).ThenBy(_ => random.Next())
            .Take(Most - (before is null ? 1 : 2)).ToList<SurpriseDraw?>();
        var seats = others.ToList();
        if (before is not null) seats.Insert(random.Next(seats.Count + 1), before);
        var drawn = random.Next(seats.Count + 1);
        seats.Insert(drawn, null);
        int? from = before is null ? null : seats.FindIndex(x => ReferenceEquals(x, before));
        var gone = Enumerable.Range(0, seats.Count).Where(x => x != drawn).OrderBy(_ => random.Next()).ToList();
        if (from is { } seat && !reel.Any(x => x.Title.Key == before!.Title.Key)) { gone.Remove(seat); gone.Insert(0, seat); }
        return new(seats, drawn, from, gone);
    }
}

/// <summary>What a draw starts from: nothing, a title that closes back to its seat, or a draw cut short by a filter.</summary>
public enum SurpriseStart { First, Again, Restart }

/// <summary>
/// One draw's movement, a function of its own clock (milliseconds; <see cref="PageCrossing.Advance"/>: a long frame never eats it).
/// The clock waits, the wall lit, until the drawn title is known, its pictures there (<see cref="Loaded"/>) and its words
/// laid out (<see cref="Ready"/>).
/// </summary>
public sealed class SurpriseRun
{
    /// <summary>The title before closes in <see cref="Close"/>, its words gone in <see cref="WordsOut"/>; the wall's own time starts <see cref="Behind"/> after the click.</summary>
    public const int Close = 300, WordsOut = 110, Behind = 180;
    /// <summary>A poster comes in this long, the farthest <see cref="Spread"/> after the middle one; goes out in <see cref="Dim"/>, down to <see cref="Dimmed"/>.</summary>
    public const int Come = 220, Spread = 160, Dim = 170;
    public const double Dimmed = .1;
    /// <summary>The last poster grows this much over <see cref="Growth"/>, is ringed, holds, then its picture opens.</summary>
    public const double Grown = .12;
    public const int Growth = 300, Ringed = 140, Hold = 130, Open = 420;
    /// <summary>The words come this long after the picture starts to open, one after another.</summary>
    public const int WordsAfter = 190, WordsApart = 40, WordFade = 220, WordRise = 300;
    public const double Rise = 12;
    /// <summary>The result's lines that come one after another: why, name, facts, summary, actions, the bar.</summary>
    public const int Words = 6;
    /// <summary>The most the lit wall waits for its posters, then for the drawn title's large picture.</summary>
    public const int PostersWait = 1200, PictureWait = 4000;

    private readonly double[] _out;
    private readonly int _drawn;
    private readonly bool _straight;
    private readonly double _start, _behind;
    private bool _hurried;

    public SurpriseRun(WallSeating seating, SurpriseStart start)
    {
        Start = start; _drawn = seating.Drawn;
        var again = start != SurpriseStart.First; var total = seating.Seats.Count;
        _behind = again ? Behind : 0; _start = again ? Close - Behind : 380;
        double span = total < 2 ? 0 : again ? 620 : 820;
        Land = _start + span + 100; Opens = Land + Hold;
        _out = new double[total]; _out[_drawn] = double.PositiveInfinity;
        // In waves, then one by one: the k-th goes when ln(left)/ln(all) says so.
        for (var k = 0; k < seating.Out.Count; k++) _out[seating.Out[k]] = _start + span * (1 - Math.Log(seating.Out.Count - k) / Math.Log(total));
    }
    private SurpriseRun() { Start = SurpriseStart.Again; _straight = true; _drawn = -1; _out = []; Opens = WordsOut; }
    /// <summary>An earlier draw shown again: no wall (nothing to guess), its picture opens from its small poster over the one shown.</summary>
    public static SurpriseRun Straight() => new();

    public SurpriseStart Start { get; }
    /// <summary>The wall's own time when the last poster is alone, and when its picture starts to open.</summary>
    public double Land { get; }
    public double Opens { get; }
    /// <summary>Milliseconds since the click.</summary>
    public double Clock { get; private set; }
    /// <summary>The drawn title is known and its pictures are there.</summary>
    public bool Loaded { get; set; }
    /// <summary>Its words are laid out too, once <see cref="Loaded"/> and <see cref="Closed"/>: the wall may start going out.</summary>
    public bool Ready { get; set; }
    /// <summary>The title before is gone (or there was none): the page can be filled with the next one.</summary>
    public bool Closed => Clock >= (_straight ? WordsOut : Start == SurpriseStart.Again ? Close : 0);
    public bool IsStraight => _straight;
    private double Now => Clock - _behind;

    /// <summary>The clock after a frame <paramref name="gap"/> ms after the one before; it waits before the first poster goes out while not <see cref="Ready"/>.</summary>
    public void Advance(double gap)
    {
        var next = PageCrossing.Advance(Clock, gap);
        if (!Ready) { Clock = Math.Min(next, !_straight ? _behind + _start : Loaded ? WordsOut : 0); return; }
        if (_hurried && Closed && !_straight) next = Math.Max(next, _behind + Land - 260);
        Clock = next;
    }
    /// <summary>Space during the draw: to its last posters at once, as soon as the title is known.</summary>
    public void Hurry() => _hurried = true;
    /// <summary>To the end at once (a draw cut short while its title was opening).</summary>
    public void Finish() { Ready = true; Clock = _behind + End; }

    private double End => Opens + WordsAfter + (Words - 1) * WordsApart + WordRise;
    public bool Done => Now >= End;
    /// <summary>The drawn title's picture is opening (or open).</summary>
    public bool Opening => Ready && Now >= Opens;

    private static double At(double t, double start, double length) => Math.Clamp((t - start) / length, 0, 1);
    /// <summary>Windows' QuadraticEase out (Motion.Soft).</summary>
    private static double Soft(double p) => 1 - (1 - p) * (1 - p);

    /// <summary>How open the title before still is: 1 at the click, 0 once back in its seat.</summary>
    public double Before => _straight || Start != SurpriseStart.Again ? 0 : 1 - PageCrossing.EaseOut(At(Clock, 0, Close));
    /// <summary>How open the drawn title's picture is, 0 to 1.</summary>
    public double Opened => PageCrossing.EaseOut(At(Now, Opens, Open));
    /// <summary>A poster's opacity; <paramref name="far"/>: <see cref="WallGrid.Far"/> of its seat.</summary>
    public double Poster(int seat, double far)
    {
        var come = Start == SurpriseStart.First ? Soft(At(Now, far * Spread, Come)) : Soft(At(Clock, 30, 170));
        if (seat == _drawn) return come;
        return come * (1 - (1 - Dimmed) * Soft(At(Now, _out[seat], Dim))) * (1 - At(Now, Opens, Open * .4));
    }
    /// <summary>The wall of a draw cut short, under the new one.</summary>
    public double OldWall => 1 - Soft(At(Clock, 30, 170));
    /// <summary>The last poster's size, 1 until the others are gone.</summary>
    public double Scale => 1 + Grown * PageCrossing.EaseOut(At(Now, Land - Growth, Growth));
    /// <summary>The white ring: around the title before as it closes, then around the last poster.</summary>
    public double Ring => _straight ? 0 : Before > 0 ? 1 - At(Clock, 120, 150) : Soft(At(Now, Land - 40, Ringed));
    /// <summary>« Picking one for you… » and among how many.</summary>
    public double Heading => _straight ? 0 : Math.Min(Start == SurpriseStart.Again ? Soft(At(Clock, 140, 180)) : 1, 1 - At(Now, Land, 140));
    /// <summary>The words of the title before.</summary>
    public double WordsBefore => Start == SurpriseStart.Again ? 1 - At(Clock, 0, WordsOut) : 0;
    /// <summary>A line of the drawn title (<see cref="Words"/>): its opacity, and how far below its place it is.</summary>
    public double Word(int line) => Soft(At(Now, Opens + WordsAfter + line * WordsApart, WordFade));
    public double Lowered(int line) => Rise * (1 - PageCrossing.EaseOut(At(Now, Opens + WordsAfter + line * WordsApart, WordRise)));

    /// <summary>
    /// The rectangle between a poster's place (<paramref name="opened"/> 0) and another (1): the opening picture's cut,
    /// the poster on its way to « Earlier draws ».
    /// </summary>
    public static (double X, double Y, double Width, double Height) Between((double X, double Y, double Width, double Height) from, (double X, double Y, double Width, double Height) to, double opened) =>
        (from.X + (to.X - from.X) * opened, from.Y + (to.Y - from.Y) * opened, from.Width + (to.Width - from.Width) * opened, from.Height + (to.Height - from.Height) * opened);
}
