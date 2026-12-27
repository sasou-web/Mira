using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mira.Core;

namespace Mira.Jellyfin;

/// <summary>
/// A title waiting for subtitles in one language: when it arrived, when it is tried next, how many tries so far.
/// Backlog: a title that was already in the library, asked for once (« Chercher aussi pour ce qui est déjà là »).
/// </summary>
public sealed record SubtitleWait(string ItemId, string Language, DateTimeOffset FirstSeen, DateTimeOffset Next, int Attempts, bool Backlog = false);

/// <summary>
/// The titles « Sous-titres automatiques » still looks for, one entry per title and language, kept in one file beside
/// the plugins' settings (Mira.subtitles-queue.json) so a restart of Jellyfin loses nothing. A new title is tried
/// <see cref="FirstDelay"/> after it arrives (Jellyfin has read its streams by then), then again after each delay of
/// <see cref="Delays"/> (subtitles of a new episode often come within hours or days), then every week, until
/// <see cref="GiveUpAfter"/> after it arrived. A library larger than <see cref="Keep"/> comes in by parts: what does not
/// fit yet is kept aside, in a file of its own (Mira.subtitles-queue-later.json). Free of Jellyfin, for the tests.
/// </summary>
public sealed class SubtitleQueue
{
    public static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan[] Delays = [TimeSpan.FromHours(1), TimeSpan.FromHours(6), TimeSpan.FromDays(1), TimeSpan.FromDays(3), TimeSpan.FromDays(7)];
    public static readonly TimeSpan Week = TimeSpan.FromDays(7);
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(30);
    /// <summary>
    /// The titles that wait their turn, at most: their file is written again at each search. Beyond, those of the backlog go
    /// aside until there is room (<see cref="_later"/>); with none of them, the oldest gives way.
    /// </summary>
    public const int Keep = 5000;
    /// <summary>How many titles of the backlog go aside at once when a new one finds the queue full: not a file written for each.</summary>
    private const int Aside = 500;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly object _gate = new();
    private readonly string? _file, _laterFile;
    private readonly Func<DateTimeOffset> _now;
    private List<SubtitleWait> _waits = [];
    /// <summary>The rest of the backlog, in its order: comes in when half of what came before is through (<see cref="Refill"/>).</summary>
    private readonly List<(string ItemId, string Language)> _later = [];
    // While held (Hold), changes are written once, when released or flushed, not each one.
    private int _held;
    private bool _dirty;

    public SubtitleQueue(string? file, Func<DateTimeOffset>? now = null)
    {
        _file = file;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        // Held by another program: thrown, so that nothing is kept nor written (ServerFile).
        if (ServerFile.Read(file) is { } text)
        {
            try { _waits = JsonSerializer.Deserialize<List<SubtitleWait>>(text, Json) ?? []; }
            catch (JsonException) { _waits = []; }
            _waits.RemoveAll(x => string.IsNullOrEmpty(x?.ItemId) || string.IsNullOrEmpty(x.Language));
        }

        if (file is null) return;
        _laterFile = Path.ChangeExtension(file, null) + "-later.json";
        if (ServerFile.Read(_laterFile) is not { } later) return;
        try
        {
            // Stopped between the two files, a title may be in both: it waits its turn already.
            var known = _waits.Select(x => (x.ItemId, x.Language)).ToHashSet();
            foreach (var line in JsonSerializer.Deserialize<List<string>>(later, Json) ?? [])
                if (line?.Split(' ') is [var language, var itemId] && known.Add((itemId, language))) _later.Add((itemId, language));
        }
        catch (JsonException) { }
    }

    public int Count
    {
        get { lock (_gate) return _waits.Count + _later.Count; }
    }

    /// <summary>The next try after <paramref name="attempts"/> tries (the last one now), or null when it is time to give up.</summary>
    public static DateTimeOffset? NextAttempt(DateTimeOffset firstSeen, int attempts, DateTimeOffset now)
    {
        var next = now + (attempts >= 1 && attempts <= Delays.Length ? Delays[attempts - 1] : Week);
        return next - firstSeen > GiveUpAfter ? null : next;
    }

    /// <summary>
    /// A title that arrived, for one language; a title already waiting for it keeps its place. Backlog: asked for once
    /// only, as the title of the backlog it is another version of.
    /// </summary>
    public void Add(string itemId, string language, bool backlog = false)
    {
        lock (_gate)
        {
            if (_waits.Any(x => x.ItemId == itemId && x.Language == language)) return;
            var aside = _later.IndexOf((itemId, language));
            if (aside >= 0 && backlog) return;
            // It arrives again: a new title, no longer one of the backlog. Its line in the file goes with the next change.
            if (aside >= 0) _later.RemoveAt(aside);
            var now = _now();
            _waits.Add(new SubtitleWait(itemId, language, now, now + FirstDelay, 0, backlog));
            if (_waits.Count <= Keep) { Save(); return; }
            // Full: the last ones of the backlog go back aside, in their order.
            var back = _waits.Where(x => x.Backlog).TakeLast(Aside).ToList();
            if (back.Count == 0) { _waits.RemoveRange(0, _waits.Count - Keep); Save(); return; }
            _waits.RemoveAll(back.ToHashSet().Contains);
            _later.InsertRange(0, back.Select(x => (x.ItemId, x.Language)));
            // Aside first: stopped in between, it is in both files, never in neither.
            WriteLater();
            Save();
        }
    }

