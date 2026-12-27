using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Mira.Jellyfin.LivePlay;

/// <summary>What <see cref="LiveStream"/> runs and where it writes; <paramref name="Command"/>: ffmpeg's arguments to convert from a segment, each text subtitle to its file.</summary>
public sealed record LiveWorks(string Ffmpeg, string Folder, LivePlan Plan, LiveMedia Media, double[] Starts, LiveTools Tools,
    Func<LiveTools, int, IReadOnlyDictionary<int, string>, List<string>> Command, ILogger? Log = null);

/// <summary>
/// One device watching a video still arriving, as HLS: ffmpeg converts it from where the device is and a little ahead,
/// each segment written to a file as soon as it is whole, taken away once well behind. A segment asked for is waited
/// for while the conversion is about to reach it; otherwise the conversion starts again from there (a seek).
/// A segment starts with a picture: one that the film has no picture for (a still image, a broken recording) would never
/// come, however often it is asked. A conversion that meets such a hole starts again at a fixed rate, which fills it;
/// a copy can't, and says so (<see cref="Over"/>) once one of these is asked: the app then asks a conversion.
/// </summary>
public sealed class LiveStream : IDisposable
{
    /// <summary>Converted ahead of the last segment asked, and kept behind it, in seconds of the film.</summary>
    public const double Ahead = 90, Behind = 60;
    /// <summary>Nor more than this ahead (a 4K disc is 10 MB a second), as long as two segments are.</summary>
    private const long AheadBytes = 600L << 20;
    /// <summary>A segment this many after the one being made is waited for; further, the conversion starts again there.</summary>
    private const int Reach = 4;
    private static readonly TimeSpan Written = TimeSpan.FromMilliseconds(300);
    /// <summary>Runs in a row that gave nothing: the video can't be sent this way.</summary>
    private const int MaxFailures = 3;

    private readonly LiveWorks _works;
    private readonly object _gate = new();
    /// <summary>The size of each segment on the disk; 0: not made, or taken away.</summary>
    private readonly long[] _sizes;
    /// <summary>When each segment was made, kept once it is taken away: its subtitles are known.</summary>
    private readonly DateTime?[] _made;
    /// <summary>The segments no picture starts, whatever is done.</summary>
    private readonly bool[] _never;
    private readonly Dictionary<int, LiveCues> _cues;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private LiveTools _tools;
    private byte[]? _start;
    private Run? _run;
    private int _wanted;
    private int _failures;
    private int _runs;
    private bool _over;

    public LiveStream(LiveWorks works)
    {
        ArgumentNullException.ThrowIfNull(works);
        _works = works;
        _tools = works.Tools;
        _sizes = new long[works.Starts.Length];
        _made = new DateTime?[works.Starts.Length];
        _never = new bool[works.Starts.Length];
        _cues = works.Plan.Subtitles.ToDictionary(x => x.Index, _ => new LiveCues());
        Directory.CreateDirectory(works.Folder);
    }

    public LiveWorks Works => _works;
    /// <summary>Nothing more comes of it: closed, or ffmpeg failed each time.</summary>
    public bool Over { get { lock (_gate) return _over || _failures >= MaxFailures; } }
    public bool Running { get { lock (_gate) return _run is { Ended: false }; } }
    /// <summary>Where the app said it starts (<see cref="Prepare"/>).</summary>
    public double From { get; private set; }
    /// <summary>How many times ffmpeg was started, for the tests.</summary>
    public int Runs { get { lock (_gate) return _runs; } }

    /// <summary>Converts from a time of the film before anything asks for it: the first segment is there sooner.</summary>
    public void Prepare(double from)
    {
        lock (_gate)
        {
            From = from;
            if (_over || _run is not null) return;
            _wanted = LivePlaylists.At(_works.Starts, from);
            Begin(_wanted);
        }
    }

