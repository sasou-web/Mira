using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Mira.Core;

/// <summary>A subtitle file of a season's pack: its name (the one inside the .zip for an entry of one) and its content.</summary>
public sealed record PackFile(string Name, byte[] Data);
/// <summary>A file of the pack and the episode it goes with (null: none found, to choose by hand), with what its name says.</summary>
public sealed record PackMatch(PackFile File, MediaItem? Episode, (string Format, string Language, bool Forced, bool HearingImpaired) Guess);

/// <summary>
/// « Sous-titres d'une saison » (ogsas, 2026-11-20): a .zip or several subtitle files chosen at once for a season, each
/// put on its episode from its name (« S10E03 », « E03 », « - 03 », a number counted from the start of the series),
/// its language read as for one file (<see cref="JellyfinSubtitles.Guess"/>), then kept on Jellyfin one by one.
/// </summary>
public static class SeasonSubtitles
{
    /// <summary>Most files a pack is read for: more is no season's subtitles.</summary>
    public const int MaxFiles = 400;
    // [0-9], never \d: it takes every alphabet's digits, which int.Parse refuses.
    private static readonly Regex SeasonEpisode = new(@"(?<![a-z0-9])s([0-9]{1,2})[ ._-]?e([0-9]{1,4})(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Crossed = new(@"(?<![a-z0-9])([0-9]{1,2})x([0-9]{2,4})(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex EpisodeTag = new(@"(?<![a-z0-9])(?:e|ep|episode|épisode)[ ._-]?([0-9]{1,4})(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Dashed = new(@"\s-\s([0-9]{1,4})(?:v[0-9])?(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Bare = new(@"(?<![a-z0-9])(?<![0-9]\.)([0-9]{1,4})(?:v[0-9])?(?![0-9]|p\b|bit|x|\.[0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // « Season 2 », « 2nd Season », « Saison 2 »: the season's own number, never the episode's.
    private static readonly Regex SeasonWord = new(@"(?<![a-z0-9])(?:(?:season|saison)[ ._-]*[0-9]{1,2}(?![0-9])|[0-9]{1,2}(?:st|nd|rd|th|er|re|ere|ère|e|eme|ème)[ ._-]+(?:season|saison)(?![a-z]))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Digits = new("[0-9]+", RegexOptions.CultureInvariant);
    private static readonly Regex Bracketed = new(@"\[[^\]]*\]|\([^)]*\)", RegexOptions.CultureInvariant);

    /// <summary>
    /// The season and episode a file's name gives: « S10E03 » or « 10x03 » (season and episode), else « E03 », « Ep 3 »,
    /// else « - 03 », else the first number standing alone outside brackets that is no season (« 2nd Season »), year,
    /// resolution or codec (« Show - 03 [1080p] »). Null when it gives none.
    /// </summary>
    public static (int? Season, int Episode)? Number(string fileName)
    {
        var name = Stem(fileName);
        if (Tagged(name) is { } tagged) return tagged;
        if (Dashed.Match(name) is { Success: true } d && int.Parse(d.Groups[1].Value) is > 0 and < 1900 and var dashed) return (null, dashed);
        return Alone(name).Select(x => ((int?, int)?)(null, x.Value)).FirstOrDefault();
    }
    /// <summary>
    /// The same for files chosen together: without « S10E03 » or « E03 », the episode is the number that changes from one
    /// name to the next, not the one of the title (« Show 2 01 », « Show 2 02 »: twelve files all went on episode 2). The
    /// most varied of them when several do (« Show 1 01 »… « Show 2 12 »), else the name read alone (<see cref="Number"/>).
    /// </summary>
    public static IReadOnlyList<(int? Season, int Episode)?> Numbers(IReadOnlyList<string> fileNames)
    {
        var read = fileNames.Select(x => Stem(x) is var name && Tagged(name) is null ? Alone(name).ToList() : []).ToList();
        var values = read.SelectMany(x => x).GroupBy(x => x.Before, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Value).Distinct().Count(), StringComparer.OrdinalIgnoreCase);
        return fileNames.Select((name, i) => read[i].Where(x => values[x.Before] > 1).ToList() is { Count: > 0 } changing
            ? (null, changing.MaxBy(x => values[x.Before]).Value) : Number(name)).ToList();
    }
    private static string Stem(string fileName) => string.Concat(Path.GetFileNameWithoutExtension(fileName).Select(c => c is >= '０' and <= '９' ? (char)(c - '０' + '0') : c));
    private static (int? Season, int Episode)? Tagged(string name)
    {
        if (SeasonEpisode.Match(name) is { Success: true } se) return (int.Parse(se.Groups[1].Value), int.Parse(se.Groups[2].Value));
        if (Crossed.Match(name) is { Success: true } x) return (int.Parse(x.Groups[1].Value), int.Parse(x.Groups[2].Value));
        return EpisodeTag.Match(name) is { Success: true } e ? (null, int.Parse(e.Groups[1].Value)) : null;
    }
    /// <summary>The numbers standing alone in a name, each with the text before it (its own numbers as « # »): the same place in another file's name.</summary>
    private static IEnumerable<(string Before, int Value)> Alone(string name)
    {
        var text = SeasonWord.Replace(Bracketed.Replace(name, " "), " ");
        foreach (Match m in Bare.Matches(text))
        {
            var n = int.Parse(m.Groups[1].Value);
            if (n is >= 1900 and <= 2099 || n is 264 or 265 or 480 or 576 or 720 or 1080 or 2160 || n == 0) continue;
            yield return (Digits.Replace(text[..m.Index], "#"), n);
        }
    }

    /// <summary>
    /// Each file on its episode of <paramref name="season"/>: by its episode number (<see cref="Numbers"/>), else (a number past the season's)
    /// counted from the start of the series, <paramref name="before"/> being the episodes of the seasons before it. A
    /// file that names another season, or no episode of this one, is left without one.
    /// </summary>
    public static IReadOnlyList<PackMatch> Match(IEnumerable<PackFile> files, IReadOnlyList<MediaItem> episodes, int season, int before, string? preferences)
    {
        var chosen = files.ToList(); var numbers = Numbers([.. chosen.Select(x => x.Name)]);
        return chosen.Select((file, i) =>
        {
            var guess = JellyfinSubtitles.Guess(file.Name, preferences)!.Value;
            MediaItem? episode = null;
            if (numbers[i] is { } number && (number.Season is null || number.Season == season))
                episode = episodes.FirstOrDefault(x => x.IndexNumber == number.Episode)
                    ?? (before > 0 && number.Episode > before ? episodes.FirstOrDefault(x => x.IndexNumber == number.Episode - before) : null);
            return new PackMatch(file, episode, guess);
        }).OrderBy(x => x.Episode is null).ThenBy(x => x.Episode?.IndexNumber).ThenBy(x => x.File.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
    /// <summary>Two files of the same language and kind on one episode: a name Mira read wrong, or a file too many.</summary>
    public static bool Doubled(IEnumerable<PackMatch> matches) =>
        matches.Where(x => x.Episode is not null).GroupBy(x => (x.Episode!.Id, x.Guess.Language, x.Guess.Forced, x.Guess.HearingImpaired)).Any(g => g.Count() > 1);

    /// <summary>
    /// The subtitle files among those chosen: each file of a format Jellyfin keeps, and each such entry of a .zip
    /// (folders inside it included, never macOS's « __MACOSX » copies); any too big, or past <see cref="MaxFiles"/>, left out.
    /// </summary>
    public static async Task<IReadOnlyList<PackFile>> ReadAsync(IEnumerable<string> paths, CancellationToken ct = default)
    {
        var found = new List<PackFile>();
        foreach (var path in paths)
        {
            if (found.Count >= MaxFiles) break;
            if (string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = ZipFile.OpenRead(path);
                foreach (var entry in zip.Entries)
                {
                    if (found.Count >= MaxFiles) break;
                    if (entry.FullName.Contains("__MACOSX", StringComparison.Ordinal) || !IsSubtitle(entry.Name) || entry.Length > JellyfinSubtitles.MaxSize) continue;
                    using var stream = entry.Open(); using var copy = new MemoryStream();
                    await stream.CopyToAsync(copy, ct);
                    found.Add(new PackFile(entry.Name, copy.ToArray()));
                }
            }
            else if (IsSubtitle(path) && new FileInfo(path).Length <= JellyfinSubtitles.MaxSize) found.Add(new PackFile(Path.GetFileName(path), await File.ReadAllBytesAsync(path, ct)));
        }
        return found;
    }
    /// <summary>The episodes of the seasons before <paramref name="season"/>, counted by their last numbers (specials left out): where a number counted from the start of the series starts this season.</summary>
    public static int Before(IEnumerable<MediaItem> episodes, int season) =>
        episodes.Where(x => EpisodePages.Season(x) is var s && s >= 1 && s < season).GroupBy(EpisodePages.Season).Sum(g => g.Max(x => x.IndexNumber ?? 0));

    /// <summary>« la saison 10 » / « Season 10 », « les épisodes spéciaux » / « Specials ».</summary>
    public static string SeasonName(int season) => season == 0 ? L("les épisodes spéciaux", "Specials") : L($"la saison {season}", $"Season {season}");
    public static string ButtonName(int season) => L($"Ajouter des sous-titres à {SeasonName(season)}…", $"Add subtitles to {SeasonName(season)}…");
    public static string Heading(int season) => season == 0 ? L("Sous-titres des épisodes spéciaux", "Subtitles for the specials") : L($"Sous-titres de la saison {season}", $"Subtitles for Season {season}");
    public static string PickerFilter => L("Sous-titres ou .zip|*.zip;*.srt;*.ass;*.ssa;*.vtt;*.sub", "Subtitles or a .zip|*.zip;*.srt;*.ass;*.ssa;*.vtt;*.sub");
    public static string PickerTitle(int season) => L($"Sous-titres pour {SeasonName(season)} : un .zip ou plusieurs fichiers", $"Subtitles for {SeasonName(season)}: a .zip or several files");
    public static string NoneFound => L("Aucun fichier de sous-titres là-dedans (.srt, .ass, .ssa, .vtt, .sub, ou un .zip qui en contient).", "No subtitle file in there (.srt, .ass, .ssa, .vtt, .sub, or a .zip of them).");
    public static string Unreadable => L("Mira n’a pas pu lire ces fichiers : un .zip abîmé, ou un fichier déplacé.", "Mira couldn’t read these files: a damaged .zip, or a file that moved.");
    /// <summary>A language's pill: « FR » for « fre ».</summary>
    public static string Pill(string code) => (TrackLanguages.Known.FirstOrDefault(x => x.Codes.Split(',').Contains(code)).Two ?? code).ToUpperInvariant();
    public static string Choose => L("Choisir un épisode", "Choose an episode");
    public static string Skip => L("Ne pas envoyer", "Don’t send");
    public static string Cancel => L("Annuler", "Cancel");
    public static string Done => L("Terminé", "Done");
    /// <summary>The languages of the files sent, by name (« French »), for the lead line.</summary>
    public static string Languages(IEnumerable<PackMatch> matches) =>
        string.Join(", ", matches.Select(x => PlayerText.Language(x.Guess.Language) ?? x.Guess.Language).Distinct());
    /// <summary>« 6 of 7 files match an episode · French »; never « each on its episode » when two share one (<see cref="Doubled"/>).</summary>
    public static string Lead(IReadOnlyList<PackMatch> matches)
    {
        var matched = matches.Count(x => x.Episode is not null);
        var said = Doubled(matches)
            ? L($"{Count(matches.Count, "fichier", "fichiers", "file", "files")}, dont plusieurs pour le même épisode : vérifie la liste", $"{Count(matches.Count, "fichier", "fichiers", "file", "files")}, several for the same episode: check the list")
            : matched == matches.Count
            ? L($"{Count(matches.Count, "fichier", "fichiers", "file", "files")}, chacun sur son épisode", $"{Count(matches.Count, "fichier", "fichiers", "file", "files")}, each on its episode")
            : matched == 0 ? L("Aucun nom ne donne un épisode de cette saison : choisis-le pour chaque fichier", "No name gives an episode of this season: choose one for each file")
            : matched == 1 ? L($"1 fichier sur {matches.Count} correspond à un épisode", $"1 of {matches.Count} files matches an episode")
            : L($"{matched} fichiers sur {matches.Count} correspondent à un épisode", $"{matched} of {matches.Count} files match an episode");
        return matches.Count == 0 ? said : said + " · " + Languages(matches.Where(x => x.Episode is not null || matched == 0));
    }
    public static string Go(int count) => count == 0 ? L("Garder sur Jellyfin", "Keep on Jellyfin") : L($"En garder {count} sur Jellyfin", $"Keep {count} on Jellyfin");
    public static string Sending(int done, int count) => L($"Envoi à Jellyfin… {done} sur {count}", $"Sending to Jellyfin… {done} of {count}");
    /// <summary>What became of the files sent: those kept, then each one Jellyfin refused, by its episode.</summary>
    public static string Result(IReadOnlyList<(PackMatch Match, SubtitleKept Kept, bool Listed)> sent)
    {
        var kept = sent.Where(x => JellyfinSubtitles.IsKept(x.Kept)).ToList();
        var lines = new List<string>();
        if (kept.Count > 0)
            lines.Add(L($"{Count(kept.Count, "sous-titre gardé", "sous-titres gardés", "subtitle kept", "subtitles kept")} sur Jellyfin, en {Languages(kept.Select(x => x.Match)).ToLower(Culture)} : tes autres appareils les proposent aussi.",
                $"{Count(kept.Count, "sous-titre gardé", "sous-titres gardés", "subtitle kept", "subtitles kept")} on Jellyfin, in {Languages(kept.Select(x => x.Match))}: your other devices offer them too.")
                + (kept.Any(x => !x.Listed) ? JellyfinSubtitles.NotListedText : ""));
        foreach (var failed in sent.Where(x => !JellyfinSubtitles.IsKept(x.Kept)))
            lines.Add(L($"E{failed.Match.Episode?.IndexNumber:00}\u00A0: ", $"E{failed.Match.Episode?.IndexNumber:00}: ") + JellyfinSubtitles.KeptText(failed.Kept, failed.Match.Guess.Language));
        return string.Join("\n", lines);
    }

    private static bool IsSubtitle(string name) => name.Length > 0 && JellyfinSubtitles.Formats.Contains(Path.GetExtension(name).TrimStart('.').ToLowerInvariant());
}
