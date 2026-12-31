namespace Mira.Core;

/// <summary>
/// Home's first screen, « The picture down to the bottom » (ogsas, 2026-12-24, mock-up C among three; Windows and Mac):
/// the banner's picture fills the window and « Continue watching » lies on it, whole, whatever the window's size. Where
/// the row, the texts and the veils go, the line of facts, and how strong the shade under the texts must be. In the
/// page's units, from the window's top left corner.
/// </summary>
public static class HomeFront
{
    /// <summary>Between two cards of the row.</summary>
    public const double Gap = 22;
    /// <summary>What the page keeps on both sides of its rows (110 and 40).</summary>
    public const double Sides = 150;
    /// <summary>The row's bottom from the window's, and the buttons' from the row's top.</summary>
    public const double RowFoot = 18, OverRow = 30;
    /// <summary>The texts' bottom from the banner's when no row lies on it.</summary>
    public const double PlainFoot = 56;
    /// <summary>The buttons, the line of facts, and what separates the name, the facts and the buttons.</summary>
    public const double Buttons = 46, FactsLine = 19, UnderName = 24, UnderFacts = 22;
    /// <summary>The bars' right edge from the window's.</summary>
    public const double BarsEdge = 52;
    /// <summary>The name never starts higher than this: the window's buttons and the group's chip are above.</summary>
    public const double Top = 80;
    /// <summary>The tallest logo, on a window narrower than <see cref="Narrow"/>, and the least before the row leaves the picture.</summary>
    public const double LogoMost = 150, LogoNarrow = 72, LogoLeast = 60, LogoWidth = 540;
    public const double Narrow = 1100;

    /// <summary>
    /// The cards of « Continue watching » in a row <paramref name="available"/> wide: always a whole number of them, three
    /// at least, their width rounded down so that the last one never lights the arrows for nothing.
    /// </summary>
    public static (int Columns, double Width) Cards(double available)
    {
        var columns = Math.Max(3, (int)Math.Round((available + Gap) / 342, MidpointRounding.AwayFromZero));
        return (columns, Math.Max(1, Math.Floor((available - Gap * (columns - 1)) / columns)));
    }

    /// <summary>Where Home's first screen puts everything.</summary>
    /// <param name="Row">The first row lies on the picture; else it follows it, as on a Home that starts with another row.</param>
    /// <param name="Height">The banner's height.</param>
    /// <param name="RowTop">The top of the row on the picture; without one, where it would be for the texts and the veils.</param>
    /// <param name="Foot">The buttons' bottom, from the banner's.</param>
    /// <param name="Logo">The logo's largest height.</param>
    /// <param name="Room">The room over the facts for a name written out.</param>
    public sealed record Place(bool Row, double Height, double RowTop, double Foot, double Logo, double Room)
    {
        /// <summary>The line of facts, from the banner's top.</summary>
        public double FactsTop => Height - Foot - Buttons - UnderFacts - FactsLine;
    }
    /// <summary>
    /// Home's first screen in a window <paramref name="width"/> × <paramref name="height"/>. <paramref name="row"/>: the
    /// height of « Continue watching » as it is drawn (its title to its cards' last line), 0 when it is not what comes
    /// first under the banner. Too low a window for the row and a logo of <see cref="LogoLeast"/>: the banner's own height
    /// (<paramref name="least"/> to <paramref name="most"/>, 70 % of the window), the row under it.
    /// </summary>
    public static Place Lay(double width, double height, double row, double least, double most)
    {
        const double words = Buttons + UnderFacts + FactsLine + UnderName;
        var tallest = width < Narrow ? LogoNarrow : LogoMost;
        var top = Math.Floor(height - RowFoot - row);
        var room = top - OverRow - words - Top;
        if (row > 0 && room >= LogoLeast) return new(true, height, top, height - top + OverRow, Math.Min(tallest, room), room);
        var plain = Math.Clamp(height * .70, least, most);
        room = Math.Max(LogoLeast, plain - PlainFoot - words - Top);
        return new(false, plain, plain - PlainFoot + OverRow, PlainFoot, Math.Min(tallest, room), room);
    }
    /// <summary>How far down the page the banner holds still: about what it was before its picture filled the window.</summary>
    public static double StillAfter(double height, double least, double most) => Math.Clamp(height * .70, least, most) * .65;

