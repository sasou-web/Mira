using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>
/// The first screen of a series' page, « Droit aux épisodes » (chosen by ogsas on 2026-12-24, /mnt/project-files/fiche-anime/):
/// the first row of episodes whole as the page opens, its picture, name and date; the title's picture takes the rest. Shared
/// by Windows and the Mac. It depends on the page's size and on what is known as it opens, never on what comes after.
/// </summary>
public static class SeriesFront
{
    /// <summary>Nothing of the text goes over this from the page's top: the back arrow is there.</summary>
    public const double Top = 92;
    /// <summary>Under a tile's picture, its name and its date (49), then 5 to the window's edge.</summary>
    public const double Names = 54;
    /// <summary>The logo's least and usual height; past 900 of page it grows, to <see cref="LogoMost"/> at 1100.</summary>
    public const double LogoLeast = 72, LogoUsual = 140, LogoMost = 160, LogoWidth = 520;
    /// <summary>The text's width: its summary and its tagline (the shade covers them).</summary>
    public const double TextWidth = 560;
    public const int SummaryLines = 2;
    /// <summary>The height of the line of facts.</summary>
    public const double FactsLine = 19;
    /// <summary>The title's name in place of a logo: its largest and least size.</summary>
    public const double NameMost = 68, NameLeast = 34;
    /// <summary>A film's or an episode's name goes smaller before its end is cut: beside the right column, its text is narrower.</summary>
    public const double FilmLeast = 28;

    /// <summary>
    /// Where things are, from the page's top: <paramref name="Still"/> a tile's picture, <paramref name="Logo"/> the logo's
    /// greatest height, <paramref name="Buttons"/> the buttons' bottom, <paramref name="Line"/> the line of the seasons,
    /// <paramref name="Tiles"/> the first row, <paramref name="Hero"/> the end of the title's picture (the line stands on it).
    /// </summary>
    public sealed record Place(double Still, double Logo, double Buttons, double Line, double Tiles, double Hero)
    {
        /// <summary>From the buttons to the picture's end.</summary>
        public double UnderButtons => Hero - Buttons;
        /// <summary>How far the page's body goes up over the picture.</summary>
        public double Rise => Hero - Line;
        /// <summary>From the line of the seasons to the tiles.</summary>
        public double UnderLine => Tiles - Line - SeasonLine.Height;
    }

    /// <param name="grid">The tiles' width.</param>
    /// <param name="height">The page's.</param>
    /// <param name="words">The text from under the logo to the buttons' bottom.</param>
    /// <param name="inset">What the window's own bar takes at the top (the Mac's).</param>
    public static Place Lay(double grid, double height, double words, double inset = 0)
    {
        var still = Still(grid); var low = height < FilmFront.ShortHeight; double under = low ? 22 : 32, down = low ? 54 : 58;
        var wanted = Wanted(height, still); var top = Top + inset;
        var logo = Math.Clamp(wanted - top - words, LogoLeast, LogoUsual + (LogoMost - LogoUsual) * Math.Clamp((height - 900) / 200, 0, 1));
        var buttons = Math.Max(wanted, top + logo + words); var line = buttons + under; var tiles = line + down;
        return new(still, logo, buttons, line, tiles, tiles - 20);
    }
    /// <summary>A tagline shows only where the row still fits whole with it, the logo at its least.</summary>
    public static bool Fits(double grid, double height, double words, double inset = 0) => Wanted(height, Still(grid)) >= Top + inset + LogoLeast + words;
    private static double Still(double grid) => Math.Round(EpisodeTiles.Width(grid) * 9 / 16, MidpointRounding.AwayFromZero);
    private static double Wanted(double height, double still) => height < FilmFront.ShortHeight ? height - still - Names - 54 - 22 : height - still - Names - 58 - 32;

