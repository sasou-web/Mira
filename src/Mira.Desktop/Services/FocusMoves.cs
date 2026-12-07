using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;

namespace Mira.Desktop.Services;

/// <summary>
/// The keyboard focus's last moves, for the frame probe (MIRA_FRAME_PROBE) and the smoothness check: which element lost
/// it, which got it, and when. WPF moves it from inside one operation of the interface's thread (a click, or its own
/// KeyboardDevice.ReevaluateFocusCallback once the element holding it is hidden), and does more there than raise these
/// two events: the text services (TSF), the input language and the IME before them, UI Automation's focus event after.
/// When the events fall in the operation says which part held it (2026-12-07: a title page closed, that callback held
/// the Dell's thread 155 then 463 ms). Watched only once a probe or a check measures: WPF's class handlers stay.
/// </summary>
internal static class FocusMoves
{
    private static bool _watching;
    private static readonly Queue<(long At, string What)> Moves = new();

    public static void Watch()
    {
        if (_watching) return;
        _watching = true;
        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((sender, e) => Moved(sender, e, "lost")), true);
        EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((sender, e) => Moved(sender, e, "got")), true);
    }

    /// <summary>
    /// The moves made since <paramref name="started"/> (a Stopwatch timestamp), each at its time in the operation, and
    /// whether a UI Automation client listens for focus changes; null when the focus stayed.
    /// </summary>
    public static string? Since(long started)
    {
        if (!_watching) return null;
        var moves = Moves.Where(x => x.At >= started).Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.What} +{Stopwatch.GetElapsedTime(started, x.At).TotalMilliseconds:0} ms")).ToList();
        if (moves.Count == 0) return null;
        return "focus " + string.Join(", ", moves) + (AutomationPeer.ListenerExists(AutomationEvents.AutomationFocusChanged) ? ", UI Automation listens" : "");
    }

    // The events go up the tree: noted once, on the element that lost or got the focus.
    private static void Moved(object sender, KeyboardFocusChangedEventArgs e, string what)
    {
        if (!ReferenceEquals(sender, e.OriginalSource)) return;
        Moves.Enqueue((Stopwatch.GetTimestamp(), what + " " + Name(sender)));
        while (Moves.Count > 16) Moves.Dequeue();
    }
    private static string Name(object element) => element is FrameworkElement { Name.Length: > 0 } named ? named.Name : element.GetType().Name;
}
