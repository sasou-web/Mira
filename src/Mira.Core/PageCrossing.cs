namespace Mira.Core;

/// <summary>
/// One page of the rail replaced by another on Windows and the Mac (decision of 2026-12-10, from mock-up C « The frame
/// stays », /mnt/project-files/animation-onglets): the new page replaces the old one at once, opaque, never through
/// black; its rows below the top of the page leave together and land from top to bottom, each from further down and in a
/// little longer than the one above. The top of the page (title, Films and Séries' tools, genres) does not move. The
/// mock-up's 90 ms fade of the old page was given up: on Windows its still cost 25 to 40 ms at each click and the
/// first changed frame came 120 to 190 ms later (Dell, 2026-12-10).
/// Times in milliseconds of the movement's own clock (<see cref="Advance"/>); distances in units (WPF's, Avalonia's).
/// </summary>
public static class PageCrossing
{
    /// <summary>A row below the top of the page starts <see cref="Rise"/> + <see cref="More"/> × its rank lower (15, 22, 29).</summary>
    public const double Rise = 8, More = 7;
    /// <summary>A row lands in <see cref="Settle"/> + <see cref="Longer"/> × its rank (290, 340, 390 ms).</summary>
    public const int Settle = 240, Longer = 50;
    /// <summary>Rows past the third move as the third.</summary>
    public const int Rows = 3;
    /// <summary>Every row in place (390 ms).</summary>
    public const int Landed = Settle + Longer * Rows;
    /// <summary>The most the movement's clock moves between two frames: a frame and a bit at 60 Hz.</summary>
    public const double Step = 20;

    /// <summary>Windows' CubicEase out (Motion.EaseOut).</summary>
    public static double EaseOut(double p) { p = Math.Clamp(p, 0, 1); return 1 - Math.Pow(1 - p, 3); }
    /// <summary>A row's rank below the top of the page, from 1; past <see cref="Rows"/>, the last.</summary>
    private static int Rank(int row) => Math.Clamp(row, 1, Rows);
    /// <summary>How far below its place a row starts.</summary>
    public static double Distance(int row) => Rise + More * Rank(row);
    /// <summary>How long a row takes to land.</summary>
    public static int Duration(int row) => Settle + Longer * Rank(row);
    /// <summary>How far below its place a row is at <paramref name="ms"/>.</summary>
    public static double Lowered(int row, double ms) => Distance(row) * (1 - EaseOut(ms / Duration(row)));
    /// <summary>
    /// The movement's clock after a frame <paramref name="gap"/> ms after the one before: at most <see cref="Step"/>. On the
    /// wall's clock the new page's first frame, long to draw (147 ms for Films' first opening on the Dell), ate the
    /// movement: the rows showed only their last 4 px. So the first frame shows them lowered and each one after a step.
    /// </summary>
    public static double Advance(double at, double gap) => at + Math.Clamp(gap, 0, Step);
}
