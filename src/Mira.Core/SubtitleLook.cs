namespace Mira.Core;

/// <summary>
/// The looks of « Aspect des sous-titres » (maquette A, chosen by ogsas on 2026-12-24): font, colour, outline, background
/// and bold, all set in a click, in the player and in Réglages; « Personnaliser » changes them one by one. The size and
/// the height are each person's own: a look leaves them.
/// </summary>
public sealed record SubtitleLook(string Name, string Font, string Color, string Outline, string Background, bool Bold)
{
    public static IReadOnlyList<SubtitleLook> All { get; } = [
        new("Classic", SubtitleFont.Standard, SubtitleStyle.White, SubtitleStyle.Thin, SubtitleStyle.None, false),
        new("Outline", SubtitleFont.Standard, SubtitleStyle.White, SubtitleStyle.Thick, SubtitleStyle.None, true),
        new("Shadow", SubtitleFont.Standard, SubtitleStyle.White, SubtitleStyle.Shadow, SubtitleStyle.None, true),
        new("BlackBox", SubtitleFont.Standard, SubtitleStyle.White, SubtitleStyle.Thin, SubtitleStyle.Black, false),
        new("Cinema", SubtitleFont.Standard, SubtitleStyle.Yellow, SubtitleStyle.Thin, SubtitleStyle.None, false),
        new("Typewriter", "Typewriter", SubtitleStyle.Yellow, SubtitleStyle.Thin, SubtitleStyle.Dark, false)];
    public string Label => Name switch
    {
        "Classic" => L("Classique", "Classic"),
        "Outline" => L("Contour", "Outline"),
        "Shadow" => L("Ombre", "Shadow"),
        "BlackBox" => L("Fond noir", "Black box"),
        "Cinema" => L("Cinéma", "Cinema"),
        _ => L("Dactylo", "Typewriter"),
    };
    public void Apply(PlayerSettings settings)
    {
        settings.SubtitleFont = Font; settings.SubtitleColor = Color; settings.SubtitleOutline = Outline; settings.SubtitleBold = Bold;
        SubtitleStyle.SetBackground(settings, Background);
    }
    /// <summary>The settings as this look would leave them, for its picture: the size given, everything else its own.</summary>
    public PlayerSettings Settings(int size) { var settings = new PlayerSettings { SubtitleSize = size }; Apply(settings); return settings; }
    /// <summary>The look the settings draw, null for any other mix. On a background the outline is not drawn, so it does not count.</summary>
    public static SubtitleLook? Of(PlayerSettings settings) => All.FirstOrDefault(x =>
        x.Font == SubtitleFont.Of(settings.SubtitleFont).Name && x.Color == SubtitleStyle.ColorName(settings) && x.Background == SubtitleStyle.Background(settings)
        && x.Bold == settings.SubtitleBold && (x.Outline == SubtitleStyle.Outline(settings) || !SubtitleStyle.OutlineDrawn(settings)));
    /// <summary>« Contour, 40 »: what « Aspect des sous-titres » says while closed.</summary>
    public static string State(PlayerSettings settings) => (Of(settings)?.Label ?? L("Personnalisé", "Custom")) + ", " + settings.SubtitleSize.ToString(Lang.Culture);
}

/// <summary>A font for the subtitles: the system's own, or one of Mira's (SIL Open Font License), read by mpv from files (<see cref="SubtitleFonts"/>).</summary>
/// <param name="Name">Kept in the settings.</param>
/// <param name="Family">The family's name, for mpv and the apps; null: mpv's own choice (sans-serif, the system's).</param>
/// <param name="Files">Its files, regular then bold.</param>
/// <param name="Line">Its line's height for letters of 1, as mpv measures it (OS/2 winAscent and winDescent): what mpv's font size counts.</param>
public sealed record SubtitleFont(string Name, string? Family, IReadOnlyList<string> Files, double Line)
{
    /// <summary>The system's font, Arial.</summary>
    private const double OwnLine = 1.117;
    /// <summary>How much more to ask of mpv for letters as large as the system's: a font with taller lines would come out up to a fifth smaller.</summary>
    public double Grown => Line / OwnLine;
    public const string Standard = "Standard";
    public static IReadOnlyList<SubtitleFont> All { get; } = [
        new(Standard, null, [], OwnLine),
        new("Rounded", "Nunito", ["Nunito-Regular.ttf", "Nunito-Bold.ttf"], 1.377),
        new("Condensed", "Barlow Condensed", ["BarlowCondensed-Regular.ttf", "BarlowCondensed-Bold.ttf"], 1.349),
        new("Serif", "PT Serif", ["PT_Serif-Web-Regular.ttf", "PT_Serif-Web-Bold.ttf"], 1.325),
        new("Typewriter", "Courier Prime", ["CourierPrime-Regular.ttf", "CourierPrime-Bold.ttf"], 1.318),
        new("Comic", "Comic Neue", ["ComicNeue-Regular.ttf", "ComicNeue-Bold.ttf"], 1.35)];
    public string Label => Name switch
    {
        "Rounded" => L("Arrondie", "Rounded"),
        "Condensed" => L("Étroite", "Condensed"),
        "Serif" => "Serif",
        "Typewriter" => L("Dactylo", "Typewriter"),
        "Comic" => "Comic",
        _ => "Standard",
    };
    public static SubtitleFont Of(string? name) => All.FirstOrDefault(x => x.Name == name) ?? All[0];
}

/// <summary>
/// Mira's subtitle fonts as files, the only way mpv reads them (sub-fonts-dir): written into the profile from the app
/// itself (<paramref name="open"/>), once, and again when one is missing or was cut short.
/// </summary>
public sealed class SubtitleFonts(string folder, Func<string, Stream> open)
{
    private bool _checked;
    /// <summary>The folder, every font in it; null when it cannot be written: mpv then draws with its own font.</summary>
    public string? Ready()
    {
        lock (this)
        {
            try
            {
                if (_checked && Directory.Exists(folder)) return folder;
                Directory.CreateDirectory(folder);
                foreach (var file in SubtitleFont.All.SelectMany(x => x.Files))
                {
                    using var source = open(file); var path = Path.Combine(folder, file);
                    if (File.Exists(path) && new FileInfo(path).Length == source.Length) continue;
                    // Beside, then in place: Mira stopped halfway leaves no half font.
                    var part = path + ".part";
                    using (var target = File.Create(part)) source.CopyTo(target);
                    File.Move(part, path, overwrite: true);
                }
                _checked = true; return folder;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }
}
