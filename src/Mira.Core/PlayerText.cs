using System.Globalization;
using System.Text.RegularExpressions;

namespace Mira.Core;

/// <summary>Texts of the player bar and its menus, in Mira's language (<see cref="Lang"/>) whatever the Windows number format.</summary>
public static class PlayerText
{
    // English and French names of ISO 639 codes, three-letter (both forms) and two-letter.
    private static readonly Dictionary<string, (string French, string English)> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["jpn"] = ("Japonais", "Japanese"), ["ja"] = ("Japonais", "Japanese"), ["fra"] = ("Français", "French"), ["fre"] = ("Français", "French"), ["fr"] = ("Français", "French"),
        ["eng"] = ("Anglais", "English"), ["en"] = ("Anglais", "English"), ["deu"] = ("Allemand", "German"), ["ger"] = ("Allemand", "German"), ["de"] = ("Allemand", "German"),
        ["spa"] = ("Espagnol", "Spanish"), ["es"] = ("Espagnol", "Spanish"), ["ita"] = ("Italien", "Italian"), ["it"] = ("Italien", "Italian"), ["por"] = ("Portugais", "Portuguese"), ["pt"] = ("Portugais", "Portuguese"),
        ["rus"] = ("Russe", "Russian"), ["ru"] = ("Russe", "Russian"), ["kor"] = ("Coréen", "Korean"), ["ko"] = ("Coréen", "Korean"), ["zho"] = ("Chinois", "Chinese"), ["chi"] = ("Chinois", "Chinese"), ["zh"] = ("Chinois", "Chinese"),
        ["ara"] = ("Arabe", "Arabic"), ["ar"] = ("Arabe", "Arabic"), ["hin"] = ("Hindi", "Hindi"), ["hi"] = ("Hindi", "Hindi"), ["pol"] = ("Polonais", "Polish"), ["pl"] = ("Polonais", "Polish"),
        ["nld"] = ("Néerlandais", "Dutch"), ["dut"] = ("Néerlandais", "Dutch"), ["nl"] = ("Néerlandais", "Dutch"), ["swe"] = ("Suédois", "Swedish"), ["sv"] = ("Suédois", "Swedish"),
        ["nor"] = ("Norvégien", "Norwegian"), ["nob"] = ("Norvégien", "Norwegian"), ["no"] = ("Norvégien", "Norwegian"), ["nb"] = ("Norvégien", "Norwegian"), ["dan"] = ("Danois", "Danish"), ["da"] = ("Danois", "Danish"),
        ["fin"] = ("Finnois", "Finnish"), ["fi"] = ("Finnois", "Finnish"), ["tur"] = ("Turc", "Turkish"), ["tr"] = ("Turc", "Turkish"), ["heb"] = ("Hébreu", "Hebrew"), ["he"] = ("Hébreu", "Hebrew"),
        ["tha"] = ("Thaï", "Thai"), ["th"] = ("Thaï", "Thai"), ["vie"] = ("Vietnamien", "Vietnamese"), ["vi"] = ("Vietnamien", "Vietnamese"), ["ind"] = ("Indonésien", "Indonesian"), ["id"] = ("Indonésien", "Indonesian"),
        ["ukr"] = ("Ukrainien", "Ukrainian"), ["uk"] = ("Ukrainien", "Ukrainian"), ["ces"] = ("Tchèque", "Czech"), ["cze"] = ("Tchèque", "Czech"), ["cs"] = ("Tchèque", "Czech"),
        ["hun"] = ("Hongrois", "Hungarian"), ["hu"] = ("Hongrois", "Hungarian"), ["ell"] = ("Grec", "Greek"), ["gre"] = ("Grec", "Greek"), ["el"] = ("Grec", "Greek"),
        ["ron"] = ("Roumain", "Romanian"), ["rum"] = ("Roumain", "Romanian"), ["ro"] = ("Roumain", "Romanian"), ["cat"] = ("Catalan", "Catalan"), ["ca"] = ("Catalan", "Catalan"),
        ["msa"] = ("Malais", "Malay"), ["may"] = ("Malais", "Malay"), ["ms"] = ("Malais", "Malay"), ["fil"] = ("Filipino", "Filipino"), ["tgl"] = ("Tagalog", "Tagalog"),
        // The rest of the languages a WEB-DL lists (20 or 30 subtitle tracks), so none falls back to « Track 14 ».
        ["bul"] = ("Bulgare", "Bulgarian"), ["bg"] = ("Bulgare", "Bulgarian"), ["hrv"] = ("Croate", "Croatian"), ["hr"] = ("Croate", "Croatian"), ["srp"] = ("Serbe", "Serbian"), ["sr"] = ("Serbe", "Serbian"),
        ["bos"] = ("Bosnien", "Bosnian"), ["bs"] = ("Bosnien", "Bosnian"), ["slk"] = ("Slovaque", "Slovak"), ["slo"] = ("Slovaque", "Slovak"), ["sk"] = ("Slovaque", "Slovak"), ["slv"] = ("Slovène", "Slovenian"),
        ["sl"] = ("Slovène", "Slovenian"), ["est"] = ("Estonien", "Estonian"), ["et"] = ("Estonien", "Estonian"), ["lav"] = ("Letton", "Latvian"), ["lv"] = ("Letton", "Latvian"), ["lit"] = ("Lituanien", "Lithuanian"),
        ["lt"] = ("Lituanien", "Lithuanian"), ["isl"] = ("Islandais", "Icelandic"), ["ice"] = ("Islandais", "Icelandic"), ["is"] = ("Islandais", "Icelandic"), ["fas"] = ("Persan", "Persian"), ["per"] = ("Persan", "Persian"),
        ["fa"] = ("Persan", "Persian"), ["urd"] = ("Ourdou", "Urdu"), ["ur"] = ("Ourdou", "Urdu"), ["ben"] = ("Bengali", "Bengali"), ["bn"] = ("Bengali", "Bengali"), ["tam"] = ("Tamoul", "Tamil"),
        ["ta"] = ("Tamoul", "Tamil"), ["tel"] = ("Télougou", "Telugu"), ["te"] = ("Télougou", "Telugu"), ["mal"] = ("Malayalam", "Malayalam"), ["ml"] = ("Malayalam", "Malayalam"), ["kan"] = ("Kannada", "Kannada"),
        ["kn"] = ("Kannada", "Kannada"), ["mar"] = ("Marathi", "Marathi"), ["mr"] = ("Marathi", "Marathi"), ["pan"] = ("Pendjabi", "Punjabi"), ["pa"] = ("Pendjabi", "Punjabi"), ["guj"] = ("Gujarati", "Gujarati"),
        ["gu"] = ("Gujarati", "Gujarati"), ["sqi"] = ("Albanais", "Albanian"), ["alb"] = ("Albanais", "Albanian"), ["sq"] = ("Albanais", "Albanian"), ["mkd"] = ("Macédonien", "Macedonian"), ["mac"] = ("Macédonien", "Macedonian"),
        ["mk"] = ("Macédonien", "Macedonian"), ["bel"] = ("Biélorusse", "Belarusian"), ["be"] = ("Biélorusse", "Belarusian"), ["kat"] = ("Géorgien", "Georgian"), ["geo"] = ("Géorgien", "Georgian"), ["ka"] = ("Géorgien", "Georgian"),
        ["hye"] = ("Arménien", "Armenian"), ["arm"] = ("Arménien", "Armenian"), ["hy"] = ("Arménien", "Armenian"), ["aze"] = ("Azéri", "Azerbaijani"), ["az"] = ("Azéri", "Azerbaijani"), ["kaz"] = ("Kazakh", "Kazakh"),
        ["kk"] = ("Kazakh", "Kazakh"), ["mon"] = ("Mongol", "Mongolian"), ["mn"] = ("Mongol", "Mongolian"), ["khm"] = ("Khmer", "Khmer"), ["km"] = ("Khmer", "Khmer"), ["lao"] = ("Lao", "Lao"),
        ["lo"] = ("Lao", "Lao"), ["mya"] = ("Birman", "Burmese"), ["bur"] = ("Birman", "Burmese"), ["my"] = ("Birman", "Burmese"), ["eus"] = ("Basque", "Basque"), ["baq"] = ("Basque", "Basque"),
        ["eu"] = ("Basque", "Basque"), ["glg"] = ("Galicien", "Galician"), ["gl"] = ("Galicien", "Galician"), ["cym"] = ("Gallois", "Welsh"), ["wel"] = ("Gallois", "Welsh"), ["cy"] = ("Gallois", "Welsh"),
        ["gle"] = ("Irlandais", "Irish"), ["ga"] = ("Irlandais", "Irish"), ["afr"] = ("Afrikaans", "Afrikaans"), ["af"] = ("Afrikaans", "Afrikaans"), ["swa"] = ("Swahili", "Swahili"), ["sw"] = ("Swahili", "Swahili"),
        ["nno"] = ("Norvégien", "Norwegian"), ["nn"] = ("Norvégien", "Norwegian"), ["tl"] = ("Tagalog", "Tagalog"), ["yue"] = ("Cantonais", "Cantonese"), ["lat"] = ("Latin", "Latin"), ["la"] = ("Latin", "Latin"),
        ["ltz"] = ("Luxembourgeois", "Luxembourgish"), ["lb"] = ("Luxembourgeois", "Luxembourgish"), ["mlt"] = ("Maltais", "Maltese"), ["mt"] = ("Maltais", "Maltese"), ["sin"] = ("Cingalais", "Sinhala"), ["si"] = ("Cingalais", "Sinhala"),
        ["nep"] = ("Népalais", "Nepali"), ["ne"] = ("Népalais", "Nepali"), ["mri"] = ("Maori", "Maori"), ["mao"] = ("Maori", "Maori"), ["mi"] = ("Maori", "Maori"), ["bre"] = ("Breton", "Breton"),
        ["br"] = ("Breton", "Breton"), ["cos"] = ("Corse", "Corsican"), ["co"] = ("Corse", "Corsican"), ["oci"] = ("Occitan", "Occitan"), ["oc"] = ("Occitan", "Occitan"), ["epo"] = ("Espéranto", "Esperanto"),
        ["eo"] = ("Espéranto", "Esperanto")
    };

    /// <summary>Menu text of a track, its language first (panel « A · Deux étages », ogsas 2026-12-10): the language
    /// ("Japanese"), else its title, else "Track 2". Details: what the title says beside the language and the format
    /// (<see cref="Beside"/>: « FLAC 2.0 » says nothing more, « English [SDH] » says « SDH »), then the codec, the channel
    /// layout of audio, and whether subtitles are forced or external.</summary>
    /// <param name="whole">The title as it is, when another track of the file would show the same line (<see cref="MpvLists.Tracks"/>).</param>
    /// <param name="region">The region of the language's code, for the same reason (<see cref="Region"/>).</param>
    public static (string Label, string Details) Track(string id, string? title, string? language, string? codec, int channels = 0, bool forced = false, bool external = false, bool whole = false, string? region = null)
    {
        var name = Language(language);
        var shownTitle = string.IsNullOrWhiteSpace(title) ? null : title!.Trim();
        var format = Codec(codec);
        // An unnamed code is still shown (« KAL »), rather than « Track 14 » which says nothing.
        var code = language?.Trim().Split('-', '_')[0];
        var shownCode = code is { Length: 2 or 3 } && code.All(char.IsAsciiLetter) && code.ToLowerInvariant() is not ("und" or "zxx" or "mis" or "mul") ? code.ToUpperInvariant() : null;
        var label = name ?? shownTitle ?? shownCode ?? Number(id);
        var details = new List<string>();
        if (name is not null && shownTitle is not null && (whole && !Names(language, name).Contains(shownTitle, StringComparer.CurrentCultureIgnoreCase) ? shownTitle : Beside(shownTitle, language, name, format, forced)) is { } beside) details.Add(Capitalize(beside));
        if (region is not null) details.Add(region);
        if (format is not null) details.Add(format);
        if (channels > 0) details.Add(channels switch { 1 => "mono", 2 => L("stéréo", "stereo"), 6 => "5.1", 8 => "7.1", _ => L($"{channels} canaux", $"{channels} channels") });
        if (forced) details.Add(L("forcés", "forced"));
        if (external) details.Add(L("fichier externe", "external file"));
        return (Capitalize(label), string.Join(" · ", details));
    }
    /// <summary>
    /// What a track's title says beside the rest of its line: null when it only says its language (in French or English),
    /// its format, channels or bitrate again; what follows them when it starts with them, without its brackets
    /// (« English [SDH] »: « SDH », « Français (VFF) »: « VFF »); the whole title otherwise. Until 2026-12-25 a title that
    /// held the language's name was left out whole: two tracks looked the same. Cases shared with the iPhone in
    /// tests/fixtures/track-names.json.
    /// </summary>
    private static string? Beside(string title, string? code, string name, string? format, bool forced)
    {
        var both = Names(code, name);
        var formats = format is null || Regex.IsMatch(format, $"^(?:{FormatWords})$", Loosely) ? FormatWords : $"{FormatWords}|{Regex.Escape(format)}";
        var said = $@"^(?:(?:{string.Join('|', both.Select(Regex.Escape))}|{formats}|{TrackWords}{(forced ? "|forced|forcée?s?" : "")})(?!\p{{L}})|{SoundWords})";
        // Brackets that say nothing more, wherever they are: « Commentary (English AAC 2.0) ».
        var rest = Regex.Replace(title, @"[(\[{]([^()\[\]{}]*)[)\]}]", x => After(x.Groups[1].Value).Length == 0 ? " " : x.Value);
        rest = After(rest);
        // The format at the end too (« Signs & Songs ASS »), not the language: « Commentary in English ».
        for (var before = ""; rest != before;) { before = rest; rest = Regex.Replace(rest, $@"\s+(?:(?:{formats})|{SoundWords})$", "", Loosely).TrimEnd(Separators); }
        return rest.Length > 0 ? rest : null;

        string After(string text)
        {
            for (var before = ""; text != before;)
            {
                before = text; text = text.Trim(Separators);
                if (Regex.Match(text, @"^[(\[{]([^()\[\]{}]*)[)\]}]$") is { Success: true } bracketed) text = bracketed.Groups[1].Value;
                text = Regex.Replace(text, said, "", Loosely);
            }
            return text;
        }
    }
    /// <summary>A language's names, French and English.</summary>
    private static string[] Names(string? code, string name) => !string.IsNullOrWhiteSpace(code) && Languages.TryGetValue(code.Trim().Split('-', '_')[0], out var names) ? [names.French, names.English] : [name];
    /// <summary>« Track 2 »: a track nothing else names, or tells from another one (<see cref="MpvLists.Tracks"/>).</summary>
    public static string Number(string id) => L($"Piste {id}", $"Track {id}");
    private const RegexOptions Loosely = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly char[] Separators = [.. " \t\u00a0-–—:|/\\·•,._~+&@"];
    /// <summary>The formats as titles write them; « DTS:X » says more than « DTS ».</summary>
    private const string FormatWords = @"dolby(?:\s*digital)?(?:\s*plus|\+)?(?:\s*true-?hd)?|true-?hd|dts(?![\s:-]*x\b)(?:[\s-]*(?:hd|es)\b)?(?:[\s-]*(?:ma|hra|master\s+audio)\b)?|e-?ac-?3|ac-?3|ddp?\+?|(?:he-?)?aac(?:[\s-]*lc\b)?|flac|l?pcm|mp3|opus|vorbis|subrip|srt|ass|ssa|pgs|sup|vobsub|web-?vtt|hdmv";
    private const string TrackWords = @"subtitles?|subs?|sous-titres?|audio(?![\s-]*descri)|track|piste";
    private const string SoundWords = @"(?:st[eé]r[eé]o|mono|surround)(?!\p{L})|\d\.\d(?:\.\d)?(?!\d)(?:\s*(?:ch|channels?|canaux)\b)?|\d\s*(?:ch|channels?|canaux)\b|\d+(?:[.,]\d+)?\s*(?:kb(?:ps|/s|it/s)|k?hz|bits?)\b";
    /// <summary>The region or script of a language's code (« pt-BR »: « BR », « zh-hant »: « Hant »); null without one.</summary>
    public static string? Region(string? code) => code?.Trim().Split('-', '_') is [_, .., { Length: 2 or 3 or 4 } last] && last.All(char.IsAsciiLetterOrDigit)
        ? last.Length == 4 ? char.ToUpperInvariant(last[0]) + last[1..].ToLowerInvariant() : last.ToUpperInvariant() : null;
    /// <summary>Name of a bonus video's kind (Jellyfin's ExtraType, as Mira web); null for a video of an Extras folder.</summary>
    public static string? ExtraKind(string? type) => type switch
    {
        "BehindTheScenes" => L("Coulisses", "Behind the scenes"),
        "DeletedScene" => L("Scène coupée", "Deleted scene"),
        "Featurette" => L("Making-of", "Featurette"),
        "Interview" => "Interview",
        "Scene" => L("Scène", "Scene"),
        "Short" => L("Court métrage", "Short"),
        "Clip" or "Sample" => L("Extrait", "Clip"),
        "Trailer" => L("Bande-annonce", "Trailer"),
        _ => null
    };
    /// <summary>Name of an ISO 639 code in Mira's language ("jpn", "fre", "pt-BR"); null when unknown or undetermined.</summary>
    public static string? Language(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var main = code.Trim().Split('-', '_')[0];
        if (main is "und" or "zxx" or "mis" or "mul") return null;
        return Languages.TryGetValue(main, out var name) ? L(name.French, name.English) : null;
    }
    public static string? Codec(string? codec) => codec?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "aac" => "AAC",
        "ac3" => "Dolby Digital",
        "eac3" => "Dolby Digital Plus",
        "truehd" => "Dolby TrueHD",
        "dts" => "DTS",
        "flac" => "FLAC",
        "opus" => "Opus",
        "vorbis" => "Vorbis",
        "mp3" => "MP3",
        var pcm when pcm.StartsWith("pcm", StringComparison.Ordinal) => "PCM",
        "subrip" or "srt" => "SRT",
        "ass" or "ssa" => "ASS",
        "hdmv_pgs_subtitle" or "pgs" => "PGS",
        "dvd_subtitle" or "vobsub" => "VobSub",
        "webvtt" => "WebVTT",
        "mov_text" => L("Texte", "Text"),
        "h264" => "H.264",
        "hevc" or "h265" => "HEVC",
        "av1" => "AV1",
        "vp9" => "VP9",
        "vp8" => "VP8",
        "mpeg2video" => "MPEG-2",
        "mpeg4" => "MPEG-4",
        var other => other.ToUpperInvariant()
    };
    /// <summary>Subtitle offset: "0,0 s", "+0,5 s", "−1,5 s" (French), "+0.5 s".</summary>
    public static string Delay(double seconds) => (seconds > 0 ? "+" : seconds < 0 ? "−" : "") + Math.Abs(seconds).ToString("0.0", Culture) + " s";
    private static string Capitalize(string text) => text.Length > 0 && char.IsLower(text[0]) ? char.ToUpper(text[0], Culture) + text[1..] : text;
    // "Episode 5", "Épisode 5", "Ep. 5", "E05" or "5": the number is already shown, the name adds nothing.
    private static readonly Regex GenericName = new(@"^\s*(?:(?:e|ep|eps|episode|épisode)\.?\s*)?\d+\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Line under the title. Episodes: "Episode 3 / 12 · Name", preceded by the season when the series has several
    /// (or when it is not the first). <paramref name="seriesEpisodes"/>, every episode of the series, gives the total
    /// once it is loaded. Other titles: year and duration.
    /// </summary>
    public static string Subtitle(MediaItem item, IReadOnlyList<MediaItem>? seriesEpisodes = null)
    {
        if (item.Type != "Episode") return item.Subtitle;
        var season = item.ParentIndexNumber;
        var episodes = seriesEpisodes ?? [];
        var sameSeason = episodes.Where(x => x.ParentIndexNumber == season).ToList();
        var position = sameSeason.FindIndex(x => x.Id == item.Id);
        var number = item.IndexNumber ?? (position >= 0 ? position + 1 : (int?)null);
        var seasons = episodes.Select(x => x.ParentIndexNumber ?? 0).Where(x => x > 0).Distinct().Count();
        var parts = new List<string>();
        if (season == 0) parts.Add(L("Épisodes spéciaux", "Specials"));
        else if (season is > 0 && (seasons > 1 || season > 1)) parts.Add(L($"Saison {season}", $"Season {season}"));
        var episode = number is null ? L("Épisode", "Episode") : L($"Épisode {number}", $"Episode {number}");
        // A partial list must not claim "Episode 30 / 12"; a season numbered from 1 with a gap counts to its last number
        // (E01, E02, E04: "Episode 2 / 4", not "/ 3"), and so does one that lacks its first episodes (E02 to E06:
        // "Episode 5 / 6", not "5 / 5" then "Episode 6"). Absolute numbering (E26 to E37 for a season of 12) has no total.
        var total = sameSeason.Count;
        if (sameSeason.Count > 0 && sameSeason.Min(x => x.IndexNumber ?? int.MaxValue) <= sameSeason.Count) total = Math.Max(total, sameSeason.Max(x => x.IndexNumber ?? 0));
        if (number is not null && total >= number) episode += $" / {total}";
        parts.Add(episode);
        var name = item.Name.Trim();
        if (name.Length > 0 && !GenericName.IsMatch(name) && !string.Equals(name, item.SeriesName, StringComparison.CurrentCultureIgnoreCase)) parts.Add(name);
        return string.Join(" · ", parts);
    }
    /// <summary>An episode under its series' name, in short: « S1 E3 · Its name », its name left out when it only repeats its number. Nothing for a film.</summary>
    public static string Short(MediaItem item)
    {
        if (item.Type != "Episode") return "";
        var number = item.IndexNumber is { } n ? L($"É{n}", $"E{n}") : ""; var season = item.ParentIndexNumber is { } s and > 0 ? $"S{s}" : "";
        var name = item.Name.Trim();
        if (GenericName.IsMatch(name) || string.Equals(name, item.SeriesName, StringComparison.CurrentCultureIgnoreCase)) name = "";
        return string.Join(" · ", new[] { $"{season} {number}".Trim(), name }.Where(x => x.Length > 0));
    }
}
