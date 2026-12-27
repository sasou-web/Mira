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
        await SubtitlesKeptAsync(window, mock, movie, streams, check);
        await SubtitlesOtherQualityAsync(window, mock, movie, streams, check);
    }

    /// <summary>
    /// A title Jellyfin converts, back on its own file: the subtitle file on screen is the same one, by its path, never
    /// another of its language (seen on Windows, 2026-12-27); a file of this Mac too.
    /// </summary>
    private static async Task SubtitlesOtherQualityAsync(MainWindow window, MockJellyfin mock, MediaItem movie, StreamServer streams, Action<bool, string, string> check)
    {
        const string what = "sous-titres, de la conversion au fichier d’origine : ";
        string[] files = ["/media/Film.fr.srt", "/media/Film.fr.mine.srt", "/media/Film.en.srt"];
        var mine = Path.Combine(Path.GetTempPath(), $"Film-{Guid.NewGuid():N}.fr.srt"); await File.WriteAllTextAsync(mine, "1\n00:00:00,000 --> 00:10:00,000\nMine\n");
        var keep = window.Settings.KeepLoadedSubtitles; window.Settings.KeepLoadedSubtitles = false;
        mock.StreamSubtitles = [(files[0], "fre"), (files[1], "fre"), (files[2], "eng")]; mock.SubtitlesBeside.Clear(); mock.SubtitlesBeside.AddRange(files);
        streams.SubtitleDelay = _ => TimeSpan.FromMilliseconds(100); mock.StreamOverHttp = true;
        try
        {
            foreach (var own in new[] { false, true })
            {
                mock.StreamConverted = true;
                await window.PlayAsync(movie, fromStart: true);
                var player = window.Player;
                string OnScreen() => player?.Engine?.Get("current-tracks/sub/external-filename") ?? "";
                Task<bool> Ready() => Until(() => player is { IsFileLoaded: true, ReopeningForCheck: false, TracksDueForCheck: false }, 30);
                await Ready(); await Task.Delay(500);
                if (own) await player!.LoadSubtitleAsync(mine); else await player!.ChooseConvertedForCheck(1);
                var chosen = await Until(() => own ? OnScreen() == mine : player.ConvertedFileForCheck == files[1] && OnScreen().Contains("/Subtitles/1/", StringComparison.Ordinal), 10);
                mock.StreamConverted = false;
                player.SleepForCheck(); await Task.Delay(200); player.WakeForCheck(); await Task.Delay(300);
                var back = await Ready(); await Task.Delay(500);
                check(chosen && back && (own ? OnScreen() == mine : player.SubtitleFileForCheck == files[1]), what + (own ? "le fichier de ce Mac reste" : "le même fichier, pas l’autre de sa langue"), $"choisi {chosen}, rouvert {back}, à l’écran {OnScreen()}");
                await window.StopPlaybackAsync(); await Task.Delay(300);
            }
        }
        finally { mock.StreamOverHttp = mock.StreamConverted = false; mock.StreamSubtitles = []; mock.SubtitlesBeside.Clear(); window.Settings.KeepLoadedSubtitles = keep; await window.StopPlaybackAsync(); File.Delete(mine); }
    }

    /// <summary>
    /// A subtitle file loaded and kept on Jellyfin as a film plays: Jellyfin lists it first, and every other track changes
    /// number. Each stays itself in the menu, for its timing and for « Sync automatically » (A2-2, A2-3); and the file loaded
    /// stays on screen once the subtitles on their way arrive.
    /// </summary>
    private static async Task SubtitlesKeptAsync(MainWindow window, MockJellyfin mock, MediaItem movie, StreamServer streams, Action<bool, string, string> check)
    {
        const string what = "sous-titre gardé sur Jellyfin pendant la lecture : ";
        string[] files = ["/media/Film.en.srt", "/media/Film.es.srt", "/media/Film.de.srt"];
        var mine = Path.Combine(Path.GetTempPath(), $"Film-{Guid.NewGuid():N}.fr.srt"); await File.WriteAllTextAsync(mine, "1\n00:00:00,000 --> 00:10:00,000\nMine\n");
        var keep = window.Settings.KeepLoadedSubtitles; window.Settings.KeepLoadedSubtitles = true;
        // The Spanish one three seconds early, under the number Jellyfin gave it before.
        mock.Instead = (path, _) => path == "Mira/subtitles/sync/kept" ? MockJellyfin.Answer(new Dictionary<string, object[]> { [movie.Id] = [new { stream = 1, shift = -3.0, ratio = 1.0 }] }) : null;
        mock.StreamOverHttp = true;
        try
        {
            foreach (var converted in new[] { true, false })
            {
                mock.StreamSubtitles = [(files[0], "eng"), (files[1], "spa"), (files[2], "ger")]; mock.SubtitlesBeside.Clear(); mock.SubtitlesBeside.AddRange(files); mock.StreamConverted = converted;
                var asked = false; streams.SubtitleDelay = i => { asked |= i == 0; return TimeSpan.FromMilliseconds(converted && i == 0 ? 2500 : 100); };
                await window.PlayAsync(movie, fromStart: true);
                var player = window.Player; var way = converted ? "conversion, " : "fichier tel quel, ";
                string OnScreen() => player?.Engine?.Get("current-tracks/sub/external-filename") ?? "";
                double Delay() => player?.Engine?.Number("sub-delay") ?? double.NaN;
                await Until(() => player is { IsFileLoaded: true, ReopeningForCheck: false, TracksDueForCheck: false }, 30); await Until(() => converted ? asked : player!.SubtitleRowsForCheck.Count(files.Contains) == 3, 10);
                if (!converted) await Task.Delay(500);
                await player!.LoadSubtitleAsync(mine);
                var listed = await Until(() => player.SubtitleRowsForCheck.Contains(MockJellyfin.KeptSubtitle), 15);
                // The English one, asked 2.5 s before it comes: read once it is there. mpv lists it a moment before it answers
                // (90 ms on a fast PC), and a slow Mac read the rows in that moment, with one more and no file (2026-12-27).
                var arrived = !converted || await Until(() => player.Engine?.Get("track-list")?.Contains("/Subtitles/0/", StringComparison.Ordinal) == true && !player.SubtitleRowsForCheck.Contains(""), 15);
                await Task.Delay(500);
                check(arrived && OnScreen() == mine, what + way + "le fichier chargé reste à l’écran", arrived ? OnScreen() : "l’anglais, demandé avant, n’est jamais arrivé");
                var rows = player.SubtitleRowsForCheck;
                check(listed && rows.Order().SequenceEqual(new[] { MockJellyfin.KeptSubtitle }.Concat(files).Order()), what + way + "une ligne par fichier", string.Join(", ", rows));
                player.ChooseSubtitleRowForCheck(files[1]);
                var spanish = await Until(() => player.ShownRowForCheck == files[1] && OnScreen().Contains("/Subtitles/", StringComparison.Ordinal), 8); var number = player.SyncIndexForCheck;
                check(spanish && number == 2, what + way + "l’espagnol, sous son nouveau numéro", $"{player.ShownRowForCheck ?? "aucun"}, numéro {number}");
                check(await Until(() => Math.Abs(Delay() + 3) < .01, 3), what + way + "l’espagnol garde son calage", $"{Delay():0.0}");
                player.ToggleSubtitlesForCheck(); var hidden = await Until(() => player.ShownRowForCheck is null, 5); player.ToggleSubtitlesForCheck();
                check(await Until(() => player.ShownRowForCheck == files[1], 5) && hidden, what + way + "C rallume l’espagnol", player.ShownRowForCheck ?? "aucun");
                await window.StopPlaybackAsync(); await Task.Delay(300);
                // The same film again: sent again.
                PlayerPage.ForgetSentForCheck();
            }
        }
        finally { mock.Instead = null; mock.StreamOverHttp = mock.StreamConverted = false; mock.StreamSubtitles = []; mock.SubtitlesBeside.Clear(); window.Settings.KeepLoadedSubtitles = keep; await window.StopPlaybackAsync(); File.Delete(mine); }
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
