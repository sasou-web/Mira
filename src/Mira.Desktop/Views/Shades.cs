using System.Windows;
using System.Windows.Media;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>
/// The black shades of <see cref="PlayerShades"/> as brushes: behind the player's bars, and the top one over a page that
/// went down too, under the window's buttons (style TopShade).
/// </summary>
public static class Shades
{
    public static LinearGradientBrush Top { get; } = Brush(top: true);
    public static LinearGradientBrush Bottom { get; } = Brush(top: false);

    private static LinearGradientBrush Brush(bool top)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (offset, alpha) in PlayerShades.Stops(top)) brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(alpha * 255), 0, 0, 0), offset));
        brush.Freeze();
        return brush;
    }
}
