using System.Windows;
using System.Windows.Controls;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>A name and what tells it apart (« · S01E04 ») side by side on one line: too short for both, the name is cut first (<see cref="NameFit"/>).</summary>
public sealed class NameRow : Panel
{
    public NameRow(UIElement name, UIElement part) { Children.Add(name); Children.Add(part); }

    protected override Size MeasureOverride(Size room)
    {
        foreach (UIElement child in Children) child.Measure(new Size(double.PositiveInfinity, room.Height));
        var (name, part) = Widths(room.Width);
        Children[0].Measure(new Size(name, room.Height)); Children[1].Measure(new Size(part, room.Height));
        return new Size(name + part, Math.Max(Children[0].DesiredSize.Height, Children[1].DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        // Each at the width it was measured for: the line itself may be given more room than it asked for.
        var name = Children[0].DesiredSize.Width;
        Children[0].Arrange(new Rect(0, 0, name, size.Height)); Children[1].Arrange(new Rect(name, 0, Children[1].DesiredSize.Width, size.Height));
        return size;
    }

    private (double Name, double Part) Widths(double room) => NameFit.Widths(room, Children[0].DesiredSize.Width, Children[1].DesiredSize.Width);
}
