using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Mira.Mac.Views;

/// <summary>
/// A text of two lines or more that ends with « … » where the rest of it is left out. Avalonia only trims a line that is
/// itself too wide: a text wrapped between two words, then cut by <see cref="TextBlock.MaxLines"/>, stopped there as if it
/// were whole (« The Lord of the Rings: The »). For any text that can be longer than its lines; one line needs a plain one.
/// </summary>
public sealed class ClampedText : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);
    protected override TextLayout CreateTextLayout(string? text)
    {
        var layout = base.CreateTextLayout(text);
        if (MaxLines < 2 || TextTrimming == TextTrimming.None || string.IsNullOrEmpty(text) || Inlines is { Count: > 0 }) return layout;
        if (Shown(layout) >= text.TrimEnd().Length || layout.TextLines[^1].HasCollapsed) return layout;
        var words = TextTrimming == TextTrimming.WordEllipsis; var kept = text[..Shown(layout)];
        // What the lines held, then « … », a letter or a word shorter until it stays on the last of them.
        for (var tries = 0; tries < 24; tries++)
        {
            kept = kept.TrimEnd(' ', '\u00A0', '\n', '\r', ',', ';', ':', '.', '-', '–', '—');
            if (kept.Length == 0) break;
            var ending = kept + "…"; var shorter = base.CreateTextLayout(ending);
            if (Shown(shorter) >= ending.Length && !shorter.TextLines[^1].HasCollapsed) { layout.Dispose(); return shorter; }
            shorter.Dispose();
            var end = words ? kept.LastIndexOf(' ') : kept.Length - (char.IsLowSurrogate(kept[^1]) ? 2 : 1);
            if (end <= 0) break;
            kept = kept[..end];
        }
        return layout;
    }
    /// <summary>How much of the text its lines hold.</summary>
    private static int Shown(TextLayout layout) => layout.TextLines.Count == 0 ? int.MaxValue : layout.TextLines[^1].FirstTextSourceIndex + layout.TextLines[^1].Length;
}
