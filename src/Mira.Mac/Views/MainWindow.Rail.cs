using Avalonia;
using Avalonia.Controls;

namespace Mira.Mac.Views;

/// <summary>
/// The rail in a short window, as on Windows (MainWindow.Rail.cs): its buttons closer together, the mark's room smaller, so
/// that its pages and what stands at its foot never overlap. With downloads, titles kept on this Mac and a group, « On this
/// Mac » went under the group in a window 800 points high, a MacBook's, and « Help » took the clicks of « Downloads » in the
/// smallest one. The Mac's title bar takes room there too: past the spacing, the buttons lose a little of their height.
/// </summary>
public partial class MainWindow
{
    private const double RailMark = 72, RailMarkShort = 52, RailButton = 46, RailButtonLeast = 34, RailGap = 8;
    private StackPanel? _railFoot;
    private DockPanel? _railDock;

    private IEnumerable<Button> RailButtons => _railFoot is null ? [] : _railItems.Children.Concat(_railFoot.Children).OfType<Button>();

    /// <summary>Fitted again when the window changes height, couch mode included, and when a button comes or goes (Downloads, On this Mac, the group).</summary>
    private void WatchRail(DockPanel dock, StackPanel foot)
    {
        (_railDock, _railFoot) = (dock, foot);
        dock.SizeChanged += (_, _) => FitRail();
        foreach (var button in RailButtons) button.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) FitRail(); };
    }

    private void FitRail()
    {
        if (_railDock is not { Bounds.Height: > 0 and var height } || _railFoot is not { } foot || _railMark is not { } brand) return;
        var count = RailButtons.Count(x => x.IsVisible); if (count == 0) return;
        var whole = RailMark + count * RailButton + (count - 1) * RailGap <= height;
        var room = height - (whole ? RailMark : RailMarkShort);
        var gap = whole ? RailGap : Math.Clamp(Math.Floor((room - count * RailButton) / (count - 1)), 0, RailGap);
        var tall = whole ? RailButton : Math.Clamp(Math.Floor((room - (count - 1) * gap) / count), RailButtonLeast, RailButton);
        brand.Margin = whole ? new Thickness(0, 14, 0, 26) : new Thickness(0, 8, 0, 12);
        _railItems.Spacing = foot.Spacing = gap;
        foreach (var button in RailButtons) button.Height = tall;
    }

    /// <summary>For the self-check: every button of the rail shown or not, then each visible one's place in the window, from the top.</summary>
    internal List<(string Name, Rect Place)> RailPlacesForCheck => [.. RailButtons.Where(x => x.IsVisible)
        .Select(x => (Avalonia.Automation.AutomationProperties.GetName(x) ?? "", new Rect(x.TranslatePoint(default, this) ?? default, x.Bounds.Size))).OrderBy(x => x.Item2.Y)];
    internal List<Button> RailButtonsForCheck => [.. RailButtons];
}
