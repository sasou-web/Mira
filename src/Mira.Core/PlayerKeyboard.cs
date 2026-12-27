using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>
/// The player's keyboard help (maquette A « La dalle », ogsas, 2026-12-04): the whole keyboard on a panel over the dimmed
/// picture, the keys the player reads lit with what they do, the others dark. The keyboard is the one plugged in: an
/// AZERTY (France, Belgium) or a QWERTY (anything else), a PC's or a Mac's. Shared by Windows and the Mac, which only
/// draw what <see cref="Place"/> returns.
/// </summary>
public static class PlayerKeyboard
{
    public enum Layout { PcAzerty, PcQwerty, MacAzerty, MacQwerty }
    /// <summary>
    /// A key. <paramref name="Name"/>: the key as WPF and Avalonia name it, which is what the player reads (« J »,
    /// « OemComma », « D1 »), null for a key it never reads. <paramref name="Second"/>: the other sign on the key, smaller.
    /// <paramref name="Gap"/>: room, no key. <paramref name="Half"/>: the lower half of the row (a Mac's ← and →);
    /// <paramref name="Below"/>: a second half key under this one (a Mac's ↑ over ↓).
    /// </summary>
    public sealed record Cap(string Legend, double Width = 1, string? Name = null, string Second = "", bool Gap = false, bool Half = false, Cap? Below = null);
    /// <summary>A key placed, in pixels at the panel's own size (<see cref="Width"/> × <see cref="Height"/>), with what it does (null: dark).</summary>
    public sealed record Placed(Cap Key, double X, double Y, double W, double H, string? Action);

    /// <summary>78 between two keys, 6 between their edges, 10 more under the function row: the maquette's values.</summary>
    public const double Pitch = 78, Spacing = 6, RowBreak = 8;
    public static bool IsMac(Layout layout) => layout is Layout.MacAzerty or Layout.MacQwerty;
    public static bool IsAzerty(Layout layout) => layout is Layout.PcAzerty or Layout.MacAzerty;

    /// <summary>
    /// The keyboard of a Windows layout identifier (GetKeyboardLayoutName, « 0000040C »): the French and Belgian
    /// layouts are AZERTY; a Canadian or Swiss French one is not.
    /// </summary>
    public static Layout FromWindowsLayout(string? klid)
    {
        var id = (klid ?? "").Trim().ToUpperInvariant();
        return id.Length == 8 && (id.EndsWith("040C", StringComparison.Ordinal) || id.EndsWith("080C", StringComparison.Ordinal) || id.EndsWith("180C", StringComparison.Ordinal)) ? Layout.PcAzerty : Layout.PcQwerty;
    }
    /// <summary>The keyboard of a macOS input source (« com.apple.keylayout.French », « …ABC », « …Belgian »).</summary>
    public static Layout FromMacInputSource(string? id)
    {
        var name = id ?? "";
        var azerty = name.Contains("Belgian", StringComparison.OrdinalIgnoreCase)
            || name.Contains("French", StringComparison.OrdinalIgnoreCase) && !name.Contains("Swiss", StringComparison.OrdinalIgnoreCase) && !name.Contains("Canad", StringComparison.OrdinalIgnoreCase);
        return azerty ? Layout.MacAzerty : Layout.MacQwerty;
    }

    /// <summary>The rows, function row first, in key widths.</summary>
    public static IReadOnlyList<IReadOnlyList<Cap>> Rows(Layout layout) => layout switch
    {
        Layout.PcAzerty => PcRows(azerty: true),
        Layout.PcQwerty => PcRows(azerty: false),
        Layout.MacAzerty => MacRows(azerty: true),
        _ => MacRows(azerty: false),
    };
    /// <summary>The keyboard's width in keys: 18.5 for a PC's (the block of six and the arrows), 14.5 for a Mac's.</summary>
    public static double Units(Layout layout) => IsMac(layout) ? 14.5 : 18.5;
    public static double Width(Layout layout) => Units(layout) * Pitch - Spacing;
    public static double Height(Layout layout) => 6 * Pitch - Spacing + RowBreak;

