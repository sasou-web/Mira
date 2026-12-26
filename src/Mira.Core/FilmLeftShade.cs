namespace Mira.Core;

/// <summary>
/// The shade under a film's facts and summary when its page is too narrow for the right column (<see cref="FilmFront.ColumnWidth"/>):
/// the summary is then on the left, where only the film's soft veils darken the picture, and its end was lost over a light
/// one (1.2:1 over white at 960 × 600). The same oval as under a series' words (<see cref="SeriesFront"/>), dosed for the
/// picture: none of it where the veils are enough, so that those pages keep their look. Shared by Windows and the Mac.
/// </summary>
public static class FilmLeftShade
{
    /// <summary>The summary's width at most, and the facts' over it.</summary>
    public const double TextWidth = 660;
    /// <summary>The oval's size, and its slope from its middle (0) to its edge (1).</summary>
    public const double Width = 2 * SeriesFront.ShadeAcross, Height = 2 * SeriesFront.ShadeDown;
    public static double Veil(double t) => SeriesFront.ShadeVeil(t);
    /// <summary>Where the oval's box starts, for words that start at <paramref name="left"/> over buttons that start at <paramref name="buttons"/>.</summary>
    public static double Left(double left) => left + SeriesFront.ShadeRight - SeriesFront.ShadeAcross;
    public static double Top(double buttons) => SeriesFront.ShadeTop(buttons);

    /// <summary>
    /// How strong it must be (0 to 1) for the light grey words from <paramref name="top"/> to <paramref name="bottom"/> to
    /// stay readable: <see cref="FilmFront.Strength"/>'s measure, under a film's veils. The picture is held by its middle.
    /// </summary>
    /// <param name="bgra">A small copy of the picture, 4 bytes a pixel (blue, green, red, alpha).</param>
    public static double Strength(ReadOnlySpan<byte> bgra, int width, int height, double heroWidth, double heroHeight, double left, double top, double bottom, double buttons)
    {
        double centreX = left + SeriesFront.ShadeRight, centreY = buttons - SeriesFront.ShadeOver;
        return FilmFront.Dose(bgra, width, height, heroWidth, heroHeight, (left, top, Math.Min(left + TextWidth, heroWidth - FilmFront.AsideMargin), bottom), .5,
            (x, y) => (1 - FilmFront.LeftVeil(x / heroWidth)) * (1 - FilmFront.VerticalVeil(y / heroHeight)),
            (x, y) => { double dx = (x - centreX) / SeriesFront.ShadeAcross, dy = (y - centreY) / SeriesFront.ShadeDown; return Veil(Math.Sqrt(dx * dx + dy * dy)); }, SeriesFront.AimedContrast) ?? 0;
    }
}
