using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Mira.Desktop.Views;

/// <summary>
/// A rank of « Top 10 you don’t have » (« La une », ogsas, 2026-12-10): a tall figure drawn as its outline only, sitting on
/// its baseline at the bottom right of its box, behind the poster that follows it. The outline is the outer edge alone:
/// a thick stroke painted first, the figure filled with the page's black over it (ogsas: never Nunito's own contours,
/// which cross inside « 4 » and « 6 » and showed through).
/// </summary>
public sealed class OutlinedNumber : FrameworkElement
{
    private readonly string _text;
    private readonly double _size;
    private Geometry? _figure;

    public OutlinedNumber(int rank, double size = 150)
    {
        _text = rank.ToString(CultureInfo.InvariantCulture); _size = size;
        IsHitTestVisible = false; SnapsToDevicePixels = true;
    }

    protected override Size MeasureOverride(Size available) => new(Figure().Bounds.Width + 6, double.IsInfinity(available.Height) ? _size : available.Height);

    private Geometry Figure()
    {
        if (_figure is not null) return _figure;
        var family = Application.Current.TryFindResource("AppFont") as FontFamily ?? new FontFamily("Segoe UI");
        var text = new FormattedText(_text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(family, FontStyles.Normal, FontWeights.ExtraBold, FontStretches.Normal),
            _size, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var figure = text.BuildGeometry(new Point(0, 0));
        // Its own contours made one (the « 1 » of « 10 » and the « 0 » never meet, but a font's figure may hold overlapping parts).
        figure = Geometry.Combine(figure, Geometry.Empty, GeometryCombineMode.Union, null);
        figure.Freeze();
        return _figure = figure;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var figure = Figure();
        var bounds = figure.Bounds;
        // Its bottom on the box's, its right edge on the box's: the poster after it covers a little of it.
        dc.PushTransform(new TranslateTransform(ActualWidth - bounds.Right - 3, ActualHeight - bounds.Bottom - 2));
        var pen = new Pen(Palette.Get("LineStrong"), 5) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, figure);
        dc.DrawGeometry(Palette.Get("Bg"), null, figure);
        dc.Pop();
    }
}
