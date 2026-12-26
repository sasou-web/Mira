using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Mira.Checks;
using Mira.Core;

namespace Mira.Desktop;

/// <summary>Local only (analysis): one long film played for hours, first untouched to its end, then with what people do.</summary>
public partial class MainWindow
{
    private async Task RunNightAsync()
    {
        var output = Path.GetFullPath(_args[Math.Max(Array.IndexOf(_args, "--smooth-check"), Array.IndexOf(_args, "--player-check")) + 1]); Directory.CreateDirectory(output);
        var log = Path.Combine(output, "night.txt"); File.WriteAllText(log, "");
        void Say(string line) => File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
        var hours = double.TryParse(Environment.GetEnvironmentVariable("MIRA_HOURS"), NumberStyles.Float, CultureInfo.InvariantCulture, out var h) ? h : 4.5;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Say("UNHANDLED " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => Say("UNOBSERVED " + e.Exception.Flatten().InnerException);
        // The interface held more than a second.
        var beat = Stopwatch.StartNew(); var worst = 0L; var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => { var held = beat.ElapsedMilliseconds; if (held > 2000) Say($"HELD {held} ms"); worst = Math.Max(worst, held); beat.Restart(); }; timer.Start();
        void Sample(string what)
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); using var p = Process.GetCurrentProcess(); var m = _mpv;
            Say(string.Create(CultureInfo.InvariantCulture, $"NIGHT {what} at={m?.Number("time-pos", -1) ?? -1:0} of={m?.Number("duration", -1) ?? -1:0} private={p.PrivateMemorySize64 / 1e6:0} working={p.WorkingSet64 / 1e6:0} managed={GC.GetTotalMemory(false) / 1e6:0.0} handles={p.HandleCount} threads={p.Threads.Count} cpu={p.TotalProcessorTime.TotalSeconds:0} dropped={m?.Get("frame-drop-count")}/{m?.Get("decoder-frame-drop-count")} avsync={m?.Get("avsync")} worst={worst}ms"));
            worst = 0;
        }
        async Task<bool> Until(Func<bool> test, double seconds) { for (var t = Stopwatch.StartNew(); !test(); await Task.Delay(50)) if (t.Elapsed.TotalSeconds > seconds) return false; return true; }
        try
        {
            if (Array.IndexOf(_args, "--data") < 0 || !_demo || _testMedia is null) throw new InvalidOperationException("--data, --demo and --test-media needed.");
            _settings.Volume = 0; _settings.AutoNext = false; _settings.AutoSkip = false; VolumeSlider.Value = 0;
            var title = Mira.Desktop.Services.DemoLibrary.Items()[0]; var clock = Stopwatch.StartNew(); var film = 0; var minute = 0; var gesture = 0;
            Sample("before");
            while (clock.Elapsed.TotalHours < hours)
            {
                film++; await PlayAsync(title, fromStart: true);
                if (!await Until(() => _loaded && !_videoWaits && _lights is null, 60)) { Say($"FAIL film {film} loaded {_loaded} waits {_videoWaits}"); break; }
                Say($"FILM {film} {_mpv?.Get("video-params/w")}x{_mpv?.Get("video-params/h")} {_mpv?.Get("video-params/gamma")} {_mpv?.Get("video-format")} decoded by {_mpv?.Get("hwdec-current")} on {_mpv?.Get("current-vo")} audio {_mpv?.Get("audio-codec-name")} {_mpv?.Get("audio-params/channels")} to {_mpv?.Get("current-ao")} tracks {_mpv?.Get("track-list/count")}");
                var before = -1d;
                while (_playing && clock.Elapsed.TotalHours < hours)
                {
                    for (var s = 0; s < 60 && _playing; s++) await Task.Delay(1000);
                    if (!_playing) break;
                    var at = _mpv?.Number("time-pos", -1) ?? -1;
                    if (_mpv?.Flag("pause") != true && before >= 0 && at - before is < 45 or > 75) Say(string.Create(CultureInfo.InvariantCulture, $"PACE {at - before:0.0} s of film in a minute, at {at:0}"));
                    before = at; minute++;
                    if (minute % 10 == 0) Sample($"minute {minute}");
                    // The first film is only watched.
                    if (film == 1 || minute % 4 != 0) continue;
                    before = -1;
                    switch (gesture++ % 8)
                    {
                        case 0: Say("seek forward"); SeekTo(at + 600); break;
                        case 1: Say("paused five minutes"); Pause_Click(this, new RoutedEventArgs()); await Task.Delay(TimeSpan.FromMinutes(5)); Pause_Click(this, new RoutedEventArgs()); break;
                        case 2: Say("fullscreen and back"); ToggleFullscreen(); await Task.Delay(20000); ToggleFullscreen(); break;
                        case 3: Say("mini player and back"); SetMiniPlayer(true); await Task.Delay(40000); SetMiniPlayer(false); break;
                        case 4: Say("audio 2, subtitles 1"); ChooseTrack("aid", "2"); ChooseTrack("sid", "1"); break;
                        case 5: Say("seek back"); SeekTo(Math.Max(0, at - 1200)); break;
                        case 6: Say("ten quick seeks"); for (var i = 0; i < 10; i++) { SeekRelative(10); await Task.Delay(200); } break;
                        default: Say("audio 1, subtitles off"); ChooseTrack("aid", "1"); ChooseTrack("sid", "no"); break;
                    }
                }
                Say($"FILM {film} over, playing {_playing}"); if (_playing) { await StopPlaybackAsync(); ReturnToLibrary(); }
                if (!await Until(() => !_playing && !_loaded, 15)) Say($"FAIL stop {film}: playing {_playing} loaded {_loaded}");
                await Task.Delay(5000); Sample($"after film {film}");
            }
            Say("NIGHT END");
        }
        catch (Exception ex) { Say("FAIL " + ex); Environment.ExitCode = 1; }
        finally { timer.Stop(); Close(); }
    }
}
