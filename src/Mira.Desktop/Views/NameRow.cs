using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>
/// A name and what tells it apart (« · S01E04 ») side by side on one line: too short for both, the name is cut first
/// (<see cref="NameFit"/>); where « Season 3, complete » or « Episode 1071 » does not hold then, « S03 », « E1071 ».
/// </summary>
public sealed class NameRow : Panel
{
    private readonly Run _said;
    private readonly string _whole, _shorter;
    private double _name, _part;
    /// <param name="name">The name, cut or sliding.</param>
    /// <param name="part">What tells it apart, with <paramref name="said"/> in it.</param>
    /// <param name="shorter">What <paramref name="said"/> says where it does not hold.</param>
    public NameRow(UIElement name, TextBlock part, Run said, string shorter) { (_said, _whole, _shorter) = (said, said.Text, shorter); Children.Add(name); Children.Add(part); }
    /// <summary>What tells it apart is cut, even at its shortest.</summary>
    public bool PartCut { get; private set; }

    protected override Size MeasureOverride(Size room)
    {
        if (_said.Text != _whole) _said.Text = _whole;
        foreach (UIElement child in Children) child.Measure(new Size(double.PositiveInfinity, room.Height));
        (_name, _part) = Widths(room.Width);
        if (_part < Children[1].DesiredSize.Width)
        {
            if (_shorter != _whole) { _said.Text = _shorter; Children[1].Measure(new Size(double.PositiveInfinity, room.Height)); }
            (_name, _part) = Widths(room.Width, shortest: true);
        }
        PartCut = _part < Children[1].DesiredSize.Width;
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
    private (double Name, double Part) Widths(double room, bool shortest = false) => NameFit.Widths(room, Children[0].DesiredSize.Width + 1, Children[1].DesiredSize.Width + 1, shortest);
}
