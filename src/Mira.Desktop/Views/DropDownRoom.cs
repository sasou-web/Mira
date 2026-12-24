using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Mira.Desktop.Views;

/// <summary>
/// A drop-down list kept inside Mira's window: under its box when there is room, above it otherwise, never taller than
/// the room left (340 at most, the style's). WPF only keeps a popup on the screen: at the bottom of the window (the
/// Subtitles filter, Settings → Quality) the list ran past the window's edge (--ui-audit, 2026-11-14). Wider than its box
/// (a long name), it slides left rather than leave by the right edge. Only the part of the window on the screen counts: WPF
/// puts a list that crosses the screen's bottom on the other side, at its full height, out by the window's top (Dell, 2026-12-24). The menus and tooltips: <see cref="WindowRoom"/>.
/// </summary>
public static class DropDownRoom
{
    public static readonly DependencyProperty FitsWindowProperty = DependencyProperty.RegisterAttached("FitsWindow", typeof(bool), typeof(DropDownRoom), new PropertyMetadata(false, Changed));
    public static bool GetFitsWindow(DependencyObject element) => (bool)element.GetValue(FitsWindowProperty);
    public static void SetFitsWindow(DependencyObject element, bool value) => element.SetValue(FitsWindowProperty, value);

    /// <summary>The list's own height at most, as the template sets it.</summary>
    public const double Tallest = 340;
    /// <summary>Kept from the window's edge, and what the list's frame adds around its scroller (gap, padding, border).</summary>
    private const double Edge = 8, Frame = 6 + 2 * 6 + 2;

    private static void Changed(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not ComboBox box) return;
        if ((bool)e.NewValue) box.DropDownOpened += Opened; else box.DropDownOpened -= Opened;
    }

    private static void Opened(object? sender, EventArgs e)
    {
        if (sender is not ComboBox box || box.Template?.FindName("PART_Popup", box) is not Popup popup || popup.Child is not FrameworkElement frame) return;
        if (Window.GetWindow(box)?.Content is not FrameworkElement root || !root.IsAncestorOf(box)) return;
        // The list is drawn at its box's size (the pages' zoom: couch mode, Windows' text size).
        var (place, zoom) = Place(box, root);
        var shown = WindowRoom.Shown(root, box);
        var below = (shown.Bottom - place.Bottom - Edge) / zoom - Frame;
        var above = (place.Top - shown.Top - Edge) / zoom - Frame;
        var scroller = Find<ScrollViewer>(frame);
        var under = below >= Tallest || below >= above;
        popup.Placement = under ? PlacementMode.Bottom : PlacementMode.Top;
        frame.Margin = under ? new Thickness(0, 6, 0, 0) : new Thickness(0, 0, 0, 6);
        if (scroller is not null) scroller.MaxHeight = Math.Max(96, Math.Min(Tallest, under ? below : above));
        frame.SizeChanged -= Sized; frame.SizeChanged += Sized;
        Slide(box, popup, frame, root);
    }
    private static void Sized(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement { TemplatedParent: ComboBox { IsDropDownOpen: true } box, Parent: Popup popup } frame && Window.GetWindow(box)?.Content is FrameworkElement root && root.IsAncestorOf(box)) Slide(box, popup, frame, root);
    }
    private static void Slide(ComboBox box, Popup popup, FrameworkElement frame, FrameworkElement root)
    {
        var (place, zoom) = Place(box, root); var shown = WindowRoom.Shown(root, box);
        popup.HorizontalOffset = Math.Min(0, Math.Max((shown.Left + Edge - place.Left) / zoom, (shown.Right - Edge - place.Left) / zoom - frame.ActualWidth));
    }
    private static (Rect Place, double Zoom) Place(ComboBox box, FrameworkElement root)
    {
        var place = box.TransformToAncestor(root).TransformBounds(new Rect(box.RenderSize));
        return (place, box.ActualHeight > 0 && place.Height > 0 ? place.Height / box.ActualHeight : 1);
    }

    private static T? Find<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T found) return found;
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
            if (Find<T>(System.Windows.Media.VisualTreeHelper.GetChild(node, i)) is { } inside) return inside;
        return node is Decorator { Child: { } child } ? Find<T>(child) : null;
    }
}
