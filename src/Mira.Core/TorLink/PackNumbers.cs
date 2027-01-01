using System.Globalization;
using System.Text.RegularExpressions;

namespace Mira.Core;

/// <summary>
/// The episodes' numbers of a pack that no file says in a way a name alone can be trusted for (« BanG.Dream.01.VOSTFR »,
/// « [SlamDunk][001][1080P] », « Bleach.110.FRENCH », « 犬夜叉：第001集 »): told by the files side by side. The same words, then
/// a number that changes from a file to the next: that number is the episode's, wherever it stands and whatever surrounds it.
/// Read one by one, a whole series was one film in as many versions (112 of 1,648 real packs, 2026-12-31).
/// </summary>
internal static partial class PackNumbers
{
    /// <summary>A number a file's name holds: the words before it (their <see cref="ReleaseName.Key"/>), and where it stands.</summary>
    private readonly record struct Spot(string Before, int Value, int Digits, int Start, int End, bool Marked);

    /// <summary>
    /// The files under names <see cref="ReleaseName.Episode"/> reads (« BanG.Dream - 01 VOSTFR »), those of no such number left as
    /// they are; null when nothing changes. Only names it reads nothing in are looked at. <paramref name="asked"/>: a show was
    /// asked for. <paramref name="lasts"/>: how long a video lasts, null when nothing is there to measure (a link's list).
    /// </summary>
    public static List<SourceFile>? Read(string torrentName, IReadOnlyList<SourceFile> files, MediaKind? asked, Func<SourceFile, TimeSpan?>? lasts)
    {
        var show = ReleaseName.Key(ReleaseName.Show(torrentName).Title); var season = ReleaseName.Season(torrentName);
        var videos = files.Where(f => ReleaseName.IsVideo(f.RelativePath) && !ReleaseName.IsSample(f.RelativePath) && !MediaPlanner.IsBonus(f) && !Disc().IsMatch(f.RelativePath)).Distinct().ToList();
        var unread = videos.Where(f => !Says(f, season)).ToList();
        if (unread.Count == 0) return null;
        var renamed = new Dictionary<SourceFile, string>();
        // « [S01.E01] Sailor Moon Crystal »: all said, in brackets that names are read without.
        foreach (var file in unread)
            if (Bracketed().Match(Stem(file)) is { Success: true } m) renamed[file] = Name(file, m.Index, m.Index + m.Length, m.Groups["n"].Value);
        unread.RemoveAll(renamed.ContainsKey);

        // A pack whose episodes say « S03E04 »: what is numbered in it under another name than theirs is its podcasts and its
        // making-of (« Inside Breaking Bad/301 Commentary »), never an episode.
        var coded = videos.Where(f => Coded().IsMatch(Stem(f))).ToList();
        var titles = coded.Select(f => ReleaseName.ShowKey(Path.GetFileName(f.RelativePath))).Where(x => x.Length > 0).ToHashSet(StringComparer.Ordinal);
        if (coded.Count * 3 <= videos.Count && !titles.Contains(show)) titles.Clear();

        // « 1 - Show/01.mp4 » beside « 2 - Saison 2/Show S02E01 »: its folder says the show.
        bool InTitle(SourceFile f) => ReleaseName.Parts(f.RelativePath) is { Length: > 1 } parts && titles.Contains(ReleaseName.Key(MediaPlanner.WithoutOrder(parts[^2])));
        var spots = unread.ToDictionary(f => f, f => Spots(f).Where(s => titles.Count == 0 || titles.Any(t => s.Before == t || s.Before.StartsWith(t + " ", StringComparison.Ordinal)) || s.Before.Length == 0 && InTitle(f)).ToList()); var runs = new Dictionary<string, List<(SourceFile File, Spot Spot)>>(StringComparer.Ordinal);
        // The run of the most files first (« [0350] Advanced Challenge 34 » in « Pokemon 001-704 »), then of the longest words:
        // « Digimon Adventure 02 05 » is one of « Digimon Adventure 02 », never a second « Digimon Adventure 02 ».
        while (spots.SelectMany(x => x.Value.DistinctBy(s => s.Before).Select(s => (File: x.Key, Spot: s))).GroupBy(x => x.Spot.Before).Select(g => (Words: g.Key, Files: Alone(g.ToList())))
            .Where(x => IsRun(x.Files)).OrderByDescending(x => x.Files.Count).ThenByDescending(x => x.Words.Length).FirstOrDefault() is { Files: { } found } best)
        {
            runs[best.Words] = found;
            foreach (var (file, _) in found) spots.Remove(file);
        }
        if (runs.Count > 0)
        {
            static long Middle(IEnumerable<SourceFile> of) => of.Select(x => x.Length).Order().ToList() is { Count: > 0 } sizes ? sizes[sizes.Count / 2] : 0;
            var numbered = videos.Except(unread).Where(f => !renamed.ContainsKey(f)).ToList();
            var sizes = numbered.GroupBy(x => ReleaseName.ShowKey(Path.GetFileName(x.RelativePath))).Select(g => (Words: g.Key, Size: Middle(g))).Concat(runs.Select(x => (Words: x.Key, Size: Middle(x.Value.Select(y => y.File))))).Where(x => x.Words.Length > 0).ToList();
            // Three storyboards numbered beside films (« Storyboard 2 »): a pack of what its numbers do not count.
            if (numbered.Count == 0 && runs.Values.SelectMany(x => x).Sum(x => x.File.Length) * 5 < videos.Except(runs.Values.SelectMany(x => x).Select(x => x.File)).Sum(x => x.Length)) runs.Clear();
            var taken = videos.Except(runs.Values.SelectMany(x => x).Select(x => x.File)).Select(f => Said(f, renamed.GetValueOrDefault(f))).OfType<(string, int, int)>().ToHashSet();
            var places = numbered.Select(f => (Path.GetDirectoryName(f.RelativePath), Said(f, null)?.Item3)).ToHashSet();
            foreach (var (words, run) in runs.OrderByDescending(x => x.Value.Count).ToList())
            {
                // « Aria - Picture Drama 1 » beside the episodes: what accompanies a show, much smaller, keeps no number of it. Nor
                // what says again numbers its show already has (« Show OAD - Lost Girls 01 » beside « Show OAD - 01 »).
                var said = run.Select(x => Said(x.File, Name(x.File, x.Spot))).OfType<(string, int, int)>().ToList();
                // Beside « S01E01 », a few numbers of no season (« Turn 12.06 », « Turn 12.31 ») are no episodes.
                if (titles.Count > 0 && run.Count < 6 && !run.Any(x => ReleaseName.InSpecialsFolder(x.File.RelativePath) || MediaPlanner.SeasonOfFolders(ReleaseName.Parts(x.File.RelativePath)) is not null) || sizes.Any(x => words.StartsWith(x.Words + " ", StringComparison.Ordinal) && Middle(run.Select(y => y.File)) * 3 < x.Size) || !Episodes(torrentName, words, run, asked, lasts) || said.Count(taken.Contains) * 2 >= run.Count
                    // « [Hellsing][01] » beside « Hellsing - 01 », in a folder of its own: the same show in another edition, its numbers
                    // said twice, never a film. In one folder (« Amagami SS - 01 », « Amagami SS+ 01 »): something else.
                    && !(said.All(x => x.Item1.StartsWith(words + "|", StringComparison.Ordinal)) && !run.Any(x => places.Contains((Path.GetDirectoryName(x.File.RelativePath), x.Spot.Value))))) runs.Remove(words);
                else taken.UnionWith(said);
            }
        }
        if (runs.Count == 0 && renamed.Count == 0) return null;
        // « 2401 Horton Hatches the Egg » in season 24: its episode 1, as old season packs number them.
        foreach (var folder in runs.Values.SelectMany(x => x).GroupBy(x => Path.GetDirectoryName(x.File.RelativePath)).Select(g => g.ToList()))
        {
            var coded100 = folder.Count > 1 && MediaPlanner.SeasonOfFolders(ReleaseName.Parts(folder[0].File.RelativePath)) is >= 10 and var hundreds && folder.All(x => x.Spot.Value / 100 == hundreds && x.Spot.Value % 100 > 0);
            foreach (var (file, spot) in folder) renamed[file] = Name(file, coded100 ? spot with { Value = spot.Value % 100 } : spot);
        }
        // Their subtitles say the same number the same way.
        foreach (var file in files.Where(f => ReleaseName.IsSubtitle(f.RelativePath) && !Says(f, season)))
            if (Bracketed().Match(Stem(file)) is { Success: true } m) renamed[file] = Name(file, m.Index, m.Index + m.Length, m.Groups["n"].Value);
            else if (Spots(file).Where(s => runs.ContainsKey(s.Before)).OrderByDescending(s => s.Before.Length).Take(1).ToList() is [var spot]) renamed[file] = Name(file, spot);
        return files.Select(f => renamed.TryGetValue(f, out var name) ? f with { RelativePath = f.RelativePath[..^ReleaseName.Parts(f.RelativePath)[^1].Length] + name } : f).ToList();
    }

