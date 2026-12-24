namespace Mira.Core;

/// <summary>
/// A menu opened from a button of a page (« Get season 2 », « Get E6–9 »): kept inside the window. Below the button when
/// it fits, above it otherwise (or on the side with more room), left-aligned with the button unless that crosses the
/// window's right edge (then right-aligned with it), always <see cref="Margin"/> inside the window; narrower than asked in
/// a narrow window, never taller than the larger side's room (what is longer scrolls inside it). Device-independent pixels,
/// in the window's coordinates.
/// </summary>
public static class MenuFit
{
    public readonly record struct Box(double Left, double Top, double Width, double Height)
    {
        public double Right => Left + Width;
        public double Bottom => Top + Height;
    }
    public readonly record struct Bounds(double Width, double MaxHeight);
    public readonly record struct Place(double X, double Y, bool Above);

    /// <summary>Space kept between the menu and the window's edges, and between the menu and its button.</summary>
    public const double Margin = 12, Gap = 8;
    /// <summary>Height a menu may always take, even where neither side of the button has that much room.</summary>
    public const double Shortest = 160;

    /// <summary>The menu's width (the one asked, at most the window's less its margins) and its tallest height.</summary>
    public static Bounds Size(double windowWidth, double windowHeight, Box anchor, double width)
    {
        var w = Math.Max(0, Math.Min(width, windowWidth - 2 * Margin));
        var room = Math.Max(Below(windowHeight, anchor), Above(anchor));
        var floor = Math.Min(Shortest, windowHeight - 2 * Margin);
        return new(w, Math.Max(0, Math.Max(room, floor)));
    }

    /// <summary>
    /// The height of the list in the middle of a menu: <paramref name="full"/>, or what the menu's
    /// <paramref name="height"/> leaves beside the <paramref name="rest"/>, never under about one row and a half.
    /// </summary>
    public static double List(double height, double rest, double full) => Math.Clamp(height - rest, Math.Min(ShortestList, full), full);
    private const double ShortestList = 112;
    /// <summary>
    /// The tallest height of a menu with such a list: when neither side of its button has room for the shortest list and the
    /// <paramref name="rest"/>, the menu goes over the button rather than hide its own buttons, still inside the window.
    /// </summary>
    public static double WithList(double windowHeight, double maxHeight, double rest) => Math.Max(maxHeight, Math.Min(windowHeight - 2 * Margin, rest + ShortestList));

    /// <summary>Where a menu of that size goes (its top-left corner).</summary>
    public static Place At(double windowWidth, double windowHeight, Box anchor, double width, double height)
    {
        var below = Below(windowHeight, anchor); var above = Above(anchor);
        var up = height > below && (height <= above || above > below);
        var y = Clamp(up ? anchor.Top - Gap - height : anchor.Bottom + Gap, Margin, windowHeight - Margin - height);
        var x = Clamp(anchor.Left + width <= windowWidth - Margin ? anchor.Left : anchor.Right - width, Margin, windowWidth - Margin - width);
        return new(x, y, up);
    }

    /// <summary>
    /// What opens over the window without a rule of its own (a right-click menu, a button's plain menu, a tooltip), kept inside
    /// it: <paramref name="wanted"/> is where the system would put it, <paramref name="anchor"/> what it opens from (a button,
    /// or the pointer: a box without a size). It stays where it is wanted when it fits. Past an edge, it goes to the other side
    /// of its anchor (above the pointer instead of below, right-aligned with its button instead of left-aligned) when it fits
    /// there, and otherwise slides along the edge. Too long for either side of its button, it goes beside it, to the side it
    /// opens towards first: sliding put it on the button, one of its lines under the pointer (Dell, 2026-12-24). Windows and
    /// macOS only do this at the screen's edges: at the bottom of a window that is not full screen, their menus ran over the
    /// apps behind (ogsas, 2026-12-24).
    /// </summary>
    public static Place Keep(double windowWidth, double windowHeight, Box wanted, Box anchor)
    {
        var (x, y) = (wanted.Left, wanted.Top);
        double right = windowWidth - Margin, bottom = windowHeight - Margin;
        if (wanted.Right > right)
        {
            var other = Same(wanted.Left, anchor.Left) ? anchor.Right - wanted.Width : wanted.Left >= anchor.Right ? anchor.Left - (wanted.Left - anchor.Right) - wanted.Width : x;
            if (other >= Margin) x = other;
        }
        else if (wanted.Left < Margin)
        {
            var other = Same(wanted.Right, anchor.Right) ? anchor.Left : wanted.Right <= anchor.Left ? anchor.Right + (anchor.Left - wanted.Right) : x;
            if (other + wanted.Width <= right) x = other;
        }
        // Neither side of its anchor high enough: from the larger one, as At does.
        if (wanted.Bottom > bottom && (wanted.Top >= anchor.Bottom || Same(wanted.Top, anchor.Bottom)))
        {
            var other = anchor.Top - (wanted.Top - anchor.Bottom) - wanted.Height;
            if (other >= Margin || anchor.Top > windowHeight - anchor.Bottom) y = other;
        }
        else if (wanted.Top < Margin && (wanted.Bottom <= anchor.Top || Same(wanted.Bottom, anchor.Top)))
        {
            var other = anchor.Bottom + (anchor.Top - wanted.Bottom);
            if (other + wanted.Height <= bottom || windowHeight - anchor.Bottom > anchor.Top) y = other;
        }
        x = Clamp(x, Margin, right - wanted.Width); y = Clamp(y, Margin, bottom - wanted.Height);
        if (Over(wanted with { Left = x, Top = y }, anchor) && !Over(wanted, anchor))
        {
            // As far from it as it was asked under it, or over it.
            var away = Math.Max(0, wanted.Top > anchor.Top ? wanted.Top - anchor.Bottom : anchor.Top - wanted.Bottom);
            double after = anchor.Right + away, before = anchor.Left - away - wanted.Width;
            foreach (var side in Same(wanted.Right, anchor.Right) ? new[] { before, after } : [after, before])
                if (side >= Margin && side + wanted.Width <= right) return new(side, Clamp(anchor.Top, Margin, bottom - wanted.Height), false);
        }
        return new(x, y, y + wanted.Height <= anchor.Top);
    }
    /// <summary>The tallest a menu may be in a window that high (longer, it scrolls).</summary>
    public static double Tallest(double windowHeight) => Math.Max(0, windowHeight - 2 * Margin);

    // A device pixel's rounding.
    private static bool Same(double a, double b) => Math.Abs(a - b) < 1;
    private static bool Over(Box menu, Box anchor) => menu.Left < anchor.Right - 1 && menu.Right > anchor.Left + 1 && menu.Top < anchor.Bottom - 1 && menu.Bottom > anchor.Top + 1;
    private static double Below(double windowHeight, Box anchor) => windowHeight - Margin - anchor.Bottom - Gap;
    private static double Above(Box anchor) => anchor.Top - Gap - Margin;
    private static double Clamp(double value, double low, double high) => high < low ? low : Math.Clamp(value, low, high);
}
