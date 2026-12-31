using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mira.Core;
using Mira.Core.Subtitles;
using Mira.Jellyfin;
using static TestSupport;

/// <summary>
/// « Sous-titres automatiques »: subtitle files read and checked (SubtitleText, SubtitleMatch.Check), candidates of a
/// source scored for a video file (SubtitleMatch, cases in tests/fixtures/subtitle-match.json).
/// </summary>
internal static class SubtitleTests
{
    private const string Srt = "1\r\n00:00:01,000 --> 00:00:02,500\r\nÇa va ?\r\n\r\n2\r\n00:00:03,000 --> 00:00:04,000\r\n<i>Oui</i>, très bien.\r\nEt toi ?\r\n\r\n";
    private const string Vtt = "WEBVTT\n\nNOTE made by Mira\n\n00:01.000 --> 00:02.500\nÇa va ?\n\nid-2\n01:00:03.000 --> 01:00:04.000 line:90%\nOui\n";
    private const string Ass = "[Script Info]\nTitle: Essai\n\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: 0,0:00:01.00,0:00:02.50,Default,,0,0,0,,{\\an8}Ça va ?\nDialogue: 0,0:00:03.00,0:00:04.00,Default,,0,0,0,,Oui, très bien.\\NEt toi ?\nComment: 0,0:00:05.00,0:00:06.00,Default,,0,0,0,,jamais\n";

    private static List<SubtitleCue> Cues(int count, double seconds, double every = 4) =>
        Enumerable.Range(0, count).Select(i => new SubtitleCue(TimeSpan.FromSeconds(i * every), TimeSpan.FromSeconds(i * every + 2), "x")).Take(count).ToList();

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Synchroniser : le passage lu d'avance resservi là où il couvre le lecteur, relu ailleurs ou pour un autre fichier", async () =>
        {
            TimeSpan Min(double minutes) => TimeSpan.FromMinutes(minutes);
            var episode = Min(24);
            // The stretch read for a player: 8 minutes, inside the video.
            Assert(SubtitleWindows.Window(Min(0), episode) == (Min(0), Min(8)) && SubtitleWindows.Window(Min(10), episode) == (Min(10) - Min(8) * 0.6, Min(8))
                && SubtitleWindows.Window(Min(23.5), episode) == (Min(16), Min(8)) && SubtitleWindows.Window(Min(2), Min(5)) == (Min(0), Min(5)), "Window");
            // Read at the start (0 to 8 min): serves a press up to 6:30, not at 10:00 (3.5 s on the Dell: read again).
            Assert(SubtitleWindows.Covers(Min(0), Min(8), episode, Min(0)) && SubtitleWindows.Covers(Min(0), Min(8), episode, Min(5.11)) && SubtitleWindows.Covers(Min(0), Min(8), episode, Min(6.5)),
                "From the start: up to 6:30");
            Assert(!SubtitleWindows.Covers(Min(0), Min(8), episode, Min(7)) && !SubtitleWindows.Covers(Min(0), Min(8), episode, Min(10)), "From the start: not near its end");
            // In the middle: a margin on both sides; at the end of the video, up to its last second.
            Assert(SubtitleWindows.Covers(Min(5.2), Min(8), episode, Min(7)) && !SubtitleWindows.Covers(Min(5.2), Min(8), episode, Min(6)) && !SubtitleWindows.Covers(Min(5.2), Min(8), episode, Min(12)),
                "In the middle");
            Assert(SubtitleWindows.Covers(Min(16), Min(8), episode, Min(24)) && !SubtitleWindows.Covers(Min(16), Min(8), episode, Min(17)), "At the end");
            Assert(SubtitleWindows.Covers(Min(0), Min(5), Min(5), Min(4.9)), "A short video: everywhere");
            // The key: another file date (the file replaced) or another reference (the track shown is the one that was read) = another key.
            var item = Guid.NewGuid(); var written = new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc);
            var key = SubtitleWindows.Key(item, "/media/aot.mkv", written, 2);
            Assert(key == SubtitleWindows.Key(item, "/media/aot.mkv", written, 2) && key != SubtitleWindows.Key(item, "/media/aot.mkv", written.AddSeconds(1), 2)
                && key != SubtitleWindows.Key(item, "/media/aot.mkv", written, -1) && key != SubtitleWindows.Key(item, "/media/other.mkv", written, 2), "Key");

            // In the background, ahead of the player: it covers it now and the next minutes, so one read every 4 to 5 minutes.
            Assert(SubtitleWindows.Ahead(Min(0), episode) == (Min(0), Min(8)) && SubtitleWindows.Ahead(Min(10), episode) == (Min(13) - Min(8) * 0.6, Min(8))
                && SubtitleWindows.Ahead(Min(23), episode) == (Min(16), Min(8)), "Ahead");
            foreach (var at in new[] { Min(0), Min(3), Min(10), Min(19), Min(22), Min(23.9) })
            {
                var (from, length) = SubtitleWindows.Ahead(at, episode);
                Assert(SubtitleWindows.Covers(from, length, episode, at) && SubtitleWindows.Covers(from, length, episode, SubtitleWindows.Ahead(at, episode, SubtitleWindows.Lead)),
                    $"Ahead covers the player and the next minute at {at}");
            }
            Assert(SubtitleWindows.Covers(SubtitleWindows.Ahead(Min(10), episode).Start, Min(8), episode, Min(14.5)) && !SubtitleWindows.Covers(SubtitleWindows.Ahead(Min(10), episode).Start, Min(8), episode, Min(15)),
                "Read again past 4:30");
            // A text track: its end after -map (before -i, ffmpeg read the rest of the file: 24 s from 5:12 on the Dell);
            // from inside the video, an end time (-copyts keeps the file's times: -t counted from 0:00).
            Assert(string.Join(" ", SubtitleWindows.TrackArguments("v.mkv", 2, Min(5.2), Min(8))) == "-ss 312 -copyts -i v.mkv -map 0:2 -to 792"
                && string.Join(" ", SubtitleWindows.TrackArguments("v.mkv", 2, TimeSpan.Zero, Min(8))) == "-i v.mkv -map 0:2 -t 480", "Track arguments");

