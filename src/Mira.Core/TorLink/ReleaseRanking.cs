using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Mira.Core.TorLink;

/// <summary>
/// What a release name says: title, year, the other name given in parentheses, season and episode (<see cref="Absolute"/>:
/// numbered without a season; <see cref="Pack"/>: a whole season or more), resolution, source (remux, bluray, webdl,
/// webrip, hdrip, hdtv, dvd, cam), codec, HDR, languages (MULTI, VFF, VFQ, VF, VOSTFR), group (<see cref="Fansub"/>: given in
/// brackets in front, as fansub groups of anime do, « [Erai-raws] »). <see cref="Half"/>: an episode between two, a recap or a
/// special, « Show - 07.5 » (7; <see cref="Episode"/> is null). <see cref="Seasons"/>: the first and the last of a pack of several
/// (« S01-S05 »; <see cref="Season"/> is null).
/// </summary>
public sealed record ReleaseInfo(string Title, int? Year, string? Alternate, int? Season, int? Episode, int? LastEpisode, bool Absolute, bool Pack,
    int? Resolution, string? Source, string? Codec, bool TenBit, string? Hdr, IReadOnlyList<string> Languages, string? Group, bool Repack, bool Fansub = false, int? Half = null,
    (int First, int Last)? Seasons = null);

/// <summary>A result of a search, what its name says and how good it is for us (<see cref="ReleaseRanking.Score"/>).</summary>
public sealed record RankedRelease(RelayHit Hit, ReleaseInfo Release, int Order, int Score);

/// <summary>
/// A film, an episode or a season pack: its name, « S06E05 » or « Saison 3 complète », the best release, the others;
/// <paramref name="Category"/>: the search of TorLink that found them (movies, tv, anime), null when the hits do not say.
/// </summary>
public sealed record ReleaseGroup(string Key, string Show, string Title, string Label, RankedRelease Best, IReadOnlyList<RankedRelease> Others, bool Pack, ReleaseInfo Release, string? Category = null);

/// <summary>
/// « Télécharger sur le PC serveur »: the release Mira puts forward for each title or episode, as Mira web does
/// (src/Mira.Web/js/releases.js; cases shared in tests/fixtures/releases.json): source first, 1080p before 4K for a small
/// server and a phone, then the language of the tracks (MULTI then VF in French, else the original version); seeders only rule
/// out dead releases and break ties.
/// </summary>
public static partial class ReleaseRanking
{
    /// <summary>The most episodes a season usually has: a number past it, with no other sign, counts from the show's beginning.</summary>
    internal const int LongSeason = 24;

    /// <summary>
    /// The season of a file: as its name says it, else as its folder does (« Season 2/Show - 03 », « Specials/Show - 01 »), where
    /// Mira will place it (<see cref="MediaPlanner"/>); null when only its number says it, counted from the show's beginning.
    /// </summary>
    internal static int? SeasonOf(ReleaseInfo release, string path)
    {
        if (release.Season is { } said) return said;
        if (ReleaseName.InSpecialsFolder(path)) return 0;
        var folders = path.Split('\\', '/')[..^1];
        if (folders.Length == 0) return null;
        // The torrent's own folder is its name again (« Show S1+S2 »): only one inside it is a season's.
        return ReleaseName.SeasonOfFolder(folders[^1]) ?? (folders.Length > 1 && Parse(folders[^1]) is { Episode: null, Season: { } season } ? season : null);
    }

    private static Dictionary<string, string> SourceLabels => new()
    { ["remux"] = "Remux", ["bluray"] = "BluRay", ["webdl"] = "WEB-DL", ["webrip"] = "WEBRip", ["hdrip"] = "HDRip", ["hdtv"] = "HDTV", ["dvd"] = "DVD", ["cam"] = L("Filmé en salle", "Cam") };
    /// <summary>A source as the page says it: « WEB-DL », « BluRay »; the key itself when Mira has no word for it.</summary>
    public static string SourceLabel(string source) => SourceLabels.TryGetValue(source, out var label) ? label : source;
    private static readonly Dictionary<string, int> SourceScore = new()
    { ["remux"] = 14, ["bluray"] = 12, ["webdl"] = 10, ["webrip"] = 7, ["hdrip"] = 5, ["hdtv"] = 4, ["dvd"] = 2, ["cam"] = -100 };
    private static readonly Dictionary<int, int> ResolutionScore = new() { [2160] = 20, [1080] = 30, [720] = 16, [576] = 4, [480] = 4 };
    // Tracks wanted in French: MULTI, then a French dub, then French subtitles. Otherwise MULTI is worth the original
    // version it holds, French subtitles come after it, and a French dub alone after any other picture.
    private static readonly Dictionary<string, int> FrenchScore = new() { ["MULTI"] = 8, ["VFF"] = 5, ["VFQ"] = 5, ["VF"] = 5, ["VOSTFR"] = 3 };
    private static readonly Dictionary<string, int> OtherScore = new() { ["MULTI"] = 0, ["VFF"] = -40, ["VFQ"] = -40, ["VF"] = -40, ["VOSTFR"] = -20 };

