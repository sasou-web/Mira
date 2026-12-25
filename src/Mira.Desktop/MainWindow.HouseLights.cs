using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// A playback opening (decision of 2026-12-23, mock-up « The lights go down »; times and curves in Core: HouseLights). The
// title's own page gives its picture, which fills the window under the page's words and veils while they go; elsewhere the
// page goes to black, then the title's picture rises from it. Over the player, whose video stays hidden until its first
// picture (VideoHost.Conceal): then the black sheet of the compositor covers both, and the video rises from it (RevealVideo).
public partial class MainWindow
{
    private HouseLights? _lights;
    private TaskCompletionSource? _lightsAlone;
    private TimeSpan? _lightsLast;
    private Point? _lightsAt;
    private bool _lightsTicking, _lightsPointer, _lightsLeaving;
    /// <summary>How long the last video of this session took to come, in ms: a quick one shows no name.</summary>
    private double? _lightsCame;
    /// <summary>The page of the title lent its picture: where it was in the window, and what of the page goes.</summary>
    private Rect _litPlace;
    private double _litMargin;
    private List<FrameworkElement>? _litWords;
    private Brush? _litBackground;
    private readonly MatrixTransform _lightsMove = new();
    private readonly RectangleGeometry _lightsCut = new();
    private readonly TranslateTransform _lightsName = new(), _lightsRun = new();
    /// <summary>The page's veils on its picture while it grows.</summary>
    private readonly MatrixTransform _lightsVeils = new();

    /// <summary>Something to dim, seen by the person: not in the background, nor over « Can’t play this », nor with the video in its own window.</summary>
    private bool CanDimLights => Shade is not null && _pip is null && !PlayerErrorShown && !_morphing && !(_demo && _testMedia is null) && IsVisible && WindowState != WindowState.Minimized;

