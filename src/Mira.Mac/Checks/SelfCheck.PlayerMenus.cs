using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Services;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The player's menus from the keys and from a controller (<see cref="MacGamepad"/> stood in for), an episode playing: a menu
    /// open has the arrows and Escape to itself, the film left as it was; ☰, LB and RB go from menu to menu, A chooses, B closes.
    /// </summary>
    private static async Task PlayerMenusAsync(MainWindow window, PlayerPage player, string output, Action<bool, string, string> check)
    {
        const string what = "menus du lecteur, ";
        Control? Content(Button button) => (button.Flyout as Flyout)?.Content as Control;
        Control? Focused() => window.FocusManager?.GetFocusedElement() as Control;
        bool In(Button button) => button.Flyout?.IsOpen == true && Content(button) is { } content && Focused() is { } focused && content.IsVisualAncestorOf(focused);
        string At() => Focused() is { } focused ? $"{focused.GetType().Name} « {AutomationProperties.GetName(focused)} »" : "rien";
        string Film() => $"{player.Volume} {player.Engine?.Flag("pause")} {window.WindowState} {player.IsMini}";
        void Closed() { foreach (var button in new[] { player.TracksButton, player.MoreButton, player.EpisodesButton }) button.Flyout?.Hide(); }

        // Still: the episode of the check lasts six seconds, and the next one closes the menus.
        var ran = player.Engine?.Flag("pause") != true; if (ran) { Key(window, Avalonia.Input.Key.Space); await Until(() => player.Engine?.Flag("pause") == true, 5); }

        // —— The keyboard ——
        Key(window, Avalonia.Input.Key.E); await Until(() => In(player.EpisodesButton), 5); await Task.Delay(300);
        var film = Film(); var playing = At(); var onPlaying = Focused()?.Classes.Contains("on") == true;
        Press(window, Avalonia.Input.Key.Down); var after = At(); await Task.Delay(300);
        var moved = In(player.EpisodesButton) && At() != playing; var still = Film() == film; after += $" puis {At()}, ouvert {player.EpisodesButton.Flyout?.IsOpen}";
        Press(window, Avalonia.Input.Key.Escape); await Task.Delay(500);
        check(onPlaying && moved && still && !player.MenuOpen && window.Player == player && !player.IsMini && Film() == film, what + "au clavier : les flèches dans la liste, Échap la ferme, le film comme avant",
            $"sur l’épisode en cours {onPlaying}, ↓ de {playing} à {after} {moved}, film « {film} » puis « {Film()} », menu ouvert {player.MenuOpen}");
        Closed();

        // —— A controller, in couch mode (the setting alone: the window stays where the other checks want it) ——
        var couch = window.Settings.CouchMode; var paused = player.Engine?.Flag("pause");
        window.Settings.CouchMode = true; window.Classes.Set("couch", true);
        MacGamepad.Override(new PadState(Pad.None)); await Until(() => window.PadConnected, 5);
        async Task Push(Pad button)
        {
            foreach (var state in new[] { button, Pad.None }) { MacGamepad.Override(new PadState(state)); await Until(() => MacGamepad.ForcedRead, 5); await Task.Delay(120); }
            await Task.Delay(200);
        }
        try
        {
            await Push(Pad.Menu); await Until(() => In(player.TracksButton), 5);
            check(In(player.TracksButton), what + "à la manette : ☰ ouvre l’audio et les sous-titres, le focus dedans", $"{At()} (manette lue {MacGamepad.ForcedRead}, fenêtre devant {window.IsActive})");
            await Task.Delay(300); ScreenColour(Path.Combine(output, "08c2-player-menu-pad.png"));
            // Everywhere in it, but « Load a file… », whose window a controller cannot drive.
            var seen = new HashSet<string>(); var file = false;
            foreach (var way in new[] { Pad.Down, Pad.Down, Pad.Down, Pad.Down, Pad.Down, Pad.Down, Pad.Right, Pad.Up, Pad.Up, Pad.Left }) { await Push(way); seen.Add(At()); file |= Equals(Focused()?.Tag, MainWindow.FileWindow); }
            check(In(player.TracksButton) && seen.Count >= 3 && !file, what + "à la manette : la croix va de choix en choix, sans en sortir", string.Join(" → ", seen));
            // A: acts, the menu still open and drawn again; the focus on the same choice, from which the keys go on.
            Button? Later() => Content(player.TracksButton)?.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => AutomationProperties.GetName(x) == Lang.L("Sous-titres 0,5 s plus tard", "Subtitles 0.5 s later"));
            var later = Later(); later?.Focus(NavigationMethod.Directional); var delay = player.Engine?.Get("sub-delay");
            await Push(Pad.A); await Task.Delay(300);
            check(later is not null && In(player.TracksButton) && Focused() == Later() && Focused() != later && player.Engine?.Get("sub-delay") != delay, what + "à la manette : A choisit, le menu reste, et la croix repart de ce choix", $"décalage {delay} → {player.Engine?.Get("sub-delay")}, {At()}");
            await Push(Pad.Left); await Push(Pad.A);
            await Push(Pad.RightShoulder); await Until(() => In(player.EpisodesButton), 5); var episodes = In(player.EpisodesButton) && !player.TracksButton.Flyout!.IsOpen;
            await Push(Pad.RightShoulder); await Until(() => In(player.MoreButton), 5); var more = In(player.MoreButton) && player.MoreButton.Classes.Contains("open");
            await Push(Pad.LeftShoulder); await Push(Pad.LeftShoulder); await Until(() => In(player.TracksButton), 5); var back = In(player.TracksButton);
            check(episodes && more && back, what + "à la manette : RB passe aux épisodes puis à « ⋮ », LB revient", $"épisodes {episodes}, ⋮ {more}, retour {back} ({At()})");
            await Push(Pad.B); await Task.Delay(300);
            check(!player.MenuOpen && window.Player == player && player.Engine?.Flag("pause") == paused, what + "à la manette : B ferme le menu, pas le film", $"menu ouvert {player.MenuOpen}, {At()}");
            await Push(Pad.Menu); await Until(() => player.MenuOpen, 5); var open = player.MenuOpen; await Push(Pad.Menu); await Task.Delay(300);
            check(open && !player.MenuOpen && player.Engine?.Flag("pause") == paused, what + "à la manette : ☰ encore ferme le menu, le film comme avant", $"ouvert {open} puis {player.MenuOpen}, pause {player.Engine?.Flag("pause")}");
        }
        finally { MacGamepad.StopOverride(); window.Settings.CouchMode = couch; window.Classes.Set("couch", couch); Closed(); await Task.Delay(300); if (ran) Key(window, Avalonia.Input.Key.Space); }
    }
}
