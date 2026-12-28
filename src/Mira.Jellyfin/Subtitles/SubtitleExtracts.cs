using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Mira.Jellyfin;

/// <summary>A subtitle track Jellyfin takes out of a video: its number now, and the kind of file it makes of it (« .srt »).</summary>
/// <param name="Beside">In a .mks beside the video: taken out by Jellyfin 10.11 and later, left there by 10.9 and 10.10.</param>
public readonly record struct ExtractedTrack(int Number, string Kind, bool Beside = false);

/// <summary>
/// The texts Jellyfin took out of one video, kept in its « data/subtitles » under the NUMBER each track had then. A
/// subtitle file added beside the video, or deleted, moves every number, and Jellyfin goes on serving what it kept:
/// French asked for, English given (seen on 10.10.7, 10.11.11 and 12.4, 2026-12-28), a restart included. Here the kept
/// texts follow their tracks, or go when that cannot be certain: Jellyfin takes them out again when next asked. Only
/// that folder, never a file beside the video, nor one sent to Jellyfin (kept in « metadata »). No Jellyfin type here:
/// tested without a server.
/// </summary>
public sealed partial class SubtitleExtracts
{
    /// <summary>Written this recently, Jellyfin may still be taking them out, or about to read what it took: left where they are.</summary>
    public static readonly TimeSpan Unfinished = TimeSpan.FromSeconds(10);
    private readonly Func<IEnumerable<(int Number, string Ending, string Path)>> _find;
    private readonly Func<int, string, string> _path;

    private SubtitleExtracts(Func<IEnumerable<(int, string, string)>> find, Func<int, string, string> path) { _find = find; _path = path; }

    /// <summary>Jellyfin 10.11 and later: « ab/abcdef12-…/3.srt », with « 3.srt.meta » on 12.x.</summary>
    public static SubtitleExtracts ByTitle(string subtitles, Guid id)
    {
        var name = id.ToString("D", CultureInfo.InvariantCulture); var folder = Path.Combine(subtitles, name[..2], name);
        return new(() => Directory.Exists(folder)
                ? Directory.GetFiles(folder).Select(path => (Path: path, Name: Numbered().Match(Path.GetFileName(path)))).Where(x => x.Name.Success)
                    .Select(x => (int.Parse(x.Name.Groups[1].Value, CultureInfo.InvariantCulture), x.Name.Groups[2].Value.ToLowerInvariant(), x.Path))
                : [],
            (number, rest) => Path.Combine(folder, number.ToString(CultureInfo.InvariantCulture) + rest));
    }
    /// <summary>
    /// Jellyfin 10.9 and 10.10: every title together, each text named by a hash of the video's path, the track's number and
    /// the video's date. Looked for one number after the other, up to <paramref name="last"/>.
    /// </summary>
    public static SubtitleExtracts ByHash(string subtitles, string video, DateTime changed, int last)
    {
        string At(int number, string rest)
        {
#pragma warning disable CA5351 // Jellyfin's own name for the file, nothing secret.
            var hash = new Guid(MD5.HashData(Encoding.Unicode.GetBytes(FormattableString.Invariant($"{video}_{number}_{changed.Ticks}")))).ToString();
#pragma warning restore CA5351
            return Path.Combine(subtitles, hash[..1], hash + rest);
        }
        return new(() => Enumerable.Range(0, last + 1).SelectMany(number => new[] { ".srt", ".ass", ".ssa", ".sup" }.Select(rest => (number, rest, At(number, rest)))).Where(x => File.Exists(x.Item3)), At);
    }
    [GeneratedRegex(@"^(\d{1,6})(\..+)$", RegexOptions.CultureInvariant)] private static partial Regex Numbered();

    /// <summary>
    /// How many numbers the kept texts are behind their tracks: 0, nothing to do; null, not certain. Jellyfin takes every
    /// text of a video out at once and numbers its tracks one after the other: the kept numbers are the tracks' own, all
    /// moved by as many, or something else happened since (texts of two numberings side by side).
    /// </summary>
    public static int? Behind(IReadOnlyCollection<ExtractedTrack> tracks, IReadOnlyCollection<(int Number, string Kind)> kept)
    {
        int? behind = null;
        foreach (var family in kept.GroupBy(x => Family(x.Kind)))
        {
            var wanted = tracks.Where(t => Family(t.Kind) == family.Key).OrderBy(t => t.Number).ToList(); var files = family.OrderBy(x => x.Number).ToList();
            var found = Moved(wanted, files) ?? Moved(wanted.Where(t => !t.Beside).ToList(), files);
            if (found is null || behind is { } other && other != found) return null;
            behind = found;
        }
        return behind ?? 0;
        // Text, PGS pictures and DVD pictures: each Jellyfin version takes out the kinds it knows.
        static string Family(string kind) => kind is ".sup" or ".mks" ? kind : ".srt";
        static int? Moved(List<ExtractedTrack> tracks, List<(int Number, string Kind)> files)
        {
            if (tracks.Count == 0 || tracks.Count != files.Count) return null;
            var by = tracks[0].Number - files[0].Number;
            return tracks.Zip(files).All(x => x.First.Number - x.Second.Number == by && x.First.Kind == x.Second.Kind) ? by : null;
        }
    }

