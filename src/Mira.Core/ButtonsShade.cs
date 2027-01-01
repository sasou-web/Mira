namespace Mira.Core;

/// <summary>
/// The shade behind the window's own buttons at the top of a page that opens on its picture (a title, a collection, a title
/// of Discover): none over a dark picture, over a light one just enough for the white buttons to stay readable (ogsas,
/// 2027-01-01: they paled over Blue Box's sky). It is the shade that comes as the page goes down (the player's top one,
/// <see cref="PlayerShades.Top"/>, Windows' style TopShade), already there in part: one shade, never two that cross.
/// </summary>
public static class ButtonsShade
{
    /// <summary>The shade's height, the style TopShade's.</summary>
    public const double Height = 108;
    /// <summary>The three buttons, from the window's right edge, and where their glyphs are, from its top.</summary>
    public const double Width = 138, Top = 8, Bottom = 24;
    /// <summary>The contrast given to their light grey over the lightest point under them: 4.5:1 at least (3:1 is an icon's least, and they are thin), with room for the page's grain.</summary>
    public const double AimedContrast = 4.7;

    /// <summary>The black veil at the top of an episode's picture, a collection's or Discover's, gone at <paramref name="ends"/> (0 to 1 down the picture).</summary>
    public static Func<double, double> PlainVeil(double ends) => y => .4 * (1 - Math.Clamp(y / ends, 0, 1));

    /// <summary>The shade once the page has gone <paramref name="offset"/> down: what its picture needs at the top, whole 160 px down, sooner over a light picture (its own black leaves fast in a small window).</summary>
    public static double At(double strength, double offset) => Math.Clamp(strength + offset / 160 * (1 + strength), 0, 1);

    /// <summary>
    /// How strong the shade must be (0 to 1) at the top of the page over this picture, drawn as Uniform to Fill from its top left corner, under
    /// <paramref name="veil"/>, the page's own black at a height of the picture (0 to 1); 0 without a picture.
    /// </summary>
    /// <param name="bgra">A small copy of the picture, 4 bytes a pixel (blue, green, red, alpha).</param>
    public static double Strength(ReadOnlySpan<byte> bgra, int width, int height, double heroWidth, double heroHeight, Func<double, double> veil) =>
        FilmFront.Dose(bgra, width, height, heroWidth, heroHeight, (heroWidth - Width, Top, heroWidth, Bottom), 0,
            (_, y) => 1 - veil(y / heroHeight), (_, y) => PlayerShades.Top(y / Height), AimedContrast, ink: 0xF5) ?? 0;
}
