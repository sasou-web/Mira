using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Mira.Core;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

/// <summary>
/// A playback opening, as on Windows (MainWindow.HouseLights.cs there; times and curves in Core: <see cref="HouseLights"/>).
/// The picture, the title's name and the black are the player's own, over its video: from the title's own page, the player
/// opens under the window's pages until the page's words and veils have left the picture (<see cref="DetailPage.Lend"/>);
/// elsewhere over them, its black coming with the picture. The video's first picture then rises from black.
/// </summary>
public sealed partial class PlayerPage
{
    /// <summary>How long the last video of this session took to come, in ms: a quick one shows no name.</summary>
    private static double? s_lightsCame;
    private HouseLights? _lights;
    private DetailPage? _litPage;
    private Rect _litPlace;
    private int _lightsTurn, _darkTurn;
    /// <summary>It has opened a title already: the next one comes after it, from black.</summary>
    private bool _begun, _revealing;
    private Point? _lightsPointer;
    private TaskCompletionSource? _lightsAlone;
    private Task _darkened = Task.CompletedTask;
    private readonly Grid _lightsLayer = new() { IsHitTestVisible = false, IsVisible = false, ClipToBounds = true };
    private readonly Border _lightsBlack = new() { Background = Brushes.Black }, _dark = new() { Background = Brushes.Black, Opacity = 0, IsHitTestVisible = false };
    private readonly Canvas _lightsStage = new();
    private readonly Image _lightsPicture = new() { Stretch = Stretch.Fill, RenderTransformOrigin = RelativePoint.TopLeft };
    private readonly TextBlock _lightsTitle = new ClampedText { FontSize = 60, LineHeight = 64, FontWeight = FontWeight.ExtraBold, Foreground = Ui.Ink, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _lightsSubtitle = new() { FontSize = 18, FontWeight = FontWeight.Bold, Foreground = Ui.TextSecondary, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Border _lightsRunner = new() { Width = HouseLights.Runner, CornerRadius = new CornerRadius(1), Background = Ui.Ink, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border _lightsLine = new() { Width = HouseLights.Track, Height = 2, CornerRadius = new CornerRadius(1), ClipToBounds = true, Background = Ui.Hairline, Margin = new Thickness(0, 24, 0, 0) };
    private readonly StackPanel _lightsWords = new();
    private readonly MatrixTransform _lightsMove = new();
    private readonly TranslateTransform _lightsName = new(), _lightsRun = new();

    /// <summary>The page left still shows, under the player or over it: it is not put away yet (<see cref="MainWindow.CoverPages"/>).</summary>
    internal bool OverPage => _lights is { Alone: false, Start: not HouseLights.From.Player };
    /// <summary>For the self-check: the lights as they are, their clock moved by hand (<see cref="StepLights"/>), and the video's way out of black.</summary>
    internal HouseLights? LightsShown => _lights;
    internal static bool LightsHeld { get; set; }
    internal void StepLights(double ms)
    {
        for (; ms > 0 && _lights is { } lights; ms -= 10) { lights.Advance(Math.Min(10, ms)); LightsMoved(lights); }
    }
    internal bool RisesFromBlack => _revealing;
    internal string LightsText => $"{_lightsTitle.Text} · {_lightsSubtitle.Text?.Trim()}";

    private void BuildLights()
    {
        _lightsLine.Child = _lightsRunner; _lightsRunner.RenderTransform = _lightsRun;
        _lightsWords.Children.Add(_lightsTitle); _lightsWords.Children.Add(_lightsSubtitle); _lightsWords.Children.Add(_lightsLine); _lightsWords.RenderTransform = _lightsName;
        _lightsPicture.RenderTransform = _lightsMove; _lightsStage.Children.Add(_lightsPicture);
        _lightsLayer.Children.Add(_lightsBlack); _lightsLayer.Children.Add(_lightsStage); _lightsLayer.Children.Add(_lightsWords);
        _root.Children.Add(_lightsLayer); _root.Children.Add(_dark);
    }

    /// <summary>
    /// The lights go down on <paramref name="title"/>, if the person sees them: not in the mini-player nor in the small window,
    /// nor over « Can’t play this ». Called before the player takes its place in the window, then for each title after.
    /// </summary>
    internal void DimLights(MediaItem title)
    {
        EndLights();
        if (MacMotion.Reduced || _mini || _pip is not null || FailureShown || _shell.Away || _shell.WindowState == WindowState.Minimized || _shell.Session is not { } session) { ++_darkTurn; _dark.Opacity = 0; return; }
        if (!_begun) _litPage = _shell.LendPage(title, out _litPlace);
        IImage? picture = _litPage?.LitPicture; Task<Bitmap?>? asked = null;
        if (_litPage is null) { asked = session.Images.WaitingAsync(title); if (asked.IsCompletedSuccessfully) picture = asked.Result; }
        var lights = _lights = new HouseLights(_begun ? HouseLights.From.Player : _litPage is not null ? HouseLights.From.Page : HouseLights.From.Library, picture is not null, s_lightsCame < HouseLights.Quick);
        _lightsAlone = new(TaskCreationOptions.RunContinuationsAsynchronously); _lightsPointer = null; _revealing = false;
        _lightsPicture.Source = picture;
        TellLights(title, null);
        // No wide picture at all: its name alone, in the middle of the black.
        var card = picture is null && Artwork.Waiting(title) == Artwork.None;
        _lightsWords.HorizontalAlignment = card ? HorizontalAlignment.Center : HorizontalAlignment.Stretch; _lightsWords.VerticalAlignment = card ? VerticalAlignment.Center : VerticalAlignment.Bottom;
        _lightsWords.Margin = card ? new Thickness(64) : new Thickness(56 + MainWindow.RailWidth, 0, 64, 64);
        _lightsTitle.TextAlignment = _lightsSubtitle.TextAlignment = card ? TextAlignment.Center : TextAlignment.Left; _lightsLine.HorizontalAlignment = card ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        // The page left shows through the player until its black is whole.
        _root.Background = lights.Start == HouseLights.From.Library ? null : Brushes.Black;
        _lightsLayer.IsVisible = true; _skipHost.IsVisible = false; _spinner.Opacity = 0; HideBars();
        ShowLights(lights); ++_darkTurn; _dark.Opacity = 0;
        if (asked is { IsCompletedSuccessfully: false }) _ = LightPictureAsync(lights, asked);
        RunLights(lights);
    }
    /// <summary>What is about to play, once it is known (a series' episode, a part, the trailer before the film).</summary>
    private void TellLights(MediaItem title, string? line)
    {
        if (_lights is null) return;
        _lightsTitle.Text = title.DisplayTitle; line ??= PlayerText.Short(title);
        // A series: its episode comes with Jellyfin's answer, its room kept.
        _lightsSubtitle.Text = line.Length == 0 && title.Type == "Series" ? " " : line; _lightsSubtitle.IsVisible = _lightsSubtitle.Text.Length > 0;
    }
    private async Task LightPictureAsync(HouseLights lights, Task<Bitmap?> asked)
    {
        Bitmap? picture;
        try { picture = await asked; } catch (Exception ex) when (Errors.Expected(ex)) { return; }
        if (picture is null || _lights != lights) return;
        _lightsPicture.Source = picture; lights.PictureCame();
    }

    private void RunLights(HouseLights lights)
    {
        var turn = ++_lightsTurn; Stopwatch? clock = null; var then = 0.0;
        // A window put away draws no frame: the player does not wait for it.
        DispatcherTimer.RunOnce(() => { if (turn == _lightsTurn && !LightsHeld) LeavePage(); }, TimeSpan.FromMilliseconds(HouseLights.Left + 600));
        _shell.RequestAnimationFrame(Frame);
        void Frame(TimeSpan _)
        {
            if (turn != _lightsTurn || LightsHeld) return;
            if (clock is null) clock = Stopwatch.StartNew();
            else { var now = clock.Elapsed.TotalMilliseconds; lights.Advance(now - then); then = now; }
            LightsMoved(lights);
            _shell.RequestAnimationFrame(Frame);
        }
    }
    private void LightsMoved(HouseLights lights) { if (lights.Alone) LeavePage(); ShowLights(lights); }
    /// <summary>Nothing of the page left shows any more: put away, as under any player, and the video may come under the picture.</summary>
    private void LeavePage()
    {
        if (_lightsAlone is not { } alone) return;
        _lightsAlone = null; _root.Background = Brushes.Black;
        if (!_begun) { _shell.TakeBackPage(_litPage); _litPage = null; }
        _begun = true; _shell.CoverPages();
        alone.TrySetResult();
    }
    /// <summary>What shows at the clock's time.</summary>
    private void ShowLights(HouseLights lights)
    {
        var size = _shell.StageSize; double grown = lights.Grown;
        _lightsBlack.Opacity = lights.Black; _lightsPicture.Opacity = lights.Light;
        if (_litPage is { } page)
        {
            // Its picture sharpened meanwhile (a small one first, then the whole one).
            if (page.LitPicture is { } newer && !ReferenceEquals(newer, _lightsPicture.Source)) _lightsPicture.Source = newer;
        }
        if (!_begun) _shell.DimRail(lights.Frame);
        if (_lightsPicture.Source is { Size: { Width: > 0, Height: > 0 } of })
        {
            double Between(double from, double to) => from + (to - from) * grown;
            var place = lights.Start == HouseLights.From.Page ? new Rect(Between(_litPlace.X, 0), Between(_litPlace.Y, 0), Between(_litPlace.Width, size.Width), Between(_litPlace.Height, size.Height)) : new Rect(size);
            _lightsPicture.Width = of.Width; _lightsPicture.Height = of.Height;
            var scale = Math.Max(place.Width / of.Width, place.Height / of.Height) * lights.Zoom;
            _lightsMove.Matrix = new Matrix(scale, 0, 0, scale, place.X + (place.Width - of.Width * scale) / 2, place.Y + (place.Height - of.Height * scale) / 2);
            _lightsStage.Clip = new RectangleGeometry(place); _litPage?.Lend(lights, place.Translate(new Vector(-_litPlace.X, -_litPlace.Y)));
        }
        _lightsWords.Opacity = lights.Told; _lightsName.Y = lights.Lowered; _lightsLine.Opacity = lights.Line; _lightsRun.X = lights.Runs;
    }

    /// <summary>The video's first picture is there: the title's own goes to black, and the video rises from it.</summary>
    private async void RaiseVideo()
    {
        if (_lights is not { } lights || _revealing) return;
        _revealing = true; s_lightsCame = lights.Elapsed;
        await DarkenAsync(1, HouseLights.Out);
        // Reduced, stopped or replaced meanwhile: whoever did it goes on.
        if (_lights != lights) return;
        EndLights(); ShowControls(); _revealing = true;
        await DarkenAsync(0, HouseLights.Rise);
        _revealing = false;
    }
    private int _nextAsked;
    /// <summary>
    /// What plays goes to black, before the next title's picture comes out of it: its engine is let go only then (StopAsync).
    /// False: another title was asked for meanwhile, or the player closed.
    /// </summary>
    private async Task<bool> StopForNextAsync(bool completed = false)
    {
        var asked = ++_nextAsked;
        if (!MacMotion.Reduced && !_mini && _pip is null && !FailureShown && !_shell.Away && _dark.Opacity < 1)
        { HideBars(); _skipHost.IsVisible = false; _darkened = DarkenAsync(1, HouseLights.Out); }
        await StopAsync(completed); await _darkened;
        return asked == _nextAsked && ReferenceEquals(_shell.Player, this);
    }
    /// <summary>The black over the player, to <paramref name="to"/>; overtaken by another, it stops there.</summary>
    private async Task DarkenAsync(double to, int ms)
    {
        var turn = ++_darkTurn; var from = _dark.Opacity; var clock = Stopwatch.StartNew(); var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _shell.RequestAnimationFrame(Frame);
        // A window put away draws no frame.
        await Task.WhenAny(done.Task, Task.Delay(ms + 400));
        if (turn == _darkTurn) { ++_darkTurn; _dark.Opacity = to; }
        void Frame(TimeSpan _)
        {
            if (turn != _darkTurn) { done.TrySetResult(); return; }
            var part = Math.Min(1, clock.Elapsed.TotalMilliseconds / ms);
            _dark.Opacity = from + (to - from) * part * part * (3 - 2 * part);
            if (part >= 1) done.TrySetResult(); else _shell.RequestAnimationFrame(Frame);
        }
    }
    /// <summary>The lights gone at once, whatever they showed: the page and the player as they are under them.</summary>
    internal void EndLights()
    {
        if (_lights is null) return;
        LeavePage(); _lights = null; ++_lightsTurn; _revealing = false;
        _lightsLayer.IsVisible = false; _lightsPicture.Source = null; _spinner.Opacity = 1; _skipHost.IsVisible = !_mini && !FailureShown;
    }
    private void HideBars()
    {
        _hide.Stop(); _controlsShown = false; Cursor = Cursor.Default;
        _top.Opacity = _bottom.Opacity = 0; _top.IsHitTestVisible = _bottom.IsHitTestVisible = false;
    }
    /// <summary>While the video is waited for, only the way back shows, and once the pointer really moves: the player opens under it.</summary>
    private void LightsPointerMoved(Point at)
    {
        if (_lightsPointer is not { } first) { _lightsPointer = at; return; }
        if (_lightsAlone is not null || Math.Abs(at.X - first.X) + Math.Abs(at.Y - first.Y) < 3) return;
        _top.Opacity = 1; _top.IsHitTestVisible = true;
    }
}