    /// <summary>Every key placed (gaps left out), with its words.</summary>
    public static IReadOnlyList<Placed> Place(Layout layout)
    {
        var keys = new List<Placed>(); var y = 0d; var first = true;
        foreach (var row in Rows(layout))
        {
            var x = 0d; var h = Pitch - Spacing;
            foreach (var key in row)
            {
                var w = key.Width * Pitch - Spacing;
                if (!key.Gap)
                {
                    if (key.Below is { } below)
                    {
                        var half = (h - Spacing) / 2;
                        keys.Add(new(key, x, y, w, half, Action(key.Name, layout)));
                        keys.Add(new(below, x, y + half + Spacing, w, half, Action(below.Name, layout)));
                    }
                    else if (key.Half) { var half = (h - Spacing) / 2; keys.Add(new(key, x, y + half + Spacing, w, half, Action(key.Name, layout))); }
                    else keys.Add(new(key, x, y, w, h, Action(key.Name, layout)));
                }
                x += key.Width * Pitch;
            }
            y += Pitch + (first ? RowBreak : 0); first = false;
        }
        return keys;
    }

    /// <summary>
    /// What a key does in the player, in one or two short lines (« \n »), or null. The same as the player's own keys
    /// (MainWindow.PlayerControls on Windows, PlayerPage.Keys on the Mac).
    /// </summary>
    public static string? Action(string? name, Layout layout)
    {
        var mac = IsMac(layout);
        return name switch
        {
            null => null,
            "Escape" => L("Quitter", "Leave"),
            "F11" when !mac => L("Plein écran", "Full screen"),
            "F" => L("Plein écran", "Full screen"),
            "D0" => L("Début", "Start"),
            ['D', var digit and >= '1' and <= '9'] => Lang.Percent((digit - '0') * 10),
            "E" => L("Épisodes", "Episodes"),
            "I" => L("Mini-lecteur", "Mini player"),
            "P" => L("Précédent", "Previous"),
            "S" => L("Passer l’intro", "Skip intro"),
            "J" or "Left" => "−10 s",
            "L" or "Right" => "+10 s",
            "K" => L("Pause", "Pause"),
            "Space" => L("Lecture / pause", "Play / pause"),
            "M" => L("Couper le son", "Mute"),
            "C" => L("Sous-titres", "Subtitles"),
            "N" => L("Suivant", "Next"),
            "OemComma" => L("−1 image", "−1 frame"),
            "OemPeriod" => L("+1 image", "+1 frame"),
            "LeftCtrl" when !mac => "+ S\n" + L("Capturer", "Capture"),
            "LWin" when mac => "+ S\n" + L("Capturer", "Capture"),
            "RightShift" => "+ ← →  " + L("1 minute", "1 minute"),
            "Up" => L("Plus\nfort", "Volume\nup"),
            "Down" => L("Moins\nfort", "Volume\ndown"),
            "PageUp" when !mac => L("Chapitre\nprécédent", "Prev.\nchapter"),
            "PageDown" when !mac => L("Chapitre\nsuivant", "Next\nchapter"),
            "Fn" when mac => "+ ↑ ↓\n" + L("Chapitres", "Chapters"),
            _ => null,
        };
    }

    /// <summary>The keys held with another, beside the title: capture, the minute, this help.</summary>
    public static IReadOnlyList<(string[] Keys, string Text)> Combos(Layout layout) =>
    [
        ([IsMac(layout) ? "⌘" : "Ctrl", "+", "S"], L("Capturer l’image", "Capture the picture")),
        ([IsMac(layout) ? "⇧" : "Shift", "+", "←", "→"], L("Sauter 1 minute", "Jump 1 minute")),
        (["?"], L("Cette aide", "This help")),
    ];
    public static string Title => L("Raccourcis clavier", "Keyboard shortcuts");
    public static string Close => L("Fermer", "Close");
    public static string ButtonTip => L("Raccourcis clavier · ?", "Keyboard shortcuts · ?");

    private static Cap K(string legend, string? name = null, double width = 1, string second = "") => new(legend, width, name, second);
    private static Cap Gap(double width) => new("", width, Gap: true);
    private static Cap Letter(char c) => new(c.ToString(), 1, c.ToString());
    private static IEnumerable<Cap> Letters(string letters) => letters.Select(Letter);
    /// <summary>1 to 0, with the other sign of each key (« & » on an AZERTY, « ! » on a QWERTY).</summary>
    private static IEnumerable<Cap> Digits(string signs) => Enumerable.Range(0, 10).Select(n => K(((n + 1) % 10).ToString(), "D" + (n + 1) % 10, 1, signs[n].ToString()));

