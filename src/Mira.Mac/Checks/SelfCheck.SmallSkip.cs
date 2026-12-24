using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The player's skip pill, small, in the mini-player and in picture in picture (Views/SmallSkip.cs): « Skip intro » goes
    /// past the opening, « Next episode · 8 » counts down with a cross that stops it, and it covers neither the seek bar nor
    /// the play button, down to the smallest window (<c>27-pill-*</c>). The window is left on Films.
    /// </summary>
    private static async Task SmallSkipAsync(MainWindow window, string output, Action<bool, string, string> check)
    {
        const string what = "petite pastille : ";
        window.Go("Movie");
        if (!await Until(() => window.Current is BrowsePage { IsShowing: true, Items.Count: > 2 }, 15) || window.Current is not BrowsePage films) { check(false, what + "des films", ""); return; }
        await window.PlayAsync(films.Items.First(x => x.Id == "movie-1"), fromStart: true); var player = window.Player!;
        await Until(() => player is { IsFileLoaded: true, LightsShown: null, RisesFromBlack: false }, 20);
        var next = new MediaItem { Id = "next-card-check", Type = "Episode", Name = "Happy Progress Day!", IndexNumber = 4, RunTimeTicks = TimeSpan.FromMinutes(40).Ticks };
        player.SetMini(true); await Task.Delay(500);
        var pill = player.MiniSkip;

        player.PassageForCheck(SkipKind.Intro, 40); await Task.Delay(400); Take("mini-intro");
        var from = player.Position;
        check(pill is { Shown: true, CanStay: false } && pill.Text is "Passer l’intro" or "Passer le générique" or "Skip intro", what + "« Passer l’intro » dans le mini-lecteur", $"« {pill.Text} »");
        check(Lifted() is { } above && Math.Abs(player.Engine!.Number("sub-pos") - above) < .5, what + "sous-titres au-dessus dans le mini-lecteur", $"sub-pos {player.Engine?.Number("sub-pos")}, attendu {Lifted()}");
        int? Lifted() => PictureInPicture.SubtitleLift(SmallSkip.Room, ((Control)player.MiniSkip.Parent!).Bounds.Height, SubtitleStyle.Height(window.Settings.SubtitleHeight));
        pill.Press(stay: false);
        check(await Until(() => player.Position > from + 35 && !pill.Shown, 8), what + "elle passe l’intro", $"{from:0.0} → {player.Position:0.0}");
        player.PassageForCheck(SkipKind.Outro, 40, next); await Task.Delay(1300); Take("mini-next");
        check(pill is { Shown: true, CanStay: true } && pill.Text.Contains(" · ", StringComparison.Ordinal), what + "le compte à rebours et sa croix", $"« {pill.Text} »");
        pill.Press(stay: true); await Task.Delay(300);
        check(pill is { Shown: true, CanStay: false } && !pill.Text.Contains('·') && player.Item?.Id == "movie-1", what + "la croix l’arrête, la pastille reste", $"« {pill.Text} »");
        player.PassageForCheck(null); await Task.Delay(200);
        check(!pill.Shown && Math.Abs(player.Engine!.Number("sub-pos") - SubtitleStyle.Height(window.Settings.SubtitleHeight)) < .5, what + "plus de passage, plus de pastille, les sous-titres à leur place", $"sub-pos {player.Engine?.Number("sub-pos")}");

        await player.EnterPipAsync(); await Task.Delay(500);
        if (player.Pip is not { } pip) { check(false, what + "l’image dans l’image", window.NoticeText ?? ""); await window.StopPlaybackAsync(); return; }
        pill = pip.SkipPill; pip.HideControlsNow(); player.PassageForCheck(SkipKind.Intro, 60); await Task.Delay(500);
        check(pill.Shown && !player.MiniSkip.Shown, what + "« Passer l’intro » dans l’image dans l’image", $"« {pill.Text} »"); TakePip("pip-intro");
        await Controls(); Clear("commandes montrées"); TakePip("pip-controls");
        player.PassageForCheck(SkipKind.Outro, 40, next); await Task.Delay(500); await Controls(); Clear("compte à rebours"); TakePip("pip-next");
        pill.Press(stay: true); await Task.Delay(200);
        if (pip.Placement() is { } placed && PipWindow.ScreensOf(pip) is { Count: > 0 } screens && PictureInPicture.ScreenOf(placed, screens) is { } screen)
        {
            var narrowest = PictureInPicture.Widths(screen, pip.Aspect).Minimum;
            pip.Place(placed with { Width = narrowest, Height = Math.Round(narrowest / pip.Aspect) }, screen);
            await Until(() => pip.Fit.Small, 3); player.PassageForCheck(SkipKind.Intro, 60); await Controls();
            Clear("la plus petite fenêtre"); TakePip("pip-small");
        }
        await window.StopPlaybackAsync(); window.Go("Movie"); await Task.Delay(400);

        // The controls in sight and settled. The pointer is not over the window here, so they leave 600 ms after they were last
        // shown: measured 600 ms after, they were gone one time out of many, and the pill down in their place (2026-12-24).
        async Task Controls() { for (var i = 0; i < 3; i++) { pip.ShowControls(); await Task.Delay(200); } }
        // The pill in the window, over no button of the controls that show.
        void Clear(string when)
        {
            Rect Place(Visual part) => new Rect(part.Bounds.Size).TransformToAABB(part.TransformToVisual(pip)!.Value);
            var mine = Place(pill);
            var over = pip.GetVisualDescendants().OfType<Control>().Where(x => x is Button or Mira.Mac.Playback.Timeline && !pill.IsVisualAncestorOf(x) && x.IsEffectivelyVisible && x.GetVisualAncestors().OfType<Control>().All(up => up.Opacity > 0) && Place(x).Intersects(mine)).Select(x => $"{x.GetType().Name} {Place(x)}").ToArray();
            var lift = PictureInPicture.SubtitleLift(pip.Covered, pip.VideoHeight, SubtitleStyle.Height(window.Settings.SubtitleHeight));
            check(lift is { } at && Math.Abs(player.Engine!.Number("sub-pos") - at) < .5, what + "sous-titres au-dessus, " + when, $"sub-pos {player.Engine?.Number("sub-pos")}, attendu {lift}");
            check(pill.Shown && over.Length == 0 && new Rect(pip.Bounds.Size).Contains(mine), what + "elle ne couvre aucune commande, " + when, $"{mine} dans {pip.Bounds.Size}, dessous : {string.Join(", ", over)}");
        }
        void Take(string name) => CaptureWindow(window, output, "27-pill-" + name);
        void TakePip(string name) => ScreenColour(Path.Combine(output, $"27-pill-{name}.png"));
    }
}