    /// <summary>
    /// The other languages a release may be dubbed in: what the page says of it, the code Settings knows it by, the words of
    /// a name that say so. The first pattern is sure anywhere; the second is also a word of titles (« S02E03.The.Italian »),
    /// and counts only before a tag. Never subtitles (« Sub ITA »). The same on the iPhone (Releases.dubs).
    /// </summary>
    private static readonly (string Label, string Two, string Sure, string Word)[] Dubs =
    [
        ("HINDI", "hi", "hindi|hin", ""), ("TAMIL", "ta", "tamil", ""), ("TELUGU", "te", "telugu", ""), ("RUSSIAN", "ru", "rus", "russian"),
        ("GERMAN", "de", "ger|deutsch", "german"), ("ITALIAN", "it", "ita", "italian"), ("SPANISH", "es", "castellano|latino|español|espanol", "spanish"),
        ("POLISH", "pl", "pldub|lektor", "polish"), ("PORTUGUESE", "pt", "dublado", "portuguese"), ("UKRAINIAN", "uk", "ukr", "ukrainian"),
        ("TURKISH", "tr", "", "turkish"), ("CZECH", "cs", "", "czech"), ("HUNGARIAN", "hu", "", "hungarian"), ("DUTCH", "nl", "", "dutch"),
    ];
    /// <summary>The original version is there too: « German.DL », « iTA.ENG », « Dual Audio »; or only the subtitles are in other languages.</summary>
    private const string WithOriginal = "(?<!web[-. ])dl|dual|multi|vo|ov|(?:eng|english|jpn|jap|japanese|kor|korean|chi|chinese)(?![-. ]?subs?)|multi[-. ]?subs?|multiple[-. ]subtitles?";
    private const string BeforeTag = @"(?=[-. \])]*(?:$|[\[(+/&]|(?:dl|dub|dubbed|audio|dual|aac|e?-?ac-?3|ddp?|dts|truehd|\d{3,4}[pi]|4k|uhd|hdr|blu-?ray|bd|bdrip|brrip|bdremux|remux|web|web-?dl|web-?rip|hdrip|hdtv|dvd|dvdrip|x26[45]|h[. ]?26[45]|hevc|av1|xvid|complete|proper|repack)(?![a-z])))";
    private const string Subtitled = "[-. ]?sub(?:s|bed|titles?)?(?![a-z])";
    /// <summary>The only language a release is dubbed in, when its name says one and not the original version; null otherwise.</summary>
    private static string? DubAlone(string lower)
    {
        foreach (var (label, _, sure, word) in Dubs)
        {
            var words = new[] { sure, word.Length > 0 ? $"(?<!the[. ])(?:{word}){BeforeTag}" : "" }.Where(x => x.Length > 0);
            if (Has(lower, $"(?<!subs?[-. ])(?:{string.Join('|', words)})(?!{Subtitled})")) return Has(lower, WithOriginal) ? null : label;
        }
        return null;
    }
    /// <summary>
    /// A dub alone in a language that is neither French nor one of <paramref name="spoken"/>, the languages the person listens
    /// in (<see cref="PlayerSettings.SpokenLanguages"/>): never put forward, nor taken by itself for a show followed (B7-9).
    /// </summary>
    public static bool Foreign(ReleaseInfo release, IReadOnlyCollection<string>? spoken) =>
        Dubs.FirstOrDefault(x => release.Languages.Contains(x.Label)) is { Two: { } two } && spoken?.Contains(two) != true;

