using System.Diagnostics;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// The rail as a hurried hand uses it (ogsas, 2026-12-25: « too laggy when we go from tab to tab or scroll fast »), what
    /// --smooth-check did not measure: its pages one click after the other, slowly then before each has landed, the wheel
    /// turned as soon as a page is chosen, and the wheel flicked (a burst of notches, a pause, another).
    /// </summary>
    private async Task MeasureNavigationAsync(Func<string, Func<Task>, ScrollViewer?, Task> measure, Action<string> note)
    {
        string[] pages = ["home", "Movie", "Series", "library"];
        // Each page seen once first: a page found again is the everyday case.
        foreach (var page in pages) { await GoToPageAsync(page); await Task.Delay(900); }
        await measure("Onglets : un par un", () => ClicksAsync([.. Enumerable.Range(0, 12).Select(i => pages[i % 4])], 900, note), null);
        await measure("Onglets : vite", () => ClicksAsync([.. Enumerable.Range(0, 24).Select(i => pages[i % 4])], 250, note), null);
        await measure("Onglets : très vite", () => ClicksAsync([.. Enumerable.Range(0, 24).Select(i => pages[i % 4])], 120, note), null);
        await Task.Delay(1200);
        await measure("Onglets puis molette aussitôt", async () =>
        {
            foreach (var page in (string[])["Movie", "Series", "home", "Movie", "Series", "home"])
            {
                var going = GoToPageAsync(page); SmoothScroll.Jump(LibraryScroll);
                await Task.Delay(60); await WheelAsync(LibraryScroll, 10, 30, down: true); await going;
            }
        }, LibraryScroll);
        await GoToPageAsync("Movie"); SmoothScroll.Jump(LibraryScroll); await Task.Delay(1000);
        await measure("Films : gestes vifs vers le bas", () => FlicksAsync(down: true), LibraryScroll);
        await measure("Films : gestes vifs vers le haut", () => FlicksAsync(down: false), LibraryScroll);
        await GoToPageAsync("home"); SmoothScroll.Jump(LibraryScroll); await Task.Delay(1000);
        await measure("Accueil : gestes vifs vers le bas", () => FlicksAsync(down: true), LibraryScroll);
        await measure("Accueil : gestes vifs vers le haut", () => FlicksAsync(down: false), LibraryScroll);
    }
    /// <summary>The grid's posters on screen without their image.</summary>
    private int BlankPosters()
    {
        if (!PosterCards.IsVisible || !PosterCards.IsDescendantOf(LibraryScroll)) return 0;
        var grid = PosterCards.TransformToAncestor(LibraryScroll); var blank = 0;
        foreach (var card in PosterCards.Children.OfType<MediaCard>())
        {
            if (card.ImageSource is not null) continue;
            var top = grid.Transform((System.Windows.Point)VisualTreeHelper.GetOffset(card)).Y;
            if (top < LibraryScroll.ActualHeight && top + card.ActualHeight > 0) blank++;
        }
        return blank;
    }
    /// <summary>Six flicks of the wheel: eight notches 16 ms apart, then a rest of a quarter of a second.</summary>
    private async Task FlicksAsync(bool down)
    {
        for (var i = 0; i < 6; i++)
        {
            var target = LibraryScroll.Content as System.Windows.UIElement ?? LibraryScroll;
            for (var k = 0; k < 8; k++)
            {
                target.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, down ? -120 : 120) { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseWheelEvent });
                await Task.Delay(16);
            }
            await Task.Delay(250);
        }
        await SettleAsync(LibraryScroll);
    }
    /// <summary>
    /// The rail's pages clicked <paramref name="every"/> ms apart. For each click: how long until the first frame with the
    /// page chosen (its titles drawn), the longest frame gap until the next click, how many times the library was drawn.
    /// </summary>
    private async Task ClicksAsync(string[] pages, int every, Action<string> note)
    {
        var said = new List<string>(); var answers = new List<double>(); var gaps = new List<double>(); var wholes = new List<double>();
        foreach (var page in pages)
        {
            var clock = Stopwatch.StartNew(); var draws = LibraryDraws; double shown = -1, whole = -1, last = 0, gap = 0; var lastTime = TimeSpan.Zero;
            void Frame(object? sender, EventArgs e)
            {
                if (e is not RenderingEventArgs { RenderingTime: var time } || time == lastTime) return;
                lastTime = time; var now = clock.Elapsed.TotalMilliseconds;
                gap = Math.Max(gap, now - last); last = now;
                // This frame is drawn once this handler is done: the page chosen shows in it.
                if (shown < 0 && LibraryDraws != draws) shown = now;
                if (shown >= 0 && whole < 0 && BlankPosters() == 0) whole = now;
            }
            CompositionTarget.Rendering += Frame;
            var going = GoToPageAsync(page);
            var held = clock.Elapsed.TotalMilliseconds;
            while (clock.ElapsedMilliseconds < every) await Task.Delay(5);
            CompositionTarget.Rendering -= Frame;
            answers.Add(shown); gaps.Add(gap); wholes.Add(whole < 0 ? every : whole);
            said.Add(string.Create(CultureInfo.InvariantCulture, $"{page} {held:0}/{shown:0}/{whole:0}/{gap:0}×{LibraryDraws - draws}"));
            _ = going;
        }
        note(string.Create(CultureInfo.InvariantCulture, $" ; clic → page à l’écran : médiane {answers.Order().ElementAt(answers.Count / 2):0} ms, max {answers.Max():0} ms ; toutes les affiches là : médiane {wholes.Order().ElementAt(wholes.Count / 2):0} ms, max {wholes.Max():0} ms ; plus long trou : médiane {gaps.Order().ElementAt(gaps.Count / 2):0} ms, max {gaps.Max():0} ms ; page fil tenu au clic/affichée/complète/trou×dessins : ") + string.Join(", ", said));
    }
}