    /// <summary>
    /// A run without what says again one of its numbers in another shape: « [Black Butler 2][OVA1] » beside « [Black Butler][02] »,
    /// whose « 2 » is its title's; nor what only has that number in its title.
    /// </summary>
    private static List<(SourceFile File, Spot Spot)> Alone(List<(SourceFile File, Spot Spot)> files)
    {
        static (string?, int) Place((SourceFile File, Spot Spot) x) => (Path.GetDirectoryName(x.File.RelativePath), x.Spot.Value);
        if (files.Select(Place).Distinct().Count() == files.Count) return files;
        // « Fairy Tail 100 Years Quest 06 » beside « Fairy Tail 099 »: one number said again and again, those of its files after it.
        if (files.GroupBy(Place).Where(g => g.Count() > 3).ToList() is [var same] && same.Count() < files.Count && same.SelectMany(x => Spots(x.File).Where(s => s.Start > x.Spot.Start).Select(s => (x.File, Spot: s))).GroupBy(x => x.Spot.Before).MaxBy(g => g.Count())?.ToList() is { Count: > 3 } after
            && after.Select(x => x.Spot.Value).Distinct().Count() == after.Count) files = files.Where(x => after.All(y => y.File != x.File)).ToList();
        static char Shape((SourceFile File, Spot Spot) x) => x.Spot.End - x.Spot.Digits is > 0 and var at ? Stem(x.File)[at - 1] : ' ';
        var usual = files.GroupBy(Shape).MaxBy(g => g.Count())!; var said = usual.Select(Place).ToHashSet();
        return files.Where(x => Shape(x) == usual.Key || !said.Contains(Place(x))).ToList();
    }

