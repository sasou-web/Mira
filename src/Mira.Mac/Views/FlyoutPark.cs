using Avalonia.Controls;
using Mira.Mac.Services;

namespace Mira.Mac.Views;

/// <summary>
/// A flyout whose work goes on while Mira is behind another app: a season's subtitles being sent, a magnet link being
/// read. On macOS a popup is a window of its own, above every app's: the sending one, whose closing is refused, stayed
/// over the other app, and once <see cref="OpenPopups"/> had set it closed nothing could close it any more; the link's
/// closed and lost its reading. Mira gone (another app in front, the window in the Dock or minimized), the flyout is
/// hidden, its work going on (parked); Mira back, it shows again, with the result once done. As Windows (#815,
/// MainWindow.SeasonSubtitles.cs and MainWindow.MagnetLink.cs).
/// </summary>
internal sealed class FlyoutPark
{
    private readonly Flyout _flyout;
    private readonly Control _anchor;
    private readonly Window? _window;
    private readonly Action _ended;
    private bool _closing, _done;

    /// <param name="keep">Parked rather than closed when Mira goes (true while its work goes on).</param>
    /// <param name="hold">Kept open while Mira is in front (a click beside it while sending).</param>
    /// <param name="ended">Closed for good: its handlers off, its work stopped.</param>
    public FlyoutPark(Flyout flyout, Control anchor, Func<bool> keep, Func<bool> hold, Action ended)
    {
        _flyout = flyout; _anchor = anchor; _ended = ended;
        _window = TopLevel.GetTopLevel(anchor) as Window;
        flyout.Closing += (_, e) =>
        {
            if (_closing || !keep()) return;
            if (Away(_window)) Parked = true;
            else if (hold()) e.Cancel = true;
        };
        flyout.Closed += (_, _) => { if (!Parked) End(); };
        if (_window is not null) _window.Activated += Back;
    }

    /// <summary>Hidden while Mira is away, shown again when it comes back.</summary>
    public bool Parked { get; private set; }

    /// <summary>Closed for good, parked or open (another one opens).</summary>
    public void Close()
    {
        if (Parked) { Parked = false; End(); return; }
        _closing = true;
        _flyout.Hide();
        _closing = false;
    }

    private void Back(object? sender, EventArgs e)
    {
        if (!Parked) return;
        Parked = false;
        // Its page left meanwhile, or the window still down: closed for good.
        if (_window is { WindowState: not WindowState.Minimized } window && TopLevel.GetTopLevel(_anchor) == window && _anchor.IsEffectivelyVisible) _flyout.ShowAt(_anchor);
        else End();
    }

    private void End()
    {
        if (_done) return;
        _done = true;
        if (_window is not null) _window.Activated -= Back;
        _ended();
    }

    /// <summary>Mira no longer in front: another app is, or its window is hidden (in the Dock) or minimized.</summary>
    public static bool Away(Window? window) =>
        window is null || !window.IsVisible || !window.IsActive || window.WindowState == WindowState.Minimized || MacApplication.Active == false;
}