            var kept = new SubtitleWindows(keep: 2);
            var reads = 0;
            Task<SubtitleWindows.Speech?> Read(float[]? frames) { reads++; return Task.FromResult<SubtitleWindows.Speech?>(new(frames, "track")); }
            var first = await kept.Add(key, Min(0), Min(8), episode, () => Read([1f, 0f]));
            Assert(first?.Kind == "track" && reads == 1, "Read once");
            Assert(kept.Find(key, Min(5), episode) is { Start: var start } found && start == TimeSpan.Zero && (await found.Read)?.Frames?.Length == 2, "Kept: served at 5:00");
            Assert(kept.Find(key, Min(10), episode) is null && kept.Find(SubtitleWindows.Key(item, "/media/aot.mkv", written, -1), Min(5), episode) is null && kept.Find(key, Min(5), Min(30)) is null,
                "Not at 10:00, nor for another reference, nor for another length");
            // A read that gave nothing is not kept.
            await kept.Add(key, Min(10) - Min(8) * 0.6, Min(8), episode, () => Read(null));
            Assert(kept.Find(key, Min(10), episode) is null && kept.Count == 1, "Nothing read: forgotten");
            // A read still running is shared: whoever asks meanwhile waits for it.
            var slow = new TaskCompletionSource<SubtitleWindows.Speech?>();
            var running = kept.Add(key, Min(16), Min(8), episode, () => slow.Task);
            var waiting = kept.Find(key, Min(20), episode)?.Read;
            Assert(waiting is { IsCompleted: false }, "Running: found");
            slow.SetResult(new([0.5f], "audio"));
            Assert(waiting is not null && (await waiting)?.Kind == "audio" && (await running)?.Kind == "audio", "Running: shared");
            // A few at most: the least recently used goes.
            kept.Find(key, Min(20), episode);
            await kept.Add(SubtitleWindows.Key(item, "/media/other.mkv", written, 2), Min(0), Min(8), episode, () => Read([1f]));
            Assert(kept.Count == 2 && kept.Find(key, Min(5), episode) is null && kept.Find(key, Min(20), episode) is not null, "Oldest dropped");
            // The last minute: the stretch that reaches the end serves, nothing more is read (it was read again every 5 s).
            Assert(kept.Serves(key, Min(23), episode) && kept.Serves(key, Min(23.5), episode) && kept.Serves(key, Min(24), episode) && !kept.Serves(key, Min(15), episode), "Served up to the end");
            // A background read stops when the button needs another stretch (the semaphore then goes to the button).
            var stop = new CancellationTokenSource();
            var background = kept.Add(key, Min(5.2), Min(8), episode, async () => { await Task.Delay(Timeout.Infinite, stop.Token); return null; }, stop);
            kept.StopBackground();
            Assert(await background is null && kept.Find(key, Min(9), episode) is null, "Background read stopped and forgotten");
        });
        await Test("Synchroniser : l'ffmpeg de Jellyfin trouvé même quand Jellyfin ne connaît que son nom (« ffmpeg », sans --ffmpeg ni EncoderAppPath)", () =>
        {
            var server = Path.Combine(Path.GetTempPath(), "jellyfin-server"); var bin = Path.Combine(Path.GetTempPath(), "bin"); var other = Path.Combine(Path.GetTempPath(), "other");
            var path = string.Join(Path.PathSeparator, other, "\"" + bin + "\"", "");
            string? Find(string? configured, bool windows, params string[] present) => FfmpegPath.Resolve(configured, server, other, path, windows, x => present.Contains(x));
            // The Dell's Jellyfin 12.4 on Windows: « ffmpeg » beside Jellyfin.exe, File.Exists("ffmpeg") false.
            Assert(Find("ffmpeg", true, Path.Combine(server, "ffmpeg.exe")) == Path.Combine(server, "ffmpeg.exe"), "Bare name beside Jellyfin, .exe added");
            Assert(Find("ffmpeg", true, Path.Combine(bin, "ffmpeg.exe")) == Path.Combine(bin, "ffmpeg.exe"), "Bare name in the PATH (quoted folder)");
            Assert(Find("ffmpeg", false, Path.Combine(bin, "ffmpeg")) == Path.Combine(bin, "ffmpeg") && Find("ffmpeg", false, Path.Combine(server, "ffmpeg")) is null, "Linux: the PATH only, no .exe");
            Assert(Find("ffmpeg", true) is null && Find("", true) is null && Find(null, true) is null, "None anywhere: null");
            var full = Path.Combine(bin, "jellyfin-ffmpeg");
            Assert(Find(full, false, full) == full && Find(full, false) is null, "A full path taken as it is");
            Assert(Find(Path.Combine("tools", "ffmpeg"), false, Path.Combine(other, "tools", "ffmpeg")) == Path.Combine(other, "tools", "ffmpeg"), "A relative path from the current folder");
            return Task.CompletedTask;
        });
        await Test("Sous-titres : un fichier dans l'ancien encodage de sa langue lu dans celui-ci (russe, polonais, turc, arabe, japonais, coréen, chinois…)", () =>
        {
            // Each line as Windows wrote it for its language, as old files still come from the sources: read as Windows-1252
            // until now, so kept on Jellyfin unreadable (« Ïðèâåò » for « Привет »).
            foreach (var (language, page, line) in new[]
            {
                ("rus", 1251, "Привет, как дела? Всё хорошо."), ("ukr", 1251, "Що ти робиш? Їжу."), ("pol", 1250, "Zażółć gęślą jaźń."),
                ("cze", 1250, "Příliš žluťoučký kůň."), ("tur", 1254, "Şimdi gidiyorum, görüşürüz."), ("gre", 1253, "Καλημέρα, τι κάνεις;"),
                ("heb", 1255, "שלום, מה שלומך?"), ("ara", 1256, "مرحبا، كيف حالك؟"), ("jpn", 932, "こんにちは、元気ですか？"),
                ("kor", 949, "안녕하세요, 잘 지내세요?"), ("tha", 874, "สวัสดีครับ"), ("est", 1257, "Tere, kuidas läheb? Šokolaad."),
                // Chinese: Simplified in GBK, Traditional in Big5, told apart by the words of the dialogue.
                ("chi", 936, "你好，我是你的朋友。这是什么？"), ("chi", 950, "你好，我是你的朋友。這是什麼？"), ("zh-TW", 950, "你們好嗎？我沒有說過。"),
            })
            {
                var read = SubtitleText.Decode(CodePagesEncodingProvider.Instance.GetEncoding(page)!.GetBytes(line), language);
                Assert(read == line, $"{language} ({page}): {read}");
            }
            // French and the languages of Western Europe: Windows-1252, as before; UTF-8 and a mark say what they are.
            byte[] french = [0xC7, 0x61, 0x20, 0x9C, 0x92, 0x85];
            Assert(SubtitleText.Decode(french, "fre") == "Ça œ’…" && SubtitleText.Decode(french, "spa") == "Ça œ’…" && SubtitleText.Decode(french, "und") == "Ça œ’…", "Windows-1252");
            Assert(SubtitleText.Decode(Encoding.UTF8.GetBytes("Привет"), "rus") == "Привет" && SubtitleText.Decode(Encoding.UTF8.GetBytes("Ça va ?"), "rus") == "Ça va ?", "UTF-8 whatever the language");
            Assert(SubtitleText.Decode([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("你好")], "jpn") == "你好", "UTF-16 with a mark");
            // A whole file: its lines read, then written back as SRT (UTF-8).
            var russian = SubtitleText.Parse(SubtitleText.Decode(CodePagesEncodingProvider.Instance.GetEncoding(1251)!.GetBytes("1\r\n00:00:02,000 --> 00:00:07,000\r\nПривет, как дела?\r\n"), "rus"));
            Assert(russian.Count == 1 && russian[0].Text == "Привет, как дела?" && SubtitleText.ToSrt(russian).Contains("Привет, как дела?", StringComparison.Ordinal), "Russian file: " + string.Join(" | ", russian));
            return Task.CompletedTask;
        });
        await Test("Sous-titres : un fichier lu quel que soit son encodage, son format reconnu, ses lignes, et réécrit en SRT", () =>
        {
            Assert(SubtitleText.Decode(Encoding.UTF8.GetBytes("Ça va ?")) == "Ça va ?", "UTF-8");
            Assert(SubtitleText.Decode([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("Ça")]) == "Ça", "UTF-8 with a mark");
            Assert(SubtitleText.Decode([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("Ça")]) == "Ça", "UTF-16");
            // Windows-1252: « Ç » at 0xC7 as Latin-1, « œ », « ’ » and « … » where Latin-1 has control characters.
            Assert(SubtitleText.Decode([0xC7, 0x61, 0x20, 0x9C, 0x92, 0x85]) == "Ça œ’…", "Windows-1252: " + SubtitleText.Decode([0xC7, 0x61, 0x20, 0x9C, 0x92, 0x85]));
            Assert(SubtitleText.FormatOf(Srt) == "srt" && SubtitleText.FormatOf(Vtt) == "vtt" && SubtitleText.FormatOf(Ass) == "ass" && SubtitleText.FormatOf("Bonjour") is null, "Formats");
            foreach (var (name, text) in new[] { ("SRT", Srt), ("VTT", Vtt), ("ASS", Ass) })
            {
                var cues = SubtitleText.Parse(text);
                Assert(cues.Count == 2 && cues[0] == new SubtitleCue(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2.5), "Ça va ?"), name + ": " + string.Join(" | ", cues));
                // An SRT line keeps what an SRT shows (« <i> »); an ASS line has its override tags removed.
                Assert(cues[1].Text.StartsWith(name == "SRT" ? "<i>Oui</i>," : "Oui", StringComparison.Ordinal) && !cues[1].Text.Contains('{'), name + " text: " + cues[1].Text);
            }
            Assert(SubtitleText.Parse(Vtt)[1].Start == new TimeSpan(1, 0, 3), "VTT hours");
            Assert(SubtitleText.Parse(Ass)[1].Text == "Oui, très bien.\nEt toi ?", "ASS line break: " + SubtitleText.Parse(Ass)[1].Text);
            var written = SubtitleText.ToSrt(SubtitleText.Parse(Srt));
            Assert(written == Srt, "Written back:\n" + written);
            Assert(SubtitleText.Parse(written).SequenceEqual(SubtitleText.Parse(Srt)), "Round trip");
            Assert(SubtitleText.Parse("").Count == 0 && SubtitleText.Parse("1\n00:00:01,000 --> garbage\n").Count == 0, "Nothing read from nothing");
            return Task.CompletedTask;
        });
        await Test("Sous-titres : un fichier gardé ou recalé garde l'italique, le gras, la couleur et la place de l'original", () =>
        {
            // What an SRT says beyond its words, as ffmpeg (Jellyfin, mpv) shows it: italics for a voice off screen, a song or
            // a thought, a line placed at the top, a colour for a speaker. Taken out of every file « Sous-titres automatiques »
            // kept, and of every file it realigned: the words alone came back.
            const string srt = "1\r\n00:00:01,000 --> 00:00:03,000\r\n<i>Previously on…</i>\r\n\r\n"
                + "2\r\n00:00:05,000 --> 00:00:07,000\r\n{\\an8}<b>PARIS, 1942</b>\r\n\r\n"
                + "3\r\n00:00:09,000 --> 00:00:11,000\r\n<font color=\"#ffff00\">Who's there?</font>\r\n\r\n"
                + "4\r\n00:00:13,000 --> 00:00:15,000\r\n<u>Never</u> again.\r\n\r\n"
                + "5\r\n00:00:17,000 --> 00:00:19,000\r\n- <i>Hello?</i>\r\n- I'm here.\r\n\r\n";
            string[] said = ["<i>Previously on…</i>", "{\\an8}<b>PARIS, 1942</b>", "<font color=\"#ffff00\">Who's there?</font>", "<u>Never</u> again.", "- <i>Hello?</i>\n- I'm here."];
            Assert(SubtitleText.Parse(srt).Select(x => x.Text).SequenceEqual(said), "Read: " + string.Join(" | ", SubtitleText.Parse(srt)));
            Assert(SubtitleText.ToSrt(SubtitleText.Parse(srt)) == srt, "Kept: " + SubtitleText.ToSrt(SubtitleText.Parse(srt)));
            var sync = new SubtitleSync(TimeSpan.FromSeconds(1.5), 1, 1, 0, 10, true);
            var moved = SubtitleText.Moved(srt, SubtitleAlign.Apply(SubtitleText.Parse(srt), sync), sync);
            Assert(moved.Format == "srt" && SubtitleText.Parse(moved.Text).Select(x => x.Text).SequenceEqual(said) && SubtitleText.Parse(moved.Text)[0].Start == TimeSpan.FromSeconds(2.5), "Realigned: " + moved.Text);
            // A WebVTT file realigned becomes an SRT: its italics, bold and underline kept; its voices, classes, languages and
            // karaoke times are no SRT tags (an SRT would show « <c.yellow> » or « <00:00:09.500> » as words); its entities read
            // (an SRT would show « &amp; »).
            const string vtt = "WEBVTT\n\n00:00:01.000 --> 00:00:03.000\n<v Bob><i>Previously</i> on…</v>\n\n00:00:05.000 --> 00:00:07.000\n<c.yellow>Tom &amp; Jerry</c> <b.loud>run</b>\n\n"
                + "00:00:09.000 --> 00:00:11.000\nOne <00:00:09.500>two <u>three</u>\n\n00:00:13.000 --> 00:00:15.000\n&lt;3 you\n\n00:00:17.000 --> 00:00:19.000\n<lang fr>Bonjour</lang>\n";
            string[] vttSaid = ["<i>Previously</i> on…", "Tom & Jerry <b>run</b>", "One two <u>three</u>", "<3 you", "Bonjour"];
            Assert(SubtitleText.Parse(vtt).Select(x => x.Text).SequenceEqual(vttSaid), "WebVTT: " + string.Join(" | ", SubtitleText.Parse(vtt)));
            var written = SubtitleText.Moved(vtt, SubtitleAlign.Apply(SubtitleText.Parse(vtt), sync), sync);
            Assert(written.Format == "srt" && SubtitleText.Parse(written.Text).Select(x => x.Text).SequenceEqual(vttSaid), "WebVTT realigned: " + written.Text);
            return Task.CompletedTask;
        });
        await Test("Sous-titres : un SRT lu comme ffmpeg le lit, lignes d'espaces et numéros collés compris", () =>
        {
            // Lines of spaces between cues (a space, a tab), as some editors write them: three cues, not one.
            var spaced = SubtitleText.Parse("1\r\n00:00:01,000 --> 00:00:02,000\r\nHello\r\n \r\n2\r\n00:00:03,000 --> 00:00:04,000\r\nWorld\r\n\t\r\n3\r\n00:00:05,000 --> 00:00:06,000\r\nAgain\r\n");
            Assert(spaced.Select(x => x.Text).SequenceEqual(["Hello", "World", "Again"]) && spaced[2].Start == TimeSpan.FromSeconds(5), "Lines of spaces: " + string.Join(" | ", spaced));
            // No empty line before the next cue, a cue without its number, an empty line inside a cue: as ffmpeg reads them.
            var packed = SubtitleText.Parse("1\n00:00:01,000 --> 00:00:02,000\nHello\n\nStill hello\n\n2\n00:00:03,000 --> 00:00:04,000\nWorld\n42\n00:00:05,000 --> 00:00:06,000\nNo number before\n00:00:07,000 --> 00:00:08,000\nLast\n");
            Assert(packed.Select(x => x.Text).SequenceEqual(["Hello\nStill hello", "World", "No number before", "Last"]), "Packed: " + string.Join(" | ", packed));
            Assert(packed.Select(x => x.Start.TotalSeconds).SequenceEqual([1.0, 3, 5, 7]), "Packed times: " + string.Join(" | ", packed));
            // Written back: each cue on its own, no number nor times left in a text.
            Assert(SubtitleText.Parse(SubtitleText.ToSrt(packed)).SequenceEqual(packed), "Round trip: " + SubtitleText.ToSrt(packed));
            // A whole episode's file written so: set aside as unreadable (one cue) by « Sous-titres automatiques », now taken.
            static string Stamp(int seconds) => TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss\,fff", CultureInfo.InvariantCulture);
            var episode = string.Concat(Enumerable.Range(0, 300).Select(i => $"{i + 1}\r\n{Stamp(i * 4)} --> {Stamp(i * 4 + 2)}\r\nLine {i}\r\n \r\n"));
            Assert(SubtitleMatch.Check(SubtitleText.Parse(episode), TimeSpan.FromMinutes(20)) is { Verdict: SubtitleCheckVerdict.Ok, Cues: 300 }, "An episode's file: " + SubtitleMatch.Check(SubtitleText.Parse(episode), TimeSpan.FromMinutes(20)));
            return Task.CompletedTask;
        });
        await Test("Sous-titres : un fichier téléchargé vérifié contre la durée de la vidéo", () =>
        {
            var episode = TimeSpan.FromMinutes(24);
            Assert(SubtitleMatch.Check(Cues(300, 0), episode) is { Verdict: SubtitleCheckVerdict.Ok, Cues: 300 }, "An episode's subtitles");
            Assert(SubtitleMatch.Check(Cues(3, 0), episode).Verdict == SubtitleCheckVerdict.Unreadable, "Three cues");
            Assert(SubtitleMatch.Check(Cues(300, 0, every: 2), episode).Verdict == SubtitleCheckVerdict.TooShort, "Ends at 10 minutes of 24");
            Assert(SubtitleMatch.Check(Cues(400, 0), episode).Verdict == SubtitleCheckVerdict.TooLong, "Ends at 26:40 of 24:00");
            Assert(SubtitleMatch.Check(Cues(370, 0), episode).Verdict == SubtitleCheckVerdict.Ok, "Ends 40 s past the end: within the minute");
            Assert(SubtitleMatch.Check(Cues(8, 0, every: 180), episode).Verdict == SubtitleCheckVerdict.TooFew, "Eight cues in 24 minutes");
            var film = TimeSpan.FromMinutes(150);
            Assert(SubtitleMatch.Check(Cues(1200, 0, every: 7.6), film).Verdict == SubtitleCheckVerdict.Ok, "A film: ends 2 min past, within 2 %");
            Assert(SubtitleMatch.Check(Cues(5, 0), null).Verdict == SubtitleCheckVerdict.Ok, "Without the duration: readable is enough");
            Assert(SubtitleMatch.Text(SubtitleMatch.Check(Cues(8, 0, every: 180), episode)) == "trop peu de lignes (8)", "Text");
            return Task.CompletedTask;
        });
        await Test("Sous-titres : la note d'un sous-titre proposé pour un fichier vidéo (tests/fixtures/subtitle-match.json)", () =>
        {
            var repository = TestSupport.Repository() ?? throw new Exception("Repository not found");
            var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "subtitle-match.json")))!.AsObject();
            foreach (var x in fixture["editions"]!.AsArray())
                Assert(SubtitleMatch.EditionsOf((string)x!["name"]!).Order().SequenceEqual(x["editions"]!.AsArray().Select(e => (string)e!).Order()), "Editions of " + x["name"] + ": " + string.Join(",", SubtitleMatch.EditionsOf((string)x["name"]!)));
            VideoFacts Video(string key)
            {
                var v = fixture["video"]![key]!;
                return new VideoFacts((string)v["file"]!, v["duration"] is { } d ? TimeSpan.FromSeconds((double)d) : null, (double?)v["fps"], (int?)v["width"], (int?)v["season"], (int?)v["episode"], (int?)v["year"]);
            }
            SubtitleCandidate Candidate(JsonNode c) => new((string)c["source"]!, (string)c["id"]!, "fre", (string)c["release"]!, (double?)c["fps"], c["hashMatch"] is { } h && (bool)h,
                c["hearingImpaired"] is { } hi && (bool)hi, c["forced"] is { } f && (bool)f, c["machineTranslated"] is { } m && (bool)m, c["trusted"] is { } t && (bool)t,
                c["downloads"] is { } n ? (int)n : 0, (double?)c["rating"], "srt", c["files"]?.AsArray().Select(x => (string)x!).ToList());
            MatchPreferences Preferences(JsonNode? p) => p is null ? new() : new(p["hearing"] is { } h ? Enum.Parse<HearingPreference>((string)h!) : HearingPreference.Any,
                p["allowMachineTranslated"] is { } m && (bool)m, p["forced"] is { } f && (bool)f);
            var all = new Dictionary<string, SubtitleCandidate>();
            foreach (var x in fixture["scores"]!.AsArray())
            {
                var candidate = Candidate(x!["candidate"]!); all[candidate.Id] = candidate;
                var score = SubtitleMatch.Score(Video((string)x["video"]!), candidate, Preferences(x["preferences"]));
                var reasons = string.Join(",", score.Reasons.Select(r => r.Code));
                Assert(score.Score == (int)x["score"]! && score.Verdict == Enum.Parse<MatchVerdict>((string)x["verdict"]!), $"{x["name"]}: {score.Score} {score.Verdict} ({reasons})");
                Assert(reasons == string.Join(",", x["reasons"]!.AsArray().Select(r => (string)r!)), $"{x["name"]}: reasons {reasons}");
                var text = string.Join(" · ", score.Reasons.Select(r => SubtitleMatch.Text(r)));
                Assert(text == (string)x["text"]!, $"{x["name"]}: {text}");
            }
            var rank = fixture["rank"]!;
            var ranked = SubtitleMatch.Rank(Video((string)rank["video"]!), rank["candidates"]!.AsArray().Select(id => all[(string)id!]));
            Assert(ranked.Select(x => x.Candidate.Id).SequenceEqual(rank["order"]!.AsArray().Select(x => (string)x!)), "Order: " + string.Join(",", ranked.Select(x => x.Candidate.Id)));
            Assert(SubtitleMatch.Automatic(ranked, true).Select(x => x.Candidate.Id).SequenceEqual(rank["automaticWithSync"]!.AsArray().Select(x => (string)x!)), "Automatic with sync");
            Assert(SubtitleMatch.Automatic(ranked, false).Select(x => x.Candidate.Id).SequenceEqual(rank["automaticWithoutSync"]!.AsArray().Select(x => (string)x!)), "Automatic without sync");
            // English for the same reasons.
            Mira.Core.Lang.Use(Mira.Core.Lang.English);
            var english = SubtitleMatch.Score(Video("dune"), all["4"]);
            Assert(string.Join(" · ", english.Reasons.Select(r => SubtitleMatch.Text(r))) == "other release (GRP) · other source (BluRay) · different frame rate (25 / 23.976 fps)", "English: " + string.Join(" · ", english.Reasons.Select(r => SubtitleMatch.Text(r))));
            return Task.CompletedTask;
        });
        await Test("Sous-titres : recalage sur une piste et sur l'audio, décalage et vitesse retrouvés, autre épisode refusé", () =>
        {
            // FFT: a known spectrum.
            var data = new System.Numerics.Complex[8];
            data[1] = 1;
            SubtitleAlign.Fft(data, false);
            Assert(data.All(x => Math.Abs(x.Magnitude - 1) < 1e-9), "FFT of an impulse");
            SubtitleAlign.Fft(data, true);
            Assert(Math.Abs(data[1].Real - 1) < 1e-9 && data.Where((_, i) => i != 1).All(x => x.Magnitude < 1e-9), "Inverse FFT");
            Assert(SpeechDetector.RollingMinimum([5, 3, 4, 9, 8, 7, 1, 6], 1).SequenceEqual([3f, 3, 3, 4, 7, 1, 1, 1]), "Rolling minimum");

            // A film of 20 minutes: when people speak, and the subtitles made for it as shown on screen (a little before
            // the voice, a while after it).
            var length = TimeSpan.FromMinutes(20);
            List<SubtitleCue> Pattern(int seed)
            {
                var random = new Random(seed);
                var list = new List<SubtitleCue>();
                var at = 5000.0;
                while (at < length.TotalMilliseconds - 10000)
                {
                    var spoken = 800 + random.NextDouble() * 3000;
                    list.Add(new SubtitleCue(TimeSpan.FromMilliseconds(at), TimeSpan.FromMilliseconds(at + spoken), "-"));
                    at += spoken + 300 + random.NextDouble() * (random.NextDouble() < 0.1 ? 30000 : 4000);
                }
                return list;
            }
            var speech = Pattern(1);
            var shownRandom = new Random(2);
            var shown = speech.Select(c => c with { Start = c.Start - TimeSpan.FromMilliseconds(shownRandom.Next(0, 200)), End = c.End + TimeSpan.FromMilliseconds(shownRandom.Next(300, 1200)) }).ToList();
            // The file as fetched: made for another release, its times = (true - shift) / speed.
            List<SubtitleCue> Fetched(double speed, double shift) =>
                shown.Select(c => c with { Start = TimeSpan.FromMilliseconds((c.Start.TotalMilliseconds - shift) / speed), End = TimeSpan.FromMilliseconds((c.End.TotalMilliseconds - shift) / speed) }).ToList();
            double Error(List<SubtitleCue> aligned) => aligned.Zip(shown, (a, b) => Math.Abs((a.Start - b.Start).TotalMilliseconds)).Max();

            // On another subtitle track of the file: its own line breaks, a few lines missing.
            var trackRandom = new Random(3);
            var track = SubtitleAlign.Lines(shown.Where(_ => trackRandom.NextDouble() > 0.1)
                .Select(c => c with { Start = c.Start + TimeSpan.FromMilliseconds(trackRandom.Next(-100, 100)), End = c.End + TimeSpan.FromMilliseconds(trackRandom.Next(-300, 300)) }).ToList(), SubtitleAlign.Frames(length));
            foreach (var (speed, shift) in new[] { (1.0, 0.0), (1.0, 2340.0), (1.0, -7420.0), (25 / 23.976, 1200.0), (23.976 / 25, -300.0) })
            {
                var fetched = Fetched(speed, shift);
                var sync = SubtitleAlign.Align(track, fetched)!;
                var aligned = SubtitleAlign.Apply(fetched, sync);
                Assert(sync.Confident && Math.Abs(sync.Ratio - speed) < 0.0005 && Error(aligned) < 250 && sync.Fit > sync.FitBefore - 0.01,
                    $"Track, {speed:F4} {shift}: {sync.Ratio:F5} {sync.Shift.TotalMilliseconds:F0} ms, error {Error(aligned):F0} ms, z {sync.Confidence:F1}");
                Assert(sync.Changes == (speed != 1 || shift != 0), $"Changes {shift}: {sync.Ratio:F7} {sync.Shift.TotalMilliseconds}");
            }

            // On the audio: speech over music that swells and fades, room noise, a loud scene; at 8 kHz, as ffmpeg gives it.
            var detector = new SpeechDetector();
            var noise = new Random(4);
            double Gauss() => Math.Sqrt(-2 * Math.Log(1 - noise.NextDouble())) * Math.Cos(2 * Math.PI * noise.NextDouble());
            var samples = new short[SpeechDetector.Rate];
            var line = 0;
            for (var second = 0; second < (int)length.TotalSeconds; second++)
            {
                for (var i = 0; i < samples.Length; i++)
                {
                    var ms = second * 1000.0 + i * 1000.0 / SpeechDetector.Rate;
                    while (line < speech.Count && speech[line].End.TotalMilliseconds < ms) line++;
                    var speaking = line < speech.Count && speech[line].Start.TotalMilliseconds <= ms;
                    var music = 1500 * Math.Sin(2 * Math.PI * 220 * ms / 1000) * (0.5 + 0.5 * Math.Sin(2 * Math.PI * ms / 60000));
                    var voice = speaking ? 5000 * Gauss() * Math.Max(0, Math.Sin(2 * Math.PI * 4 * ms / 1000)) : 0;
                    var loud = second is > 600 and < 615 ? 6000 * Gauss() : 0;
                    samples[i] = (short)Math.Clamp(music + 300 * Gauss() + voice + loud, short.MinValue, short.MaxValue);
                }
                detector.Add(MemoryMarshalBytes(samples));
            }
            var audio = detector.Speech();
            Assert(audio.Length == SubtitleAlign.Frames(length) && SubtitleAlign.Fit(audio, SubtitleAlign.Lines(speech, audio.Length)) > 0.7, "Speech found: " + SubtitleAlign.Fit(audio, SubtitleAlign.Lines(speech, audio.Length)));
            foreach (var (speed, shift) in new[] { (1.0, 1730.0), (1.0, -45000.0), (25 / 23.976, 800.0) })
            {
                var fetched = Fetched(speed, shift);
                var sync = SubtitleAlign.Align(audio, fetched)!;
                var aligned = SubtitleAlign.Apply(fetched, sync);
                Assert(sync.Confident && Math.Abs(sync.Ratio - speed) < 0.0005 && Error(aligned) < 500,
                    $"Audio, {speed:F4} {shift}: {sync.Ratio:F5} {sync.Shift.TotalMilliseconds:F0} ms, error {Error(aligned):F0} ms, z {sync.Confidence:F1}");
            }

            // Asked from the player: a stretch of 8 minutes from 6 min 40 s, the whole file's shift and speed found from it.
            var start = TimeSpan.FromSeconds(400);
            var stretch = audio.Skip(SubtitleAlign.Frames(start)).Take(SubtitleAlign.Frames(TimeSpan.FromMinutes(8))).ToArray();
            foreach (var (speed, shift) in new[] { (1.0, 1400.0), (1.0, -62000.0), (25 / 23.976, -900.0), (23.976 / 25, 2500.0) })
            {
                var fetched = Fetched(speed, shift);
                var sync = SubtitleAlign.Align(stretch, fetched, start)!;
                var aligned = SubtitleAlign.Apply(fetched, sync);
                Assert(sync.Confident && Math.Abs(sync.Ratio - speed) < 0.0005 && Error(aligned) < 500,
                    $"Stretch, {speed:F4} {shift}: {sync.Ratio:F5} {sync.Shift.TotalMilliseconds:F0} ms, error {Error(aligned):F0} ms, z {sync.Confidence:F1}");
            }
            Assert(SubtitleAlign.Align(stretch, Pattern(99), start) is { Confident: false }, "Another episode, on a stretch");

            // The lines of another episode fit nowhere: not confident, on the track as on the audio.
            var other = Pattern(99);
            Assert(SubtitleAlign.Align(track, other) is { Confident: false } && SubtitleAlign.Align(audio, other) is { Confident: false }, "Another episode");
            Assert(SubtitleAlign.Align(new float[100], shown) is null && SubtitleAlign.Align(track, []) is null, "Nothing to align");

            // Applied: times stretched then moved; a line pushed before the start is cut there, one entirely before it dropped.
            var moved = SubtitleAlign.Apply([new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "a"), new(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(12), "b")],
                new SubtitleSync(TimeSpan.FromSeconds(-1.5), 2, 1, 0, 10, true));
            Assert(moved is [{ Text: "a", Start.TotalMilliseconds: 500, End.TotalMilliseconds: 2500 }, { Start.TotalMilliseconds: 18500, End.TotalMilliseconds: 22500 }], "Apply");
            moved = SubtitleAlign.Apply([new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "a"), new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4), "b")],
                new SubtitleSync(TimeSpan.FromSeconds(-2.5), 1, 1, 0, 10, true));
            Assert(moved is [{ Text: "b", Start.TotalMilliseconds: 500 }], "Before the start: " + string.Join(", ", moved));
            return Task.CompletedTask;
        });
        await Test("Synchroniser : une piste de référence bavarde (deux tiers du temps et plus) acceptée, les incrustations d'un anime laissées de côté", () =>
        {
            // An anime episode of 8 minutes where someone speaks most of the time (Haikyu!! on the Dell, 2026-12-07: the
            // right shift found at confidence 8, refused because the lift cannot reach 1.5 on such a reference).
            var length = TimeSpan.FromMinutes(8);
            List<SubtitleCue> Talk(int seed)
            {
                var random = new Random(seed);
                var list = new List<SubtitleCue>();
                var at = 2000.0;
                while (at < length.TotalMilliseconds - 3000)
                {
                    var spoken = 1200 + random.NextDouble() * 2800;
                    list.Add(new SubtitleCue(TimeSpan.FromMilliseconds(at), TimeSpan.FromMilliseconds(at + spoken), "Line " + list.Count));
                    at += spoken + 80 + random.NextDouble() * (random.NextDouble() < 0.05 ? 6000 : 900);
                }
                return list;
            }
            var english = Talk(11);
            var reference = SubtitleAlign.Lines(english, SubtitleAlign.Frames(length));
            var chance = reference.Average();
            var timer = new Random(12);
            // The French file: the same lines timed by another hand, some split in two.
            var french = english.SelectMany(c =>
            {
                var moved = c with { Start = c.Start + TimeSpan.FromMilliseconds(timer.Next(-120, 120)), End = c.End + TimeSpan.FromMilliseconds(timer.Next(-200, 300)) };
                if (timer.NextDouble() > 0.2) return new[] { moved };
                var middle = moved.Start + (moved.End - moved.Start) / 2;
                return new[] { moved with { End = middle }, moved with { Start = middle + TimeSpan.FromMilliseconds(40) } };
            }).ToList();
            foreach (var shift in new[] { 0.0, 3000.0, -2500.0 })
            {
                var sent = french.Select(c => c with { Start = c.Start + TimeSpan.FromMilliseconds(shift), End = c.End + TimeSpan.FromMilliseconds(shift) }).ToList();
                var sync = SubtitleAlign.Align(reference, SubtitleAlign.Dialogue(sent), audio: false)!;
                Assert(chance > 0.67 && sync.Confident && Math.Abs(sync.Shift.TotalMilliseconds + shift) <= 200 && sync.Ratio == 1,
                    $"Moved {shift}: chance {chance:F2}, fit {sync.Fit:F2}, z {sync.Confidence:F1}, shift {sync.Shift.TotalMilliseconds} ms, ratio {sync.Ratio}");
            }
            var other = SubtitleAlign.Align(reference, Talk(99), audio: false)!;
            Assert(!other.Confident, $"Another episode: fit {other.Fit:F2}, z {other.Confidence:F1}");

            // The typesetting of a fansub: a sign drawn as a line per frame, a vector drawing, a karaoke syllable, the same
            // line on two layers, a line cut in pieces: what is left is dialogue, one line each.
            var cues = new List<SubtitleCue>();
            for (var f = 0; f < 120; f++) cues.Add(new(TimeSpan.FromMilliseconds(10000 + f * 41.7), TimeSpan.FromMilliseconds(10000 + (f + 1) * 41.7), "Karasuno High"));
            cues.Add(new(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(25), "m 0 0 l 100 0 100 50 0 50"));
            cues.Add(new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30.1), "ka"));
            cues.Add(new(TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(42), "Hitoka, tu as fini ?"));
            cues.Add(new(TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(42), "Hitoka, tu as fini ?"));
            cues.Add(new(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(51), "On y va."));
            cues.Add(new(TimeSpan.FromSeconds(51.05), TimeSpan.FromSeconds(52.5), "On y va."));
            cues.Add(new(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(61), "♪"));
            var dialogue = SubtitleAlign.Dialogue(cues);
            Assert(dialogue is [{ Text: "Karasuno High" }, { Text: "Hitoka, tu as fini ?" }, { Text: "On y va.", End.TotalMilliseconds: 52500 }],
                "Dialogue: " + string.Join(" | ", dialogue.Select(c => $"{c.Text} {c.Start.TotalSeconds}-{c.End.TotalSeconds}")));
            // A track of signs and songs only is no reference (Samurai Champloo on the Dell: 14 % of the time).
            Assert(SubtitleAlign.SignsOnly("Signs & Songs") && SubtitleAlign.SignsOnly("Forced") && SubtitleAlign.SignsOnly("S&S [Commie]")
                && !SubtitleAlign.SignsOnly("Full Subs with Signs & Songs") && !SubtitleAlign.SignsOnly("[Reza] Official Subs w/ GJM TS - Honorifics") && !SubtitleAlign.SignsOnly(null) && !SubtitleAlign.SignsOnly("Dubtitle"), "Signs only");
            // The same named in French (2026-12-25): « Panneaux », « Forcés », « Chansons »; « Complet (panneaux inclus) » is a full one.
            Assert(new[] { "Panneaux", "Panneaux et chansons", "Forcés", "Français (forcé)", "FR Forces", "Chansons" }.FirstOrDefault(t => !SubtitleAlign.SignsOnly(t)) is null
                && new[] { "Complet", "Complets + panneaux", "Dialogues et chansons", "Intégrale avec chansons", "Air Force One" }.FirstOrDefault(SubtitleAlign.SignsOnly) is null, "Signs only, in French");
            // In capitals, on a computer in Turkish, whose small I has no dot: the same words.
            var before = System.Globalization.CultureInfo.CurrentCulture;
            try { System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("tr-TR"); Assert(SubtitleAlign.SignsOnly("SIGNS") && !SubtitleAlign.SignsOnly("INTÉGRALE AVEC CHANSONS"), "Signs only, on a computer in Turkish"); }
            finally { System.Globalization.CultureInfo.CurrentCulture = before; }
            return Task.CompletedTask;
        });
        await Test("Synchroniser : la piste de la vidéo, trouvée où elle est sur un son plein de musique, acceptée ; celle d'un autre épisode jamais", () =>
        {
            // Haikyu!! S2E6 on the Dell (2026-12-10): the English track inside the file against the sound (the file's other
            // track is « Signs/Songs »), music and shouting heard as speech 70 % of the time: +0.1 s, the right answer, at a
            // confidence of 4.3 with one half agreeing, refused. A track of the video is timed for it: near zero, that is enough.
            var length = TimeSpan.FromMinutes(8);
            List<SubtitleCue> Talk(int seed)
            {
                var random = new Random(seed);
                var list = new List<SubtitleCue>();
                var at = 3000.0;
                while (at < length.TotalMilliseconds - 3000)
                {
                    var spoken = 900 + random.NextDouble() * 2500;
                    list.Add(new SubtitleCue(TimeSpan.FromMilliseconds(at), TimeSpan.FromMilliseconds(at + spoken), "Line " + list.Count));
                    at += spoken + 300 + random.NextDouble() * (random.NextDouble() < 0.1 ? 9000 : 2500);
                }
                return list;
            }
            var lines = Talk(21);
            // The sound: a third of the words missed, music and effects heard as speech in long stretches.
            var noise = new Random(22);
            var reference = SubtitleAlign.Lines(lines.Where(_ => noise.NextDouble() > 0.5).ToList(), SubtitleAlign.Frames(length));
            for (var block = 0; block < reference.Length; block += 50)
                if (noise.NextDouble() < 0.75) for (var i = block; i < Math.Min(reference.Length, block + 50); i++) reference[i] = 1;
            var sync = SubtitleAlign.Align(reference, lines)!;
            var own = SubtitleAlign.Align(reference, lines, own: true)!;
            Assert(!sync.Confident && own.Confident && Math.Abs(own.Shift.TotalMilliseconds) <= 500 && own.Ratio == 1,
                $"Own track: chance {own.Chance:F2}, z {own.Confidence:F1}, halves {own.Halves}, shift {own.Shift.TotalMilliseconds} ms, refused without: {!sync.Confident}");
            // Another episode's lines, even said to be the video's own, never: no peak near zero stands out.
            for (var seed = 100; seed < 120; seed++)
            {
                var other = SubtitleAlign.Align(reference, Talk(seed), own: true)!;
                Assert(!other.Confident || Math.Abs(other.Shift.TotalMilliseconds) > 500, $"Another episode {seed}: z {other.Confidence:F1}, halves {other.Halves}, shift {other.Shift.TotalMilliseconds} ms");
            }
            return Task.CompletedTask;
        });
        await Test("Sous-titres : « Sync automatically » envoie les lignes à l’extension, applique sa réponse, se tait sans elle", async () =>
        {
            var asked = new List<(string Path, string Body)>();
            var answer = new { confident = true, changes = true, shift = 1.4, ratio = 1.0, kind = "audio", confidence = 8.2 };
            var missing = false;
            using var client = new JellyfinClient(new("http://nas:8096/jellyfin/", "user-1", "Alice", "jeton", "device"), new Handler(async request =>
            {
                asked.Add((request.RequestUri!.PathAndQuery, request.Content is null ? "" : await request.Content.ReadAsStringAsync()));
                if (request.Method == HttpMethod.Get) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Srt, Encoding.UTF8, "text/plain") };
                return missing ? new HttpResponseMessage(HttpStatusCode.NotFound) : JsonResponse(answer);
            }));
            // A track of the video: Jellyfin's SRT of it, then the lines and that track (left out of the reference).
            var found = await client.SyncSubtitlesAsync("item-1", "source-1", TimeSpan.FromSeconds(754.25), new SubtitleSyncSource(null, null, 3), "fre");
            // The extension takes 40 s on the Dell (8 minutes read by ffmpeg): never the client's usual 12 s, as long as the iPhone.
            Assert(JellyfinClient.SyncLimit >= TimeSpan.FromMinutes(2), "Sync waits as long as the iPhone");
            var sent = JsonNode.Parse(asked[1].Body)!;
            Assert(asked[0].Path == "/jellyfin/Videos/item-1/source-1/Subtitles/3/0/Stream.srt" && asked[1].Path == "/jellyfin/Mira/subtitles/sync"
                && (string?)sent["itemId"] == "item-1" && (double?)sent["at"] == 754.25 && (int?)sent["stream"] == 3 && ((string?)sent["subtitles"])!.Contains("Ça va ?"), string.Join(" | ", asked));
            Assert(found is { Confident: true, Shift: 1.4 } && SubtitleSyncText.Moves(found) && SubtitleSyncText.Mpv(found) == ("1.4", "1"), $"{found}");
            // mpv's number of a track inside the file is Jellyfin's index only without files beside the video: Jellyfin
            // numbers a .srt kept on it first (video 1, audio 2, subtitles 3 in the file = 2, 3, 4 with one beside).
            var plain = new MediaSource { MediaStreams = [new() { Index = 0, Type = "Video" }, new() { Index = 1, Type = "Audio" }, new() { Index = 2, Type = "Subtitle" }] };
            var beside = new MediaSource { MediaStreams = [new() { Index = 0, Type = "Subtitle", IsExternal = true }, new() { Index = 1, Type = "Video" }, new() { Index = 2, Type = "Audio" }, new() { Index = 3, Type = "Subtitle" }] };
            Assert(SubtitleSyncSource.Embedded(plain, 2)?.Track == 2 && SubtitleSyncSource.Embedded(beside, 2)?.Track == 3
                && SubtitleSyncSource.Embedded(beside, 1) is null && SubtitleSyncSource.Embedded(null, 2) is null, "Track of the file taken for Jellyfin's index");
            // The name mpv gets for an external file: never empty (mpv would show « Stream.subrip »), never Jellyfin's « 0 - French - SUBRIP - External ».
            static MediaStream Outside(string? title, string? language) => new() { Type = "Subtitle", IsExternal = true, Title = title, Language = language, DisplayTitle = "0 - French - SUBRIP - External" };
            Assert(Outside("0", "fre").AddedTitle == "Français" && Outside(null, null).AddedTitle == "Sous-titres" && Outside("Signs", "eng").AddedTitle == "Signs"
                && new MediaStream { Type = "Subtitle", DisplayTitle = "French - ASS" }.AddedTitle == "French - ASS", "Name of an added subtitle");
            // Jellyfin's address mpv was given: fetched; another server's never (the account's token stays home).
            asked.Clear();
            await client.SyncSubtitlesAsync("item-1", "source-1", TimeSpan.Zero, new SubtitleSyncSource(null, new Uri("http://nas:8096/jellyfin/Videos/item-1/source-1/Subtitles/5/0/Stream.vtt"), null), null);
            var elsewhere = await client.SyncSubtitlesAsync("item-1", "source-1", TimeSpan.Zero, new SubtitleSyncSource(null, new Uri("http://autre:8096/jellyfin/sub.srt"), null), null);
            Assert(asked.Count == 2 && asked[0].Path.EndsWith("/5/0/Stream.vtt") && JsonNode.Parse(asked[1].Body)!["stream"] is null
                && elsewhere is { Confident: false, Reason: "no-lines" }, string.Join(" | ", asked.Select(x => x.Path)));
            // A file of this device: read here, in its language's old encoding when it is not UTF-8.
            var file = Path.Combine(Path.GetTempPath(), $"mira-sync-{Guid.NewGuid():N}.srt");
            await File.WriteAllBytesAsync(file, Encoding.Latin1.GetBytes("1\n00:00:01,000 --> 00:00:02,000\nDéjà vu\n"));
            asked.Clear();
            try { await client.SyncSubtitlesAsync("item-1", null, TimeSpan.Zero, new SubtitleSyncSource(file, null, null), "fre"); }
            finally { File.Delete(file); }
            Assert(asked.Count == 1 && ((string?)JsonNode.Parse(asked[0].Body)!["subtitles"])!.Contains("Déjà vu"), asked.FirstOrDefault().Body);
            // An extension older than 0.9.20 (no such route): nothing to say but to update it.
            missing = true;
            Assert(await client.SyncSubtitlesAsync("item-1", "source-1", TimeSpan.Zero, new SubtitleSyncSource(null, null, 3), null) is null, "Older extension");

            // What the picture says.
            Lang.Use("en", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
            try
            {
                SubtitleSyncAnswer Answer(bool confident, double shift, double ratio = 1, string? reason = null) => new(confident, confident, shift, ratio, "audio", 8, reason);
                Assert(SubtitleSyncText.Said(Answer(true, 1.4)) == ("Subtitles moved 1.4 s later.", true) && SubtitleSyncText.Said(Answer(true, -2.25)).Text == "Subtitles moved 2.3 s earlier."
                    && SubtitleSyncText.Said(Answer(true, -1.15, 25 / 23.976)).Text == "Subtitles moved 1.2 s earlier and stretched to fit."
                    && SubtitleSyncText.Said(Answer(true, 0.04)) == ("Subtitles already match the dialogue.", false)
                    && SubtitleSyncText.Said(Answer(false, 0, reason: "no-reference")).Text.StartsWith("Jellyfin couldn’t read") && !SubtitleSyncText.Said(Answer(false, 3)).Moved,
                    string.Join(" | ", new[] { Answer(true, 1.4), Answer(true, -2.25), Answer(true, -1.15, 25 / 23.976), Answer(true, 0.04) }.Select(x => SubtitleSyncText.Said(x).Text)));
                // From where Delay put them (Dell, 2026-12-09): +2.0 s on screen, -1.2 s found = 3.2 s earlier; found again where they are = already right.
                Assert(SubtitleSyncText.Said(Answer(true, -1.2), 2.0, 1) == ("Subtitles moved 3.2 s earlier.", true) && SubtitleSyncText.Said(Answer(true, -1.2), -1.2, 1) == ("Subtitles already match the dialogue.", false)
                    && SubtitleSyncText.Said(Answer(true, 0.5, 25 / 23.976), 0.5, 25 / 23.976).Moved == false && SubtitleSyncText.Said(Answer(true, 0.5), 0.5, 25 / 23.976).Text == "Subtitles stretched to the video’s speed.",
                    $"{SubtitleSyncText.Said(Answer(true, -1.2), 2.0, 1)} | {SubtitleSyncText.Said(Answer(true, -1.2), -1.2, 1)}");
                Assert(SubtitleSyncText.IsPicture("hdmv_pgs_subtitle") && SubtitleSyncText.IsPicture("dvd_subtitle") && !SubtitleSyncText.IsPicture("subrip") && !SubtitleSyncText.IsPicture("ass") && !SubtitleSyncText.IsPicture(null), "Pictures");
                Assert(SubtitleSyncText.Mpv(Answer(true, -1.152, 25 / 23.976)) == ("-1.152", "1.04270938"), $"{SubtitleSyncText.Mpv(Answer(true, -1.152, 25 / 23.976))}");
            }
            finally { Lang.Use("fr", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")); }
        });
        await Test("Sous-titres : « Sync the season » garde chaque piste sur Jellyfin et les lecteurs la retrouvent", async () =>
        {
            // The extension's file: a track by its number in the video or its file's name, replaced by a new run, read back after a restart.
            var store = Path.Combine(Path.GetTempPath(), $"mira-sync-kept-{Guid.NewGuid():N}.json");
            try
            {
                var title = Guid.NewGuid();
                var kept = new SubtitleSyncKept(store);
                Assert(SubtitleSyncKept.InFile(2) == "in:2" && SubtitleSyncKept.Beside(Path.Combine("media", "Show.S01E03.fr.srt")) == "file:Show.S01E03.fr.srt"
                    && SubtitleSyncKept.Stamp(new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc), 42) == $"{new DateTime(2026, 12, 18).Ticks}-42", "Keys");
                // A file beside the video: another video put in its place (« Replace with a better version ») is synced again; what 0.9.35 kept still counts.
                var (beside, old) = (new SubtitleSyncKept.Track("file:a.srt", SubtitleSyncKept.Stamp("3-3", 700), -4, 1), new SubtitleSyncKept.Track("file:a.srt", "3-3", -4, 1));
                Assert(SubtitleSyncKept.Stands(beside, SubtitleSyncKept.Stamp("3-3", 700)) && !SubtitleSyncKept.Stands(beside, SubtitleSyncKept.Stamp("3-3", 900)) && !SubtitleSyncKept.Stands(beside, SubtitleSyncKept.Stamp("4-3", 700))
                    && SubtitleSyncKept.Stands(old, SubtitleSyncKept.Stamp("3-3", 900)) && !SubtitleSyncKept.Stands(old, SubtitleSyncKept.Stamp("3-33", 900)) && SubtitleSyncKept.Stands(new("in:2", "1-1", 0, 1), "1-1") && !SubtitleSyncKept.Stands(old, null), "Its video");
                kept.Keep(title, new("in:2", "1-1", 0.2, 1));
                kept.Keep(title, new("file:a.srt", "2-2", -1.4, 1));
                kept.Keep(title, new("file:a.srt", "3-3", -1.5, 25 / 23.976));
                var again = new SubtitleSyncKept(store).Of(title);
                Assert(again.Count == 2 && again.Single(x => x.Key == "file:a.srt") is { Stamp: "3-3", Shift: -1.5 } && new SubtitleSyncKept(store).Of(Guid.NewGuid()).Count == 0, string.Join(" | ", again));
            }
            finally { File.Delete(store); }

            // Jellyfin's index of the track on screen: the video's own, or a file of Jellyfin from its address; none for a file of this PC.
            Assert(new SubtitleSyncSource(null, null, 4).Index == 4 && new SubtitleSyncSource(null, new Uri("http://nas:8096/jellyfin/Videos/i/s/Subtitles/7/0/Stream.srt"), null).Index == 7
                && new SubtitleSyncSource("C:/a.srt", null, null).Index is null && new SubtitleSyncSource(null, new Uri("http://nas:8096/x.srt"), null).Index is null, "Index of the track on screen");

            // The episode: a file beside it, a picture track (left out), an ASS of its own; each text track synced with « keep », a third into it.
            var asked = new List<(string Path, string Body)>();
            var answers = new Queue<object>();
            var refuse = false;
            var episode = new
            {
                Id = "ep-1", Type = "Episode", RunTimeTicks = TimeSpan.FromMinutes(24).Ticks,
                MediaSources = new[] { new { Id = "ep-1", MediaStreams = new object[] {
                    new { Index = 0, Type = "Subtitle", Codec = "subrip", IsExternal = true, Language = "fre" },
                    new { Index = 1, Type = "Video", Codec = "h264", IsExternal = false, Language = (string?)null },
                    new { Index = 2, Type = "Audio", Codec = "aac", IsExternal = false, Language = "jpn" },
                    new { Index = 3, Type = "Subtitle", Codec = "hdmv_pgs_subtitle", IsExternal = false, Language = "eng" },
                    new { Index = 4, Type = "Subtitle", Codec = "ass", IsExternal = false, Language = "eng" } } } }
            };
            var kepts = new Dictionary<string, object> { ["ep-1"] = new[] { new { stream = 0, shift = -1.4, ratio = 1.0 } } };
            using var client = new JellyfinClient(new("http://nas:8096/jellyfin/", "user-1", "Alice", "jeton", "device"), new Handler(async request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                asked.Add((path, request.Content is null ? "" : await request.Content.ReadAsStringAsync()));
                if (path.StartsWith("/jellyfin/Items/ep-1")) return JsonResponse(episode);
                if (path.StartsWith("/jellyfin/Mira/subtitles/sync/kept")) return JsonResponse(kepts);
                if (request.Method == HttpMethod.Get) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Srt, Encoding.UTF8, "text/plain") };
                if (refuse) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                var answer = answers.Dequeue();
                return answer is HttpStatusCode late ? new HttpResponseMessage(late) : answer is TimeoutException ? throw new TaskCanceledException("late", new TimeoutException()) : JsonResponse(answer);
            }));
            var item = new MediaItem { Id = "ep-1", RunTimeTicks = TimeSpan.FromMinutes(24).Ticks };
            answers.Enqueue(new { confident = true, changes = true, shift = -1.4, ratio = 1.0, kind = "track", confidence = 8, stored = true });
            answers.Enqueue(new { confident = true, changes = false, shift = 0.02, ratio = 1.0, kind = "audio", confidence = 6, stored = true });
            var state = await SeasonSubtitleSync.SyncAsync(client, item);
            var posts = asked.Where(x => x.Path == "/jellyfin/Mira/subtitles/sync").Select(x => JsonNode.Parse(x.Body)!).ToList();
            Assert(state == EpisodeSyncState.Synced && posts.Count == 2 && posts.All(x => (bool?)x["keep"] == true && (double?)x["at"] == 480)
                && (int?)posts[0]["stream"] == 0 && (int?)posts[1]["stream"] == 4, $"{state}: {string.Join(" | ", asked.Select(x => x.Path))}");
            answers.Enqueue(new { confident = true, changes = false, shift = 0.02, ratio = 1.0, kind = "track", confidence = 8 });
            answers.Enqueue(new { confident = false, changes = false, shift = 0.0, ratio = 1.0, kind = "audio", confidence = 1 });
            Assert(await SeasonSubtitleSync.SyncAsync(client, item) == EpisodeSyncState.AlreadyRight, "Already right");
            answers.Enqueue(new { confident = false, changes = false, shift = 0.0, ratio = 1.0, kind = "track", confidence = 1 });
            answers.Enqueue(new { confident = false, changes = false, shift = 0.0, ratio = 1.0, reason = "no-speech" });
            Assert(await SeasonSubtitleSync.SyncAsync(client, item) == EpisodeSyncState.Failed, "Couldn't match");
            // Jellyfin late or failing on every track (Dell, 2026-12-19: another device syncing its season): busy, not
            // « Couldn't match »; a track unanswered beside a sure one: busy too, or it was never tried again (B2).
            answers.Enqueue(HttpStatusCode.ServiceUnavailable); answers.Enqueue(new TimeoutException());
            Assert(await SeasonSubtitleSync.SyncAsync(client, item) == EpisodeSyncState.Busy, "Busy");
            answers.Enqueue(new { confident = false, changes = false, shift = 0.0, ratio = 1.0, reason = "no-speech" }); answers.Enqueue(HttpStatusCode.GatewayTimeout);
            Assert(await SeasonSubtitleSync.SyncAsync(client, item) == EpisodeSyncState.Busy, "Busy, one not sure");
            answers.Enqueue(new TimeoutException()); answers.Enqueue(new { confident = true, changes = true, shift = 0.8, ratio = 1.0, kind = "audio", confidence = 7, stored = true });
            Assert(await SeasonSubtitleSync.SyncAsync(client, item) == EpisodeSyncState.Busy, "One synced, one late");
            // Jellyfin answered, but cannot read that track: asking again changes nothing, the sure one is enough.
            answers.Enqueue(HttpStatusCode.InternalServerError); answers.Enqueue(new { confident = true, changes = true, shift = 0.8, ratio = 1.0, kind = "audio", confidence = 7, stored = true });
            Assert(await SeasonSubtitleSync.SyncAsync(client, item) == EpisodeSyncState.Synced, "Synced, one unreadable");
            // The window's run: a busy episode tried once more after the others, then left as it is.
            var other = new MediaItem { Id = "ep-1", IndexNumber = 2, RunTimeTicks = item.RunTimeTicks };
            var turns = new List<string>();
            foreach (var answer in new object[] { new { confident = true, changes = true, shift = -2.0, ratio = 1.0 }, HttpStatusCode.ServiceUnavailable,
                new { confident = true, changes = false, shift = 0.0, ratio = 1.0 }, new { confident = true, changes = false, shift = 0.0, ratio = 1.0 },
                new { confident = true, changes = true, shift = -2.0, ratio = 1.0 }, new { confident = true, changes = false, shift = 0.0, ratio = 1.0 } })
                answers.Enqueue(answer);
            await SeasonSubtitleSync.RunAsync(client, [item, other], (episode, place, of, again) => turns.Add($"{(again ? "again " : "")}{episode.IndexNumber ?? 1} {place}/{of}"),
                (episode, state) => turns.Add($"{episode.IndexNumber ?? 1}: {state}"));
            Assert(string.Join(" | ", turns) == "1 1/2 | 1: Busy | 2 2/2 | 2: AlreadyRight | again 1 1/1 | 1: Synced" && answers.Count == 0, string.Join(" | ", turns));
            // « Sync automatically » of the player keeps nothing.
            asked.Clear(); answers.Enqueue(new { confident = true, changes = true, shift = 1.0, ratio = 1.0 });
            await client.SyncSubtitlesAsync("ep-1", "ep-1", TimeSpan.Zero, new SubtitleSyncSource(null, null, 4), null);
            Assert(JsonNode.Parse(asked.Last().Body)!["keep"] is null, asked.Last().Body);
            // An account that may not manage subtitles: stopped at once, said as such (not as a session refused).
            refuse = true;
            Exception? refused = null;
            try { await SeasonSubtitleSync.SyncAsync(client, item); }
            catch (Exception ex) { refused = ex; }
            Assert(refused is HttpRequestException { StatusCode: HttpStatusCode.Forbidden } && refused.Message == SubtitleSyncText.Refused, $"{refused}");

            // What the players read when a title opens, and the series page for its season.
            var found = await client.KeptSubtitleSyncAsync(["ep-1", "ep-2"]);
            Assert(found is not null && found["ep-1"].Single() is { Stream: 0, Shift: -1.4 } && found["ep-2"].Count == 0
                && SeasonSubtitleSync.FromKept(found["ep-1"]) == EpisodeSyncState.Synced && SeasonSubtitleSync.FromKept(found["ep-2"]) is null
                && SeasonSubtitleSync.FromKept([new(0, 0.03, 1)]) == EpisodeSyncState.AlreadyRight, $"{found?.Count}");
            Assert(asked.Last().Path == "/jellyfin/Mira/subtitles/sync/kept?ids=ep-1,ep-2", asked.Last().Path);

            Lang.Use("en", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
            try
            {
                Assert(SeasonSubtitleSync.Result([EpisodeSyncState.Synced, EpisodeSyncState.Synced, EpisodeSyncState.AlreadyRight, EpisodeSyncState.Failed]) == "2 episodes synced, 1 already right, 1 couldn’t be matched."
                    && SeasonSubtitleSync.Go(3) == "Sync 3 episodes" && SeasonSubtitleSync.Go(0) == "Sync all again" && SeasonSubtitleSync.ButtonName(2) == "Sync the subtitles of Season 2",
                    SeasonSubtitleSync.Result([EpisodeSyncState.Synced, EpisodeSyncState.Synced, EpisodeSyncState.AlreadyRight, EpisodeSyncState.Failed]));
                Assert(SeasonSubtitleSync.Result([EpisodeSyncState.Synced, EpisodeSyncState.Busy, EpisodeSyncState.Busy]) == "1 episode synced, 2 not answered by Jellyfin. Run it again later: what’s done is skipped."
                    && SeasonSubtitleSync.State(EpisodeSyncState.Busy) == "Jellyfin busy" && SeasonSubtitleSync.Retrying(1, 2) == "Jellyfin was busy, trying again… episode 1 of 2",
                    SeasonSubtitleSync.Result([EpisodeSyncState.Synced, EpisodeSyncState.Busy, EpisodeSyncState.Busy]));
            }
            finally { Lang.Use("fr", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")); }
            Assert(SeasonSubtitleSync.ButtonName(0) == "Synchroniser les sous-titres des épisodes spéciaux" && SeasonSubtitleSync.Go(1) == "Synchroniser 1 épisode", SeasonSubtitleSync.Go(1));
        });
        await Test("Sous-titres : « Sync the season » continue sans sa fenêtre, une saison à la fois, et s'arrête", async () =>
        {
            // ogsas, 2026-12-20: started, its window closed, it goes on; a season asked meanwhile waits its turn; Stop ends
            // the one going after its episode, one waiting at once; a refusal ends that run and the next one still goes.
            using var client = new JellyfinClient(new("http://nas:8096/", "user-1", "Alice", "jeton", "device"), new Handler(_ => throw new InvalidOperationException("no request")));
            var series = new MediaItem { Id = "show", Name = "Invincible", Type = "Series" };
            static List<MediaItem> Season(int season, int count) => [.. Enumerable.Range(1, count).Select(i => new MediaItem { Id = $"s{season}e{i}", IndexNumber = i, ParentIndexNumber = season })];
            // Each episode read waits for its answer; the queue runs off the test's thread, hence the lock and Until.
            var gates = new List<(string Id, TaskCompletionSource<EpisodeSyncState> Gate)>();
            var read = new List<string>();
            var queue = new SeasonSyncQueue((run, episode, ct) =>
            {
                var gate = new TaskCompletionSource<EpisodeSyncState>(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (gates) { read.Add(episode.Id); gates.Add((episode.Id, gate)); }
                ct.Register(() => gate.TrySetCanceled(ct));
                return gate.Task;
            });
            static async Task<bool> Until(Func<bool> done) { for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10); return done(); }
            var ended = new List<string>();
            queue.Ended += run => { lock (ended) ended.Add($"S{run.Season} {(run.Stopped ? "stopped" : run.Error is not null ? "refused" : "done")}"); };
            SeasonSyncRun Make(int season, List<MediaItem> episodes, Dictionary<string, EpisodeSyncState?>? kept = null) =>
                new(client, series, season, episodes, kept ?? episodes.ToDictionary(x => x.Id, _ => (EpisodeSyncState?)null), episodes);
            TaskCompletionSource<EpisodeSyncState>? Waiting(string id) { lock (gates) return gates.FirstOrDefault(x => x.Id == id && !x.Gate.Task.IsCompleted).Gate; }
            async Task Answer(string id, EpisodeSyncState state) { await Until(() => Waiting(id) is not null); Waiting(id)!.SetResult(state); }

            var one = Make(1, Season(1, 3)); var two = Make(2, Season(2, 2)); var three = Make(3, Season(3, 2));
            queue.Add(one, CancellationToken.None); queue.Add(two, CancellationToken.None); queue.Add(three, CancellationToken.None);
            queue.Add(Make(1, Season(1, 3)), CancellationToken.None);
            Assert(await Until(() => one.Current is not null) && queue.Runs.Count == 3 && queue.Going == one && one.Running && !two.Running && one.Current?.Id == "s1e1" && one.Place == 1 && one.Of == 3
                && one.States["s1e1"] == EpisodeSyncState.Listening && queue.Find("show", 2) == two, $"{queue.Runs.Count} {one.Current?.Id}");
            await Answer("s1e1", EpisodeSyncState.Synced);
            Assert(await Until(() => one.Current?.Id == "s1e2") && one.States["s1e1"] == EpisodeSyncState.Synced && one.Place == 2, $"{one.States["s1e1"]} {one.Current?.Id}");
            // Waiting, stopped: gone at once, never read.
            three.Stop();
            Assert(three.Finished && three.Stopped && queue.Runs.Count == 2 && ended.SequenceEqual(["S3 stopped"]), string.Join(" | ", ended));
            // Going, stopped: its episode left as it was, the next season starts.
            one.Stop();
            Assert(await Until(() => two.Current?.Id == "s2e1") && one.Finished && one.Stopped && one.States["s1e2"] is null && one.States["s1e1"] == EpisodeSyncState.Synced && one.Outcome.Count == 1
                && queue.Going == two && two.Current?.Id == "s2e1", $"{one.States["s1e2"]} {queue.Going?.Season}");
            await Answer("s2e1", EpisodeSyncState.AlreadyRight); await Answer("s2e2", EpisodeSyncState.Busy);
            // The busy one once more, after the others.
            Assert(await Until(() => two.Again && two.Current?.Id == "s2e2"), $"{two.Again} {two.Current?.Id}");
            await Answer("s2e2", EpisodeSyncState.Synced);
            Assert(await Until(() => queue.Runs.Count == 0 && ended.Count == 3) && two.Finished && !two.Stopped && two.Error is null && queue.Runs.Count == 0 && queue.Going is null
                && ended.SequenceEqual(["S3 stopped", "S1 stopped", "S2 done"]) && read.SequenceEqual(["s1e1", "s1e2", "s2e1", "s2e2", "s2e2"]), string.Join(" | ", ended) + " / " + string.Join(",", read));

            // A refusal ends its run, said; the account's lifetime ended stops them all.
            var refused = new SeasonSyncQueue((_, _, _) => throw new HttpRequestException("refused", null, HttpStatusCode.Forbidden));
            var four = Make(4, Season(4, 2));
            refused.Add(four, CancellationToken.None);
            Assert(await Until(() => refused.Runs.Count == 0) && four.Finished && four.Error is HttpRequestException { StatusCode: HttpStatusCode.Forbidden } && !four.Stopped && refused.Runs.Count == 0, $"{four.Error}");
            using var lifetime = new CancellationTokenSource();
            var five = Make(5, Season(5, 2)); var six = Make(6, Season(6, 1));
            queue.Add(five, lifetime.Token); queue.Add(six, lifetime.Token);
            lifetime.Cancel(); queue.StopAll();
            Assert(await Until(() => queue.Runs.Count == 0) && five.Stopped && six.Stopped && queue.Runs.Count == 0, $"{five.Stopped} {six.Stopped} {queue.Runs.Count}");
            // A track left unanswered at both tries: still to do when the window opens again, though another of its tracks was kept (B2).
            IReadOnlyList<KeptSubtitleSync> some = [new(0, -1.4, 1)];
            Assert(queue.Before("s7e1", some) == EpisodeSyncState.Synced && queue.Before("s7e1", []) is null, "Kept, never run here");
            var seven = Make(7, Season(7, 2)); queue.Add(seven, CancellationToken.None);
            await Answer("s7e1", EpisodeSyncState.Busy); await Answer("s7e2", EpisodeSyncState.Synced); await Answer("s7e1", EpisodeSyncState.Busy);
            Assert(await Until(() => queue.Runs.Count == 0) && queue.Before("s7e1", some) is null && queue.Before("s7e2", some) == EpisodeSyncState.Synced, $"{queue.Before("s7e1", some)} {queue.Before("s7e2", some)}");
            var eight = Make(7, Season(7, 1)); queue.Add(eight, CancellationToken.None);
            await Answer("s7e1", EpisodeSyncState.Synced);
            Assert(await Until(() => queue.Runs.Count == 0) && queue.Before("s7e1", some) == EpisodeSyncState.Synced, "Answered since");
            Assert(SeasonSubtitleSync.WentWell(two.Outcome) && !SeasonSubtitleSync.WentWell([EpisodeSyncState.Synced, EpisodeSyncState.Failed]), "WentWell");

            Lang.Use("en", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
            try
            {
                Assert(SeasonSubtitleSync.Running(two) == "Syncing Invincible · Season 2" && SeasonSubtitleSync.Waiting(two) == "Waiting: Invincible · Season 2 goes first."
                    && SeasonSubtitleSync.Finished(two) == "Invincible · Season 2: 1 episode synced, 1 already right." && SeasonSubtitleSync.Where("Invincible", 0) == "Invincible · Specials",
                    SeasonSubtitleSync.Finished(two));
            }
            finally { Lang.Use("fr", System.Globalization.CultureInfo.GetCultureInfo("fr-FR")); }
            Assert(SeasonSubtitleSync.Finished(two) == "Invincible · saison 2 : 1 épisode recalé, 1 déjà bon.", SeasonSubtitleSync.Finished(two));
        });
        await Test("Sous-titres : un ASS recalé reste un ASS, panneaux, karaoké et dessins gardés ; les autres formats deviennent un SRT", () =>
        {
            // The fansub of an anime: a sign placed on the picture, a drawing (« \p1 »: shape commands, not words), two
            // layers of a karaoke line, a line an hour in.
            const string anime = "[Script Info]\r\nScriptType: v4.00+\r\n\r\n[V4+ Styles]\r\nFormat: Name, Fontname, Fontsize\r\nStyle: Default,Arial,60\r\n\r\n[Events]\r\n"
                + "Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\r\n"
                + "Comment: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,template line,{\\k20}\r\n"
                + "Dialogue: 0,0:00:01.00,0:00:03.00,Default,,0,0,0,,Bonjour, comment ça va ?\r\n"
                + "Dialogue: 1,0:00:04.00,0:00:06.00,Sign,,0,0,0,,{\\an8\\pos(960,100)}BOULANGERIE\r\n"
                + "Dialogue: 0,0:00:04.00,0:00:06.00,Sign,,0,0,0,,{\\p1\\pos(900,90)}m 0 0 l 120 0 120 40 0 40{\\p0}\r\n"
                + "Dialogue: 2,0:00:07.00,0:00:09.00,Default,,0,0,0,fx,{\\pos(500,60)\\k20}Ki{\\k30}mi {\\k25}no\r\n"
                + "Dialogue: 1,0:00:07.00,0:00:09.00,Default,,0,0,0,fx,{\\pos(500,60)\\blur4\\k20}Ki{\\k30}mi {\\k25}no\r\n"
                + "Dialogue: 0,1:02:10.00,1:02:12.00,Default,,0,0,0,,Très bien.\\NEt toi ?\r\n";
            var sync = new SubtitleSync(TimeSpan.FromSeconds(1.5), 25 / 23.976, 1, 0, 10, true);
            var moved = SubtitleAlign.Apply(SubtitleText.Parse(anime), sync);
            var (text, format) = SubtitleText.Moved(anime, moved, sync);
            Assert(format == "ass", "Format: " + format);
            // Every line where it was, an event's times alone changed...
            string[] before = anime.Split('\n'), after = text.Split('\n');
            Assert(after.Length == before.Length, "Lines: " + after.Length);
            static string Rest(string line) => line.Split(',', 10) is { Length: 10 } parts ? string.Join(',', parts.Where((_, i) => i is not (1 or 2))) : line;
            for (var i = 0; i < before.Length; i++) Assert(Rest(after[i]) == Rest(before[i]), "Line " + i + ": " + after[i]);
            Assert(after[12].Contains("{\\p1\\pos(900,90)}m 0 0 l 120 0 120 40 0 40{\\p0}\r", StringComparison.Ordinal), "The drawing: " + after[12]);
            Assert(after[10].StartsWith("Dialogue: 0,0:00:02.54,0:00:04.63,Default,", StringComparison.Ordinal), "Moved: " + after[10]);
            // ...where the lines read from it were moved, to the hundredth ASS keeps.
            var again = SubtitleText.Parse(text);
            Assert(again.Count == moved.Count && again.Zip(moved).All(p => p.First.Text == p.Second.Text
                && Math.Abs((p.First.Start - p.Second.Start).TotalMilliseconds) <= 5 && Math.Abs((p.First.End - p.Second.End).TotalMilliseconds) <= 5),
                "Read again:\n" + string.Join("\n", again) + "\n---\n" + string.Join("\n", moved));
            // An event pushed before the start dropped, one that would start before it starts there, as for any line.
            var early = SubtitleText.Moved(anime, [], new SubtitleSync(TimeSpan.FromSeconds(-4.5), 1, 1, 0, 10, true)).Text;
            Assert(!early.Contains("Bonjour", StringComparison.Ordinal) && early.Contains("Comment: 0,0:00:00.00,0:00:00.50,", StringComparison.Ordinal)
                && early.Contains("Dialogue: 1,0:00:00.00,0:00:01.50,Sign,", StringComparison.Ordinal), "Before the start:\n" + early);
            // Another format: an SRT of the moved lines, as before.
            var srt = SubtitleText.Moved(Srt, SubtitleAlign.Apply(SubtitleText.Parse(Srt), sync), sync);
            Assert(srt.Format == "srt" && SubtitleText.Parse(srt.Text) is [{ Start.TotalMilliseconds: 2543 }, _], "SRT: " + srt.Text);
            Assert(SubtitleText.Moved(Vtt, SubtitleAlign.Apply(SubtitleText.Parse(Vtt), sync), sync).Format == "srt", "VTT");
            return Task.CompletedTask;
        });
        await Test("Sous-titres : langues, empreinte du fichier, identifiants et archives des sources", () =>
        {
            Assert(SubtitleLanguages.Two("fre") == "fr" && SubtitleLanguages.Two("fra") == "fr" && SubtitleLanguages.Two("eng") == "en" && SubtitleLanguages.Two("jpn") == "ja" && SubtitleLanguages.Two("xxx") is null, "Two");
            Assert(SubtitleLanguages.Three("fr") == "fre" && SubtitleLanguages.Three("pt-br") == "por" && SubtitleLanguages.Three("EN") == "eng" && SubtitleLanguages.Three("deu") == "ger", "Three");
            // A track's language as Jellyfin 12.1 keeps it from a file's name: « fr-ca », « pt-br », « es-419 », « zh-hant » are their language.
            Assert(SubtitleLanguages.Of("fr-ca") == "fr" && SubtitleLanguages.Of("pt-br") == "pt" && SubtitleLanguages.Of("es-419") == "es" && SubtitleLanguages.Of("zh-hant") == "zh"
                && SubtitleLanguages.Of("fra") == "fr" && SubtitleLanguages.Of("eng") == "en" && SubtitleLanguages.Of("und") is null && SubtitleLanguages.Of(null) is null, "Of");
            // The variants the sources answer with: OpenSubtitles' « pt-BR », « zh-TW », SubDL's « BR_PT », « ZH_BG ».
            Assert(new[] { "pt-BR", "pt-PT", "BR_PT", "PT" }.All(x => SubtitleLanguages.Three(x) == "por") && new[] { "zh-CN", "zh-TW", "ZH", "ZH_BG" }.All(x => SubtitleLanguages.Three(x) == "chi"), "Variants");
            // OpenSubtitles' hash: the size, plus the little-endian 64-bit words of the first and last 64 KiB.
            Assert(MovieHash.Compute(new MemoryStream(new byte[131072])) == "0000000000020000", "Zeros: the size alone");
            var bytes = new byte[200000]; bytes[0] = 1; bytes[^8] = 2; bytes[^1] = 0x80;
            Assert(MovieHash.Compute(new MemoryStream(bytes)) == (200000UL + 1 + 2 + 0x8000000000000000UL).ToString("x16"), "Words added: " + MovieHash.Compute(new MemoryStream(bytes)));
            Assert(MovieHash.Compute(new MemoryStream(new byte[1000])) is null, "Too short");
            // The ids given to Jellyfin: no underscore (Jellyfin splits on the first), read back as they were.
            var id = SubtitleIds.Make(SubtitleIds.SubDl, "fre", "/subtitle/3197651-3213944.zip");
            Assert(!id.Contains('_') && SubtitleIds.Parse(id) == (SubtitleIds.SubDl, "fre", "/subtitle/3197651-3213944.zip"), "Id: " + id);
            Assert(SubtitleIds.Parse("xx:fre:00") is null && SubtitleIds.Parse("os:fre:zz") is null && SubtitleIds.Parse(null) is null, "Bad ids");
            // A season's archive: the episode wanted, else nothing (never another episode).
            var zip = Zip(("Frieren.S02E03.1080p.WEB-DL-ToonsHub.fr.srt", Srt), ("Frieren.S02E04.1080p.WEB-DL-ToonsHub.fr.srt", Srt.Replace("Ça va", "Salut")), ("lisez-moi.txt", "pub"));
            Assert(SubtitleArchive.IsZip(zip) && !SubtitleArchive.IsZip(Encoding.UTF8.GetBytes(Srt)), "Zip");
            var picked = SubtitleArchive.Pick(zip, 2, 4)!;
            Assert(picked.FileName.Contains("S02E04") && Encoding.UTF8.GetString(picked.Bytes).Contains("Salut") && picked.Format == "srt", "Episode 4: " + picked.FileName);
            Assert(SubtitleArchive.Pick(zip, 2, 7) is null, "No episode 7: nothing");
            Assert(SubtitleArchive.Pick(Zip(("Dune.Part.Two.srt", Srt)), null, null)?.FileName == "Dune.Part.Two.srt", "A film's only file");
            // An anime season's archive named by its group, the episode a bare number (Madoka, 2026-11-16: « no subtitle file
            // for this episode in the archive », Jellyfin's 500 in Mira).
            var anime = Zip(("[Elecman] Puella Magi Madoka Magica - 01 [BD 1080p].fr.ass", Srt), ("[Elecman] Puella Magi Madoka Magica - 02 [BD 1080p].fr.ass", Srt.Replace("Ça va", "Salut")));
            Assert(SubtitleArchive.Pick(anime, 1, 2)?.FileName.Contains("- 02 ") == true, "A bare number: " + SubtitleArchive.Pick(anime, 1, 2)?.FileName);
            Assert(SubtitleArchive.Pick(anime, 1, 5) is null, "Still never another episode");
            // Already there: a file beside the video named for the language, by any of its codes; not another language, not another video.
            var folder = Path.Combine(run.Root, "beside"); Directory.CreateDirectory(folder);
            var video = Path.Combine(folder, "Dune.Part.Two.2024.mkv");
            File.WriteAllText(video, ""); File.WriteAllText(Path.Combine(folder, "Dune.Part.Two.2024.en.srt"), ""); File.WriteAllText(Path.Combine(folder, "Dune.Part.Two.2024.fra.sdh.ass"), "");
            File.WriteAllText(Path.Combine(folder, "Dune.Part.Two.2024.Extended.fre.srt.txt"), ""); File.WriteAllText(Path.Combine(folder, "Dune.Part.Two.2024.nfo"), "");
            Assert(SubtitleFiles.HasBeside(video, "fr") && SubtitleFiles.HasBeside(video, "en") && !SubtitleFiles.HasBeside(video, "pt"), "Beside");
            // A forced file, named as Jellyfin reads it (« .forced », « .foreign », any case), only has the lines of the other languages spoken:
            // the language is still to find, unless a whole file of it is there too.
            File.WriteAllText(Path.Combine(folder, "Dune.Part.Two.2024.de.forced.srt"), ""); File.WriteAllText(Path.Combine(folder, "Dune.Part.Two.2024.ITA.Foreign.srt"), "");
            File.WriteAllText(Path.Combine(folder, "Dune.Part.Two.2024.es.forced.srt"), ""); File.WriteAllText(Path.Combine(folder, "Dune.Part.Two.2024.spa.srt"), "");
            Assert(!SubtitleFiles.HasBeside(video, "de") && !SubtitleFiles.HasBeside(video, "it") && SubtitleFiles.HasBeside(video, "es"), "Forced only");
            // A whole file named with its region or script, as Bazarr and the platforms name them, is that language; forced, it is still not.
            File.WriteAllText(Path.Combine(folder, "Dune.Part.Two.2024.pt-BR.srt"), ""); File.WriteAllText(Path.Combine(folder, "Dune.Part.Two.2024.zh-Hant.sdh.srt"), "");
            File.WriteAllText(Path.Combine(folder, "Dune.Part.Two.2024.ko-KR.forced.srt"), "");
            Assert(SubtitleFiles.HasBeside(video, "pt") && SubtitleFiles.HasBeside(video, "zh") && !SubtitleFiles.HasBeside(video, "ko"), "Region");
            Assert(!SubtitleFiles.HasBeside(Path.Combine(folder, "Autre.mkv"), "fr") && !SubtitleFiles.HasBeside(Path.Combine(run.Root, "nowhere", "x.mkv"), "fr"), "Other video, no folder");
            return Task.CompletedTask;
        });
        await Test("Sous-titres : OpenSubtitles, ce qui part (jamais le nom du fichier), les résultats, le téléchargement et le quota", async () =>
        {
            var episode = new SubtitleQuery(true, "0123456789abcdef", 1_400_000_000, "tt0000001", null, "tt22248376", "209867", 2, 3, "Frieren", 2023);
            var sent = OpenSubtitlesApi.SearchQuery(episode, "fr");
            Assert(sent == "languages=fr&moviehash=0123456789abcdef&type=episode&parent_imdb_id=22248376&parent_tmdb_id=209867&season_number=2&episode_number=3&order_by=download_count", "Episode: " + sent);
            var film = new SubtitleQuery(false, null, null, null, null, null, null, null, null, "Dune: Part Two", 2024);
            Assert(OpenSubtitlesApi.SearchQuery(film, "en") == "languages=en&type=movie&query=Dune%3A%20Part%20Two&year=2024&order_by=download_count", "Film without ids: " + OpenSubtitlesApi.SearchQuery(film, "en"));
            Assert(OpenSubtitlesApi.SearchQuery(film with { ImdbId = "tt15239678", HashOnly = true, Hash = "ab" }, "en") == "languages=en&moviehash=ab&moviehash_match=only&type=movie&imdb_id=15239678&order_by=download_count", "Film with an id: the name stays home");
            // No id known: the name goes with the fingerprint, which finds nothing alone for a file the service never saw; not when only that very file is wanted.
            Assert(OpenSubtitlesApi.SearchQuery(film with { Hash = "ab" }, "en") == "languages=en&moviehash=ab&type=movie&query=Dune%3A%20Part%20Two&year=2024&order_by=download_count", "Film without ids, its fingerprint known: " + OpenSubtitlesApi.SearchQuery(film with { Hash = "ab" }, "en"));
            Assert(OpenSubtitlesApi.SearchQuery(film with { Hash = "ab", HashOnly = true }, "en") == "languages=en&moviehash=ab&moviehash_match=only&type=movie&order_by=download_count", "This very file only: the name stays home");
            // Portuguese and Chinese only by their variants (« pt » and « zh » find nothing at OpenSubtitles), both at once.
            Assert(OpenSubtitlesApi.SearchQuery(film with { ImdbId = "tt15239678" }, "pt").StartsWith("languages=pt-br%2Cpt-pt&type=movie&", StringComparison.Ordinal)
                && OpenSubtitlesApi.SearchQuery(film with { ImdbId = "tt15239678" }, "zh").StartsWith("languages=zh-cn%2Czh-tw&type=movie&", StringComparison.Ordinal), "Variants: " + OpenSubtitlesApi.SearchQuery(film, "pt"));

            var calls = new List<string>(); var downloads = 0;
            HttpResponseMessage Answer(HttpRequestMessage request)
            {
                var path = request.RequestUri!.PathAndQuery;
                calls.Add($"{request.Method} {path} key={(request.Headers.TryGetValues("Api-Key", out var k) ? k.First() : "")} agent={string.Join(" ", request.Headers.UserAgent)} auth={request.Headers.Authorization}");
                if (path.StartsWith("/api/v1/subtitles?", StringComparison.Ordinal))
                    return JsonResponse(new
                    {
                        total_pages = 1,
                        data = new object[]
                        {
                            new { id = "1", attributes = new { language = "fr", release = "Dune.Part.Two.2024.1080p.WEB-DL.DDP5.1.H.264-FLUX", fps = 23.976, moviehash_match = true, download_count = 1234, from_trusted = true, hearing_impaired = false, machine_translated = false, ai_translated = false, ratings = 8.5, files = new[] { new { file_id = 9001, file_name = "Dune.Part.Two.2024.1080p.WEB-DL.DDP5.1.H.264-FLUX.fr.srt" } } } },
                            new { id = "2", attributes = new { language = "pt-BR", release = "x", fps = 0.0, download_count = 3, ai_translated = true, files = new[] { new { file_id = 9002, file_name = "x.srt" } } } },
                            new { id = "3", attributes = new { language = "fr", release = "sans fichier", files = Array.Empty<object>() } },
                        },
                    });
                if (path == "/api/v1/login") return JsonResponse(new { token = "jwt-1", user = new { allowed_downloads = 20 } });
                if (path == "/api/v1/download")
                    return ++downloads == 1 ? JsonResponse(new { link = "https://www.opensubtitles.com/download/abc/x.srt", remaining = 19, reset_time_utc = "2026-10-29T00:00:00Z" })
                        : new HttpResponseMessage((HttpStatusCode)406) { Content = new StringContent("""{"message":"You have downloaded your allowed 20 subtitles for 24h","remaining":0,"reset_time_utc":"2026-10-29T00:00:00Z"}""") };
                if (path == "/download/abc/x.srt") return new(HttpStatusCode.OK) { Content = new ByteArrayContent([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Srt)]) };
                return new(HttpStatusCode.NotFound);
            }
            using var http = new HttpClient(new Handler(request => Task.FromResult(Answer(request))));
            var api = new OpenSubtitlesApi(http, "key-1", "Mira v0.8.6", "963sasou", "secret");
            var found = await api.SearchAsync(film with { ImdbId = "tt15239678" }, "fr", default);
            Assert(found.Count == 2 && found[0] is { Id: "9001", Language: "fre", HashMatch: true, Trusted: true, Downloads: 1234, Fps: 23.976, MachineTranslated: false }, "First: " + found.FirstOrDefault());
            Assert(found[1] is { Language: "por", MachineTranslated: true, Fps: null }, "Second: " + found[1]);
            Assert(calls.All(x => x.Contains("key=key-1") && x.Contains("agent=Mira v0.8.6")) && !calls[0].Contains("Dune"), "Headers, and no name with an id: " + calls[0]);
            calls.Clear();
            var portuguese = await api.SearchAsync(film with { ImdbId = "tt15239678" }, "pt", default);
            Assert(calls.Count == 1 && calls[0].Contains("languages=pt-br%2Cpt-pt&", StringComparison.Ordinal) && portuguese.Any(x => x.Language == "por"), "Portuguese asked by its variants: " + string.Join("\n", calls));
            calls.Clear();
            var file = await api.FetchAsync("9001", null, null, default);
            Assert(Encoding.UTF8.GetString(file.Bytes).Contains("Ça va") && api.Quota is (19, { }), "Fetched, quota: " + api.Quota);
            Assert(calls.Any(x => x.StartsWith("POST /api/v1/login", StringComparison.Ordinal)) && calls.Any(x => x.StartsWith("POST /api/v1/download", StringComparison.Ordinal) && x.Contains("auth=Bearer jwt-1")), "Logged in, token sent: " + string.Join("\n", calls));
            // The temporary link gets neither the key nor the token: only what it needs.
            Assert(calls.Single(x => x.StartsWith("GET /download/", StringComparison.Ordinal)) is var file0 && file0.Contains("key= ") && file0.EndsWith("auth=", StringComparison.Ordinal), "Link: " + string.Join("\n", calls));
            try { await api.FetchAsync("9002", null, null, default); throw new Exception("No quota error"); }
            catch (SubtitleSourceException ex) { Assert(ex.Until == DateTimeOffset.Parse("2026-10-29T00:00:00Z") && ex.Message.Contains("20 subtitles"), "Quota: " + ex.Message); }
        });
        await Test("Sous-titres : une source en panne le dit, jamais « rien trouvé »", async () =>
        {
            var film = new SubtitleQuery(false, null, null, "tt15239678", null, null, null, null, null, "Dune: Part Two", 2024);
            async Task<SubtitleSourceException?> Said(SubtitleSource source)
            {
                try { await source.SearchAsync(film, "fr", default); return null; }
                catch (SubtitleSourceException ex) { return ex; }
            }
            Func<HttpResponseMessage> now = () => new(HttpStatusCode.OK); var asked = 0;
            using var http = new HttpClient(new Handler(_ => { asked++; return Task.FromResult(now()); }));
            HttpResponseMessage Says(int code, string body) => new((HttpStatusCode)code) { Content = new StringContent(body) };
            foreach (var source in new SubtitleSource[] { new OpenSubtitlesApi(http, "key", "Mira v0", null, null, "http://down-os.test/api/v1/"), new SubDlApi(http, "key", "Mira v0", "http://down-sd.test/api/v1/") })
            {
                // Down, then too many requests twice in a row (once: asked again by itself).
                now = () => Says(503, "<html>Service unavailable</html>");
                Assert(await Said(source) is { Refused: false, ThisTitle: false } down && down.Message.Contains("503", StringComparison.Ordinal), source.Name + ": down");
                now = () => { var many = Says(429, ""); many.Headers.RetryAfter = new(TimeSpan.Zero); return many; };
                asked = 0;
                Assert(await Said(source) is { Refused: false, ThisTitle: false } busy && busy.Message.Contains("429", StringComparison.Ordinal) && asked == 2, source.Name + ": too many requests, " + asked);
                now = () => Says(403, """{"message":"You cannot consume this service"}""");
                Assert(await Said(source) is { Refused: true }, source.Name + ": key refused");
                // The question itself refused: the service answers, only not for this title.
                now = () => Says(400, """{"message":"Not enough parameters"}""");
                Assert(await Said(source) is { Refused: false, ThisTitle: true }, source.Name + ": this title only");
                // An empty answer is a real « nothing ».
                now = () => Says(200, """{"status":true,"total_pages":0,"data":[],"subtitles":[]}""");
                Assert(await Said(source) is null, source.Name + ": nothing found");
            }
            // The first page came: what it says is kept when the next one fails.
            var page = 0;
            now = () => ++page == 1 ? JsonResponse(new { total_pages = 2, data = new[] { new { attributes = new { language = "fr", release = "Dune.Part.Two.2024", files = new[] { new { file_id = 1, file_name = "x.srt" } } } } } }) : Says(503, "");
            var first = await new OpenSubtitlesApi(http, "key", "Mira v0", null, null, "http://down-os.test/api/v1/").SearchAsync(film, "fr", default);
            Assert(first.Count == 1 && page == 2, "The first page kept: " + first.Count);
            // An archive cut short or not a zip after all: said as the source's failure (the next result is tried), never an error nothing expects.
            foreach (var broken in new[] { Zip(("Dune.srt", Srt))[..40], [0x50, 0x4B, 3, 4, 0, 0, 0, 0] })
            {
                now = () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(broken) };
                try { await new SubDlApi(http, "key", "Mira v0", "http://down-sd.test/api/v1/", "http://down-sd.test").FetchAsync("/subtitle/1.zip", null, null, default); throw new Exception("Broken archive taken"); }
                catch (SubtitleSourceException ex) { Assert(ex is { Until: null, Refused: false }, "Broken archive: " + ex.Message); }
            }
        });
        await Test("Sous-titres : SubDL, ce qui part, l'épisode gardé et l'archive d'une saison", async () =>
        {
            var episode = new SubtitleQuery(true, "0123456789abcdef", 1, null, null, "tt22248376", null, 2, 3, "Frieren", 2023);
            Assert(SubDlApi.SearchQuery(episode, "fr") == "languages=FR&type=tv&releases=1&subs_per_page=30&imdb_id=tt22248376&season_number=2&episode_number=3", "Episode: " + SubDlApi.SearchQuery(episode, "fr"));
            // Brazilian Portuguese and traditional Chinese under codes of their own, asked with the language.
            Assert(SubDlApi.SearchQuery(episode, "pt").StartsWith("languages=PT,BR_PT&type=tv&", StringComparison.Ordinal) && SubDlApi.SearchQuery(episode, "zh").StartsWith("languages=ZH,ZH_BG&type=tv&", StringComparison.Ordinal), "Variants: " + SubDlApi.SearchQuery(episode, "pt"));
            var brazilian = SubDlApi.Candidate(System.Text.Json.Nodes.JsonNode.Parse("""{"release_name":"Sousou.no.Frieren.S02E03.1080p.WEB-DL","language":"BR_PT","season":2,"episode":3,"url":"/subtitle/1-9.zip"}""")!.AsObject(), "pt", episode)!;
            // SubDL's address with a key in it: the key never goes into the result's id (every device sees it).
            var keyed = SubDlApi.Candidate(System.Text.Json.Nodes.JsonNode.Parse("""{"release_name":"Sousou.no.Frieren.S02E03.1080p.WEB-DL","season":2,"episode":3,"url":"/subtitle/1-9.zip?api_key=SECRET"}""")!.AsObject(), "fr", episode)!;
            Assert(keyed.Id == "/subtitle/1-9.zip", "Without its key: " + keyed.Id);
            var brazilianId = SubtitleIds.Make(SubtitleIds.SubDl, brazilian.Language, brazilian.Id);
            Assert(brazilian.Language == "por" && !brazilianId.Contains('_') && SubtitleIds.Parse(brazilianId) == (SubtitleIds.SubDl, "por", "/subtitle/1-9.zip"), "Brazilian Portuguese: " + brazilian.Language + " " + brazilianId);
            var calls = new List<string>();
            HttpResponseMessage Answer(HttpRequestMessage request)
            {
                var path = request.RequestUri!.PathAndQuery;
                calls.Add($"{request.Method} {request.RequestUri.Host}{path} agent={string.Join(" ", request.Headers.UserAgent)} key={(request.Headers.TryGetValues("X-API-Key", out var k) ? k.First() : System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["api_key"])}");
                if (path.StartsWith("/api/v1/subtitles?", StringComparison.Ordinal))
                    return JsonResponse(new
                    {
                        status = true,
                        subtitles = new object[]
                        {
                            new { release_name = "Sousou.no.Frieren.S02E03.1080p.WEB-DL.HEVC-ToonsHub", name = "SUBDL::frieren", lang = "french", language = "FR", season = 2, episode = 3, hi = false, full_season = false, url = "/subtitle/1-2.zip" },
                            new { release_name = "Sousou.no.Frieren.S02E04.1080p.WEB-DL.HEVC-ToonsHub", name = "x", language = "FR", season = 2, episode = 4, full_season = false, url = "/subtitle/1-3.zip" },
                            new { release_name = "Sousou.no.Frieren.S02.1080p.WEB-DL.HEVC-ToonsHub", name = "y", language = "FR", season = 2, episode = 0, full_season = true, url = "/subtitle/1-4.zip" },
                            new { release_name = "Sousou.no.Frieren.S01.1080p", name = "z", language = "FR", season = 1, full_season = true, url = "/subtitle/1-5.zip" },
                        },
                    });
                if (path == "/subtitle/1-4.zip") return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Zip(("Frieren.S02E02.srt", "a"), ("Frieren.S02E03.srt", Srt))) };
                return new(HttpStatusCode.NotFound);
            }
            using var http = new HttpClient(new Handler(request => Task.FromResult(Answer(request))));
            var api = new SubDlApi(http, "own-key", "Mira v0.8.6");
            var found = await api.SearchAsync(episode, "fr", default);
            Assert(found.Select(x => x.Id).SequenceEqual(["/subtitle/1-2.zip", "/subtitle/1-4.zip"]), "Episode 3 and the season 2 pack: " + string.Join(", ", found.Select(x => x.Id)));
            Assert(found[0] is { Source: "SubDL", Language: "fre", HashMatch: false } && found[0].ReleaseName.EndsWith("ToonsHub", StringComparison.Ordinal), "Candidate: " + found[0]);
            var file = await api.FetchAsync("/subtitle/1-4.zip", 2, 3, default);
            Assert(file.FileName == "Frieren.S02E03.srt" && Encoding.UTF8.GetString(file.Bytes) == Srt, "The episode from the pack: " + file.FileName);
            Assert(calls[0].EndsWith("agent=Mira v0.8.6 key=own-key", StringComparison.Ordinal) && calls[1].StartsWith("GET dl.subdl.com/subtitle/", StringComparison.Ordinal) && calls[1].EndsWith("agent=Mira v0.8.6 key=", StringComparison.Ordinal), "Hosts, key on the search only: " + string.Join("\n", calls));
            try { await api.FetchAsync("https://evil.example/x.zip", 2, 3, default); throw new Exception("Other host fetched"); }
            catch (SubtitleSourceException) { }
        });
        // The real services, only when asked (subtitles.yml, a runner that reaches them): one search and one download
        // of each, with Mira's own OpenSubtitles key; SubDL with the key in MIRA_SUBDL_KEY when there is one.
        if (Environment.GetEnvironmentVariable("MIRA_SUBTITLES_LIVE") == "1")
            await Test("Sous-titres : vraies sources, une recherche et un téléchargement", async () =>
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                var matrix = new SubtitleQuery(false, null, null, "tt0133093", "603", null, null, null, null, "The Matrix", 1999);
                var video = new VideoFacts("The.Matrix.1999.1080p.BluRay.x264-AMIABLE.mkv", TimeSpan.FromMinutes(136), 23.976, 1920, Year: 1999);
                var os = new OpenSubtitlesApi(http, OpenSubtitlesApi.MiraKey, "Mira v0.0.0-check");
                var found = await os.SearchAsync(matrix, "fr", default);
                var ranked = SubtitleMatch.Rank(video, found);
                Console.WriteLine($"      OpenSubtitles: {found.Count} candidates; best {ranked[0].Score} {ranked[0].Candidate.ReleaseName} ({string.Join(" · ", ranked[0].Reasons.Select(r => SubtitleMatch.Text(r)))})");
                Assert(found.Count > 5 && found.All(x => x.Language == "fre" && x.Id.All(char.IsAsciiDigit)) && found.Any(x => x.Fps is not null), "OpenSubtitles results: " + found.Count);
                var file = await os.FetchAsync(ranked[0].Candidate.Id, null, null, default);
                var cues = SubtitleText.Parse(SubtitleText.Decode(file.Bytes));
                var check = SubtitleMatch.Check(cues, video.Duration);
                Console.WriteLine($"      OpenSubtitles file: {file.FileName}, {cues.Count} lines, {check.Verdict}; quota {os.Quota}");
                Assert(cues.Count > 300 && check.Verdict == SubtitleCheckVerdict.Ok && os.Quota is { }, "OpenSubtitles file: " + check);
                // Portuguese and Chinese: OpenSubtitles finds nothing for « pt » or « zh », only for their variants.
                foreach (var (two, three) in new[] { ("pt", "por"), ("zh", "chi") })
                {
                    var variants = await os.SearchAsync(matrix, two, default);
                    Console.WriteLine($"      OpenSubtitles {two}: {variants.Count} candidates");
                    Assert(variants.Count > 0 && variants.All(x => x.Language == three), $"OpenSubtitles {two}: {variants.Count}");
                }
                if (Environment.GetEnvironmentVariable("MIRA_SUBDL_KEY") is { Length: > 0 } key)
                {
                    var sd = new SubDlApi(http, key, "Mira v0.0.0-check");
                    var series = new SubtitleQuery(true, null, null, null, null, "tt3581920", "100088", 1, 1, "The Last of Us", 2023);
                    var episodes = await sd.SearchAsync(series, "fr", default);
                    Console.WriteLine($"      SubDL: {episodes.Count} candidates, first {episodes.FirstOrDefault()?.ReleaseName}");
                    Assert(episodes.Count > 0, "SubDL results");
                    // A file SubDL lists can be gone: the first of three that comes.
                    var failures = new List<string>();
                    foreach (var candidate in episodes.Take(3))
                    {
                        try
                        {
                            var episodeFile = await sd.FetchAsync(candidate.Id, 1, 1, default);
                            var episodeCues = SubtitleText.Parse(SubtitleText.Decode(episodeFile.Bytes));
                            Console.WriteLine($"      SubDL file: {episodeFile.FileName}, {episodeCues.Count} lines");
                            Assert(episodeCues.Count > 100, "SubDL file");
                            failures.Clear(); break;
                        }
                        catch (SubtitleSourceException e) { failures.Add(e.Message); }
                    }
                    Assert(failures.Count == 0, "SubDL files: " + string.Join(" · ", failures));
                    // Portuguese with Brazilian Portuguese (« BR_PT »), Chinese with traditional Chinese (« ZH_BG »).
                    foreach (var (two, three) in new[] { ("pt", "por"), ("zh", "chi") })
                    {
                        var variants = await sd.SearchAsync(matrix, two, default);
                        Console.WriteLine($"      SubDL {two}: {variants.Count} candidates");
                        Assert(variants.Count > 0 && variants.All(x => x.Language == three && !SubtitleIds.Make(SubtitleIds.SubDl, x.Language, x.Id).Contains('_')), $"SubDL {two}: {string.Join(" ", variants.Select(x => x.Language))}");
                    }
                }
                else Console.WriteLine("      SubDL: no key (MIRA_SUBDL_KEY), not tried");
            });
        await Test("Sous-titres : file d'attente, essais espacés, abandon après un mois, gardée au redémarrage", () =>
        {
            var now = new DateTimeOffset(2026, 10, 28, 12, 0, 0, TimeSpan.Zero);
            var file = Path.Combine(run.Root, "Mira.subtitles-queue.json");
            var queue = new SubtitleQueue(file, () => now);
            queue.Add("a", "fre"); queue.Add("a", "eng"); queue.Add("b", "fre");
            now += TimeSpan.FromMinutes(1); queue.Add("a", "fre");
            Assert(queue.Count == 3 && queue.Due(10).Count == 0, "Nothing due before two minutes, no double");
            now += TimeSpan.FromMinutes(1);
            Assert(queue.Due(2).Select(x => x.ItemId + x.Language).SequenceEqual(["afre", "aeng"]) && queue.Due(10).Count == 3, "Due, the oldest first, at most asked");
            queue.Done("a", "eng");
            // Tries: +1 h, +6 h, +1 d, +3 d, +7 d, then every week until 30 days after the title arrived.
            var tries = new List<TimeSpan>();
            var arrived = now - TimeSpan.FromMinutes(2);
            while (queue.Retry("a", "fre"))
            {
                var wait = JsonNode.Parse(File.ReadAllText(file))!.AsArray().First(x => (string)x!["itemId"]! == "a")!;
                var at = DateTimeOffset.Parse((string)wait["next"]!, CultureInfo.InvariantCulture);
                tries.Add(at - now); now = at;
            }
            Assert(tries.Take(5).SequenceEqual(SubtitleQueue.Delays) && tries.Skip(5).All(x => x == SubtitleQueue.Week) && tries.Count == 7, "Delays: " + string.Join(", ", tries));
            Assert(now - arrived <= SubtitleQueue.GiveUpAfter && queue.Count == 1, "Given up within a month, the other title kept");
            Assert(SubtitleQueue.NextAttempt(arrived, 1, arrived + TimeSpan.FromDays(29.99)) is null && SubtitleQueue.NextAttempt(arrived, 1, arrived) == arrived + TimeSpan.FromHours(1), "Never past a month");
            // A quota spent: the try is not counted, the title keeps its place until the reset.
            var reset = now + TimeSpan.FromHours(5);
            queue.Postpone("b", "fre", reset);
            Assert(queue.Due(10).Count == 0, "Postponed");
            var again = new SubtitleQueue(file, () => reset);
            Assert(again.Count == 1 && again.Due(10) is [{ ItemId: "b", Attempts: 0 }], "Kept in its file, tries not counted");
            again.Add("c", "fre"); again.Forget("c"); again.Forget("b");
            Assert(again.Count == 0 && new SubtitleQueue(file).Count == 0, "Title gone");
            File.WriteAllText(file, "{ broken");
            Assert(new SubtitleQueue(file).Count == 0, "Broken file: empty queue");
            // A new title never waits behind the library asked for at once; too many titles, those of the library give way first.
            var order = new SubtitleQueue(null, () => now);
            Assert(order.AddBacklog(Enumerable.Range(0, 600).Select(i => ("old" + i, "fre"))) == 600, "The library waits");
            now += TimeSpan.FromMinutes(10); order.Add("new", "fre"); now += SubtitleQueue.FirstDelay;
            Assert(order.Due(3).Select(x => x.ItemId).SequenceEqual(["new", "old0", "old1"]), "The new episode first: " + string.Join(", ", order.Due(3).Select(x => x.ItemId)));
            var full = new SubtitleQueue(null, () => now);
            full.Add("early", "fre"); full.AddBacklog(Enumerable.Range(0, SubtitleQueue.Keep).Select(i => ("old" + i, "fre"))); full.Add("late", "fre");
            now += SubtitleQueue.FirstDelay;
            Assert(full.Count == SubtitleQueue.Keep + 2 && full.Due(3).Select(x => x.ItemId).SequenceEqual(["early", "late", "old0"]), "Full: " + string.Join(", ", full.Due(3).Select(x => x.ItemId)));
            // Full of new titles alone: the oldest gives way.
            var news = new SubtitleQueue(null, () => now);
            using (news.Hold()) for (var i = 0; i <= SubtitleQueue.Keep; i++) news.Add("n" + i, "fre");
            now += SubtitleQueue.FirstDelay;
            Assert(news.Count == SubtitleQueue.Keep && news.Due(1)[0].ItemId == "n1", "Nothing but new titles: " + news.Count);
            // A film's other version waits as the film does: asked for once with the backlog, again and again when new.
            var versions = new SubtitleQueue(null, () => now);
            versions.Add("v", "fre", backlog: true); versions.Add("w", "fre"); versions.Add("v", "fre");
            Assert(versions.Count == 2 && !versions.Retry("v", "fre") && versions.Retry("w", "fre") && versions.Count == 1, "Versions: once with the backlog, again when new");

            // A title Jellyfin never reads (no length, an episode without its number): waits, then given up a month after
            // it arrived, like any title, instead of « waiting » forever.
            var unread = new SubtitleQueue(null, () => now);
            unread.Add("x", "fre", backlog: true);
            var seen = now;
            Assert(unread.NotReady("x", "fre", now + TimeSpan.FromMinutes(10)) && unread.Count == 1 && unread.Due(10).Count == 0, "Not read yet: tried again later");
            now = seen + SubtitleQueue.GiveUpAfter;
            Assert(unread.NotReady("x", "fre", now + TimeSpan.FromMinutes(10)) is false && unread.Count == 0 && !unread.NotReady("y", "fre", now), "Never read within a month: given up");

            // Held (a whole library going through quickly): written once at the end, not once per title.
            var batch = Path.Combine(run.Root, "batch", "Mira.subtitles-queue.json");
            Directory.CreateDirectory(Path.GetDirectoryName(batch)!);
            var held = new SubtitleQueue(batch, () => now);
            held.Add("m", "fre"); held.Add("n", "fre"); held.Add("o", "fre");
            using (held.Hold())
            {
                held.Done("m", "fre"); held.Postpone("n", "fre", now + TimeSpan.FromHours(1));
                Assert(new SubtitleQueue(batch).Count == 3, "Not written while held");
                held.Flush();
                Assert(new SubtitleQueue(batch).Count == 2, "Written when flushed (a search's outcome)");
                held.Done("o", "fre");
            }
            Assert(new SubtitleQueue(batch).Count == 1 && held.Count == 1, "Written once released");
            held.Add("p", "fre");
            Assert(new SubtitleQueue(batch).Count == 2, "Written each time again");
            return Task.CompletedTask;
        });
        await Test("Sous-titres : une bibliothèque plus grande que la file passe en entier, une fois par langue, redémarrage compris", () =>
        {
            var now = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
            var folder = Path.Combine(run.Root, "large-library"); Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "Mira.subtitles-queue.json");
            var titles = Enumerable.Range(0, 7000).SelectMany(i => new[] { ("t" + i, "fre"), ("t" + i, "eng") }).ToList();
            var queue = new SubtitleQueue(file, () => now);
            Assert(queue.AddBacklog(titles) == 14000 && queue.Count == 14000, "Said as they are: " + queue.Count);
            Assert(queue.AddBacklog(titles) == 0 && queue.Count == 14000, "Pressed again: nothing twice");
            queue.Forget("t6000"); queue.Add("t6500", "fre"); queue.Add("tonight", "fre");
            Assert(queue.Count == 13999, "One gone (two languages), one arrived");
            var searched = new List<string>(); var restarted = false; now += SubtitleQueue.FirstDelay;
            while (queue.Due(200) is { Count: > 0 } due)
            {
                using (queue.Hold())
                    foreach (var wait in due)
                    {
                        searched.Add(wait.Language + wait.ItemId);
                        // Not read by Jellyfin yet: it waits, and must not hold back the rest of the library.
                        if (wait.ItemId == "t1") queue.NotReady(wait.ItemId, wait.Language, now + TimeSpan.FromDays(1)); else queue.Done(wait.ItemId, wait.Language);
                    }
                now += TimeSpan.FromMinutes(1);
                if (!restarted && searched.Count > 6000) { restarted = true; queue = new SubtitleQueue(file, () => now); }
            }
            Assert(searched[0] == "fretonight" || searched[1] == "fretonight", "The new ones first: " + searched[0]);
            Assert(restarted && searched.Count == searched.Distinct().Count() && titles.All(x => x.Item1 == "t6000" || searched.Contains(x.Item2 + x.Item1)), "Every title once: " + searched.Count);
            Assert(queue.Count == 2 && new SubtitleQueue(file, () => now).Count == 2, "The two of the unread title left: " + queue.Count);
            return Task.CompletedTask;
        });
        await Test("Sous-titres : la pause d'un quota épuisé finit quand un compte ou une source change, pas au moindre réglage", () =>
        {
            var now = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
            var config = new SubtitleConfig(null);
            config.Update(JsonNode.Parse("""{"enabled":true,"languages":["fre"]}""")!.AsObject());
            var pause = new SubtitlePause();
            Assert(!pause.Holds(now, config.Current) && pause.QuotaUntil(now, config.Current) is null, "Nothing to wait for");
            var reset = now + TimeSpan.FromHours(9);
            pause.Start(reset, config.Current, quota: true);
            Assert(pause.Holds(now, config.Current) && pause.QuotaUntil(now, config.Current) == reset, "Quota spent: until its reset");
            config.Update(JsonNode.Parse("""{"languages":["fre","eng"],"sync":false,"hearing":"avoid","machineTranslated":true}""")!.AsObject());
            Assert(pause.Holds(now, config.Current) && pause.QuotaUntil(now, config.Current) == reset, "Another setting: nobody asked again");
            Assert(!pause.Holds(reset, config.Current) && pause.QuotaUntil(reset, config.Current) is null, "Its time over");
            foreach (var change in new[] { """{"openSubtitles":{"username":"alex","password":"secret"}}""", """{"openSubtitles":{"password":"other"}}""", """{"openSubtitles":{"apiKey":"own"}}""", """{"subDl":{"enabled":true,"apiKey":"own"}}""", """{"openSubtitles":{"enabled":false}}""" })
            {
                pause.Start(reset, config.Current, quota: true);
                config.Update(JsonNode.Parse(change)!.AsObject());
                Assert(!pause.Holds(now, config.Current) && pause.QuotaUntil(now, config.Current) is null, "The sources changed: searched again at once, " + change);
            }
            pause.Start(now + TimeSpan.FromMinutes(10), config.Current, quota: false);
            Assert(pause.Holds(now, config.Current) && pause.QuotaUntil(now, config.Current) is null, "No source answered: a rest, not a quota");
            return Task.CompletedTask;
        });
        await Test("Sous-titres : réglages gardés par l'extension, secrets jamais renvoyés", () =>
        {
            var file = Path.Combine(run.Root, "Mira.subtitles.json");
            var config = new SubtitleConfig(file);
            config.Update(JsonNode.Parse("""{"enabled":true,"languages":["fre","eng","klingon","FRE"],"hearing":"avoid","openSubtitles":{"username":"963sasou","password":"secret","apiKey":""},"subDl":{"enabled":true,"apiKey":"own"}}""")!.AsObject());
            var shown = config.Public().ToJsonString();
            Assert(!shown.Contains("secret") && !shown.Contains("\"own\"") && shown.Contains("\"account\":\"963sasou\"") && shown.Contains("\"languages\":[\"fre\",\"eng\"]"), "Public: " + shown);
            Assert(new SubtitleConfig(file).Current is { Enabled: true, Hearing: "avoid", SubDl.ApiKey: "own", OpenSubtitles.Password: "secret" }, "Kept in the file");
            config.Update(JsonNode.Parse("""{"subDl":{"enabled":false},"openSubtitles":{"password":""}}""")!.AsObject());
            Assert(config.Current is { SubDl: { Enabled: false, ApiKey: "own" }, OpenSubtitles: { Password: "", Username: "963sasou" } }, "A secret not given is kept, given empty is cleared");
            Assert(config.Current.Preferences == new MatchPreferences(HearingPreference.Avoid, false), "Preferences");
            var journal = new SubtitleJournal(Path.Combine(run.Root, "journal.json"));
            for (var i = 0; i < SubtitleJournal.Keep + 5; i++) journal.Add(new SubtitleJournalEntry(DateTimeOffset.UnixEpoch.AddMinutes(i), "id", "Titre " + i, "fre", "none"));
            Assert(journal.Recent(2).Select(x => x.Name).SequenceEqual(["Titre 204", "Titre 203"]) && new SubtitleJournal(Path.Combine(run.Root, "journal.json")).Recent(500).Count == SubtitleJournal.Keep, "Journal");
            return Task.CompletedTask;
        });
    }

    private static byte[] Zip(params (string Name, string Text)[] files)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, true))
            foreach (var (name, text) in files)
            {
                using var stream = archive.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
        return memory.ToArray();
    }

    private static byte[] MemoryMarshalBytes(short[] samples) => System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();
}
