using System.Collections;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;

namespace Mira.Desktop.Playback;

/// <summary>
/// The player's controls over mpv's child HWND, in a layered child window of the main window: WPF cannot draw over a
/// native child (airspace). As a child, the controls belong to the window as the person sees it: a screenshot, a
/// screen or window share (Discord, OBS, Xbox Game Bar) shows them with the video. Unlike Popup, its size is not capped
/// at 75% of the monitor, so it can cover the entire fullscreen video.
/// </summary>
[ContentProperty(nameof(Child))]
public sealed class PlayerOverlay : FrameworkElement
{
    private HwndSource? _source;
    private FrameworkElement? _child;
    private long _activatedByClickAt = long.MinValue / 2;
    public IntPtr Handle => _source?.Handle ?? IntPtr.Zero;
    /// <summary>The window had the keyboard when it last closed; cleared by <see cref="TakeFocusBack"/>.</summary>
    public bool HadFocus { get; private set; }
    /// <summary>True once after a close that took the keyboard away (<see cref="HadFocus"/>), for the controls to take it again.</summary>
    public bool TakeFocusBack() { var had = HadFocus; HadFocus = false; return had; }
    /// <summary>
    /// The thread has no keyboard at all (GetFocus 0) while open: given to this window, as a click would. Seen on the Dell
    /// after the next title (2026-12-09, defect D1 after its first fix): focus 0 from the change on, every key dead.
    /// </summary>
    public bool TakeLostKeyboard()
    {
        if (_source is not { } source || GetFocus() != IntPtr.Zero) return false;
        SetFocus(source.Handle); return true;
    }
    public FrameworkElement? Child
    {
        get => _child;
        set { if (_child is not null) RemoveLogicalChild(_child); _child = value; if (value is not null) { AddLogicalChild(value); Views.ClearText.SetLayered(value, true); } }
    }
    protected override IEnumerator LogicalChildren => new[] { Child }.GetEnumerator();
    public static readonly DependencyProperty PlacementTargetProperty = DependencyProperty.Register(nameof(PlacementTarget), typeof(FrameworkElement), typeof(PlayerOverlay));
    public FrameworkElement PlacementTarget { get => (FrameworkElement)GetValue(PlacementTargetProperty); set => SetValue(PlacementTargetProperty, value); }
    /// <summary>
    /// Empty: the window covers the whole target. Otherwise a box of this size in its middle, which takes no input.
    /// Every frame of an animation sends the whole layered window to Windows, so something animated on its own (the
    /// pause and play flash) gets a window of its own size rather than repainting one the size of the video.
    /// </summary>
    public Size Box { get; set; } = Size.Empty;
    /// <summary>
    /// When set, the window covers only this part of the target (in its units, from its top left corner), and takes
    /// input there. Empty: closed to the pointer and drawn nowhere until the next reposition.
    /// </summary>
    public Func<Rect>? Region { get; set; }
    public bool IsOpen
    {
        get => _source is not null;
        set
        {
            if (value == IsOpen) return;
            if (!value)
            {
                if (_source is { } source)
                {
                    // The keyboard was here (the Pause button, the bar): a window destroyed with the focus leaves the thread
                    // with none, and every key of the player dead until a click (Dell, 2026-12-09, each next episode).
                    // Given back to the main window, and said, so that the controls take it again when they reopen.
                    var focused = GetFocus();
                    if (focused != IntPtr.Zero && (focused == source.Handle || IsChild(source.Handle, focused))) { HadFocus = true; SetFocus(GetParent(source.Handle)); }
                    _source = null; source.RootVisual = null; source.Dispose();
                }
                return;
            }
            if (Child is null || PresentationSource.FromVisual(PlacementTarget) is not HwndSource owner) return;
            var rect = Bounds(owner.Handle); _placed = Rect.Empty;
            var parameters = new HwndSourceParameters(L("Mira · commandes de lecture", "Mira · playback controls"))
            {
                // WS_CHILD | WS_CLIPSIBLINGS. WS_EX_NOACTIVATE keeps the keyboard where it is, as WPF does for its
                // menus: the window's own focus, routed by WPF to the control focused here.
                // A box adds WS_EX_TRANSPARENT: clicks go through it to the controls' window under it.
                ParentWindow = owner.Handle, WindowStyle = 0x40000000 | 0x04000000, ExtendedWindowStyle = 0x08000000 | (Box.IsEmpty ? 0 : 0x20),
                UsesPerPixelTransparency = true,
                PositionX = (int)rect.X, PositionY = (int)rect.Y,
                Width = Math.Max(1, (int)rect.Width), Height = Math.Max(1, (int)rect.Height)
            };
            _source = new HwndSource(parameters) { SizeToContent = SizeToContent.Manual, RootVisual = Child };
            _source.AddHook(Hook);
            Reposition();
        }
    }
    /// <summary>
    /// A click on the controls of a window in the background brings it to the front (as any click on a window); WPF's
    /// handling of the click follows. Recorded so that this click is not also taken as a pause.
    /// </summary>
    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WM_MOUSEACTIVATE, before the button message: MA_ACTIVATE.
        if (message != 0x0021) return IntPtr.Zero;
        if (GetActiveWindow() != GetAncestor(hwnd, 2)) _activatedByClickAt = Environment.TickCount64;
        handled = true; return new IntPtr(1);
    }
    /// <summary>The click being handled is the one that brought the window to the front (asked once per click).</summary>
    public bool TakeActivatingClick()
    {
        var activating = Environment.TickCount64 - _activatedByClickAt < 500;
        _activatedByClickAt = long.MinValue / 2;
        return activating;
    }
    private Rect _placed = Rect.Empty;
    /// <returns>True when the window moved or changed size, which puts it above its siblings.</returns>
    public bool Reposition()
    {
        if (_source is null || Child is null || !PlacementTarget.IsVisible) return false;
        var parent = GetParent(_source.Handle);
        var rect = Bounds(parent);
        if (Region?.Invoke() is { } region)
        {
            if (region.Width <= 0 || region.Height <= 0) region = new Rect(0, 0, 1, 1);
            Child.Width = region.Width; Child.Height = region.Height;
            var scale = rect.Width / Math.Max(1, PlacementTarget.ActualWidth);
            rect = new Rect(Math.Round(rect.X + region.X * scale), Math.Round(rect.Y + region.Y * scale), Math.Ceiling(region.Width * scale), Math.Ceiling(region.Height * scale));
        }
        else if (Box.IsEmpty) { Child.Width = PlacementTarget.ActualWidth; Child.Height = PlacementTarget.ActualHeight; }
        else
        {
            Child.Width = Box.Width; Child.Height = Box.Height;
            var scale = rect.Width / Math.Max(1, PlacementTarget.ActualWidth);
            var size = new Size(Math.Ceiling(Box.Width * scale), Math.Ceiling(Box.Height * scale));
            rect = new Rect(Math.Round(rect.X + (rect.Width - size.Width) / 2), Math.Round(rect.Y + (rect.Height - size.Height) / 2), size.Width, size.Height);
        }
        // Moving a per-pixel transparent window makes Windows recompose it: skip calls that change nothing.
        if (rect == _placed) return false;
        _placed = rect;
        // Above the video's own window (HWND_TOP), shown, never activated.
        SetWindowPos(_source.Handle, IntPtr.Zero, (int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height, 0x0050);
        return true;
    }
    /// <summary>Back above its sibling windows (another overlay that moved went to the top), without moving.</summary>
    public void Raise()
    {
        // HWND_TOP, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE.
        if (_source is not null) SetWindowPos(_source.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0013);
    }
    /// <summary>The placement target in the parent window's client coordinates, in physical pixels.</summary>
    private Rect Bounds(IntPtr parent)
    {
        var topLeft = PlacementTarget.PointToScreen(new Point());
        var bottomRight = PlacementTarget.PointToScreen(new Point(PlacementTarget.ActualWidth, PlacementTarget.ActualHeight));
        var origin = new NativePoint();
        ClientToScreen(parent, ref origin);
        return new Rect(new Point(topLeft.X - origin.X, topLeft.Y - origin.Y), new Point(bottomRight.X - origin.X, bottomRight.Y - origin.Y));
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("user32")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32")] private static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);
    [DllImport("user32")] private static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32")] private static extern IntPtr GetFocus();
    [DllImport("user32")] private static extern IntPtr SetFocus(IntPtr hwnd);
    [DllImport("user32")] private static extern bool IsChild(IntPtr parent, IntPtr hwnd);
    [DllImport("user32")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32")] private static extern IntPtr GetActiveWindow();
}
