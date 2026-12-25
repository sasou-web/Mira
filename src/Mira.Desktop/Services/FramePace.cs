using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace Mira.Desktop.Services;

/// <summary>
/// Frames shown at a fast screen's rate. WPF gives its render thread one frame per refresh: one ready within the same refresh
/// as the frame before waits for « the next vsync » (MediaContext.CommitChannelAfterNextVSync), 1 to 5 ms at 240 Hz. But that
/// wait is a DispatcherTimer: Windows' SetTimer never waits less than 10 ms, and WPF counts it in ticks of 15.6 ms. Two or
/// three refreshes went by with nothing to do on the thread (a 4K screen at 240 Hz, 2026-12-25: 4 refreshes in 10 without a
/// new picture during a scroll; at 60 Hz the wait is nearly lost in the refresh). Here a high-resolution timer ends each of
/// these waits when WPF asked, through WPF's own handler, which checks the time itself. WPF's state is private, read by
/// reflection: without it (another .NET), WPF's timer stays alone, as before; --smooth-check and a test then fail.
/// MIRA_FRAME_PACE=off leaves WPF alone, to compare.
/// </summary>
internal sealed class FramePace
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    /// <summary>The window's, once started (null: WPF's state not found, nothing done).</summary>
    public static FramePace? Current { get; private set; }
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly Action<object?, EventArgs> _expired;
    /// <summary>The wait our timer is set for, and the last one counted (the time WPF asked for, in 100 ns).</summary>
    private long _armed, _counted;
    /// <summary>Waits end on time (false: WPF's timer alone).</summary>
    public bool Running { get; private set; }

    private FramePace(Dispatcher dispatcher, DispatcherTimer timer, Action<object?, EventArgs> expired)
    {
        (_dispatcher, _timer, _expired) = (dispatcher, timer, expired);
        timer.Tick += (_, _) => Count();
    }
    /// <summary>From now on, this thread's frames leave on time.</summary>
    public static void Start(Dispatcher dispatcher)
    {
        if (Current is not null) return;
        Current = Find(dispatcher);
        if (Environment.GetEnvironmentVariable("MIRA_FRAME_PACE") != "off") Current?.Run();
    }
    /// <summary>WPF's wait on this thread, null when this WPF has none that we know.</summary>
    internal static FramePace? Find(Dispatcher dispatcher)
    {
        try
        {
            var type = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext");
            var context = type?.GetMethod("From", BindingFlags.Static | BindingFlags.NonPublic, [typeof(Dispatcher)])?.Invoke(null, [dispatcher]);
            if (context is null || type?.GetField("_estimatedNextVSyncTimer", Hidden)?.GetValue(context) is not DispatcherTimer timer) return null;
            return type.GetMethod("EstimatedNextVSyncTimeExpired", Hidden) is { } method ? new FramePace(dispatcher, timer, method.CreateDelegate<Action<object?, EventArgs>>(context)) : null;
        }
        catch (Exception ex) when (ex is TargetInvocationException or ArgumentException or MemberAccessException or AmbiguousMatchException) { return null; }
    }

    /// <summary>Waits ended since the last look, and how late (ms) they ended together (--smooth-check).</summary>
    public (int Waits, double LateMs) Take() { var taken = (_waits, _lateMs); (_waits, _lateMs) = (0, 0); return taken; }
    private int _waits;
    private double _lateMs;
    private void Count()
    {
        // Ended early, WPF only starts its timer again; without a rate yet (17 ms asked), the time is an old one.
        if (_timer.Tag is not long due || due == _counted || Now - due is var late && late < 0) return;
        _counted = due; _waits++; _lateMs += late / 1e4;
    }
    /// <summary>WPF's own clock (MediaContext.CurrentTicks).</summary>
    private static long Now => (long)(Stopwatch.GetTimestamp() * (1e7 / Stopwatch.Frequency));

    private void Run()
    {
        // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, Windows 10 1803 and later.
        var handle = CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x1F0003);
        if (handle == IntPtr.Zero) return;
        var clock = new EventWaitHandle(false, EventResetMode.AutoReset); clock.SafeWaitHandle.Dispose(); clock.SafeWaitHandle = new SafeWaitHandle(handle, true);
        var wake = new AutoResetEvent(false); long due = 0;
        var thread = new Thread(() =>
        {
            while (wake.WaitOne() && !_dispatcher.HasShutdownStarted)
            {
                var left = Interlocked.Read(ref due) - Now;
                // WPF asks for one refresh at most: 50 ms is a slower screen than any.
                if (left > 0) { left = -left; if (SetWaitableTimer(clock.SafeWaitHandle, ref left, 0, IntPtr.Zero, IntPtr.Zero, false)) clock.WaitOne(50); }
                _dispatcher.BeginInvoke(DispatcherPriority.Send, Expire);
            }
            clock.Dispose();
        })
        { IsBackground = true, Name = "Mira frame pace", Priority = ThreadPriority.AboveNormal };
        thread.Start();
        void Arm(long at) { _armed = at; Interlocked.Exchange(ref due, at); wake.Set(); }
        void Look() { if (_timer.IsEnabled && _timer.Tag is long at && at != _armed) Arm(at); }
        void Expire()
        {
            // Ended meanwhile by WPF itself (its timer, a presentation), or another wait since.
            if (!_timer.IsEnabled || _timer.Tag is not long at || at != _armed) return;
            if (at > Now) { Arm(at); return; }
            Count(); _expired(_timer, EventArgs.Empty);
        }
        // A wait starts at the end of a frame's operation, or as the render thread says it presented one: a message of WPF's
        // own window, looked at once it is handled.
        _dispatcher.Hooks.OperationCompleted += (_, _) => Look();
        var presented = RegisterWindowMessage("MilChannelNotify");
        ComponentDispatcher.ThreadFilterMessage += (ref MSG message, ref bool _) => { if (message.message == presented) _dispatcher.BeginInvoke(DispatcherPriority.Send, Look); };
        _dispatcher.ShutdownStarted += (_, _) => wake.Set();
        Running = true;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWaitableTimerEx(IntPtr security, string? name, uint flags, uint access);
    [DllImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period, IntPtr routine, IntPtr argument, [MarshalAs(UnmanagedType.Bool)] bool resume);
}
