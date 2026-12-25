using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The subtitle files of a film over the network come in another order each time the stream is opened, and mpv numbers
    /// them as they come: the one chosen shows again once the Mac wakes, and the one « C » had hidden comes back (2026-12-25).
    /// </summary>
    private static async Task SubtitlesBackAsync(MainWindow window, MockJellyfin mock, MediaItem movie, Action<bool, string, string> check)
    {
        const string what = "sous-titres après la veille : ";
        using var streams = await Task.Run(() => StreamServer.TryStart(mock));
        if (streams is null) { check(false, what + "le Jellyfin du contrôle sert ses vidéos", $"{StreamServer.Prefix} déjà pris"); return; }
        string[] files = ["/media/Film.fr.srt", "/media/Film.en.srt", "/media/Film.es.srt"];
        mock.StreamSubtitles = [(files[0], "fre"), (files[1], "eng"), (files[2], "spa")];
        mock.StreamOverHttp = true;
        try
        {
            streams.SubtitleDelay = i => TimeSpan.FromMilliseconds(100 + 500 * i);
            await window.PlayAsync(movie, fromStart: true);
            var player = window.Player;
            string? Shown() => player?.SubtitleFileForCheck;
            string? Sid(string file) => player?.Engine?.Tracks().Where(x => x.Type == "sub").Select(x => x.Id).FirstOrDefault(x => player.SubtitleFileOfForCheck(x) == file);
            var ready = await Until(() => player is { IsFileLoaded: true, ReopeningForCheck: false } && Sid(files[2]) is not null, 30);
            var first = Sid(files[0]);
            if (!ready || first is null) { check(false, what + "les trois fichiers dans le lecteur", window.NoticeText ?? $"{first} {Sid(files[1])} {Sid(files[2])}"); return; }
            player!.ChooseSubtitlesForCheck(first);
            await Task.Delay(300);
            // The last one first this time: every file has another number.
            streams.SubtitleDelay = i => TimeSpan.FromMilliseconds(1100 - 500 * i);
            player.SleepForCheck(); player.WakeForCheck();
            var back = await Until(() => player is { IsFileLoaded: true, ReopeningForCheck: false, TracksDueForCheck: false } && Sid(files[0]) is { } now && now != first, 30);
            check(back && Shown() == files[0], what + "le même fichier, sous un autre numéro", $"{first} → {player.Engine?.Get("sid")} = {Shown() ?? "aucun"}");
            // Hidden by « C », then the Mac sleeps again, the files in the first order: « C » shows the same.
            player.ToggleSubtitlesForCheck(); var hidden = player.Engine?.Get("sid"); var was = Sid(files[0]);
            streams.SubtitleDelay = i => TimeSpan.FromMilliseconds(100 + 500 * i);
            player.SleepForCheck(); player.WakeForCheck();
            back = await Until(() => player is { IsFileLoaded: true, ReopeningForCheck: false, TracksDueForCheck: false } && Sid(files[0]) is { } now && now != was, 30);
            var none = Shown();
            player.ToggleSubtitlesForCheck(); await Task.Delay(300);
            check(back && ConvertedTracks.Off(hidden) && none is null && Shown() == files[0], what + "cachés par C, toujours cachés, puis les mêmes", $"cachés {hidden}, au réveil {none ?? "aucun"}, C : {Shown() ?? "aucun"}");
        }
        finally { mock.StreamOverHttp = false; mock.StreamSubtitles = []; await window.StopPlaybackAsync(); }
    }
}
