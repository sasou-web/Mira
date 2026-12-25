using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// The rail and the wheel in a hurry (--smooth-check with --smooth-navigation; ogsas, 2026-12-25: « too laggy when we go
    /// from tab to tab or scroll fast »), what the check's own phases leave each time to come to rest: the rail's pages one
    /// click after the other, slowly then before each has landed, the wheel turned as soon as a page is chosen, and the wheel
    /// flicked (a burst of notches, a pause, another). The pages were each seen once: found again is the everyday case.
    /// </summary>
    private async Task MeasureNavigationAsync(Func<string, Func<Task>, ScrollViewer?, Action?, Task> measure, Action<string> note)
    {
        await MeasureDiscoverAsync(measure, note);
        string[] pages = ["home", "Movie", "Series", "library"];
        foreach (var page in pages) { await GoToPageAsync(page); await Task.Delay(900); }
        string[] Clicks(int count) => [.. Enumerable.Range(0, count).Select(i => pages[i % pages.Length])];
        await measure("Onglets : un par un", () => ClickPagesAsync(Clicks(12), 900, note), null, null);
        await measure("Onglets : vite", () => ClickPagesAsync(Clicks(24), 250, note), null, null);
        await measure("Onglets : très vite", () => ClickPagesAsync(Clicks(24), 120, note), null, null);
        await Task.Delay(1200);
        await measure("Onglets puis molette aussitôt", async () =>
        {
            foreach (var page in (string[])["Movie", "Series", "home", "Movie", "Series", "home"])
            {
                var going = GoToPageAsync(page);
                await Task.Delay(60); await WheelAsync(LibraryScroll, 10, 30, down: true); await going;
            }
        }, LibraryScroll, null);
        foreach (var (page, name) in new[] { ("Movie", "Films"), ("home", "Accueil") })
        {
            await GoToPageAsync(page); SmoothScroll.Jump(LibraryScroll); await Task.Delay(1000);
            await measure(name + " : gestes vifs vers le bas", () => FlickAsync(down: true, note), LibraryScroll, null);
            await measure(name + " : gestes vifs vers le haut", () => FlickAsync(down: false, note), LibraryScroll, null);
        }
    }
    /// <summary>
    /// Discover opened and left in a hurry (ogsas, 2026-12-25: « I go to Discover and change tab at once, a small hitch »):
    /// left while the server still reads its page, whose answer comes on another tab; found again; left as soon as it shows.
    /// Its page is built when it is looked at, never behind another one, and found again as it was left, not built again.
    /// </summary>
    private async Task MeasureDiscoverAsync(Func<string, Func<Task>, ScrollViewer?, Action?, Task> measure, Action<string> note)
    {
        string Built(int before) => $" ; page construite {DiscoverPagesBuilt - before} fois, {DiscoverRows.Children.Count} rangées";
        var wrong = new List<string>();
        await GoToPageAsync("home"); await Task.Delay(900);
        var built = DiscoverPagesBuilt;
        await measure("Découvrir quitté pendant qu’il charge", async () =>
        {
            _ = ShowDiscoverAsync(); await Task.Delay(120);
            await GoToPageAsync("Movie");
            for (var clock = Stopwatch.StartNew(); _discover is null; await Task.Delay(20)) if (clock.Elapsed.TotalSeconds > 20) throw new TimeoutException("Discover's page: not read within 20 s.");
            await Task.Delay(1500); note(Built(built));
        }, null, null);
        if (DiscoverPagesBuilt != built) wrong.Add("Discover's page was built behind another one, once its answer came.");
        await measure("Découvrir : ouverture (1re fois)", async () => { await ShowDiscoverAsync(); await Task.Delay(2000); note(Built(built)); }, null, null);
        if (DiscoverRows.Children.Count < 6) wrong.Add($"Discover shows {DiscoverRows.Children.Count} rows: the measure needs a full page.");
        await measure("Découvrir : molette", () => WheelAsync(DiscoverScroll, 14, 60, down: true), DiscoverScroll, null);
        SmoothScroll.Jump(DiscoverScroll);
        var first = DiscoverRows.Children[0]; built = DiscoverPagesBuilt;
        await measure("Découvrir quitté aussitôt", async () =>
        {
            foreach (var page in (string[])["Movie", "home", "Series"])
            {
                _ = ShowDiscoverAsync(); await Task.Delay(150);
                await GoToPageAsync(page); await Task.Delay(700);
            }
            note(Built(built));
        }, null, null);
        await measure("Découvrir : retrouvé", async () => { await ShowDiscoverAsync(); await Task.Delay(900); note(Built(built)); }, null, null);
        if (DiscoverPagesBuilt != built || !ReferenceEquals(DiscoverRows.Children[0], first)) wrong.Add($"Discover, found again unchanged, was built {DiscoverPagesBuilt - built} times again.");
        await GoToPageAsync("home"); await Task.Delay(600);
        if (wrong.Count > 0) throw new InvalidOperationException(string.Join(' ', wrong));
    }
    /// <summary>Six flicks of the wheel: eight notches 16 ms apart, then a rest of a quarter of a second.</summary>
    private async Task FlickAsync(bool down, Action<string> note)
    {
        var target = LibraryScroll.Content as UIElement ?? LibraryScroll;
        for (var i = 0; i < 6; i++)
        {
            for (var k = 0; k < 8; k++)
            {
                target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, down ? -120 : 120) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
                await Task.Delay(16);
            }
            await Task.Delay(250);
        }
        await SettleAsync(LibraryScroll);
        note(PicturesKept());
    }
    /// <summary>
    /// The rail's pages chosen <paramref name="every"/> ms apart. For each: how long until the first frame that shows it, then
    /// until every poster on screen has its picture, and the longest time without a frame before the next one is chosen.
    /// </summary>
    private async Task ClickPagesAsync(string[] pages, int every, Action<string> note)
    {
        List<double> shown = [], whole = [], gaps = [];
        foreach (var page in pages)
        {
            var clock = Stopwatch.StartNew(); var drawn = FrameEvents.Pages; double first = -1, all = -1, last = 0, gap = 0; var before = TimeSpan.Zero;
            void Frame(object? sender, EventArgs e)
            {
                if (e is not RenderingEventArgs { RenderingTime: var time } || time == before) return;
                before = time; var now = clock.Elapsed.TotalMilliseconds;
                gap = Math.Max(gap, now - last); last = now;
                // This frame is drawn once this handler is done: the page chosen shows in it.
                if (first < 0 && FrameEvents.Pages != drawn) first = now;
                if (first >= 0 && all < 0 && BlankPosters() == 0) all = now;
            }
            CompositionTarget.Rendering += Frame;
            _ = GoToPageAsync(page);
            while (clock.ElapsedMilliseconds < every) await Task.Delay(5);
            CompositionTarget.Rendering -= Frame;
            shown.Add(first < 0 ? every : first); whole.Add(all < 0 ? every : all); gaps.Add(gap);
        }
        static string Said(List<double> values) => string.Create(CultureInfo.InvariantCulture, $"médiane {values.Order().ElementAt(values.Count / 2):0} ms, max {values.Max():0} ms");
        note($" ; clic → page à l’écran : {Said(shown)} ; toutes les affiches là : {Said(whole)} ; plus long trou : {Said(gaps)}" + PicturesKept());
    }
    private string PicturesKept() => string.Create(CultureInfo.InvariantCulture, $" ; images gardées : {(_images?.MemoryBytes ?? 0) / 1e6:0} Mo sur {(_images?.Memory.Limit ?? 0) / 1e6:0}");
    /// <summary>The grid's posters on screen without their picture.</summary>
    private int BlankPosters()
    {
        if (!PosterCards.IsVisible || !PosterCards.IsDescendantOf(LibraryScroll)) return 0;
        var top = PosterCards.TransformToAncestor(LibraryScroll).Transform(default).Y;
        return PosterCards.Children.OfType<MediaCard>().Count(card => card.ImageSource is null && top + VisualTreeHelper.GetOffset(card).Y is var y && y < LibraryScroll.ActualHeight && y + card.ActualHeight > 0);
    }
}