    /// <summary>The lights go down on <paramref name="title"/>; the task ends once nothing of what was there shows any more: the player may come up.</summary>
    /// <param name="line">What its line says instead of the episode (its trailer, its part).</param>
    private (Task Alone, HouseLights Lights) DimLights(MediaItem title, string? line)
    {
        EndLights(); EndTitle(); EndSummary();
        if (!_playing) FrameProbe.Begin("playback opening", 4000);
        var player = PlayerShell.Visibility == Visibility.Visible && !_miniPlayer;
        var place = !player && DetailOverlay.Visibility == Visibility.Visible && _detail is { } shown && HouseLights.Owns(shown, title) && DetailBackdrop.Source is not null && DetailHero.ActualWidth > 0
            ? DetailPictures.TransformToVisual(Root).TransformBounds(new Rect(0, 0, DetailPictures.ActualWidth, Math.Max(1, DetailPictures.ActualHeight - DetailBackdrop.Margin.Bottom))) : default;
        var page = place.Bottom > 160;
        // The mini-player's video is a window of its own, over everything.
        if (!player) { if (_playing) QuietLastVideo(); ReadyPlayerSurface(); }
        var picture = page ? DetailBackdrop.Source : null; Task<BitmapSource?>? asked = null;
        if (!page && _demo) picture = DemoLibrary.Artwork(Math.Max(0, _catalog.Items.FindIndex(x => x.Id == title.Id)), true);
        else if (!page && _images is { } images) { asked = images.WaitingAsync(title); if (asked.IsCompletedSuccessfully) picture = asked.Result; }
        var lights = _lights = new HouseLights(player ? HouseLights.From.Player : page ? HouseLights.From.Page : HouseLights.From.Library, picture is not null, _lightsCame < HouseLights.Quick);
        _lightsAlone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); _lightsPointer = false; _lightsAt = null;
        LightsPicture.Source = picture; _litPlace = place;
        LightsTitle.Text = title.DisplayTitle; LightsSubtitle.Text = line ?? PlayerText.Short(title); LightsSubtitle.Visibility = LightsSubtitle.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // No wide picture at all: its name alone, in the middle of the black.
        var card = picture is null && (asked is null || Artwork.Waiting(title) == Artwork.None);
        LightsWords.VerticalAlignment = card ? VerticalAlignment.Center : VerticalAlignment.Bottom; LightsWords.Margin = card ? new Thickness(64) : new Thickness(DetailHeroText.Margin.Left, 0, 64, 64);
        LightsTitle.TextAlignment = LightsSubtitle.TextAlignment = card ? TextAlignment.Center : TextAlignment.Left; LightsLine.HorizontalAlignment = card ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        LightsLine.Width = HouseLights.Track; LightsRunner.Width = HouseLights.Runner;
        LightsPicture.RenderTransform = _lightsMove; LightsWords.RenderTransform = _lightsName; LightsRunner.RenderTransform = _lightsRun;
        if (page) LendPage();
        if (asked is { IsCompletedSuccessfully: false }) _ = LightPictureAsync(lights, asked);
        if (player) return (FromPlayerAsync(lights, _lightsAlone.Task), lights);
        RunLights(lights);
        return (AloneAsync(_lightsAlone.Task), lights);
    }
    /// <summary>The frames may stop (the window reduced meanwhile): the player never waits for them long.</summary>
    private static Task AloneAsync(Task alone) => Task.WhenAny(alone, Task.Delay(HouseLights.Left + 600));
    /// <summary>The next episode: the one before goes to black, sound included, and the picture rises from it.</summary>
    private async Task FromPlayerAsync(HouseLights lights, Task alone)
    {
        var shade = Shade!;
        // Given up at once (Échap), or the player closed: the black is theirs from then on, lifted by them alone.
        bool Taken() => _lights != lights || _lightsLeaving || _leavingPlayer || _closing;
        await shade.DarkenAsync(HouseLights.Out);
        if (Taken()) return;
        QuietLastVideo(); RunLights(lights);
        await ShownAsync();
        if (Taken()) return;
        _ = shade.LiftAsync(1);
        await AloneAsync(alone);
    }
    /// <summary>The title before no longer shows nor sounds; its engine, kept for the next one, gets its sound back with it (PrepareEngine).</summary>
    private void QuietLastVideo()
    {
        ClosePlayerPopups(keep: !_miniPlayer); _lightsPointer = false; SetPlayerLoading(false); _videoHost?.Conceal(true);
        if (_loaded && _mpv is { Opening: false } mpv) mpv.Set("mute", "yes");
    }
    private async Task LightPictureAsync(HouseLights lights, Task<BitmapSource?> asked)
    {
        BitmapSource? picture;
        try { picture = await asked; } catch (Exception ex) when (IsExpected(ex)) { return; }
        if (picture is null || _lights != lights) return;
        LightsPicture.Source = picture; lights.PictureCame();
    }

    /// <summary>The pointer really moves over the title's picture, the player up: the way back shows (SetPlayerPanels), its window made then.</summary>
    private void Lights_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_videoWaits || _lights is not { } lights || _lightsPointer) return;
        var point = e.GetPosition(Root);
        // WPF also says so when what is under a still pointer changes. Not before the picture is at rest: making the window freezes it.
        if (_lightsAt is not { } at || lights.Elapsed < HouseLights.Down) { _lightsAt = point; return; }
        if ((point - at).LengthSquared < 1) return;
        _lightsPointer = true; ShowPlayerControls();
    }
    private void RunLights(HouseLights lights)
    {
        _lightsLast = null; LightsOverlay.Visibility = Visibility.Visible;
        if (!_lightsTicking) { _lightsTicking = true; CompositionTarget.Rendering += LightsFrame; }
        ShowLights(lights);
    }
    private void LightsFrame(object? sender, EventArgs e)
    {
        if (_lights is not { } lights) return;
        // WPF may raise it more than once for one frame.
        if (e is not RenderingEventArgs { RenderingTime: var time } || time == _lightsLast) return;
        if (_lightsLast is { } last) lights.Advance((time - last).TotalMilliseconds);
        _lightsLast = time;
        if (lights.Done) { EndLights(); return; }
        if (lights.Alone) _lightsAlone?.TrySetResult();
        ShowLights(lights);
    }
    /// <summary>What shows at the clock's time.</summary>
    private void ShowLights(HouseLights lights)
    {
        double width = Root.ActualWidth, height = Root.ActualHeight, grown = lights.Grown;
        LightsBlack.Opacity = lights.Black; LightsPicture.Opacity = lights.Light;
        if (_litWords is { } words)
        {
            // Its picture sharpened meanwhile (a small one first, then the whole one).
            if (DetailBackdrop.Source is { } newer && !ReferenceEquals(newer, LightsPicture.Source)) LightsPicture.Source = newer;
            foreach (var word in words) word.Opacity = lights.Words;
            DetailVeils.Opacity = lights.Veils; DetailBack.Opacity = lights.Frame; DetailTopShade.Opacity = TopShade * lights.Veils;
        }
        NavigationRail.Opacity = TitleBar.Opacity = lights.Frame;
        if (LightsPicture.Source is { Width: > 0, Height: > 0 } picture)
        {
            var full = new Rect(0, 0, width, height); var place = lights.Start == HouseLights.From.Page ? Between(_litPlace, full, grown) : full;
            LightsPicture.Width = picture.Width; LightsPicture.Height = picture.Height;
            // Its top and left kept, as the page shows it; in the middle once it fills the window.
            var scale = Math.Max(place.Width / picture.Width, place.Height / picture.Height);
            var move = new Matrix(scale, 0, 0, scale, place.X + (place.Width - picture.Width * scale) / 2 * grown, place.Y);
            move.ScaleAt(lights.Zoom, lights.Zoom, width / 2, height / 2);
            _lightsMove.Matrix = move; _lightsCut.Rect = place; LightsStage.Clip = _lightsCut;
            // The veils stay on the picture as it grows, 2 px past it: below them it would show as a bright line.
            if (_litWords is not null) _lightsVeils.Matrix = new Matrix((place.Width + 4) / DetailVeils.ActualWidth, 0, 0, (place.Height + _litMargin + 4) / DetailVeils.ActualHeight, place.X - _litPlace.X - 2, place.Y - _litPlace.Y - 2);
        }
        LightsWords.Opacity = lights.Told; _lightsName.Y = lights.Lowered; LightsLine.Opacity = lights.Line; _lightsRun.X = lights.Runs;
    }

    /// <summary>The page over the lights, its picture and background gone: what stays of it is its words and their veils, which leave.</summary>
    private void LendPage()
    {
        _litWords = [.. TitleLines().Select(x => x.Line)];
        // One still fading in by itself (« My list ») would hold its own opacity.
        foreach (var word in _litWords) word.BeginAnimation(OpacityProperty, null);
        if (TitleRing is { } ring) _litWords.Add(ring);
        _litMargin = DetailBackdrop.Margin.Bottom; DetailHero.ClipToBounds = false; DetailVeils.RenderTransform = _lightsVeils;
        _litBackground = DetailOverlay.Background; DetailOverlay.Background = null; DetailPictures.Visibility = Visibility.Hidden;
        Panel.SetZIndex(DetailOverlay, Panel.GetZIndex(LightsOverlay) + 1); Panel.SetZIndex(NavigationRail, Panel.GetZIndex(LightsOverlay) + 2);
    }
    /// <summary>The page as it was, once it is put away (or given back).</summary>
    private void ReleaseLitPage()
    {
        if (_litWords is not { } words) return;
        _litWords = null; DetailHero.ClipToBounds = true; DetailVeils.RenderTransform = null; DetailOverlay.Background = _litBackground; DetailPictures.Visibility = Visibility.Visible;
        foreach (var word in words) word.ClearValue(OpacityProperty);
        DetailVeils.ClearValue(OpacityProperty); DetailBack.ClearValue(OpacityProperty); DetailTopShade.Opacity = TopShade;
        DetailOverlay.ClearValue(Panel.ZIndexProperty); NavigationRail.ClearValue(Panel.ZIndexProperty);
    }
    /// <summary>Given up before the player came: the lights come up again on the page.</summary>
    private void GiveLightsBack()
    {
        if (_lights is not { Closing: false } lights || _lightsLeaving) return;
        lights.Back(); _lightsAlone?.TrySetResult();
        // Not started, or its frames stopped: at once.
        if (!_lightsTicking || lights.Start == HouseLights.From.Player) EndLights();
    }
    /// <summary>Given up while the player was up already (the next episode): the library comes back from black.</summary>
    private async void LeaveLitPlayer()
    {
        var lights = _lights; _lightsLeaving = true;
        // « Next » pressed: the title before still plays, unseen. The player closes as it always does.
        if (_playing) { await LeavePlayerAsync(); return; }
        if (Shade is { } shade) await shade.DarkenAsync(DarkenMs);
        // Another title opens already: it goes on from the black.
        if (_lights is not null && _lights != lights) return;
        ReturnToLibrary(reveal: false); _ = Shade?.LiftAsync(LiftMs);
    }
    /// <summary>The playback stopped while its picture was waited for: to black, then what comes after rises from it.</summary>
    private async Task PutLightsOutAsync()
    {
        var lights = _lights; _videoWaits = false;
        // Closing the player darkens it, and lifts the sheet itself (ClosePlayerSmoothlyAsync).
        if (_morphing || _closing || Shade is not { } shade) { EndLights(); return; }
        await shade.DarkenAsync(HouseLights.Out);
        if (_lights != lights) return;
        EndLights(); _ = shade.LiftAsync(LiftMs);
    }
    /// <summary>The lights gone at once, whatever they showed: the page and the player as they are under them.</summary>
    private void EndLights()
    {
        if (_lights is null) return;
        _lights = null; _lightsLeaving = false; _lightsAlone?.TrySetResult(); _lightsAlone = null;
        if (_lightsTicking) { _lightsTicking = false; CompositionTarget.Rendering -= LightsFrame; }
        LightsOverlay.Visibility = Visibility.Collapsed; LightsPicture.Source = null; ReleaseLitPage();
        NavigationRail.ClearValue(OpacityProperty); TitleBar.ClearValue(OpacityProperty);
        if (!_videoWaits) _videoHost?.Conceal(false);
        // Given up before the player came: the controls' windows made for it go.
        if (!_playing) PlayerOverlayLayer.IsOpen = TransportLayer.IsOpen = false;
        // Only the way back showed: the whole bar comes with the video.
        if (_lightsPointer) { _lightsPointer = false; _controlsVisible = false; }
    }
}