    /// <summary>The same words before three numbers or more, or before what announces an episode, hardly ever the same one twice; not years.</summary>
    private static bool IsRun(List<(SourceFile File, Spot Spot)> files) =>
        (files.Select(x => x.Spot.Value).Distinct().Count() is var count && count >= 3 || count == 2 && files.All(x => x.Spot is { Digits: 2, Value: 1 or 2 } && OfShow(x.File) && OneAndTwo().IsMatch(ReleaseName.Parts(x.File.RelativePath)[^2])) || files.All(x => x.Spot.Marked && x.Spot.Digits > 1))
        && files.Select(x => (Path.GetDirectoryName(x.File.RelativePath), x.Spot.Value)).Distinct().Count() * 5 >= files.Count * 4
        && files.Count(x => x.Spot is { Marked: false, Digits: 4, Value: >= 1900 and < 2100 }) * 2 < files.Count;

    [GeneratedRegex(@"(?<![0-9])0?1\s*[-~]\s*0?2(?![0-9])")] private static partial Regex OneAndTwo();
    /// <summary>In a folder that says a show (« [头文字D 最终季][01-04TV全集] », « 2011 Appleseed XIII_TV »), not films.</summary>
    private static bool OfShow(SourceFile file) => ReleaseName.Parts(file.RelativePath) is { Length: > 2 } parts && ShowWords().IsMatch(parts[^2]) && !FilmWords().IsMatch(parts[^2]);
    /// <summary>In a folder that says films, and no show.</summary>
    private static bool OfFilm(SourceFile file) => ReleaseName.Parts(file.RelativePath) is { Length: > 2 } parts && FilmWords().IsMatch(parts[^2]) && !ShowWords().IsMatch(parts[^2]);

