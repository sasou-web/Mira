using System.Globalization;
using System.IO;
using System.Windows.Controls;
using Mira.Core;
using Mira.Desktop.Playback;
using Mira.Desktop.Services;

namespace Mira.Desktop;

/// <summary>
/// The next title in the engine playing (smoothness lot 7): two titles back to back on one engine, what the first one left
/// on mpv put back, its end and its late events never the second one's; then the way every title opened before, with the
/// switch off and for an engine made otherwise. The time from one title's stop to the next one's first picture is said
/// for each (INFO), to compare them on the runner.
/// </summary>
public partial class MainWindow
{
    private async Task RunNextTitleChecksAsync(List<string> checks, Action<bool, string> require, Func<Func<bool>, Task> until)
    {
        var (first, second) = (DemoLibrary.Items()[0], DemoLibrary.Items()[1]);
        string Shown() => _nextTitleShown is { } shown ? string.Create(CultureInfo.InvariantCulture, $"{shown.Ms:0} ms, engine {(shown.Kept ? "kept" : "new")}") : "not measured";
        var index = Array.IndexOf(_args, "--track-media");
        var lines = index >= 0 && index + 1 < _args.Length ? Path.Combine(_args[index + 1], "lines.srt") : null;
        MpvEngine engine = null!;
        for (var attempt = 1; ; attempt++)
        {
            // A fresh engine, made as one would be now (the runner may have lightened the picture of the one playing).
            await StopPlaybackAsync(); ReturnToLibrary();
            await PlayAsync(first); await until(() => _loaded && _started && !_videoWaits);
            engine = _mpv!;
            // What a title leaves on mpv: an external subtitle chosen, its subtitle timing (and « Sync automatically »'s
            // speed), a group's catch-up, a loop; the audio delay is the person's, kept from one title to the next as before.
            if (lines is not null && File.Exists(lines)) { engine.Command("sub-add", lines, "select"); await until(() => engine.Get("sid") is not (null or "no" or "")); }
            SubtitleDelay_Click(new Button { Tag = "0.5" }, new());
            engine.Set("sub-speed", "1.2"); engine.Set("speed", "1.25"); engine.Set("loop-file", "inf");
            AudioDelay_Click(new Button { Tag = "0" }, new()); AudioDelay_Click(new Button { Tag = "0.1" }, new());
            // A seek just before: its playback-restart may come after the next title is asked for.
            engine.Command("seek", "6", "absolute");
            await PlayAsync(second); await until(() => _loaded && _started && _session.Item?.Id == second.Id);
            // Software rendering on a runner may lighten the picture while the first title plays: once more, at that level.
            if (attempt == 1 && _engineRefusal == "made otherwise: picture") { checks.Add("INFO next title: the picture was lightened meanwhile, tried again at " + _picture); continue; }
            break;
        }
        require(ReferenceEquals(engine, _mpv) && _engineRefusal is null, $"the next title goes into the engine playing (refusal: {_engineRefusal ?? "none"})");
        require(Math.Abs(engine.Number("sub-delay")) < .001 && Math.Abs(engine.Number("sub-speed", 1) - 1) < .001 && Math.Abs(engine.Number("speed", 1) - 1) < .001 && engine.Get("loop-file") == "no",
            $"what the title before left is put back: sub-delay {engine.Get("sub-delay")}, sub-speed {engine.Get("sub-speed")}, speed {engine.Get("speed")}, loop-file {engine.Get("loop-file")}");
        require(engine.Get("sid") is "no" or "" && engine.Tracks().All(t => t.Type != "sub"), $"its subtitles went with it: sid {engine.Get("sid")}, {engine.Tracks().Count(t => t.Type == "sub")} subtitle tracks");
        require(Math.Abs(engine.Number("audio-delay") - .1) < .001 && Math.Abs(_audioDelay - .1) < .001, $"the audio delay stays the person's, as with a new engine: {engine.Get("audio-delay")}");
        checks.Add("INFO next title in the engine playing: shown " + Shown());
        await Task.Delay(1500); engine.Poll();
        require(_playing && _skipEnds == 0 && _fileOpen && _session.Item?.Id == second.Id && _session.Failure is null && ReferenceEquals(engine, _mpv),
            "the end of the title before was counted, never this one's: it plays on");
        AudioDelay_Click(new Button { Tag = "0" }, new());

        // The switch off: a new engine, as every title before.
        EngineReuse.On = false;
        try
        {
            await PlayAsync(first); await until(() => _loaded && _started && _session.Item?.Id == first.Id);
            require(!ReferenceEquals(engine, _mpv) && _engineRefusal == "switched off" && _nextTitleShown is { Kept: false }, $"switched off: a new engine plays the next title ({_engineRefusal})");
            checks.Add("INFO next title with a new engine (switched off): shown " + Shown());
        }
        finally { EngineReuse.On = true; }
        // An engine made otherwise (here, hardware decoding changed in Réglages): a new engine too.
        var hardware = _settings.HardwareDecoding; engine = _mpv!;
        _settings.HardwareDecoding = !hardware;
        try
        {
            await PlayAsync(second); await until(() => _loaded && _started && _session.Item?.Id == second.Id);
            require(!ReferenceEquals(engine, _mpv) && _engineRefusal?.Contains("hardware decoding", StringComparison.Ordinal) == true, $"an engine made otherwise is never kept: {_engineRefusal}");
        }
        finally { _settings.HardwareDecoding = hardware; }
        // Back to an engine made with the settings, for the checks after.
        engine = _mpv!;
        await PlayAsync(first); await until(() => _loaded && _started && _session.Item?.Id == first.Id);
        require(!ReferenceEquals(engine, _mpv) && _mpv!.Made?.HardwareDecoding == hardware, "then a new engine, made with the settings again");
    }
}
