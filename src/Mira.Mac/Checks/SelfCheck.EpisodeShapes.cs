using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// A series opened with a Jellyfin that takes its time: the shapes of its episodes at their place and size, gone once
    /// the real ones are there (<c>28-episode-shapes*</c>).
    /// </summary>
    private static async Task EpisodeShapesAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check)
    {
        const string what = "fiche d’une série, épisodes en route : ";
        window.Session!.Forget(); mock.SlowDetails = TimeSpan.FromSeconds(2);
        try
        {
            window.Open(new MediaItem { Id = "series-1", Name = "Petite série", Type = "Series" });
            var clock = Stopwatch.StartNew(); List<SkeletonCard> shapes = [];
            while (clock.ElapsedMilliseconds < 1500 && shapes.Count == 0) { await Task.Delay(50); shapes = Shapes(); }
            await Task.Delay(600); shapes = Shapes(); CaptureWindow(window, output, "28-episode-shapes");
            var width = shapes.Count > 0 ? shapes[0].Bounds.Width : 0; var top = shapes.Count > 0 ? shapes[0].TranslatePoint(new Point(), window)?.Y : null; var columns = shapes.Count > 0 ? shapes.Count(x => x.Bounds.Top == shapes[0].Bounds.Top) : 0;
            check(columns > 0 && shapes.Count == columns * 2 && window.Current is DetailPage { EpisodesShown: false }, what + "deux rangées de formes", $"{shapes.Count} formes, {columns} par rangée, {width:0} de large");
            while (clock.ElapsedMilliseconds < 10_000 && window.Current is not DetailPage { DetailsRead: true, EpisodesShown: true }) await Task.Delay(50);
            await Task.Delay(300); CaptureWindow(window, output, "28-episode-shapes-gone");
            var tile = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.IsEffectivelyVisible && x.Parent is WrapPanel && x.Bounds.Width == width);
            var at = tile?.TranslatePoint(new Point(), window)?.Y;
            check(Shapes().Count == 0 && at is not null && at == top, what + "les vrais à leur place, de la même largeur", $"{Shapes().Count} formes restées, {width:0} de large, haut {top:0} puis {at:0}");
        }
        finally { mock.SlowDetails = default; window.Back(); await Task.Delay(400); }

        List<SkeletonCard> Shapes() => [.. window.GetVisualDescendants().OfType<SkeletonCard>().Where(x => x.IsEffectivelyVisible && x.Bounds.Width > 0)];
    }
}
