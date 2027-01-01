namespace Mira.Core;

/// <summary>
/// The first screen of a film's page, « La une allégée » (ogsas, 2026-12-10; films only: a series' page has its own, <see cref="SeriesFront"/>):
/// the line in capitals over its logo, its facts, its copy in the right column, the veils over its picture and how
/// dark the shade under that column must be for its text to stay readable. Shared by Windows and the Mac.
/// </summary>
public static class FilmFront
{
    /// <summary>« A FILM BY MARTIN SCORSESE · 1976 » before capitals: its directors (two at most, joined by « & »), then its year; the year alone without a director, null with neither.</summary>
    public static string? Kicker(IReadOnlyList<string> directors, int? year)
    {
        var names = directors.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).Take(2).ToList();
        var by = names.Count > 0 ? L("Un film de ", "A film by ") + string.Join(" & ", names) : null;
        var parts = new[] { by, year is > 0 ? year.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : null }.Where(x => x is not null).ToList();
        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }
    public static string? Kicker(MediaItem item) => Kicker(item.Directors, item.ProductionYear);

    /// <summary>The line under the tagline: genres (three at most), length, rating and age, each null when unknown. The year went into <see cref="Kicker(MediaItem)"/>, the file into <see cref="Copy"/>.</summary>
    public sealed record FactLine(string? Genres, string? Length, string? Rating, string? Age);
    public static FactLine Facts(MediaItem item)
    {
        var genres = item.Genres.Select(x => x.Trim()).Where(x => x.Length > 0).Take(3).ToList();
        return new(genres.Count > 0 ? string.Join(", ", genres) : null, item.DurationLabel is { Length: > 0 } length ? length : null,
            item.CommunityRating is { } rating and > 0 ? Lang.Number(rating, "0.0") : null, item.OfficialRating?.Trim() is { Length: > 0 } age ? age : null);
    }

    /// <summary>« Your copy »: the file's labels (« 4K », « HDR10 », « 5.1 ») and the languages of its tracks, each once, in the tracks' order.</summary>
    public sealed record CopyFacts(IReadOnlyList<string> Labels, IReadOnlyList<string> Audio, IReadOnlyList<string> Subtitles)
    {
        public bool Empty => Labels.Count == 0 && Audio.Count == 0 && Subtitles.Count == 0;
    }
    public static CopyFacts Copy(MediaSource? source)
    {
        if (source is null) return new([], [], []);
        var labels = new List<string>();
        if (MediaQuality.Label(source) is { } picture) labels.AddRange(picture.Split('·', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        // The sound of the track played first (the file's default, else its first): « 5.1 », « 7.1 »; stereo says nothing.
        var audio = source.MediaStreams.Where(x => x.Type == "Audio").ToList();
        var main = audio.FirstOrDefault(x => x.IsDefault) ?? audio.FirstOrDefault();
        if (main?.Channels switch { 6 => "5.1", 8 => "7.1", _ => null } is { } layout) labels.Add(layout);
        static List<string> Names(IEnumerable<MediaStream> tracks) =>
            tracks.Select(x => PlayerText.Language(x.Language)).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        return new(labels, Names(audio), Names(source.MediaStreams.Where(x => x.Type == "Subtitle")));
    }

    /// <summary>
    /// A list of languages in « Your copy »: all of them up to <see cref="MostLanguages"/>, else the first ones and how many
    /// more (« English, French, Spanish, German and 17 more »): a film with 21 subtitle tracks pushed the column up on five lines.
    /// </summary>
    public static string Languages(IReadOnlyList<string> names)
    {
        if (names.Count <= MostLanguages) return string.Join(", ", names);
        var more = names.Count - (MostLanguages - 1);
        return string.Join(", ", names.Take(MostLanguages - 1)) + AndMore(more);
    }
    public const int MostLanguages = 5;

    /// <summary>
    /// The page narrower than this: no right column, the summary back under the facts. At 1240 the left column keeps 714
    /// beside it (112 from the left, the column's 330, 44 and 40 apart): its logo (640), its tagline (610) and its buttons
    /// fit. 1320 left the column out of every 1920-pixel screen at 150 % (1280 wide), seen on the Dell on 2026-12-10.
    /// </summary>
    public const double ColumnWidth = 1240;
    /// <summary>The window lower than this: a smaller logo, title and tagline.</summary>
    public const double ShortHeight = 700;
    /// <summary>What the picture leaves of the window at the bottom, for the next section's title to show (« Cast »).</summary>
    public const double PeekHeight = 68;
    /// <summary>The right column: its width and its margin from the right and bottom edges of the picture.</summary>
    public const double AsideWidth = 330, AsideMargin = 44;
    /// <summary>The shade under the right column: an ellipse this wide and tall, centred on the picture's bottom right corner.</summary>
    public const double ShadeWidth = 960, ShadeHeight = 880;
    /// <summary>The contrast the column's light grey text is given over the lightest point of its area: 5.5:1 at least, with room.</summary>
    public const double AimedContrast = 6;
    /// <summary>How wide the copy of the picture measured by <see cref="Strength"/> is.</summary>
    public const int MeasureWidth = 384;
    /// <summary>The shade's strength before the picture is measured.</summary>
    public const double DefaultStrength = .6;

    /// <summary>The soft slope of every veil: 0 before <paramref name="a"/>, 1 after <paramref name="b"/>, no corner between.</summary>
    public static double Smooth(double a, double b, double x)
    {
        var u = Math.Clamp((x - a) / (b - a), 0, 1);
        return u * u * (3 - 2 * u);
    }
    /// <summary>The black veil from the left, at <paramref name="x"/> (0 to 1 across the picture).</summary>
    public static double LeftVeil(double x) => .86 * (1 - Smooth(0, .62, x));
    /// <summary>The black veil from the top and the bottom, at <paramref name="y"/> (0 to 1 down the picture).</summary>
    public static double VerticalVeil(double y) => Math.Max(.4 * (1 - Smooth(0, .2, y)), Smooth(.42, .98, y));
    /// <summary>The shade under the right column at full strength, at <paramref name="t"/> (0 at the corner, 1 on the ellipse).</summary>
    public static double ShadeVeil(double t) => .94 * (1 - Smooth(.36, 1, t));
    /// <summary>A veil's gradient stops: enough of them that the slope shows no step (96, where the mockups drew 24).</summary>
    public static IReadOnlyList<(double Offset, double Alpha)> Stops(Func<double, double> veil, int count = 96) =>
        Enumerable.Range(0, count + 1).Select(i => (i / (double)count, Math.Clamp(veil(i / (double)count), 0, 1))).ToList();

    /// <summary>
    /// How strong the shade under the right column must be (0 to 1): the least for which its light grey text (#C7C7C7)
    /// keeps a contrast of 5.5:1 on the lightest point of the area it covers (the 99th percentile of luminance, the fixed
    /// veils included). The picture is drawn as Uniform to Fill, centred, in a hero of <paramref name="heroWidth"/> ×
    /// <paramref name="heroHeight"/>; the column's area is given in the hero's units.
    /// </summary>
    /// <remarks>
    /// Aimed at <see cref="AimedContrast"/> (6:1) on a copy <see cref="MeasureWidth"/> pixels wide: the mockups ogsas chose
    /// measured 5.8 to 6.1:1 on full renders, and a smaller copy blurs away the bright specks (Howl's sparks) that count.
    /// Taxi Driver comes out at 0.60, as in the mockups.
    /// </remarks>
    /// <param name="bgra">A small copy of the picture, 4 bytes a pixel (blue, green, red, alpha).</param>
    public static double Strength(ReadOnlySpan<byte> bgra, int width, int height, double heroWidth, double heroHeight, double left, double top, double right, double bottom)
    {
        return Dose(bgra, width, height, heroWidth, heroHeight, (left, top, right, bottom), .5, (x, y) => (1 - LeftVeil(x / heroWidth)) * (1 - VerticalVeil(y / heroHeight)),
            (x, y) => { double dx = (heroWidth - x) / ShadeWidth, dy = (heroHeight - y) / ShadeHeight; return ShadeVeil(Math.Min(1, Math.Sqrt(dx * dx + dy * dy))); }, AimedContrast) ?? DefaultStrength;
    }
    /// <summary>
    /// The least strength (0 to 1) of a shade for light grey text to keep <paramref name="aimed"/>:1 over the lightest point
    /// of <paramref name="area"/>, under veils that keep <paramref name="kept"/> of the light at a point of the page;
    /// <paramref name="shade"/> is that shade's own opacity there, at full strength. <paramref name="align"/>: where a
    /// picture larger than its place is held, 0 its top left corner, .5 its middle; <paramref name="down"/>: the same from top to bottom, when it is not held alike both ways; <paramref name="ink"/>: the grey of what is read over it. Null without a picture.
    /// </summary>
    internal static double? Dose(ReadOnlySpan<byte> bgra, int width, int height, double heroWidth, double heroHeight, (double Left, double Top, double Right, double Bottom) area, double align,
        Func<double, double, double> kept, Func<double, double, double> shade, double aimed, double? down = null, byte ink = 0xC7)
    {
        var (left, top, right, bottom) = area;
        if (width < 1 || height < 1 || bgra.Length < width * height * 4 || !(heroWidth > 0) || !(heroHeight > 0) || !(right > left) || !(bottom > top)) return null;
        // Uniform to Fill: the picture's scale that covers the hero, the overflow split as it is held.
        var scale = Math.Max(heroWidth / width, heroHeight / height);
        double offsetX = (heroWidth - width * scale) * align, offsetY = (heroHeight - height * scale) * (down ?? align);
        var samples = new List<(double R, double G, double B, double Veil, double Shade)>();
        const int columns = 64, rows = 64;
        for (var j = 0; j < rows; j++)
            for (var i = 0; i < columns; i++)
            {
                double x = left + (right - left) * (i + .5) / columns, y = top + (bottom - top) * (j + .5) / rows;
                var px = Math.Clamp((int)((x - offsetX) / scale), 0, width - 1); var py = Math.Clamp((int)((y - offsetY) / scale), 0, height - 1);
                var at = (py * width + px) * 4;
                samples.Add((bgra[at + 2] / 255d, bgra[at + 1] / 255d, bgra[at] / 255d, kept(x, y), shade(x, y)));
            }
        var ceiling = (Luminance(ink / 255d, ink / 255d, ink / 255d) + .05) / aimed - .05;
        bool Readable(double strength)
        {
            var lights = samples.Select(s => { var keep = s.Veil * (1 - strength * s.Shade); return Luminance(s.R * keep, s.G * keep, s.B * keep); }).Order().ToList();
            return lights[(int)Math.Floor(.99 * (lights.Count - 1))] <= ceiling;
        }
        if (Readable(0)) return 0;
        if (!Readable(1)) return 1;
        double low = 0, high = 1;
        for (var step = 0; step < 14; step++) { var mid = (low + high) / 2; if (Readable(mid)) high = mid; else low = mid; }
        return Math.Ceiling(high * 100) / 100;
    }
    /// <summary>
    /// The share of a logo's opaque pixels (alpha at least half) that are nearly black: relative luminance under DarkPixel,
    /// from BGRA straight or premultiplied; 0 without an opaque pixel.
    /// </summary>
    public static double DarkShare(byte[] bgra, int width, int height, bool premultiplied)
    {
        int opaque = 0, dark = 0; var end = Math.Min(bgra.Length, width * height * 4);
        for (var i = 0; i + 3 < end; i += 4)
        {
            var alpha = bgra[i + 3]; if (alpha < 128) continue;
            var k = premultiplied ? 1d / alpha : 1d / 255; opaque++;
            if (Luminance(Math.Min(1, bgra[i + 2] * k), Math.Min(1, bgra[i + 1] * k), Math.Min(1, bgra[i] * k)) < DarkPixel) dark++;
        }
        return opaque == 0 ? 0 : (double)dark / opaque;
    }
    /// <summary>
    /// A pixel darker than this (under 2:1 over black) nearly vanishes into the veils: Swing Girls' black, Les Bronzés'
    /// bordeaux (0.009 to 0.020), Dr. Strangelove's navy (0.036 to 0.044), measured on the Dell on 2026-12-10; Taxi Driver's
    /// red (0.110) and Ichi's (0.21) stay as drawn.
    /// </summary>
    public const double DarkPixel = .05;
    /// <summary>
    /// A film's logo with at least this share of nearly black pixels has those pixels lightened, their colour kept, the
    /// rest as drawn (LiftDark; ogsas, 2026-12-10: « SWING » of Swing Girls nearly vanished, a halo looked cheap, the whole
    /// logo in white made « LES BRONZÉS » one white blot; « C · Sombre éclairci, couleur gardée » chosen on real logos). Measured on the Dell: Swing Girls 90 %, Les Bronzés 49 % (its « font du Ski » all
    /// bordeaux), Dr. Strangelove about 41 % (« DOCTEUR » in navy); kept as drawn, their dark parts edges and shadows of light
    /// letters: Vivre sa vie 27 %, American Psycho 21 %, Jack 20 %, Taxi Driver and Ichi 0 %.
    /// </summary>
    public const double DarkLogoShare = .35;
    public static bool DarkLogo(byte[] bgra, int width, int height, bool premultiplied) => DarkShare(bgra, width, height, premultiplied) >= DarkLogoShare;
    /// <summary>The OKLab lightness a nearly black pixel with a colour is lifted to, its hue and chroma kept (about Ichi's red, 0.63).</summary>
    public const double LiftedLight = .66;
    /// <summary>
    /// The OKLab lightness of a nearly black pixel without a colour (chroma under 0.02: black, dark grey), an off-white:
    /// Swing Girls' « SWING » lifted to 0.66 looked mid grey and faded beside its red G (seen on the Dell; ogsas, 2026-12-10:
    /// « Blanc cassé pour le noir »). Between 0.02 and 0.06 of chroma, the two blend; Les Bronzés' bordeaux (0.09 to 0.11)
    /// and Dr. Strangelove's navy (0.12 to 0.15) stay at LiftedLight.
    /// </summary>
    public const double LiftedGrey = .9;
    /// <summary>
    /// A logo's nearly black pixels (DarkPixel) lightened to LiftedLight in OKLab, their hue, chroma and alpha kept (Les
    /// Bronzés' bordeaux to an old rose, Dr. Strangelove's navy to a light blue, black to an off-white: LiftedGrey), every other pixel
    /// as drawn: BGRA premultiplied or straight.
    /// </summary>
    public static void LiftDark(byte[] bgra, bool premultiplied)
    {
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            var alpha = bgra[i + 3]; if (alpha == 0) continue;
            var k = premultiplied ? 1d / alpha : 1d / 255;
            double r = Math.Min(1, bgra[i + 2] * k), g = Math.Min(1, bgra[i + 1] * k), b = Math.Min(1, bgra[i] * k);
            if (Luminance(r, g, b) >= DarkPixel) continue;
            var (light, a, bb) = ToOkLab(Linear(r), Linear(g), Linear(b));
            var grey = Math.Clamp((.06 - Math.Sqrt(a * a + bb * bb)) / .04, 0, 1);
            var (lr, lg, lb) = FromOkLab(Math.Max(light, LiftedLight + (LiftedGrey - LiftedLight) * grey), a, bb);
            var scale = premultiplied ? alpha : 255;
            bgra[i + 2] = (byte)Math.Round(Gamma(lr) * scale); bgra[i + 1] = (byte)Math.Round(Gamma(lg) * scale); bgra[i] = (byte)Math.Round(Gamma(lb) * scale);
        }
    }
    private static (double L, double A, double B) ToOkLab(double r, double g, double b)
    {
        var l = Math.Cbrt(.4122214708 * r + .5363325363 * g + .0514459929 * b);
        var m = Math.Cbrt(.2119034982 * r + .6806995451 * g + .1073969566 * b);
        var s = Math.Cbrt(.0883024619 * r + .2817188376 * g + .6299787005 * b);
        return (.2104542553 * l + .7936177850 * m - .0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + .4505937099 * s, .0259040371 * l + .7827717662 * m - .8086757660 * s);
    }
    private static (double R, double G, double B) FromOkLab(double light, double a, double b)
    {
        double l = Math.Pow(light + .3963377774 * a + .2158037573 * b, 3), m = Math.Pow(light - .1055613458 * a - .0638541728 * b, 3), s = Math.Pow(light - .0894841775 * a - 1.2914855480 * b, 3);
        return (4.0767416621 * l - 3.3077115913 * m + .2309699292 * s, -1.2684380046 * l + 2.6097574011 * m - .3413193965 * s, -.0041960863 * l - .7034186147 * m + 1.7076147010 * s);
    }
    private static double Gamma(double c) { c = Math.Clamp(c, 0, 1); return c <= .0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - .055; }
    private static double Luminance(double r, double g, double b) => .2126 * Linear(r) + .7152 * Linear(g) + .0722 * Linear(b);
    private static double Linear(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);

    /// <summary>
    /// The fine grain over the picture and its veils, which breaks the steps of an 8-bit gradient (an OLED shows them):
    /// <paramref name="size"/> × <paramref name="size"/> pixels, black or white, premultiplied BGRA, about 1 % opaque on
    /// average; the same tile every time (a fixed seed), drawn one grain pixel to one screen pixel.
    /// </summary>
    public static byte[] Grain(int size = 256, int seed = 1976)
    {
        var random = new Random(seed); var pixels = new byte[size * size * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            // 0 to 5 out of 255: 2.5 on average, 1 %.
            var alpha = (byte)random.Next(0, 6);
            var ink = random.Next(2) == 0 ? (byte)0 : alpha;
            pixels[i] = pixels[i + 1] = pixels[i + 2] = ink; pixels[i + 3] = alpha;
        }
        return pixels;
    }
    private static readonly byte[] GrainTile = Grain();

    /// <summary>
    /// The left veil, the top-and-bottom veil and the grain as one picture of <paramref name="width"/> ×
    /// <paramref name="height"/> screen pixels, premultiplied BGRA: black at the two veils together, the grain over them,
    /// one grain pixel per pixel. One layer to draw where three cost a software renderer a full pass each (Windows).
    /// </summary>
    public static byte[] Veils(int width, int height) => Veils(width, height, LeftVeil, VerticalVeil, null);
    /// <summary>The same with other slopes (a series'), and <paramref name="grain"/> how much of the grain is left at a height (0 to 1).</summary>
    internal static byte[] Veils(int width, int height, Func<double, double> left, Func<double, double> vertical, Func<double, double>? grain)
    {
        const int size = 256;
        var across = new double[width]; var down = new double[height];
        for (var x = 0; x < width; x++) across[x] = 1 - Math.Clamp(left((x + .5) / width), 0, 1);
        for (var y = 0; y < height; y++) down[y] = 1 - Math.Clamp(vertical((y + .5) / height), 0, 1);
        var pixels = new byte[width * height * 4];
        Parallel.For(0, height, y =>
        {
            int row = y * width * 4, tile = y % size * size * 4; var keep = down[y]; var share = grain?.Invoke((y + .5) / height) ?? 1;
            for (var x = 0; x < width; x++)
            {
                int at = row + x * 4, speck = tile + x % size * 4;
                var ink = GrainTile[speck + 3] / 255d * share;
                pixels[at] = pixels[at + 1] = pixels[at + 2] = share < 1 ? (byte)Math.Round(GrainTile[speck] * share) : GrainTile[speck];
                pixels[at + 3] = (byte)Math.Round((ink + (1 - across[x] * keep) * (1 - ink)) * 255);
            }
        });
        return pixels;
    }
}
