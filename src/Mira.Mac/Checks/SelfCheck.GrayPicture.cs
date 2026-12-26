using Avalonia.Controls;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Playback;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// A grey picture (a friend's Mac, 0.8.7), made here by mpv's contrast: the player takes its steps back until it draws
    /// without OpenGL, the video still playing. The same picture once the film has been seen is a plain card of the film:
    /// nothing is touched (<c>PlayerPage.WatchGrey</c>).
    /// </summary>
    private static async Task GrayPictureAsync(MainWindow window, PlayerPage player, MpvPlayer engine, Action<bool, string, string> Check)
    {
        if (player.Surface is not VideoView view) { Check(true, "image grise : réparée", "pas de rendu OpenGL ici : non mesurable"); return; }
        // Without sound, the video let go during the move would end the file: a Mac always has a sound output.
        if (string.IsNullOrEmpty(engine.Get("current-ao"))) { Check(true, "image grise : réparée", "pas de sortie audio sur cette machine : non mesurable"); return; }
        void Gray(bool on) { engine.Set("contrast", on ? "-100" : "0"); engine.Set("brightness", on ? "50" : "0"); }
        engine.Set("loop-file", "inf");
        // A plain card in the middle of the film: seven looks at one colour, and the film goes on as it was.
        var seen = await Until(() => view.Varied, 10);
        Gray(true);
        var plain = await Until(() => view.Flat.Flat, 5);
        var looks = view.Flat.Looks;
        await Until(() => view.Flat.Looks >= looks + 6, 15);
        Check(seen && plain && view.Flat.Flat && view.Flat.Looks >= looks + 6 && window.Settings.VideoRepair == 0 && player.Surface == view,
            "image grise : un carton uni dans le film n’est pas une panne", $"film vu {seen}, uni {plain}, {view.Flat.Looks - looks} regards de suite, étape {window.Settings.VideoRepair}");
        Gray(false); window.Settings.VideoRepair = 0;
        // « Réparer » of ⋮, for a grey screen no look sees: one step at once, said in « Informations ».
        player.MoreButton.Flyout!.ShowAt(player.MoreButton);
        await Task.Delay(600);
        var repairButton = ((player.MoreButton.Flyout as Flyout)?.Content as Control)?.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(x => Avalonia.Automation.AutomationProperties.GetName(x)?.StartsWith(Lang.L("Essayer la réparation 1", "Try repair 1")) == true);
        repairButton?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(300);
        var asked = player.InfoText() ?? "";
        Check(repairButton is not null && window.Settings.VideoRepair == 1 && asked.Contains(Lang.L("Réparé", "Repaired")) && asked.Contains(Lang.L("Image lue", "Frame read")),
            "image grise : « Réparer » à la main", $"bouton {(repairButton is null ? "absent" : "trouvé")}, étape {window.Settings.VideoRepair} — {asked.Replace('\n', ' ')}");
        player.MoreButton.Flyout.Hide();
        // Grey from the first frame. Bars beside the picture, as on a screen wider than the film (a MacBook's 2940 × 1640
        // around a 16:9 film): black there, grey in the middle, it is still the grey picture.
        engine.Set("video-aspect-override", "4:3"); Gray(true);
        await Until(() => view.Flat.Flat, 5);
        player.FilmNeverSeen();
        var repaired = await Until(() => player.Surface is SoftwareVideoView, 45);
        var frames = player.Surface?.Frames ?? 0;
        Gray(false); engine.Set("video-aspect-override", "-1");
        var drawing = repaired && await Until(() => player.Surface?.Frames > frames + 12, 10);
        Check(repaired && drawing && window.Settings.VideoRepair == 3 && !(player.InfoText() ?? "").Contains("OpenGL ·"),
            "image grise : réparée", $"étape {window.Settings.VideoRepair}, {player.Surface?.GetType().Name}, {player.Surface?.Frames} images");
        engine.Set("loop-file", "no"); window.Settings.VideoRepair = 0;
    }
}
