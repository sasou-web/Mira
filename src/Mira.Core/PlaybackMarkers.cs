using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Mira.Core;

/// <summary>Jellyfin media segment (10.10+): typed start/end markers such as an intro or credits.</summary>
public sealed record MediaSegment
{
    public string Type { get; init; } = "Unknown";
    public long StartTicks { get; init; }
    public long EndTicks { get; init; }
}
public sealed record MediaSegmentsResult { public List<MediaSegment> Items { get; init; } = []; }
public sealed record ChapterInfo
{
    public long StartPositionTicks { get; init; }
    public string? Name { get; init; }
}
public readonly record struct ChapterMark(double Start, string? Title);
/// <summary>Trailer: the whole of a trailer played before its film (<see cref="SkipPlanner.Film"/>), never from Jellyfin.</summary>
public enum SkipKind { Intro, Outro, Recap, Preview, Commercial, Trailer }
public readonly record struct SkipSegment(SkipKind Kind, double Start, double End);

/// <summary>Turns Jellyfin segments and chapter titles into skippable passages.</summary>
public static class PlaybackMarkers
{
    /// <summary>Shorter passages are noise: a skip button would vanish before it can be pressed.</summary>
    public const double MinimumLength = 3;
    /// <summary>A chapter longer than this is not an opening, recap or preview, whatever its title.</summary>
    public const double MaximumShortPassage = 360;
    /// <summary>
    /// A chapter named as the opening shorter than this, past the first quarter of the title, is not one: an opening lasts
    /// a minute and a half and comes early, and some releases name the eyecatch « Opening » (Haikyu!! S01E14: 12 s of title
    /// at 7:52 of 24:29).
    /// </summary>
    public const double MinimumOpening = 20;
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Recap = new(@"\b(recap|recapitulatif|previously|precedemment|resume de l.episode precedent)\b", Options);
    private static readonly Regex Preview = new(@"\b(preview|next episode|prochain episode|apercu|bande annonce|yokoku)\b", Options);
    // An opening by its name. « Intro » alone is weaker: many releases call the cold open « Intro » and the theme « OP ».
    private static readonly Regex Opening = new(@"\b(theme song|op\d{1,2}|opening (credits?|titles?|theme|song|sequence)|(theme|chanson|sequence|credits?|generique) d.ouverture|generique (de )?debut)\b", Options);
    private static readonly Regex IntroWord = new(@"\bintro\b", Options);
    // Words a story's own chapters carry too (« Ed Gets a Job », « Opening Night », « A Happy Ending »): they name a passage
    // only where a part of the title says nothing else, but for a number or a small word (« ED 2 », « The Ending Theme »,
    // « Opening - Unravel »), or when « OP » and « ED » stand in capitals before the song's name (« OP Unravel »).
    private const string Before = @"^(?:(?:the|l|le|main|first|second|new|creditless|clean|\d{1,2}(?:st|nd|rd|th)?)[\s.]+)*", After = @"(?:\s?#?\d{1,2})?(?:\s+(?:credits?|theme|song|titles?|sequence|animation|music|movie|video|version|logos?|part|tv|vf|vo|v?\d{1,2}))*$";
    private static readonly Regex OpeningAlone = new(Before + "(?:opening|ouverture|op)" + After, Options), EndingAlone = new(Before + "(?:ending|ed)" + After, Options), IntroductionAlone = new(Before + "introduction" + After, Options);
    private static readonly Regex Capitals = new(@"^\s*(?<word>OP|ED)\s(?!(?:[^\p{Ll}]*\p{Lu})[^\p{Ll}]*$)", RegexOptions.CultureInvariant);
    private static readonly Regex Parts = new(@"[:|/()\[\]""“”«»「」『』【】・~–—]|\s-\s", RegexOptions.CultureInvariant);
    // The cold open, before the opening: part of the story, never skipped (« Avant-générique », « Pre-OP », « Prologue »).
    private static readonly Regex ColdOpen = new(@"\b(cold open|prologue|avant generique|(pre|before|avant)\s*(l.|le\s+|the\s+)?(opening|op|intro|generique))\b", Options);
    // After the credits, or in the middle of them: a scene of its own (« Post-Credits Scene », « Post-ED », « After the Credits »,
    // « Scène post-générique »), never a passage: the next episode would start before it. « Post-OP » is the story too.
    private static readonly Regex AfterCredits = new(@"\b(stinger|(post|after|mid|apres)\s*(l.|le\s+|the\s+)?(end\s+)?(credits?|ending|outro|ed\s?\d{0,2}|opening|op\s?\d{0,2}|intro|generique))\b", Options);
    private static readonly Regex Outro = new(@"\b(ending (theme|song|sequence)|outro|credits|end credits|ed\d{1,2}|generique (de )?fin)\b", Options);
    private static readonly Regex Generic = new(@"\bgenerique\b", Options);

