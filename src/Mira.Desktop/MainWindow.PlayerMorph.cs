using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Interop;
using Mira.Core;
using Mira.Desktop.Playback;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// The player going from one place to another. Reduced or expanded, the video's own window moves and resizes between the
/// two places, rounded on the way, and keeps playing: nothing to prepare, so the movement starts with the click, WPF has
/// nothing to draw while it runs, and mpv is never held up (a still of the picture, as the 0.9.2 moved, stops mpv's main
/// thread for as long as it takes: a blink at each end, and the sound starved). Entering and closing, a black sheet of
/// Windows' compositor fades over everything, the video included (<see cref="WindowShade"/>).
/// </summary>
public partial class MainWindow
{
    private const int MorphMs = 340, DarkenMs = 180, LiftMs = 320, DismissMs = 200, SpinnerAfterMs = 1200;
    private bool _morphing;
    private int _morphVersion;

    /// <summary>Reduces or expands the player as a person asks it: moving between the two places when it can.</summary>
    private async void SetMiniPlayerSmoothly(bool mini)
    {
        if (!_playing || _morphing || mini == _miniPlayer) return;
        // From « Image dans l’image », the video comes back in a window of its own: nothing to move between two places.
        if (_pip is not null) { ReturnFromPip(); return; }
        // Out of full screen the window itself changes: it does so under the black sheet.
        if (_fullscreen && Shade is { } shade && !PlayerErrorShown && !_morphing)
        {
            _morphing = true; ClosePlayerPopups();
            await shade.DarkenAsync(DarkenMs);
            _morphing = false; SetMiniPlayer(mini);
            await RenderedAsync(2);
            await shade.LiftAsync(LiftMs);
            return;
        }
        if (Motion.Reduced || _fullscreen || WindowState == WindowState.Minimized || PlayerErrorShown || !_loaded || _lights is not null)
        {
            FrameProbe.Note($"{(mini ? "reduce" : "expand")} without movement: reduced motion {Motion.Reduced}, fullscreen {_fullscreen}, error {PlayerErrorShown}, loaded {_loaded}");
            SetMiniPlayer(mini); return;
        }
        FrameProbe.Begin(mini ? "reduce" : "expand");
        var version = ++_morphVersion; _morphing = true; TakeOverMiniSlide();
        var host = _videoHost!; var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        // First: their layered windows would otherwise be drawn again, whole, with the new layout.
        ClosePlayerPopups();
        var fromRadius = _miniPlayer ? MiniRadius * dpi : 0d; var from = host.BeginMove();
        using (FrameProbe.Time("SetMiniPlayer")) SetMiniPlayer(mini);
        // Expanding: the page stays under the growing video until the video covers it.
        if (!mini) LibraryShell.Visibility = NavigationRail.Visibility = TitleBar.Visibility = Visibility.Visible;
        PlayerShell.Opacity = 0; PlayerShell.IsHitTestVisible = false; MiniFrame.Opacity = 0;
        using (FrameProbe.Time("layout")) UpdateLayout();
        var to = host.LaidOut ?? from;
        // Growing, mpv draws at the final size at once: the picture stays sharp, scaled down by Windows. Shrinking, it
        // goes on at the size it has until the video is nearly there (MoveVideoAsync).
        if (to.Width > from.Width) host.DrawAt(to.Size);
        // The page's first drawing, heavy on a 4K screen, would hold back the first frames of the movement: it is drawn
        // now, the video unmoved over it, and the clock starts after it.
        await RenderedAsync(3);
        if (version != _morphVersion) return;
        FrameProbe.Mark("moving");
        await MoveVideoAsync(host, from, to, fromRadius, mini ? MiniRadius * dpi : 0, MorphMs);
        if (version != _morphVersion) return;
        if (_playing && !_miniPlayer) { LibraryShell.Visibility = NavigationRail.Visibility = TitleBar.Visibility = Visibility.Collapsed; LeavePagesForPlayer(); }
        EndMorph();
        // The controls' windows come back with the next tick, the video settled; their panels with the pointer.
        if (_playing && _miniPlayer) Motion.Fade(MiniFrame, 1, 140, 0);
    }
    /// <summary>Moves the video's own window from one place to the other, sized and rounded on the way.</summary>
    /// <param name="leaving">Gathers speed instead of landing.</param>
    private Task MoveVideoAsync(VideoHost host, Rect from, Rect to, double fromRadius, double toRadius, int ms, bool leaving = false)
    {
        var version = _morphVersion; var steps = 0;
        var tell = !leaving && to.Width < from.Width;
        return StepVideoAsync(at =>
        {
            var t = Math.Min(1, at * 1000 / ms);
            var k = leaving ? t * t : Glide(t);
            static double Mix(double a, double b, double k) => a + (b - a) * k;
            host.Move(new Rect(Mix(from.X, to.X, k), Mix(from.Y, to.Y, k), Mix(from.Width, to.Width, k), Mix(from.Height, to.Height, k)), Mix(fromRadius, toRadius, k));
            // Nearly there: mpv takes the small size now, in the movement, rather than as it lands.
            if (tell && k > .85) { tell = false; host.DrawAt(to.Size); }
            ++steps;
            if (t < 1) return false;
            FrameProbe.Mark($"landed after {steps} steps"); return true;
        }, ms + 120, () => version == _morphVersion);
    }
    /// <summary>
    /// Moves the video's own window, a step at each frame of the screen (WPF's own frames come at 60 to 100 a second,
    /// unevenly, when it has nothing to draw), told the time the frame was composed rather than counted in frames: a late
    /// step shows it further on, never a slower movement, and the steps are even although the window's thread is not. WPF
    /// has nothing to draw meanwhile, and mpv goes on playing.
    /// </summary>
    /// <param name="step">Puts the window where it is so many seconds after the start; true once it is there.</param>
    /// <param name="longestMs">Whatever the screen does, a step at that time: the last, unless the slide was held up on its way.</param>
    /// <param name="live">While true, the movement goes on.</param>
    private Task StepVideoAsync(Func<double, bool> step, int longestMs, Func<bool> live)
    {
        var done = new TaskCompletionSource(); var clock = Stopwatch.StartNew(); long composed = 0; var queued = 0;
        void Step(double at) { if (!done.Task.IsCompleted && (!live() || step(at))) done.TrySetResult(); }
        Step(0);
        var pace = new Thread(() =>
        {
            while (!done.Task.IsCompleted)
            {
                var before = Stopwatch.GetTimestamp();
                VideoHost.AwaitScreen();
                // No composition to wait for (the screen off, a remote session): the clock alone.
                if (Stopwatch.GetElapsedTime(before).TotalMilliseconds < 1) Thread.Sleep(4);
                Interlocked.Exchange(ref composed, clock.Elapsed.Ticks);
                if (Interlocked.Exchange(ref queued, 1) == 0)
                    Dispatcher.BeginInvoke(() => { Interlocked.Exchange(ref queued, 0); Step(TimeSpan.FromTicks(Interlocked.Read(ref composed)).TotalSeconds); }, System.Windows.Threading.DispatcherPriority.Send);
            }
        });
        pace.IsBackground = true; pace.Priority = ThreadPriority.AboveNormal; pace.Name = "Mira video movement"; pace.Start();
        // Whatever the screen does, a step on time.
        _ = Task.Delay(longestMs).ContinueWith(_ => Dispatcher.BeginInvoke(() => Step(longestMs / 1000d)), TaskScheduler.Default);
        return done.Task;
    }
    /// <summary>
    /// A cubic Bézier (.4, 0, .2, 1): it gathers speed over the first frames and lands softly, without crawling: on the last
    /// pixels a window steps visibly. An ease-out from the first frame covered more than half the way in 80 ms: a jump.
    /// </summary>
    private static double Glide(double t)
    {
        static double Bezier(double a, double b, double s) => 3 * (1 - s) * (1 - s) * s * a + 3 * (1 - s) * s * s * b + s * s * s;
        double low = 0, high = 1;
        for (var i = 0; i < 14; i++) { var s = (low + high) / 2; if (Bezier(.4, .2, s) < t) low = s; else high = s; }
        return Bezier(0, 1, (low + high) / 2);
    }
    /// <summary>
    /// Closing the player. The whole player darkens to black, the page comes under the sheet with the progress just made,
    /// and the sheet lifts; the mini-player slides out of the window. mpv ends after the movement (its ending holds the
    /// interface's thread up while its window goes).
    /// </summary>
    private async Task<bool> ClosePlayerSmoothlyAsync()
    {
        var shade = _miniPlayer ? null : Shade;
        if (Motion.Reduced || PlayerShell.Visibility != Visibility.Visible || PlayerErrorShown || _mpv is not { } mpv || !_loaded && _lights is null || _morphing || !_miniPlayer && shade is null)
        {
            FrameProbe.Note($"close without movement: reduced motion {Motion.Reduced}, error {PlayerErrorShown}, loaded {_loaded}, moving {_morphing}, sheet {shade is not null}");
            return false;
        }
        var version = ++_morphVersion; _morphing = true; TakeOverMiniSlide();
        // Still opening, mpv would be waited for: nothing of it is heard or seen yet. Known as paused at once: the tick
        // took it for a press, and paused everyone watching together (Dell, 2026-12-25).
        if (_loaded) { mpv.Set("pause", "yes"); mpv.Set("mute", "yes"); _session.Paused = true; }
        ClosePlayerPopups();
        var moved = new TaskCompletionSource(); _releaseWhen = moved.Task;
        try
        {
            await (shade?.DarkenAsync(DarkenMs) ?? DismissMiniAsync());
            if (version != _morphVersion)
            {
                // Another departure ended the player meanwhile, with no movement of its own (analysis of 2026-12-17,
                // W2-2): the sheet is lifted here, or it stays black over the whole window. Another movement or the next
                // playback lifts it itself.
                if (shade is not null && !_morphing && PlayerShell.Visibility != Visibility.Visible) _ = shade.LiftAsync(LiftMs);
                return true;
            }
            // Out of the window or under the sheet: put away now, never seen again where it was (EndMorph puts it back there).
            _videoHost?.PutAway();
            await StopPlaybackAsync(); FrameProbe.Mark("stopped");
            // The page is there at once, under the sheet: no fade of its own.
            if (_returnToShelf && _shelfBox is not null) { ShelfOverlay.BeginAnimation(OpacityProperty, null); ShelfOverlay.Opacity = 1; ShelfOverlay.IsHitTestVisible = true; ShelfOverlay.Visibility = Visibility.Visible; }
            if (_returnToDetail is { } page && _detail?.Id == page.Id) { DetailOverlay.BeginAnimation(OpacityProperty, null); DetailOverlay.Opacity = 1; DetailOverlay.Visibility = Visibility.Visible; }
            using (FrameProbe.Time("ReturnToLibrary")) ReturnToLibrary(reveal: false);
            using (FrameProbe.Time("layout")) UpdateLayout();
            EndMorph();
            if (shade is not null) { await ShownAsync(); await shade.LiftAsync(LiftMs); }
            return true;
        }
        finally { _releaseWhen = Task.CompletedTask; moved.TrySetResult(); }
    }
    /// <summary>The mini-player leaves by the edge of the window it rests against.</summary>
    private Task DismissMiniAsync()
    {
        var host = _videoHost!; var scale = VisualTreeHelper.GetDpi(this).DpiScaleX; var from = host.BeginMove();
        PlayerShell.Opacity = 0; PlayerShell.IsHitTestVisible = false; Motion.Fade(MiniFrame, 0, DismissMs);
        var to = from; to.X = Root.ActualWidth * scale + 16;
        return MoveVideoAsync(host, from, to, MiniRadius * scale, MiniRadius * scale, DismissMs, leaving: true);
    }
    /// <summary>After <paramref name="frames"/> frames drawn by WPF.</summary>
    private static Task RenderedAsync(int frames)
    {
        var done = new TaskCompletionSource(); var seen = 0;
        void Frame(object? sender, EventArgs e) { if (++seen < frames) return; CompositionTarget.Rendering -= Frame; done.TrySetResult(); }
        CompositionTarget.Rendering += Frame;
        return done.Task;
    }
    /// <summary>
    /// What was just drawn is on the screen, before the sheet over it lifts: WPF's drawing thread and Windows' compositor are
    /// one or two frames behind (the title before showed once more after the black, Dell, 2026-12-24).
    /// </summary>
    private static Task ShownAsync() => Task.WhenAll(RenderedAsync(2), Task.Run(() => { VideoHost.AwaitScreen(); VideoHost.AwaitScreen(); }));
    /// <summary>Puts everything back as the player shows it.</summary>
    private void EndMorph()
    {
        _morphing = false; _videoHost?.EndMove();
        MiniFrame.BeginAnimation(OpacityProperty, null); MiniFrame.Opacity = 1;
        PlayerShell.BeginAnimation(OpacityProperty, null); PlayerShell.Opacity = 1; PlayerShell.IsHitTestVisible = true;
    }
    /// <summary>
    /// Windows' black sheet over this window, made at first use; null when animations are off or Windows has none. The only
    /// thing that fades over the video.
    /// </summary>
    private WindowShade? Shade
    {
        get
        {
            if (Motion.Reduced) return null;
            if (_shade is null && Layers is { } layers) _shade = new WindowShade(layers);
            return _shade;
        }
    }
    private WindowShade? _shade;
    /// <summary>Windows' compositor over this window, made at first use; null where Windows has none.</summary>
    private WindowLayers? Layers
    {
        get
        {
            if (!_layersMade) { _layersMade = true; _layers = WindowLayers.TryCreate(new WindowInteropHelper(this).Handle); }
            return _layers;
        }
    }
    private WindowLayers? _layers;
    private bool _layersMade;
    /// <summary>mpv draws the first picture of this title unseen: it comes up from black (<see cref="RevealVideo"/>).</summary>
    private bool _videoWaits;
    /// <summary>
    /// A playback opening under the black sheet, before the player is up (Jellyfin preparing the stream can take ten
    /// seconds): Échap gives it up (<see cref="GiveUpOpening"/>) rather than close the page hidden under the sheet.
    /// </summary>
    private CancellationTokenSource? _playOpening;
    /// <summary>The stream is open and mpv starting: the player comes up in a moment, Échap waits for it.</summary>
    private bool _playOpeningCommitted;
    /// <summary>
    /// A stream slow to open: the player's black and its spinner come under the sheet, which lifts, as on the Mac. Before,
    /// the window stayed black, nothing turning, until Jellyfin answered.
    /// </summary>
    /// <param name="left">The player's closings counted when this playback was decided: closed since (Back while Jellyfin
    /// still prepares the next title), the player never comes up again over the library.</param>
    private async Task ShowOpeningAsync(CancellationTokenSource opening, int left)
    {
        await Task.Delay(SpinnerAfterMs);
        if (_playOpening != opening || opening.IsCancellationRequested || _playing || _lights is not null || left != _playerLeft || Shade is not { } shade) return;
        // Another try from « Lecture impossible »: its « Trying again… » says it already.
        if (!PlayerErrorShown)
        {
            // The last picture of the title before would show there until the next one.
            _videoHost?.Conceal(true);
            PlayerShell.Visibility = Visibility.Visible; SetPlayerLoading(true);
            await RenderedAsync(2);
        }
        if (_playOpening == opening && !opening.IsCancellationRequested) await shade.LiftAsync(140);
    }
    /// <summary>Échap while a playback opens: Jellyfin is no longer waited for, and the page the person was on comes back.</summary>
    private void GiveUpOpening()
    {
        if (_playOpening is not { } opening || _playOpeningCommitted || opening.IsCancellationRequested) return;
        FrameProbe.Note("opening given up");
        _playerLeft++; opening.Cancel(); Mouse.OverrideCursor = null; SetPlayerLoading(false);
        // The group's title given up before it plays here: the others no longer wait for this PC, which told Jellyfin
        // « Buffering » as the title came (A5-4: 30 s at each jump on Jellyfin 12, for good on 10.x).
        if (InGroup && !(_playing && _session.Item?.Id == _groupQueue?.ItemId)) SetGroupAway(true);
        if (_lights is not null)
        {
            // Chosen over the mini-player: it goes on, with its sound.
            if (_playing && _miniPlayer) { if (_loaded && _mpv is { Opening: false } mpv) mpv.Set("mute", _muted ? "yes" : "no"); GiveLightsBack(); }
            else if (PlayerShell.Visibility == Visibility.Visible) LeaveLitPlayer();
            else GiveLightsBack();
            return;
        }
        // The player was showing (the next episode, another try): back to the library; else the page under the sheet.
        if (PlayerErrorShown || LibraryShell.Visibility != Visibility.Visible) { HidePlayerError(); ReturnToLibrary(reveal: false); }
        else PlayerShell.Visibility = Visibility.Collapsed;
        _videoHost?.Conceal(false);
        _ = Shade?.LiftAsync(LiftMs);
    }
    /// <summary>A start that takes longer than usual: the sheet goes, black on black, and the spinner shows.</summary>
    private async Task LiftForSpinnerAsync(int generation)
    {
        await Task.Delay(SpinnerAfterMs);
        if (_videoWaits && !_miniPlayer && generation == _playGeneration && Shade is { } shade) await shade.LiftAsync(140);
    }
    /// <summary>mpv's first picture is there: the video shows under the sheet, which lifts, and the controls with it.</summary>
    private async void RevealVideo()
    {
        if (!_videoWaits) return;
        _videoWaits = false;
        // In the mini-player the page shows around the picture: it simply arrives there, no sheet over the window.
        if (Shade is not { } shade || _miniPlayer) { _videoHost?.Conceal(false); ShowPlayerControls(); return; }
        // The title's picture goes to black first, and the video rises from it. Left or replaced meanwhile: whoever did it goes on; reduced, the page comes back.
        if (_lights is { } lights)
        {
            _lightsCame = lights.Elapsed; await shade.DarkenAsync(HouseLights.Out);
            if (_lights != lights) { if (_lights is null && !_morphing) _ = shade.LiftAsync(LiftMs); return; }
            if (_morphing) return;
            EndLights();
            // The controls' windows show now (ShowPlayerControls, below), in the black, the picture's last frame behind: nothing left
            // for WPF's drawing thread to finish first. Never long: the frames stop with the window reduced.
            await Task.WhenAny(RenderedAsync(2), Task.Delay(100));
            // Reduced in that very moment (Escape, I): nothing else lifts the sheet, which stayed black over the library and the video.
            if (_lights is null && _morphing && _miniPlayer) _ = shade.LiftAsync(LiftMs);
            if (_lights is not null || _morphing) return;
        }
        else await shade.CoverAsync();
        _videoHost?.Conceal(false);
        if (_playing) ShowPlayerControls();
        await shade.LiftAsync(LiftMs);
    }
}
