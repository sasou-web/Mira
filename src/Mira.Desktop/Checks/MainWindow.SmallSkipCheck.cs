using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Mira.Core;
using Mira.Desktop.Playback;
using Mira.Desktop.Services;
using Mira.Desktop.Views;
using Drawing = System.Drawing;

namespace Mira.Desktop;

/// <summary>
/// The player's skip pill, small, in the mini-player and in picture in picture (Views/SmallSkip.cs), as the Mac's own check
/// (SelfCheck.SmallSkip.cs): it skips, it counts down with a cross that stops it, and it covers nothing the pointer aims at.
/// </summary>
public partial class MainWindow
{
    private void PassageForCheck(SkipKind? kind, MediaItem? next = null)
    {
        var at = _session.Position; var end = kind == SkipKind.Outro ? Math.Max(_session.Duration, at + 20) : at + 20;
        _skips.Next = next; _skips.Segments = kind is { } passage ? [new(passage, Math.Max(0, at - 1), end)] : []; _skips.Active = null; _skips.Stay = false;
        UpdateSkip();
    }

    private async Task MiniSkipCheck(string output, MpvEngine engine, Action<bool, string> require)
    {
        // The title has just opened: its own chapters, read from mpv without waiting (FileLoaded), would take the place of
        // the passage given here, and the pill would then skip to the end of the clip's « Opening ». Not every clip has some.
        for (var i = 0; i < 40 && _skips.FileChapters.Count == 0; i++) await Task.Delay(50);
        var autoNext = _settings.AutoNext; _settings.AutoNext = true; var from = engine.Number("time-pos");
        ShowPlayerControls(); PassageForCheck(SkipKind.Intro); await Task.Delay(500);
        CaptureElement(output, "27-pill-mini-intro", PlayerSurface);
        require(MiniSkip is { Shown: true, CanStay: false } && !SkipButton.IsVisible && MiniSkip.Text.StartsWith("Passer", StringComparison.Ordinal), $"mini-player: the small pill offers « {MiniSkip.Text} »");
        var covered = SkipCovers(MiniSkip, PlayerSurface);
        require(covered.Length == 0, $"mini-player: the small pill covers none of its controls ({covered})");
        var above = PictureInPicture.SubtitleLift(MiniSkip.Room, PlayerSurface.ActualHeight, SubtitleStyle.Height(_settings.SubtitleHeight));
        require(above is { } lifted && Math.Abs(engine.Number("sub-pos") - lifted) < .5, $"mini-player: the subtitles above the small pill (sub-pos {engine.Number("sub-pos")} for {above})");
        MiniSkip.Press(stay: false); await Task.Delay(500);
        require(engine.Number("time-pos") > from + 15 && !MiniSkip.Shown, $"mini-player: the small pill skips the opening ({from:0.0} -> {engine.Number("time-pos"):0.0} s)");
        TryCommand("seek", from.ToString(CultureInfo.InvariantCulture), "absolute+exact"); HoldPosition(from); await Task.Delay(400);
        ShowPlayerControls(); PassageForCheck(SkipKind.Outro, DemoLibrary.Items()[1]); await Task.Delay(500);
        CaptureElement(output, "27-pill-mini-next", PlayerSurface); covered = SkipCovers(MiniSkip, PlayerSurface);
        require(MiniSkip is { Shown: true, CanStay: true } && MiniSkip.Text.StartsWith("Épisode suivant · ", StringComparison.Ordinal) && covered.Length == 0, $"mini-player: the countdown and its cross (« {MiniSkip.Text} », over {covered})");
        MiniSkip.Press(stay: true); await Task.Delay(300);
        require(_skips.Stay && MiniSkip is { Shown: true, CanStay: false, Text: "Épisode suivant" }, $"mini-player: the cross stops the countdown, the pill stays (« {MiniSkip.Text} »)");
        PassageForCheck(null); await Task.Delay(300); _settings.AutoNext = autoNext;
        require(!MiniSkip.Shown && Math.Abs(engine.Number("sub-pos") - SubtitleStyle.Height(_settings.SubtitleHeight)) < .5, "mini-player: out of the passage, no pill, the subtitles at their place");
    }

    private async Task PipSkipCheck(string output, PipWindow pip, IntPtr window, ScreenFit.Pixels usual, ScreenFit.Pixels smallest, Action<bool, string> require)
    {
        var autoNext = _settings.AutoNext; _settings.AutoNext = true;
        foreach (var (name, place, kind) in new[] { ("pip-intro", usual, SkipKind.Intro), ("pip-next", usual, SkipKind.Outro), ("pip-small", smallest, SkipKind.Intro) })
        {
            pip.Place(place, direct: true); await Task.Delay(400);
            pip.ShowControls(); PassageForCheck(kind, kind == SkipKind.Outro ? DemoLibrary.Items()[1] : null); await Task.Delay(500);
            using (var shown = CaptureWindow(window)) shown.Save(Path.Combine(output, $"27-pill-{name}.png"), Drawing.Imaging.ImageFormat.Png);
            var covered = SkipCovers(pip.SkipPill, (FrameworkElement)pip.Content); var lift = PictureInPicture.SubtitleLift(pip.Covered, pip.VideoHeight, SubtitleStyle.Height(_settings.SubtitleHeight));
            require(lift is { } at && Math.Abs(_mpv!.Number("sub-pos") - at) < .5, $"picture in picture: the subtitles above the small pill ({name}, sub-pos {_mpv!.Number("sub-pos")} for {lift})");
            require(pip.SkipPill.Shown && pip.SkipPill.CanStay == (kind == SkipKind.Outro) && !MiniSkip.Shown && covered.Length == 0, $"picture in picture: the small pill over none of its controls ({name}, « {pip.SkipPill.Text} », over {covered})");
        }
        PassageForCheck(null); await Task.Delay(300); _settings.AutoNext = autoNext;
        require(!pip.SkipPill.Shown, "picture in picture: out of the passage, no pill");
        pip.Place(usual, direct: true); await Task.Delay(400);
    }

    /// <summary>The buttons and seek bars that show under the pill, or the pill itself out of <paramref name="surface"/>.</summary>
    private static string SkipCovers(SmallSkip pill, FrameworkElement surface)
    {
        surface.UpdateLayout();
        Rect Place(FrameworkElement part) { var at = part.PointToScreen(new Point()); var end = part.PointToScreen(new Point(part.ActualWidth, part.ActualHeight)); return new Rect(at, end); }
        var mine = Place(pill); var found = new List<string>();
        if (!Rect.Inflate(Place(surface), 1, 1).Contains(mine)) found.Add($"out of its surface {mine}");
        Look(VisualTreeHelper.GetParent(pill)!, 1);
        return string.Join(", ", found);
        void Look(DependencyObject parent, double opacity)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                if (VisualTreeHelper.GetChild(parent, i) is not FrameworkElement { IsVisible: true } part || part == pill || part.Opacity * opacity < .05) continue;
                if (part is ButtonBase or RangeBase or Timeline && part.ActualWidth > 0) { var place = Place(part); place.Intersect(mine); if (place is { IsEmpty: false, Width: > 1, Height: > 1 }) found.Add($"{part.GetType().Name} {part.Name} {place}"); }
                else Look(part, part.Opacity * opacity);
            }
        }
    }
}
