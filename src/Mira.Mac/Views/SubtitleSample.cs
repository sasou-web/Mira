using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Mira.Core;

namespace Mira.Mac.Views;

/// <summary>
/// A subtitle line drawn as mpv will draw it, as Windows' (Views/SubtitleSample.cs of Mira.Desktop): its font, colour,
/// outline, shadow or background, so many of Mira's points for one of mpv's pixels. A line too long for its place is
/// drawn smaller, whole.
/// </summary>
public sealed class SubtitleSample : Control
{
    private SubtitleStyle.Drawing _drawn = SubtitleStyle.Drawn(new PlayerSettings());
    private string _text = "";
    private double _scale = 1, _fit = 1;
    private Size _line;

    public SubtitleSample() => IsHitTestVisible = false;

    public void Show(SubtitleStyle.Drawing drawn, string text, double scale)
    {
        if (_drawn == drawn && _text == text && _scale == scale) return;
        _drawn = drawn; _text = text; _scale = scale; InvalidateMeasure(); InvalidateVisual();
    }

    /// <summary>A font of the subtitles, for a control: the system's own (Helvetica is what mpv takes for « sans-serif » on a Mac), or Mira's.</summary>
    public static FontFamily Family(SubtitleFont font) => new(font.Family is null ? "Helvetica, Arial, Liberation Sans" : "avares://Mira/" + Folder(font.Files[0]) + "#" + font.Family);
    /// <summary>One of the fonts' files, from the app (<see cref="SubtitleFonts"/>): Nunito is Mira's own.</summary>
    public static Stream Open(string file) => AssetLoader.Open(new Uri("avares://Mira/" + Folder(file) + "/" + file));
    private static string Folder(string file) => file.StartsWith("Nunito", StringComparison.Ordinal) ? "Assets/Fonts" : "Assets/Fonts/Subtitles";

    private FormattedText Line() => new(_text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface(Family(_drawn.Font), FontStyle.Normal, _drawn.Bold ? FontWeight.Bold : FontWeight.Normal), _drawn.Size * _scale, Brushes.White);
    /// <summary>Around the letters: the background's margin, or what the outline and the shadow need.</summary>
    private double Edge => (_drawn.Background is null ? _drawn.Outline + _drawn.Shadow : _drawn.Margin) * _scale;

    protected override Size MeasureOverride(Size room)
    {
        if (_text.Length == 0) return default;
        var line = Line(); var width = line.WidthIncludingTrailingWhitespace + 2 * Edge;
        _fit = width > room.Width ? room.Width / width : 1; _line = new Size(line.WidthIncludingTrailingWhitespace, line.Height);
        return new Size(width * _fit, (line.Height + 2 * Edge) * _fit);
    }
    public override void Render(DrawingContext context)
    {
        if (_text.Length == 0 || _fit <= 0) return;
        using var fitted = context.PushTransform(Matrix.CreateScale(_fit, _fit));
        if (_drawn.Background is { } background) context.DrawRectangle(Ui.Brush(background), null, new Rect(0, 0, _line.Width + 2 * Edge, _line.Height + 2 * Edge));
        if (Line().BuildGeometry(new Point(Edge, Edge)) is not { } letters) return;
        Pen? Outline(IBrush ink) => _drawn.Outline <= 0 ? null : new Pen(ink, 2 * _drawn.Outline * _scale, lineJoin: PenLineJoin.Round);
        if (_drawn.Shadow > 0)
        {
            var shadow = Ui.Brush(SubtitleStyle.ShadowColor);
            using (context.PushTransform(Matrix.CreateTranslation(_drawn.Shadow * _scale, _drawn.Shadow * _scale))) context.DrawGeometry(shadow, Outline(shadow), letters);
        }
        // The outline first, the letters over it: their own edge stays sharp and whole.
        if (Outline(Brushes.Black) is { } outline) context.DrawGeometry(null, outline, letters);
        context.DrawGeometry(Ui.Brush(_drawn.Color), null, letters);
    }
}
