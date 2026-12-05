using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Mira.Core;

namespace Mira.Mac.Views;

/// <summary>
/// Mira's shape on the Mac, Windows' Squircle: a rounded surface whose corners ease into the sides (Core's
/// <see cref="SquircleShape"/>) instead of an arc meeting them at a crease. Flat: one plain fill and, when given, an even
/// edge. Used where a rounded Border would be, with the same properties (shared with Border, so a style or a transition
/// written for a Border's Background works here too); a surface with a shadow stays a Border. ClipToBounds cuts the
/// content to the shape (a picture filling a card).
/// </summary>
public class Squircle : Decorator
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty = Border.BackgroundProperty.AddOwner<Squircle>();
    public static readonly StyledProperty<IBrush?> BorderBrushProperty = Border.BorderBrushProperty.AddOwner<Squircle>();
    public static readonly StyledProperty<Thickness> BorderThicknessProperty = Border.BorderThicknessProperty.AddOwner<Squircle>();
    public static readonly StyledProperty<CornerRadius> CornerRadiusProperty = Border.CornerRadiusProperty.AddOwner<Squircle>();
    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public IBrush? BorderBrush { get => GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public Thickness BorderThickness { get => GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public CornerRadius CornerRadius { get => GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }

    static Squircle()
    {
        AffectsRender<Squircle>(BackgroundProperty, BorderBrushProperty, BorderThicknessProperty, CornerRadiusProperty);
        AffectsMeasure<Squircle>(BorderThicknessProperty);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var inset = Inset();
        if (Child is not { } child) return new Size(inset.Left + inset.Right, inset.Top + inset.Bottom);
        child.Measure(availableSize.Deflate(inset));
        return child.DesiredSize.Inflate(inset);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Child?.Arrange(new Rect(finalSize).Deflate(Inset()));
        Shape(finalSize);
        return finalSize;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CornerRadiusProperty || change.Property == ClipToBoundsProperty) Shape(Bounds.Size);
    }

    private Geometry? _clip;
    /// <summary>The content cut to the shape when ClipToBounds asks for it (the rectangle of the bounds would show a picture's corners).</summary>
    private void Shape(Size size)
    {
        if (ClipToBounds && CornerRadius.TopLeft > 0 && size.Width > 0 && size.Height > 0)
        {
            if (Clip is null || ReferenceEquals(Clip, _clip)) Clip = _clip = Geometry(new Rect(size), CornerRadius.TopLeft);
        }
        else if (_clip is not null && ReferenceEquals(Clip, _clip)) { Clip = null; _clip = null; }
    }

    private Thickness Inset() => BorderThickness + Padding;

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size; if (size.Width <= 0 || size.Height <= 0) return;
        var radius = CornerRadius.TopLeft; var stroke = BorderThickness.Top;
        // The outlines are kept while the size, the radius and the edge stay: a page of cards redraws often.
        if (_drawn != (size, radius, stroke))
        {
            _drawn = (size, radius, stroke); _face = Geometry(new Rect(size), radius);
            var inside = size.Width > stroke && size.Height > stroke ? new Rect(size).Deflate(stroke / 2) : new Rect(size);
            _edge = stroke > 0 ? Geometry(inside, Math.Max(0, radius - stroke / 2)) : null;
        }
        if (Background is { } fill) context.DrawGeometry(fill, null, _face!);
        if (BorderBrush is { } line && _edge is not null && !(line is ISolidColorBrush { Color.A: 0 } || line.Opacity <= 0))
            context.DrawGeometry(null, new Pen(line, stroke), _edge);
    }

    private (Size, double, double)? _drawn;
    private Geometry? _face, _edge;

    /// <summary>The squircle in <paramref name="area"/>; a plain rectangle without a radius.</summary>
    public static Geometry Geometry(Rect area, double radius)
    {
        if (SquircleShape.Outline(area.X, area.Y, area.Width, area.Height, radius) is not { } corners) return new RectangleGeometry(area);
        static Point At(SquircleShape.Spot spot) => new(spot.X, spot.Y);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(At(corners[3].To), true);
            foreach (var corner in corners) { context.LineTo(At(corner.From)); context.CubicBezierTo(At(corner.Handle1), At(corner.Handle2), At(corner.To)); }
            context.EndFigure(true);
        }
        return geometry;
    }

    /// <summary>
    /// Every button's face takes the shape too: the Fluent theme draws it (its ContentPresenter, a plain rounded
    /// rectangle), so it is cut to the squircle, which lies inside that rectangle. A face with a visible edge keeps its
    /// rectangle: the cut would eat the edge in the corners. Called once, before the first window.
    /// </summary>
    public static void ShapeButtons()
    {
        static void Cut(Avalonia.Controls.Presenters.ContentPresenter face)
        {
            if (face.Name != "PART_ContentPresenter" || face.TemplatedParent is not Button) return;
            var size = face.Bounds.Size; var radius = face.CornerRadius.TopLeft;
            var edge = face.BorderThickness.Top > 0 && face.BorderBrush is { } line && !(line is ISolidColorBrush { Color.A: 0 } || line.Opacity <= 0);
            var cut = radius > 0 && !edge && size.Width > 0 && size.Height > 0;
            var mine = face.Clip is not null && face.Clip == face.GetValue(CutProperty);
            if (face.Clip is not null && !mine) return;
            var clip = cut ? Geometry(new Rect(size), radius) : null;
            face.Clip = clip; face.SetValue(CutProperty, clip);
        }
        BoundsProperty.Changed.AddClassHandler<Avalonia.Controls.Presenters.ContentPresenter>((face, _) => Cut(face));
        Avalonia.Controls.Presenters.ContentPresenter.CornerRadiusProperty.Changed.AddClassHandler<Avalonia.Controls.Presenters.ContentPresenter>((face, _) => Cut(face));
        Avalonia.Controls.Presenters.ContentPresenter.BorderThicknessProperty.Changed.AddClassHandler<Avalonia.Controls.Presenters.ContentPresenter>((face, _) => Cut(face));
    }
    private static readonly AttachedProperty<Geometry?> CutProperty = AvaloniaProperty.RegisterAttached<Squircle, Visual, Geometry?>("Cut");
}
