using System.Globalization;

namespace Mira.Core;

/// <summary>
/// « Taille et style des sous-titres » (Réglages, Windows and Mac): size, a dark box behind the text, its colour, bold and
/// how high on the screen, as mpv options. Every text subtitle follows them (ogsas, 2026-12-21): an anime's styled ASS
/// too, whose dialogue is drawn as a plain SRT (sub-ass-override « force »), while its signs, drawings and karaoke placed
/// on the picture (\pos, \move, \p) keep their own look, as does a word coloured or sized by a tag inside the line.
/// Subtitles in pictures (PGS, DVD) can only follow the size (<see cref="PictureScale"/>) and the height. An mpv chosen
/// by hand may predate sub-border-style (0.39): there, sub-back-color with an offset draws the box, and the options it
/// does not know are left out.
/// </summary>
public static class SubtitleStyle
{
    public const string White = "White", Yellow = "Yellow";
    /// <summary>The box: three quarters black, its margin in mpv's scaled pixels, as mpv's own « sub-box » profile.</summary>
    public const string Box = "#C0000000", BoxMargin = "4";
    /// <summary>The text's colour, for mpv and the preview.</summary>
    public static string Color(string? name) => name == Yellow ? "#FFE14D" : "#FFFFFF";
    /// <summary>
    /// The heights offered, as mpv's sub-pos: 100 is its own place, just above the bottom. Never below it: libass may cut
    /// a text subtitle under 100.
    /// </summary>
    public static IReadOnlyList<(int Position, string Label)> Heights => [(100, L("En bas", "At the bottom")), (94, L("Un peu plus haut", "A little higher")), (88, L("Plus haut", "Higher")), (82, L("Bien plus haut", "Much higher"))];
    /// <summary>The height offered closest to a saved one (a hand-edited settings file may hold anything).</summary>
    public static int Height(int position) => Heights.MinBy(x => Math.Abs(x.Position - position)).Position;

    /// <summary>The size Réglages start from, and how far « − » and « + » of the player's ⋮ go (Windows' slider: 20 to 70).</summary>
    public const int DefaultSize = 40, SizeStep = 4, SmallestSize = 20, LargestSize = 70;
    /// <summary>
    /// A size one step smaller or larger (<paramref name="steps"/> −1 or 1), 0: back to the default; kept between
    /// <paramref name="smallest"/> and <paramref name="largest"/> (the Mac's slider: 24 to 64).
    /// </summary>
    public static int Resized(int size, int steps, int smallest = SmallestSize, int largest = LargestSize) =>
        Math.Clamp(steps == 0 ? DefaultSize : size + steps * SizeStep, smallest, largest);

    /// <summary>How far subtitles in pictures are enlarged: past it their longest lines leave the picture (the widest of
    /// 2 377 measured on eight films and shows: 78 % of its width).</summary>
    public const double LargestPicture = 1.25;
    /// <summary>
    /// mpv's sub-scale for subtitles in pictures (PGS, DVD), which sub-font-size leaves alone: their own size at
    /// <see cref="DefaultSize"/>, larger or smaller with the size chosen, times what the window asks
    /// (<see cref="PictureInPicture.SubtitleScale"/>, 1 in Mira's own), never past <see cref="LargestPicture"/>.
    /// </summary>
    public static double PictureScale(int size, double window = 1) =>
        Math.Round(Math.Min(Math.Clamp(size, SmallestSize, LargestSize) / (double)DefaultSize * (window > 0 && double.IsFinite(window) ? window : 1), LargestPicture), 2);
    /// <summary>What « Size and color » says of the subtitles shown when they cannot follow all of it; null: they do.</summary>
    /// <param name="Pictures">Subtitles in pictures, drawn by mpv.</param>
    /// <param name="Burned">Subtitles Jellyfin draws into the video it converts.</param>
    public static string? Limits(bool Pictures, bool Burned) =>
        Burned ? L("Jellyfin dessine ces sous-titres dans la vidéo : leur look ne change pas.", "Jellyfin draws these subtitles into the video: their look can’t change.")
        : Pictures ? L("Ces sous-titres sont des images : seules la taille et la hauteur changent.", "These subtitles are pictures: only their size and height change.")
        : null;

    /// <summary>The options to give mpv, in order; a null value: mpv's own default, what Mira set before is undone.</summary>
    public static IReadOnlyList<(string Name, string? Value)> Options(PlayerSettings settings)
    {
        var box = settings.SubtitleBackground; var height = Height(settings.SubtitleHeight);
        return [
            ("sub-font-size", settings.SubtitleSize.ToString(CultureInfo.InvariantCulture)),
            ("sub-color", settings.SubtitleColor == Yellow ? Color(Yellow) : null),
            ("sub-bold", settings.SubtitleBold ? "yes" : null),
            ("sub-pos", height == 100 ? null : height.ToString(CultureInfo.InvariantCulture)),
            ("sub-border-style", box ? "background-box" : null),
            ("sub-back-color", box ? Box : null),
            ("sub-shadow-offset", box ? BoxMargin : null),
            ("sub-outline-size", box ? "0" : null),
            ("sub-ass-override", "force"),
            // « force » leaves out bold: each style of the file made bold. Not chosen: a style the file has in bold stays so.
            // mpv reads the track again when this one changes: the line on screen may be missing until the next one.
            ("sub-ass-style-overrides", settings.SubtitleBold ? "Bold=1" : "")];
    }
}