    // Words a title never goes past: the first of them ends it.
    private static readonly HashSet<string> Tags = new("""
        4k 8k uhd hdr hdr10 hdr10+ hdr10plus dv dovi hlg sdr bluray blu-ray bdrip brrip bdremux remux bd bdmv
        web-dl webdl webrip web-rip web hdtv pdtv hdrip dvdrip dvd dvdr dvd5 dvd9 dvdscr screener scr cam camrip hdcam ts hdts
        telesync tc hdtc telecine tvrip xvid divx hevc avc av1 vp9 x264 x265 h264 h265 hi10 hi10p 10bit 8bit aac ac3 eac3 ddp
        dts truehd atmos flac opus mp3 dual dual-audio multi multi-audio multisub multi-subs msubs proper repack rerip internal
        nf amzn dsnp hmax atvp pcok cr french truefrench vff vfq vfi vf vostfr subfrench complete integrale intégrale batch
        extended unrated uncut remastered imax
        """.Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
    // Tags that are also words of titles (« Charlottes Web 2006 », « The French Dispatch », « A Complete Unknown »,
    // « Mr Hollands Opus », « Star Wars The Bad Batch S03E15 »): one ends a title only before another tag or at the end,
    // and those no title ends with (« Film FRENCH 2019 », « Show Integrale 2005-2009 ») before a year too.
    private static readonly HashSet<string> TitleWords = new(StringComparer.Ordinal) { "web", "french", "opus", "complete", "integrale", "intégrale", "batch" };
    private static readonly HashSet<string> BeforeYears = new(StringComparer.Ordinal) { "french", "complete", "integrale", "intégrale" };
    private static readonly HashSet<string> PackWords = new(StringComparer.Ordinal) { "complete", "integrale", "intégrale", "batch" };

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    [GeneratedRegex(@"[^\s\[\](){}]+")] private static partial Regex Token();
    [GeneratedRegex(@"^[-.,:;+~]+|[-.,:;~]+$")] private static partial Regex Edges();
    [GeneratedRegex(@"^\d{3,4}[pi]$|^[hx]\.?26[45]$|^(?:dd|ddp|eac3|ac3|aac|dts)[\d.+]*$|^\d{1,2}-?bits?$")] private static partial Regex TagPattern();
    [GeneratedRegex(@"[\u0000-\u001f\u007f-\u009f]")] private static partial Regex Control();
    [GeneratedRegex(@"\.(?:mkv|mp4|m4v|avi|webm|ts|torrent)$", Options)] private static partial Regex Extension();
    [GeneratedRegex(@"^\s*\[?\s*(?:www\.)?[\w-]+\.(?:com|org|net|to|se|cc|tv|xyz|io|me|info|ws|mx|lol|nz|ch|la|in|is|am|li|pw|site|club|top|rs|ru|eu|co|uk|fr)\s*\]?\s*[-–—:|]+\s*", Options)] private static partial Regex Site();
    [GeneratedRegex(@"^\s*\[([^\[\]]{1,40})\]\s*")] private static partial Regex LeadingGroup();
    [GeneratedRegex(@"\(([^()]*)\)")] private static partial Regex Parenthesized();
    [GeneratedRegex(@"-\s?([A-Za-z0-9][A-Za-z0-9_]{1,24})\s*(?:\([^()]*\)|\[[^\[\]]*\]|\{[^{}]*\})*\s*$")] private static partial Regex TrailingGroup();
    [GeneratedRegex(@"\[[^\]]*\]|\{[^}]*\}")] private static partial Regex Bracketed();
    [GeneratedRegex(@"^(?:19|20)\d\d$")] private static partial Regex YearOnly();
    [GeneratedRegex(@"^(\d{1,4})\s*[-~–]\s*(\d{1,4})$")] private static partial Regex EpisodeSpan();
    [GeneratedRegex(@"^(?:(?:(?:seasons?|saisons?|temporadas?)\s*\d{1,2}(?:\s*[-~–]\s*\d{1,2})?|s\d{1,2}(?:\s*[-~–]\s*s\d{1,2})?|(?:\d{1,2}(?:st|nd|rd|th)|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth)\s+season)(?:\s+(?:part(?:ie)?|cour)\s*\d{1,2})?|batch)$", Options)] private static partial Regex BatchWords();
    [GeneratedRegex(@"(?<![0-9])(?:19|20)[0-9]{2}(?![0-9])")] private static partial Regex AnyYear();
    [GeneratedRegex(@"^[0-9A-Fa-f]{8}$")] private static partial Regex Checksum();
    [GeneratedRegex(@"^(?:19|20)\d\d(?:[-~](?:19|20)?\d\d)?$")] private static partial Regex Years();
    // « S01E01-E02 », « S01E01E02E03 » (the last one counts), « S01E01-02 »; never « S01E05-720p ».
    [GeneratedRegex(@"(?<![a-z0-9])s(\d{1,2})[ ._-]?e(\d{1,4})(?:(?:-?e(\d{1,4}))+|-(\d{1,4})(?![0-9a-z]))?(?![0-9])", Options)] private static partial Regex SeasonEpisode();
    // « Saison 2 Episode 3 », « Season 1 - Episode 05 ».
    [GeneratedRegex(@"(?<![a-z0-9])(?:season|saison|temporada|staffel)\s*(\d{1,2})\s*[-,.]?\s*(?:episode|épisode|episodio|folge|ep\.?)\s*(\d{1,4})(?![0-9])", Options)] private static partial Regex WordsEpisode();
    [GeneratedRegex(@"(?<![a-z0-9])(\d{1,2})x(\d{2,3})(?![a-z0-9])", Options)] private static partial Regex CrossEpisode();
    [GeneratedRegex(@"(?<![a-z0-9])(?:s\d{1,2}\s*[-~]\s*s\d{1,2}|(?:seasons?|saisons?)\s*\d{1,2}\s*[-~]\s*\d{1,2})(?![0-9])", Options)] private static partial Regex SeasonRange();
    [GeneratedRegex(@"(?<![a-z0-9])(?:s(\d{1,2})(?![0-9a-z])|(?:season|saison|temporada|staffel)\s*(\d{1,2})(?![0-9])|(\d{1,2})(?:st|nd|rd|th)\s+season|(second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth)\s+season)", Options)] private static partial Regex SeasonMarker();
    [GeneratedRegex(@"(?:^|\s)[-–]\s*(?:ep?\.?\s*|episode\s*|#)?(\d{1,4})(?:v\d)?(?:\s*[-~]\s*(\d{1,4})(?:v\d)?)?(?=\s|$)", Options)] private static partial Regex Numbered();
    [GeneratedRegex(@"(?:^|\s)[-–]\s*(?:ep?\.?\s*|episode\s*|#)?(\d{1,4})[.,]5(?:v\d)?(?=\s|$)", Options)] private static partial Regex HalfNumbered();
    [GeneratedRegex(@"(?<![a-z0-9])(?:complete(?:\s+series)?|int[ée]grale|batch)(?![a-z0-9])", Options)] private static partial Regex Complete();
    // What « Complete » and « Intégrale » may come before and still mean every episode or every film: « Complete Collection »,
    // « COMPLETE S01-S05 », « Complete Movie Series », « Complete 8-Film Collection », « Complete Trilogy », « Integrale Livres I a VI ».
    [GeneratedRegex(@"^(?:series|seasons?|saisons?|s\d{1,2}(?:[-~]s?\d{1,2})?|collection|saga|box|boxset|pack|movies?|films?|(?:tri|duo|di|tetra|quadri|penta|hexa|antho)log(?:y|ie)|livres?|\d{1,2}-?(?:films?|movies?)|\d{1,3}[-~]\d{1,3})$", Options)] private static partial Regex Whole();
    [GeneratedRegex(@"[0-9]+")] private static partial Regex Digits();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"^[\s\-–—.:;,_+~|]+|[\s\-–—.:;,_+~|(\[]+$")] private static partial Regex TidyEdges();

    private static readonly Dictionary<string, Regex> Patterns = [];
    private static bool Has(string text, string pattern)
    {
        Regex? regex;
        lock (Patterns)
            if (!Patterns.TryGetValue(pattern, out regex)) Patterns[pattern] = regex = new Regex($"(?<![a-z0-9])(?:{pattern})(?![a-z0-9])", Options);
        return regex.IsMatch(text);
    }

    private static string Bare(string token) => Edges().Replace(token.ToLowerInvariant(), "");
    private static bool IsTag(string token)
    {
        var t = Bare(token);
        return Tags.Contains(t) || TagPattern().IsMatch(t) || (t.IndexOf('-') is > 0 and var dash && Tags.Contains(t[..dash]));
    }

    // « Batch-GRP » is « batch »; « WEB-DL » stays itself.
    private static string Word(string token) { var t = Bare(token); return t.IndexOf('-') is > 0 and var dash && !Tags.Contains(t) ? t[..dash] : t; }

    /// <summary>
    /// What a part of a name in parentheses or brackets leaves to the reading: a year as it is (« (2000) », « Film[2000]DvDrip »); what a
    /// batch says of itself, its season or seasons (« (Season 2) », « (S2) », « (Saison 1) », « (Season 4 Part 2) ») and
    /// « Batch », as they are; its episodes (« (01-28) », « [01-12] », never years) as a fansub batch writes them
    /// (« - 01-28 »). The rest (tags, another name, the group) is left out.
    /// </summary>
    private static string BatchPart(string inner, bool year)
    {
        var value = inner.Trim();
        if ((year && YearOnly().IsMatch(value)) || BatchWords().IsMatch(value)) return $" {value} ";
        if (EpisodeSpan().Match(value) is { Success: true } span && !YearOnly().IsMatch(span.Groups[1].Value)) return $" - {span.Groups[1].Value}-{span.Groups[2].Value} ";
        return " ";
    }

    /// <summary>
    /// Whether the token at <paramref name="i"/> ends a title: a tag, except a word of titles that another word, an episode
    /// or a year follows (« Charlottes Web 2006 », « A Complete Unknown », « The Bad Batch S03E15 »). « Complete » and
    /// « Intégrale » also end it before what makes every episode (« Complete Series », « COMPLETE S01-S05 »).
    /// </summary>
    private static bool EndsTitle(IReadOnlyList<Match> tokens, int i)
    {
        if (!IsTag(tokens[i].Value)) return false;
        var word = Word(tokens[i].Value);
        if (!TitleWords.Contains(word)) return true;
        var next = i + 1;
        while (next < tokens.Count && !tokens[next].Value.Any(char.IsLetterOrDigit)) next++;
        if (next >= tokens.Count) return true;
        var following = Bare(tokens[next].Value);
        if (BeforeYears.Contains(word) && Years().IsMatch(following)) return true;
        if (!PackWords.Contains(word)) return EndsTitle(tokens, next);
        // A pack word before another (« The Bad Batch Complete Series ») is the title's own.
        return !PackWords.Contains(Word(tokens[next].Value)) && EndsTitle(tokens, next) || word != "batch" && Whole().IsMatch(following);
    }

    /// <summary>
    /// A title to compare, its letters and digits only: lower case, no accent, ligature or exponent (« œ » as « oe », « ³ »
    /// as « 3 »), « & » as « and », without apostrophes, spaces or punctuation. Release names write a title in plain letters,
    /// an elided article as a word of its own (« L.Arnacoeur », « Le.Fabuleux.Destin.D.Amelie.Poulain ») and an English
    /// apostrophe as nothing (« Charlottes.Web »): « L'Arnacœur », « Charlotte's Web » and « Alien³ » are them.
    /// </summary>
    public static string TitleKey(string? title)
    {
        var builder = new StringBuilder();
        foreach (var rune in (title ?? "").Normalize(NormalizationForm.FormKD).EnumerateRunes())
        {
            if (rune.Value == '&') builder.Append("and");
            else if (Rune.IsLetterOrDigit(rune)) builder.Append(Rune.ToLowerInvariant(rune).Value switch
            {
                'œ' => "oe",
                'æ' => "ae",
                'ß' => "ss",
                'ø' => "o",
                'ł' => "l",
                'đ' => "d",
                var letter => char.ConvertFromUtf32(letter),
            });
        }
        return builder.ToString();
    }

    private static string Tidy(string text)
    {
        var title = TidyEdges().Replace(Spaces().Replace(text, " ").Trim(), "");
        if (title != title.ToLowerInvariant() || !title.Any(char.IsLetter)) return title;
        var chars = title.ToCharArray();
        for (var i = 0; i < chars.Length; i++) if (char.IsLetter(chars[i]) && (i == 0 || char.IsWhiteSpace(chars[i - 1]))) chars[i] = char.ToUpperInvariant(chars[i]);
        return new string(chars);
    }

    private static int Int(Group group) => int.Parse(group.Value, CultureInfo.InvariantCulture);
    private static readonly string[] OrdinalWords = ["second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth"];
    // The season a SeasonMarker says: « S2 », « Season 2 », « 2nd Season », « Second Season ».
    private static int SeasonOf(Match m) => m.Groups[1].Success ? Int(m.Groups[1]) : m.Groups[2].Success ? Int(m.Groups[2]) : m.Groups[3].Success ? Int(m.Groups[3])
        : Array.IndexOf(OrdinalWords, m.Groups[4].Value.ToLowerInvariant()) + 2;


    public static ReleaseInfo Parse(string? name)
    {
        var text = ReleaseName.SizeAsQuality(Extension().Replace(Control().Replace(Core.Digits.Ascii(name ?? ""), " ").Trim(), ""));
        text = Site().Replace(text, "");
        string? group = null;
        var lead = LeadingGroup().Match(text);
        if (lead.Success) { group = lead.Groups[1].Value.Trim(); text = text[lead.Length..]; }

        // The other name, in parentheses after the release's own: « (JoJo no Kimyou na Bouken: Steel Ball Run, Dual-Audio) »,
        // « (VOSTFR, Battle Spirits Re Zekkai no Kuu) »; never a tag, a platform or a note (« (READNFO, …) », « (WKN) »).
        string? alternate = null;
        foreach (Match m in Parenthesized().Matches(text))
        {
            foreach (var element in m.Groups[1].Value.Split(','))
            {
                var first = element;
                if (first.Contains(" - ", StringComparison.Ordinal)) first = first[..first.IndexOf(" - ", StringComparison.Ordinal)];
                first = first.Trim();
                if (first.Length < 3 || !first.Any(char.IsLetter) || first.Length <= 6 && AnyYear().IsMatch(first) || Checksum().IsMatch(first)
                    || Token().Matches(first).Any(t => IsTag(t.Value)) || ReleaseName.NamesNothing(first)) continue;
                // « Kikansha no Mahou wa Tokubetsu desu 2nd Season »: the show, as its title would be read.
                if (Parse(first).Title is { Length: > 0 } named && !ReleaseName.NamesNothing(named)) alternate = named;
                break;
            }
            if (alternate is not null) break;
        }

        // The group at the end of a scene name: « …H.264-VARYG (…) ».
        if (group is null && TrailingGroup().Match(text) is { Success: true } tail)
        {
            var value = tail.Groups[1].Value;
            if (!value.All(char.IsAsciiDigit) && !IsTag(value) && !text[..tail.Index].EndsWith("web", StringComparison.OrdinalIgnoreCase)) group = value;
        }

        // Scene names put dots or underscores for spaces; « Mr. Robot », « AAC2.0 » and « 5.1 » keep theirs, « 2049.2017 » does not.
        var spaced = text.Replace('_', ' ');
        if (spaced.Count(c => c == '.') >= spaced.Count(c => c == ' '))
        {
            var chars = spaced.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] != '.') continue;
                var decimalDot = i > 0 && char.IsAsciiDigit(spaced[i - 1]) && i + 1 < spaced.Length && char.IsAsciiDigit(spaced[i + 1]) && (i + 2 >= spaced.Length || !char.IsAsciiDigit(spaced[i + 2]));
                if (!decimalDot) chars[i] = ' ';
            }
            spaced = new string(chars);
        }
        var plain = Parenthesized().Replace(Bracketed().Replace(spaced, m => BatchPart(m.Value[1..^1], year: true)), m => BatchPart(m.Groups[1].Value, year: true));

        // Season and episode.
        int? season = null, episode = null, lastEpisode = null, half = null; bool absolute = false, pack = false; (int First, int Last)? seasons = null; var cut = plain.Length;
        void Mark(int index) { if (index >= 0 && index < cut) cut = index; }
        var se = SeasonEpisode().Match(plain);
        if (se.Success)
        {
            season = Int(se.Groups[1]); episode = Int(se.Groups[2]);
            lastEpisode = se.Groups[3].Success ? Int(se.Groups[3]) : se.Groups[4].Success ? Int(se.Groups[4]) : null;
            Mark(se.Index);
        }
        else if (CrossEpisode().Match(plain) is { Success: true } cross) { season = Int(cross.Groups[1]); episode = Int(cross.Groups[2]); Mark(cross.Index); }
        else if (WordsEpisode().Match(plain) is { Success: true } words) { season = Int(words.Groups[1]); episode = Int(words.Groups[2]); Mark(words.Index); }
        // « S01E05-E03 » says no second episode.
        if (lastEpisode <= episode) lastEpisode = null;
        if (episode is null)
        {
            // Fansub numbering: « Show - 05 », « Show - 01 ~ 12 » (a batch); never a year.
            var number = Numbered().Match(plain);
            // « Show - 07.5 », « Show S3 - Episode 12.5 »: an episode between two (a recap, a special), never its whole season.
            var between = HalfNumbered().Match(plain);
            var range = SeasonRange().Match(plain);
            // « Show Season 2 - 05 » is season 2, episode 5, where ReleaseName places it, never seasons 2 to 5: the dash is the episode's.
            var dashed = number.Success ? number : between;
            if (range.Success && dashed.Success && dashed.Index > range.Index && dashed.Index < range.Index + range.Length
                && !range.Value.StartsWith("seasons", StringComparison.OrdinalIgnoreCase) && !range.Value.StartsWith("saisons", StringComparison.OrdinalIgnoreCase)) range = Match.Empty;
            var single = SeasonMarker().Match(plain);
            if (range.Success)
            {
                pack = true; Mark(range.Index);
                if (Digits().Matches(range.Value) is [var from, var to] && Int(from.Groups[0]) is var low && Int(to.Groups[0]) is var high && low < high) seasons = (low, high);
            }
            else if (single.Success) { season = SeasonOf(single); pack = true; Mark(single.Index); }
            if (between.Success && (group is not null || season is not null || between.Groups[1].Length <= 3))
            {
                half = Int(between.Groups[1]); Mark(between.Index);
                pack = false; absolute = season is null;
            }
            if (half is null && number.Success && !YearOnly().IsMatch(number.Groups[1].Value) && (group is not null || season is not null || number.Groups[1].Length <= 3))
            {
                episode = Int(number.Groups[1]); Mark(number.Index);
                if (number.Groups[2].Success) { lastEpisode = Int(number.Groups[2]); pack = true; }
                else if (pack) pack = false;
                absolute = season is null;
            }
        }
        var tokens = Token().Matches(plain).ToList();
        // « Show Season 2 - S02E05 », « [Judas] Show (Season 4 Part 3) - S04E29-31 »: the season said again before its
        // episode ends the title too.
        if (season is not null && tokens.Count > 0 && SeasonMarker().Match(plain) is { Success: true } said && said.Index > tokens[0].Index
            && said.Index < cut && SeasonOf(said) == season) Mark(said.Index);
        foreach (Match complete in Complete().Matches(plain))
        {
            // « A Complete Unknown », « Star Wars The Bad Batch S03E15 »: words of the title, not every episode.
            var at = tokens.FindIndex(t => t.Index == complete.Index);
            if (at >= 0 && !complete.Value.Contains(' ') && !EndsTitle(tokens, at)) continue;
            if ((episode is null && half is null) || lastEpisode is not null) pack = true;
            Mark(complete.Index);
            break;
        }

        // The title ends at the first marker: an episode, a year after its first word, a tag.
        int? year = null;
        for (var i = 1; i < tokens.Count && tokens[i].Index < cut; i++)
        {
            var t = Bare(tokens[i].Value);
            if (YearOnly().IsMatch(t) && int.Parse(t, CultureInfo.InvariantCulture) <= DateTime.UtcNow.Year + 1) { year = int.Parse(t, CultureInfo.InvariantCulture); continue; }
            if (EndsTitle(tokens, i)) { Mark(tokens[i].Index); break; }
        }
        if (year is not null)
        {
            // The last plausible year before the tags wins (« Blade Runner 2049 2017 ») and ends the title.
            var chosen = tokens.Where((t, i) => i > 0 && t.Index < cut && YearOnly().IsMatch(Bare(t.Value))).Last();
            year = int.Parse(Bare(chosen.Value), CultureInfo.InvariantCulture); Mark(chosen.Index);
        }
        var title = Tidy(plain[..cut]);
        if (title.Length == 0) title = Tidy(plain) is { Length: > 0 } whole ? whole : name ?? "";
        // What the release says of itself comes after its title: « The French Dispatch » is not in French, « Cam » (2018)
        // was not filmed in a theatre. The title's place in the name is known while nothing in brackets comes before its end.
        var end = plain[..cut].TrimEnd().Length;
        var lower = (end > 0 && string.CompareOrdinal(spaced, 0, plain, 0, end) == 0 ? text[end..] : text).ToLowerInvariant();

        // Picture and sound.
        int? resolution = Has(lower, "2160p|4k|uhd") ? 2160 : Has(lower, "1080[pi]") ? 1080 : Has(lower, "720p") ? 720 : Has(lower, "576p") ? 576 : Has(lower, "480p|360p") ? 480 : null;
        var source = Has(lower, "cam|camrip|hdcam|ts|hdts|telesync|tc|hdtc|telecine|scr|screener|dvdscr|pre-?dvd") ? "cam"
            : Has(lower, "remux|bdremux") ? "remux"
            : Has(lower, "blu-?ray|bdrip|brrip|bd|bdmv|bd-?rip") ? "bluray"
            : Has(lower, "web-?rip|web rip") ? "webrip"
            : Has(lower, "web-?dl|web dl|web|amzn|nf|dsnp|hmax|atvp|cr") ? "webdl"
            : Has(lower, "hdrip") ? "hdrip"
            : Has(lower, "hdtv|pdtv|tvrip|dsr|satrip") ? "hdtv"
            : Has(lower, "dvdrip|dvd|dvd5|dvd9|dvdr") ? "dvd" : null;
        var codec = Has(lower, @"hevc|x\.?265|h\.?\s?265") ? "HEVC" : Has(lower, "av1") ? "AV1" : Has(lower, @"avc|x\.?264|h\.?\s?264") ? "H.264"
            : Has(lower, "xvid|divx") ? "XviD" : Has(lower, "vp9") ? "VP9" : null;
        var vision = Has(lower, "dv|dovi|dolby[ .]?vision");
        var hdr = Has(lower, @"hdr10\+|hdr10plus") ? "HDR10+" : Has(lower, "hdr|hdr10") ? "HDR" : null;
        var languages = new List<string>();
        if (Has(lower, "multi(?![-. ]?subs?)(?:[-. ]?audio)?|multi[-. ]?vf2?|multilang")) languages.Add("MULTI");
        if (Has(lower, "truefrench|vff")) languages.Add("VFF");
        if (Has(lower, "vfq")) languages.Add("VFQ");
        if (!languages.Any(x => x is "VFF" or "VFQ") && Has(lower, "french|vfi|vf")) languages.Add("VF");
        if (Has(lower, "vostfr|subfrench")) languages.Add("VOSTFR");
        if (languages.Count == 0 && DubAlone(lower) is { } dub) languages.Add(dub);

        return new(title, year, alternate, season, episode, lastEpisode, absolute, pack, resolution, source, codec, Has(lower, "10-?bits?|hi10p?|main10"),
            vision ? (hdr is null ? "DV" : $"DV {hdr}") : hdr, languages, group, Has(lower, "repack|proper|rerip"), lead.Success, half, pack && season is null && episode is null ? seasons : null);
    }

    /// <summary>
    /// « 1080p · WEB-DL · HEVC · MULTI · ToonsHub »: what the release is, in the words of the page. The group only when
    /// it is a fansub's (Erai-raws, SubsPlease tell who translated an anime); a scene group (FW, QTZ) says nothing to most.
    /// </summary>
    public static string QualityLine(ReleaseInfo release) => string.Join(" · ", new[]
    {
        release.Resolution == 2160 ? "4K" : release.Resolution is { } p ? $"{p}p" : "", release.Source is { } s ? SourceLabels[s] : "", release.Codec ?? "", release.Hdr ?? "",
    }.Concat(release.Languages).Append(release.Fansub ? release.Group ?? "" : "").Where(x => x.Length > 0));

    /// <summary>
    /// What a download is called on the screen: the title read from its name (« Dune Part Two (2024) », « The Bear · Saison 3
    /// complète ») and the name itself to show under it; the name alone (<c>Full</c> null) when nothing more can be read.
    /// </summary>
    public static (string Title, string? Full) Readable(string? name)
    {
        var raw = (name ?? "").Trim();
        var release = Parse(raw);
        var label = EpisodeLabel(release);
        var title = string.Join(" · ", new[] { release.Title + (release.Year is { } y && label.Length == 0 ? $" ({y})" : ""), label }.Where(x => x.Length > 0));
        return release.Title.Length > 0 && TitleKey(title) != TitleKey(raw) ? (title, raw) : (raw, null);
    }

    /// <summary>Whether a site of TorLink counts who shares its results: SubsPlease never does.</summary>
    public static bool ReportsHealth(string? source) => !string.Equals(source, "subsplease", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The release as one of a show's (<paramref name="keys"/>: <see cref="TitleKey"/> of its names) reads, null when it is
    /// another's: under its title or the other name it gives, or numbered at its title's end as a season of it (« Overlord IV
    /// - 05 » of « Overlord »: S04E05). Never « Lupin III » of a show « Lupin III ».
    /// </summary>
    public static ReleaseInfo? Of(ReleaseInfo release, ISet<string> keys)
    {
        if (keys.Contains(TitleKey(release.Title)) || release.Alternate is { } other && keys.Contains(TitleKey(other))) return release;
        return release.Absolute && ReleaseName.Sequel(release.Title) is { } sequel && keys.Contains(TitleKey(sequel.Title))
            ? release with { Title = sequel.Title, Season = sequel.Season, Absolute = false } : null;
    }
    /// <summary>Every name (<see cref="TitleKey"/>) under which <see cref="Of"/> finds a release's show: worked out once for a whole library.</summary>
    public static HashSet<string> Keys(ReleaseInfo release)
    {
        var keys = new HashSet<string> { TitleKey(release.Title) };
        if (release.Alternate is { } other) keys.Add(TitleKey(other));
        if (release.Absolute && ReleaseName.Sequel(release.Title) is { } sequel) keys.Add(TitleKey(sequel.Title));
        return keys;
    }

    /// <summary>What comes last in « the best one first »: the language of the tracks, as <see cref="Score"/> reads it.</summary>
    public static string LanguageOrder(bool french) => french ? L("MULTI ou VF", "MULTI or French audio") : L("la version originale", "the original audio");

    /// <summary>
    /// How good a result is for us, the higher the better. <paramref name="french"/>: the tracks are wanted in French
    /// (<see cref="PlayerSettings.PrefersFrench"/>); otherwise a French dub never goes before the original version. Nor does
    /// one in any other language, but for those of <paramref name="spoken"/> (<see cref="Foreign"/>).
    /// </summary>
    public static int Score(RelayHit hit, ReleaseInfo release, bool french, string? category = null, IReadOnlyCollection<string>? spoken = null)
    {
        var score = (release.Resolution is { } r && ResolutionScore.TryGetValue(r, out var rs) ? rs : 12) + (release.Source is { } s ? SourceScore[s] : 5);
        score += release.Languages.Select(x => (french ? FrenchScore : OtherScore).GetValueOrDefault(x)).DefaultIfEmpty(0).Max();
        if (Foreign(release, spoken)) score -= 40;
        if (release.Repack) score += 1;
        if (release.Codec == "AV1") score -= 2;
        if (release.Codec == "XviD") score -= 4;
        if (release.TenBit && release.Codec == "H.264") score -= 4;
        if (release.Hdr == "DV") score -= 3;
        const double Gib = 1L << 30;
        var episodic = release.Episode is not null || release.Pack || (hit.Category ?? category) is "tv" or "anime";
        if (hit.Size > 0 && !release.Pack && release.Resolution >= 1080 && hit.Size < (episodic ? 0.25 : 1.2) * Gib) score -= 4;
        if (ReportsHealth(hit.Source))
        {
            if (hit.Seeders <= 0) score -= 200;
            else if (hit.Seeders < 3) score -= 6;
        }
        return score;
    }

    /// <summary>
    /// The season a pack holds: the one its name says; the first when it says none, as an anime's do (« (01-28) »,
    /// « - 01 ~ 28 », « [Batch] ») and as MediaPlanner files it. Null for several seasons (« S01-S03 ») or every one
    /// (« Complete Series », « Intégrale »).
    /// </summary>
    public static int? PackSeason(string name, ReleaseInfo release)
    {
        if (release.Season is not null || !release.Pack) return release.Season;
        var spaced = name.Replace('_', ' ').Replace('.', ' ');
        if (SeasonRange().IsMatch(spaced)) return null;
        return release.Episode is not null || Complete().Matches(spaced) is { Count: > 0 } said && said.All(x => x.Value.Equals("batch", StringComparison.OrdinalIgnoreCase)) ? 1 : null;
    }

    /// <summary>« S06E05 », « S01E01-E03 », « Épisode 5 », « S03E12.5 », « Saison 2 complète », « Toutes les saisons »; empty for a film.</summary>
    public static string EpisodeLabel(ReleaseInfo release)
    {
        static string Two(int? n) => (n ?? 0).ToString("00", CultureInfo.InvariantCulture);
        if (release.Pack)
        {
            if (release.Episode is { } from && release.LastEpisode is { } to)
                return L($"{(release.Season is { } s ? $"Saison {s}, é" : "É")}pisodes {from} à {to}", $"{(release.Season is { } t ? $"Season {t}, e" : "E")}pisodes {from} to {to}");
            // The number first in English too: what a narrow row cuts is « complete ».
            return release.Season is { } season ? L($"Saison {season} complète", $"Season {season}, complete") : L("Toutes les saisons", "All seasons");
        }
        if (release.Half is { } half) return release.Absolute ? L($"Épisode {half},5", $"Episode {half}.5") : $"S{Two(release.Season)}E{Two(half)}.5";
        if (release.Episode is not { } episode) return "";
        if (release.Absolute) return release.LastEpisode is { } last ? L($"Épisodes {episode} à {last}", $"Episodes {episode} to {last}") : L($"Épisode {episode}", $"Episode {episode}");
        return $"S{Two(release.Season)}E{Two(episode)}{(release.LastEpisode > episode ? $"-E{Two(release.LastEpisode)}" : "")}";
    }

    /// <summary>The same where its words don't hold (a row of the thin queue): « S03 », « E1071 », « S01E01-02 », « E1-12 », « Tout ».</summary>
    public static string EpisodeShort(ReleaseInfo release)
    {
        static string Two(int? n) => (n ?? 0).ToString("00", CultureInfo.InvariantCulture);
        if (release.Half is { } half && !release.Pack) return release.Absolute ? L($"E{half},5", $"E{half}.5") : EpisodeLabel(release);
        if (release.Episode is not { } first) return !release.Pack ? "" : release.Season is { } whole ? $"S{Two(whole)}" : L("Tout", "All");
        var last = release.LastEpisode > first ? release.LastEpisode : null;
        return release.Absolute || release.Season is not { } season ? $"E{first}{(last is { } to ? $"-{to}" : "")}" : $"S{Two(season)}E{Two(first)}{(last is null ? "" : $"-{Two(last)}")}";
    }

    /// <summary>Whether no one shares a release, as its site says (SubsPlease never says): never put forward as the best pick.</summary>
    public static bool Dead(RankedRelease entry) => ReportsHealth(entry.Hit.Source) && entry.Hit.Seeders <= 0;

    /// <summary>What makes a release worth less, in a few words; empty when nothing does.</summary>
    public static string Warning(RankedRelease entry)
    {
        if (entry.Release.Source == "cam") return L("Filmé dans une salle de cinéma : image et son médiocres.", "Filmed in a movie theater: poor picture and sound.");
        if (!ReportsHealth(entry.Hit.Source)) return "";
        return entry.Hit.Seeders <= 0 ? L("Personne ne partage ce fichier : il ne se téléchargera sans doute pas.", "No one is sharing this file: it probably won’t download.")
            : entry.Hit.Seeders < 3 ? L("Peu de sources : le téléchargement sera lent.", "Few sources: the download will be slow.") : "";
    }

    /// <summary>
    /// The results gathered by title and episode (or season, or film and year), the best release of each first; a
    /// release giving another name in parentheses meets the releases under that name. Titles keep the order of their
    /// best-shared result; inside a title, whole seasons first, then the latest episodes. Hits of a search in every
    /// category (<see cref="RelayHit.Category"/>) meet only those of the same category: an anime and its live-action series stay apart;
    /// a film found by the search for series (« American.Psycho.2000.720p.BRRip » of a TV site) is the film of the same name
    /// and year of the search for films. A film whose name gives no year is the film of that name when only one year has it.
    /// Titles whose best release no one shares come last.
    /// </summary>
    public static List<ReleaseGroup> Group(IEnumerable<RelayHit> hits, bool french, string? category = null, IReadOnlyCollection<string>? spoken = null)
    {
        var entries = hits.Select((hit, order) => { var release = Parse(hit.Name); return new RankedRelease(hit, release, order, Score(hit, release, french, category, spoken)); }).ToList();
        var names = new Dictionary<string, string>();
        foreach (var entry in entries)
        {
            var own = TitleKey(entry.Release.Title);
            if (entry.Release.Alternate is { } other && TitleKey(other) != own) names[TitleKey(other)] = own;
        }
        string ShowOf(ReleaseInfo release) => names.GetValueOrDefault(TitleKey(release.Title)) ?? TitleKey(release.Title);
        static bool FilmLike(ReleaseInfo release) => release.Episode is null && release.Half is null && !release.Pack;
        // The year of a film named without one, and the category of a film that the search for films found too.
        var films = entries.Where(e => FilmLike(e.Release)).ToList();
        int? YearOf(RankedRelease entry)
        {
            if (entry.Release.Year is { } known) return known;
            var show = ShowOf(entry.Release);
            var years = films.Where(e => e.Release.Year is not null && ShowOf(e.Release) == show).Select(e => e.Release.Year).Distinct().ToList();
            return years.Count == 1 ? years[0] : null;
        }
        var movies = films.Where(e => e.Hit.Category == "movies").Select(e => (ShowOf(e.Release), YearOf(e))).ToHashSet();
        string? KindOf(RankedRelease entry) => entry.Hit.Category is { } kind && kind != "movies" && FilmLike(entry.Release)
            && movies.Contains((ShowOf(entry.Release), YearOf(entry))) ? "movies" : entry.Hit.Category;
        var groups = new Dictionary<string, (string Show, string? Category, List<RankedRelease> Entries)>();
        var keys = new List<string>();
        foreach (var entry in entries)
        {
            var r = entry.Release; var show = ShowOf(r); var kind = KindOf(entry);
            var key = (kind is null ? "" : kind + "|") + (FilmLike(r) ? $"{show}|{YearOf(entry)}" : r.Pack ? $"{show}|pack|{r.Season}|{r.Episode}-{r.LastEpisode}"
                : r.Half is { } half ? $"{show}|half|{(r.Absolute ? "" : r.Season)}|{half}" : $"{show}|e|{(r.Absolute ? "" : r.Season)}|{r.Episode}");
            if (!groups.TryGetValue(key, out var group)) { groups[key] = group = (show, kind, []); keys.Add(key); }
            group.Entries.Add(entry);
        }
        // An episode numbered without a season meets the same number of the same show with one, when only one season has it.
        foreach (var key in keys.ToList())
        {
            if (!groups.TryGetValue(key, out var group)) continue;
            var first = group.Entries[0].Release;
            if (!first.Absolute || first.Pack) continue;
            var matches = keys.Where(k => k != key && groups.ContainsKey(k)).Select(k => (Key: k, Group: groups[k]))
                .Where(g => g.Group.Show == group.Show && g.Group.Category == group.Category && g.Group.Entries[0].Release is { Absolute: false, Pack: false } o && o.Episode == first.Episode && o.Half == first.Half).ToList();
            if (matches.Count != 1) continue;
            matches[0].Group.Entries.AddRange(group.Entries); groups.Remove(key); keys.Remove(key);
        }
        var showOrder = new Dictionary<string, int>();
        foreach (var entry in entries.OrderBy(e => Dead(e) ? 1 : 0).ThenBy(e => e.Order)) showOrder.TryAdd(ShowOf(entry.Release), entry.Order);
        return keys.Select(key =>
        {
            var (show, kind, list) = groups[key];
            var sorted = list.OrderByDescending(x => x.Score).ThenByDescending(x => x.Hit.Seeders).ThenBy(x => x.Order).ToList();
            var named = sorted.FirstOrDefault(x => !x.Release.Absolute && TitleKey(x.Release.Title) == show) ?? sorted[0];
            var shown = sorted.FirstOrDefault(x => x.Release is { Absolute: false, Pack: false } r && (r.Episode is not null || r.Half is not null)) ?? sorted[0];
            var year = FilmLike(named.Release) && YearOf(named) is { } y ? $" ({y})" : "";
            return new ReleaseGroup(key, show, named.Release.Title + year, EpisodeLabel(shown.Release), sorted[0], sorted.Skip(1).ToList(), shown.Release.Pack, shown.Release, kind);
        })
        .OrderBy(g => Dead(g.Best) ? 1 : 0).ThenBy(g => showOrder[g.Show]).ThenBy(g => g.Show, StringComparer.Ordinal).ThenBy(g => g.Pack ? 0 : 1)
        .ThenByDescending(g => g.Release.Season ?? 0).ThenByDescending(g => (g.Release.Episode ?? g.Release.Half ?? 0) * 2 + (g.Release.Half is null ? 0 : 1)).ThenBy(g => g.Best.Order).ToList();
    }
}