    /// <summary>The show, the season and the episode a file says, under the name it is read by.</summary>
    private static (string, int, int)? Said(SourceFile file, string? name)
    {
        var parts = ReleaseName.Parts(file.RelativePath); if (name is not null) parts = [.. parts[..^1], name];
        // « K-ON! 2009 - EP01 » beside « [K-ON!!][01] »: of another year, another show's.
        return MediaPlanner.NumberSaid(parts) is { } number ? ($"{ReleaseName.ShowKey(parts[^1])}|{ReleaseName.Show(parts[^1]).Year}", number.Season, number.Episode) : null;
    }

    /// <summary>Its name says an episode already, alone or, when it starts with its number, in the season its folder or the pack says.</summary>
    private static bool Says(SourceFile file, int? season)
    {
        var parts = ReleaseName.Parts(file.RelativePath);
        // « 疾風伝 第290話 「力-Chikara- 1」 »: the episode announced, not a number of its title.
        if (Counted().IsMatch(parts[^1]) && ReleaseName.Episode(parts[^1], allowAbsolute: false) is null) return false;
        return ReleaseName.Episode(parts[^1], allowAbsolute: true) is not null || ReleaseName.HalfEpisode(parts[^1], allowAbsolute: true) is not null
            || (MediaPlanner.SeasonOfFolders(parts) ?? season) is not null && ReleaseName.LeadingEpisode(parts[^1], "") is not null;
    }

    /// <summary>Whether files numbered in a row are episodes, not a pack of films (« 01 - Dr No », « Rocky 01 »).</summary>
    private static bool Episodes(string torrentName, string words, List<(SourceFile File, Spot Spot)> run, MediaKind? asked, Func<SourceFile, TimeSpan?>? lasts)
    {
        if (asked is MediaKind.Series or MediaKind.Anime || run.Count(x => x.Spot.Marked) * 2 > run.Count) return true;
        var times = lasts is null ? [] : run.Select(x => lasts(x.File)).OfType<TimeSpan>().ToList();
        if (times.Count * 2 > run.Count) return times.Count(x => x < TimeSpan.FromHours(1)) * 2 > times.Count && !FilmWords().IsMatch(words);
        // Nothing to measure (a link's list, an old .avi). « Rocky 2 »: a single digit after a title is a film's as much as an
        // episode's, unless there are more than nine; films say their year, or the pack says films; ten under one title are a
        // show's, and so are fewer when the pack says a show or they are as small as episodes.
        var numbers = run.Select(x => x.Spot.Value).Distinct().Count();
        if (numbers < 10 && run.Any(x => x.Spot.Digits < 2)) return false;
        var after = run.Select(x => Span().Replace(Stem(x.File)[x.Spot.End..], " ")).ToList();
        // « 01. Princess Tutu (2000) », « 02. Princess Tutu (2000) »: one title and one year after them all, a show's.
        var films = after.Select(x => ReleaseName.Movie("- " + x)).Select(x => (Title: ReleaseName.Key(x.Title), x.Year)).ToList();
        if (films.Count(x => x.Year is not null) * 2 >= run.Count) return numbers >= 4 && films.Distinct().Count() == 1;
        var size = run.Select(x => x.File.Length).Order().ElementAt(run.Count / 2);
        var untitled = films.Select(x => x.Title).Distinct().Count() * 2 < run.Count;
        if (FilmWords().IsMatch(words)) return numbers >= 10 && size < 600_000_000;
        // « Fairy Tail 100 Years Quest 01 » to « 25 »: one after the other from the first, nothing said after them.
        var row = films.All(x => x.Title.Length == 0) && run.Min(x => x.Spot.Value) < 2 && run.Max(x => x.Spot.Value) == run.Min(x => x.Spot.Value) + numbers - 1;
        // « [1973.03] Mazinger_MOVIE/08. Mazinger Z! »: films, each in a folder that says so, whatever their numbers and their size.
        if (words.Length == 0 && run.Count(x => OfFilm(x.File)) * 2 > run.Count) return false;
        // « Ranma ½ TV + Movies + OVAs »: 161 numbers are its show's, and so are the thirteen of « 2011 Appleseed XIII_TV ».
        if (FilmWords().IsMatch(torrentName)) return numbers >= 10 && (size < 600_000_000 || row || numbers >= 30 && (untitled || ShowWords().IsMatch(torrentName)) || run.All(x => OfShow(x.File))) || films.All(x => x.Title.Length == 0) && run.All(x => OfShow(x.File));
        if (ShowWords().IsMatch(torrentName)) return true;
        // « The Animatrix 01 » to « 09 », nothing said after their numbers: no films, whose numbers have a name or one digit.
        return numbers < 10 ? words.Length > 0 && (size < 400_000_000 || numbers > 3 && size < 1_500_000_000 && row)
            : size < 600_000_000 || words.Length > 0 || !MediaPlanner.Collection(torrentName) && Alike(run) || untitled;
    }

