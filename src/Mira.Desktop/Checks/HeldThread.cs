using System.Diagnostics;
using System.Windows.Threading;
using Mira.Desktop.Services;

namespace Mira.Desktop;

/// <summary>
/// The longest the interface's thread was held by one operation while this is on, and what it ran (named as the frame
/// probe names it, <see cref="DispatcherWork"/>). The operation under way when it starts (the check's own) is not counted.
/// </summary>
internal sealed class HeldThread : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Stack<(DispatcherOperation Operation, long At)> _running = new();
    public double Longest { get; private set; }
    public string? LongestName { get; private set; }

    public HeldThread(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        dispatcher.Hooks.OperationStarted += Started; dispatcher.Hooks.OperationCompleted += Completed; dispatcher.Hooks.OperationAborted += Aborted;
    }
    public void Dispose() { _dispatcher.Hooks.OperationStarted -= Started; _dispatcher.Hooks.OperationCompleted -= Completed; _dispatcher.Hooks.OperationAborted -= Aborted; }
    public override string ToString() => FormattableString.Invariant($"{Longest:0} ms ({LongestName ?? "nothing"})");

    private void Started(object? sender, DispatcherHookEventArgs e) => _running.Push((e.Operation, Stopwatch.GetTimestamp()));
    // An operation aborted before it ran never started: only one that is running is taken off.
    private void Aborted(object? sender, DispatcherHookEventArgs e) { if (_running.Count > 0 && _running.Peek().Operation == e.Operation) Completed(sender, e); }
    private void Completed(object? sender, DispatcherHookEventArgs e)
    {
        // Operations end in the reverse order they started (a nested frame runs its own inside one).
        if (_running.Count == 0 || _running.Peek().Operation != e.Operation) return;
        var (operation, at) = _running.Pop();
        var ms = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
        if (ms > Longest) (Longest, LongestName) = (ms, DispatcherWork.Describe(operation, at));
    }
}
