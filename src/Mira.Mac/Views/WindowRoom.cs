using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Mira.Core;

namespace Mira.Mac.Views;

/// <summary>
/// Every popup of Mira (right-click menus, a button's menu, the player's, lists, tooltips) kept inside Mira's window, those
/// written tomorrow included: once at the window's start (<see cref="Follow"/>), never page by page, as on Windows. Avalonia
/// only keeps a popup on the screen: on a card at the bottom of a window that does not fill it, the menu ran over the apps
/// behind (ogsas, 2026-12-24). The place is <see cref="MenuFit.Keep"/>'s; taller than the window, a popup scrolls. One that
/// has its own rule (<see cref="PlacementMode.Custom"/>: DetailPage.PlaceMissingMenu) is only slid inside when it is not.
/// </summary>
public static class WindowRoom
{
    /// <summary>What a popup asked for, given back when it closes: the same popup serves at each opening.</summary>
    private sealed record Asked(PlacementMode Placement, PopupAnchor Anchor, PopupGravity Gravity, CustomPopupPlacementCallback? Place, double MaxHeight, PixelPoint Pointer);
    private static readonly Dictionary<Popup, Asked> _kept = [];
    // Where the pointer is, on the screen: Avalonia keeps its own to itself, and a menu open under it lets it move on.
    private static PixelPoint? _pointer;
    private static bool _listening;

    /// <summary>
    /// The tallest a right-click menu may be in the window as it is now, read by the style of <c>ContextMenu</c> (App.axaml): known
    /// before the menu opens. Taken down once open, a menu longer than the screen kept the screen's height on macOS.
    /// </summary>
    public sealed class Limit : AvaloniaObject
    {
        public static readonly StyledProperty<double> HeightProperty = AvaloniaProperty.Register<Limit, double>(nameof(Height), double.PositiveInfinity);
        public double Height { get => GetValue(HeightProperty); set => SetValue(HeightProperty, value); }
    }
    public static Limit Menus { get; } = new();