    /// <summary>As large as one another, like the episodes of a season (« 01 The Girl Who Fell from the Sky », 26 times 5.7 GB): films never are.</summary>
    private static bool Alike(List<(SourceFile File, Spot Spot)> run)
    {
        var sizes = run.Select(x => x.File.Length).Order().ToList();
        return sizes[sizes.Count * 3 / 4] <= sizes[sizes.Count / 4] * 1.3;
    }

    private static string Stem(SourceFile file) => ReleaseName.StripExtension(ReleaseName.Parts(file.RelativePath)[^1]);

    /// <summary>The numbers a name holds that may be an episode's: never a size, a codec, a checksum, a date, a year, nor a volume's, a part's, a season's, a film's or an opening's.</summary>
    private static List<Spot> Spots(SourceFile file)
    {
        var stem = Stem(file); var found = new List<Spot>(); var aside = NotNumbers().Matches(stem);
        // « 04. Monogatari Series Second Season/… Second Season 01 »: in an order of its own, a title whole, its episodes as they are.
        var whole = ReleaseName.Parts(file.RelativePath) is { Length: > 1 } parts && MediaPlanner.Ordered(parts[^2]);
        foreach (Match m in AnyNumber().Matches(stem))
        {
            if (aside.Any(x => x.Index <= m.Index && x.Index + x.Length > m.Index)) continue;
            var before = stem[..m.Index]; var marked = false;
            if (Marker().Match(before) is { Success: true } marker) { marked = marker.Groups["w"].Length > 0 || Counter().IsMatch(stem[(m.Index + m.Length)..]) && marker.Value.Contains('第'); before = before[..marker.Index]; }
            // « Railgun S 01 »: its title's letter, never the season of « S01 ».
            if (OtherCount().IsMatch(before) && !(m.Length > 1 && before.Length < m.Index && before.EndsWith(" S", StringComparison.Ordinal)) && (whole || !NamedSeason().IsMatch(before)) || !marked && m.Index > 0 && char.IsLetter(stem[m.Index - 1]) && Glued().Match(before).Length < 3) continue;
            var value = int.Parse(m.ValueSpan, CultureInfo.InvariantCulture);
            var words = Group().Match(before) is { Success: true } group && before[group.Length..].Any(char.IsLetter) ? before[group.Length..] : before;
            found.Add(new(ReleaseName.Key(words), value, m.Length, before.Length, m.Index + m.Length, marked));
        }
        return found;
    }

