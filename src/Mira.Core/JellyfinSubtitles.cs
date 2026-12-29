using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mira.Core;

/// <summary>A subtitle file to keep on Jellyfin (POST Videos/{id}/Subtitles): its format (« srt »), ISO 639-2 language, flags and content.</summary>
public sealed record SubtitleUpload(string Format, string Language, bool Forced, bool HearingImpaired, byte[] Data);
/// <summary>
/// What became of a subtitle sent to Jellyfin. KeptInJellyfinData: Jellyfin could not write beside the video (it only
/// reads the media folders a Mira install gave it), so its library now keeps the subtitles in Jellyfin's own data.
/// </summary>
public enum SubtitleKept { Kept, KeptInJellyfinData, Refused, NotWritten, Unavailable }
/// <summary>A subtitle Jellyfin's subtitle extension (Open Subtitles…) found for a title (Items/{id}/RemoteSearch/Subtitles).</summary>
/// <remarks>Score and Source: Mira's own provider (« Mira ») says how well each result fits the file (0 to 100) and which site it is from.</remarks>
public sealed record RemoteSubtitle(string Id, string Name, string Provider, string Format, string Language, int Downloads, bool HashMatch, bool Forced, bool HearingImpaired, bool MachineTranslated,
    int? Score = null, string? Source = null);

/// <summary>
/// « Sous-titres gardés sur Jellyfin » (Windows and Mac; Mira web's js/subtitles.js says the same, the shared cases
/// in tests/fixtures/subtitles.json): a file loaded during playback sent to Jellyfin, which every device then offers,
/// and the search of Jellyfin's subtitle extension, shown only when one is installed.
/// </summary>
public static class JellyfinSubtitles
{
    /// <summary>The formats Mira sends: those its file pickers offer, all among Jellyfin's subtitle extensions.</summary>
    public static readonly IReadOnlyList<string> Formats = ["srt", "ass", "ssa", "vtt", "sub"];
    /// <summary>A file bigger than this is no subtitle file.</summary>
    public const int MaxSize = 4 * 1024 * 1024;
    /// <summary>The words a file's name uses for a language besides its codes (declared before <see cref="Known"/>, which is made with them).</summary>
    private static readonly Dictionary<string, string[]> Words = new()
    {
        ["fr"] = ["french", "francais", "français", "vf", "vff", "vfq", "vostfr"],
        ["en"] = ["english", "anglais", "vosta"],
        ["ja"] = ["jp", "japanese", "japonais"],
        ["es"] = ["spanish", "espanol", "español"],
        ["de"] = ["german", "deutsch", "allemand"],
        ["it"] = ["italian", "italiano"],
        ["pt"] = ["portuguese", "portugues", "português"],
    };
    /// <summary>
    /// The languages searched and guessed, by the code Jellyfin understands (ISO 639-2 B, as its own dashboard sends):
    /// each one Réglages offers for the tracks (<see cref="TrackLanguages.Known"/>), by its codes, plus the words a
    /// file's name uses for the most common ones.
    /// </summary>
    private static readonly (string Code, string[] Names)[] Known = [.. TrackLanguages.Known.Select(x =>
    {
        var codes = x.Codes.Split(',');
        return (codes[0], codes.Concat(Words.TryGetValue(x.Two, out var words) ? words : []).ToArray());
    })];
    private static readonly string[] ForcedNames = ["forced", "force", "forces", "forcé", "forcés"];
    private static readonly string[] HearingNames = ["sdh", "cc", "hi"];

    /// <summary>The code Jellyfin searches with for a language code (« fr », « fra » → « fre »); null when Mira does not know it.</summary>
    public static string? SearchCode(string? code) =>
        code?.Trim().Split('-', '_')[0].ToLowerInvariant() is { Length: > 0 } main ? Known.FirstOrDefault(x => x.Names.Contains(main)).Code : null;
    /// <summary>The languages offered to search: those of the subtitle preferences, then Mira's language and the other one, three at most.</summary>
    public static IReadOnlyList<string> SearchLanguages(string? preferences) =>
        (preferences ?? "").Split(',').Select(SearchCode).Append(IsFrench ? "fre" : "eng").Append(IsFrench ? "eng" : "fre").OfType<string>().Distinct().Take(3).ToList();