    /// <summary>
    /// The one line under the name: « 2004 · 1 hr 59 min · Fantasy, Animation, Adventure · ★ 8.4 »; a series: how many
    /// seasons for a length; an episode: « S01 · E03 », its length and its series' genres, without the rating (its series'
    /// is on its page). What is not known is left out. A series given as its own <paramref name="series"/>: its seasons
    /// counted without the specials (<see cref="JellyfinClient.SeasonCountAsync"/>).
    /// </summary>
    public static IReadOnlyList<string> Facts(MediaItem item, MediaItem? series = null, int genres = 3)
    {
        var parts = new List<string?>();
        var episode = item.Type == "Episode";
        if (episode) { if (item.IndexNumber is { } number) { parts.Add($"S{item.ParentIndexNumber ?? 1:00}"); parts.Add($"E{number:00}"); } }
        else parts.Add(item.ProductionYear is > 0 and var year ? year.ToString(System.Globalization.CultureInfo.InvariantCulture) : null);
        parts.Add(item.Type == "Series" ? (series ?? item).ChildCount is > 0 and var seasons ? Count(seasons, "saison", "saisons", "season", "seasons") : null : item.DurationLabel);
        parts.Add(string.Join(", ", (series ?? item).Genres.Select(x => x.Trim()).Where(x => x.Length > 0).Take(genres)));
        if (!episode && item.CommunityRating is { } rating and > 0) parts.Add("★ " + Number(rating, "0.0"));
        return [.. parts.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!)];
    }
    /// <summary>The same with as many genres as <paramref name="fits"/> allows, three at most: a line too long loses a genre, never its end.</summary>
    public static IReadOnlyList<string> Facts(MediaItem item, MediaItem? series, Func<IReadOnlyList<string>, bool> fits)
    {
        for (var genres = 3; genres > 0; genres--) if (Facts(item, series, genres) is var facts && fits(facts)) return facts;
        return Facts(item, series, 0);
    }
    /// <summary>Between two facts.</summary>
    public const string Dot = "  ·  ";

    /// <summary>The black veil from the left, at <paramref name="x"/> (0 to 1 across a picture <paramref name="width"/> wide): stronger and longer on a narrow window, whose texts take more of it.</summary>
    public static double LeftVeil(double x, double width) => width < Narrow ? .86 * (1 - FilmFront.Smooth(0, .84, x)) : .82 * (1 - FilmFront.Smooth(0, .68, x));
    /// <summary>
    /// The black veil from the top and the bottom, at <paramref name="y"/> from the banner's top: it starts 300 over the
    /// row, and the picture is wholly black before the banner's end, so that no line shows where the page goes on. The top
    /// is dark enough for the window's own buttons over a white picture.
    /// </summary>
    public static double VerticalVeil(double y, double height, double rowTop) =>
        Math.Max(.42 * (1 - FilmFront.Smooth(0, .2, y / height)), FilmFront.Smooth(rowTop - 300, Math.Min(rowTop + 150, height - 6), y));
    /// <summary>The veils and the grain as one picture (<see cref="FilmFront.Veils(int, int)"/>), <paramref name="scale"/> pixels a unit; no grain where the picture is black.</summary>
    public static byte[] Veils(int width, int height, double scale, double rowTop)
    {
        double across = width / scale, down = height / scale;
        return FilmFront.Veils(width, height, x => LeftVeil(x, across), y => VerticalVeil(y * down, down, rowTop), y => 1 - FilmFront.Smooth(rowTop - 40, Math.Min(rowTop + 130, down - 8), y * down));
    }

    /// <summary>The shade under the texts, an oval: its half width and height, its centre from their left edge, on the line of facts.</summary>
    public const double ShadeAcross = 520, ShadeDown = 230, ShadeRight = 230;
    /// <summary>The shade's strength before the picture is measured.</summary>
    public const double DefaultStrength = .3;
    /// <summary>The oval at full strength, at <paramref name="t"/> (0 at its centre, 1 on its edge).</summary>
    public static double ShadeVeil(double t) => SeriesFront.ShadeVeil(t);
    /// <summary>
    /// How strong the oval must be for the line of facts to keep 4.5:1 over the lightest point under it, 0 when the veils
    /// are enough (<see cref="FilmFront.Strength"/>, for a picture held by its top and centred across). The area measured is
    /// the line's own, and never less than <see cref="FactsWidth"/>: short facts get the same shade as usual ones.
    /// </summary>
    /// <param name="bgra">A small copy of the picture, 4 bytes a pixel.</param>
    /// <param name="left">The texts' left edge.</param>
    /// <param name="line">How wide the line of facts is.</param>
    public static double Strength(ReadOnlySpan<byte> bgra, int width, int height, double heroWidth, Place place, double left, double line = 0)
    {
        double top = place.FactsTop, centreX = left + ShadeRight, centreY = top + FactsLine / 2;
        return FilmFront.Dose(bgra, width, height, heroWidth, place.Height, (left, top, left + Math.Max(FactsWidth, line), top + FactsLine), .5,
            (x, y) => (1 - LeftVeil(x / heroWidth, heroWidth)) * (1 - VerticalVeil(y, place.Height, place.RowTop)),
            (x, y) => { double dx = (x - centreX) / ShadeAcross, dy = (y - centreY) / ShadeDown; return ShadeVeil(Math.Sqrt(dx * dx + dy * dy)); }, SeriesFront.AimedContrast, down: 0) ?? DefaultStrength;
    }
    /// <summary>How wide the line of facts is taken to be, at least, by <see cref="Strength"/>: most of them are shorter.</summary>
    public const double FactsWidth = 440;
}