    /// <summary>
    /// The name with its number written as names are read: « [SlamDunk][001][1080P] » gives « [SlamDunk] - 001 [1080P] ». A name
    /// that starts with no group says « Episode 001 »: a bare number after a dash is how fansubs number an anime.
    /// </summary>
    private static string Name(SourceFile file, Spot spot)
    {
        var stem = Stem(file); var number = (Group().IsMatch(stem) ? "- " : "- Episode ") + spot.Value.ToString("00", CultureInfo.InvariantCulture); var end = spot.End;
        if (AfterNumber().Match(stem[end..]) is { Success: true } last && int.Parse(last.Groups["n"].ValueSpan, CultureInfo.InvariantCulture) is var second && second > spot.Value && second < spot.Value + 10) { number += last.Value; end += last.Length; }
        return Name(file, spot.Start, end, number);
    }
    private static string Name(SourceFile file, int start, int end, string number)
    {
        var stem = Stem(file);
        // « Ojamajo.Doremi.01.v2 »: its dots are spaces, and stay so beside the ones written here.
        if (stem.Count(c => c == '.') is > 0 and var dots && dots >= stem.Count(c => c == ' ')) stem = stem.Replace('.', ' ');
        var (before, after) = (stem[..start].TrimEnd(Around), stem[end..].TrimStart(Closing));
        // « Gintama (Suberanai Hanashi 01) »: what was open before the number is closed.
        if (before.LastIndexOf('(') > before.LastIndexOf(')')) before += ')';
        if (before.LastIndexOf('[') > before.LastIndexOf(']')) before += ']';
        // « Hellsing_TV/[Hellsing][01][DVDRIP] »: a title where a group's name stands, its folder says so; the brackets stay, an anime's.
        if (OnlyGroup().Match(before) is { Success: true } only && ReleaseName.Key(only.Groups["t"].Value) is { Length: > 0 } words
            && ReleaseName.Parts(file.RelativePath).SkipLast(1).Any(x => (ReleaseName.Key(ReleaseName.Show(x).Title) + " ").StartsWith(words + " ", StringComparison.Ordinal))) before += " " + only.Groups["t"].Value;
        return $"{before} {number} {after}".Trim() + Path.GetExtension(file.RelativePath);
    }
    [GeneratedRegex(@"^\s*\[(?<t>[^\[\]]*\p{L}[^\[\]]*)\]$")] private static partial Regex OnlyGroup();
    private static readonly char[] Around = [' ', '.', '_', '-', '–', '~', '#', '[', '(', '{', '【', '：', ':', ','];
    private static readonly char[] Closing = [' ', '.', '_', '~', ']', ')', '}', '】', ':', '：', ','];

