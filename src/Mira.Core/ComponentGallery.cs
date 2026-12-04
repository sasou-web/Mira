namespace Mira.Core;

/// <summary>
/// The gallery of components (point 16 of the design-system review): Windows (Checks/MainWindow.ComponentGallery.cs,
/// in « --public-gallery ») and the Mac (its self-check) draw each component in each state on one page, then read a
/// pixel of each and compare it with what the tokens say. The same cells and the same colours on both apps: a
/// component that drifts on one of them fails there, and the page's capture shows it at a glance.
/// </summary>
public static class ComponentGallery
{
    /// <summary>A pixel to read: in <paramref name="Cell"/> (each app names its cells so), the colour the tokens give.</summary>
    public readonly record struct Probe(string Cell, string Expected, string What, int Tolerance = 4);

    // The tokens these colours come from (tests/fixtures/design-tokens.json): the gallery must not need the file.
    private const string Black = "#000000", Raised2 = "#242424", Text = "#F5F5F5", OnAccent = "#121212", Field = "#121212", Edge = "#666666";
    /// <summary>The wash of hover (11 %) and press (19 %) in a button's own ink, as both apps draw it.</summary>
    public const double HoverWash = .11, PressWash = .19, Disabled = .35;

    public static IReadOnlyList<Probe> Probes { get; } =
    [
        new("button", Raised2, "a button at rest: Raised2"),
        new("button-hover", Mix(Raised2, Text, HoverWash), "under the pointer: 11 % of its ink"),
        new("button-pressed", Mix(Raised2, Text, PressWash), "pressed: 19 % of its ink"),
        new("button-disabled", Mix(Black, Raised2, Disabled), "disabled: 35 % over the page"),
        new("primary", Text, "the main action: white"),
        new("primary-hover", Mix(Text, OnAccent, HoverWash), "white under the pointer"),
        new("quiet", Black, "a quiet button: the page shows"),
        new("focus", Text, "the keyboard's ring, 2 px outside", 24),
        new("switch-on", Text, "a switch on: Accent"),
        new("switch-off", Edge, "a switch off: SwitchTrack, 3:1"),
        new("field", Field, "a field at rest: Field"),
        new("field-edge", Edge, "its edge: FieldEdge, 3:1", 24),
    ];

    /// <summary><paramref name="over"/> laid at <paramref name="share"/> over <paramref name="under"/>, as #RRGGBB.</summary>
    public static string Mix(string under, string over, double share)
    {
        var (a, b) = (Rgb(under), Rgb(over));
        int Channel(int x, int y) => (int)Math.Round(x + (y - x) * share);
        return $"#{Channel(a.R, b.R):X2}{Channel(a.G, b.G):X2}{Channel(a.B, b.B):X2}";
    }

    public static (int R, int G, int B) Rgb(string hex) => (Convert.ToInt32(hex.Substring(1, 2), 16), Convert.ToInt32(hex.Substring(3, 2), 16), Convert.ToInt32(hex.Substring(5, 2), 16));

    /// <summary>A pixel read close enough to <paramref name="expected"/>: rendering rounds a channel by a step or two.</summary>
    public static bool Near(byte r, byte g, byte b, string expected, int tolerance = 4)
    {
        var (er, eg, eb) = Rgb(expected);
        return Math.Abs(r - er) <= tolerance && Math.Abs(g - eg) <= tolerance && Math.Abs(b - eb) <= tolerance;
    }
}
