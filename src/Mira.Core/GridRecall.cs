namespace Mira.Core;

/// <summary>
/// A long page of the library's grid found again (Mira for Windows, the rail's pages kept as they were left: PageMemory;
/// smoothness lot 6, 2026-12-06). Every card of it was added and laid out in one go before the list went back where it
/// was: hundreds of posters for a page scrolled far. Now only the rows that start above the place it was left plus two
/// screens (the screen and one below it) come at once; the rest come a row at each frame once the page has arrived
/// (MainWindow.GrowGrid), the grid kept at its whole height meanwhile (MinHeight) so that the list and its bar stand as
/// before. Every poster of the grid is as tall (its picture, its two lines, its gap): the rows are counted, not measured.
/// </summary>
public static class GridRecall
{
    /// <summary>
    /// How many of <paramref name="total"/> cards, <paramref name="columns"/> a row and <paramref name="pitch"/> apart
    /// from row to row, a grid whose top lies <paramref name="gridTop"/> down the page adds at once to show the page
    /// scrolled to <paramref name="offset"/> in a list <paramref name="viewport"/> tall: every row that starts above
    /// <paramref name="offset"/> + 2 × <paramref name="viewport"/>, one row at least. All of them when the grid's shape
    /// is unknown.
    /// </summary>
    public static int Cards(int total, int columns, double gridTop, double pitch, double offset, double viewport)
    {
        if (total <= 0) return 0;
        if (columns <= 0 || !(pitch > 0) || !(viewport > 0) || !double.IsFinite(gridTop) || !double.IsFinite(offset)) return total;
        var rows = Math.Ceiling((Math.Max(0, offset) + 2 * viewport - gridTop) / pitch);
        return (int)Math.Clamp(Math.Max(1, rows) * columns, 1, total);
    }

    /// <summary>The grid's height once its <paramref name="total"/> cards are all in: its rows, each <paramref name="pitch"/> tall.</summary>
    public static double Height(int total, int columns, double pitch) =>
        total <= 0 || columns <= 0 || !(pitch > 0) ? 0 : Math.Ceiling(total / (double)columns) * pitch;
}
