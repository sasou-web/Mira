using System.Windows;
using System.Windows.Interop;
using Mira.Desktop.Views;

namespace Mira.Desktop;

public partial class MainWindow
{
    private const int WM_MOUSEHWHEEL = 0x20E;
    /// <summary>
    /// Two fingers sideways on a trackpad, or a wheel that tilts: Windows says it with a message of its own, which WPF does
    /// not pass on. The row under the pointer moves, as the page does under the wheel.
    /// </summary>
    private void InitializeSideways() => Loaded += (_, _) => (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(SidewaysHook);
    private IntPtr SidewaysHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WM_MOUSEHWHEEL) return IntPtr.Zero;
        // Screen coordinates in device pixels, signed (a screen left of the main one), as the distance: right is positive.
        var at = PointFromScreen(new Point((short)(lParam.ToInt64() & 0xFFFF), (short)(lParam.ToInt64() >> 16 & 0xFFFF)));
        if (!SmoothScroll.Sideways(InputHitTest(at) as DependencyObject, (short)(wParam.ToInt64() >> 16 & 0xFFFF))) return IntPtr.Zero;
        // Not zero: some mouse drivers send the message again as scroll bar clicks when it is.
        handled = true; return 1;
    }
}
