namespace Mira.Jellyfin;

/// <summary>
/// The stretches of video « Sync automatically » aligns on (<see cref="Window"/>), and the ones already read, kept in
/// memory so that the button answers at once: read in the background when someone starts watching
/// (<see cref="SubtitlePrefetch"/>) or by an earlier press. Reading is the slow part (ffmpeg through the file: 38 s at
/// the start of an episode on the Dell's USB drive, 2026-12-06), aligning takes milliseconds. A stretch is kept for its
/// key (the title, its file and the file's date, the reference chosen: a track of the file or the audio) and serves any
/// player position it covers (<see cref="Covers"/>); a few at most, the oldest dropped. A read still running is shared:
/// the button waits for it rather than starting another.
/// </summary>
public sealed class SubtitleWindows(int keep = 6)
{
    /// <summary>The stretch read: 8 minutes, a little more before the player than after (what was just heard).</summary>
    public static readonly TimeSpan Stretch = TimeSpan.FromMinutes(8);
    /// <summary>A kept stretch serves a player at least this far inside it (so that lines on both sides are there).</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromMinutes(1.5);

    /// <summary>What was read: when people speak, one value per frame (null: nothing could be read), and from what (« track », « audio »).</summary>
    public sealed record Speech(float[]? Frames, string? Kind, float[]? Second = null);

    private sealed record Entry(string Key, TimeSpan Start, TimeSpan Length, TimeSpan Duration, Task<Speech?> Read, CancellationTokenSource? Stop)
    {
        public long Used;
    }

    private readonly List<Entry> _entries = [];
    private long _clock;

    /// <summary>The stretch read for a player at <paramref name="at"/>: <see cref="Stretch"/> around it, inside the video.</summary>
    public static (TimeSpan Start, TimeSpan Length) Window(TimeSpan at, TimeSpan duration)
    {
        if (duration <= Stretch) return (TimeSpan.Zero, duration);
        var start = at - Stretch * 0.6;
        if (start < TimeSpan.Zero) start = TimeSpan.Zero;
        if (start + Stretch > duration) start = duration - Stretch;
        return (start, Stretch);
    }

    /// <summary>A stretch kept must still serve the player this far ahead, or the next one is read (<see cref="SubtitlePrefetch"/>).</summary>
    public static readonly TimeSpan Lead = TimeSpan.FromMinutes(1);

    /// <summary>Where the player will be <see cref="Lead"/> from <paramref name="at"/>: never past the end of the video.</summary>
    public static TimeSpan Ahead(TimeSpan at, TimeSpan duration, TimeSpan lead) => at + lead > duration ? duration : at + lead;

    /// <summary>
    /// The stretch read in the background for a player at <paramref name="at"/>: the one the button would read 3 minutes
    /// later, so that it covers the player now and the next minutes (from 0:18 before it to 4:42 after it, inside the
    /// video): one read every 4 to 5 minutes watched.
    /// </summary>
    public static (TimeSpan Start, TimeSpan Length) Ahead(TimeSpan at, TimeSpan duration) =>
        Window(at + TimeSpan.FromMinutes(3) > duration ? duration : at + TimeSpan.FromMinutes(3), duration);

    /// <summary>
    /// Whether the stretch from <paramref name="start"/> serves a player at <paramref name="at"/>: at least
    /// <see cref="Margin"/> inside it on each side, except where it touches the start or the end of the video (there is
    /// nothing more to read).
    /// </summary>
    public static bool Covers(TimeSpan start, TimeSpan length, TimeSpan duration, TimeSpan at)
    {
        var end = start + length;
        var margin = length < Margin * 4 ? TimeSpan.Zero : Margin;
        var low = start <= TimeSpan.Zero ? TimeSpan.Zero : start + margin;
        var high = end >= duration ? duration : end - margin;
        return at >= low && at <= high;
    }

