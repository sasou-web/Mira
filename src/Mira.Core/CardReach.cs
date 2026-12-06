namespace Mira.Core;

/// <summary>
/// What a card of Mira for Windows keeps, from where it lies against the window (MainWindow.UpdateCardPictures and
/// LoadVisibleArtwork, 2026-12-06). Its picture (RenderCache) is made within a window's width and height of the window
/// and let go beyond two. A poster of the library's grid is asked for within a screen of the list, and its decoded image
/// is let go beyond two windows, where nothing can show it: a grid scrolled through a thousand titles no longer keeps a
/// thousand posters (0.7 MB each at 175 %). Between the two edges a card stays as it is, so a page that moves a pixel
/// never makes and lets go the same card again. An episode's still on a series' page is asked for the same way.
/// </summary>
public static class CardReach
{
    /// <summary>A card's place, in the window's units.</summary>
    public readonly record struct Box(double Left, double Top, double Width, double Height)
    {
        public double Right => Left + Width;
        public double Bottom => Top + Height;
        /// <summary>As WPF's <c>Rect.IntersectsWith</c>: touching edges meet; a box of negative size meets nothing.</summary>
        public bool Meets(Box other) => Width >= 0 && Height >= 0 && other.Width >= 0 && other.Height >= 0
            && other.Left <= Right && other.Right >= Left && other.Top <= Bottom && other.Bottom >= Top;
    }

    /// <summary>The window and a window's width and height around it.</summary>
    public static Box Near(double width, double height) => new(-width, -height, 3 * width, 3 * height);

    /// <summary>The window and two of its widths and heights around it.</summary>
    public static Box Far(double width, double height) => new(-2 * width, -2 * height, 5 * width, 5 * height);

    /// <summary>A card's picture: true to make it (near the window), false to let it go (far from it), null to leave it as it is.</summary>
    public static bool? Pictured(Box card, double width, double height) =>
        card.Meets(Near(width, height)) ? true : !card.Meets(Far(width, height)) ? false : null;

    /// <summary>
    /// A poster of the grid lets go of its decoded image: beyond <see cref="Far"/>. Always farther than <see cref="Wanted"/>
    /// asks for one, for a list no taller than the window: a poster just asked for is never let go at once.
    /// </summary>
    public static bool Releases(Box card, double width, double height) => !card.Meets(Far(width, height));

    /// <summary>
    /// A card <paramref name="height"/> tall whose top is <paramref name="top"/> below the list's (whose visible part is
    /// <paramref name="viewport"/> tall) is asked for: on screen, or within <paramref name="margin"/> of it.
    /// </summary>
    public static bool Wanted(double top, double height, double viewport, double margin) => !Beyond(top, viewport, margin) && top + height >= -margin;

    /// <summary>Past the margin below the list: in reading order, every card after it is too.</summary>
    public static bool Beyond(double top, double viewport, double margin) => top > viewport + margin;
}
