namespace Mira.Core.TorLink;

/// <summary>The file of a torrent to play, for the Mira on the PC of Jellyfin (the extension, which has no use for it, does not read releases as they are placed).</summary>
public static partial class WatchNow
{
    /// <summary>
    /// The file of a torrent to play: the episode asked in a pack, otherwise the biggest video (never a sample).
    /// <paramref name="name"/>: the torrent's, for files that only have a number (« Show Season 2/02 - Two.mkv »), read then as
    /// they will be placed (<see cref="MediaPlanner"/>).
    /// </summary>
    public static int? FileOf(IReadOnlyList<LinkFile> files, int? season, int? episode, string? name = null)
    {
        static bool Video(LinkFile f) => VideoExtensions.Contains(Path.GetExtension(f.Path).ToLowerInvariant())
            && !f.Path.Replace('\\', '/').Split('/').Any(p => p.Equals("sample", StringComparison.OrdinalIgnoreCase) || p.Equals("samples", StringComparison.OrdinalIgnoreCase))
            && !Path.GetFileNameWithoutExtension(f.Path).EndsWith("sample", StringComparison.OrdinalIgnoreCase);
        var videos = files.Where(Video).ToList();
        if (videos.Count == 0) return null;
        if (episode is { } wanted)
        {
            // Its season, said by its name or its folder (« Season 2/Show - 03 »); « S02E03-E04 » has the fourth too.
            var matching = videos.Select(f => (File: f, Release: ReleaseRanking.Parse(Path.GetFileNameWithoutExtension(f.Path))))
                .Where(x => x.Release.Episode is { } first && (first == wanted || first < wanted && wanted <= x.Release.LastEpisode))
                .Select(x => (x.File, x.Release, Season: ReleaseRanking.SeasonOf(x.Release, x.File.Path), Exact: x.Release.Episode == wanted))
                .OrderByDescending(x => x.Exact).ThenByDescending(x => x.File.Size).ToList();
            if (matching.Where(x => season is null || x.Season is null || x.Season == season).Select(x => x.File).FirstOrDefault() is { } file) return file.Index;
            // Numbered from the show's beginning, all in its first season's folder: that number alone says which.
            if (matching is [{ Release.Absolute: true } only] && wanted > ReleaseRanking.LongSeason) return only.File.Index;
            if (videos.Count > 1)
            {
                name ??= videos.Select(f => f.Path.Split('\\', '/')).ToList() is var paths && paths.All(p => p.Length > 1 && p[0] == paths[0][0]) ? paths[0][0] : "";
                return MagnetLinks.Read(name, [.. videos.Select(f => f with { Path = f.Path.Replace('\\', '/') })], MediaKind.Series).Episodes
                    .Where(e => (season is null || e.Season == season) && e.Number <= wanted && wanted <= (e.Last ?? e.Number))
                    .OrderByDescending(e => e.Number == wanted).Select(e => (int?)e.Files[0]).FirstOrDefault();
            }
        }
        return videos.OrderByDescending(f => f.Size).First().Index;
    }

    private static readonly HashSet<string> VideoExtensions = [".mkv", ".mp4", ".m4v", ".avi", ".webm", ".mov", ".ts", ".m2ts", ".wmv"];
}
