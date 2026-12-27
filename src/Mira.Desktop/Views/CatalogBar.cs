using System.Windows;
using System.Windows.Controls;

namespace Mira.Desktop.Views;

/// <summary>
/// The tools of a library page: « Filtrer » and « Trier par » on the left, the chips of the filters chosen beside them,
/// the page's buttons (an <see cref="ActionRow"/>) against the right edge. Short of room for the chips, the buttons lose
/// their words first (their icon and tooltip stay, the first <see cref="ActionRow.ShrinkProperty"/> first); then the chips
/// go on more lines. In a small window, a chip used to be cut under the buttons, the ✕ that removes it with it
/// (tour of the pages, 2026-12-27).
/// </summary>
public sealed class CatalogBar : Panel
{
    private WrapPanel? Chips => InternalChildren.OfType<WrapPanel>().FirstOrDefault();
    private ActionRow? Buttons => InternalChildren.OfType<ActionRow>().FirstOrDefault();

    protected override Size MeasureOverride(Size availableSize)
    {
        var free = new Size(double.PositiveInfinity, double.PositiveInfinity);
        var room = availableSize.Width; double left = 0, height = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child is WrapPanel or ActionRow) continue;
            child.Measure(free); left += child.DesiredSize.Width; height = Math.Max(height, child.DesiredSize.Height);
        }
        room = Math.Max(0, room - left);
        double chips = 0, buttons = 0;
        if (Chips is { } wrap) { wrap.Measure(free); chips = wrap.DesiredSize.Width; }
        if (Buttons is { } row)
        {
            row.Measure(new Size(Math.Max(0, room - chips), double.PositiveInfinity));
            // What its buttons take, their words gone, even where there was less room than that.
            buttons = row.Children.OfType<UIElement>().Sum(x => x.DesiredSize.Width); height = Math.Max(height, row.DesiredSize.Height);
        }
        if (Chips is { } lines)
        {
            if (chips > room - buttons) lines.Measure(new Size(Math.Max(0, room - buttons), double.PositiveInfinity));
            height = Math.Max(height, lines.DesiredSize.Height); chips = lines.DesiredSize.Width;
        }
        return new Size(double.IsInfinity(availableSize.Width) ? left + chips + buttons : availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child is ActionRow) continue;
            child.Arrange(new Rect(x, 0, child.DesiredSize.Width, finalSize.Height)); x += child.DesiredSize.Width;
        }
        if (Buttons is { } row)
        {
            var width = row.Children.OfType<UIElement>().Sum(b => b.DesiredSize.Width);
            row.Arrange(new Rect(Math.Max(x, finalSize.Width - width), 0, width, finalSize.Height));
        }
        return finalSize;
    }
}
