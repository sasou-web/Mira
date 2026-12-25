using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace Mira.Desktop.Services;

/// <summary>
/// WPF gives a frame drawn within the same refresh as the one before to its render thread only « after the next vsync »,
/// timed by a DispatcherTimer (MediaContext.CommitChannelAfterNextVSync): 1 to 5 ms asked at 240 Hz, but Windows' SetTimer
/// never waits less than 10 ms and WPF counts in ticks of 15.6 ms. The frame then misses two refreshes or more, with
/// nothing on the thread. Here: how long each of these waits really lasted (<see cref="Waits"/>), and, asked for, the wait
/// ended on time by a high-resolution timer (<see cref="Hurry"/>). WPF's private state, read by reflection: without it, nothing.
/// </summary>
internal sealed class FramePace
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly Action<object?, EventArgs> _expired;
    private readonly int _message;
    private long _armed;
    /// <summary>Waits ended since the last look, and how late (ms) they ended together.</summary>
    public int Waits { get; private set; }
    public double LateMs { get; private set; }
    public (int Waits, double LateMs) Take() { var taken = (Waits, LateMs); (Waits, LateMs) = (0, 0); return taken; }

    private FramePace(Dispatcher dispatcher, DispatcherTimer timer, Action<object?, EventArgs> expired)
    {
        (_dispatcher, _timer, _expired) = (dispatcher, timer, expired); _message = RegisterWindowMessage("MilChannelNotify");
        timer.Tick += (_, _) => Count();
    }
    public static FramePace? Of(Dispatcher dispatcher)
    {
        var type = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext");
        var context = type?.GetMethod("From", BindingFlags.Static | BindingFlags.NonPublic, [typeof(Dispatcher)])?.Invoke(null, [dispatcher]);
        if (type?.GetField("_estimatedNextVSyncTimer", Hidden)?.GetValue(context) is not DispatcherTimer timer) return null;
        if (type.GetMethod("EstimatedNextVSyncTimeExpired", Hidden) is not { } method) return null;
        return new FramePace(dispatcher, timer, method.CreateDelegate<Action<object?, EventArgs>>(context));
    }
    private void Count()
    {
        // Ticks of QueryPerformanceCounter in 100 ns, as WPF's own CurrentTicks; still ahead: it only starts its timer again.
        if (_timer.Tag is not long due || Now - due is var late && late < 0) return;
        Waits++; LateMs += late / 1e4;
    }
    private static long Now => (long)(Stopwatch.GetTimestamp() * (1e7 / Stopwatch.Frequency));

    /// <summary>From now on, each of these waits ends on time.</summary>
    public void Hurry()
    {
        var wake = new AutoResetEvent(false); long due = 0;
        var thread = new Thread(() =>
        {
            using var clock = new EventWaitHandle(false, EventResetMode.AutoReset);
            clock.SafeWaitHandle = new SafeWaitHandle(CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x1F0003), true);
            while (wake.WaitOne())
            {
                var left = Interlocked.Read(ref due) - Now;
                if (left > 0) { var relative = -left; SetWaitableTimer(clock.SafeWaitHandle, ref relative, 0, IntPtr.Zero, IntPtr.Zero, false); clock.WaitOne(50); }
                _dispatcher.BeginInvoke(DispatcherPriority.Send, Expire);
            }
        }) { IsBackground = true, Name = "Mira frame pace", Priority = ThreadPriority.AboveNormal };
        thread.Start();
        void Look()
        {
            if (!_timer.IsEnabled || _timer.Tag is not long at || at == _armed) return;
            _armed = at; Interlocked.Exchange(ref due, at); wake.Set();
        }
        void Expire()
        {
            if (!_timer.IsEnabled || _timer.Tag is not long at || at != _armed) return;
            if (at > Now) { Interlocked.Exchange(ref due, at); wake.Set(); return; }
            Count(); _expired(_timer, EventArgs.Empty);
        }
        // Started at the end of a frame, or as the render thread says it has presented (a message of its own window).
        _dispatcher.Hooks.OperationCompleted += (_, _) => Look();
        ComponentDispatcher.ThreadFilterMessage += (ref MSG msg, ref bool handled) => { if (msg.message == _message) _dispatcher.BeginInvoke(DispatcherPriority.Send, Look); };
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWaitableTimerEx(IntPtr security, string? name, uint flags, uint access);
    [DllImport("kernel32.dll")] private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period, IntPtr routine, IntPtr argument, bool resume);
}
