using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Mira.Core;
using Mira.Mac.Services;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The mini-player against the window's edge: left alone, it tucks itself away, a sliver showing; the pointer on it brings
    /// it out, then it goes back, each time a little past its place and back (<see cref="MiniSlide"/>); the pointer changing
    /// its mind on the way turns it round without a jump. With « Reduce motion » it is there at once. It is left tucked away.
    /// </summary>
    private static async Task MiniSlideAsync(MainWindow window, PlayerPage player, object? engine, string output, Action<bool, string, string> check)
    {
        const string what = "mini-lecteur : "; const double whole = MiniDock.Width + MiniDock.Gap;
        var pointerOn = false; player.DockForCheck(() => pointerOn);
        double Shown() => (player.Parent as Visual)?.Bounds.Width - player.TranslatePoint(new Point(0, 0), (Visual)player.Parent!)?.X ?? 0;
        var tucked = await Until(() => player.IsMiniTucked && Math.Abs(Shown() - MiniDock.Peek) < .01, 4);
        ScreenColour(Path.Combine(output, "08f-mini-tucked.png"));
        check(tucked && player.IsMini && ReferenceEquals(player.Engine, engine), what + "rangé tout seul contre le bord droit, un bout de la vidéo qui dépasse", $"{Shown():0.#} visibles");
        // The Mac runner leaves out motion: macOS's choice set aside, then put on.
        MacMotion.Override(reduced: false);
        // What shows of it at each frame of a slide; given again when the window stalled during the bounce (a busy runner).
        var (outMost, outEnd) = (0d, 0d); var (backLeast, backEnd) = (0d, 0d); var frames = 0;
        for (var turn = 0; turn < 3 && !(outMost > whole + 5 && backLeast < MiniDock.Peek - 5); turn++)
        {
            pointerOn = true; var seen = await Follow(); (outMost, outEnd, frames) = (seen.Max(), seen[^1], seen.Count);
            pointerOn = false; seen = await Follow(); (backLeast, backEnd) = (seen.Min(), seen[^1]);
        }
        check(Math.Abs(outEnd - whole) < .01 && outMost > whole + 5 && outMost < whole + MiniSlide.Past + 1, what + "sorti au survol, un peu trop loin puis à sa place", $"{outMost:0.#} puis {outEnd:0.#} visibles, {frames} images");
        check(Math.Abs(backEnd - MiniDock.Peek) < .01 && backLeast < MiniDock.Peek - 5 && backLeast > MiniDock.Peek - MiniSlide.Past - 1, what + "rangé de nouveau quand le pointeur part, un peu trop loin puis à sa place", $"{backLeast:0.#} puis {backEnd:0.#} visibles");
        pointerOn = true; await Until(() => !player.IsMiniTucked, 2); await Task.Delay(60); pointerOn = false;
        check(await Until(() => player.IsMiniTucked && Math.Abs(Shown() - MiniDock.Peek) < .01, 3), what + "demi-tour en route, rangé à sa place", $"{Shown():0.#} visibles");
        MacMotion.Override(reduced: true);
        pointerOn = true; var still = await Follow(); pointerOn = false; still.AddRange(await Follow());
        check(still.Contains(whole) && still[^1] == MiniDock.Peek && still.All(x => x is whole or MiniDock.Peek), what + "« Réduire les animations » : sorti et rangé d’un coup", $"{string.Join(" ", still.Distinct().Select(x => $"{x:0.#}"))} visibles");
        MacMotion.Override(null); player.DockForCheck(null);

        async Task<List<double>> Follow()
        {
            var seen = new List<double> { Shown() }; var clock = Stopwatch.StartNew(); var done = new TaskCompletionSource();
            void Look(TimeSpan _)
            {
                seen.Add(Shown());
                if (clock.ElapsedMilliseconds > MiniDock.Linger.TotalMilliseconds + MiniSlide.LongestMs + 200) done.TrySetResult(); else window.RequestAnimationFrame(Look);
            }
            window.RequestAnimationFrame(Look); await done.Task;
            return seen;
        }
    }
}
