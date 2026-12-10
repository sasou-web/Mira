namespace Mira.Core;

/// <summary>
/// One page of the rail replaced by another on Windows and the Mac: « The frame stays » (mock-up C, chosen by ogsas on
/// 2026-12-10, /mnt/project-files/animation-onglets). The old page goes out in 90 ms, holding and then dropping (1 − p²,
/// no tail); the new one comes in as one piece (one opacity for all of it, never one per row: that drew rectangles at
/// the rows' edges); its rows below the top of the page leave together and land from top to bottom, each from further
/// down and in a little longer than the one above. The top of the page does not move, and what is the same on both
/// sides (Films and Séries' tools) is not animated at all. The two pages are both readable (over 20 % each) for about
/// 30 ms, and the light falls to 74 % at worst, at 80 ms: never black.
/// Times in milliseconds from the first frame after the new page is drawn; distances in units (WPF's, Avalonia's).
/// </summary>
public static class PageCrossing
{
    /// <summary>The old page's way out.</summary>
    public const int Out = 90;
    /// <summary>The new page waits this long, then comes in over <see cref="Fade"/>.</summary>
    public const int Wait = 20, Fade = 140;
    /// <summary>A row below the top of the page starts <see cref="Rise"/> + <see cref="More"/> × its rank lower (15, 22, 29).</summary>
    public const double Rise = 8, More = 7;
    /// <summary>A row lands in <see cref="Settle"/> + <see cref="Longer"/> × its rank (290, 340, 390 ms).</summary>
    public const int Settle = 240, Longer = 50;
    /// <summary>Rows past the third move as the third.</summary>
    public const int Rows = 3;
    /// <summary>Gone: the old page and what darkens it (160 ms).</summary>
    public const int Crossed = Wait + Fade;
    /// <summary>Every row in place (410 ms).</summary>
    public const int Landed = Wait + Settle + Longer * Rows;

    private static double Clamp(double value) => Math.Clamp(value, 0, 1);
    /// <summary>Windows' QuadraticEase out (Motion.Soft).</summary>
    public static double Soft(double p) { p = Clamp(p); return 1 - (1 - p) * (1 - p); }
    /// <summary>Windows' CubicEase out (Motion.EaseOut).</summary>
    public static double EaseOut(double p) { p = Clamp(p); return 1 - Math.Pow(1 - p, 3); }

    /// <summary>The new page's opacity, all of it at once.</summary>
    public static double New(double ms) => Soft((ms - Wait) / Fade);
    /// <summary>The black laid over the old page as it goes (the mock-up's veil): p², so it holds, then drops.</summary>
    public static double Dark(double ms) { var p = Clamp(ms / Out); return p * p; }
    /// <summary>How much of the old page shows: under the new one, then darkened.</summary>
    public static double Old(double ms) => (1 - New(ms)) * (1 - Dark(ms));
    /// <summary>The light on screen for two white pages: never black (74 % at worst).</summary>
    public static double Light(double ms) => New(ms) + Old(ms);
    /// <summary>
    /// The same picture with the old page laid over the new one (Windows: the new page stays opaque, so WPF draws it
    /// without a layer of its own, the cost of a scroll): the old page's picture at <see cref="Old"/>, over this much black,
    /// over the new page. The new page then shows at (1 − <see cref="Old"/>) × (1 − <see cref="Veil"/>) = <see cref="New"/>.
    /// </summary>
    public static double Veil(double ms)
    {
        var old = Old(ms);
        return old >= 1 - 1e-9 ? 1 : Clamp(1 - New(ms) / (1 - old));
    }
    /// <summary>A row's rank below the top of the page, from 1; past <see cref="Rows"/>, the last.</summary>
    private static int Rank(int row) => Math.Clamp(row, 1, Rows);
    /// <summary>How far below its place a row starts.</summary>
    public static double Distance(int row) => Rise + More * Rank(row);
    /// <summary>How long a row takes to land, from <see cref="Wait"/>.</summary>
    public static int Duration(int row) => Settle + Longer * Rank(row);
    /// <summary>How far below its place a row is at <paramref name="ms"/>.</summary>
    public static double Lowered(int row, double ms) => Distance(row) * (1 - EaseOut((ms - Wait) / Duration(row)));
}
