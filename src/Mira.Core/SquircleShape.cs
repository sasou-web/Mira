namespace Mira.Core;

/// <summary>
/// Mira's corner (a squircle, as Apple draws them), the same on Windows (Views/Squircle.cs) and the Mac
/// (Views/Squircle.cs): each corner a cubic curve that leaves the side 1.6 radius before the corner and meets the next
/// side straight, so it reads as a softer, larger rounding than an arc of the same radius. A shape rounded to half its
/// height (a capsule) keeps round ends. The outline stays inside a plain rounded rectangle of the same radius (a
/// hundredth of a pixel at most on a capsule): clipping a rounded surface to it never shows what was hidden.
/// </summary>
public static class SquircleShape
{
    public readonly record struct Spot(double X, double Y);
    /// <summary>One corner: the side drawn straight to <see cref="From"/>, then the curve through two handles to <see cref="To"/>.</summary>
    public readonly record struct Corner(Spot From, Spot Handle1, Spot Handle2, Spot To);

    /// <summary>The four corners clockwise from the top right, the outline starting at the top side's left end (the last corner's <see cref="Corner.To"/>); none for a plain rectangle.</summary>
    public static Corner[]? Outline(double left, double top, double width, double height, double radius)
    {
        var half = Math.Min(width, height) / 2; radius = Math.Max(0, radius);
        if (radius <= 0 || half <= 0) return null;
        var reach = Math.Min(radius * 1.6, half);
        // From Apple-like corners (0.2) to a circle's arc (0.4477) as the shape becomes a capsule.
        var k = .2 + (.4477 - .2) * Math.Clamp((radius * 1.6 - half) / Math.Max(.001, radius * .6), 0, 1);
        double l = left, t = top, r = left + width, b = top + height;
        return
        [
            new(new(r - reach, t), new(r - reach * k, t), new(r, t + reach * k), new(r, t + reach)),
            new(new(r, b - reach), new(r, b - reach * k), new(r - reach * k, b), new(r - reach, b)),
            new(new(l + reach, b), new(l + reach * k, b), new(l, b - reach * k), new(l, b - reach)),
            new(new(l, t + reach), new(l, t + reach * k), new(l + reach * k, t), new(l + reach, t)),
        ];
    }

    /// <summary>A point of a corner's curve, <paramref name="at"/> from 0 (its start) to 1 (its end).</summary>
    public static Spot Along(Corner corner, double at)
    {
        double s = at, a = (1 - s) * (1 - s) * (1 - s), b = 3 * (1 - s) * (1 - s) * s, c = 3 * (1 - s) * s * s, d = s * s * s;
        return new(a * corner.From.X + b * corner.Handle1.X + c * corner.Handle2.X + d * corner.To.X,
            a * corner.From.Y + b * corner.Handle1.Y + c * corner.Handle2.Y + d * corner.To.Y);
    }
}
