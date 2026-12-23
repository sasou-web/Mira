using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Mira.Mac.Views;

/// <summary>
/// A row that scrolls sideways fades out at an edge where more of it waits, and only there (as on Windows: cut sharp by
/// the window's edge, the last genre chip read as a stray line). Nothing faded once the row fits.
/// </summary>
public static class EdgeFade
{
    /// <summary>Width of the fade, in points.</summary>
    public const double Width = 48;

    /// <param name="width">The fade's own width (the season line's, longer: maquette A « Le fondu »).</param>
    public static ScrollViewer Across(ScrollViewer row, double width = Width)
    {
        var shown = "";
        void Update()
        {
            var scrollable = row.Extent.Width - row.Viewport.Width;
            var before = row.Offset.X > .5;
            var after = row.Offset.X < scrollable - .5;
            var length = row.Bounds.Width;
            var key = before || after ? $"{before}{after}{Math.Round(length)}" : "";
            if (key == shown) return;
            shown = key;
            if (key.Length == 0 || length < width * 2) { row.OpacityMask = null; return; }
            var part = width / length;
            row.OpacityMask = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(before ? Colors.Transparent : Colors.Black, 0),
                    new GradientStop(Colors.Black, part),
                    new GradientStop(Colors.Black, 1 - part),
                    new GradientStop(after ? Colors.Transparent : Colors.Black, 1),
                },
            };
        }
        row.ScrollChanged += (_, _) => Update();
        row.SizeChanged += (_, _) => Update();
        return row;
    }

    /// <summary>
    /// The control the keyboard reaches stops clear of the edge, by <paramref name="room"/>: its focus ring whole on a page, the
    /// control out of the fade in a row (as on Windows, EdgeFade.Clear). A precise part asked for is left as asked. Not while the
    /// mouse presses, which gives the focus too: what moves under the pointer would lose the click.
    /// </summary>
    /// <param name="content">What scrolls, inside its ScrollViewer.</param>
    public static void KeepClear(Control content, Thickness room)
    {
        var pressing = false;
        content.AddHandler(InputElement.PointerPressedEvent, (_, _) => pressing = true, RoutingStrategies.Tunnel, handledEventsToo: true);
        content.AddHandler(InputElement.PointerReleasedEvent, (_, _) => pressing = false, RoutingStrategies.Tunnel, handledEventsToo: true);
        content.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => pressing = false, handledEventsToo: true);
        content.AddHandler(Control.RequestBringIntoViewEvent, (_, asked) =>
        {
            if (!pressing && asked.TargetObject is Control part && asked.TargetRect == new Rect(part.Bounds.Size)) asked.TargetRect = asked.TargetRect.Inflate(room);
        });
    }
}
