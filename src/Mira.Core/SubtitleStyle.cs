using System.Globalization;

namespace Mira.Core;

/// <summary>
/// « Aspect des sous-titres » (Réglages and the player, Windows and Mac): size, font, colour, outline, background, bold and
/// how high on the screen, as mpv options; <see cref="SubtitleLook"/>: the ones ready in a click. Every text subtitle follows them (ogsas, 2026-12-21): an anime's styled ASS
/// too, whose dialogue is drawn as a plain SRT (sub-ass-override « force »), while its signs, drawings and karaoke placed
/// on the picture (\pos, \move, \p) keep their own look, as does a word coloured or sized by a tag inside the line.
/// Subtitles in pictures (PGS, DVD) can only follow the size (<see cref="PictureScale"/>) and the height. An mpv chosen
/// by hand may predate sub-border-style (0.39): there, sub-back-color with an offset draws the box, and the options it
/// does not know are left out.
/// </summary>
public static class SubtitleStyle
{
    public const string White = "White", Grey = "Grey", Yellow = "Yellow", Cyan = "Cyan", Green = "Green";
    /// <summary>« Contour » (Thin: mpv's own; Shadow: a hair of outline and a shadow below), and « Fond » (None too).</summary>
    public const string None = "None", Thin = "Thin", Thick = "Thick", Shadow = "Shadow", Dark = "Dark", Black = "Black";
    /// <summary>The box: three quarters black or plain black, its margin in mpv's scaled pixels, as mpv's own « sub-box » profile.</summary>
    public const string Box = "#C0000000", BlackBox = "#FF000000", BoxMargin = "4";
    public const string ShadowColor = "#E6000000";
    /// <summary>The colours offered: the name kept in the settings, the one given to mpv, and the one read.</summary>
    public static IReadOnlyList<(string Name, string Color, string Label)> Colors => [
        (White, "#FFFFFF", L("Blanc", "White")), (Grey, "#C9C9C9", L("Gris clair", "Light gray")), (Yellow, "#FFE14D", L("Jaune", "Yellow")),
        (Cyan, "#7FE3F2", L("Cyan", "Cyan")), (Green, "#9BE28A", L("Vert", "Green"))];
    public static IReadOnlyList<(string Name, string Label)> Outlines => [(None, L("Aucun", "None")), (Thin, L("Fin", "Thin")), (Thick, L("Épais", "Thick")), (Shadow, L("Ombre", "Shadow"))];
    public static IReadOnlyList<(string Name, string Label)> Backgrounds => [(None, L("Aucun", "None")), (Dark, L("Sombre", "Dark")), (Black, L("Noir", "Black"))];
    /// <summary>The text's colour, for mpv and the preview; white for a name Mira does not know.</summary>
    public static string Color(string? name) => Colors.FirstOrDefault(x => x.Name == name, Colors[0]).Color;
    /// <summary>The colour, outline and background chosen, one of those offered whatever a hand-edited settings file holds.</summary>
    public static string ColorName(PlayerSettings settings) => Colors.FirstOrDefault(x => x.Name == settings.SubtitleColor, Colors[0]).Name;
    public static string Outline(PlayerSettings settings) => settings.SubtitleOutline is None or Thick or Shadow ? settings.SubtitleOutline : Thin;
    public static string Background(PlayerSettings settings) => !settings.SubtitleBackground ? None : settings.SubtitleBlack ? Black : Dark;
    public static void SetBackground(PlayerSettings settings, string? name) { settings.SubtitleBackground = name is Dark or Black; settings.SubtitleBlack = name == Black; }
    /// <summary>On a background the text has neither outline nor shadow (black on black): « Contour » is greyed out.</summary>
    public static bool OutlineDrawn(PlayerSettings settings) => !settings.SubtitleBackground;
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
    /// <summary>What « Look » of the player says of the subtitles shown when they cannot follow all of it; null: they do.</summary>
    /// <param name="Pictures">Subtitles in pictures, drawn by mpv.</param>
    /// <param name="Burned">Subtitles Jellyfin draws into the video it converts.</param>
    public static string? Limits(bool Pictures, bool Burned) =>
        Burned ? L("Jellyfin dessine ces sous-titres dans la vidéo : leur look ne change pas.", "Jellyfin draws these subtitles into the video: their look can’t change.")
        : Pictures ? L("Ces sous-titres sont des images : seules la taille et la hauteur changent.", "These subtitles are pictures: only their size and height change.")
        : null;

