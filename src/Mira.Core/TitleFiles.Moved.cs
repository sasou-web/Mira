using System.Text.RegularExpressions;

namespace Mira.Core;

public static partial class TitleFiles
{
    /// <summary>
    /// What follows videos moved to another library (« Sort as anime »): Jellyfin writes a title's NFO files and images beside
    /// it, and a folder with only those left in it was still a show, with no episode, where the next one could go (B4-O2).
    /// First each video's own files (<see cref="Companions"/>), under its new name; then, for a title with no video left, those
    /// of the title and its seasons, to the same place in its new folder. Nothing there is ever replaced: what is already there
    /// stays, the old one goes. <paramref name="same"/> false (a film turned into a show): the NFO files and images speak of the
    /// wrong kind of title, and go. Only the names Jellyfin writes: any other file stays, and its folder with it.
    /// </summary>
    /// <param name="keep">Files that stay where they are (still followed by Mira at that place).</param>
    public static void Follow(IReadOnlyList<(string From, string To)> videos, IEnumerable<string?> libraries, bool same, IEnumerable<string> keep)
    {
        var roots = Roots(libraries.OfType<string>()); var kept = keep.Select(Trim).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The longest name first: « Film.Returns.nfo » is « Film.Returns.mkv »'s, gone too, not « Film.mkv »'s.
        foreach (var (from, to) in videos.OrderByDescending(x => Path.GetFileName(x.From).Length))
        {
            var stem = Path.GetFileNameWithoutExtension(from); var name = Path.GetFileNameWithoutExtension(to); var folder = Path.GetDirectoryName(to)!;
            foreach (var companion in Companions(from).Where(x => !kept.Contains(x)))
            {
                var place = Path.Combine(folder, name + Path.GetFileName(companion)[stem.Length..]);
                Carry(companion, same || ReleaseName.IsSubtitle(companion) || Directory.Exists(companion) ? place : null);
            }
        }
        foreach (var moved in videos.GroupBy(x => TitleFolder(roots, x.From), StringComparer.OrdinalIgnoreCase))
        {
            if (moved.Key is not { } old || !Directory.Exists(old) || TitleFolder(roots, moved.First().To) is not { } title || title.Equals(old, StringComparison.OrdinalIgnoreCase)) continue;
            List<string> files;
            try { files = Directory.EnumerateFiles(old, "*", Everything).Select(Trim).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (files.Any(IsVideo)) continue;
            foreach (var file in files.Where(x => !kept.Contains(x) && OfTitle().IsMatch(Path.GetRelativePath(old, x).Replace('\\', '/'))))
            {
                var place = Path.Combine(title, Path.GetRelativePath(old, file)); var folder = Path.GetDirectoryName(place)!;
                // « extrafanart » is the title's own folder; a season's is only there when an episode went to it.
                if (same && Path.GetFileName(folder).StartsWith("extra", StringComparison.OrdinalIgnoreCase)) try { Directory.CreateDirectory(folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                Carry(file, same && Directory.Exists(folder) ? place : null);
            }
            MediaImporter.PruneEmptyFolders(FoldersOf(old), roots);
        }
    }

    /// <summary>To its new place, or away when it has none or another file is there; a file in use stays.</summary>
    private static void Carry(string path, string? place)
    {
        var free = place is not null && !File.Exists(place) && !Directory.Exists(place);
        try
        {
            if (Directory.Exists(path))
            {
                // A folder of previews does not move to another drive: Jellyfin makes them again.
                try { if (free) { Directory.Move(path, place!); return; } } catch (IOException) { }
                Directory.Delete(path, recursive: true);
            }
            else if (free) File.Move(path, place!);
            // A subtitle is never thrown away: it may not be Jellyfin's.
            else if (!ReleaseName.IsSubtitle(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The folder of a title in its library (« SERIES/Show » for « SERIES/Show/Season 01/… »), the innermost library first.</summary>
    private static string? TitleFolder(List<string> roots, string file)
    {
        var path = Trim(file);
        if (roots.Where(x => path.StartsWith(x + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).MaxBy(x => x.Length) is not { } root) return null;
        var first = path[(root.Length + 1)..].Split(Path.DirectorySeparatorChar);
        return first.Length > 1 ? Path.Combine(root, first[0]) : null;
    }
    private static List<string> FoldersOf(string folder)
    {
        try { return [folder, .. Directory.EnumerateDirectories(folder, "*", Everything)]; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return [folder]; }
    }

    // What Jellyfin writes for a title or a season (ImageSaver, SeriesNfoSaver, SeasonNfoSaver, MovieNfoSaver), in the title's
    // folder or a season's: « tvshow.nfo », « Season 01/season.nfo », « season01-poster.jpg », « extrafanart/fanart1.jpg ».
    [GeneratedRegex(@"^(?:[^/]+/)?(?:(?:tvshow|season|movie)\.nfo|(?:(?:season(?:\d{1,3}|-specials)-)?(?:poster|fanart|backdrop\d*|landscape|thumb|banner|logo|clearlogo|clearart|disc|discart|back)|folder)\.(?:jpe?g|png|webp|gif|bmp|svg|tbn))$|^extra(?:fanart|thumbs)/(?:fanart|thumb)\d+\.(?:jpe?g|png|webp|gif|bmp)$", RegexOptions.IgnoreCase)]
    private static partial Regex OfTitle();
}
