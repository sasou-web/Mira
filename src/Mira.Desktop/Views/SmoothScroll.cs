using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Mira.Core;

namespace Mira.Desktop.Views;

public static class SmoothScroll
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(SmoothScroll), new PropertyMetadata(false, EnabledChanged));
    public static bool GetEnabled(DependencyObject obj) => (bool)obj.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject obj, bool value) => obj.SetValue(EnabledProperty, value);
    /// <summary>A row that scrolls sideways only (genre chips): the wheel moves it along until its end, then the page.</summary>
    public static readonly DependencyProperty AcrossProperty = DependencyProperty.RegisterAttached("Across", typeof(bool), typeof(SmoothScroll), new PropertyMetadata(false));
    public static bool GetAcross(DependencyObject obj) => (bool)obj.GetValue(AcrossProperty);
    public static void SetAcross(DependencyObject obj, bool value) => obj.SetValue(AcrossProperty, value);
    private static readonly ConditionalWeakTable<ScrollViewer, Driver> Drivers = new();
    private static void EnabledChanged(DependencyObject obj, DependencyPropertyChangedEventArgs e)
    {
        if (obj is not ScrollViewer viewer) return;
        if (e.NewValue is true) { viewer.PreviewMouseWheel += Wheel; viewer.Unloaded += Unloaded; }
        else { viewer.PreviewMouseWheel -= Wheel; viewer.Unloaded -= Unloaded; Cancel(viewer); }
    }
    private static void Unloaded(object sender, RoutedEventArgs e) => Cancel((ScrollViewer)sender);
    private static void Wheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not ScrollViewer outer) return;
        // An open list (a ComboBox's, in a popup of its own): over it, its own scroller takes the wheel; anywhere else the box
        // holds the mouse while it is open, and the page stays still, so the list never drifts from its box (ogsas,
        // 2026-11-18: the season list, scrolled with the page, ended up far from its button).
        if (!ReferenceEquals(Root(e.OriginalSource as DependencyObject), Root(outer))) return;
        // The list itself scrolls smoothly too: only a scroller of the box's own window (the page) stays still.
        if (Mouse.Captured is ComboBox { IsDropDownOpen: true } box && ReferenceEquals(Root(outer), Root(box))) { e.Handled = true; return; }
        var horizontal = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var target = outer; var notches = WheelMotion.Notches(e.Delta);
        // The innermost list under the pointer that can still move that way: a list of the settings or of a sheet inside
        // the page scrolls first, and the page takes over at its end.
        for (var node = e.OriginalSource as DependencyObject; node is not null && node != outer; node = Parent(node))
        {
            if (node is ComboBox || node is TextBoxBase) return;
            if (!horizontal && node is ScrollViewer row && GetAcross(row) && (e.Delta > 0 ? row.HorizontalOffset > .5 : row.HorizontalOffset < row.ScrollableWidth - .5))
            { By(row, -e.Delta / 120d * 160, true, notches); e.Handled = true; return; }
            if (node is ScrollViewer nested && (horizontal ? nested.ScrollableWidth > 0 : CanMove(nested, e.Delta))) { target = nested; break; }
        }
        if (horizontal && target.ScrollableWidth <= 0) return;
        By(target, -e.Delta / 120d * Notch(outer), horizontal, notches);
        // Handle in the tunneling phase, before a horizontal child consumes vertical wheel input.
        e.Handled = true;
    }
    /// <summary>How far a notch of the wheel goes, as Windows is set.</summary>
    private static double Notch(ScrollViewer outer) => SystemParameters.WheelScrollLines < 0 ? outer.ViewportHeight * .85 : Math.Max(1, SystemParameters.WheelScrollLines) * WheelMotion.Line;
    /// <summary>
    /// Two fingers sideways on a trackpad, or a tilted wheel, over <paramref name="under"/> (120 a notch, right is positive):
    /// the innermost row that is wider than its place moves, and stays still at its end. False: no such row there.
    /// </summary>
    public static bool Sideways(DependencyObject? under, int delta)
    {
        if (Mouse.Captured is ComboBox { IsDropDownOpen: true }) return false;
        for (var node = under; node is not null; node = Parent(node))
        {
            if (node is TextBoxBase) return false;
            if (node is not ScrollViewer { ScrollableWidth: > 0 } row || !GetEnabled(row)) continue;
            By(row, delta / 120d * Notch(row), true); return true;
        }
        return false;
    }
    private static bool CanMove(ScrollViewer viewer, int delta) => viewer.ScrollableHeight > 0 && (delta > 0 ? viewer.VerticalOffset > .5 : viewer.VerticalOffset < viewer.ScrollableHeight - .5);
    /// <summary>The top of the visual tree holding <paramref name="node"/>: the window, or the root of a popup.</summary>
    private static DependencyObject? Root(DependencyObject? node)
    {
        while (node is not null && (node is not Visual || VisualTreeHelper.GetParent(node) is not null)) { var up = Parent(node); if (up is null) break; node = up; }
        return node;
    }
    private static DependencyObject? Parent(DependencyObject node) => node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
    /// <summary>
    /// <paramref name="pixels"/> further. The <paramref name="wheel"/> moves a list as it does in the other apps of Windows
    /// (<see cref="WheelMotion"/>); a button, a key, two fingers on a trackpad go at once (<see cref="ScrollMotion"/>).
    /// </summary>
    public static void By(ScrollViewer viewer, double pixels, bool horizontal = false, bool wheel = false) => Drivers.GetValue(viewer, v => new Driver(v)).Add(pixels, horizontal, wheel);
    /// <summary>The wheel turned beside <paramref name="viewer"/>, on a screen that holds nothing else to scroll.</summary>
    public static void Turn(ScrollViewer viewer, int delta) => By(viewer, -delta / 120d * Notch(viewer), wheel: WheelMotion.Notches(delta));
    public static void Cancel(ScrollViewer viewer) { if (Drivers.TryGetValue(viewer, out var driver)) driver.Stop(); }
    public static void Jump(ScrollViewer viewer, double offset = 0) { Cancel(viewer); viewer.ScrollToVerticalOffset(offset); }
    /// <summary>
    /// Eased back to the top, as the wheel moves it (at once when animations are reduced); nothing at the top already.
    /// From far down (a long grid), straight to a screen from the top, then that last screen glides: eased all the way,
    /// each frame of the trip made the cards of a screen shown once, a quarter-second stutter on a large library
    /// (ogsas, 2026-12-18, GPT-F01).
    /// </summary>
    public static void ToTop(ScrollViewer viewer)
    {
        if (viewer.VerticalOffset <= .5) return;
        var glide = viewer.ViewportHeight;
        if (glide > 0 && viewer.VerticalOffset > 2 * glide && !Motion.Reduced) { Jump(viewer, glide); viewer.UpdateLayout(); }
        By(viewer, -viewer.VerticalOffset - viewer.ExtentHeight);
    }
    /// <summary>Steps made by the wheel, the keys or <see cref="By"/> so far: a list placed by a page that comes in makes none.</summary>
    public static long Steps { get; private set; }
    private sealed class Driver
    {
        private readonly ScrollViewer _viewer;
        private readonly ScrollMotion _direct = new();
        private readonly WheelMotion _wheel = new();
        private IScrollMotion _motion;
        private bool _running, _horizontal;
        private long _last;
        /// <summary>The refresh of the screen the last step was drawn for (<see cref="RenderingEventArgs.RenderingTime"/>); null before the first.</summary>
        private TimeSpan? _lastFrame;
        public Driver(ScrollViewer viewer)
        {
            _viewer = viewer; _motion = _direct;
            viewer.PreviewMouseLeftButtonDown += (_, e) => { for (var node = e.OriginalSource as DependencyObject; node is not null && node != viewer; node = Parent(node)) if (node is ScrollBar) { Stop(); break; } };
        }
        public void Add(double pixels, bool horizontal, bool wheel)
        {
            // Two fingers can send a whole notch among their small steps: the glide under way goes on.
            IScrollMotion motion = wheel && !(_running && _motion == _direct) ? _wheel : _direct;
            if (!_running || _horizontal != horizontal || _motion != motion)
            {
                // From one curve to the other the same way, what was left to go is still to go.
                if (_running && _horizontal == horizontal && (_motion.Target - _motion.Position) * pixels > 0) pixels += _motion.Target - _motion.Position;
                Stop(); _horizontal = horizontal; _motion = motion; _wheel.Scale = VisualTreeHelper.GetDpi(_viewer).DpiScaleY;
                _motion.Reset(horizontal ? _viewer.HorizontalOffset : _viewer.VerticalOffset);
            }
            _motion.Add(pixels, Maximum);
            if (Motion.Reduced) { Apply(_motion.Step(10, Maximum)); return; }
            if (_running || !_motion.Moving) return;
            _running = true; _last = Stopwatch.GetTimestamp(); _lastFrame = null; CompositionTarget.Rendering += Frame;
        }
        private double Maximum => _horizontal ? _viewer.ScrollableWidth : _viewer.ScrollableHeight;
        private void Apply(double value) { Steps++; if (_horizontal) _viewer.ScrollToHorizontalOffset(value); else _viewer.ScrollToVerticalOffset(value); }
        /// <summary>
        /// One step per frame, as far as the time between the refreshes of the screen the frames are drawn for: the page
        /// then moves evenly on the screen, whenever the step itself ran (a step timed by the clock when it runs moves
        /// unevenly, late steps being longer). Raised more than once for a frame: one step only.
        /// </summary>
        private void Frame(object? sender, EventArgs e)
        {
            double delta;
            if (e is RenderingEventArgs { RenderingTime: var at })
            {
                if (at == _lastFrame) return;
                // The first step: the time since the wheel turned (a frame's time has nothing before it to count from).
                delta = _lastFrame is { } previous ? (at - previous).TotalSeconds : (Stopwatch.GetTimestamp() - _last) / (double)Stopwatch.Frequency;
                _lastFrame = at;
            }
            else { var now = Stopwatch.GetTimestamp(); delta = (now - _last) / (double)Stopwatch.Frequency; _last = now; }
            Apply(_motion.Step(Math.Clamp(delta, 0, .1), Maximum));
            if (!_motion.Moving || !_viewer.IsVisible) Stop();
        }
        public void Stop() { if (_running) CompositionTarget.Rendering -= Frame; _running = false; }
    }
}
