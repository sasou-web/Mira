namespace Mira.Core;

/// <summary>
/// Where the keyboard goes once a page is drawn again under it: the same control, or, that one gone (« Undo » once undone,
/// a title added), another about the same thing (« Connect » after « Disconnect »: ids « out-mal » and « connect-mal »), else
/// the one now at its place. Never back to the top of the page.
/// </summary>
/// <param name="Id">The control's own id, null without one.</param>
/// <param name="Index">Its place among the page's controls.</param>
public readonly record struct KeyboardPlace(string? Id, int Index)
{
    /// <summary>The control of <paramref name="there"/> (their ids, in the page's order) to give the keyboard to; -1 without any.</summary>
    public int In(IReadOnlyList<string?> there)
    {
        if (there.Count == 0) return -1;
        var same = string.IsNullOrEmpty(Id) ? -1 : Nearest(there, Id, whole: true);
        if (same < 0 && Id?.LastIndexOf('-') is > 0 and var dash) same = Nearest(there, Id[dash..], whole: false);
        return same >= 0 ? same : Math.Clamp(Index, 0, there.Count - 1);
    }
    /// <summary>The same id twice (« Get » of two titles): the nearest to where it was.</summary>
    private int Nearest(IReadOnlyList<string?> there, string id, bool whole)
    {
        var found = -1;
        for (var i = 0; i < there.Count; i++)
            if ((whole ? there[i] == id : there[i]?.EndsWith(id, StringComparison.Ordinal) == true) && (found < 0 || Math.Abs(i - Index) < Math.Abs(found - Index))) found = i;
        return found;
    }
}
