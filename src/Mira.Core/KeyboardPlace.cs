namespace Mira.Core;

/// <summary>
/// Where the keyboard goes once a page is drawn again under it: the same control, or, that one gone (« Undo » once undone,
/// a title added), the one now at its place. Never back to the top of the page.
/// </summary>
/// <param name="Id">The control's own id, null without one.</param>
/// <param name="Index">Its place among the page's controls.</param>
public readonly record struct KeyboardPlace(string? Id, int Index)
{
    /// <summary>The control of <paramref name="there"/> (their ids, in the page's order) to give the keyboard to; -1 without any.</summary>
    public int In(IReadOnlyList<string?> there)
    {
        if (there.Count == 0) return -1;
        var same = -1;
        // The same id twice (« Get » of two titles): the nearest to where it was.
        if (!string.IsNullOrEmpty(Id))
            for (var i = 0; i < there.Count; i++)
                if (there[i] == Id && (same < 0 || Math.Abs(i - Index) < Math.Abs(same - Index))) same = i;
        return same >= 0 ? same : Math.Clamp(Index, 0, there.Count - 1);
    }
}
