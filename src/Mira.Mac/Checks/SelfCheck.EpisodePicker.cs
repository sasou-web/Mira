using Avalonia.Controls;
using Avalonia.VisualTree;
using Mira.Core.TorLink;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// « Which episode? » under a season still downloading: every number whole in its tile (0.9.33 cut them to a sliver,
    /// the usual margins of a button in tiles of 44 by 34), six a row, up to the four figures of a long anime.
    /// </summary>
    private static async Task CheckEpisodePickerAsync(MainWindow window, Control anchor, string output, Action<bool, string, string> check)
    {
        foreach (var (release, count, name) in new[] { ("Longue.Serie.S03.1080p.WEB-DL.x264-GRP", 24, "season"), ("[NoTag] Le Long Voyage - 1001-1100 [1080p]", 100, "long") })
        {
            await window.PlayDownloadAsync(new RelayDownload("episodes", release, "downloading", 12, 4_000_000, 9), anchor);
            var opened = await Until(() => window.EpisodePickerForCheck?.GetVisualDescendants().OfType<Button>().Any(x => x.Bounds.Width > 0) == true, 4);
            await Task.Delay(300);
            var tiles = window.EpisodePickerForCheck?.GetVisualDescendants().OfType<Button>().Where(x => x.Content is string).ToList() ?? []; // not the scroll bar's own
            var cut = tiles.Where(x => x.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault() is not { } text
                || text.TextLayout.WidthIncludingTrailingWhitespace > text.Bounds.Width + .5 || text.TextLayout.Height > text.Bounds.Height + .5).ToList();
            var row = tiles.Count(x => Math.Abs(x.Bounds.Top - tiles[0].Bounds.Top) < 1);
            check(opened && tiles.Count == count && cut.Count == 0 && row == 6, $"téléchargements : « Quel épisode ? », chaque numéro entier ({name})", $"{tiles.Count} épisodes, {row} par rangée, {cut.Count} coupés");
            ScreenColour(Path.Combine(output, $"07a3-episode-picker-{name}-screen.png"));
            window.CloseEpisodePicker(); await Task.Delay(200);
        }
    }
}
