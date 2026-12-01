using System.Diagnostics;

namespace Mira.Core;

/// <summary>
/// Watches the interface's thread from a thread of its own: a small call posted to it every second must run. When none
/// has run for <see cref="Frozen"/> (when Windows writes « Not responding » in the title), the freeze goes into errors.log
/// once it ends, with what held it (a call into mpv: <see cref="MpvClient.NativeCall"/>), and a long one is remembered for
/// the next start (<see cref="ErrorLog.Remember"/>), even when the person ends Mira before it comes back. Nothing else is
/// written: no title, no address. The machine asleep is not a freeze: a watchdog that itself slept far beyond its second
/// starts over.
/// </summary>
public sealed class InterfaceWatchdog : IDisposable
{
    public static readonly TimeSpan Frozen = TimeSpan.FromSeconds(5), Remembered = TimeSpan.FromSeconds(15);
    private readonly string _directory;
    private readonly Action<Action> _post;
    private readonly Func<string?> _where;
    private readonly Func<string?> _doing;
    private readonly TimeSpan _tick, _frozen, _remembered;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _stop = new();
    private long _answered = Stopwatch.GetTimestamp();
    private int _pending;

    /// <param name="post">Runs an action on the interface's thread, soon, ahead of ordinary work.</param>
    /// <param name="where">The call that may hold the thread (mpv's), read from the watchdog's thread.</param>
    /// <param name="doing">What the app is about (« playing »), read from the watchdog's thread: a plain word, never a title.</param>
    public InterfaceWatchdog(string directory, Action<Action> post, Func<string?> where, Func<string?> doing, TimeSpan? tick = null, TimeSpan? frozen = null, TimeSpan? remembered = null)
    {
        _directory = directory; _post = post; _where = where; _doing = doing;
        _tick = tick ?? TimeSpan.FromSeconds(1); _frozen = frozen ?? Frozen; _remembered = remembered ?? Remembered;
        _thread = new Thread(Watch) { IsBackground = true, Name = "Mira interface watchdog", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private void Watch()
    {
        var last = Stopwatch.GetTimestamp();
        long? since = null; string? held = null; var remembered = false;
        while (!_stop.Wait(_tick))
        {
            var now = Stopwatch.GetTimestamp();
            // Asleep, or the whole machine stalled: nothing to say about the interface. It is asked afresh.
            if (Stopwatch.GetElapsedTime(last, now) > _tick * 4 + TimeSpan.FromSeconds(2))
            { last = now; since = null; held = null; remembered = false; Interlocked.Exchange(ref _answered, now); Interlocked.Exchange(ref _pending, 0); continue; }
            last = now;
            if (Interlocked.CompareExchange(ref _pending, 1, 0) == 0)
                try { _post(() => { Interlocked.Exchange(ref _answered, Stopwatch.GetTimestamp()); Interlocked.Exchange(ref _pending, 0); }); }
                catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException) { return; }
            var silent = Stopwatch.GetElapsedTime(Interlocked.Read(ref _answered), now);
            if (Volatile.Read(ref _pending) == 1 && silent >= _frozen)
            {
                since ??= Interlocked.Read(ref _answered);
                // The first call into mpv seen holding it is the one named: a freeze in mpv stays in the same call.
                held ??= _where();
                if (!remembered && silent >= _remembered)
                {
                    remembered = true;
                    ErrorLog.Note(_directory, Said("still not answering after", silent, held));
                    ErrorLog.Remember(_directory, ErrorLog.Trouble.Froze);
                }
            }
            else if (since is { } start)
            {
                ErrorLog.Note(_directory, Said("did not answer for", Stopwatch.GetElapsedTime(start, Interlocked.Read(ref _answered)), held));
                since = null; held = null; remembered = false;
            }
        }
    }

    private string Said(string what, TimeSpan time, string? held) =>
        $"Freeze: the window {what} {time.TotalSeconds:0} s" + (_doing() is { } doing ? ", " + doing : "") + (held is null ? ", outside mpv" : ", in mpv " + held);

    public void Dispose() { _stop.Set(); _thread.Join(TimeSpan.FromSeconds(2)); }
}