    /// <summary>
    /// The largest size at which the title's name fits the logo's room (<paramref name="room"/>) on two lines, from what
    /// <paramref name="measured"/> says it takes at a size (its lines, its height); the least one when none does: it is then cut.
    /// </summary>
    public static double NameSize(double room, Func<double, (int Lines, double Height)> measured, double most = NameMost, double least = NameLeast)
    {
        for (var size = most; size > least; size -= 2)
            if (measured(size) is { Lines: <= 2, Height: var height } && height <= room + .5) return size;
        return least;
    }
    public static double NameLine(double size) => Math.Round(size * 70 / 68);

    /// <summary>
    /// The longest beginning of a summary that <paramref name="fits"/> (with « … Read more » after it), cut between two
    /// words, without the comma or the dash it would end on; between two characters in Japanese, Chinese or Thai, which put
    /// no space between words, as a line's end does there (the whole summary showed, « Read more » after it).
    /// </summary>
    public static string Cut(string text, Func<string, bool> fits)
    {
        var characters = System.Globalization.StringInfo.ParseCombiningCharacters(text).Where(i => i > 0).ToList();
        var ends = characters.Where(i => char.IsWhiteSpace(text[i]) ? !char.IsWhiteSpace(text[i - 1]) : Unspaced(text[i]) && !char.IsWhiteSpace(text[i - 1]) || Unspaced(text[i - 1])).ToList();
        string At(int end) => text[..end].TrimEnd(' ', '\n', '\r', '\t', '\u00A0', '\u202F', '\u3000', ',', ';', ':', '.', '…', '-', '–', '—', '、', '。', '，', '：', '；', '・', '「', '『', '（');
        string? Longest(List<int> places)
        {
            if (places.Count == 0) return null;
            int low = 0, high = places.Count - 1;
            while (low < high) { var middle = (low + high + 1) / 2; if (fits(At(places[middle]))) low = middle; else high = middle - 1; }
            return At(places[low]);
        }
        var cut = Longest(ends);
        // A first word longer than the room itself: cut inside it.
        if ((cut is null || !fits(cut)) && Longest(characters) is { } inside && fits(inside)) return inside;
        return cut ?? text;
    }
    /// <summary>A letter of a script written without spaces: Thai to Burmese, Khmer, and kana, ideographs, their punctuation and their second halves.</summary>
    private static bool Unspaced(char c) => c is >= '\u0E00' and <= '\u109F' and not (>= '\u0F00' and <= '\u0FFF') or >= '\u1780' and <= '\u17FF' or >= '\u3001' and <= '\u9FFF' and not (>= '\u3130' and <= '\u318F') or >= '\uF900' and <= '\uFAFF' or >= '\uFF01' and <= '\uFF9F' or >= '\uD840' and <= '\uD8BF';

    /// <summary>« 2023 – 2024 · Ended · ★ 8.8 · FR-12 »: the series alone; its seasons are the pills, its files <see cref="Copy"/>, when an episode ends <see cref="PlayTip"/>.</summary>
    public static string Facts(MediaItem series) => string.Join("  ·  ", TitleDates.Years(series)
        .Append(series.CommunityRating is { } rating and > 0 ? "★ " + Number(rating, "0.0") : "").Append(series.OfficialRating?.Trim() ?? "").Where(x => x.Length > 0));

    public static string CopyLabel => L("TES FICHIERS", "YOUR COPY");
    /// <summary>« 2 seasons · 1080p · 40 GB », under the episodes: how many seasons, the picture of the episode to go on with, all of its files. Null when none is known. The seasons are those of its <paramref name="episodes"/> once read, as its pills name them: Jellyfin counts the specials as one more.</summary>
    public static string? Copy(MediaItem series, string? picture, string? size, IReadOnlyList<MediaItem>? episodes = null)
    {
        var parts = new[] { (episodes is { Count: > 0 } ? EpisodePages.Seasons(episodes) : series.ChildCount) is > 0 and var seasons ? Count(seasons, "saison", "saisons", "season", "seasons") : null, picture, size }.Where(x => !string.IsNullOrEmpty(x)).ToList();
        return parts.Count > 0 ? string.Join("  ·  ", parts) : null;
    }