    /// <summary>
    /// What a preview draws, in the pixels mpv counts the size in: the outline around the letters, how far right and down
    /// the shadow falls, the background and its margin around the line.
    /// </summary>
    public readonly record struct Drawing(SubtitleFont Font, string Color, bool Bold, double Size, double Outline, double Shadow, string? Background, double Margin);
    /// <param name="settings">The look.</param>
    /// <param name="size">Another size than the settings': the slider's, before it is kept.</param>
    public static Drawing Drawn(PlayerSettings settings, int? size = null)
    {
        var own = size ?? settings.SubtitleSize;
        var background = Background(settings) switch { Black => BlackBox, Dark => Box, _ => null };
        var (outline, shadow) = Edges(settings, own);
        return new(SubtitleFont.Of(settings.SubtitleFont), Color(settings.SubtitleColor), settings.SubtitleBold, own,
            outline ?? OwnOutline, shadow, background, background is null ? 0 : double.Parse(BoxMargin, CultureInfo.InvariantCulture));
    }
    /// <summary>mpv's own outline (sub-outline-size): Mira's until 0.9.33, « Fin » since.</summary>
    private const double OwnOutline = 1.65;
    /// <summary>The outline (null: mpv's own) and the shadow, growing with the text; both told at <see cref="DefaultSize"/>.</summary>
    private static (double? Outline, double Shadow) Edges(PlayerSettings settings, int own)
    {
        double Sized(double at) => Math.Round(at * own / DefaultSize, 2);
        return !OutlineDrawn(settings) ? (0, 0) : Outline(settings) switch { None => (0, 0), Thick => (Sized(3), 0), Shadow => (Sized(.6), Sized(2.4)), _ => (null, 0) };
    }

    /// <summary>The options to give mpv, in order; a null value: mpv's own default, what Mira set before is undone.</summary>
    public static IReadOnlyList<(string Name, string? Value)> Options(PlayerSettings settings)
    {
        var height = Height(settings.SubtitleHeight); var background = Background(settings); var (outline, shadow) = Edges(settings, settings.SubtitleSize);
        static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);
        List<(string Name, string? Value)> options = [
            ("sub-font-size", Number(Math.Round(settings.SubtitleSize * SubtitleFont.Of(settings.SubtitleFont).Grown, 1))),
            ("sub-font", SubtitleFont.Of(settings.SubtitleFont).Family),
            ("sub-color", ColorName(settings) == White ? null : Color(settings.SubtitleColor)),
            ("sub-bold", settings.SubtitleBold ? "yes" : null),
            ("sub-pos", height == 100 ? null : height.ToString(CultureInfo.InvariantCulture)),
            ("sub-border-style", background == None ? null : "background-box"),
            ("sub-back-color", background switch { Black => BlackBox, Dark => Box, _ => null }),
            ("sub-shadow-offset", background != None ? BoxMargin : shadow > 0 ? Number(shadow) : null),
            ("sub-outline-size", outline is { } size ? Number(size) : null),
            ("sub-ass-override", "force"),
            // « force » leaves out bold: each style of the file made bold. Not chosen: a style the file has in bold stays so.
            // mpv starts the track afresh when this one changes: MpvClient.StyleSubtitles chooses it again, or a sign on screen is gone.
            ("sub-ass-style-overrides", settings.SubtitleBold ? "Bold=1" : "")];
        // Another name of sub-back-color since mpv 0.39, which goes back to its default above: after it. Before 0.39,
        // sub-back-color would draw a box.
        if (shadow > 0) options.Add(("sub-shadow-color", ShadowColor));
        return options;
    }
}
