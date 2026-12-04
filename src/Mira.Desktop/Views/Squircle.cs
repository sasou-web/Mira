using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>
/// Mira's shape: a rounded rectangle whose corners ease into the sides (a squircle, as Apple draws them) instead of
/// a circle's arc meeting them at a crease. Flat: one plain fill and, when given, an even edge, as Mira web draws its
/// buttons (no light from above, no gradient: ogsas, 2026-11-04). Used where a Border would be: buttons, tiles, cards, fields.
/// </summary>
public sealed class Squircle : Decorator
{
    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(nameof(Background), typeof(Brush), typeof(Squircle), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.SubPropertiesDoNotAffectRender));
    public static readonly DependencyProperty BorderBrushProperty = DependencyProperty.Register(nameof(BorderBrush), typeof(Brush), typeof(Squircle), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.SubPropertiesDoNotAffectRender));
    public static readonly DependencyProperty BorderThicknessProperty = DependencyProperty.Register(nameof(BorderThickness), typeof(Thickness), typeof(Squircle), new FrameworkPropertyMetadata(new Thickness(), FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(Squircle), new FrameworkPropertyMetadata(new CornerRadius(), FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty PaddingProperty = DependencyProperty.Register(nameof(Padding), typeof(Thickness), typeof(Squircle), new FrameworkPropertyMetadata(new Thickness(), FrameworkPropertyMetadataOptions.AffectsMeasure));
    /// <summary>The content cut to the shape (a picture filling a card); off by default, so focus rings and shadows inside stay whole.</summary>
    public static readonly DependencyProperty ClipContentProperty = DependencyProperty.Register(nameof(ClipContent), typeof(bool), typeof(Squircle), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsArrange));
    public Brush? Background { get => (Brush?)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Brush? BorderBrush { get => (Brush?)GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public Thickness BorderThickness { get => (Thickness)GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public CornerRadius CornerRadius { get => (CornerRadius)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public Thickness Padding { get => (Thickness)GetValue(PaddingProperty); set => SetValue(PaddingProperty, value); }
    public bool ClipContent { get => (bool)GetValue(ClipContentProperty); set => SetValue(ClipContentProperty, value); }

    private Geometry? _shape; private Size _shapeSize; private double _shapeRadius = -1;
    private Geometry Shape(Size size, double radius)
    {
        if (_shape is null || size != _shapeSize || radius != _shapeRadius) { _shape = Geometry(new Rect(size), radius); _shapeSize = size; _shapeRadius = radius; }
        return _shape;
    }
    protected override Size MeasureOverride(Size constraint)
    {
        var inset = Inset(); var room = new Size(Math.Max(0, constraint.Width - inset.Width), Math.Max(0, constraint.Height - inset.Height));
        if (Child is null) return inset;
        Child.Measure(room); return new Size(Child.DesiredSize.Width + inset.Width, Child.DesiredSize.Height + inset.Height);
    }
    protected override Size ArrangeOverride(Size size)
    {
        var b = BorderThickness; var p = Padding;
        Child?.Arrange(new Rect(b.Left + p.Left, b.Top + p.Top, Math.Max(0, size.Width - b.Left - b.Right - p.Left - p.Right), Math.Max(0, size.Height - b.Top - b.Bottom - p.Top - p.Bottom)));
        Clip = ClipContent ? Shape(size, CornerRadius.TopLeft) : null;
        ClipChild(size, b);
        return size;
    }
    /// <summary>
    /// The content cut to the inside of the edge too: cut only to the outer shape, a filled child (the side column of
    /// the Settings window) covered the edge in the corners, where the curve passes inside its rectangle.
    /// </summary>
    private void ClipChild(Size size, Thickness b)
    {
        if (Child is not { } child) return;
        if (!ClipContent || b.Top <= 0) { if (child.Clip is not null && ReferenceEquals(child.Clip, _childClip)) child.ClearValue(ClipProperty); _childClip = null; return; }
        if (child.Clip is not null && !ReferenceEquals(child.Clip, _childClip)) return;
        var at = VisualTreeHelper.GetOffset(child);
        var inside = new Rect(b.Left - at.X, b.Top - at.Y, Math.Max(0, size.Width - b.Left - b.Right), Math.Max(0, size.Height - b.Top - b.Bottom));
        _childClip = Geometry(inside, Math.Max(0, CornerRadius.TopLeft - b.Top));
        child.Clip = _childClip;
    }
    private Geometry? _childClip;
    private Size Inset() { var b = BorderThickness; var p = Padding; return new Size(b.Left + b.Right + p.Left + p.Right, b.Top + b.Bottom + p.Top + p.Bottom); }
    protected override void OnRender(DrawingContext dc)
    {
        var size = RenderSize; if (size.Width <= 0 || size.Height <= 0) return;
        var radius = CornerRadius.TopLeft; var shape = Shape(size, radius);
        if (Background is { } fill) dc.DrawGeometry(fill, null, shape);
        var stroke = BorderThickness.Top;
        if (BorderBrush is { } line && stroke > 0 && !Transparent(line))
            dc.DrawGeometry(null, new Pen(line, stroke), Geometry(new Rect(size).Inset(stroke / 2), Math.Max(0, radius - stroke / 2)));
    }
    private static bool Transparent(Brush brush) => brush.Opacity <= 0 || brush is SolidColorBrush { Color.A: 0 };

    /// <summary>The squircle in <paramref name="area"/>, traced by Core's <see cref="SquircleShape"/> (the Mac draws the same).</summary>
    public static Geometry Geometry(Rect area, double radius)
    {
        if (SquircleShape.Outline(area.Left, area.Top, area.Width, area.Height, radius) is not { } corners) { var plain = new RectangleGeometry(area); plain.Freeze(); return plain; }
        static Point At(SquircleShape.Spot spot) => new(spot.X, spot.Y);
        var figure = new PathFigure { StartPoint = At(corners[3].To), IsClosed = true, IsFilled = true };
        foreach (var corner in corners)
        {
            figure.Segments.Add(new LineSegment(At(corner.From), true));
            figure.Segments.Add(new BezierSegment(At(corner.Handle1), At(corner.Handle2), At(corner.To), true));
        }
        var geometry = new PathGeometry { Figures = { figure } }; geometry.Freeze(); return geometry;
    }
}

internal static class RectExtensions
{
    public static Rect Inset(this Rect rect, double by) => rect.Width > 2 * by && rect.Height > 2 * by ? new Rect(rect.X + by, rect.Y + by, rect.Width - 2 * by, rect.Height - 2 * by) : rect;
}
