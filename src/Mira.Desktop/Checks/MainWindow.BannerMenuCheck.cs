using System.Diagnostics;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Part of --smooth-check: a right click on Home while its banner changes its picture. On the Dell (2026-12-24, its lid
    /// closed, where durations are wrong: docs/PIEGES.md) its menu came up to 0.9 s after the click then, 0.3 s otherwise.
    /// The same poster's menu with the banner still, then at eight moments of the change, each from the click to the menu
    /// drawn.
    /// </summary>
    private async Task MeasureBannerMenuAsync(Func<string, Func<Task>, ScrollViewer?, Action?, Task> measure, Action<string> note)
    {
        if (_heroCandidates.Count < 2) throw new InvalidOperationException($"Home's banner has {_heroCandidates.Count} title: nothing changes.");
        // A poster in sight beside the banner: the grid under it holds none until the page scrolls (MainWindow.GridMore.cs).
        var card = ResumeCards.Children.OfType<MediaCard>().First();
        Task Change() => SelectHeroAsync(_heroCandidates[(_heroCandidates.FindIndex(x => x.Id == _hero?.Id) + 1) % _heroCandidates.Count]);
        async Task<double> Open()
        {
            var menu = card.ContextMenu; menu.PlacementTarget = card; menu.Placement = PlacementMode.Center;
            var clock = Stopwatch.StartNew(); menu.IsOpen = true;
            // After the drawing of the frame that shows it (Render comes before Loaded).
            await Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.Loaded);
            var shown = clock.Elapsed.TotalMilliseconds;
            menu.IsOpen = false; menu.ClearValue(ContextMenu.PlacementTargetProperty); menu.ClearValue(ContextMenu.PlacementProperty);
            return shown;
        }
        string Said(List<double> times) => string.Create(CultureInfo.InvariantCulture, $" ; menu en {times.Order().ElementAt(times.Count / 2):0} ms, {times.Max():0} au plus");
        await Open(); await Task.Delay(300);
        await measure("Accueil : la bannière change", async () => { for (var i = 0; i < 3; i++) { await Change(); await Task.Delay(900); } }, null, null);
        await measure("Accueil : clic droit", async () =>
        {
            var times = new List<double>();
            for (var i = 0; i < 8; i++) { times.Add(await Open()); await Task.Delay(250); }
            note(Said(times));
        }, null, null);
        await measure("Accueil : clic droit pendant que la bannière change", async () =>
        {
            var times = new List<double>();
            for (var i = 0; i < 8; i++)
            {
                var change = Change(); await Task.Delay(i * 100);
                times.Add(await Open()); await change; await Task.Delay(700);
            }
            note(Said(times));
        }, null, null);
    }
}
