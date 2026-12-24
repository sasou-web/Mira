using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Mira.Core;

namespace Mira.Mac.Views;

/// <summary>
/// How much of a season is there while it downloads (« Dans les pastilles », ogsas, 2026-12-24), on its pill and on its
/// line, as Windows' ShareRing: a faint circle, the part received drawn over it from the top, clockwise, in the ink of what
/// it is in; whole with a tick once it is being placed. Redrawn at once, never animated.
/// </summary>
public sealed class ShareRing : Control
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<ShareRing>();
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    static ShareRing() => AffectsRender<ShareRing>(ForegroundProperty);
    private static readonly Geometry Circle = Geometry.Parse(IconPaths.Ring), Tick = Geometry.Parse(IconPaths.States["watched"].Marks);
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

    public override void Render(DrawingContext context)
    {
        var scale = Math.Min(Bounds.Width, Bounds.Height) / 24;
        var ink = new Pen(Foreground ?? Ui.Ink, _stroke, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
        {
            if (_done) { context.DrawGeometry(null, ink, Circle); context.DrawGeometry(null, ink, Tick); return; }
            using (context.PushOpacity(.3)) context.DrawGeometry(null, ink, Circle);
            if (_share >= .995) { context.DrawGeometry(null, ink, Circle); return; }
            if (_share <= 0) return;
            var angle = _share * 2 * Math.PI;
            var part = new StreamGeometry();
            using (var draw = part.Open())
            {
                draw.BeginFigure(new Point(12, 3), false);
                draw.ArcTo(new Point(12 + 9 * Math.Sin(angle), 12 - 9 * Math.Cos(angle)), new Size(9, 9), 0, _share > .5, SweepDirection.Clockwise);
                draw.EndFigure(false);
            }
            context.DrawGeometry(null, ink, part);
        }
    }
}