    public static double Seconds(long ticks) => ticks / (double)TimeSpan.TicksPerSecond;

    public static List<SkipSegment> FromJellyfin(IEnumerable<MediaSegment> segments) => segments
        .Select(s => (Kind: Parse(s.Type), Start: Seconds(s.StartTicks), End: Seconds(s.EndTicks)))
        .Where(s => s.Kind is not null && s.Start >= 0 && s.End - s.Start >= MinimumLength)
        .Select(s => new SkipSegment(s.Kind!.Value, s.Start, s.End))
        .OrderBy(s => s.Start).ToList();

    public static List<ChapterMark> FromJellyfin(IEnumerable<ChapterInfo> chapters) =>
        chapters.Select(c => new ChapterMark(Seconds(c.StartPositionTicks), c.Name)).Where(c => c.Start >= 0).OrderBy(c => c.Start).ToList();

    /// <summary>Anime and film releases often name their chapters: "Opening", "ED", "Générique de fin"…</summary>
    public static List<SkipSegment> FromChapters(IReadOnlyList<ChapterMark> chapters, double duration) =>
        Read(chapters, duration).Where(c => c.Kind is not null && !c.Cold).Select(c => new SkipSegment(c.Kind!.Value, c.Start, c.End)).ToList();
    /// <summary>
    /// The chapters with an end, their kind and whether they are the cold open: a title that says so (« Avant-générique »,
    /// « Pre-OP », « Prologue »), or an « Intro » that a chapter named as the opening follows (« Intro », « OP », « Part A »:
    /// the cold open, then the theme). A lone « Intro » stays the opening.
    /// </summary>
    private static List<(double Start, double End, SkipKind? Kind, bool Cold)> Read(IReadOnlyList<ChapterMark> chapters, double duration)
    {
        var ordered = chapters.Where(c => double.IsFinite(c.Start) && c.Start >= 0).OrderBy(c => c.Start).ToList();
        var kinds = new List<(double Start, double End, SkipKind? Kind, string? Title)>();
        for (var i = 0; i < ordered.Count; i++)
        {
            var start = ordered[i].Start;
            var end = i + 1 < ordered.Count ? ordered[i + 1].Start : duration;
            if (!double.IsFinite(end) || end - start < MinimumLength) continue;
            var kind = Classify(ordered[i].Title, start, duration);
            if (kind is not (null or SkipKind.Outro) && end - start > MaximumShortPassage) kind = null;
            if (kind is SkipKind.Intro && end - start < MinimumOpening && duration > 0 && start > duration / 4) kind = null;
            kinds.Add((start, end, kind, ordered[i].Title));
        }
        return kinds.Select((c, i) => (c.Start, c.End, c.Kind, IsColdOpen(c.Title)
            || c.Kind is SkipKind.Intro && IsBareIntro(c.Title) && kinds.Skip(i + 1).Any(l => l.Kind is SkipKind.Intro && !IsBareIntro(l.Title)))).ToList();
    }
    public static SkipKind? Classify(string? title, double start = 0, double duration = 0)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        var text = Plain(title);
        if (Recap.IsMatch(text)) return SkipKind.Recap;
        if (Preview.IsMatch(text)) return SkipKind.Preview;
        if (ColdOpen.IsMatch(text) || AfterCredits.IsMatch(text)) return null;
        if (NamesOpening(title, text) || IntroWord.IsMatch(text) || Alone(IntroductionAlone, title)) return SkipKind.Intro;
        if (Outro.IsMatch(text) || Alone(EndingAlone, title) || InCapitals("ED", title)) return SkipKind.Outro;
        // A bare "Générique" is the opening near the start and the credits near the end.
        if (Generic.IsMatch(text)) return duration > 0 && start > duration / 2 ? SkipKind.Outro : SkipKind.Intro;
        return null;
    }
    private static bool NamesOpening(string title, string text) => Opening.IsMatch(text) || Alone(OpeningAlone, title) || InCapitals("OP", title);
    /// <summary>A part of the title (« Chapter 1: Opening », « Opening - Unravel ») that is <paramref name="word"/> and nothing of a story.</summary>
    private static bool Alone(Regex word, string title) => Parts.Split(title).Any(part => word.IsMatch(Plain(part).Trim(' ', '.', ',', '!', '?', '…')));
    private static bool InCapitals(string word, string title) => Parts.Split(title).Any(part => Capitals.Match(part) is { Success: true } found && found.Groups["word"].Value == word);
    private static bool IsColdOpen(string? title) => !string.IsNullOrWhiteSpace(title) && ColdOpen.IsMatch(Plain(title));
    /// <summary>« Intro » or « Introduction » without a word that names the opening itself.</summary>
    private static bool IsBareIntro(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        var text = Plain(title);
        return (IntroWord.IsMatch(text) || Alone(IntroductionAlone, title)) && !NamesOpening(title, text) && !Generic.IsMatch(text);
    }
    /// <summary>Server segments are authoritative; chapter guesses only fill kinds and times the server left empty.</summary>
    public static List<SkipSegment> Merge(IReadOnlyList<SkipSegment> server, IReadOnlyList<SkipSegment> chapters) => server
        .Concat(chapters.Where(c => server.All(s => s.Kind != c.Kind && (c.End <= s.Start || c.Start >= s.End))))
        .OrderBy(s => s.Start).ToList();
    /// <summary>
    /// The passages of a title: Jellyfin's segments, then the chapters' (<see cref="Merge"/>). One exception: a server
    /// opening that is the chapters' cold open while they name the opening elsewhere. A segment provider that reads
    /// chapter names (Intro Skipper's chapter analysis, Chapter Segments Provider) takes « Intro » for the opening, and
    /// the button would offer to skip the start of the episode; the chapters' opening replaces it.
    /// </summary>
    public static List<SkipSegment> Passages(IReadOnlyList<SkipSegment> server, IReadOnlyList<ChapterMark> chapters, double duration)
    {
        var read = Read(chapters, duration);
        var openings = read.Where(c => c.Kind is SkipKind.Intro && !c.Cold).ToList();
        var cold = read.Where(c => c.Cold).ToList();
        static double Overlap(double a, double b, double c, double d) => Math.Max(0, Math.Min(b, d) - Math.Max(a, c));
        var kept = openings.Count == 0 ? server : server.Where(s => s.Kind is not SkipKind.Intro
            || openings.Any(o => Overlap(s.Start, s.End, o.Start, o.End) > 0)
            || !cold.Any(c => Overlap(s.Start, s.End, c.Start, c.End) >= .8 * (s.End - s.Start))).ToList();
        return Merge(kept, FromChapters(chapters, duration));
    }
    /// <summary>
    /// Page Down and Page Up in the player (Windows, Mac): the start of the next chapter, or of the one playing, or of the
    /// one before when it started under 3 s ago (as a CD player's « previous »). Null without chapters, or past the last.
    /// </summary>
    public static double? ChapterJump(IReadOnlyList<ChapterMark> chapters, double position, bool forward)
    {
        if (chapters.Count == 0) return null;
        if (forward) return chapters.Select(c => (double?)c.Start).FirstOrDefault(start => start > position + .5);
        var current = chapters.LastOrDefault(c => c.Start <= position + .5);
        if (current == default && chapters[0].Start > position + .5) return 0;
        var index = chapters.ToList().IndexOf(current);
        return position - current.Start >= 3 || index <= 0 ? current.Start : chapters[index - 1].Start;
    }
    /// <summary>The passage under the playhead. The last second is excluded so the button leaves cleanly.</summary>
    public static SkipSegment? Active(IReadOnlyList<SkipSegment> segments, double position)
    {
        foreach (var segment in segments) if (position >= segment.Start - .25 && position < segment.End - 1) return segment;
        return null;
    }
    /// <summary>
    /// The opening or recap to jump over without a press at <paramref name="position"/>, with « Passer les intros et les
    /// récaps »: once each, so that going back into one plays it (as Mira web, timeline.js). A passage of the same kind
    /// over one already jumped (the opening of the chapters, then Jellyfin's) is the same passage.
    /// </summary>
    public static SkipSegment? AutoSkip(IReadOnlyList<SkipSegment> segments, double position, bool enabled, IEnumerable<SkipSegment> skipped) =>
        enabled && Active(segments, position) is { Kind: SkipKind.Intro or SkipKind.Recap } segment
        && !skipped.Any(s => s.Kind == segment.Kind && s.Start < segment.End && segment.Start < s.End) ? segment : null;
    /// <summary>Without a credits marker, the next episode is offered over this many last seconds.</summary>
    public const double NextEpisodeLead = 20;
    /// <summary>With "Enchaîner les épisodes", the next-episode button counts down over this much playback, as on streaming services.</summary>
    public const double CountdownLength = 10;
    /// <summary>
    /// The passage offered over the video at <paramref name="position"/>: the active one, or, with a next episode and
    /// no credits marker, the last <see cref="NextEpisodeLead"/> seconds of a title over two minutes long. Never over a
    /// scene after the credits (<paramref name="chapters"/>), nor before one still to come: the next episode covered it, then
    /// started before its end. It follows the scene by itself, at the end of the file.
    /// </summary>
    public static SkipSegment? Offer(IReadOnlyList<SkipSegment> segments, double position, double duration, bool hasNext, IReadOnlyList<ChapterMark>? chapters = null)
    {
        var active = Active(segments, position);
        if (active is null && hasNext && duration > 120 && position > 0 && duration - position <= NextEpisodeLead && !SceneAhead(chapters ?? [], position, duration))
            active = new SkipSegment(SkipKind.Outro, duration - NextEpisodeLead, duration);
        return active;
    }
    /// <summary>A scene after the credits, named by its chapter, playing at <paramref name="position"/> or still to come.</summary>
    private static bool SceneAhead(IReadOnlyList<ChapterMark> chapters, double position, double duration)
    {
        var ordered = chapters.Where(c => double.IsFinite(c.Start)).OrderBy(c => c.Start).ToList();
        return ordered.Where((c, i) => (i + 1 < ordered.Count ? ordered[i + 1].Start : duration) > position
            && !string.IsNullOrWhiteSpace(c.Title) && Classify(c.Title) is null && AfterCredits.IsMatch(Plain(c.Title))).Any();
    }
    /// <summary>Where the next-episode countdown ends, in playback time: pausing pauses it.</summary>
    public static double CountdownEnd(double position, SkipSegment segment) => Math.Max(position, segment.Start) + CountdownLength;
    /// <summary>True when skipping would only leave further credits/previews or a few seconds of video.</summary>
    public static bool EndsPlayback(IReadOnlyList<SkipSegment> segments, SkipSegment segment, double duration)
    {
        if (duration <= 0 || segment.Kind is not (SkipKind.Outro or SkipKind.Preview)) return false;
        var end = segment.End;
        foreach (var next in segments.OrderBy(s => s.Start))
            if (next.Start >= segment.Start && next.Start <= end + 2 && next.Kind is SkipKind.Outro or SkipKind.Preview) end = Math.Max(end, next.End);
        return duration - end < 5;
    }
    public static string Label(SkipKind kind, bool episode, bool nextEpisode) => nextEpisode ? L("Épisode suivant", "Next episode") : kind switch
    {
        SkipKind.Intro => episode ? L("Passer l’opening", "Skip intro") : L("Passer l’intro", "Skip intro"),
        SkipKind.Outro => episode ? L("Passer l’ending", "Skip credits") : L("Passer le générique", "Skip credits"),
        SkipKind.Recap => L("Passer le récap", "Skip recap"),
        SkipKind.Preview => L("Passer l’aperçu", "Skip preview"),
        SkipKind.Trailer => Trailers.SkipLabel,
        _ => L("Passer la pub", "Skip ad")
    };
    /// <summary>
    /// The passages the bar draws thinner (intro, recap, preview, ad, end credits; never a trailer), in order: what Mira
    /// can skip, seen at a glance (mock-up 2 B, 2026-12-03).
    /// </summary>
    public static IReadOnlyList<SkipSegment> OnBar(IEnumerable<SkipSegment> passages) =>
        [.. passages.Where(p => p.Kind != SkipKind.Trailer && p.End > p.Start).OrderBy(p => p.Start)];
    /// <summary>
    /// What the bar's bubble says over a passage: its name and where it ends (« Intro · until 2:35 »), the name alone
    /// when it runs to the end (« Credits »); null outside any.
    /// </summary>
    public static string? BarText(IReadOnlyList<SkipSegment> passages, double seconds, double duration)
    {
        foreach (var p in passages)
        {
            if (seconds < p.Start || seconds >= p.End) continue;
            var name = p.Kind switch
            {
                SkipKind.Intro => "Intro",
                SkipKind.Outro => L("Générique", "Credits"),
                SkipKind.Recap => L("Récap", "Recap"),
                SkipKind.Preview => L("Aperçu", "Preview"),
                _ => L("Pub", "Ad")
            };
            return duration > 0 && p.End >= duration - 1 ? name : name + L(" · jusqu’à ", " · until ") + PlayerTime.Clock(p.End);
        }
        return null;
    }
    /// <summary>
    /// A chapter without a real name: none, or its number only (« Chapter 3 », « Chapitre 03 », « 3 », « 00:12:30.000 »),
    /// the name a tool gives when the file has none. No reason to offer the chapter list.
    /// </summary>
    public static bool IsNumbered(string? title) =>
        string.IsNullOrWhiteSpace(title) || Regex.IsMatch(title.Trim(), @"^(?:(?:chapter|chapitre|chap\.?|ch\.?)\s*)?[\d:.]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static SkipKind? Parse(string? type) => type switch
    {
        "Intro" => SkipKind.Intro,
        "Outro" => SkipKind.Outro,
        "Recap" => SkipKind.Recap,
        "Preview" => SkipKind.Preview,
        "Commercial" => SkipKind.Commercial,
        _ => null
    };
    private static string Plain(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(c is '_' or '-' or '’' ? ' ' : c);
        return builder.ToString().ToLowerInvariant();
    }
}