    /// <summary>
    /// The number a track asked for by <paramref name="number"/> has now, its title's files having changed while the answer
    /// waited; null once it is gone. A file beside the video is known by its path, a track inside by its place there.
    /// </summary>
    /// <param name="before">The title's subtitle tracks when it was asked for: their numbers, and the path of those beside the video.</param>
    public static int? NumberNow(IReadOnlyCollection<(int Number, string? File)> before, IReadOnlyCollection<(int Number, string? File)> now, int number)
    {
        var asked = before.Where(x => x.Number == number).ToList();
        if (asked.Count == 0) return number;
        var file = asked[0].File; var place = before.Count(x => x.File is null && x.Number < number);
        return (file is null ? now.Where(x => x.File is null).OrderBy(x => x.Number).Skip(place) : now.Where(x => x.File == file)).Select(x => (int?)x.Number).FirstOrDefault();
    }

    /// <summary>That track is a file beside the video, which Jellyfin takes nothing out of (a .mks holds tracks, as a video does).</summary>
    public static bool AsItIs(IReadOnlyCollection<(int Number, string? File)> tracks, int number) =>
        tracks.Any(x => x.Number == number && x.File is { } file && !file.EndsWith(".mks", StringComparison.OrdinalIgnoreCase));

    /// <summary>What <see cref="Follow"/> did.</summary>
    public enum Done { Empty, Nothing, Moved, Deleted, Busy }

    /// <summary>The kept texts under the numbers their tracks have now.</summary>
    /// <param name="tracks">The video's subtitle tracks, as Jellyfin numbers them now.</param>
    /// <param name="video">Since when this video is there: a text kept from before is another video's.</param>
    /// <param name="now">The hour.</param>
    public Done Follow(IReadOnlyCollection<ExtractedTrack> tracks, DateTime video, DateTime now)
    {
        var all = _find().ToList(); var kept = all.Where(x => !x.Ending.EndsWith(".meta", StringComparison.Ordinal)).ToList();
        if (kept.Count == 0) return Done.Empty;
        var behind = Behind(tracks, kept.Select(x => (x.Number, x.Ending)).ToList());
        if (behind == 0) return Done.Nothing;
        // Still coming out of the video (minutes for a large one): waited for, or who asked for it first gets nothing, and Jellyfin
        // reads the whole video again.
        if (kept.Exists(x => File.GetLastWriteTimeUtc(x.Path) > now - Unfinished) || InUse(all.Select(x => x.Path).ToList())) return Done.Busy;
        var certain = behind is not null && kept.TrueForAll(x => File.GetLastWriteTimeUtc(x.Path) >= video);
        if (!certain) { foreach (var (_, _, path) in all) File.Delete(path); return Done.Deleted; }
        // From the far end, so that none takes the place of one still to move.
        foreach (var (number, rest, path) in behind > 0 ? all.OrderByDescending(x => x.Number) : all.OrderBy(x => x.Number))
        {
            var to = _path(number + behind!.Value, rest);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(path, to, overwrite: true);
        }
        return Done.Moved;
    }
    /// <summary>
    /// One of them is being read or written. On Windows it could not move, and the others would have; on Linux it would, under
    /// ffmpeg's hands, so what each process has open is read in /proc (its last write says little: ffmpeg keeps up to 32 KB
    /// of text before writing it, the first minutes of a film). On a Mac, only <see cref="Unfinished"/> tells.
    /// </summary>
    private static bool InUse(List<string> paths)
    {
        if (!paths.TrueForAll(Free)) return true;
        if (!OperatingSystem.IsLinux()) return false;
        // « title/3.srt »: Jellyfin's folder may be reached through a link.
        var names = paths.Select(Short).ToHashSet(StringComparer.Ordinal);
        foreach (var process in Directory.EnumerateDirectories("/proc").Where(x => char.IsAsciiDigit(Path.GetFileName(x)[0])))
        {
            // Another account's, or one that just ended: not Jellyfin's ffmpeg.
            try { if (Directory.EnumerateFileSystemEntries(process + "/fd").Any(x => new FileInfo(x).LinkTarget is { Length: > 0 } to && names.Contains(Short(to)))) return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return false;
        static string Short(string path) => Path.GetFileName(Path.GetDirectoryName(path)) + "/" + Path.GetFileName(path);
        static bool Free(string path)
        {
            try { using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return !File.Exists(path); }
        }
    }
}
