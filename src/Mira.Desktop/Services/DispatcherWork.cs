using System.Reflection;
using System.Windows.Threading;

namespace Mira.Desktop.Services;

/// <summary>
/// What an operation of the interface's thread runs, named for the frame probe (MIRA_FRAME_PROBE) and the smoothness
/// check: the method it calls, with its class (« MediaContext.RenderMessageHandler »); a lambda, the method it was
/// written in (« MainWindow.&lt;InitializeSmoothness&gt;b__95_0 »); a helper of the compiler's or of WPF that only calls
/// a delegate given to it, that delegate's; an await's continuation, its async method; a DispatcherTimer's tick (WPF's
/// own « DispatcherTimer+&lt;&gt;c.&lt;Restart&gt;b__21_0 », all the probe said of the Dell's stalls on 2026-12-07), the
/// timer's interval and its handlers (« DispatcherTimer 100 ms: MainWindow.PlayerTick »). Read by reflection (no public
/// API gives them), only for an operation that held the thread: a field a later WPF renames only says less.
/// </summary>
internal static class DispatcherWork
{
    private static readonly FieldInfo? OperationMethod = typeof(DispatcherOperation).GetField("_method", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? OperationArgs = typeof(DispatcherOperation).GetField("_args", BindingFlags.Instance | BindingFlags.NonPublic);
    /// <summary>The backing field of the timer's Tick event (a field-like event).</summary>
    private static readonly FieldInfo? TimerTick = typeof(DispatcherTimer).GetField(nameof(DispatcherTimer.Tick), BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>As <see cref="Describe(DispatcherOperation)"/>, with the keyboard focus's moves since the operation <paramref name="started"/> (a Stopwatch timestamp; <see cref="FocusMoves"/>).</summary>
    public static string Describe(DispatcherOperation operation, long started) => Describe(operation) + (FocusMoves.Since(started) is { } focus ? " [" + focus + "]" : "");

    public static string Describe(DispatcherOperation operation)
    {
        var method = OperationMethod?.GetValue(operation) as Delegate;
        if (method is null) return $"? ({operation.Priority})";
        var given = Generated(method.Method.DeclaringType) ? OperationArgs?.GetValue(operation) : null;
        // A timer's tick: WPF's lambda is given the timer (an older WPF calls a method of the timer itself).
        if ((given ?? method.Target) is DispatcherTimer timer) return $"{Timer(timer)} ({operation.Priority})";
        if (given is Delegate inner) method = inner;
        return $"{Name(method)} ({operation.Priority})";
    }

    private static string Timer(DispatcherTimer timer)
    {
        var interval = $"DispatcherTimer {timer.Interval.TotalMilliseconds:0} ms";
        var handlers = (TimerTick?.GetValue(timer) as Delegate)?.GetInvocationList();
        return handlers is { Length: > 0 } ? interval + ": " + string.Join(" + ", handlers.Select(Name)) : interval;
    }
    private static bool Generated(Type? type) => type?.Name.StartsWith('<') == true;
    private static string Name(Delegate method)
    {
        // An async method's continuation runs its state machine (« <ShowDetailsAsync>d__81 » in MainWindow).
        if (method.Target?.GetType() is { IsGenericType: true } box && box.GetGenericArguments().LastOrDefault(t => Generated(t) && t.DeclaringType is not null) is { } machine)
            return $"{machine.DeclaringType!.Name}.{machine.Name}";
        var type = method.Method.DeclaringType;
        while (Generated(type) && type!.DeclaringType is not null) type = type.DeclaringType;
        return $"{type?.Name}.{method.Method.Name}";
    }
}
