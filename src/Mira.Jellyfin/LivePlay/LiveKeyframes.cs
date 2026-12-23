using System.Buffers.Binary;

namespace Mira.Jellyfin.LivePlay;

/// <summary>A picture of the video a player can start from: when it shows (seconds) and where it is in the file (0: not said).</summary>
public readonly record struct LiveKeyframe(double Time, long Position);

/// <summary>
/// The keyframes of a video still arriving, read from its own index: the cues of an MKV, the sample table of an MP4. The
/// index often sits at the end of the file, which the download asks for first (<see cref="Mira.Core.TorLink.WatchNow.TailBytes"/>). They say where
/// the video can be cut without converting it, before anything is cut: Apple's player gets the whole list of segments at
/// once (<see cref="LivePlaylists"/>), and « arrived » is known in seconds of the film rather than guessed from bytes.
/// </summary>
public static class LiveKeyframes
{
    /// <summary>Reads <paramref name="count"/> bytes (fewer at the end of the file) at <paramref name="offset"/>; null when they haven't arrived.</summary>
    public delegate byte[]? Reader(long offset, int count);

    /// <summary>The longest stretch between two keyframes taken as a file's own: past it, the index is one of those that skip some.</summary>
    public const double LongestGap = 30;
    /// <summary>An index larger than this isn't one of a film.</summary>
    private const int MaxIndex = 64 << 20;

    /// <summary>The keyframes in order; null when the file has no index Mira reads, or when it hasn't arrived.</summary>
    public static List<LiveKeyframe>? Read(Reader read, long size)
    {
        ArgumentNullException.ThrowIfNull(read);
        try
        {
            if (read(0, 16) is not { Length: >= 16 } head) return null;
            var found = BinaryPrimitives.ReadUInt32BigEndian(head) == 0x1A45DFA3 ? Matroska(read, size)
                : head.AsSpan(4, 4).SequenceEqual("ftyp"u8) ? Mp4(read, size) : null;
            if (found is null) return null;
            var ordered = found.Where(x => double.IsFinite(x.Time) && x.Time >= 0).OrderBy(x => x.Time).DistinctBy(x => x.Time).ToList();
            return ordered.Count > 0 ? ordered : null;
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            // Not the file it says it is: converted instead.
            return null;
        }
    }

    /// <summary>Whether a video of <paramref name="duration"/> seconds can be cut on these alone.</summary>
    public static bool Cuts(IReadOnlyList<LiveKeyframe>? keyframes, double duration)
    {
        if (keyframes is not { Count: > 0 } || keyframes[0].Time > 1 || duration <= 0) return false;
        for (var i = 1; i < keyframes.Count; i++)
            if (keyframes[i].Time - keyframes[i - 1].Time > LongestGap) return false;
        return duration - keyframes[^1].Time <= LongestGap;
    }

    /// <summary>
    /// How far the film can be played from its start, in seconds, when its first <paramref name="edge"/> bytes have arrived: exact
    /// when the index says where each keyframe is (MKV), in proportion of the file otherwise.
    /// </summary>
    public static double Arrived(IReadOnlyList<LiveKeyframe>? keyframes, double duration, long size, long edge)
    {
        if (size <= 0 || edge >= size) return duration;
        if (keyframes is null || !keyframes.Any(x => x.Position > 0)) return duration * edge / size;
        for (var i = 0; i < keyframes.Count; i++)
        {
            var (time, position) = keyframes[i];
            if (position <= edge) continue;
            if (i == 0) return 0;
            var (before, from) = keyframes[i - 1];
            return before + (time - before) * (edge - from) / Math.Max(1, position - from);
        }

        return keyframes[^1].Time;
    }

    // ───────── MKV and WebM (EBML)

    private const uint Segment = 0x18538067, SeekHead = 0x114D9B74, Seek = 0x4DBB, SeekId = 0x53AB, SeekPosition = 0x53AC, Info = 0x1549A966,
        Scale = 0x2AD7B1, Tracks = 0x1654AE6B, TrackEntry = 0xAE, TrackNumber = 0xD7, TrackType = 0x83, Cues = 0x1C53BB6B, CuePoint = 0xBB, CueTime = 0xB3,
        CuePositions = 0xB7, CueTrack = 0xF7, CueCluster = 0xF1, Cluster = 0x1F43B675;

