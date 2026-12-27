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
        await SubtitlesGoneConvertedAsync(window, mock, movie, streams, check);
    }

    /// <summary>
    /// A subtitle file deleted while Jellyfin converts, every file after it one number lower: the one showing keeps the timing
    /// « Sync the season » gave it, and « C » turns on again the one it had turned off (A2-O3, A2-O5).
    /// </summary>
    private static async Task SubtitlesGoneConvertedAsync(MainWindow window, MockJellyfin mock, MediaItem movie, StreamServer streams, Action<bool, string, string> check)
    {
        const string what = "sous-titre supprimé pendant une conversion : ";
        string[] files = ["/media/Film.en.srt", "/media/Film.es.srt", "/media/Film.fr.srt", "/media/Film.de.srt"];
        var english = false; streams.SubtitleDelay = i => { english |= i == 0; return TimeSpan.FromMilliseconds(i == 0 ? 1500 : 300); };
        mock.StreamSubtitles = [(files[0], "eng"), (files[1], "spa"), (files[2], "fre"), (files[3], "ger")]; mock.SubtitlesBeside.AddRange(files);
        mock.StreamOverHttp = mock.StreamConverted = true;
        // The Spanish one three seconds early, the French one a second and a half late.
        mock.Instead = (path, _) => path == "Mira/subtitles/sync/kept"
            ? MockJellyfin.Answer(new Dictionary<string, object[]> { [movie.Id] = [new { stream = 1, shift = -3.0, ratio = 1.0 }, new { stream = 2, shift = 1.5, ratio = 1.0 }] }) : null;
        try
        {
            await window.PlayAsync(movie, fromStart: true);
            var player = window.Player;
            Task<bool> Ready() => Until(() => player is { IsFileLoaded: true, ReopeningForCheck: false, TracksDueForCheck: false }, 30);
            double Delay() => player?.Engine?.Number("sub-delay") ?? double.NaN;
            // The film starts with the English ones, still on their way as the French ones are chosen: both files are there
            // before the window hears of either, the English one last.
            await Ready(); await Until(() => english, 10); await player!.ChooseConvertedForCheck(2); Thread.Sleep(2500);
            var timed = await Until(() => player.ConvertedFileForCheck == files[2] && Math.Abs(Delay() - 1.5) < .01, 8); var before = Delay();
            var read = player.Engine?.Get("current-tracks/sub/external-filename") ?? "";
            check(player.ConvertedFileForCheck == files[2] && read.Contains("/Subtitles/2/", StringComparison.Ordinal), "conversion : deux sous-titres arrivés ensemble, celui choisi s’affiche", $"menu {player.ConvertedFileForCheck ?? "aucun"}, à l’écran {read}");
            await player.DeleteSubtitleForCheck(files[0]); await Ready();
            var kept = await Until(() => player.ConvertedFileForCheck == files[2], 8); await Task.Delay(700);
            check(timed && kept && Math.Abs(Delay() - 1.5) < .01, what + "celui qu’on regarde garde son calage", $"avant {before:0.0}, après {Delay():0.0}, {player.ConvertedFileForCheck ?? "aucun"}");
            player.ToggleSubtitlesForCheck(); await Until(() => player.ConvertedFileForCheck is null, 5); var hidden = player.ConvertedFileForCheck;
            await player.DeleteSubtitleForCheck(files[1]); await Ready(); await Task.Delay(300);
            player.ToggleSubtitlesForCheck(); await Until(() => player.ConvertedFileForCheck is not null, 5);
            check(hidden is null && player.ConvertedFileForCheck == files[2], what + "C rallume les mêmes", $"cachés {hidden ?? "aucun"}, C : {player.ConvertedFileForCheck ?? "aucun"}");
        }
        finally { mock.Instead = null; mock.StreamOverHttp = mock.StreamConverted = false; mock.StreamSubtitles = []; mock.SubtitlesBeside.Clear(); await window.StopPlaybackAsync(); }
    }
}