    /// <summary>The bubble of Lecture on a series: « What She Lost · Ends at 22:46 », the episode it plays and when it would end. Null for none.</summary>
    public static string? PlayTip(MediaItem? episode, DateTime now, bool resume)
    {
        if (episode is null) return null;
        var parts = new[] { episode.Name?.Trim(), MediaQuality.EndsAt(episode, now, resume) }.Where(x => !string.IsNullOrEmpty(x)).ToList();
        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }

    // The veils: softer and lower than a film's, for a text that ends higher; the shade, an oval under the facts and the summary.

    /// <summary>The black veil from the left, at <paramref name="x"/> (0 to 1 across a picture <paramref name="width"/> wide): gone at two thirds, or 200 past the text.</summary>
    public static double LeftVeil(double x, double width) => .88 * (1 - FilmFront.Smooth(0, LeftVeilEnds(width), x));
    public static double LeftVeilEnds(double width) => Math.Max(.66, 872 / Math.Max(1, width));
    public static double VerticalVeil(double y) => Math.Max(.4 * (1 - FilmFront.Smooth(0, .2, y)), FilmFront.Smooth(.48, .985, y));
    /// <summary>The oval at full strength, at <paramref name="t"/> (0 at its centre, 1 on its edge).</summary>
    public static double ShadeVeil(double t) => 1 - FilmFront.Smooth(.3, 1, t);
    /// <summary>How much of a film's grain (<see cref="FilmFront.Grain"/>) is left at <paramref name="y"/>: none where the picture is black.</summary>
    public static double GrainLeft(double y) => 1 - FilmFront.Smooth(.66, .94, y);
    /// <summary>The oval: its half width and height, its centre from the text's left edge and over the buttons' bottom.</summary>
    public const double ShadeAcross = 560, ShadeDown = 250, ShadeRight = 350, ShadeOver = 96;
    /// <summary>The oval's top, from the page's.</summary>
    public static double ShadeTop(double buttons) => buttons - ShadeOver - ShadeDown;
    /// <summary>The oval's strength before the picture is measured, and its least.</summary>
    public const double ShadeLeast = .42;
    /// <summary>The contrast given to the light grey text over the lightest point under it: 4.5:1 at least, with room.</summary>
    public const double AimedContrast = 5;

    /// <summary>The veils and the grain as one picture (<see cref="FilmFront.Veils(int, int)"/>); <paramref name="pageWidth"/>: the picture's width in the page's units.</summary>
    public static byte[] Veils(int width, int height, double pageWidth) => FilmFront.Veils(width, height, x => LeftVeil(x, pageWidth), VerticalVeil, GrainLeft);

    /// <summary>
    /// How strong the oval must be for the facts and the summary to stay readable over this picture, as
    /// <see cref="FilmFront.Strength"/> for a film's column; never under <see cref="ShadeLeast"/>.
    /// </summary>
    /// <param name="left">The text's left edge; <paramref name="top"/> and <paramref name="bottom"/>: its facts' top, its summary's bottom, in the page's units.</param>
    /// <param name="middle">The picture is centred (the Mac); else it keeps its top left corner (Windows).</param>
    public static double Strength(ReadOnlySpan<byte> bgra, int width, int height, double heroWidth, double heroHeight, double left, double top, double bottom, double buttons, bool middle)
    {
        double centreX = left + ShadeRight, centreY = buttons - ShadeOver;
        return Math.Max(ShadeLeast, FilmFront.Dose(bgra, width, height, heroWidth, heroHeight, (left, top, left + TextWidth, bottom), middle ? .5 : 0,
            (x, y) => (1 - LeftVeil(x / heroWidth, heroWidth)) * (1 - VerticalVeil(y / heroHeight)),
            (x, y) => { double dx = (x - centreX) / ShadeAcross, dy = (y - centreY) / ShadeDown; return ShadeVeil(Math.Sqrt(dx * dx + dy * dy)); }, AimedContrast) ?? ShadeLeast);
    }
}
