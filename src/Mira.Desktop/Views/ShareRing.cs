using System.Windows;
using System.Windows.Media;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>
/// How much of a season is there while it downloads (« Dans les pastilles », ogsas, 2026-12-24), on its pill and on its line:
/// a faint circle, the part received drawn over it from the top, clockwise, all in the ink given; whole with a tick once it
/// is being placed. As <see cref="SeasonRing"/>, which counts the episodes watched; redrawn at once, never animated.
/// </summary>
public sealed class ShareRing : FrameworkElement
{
    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(ShareRing), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    private static readonly Geometry Circle = Shape(IconPaths.Ring), Tick = Shape(IconPaths.States["watched"].Marks);
    private static Geometry Shape(string path) { var value = Geometry.Parse(path); value.Freeze(); return value; }
    private readonly double _stroke;
    private double _share;
    private bool _done;

    public ShareRing(double size, double stroke = 2) { Width = Height = size; _stroke = stroke; }
    /// <summary>From 0 to 1; <paramref name="done"/>: all of it is there.</summary>
    public void Show(double share, bool done)
    {
        share = Math.Clamp(share, 0, 1);
        if (share == _share && done == _done) return;
        (_share, _done) = (share, done); InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(Width, Height);
    protected override void OnRender(DrawingContext dc)
    {
        var scale = Math.Min(ActualWidth, ActualHeight) / 24;
        dc.PushTransform(new ScaleTransform(scale, scale));
        var ink = new Pen(Foreground, _stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        if (_done) { dc.DrawGeometry(null, ink, Circle); dc.DrawGeometry(null, ink, Tick); }
        else
        {
            dc.PushOpacity(.3); dc.DrawGeometry(null, ink, Circle); dc.Pop();
            if (_share >= .995) dc.DrawGeometry(null, ink, Circle);
            else if (_share > 0)
            {
                var angle = _share * 2 * Math.PI;
                var figure = new PathFigure { StartPoint = new Point(12, 3), IsClosed = false };
                figure.Segments.Add(new ArcSegment(new Point(12 + 9 * Math.Sin(angle), 12 - 9 * Math.Cos(angle)), new Size(9, 9), 0, _share > .5, SweepDirection.Clockwise, true));
                dc.DrawGeometry(null, ink, new PathGeometry([figure]));
            }
        }
        dc.Pop();
    }
}
