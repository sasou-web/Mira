using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

// Aide → « Raccourcis clavier » (⌘/, in Aide's window: SettingsPage.Tabs.cs): the keys Mira reads on a Mac, as the Windows guide lists its own, keycaps beside
// what they do. Kept with the keys themselves: OnKeyDown (MainWindow.cs), the menu bar (MainWindow.Menu.cs), the player
// (PlayerPage.Keys.cs), the zoom of the posters (MainWindow.Trackpad.cs).
public sealed partial class MainWindow
{
    /// <summary>The shortcuts by group, each its keys then what it does: for Aide and the self-check.</summary>
    public static IReadOnlyList<(string Group, IReadOnlyList<(string[] Keys, string Text)> Lines)> Shortcuts =>
    [
        (L("Partout", "Everywhere"),
        [
            (["⌘", L("1 à 5", "1 to 5")], L("pages du rail", "sidebar pages")),
            (["⌘", "F"], L("rechercher", "search")),
            (["⌘", ","], L("réglages", "settings")),
            (["⌘", "["], L("page précédente", "previous page")),
            (["⌘", "]"], L("page suivante", "next page")),
            ([L("Échap", "Esc")], L("revenir en arrière", "go back")),
            (["⌘", "+ −"], L("affiches plus grandes, plus petites", "bigger, smaller posters")),
            (["⌘", "0"], L("affiches à leur taille", "posters at their size")),
            (["⌃", "⌘", "F"], L("plein écran", "full screen")),
            (["⌘", "M"], L("placer dans le Dock", "minimize")),
            (["⌘", "W"], L("fermer la fenêtre (Mira reste dans le Dock)", "close the window (Mira stays in the Dock)")),
            (["⌘", "Q"], L("quitter Mira", "quit Mira")),
            (["⌘", "/"], L("ces raccourcis", "these shortcuts")),
        ]),
        (L("Pendant la lecture", "While playing"),
        [
            ([L("Espace", "Space")], L("lecture ou pause", "play or pause")),
            (["←", "→"], L("10 s en arrière, en avant", "10 s back, forward")),
            (["⇧", "← →"], L("1 min en arrière, en avant", "1 min back, forward")),
            (["0", L("à", "to") + " 9"], L("aller à 0 – 90 %", "jump to 0 – 90 %")),
            (["↑", "↓"], L("volume", "volume")),
            (["M"], L("couper le son", "mute")),
            (["C"], L("sous-titres", "subtitles")),
            (["F"], L("plein écran", "full screen")),
            (["S"], L("passer l’intro ou le générique", "skip the intro or credits")),
            (["fn ↑", "fn ↓"], L("chapitre précédent, suivant", "previous, next chapter")),
            (["N"], L("épisode suivant", "next episode")),
            (["P"], L("épisode précédent", "previous episode")),
            (["E"], L("épisodes", "episodes")),
            (["⌘", "S"], L("capturer l’image", "capture the picture")),
            ([",", "."], L("image précédente, suivante (« ; » sur un AZERTY)", "previous, next frame (“;” on an AZERTY)")),
            (["?"], L("tous les raccourcis sur le clavier", "every shortcut on the keyboard")),
            (["I"], L("mini-lecteur", "mini player")),
            (["X"], L("fermer le mini-lecteur", "close the mini player")),
            (["⌘", "["], L("réduire le lecteur", "shrink the player")),
            ([L("Échap", "Esc")], L("quitter le plein écran, sinon réduire le lecteur", "leave full screen, else shrink the player")),
        ]),
    ];

    internal static Control ShortcutLine(string[] keys, string text)
    {
        // Its keys, then its text in what is left of the column, on two lines in a small window: never under the next column's.
        var row = new DockPanel { Margin = new Thickness(0, 0, 12, 9) };
        var caps = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(caps, Dock.Left); row.Children.Add(caps);
        foreach (var key in keys)
            caps.Children.Add(new Squircle
            {
                MinWidth = 28, Height = 26, Padding = new Thickness(8, 0), CornerRadius = Ui.RadiusSmall,
                Background = Ui.Raised, BorderBrush = Ui.TrackPill, BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = key, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
        row.Children.Add(new TextBlock { Text = text, FontSize = 13, Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0, 0, 0) });
        // VoiceOver reads the line as one: the keys, then what they do.
        Avalonia.Automation.AutomationProperties.SetName(row, string.Join(" ", keys) + L(" : ", ": ") + text);
        return row;
    }
}
