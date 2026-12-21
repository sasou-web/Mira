using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Mira.Mac.Views;

/// <summary>
/// « Surprise me »'s drawn poster, as on Windows, on its way between the wall and « Earlier draws », and its white ring: one element over
/// the whole layer that draws them where they are, so that the ring keeps its thickness and nothing is laid out.
/// </summary>
public sealed class SurpriseFlight : Control
{
    private Rect _place; private IImage? _picture; private bool _filled; private double _radius, _air, _ring;
    public SurpriseFlight() => IsHitTestVisible = false;

    /// <param name="filled">The poster itself, plain without its picture; false: the ring alone, around a poster of the wall.</param>
    /// <param name="air">From the poster's edge to the ring's outer edge.</param>
    public void Show(Rect place, IImage? picture, bool filled, double radius, double air, double ring)
    {
        _place = place; _picture = picture; _filled = filled; _radius = radius; _air = air; _ring = ring;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        if (_place.Width <= 0 || _place.Height <= 0) return;
        if (_filled)
        {
            var shape = Squircle.Geometry(_place, _radius);
            dc.DrawGeometry(Ui.Raised, null, shape);
            if (_picture is { Size: { Width: > 0, Height: > 0 } full } picture)
            {
                // Covers the poster's place, as UniformToFill on the wall.
                var scale = Math.Max(_place.Width / full.Width, _place.Height / full.Height);
                var size = new Size(full.Width * scale, full.Height * scale);
                using (dc.PushGeometryClip(shape)) dc.DrawImage(picture, new Rect(_place.X + (_place.Width - size.Width) / 2, _place.Y + (_place.Height - size.Height) / 2, size.Width, size.Height));
            }
        }
        if (_ring <= 0) return;
        const double line = 2;
        var around = _place.Inflate(_air - line / 2);
        using (dc.PushOpacity(_ring)) dc.DrawGeometry(null, new Pen(Ui.Ink, line), Squircle.Geometry(around, _radius + _air - line / 2));
    }
}
