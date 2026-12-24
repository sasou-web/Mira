using System.Diagnostics;
using System.Windows.Threading;
using Mira.Core;
using Mira.Desktop.Services;

namespace Mira.Desktop;

/// <summary>
/// The longest the interface's thread was held by one operation while this is on, and what it ran (named as the frame
/// probe names it, <see cref="DispatcherWork"/>), with its calls into mpv, which wait for mpv's core. The operation under way when it starts (the check's own) is not counted.
/// </summary>
internal sealed class HeldThread : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Stack<(DispatcherOperation Operation, long At, int Calls)> _running = new();
    private readonly List<(string Name, double Ms)> _calls = [];
    public double Longest { get; private set; }
    public string? LongestName { get; private set; }
    /// <summary>What the longest one asked mpv: how many calls, how long in all, the three slowest.</summary>
    public string? LongestCalls { get; private set; }

    public HeldThread(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        dispatcher.Hooks.OperationStarted += Started; dispatcher.Hooks.OperationCompleted += Completed; dispatcher.Hooks.OperationAborted += Aborted;
        MpvClient.Called = (name, ms) => { if (dispatcher.CheckAccess()) _calls.Add((name, ms)); };
    }
    public void Dispose() { MpvClient.Called = null; _dispatcher.Hooks.OperationStarted -= Started; _dispatcher.Hooks.OperationCompleted -= Completed; _dispatcher.Hooks.OperationAborted -= Aborted; }
    public override string ToString() => FormattableString.Invariant($"{Longest:0} ms ({LongestName ?? "nothing"}{LongestCalls})");

    private void Started(object? sender, DispatcherHookEventArgs e) => _running.Push((e.Operation, Stopwatch.GetTimestamp(), _calls.Count));
    // An operation aborted before it ran never started: only one that is running is taken off.
    private void Aborted(object? sender, DispatcherHookEventArgs e) { if (_running.Count > 0 && _running.Peek().Operation == e.Operation) Completed(sender, e); }
    private void Completed(object? sender, DispatcherHookEventArgs e)
    {
        // Operations end in the reverse order they started (a nested frame runs its own inside one).
        if (_running.Count == 0 || _running.Peek().Operation != e.Operation) return;
        var (operation, at, from) = _running.Pop();
        var ms = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
        if (ms <= Longest) return;
        (Longest, LongestName) = (ms, DispatcherWork.Describe(operation, at));
        var calls = _calls.Skip(from).ToList();
        LongestCalls = calls.Count == 0 ? null : FormattableString.Invariant($"; {calls.Count} calls to mpv, {calls.Sum(x => x.Ms):0} ms: ") + string.Join(", ", calls.OrderByDescending(x => x.Ms).Take(3).Select(x => FormattableString.Invariant($"{x.Name} {x.Ms:0}")));
    }
}
