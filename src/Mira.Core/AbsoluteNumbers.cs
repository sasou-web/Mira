using System.Globalization;
using System.Text.RegularExpressions;

namespace Mira.Core;

/// <summary>
/// Episodes numbered from the series' start in their season's folder (« Season 02/Show - S02E26 », an anime pack
/// numbered 1 to 89 across four seasons), where TheTVDB numbers each season from 1: Jellyfin then keeps a virtual
/// episode for each of the season's numbers (S02E01–12) beside the held ones, which find no metadata either. A held
/// season reads as numbered from the start when every one of its episodes is past the season's last number at
/// TheTVDB and past the episodes of the seasons before, and lands inside the season once those are taken off
/// (ogsas, 2026-11-18, Shingeki no Kyojin: S02E26–37, S03E38–59, S04E60–89). So do the ones that go on from episodes
/// already under their season's number, a week after the other (<see cref="Follows"/>). Its virtual episodes held this way are
/// not missing (<see cref="Unheld"/>), and the files Mira placed get the season's numbers (<see cref="Renames"/>).
/// The iPhone's AbsoluteNumbers, cases in tests/fixtures/absolute.json.
/// </summary>
public static partial class AbsoluteNumbers
{
    /// <summary>The number in its season of each held episode numbered from the series' start: episode id → (season, number).</summary>
    public static Dictionary<string, (int Season, int Episode)> Read(IEnumerable<MediaItem> held, IEnumerable<MediaItem> virtuals, DateTimeOffset? now = null)
    {
        var own = held.Where(x => x.LocationType != "Virtual" && x.ParentIndexNumber is >= 1 && x.IndexNumber is >= 1).ToList();
        var known = virtuals.Where(x => x.ParentIndexNumber is >= 1 && x.IndexNumber is >= 1).ToList();
        var found = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);
        if (known.Count == 0) return found;
        var seasons = own.Concat(known).Select(x => x.ParentIndexNumber!.Value).Distinct().Order().ToList();
        // The season's last number at TheTVDB: its virtual episodes, and the held ones it describes (« S02E13 » to « S02E24 »
        // held, S02E01–12 missing: the second half of a season of 24, never numbered from the start).
        int Last(int season) => known.Where(x => x.ParentIndexNumber == season).Select(x => x.IndexNumber!.Value)
            .Concat(own.Where(x => x.ParentIndexNumber == season && Described(x)).Select(x => x.IndexNumberEnd ?? x.IndexNumber!.Value)).DefaultIfEmpty(0).Max();
        var at = now ?? DateTimeOffset.UtcNow;
        Spill(own, known, seasons, Last, at, found);
        var offset = 0;
        foreach (var season in seasons)
        {
            var mine = own.Where(x => x.ParentIndexNumber == season && !found.ContainsKey(x.Id)).ToList();
            var last = Last(season);
            bool Inside(MediaItem x) => x.IndexNumber > last && x.IndexNumber > offset && (x.IndexNumberEnd ?? x.IndexNumber) - offset <= last;
            var numbered = mine.Where(x => x.IndexNumber > last).ToList();
            if (offset > 0 && last > 0 && numbered.Count > 0 && numbered.All(Inside)
                && (numbered.Count == mine.Count || Follows(mine.Except(numbered).SelectMany(Numbers), numbered.SelectMany(Numbers).Select(n => n - offset).ToList())
                    && numbered.All(x => known.Any(v => v.ParentIndexNumber == season && v.IndexNumber == x.IndexNumber - offset && v.PremiereDate <= at))))
            {
                foreach (var x in numbered) found[x.Id] = (season, x.IndexNumber!.Value - offset);
                offset += last;
            }
            else offset += Math.Max(last, mine.Select(x => x.IndexNumberEnd ?? x.IndexNumber!.Value).DefaultIfEmpty(0).Max());
        }
        return found;
    }

    /// <summary>The numbers a file holds: its own, and those up to its end when it holds several.</summary>
    private static IEnumerable<int> Numbers(MediaItem x) => Enumerable.Range(x.IndexNumber!.Value, Math.Clamp((x.IndexNumberEnd ?? 0) - x.IndexNumber.Value, 0, 50) + 1);

    /// <summary>
    /// An anime followed week after week by hand, « Show - 26 » a week after « Show - 25 »: the first one, alone in its season,
    /// got its number (S02E01), and the next ones go right after it. Only after every one <paramref name="here"/> and with
    /// nothing missing before the last: an extra TheTVDB doesn't list, or a finale it doesn't describe yet, never fills a gap.
    /// </summary>
    private static bool Follows(IEnumerable<int> here, IReadOnlyCollection<int> landing)
    {
        var all = here.ToHashSet();
        if (all.Count == 0 || landing.Count == 0 || landing.Min() <= all.Max() || landing.Any(x => !all.Add(x))) return false;
        return Enumerable.Range(1, landing.Max()).All(all.Contains);
    }

    /// <summary>
    /// A pack of several seasons numbered from 1 to its end in one season (« Shingeki no Kyojin (Season 1-2) [Batch] », « - 01 »
    /// to « - 37 », all placed in season 1): the held episodes past the season's last number at TheTVDB (S01E26–37, a season
    /// of 25) belong to the seasons after it (S02E01–12), when those hold nothing or only the ones right before
    /// (<see cref="Follows"/>), are known to TheTVDB and have aired (a season announced is never filled by an episode TheTVDB
    /// doesn't list yet). TheTVDB lists a season only announced with an episode without a date: not aired (Blue Box,
    /// 2026-12-27, its finale S02E12 not described yet, renamed to S03E01). All of them land, or none (audit of 2026-11-19, R3).
    /// </summary>
    private static void Spill(List<MediaItem> own, List<MediaItem> known, List<int> seasons, Func<int, int> lastOf, DateTimeOffset now, Dictionary<string, (int, int)> found)
    {
        bool Aired(MediaItem x) => x.PremiereDate <= now;
        var filled = new HashSet<int>();
        foreach (var season in seasons)
        {
            if (filled.Contains(season)) continue;
            var last = lastOf(season);
            if (last == 0) continue;
            var past = own.Where(x => x.ParentIndexNumber == season && x.IndexNumber > last).ToList();
            // Numbered on from the season's own episodes: never a season numbered from the series' start (« S02E26 », Read).
            if (past.Count == 0 || !own.Any(x => x.ParentIndexNumber == season && x.IndexNumber <= last)) continue;
            // The seasons right after it: as many of their numbers as have aired, held ones included. One numbered from the
            // series' start (« S02E26 ») is read as such, never filled.
            var after = new List<(int Season, int Size)>();
            for (var next = season + 1; ; next++)
            {
                var listed = known.Where(x => x.ParentIndexNumber == next).ToList();
                var here = own.Where(x => x.ParentIndexNumber == next).ToList();
                if (here.Any(x => (x.IndexNumberEnd ?? x.IndexNumber) > lastOf(next))) break;
                var aired = listed.Where(Aired).Select(x => x.IndexNumber!.Value).Concat(here.SelectMany(Numbers)).DefaultIfEmpty(0).Max();
                if (aired == 0) break;
                after.Add((next, aired));
                if (!listed.All(Aired)) break;
            }
            if (after.Count == 0) continue;
            var places = new Dictionary<string, (int, int)>();
            foreach (var x in past)
            {
                (int, int)? At(int number)
                {
                    var rest = number - last;
                    foreach (var (next, size) in after)
                    {
                        if (rest <= size) return (next, rest);
                        rest -= size;
                    }
                    return null;
                }
                // A file of two episodes stays in one season: its end in the same season, right after its start.
                if (At(x.IndexNumber!.Value) is not { } start || At(x.IndexNumberEnd ?? x.IndexNumber.Value) is not { } end || end.Item1 != start.Item1) { places.Clear(); break; }
                places[x.Id] = start;
            }
            // In a season held in part, right after what it holds.
            var landed = past.Where(x => places.ContainsKey(x.Id)).GroupBy(x => places[x.Id].Item1, x => Numbers(x).Select(n => n - x.IndexNumber!.Value + places[x.Id].Item2));
            if (landed.Any(x => own.Where(o => o.ParentIndexNumber == x.Key).SelectMany(Numbers).ToList() is { Count: > 0 } here && !Follows(here, x.SelectMany(n => n).ToList()))) continue;
            if (places.Count == 0) continue;
            foreach (var (id, at) in places) { found[id] = at; filled.Add(at.Item1); }
        }
    }

    /// <summary>
    /// A held episode TheTVDB knows under its number: Jellyfin gave it an overview, or a name that is not its number
    /// (a file's: « Shingeki no Kyojin - S02E26 », « [SubsPlease] Show - 26 », « Episode 26 »).
    /// </summary>
    public static bool Described(MediaItem episode)
    {
        if (!string.IsNullOrWhiteSpace(episode.Overview)) return true;
        if (episode.Name.Trim().Length == 0 || episode.IndexNumber is not { } number) return false;
        var digits = number.ToString(CultureInfo.InvariantCulture);
        foreach (Match m in Digits().Matches(episode.Name)) if (m.Value.TrimStart('0') == digits) return false;
        return true;
    }
    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    /// <summary>The held episodes, those numbered from the start under their season's number (« S02E26 » as S02E01).</summary>
    public static List<MediaItem> Seasonal(IEnumerable<MediaItem> held, IEnumerable<MediaItem> virtuals, DateTimeOffset? now = null)
    {
        var own = held.ToList();
        var read = Read(own, virtuals, now);
        return read.Count == 0 ? own : own.Select(x => read.TryGetValue(x.Id, out var at)
            ? x with { ParentIndexNumber = at.Season, IndexNumber = at.Episode, IndexNumberEnd = x.IndexNumberEnd - x.IndexNumber + at.Episode } : x).ToList();
    }

    /// <summary>The virtual episodes the library doesn't hold under another number: those still missing or to come.</summary>
    public static List<MediaItem> Unheld(IEnumerable<MediaItem> virtuals, IEnumerable<MediaItem> held, DateTimeOffset? now = null)
    {
        var own = held.ToList();
        // A double episode held (« S01E03-E04 ») holds both: never the second « missing ».
        var doubles = own.Where(x => x.ParentIndexNumber is { } && x.IndexNumber is { } n && x.IndexNumberEnd > n).ToList();
        var known = virtuals.Where(v => !doubles.Any(x => x.ParentIndexNumber == v.ParentIndexNumber && x.IndexNumber <= v.IndexNumber && v.IndexNumber <= x.IndexNumberEnd))
            .Where(v => !InParts(v, own)).ToList();
        var read = Read(own, known, now);
        if (read.Count == 0) return known;
        var taken = new HashSet<(int, int)>();
        foreach (var x in own)
            if (read.TryGetValue(x.Id, out var at))
                for (var n = at.Episode; n <= at.Episode + ((x.IndexNumberEnd ?? x.IndexNumber!.Value) - x.IndexNumber!.Value); n++) taken.Add((at.Season, n));
        return known.Where(x => !(x.ParentIndexNumber is { } s && x.IndexNumber is { } n && taken.Contains((s, n)))).ToList();
    }

    /// <summary>
    /// An episode TheTVDB also lists in parts, held as those parts: two held episodes or more of its season aired the same
    /// day, none of them the next one (Monogatari's Book Order: « Ougi Formula » whole as S13E1, its halves as S13E20–21,
    /// all on 3 October 2015; ogsas, 2026-11-19, « E1 · Not in your library »). A first episode missing from a premiere of
    /// three the same day stays missing: the second one is the next.
    /// </summary>
    public static bool InParts(MediaItem episode, IReadOnlyCollection<MediaItem> held)
    {
        if (episode is not { PremiereDate: { } aired, ParentIndexNumber: { } season, IndexNumber: { } number }) return false;
        var day = aired.UtcDateTime.Date;
        var same = held.Where(x => x.ParentIndexNumber == season && x.IndexNumber is not null && x.PremiereDate?.UtcDateTime.Date == day).ToList();
        return same.Count >= 2 && same.All(x => x.IndexNumber > number + 1);
    }

    /// <summary>
    /// The files to rename so Jellyfin finds each episode under its season's number: of <paramref name="placed"/> (the
    /// files Mira put in the library, video and subtitles), those of a held episode numbered from the start, named as
    /// Mira names them (« Show - S02E26.mkv », « Show - S02E26.fr.srt ») → the same with the season's number
    /// (« Show - S02E01 »). Empty when nothing is to rename, or when a new name is taken (by a file of the library or
    /// another of the list).
    /// </summary>
    public static List<(string From, string To)> Renames(IEnumerable<string> placed, IEnumerable<MediaItem> held, IEnumerable<MediaItem> virtuals, Func<string, bool> exists)
    {
        var files = placed.ToList();
        var own = held.ToList();
        var read = Read(own, virtuals);
        var renames = new List<(string From, string To)>();
        foreach (var episode in own)
        {
            if (episode.Path is not { Length: > 0 } path || !read.TryGetValue(episode.Id, out var at)) continue;
            if (!files.Contains(path, StringComparer.OrdinalIgnoreCase)) continue;
            // Either separator: a Windows server's paths read the same anywhere.
            var start = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\')) + 1;
            var dot = path.LastIndexOf('.');
            var name = dot > start ? path[start..dot] : path[start..];
            var matches = Code().Matches(name);
            if (matches.Count != 1 || matches[0] is not { } code || int.Parse(code.Groups[1].Value, CultureInfo.InvariantCulture) != episode.ParentIndexNumber || int.Parse(code.Groups[2].Value, CultureInfo.InvariantCulture) != episode.IndexNumber) continue;
            var span = code.Groups[3].Success ? int.Parse(code.Groups[3].Value, CultureInfo.InvariantCulture) - int.Parse(code.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
            var fresh = $"S{at.Season:00}E{at.Episode:00}" + (span > 0 ? $"-E{at.Episode + span:00}" : "");
            var oldStem = path[..(start + name.Length)];
            var folder = path[..start];
            // Into another season (a pack of two seasons numbered 1 to 37 in season 1): its season's folder beside this one,
            // named as this one is (« Season 01 » gives « Season 02 », « Saison 1 » « Saison 2 »).
            if (at.Season != episode.ParentIndexNumber && start > 1)
            {
                var parentEnd = start - 1;
                var parentStart = Math.Max(path.LastIndexOf('/', parentEnd - 1), path.LastIndexOf('\\', parentEnd - 1)) + 1;
                var parent = path[parentStart..parentEnd];
                if (ReleaseName.SeasonOfFolder(parent) == episode.ParentIndexNumber)
                    folder = path[..parentStart] + MediaPlanner.SeasonName([parent], at.Season) + path[parentEnd];
            }
            var newStem = folder + name[..code.Index] + fresh + name[(code.Index + code.Length)..];
            // The episode's file and those beside it with its name: « .fr.srt », « .en.forced.ass ».
            foreach (var file in files.Where(f => f.StartsWith(oldStem + ".", StringComparison.OrdinalIgnoreCase)))
                renames.Add((file, newStem + file[oldStem.Length..]));
        }
        var sources = renames.Select(x => x.From).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var targets = renames.Select(x => x.To).ToList();
        if (targets.Distinct(StringComparer.OrdinalIgnoreCase).Count() != targets.Count || targets.Any(x => !sources.Contains(x) && exists(x))) return [];
        // A rename onto a file the list moves itself: never in the order they come (S03E38 → S03E01 takes no held name).
        if (targets.Any(sources.Contains)) return [];
        return renames;
    }

    /// <summary>
    /// What Jellyfin wrote beside a renamed episode under its old name, when it saves pictures and NFO files with the media
    /// (« Show - S04E60.nfo », « Show - S04E60-thumb.jpg »): the picture follows the episode (dropped when its new name is
    /// taken: Jellyfin wrote one already), the NFO goes, its numbers being the old ones (Jellyfin writes a new one). Without
    /// it they stay behind (ogsas, 2026-11-18: 104 of them in Shingeki no Kyojin's seasons 3 and 4).
    /// </summary>
    public static (List<(string From, string To)> Moves, List<string> Deletes) Beside(IReadOnlyList<(string From, string To)> renames, Func<string, bool> exists)
    {
        var moving = renames.Select(x => x.From).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var moves = new List<(string From, string To)>(); var deletes = new List<string>();
        foreach (var (from, to) in renames)
        {
            if (!ReleaseName.VideoExtensions.Contains(Path.GetExtension(from))) continue;
            var oldStem = from[..^Path.GetExtension(from).Length]; var newStem = to[..^Path.GetExtension(to).Length];
            var nfo = oldStem + ".nfo";
            if (!moving.Contains(nfo) && exists(nfo)) deletes.Add(nfo);
            var thumb = oldStem + "-thumb.jpg";
            if (moving.Contains(thumb) || !exists(thumb)) continue;
            if (exists(newStem + "-thumb.jpg")) deletes.Add(thumb); else moves.Add((thumb, newStem + "-thumb.jpg"));
        }
        return (moves, deletes);
    }

    /// <summary>
    /// The series of <paramref name="series"/> (id, folder) whose folder holds <paramref name="file"/>, the deepest one:
    /// the series a placed episode belongs to now, when the id kept at its placing names no series any more (Jellyfin made
    /// the series again after its folder was renamed or identified otherwise: Shingeki no Kyojin's season 2, 2026-11-18).
    /// </summary>
    public static string? SeriesOf(string file, IEnumerable<(string Id, string Folder)> series)
    {
        static string Norm(string path) => path.Replace('\\', '/').TrimEnd('/');
        var target = Norm(file);
        return series.Where(x => x.Folder.Length > 0 && target.StartsWith(Norm(x.Folder) + "/", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Folder.Length).Select(x => x.Id).FirstOrDefault();
    }

    // « S02E26 », « S02E26-E27 », « S02E26-27 », a word of its own.
    [GeneratedRegex(@"(?<![A-Za-z0-9])S(\d{1,2})E(\d{1,4})(?:-E?(\d{1,4}))?(?![A-Za-z0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex Code();
}