    private static List<LiveKeyframe>? Matroska(Reader read, long size)
    {
        // The segment, after the EBML header; everything in it is counted from its first byte.
        long at = 0;
        long inside = -1;
        for (var i = 0; i < 8 && at < size; i++)
        {
            if (Header(read, at) is not { } element) return null;
            if (element.Id == Segment) { inside = element.Start; break; }
            at = element.Start + element.Length;
        }

        if (inside < 0) return null;
        long scale = 1_000_000, cues = -1;
        ulong? video = null;
        at = inside;
        // What comes before the first cluster: where the index is, the clock and the tracks.
        for (var i = 0; i < 64 && at < size; i++)
        {
            if (Header(read, at) is not { } element) return null;
            if (element.Id == Cluster) break;
            if (element.Id == Cues) cues = at;
            if (element.Id is SeekHead or Info or Tracks)
            {
                if (element.Length > MaxIndex || read(element.Start, (int)element.Length) is not { } body || body.Length < element.Length) return null;
                foreach (var (id, value) in Children(body))
                {
                    if (id == Scale) scale = (long)Number(value.Span);
                    if (id == Seek)
                    {
                        var parts = Children(value).ToList();
                        if (parts.Exists(x => x.Id == SeekId && Number(x.Value.Span) == Cues))
                            foreach (var (_, position) in parts.Where(x => x.Id == SeekPosition)) cues = inside + (long)Number(position.Span);
                    }

                    if (id != TrackEntry || video is not null) continue;
                    var track = Children(value).ToList();
                    if (track.Exists(x => x.Id == TrackType && Number(x.Value.Span) == 1))
                        foreach (var (_, number) in track.Where(x => x.Id == TrackNumber)) video = Number(number.Span);
                }
            }

            if (element.Length < 0) return null;
            at = element.Start + element.Length;
        }

        if (cues < 0 || video is null || scale <= 0 || Header(read, cues) is not { Id: Cues } index || index.Length is < 0 or > MaxIndex
            || read(index.Start, (int)index.Length) is not { } points || points.Length < index.Length) return null;
        var found = new List<LiveKeyframe>();
        foreach (var (id, value) in Children(points))
        {
            if (id != CuePoint) continue;
            ulong? time = null;
            foreach (var (part, content) in Children(value))
            {
                if (part == CueTime) time = Number(content.Span);
                if (part != CuePositions || time is null) continue;
                var places = Children(content).ToList();
                if (!places.Exists(x => x.Id == CueTrack && Number(x.Value.Span) == video)) continue;
                var cluster = places.Where(x => x.Id == CueCluster).Select(x => inside + (long)Number(x.Value.Span)).FirstOrDefault();
                found.Add(new(time.Value * (double)scale / 1e9, cluster));
            }
        }

        return found;
    }

    /// <summary>An element's id, where its content starts and how long it is (-1: to the end, as written live).</summary>
    private static (uint Id, long Start, long Length)? Header(Reader read, long at)
    {
        if (read(at, 12) is not { Length: >= 2 } bytes) return null;
        var (id, first) = Id(bytes);
        if (first == 0) return null;
        var (length, second) = Length(bytes.AsSpan(first));
        return second == 0 ? null : (id, at + first + second, length);
    }

    private static IEnumerable<(uint Id, ReadOnlyMemory<byte> Value)> Children(ReadOnlyMemory<byte> body)
    {
        var at = 0;
        while (at < body.Length)
        {
            var (id, first) = Id(body.Span[at..]);
            if (first == 0) yield break;
            var (length, second) = Length(body.Span[(at + first)..]);
            if (second == 0 || length < 0 || at + first + second + length > body.Length) yield break;
            yield return (id, body.Slice(at + first + second, (int)length));
            at += first + second + (int)length;
        }
    }

