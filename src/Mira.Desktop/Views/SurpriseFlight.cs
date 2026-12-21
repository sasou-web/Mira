using System.Windows;
using System.Windows.Media;

namespace Mira.Desktop.Views;

/// <summary>
/// « Surprise me »'s drawn poster on its way between the wall and « Earlier draws », and its white ring: one element over
/// the whole layer that draws them where they are, so that the ring keeps its thickness and nothing is laid out.
/// </summary>
public sealed class SurpriseFlight : FrameworkElement
{
    private Rect _place; private ImageSource? _picture; private bool _filled; private double _radius, _air, _ring;
    public SurpriseFlight() => IsHitTestVisible = false;

    /// <param name="filled">The poster itself, plain without its picture; false: the ring alone, around a poster of the wall.</param>
    /// <param name="air">From the poster's edge to the ring's outer edge.</param>
    public void Show(Rect place, ImageSource? picture, bool filled, double radius, double air, double ring)
    {
        _place = place; _picture = picture; _filled = filled; _radius = radius; _air = air; _ring = ring;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_place.Width <= 0 || _place.Height <= 0) return;
        if (_filled)
        {
            var shape = Squircle.Geometry(_place, _radius);
            dc.DrawGeometry(Palette.Get("Raised"), null, shape);
            if (_picture is { Width: > 0, Height: > 0 } picture)
            {
                // Covers the poster's place, as UniformToFill on the wall.
                var scale = Math.Max(_place.Width / picture.Width, _place.Height / picture.Height);
                var size = new Size(picture.Width * scale, picture.Height * scale);
                dc.PushClip(shape);
                dc.DrawImage(picture, new Rect(_place.X + (_place.Width - size.Width) / 2, _place.Y + (_place.Height - size.Height) / 2, size.Width, size.Height));
                dc.Pop();
            }
        }
        if (_ring <= 0) return;
        const double line = 2;
        var around = _place; around.Inflate(_air - line / 2, _air - line / 2);
        dc.PushOpacity(_ring);
        dc.DrawGeometry(null, new Pen(Palette.Get("Text"), line), Squircle.Geometry(around, _radius + _air - line / 2));
        dc.Pop();
    }
}
