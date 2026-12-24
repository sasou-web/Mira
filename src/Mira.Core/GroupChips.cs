using System.Globalization;
using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>
/// « Regarder ensemble » in the player, top right (« Les prénoms », chosen on 2026-12-05): one chip per person of the
/// group, this account left out, with the controls; without them nothing while all is well. A wait stays in sight:
/// Jellyfin says only that the group waits, never who for (GroupStateUpdate is its state and its reason), so the other
/// is named only when there is one, its initial ringed; with more, or when this device loads, a chip says it. Catching
/// up is this device's own (the others' is not known), with the controls; a jump back is said 3 s, the group's end 6 s,
/// with or without them. An older Mira than the group's newest is said with the controls, by its version beside the name,
/// or by « Your Mira is older » when it is this one (<see cref="GroupVersions"/>). The same on Windows and the Mac.
/// </summary>
public static class GroupChips
{
    public enum Kind { Person, Loading, CatchingUp, Back, Ended, More, Behind }
    /// <summary>
    /// A chip: a person (Letter, its ring while the group waits for it, Note: « loading », or its version when it is an
    /// Older one) or a sentence with its glyph; More holds the names it hides.
    /// </summary>
    public sealed record Chip(Kind Kind, string Text, string? Letter = null, bool Ring = false, string? Note = null, string? Names = null, bool Older = false);
    /// <summary>How many people show before « +N ».</summary>
    public const int Shown = 3;
    /// <summary>How long « Back with the group » and « The group ended » stay.</summary>
    public static readonly TimeSpan BackFor = TimeSpan.FromSeconds(3), EndedFor = TimeSpan.FromSeconds(6);

    /// <summary>How wide a chip's words may be before « … »: a name is cut before a sentence, so that three long ones stay in the smallest window.</summary>
    public static double WidestText(Chip chip) => chip.Kind == Kind.Person && (!chip.Ring || chip.Note is not null) ? 120 : 280;

    /// <summary>
    /// Whether the player's pill, top center (« Sam joined the group », a pause), goes under the chips' row instead of
    /// beside them: a <paramref name="pill"/> that wide in the middle of the player (<paramref name="width"/>) would touch
    /// the <paramref name="chips"/>, 24 from its right edge. Zero: not shown.
    /// </summary>
    public static bool PillBelow(double width, double pill, double chips) => pill > 0 && chips > 0 && (width + pill) / 2 + 8 > width - 24 - chips;
    /// <summary>How far down it then goes: a chip's height and 8.</summary>
    public const double PillDrop = 44;

    /// <summary>
    /// The chips for <paramref name="group"/> (null: out of a group), as this account (<paramref name="me"/>) sees it:
    /// <paramref name="loading"/> while this device loads for the group, <paramref name="controls"/> while the player's
    /// controls show, <paramref name="catchingUp"/> while it plays faster or slower to keep up, <paramref name="back"/>
    /// for 3 s after a jump to the group, <paramref name="ended"/> for 6 s after the group let it go,
    /// <paramref name="versions"/> which Mira each one runs (<see cref="GroupVersions.Lines"/>; null: not known).
    /// </summary>
    public static List<Chip> For(Together.Group? group, string? me, bool loading, bool controls, bool catchingUp = false, bool back = false, bool ended = false, IReadOnlyList<GroupVersions.Line>? versions = null)
    {
        if (group is null) return ended ? [new(Kind.Ended, L("Le groupe est terminé", "The group ended"))] : [];
        var others = group.Participants.Where(x => !string.Equals(x, me, StringComparison.OrdinalIgnoreCase)).ToList();
        var waiting = group.State == "Waiting";
        // The one the group waits for, when Mira can tell: this device is ready and only one other is there.
        var waitedFor = waiting && !loading && others.Count == 1 ? others[0] : null;
        var chips = new List<Chip>();
        if (waiting && waitedFor is null)
            chips.Add(new(Kind.Loading, loading || others.Count == 0 ? L("Chargement pour le groupe…", "Loading for the group…") : L("On attend quelqu’un du groupe…", "Waiting for someone in the group…")));
        if (back) chips.Add(new(Kind.Back, L("De retour avec le groupe", "Back with the group")));
        if (!controls)
        {
            if (waitedFor is not null) chips.Add(Person(waitedFor, L($"On attend {waitedFor}", $"Waiting for {waitedFor}"), true));
            return chips;
        }
        if (versions is not null && GroupVersions.Behind(versions)) chips.Insert(0, new(Kind.Behind, L("Ta version est plus ancienne", "Your Mira is older")));
        if (catchingUp && !back) chips.Add(new(Kind.CatchingUp, L("Rattrapage", "Catching up")));
        var shown = Math.Min(Shown, others.Count);
        // Only a version to update, and not when it is this Mira's too: « Your Mira is older » says that one.
        var mine = versions?.FirstOrDefault(x => x.Me)?.Says;
        chips.AddRange(others.Take(shown).Select(x => x == waitedFor ? Person(x, x, true) with { Note = L("charge", "loading") }
            : versions?.FirstOrDefault(v => v.Name == x) is { Older: true } old && old.Says != mine ? Person(x, x, false) with { Note = "Mira " + old.Says, Older = true } : Person(x, x, false)));
        if (others.Count > shown) chips.Add(new(Kind.More, "+" + (others.Count - shown).ToString(Culture), Names: Together.NamesText(others.Skip(shown).ToList())));
        return chips;
    }

    /// <summary>
    /// The chip Home's banner shows, top right, for a group open on Jellyfin (« La pastille », chosen on 2026-12-21): the
    /// player's own chip with the way in. <paramref name="Faces"/>: the initials, <see cref="Shown"/> at most;
    /// <paramref name="Name"/>: what the button says to a screen reader.
    /// </summary>
    public sealed record HomeChip(IReadOnlyList<string> Faces, string Text, string Join, string Name);
    /// <summary>
    /// <paramref name="group"/> as Home offers it to this account (<paramref name="me"/>): « Regarder avec Sam et Noa »,
    /// this account left out; alone in it, on another device: « Ton groupe », never as someone else's.
    /// </summary>
    public static HomeChip Home(Together.Group group, string? me)
    {
        if (Together.IsOwn(group, me)) return new([Initial(me ?? "")], L("Ton groupe", "Your group"), L("Revenir", "Rejoin"), L("Revenir dans ton groupe", "Rejoin your group"));
        var others = group.Participants.Where(x => !string.Equals(x, me, StringComparison.OrdinalIgnoreCase)).ToList();
        // Jellyfin names no one: the one its name says (Mira's groups), else its name alone.
        if (others.Count == 0 && Together.GroupHost(group.GroupName) is { } host) others = [host];
        var names = Together.NamesText(others);
        return new(others.Count == 0 ? [Initial(group.GroupName)] : [.. others.Take(Shown).Select(Initial)],
            others.Count == 0 ? group.GroupName : L($"Regarder avec {names}", $"Watch with {names}"),
            L("Rejoindre", "Join"), L($"Rejoindre « {group.GroupName} »", $"Join “{group.GroupName}”"));
    }

    private static Chip Person(string name, string text, bool ring) => new(Kind.Person, text, Initial(name), ring);

    /// <summary>A name's first letter (an accent or an emoji kept whole), in capitals.</summary>
    public static string Initial(string name) =>
        name.Trim() is { Length: > 0 } trimmed ? StringInfo.GetNextTextElement(trimmed).ToUpper(Culture) : "?";
}
