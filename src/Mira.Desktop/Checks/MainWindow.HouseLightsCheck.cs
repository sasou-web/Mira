using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// A playback opening on the title's picture (MainWindow.HouseLights.cs), its clock moved by hand: from the title's page
    /// (its first frame is the page as it was, given up it is again), from another page, without a picture. Drawn at each
    /// instant (<c>26-lights-*</c>), for review. Then for real, with mpv: from the page, the next title, left, reduced and
    /// given up meanwhile; nothing of it stays over the video, the page or the library.
    /// </summary>
    private async Task RunHouseLightsChecksAsync(string output, List<string> checks, Action<bool, string> require, Func<Func<bool>, Task> until)
    {
        if (Shade is null || Motion.Reduced) { checks.Add("INFO the lights go down: not here (no compositor, or « Reduce motion »)"); return; }
        void Hold() { require(_lightsTicking, "the lights go down: they move"); _lightsTicking = false; CompositionTarget.Rendering -= LightsFrame; }
        void To(double ms) { for (; ms > 0 && _lights is { } x; ms -= 10) { x.Advance(Math.Min(10, ms)); if (x.Done) { EndLights(); return; } ShowLights(x); } }
        bool AtRest() => _lights is null && !LightsOverlay.IsVisible && _litWords is null && DetailPictures.Visibility == Visibility.Visible && DetailVeils.Opacity == 1 && DetailHeroText.Children.Cast<UIElement>().All(x => x.Opacity == 1)
            && DetailOverlay.Background is not null && NavigationRail.Opacity == 1 && TitleBar.Opacity == 1 && System.Windows.Controls.Panel.GetZIndex(DetailOverlay) == 0;
        var (film, next) = (DemoLibrary.Items()[0], DemoLibrary.Items()[1]);

        await StopPlaybackAsync(); ReturnToLibrary(); await CloseDetailsAsync(); await Task.Delay(400);
        // From the title's page, by hand.
        await ShowDetailsAsync(film); EndTitle(); await Task.Delay(600);
        var page = Pixels(); var (_, lights) = DimLights(film, null); Hold();
        require(lights.Start == HouseLights.From.Page, $"the lights go down from the title's page ({lights.Start})");
        var first = Different(page, Pixels()); require(first < 6000, $"the lights go down: the first frame is the page as it was ({first} pixels apart)");
        var at = 0;
        foreach (var moment in new[] { 60, 120, 180, 300, 420, 1100 }) { To(moment - at); at = moment; await CaptureAsync(output, $"26-lights-page-{moment:0000}"); }
        GiveLightsBack(); To(HouseLights.Return + 20);
        var back = Different(page, Pixels()); require(AtRest() && back < 400, $"the lights go down, given up: the page is back as it was ({back} pixels apart)");
        await CloseDetailsAsync(); await Task.Delay(300);

        // From another page, by hand; then a title with no wide picture.
        var library = Pixels(); (_, lights) = DimLights(film, null); Hold();
        require(lights.Start == HouseLights.From.Library && Different(library, Pixels()) < 400, $"the lights go down from the library as it was ({lights.Start})");
        at = 0; foreach (var moment in new[] { 90, 180, 300, 1100 }) { To(moment - at); at = moment; await CaptureAsync(output, $"26-lights-library-{moment:0000}"); }
        GiveLightsBack(); To(HouseLights.Return + 20); back = Different(library, Pixels()); require(AtRest() && back < 400, $"the lights go down, given up: the library is back as it was ({back} pixels apart)");

        // For real, from the page.
        await ShowDetailsAsync(film); EndTitle(); await Task.Delay(400);
        HeldThread held; var clock = Stopwatch.StartNew(); long up; bool waited;
        using (held = new HeldThread(Dispatcher)) { await PlayAsync(film); (up, waited) = (clock.ElapsedMilliseconds, _lights is not null); await RenderedAsync(3); }
        require(waited && LightsOverlay.IsVisible && PlayerShell.IsVisible && PlayerLoading.Visibility != Visibility.Visible, "the title's picture shows over the player until the video's first picture, and no spinner");
        await until(() => _loaded && !_videoWaits && Shade is not { Over: true });
        checks.Add($"INFO the lights go down: longest hold {held}");
        checks.Add($"INFO the lights go down: the player up in {up} ms, the video there after {_lightsCame:0} ms, whole in {clock.ElapsedMilliseconds} ms");
        require(AtRest() && _controlsVisible && PlayerTransport.Opacity > 0, "the video there: nothing of the title's picture stays, the bar comes with the video");
        // The next title, from the player.
        var opening = PlayAsync(next); require(_lights is { Start: HouseLights.From.Player }, "the next title: the lights are down from the player");
        await opening; checks.Add("INFO the lights go down from the page, step by step: " + FrameProbe.LastSteps);
        await until(() => _loaded && _started && !_videoWaits && Shade is not { Over: true } && _session.Item?.Id == next.Id);
        require(AtRest() && _mpv?.Flag("mute") == _muted, "the next title is there, its sound as it was");
        // Left while its picture is waited for: the page is back, no sheet over it.
        await PlayAsync(film); await LeavePlayerAsync(); await Task.Delay(LiftMs + 300);
        require(!_playing && AtRest() && LibraryShell.IsVisible && !PlayerShell.IsVisible && Shade is not { Over: true }, "left while the title opens: the page is back, nothing over it");
        // Échap while Jellyfin prepares the next title, the one before still playing unseen: it stops, and the page is back.
        async Task GiveUpAsync(MediaItem title, bool atOnce = false)
        {
            var (alone, _) = DimLights(title, null); if (atOnce) await Task.Delay(40); else await alone;
            using var asked = new CancellationTokenSource(); _playOpening = asked; _playOpeningCommitted = false;
            require(GoBack() && asked.IsCancellationRequested, "Esc while the next title opens gives it up"); _playOpening = null;
        }
        await _engineReleased; await PlayAsync(film); await until(() => _loaded && _started && !_videoWaits && Shade is not { Over: true });
        await GiveUpAsync(next); await until(() => !_playing && LibraryShell.IsVisible && Shade is not { Over: true });
        require(!_miniPlayer && AtRest() && !PlayerShell.IsVisible && !PlayerOverlayLayer.IsOpen, "given up from the player: the title before stopped, the page is back, nothing over it");
        // Right after « Next », the player still going to black: that black stays until the page is there.
        await _engineReleased; await PlayAsync(film); await until(() => _loaded && _started && !_videoWaits && Shade is not { Over: true });
        await GiveUpAsync(next, atOnce: true); var uncovered = false;
        for (var i = 0; i < 1000 && (_playing || !LibraryShell.IsVisible || Shade is { Over: true }); i++) { uncovered |= PlayerShell.IsVisible && Shade is not { Over: true }; await Task.Delay(5); }
        require(!uncovered && !_playing && AtRest() && LibraryShell.IsVisible && Shade is not { Over: true }, "given up right after « Next »: the title before never shows again");
        // Chosen over the mini-player, then given up: it goes on as it was.
        await _engineReleased; await PlayAsync(film); SetMiniPlayerSmoothly(true); await until(() => _loaded && _started && !_videoWaits && _miniPlayer && !_morphing); await Task.Delay(LiftMs + 200);
        await GiveUpAsync(next); await until(() => _lights is null);
        require(_playing && _miniPlayer && AtRest() && LibraryShell.IsVisible && _mpv?.Flag("mute") == _muted, "given up over the mini-player: it goes on, its sound as it was");
        await StopPlaybackAsync(); ReturnToLibrary();
        // Reduced meanwhile: the page, and the video in the mini-player.
        await _engineReleased; await PlayAsync(film); SetMiniPlayerSmoothly(true); await until(() => _loaded && !_videoWaits); await Task.Delay(LiftMs + 200);
        require(_miniPlayer && AtRest() && LibraryShell.IsVisible && Shade is not { Over: true }, "reduced while the title opens: the page is back, nothing over it");
        // Another title chosen from the page while the mini-player plays.
        await PlayAsync(next); await until(() => _loaded && _started && !_videoWaits && Shade is not { Over: true });
        require(!_miniPlayer && AtRest() && _mpv?.Flag("mute") == _muted, "chosen over the mini-player: the title plays in the player, nothing over it");
        await StopPlaybackAsync(); ReturnToLibrary(); await _engineReleased; await Task.Delay(300);
        require(AtRest() && LibraryShell.IsVisible && !PlayerShell.IsVisible, "stopped: the library is back");
        // Its file gone (a drive unplugged): « Can't play this » is over everything, its buttons under the pointer; from the
        // title's page, tried again, then for the next title from the player.
        bool Pressed(FrameworkElement button) => Root.InputHitTest(button.TransformToVisual(Root).Transform(new Point(button.ActualWidth / 2, button.ActualHeight / 2))) is DependencyObject under && button.IsAncestorOf(under);
        async Task FailedAsync(string from)
        {
            await until(() => PlayerErrorShown && PlayerErrorAction.IsEnabled && !_playing); await Task.Delay(LiftMs + 300);
            require(AtRest() && !_videoWaits && Shade is not { Over: true } && PlayerShell.IsVisible && Pressed(PlayerErrorAction) && Pressed(PlayerErrorBack), $"a title that cannot open, {from}: its error shows, both buttons can be pressed");
        }
        var media = _testMedia;
        try
        {
            _testMedia = System.IO.Path.Combine(output, "gone.mkv");
            await ShowDetailsAsync(film); EndTitle(); await Task.Delay(400);
            await PlayAsync(film); await FailedAsync("from its page"); await CaptureAsync(output, "26-lights-failed");
            PlayerErrorAction_Click(this, new()); await FailedAsync("tried again");
            _testMedia = media; PlayerErrorAction_Click(this, new()); await until(() => _loaded && _started && !_videoWaits && Shade is not { Over: true });
            require(!PlayerErrorShown && AtRest(), "its file back, « Try again » plays it");
            _testMedia = System.IO.Path.Combine(output, "gone.mkv"); await PlayAsync(next); await FailedAsync("after another one");
            PlayerErrorBack_Click(this, new()); await Task.Delay(300);
            require(AtRest() && LibraryShell.IsVisible && !PlayerShell.IsVisible, "« Back » from the error: the library is back");
        }
        finally { _testMedia = media; }
        await _engineReleased; await CloseDetailsAsync();
    }
}
