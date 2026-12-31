namespace Mira.Core;

/// <summary>
/// The player's black shades behind its top and bottom bars, the same on Windows and the Mac. Each fades with
/// <see cref="FilmFront.Smooth"/>, no corner where it ends: a straight fade stopped on a visible line over a light
/// picture (« sharp », ogsas on 2026-12-10, at the top over the back button and at the bottom over the title).
/// On Windows the top one also lies over a page that went down, under the window's buttons (style TopShade).
/// </summary>
public static class PlayerShades
{
    /// <summary>The top shade at <paramref name="y"/> (0 at the window's top edge, 1 where the shade ends): as dark as before at the edge.</summary>
    public static double Top(double y) => .65 * (1 - FilmFront.Smooth(0, 1, y));
    /// <summary>The bottom shade at <paramref name="y"/> (0 where it starts, 1 at the window's bottom edge): full from 80 % down, under the timeline and the buttons.</summary>
    public static double Bottom(double y) => .92 * FilmFront.Smooth(0, .8, y);
    /// <summary>A shade's gradient stops, top to bottom.</summary>
    public static IReadOnlyList<(double Offset, double Alpha)> Stops(bool top) => FilmFront.Stops(top ? Top : Bottom, 32);
}
