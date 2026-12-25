using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Mira.Core;
using Mira.Desktop.Playback;

namespace Mira.Desktop.Views;

/// <summary>
/// Every right-click menu, every button's menu (<see cref="ContextMenu"/>) and every tooltip kept inside the window it
/// belongs to, those written tomorrow included: once at Mira's start (<see cref="Register"/>), never page by page. WPF only
/// keeps a popup on the screen: on a card at the bottom of a window that is not maximized, the menu ran over the apps
/// behind (ogsas, 2026-12-24). The place is <see cref="MenuFit.Keep"/>'s; a menu taller than the window scrolls. The lists
/// (<see cref="DropDownRoom"/>) and the windows of a page's button (MainWindow.MissingMenuPlace) have their own rule; any
/// other <see cref="Popup"/> made by hand goes through <see cref="At"/>.
/// </summary>
public static class WindowRoom
{
    private static readonly DependencyProperty RoomProperty = DependencyProperty.RegisterAttached("Room", typeof(Room), typeof(WindowRoom));

    public static void Register()
    {
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(MenuOpened));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.ClosedEvent, new RoutedEventHandler((sender, _) => (((ContextMenu)sender).GetValue(RoomProperty) as Room)?.Closed()));
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(TipOpened));
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.ClosedEvent, new RoutedEventHandler(TipClosed));
    }

    /// <summary>
    /// Before the menu is drawn for the first time (its window is there, still empty). From then on WPF asks Mira for its place,
    /// each time its size changes too: a card's menu gets its lines as it opens.
    /// </summary>
    private static void MenuOpened(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)sender;
        if (menu.Parent is not Popup popup || menu.PlacementTarget is not { } target || Around(target, menu: true) is not { } around) return;
        menu.MaxHeight = MenuFit.Tallest(Seen(around, menu.Placement is PlacementMode.Mouse or PlacementMode.MousePoint ? Pointer() : OnScreen(target).TopLeft).Height / around.Dpi.DpiScaleY);
        if (menu.GetValue(RoomProperty) is Room) return;
        var room = new Room(menu, popup);
        menu.SetValue(RoomProperty, room);
        popup.CustomPopupPlacementCallback = room.Place;
        // Only a change of Placement makes WPF ask: a menu that already says its own place (Custom: a season's « ⋮ ») kept the
        // one it had, 13 px under the smallest window (Dell, 2026-12-24).
        if (popup.Placement == PlacementMode.Custom) popup.Placement = PlacementMode.Bottom;
        popup.Placement = PlacementMode.Custom;
    }

    /// <summary>Where the menu wants to be, as WPF reads it (its Placement and offsets, read each time), then kept in the window.</summary>
    private sealed class Room(ContextMenu menu, Popup popup)
    {
        // Where the pointer was when the menu opened: it moves on over the lines.
        private Point? _pointer;
        public void Closed() => _pointer = null;

        public CustomPopupPlacement[] Place(Size size, Size target, Point offset)
        {
            if (menu.PlacementTarget is not { } element || PresentationSource.FromVisual(element) is null) return [new(new Point(0, target.Height), PopupPrimaryAxis.None)];
            if (popup.IsOpen) _pointer ??= Pointer();
            var anchor = OnScreen(element); var origin = element.PointToScreen(offset); var by = origin - anchor.TopLeft;
            var mode = menu.Placement;
            if (mode is PlacementMode.Mouse or PlacementMode.MousePoint) anchor = new Rect((_pointer ?? Pointer()) + by, default(Size));
            else if (mode is PlacementMode.Relative or PlacementMode.RelativePoint) anchor = new Rect(origin, default(Size));
            // The side Windows drops its menus on: the left for a right-handed person on a touch screen (Tablet PC Settings).
            var left = SystemParameters.MenuDropAlignment ? anchor.Right - size.Width : anchor.Left;
            Rect wanted;
            switch (mode)
            {
                case PlacementMode.Bottom: wanted = new(new Point(left + by.X, anchor.Bottom + by.Y), size); break;
                case PlacementMode.Top: wanted = new(new Point(left + by.X, anchor.Top - size.Height + by.Y), size); break;
                case PlacementMode.Right: wanted = new(new Point(anchor.Right + by.X, anchor.Top + by.Y), size); break;
                case PlacementMode.Left: wanted = new(new Point(anchor.Left - size.Width + by.X, anchor.Top + by.Y), size); break;
                // Shift+F10 and the menu key.
                case PlacementMode.Center: wanted = anchor = new(new Point(anchor.Left + (anchor.Width - size.Width) / 2 + by.X, anchor.Top + (anchor.Height - size.Height) / 2 + by.Y), size); break;
                case PlacementMode.Custom when menu.CustomPopupPlacementCallback?.Invoke(size, target, offset) is { Length: > 0 } places:
                    var inside = Around(element, menu: true)?.Area ?? Rect.Empty;
                    var asked = places.Select(x => new Rect(origin + (Vector)x.Point, size)).ToList();
                    wanted = asked.FindIndex(inside.Contains) is var fits and >= 0 ? asked[fits] : asked[0];
                    break;
                default: wanted = new(new Point(left, anchor.Top), size); break;
            }
            return [new(Keep(element, wanted, anchor, menu: true) - (Vector)origin, PopupPrimaryAxis.None)];
        }
    }

    /// <summary>
    /// A tooltip is only moved when WPF's place leaves the window: over the pointer then, or over its control when the keyboard
    /// brought it.
    /// </summary>
    private static void TipOpened(object sender, RoutedEventArgs e)
    {
        var tip = (ToolTip)sender;
        if (tip.Parent is not Popup popup || tip.PlacementTarget is not { } target || Around(target, menu: true) is not { } around || PresentationSource.FromVisual(tip) is null) return;
        var wanted = OnScreen(tip);
        if (around.Area.Contains(wanted)) return;
        Rect anchor;
        if (target.IsKeyboardFocused && !target.IsMouseOver) anchor = OnScreen(target);
        // From a little over the pointer down to the tooltip: over it, it stays off the pointer.
        else { var from = Pointer() - new Vector(0, 6 * around.Dpi.DpiScaleY); anchor = new Rect(from, new Size(0, Math.Max(0, wanted.Top - from.Y))); }
        var at = Keep(target, wanted, anchor, menu: true);
        // Its control can leave before it does (a card, once its page is open): no place given then, WPF keeps the one it had.
        popup.SetCurrentValue(Popup.CustomPopupPlacementCallbackProperty, new CustomPopupPlacementCallback((_, _, offset) => PresentationSource.FromVisual(target) is null ? [] : [new(at - (Vector)target.PointToScreen(offset), PopupPrimaryAxis.None)]));
        popup.SetCurrentValue(Popup.PlacementProperty, PlacementMode.Custom);
    }
    /// <summary>Shown again elsewhere, a tooltip starts from its own place.</summary>
    private static void TipClosed(object sender, RoutedEventArgs e)
    {
        if (((ToolTip)sender).Parent is not Popup popup) return;
        BindingOperations.GetBindingExpression(popup, Popup.PlacementProperty)?.UpdateTarget();
        BindingOperations.GetBindingExpression(popup, Popup.CustomPopupPlacementCallbackProperty)?.UpdateTarget();
    }

    /// <summary>
    /// For the <see cref="Popup.CustomPopupPlacementCallback"/> of a popup made by hand: <paramref name="wanted"/> from the top
    /// left corner of <paramref name="target"/>, in the pixels WPF gives, slid inside the window when it leaves it.
    /// </summary>
    public static CustomPopupPlacement[] At(UIElement target, Size size, Point wanted, Point offset = default)
    {
        if (PresentationSource.FromVisual(target) is null) return [new(wanted, PopupPrimaryAxis.None)];
        var origin = target.PointToScreen(offset); var asked = new Rect(origin + (Vector)wanted, size);
        return [new(Keep(target, asked, asked) - (Vector)origin, PopupPrimaryAxis.None)];
    }

    /// <summary><see cref="MenuFit.Keep"/> on the screen, in its pixels.</summary>
    private static Point Keep(UIElement target, Rect wanted, Rect anchor, bool menu = false)
    {
        if (Around(target, menu) is not { } around) return wanted.TopLeft;
        var area = Seen(around, anchor.TopLeft); var dpi = around.Dpi;
        MenuFit.Box Box(Rect rect) => new((rect.X - area.X) / dpi.DpiScaleX, (rect.Y - area.Y) / dpi.DpiScaleY, rect.Width / dpi.DpiScaleX, rect.Height / dpi.DpiScaleY);
        var at = MenuFit.Keep(area.Width / dpi.DpiScaleX, area.Height / dpi.DpiScaleY, Box(wanted), Box(anchor));
        return new Point(area.X + at.X * dpi.DpiScaleX, area.Y + at.Y * dpi.DpiScaleY);
    }

    /// <summary>
    /// The part of <paramref name="root"/> (the window's content) that shows on the screen, in its own units: the room of what opens
    /// from <paramref name="from"/> (<see cref="DropDownRoom"/>).
    /// </summary>
    public static Rect Shown(FrameworkElement root, UIElement from)
    {
        if (Around(root) is not { } around) return new(root.RenderSize);
        var seen = Seen(around, OnScreen(from).TopLeft);
        return new((seen.X - around.Area.X) / around.Dpi.DpiScaleX, (seen.Y - around.Area.Y) / around.Dpi.DpiScaleY, seen.Width / around.Dpi.DpiScaleX, seen.Height / around.Dpi.DpiScaleY);
    }
    /// <summary>The part of the window that hangs off its screen is no place for a menu; opened on another screen, WPF's own rule does.</summary>
    private static Rect Seen(Surroundings around, Point from) => around.Screen.Contains(from) && Rect.Intersect(around.Area, around.Screen) is { IsEmpty: false, Width: > 0, Height: > 0 } seen ? seen : around.Area;

    private readonly record struct Surroundings(Rect Area, DpiScale Dpi, Rect Screen);
    /// <summary>
    /// The window <paramref name="element"/> shows in, on the screen, in its pixels. From the player's controls (a child window)
    /// or from a menu (a window of its own), it is the one above them. None for the picture-in-picture (a tooltip kept in so small
    /// a window would cover its buttons) or where there is no window. In full screen, a <paramref name="menu"/> (or a tooltip) has
    /// what is above the taskbar, though it is hidden: WPF holds it there by itself, once what it opens from begins there
    /// (Popup.GetScreenBounds), and pushed it back over its button (Dell, 2026-12-24).
    /// </summary>
    private static Surroundings? Around(UIElement element, bool menu = false)
    {
        for (var handle = (PresentationSource.FromVisual(element) as HwndSource)?.Handle ?? IntPtr.Zero; handle != IntPtr.Zero; handle = GetParent(handle))
            if (HwndSource.FromHwnd(handle)?.RootVisual is Window { Content: FrameworkElement content } window && PresentationSource.FromVisual(content) is not null)
            {
                if (window is not MainWindow) return null;
                var area = OnScreen(content);
                if (area.Width < 1 || area.Height < 1) return null;
                Rect screen = FullscreenWindow.ScreenBounds(handle), work = FullscreenWindow.WorkArea(handle);
                var full = area.Contains(screen);
                if (full && menu && work.Contains(OnScreen(element).TopLeft)) { area.Intersect(work); full = false; }
                return new(area, VisualTreeHelper.GetDpi(content), full ? screen : work);
            }
        return null;
    }
    private static Rect OnScreen(UIElement element) => new(element.PointToScreen(new Point()), element.PointToScreen(new Point(element.RenderSize.Width, element.RenderSize.Height)));
    private static Point Pointer() => GetCursorPos(out var spot) ? new Point(spot.X, spot.Y) : default;

    [StructLayout(LayoutKind.Sequential)] private struct Spot { public int X, Y; }
    [DllImport("user32")] private static extern bool GetCursorPos(out Spot spot);
    [DllImport("user32")] private static extern IntPtr GetParent(IntPtr hwnd);
}
