using System.Windows;
using System.Windows.Controls;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>A name and what tells it apart (« · S01E04 ») side by side on one line: too short for both, the name is cut first (<see cref="NameFit"/>).</summary>
public sealed class NameRow : Panel
{
    private double _name, _part;
    public NameRow(UIElement name, UIElement part) { Children.Add(name); Children.Add(part); }

    protected override Size MeasureOverride(Size room)
    {
        foreach (UIElement child in Children) child.Measure(new Size(double.PositiveInfinity, room.Height));
        (_name, _part) = Widths(room.Width);
        Children[0].Measure(new Size(_name, room.Height)); Children[1].Measure(new Size(_part, room.Height));
        return new Size(_name + _part, Math.Max(Children[0].DesiredSize.Height, Children[1].DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        // Each at the width it was measured for: the line itself may be given more room than it asked for.
        Children[0].Arrange(new Rect(0, 0, _name, size.Height)); Children[1].Arrange(new Rect(_name, 0, _part, size.Height));
        return size;
    }

    // A pixel to spare each: at 125 or 150 % the width a text says it takes is rounded, sometimes under what it needs, and
    // given exactly that « S04E07 » read « S04E… » with all the room beside it (Dell, 2026-12-27).
    private (double Name, double Part) Widths(double room) => NameFit.Widths(room, Children[0].DesiredSize.Width + 1, Children[1].DesiredSize.Width + 1);
}