    /// <summary>
    /// The titles already in the library, asked for once each (never tried again, they would hold the new ones back),
    /// after those waiting already. Those already waiting keep their place. Answers how many were added.
    /// </summary>
    public int AddBacklog(IEnumerable<(string ItemId, string Language)> titles)
    {
        lock (_gate)
        {
            var now = _now();
            var known = _waits.Select(x => (x.ItemId, x.Language)).Concat(_later).ToHashSet();
            var fresh = titles.Where(known.Add).ToList();
            // Behind those already aside; with none, straight in while there is room.
            var straight = _later.Count > 0 ? 0 : Math.Clamp(Keep - _waits.Count, 0, fresh.Count);
            _waits.AddRange(fresh.Take(straight).Select(x => new SubtitleWait(x.ItemId, x.Language, now, now + FirstDelay, 0, true)));
            _later.AddRange(fresh.Skip(straight));
            if (fresh.Count > straight) WriteLater();
            if (straight > 0) Save();
            return fresh.Count;
        }
    }

    /// <summary>
    /// The next part of the backlog, once half the room is free of it: not when none is left, a title Jellyfin has not read
    /// may wait for weeks.
    /// </summary>
    private void Refill()
    {
        if (_later.Count == 0 || _waits.Count(x => x.Backlog) > Keep / 2) return;
        var part = Math.Min(_later.Count, Keep - _waits.Count);
        if (part <= 0) return;
        var now = _now();
        _waits.AddRange(_later.Take(part).Select(x => new SubtitleWait(x.ItemId, x.Language, now, now, 0, true)));
        _later.RemoveRange(0, part);
        // The queue first, even while held: stopped in between, a title is in both files, never in neither.
        Write();
        WriteLater();
    }

    /// <summary>
    /// What is due now: the titles that just arrived first, then those of the backlog (a whole library takes days, at a
    /// source's downloads per day: a new episode must not wait behind it), the longest waiting first.
    /// </summary>
    public List<SubtitleWait> Due(int count)
    {
        var now = _now();
        lock (_gate)
        {
            Refill();
            return _waits.Where(x => x.Next <= now).OrderBy(x => x.Backlog).ThenBy(x => x.Next).Take(count).ToList();
        }
    }

    /// <summary>Found, or no longer wanted (title gone, language no longer asked for).</summary>
    public void Done(string itemId, string language) => Change(itemId, language, _ => null);

    /// <summary>A title gone from the library: every language.</summary>
    public void Forget(string itemId)
    {
        lock (_gate)
        {
            // Aside, its file is not written for each title of a library that goes: read again, it is let go at its turn.
            _later.RemoveAll(x => x.ItemId == itemId);
            if (_waits.RemoveAll(x => x.ItemId == itemId) > 0) Save();
        }
    }

    /// <summary>Tried and nothing kept: tried again later, or given up (false).</summary>
    public bool Retry(string itemId, string language)
    {
        var now = _now();
        lock (_gate)
        {
            var i = _waits.FindIndex(x => x.ItemId == itemId && x.Language == language);
            if (i < 0) return false;
            var wait = _waits[i];
            var next = wait.Backlog ? null : NextAttempt(wait.FirstSeen, wait.Attempts + 1, now);
            if (next is { } at) _waits[i] = wait with { Next = at, Attempts = wait.Attempts + 1 };
            else _waits.RemoveAt(i);
            Save();
            return next is not null;
        }
    }

    /// <summary>Not tried (a source's quota spent, nothing set to ask): tried at <paramref name="until"/>, the try not counted.</summary>
    public void Postpone(string itemId, string language, DateTimeOffset until) => Change(itemId, language, w => w with { Next = until });

    /// <summary>
    /// Not tried because Jellyfin has not read the title yet (no length, an episode without its number): tried at
    /// <paramref name="until"/>, given up <see cref="GiveUpAfter"/> after it arrived, as any title (a file Jellyfin never
    /// reads would wait forever, counted as waiting). True while it still waits.
    /// </summary>
    public bool NotReady(string itemId, string language, DateTimeOffset until)
    {
        var waits = false;
        Change(itemId, language, w => (waits = until - w.FirstSeen <= GiveUpAfter) ? w with { Next = until } : null);
        return waits;
    }

    /// <summary>
    /// Changes written once, when the returned scope ends (or at <see cref="Flush"/>), not each one: a whole library
    /// going through quickly (titles already there, gone) would otherwise write the whole file for each title.
    /// </summary>
    public IDisposable Hold()
    {
        lock (_gate) _held++;
        return new Release(this);
    }

    /// <summary>What changed while held, written now.</summary>
    public void Flush()
    {
        lock (_gate)
        {
            if (!_dirty) return;
            _dirty = false;
            Write();
        }
    }

    private sealed class Release(SubtitleQueue queue) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 1) return;
            lock (queue._gate) queue._held--;
            queue.Flush();
        }
    }

    private void Change(string itemId, string language, Func<SubtitleWait, SubtitleWait?> change)
    {
        lock (_gate)
        {
            var i = _waits.FindIndex(x => x.ItemId == itemId && x.Language == language);
            if (i < 0) return;
            if (change(_waits[i]) is { } changed) _waits[i] = changed;
            else _waits.RemoveAt(i);
            Save();
        }
    }

    private void Save()
    {
        if (_held > 0) { _dirty = true; return; }
        Write();
    }

    private void Write()
    {
        if (_file is null) return;
        try
        {
            WholeFile.Write(_file, JsonSerializer.Serialize(_waits, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void WriteLater()
    {
        if (_laterFile is null) return;
        try { WholeFile.Write(_laterFile, JsonSerializer.Serialize(_later.Select(x => x.Language + " " + x.ItemId), Json)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