    private static IReadOnlyList<IReadOnlyList<Cap>> PcRows(bool azerty)
    {
        // The names Help gives them (MainWindow.Guide), on a QWERTY read in French too.
        var function = new List<Cap> { K(L("Échap", "Esc"), "Escape"), Gap(1) }; var enter = L("Entrée", "Enter");
        for (var group = 0; group < 3; group++)
        {
            if (group > 0) function.Add(Gap(.5));
            for (var n = 1; n <= 4; n++) { var f = group * 4 + n; function.Add(K("F" + f, "F" + f)); }
        }
        Cap[] block1 = [Gap(.5), K(L("Inser", "Ins")), K(L("Origine", "Home")), K(L("Pg préc.", "PgUp"), "PageUp")], block2 = [Gap(.5), K(L("Suppr", "Del")), K(L("Fin", "End")), K(L("Pg suiv.", "PgDn"), "PageDown")];
        Cap[] bottom = [K("Ctrl", "LeftCtrl", 1.25), K("Win", null, 1.25), K("Alt", null, 1.25), K(L("Espace", "Space"), "Space", 6.25), K(azerty ? "AltGr" : "Alt", null, 1.25), K("Fn", null, 1.25), K("Menu", null, 1.25), K("Ctrl", null, 1.25), Gap(.5), K("←", "Left"), K("↓", "Down"), K("→", "Right")];
        if (azerty)
            return
            [
                function,
                [K("²"), .. Digits("&é\"'(-è_çà"), K(")"), K("="), K("⌫", null, 2), .. block1],
                [K("Tab", null, 1.5), .. Letters("AZERTYUIOP"), K("^"), K("$"), K(enter, null, 1.5), .. block2],
                [K("Caps", null, 1.75), .. Letters("QSDFGHJKLM"), K("ù"), K("*"), K("", null, 1.25)],
                // On an AZERTY the comma's key is OemComma, the semicolon's next to it OemPeriod: a frame back, a frame forward.
                [K("Shift", null, 1.25), K("<"), .. Letters("WXCVBN"), K(",", "OemComma", 1, "?"), K(";", "OemPeriod", 1, "."), K(":"), K("!"), K("Shift", "RightShift", 2.75), Gap(1.5), K("↑", "Up")],
                bottom,
            ];
        return
        [
            function,
            [K("`"), .. Digits("!@#$%^&*()"), K("-"), K("="), K("⌫", null, 2), .. block1],
            [K("Tab", null, 1.5), .. Letters("QWERTYUIOP"), K("["), K("]"), K("\\", null, 1.5), .. block2],
            [K("Caps", null, 1.75), .. Letters("ASDFGHJKL"), K(";"), K("'"), K(enter, null, 2.25)],
            [K("Shift", null, 2.25), .. Letters("ZXCVBNM"), K(",", "OemComma", 1, "<"), K(".", "OemPeriod", 1, ">"), K("/", null, 1, "?"), K("Shift", "RightShift", 2.75), Gap(1.5), K("↑", "Up")],
            bottom,
        ];
    }

    private static IReadOnlyList<IReadOnlyList<Cap>> MacRows(bool azerty)
    {
        var function = new List<Cap> { K("esc", "Escape", 1.5) };
        for (var f = 1; f <= 12; f++) function.Add(K("F" + f, null, 13d / 12));
        Cap[] bottom = [K("fn", "Fn"), K("⌃"), K("⌥"), K("⌘", "LWin", 1.25), K(L("espace", "space"), "Space", 5), K("⌘", null, 1.25), K("⌥"), new("←", 1, "Left", Half: true), new("↑", 1, "Up", Below: new("↓", 1, "Down")), new("→", 1, "Right", Half: true)];
        if (azerty)
            return
            [
                function,
                [K("@"), .. Digits("&é\"'(§è!çà"), K(")"), K("-"), K("⌫", null, 1.5)],
                [K("⇥", null, 1.5), .. Letters("AZERTYUIOP"), K("^"), K("$"), K("↩")],
                [K("⇪", null, 1.75), .. Letters("QSDFGHJKLM"), K("ù"), K("`"), K("", null, .75)],
                [K("⇧", null, 1.25), K("<"), .. Letters("WXCVBN"), K(",", "OemComma", 1, "?"), K(";", "OemPeriod", 1, "."), K(":"), K("="), K("⇧", "RightShift", 2.25)],
                bottom,
            ];
        return
        [
            function,
            [K("`"), .. Digits("!@#$%^&*()"), K("-"), K("="), K("⌫", null, 1.5)],
            [K("⇥", null, 1.5), .. Letters("QWERTYUIOP"), K("["), K("]"), K("\\")],
            [K("⇪", null, 1.75), .. Letters("ASDFGHJKL"), K(";"), K("'"), K("↩", null, 1.75)],
            [K("⇧", null, 2.25), .. Letters("ZXCVBNM"), K(",", "OemComma", 1, "<"), K(".", "OemPeriod", 1, ">"), K("/", null, 1, "?"), K("⇧", "RightShift", 2.25)],
            bottom,
        ];
    }
}
