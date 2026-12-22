namespace Mira.Core;

/// <summary>
/// The cast of a title Jellyfin filled with the voices of every dub: its AniList extension keeps them one after another
/// under the same character (« Maomao » eight times, « Yoruichi » nineteen), with nothing saying the language, and the
/// twelve places of a title's page went to the dubs of two characters. Told here by the list itself; then each character
/// comes once, with its original voice when known: a person AniDB knows (its extension names the original cast only).
/// Any other title keeps its cast as it is: twelve « Legionnaire » of a film are twelve actors. Same rules on the iPhone
/// (Library/DubbedCast.swift), cases shared in tests/fixtures/cast.json.
/// </summary>
public static class DubbedCast
{
    /// <summary>Fewer characters than this with several voices, and it is a film's own cast (« Legionnaire », « Self »).</summary>
    public const int LeastShared = 3;
    /// <summary>The characters whose voices are asked about: those of a page, and a few for the ones left out.</summary>
    public const int Asked = MediaItem.CastShown + 8;
    /// <summary>Jellyfin's name for AniDB's id of a person.</summary>
    public const string OriginalProvider = "AniDB";

    /// <summary>Several voices for at least three characters, and for half of them or more.</summary>
    public static bool Is(IReadOnlyCollection<PersonInfo> people)
    {
        var roles = Roles(people);
        var shared = roles.Count(x => x.Count() > 1);
        return shared >= LeastShared && shared * 2 >= roles.Count;
    }
    /// <summary>The ids whose AniDB id settles who the original voice is: empty when the cast is not a list of dubs.</summary>
    public static string[] ToAsk(IReadOnlyCollection<PersonInfo> people) => !Is(people) ? []
        : Roles(people).Take(Asked).Where(x => x.Count() > 1).SelectMany(x => x).Select(x => x.Id).OfType<string>().Where(x => x.Length > 0).Distinct().ToArray();
    /// <summary>
    /// Each character once, where its first voice was: the first of its voices among <paramref name="originals"/>, else
    /// the first listed. One card a person, everyone else in place. An original voice of several characters goes to the
    /// first Jellyfin lists for it that has no original yet, and the others are left out: Jellyfin gives a person's
    /// characters together, so a small part shared with a dub's voice came before the main one (Lingli was shown and
    /// Gyokuyou, same actress, was not; the Dell, 2026-12-22). A character without a known original takes its next voice
    /// not shown yet.
    /// </summary>
    public static List<PersonInfo> Of(List<PersonInfo> people, IReadOnlySet<string>? originals = null)
    {
        if (!Is(people)) return people;
        // By the entry of each character's first voice (the same person may be listed twice): what goes in its place.
        var voices = new Dictionary<PersonInfo, PersonInfo>(ReferenceEqualityComparer.Instance);
        var shown = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Original(PersonInfo person) => person.Id is { } id && originals?.Contains(id) == true;
        var chosen = new Dictionary<string, PersonInfo>(StringComparer.OrdinalIgnoreCase);
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var person in people.Where(x => IsVoice(x) && Original(x)))
            if (!placed.Contains(Who(person)) && chosen.TryAdd(Key(person.Role!), person)) placed.Add(Who(person));
        foreach (var role in Roles(people))
        {
            var voice = chosen.GetValueOrDefault(role.Key) ?? (role.Any(Original) ? null : role.FirstOrDefault(x => !shown.Contains(Who(x))));
            if (voice is not null && shown.Add(Who(voice))) voices[role.First()] = voice;
        }
        return people.Select(x => IsVoice(x) ? voices.GetValueOrDefault(x) : x).OfType<PersonInfo>().ToList();
    }

    /// <summary>The characters in the order of their first voice, each with its voices: one a person.</summary>
    private static List<IGrouping<string, PersonInfo>> Roles(IReadOnlyCollection<PersonInfo> people) =>
        people.Where(IsVoice).DistinctBy(x => (Key(x.Role!).ToUpperInvariant(), Who(x).ToUpperInvariant())).GroupBy(x => Key(x.Role!), StringComparer.OrdinalIgnoreCase).ToList();
    private static bool IsVoice(PersonInfo person) => string.Equals(person.Type, "Actor", StringComparison.OrdinalIgnoreCase) && person.Name.Trim().Length > 0 && Key(person.Role ?? "").Length > 0;
    private static string Who(PersonInfo person) => person.Name.Trim();
    /// <summary>« Nagara (voice) » is « Nagara ».</summary>
    private static string Key(string role)
    {
        role = role.Trim();
        return role.EndsWith(')') && role.LastIndexOf('(') is > 0 and var at ? role[..at].TrimEnd() : role;
    }
}