    /// <summary>
    /// What a file's name says of it: its format, then the language, « forced » and « sdh » tags its name ends with
    /// (« Film.2021.fr.forced.srt »), else the first language of the preferences. A language may carry its region or
    /// script (« Film.fr-CA.srt », « Film.pt-BR.forced.srt », « Film.es-419.srt »: as Bazarr and streaming services name
    /// subtitles, and as Jellyfin reads them): it is that language. Null for a format Mira does not send.
    /// </summary>
    public static (string Format, string Language, bool Forced, bool HearingImpaired)? Guess(string fileName, string? preferences)
    {
        var format = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
        if (!Formats.Contains(format)) return null;
        string? language = null; bool forced = false, hearing = false;
        var words = Path.GetFileNameWithoutExtension(fileName).Split(['.', ' ', '[', ']', '(', ')'], StringSplitOptions.RemoveEmptyEntries).SelectMany(NameWords).ToArray();
        // From the end of the name: the tags stop at the first word that is none (« Movie.It.Follows.en » is English).
        foreach (var word in words.Reverse().Select(x => x.ToLowerInvariant()))
        {
            if (ForcedNames.Contains(word)) forced = true;
            else if (HearingNames.Contains(word)) hearing = true;
            else if (language is null && Known.FirstOrDefault(x => x.Names.Contains(word)).Code is { } code) language = code;
            else break;
        }
        return (format, language ?? SearchLanguages(preferences)[0], forced, hearing);
    }
    /// <summary>
    /// The words of one part of a file's name, cut at its dashes and underscores; but a language followed by its region or
    /// script (« fr-CA », « en_US », « es-419 », « zh-Hant-TW ») is one word, the language's: « CA » is Canada there, not
    /// Catalan. « hi » and « cc » after a language stay tags (« en-hi » is English for the deaf and hard of hearing).
    /// </summary>
    private static IEnumerable<string> NameWords(string part)
    {
        var words = part.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            yield return words[i];
            if (!Known.Any(x => x.Names.Contains(words[i].ToLowerInvariant()))) continue;
            while (i + 1 < words.Length && Subtag.IsMatch(words[i + 1]) && !HearingNames.Contains(words[i + 1].ToLowerInvariant())) i++;
        }
    }
    /// <summary>A region (ISO 3166, UN M49) or script (ISO 15924) subtag, as BCP 47 writes them after a language.</summary>
    private static readonly Regex Subtag = new(@"^(?:[a-z]{2}|[a-z]{4}|[0-9]{3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The search's results: the version of this very file first (its hash), then those people wrote; among them, by how
    /// well Mira says they fit the file (a result of another provider counts as an average one, <see cref="Unscored"/>),
    /// then the most downloaded first.
    /// </summary>
    public static IReadOnlyList<RemoteSubtitle> Sort(IEnumerable<RemoteSubtitle> found) =>
        found.OrderByDescending(x => x.HashMatch).ThenBy(x => x.MachineTranslated).ThenByDescending(x => x.Score ?? Unscored).ThenByDescending(x => x.Downloads).ToList();
    /// <summary>Where a result Mira did not score stands among those it did: what Mira would take once aligned.</summary>
    public const int Unscored = 35;
    /// <summary>A result as a row: its name, then « OpenSubtitles · SRT · 1 234 téléchargements · pour ce fichier ».</summary>
    public static (string Label, string Details) Describe(RemoteSubtitle subtitle) => (subtitle.Name.Length > 0 ? subtitle.Name : L("Sous-titres", "Subtitles"), string.Join(" · ", new[]
    {
        subtitle.Provider == "Mira" && subtitle.Source is { Length: > 0 } source ? "Mira · " + source : subtitle.Provider,
        subtitle.Score is { } score ? L($"note {score}/100", $"score {score}/100") : "", subtitle.Format.ToUpperInvariant(),
        subtitle.Downloads > 0 ? Thousands(subtitle.Downloads) + " " + Plural(subtitle.Downloads, "téléchargement", "téléchargements", "download", "downloads") : "",
        subtitle.HashMatch ? L("pour ce fichier", "for this file") : "", subtitle.Forced ? L("forcés", "forced") : "", subtitle.HearingImpaired ? L("pour sourds et malentendants", "for the deaf and hard of hearing") : "",
        subtitle.MachineTranslated ? L("traduction automatique", "machine translation") : "",
    }.Where(x => x.Length > 0)));
    internal static string Thousands(int count) => IsFrench ? Regex.Replace(count.ToString(CultureInfo.InvariantCulture), @"\B(?=(\d{3})+(?!\d))", "\u00A0") : count.ToString("N0", Culture);
    /// <summary>A result as Jellyfin gives it (RemoteSubtitleInfo); null without an id to keep it by.</summary>
    public static RemoteSubtitle? FromJellyfin(JsonObject found, string language) => Field(found, "Id") is { Length: > 0 } id
        ? new RemoteSubtitle(id, Field(found, "Name") ?? "", Field(found, "ProviderName") ?? "", Field(found, "Format") ?? "srt", Field(found, "ThreeLetterISOLanguageName") ?? language,
            found["DownloadCount"] is JsonValue count && count.TryGetValue<int>(out var downloads) ? downloads : 0,
            Flag(found, "IsHashMatch"), Flag(found, "Forced"), Flag(found, "HearingImpaired"), Flag(found, "MachineTranslated") || Flag(found, "AiTranslated"),
            MiraScore(found), Field(found, "ProviderName") == "Mira" ? Field(found, "Author") : null)
        : null;
    /// <summary>The score « Mira » writes at the head of its comment (« 57/100 · … »); null for another provider.</summary>
    private static int? MiraScore(JsonObject found) =>
        Field(found, "ProviderName") == "Mira" && Field(found, "Comment") is { } comment && Regex.Match(comment, @"^(\d{1,3})/100") is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    private static string? Field(JsonObject node, string name) => node[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    private static bool Flag(JsonObject node, string name) => node[name] is JsonValue value && value.TryGetValue<bool>(out var on) && on;
    /// <summary>
    /// The sentence said before any search: what leaves the server, and for whom. « Mira » (the extension's own provider)
    /// sends neither the file's name nor anything of the file but its fingerprint: it gets its own sentence.
    /// </summary>
    public static string Privacy(IReadOnlyList<string> providers)
    {
        var mira = providers.Contains("Mira");
        var others = providers.Where(p => p != "Mira").ToList();
        var said = others.Count > 0 || !mira
            ? L($"Jellyfin demande à {(others.Count > 0 ? string.Join(" et ", others) : "son extension de sous-titres")} : le nom du fichier et son empreinte partent chez ce service.",
                $"Jellyfin asks {(others.Count > 0 ? string.Join(" and ", others) : "its subtitles plugin")}: the file’s name and its fingerprint go to that service.")
            : "";
        var miraSaid = mira ? L("Mira demande à OpenSubtitles, et à SubDL s’il est réglé : l’empreinte et la taille du fichier, ses identifiants IMDb ou TMDb et la langue partent chez ces services, jamais le nom du fichier.", "Mira asks OpenSubtitles, and SubDL when it is set up: the file’s fingerprint and size, the title’s IMDb or TMDb ids and the language go to those services, never the file’s name.") : "";
        return string.Join(" ", new[] { said, miraSaid }.Where(x => x.Length > 0));
    }

    /// <summary>What happened, in a sentence: « Sous-titres gardés sur Jellyfin, en français : … ».</summary>
    public static string KeptText(SubtitleKept kept, string? language)
    {
        var name = PlayerText.Language(language) is { } known ? L(", en " + known.ToLower(Culture), ", in " + known) : "";
        return kept switch
        {
            SubtitleKept.Kept => L($"Sous-titres gardés sur Jellyfin{name} : tes autres appareils les proposent aussi.", $"Subtitles kept on Jellyfin{name}: your other devices offer them too."),
            SubtitleKept.KeptInJellyfinData => L($"Sous-titres gardés sur Jellyfin{name} : tes autres appareils les proposent aussi. Jellyfin n’a que le droit de lire le dossier de tes vidéos : il range ceux de cette bibliothèque dans ses propres données.", $"Subtitles kept on Jellyfin{name}: your other devices offer them too. Jellyfin may only read your videos’ folder: it keeps those of this library in its own data."),
            SubtitleKept.Refused => L("Ton compte Jellyfin n’a pas le droit de gérer les sous-titres : son administrateur peut le lui donner (Tableau de bord → Utilisateurs).", "Your Jellyfin account isn’t allowed to manage subtitles: its administrator can allow it (Dashboard → Users)."),
            SubtitleKept.Unavailable => L("Ce résultat n’a pas pu être récupéré auprès de son site (fichier absent, ou pas celui de cet épisode) : essaie un autre résultat.", "This result couldn’t be fetched from its site (file missing, or not this episode’s): try another one."),
            _ => L("Jellyfin n’a pas pu enregistrer ces sous-titres : il n’a pas le droit d’écrire dans le dossier de ce titre.", "Jellyfin couldn’t save these subtitles: it isn’t allowed to write in this title’s folder."),
        };
    }
    /// <summary>Réglages → Audio and subtitles (<see cref="PlayerSettings.KeepLoadedSubtitles"/>).</summary>
    public static string KeepName => L("Garder sur Jellyfin les sous-titres chargés", "Keep loaded subtitles on Jellyfin");
    /// <summary>The setting's line: what a file loaded in the player becomes.</summary>
    public static string KeepDetails => L("Un fichier chargé dans le lecteur part aussi sur Jellyfin, si ton compte a le droit d’ajouter des sous-titres : tes autres appareils le proposent. Sinon, il ne vaut que pour cette lecture.",
        "A file you load in the player goes to Jellyfin too, if your account may add subtitles: your other devices offer it. Otherwise it’s only for that playback.");
    public static string SendingText => L("Envoi des sous-titres à Jellyfin…", "Sending the subtitles to Jellyfin…");
    public static string ReadingText => L("Jellyfin lit le nouveau fichier…", "Jellyfin is reading the new file…");
    public static string NotListedText => L(" Jellyfin ne les montre pas encore : ils seront proposés à la prochaine lecture.", " Jellyfin doesn’t list them yet: they’ll be offered the next time you play this.");
    public static string NotKeptText => L("Jellyfin n’a pas gardé ces sous-titres. ", "Jellyfin didn’t keep these subtitles. ");
    /// <summary>
    /// A file loaded during playback, kept on Jellyfin: read, sent (<see cref="JellyfinClient.KeepSubtitleAsync"/>), then
    /// looked for in what Jellyfin lists, so that « gardés » is only said of a file Jellyfin really has. The sentence to
    /// say, whether it is a failure, and the file on the server (null until listed); <paramref name="progress"/> hears each step. Jellyfin's errors are thrown.
    /// </summary>
    public static async Task<(string Text, bool Failed, string? Path)> KeepLoadedAsync(JellyfinClient client, string itemId, string? sourceId, string file,
        (string Format, string Language, bool Forced, bool HearingImpaired) guess, Action<string> progress, TimeSpan wait, CancellationToken ct = default)
    {
        SubtitleUpload? upload;
        try { upload = await ReadAsync(file, guess, ct); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (UnreadableText, true, null); }
        if (upload is null) return (TooBigText, true, null);
        progress(SendingText);
        var (kept, listed) = await KeepAsync(client, itemId, sourceId, upload, () => progress(ReadingText), wait, ct);
        var said = KeptText(kept, guess.Language);
        if (!IsKept(kept)) return (said, true, null);
        return listed is not null ? (said, false, listed.Path) : (said + NotListedText, false, null);
    }
    /// <summary>
    /// One subtitle file sent to Jellyfin, then looked for in what it lists for <paramref name="wait"/> at most: what
    /// became of it, and the track Jellyfin lists for it already. <paramref name="sent"/> hears that it was sent and kept.
    /// </summary>
    public static async Task<(SubtitleKept Kept, MediaStream? Listed)> KeepAsync(JellyfinClient client, string itemId, string? sourceId, SubtitleUpload upload, Action? sent, TimeSpan wait, CancellationToken ct = default)
    {
        var before = await client.StreamsAsync(itemId, sourceId, ct);
        var kept = await client.KeepSubtitleAsync(itemId, upload, ct);
        if (!IsKept(kept)) return (kept, null);
        sent?.Invoke();
        return (kept, await client.KeptSubtitleAsync(itemId, sourceId, before, wait, upload.Language, upload.Format, ct));
    }
    public static bool IsKept(SubtitleKept kept) => kept is SubtitleKept.Kept or SubtitleKept.KeptInJellyfinData;
    /// <summary>Why a subtitle file could not be deleted from Jellyfin; null once it is gone (its row goes with it, nothing to say).</summary>
    public static string? DeletedText(SubtitleDeleted result) => result switch
    {
        SubtitleDeleted.Refused => L("Seul un administrateur de ce Jellyfin peut supprimer un fichier de sous-titres.", "Only an administrator of this Jellyfin can delete a subtitle file."),
        SubtitleDeleted.NotDeleted => L("Jellyfin n’a pas pu supprimer ce fichier : il n’a pas le droit de modifier le dossier de ce titre.", "Jellyfin couldn’t delete this file: it isn’t allowed to change this title’s folder."),
        _ => null,
    };
    public static string DeleteName => L("Supprimer ce fichier de sous-titres", "Delete this subtitle file");
    public static string DeleteAsk => L("Supprimer ce fichier ?", "Delete this file?");
    public static string DeleteDetails => L("Il disparaît de ton serveur, pour tout le monde.", "It goes from your server, for everyone.");
    public static string DeleteKeep => L("Garder", "Keep");
    public static string Delete => L("Supprimer", "Delete");
    public static string Deleting => L("Suppression…", "Deleting…");
    public static string TooBigText => L("Ce fichier est trop gros pour des sous-titres : Mira ne l’envoie pas à Jellyfin.", "This file is too big to be subtitles: Mira doesn’t send it to Jellyfin.");
    public static string UnreadableText => L("Mira n’a pas pu relire ce fichier de sous-titres : il a peut-être été déplacé.", "Mira couldn’t read this subtitle file again: it may have been moved.");
    /// <summary>A file loaded during playback, read to be sent (<see cref="Guess"/> for what it is); null when it is too big to be subtitles.</summary>
    public static async Task<SubtitleUpload?> ReadAsync(string file, (string Format, string Language, bool Forced, bool HearingImpaired) guess, CancellationToken ct = default) =>
        new FileInfo(file).Length > MaxSize ? null : new SubtitleUpload(guess.Format, guess.Language, guess.Forced, guess.HearingImpaired, await File.ReadAllBytesAsync(file, ct));
    /// <summary>
    /// The format of a subtitle file read from what it holds (« [Script Info] » = ASS, « WEBVTT », SRT times), the one a
    /// search result announced only when the content says nothing: a source that labels an ASS file « SRT » (SubDL,
    /// OpenSubtitles) gave Jellyfin a .srt it could never read, and each new try another copy of it.
    /// </summary>
    public static string FormatOf(byte[] data, string? announced, string? language)
    {
        var said = announced?.ToLowerInvariant() is { } named && Formats.Contains(named) ? named : "srt";
        return Mira.Core.Subtitles.SubtitleText.FormatOf(Mira.Core.Subtitles.SubtitleText.Decode(data, language)) is { } read && Formats.Contains(read) ? read : said;
    }
    /// <summary>A subtitle stream's file extension for Jellyfin's Stream.{ext} address (subrip → srt, webvtt → vtt).</summary>
    public static string Extension(string? codec) => codec?.ToLowerInvariant() switch { "subrip" or "srt" or null or "" => "srt", "webvtt" or "vtt" => "vtt", var other => other };
    /// <summary>
    /// The subtitle file a title did not have at a previous look: the one just kept, once Jellyfin has read it. By its
    /// path, since a new file may move the indexes of the others. Someone else may add theirs at that moment: the one in
    /// <paramref name="language"/> first; with a <paramref name="format"/> (a file sent from here, named by both), that one only.
    /// </summary>
    public static MediaStream? Arrived(IEnumerable<MediaStream> before, IEnumerable<MediaStream> now, string? language = null, string? format = null)
    {
        var known = before.Where(x => x.Type == "Subtitle" && x.IsExternal).Select(x => x.Path).ToHashSet();
        List<MediaStream> arrived = [.. now.Where(x => x.Type == "Subtitle" && x.IsExternal && x.Path is { Length: > 0 } && !known.Contains(x.Path))];
        return arrived.FirstOrDefault(x => CanBe(x, language, format)) ?? (format is null ? arrived.FirstOrDefault() : null);
    }
    /// <summary>Whether a file Jellyfin lists can be one sent to it in this language and format: Jellyfin names it by both (« Film.fre.srt »). A language it does not say rules nothing out.</summary>
    public static bool CanBe(MediaStream listed, string? language, string? format) =>
        (format is null || string.Equals(Path.GetExtension(listed.Path)?.TrimStart('.'), format, StringComparison.OrdinalIgnoreCase))
        && (SeriesTracks.LanguageKey(language) is not { } sent || SeriesTracks.LanguageKey(listed.Language) is not { } said || sent == said);
}
