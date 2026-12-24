using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Mira.Core.TorLink;

namespace Mira.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// « Which episode? » under a season still downloading, in the public gallery (29-episodes-*): every number whole in its
    /// tile (0.9.33 cut them to a sliver, the usual margins of a button in tiles of 44 by 34), six a row, up to the four
    /// figures of a long anime; the window inside Mira's. Fictional names; nothing is asked.
    /// </summary>
    private async Task<List<string>> CheckEpisodePickerAsync(string output, (int Width, int Height, string Name) size)
    {
        List<string> drawn = [];
        Width = size.Width; Height = size.Height;
        foreach (var (release, count, name) in new[] { ("Longue.Serie.S03.1080p.WEB-DL.x264-NOTAG", 24, "29-episodes-season"), ("[NoTag] Le Long Voyage - 1001-1100 [1080p]", 100, "29b-episodes-long") })
        {
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); UpdateLayout();
            var download = new RelayDownload("episodes", release, "downloading", 12, 4_000_000, 9);
            var anchor = MagnetReturn();
            var body = OpenEpisodePicker(anchor, download, DownloadPlays.Of(download)!);
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); body.UpdateLayout();
            var root = (FrameworkElement)Content; var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(root);
            var at = anchor.TransformToAncestor(root).Transform(new Point(0, 0));
            var offset = MissingMenuPlace(anchor, new Size(body.ActualWidth * dpi.DpiScaleX, body.ActualHeight * dpi.DpiScaleY));
            var place = new Rect(at.X + offset.X / dpi.DpiScaleX, at.Y + offset.Y / dpi.DpiScaleY, body.ActualWidth, body.ActualHeight);
            await CaptureAsync(output, $"{name}-{size.Name}", popup: (body, place.TopLeft));
            var tiles = Descendants<Button>(body).Where(x => x.Content is string).ToList();
            var cut = tiles.Where(x => Descendants<TextBlock>(x).FirstOrDefault() is not { } text || LayoutInformation.GetLayoutClip(text) is not null).Select(x => (string)x.Content).ToList();
            var row = tiles.Count(x => Math.Abs(x.TranslatePoint(new Point(), body).Y - tiles[0].TranslatePoint(new Point(), body).Y) < 1);
            CloseEpisodePicker();
            if (tiles.Count != count || cut.Count > 0 || row != 6) throw new InvalidOperationException($"« Which episode? » {name}: {tiles.Count} tiles of {count}, {row} a row, {cut.Count} numbers cut ({string.Join(", ", cut.Take(6))}).");
            if (place.Top < TitleHeight - 1 || place.Left < -1 || place.Right > root.ActualWidth + 1 || place.Bottom > root.ActualHeight + 1)
                throw new InvalidOperationException($"« Which episode? » {name} leaves Mira's window: {place} in {root.ActualWidth:0} × {root.ActualHeight:0}.");
            drawn.Add($"{name}-{size.Name}: {tiles.Count} episodes, {row} a row, {place.Width:0} × {place.Height:0}");
        }
        return drawn;
    }
}