    /// <summary>
    /// ffmpeg's arguments for a text track of the file (stream <paramref name="stream"/>) over a stretch, up to the
    /// output's format. The end is always an output option after « -map »: as an input option (« -t » before « -i ») it
    /// does not stop a lone subtitle track, and ffmpeg read the rest of the file (34 s from the start of an episode on the
    /// Dell's USB drive, 24 s from 5:12, 2026-12-06). From inside the video, the file's own times are kept (« -copyts »:
    /// it starts at the cue before), so the end is a time (« -to »), not a length: « -t » there counted from 0:00.
    /// </summary>
    public static string[] TrackArguments(string path, int stream, TimeSpan start, TimeSpan duration) => start > TimeSpan.Zero
        ? ["-ss", Seconds(start), "-copyts", "-i", path, "-map", $"0:{stream}", "-to", Seconds(start + duration)]
        : ["-i", path, "-map", $"0:{stream}", "-t", Seconds(duration)];

    /// <summary>A time for ffmpeg, in seconds.</summary>
    public static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The key of a title's stretches: its file, the file's date, the reference read (a track's index, -1 = the audio).</summary>
    public static string Key(Guid item, string path, DateTime written, int reference) =>
        $"{item:N}|{path}|{written.Ticks}|{reference}";

    /// <summary>
    /// Whether what is kept of <paramref name="key"/> serves a player at <paramref name="at"/> now and <see cref="Lead"/>
    /// later (up to the end of the video: in its last minute, the stretch that reaches the end serves; nothing more is
    /// read): otherwise <see cref="SubtitlePrefetch"/> reads the next stretch.
    /// </summary>
    public bool Serves(string key, TimeSpan at, TimeSpan duration) =>
        Find(key, at, duration) is not null && Find(key, Ahead(at, duration, Lead), duration) is not null;

    /// <summary>The kept or running read of <paramref name="key"/> that covers <paramref name="at"/>, with its start; null when none.</summary>
    public (Task<Speech?> Read, TimeSpan Start)? Find(string key, TimeSpan at, TimeSpan duration)
    {
        lock (_entries)
        {
            var entry = _entries.FirstOrDefault(e => e.Key == key && e.Duration == duration && Covers(e.Start, e.Length, duration, at));
            if (entry is null) return null;
            entry.Used = ++_clock;
            return (entry.Read, entry.Start);
        }
    }

    /// <summary>
    /// Starts <paramref name="read"/> for this stretch and keeps it, shared with whoever asks for it meanwhile; a read
    /// that gave nothing (failed, stopped) is forgotten. <paramref name="stop"/>: a background read, stopped by
    /// <see cref="StopBackground"/> when the button needs another stretch.
    /// </summary>
    public Task<Speech?> Add(string key, TimeSpan start, TimeSpan length, TimeSpan duration, Func<Task<Speech?>> read, CancellationTokenSource? stop = null)
    {
        var done = new TaskCompletionSource<Speech?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entry = new Entry(key, start, length, duration, done.Task, stop);
        lock (_entries)
        {
            _entries.RemoveAll(e => e.Key == key && e.Start == start && e.Duration == duration);
            entry.Used = ++_clock;
            _entries.Add(entry);
            // The oldest finished ones go first; a read still running is never dropped (someone may be waiting for it).
            while (_entries.Count > keep && _entries.Where(e => e.Read.IsCompleted).MinBy(e => e.Used) is { } oldest) _entries.Remove(oldest);
        }
        _ = RunAsync();
        return done.Task;

        async Task RunAsync()
        {
            Speech? speech = null;
            try { speech = await read().ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { done.TrySetException(ex); Forget(entry); return; }
            if (speech?.Frames is null) Forget(entry);
            done.TrySetResult(speech);
        }
    }

    /// <summary>Stops the background reads still running (the button needs ffmpeg for another stretch).</summary>
    public void StopBackground()
    {
        List<CancellationTokenSource> stops;
        lock (_entries) stops = _entries.Where(e => e.Stop is not null && !e.Read.IsCompleted).Select(e => e.Stop!).ToList();
        foreach (var stop in stops)
        {
            try { stop.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }

    /// <summary>How many stretches are kept or being read.</summary>
    public int Count { get { lock (_entries) return _entries.Count; } }

    private void Forget(Entry entry)
    {
        lock (_entries) _entries.Remove(entry);
    }
}
