using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// « Delete this file? » in the player: two files Jellyfin keeps, the one showing asked about under its row, « Keep »
    /// first, then deleted on the stand-in server and gone from the player; the other, in a folder Jellyfin only reads, stays and says why.
    /// </summary>
    private static async Task SubtitleFilesAsync(PlayerPage player, MockJellyfin mock, Playback.MpvPlayer engine, string output, Action<bool, string, string> check)
    {
        const string gone = "/media/Film.fr.0.srt", stays = "/read-only/Film.fr.srt";
        mock.SubtitlesBeside.AddRange(["/media/Film.en.srt", gone, stays]);
        var folder = Path.Combine(output, "subtitle-files"); Directory.CreateDirectory(folder);
        string Lines(string name) { var file = Path.Combine(folder, name); File.WriteAllText(file, "1\n00:00:00,000 --> 00:10:00,000\nA line\n"); return file; }
        engine.TryCommand("sub-add", Lines("stays.srt"), "select", "", "fre"); var other = engine.Get("sid");
        engine.TryCommand("sub-add", Lines("test.srt"), "select", "Test", "fre"); var shown = engine.Get("sid");
        var flyout = (Flyout)player.TracksButton.Flyout!;
        player.ShowControlsForCheck(); flyout.ShowAt(player.TracksButton); await Task.Delay(300);
        IEnumerable<Button> Buttons() => (flyout.Content as Control)?.GetVisualDescendants().OfType<Button>() ?? [];
        // An answer by its words: the bins' own name starts with « Delete » too.
        Button? Bin() => Buttons().FirstOrDefault(x => AutomationProperties.GetName(x)?.StartsWith(JellyfinSubtitles.DeleteName, StringComparison.Ordinal) == true);
        Button? Named(string words) => Buttons().FirstOrDefault(x => (x.Content as TextBlock)?.Text == words);
        var before = Bin();
        player.AskDeleteForCheck(other, stays); player.AskDeleteForCheck(shown, gone); await Task.Delay(400);
        var keep = Named(JellyfinSubtitles.DeleteKeep); var delete = Named(JellyfinSubtitles.Delete);
        ScreenColour(Path.Combine(output, "08e-subtitle-delete.png"));
        check(before is null && keep is { IsFocused: true } && delete is not null && flyout.Content is Control menu && Unnamed(menu).Count == 0, "lecteur : la corbeille demande sous la ligne, « Garder » d’abord",
            $"corbeille avant {before is not null}, Garder {keep?.IsFocused}, Supprimer {delete is not null}");
        delete?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var deleted = await Until(() => !mock.SubtitlesBeside.Contains(gone) && Named(JellyfinSubtitles.Delete) is null, 5);
        var left = engine.Tracks().Where(x => x.Type == "sub").Select(x => x.Id).ToList();
        check(deleted && mock.SubtitlesBeside.Count == 2 && left.Contains(other!) && !left.Contains(shown!) && engine.Get("sid") is "no" or "false" && flyout.IsOpen, "lecteur : un fichier de sous-titres supprimé de Jellyfin quitte le lecteur, l’autre reste",
            $"serveur : {string.Join(", ", mock.SubtitlesBeside)} ; pistes {string.Join(", ", left)}, choisie {engine.Get("sid")}");
        player.AskDeleteForCheck(other, stays); await Task.Delay(200);
        Named(JellyfinSubtitles.Delete)?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var refused = await Until(() => (flyout.Content as Control)?.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == JellyfinSubtitles.DeletedText(SubtitleDeleted.NotDeleted)) == true, 5);
        ScreenColour(Path.Combine(output, "08e-subtitle-not-deleted.png"));
        check(refused && mock.SubtitlesBeside.Contains(stays) && engine.Tracks().Any(x => x.Type == "sub" && x.Id == other), "lecteur : un fichier que Jellyfin ne peut pas supprimer reste, et le menu dit pourquoi", $"dit {refused}");
        flyout.Hide(); engine.TryCommand("sub-remove", other!); mock.SubtitlesBeside.Clear();
    }
}
