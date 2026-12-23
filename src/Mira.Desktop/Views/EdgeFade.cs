using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Mira.Desktop.Views;

/// <summary>
/// A list fades out at an edge where more of it waits, and only there. Sideways (<c>Across</c>): cut sharp by the
/// window's edge, the last chip read as a stray line (« More genres » at 960 × 600, on the Dell). Up and down
/// (<c>Enabled</c>): the sections of Réglages and the topics of Aide in a short window ended flat under the foot, as if
/// there were nothing more (Dell, 2026-11-14). Nothing faded once the list fits (the mask would only cost a layer).
/// </summary>
public static class EdgeFade
{
    /// <summary>Width of the sideways fade, in pixels of the app.</summary>
    public const double Width = 48;

    /// <summary>Depth of the fade up and down, in pixels of the app.</summary>
    public const double Depth = 36;

    public static readonly DependencyProperty AcrossProperty = DependencyProperty.RegisterAttached("Across", typeof(bool), typeof(EdgeFade), new PropertyMetadata(false, AcrossChanged));
    public static bool GetAcross(DependencyObject obj) => (bool)obj.GetValue(AcrossProperty);
    public static void SetAcross(DependencyObject obj, bool value) => obj.SetValue(AcrossProperty, value);

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(EdgeFade), new PropertyMetadata(false, EnabledChanged));
    public static bool GetEnabled(DependencyObject obj) => (bool)obj.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject obj, bool value) => obj.SetValue(EnabledProperty, value);

    /// <summary>A sideways fade of its own width (the season row's, longer: a name fading into the dark, maquette A « Le fondu »).</summary>
    public static readonly DependencyProperty LengthProperty = DependencyProperty.RegisterAttached("Length", typeof(double), typeof(EdgeFade), new PropertyMetadata(Width));
    public static double GetLength(DependencyObject obj) => (double)obj.GetValue(LengthProperty);
    public static void SetLength(DependencyObject obj, double value) => obj.SetValue(LengthProperty, value);

    private static readonly DependencyProperty ShownProperty = DependencyProperty.RegisterAttached("Shown", typeof(string), typeof(EdgeFade), new PropertyMetadata(""));

    private static void AcrossChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer row || !(bool)e.NewValue) return;
        // ScrollChanged also comes when the content or the row change width.
        row.ScrollChanged += (_, _) => Update(row, row.HorizontalOffset, row.ScrollableWidth, row.ActualWidth, GetLength(row), sideways: true);
    }

    private static void EnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer list || !(bool)e.NewValue) return;
        list.ScrollChanged += (_, _) => Update(list, list.VerticalOffset, list.ScrollableHeight, list.ActualHeight, Depth, sideways: false);
        // What is brought into view (the row with the keyboard, the section open) stops clear of the fade: it hid the bottom
        // of the focus ring and greyed half of the lit row (Dell, 2026-12-22).
        KeepClear(list, Depth, always: true);
    }

    /// <summary>
    /// Room kept between the edge of a page that scrolls and the control the keyboard reaches: WPF scrolls just enough for the
    /// control, and the edge cut its focus ring, drawn 3 px outside it (every page of Settings, on the Dell, 2026-12-22). In a row
    /// that scrolls sideways, room on its sides: the chip reached stopped under the fade, half gone.
    /// </summary>
    public static readonly DependencyProperty ClearProperty = DependencyProperty.RegisterAttached("Clear", typeof(double), typeof(EdgeFade), new PropertyMetadata(0d, ClearChanged));
    public static double GetClear(DependencyObject obj) => (double)obj.GetValue(ClearProperty);
    public static void SetClear(DependencyObject obj, double value) => obj.SetValue(ClearProperty, value);

    private static void ClearChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ScrollViewer page && (double)e.OldValue == 0) KeepClear(page, (double)e.NewValue, always: false);
    }

    private static bool Pressing => Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed;

    /// <param name="always">Also when a precise part was asked for; false leaves that part as asked (a section at the top, the caret).</param>
    private static void KeepClear(ScrollViewer list, double room, bool always)
    {
        // Asked on the content, before the list scrolls.
        RoutedEventHandler? loaded = null;
        loaded = (_, _) =>
        {
            list.Loaded -= loaded;
            if (list.Content is not UIElement content) return;
            var again = false;
            content.AddHandler(FrameworkElement.RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler((_, asked) =>
            {
                // A press gives the focus too: the page moving under the pointer before it is released would lose the click (Dell, 2026-12-22).
                if (again || Pressing || asked.TargetObject is not FrameworkElement part || !always && !asked.TargetRect.IsEmpty) return;
                asked.Handled = again = true;
                var wanted = asked.TargetRect.IsEmpty ? new Rect(part.RenderSize) : asked.TargetRect;
                wanted.Inflate(GetAcross(list) ? room : 0, GetAcross(list) ? 0 : room);
                try { part.BringIntoView(wanted); } finally { again = false; }
            }));
        };
        list.Loaded += loaded;
    }

    private static void Update(ScrollViewer list, double offset, double scrollable, double length, double fade, bool sideways)
    {
        var before = offset > .5;
        var after = offset < scrollable - .5;
        var key = before || after ? $"{before}{after}{Math.Round(length)}" : "";
        if ((string)list.GetValue(ShownProperty) == key) return;
        list.SetValue(ShownProperty, key);
        if (key.Length == 0 || length < fade * 2) { list.ClearValue(UIElement.OpacityMaskProperty); return; }
        var part = fade / length;
        var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = sideways ? new Point(1, 0) : new Point(0, 1) };
        mask.GradientStops.Add(new GradientStop(before ? Colors.Transparent : Colors.Black, 0));
        mask.GradientStops.Add(new GradientStop(Colors.Black, part));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 1 - part));
        mask.GradientStops.Add(new GradientStop(after ? Colors.Transparent : Colors.Black, 1));
        mask.Freeze();
        list.OpacityMask = mask;
    }
}
