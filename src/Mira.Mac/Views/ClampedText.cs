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
    private const string Between = " · ";
    /// <summary>
    /// A line made of parts, the most telling first (« 1080p · WEB-DL · x265 », « 62% · 114 MB/s · 5 min left · 128 peers »):
    /// too narrow for all of them, it says fewer, each whole, instead of one cut in the middle, as on Windows (WholeParts),
    /// on one line too. <see cref="TextBlock.Text"/> stays whole, for VoiceOver.
    /// </summary>
    public bool WholeParts { get; init; }
    protected override Type StyleKeyOverride => typeof(TextBlock);
    protected override TextLayout CreateTextLayout(string? text)
    {
        var layout = base.CreateTextLayout(text);
        // The first part alone, wider than the room, is cut as any text.
        while (WholeParts && text is not null && (layout.TextLines.Any(x => x.HasCollapsed) || Shown(layout) < text.TrimEnd().Length) && text.LastIndexOf(Between, StringComparison.Ordinal) is > 0 and var last)
        {
            text = text[..last]; layout.Dispose(); layout = base.CreateTextLayout(text);
        }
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
