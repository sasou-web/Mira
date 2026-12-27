using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace Mira.Mac.Views;

/// <summary>
/// The tools of a library page, as Windows' <c>CatalogBar</c>: « Filtrer » and « Trier par » on the left, the chips of the
/// filters chosen beside them, the page's buttons against the right edge. Short of room for the chips, the buttons lose their
/// words first, the last of them first (their icon and tooltip stay); then the chips go on more lines. In a small window a
/// chip went under the buttons, the ✕ that removes it with it (tour of the pages, 2026-12-27). Tab goes as the eye does: the
/// children in their order.
/// </summary>
public sealed class CatalogBar : Panel
{
    private const double Gap = 12;
    private readonly IReadOnlyList<Control> _start; private readonly WrapPanel _chips; private readonly IReadOnlyList<Button> _buttons;
    private double _line;
    public CatalogBar(IReadOnlyList<Control> start, WrapPanel chips, IReadOnlyList<Button> buttons)
    {
        (_start, _chips, _buttons) = (start, chips, buttons);
        Children.AddRange(start); Children.Add(chips); Children.AddRange(buttons);
    }

    private static TextBlock? Words(Button button) => button.Content is Panel panel ? panel.Children.OfType<TextBlock>().FirstOrDefault() : null;
    private static double Across(IReadOnlyList<Button> shown) => shown.Sum(x => x.DesiredSize.Width) + Gap * Math.Max(0, shown.Count - 1);
    /// <summary>
    /// A button with its words or its icon alone, its new width known at once: hidden, the words tell their own row and no
    /// one above it, and the button measured again would answer the width it had.
    /// </summary>
    private static void Say(Button button, bool said)
    {
        if (Words(button) is { } words && words.IsVisible != said)
        {
            words.IsVisible = said;
            for (var above = words.GetVisualParent() as Layoutable; above is not null; above = above == button ? null : above.GetVisualParent() as Layoutable) above.InvalidateMeasure();
        }
        button.Measure(Size.Infinity);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var free = Size.Infinity; double left = 0; _line = 0;
        foreach (var control in _start) { control.Measure(free); left += control.DesiredSize.Width; _line = Math.Max(_line, control.DesiredSize.Height); }
        var shown = _buttons.Where(x => x.IsVisible).ToList();
        foreach (var button in shown) { Say(button, true); _line = Math.Max(_line, button.DesiredSize.Height); }
        var room = Math.Max(0, availableSize.Width - left);
        _chips.Measure(free);
        foreach (var button in Enumerable.Reverse(shown))
        {
            if (_chips.DesiredSize.Width + Across(shown) <= room) break;
            Say(button, false);
        }
        var beside = Across(shown);
        if (_chips.DesiredSize.Width > room - beside) _chips.Measure(new Size(Math.Max(0, room - beside), double.PositiveInfinity));
        return new Size(double.IsInfinity(availableSize.Width) ? left + _chips.DesiredSize.Width + beside : availableSize.Width, Math.Max(_line, _chips.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        foreach (var control in _start) { control.Arrange(new Rect(x, 0, control.DesiredSize.Width, _line)); x += control.DesiredSize.Width; }
        // One line of chips in the middle of the buttons' height, more of them down from the same place.
        var chip = _chips.Children.Count > 0 ? _chips.Children[0].DesiredSize.Height : 0;
        _chips.Arrange(new Rect(x, Math.Max(0, Math.Min((_line - chip) / 2, finalSize.Height - _chips.DesiredSize.Height)), _chips.DesiredSize.Width, _chips.DesiredSize.Height));
        x += _chips.DesiredSize.Width;
        var shown = _buttons.Where(y => y.IsVisible).ToList();
        x = Math.Max(x, finalSize.Width - Across(shown));
        foreach (var button in shown) { button.Arrange(new Rect(x, 0, button.DesiredSize.Width, _line)); x += button.DesiredSize.Width + Gap; }
        return finalSize;
    }
}
