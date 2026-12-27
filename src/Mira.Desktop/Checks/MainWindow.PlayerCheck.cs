using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mira.Desktop.Services;

namespace Mira.Desktop;

public partial class MainWindow
{
    // Explicit integration fixture; only synthetic local media, a separate profile, and demo mode.
    private async Task RunPlayerCheckAsync()
    {
        if (Environment.GetEnvironmentVariable("MIRA_SOAK") == "night") { await RunNightAsync(); return; }
        var index = Array.IndexOf(_args, "--player-check"); var output = Path.GetFullPath(_args[index + 1]); Directory.CreateDirectory(output);
        var checks = new List<string>();
        void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); checks.Add("PASS " + message); }
        async Task Until(Func<bool> predicate)
        { var timer = Stopwatch.StartNew(); while (!predicate()) { if (timer.Elapsed.TotalSeconds > 8) throw new TimeoutException("Native player did not become ready."); await Task.Delay(50); } }
        try
        {
            FrameProbe.Forced = _args.Contains("--perf-probe");
            if (!_demo || _testMedia is null) throw new InvalidOperationException("Player checks require --demo and --test-media, with an isolated --data profile.");
            _settings.Volume = 0; _settings.AutoNext = false; _settings.AutoSkip = false; VolumeSlider.Value = 0;
            await PlayAsync(DemoLibrary.Items()[0]);
            Require(_lights is null || PlayerControls.Opacity == 0 && PlayerTransport.Opacity == 0 && PlayerHeader.Opacity == 0, "the first playback of all: no bar over the title's name");
            await Until(() => _loaded);
            Require(_mpv is not null && _videoHandle != IntPtr.Zero, "native video host loads the synthetic clip");
            await Until(() => !_videoWaits && _lights is null);
            checks.Add($"INFO black sheet over the window: {(Shade is null ? "not available here" : "available")}");
            var videoClass = new System.Text.StringBuilder(32); GetClassName(_videoHandle, videoClass, 32);
            Require(videoClass.ToString() == "MiraVideo", "the video's window is black behind mpv: no flash of light when a title starts");
            Require(PlayerLoading.Visibility == Visibility.Collapsed && System.Windows.Input.Mouse.OverrideCursor is null, "loading indicator and busy cursor clear once the first frame is ready");
            ShowPlayerControls(); HidePlayerControls();
            Require(!_controlsVisible && PlayerSurface.IsHitTestVisible && PlayerSurface.Cursor == System.Windows.Input.Cursors.None && !PlayerControls.IsHitTestVisible, "hidden controls keep a mouse-sensitive video surface and hide the cursor");
            // Shown again once drawn, however long this machine takes for it; then past the end of the hide it interrupted (240 ms).
            await Task.Delay(70); ShowPlayerControls(); await Until(() => PlayerControls.Opacity > .99); await Task.Delay(260);
            Require(_controlsVisible && PlayerControls.IsHitTestVisible && PlayerControls.Opacity > .99 && PlayerSurface.Cursor == System.Windows.Input.Cursors.Arrow, "mouse activity can interrupt the fade without a stale hide closing the controls (visible " + $"{_controlsVisible}, opacity {PlayerControls.Opacity:0.00}, cursor {PlayerSurface.Cursor})");
            await RunPlayerV044ChecksAsync(output, checks, Require);
            await RunPlayerBarChecksAsync(output, checks, Require);
            await RunPlayerCaptureChecksAsync(output, checks, Require);
            await RunPlayerMenuChecksAsync(output, checks, Require);
            _mpv!.Set("pause", "yes"); await Task.Delay(200);
            var engine = _mpv; var handle = _videoHandle;
            _mpv.Command("seek", "4", "absolute+exact"); await Task.Delay(240); _mpv.Poll();
            Require(Math.Abs(_mpv.Number("time-pos") - 4) < .3, "seek moves to four seconds");
            SetMiniPlayer(true); UpdateLayout(); await Task.Delay(150);
            Require(_miniPlayer && LibraryShell.IsVisible && PlayerShell.ActualWidth == MiniWidth && ReferenceEquals(engine, _mpv) && _videoHandle == handle, "mini-player preserves the video engine and exposes the library");
            await RunMiniPlayerChecksAsync(output, checks, Require, engine);
            _catalog.View = "library"; await NavigateLibraryAsync();
            Require(_miniPlayer && _playing && ReferenceEquals(engine, _mpv), "navigation keeps the mini-player alive");
            SetMiniPlayer(false); await Task.Delay(120);
            Require(!_miniPlayer && !LibraryShell.IsVisible && PlayerShell.ActualWidth > 900, "expanded player restores its full layout");
            SetVolumeReveal(true); UpdateLayout(); await Task.Delay(260);
            double Middle(FrameworkElement element) => InSurface(element, new Point(0, element.ActualHeight / 2)).Y;
            var volumeCenter = Middle(MuteButton);
            Require(Math.Abs(volumeCenter - Middle(VolumeSlider)) < 1 && Math.Abs(volumeCenter - Middle(PauseButton)) < 1 && Math.Abs(volumeCenter - Middle(PlayerMoreButton)) < 1 && Math.Abs(volumeCenter - Middle(FullscreenButton)) < 1,
                "play, volume, slider, menus and fullscreen share one vertical center");
            SetVolumeReveal(false);
            var playGlyph = FindVisual<Views.Icon>(PauseButton)!;
            Require(InSurface(playGlyph, new Point(0, playGlyph.ActualHeight)).Y <= PlayerSurface.Height - 20, "bottom controls stay inside the video with breathing room");
            var original = new Rect(Left, Top, Width, Height);
            ToggleFullscreen(); await Task.Delay(200);
            var pixels = _fullscreenWindow!.WindowPixels();
            var screen = CheckScreen();
            checks.Add($"INFO fullscreen rectangle {pixels}; logical size {ActualWidth} × {ActualHeight}");
            Require(_fullscreen && TitleBar.Visibility == Visibility.Collapsed && Math.Abs(pixels.Width - screen.Width) < 2 && Math.Abs(pixels.Height - screen.Height) < 2, "fullscreen uses the requested screen rectangle including its full height");
            Require(PlayerWindowChrome.Visibility == Visibility.Collapsed && Grid.GetRowSpan(PlayerShell) == 2 && ReferenceEquals(engine, _mpv) && _videoHandle == handle, "fullscreen retains the same full-height video host and hides window chrome");
            Require(!HasCaptionStyle() && WindowStyle == WindowStyle.None, "fullscreen drops the native caption style: no title bar or border can appear");
            ToggleFullscreen(); await Task.Delay(200);
            Require(!_fullscreen && Math.Abs(Width - original.Width) < 2 && Math.Abs(Height - original.Height) < 2 && !TitleBar.IsVisible && PlayerWindowChrome.Visibility == Visibility.Visible, "leaving fullscreen restores the prior window dimensions");
            Require(HasCaptionStyle() && WindowStyle == WindowStyle.SingleBorderWindow, "leaving fullscreen restores the caption style used by Windows animations");
            VolumeSlider.Value = 20;
            Mute_Click(this, new()); Require(_mpv.Flag("mute"), "mute control changes the native audio state");
            Mute_Click(this, new()); Require(!_mpv.Flag("mute"), "unmute restores the native audio state");
            VolumeSlider.Value = 0; Mute_Click(this, new());
            Require(!_mpv.Flag("mute") && Math.Abs(VolumeSlider.Value - 20) < .1, "unmuting zero volume restores the last audible level");
            VolumeSlider.Value = 150;
            Require(Math.Abs(_mpv.Level - 150) < .1 && Math.Abs(_mpv.Number("volume") - 100) < .1 && (_mpv.Get("af") ?? "").Contains(Mira.Core.VolumeBoost.Label) && VolumeText.Text == Mira.Core.Lang.Percent(150),
                "above 100 %, mpv stays at 100 and the boost filter adds the rest");
            // « Son de nuit »: its compressor at the head of the chain, before the boost, at once; gone again without touching the boost.
            var nightBefore = _settings.NightSound;
            NightSoundCheck.IsChecked = true; NightSound_Click(this, new());
            var chain = _mpv.Get("af") ?? "";
            Require(_mpv.NightSoundOn && chain.IndexOf(Mira.Core.NightSound.Label, StringComparison.Ordinal) is >= 0 and var night && night < chain.IndexOf(Mira.Core.VolumeBoost.Label, StringComparison.Ordinal) && _settings.NightSound,
                $"« Son de nuit » goes before the boost and is kept: af {chain}");
            NightSoundCheck.IsChecked = false; NightSound_Click(this, new());
            chain = _mpv.Get("af") ?? "";
            Require(!_mpv.NightSoundOn && !chain.Contains(Mira.Core.NightSound.Label, StringComparison.Ordinal) && chain.Contains(Mira.Core.VolumeBoost.Label, StringComparison.Ordinal), $"« Son de nuit » off leaves the boost: af {chain}");
            _settings.NightSound = nightBefore; TrySaveSettings();
            VolumeSlider.Value = 0;
            More_Click(this, new()); UpdateLayout(); await Task.Delay(100);
            Require(Math.Abs(_mpv.Number("speed", 1) - 1) < .001, "playback stays at 1×: the player has no speed choice");
            SubtitleDelay_Click(new Button { Tag = "0.5" }, new());
            Require(Math.Abs(_mpv.Number("sub-delay") - .5) < .001 && Equals(SubtitleDelayReset.Content, DelayLabel(.5)), "subtitle timing buttons reach mpv and show the new offset");
            SetAudioDelay(.2);
            Require(Math.Abs(_mpv.Number("audio-delay") - .2) < .001 && AudioDelaySeconds == .2, "Réglages → Sound delay reaches the video playing");
            SetAudioDelay(0);
            Require(Math.Abs(_mpv.Number("audio-delay")) < .001 && AudioDelaySeconds == 0, "sound delay back to none");
            // « Sortie audio »: channels and passthrough reach mpv while a video plays; an unplugged device leaves Windows' own.
            _settings.AudioChannels = "5.1,stereo"; _settings.AudioPassthrough = Mira.Core.AudioOutput.Hdmi; _settings.AudioDevice = "wasapi/{unplugged}";
            var plugged = _mpv.Audio(_settings);
            Require(!plugged && _mpv.Get("audio-device") == Mira.Core.AudioOutput.Default && (_mpv.Get("audio-channels") ?? "").StartsWith("5.1", StringComparison.Ordinal) && _mpv.Get("audio-spdif") == "ac3,eac3,dts-hd,truehd",
                $"« Sortie audio » reaches mpv: device {_mpv.Get("audio-device")}, channels {_mpv.Get("audio-channels")}, passthrough {_mpv.Get("audio-spdif")}");
            _settings.AudioChannels = Mira.Core.AudioOutput.AutoChannels; _settings.AudioPassthrough = Mira.Core.AudioOutput.Off; _settings.AudioDevice = Mira.Core.AudioOutput.Default;
            Require(_mpv.Audio(_settings) && _mpv.Get("audio-channels") == "auto-safe" && _mpv.Get("audio-spdif") == "", $"« Sortie audio » back to mpv's own: channels {_mpv.Get("audio-channels")}, passthrough “{_mpv.Get("audio-spdif")}”");
            checks.Add($"INFO audio devices on this PC: {_mpv.AudioDevices().Count}; output {AudioOutputInfo()}");
            await RunSoundTestCheckAsync(output, checks, Require, Until);
            // The runner's software rendering may drop frames and put the player on a lighter level: judged on the level it is on.
            Require((_mpv.Get("video-sync") == "display-resample") == (_picture != Mira.Core.PictureQuality.Standard) && (_mpv.Get("deband") == "yes") == (_picture != Mira.Core.PictureQuality.Standard), $"« Image » {_picture} (chosen {_settings.Picture}) reaches mpv: video-sync {_mpv.Get("video-sync")}, deband {_mpv.Get("deband")}");
            var panel = (FrameworkElement)PlayerOptionsPopup.Child;
            var dpi = VisualTreeHelper.GetDpi(PlayerShell);
            var panelPixels = new Size(panel.ActualWidth * dpi.DpiScaleX, panel.ActualHeight * dpi.DpiScaleY);
            var shellPixels = new Size(PlayerShell.ActualWidth * dpi.DpiScaleX, PlayerShell.ActualHeight * dpi.DpiScaleY);
            var placement = PlayerOptionsPopup.CustomPopupPlacementCallback(panelPixels, shellPixels, new())[0].Point;
            var moreRight = InSurface(PlayerMoreButton, new Point(PlayerMoreButton.ActualWidth, 0)).X * dpi.DpiScaleX;
            Require(Math.Abs(placement.X + panelPixels.Width - moreRight) < 1 && placement.Y >= 0 && placement.Y + panelPixels.Height < shellPixels.Height, "the ⋮ menu aligns on its button inside the player at current DPI");
            PlayerOptionsPopup.IsOpen = false;
            var messageSeen = false; _mpv.Message += message => { if (message == "mira-fullscreen") messageSeen = true; };
            // The command is routed by input.conf exactly as a native F key would be.
            _mpv.Command("keypress", "f"); await Until(() => messageSeen && _fullscreen);
            Require(messageSeen && _fullscreen, "native keyboard F reaches the application fullscreen action");
            _mpv.Command("keypress", "ESC"); await Until(() => !_fullscreen);
            Require(!_fullscreen, "native Escape exits fullscreen without stopping playback");
            await RunNextTitleChecksAsync(checks, Require, Until);
            ToggleFullscreen();
            await PlayAsync(DemoLibrary.Items()[1]); await Until(() => _loaded && _lights is null);
            _mpv!.Set("pause", "yes");
            Require(_fullscreen && TitleBar.Visibility == Visibility.Collapsed, "starting the next video preserves fullscreen");
            SetMiniPlayer(true);
            await PlayAsync(DemoLibrary.Items()[0], keepMini: true); await Until(() => _loaded);
            _mpv!.Set("pause", "yes");
            Require(_miniPlayer && !_fullscreen && LibraryShell.IsVisible, "next video preserves mini-player browsing mode");
            if (FrameProbe.Forced)
            {
                // Leaving the player, as a person does it: playing, then reduced; playing, then stopped (frames, work).
                SetMiniPlayer(false); _mpv!.Set("pause", "no"); await Task.Delay(1500);
                SetMiniPlayerSmoothly(true); await Task.Delay(2700); checks.Add("INFO transition " + FrameProbe.Last);
                Require(_miniPlayer && !_morphing && VideoContainer.IsVisible && PlayerShell.Opacity == 1, "reduced smoothly: the video in the mini-player");
                var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
                Require(Math.Abs(_mpv!.Number("osd-width") - MiniWidth * scale) < 3, $"mpv told the size it lands at, once ({_mpv.Get("osd-width")} px)");
                await ShowDetailsAsync(DemoLibrary.Items()[0]); await Task.Delay(300);
                SetMiniPlayerSmoothly(false); await Task.Delay(100);
                Require(_morphing && DetailOverlay.IsVisible, "expanding: the page stays under the growing video");
                await Task.Delay(2600); checks.Add("INFO transition " + FrameProbe.Last);
                Require(!_miniPlayer && !_morphing && VideoContainer.IsVisible && !LibraryShell.IsVisible && !DetailOverlay.IsVisible && PlayerShell.ActualWidth > 900, "expanded smoothly: the whole player back, the page under it hidden");
                Require(Math.Abs(_mpv!.Number("osd-width") - VideoContainer.ActualWidth * scale) < 3, $"mpv draws at the whole player's size ({_mpv.Get("osd-width")} px)");
                SetMiniPlayerSmoothly(true); await Task.Delay(800);
                Require(_miniPlayer && DetailOverlay.IsVisible, "reduced again: the title page opened in the mini-player is back, not the library under it");
                await CloseDetailsAsync(); SetMiniPlayerSmoothly(false); await Task.Delay(800);
                StopPlayer_Click(this, new()); await Task.Delay(2700); checks.Add("INFO transition " + FrameProbe.Last);
                Require(!_playing && _mpv is null && !_morphing && LibraryShell.IsVisible, "closed smoothly: the page back");
                // Esc twice in a row in couch mode (W2-2): the second Back while the first darkens left the sheet over everything.
                await PlayAsync(DemoLibrary.Items()[0]); await Until(() => _loaded && !_videoWaits && _lights is null); await Task.Delay(300);
                _ = LeavePlayerAsync(); await Task.Delay(60); _ = LeavePlayerAsync(); await Task.Delay(2700);
                Require(!_playing && !_morphing && LibraryShell.IsVisible && Shade is not { Over: true }, "Back twice in a row: the page back, no black sheet left over it");
                // Back at once while the title opens, out of couch mode (Dell, 2026-12-18): reduced before its first picture,
                // the opening's sheet lifted from the page, and never laid over it again when the picture comes.
                await PlayAsync(DemoLibrary.Items()[0]); var awaited = _videoWaits; SetMiniPlayerSmoothly(true); await Task.Delay(LiftMs + 200);
                Require(_miniPlayer && LibraryShell.IsVisible && Shade is not { Over: true }, $"reduced while the title opens: no black sheet over the page (first picture awaited {awaited})");
                await Until(() => _loaded && !_videoWaits && _lights is null);
                Require(Shade is not { Over: true }, "reduced while the title opens: its first picture lays no sheet over the page");
                StopPlayer_Click(this, new()); await Task.Delay(1200); await _engineReleased; await Task.Delay(300);
                await PlayAsync(DemoLibrary.Items()[0]); await Until(() => _loaded && !_videoWaits && _lights is null); SetMiniPlayerSmoothly(true); await Task.Delay(700);
                var watch = new VideoWatch(_videoHost!.Handle, new System.Windows.Interop.WindowInteropHelper(this).Handle);
                StopPlayer_Click(this, new()); await Task.Delay(1200); await _engineReleased; await Task.Delay(300); watch.Stop();
                Require(!_playing && _mpv is null && !_morphing && LibraryShell.IsVisible && !_miniPlayer, "the mini-player's ✕: it slides out, the page stays");
                Require(!_videoHost.PutBackShown, "the mini-player's ✕: its video is never put back at its place while Windows still shows it");
                Require(watch.Left && watch.CameBack == 0, $"the mini-player's ✕: once out of the window, its video never shows in it again (seen {watch.CameBack} times after leaving)");
                checks.Add("INFO the mini-player's place while ✕ closes it (brightness): " + watch.Story());
                await PlayAsync(DemoLibrary.Items()[0]); await Until(() => _loaded && !_videoWaits && _lights is null); ToggleFullscreen(); await Task.Delay(300);
                SetMiniPlayerSmoothly(true); await Task.Delay(1200);
                Require(_miniPlayer && !_fullscreen && !_morphing && PlayerShell.ActualWidth == MiniWidth, "out of full screen to the mini-player");
                await StopPlaybackAsync(); ReturnToLibrary();
                await PlayAsync(DemoLibrary.Items()[0]); await Until(() => _loaded && _lights is null); _mpv!.Set("pause", "yes"); SetMiniPlayer(true);
            }
            await RunPipChecksAsync(output, checks, Require, Until);
            // From the library, the keyboard alone: Esc never stops the film in the mini-player, X closes it and keeps the keyboard's place.
            await PlayAsync(DemoLibrary.Items()[0]); await Until(() => _loaded && !_videoWaits); SetMiniPlayer(true);
            // Paused: the clip is short, and must not end meanwhile on a slow runner.
            _mpv!.Set("pause", "yes");
            // Réglages still drawing when the whole player comes: it does not come back over the film once drawn.
            Settings_Click(this, new()); SetMiniPlayer(false); await Task.Delay(900);
            Require(_playing && !_miniPlayer && !SettingsOverlay.IsVisible, $"Settings still opening does not come over the whole player (playing {_playing}, mini-player {_miniPlayer}, Settings there {SettingsOverlay.IsVisible})");
            SetMiniPlayer(true); await Until(() => SettingsOverlay.IsVisible); await Task.Delay(400);
            await CloseSettingsAnimatedAsync();
            // Réglages left open for the whole player, something changed there: Réglages comes back with it, and closing it undoes nothing.
            var (autoNext, subtitleSize) = (_settings.AutoNext, _settings.SubtitleSize); var larger = subtitleSize + (subtitleSize < SubtitleSizeSlider.Maximum - 4 ? 4 : -4);
            Settings_Click(this, new()); await Task.Delay(400);
            var opened = SettingsOverlay.IsVisible; SetMiniPlayer(false);
            Require(opened && _playing && !_miniPlayer && !SettingsOverlay.IsVisible, $"the whole player takes the place of Settings (opened {opened}, playing {_playing}, mini-player {_miniPlayer}, Settings still there {SettingsOverlay.IsVisible})");
            _settings.AutoNext = !autoNext; _settings.SubtitleSize = larger;
            SetMiniPlayer(true); await Until(() => SettingsOverlay.IsVisible); await Task.Delay(400);
            Require(SettingsOverlay.IsVisible && AutoNextCheck.IsChecked == !autoNext && (int)SubtitleSizeSlider.Value == larger, $"Settings back after the player shows what was changed there (next episode {AutoNextCheck.IsChecked}, subtitles {SubtitleSizeSlider.Value:0} for {larger})");
            await CloseSettingsAnimatedAsync();
            Require(_settings.AutoNext == !autoNext && _settings.SubtitleSize == larger, $"Settings closed after the player undoes nothing changed there (next episode {_settings.AutoNext}, subtitles {_settings.SubtitleSize})");
            (_settings.AutoNext, _settings.SubtitleSize) = (autoNext, subtitleSize); TrySaveSettings();
            SearchNav.Focus(); var placed = SearchNav.IsKeyboardFocused;
            Press(Key.Escape); await Task.Delay(300); Require(_playing && _miniPlayer, "Esc in the library leaves the mini-player playing");
            Press(Key.X); await Until(() => !_playing && !_miniPlayer); await Task.Delay(500);
            Require(!_playing && !_miniPlayer && (!placed || SearchNav.IsKeyboardFocused), $"X closes the mini-player from the library, the keyboard's place kept (held {placed})");
            await StopPlaybackAsync(); ReturnToLibrary();
            Require(!_playing && _mpv is null && LibraryShell.IsVisible && !PlayerOverlayLayer.IsOpen, "stop releases mpv and closes player overlays");
            await _engineReleased;
            await RunHouseLightsChecksAsync(output, checks, Require, Until);
            // A title's page opened from its poster: here too, as CI does not run --visual-check.
            if (!Views.Motion.Reduced)
            {
                _catalog.View = "library"; await NavigateLibraryAsync(); await SettleVisualAsync();
                checks.AddRange(await CheckTitleOpeningAsync(output)); checks.AddRange(await CheckSidewaysAsync());
            }
            Require(Playback.MpvEngine.ShaderFolder() is { } shaders && Directory.EnumerateFiles(shaders).Any(), "mpv keeps its compiled shaders for the next playback");
            await RunColourChecksAsync(checks, Require);
            await RunPlayerSafetyChecksAsync(checks, Require);
            await RunCompletionChecksAsync(Require);
            await File.WriteAllLinesAsync(Path.Combine(output, "result.txt"), checks);
        }
        catch (Exception ex) { await File.WriteAllLinesAsync(Path.Combine(output, "result.txt"), checks.Append("FAIL " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace)); }
        finally { Close(); }
    }
}
