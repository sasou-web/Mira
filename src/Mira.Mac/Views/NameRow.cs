using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Mira.Core;

namespace Mira.Mac.Views;

/// <summary>
/// A name and what tells it apart (« · S01E04 ») side by side on one line, as on Windows (NameRow.cs): too short for both,
/// the name is cut first (<see cref="NameFit"/>), and slides alone under the pointer.
/// </summary>
public sealed class NameRow : Panel
{
    private readonly TextBlock _dot;
    /// <param name="name">The name, cut or sliding.</param>
    /// <param name="part">What tells it apart: « Season 3, complete ».</param>
    /// <param name="shorter">The same where even that does not hold: « S03 ».</param>
    /// <param name="text">A text as the name's: its size, its weight.</param>
    public NameRow(Control name, string part, string shorter, Func<TextBlock> text)
    {
        Background = Brushes.Transparent;
        _dot = text(); _dot.Text = " · "; _dot.Foreground = Ui.Faint;
        var like = text();
        Part = new PartText { Text = part, Shorter = shorter, FontSize = like.FontSize, FontWeight = like.FontWeight, VerticalAlignment = like.VerticalAlignment, TextTrimming = TextTrimming.CharacterEllipsis };
        Children.AddRange([name, _dot, Part]);
    }
    /// <summary>What tells it apart.</summary>
    public TextBlock Part { get; }

    protected override Size MeasureOverride(Size room)
    {
        // Whole first; then, only where they do not hold (measured anew for the very width it has, a rounding could cut a text
        // that holds), the part in what the name leaves it, and the name in what the part took.
        var name = Children[0]; var whole = new Size(double.PositiveInfinity, room.Height);
        foreach (var child in Children) child.Measure(whole);
        var (natural, dot) = (name.DesiredSize.Width, _dot.DesiredSize.Width);
        if (natural + dot + Part.DesiredSize.Width > room.Width)
        {
            var (asked, part) = (Part.DesiredSize.Width, NameFit.Widths(room.Width, natural, dot + Part.DesiredSize.Width).Part - dot);
            if (part < asked - 0.01) Part.Measure(new Size(Math.Max(0, part), room.Height));
            name.Measure(new Size(Math.Clamp(room.Width - dot - Part.DesiredSize.Width, 0, natural), room.Height));
        }
        return new Size(Children.Sum(x => x.DesiredSize.Width), Children.Max(x => x.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        // Each at the width it was measured for: the line itself may be given more room than it asked for.
        var at = 0d;
        foreach (var child in Children) { child.Arrange(new Rect(at, 0, child.DesiredSize.Width, size.Height)); at += child.DesiredSize.Width; }
        return size;
    }

    /// <summary>A text that says <see cref="Shorter"/> rather than be cut; its <see cref="TextBlock.Text"/> stays whole, for VoiceOver.</summary>
    private sealed class PartText : TextBlock
    {
        public required string Shorter { get; init; }
        protected override Type StyleKeyOverride => typeof(TextBlock);
        protected override TextLayout CreateTextLayout(string? text)
        {
            var layout = base.CreateTextLayout(text);
            if (Shorter == text || !layout.TextLines.Any(x => x.HasCollapsed)) return layout;
            layout.Dispose();
            return base.CreateTextLayout(Shorter);
        }
    }
}
