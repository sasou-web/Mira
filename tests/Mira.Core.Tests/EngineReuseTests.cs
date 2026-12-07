using System.Diagnostics;
using System.IO;
using Mira.Core;
using static TestSupport;

/// <summary>
/// Smoothness lot 7: the next title in the engine that played the one before, only when that engine is the one a new
/// engine would be (<see cref="EngineReuse"/>); then, with a real libmpv (MIRA_MPV, the Linux CI's), two files in a row
/// in one mpv: what the first one left put back, its late events told apart.
/// </summary>
internal static class EngineReuseTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Lecteur : le titre suivant garde mpv seulement s’il est fait comme un neuf, sinon un nouveau moteur (EngineReuse)", () =>
        {
            static EngineReuse.Signature Of(PlayerSettings settings, string picture = PictureQuality.Cinema, string library = "/mira/mpv/libmpv-2.dll", long window = 4242, string? extra = null) =>
                EngineReuse.Signature.Of(library, window, picture, settings, extra);
            var made = Of(new PlayerSettings());
            EngineReuse.Moment At(EngineReuse.Signature? wanted = null, bool playing = true, bool started = true, bool settled = true, bool knowsFiles = true, bool group = false, bool live = false, bool engine = true) =>
                new(playing, started, settled, knowsFiles, group, live, engine ? made : null, wanted ?? made);
            Assert(EngineReuse.On, "on by default");
            Assert(EngineReuse.Refusal(At()) is null, "a title playing, made as a new engine would be: kept");
            Assert(Of(new PlayerSettings()) == made, "the same settings in another object: the same signature");
            Assert(Of(new PlayerSettings(), extra: null) == Of(new PlayerSettings(), extra: ""), "no extra option is none");
            // Each moment that is not plainly « a title playing »: a new engine, as before.
            foreach (var (moment, reason) in new[] {
                (At(playing: false), "no title playing"), (At(engine: false), "no title playing"), (At(started: false), "the title before never showed a frame"),
                (At(settled: false), "the title before is being opened again or moved"), (At(group: true), "watching together"), (At(live: true), "Watch now"),
                (At(knowsFiles: false), "this mpv does not number its files") })
                Assert(EngineReuse.Refusal(moment) == reason, $"{reason}: {EngineReuse.Refusal(moment)}");
            // Each option an engine is made with: another value, another engine.
            foreach (var (change, name) in new (Action<PlayerSettings>, string)[] {
                (s => s.HardwareDecoding = false, "hardware decoding"), (s => s.AudioLanguage = "jpn", "languages"), (s => s.SubtitleLanguage = "eng", "languages"),
                (s => s.SubtitleSize = SubtitleStyle.DefaultSize + 10, "subtitles' look"), (s => s.SubtitleColor = SubtitleStyle.Yellow, "subtitles' look"),
                (s => s.AudioDevice = "wasapi/{headphones}", "audio output"), (s => s.AudioPassthrough = AudioOutput.Hdmi, "audio output"),
                (s => s.NightSound = true, "night sound") })
            {
                var settings = new PlayerSettings(); change(settings);
                var refusal = EngineReuse.Refusal(At(Of(settings)));
                Assert(refusal == "made otherwise: " + name, $"{name}: {refusal}");
            }
            Assert(EngineReuse.Refusal(At(Of(new PlayerSettings(), PictureQuality.Standard))) == "made otherwise: picture", "a lighter picture (this PC could not keep up): a new engine");
            Assert(EngineReuse.Refusal(At(Of(new PlayerSettings(), library: "/other/mpv-2.dll"))) == "made otherwise: library", "another library");
            Assert(EngineReuse.Refusal(At(Of(new PlayerSettings(), window: 7))) == "made otherwise: window", "another window");
            Assert(EngineReuse.Refusal(At(Of(new PlayerSettings(), extra: "shaders="))) == "made otherwise: other options", "another option of the app's");
            var both = new PlayerSettings { HardwareDecoding = false, NightSound = true };
            Assert(EngineReuse.Refusal(At(Of(both))) == "made otherwise: hardware decoding, night sound", "every difference named: " + EngineReuse.Refusal(At(Of(both))));
            // The volume is the engine's own (the slider), carried from one title to the next either way.
            Assert(Of(new PlayerSettings { Volume = 30 }) == made, "the volume is not part of it");
            EngineReuse.On = false;
            try { Assert(EngineReuse.Refusal(At()) == "switched off", "the switch: a new engine for every title, as before"); }
            finally { EngineReuse.On = true; }
            return Task.CompletedTask;
        });

        if (Environment.GetEnvironmentVariable("MIRA_MPV") is not { Length: > 0 } library || PlayerSafetyTests.Ffmpeg() is not { } ffmpeg) return;
        await Test("Lecteur : deux titres de suite dans le même vrai mpv, comme dans un neuf, les événements du premier mis à part (EngineReuse)", async () =>
        {
            var folder = Path.Combine(run.Root, "reuse"); Directory.CreateDirectory(folder);
            PlayerSafetyTests.MakeTrackMedia(ffmpeg, folder);
            var settings = new PlayerSettings();
            using var mpv = new PlayerSafetyTests.HeadlessMpv(library, settings);
            using var fresh = new PlayerSafetyTests.HeadlessMpv(library, settings);
            var seen = new List<string>();
            mpv.FileLoaded += () => seen.Add("loaded " + mpv.OfLastLoad);
            mpv.PlaybackRestarted += () => seen.Add("restart " + mpv.OfLastLoad);
            mpv.Ended += eof => seen.Add((eof ? "eof " : "ended ") + mpv.OfLastLoad);
            mpv.Error += _ => seen.Add("error " + mpv.OfLastLoad);
            var freshShown = false; fresh.PlaybackRestarted += () => freshShown = true;
            async Task Until(Func<bool> ready, string what)
            {
                var timer = Stopwatch.StartNew();
                while (!ready() && timer.Elapsed < TimeSpan.FromSeconds(20)) { mpv.Poll(); fresh.Poll(); await Task.Delay(20); }
                Assert(ready(), what + ": " + string.Join(", ", seen));
            }
            Assert(!mpv.KnowsFiles && mpv.OfLastLoad, "no file yet: nothing to tell apart");
            var (first, second) = (Path.Combine(folder, "bilingual.mkv"), Path.Combine(folder, "english.mkv"));
            mpv.Load(first, 0, paused: true);
            await Until(() => seen.Contains("restart True"), "the first title shown");
            Assert(mpv.KnowsFiles, "this mpv numbers its files (mpv 0.33 and later)");
            // What a title leaves on mpv: its second subtitles, « Sync automatically », a group's catch-up, a check's loop and
            // cache, the series' audio first, an https:// server's authorities, an external subtitle.
            foreach (var (name, value) in new[] { ("sid", "2"), ("sub-delay", "0.5"), ("sub-speed", "1.2"), ("speed", "1.5"), ("loop-file", "inf"), ("alang", "fre"),
                ("cache-secs", "5"), ("demuxer-max-bytes", "1000000"), ("tls-ca-file", Path.Combine(folder, "authorities.pem")), ("sub-visibility", "no") })
                Assert(mpv.Set(name, value), $"{name} set on the first title");
            var added = mpv.CommandAsync("sub-add", Path.Combine(folder, "lines.srt"), "select", "Extra", "eng");
            await Until(() => added.IsCompleted, "the external subtitle added");
            Assert(await added && mpv.Tracks().Count(t => t.Type == "sub") == 3, "three subtitles on the first title");
            // A seek just before the next title: the first one's late events come after the load.
            mpv.Command("seek", "1", "absolute");
            seen.Clear();
            Assert(mpv.ResetForNextTitle(), "every option put back");
            mpv.Load(second, .5);
            fresh.Load(second, .5);
            await Until(() => seen.Contains("restart True") && freshShown, "the second title shown, in both");
            Assert(seen.Count(e => e == "loaded True") == 1, "the second title loaded once: " + string.Join(", ", seen));
            Assert(seen.Contains("ended False") && seen.IndexOf("ended False") < seen.IndexOf("loaded True"), "the first one's end, before, told apart: " + string.Join(", ", seen));
            Assert(!seen.Any(e => e.StartsWith("eof", StringComparison.Ordinal) || e.StartsWith("error", StringComparison.Ordinal) || e == "ended True"),
                "replaced is neither an end nor a failure of the second: " + string.Join(", ", seen));
            Assert(mpv.Get("path") == second && mpv.KnowsFiles && mpv.OfLastLoad, "the second title playing: " + mpv.Get("path"));
            foreach (var name in MpvClient.TitleOptions.Concat(["aid", "sid", "start", "pause", "http-header-fields", "http-proxy"]))
                Assert(mpv.Get(name) == fresh.Get(name), $"{name} as in a new engine: {mpv.Get(name)} / {fresh.Get(name)}");
            Assert(mpv.Tracks().Count == fresh.Tracks().Count, $"the first one's external subtitle gone: {mpv.Tracks().Count} tracks / {fresh.Tracks().Count}");
            // Two titles asked for in a row, the first never shown: only the last one counts.
            seen.Clear();
            mpv.ResetForNextTitle(); mpv.Load(first, 0);
            mpv.ResetForNextTitle(); mpv.Load(second, 0, paused: true);
            await Until(() => seen.Contains("restart True"), "the last title asked for shown");
            await Task.Delay(300); mpv.Poll();
            Assert(seen.Count(e => e == "loaded True") == 1 && seen.Count(e => e == "restart True") == 1 && mpv.Get("path") == second,
                "only the last load's events count: " + string.Join(", ", seen));
        });
    }
}