    public static void Follow(Window window)
    {
        Menus.Height = MenuFit.Tallest(window.ClientSize.Height);
        window.Resized += (_, e) => Menus.Height = MenuFit.Tallest(e.ClientSize.Height);
        if (_listening) return;
        _listening = true;
        InputElement.PointerMovedEvent.AddClassHandler<TopLevel>(Seen, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>(Seen, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<TopLevel>(Seen, RoutingStrategies.Tunnel, handledEventsToo: true);
        Popup.IsOpenProperty.Changed.AddClassHandler<Popup>((popup, e) => { if (e.NewValue is true) Keep(popup); else Leave(popup); });
    }
    private static void Seen(TopLevel top, PointerEventArgs e) => _pointer = top.PointToScreen(e.GetPosition(top));

    /// <summary>The popup is there, not drawn yet: from now on Avalonia asks Mira for its place, each time its size changes too.</summary>
    private static void Keep(Popup popup)
    {
        if (popup.Host is not Visual host || _kept.ContainsKey(popup) || Target(popup) is not { } target || TopLevel.GetTopLevel(target) is not { } top) return;
        var pointer = _pointer ?? host.PointToScreen(new Point());
        var anchor = popup.Placement == PlacementMode.Pointer ? new Rect(top.PointToClient(pointer), default(Size)) : Bounds(target, top);
        if (Area(top, anchor) is not { } area) return;
        _kept[popup] = new Asked(popup.Placement, popup.PlacementAnchor, popup.PlacementGravity, popup.CustomPopupPlacementCallback, popup.MaxHeight, pointer);
        // A list stays beside its field (MenuFit.Size); anything else may take the window's height.
        var tallest = popup.TemplatedParent is ComboBox ? MenuFit.Size(area.Width, area.Height, Box(anchor, area), 0).MaxHeight : MenuFit.Tallest(area.Height);
        popup.SetCurrentValue(Layoutable.MaxHeightProperty, Math.Min(popup.MaxHeight, tallest / Scale(popup, target, top)));
        popup.SetCurrentValue(Popup.CustomPopupPlacementCallbackProperty, placement => Place(popup, placement));
        popup.SetCurrentValue(Popup.PlacementProperty, PlacementMode.Custom);
    }
    private static void Leave(Popup popup)
    {
        if (!_kept.Remove(popup, out var asked)) return;
        popup.SetCurrentValue(Popup.PlacementProperty, asked.Placement);
        popup.SetCurrentValue(Popup.CustomPopupPlacementCallbackProperty, asked.Place);
        popup.SetCurrentValue(Layoutable.MaxHeightProperty, asked.MaxHeight);
    }

    private static void Place(Popup popup, CustomPopupPlacement placement)
    {
        if (!_kept.TryGetValue(popup, out var asked) || TopLevel.GetTopLevel(placement.Target) is not { } top) return;
        // Where Avalonia would put it (PopupPositionerExtensions), in the window's coordinates.
        if (asked.Placement == PlacementMode.Custom) asked.Place?.Invoke(placement);
        else (placement.Anchor, placement.Gravity) = Sides(asked);
        if (asked.Placement == PlacementMode.Pointer) placement.AnchorRectangle = new Rect(top.PointToClient(asked.Pointer), default(Size));
        var anchor = placement.AnchorRectangle; var size = placement.PopupSize;
        var wanted = new Rect(new Point(
            (placement.Anchor.HasFlag(PopupAnchor.Left) ? anchor.X : placement.Anchor.HasFlag(PopupAnchor.Right) ? anchor.Right : anchor.Center.X)
                - (placement.Gravity.HasFlag(PopupGravity.Left) ? size.Width : placement.Gravity.HasFlag(PopupGravity.Right) ? 0 : size.Width / 2),
            (placement.Anchor.HasFlag(PopupAnchor.Top) ? anchor.Y : placement.Anchor.HasFlag(PopupAnchor.Bottom) ? anchor.Bottom : anchor.Center.Y)
                - (placement.Gravity.HasFlag(PopupGravity.Top) ? size.Height : placement.Gravity.HasFlag(PopupGravity.Bottom) ? 0 : size.Height / 2)) + placement.Offset, size);
        if (Area(top, anchor) is not { } area) return;
        var at = MenuFit.Keep(area.Width, area.Height, Box(wanted, area), Box(asked.Placement == PlacementMode.Custom ? wanted : anchor, area));
        placement.AnchorRectangle = new Rect(area.X + at.X, area.Y + at.Y, 1, 1);
        placement.Anchor = PopupAnchor.TopLeft; placement.Gravity = PopupGravity.BottomRight; placement.Offset = default;
        placement.ConstraintAdjustment = PopupPositionerConstraintAdjustment.None;
    }
    private static (PopupAnchor, PopupGravity) Sides(Asked asked) => asked.Placement switch
    {
        PlacementMode.Bottom => (PopupAnchor.Bottom, PopupGravity.Bottom),
        PlacementMode.Top => (PopupAnchor.Top, PopupGravity.Top),
        PlacementMode.Left => (PopupAnchor.Left, PopupGravity.Left),
        PlacementMode.Right => (PopupAnchor.Right, PopupGravity.Right),
        PlacementMode.Center => (PopupAnchor.None, PopupGravity.None),
        PlacementMode.AnchorAndGravity => (asked.Anchor, asked.Gravity),
        PlacementMode.TopEdgeAlignedLeft => (PopupAnchor.TopLeft, PopupGravity.TopRight),
        PlacementMode.TopEdgeAlignedRight => (PopupAnchor.TopRight, PopupGravity.TopLeft),
        PlacementMode.BottomEdgeAlignedLeft => (PopupAnchor.BottomLeft, PopupGravity.BottomRight),
        PlacementMode.BottomEdgeAlignedRight => (PopupAnchor.BottomRight, PopupGravity.BottomLeft),
        PlacementMode.LeftEdgeAlignedTop => (PopupAnchor.TopLeft, PopupGravity.BottomLeft),
        PlacementMode.LeftEdgeAlignedBottom => (PopupAnchor.BottomLeft, PopupGravity.TopLeft),
        PlacementMode.RightEdgeAlignedTop => (PopupAnchor.TopRight, PopupGravity.BottomRight),
        PlacementMode.RightEdgeAlignedBottom => (PopupAnchor.BottomRight, PopupGravity.TopRight),
        _ => (PopupAnchor.TopLeft, PopupGravity.BottomRight)
    };

    /// <summary>
    /// The room a popup of <paramref name="top"/> has, in its coordinates: Mira's window, less what hangs off the screen the
    /// popup opens on. From a menu (a window of its own), the window is the one under it. None for the picture-in-picture (a
    /// tooltip kept in so small a window would cover its buttons).
    /// </summary>
    private static Rect? Area(TopLevel top, Rect anchor)
    {
        var under = top;
        while (under is PopupRoot root) under = root.ParentTopLevel;
        if (under is not MainWindow window) return null;
        Rect Here(PixelRect screen) => new(top.PointToClient(screen.TopLeft), top.PointToClient(screen.BottomRight));
        var area = ReferenceEquals(top, window) ? new Rect(window.ClientSize) : Here(new PixelRect(window.PointToScreen(new Point()), window.PointToScreen(new Point(window.ClientSize.Width, window.ClientSize.Height))));
        if (window.Screens.ScreenFromPoint(top.PointToScreen(anchor.TopLeft)) is { } screen && area.Intersect(Here(window.WindowState == WindowState.FullScreen ? screen.Bounds : screen.WorkingArea)) is { Width: > 0, Height: > 0 } seen) area = seen;
        return area.Width < 1 || area.Height < 1 ? null : area;
    }

    private static Control? Target(Popup popup) => popup.PlacementTarget ?? popup.FindLogicalAncestorOfType<Control>();
    private static Rect Bounds(Control target, TopLevel top) => target.TransformToVisual(top) is { } matrix ? new Rect(target.Bounds.Size).TransformToAABB(matrix) : default;
    // Couch mode: a list drawn at the pages' zoom, its own sizes before it (Popup.UpdateHostSizing).
    private static double Scale(Popup popup, Control target, TopLevel top) => popup.InheritsTransform && target.TransformToVisual(top) is { } matrix ? Math.Max(0.1, Math.Sqrt(matrix.M11 * matrix.M11 + matrix.M12 * matrix.M12)) : 1;
    private static MenuFit.Box Box(Rect rect, Rect area) => new(rect.X - area.X, rect.Y - area.Y, rect.Width, rect.Height);
}
