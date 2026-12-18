namespace Mira.Core;

/// <summary>
/// The cards of the library's grid that exist, Windows and Mac (2026-12-11, a library of 5,000 films): only those of the
/// rows on screen and within <c>margin</c> of it, above and below. Every card of the grid was a real control until then,
/// built as its page of titles came: at the end of a library of 5,000 films (the Dell, Windows), 5,000 cards held 1.6 GB
/// and each input waited up to a second behind their layout and their pictures' turns. The grid keeps its whole height
/// from the count of its titles (every poster is as tall: its picture, its two lines, its gap), so that the list and its
/// bar stand as they would with every card there; the rows that come near the screen are made as it scrolls, those that
/// go far from it are put away.
/// </summary>
public static class GridWindow
{
    /// <summary>
    /// The first card and the one past the last of <paramref name="total"/> cards, <paramref name="columns"/> a row and
    /// <paramref name="pitch"/> apart from row to row, that a list <paramref name="viewport"/> tall needs when its top lies
    /// <paramref name="top"/> below the grid's top (negative: the grid starts lower on screen): whole rows from
    /// <paramref name="margin"/> above the screen to <paramref name="margin"/> below it. None when the grid lies wholly out
    /// of that reach; the first rows (as many as the screen and its margin hold) when its shape is not known yet.
    /// </summary>
    public static (int First, int End) Range(int total, int columns, double pitch, double top, double viewport, double margin)
    {
        if (total <= 0) return (0, 0);
        if (columns <= 0 || !(pitch > 0) || !double.IsFinite(top) || !(viewport > 0) || !double.IsFinite(viewport)) return (0, Math.Min(total, Guess));
        margin = double.IsFinite(margin) ? Math.Max(0, margin) : 0;
        var rows = (total + columns - 1) / columns;
        var first = (int)Math.Floor((top - margin) / pitch);
        var end = (int)Math.Ceiling((top + viewport + margin) / pitch);
        first = Math.Clamp(first, 0, rows); end = Math.Clamp(end, first, rows);
        // Both within the count: a list cut short far down (a last row half full, read at the old place) gave a first
        // card past the end, and the grid's code an empty range of negative length (GPT-G03).
        return (Math.Min(total, first * columns), Math.Min(total, end * columns));
    }

    /// <summary>The cards made before the grid has a shape (not laid out yet): enough for a first screen at any size.</summary>
    public const int Guess = 48;

    /// <summary>The grid's height with its <paramref name="total"/> cards: its rows, each <paramref name="pitch"/> tall.</summary>
    public static double Height(int total, int columns, double pitch) =>
        total <= 0 || columns <= 0 || !(pitch > 0) ? 0 : Math.Ceiling(total / (double)columns) * pitch;
}
