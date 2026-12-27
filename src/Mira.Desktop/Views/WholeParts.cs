using System.Windows;
using System.Windows.Controls;

namespace Mira.Desktop.Views;

/// <summary>
/// A line made of parts (« 1080p · WEB-DL · x265 »), the most telling first: too narrow for all of them, it says fewer,
/// each whole, instead of one cut in the middle (a poster at 960 × 600 said « 1080p · WEB… »: Dell, 2026-12-27).
/// </summary>
public sealed class WholeParts : Decorator
{
    private const string Between = " · ";
    private const double Spare = 1;
    private readonly string[] _parts;
    private readonly TextBlock _line;
    public WholeParts(TextBlock line) { _line = line; _parts = line.Text.Split(Between); line.TextTrimming = TextTrimming.CharacterEllipsis; Child = line; }
    /// <summary>What it says, as wide as it is now.</summary>
    public string Said => _line.Text;

    protected override Size MeasureOverride(Size room)
    {
        for (var count = _parts.Length; count > 0; count--)
        {
            var text = string.Join(Between, _parts, 0, count); if (_line.Text != text) _line.Text = text;
            _line.Measure(new Size(double.PositiveInfinity, room.Height));
            if (_line.DesiredSize.Width + Spare <= room.Width) break;
        }
        // The first part alone, wider than the room, is cut as any text. A pixel to spare, as NameRow gives its own: at 125 or
        // 150 % a text given exactly the width it says it takes may lose its end.
        var width = Math.Min(room.Width, _line.DesiredSize.Width + Spare);
        _line.Measure(new Size(width, room.Height));
        return new Size(width, _line.DesiredSize.Height);
    }
}