    [GeneratedRegex(@"(?:^|[\\/])BDMV[\\/]", RegexOptions.IgnoreCase)] internal static partial Regex Disc();
    [GeneratedRegex(@"[\[({【]\s*(?<n>S\d{1,2}[\s._-]*E\d{1,4}(?:-?E?\d{1,4})?|\d{1,2}x\d{2,3})\s*[\])}】]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bracketed();
    [GeneratedRegex(@"(?<![\p{L}0-9])S(?:(?:19|20)\d{2}|\d{1,2})[\s._-]*E\d{1,4}(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Coded();
    // « 7.5 » and « 5.1 » are one number each; what follows « 01 » may be its version (« 01v2 ») or a counter (« 001集 »).
    [GeneratedRegex(@"(?<![0-9])(?<!(?<![0-9])[0-9][.,])[0-9]{1,4}(?![0-9]|[.,][0-9](?![0-9])|(?<=(?<![0-9])[0-9])[.,][0-9]{2}(?![0-9]))(?=v[0-9]|[^\p{L}]|[集話话回화]|(?:[HS]D|END|FIN|RAW)(?!\p{L})|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AnyNumber();
    [GeneratedRegex(@"(?<![0-9A-F])[0-9A-F]{8}(?![0-9A-F])|\((?:19|20)[0-9]{2}(?:\s*[-–]\s*(?:(?:19|20)?[0-9]{2})?)?\)|(?<![0-9])(?:19|20)[0-9]{2}[-._ ][01]?[0-9][-._ ][0-3]?[0-9](?![0-9])|(?<![\p{L}0-9])(?:[xh][. ]?26[456]|(?:DDP?|E?AC-?3|AAC|DTS|FLAC|OPUS|MP|LPCM|PCM|HI|Hi)[ .]?[0-9]+(?:\.[0-9])?|[0-9]{1,2}[ -]?bits?|[0-9]{3,4}[pi]|v[0-9])(?![\p{L}0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotNumbers();
    // What announces an episode, with what opens it: « Épisode 01 », « [ Episode 01 », « E01 », « #01 », « 第01 ».
    [GeneratedRegex(@"[\s._\-–~\[({【：:]*(?<w>(?<!\p{L})(?:(?:[ÉE]pisodes?|Epis[oó]dio|Episodi|Ep|E|Folge|Jakso|Cap[ií]tulo|Odcinek|Avsnitt|Aflevering|Серия|Серія|Эпизод)[\s._-]*|#\s*)|第\s*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Marker();
    [GeneratedRegex(@"(?<!\p{L})(?:Vol(?:ume)?|Dis[ck]|CD|DVD|BD|Parte?|Partie|Pt|Movies?|Films?|Filme|Seasons?|Saisons?|Staffel|Temporada|S|Books?|Livre|Tome|OVAs?|OADs?|ONA|SPs?|Specials?|Speciale?|NC\s?(?:OP|ED)|OP|ED|Openings?|Endings?|PVs?|CMs?|Menus?|Trailers?|Teasers?|Previews?|Interviews?|Commentary|Tracks?|Bonus|Extras?|Omake|Credits|Scenes?|Making[ ._-]of|Picture[ ._-]Dramas?|劇場版|剧场版|映画)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OtherCount();
    // « Second Season 01 »: the season said already, its episode after it.
    [GeneratedRegex(@"(?<!\p{L})(?:First|Second|Third|Fourth|Fifth|Final|Last|[0-9](?:st|nd|rd|th))[ ._]+Season$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamedSeason();
    [GeneratedRegex(@"[A-Za-z]+$")] private static partial Regex Glued();
    [GeneratedRegex(@"^\s*\[(?![0-9\s]*\])[^\[\]]*\]")] private static partial Regex Group();
    [GeneratedRegex(@"^\s*[集話话回화]")] private static partial Regex Counter();
    [GeneratedRegex(@"第\s*[0-9０-９]{1,4}\s*[集話话回]")] private static partial Regex Counted();
    // « 147-148 »: two episodes in one file.
    [GeneratedRegex(@"^\s?-\s?(?<n>[0-9]{2,4})(?![0-9\p{L}])", RegexOptions.CultureInvariant)] private static partial Regex AfterNumber();
    [GeneratedRegex(@"(?:19|20)[0-9]{2}\s*[-–—]\s*(?:19|20)?[0-9]{2}")] private static partial Regex Span();
    [GeneratedRegex(@"(?<!\p{L})(?:TV|Series|S[ée]ries?|OVAs?|OADs?|Seasons?|Saisons?|Eps?|[ÉE]pisodes?)(?!\p{L})|[集話话]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ShowWords();
    [GeneratedRegex(@"(?<!\p{L})(?:Movies?|Films?|Cinema|Gekij(?:ou?|ō)[ -]?ban|(?:Tri|Quadri|Tetra|Penta|Hexa)log(?:y|ie))(?!\p{L})|劇場版|剧场版|映画", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    internal static partial Regex FilmWords();
}
