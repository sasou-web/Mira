using System.Reflection;
using Avalonia;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Mira.Core;
using Mira.Mac.Views;
using static Mira.Core.Lang;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// A subtitle file added to the film playing by another device, then deleted: in the list at once, gone from it at once,
    /// without opening the film again (ogsas, 2026-12-28), on the file as it is and on a conversion; and one dropped on the player.
    /// </summary>
    private static async Task SubtitlesArriveAsync(MainWindow window, MockJellyfin mock, MediaItem movie, Action<bool, string, string> check)
    {
        const string what = "sous-titres ajoutés pendant le film : ";
        using var streams = await Task.Run(() => StreamServer.TryStart(mock));
        if (streams is null) { check(false, what + "le Jellyfin du contrôle sert ses vidéos", $"{StreamServer.Prefix} déjà pris"); return; }
        const string english = "/media/Film.en.srt", french = "/media/Film.fr.srt", spanish = "/media/Film.es.srt";
        var dropped = Path.Combine(Path.GetTempPath(), $"Film-{Guid.NewGuid():N}.de.srt"); await File.WriteAllTextAsync(dropped, "1\n00:00:00,000 --> 00:10:00,000\nMine\n");
        var mine = Path.Combine(Path.GetTempPath(), $"Film-{Guid.NewGuid():N}.fr.srt"); File.Copy(dropped, mine);
        var (languages, keep) = (window.Settings.SubtitleLanguage, window.Settings.KeepLoadedSubtitles);
        (window.Settings.SubtitleLanguage, window.Settings.KeepLoadedSubtitles) = ("fre,fra,fr", false);
        mock.StreamOverHttp = true;
        try
        {
            foreach (var converted in new[] { false, true })
            {
                var way = what + (converted ? "conversion, " : "fichier tel quel, ");
                // As Jellyfin: the files in the order of their names, every number after the new one moved.
                void Beside(params (string File, string Language)[] files) { mock.StreamSubtitles = files; mock.SubtitlesBeside.Clear(); mock.SubtitlesBeside.AddRange(files.Select(x => x.File)); }
                mock.StreamConverted = converted; Beside((english, "eng"));
                await window.PlayAsync(movie, fromStart: true);
                var player = window.Player!;
                if (!await Until(() => player is { IsFileLoaded: true, ReopeningForCheck: false, TracksDueForCheck: false } && player.SubtitleRowsForCheck.Contains(english), 30)) { check(false, way + "le film s’ouvre", window.NoticeText ?? ""); return; }
                await Task.Delay(500);
                var played = streams.Streams;
                // The French ones, what this account starts with, while nothing shows: at once on screen.
                Beside((english, "eng"), (french, "fre")); player.TitlesChanged([movie.Id]);
                check(await Until(() => player.ShownRowForCheck == french, 5) && player.StatusForCheck is { Text: { } line, Button: null } && line == L("Nouveaux sous-titres : Français · SRT", "New subtitles: French · SRT"),
                    way + "dans la liste et à l’écran, sans rien relancer", $"{player.ShownRowForCheck ?? "aucun"}, « {player.StatusForCheck.Text} », lignes : {string.Join(", ", player.SubtitleRowsForCheck)}");
                // The person reads the English ones: Spanish come, listed first, and only offered.
                player.ChooseSubtitleRowForCheck(english); await Until(() => player.ShownRowForCheck == english, 5);
                Beside((spanish, "spa"), (english, "eng"), (french, "fre")); player.TitlesChanged([movie.Id.ToUpperInvariant()]);
                var offered = await Until(() => player.StatusForCheck.Button == NewSubtitles.Show, 5);
                var rows = player.SubtitleRowsForCheck;
                check(offered && player.ShownRowForCheck == english && rows.Order().SequenceEqual(new[] { english, french, spanish }.Order()), way + "proposés, ceux choisis restent", $"{player.ShownRowForCheck ?? "aucun"}, « {player.StatusForCheck.Text} », lignes : {string.Join(", ", rows)}");
                player.PressStatusForCheck();
                check(await Until(() => player.ShownRowForCheck == spanish && player.Engine?.Get("current-tracks/sub/external-filename")?.Contains("/Subtitles/0/", StringComparison.Ordinal) == true, 8), way + "« Afficher »", $"{player.ShownRowForCheck ?? "aucun"}, {player.Engine?.Get("current-tracks/sub/external-filename")}");
                // Those, deleted by someone else.
                Beside((english, "eng"), (french, "fre")); player.TitlesChanged([movie.Id]);
                check(await Until(() => player is { IsFileLoaded: true, ReopeningForCheck: false, TracksDueForCheck: false } && player.ShownRowForCheck is null && !player.SubtitleRowsForCheck.Contains(spanish) && player.StatusForCheck.Text == NewSubtitles.GoneText, 15),
                    way + "supprimés ailleurs", $"{player.ShownRowForCheck ?? "aucun"}, « {player.StatusForCheck.Text} », lignes : {string.Join(", ", player.SubtitleRowsForCheck)}");
                check(streams.Streams == played, way + "la vidéo n’est pas rouverte", $"{played} → {streams.Streams}");
                // A long pause: Jellyfin ends its conversion after a minute, and would start it again from the numbers its
                // address had (another language). Opened again before that, once, still paused; a file as it is never is.
                var at = player.Engine?.Number("time-pos") ?? 0;
                player.Engine?.Set("pause", "yes"); await Task.Delay(700); player.PausedForCheck(TimeSpan.FromSeconds(30)); await Task.Delay(1200);
                check(streams.Streams == played, way + "une pause courte ne rouvre rien", $"{played} → {streams.Streams}");
                player.PausedForCheck(ConvertedTracks.LongestPause); await Task.Delay(1500);
                await Until(() => player is { IsFileLoaded: true, ReopeningForCheck: false, TracksDueForCheck: false }, 15); var again = streams.Streams;
                player.PausedForCheck(ConvertedTracks.LongestPause); await Task.Delay(1500);
                var after = player.Engine?.Number("time-pos") ?? 0;
                check(converted ? again > played && streams.Streams == again && player.Engine?.Flag("pause") == true && after - at is > -1 and < 4 : streams.Streams == played, way + (converted ? "une longue pause la rouvre une fois, en pause au même endroit" : "une longue pause ne rouvre rien"),
                    $"{played} → {again} → {streams.Streams}, {at:0.0} s → {after:0.0} s{(player.Engine?.Flag("pause") == true ? ", en pause" : "")}");
                player.Engine?.Set("pause", "no"); await Task.Delay(700);
                // Someone else's file comes while this Mac sends its own: both in the list, each once, its own on screen.
                window.Settings.KeepLoadedSubtitles = true; PlayerPage.ForgetSentForCheck();
                var sending = player.LoadSubtitleAsync(mine); Beside((english, "eng"), (french, "fre"), (spanish, "spa")); player.TitlesChanged([movie.Id]);
                await sending; player.TitlesChanged([movie.Id]);
                var both = await Until(() => player.StatusForCheck.Button == NewSubtitles.Show && player.SubtitleRowsForCheck.Contains(spanish), 10); await Task.Delay(500); rows = player.SubtitleRowsForCheck;
                check(both && rows.Order().SequenceEqual(new[] { english, french, spanish, MockJellyfin.KeptSubtitle }.Order()) && player.Engine?.Get("current-tracks/sub/external-filename") == mine, way + "celui d’un autre arrivé pendant l’envoi du sien",
                    $"« {player.StatusForCheck.Text} », lignes : {string.Join(", ", rows)}, à l’écran {player.Engine?.Get("current-tracks/sub/external-filename") ?? "aucun"}");
                window.Settings.KeepLoadedSubtitles = false;
                if (!converted) await DropAsync(window, player, dropped, way, check);
                await window.StopPlaybackAsync(); await Task.Delay(300);
            }
        }
        finally
        {
            mock.StreamOverHttp = mock.StreamConverted = false; mock.StreamSubtitles = []; mock.SubtitlesBeside.Clear();
            (window.Settings.SubtitleLanguage, window.Settings.KeepLoadedSubtitles) = (languages, keep); await window.StopPlaybackAsync(); File.Delete(dropped); File.Delete(mine); PlayerPage.ForgetSentForCheck();
        }
    }

    /// <summary>A file held over the film, then dropped, by Avalonia's own events: what the Finder gives a real Mac.</summary>
    private static async Task DropAsync(MainWindow window, PlayerPage player, string path, string way, Action<bool, string, string> check)
    {
        // Its constructors are not public.
        var device = Activator.CreateInstance(typeof(DragDropDevice), nonPublic: true)!; var process = typeof(DragDropDevice).GetMethod("ProcessRawEvent", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, [typeof(RawDragEvent)])
            ?? typeof(DragDropDevice).GetMethod("ProcessRawEvent", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, [typeof(RawInputEventArgs)])!;
        var middle = new Point(window.Bounds.Width / 2, window.Bounds.Height / 2);
        async Task<DragDropEffects> Send(RawDragEventType type, string file)
        {
            var data = new DataTransfer(); data.Add(DataTransferItem.Create(DataFormat.File, (IStorageItem)(await window.StorageProvider.TryGetFileFromPathAsync(file))!));
            var sent = Activator.CreateInstance(typeof(RawDragEvent), device, type, window, middle, data, DragDropEffects.Copy, RawInputModifiers.None)!;
            process.Invoke(device, [sent]); return (DragDropEffects)sent.GetType().GetProperty("Effects")!.GetValue(sent)!;
        }
        await Until(() => player.StatusForCheck.Text is null, 12);
        var film = Path.ChangeExtension(path, ".mkv"); await File.WriteAllTextAsync(film, "");
        try { check(await Send(RawDragEventType.DragEnter, film) == DragDropEffects.None && player.StatusForCheck.Text is null, way + "une vidéo glissée ne fait rien", player.StatusForCheck.Text ?? ""); await Send(RawDragEventType.DragLeave, film); }
        finally { File.Delete(film); }
        await Send(RawDragEventType.DragEnter, path); var effects = await Send(RawDragEventType.DragOver, path); var said = player.StatusForCheck.Text;
        await Send(RawDragEventType.Drop, path);
        var shown = await Until(() => player.Engine?.Get("current-tracks/sub/external-filename") == path, 5);
        check(effects == DragDropEffects.Copy && said == NewSubtitles.DropText && shown && player.StatusForCheck.Text != NewSubtitles.DropText, way + "un fichier déposé s’affiche", $"{effects}, « {said} », à l’écran {player.Engine?.Get("current-tracks/sub/external-filename") ?? "aucun"}");
    }
}