    /// <summary>The first part of the video (« init.mp4 »); null when nothing comes of it.</summary>
    public async Task<byte[]?> StartAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task changed;
            lock (_gate)
            {
                if (_start is not null) return _start;
                if (_over || _failures >= MaxFailures) return null;
                if (_run is not { Ended: false }) Begin(_wanted);
                changed = _changed.Task;
            }

            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The file of a segment, once whole; null when nothing comes of it.</summary>
    public async Task<string?> SegmentAsync(int index, CancellationToken cancellationToken)
    {
        if (index < 0 || index >= _sizes.Length) return null;
        lock (_gate) _wanted = index;
        Pulse();
        while (true)
        {
            Task changed;
            lock (_gate)
            {
                if (_sizes[index] > 0) return PathOf(index);
                if (_never[index]) _failures = MaxFailures;
                if (_over || _failures >= MaxFailures || _run is { Ended: true, Whole: true } && index >= _run.At) return null;
                // The last one asked decides where the conversion is: one asked before it, still waiting (Apple's player
                // drops it a moment after a seek), never takes it back.
                if (_wanted == index && !(_run is { Ended: false } run && index >= run.At && index <= run.At + Reach)) Begin(index);
                changed = _changed.Task;
            }

            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A segment of a text subtitle, once the video is made that far; what is known of it after <paramref name="patience"/> (a
    /// subtitle never holds the picture back for long); null when there is no such subtitle.
    /// </summary>
    public async Task<string?> SubtitleAsync(int track, int index, TimeSpan patience, CancellationToken cancellationToken)
    {
        if (index < 0 || index >= _sizes.Length || !_cues.TryGetValue(track, out var cues)) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(patience);
        try
        {
            while (true)
            {
                Task changed;
                lock (_gate)
                {
                    if (_made[index] is not null || Over) break;
                    changed = _changed.Task;
                }

                await changed.WaitAsync(limit.Token).ConfigureAwait(false);
            }

            // ffmpeg writes the lines a moment after the video beside them.
            DateTime? made;
            lock (_gate) made = _made[index];
            if (made is { } at && at + Written - DateTime.UtcNow is { Ticks: > 0 } left) await Task.Delay(left < Written ? left : Written, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Long enough: what is known.
        }

        Run? run;
        lock (_gate) run = _run;
        if (run is not null) await ReadAsync(run, track).ConfigureAwait(false);
        return cues.Segment(_works.Starts[index], LivePlaylists.End(_works.Starts, _works.Media.Duration, index));
    }

    /// <summary>Stops converting (nobody asks any more); what is made stays, a segment asked for starts it again.</summary>
    public void Rest()
    {
        lock (_gate) Halt();
    }

    /// <summary>What is made taken off the disk too.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            Halt();
            for (var i = 0; i < _sizes.Length; i++) Remove(i);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _over = true;
            Halt();
        }

        Pulse();
        try { Directory.Delete(_works.Folder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Still read: swept at the next start. */ }
    }

    // ───────── The conversion

    private sealed class Run(int number, int from)
    {
        public int Number { get; } = number;
        /// <summary>The segment being made; those before it, from where the run started, are whole.</summary>
        public int At { get; set; } = from;
        public CancellationTokenSource Stop { get; } = new();
        public bool Ended { get; set; }
        /// <summary>ffmpeg reached the end of the film.</summary>
        public bool Whole { get; set; }
        /// <summary>It gave a whole segment: it works, what stopped it is something else.</summary>
        public bool Gave { get; set; }
        public Dictionary<int, string> Subtitles { get; } = [];
    }

    private void Begin(int index)
    {
        Halt();
        var run = new Run(++_runs, index);
        _run = run;
        foreach (var track in _cues.Keys) run.Subtitles[track] = Path.Combine(_works.Folder, $"run{run.Number}-{track}.vtt");
        _ = Task.Run(() => ConvertAsync(run, index));
    }

    private void Halt()
    {
        if (_run is not { Ended: false } run) return;
        run.Ended = true;
        run.Stop.Cancel();
    }

    private async Task ConvertAsync(Run run, int from)
    {
        var stop = run.Stop.Token;
        LiveTools tools;
        lock (_gate) tools = _tools;
        using var process = new Process { StartInfo = LiveCommand.Start(_works.Ffmpeg, _works.Command(tools, from, run.Subtitles), _works.Folder) };
        var errors = "";
        Stream? file = null;
        var (writing, due, hole) = (-1, from, false);
        byte[]? start = null;
        // Its own: a run stopped a moment ago may still be closing the same segment.
        var part = Path.Combine(_works.Folder, $"run{run.Number}.part");
        try
        {
            process.Start();
            using var kill = stop.Register(() => Kill(process));
            var said = TailAsync(process.StandardError, stop);
            await LiveFragments.ReadAsync(process.StandardOutput.BaseStream, bytes =>
            {
                start = bytes.ToArray();
                return ValueTask.CompletedTask;
            }, async fragment =>
            {
                var index = LivePlaylists.At(_works.Starts, fragment.Start);
                // A copy starts at the keyframe before the one asked.
                if (index < from) return null;
                // The fragment lasts until the next one: the hole is seen before its first segment is given, too long.
                var next = LivePlaylists.At(_works.Starts, fragment.End);
                if (Misses(due, index) || Misses(index + 1, next))
                {
                    hole = true;
                    throw new InvalidDataException($"no picture between {fragment.Start:0.0} and {fragment.End:0.0} s");
                }

                due = Math.Max(due, Math.Max(index, next));
                // Given with the first segment: until then, the conversion may start again another way.
                lock (_gate) (_start, start) = (_start ?? start, null);
                Pulse();
                if (index != writing)
                {
                    await CloseAsync(true).ConfigureAwait(false);
                    await RoomAsync(run, index, stop).ConfigureAwait(false);
                    stop.ThrowIfCancellationRequested();
                    file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.Asynchronous);
                    writing = index;
                    lock (_gate) run.At = Math.Max(run.At, index);
                }

                return file;
            }, async fragment =>
            {
                if (writing < 0) return;
                // The next keyframe starts the next segment: this one is whole, without waiting for it to arrive.
                if (fragment.End >= LivePlaylists.End(_works.Starts, _works.Media.Duration, writing) - 0.05 && writing + 1 < _works.Starts.Length) await CloseAsync(true).ConfigureAwait(false);
            }, stop).ConfigureAwait(false);
            errors = await said.ConfigureAwait(false);
            await process.WaitForExitAsync(stop).ConfigureAwait(false);
            // Its end reached: the last segment is whole. Cut short otherwise (the download went silent, a crash): made again when asked.
            var whole = process.ExitCode == 0 && writing >= _works.Starts.Length - 2;
            await CloseAsync(whole).ConfigureAwait(false);
            lock (_gate) run.Whole = whole;
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or InvalidDataException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or InvalidOperationException)
        {
            if (!stop.IsCancellationRequested) errors = e.Message + " " + errors;
            Kill(process);
            await CloseAsync(false).ConfigureAwait(false);
        }

        // ffmpeg is gone: its last lines are written.
        foreach (var track in run.Subtitles.Keys) await ReadAsync(run, track).ConfigureAwait(false);
        lock (_gate)
        {
            if (hole) _works.Log?.LogInformation("Mira: a video still arriving is converted again, another way: {Reason}", errors.Trim());
            else if (!stop.IsCancellationRequested && !run.Whole)
            {
                _works.Log?.LogWarning("Mira: the conversion of a video still arriving stopped: {Error}", errors.Trim());
                if (run.Gave) _failures = 0;
                else if (_tools.Encoder != "libx264" && !_works.Plan.CopiesVideo) _tools = _tools with { Encoder = "libx264" };
                else _failures++;
            }

            run.Ended = true;
        }

        run.Stop.Cancel();
        foreach (var path in run.Subtitles.Values.Append(part)) Delete(path);
        Pulse();

        // Segments passed without a picture; true: the conversion starts again, a way that makes them.
        bool Misses(int first, int end)
        {
            if (first >= end) return false;
            lock (_gate)
            {
                if (!_works.Plan.CopiesVideo && !tools.Steady)
                {
                    _tools = _tools with { Steady = true };
                    return true;
                }

                // A graphics card's encoder that doesn't cut where it is told (Intel's, before « -forced_idr »).
                if (!_works.Plan.CopiesVideo && tools.Encoder != "libx264" && _start is null)
                {
                    _tools = _tools with { Encoder = "libx264" };
                    return true;
                }

                for (var i = first; i < end; i++) _never[i] = true;
                return false;
            }
        }

        async Task CloseAsync(bool whole)
        {
            if (file is null) return;
            var (stream, index) = (file, writing);
            (file, writing) = (null, -1);
            var size = stream.Length;
            await stream.DisposeAsync().ConfigureAwait(false);
            if (!whole || size == 0) return;
            lock (_gate)
            {
                if (run.Ended) return;
                Remove(index);
                File.Move(part, PathOf(index), true);
                _sizes[index] = size;
                _made[index] = DateTime.UtcNow;
                run.At = Math.Max(run.At, index + 1);
                run.Gave = true;
                _failures = 0;
                Sweep();
            }

            Pulse();
        }
    }

    /// <summary>Waits until a segment is close enough to where the device is: ffmpeg, no longer read, waits too.</summary>
    private async Task RoomAsync(Run run, int index, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            Task changed;
            lock (_gate)
            {
                long ahead = 0;
                for (var i = _wanted + 1; i < index; i++) ahead += _sizes[i];
                var near = _works.Starts[index] - _works.Starts[Math.Min(_wanted, index)];
                if (index <= _wanted + 2 || near <= Ahead && ahead < AheadBytes) return;
                changed = _changed.Task;
            }

            await changed.WaitAsync(stop).ConfigureAwait(false);
        }
    }

    /// <summary>The lines of a text subtitle written so far.</summary>
    private async Task ReadAsync(Run run, int track)
    {
        try
        {
            using var stream = new FileStream(run.Subtitles[track], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            _cues[track].Add(await reader.ReadToEndAsync().ConfigureAwait(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Not written yet, or gone with its run. */ }
    }

    /// <summary>Takes away the segments well behind, and those left from another place in the film.</summary>
    private void Sweep()
    {
        var at = _works.Starts[_wanted];
        for (var i = 0; i < _sizes.Length; i++)
            if (_sizes[i] > 0 && (_works.Starts[i] < at - Behind && i < _wanted - 1 || _works.Starts[i] > at + Ahead * 2)) Remove(i);
    }

    private void Remove(int index)
    {
        if (_sizes[index] <= 0) return;
        _sizes[index] = 0;
        Delete(PathOf(index));
    }

    private string PathOf(int index) => Path.Combine(_works.Folder, index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".m4s");

    private void Pulse()
    {
        TaskCompletionSource changed;
        lock (_gate) (changed, _changed) = (_changed, new(TaskCreationOptions.RunContinuationsAsynchronously));
        changed.TrySetResult();
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Still read: gone with the folder. */ }
    }

    private static void Kill(Process process)
    {
        try { process.Kill(true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { /* Gone already. */ }
    }

    /// <summary>The last words of ffmpeg, for Jellyfin's log; the address it reads (a secret of this server) left out.</summary>
    private static async Task<string> TailAsync(StreamReader from, CancellationToken stop)
    {
        var tail = "";
        var buffer = new char[1024];
        try
        {
            int read;
            while ((read = await from.ReadAsync(buffer.AsMemory(), stop).ConfigureAwait(false)) > 0)
            {
                tail += new string(buffer, 0, read);
                if (tail.Length > 1500) tail = tail[^1500..];
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException) { /* Stopped. */ }
        return System.Text.RegularExpressions.Regex.Replace(tail, @"https?://\S+", "…");
    }
}
