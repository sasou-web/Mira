using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Mira.Core;

namespace Mira.Desktop.Views;

/// <summary>
/// A subtitle line drawn as mpv will draw it (<see cref="SubtitleStyle.Drawn"/>): its font, colour, outline, shadow or
/// background, so many of Mira's pixels for one of mpv's. A line too long for its place is drawn smaller, whole.
/// </summary>
public sealed class SubtitleSample : FrameworkElement
{
    private SubtitleStyle.Drawing _drawn = SubtitleStyle.Drawn(new PlayerSettings());
    private string _text = "";
    private double _scale = 1, _fit = 1;
    private Size _line;

    public SubtitleSample() { IsHitTestVisible = false; SnapsToDevicePixels = true; }

    public void Show(SubtitleStyle.Drawing drawn, string text, double scale)
    {
        if (_drawn == drawn && _text == text && _scale == scale) return;
        _drawn = drawn; _text = text; _scale = scale; InvalidateMeasure(); InvalidateVisual();
    }

    /// <summary>A font of the subtitles, for a control: the system's own (Arial is what mpv takes for « sans-serif »), or Mira's.</summary>
    public static FontFamily Family(SubtitleFont font) => font.Family is null ? new FontFamily("Arial") : Families.TryGetValue(font.Name, out var known) ? known : Families[font.Name] = new FontFamily(new Uri("pack://application:,,,/"), "./" + Folder(font.Files[0]) + "#" + font.Family);
    private static readonly Dictionary<string, FontFamily> Families = [];
    /// <summary>One of the fonts' files, from the app (<see cref="SubtitleFonts"/>): Nunito is Mira's own.</summary>
    public static Stream Open(string file) => Application.GetResourceStream(new Uri("pack://application:,,,/" + Folder(file) + file))!.Stream;
    private static string Folder(string file) => file.StartsWith("Nunito", StringComparison.Ordinal) ? "Assets/Fonts/" : "Assets/Fonts/Subtitles/";

    private FormattedText Line(double size) => new(_text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface(Family(_drawn.Font), FontStyles.Normal, _drawn.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    /// <summary>Around the letters: the background's margin, or what the outline and the shadow need.</summary>
    private double Edge => (_drawn.Background is null ? _drawn.Outline + _drawn.Shadow : _drawn.Margin) * _scale;

    protected override Size MeasureOverride(Size room)
    {
        if (_text.Length == 0) return new Size(0, 0);
        var line = Line(_drawn.Size * _scale); var width = line.WidthIncludingTrailingWhitespace + 2 * Edge;
        _fit = width > room.Width ? room.Width / width : 1; _line = new Size(line.WidthIncludingTrailingWhitespace, line.Height);
        return new Size(width * _fit, (line.Height + 2 * Edge) * _fit);
    }
    protected override void OnRender(DrawingContext dc)
    {
        if (_text.Length == 0 || _fit <= 0) return;
        static SolidColorBrush Brush(string color) { var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); brush.Freeze(); return brush; }
        dc.PushTransform(new ScaleTransform(_fit, _fit));
        if (_drawn.Background is { } background) dc.DrawRectangle(Brush(background), null, new Rect(0, 0, _line.Width + 2 * Edge, _line.Height + 2 * Edge));
        var letters = Line(_drawn.Size * _scale).BuildGeometry(new Point(Edge, Edge));
        Pen? Outline(Brush ink) { if (_drawn.Outline <= 0) return null; var pen = new Pen(ink, 2 * _drawn.Outline * _scale) { LineJoin = PenLineJoin.Round }; pen.Freeze(); return pen; }
        if (_drawn.Shadow > 0)
        {
            var shadow = Brush(SubtitleStyle.ShadowColor);
            dc.PushTransform(new TranslateTransform(_drawn.Shadow * _scale, _drawn.Shadow * _scale)); dc.DrawGeometry(shadow, Outline(shadow), letters); dc.Pop();
        }
        // The outline first, the letters over it: their own edge stays sharp and whole.
        if (Outline(Brushes.Black) is { } outline) dc.DrawGeometry(null, outline, letters);
        dc.DrawGeometry(Brush(_drawn.Color), null, letters);
        dc.Pop();
    }
}
