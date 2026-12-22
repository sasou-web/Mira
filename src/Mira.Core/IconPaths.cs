namespace Mira.Core;

/// <summary>
/// Mira's soft vector family as path data on a 24-unit grid, drawn with rounded joins: the glyphs the Windows and Mac
/// apps share, each turning them into its own geometry (Views/Icon.cs of each app, which add their own).
/// </summary>
public static class IconPaths
{
    // Two joined arches form a lowercase m, with the rhythm of two film loops.
    public const string BrandTile = "M12 1C3 1 1 3 1 12S3 23 12 23 23 21 23 12 21 1 12 1Z";
    public const string BrandM = "M6.3 16.5V10.6C6.3 6.3 12 6.3 12 10.6V15.6M12 10.6C12 6.3 17.7 6.3 17.7 10.6V16.5";
    /// <summary>The player's speaker, solid, under the waves of "volume" and "volume-low" or the cross of "mute".</summary>
    public const string Speaker = "M10.3 4.9Q12 3.8 12 5.8V18.2Q12 20.2 10.3 19.1L6.5 16.2H4.6Q2.6 16.2 2.6 14.2V9.8Q2.6 7.8 4.6 7.8H6.5Z";
    /// <summary>Solid parts: the next and previous episodes' triangles, the three dots of a menu, a favourite's filled heart.</summary>
    public const string NextEpisode = "M6.3 5.3Q4.2 4.1 4.2 6.5V17.5Q4.2 19.9 6.3 18.7L15.2 13.3Q17.3 12 15.2 10.7Z";
    public const string PreviousEpisode = "M17.7 5.3Q19.8 4.1 19.8 6.5V17.5Q19.8 19.9 17.7 18.7L8.8 13.3Q6.7 12 8.8 10.7Z";
    public const string More = "M13.55 5A1.55 1.55 0 1 1 10.45 5A1.55 1.55 0 1 1 13.55 5Z M13.55 12A1.55 1.55 0 1 1 10.45 12A1.55 1.55 0 1 1 13.55 12Z M13.55 19A1.55 1.55 0 1 1 10.45 19A1.55 1.55 0 1 1 13.55 19Z";
    public const string Heart = "M12 20C10 19 3 14 3 8.7C3 2.8 10 1.8 12 6C14 1.8 21 2.8 21 8.7C21 14 14 19 12 20Z";
    /// <summary>
    /// The « 10 » inside "rewind" and "forward", in Mira's font (Nunito Bold), its size, and the middle of their circle
    /// (the centre of their arc): each app centres the digits' own ink there, not their line box, whose space above and
    /// below the digits is uneven.
    /// </summary>
    public const string Ten = "10";
    public const double TenSize = 7.5;
    public static (double X, double Y)? TenCentre(string kind) => kind switch { "rewind" => (11.67, 11.66), "forward" => (12.33, 11.66), _ => null };
    /// <summary>
    /// A state button of a title's page (Favori, Vu, Suivre, Garder sur cet ordinateur), drawn the same on Windows and Mac:
    /// off, <see cref="Off"/> as an outline; on, <see cref="Solid"/> filled in the button's ink (with <see cref="Lines"/>
    /// stroked in it too), and <see cref="Marks"/> stroked over it in the dark ink of Lecture's words. The button keeps
    /// its size and its words (in its tooltip) in both states: only this drawing changes. A copy under way draws a ring
    /// round <see cref="Marks"/> (« Garder sur ce PC »).
    /// </summary>
    public sealed record StateGlyph(string Off, string Solid, string Lines, string Marks);
    /// <summary>A circle the size of the outlines' (radius 9), and the disc that covers it with its stroke (radius 10).</summary>
    public const string Ring = "M21 12A9 9 0 1 1 3 12A9 9 0 1 1 21 12";
    public const string Disc = "M22 12A10 10 0 1 1 2 12A10 10 0 1 1 22 12Z";
    private const string Tick = "M7.8 12.4L10.6 15.2L16.2 9";
    private const string Down = "M12 7.4V15.6 M8.6 12.4L12 15.8L15.4 12.4";
    private const string Calendar = "M5.5 5H18.5Q21 5 21 7.5V18.5Q21 21 18.5 21H5.5Q3 21 3 18.5V7.5Q3 5 5.5 5Z";
    public static IReadOnlyDictionary<string, StateGlyph> States { get; } = new Dictionary<string, StateGlyph>
    {
        ["favorite"] = new(Heart, Heart, "", ""),
        ["watched"] = new($"{Ring} {Tick}", Disc, "", Tick),
        ["offline"] = new($"{Ring} {Down}", Disc, "", Down),
        ["follow"] = new($"{Calendar} M3 10H21 M8 3V7 M16 3V7", Calendar, "M8 3V7 M16 3V7", "M8.8 14.6L11 16.8L15.2 12.6")
    };
    /// <summary>Outlines, by kind (play and pause are filled).</summary>
    public static IReadOnlyDictionary<string, string> Strokes { get; } = new Dictionary<string, string>
    {
        ["home"] = "M3.5 10.5Q2.6 9.3 4 8.1L9.6 3.7Q12 1.8 14.4 3.7L20 8.1Q21.4 9.3 20.5 10.5V16.5Q20.5 21 16 21H8Q3.5 21 3.5 16.5Z M9 20V15Q9 12 12 12Q15 12 15 15V20",
        // The password, shown or hidden (the sign-in of Windows and Mac).
        ["eye"] = "M2 12Q6.5 5 12 5Q17.5 5 22 12Q17.5 19 12 19Q6.5 19 2 12Z M15 12A3 3 0 1 1 9 12A3 3 0 1 1 15 12",
        ["eye-off"] = "M2 12Q6.5 5 12 5Q17.5 5 22 12Q17.5 19 12 19Q6.5 19 2 12Z M15 12A3 3 0 1 1 9 12A3 3 0 1 1 15 12 M4 4L20 20",
        ["search"] = "M18.3 10.4A7.7 7.7 0 1 1 2.9 10.4A7.7 7.7 0 1 1 18.3 10.4 M16 16L21 21",
        ["film"] = "M7 3H17Q21 3 21 7V17Q21 21 17 21H7Q3 21 3 17V7Q3 3 7 3Z M7.5 3.5V20.5 M16.5 3.5V20.5 M3.5 8.3H7 M3.5 15.7H7 M17 8.3H20.5 M17 15.7H20.5 M8 12H16",
        // A trailer: a screen with its play mark, and a ticket's notches on both sides (the title page's « Bande-annonce »).
        ["trailer"] = "M6 5H18Q21 5 21 8V10Q19.5 10.6 19.5 12Q19.5 13.4 21 14V16Q21 19 18 19H6Q3 19 3 16V14Q4.5 13.4 4.5 12Q4.5 10.6 3 10V8Q3 5 6 5Z M10.2 9.4V14.6Q10.2 15.5 11 15L14.9 12.6Q15.6 12 14.9 11.4L11 9Q10.2 8.5 10.2 9.4Z",
        ["series"] = "M7 7H17C21 7 21 9 21 13S21 19 17 19H7C3 19 3 17 3 13S3 7 7 7Z M8 3L12 7L16 3 M8 22H16",
        ["folder"] = "M3.5 7.5Q3.5 4.5 6.5 4.5H9.2Q10.2 4.5 10.9 5.3L11.9 6.5H17.5Q20.5 6.5 20.5 9.5V16.5Q20.5 19.5 17.5 19.5H6.5Q3.5 19.5 3.5 16.5Z",
        ["library"] = "M3 6Q3 3 6 3Q9 3 9 6Q9 9 6 9Q3 9 3 6Z M15 6Q15 3 18 3Q21 3 21 6Q21 9 18 9Q15 9 15 6Z M3 18Q3 15 6 15Q9 15 9 18Q9 21 6 21Q3 21 3 18Z M15 18Q15 15 18 15Q21 15 21 18Q21 21 18 21Q15 21 15 18Z",
        ["settings"] = "M9 4C9 1 15 1 15 4C18 2.5 22 7 19.5 9C23 10 23 14 19.5 15C22 17 18 21.5 15 20C15 23 9 23 9 20C6 21.5 2 17 4.5 15C1 14 1 10 4.5 9C2 7 6 2.5 9 4Z M15.3 12A3.3 3.3 0 1 1 8.7 12A3.3 3.3 0 1 1 15.3 12",
        ["heart"] = "M12 20C10 19 3 14 3 8.7C3 2.8 10 1.8 12 6C14 1.8 21 2.8 21 8.7C21 14 14 19 12 20Z",
        ["user"] = "M21 12A9 9 0 1 1 3 12A9 9 0 1 1 21 12 M15 9A3 3 0 1 1 9 9A3 3 0 1 1 15 9 M6 18Q7 14 12 14Q17 14 18 18",
        ["users"] = "M12.5 8.5A3.5 3.5 0 1 1 5.5 8.5A3.5 3.5 0 1 1 12.5 8.5 M2.5 19Q3 14.5 9 14.5Q15 14.5 15.5 19 M15.5 5.2A3.5 3.5 0 0 1 15.5 11.8 M18 14.8Q21 15.5 21.5 19",
        ["link"] = "M10 13A5 5 0 0 0 17.54 13.54L20.54 10.54A5 5 0 0 0 13.47 3.47L11.75 5.18 M14 11A5 5 0 0 0 6.46 10.46L3.46 13.46A5 5 0 0 0 10.53 20.53L12.24 18.82",
        ["play"] = "M7 4.5Q5 3.4 5 5.8V18.2Q5 20.6 7 19.5L19 13.4Q21.2 12 19 10.6Z",
        ["pause"] = "M6 4H8Q9 4 9 5V19Q9 20 8 20H6Q5 20 5 19V5Q5 4 6 4Z M16 4H18Q19 4 19 5V19Q19 20 18 20H16Q15 20 15 19V5Q15 4 16 4Z",
        ["warning"] = "M10.3 4.6Q12 1.8 13.7 4.6L21.2 17.4Q22.9 20.5 19.4 20.5H4.6Q1.1 20.5 2.8 17.4Z M12 9.5V13.5 M12 16.9V17.05",
        ["info"] = "M21 12A9 9 0 1 1 3 12A9 9 0 1 1 21 12 M12 11V17 M12 7V7.15",
        ["back"] = "M14.5 5L7.5 12L14.5 19",
        ["next"] = "M9.5 5L16.5 12L9.5 19",
        ["down"] = "M5 9L12 16L19 9",
        ["up"] = "M5 15L12 8L19 15",
        ["close"] = "M6 6L18 18M18 6L6 18",
        ["refresh"] = "M19.5 8A8 8 0 1 0 20 14M19.5 3V8.5H14",
        ["check"] = "M4.5 12.5L9.5 17.5L19.5 6.5",
        ["volume"] = "M15.6 8.4Q18.3 12 15.6 15.6M18.7 5.4Q23.2 12 18.7 18.6",
        ["volume-low"] = "M15.6 8.4Q18.3 12 15.6 15.6",
        ["mute"] = "M16.2 9.4L21.4 14.6M21.4 9.4L16.2 14.6",
        ["next-episode"] = "M19.6 5.2V18.8",
        ["previous-episode"] = "M4.4 5.2V18.8",
        // The episodes of a season, in a list.
        ["episodes"] = "M9 6H20M9 12H20M9 18H20M4.5 6H4.6M4.5 12H4.6M4.5 18H4.6",
        ["subtitles"] = "M7 4H17Q21 4 21 8V16Q21 20 17 20H7Q3 20 3 16V8Q3 4 7 4Z M6 11H9M13 11H18M6 15H13M17 15H18",
        ["fullscreen"] = "M3 8V6Q3 3 6 3H8M16 3H18Q21 3 21 6V8M21 16V18Q21 21 18 21H16M8 21H6Q3 21 3 18V16",
        ["collapse"] = "M3 8H6Q8 8 8 6V3M16 3V6Q16 8 18 8H21M21 16H18Q16 16 16 18V21M8 21V18Q8 16 6 16H3",
        ["clock"] = "M21 12A9 9 0 1 1 3 12A9 9 0 1 1 21 12 M12 6V12L16 14",
        // « Random »: the frame of "film" and five dots of the pen, made as the dot of "help" (point 19, 2026-12-02).
        ["dice"] = "M7 3H17Q21 3 21 7V17Q21 21 17 21H7Q3 21 3 17V7Q3 3 7 3Z M8.2 8.15V8.25 M15.8 8.15V8.25 M12 11.95V12.05 M8.2 15.75V15.85 M15.8 15.75V15.85",
        ["calendar"] = "M5.5 5H18.5Q21 5 21 7.5V18.5Q21 21 18.5 21H5.5Q3 21 3 18.5V7.5Q3 5 5.5 5Z M3 10H21 M8 3V7 M16 3V7",
        ["server"] = "M7 3H17Q21 3 21 7V17Q21 21 17 21H7Q3 21 3 17V7Q3 3 7 3Z M3.5 12H20.5M7 7.5H7.1M7 16.5H7.1M12 7.5H17M12 16.5H17",
        ["plus"] = "M5 12H19M12 5V19",
        // A collection renamed and deleted (TitleCollections).
        ["pencil"] = "M4.5 19.5L5.3 15.6L15.4 5.5Q16.9 4 18.4 5.5Q20 7.1 18.5 8.6L8.4 18.7Z M13.6 7.3L16.7 10.4",
        ["trash"] = "M4 6.5H20 M9.5 6.5V5Q9.5 3.5 11 3.5H13Q14.5 3.5 14.5 5V6.5 M6 6.5L6.9 18.5Q7.1 20.5 9.1 20.5H14.9Q16.9 20.5 17.1 18.5L18 6.5 M10 10.5V16.5M14 10.5V16.5",
        ["minus"] = "M5 12H19",
        ["exit"] = "M10 3H7Q3 3 3 7V17Q3 21 7 21H10M9 12H21M16 7L21 12L16 17",
        // « Image dans l’image »: the picture going out of the window, and back into it.
        ["pip"] = "M11 4H7Q3 4 3 8V16Q3 20 7 20H17Q21 20 21 16V13 M14.5 3.5H20.5V9.5 M20.5 3.5L12 12",
        ["pip-exit"] = "M11 4H7Q3 4 3 8V16Q3 20 7 20H17Q21 20 21 16V13 M20.5 3.5L13 11 M13 5.5V11H18.5",
        ["sliders"] = "M3 7H7M11 7H21M3 17H13M17 17H21 M11 7A2 2 0 1 1 7 7A2 2 0 1 1 11 7 M17 17A2 2 0 1 1 13 17A2 2 0 1 1 17 17",
        ["rewind"] = "M4 8A8.5 8.5 0 1 1 3.5 14M3 3V8H8",
        ["forward"] = "M20 8A8.5 8.5 0 1 0 20.5 14M21 3V8H16",
        // Catching up with the group: two chevrons (« Les prénoms », GroupChips).
        ["fast"] = "M5 6L11 12L5 18M13 6L19 12L13 18",
        ["skip"] = "M5 5Q3 4 3 6V18Q3 20 5 19L15 13Q17 12 15 11Z M20 5V19",
        ["laptop"] = "M6 5H18Q19.5 5 19.5 6.5V15.5H4.5V6.5Q4.5 5 6 5Z M2.5 15.5H21.5Q21.5 19 18.5 19H5.5Q2.5 19 2.5 15.5Z",
        ["download"] = "M12 3.5V14.5 M7.5 10.5L12 15L16.5 10.5 M4 16V17Q4 20.5 7.5 20.5H16.5Q20 20.5 20 17V16",
        ["sparkle"] = "M12 3Q12.9 10.2 20 12Q12.9 13.8 12 21Q11.1 13.8 4 12Q11.1 10.2 12 3Z M19 3V6M17.5 4.5H20.5",
        // « Sync automatically » of the subtitles: a sound wave, five bars.
        ["wave"] = "M4 10V14M8 6.5V17.5M12 9V15M16 4.5V19.5M20 10V14",
        // Discover: a compass, its needle pointing up and to the right.
        ["compass"] = "M21 12A9 9 0 1 1 3 12A9 9 0 1 1 21 12 M15.6 8.4L13.7 13.7L8.4 15.6L10.3 10.3Z",
        ["globe"] = "M21 12A9 9 0 1 1 3 12A9 9 0 1 1 21 12 M3.5 12H20.5 M12 3Q8 7 8 12Q8 17 12 21 M12 3Q16 7 16 12Q16 17 12 21",
        // Réglages → Confidentialité: a shield with its check.
        // A speech bubble with a play sign: Réglages → Discord and « Discord status » (never Discord's own logo).
        ["status"] = "M5.5 4.5H18.5Q20.5 4.5 20.5 6.5V14.5Q20.5 16.5 18.5 16.5H11L6.5 20V16.5H5.5Q3.5 16.5 3.5 14.5V6.5Q3.5 4.5 5.5 4.5Z M10.5 8L14.5 10.5L10.5 13Z",
        // « Le foyer »: a profile kept by its PIN; a home found on this network.
        ["lock"] = "M8 11V8A4 4 0 0 1 16 8V11 M7.5 11H16.5Q19 11 19 13.5V18.5Q19 21 16.5 21H7.5Q5 21 5 18.5V13.5Q5 11 7.5 11Z",
        ["wifi"] = "M2.5 9Q12 1 21.5 9 M5.5 12.5Q12 7 18.5 12.5 M8.8 16Q12 13.5 15.2 16 M12 19.5H12.1",
        ["shield"] = "M12 3L18.6 5.5Q19.5 5.8 19.5 6.8V11.5Q19.5 17.5 12 21Q4.5 17.5 4.5 11.5V6.8Q4.5 5.8 5.4 5.5Z M8.8 12.2L11 14.4L15.3 10",
        // Aide's subjects and links (MainWindow.Sheet): keys, a screen on its foot, a page that opens elsewhere.
        ["keyboard"] = "M6 6H18Q21 6 21 9V15Q21 18 18 18H6Q3 18 3 15V9Q3 6 6 6Z M7 10H7.1 M10.5 10H10.6 M14 10H14.1 M17 10H17.1 M8 14.2H16",
        ["tv"] = "M5.5 4.5H18.5Q21.5 4.5 21.5 7.5V14.5Q21.5 17.5 18.5 17.5H5.5Q2.5 17.5 2.5 14.5V7.5Q2.5 4.5 5.5 4.5Z M8 21H16 M12 17.5V21",
        ["external"] = "M10 5H7Q4 5 4 8V17Q4 20 7 20H16Q19 20 19 17V14 M14 4H20V10 M20 4L11.5 12.5",
        // The account's photo, changed from its picture (Settings → Account, the profile menu); another profile, from the profile menu.
        ["camera"] = "M5.5 7H8L9.5 5H14.5L16 7H18.5Q20.5 7 20.5 9V17Q20.5 19 18.5 19H5.5Q3.5 19 3.5 17V9Q3.5 7 5.5 7Z M15.3 12.8A3.3 3.3 0 1 1 8.7 12.8A3.3 3.3 0 1 1 15.3 12.8",
        // Anime lists: the page of Settings, a score, an episode unticked.
        ["list"] = "M8.5 6.5H20 M8.5 12H20 M8.5 17.5H20 M4 6.5H4.1 M4 12H4.1 M4 17.5H4.1",
        ["star"] = "M12 3.6L14.6 9L20.5 9.8L16.2 13.9L17.3 19.8L12 17L6.7 19.8L7.8 13.9L3.5 9.8L9.4 9Z",
        ["undo"] = "M8.5 6L4.5 10L8.5 14 M4.5 10H14.5A5 5 0 0 1 14.5 20H11",
        ["swap"] = "M4 8H19 M15.5 4.5L19 8L15.5 11.5 M20 16H5 M8.5 12.5L5 16L8.5 19.5"
    };
}