    private static (uint Id, int Size) Id(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty || bytes[0] == 0) return (0, 0);
        var size = System.Numerics.BitOperations.LeadingZeroCount((uint)bytes[0]) - 24 + 1;
        if (size > 4 || size > bytes.Length) return (0, 0);
        uint id = 0;
        for (var i = 0; i < size; i++) id = id << 8 | bytes[i];
        return (id, size);
    }

    private static (long Length, int Size) Length(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty || bytes[0] == 0) return (0, 0);
        var size = System.Numerics.BitOperations.LeadingZeroCount((uint)bytes[0]) - 24 + 1;
        if (size > bytes.Length) return (0, 0);
        long value = bytes[0] & (0xFF >> size);
        var unknown = value == 0xFF >> size;
        for (var i = 1; i < size; i++)
        {
            value = value << 8 | bytes[i];
            unknown &= bytes[i] == 0xFF;
        }

        return (unknown ? -1 : value, size);
    }

    private static ulong Number(ReadOnlySpan<byte> bytes)
    {
        ulong value = 0;
        foreach (var b in bytes[..Math.Min(8, bytes.Length)]) value = value << 8 | b;
        return value;
    }

    // ───────── MP4

    private static List<LiveKeyframe>? Mp4(Reader read, long size)
    {
        long at = 0;
        for (var i = 0; i < 64 && at + 8 <= size; i++)
        {
            if (read(at, 16) is not { Length: >= 8 } head) return null;
            long length = BinaryPrimitives.ReadUInt32BigEndian(head);
            var header = 8;
            if (length == 1 && head.Length >= 16) (length, header) = ((long)BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(8)), 16);
            if (length == 0) length = size - at;
            if (length < header) return null;
            if (head.AsSpan(4, 4).SequenceEqual("moov"u8))
            {
                if (length > MaxIndex || read(at + header, (int)(length - header)) is not { } moov || moov.Length < length - header) return null;
                return Boxes(moov).Where(x => x.Type == "trak").Select(x => Track(x.Body)).FirstOrDefault(x => x is not null);
            }

            at += length;
        }

        return null;
    }

    private static List<LiveKeyframe>? Track(ReadOnlyMemory<byte> trak)
    {
        var media = Boxes(trak).FirstOrDefault(x => x.Type == "mdia").Body;
        var parts = Boxes(media).ToList();
        if (parts.Find(x => x.Type == "hdlr").Body is not { Length: >= 12 } handler || !handler.Span.Slice(8, 4).SequenceEqual("vide"u8)) return null;
        if (parts.Find(x => x.Type == "mdhd").Body is not { Length: >= 24 } clock) return null;
        var scale = BinaryPrimitives.ReadUInt32BigEndian(clock.Span[(clock.Span[0] == 1 ? 20 : 12)..]);
        var table = Boxes(Boxes(parts.Find(x => x.Type == "minf").Body).FirstOrDefault(x => x.Type == "stbl").Body).ToList();
        ReadOnlyMemory<byte> sync = table.Find(x => x.Type == "stss").Body, times = table.Find(x => x.Type == "stts").Body, shifts = table.Find(x => x.Type == "ctts").Body;
        if (scale == 0 || sync.Length < 8 || times.Length < 8) return null;
        var first = FirstShown(trak);
        var found = new List<LiveKeyframe>();
        var decoded = new Runs(times.Span);
        var shown = shifts.Length >= 8 ? new Runs(shifts.Span) : null;
        var syncs = BinaryPrimitives.ReadUInt32BigEndian(sync.Span[4..]);
        for (var i = 0; i < syncs && 12 + i * 4 <= sync.Length; i++)
        {
            var sample = BinaryPrimitives.ReadUInt32BigEndian(sync.Span[(8 + i * 4)..]);
            if (sample == 0) return null;
            var time = decoded.Sum(sample - 1) + (shown?.Value(sample - 1) ?? 0) - first;
            found.Add(new(Math.Max(0, time / (double)scale), 0));
        }

        return found;
    }

    /// <summary>Where the edit list of a track starts it, in its own clock: the first picture shown isn't always at 0 (B-frames).</summary>
    internal static long FirstShown(ReadOnlyMemory<byte> trak)
    {
        if (Boxes(Boxes(trak).FirstOrDefault(x => x.Type == "edts").Body).FirstOrDefault(x => x.Type == "elst").Body is not { Length: >= 20 } edits) return 0;
        var wide = edits.Span[0] == 1;
        var count = BinaryPrimitives.ReadUInt32BigEndian(edits.Span[4..]);
        for (var i = 0; i < count; i++)
        {
            var entry = edits.Span[(8 + i * (wide ? 20 : 12))..];
            var start = wide ? BinaryPrimitives.ReadInt64BigEndian(entry[8..]) : BinaryPrimitives.ReadInt32BigEndian(entry[4..]);
            if (start >= 0) return start;
        }

        return 0;
    }

    /// <summary>A table of runs (« stts », « ctts »: how many samples, then their value), read forward only.</summary>
    private sealed class Runs
    {
        private readonly (long From, long Count, int Value, long Before)[] _runs;
        private int _at;

        public Runs(ReadOnlySpan<byte> table)
        {
            var count = Math.Min(BinaryPrimitives.ReadUInt32BigEndian(table[4..]), (table.Length - 8) / 8);
            _runs = new (long, long, int, long)[count];
            long from = 0, sum = 0;
            for (var i = 0; i < count; i++)
            {
                var run = BinaryPrimitives.ReadUInt32BigEndian(table[(8 + i * 8)..]);
                var value = BinaryPrimitives.ReadInt32BigEndian(table[(12 + i * 8)..]);
                _runs[i] = (from, run, value, sum);
                from += run;
                sum += run * (long)value;
            }
        }

        public long Sum(long sample) => At(sample) is { } run ? run.Before + (sample - run.From) * run.Value : 0;

        public long Value(long sample) => At(sample)?.Value ?? 0;

        private (long From, long Count, int Value, long Before)? At(long sample)
        {
            while (_at < _runs.Length && sample >= _runs[_at].From + _runs[_at].Count) _at++;
            return _at < _runs.Length ? _runs[_at] : null;
        }
    }

    internal static IEnumerable<(string Type, ReadOnlyMemory<byte> Body)> Boxes(ReadOnlyMemory<byte> body)
    {
        var at = 0;
        while (at + 8 <= body.Length)
        {
            long length = BinaryPrimitives.ReadUInt32BigEndian(body.Span[at..]);
            var header = 8;
            if (length == 1 && at + 16 <= body.Length) (length, header) = ((long)BinaryPrimitives.ReadUInt64BigEndian(body.Span[(at + 8)..]), 16);
            if (length == 0) length = body.Length - at;
            if (length < header || at + length > body.Length) yield break;
            yield return (System.Text.Encoding.Latin1.GetString(body.Span.Slice(at + 4, 4)), body.Slice(at + header, (int)(length - header)));
            at += (int)length;
        }
    }
}
