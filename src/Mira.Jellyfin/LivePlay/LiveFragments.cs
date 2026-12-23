using System.Buffers;
using System.Buffers.Binary;
using System.IO;

namespace Mira.Jellyfin.LivePlay;

/// <summary>A fragment of the video about to be written: when its first picture shows and when the next fragment starts, in seconds of the film.</summary>
public readonly record struct LiveFragment(double Start, double End);

/// <summary>
/// ffmpeg's fMP4 as it comes out (<see cref="LiveCommand.Convert"/>): its first part (« ftyp » and « moov », Apple's
/// player needs it before any segment), then a fragment per keyframe (« moof » and « mdat »), whose own clock says where
/// in the film it goes. Cutting here rather than by ffmpeg's segmenter keeps the segments the same wherever the
/// conversion starts, which HLS asks for and which both of its segmenters break after a seek (2026-12-24: « -f hls »
/// counts its cuts from where it started, « -f segment » joins the first two when the audio is Dolby Digital).
/// </summary>
public static class LiveFragments
{
    /// <summary>« moov » and « moof » larger than this aren't a film's.</summary>
    private const int MaxHeader = 32 << 20;
    private const int Chunk = 256 * 1024;

    /// <summary>
    /// Reads <paramref name="source"/> to its end. <paramref name="start"/> gets the first part; <paramref name="open"/> says where each
    /// fragment goes (null: nowhere) and may take its time, ffmpeg then waits; <paramref name="written"/> is told once it is there.
    /// </summary>
    public static async Task ReadAsync(Stream source, Func<ReadOnlyMemory<byte>, ValueTask> start, Func<LiveFragment, ValueTask<Stream?>> open,
        Func<LiveFragment, ValueTask> written, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(written);
        var first = new MemoryStream();
        LiveClock? clock = null;
        (LiveFragment Fragment, Stream? Into)? current = null;
        var header = new byte[16];
        var buffer = ArrayPool<byte>.Shared.Rent(Chunk);
        try
        {
            while (await FillAsync(source, header.AsMemory(0, 8), cancellationToken).ConfigureAwait(false))
            {
                long length = BinaryPrimitives.ReadUInt32BigEndian(header);
                var read = 8;
                if (length == 1)
                {
                    if (!await FillAsync(source, header.AsMemory(8, 8), cancellationToken).ConfigureAwait(false)) return;
                    (length, read) = ((long)BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(8)), 16);
                }

                if (length < read) throw new InvalidDataException("fMP4: box without a length");
                var type = System.Text.Encoding.Latin1.GetString(header, 4, 4);
                if (type is "ftyp" or "moov" or "moof")
                {
                    if (length > MaxHeader) throw new InvalidDataException("fMP4: " + type + " too large");
                    var box = new byte[length];
                    header.AsSpan(0, read).CopyTo(box);
                    if (!await FillAsync(source, box.AsMemory(read), cancellationToken).ConfigureAwait(false)) return;
                    if (type == "moof")
                    {
                        if (clock is null) throw new InvalidDataException("fMP4: fragment before its description");
                        var fragment = clock.Of(box);
                        var into = await open(fragment).ConfigureAwait(false);
                        current = (fragment, into);
                        if (into is not null) await into.WriteAsync(box, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    first.Write(box);
                    if (type != "moov") continue;
                    clock = LiveClock.Read(box.AsMemory(read)) ?? throw new InvalidDataException("fMP4: no video");
                    await start(first.ToArray()).ConfigureAwait(false);
                    continue;
                }

                var target = type == "mdat" ? current?.Into : null;
                if (target is not null) await target.WriteAsync(header.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                for (var left = length - read; left > 0;)
                {
                    var count = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(left, Chunk)), cancellationToken).ConfigureAwait(false);
                    if (count <= 0) return;
                    if (target is not null) await target.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                    left -= count;
                }

                if (type == "mdat" && current is { } done)
                {
                    current = null;
                    await written(done.Fragment).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task<bool> FillAsync(Stream source, Memory<byte> into, CancellationToken cancellationToken)
    {
        while (into.Length > 0)
        {
            var count = await source.ReadAsync(into, cancellationToken).ConfigureAwait(false);
            if (count <= 0) return false;
            into = into[count..];
        }

        return true;
    }
}

/// <summary>The clock of an fMP4's video: from its description (« moov »), the times of each of its fragments (« moof »).</summary>
public sealed class LiveClock
{
    private readonly uint _track;
    private readonly double _scale;
    /// <summary>What its edit list takes away: decoding starts before the first picture shows (B-frames).</summary>
    private readonly long _before;
    private readonly uint _duration;

    private LiveClock(uint track, double scale, long before, uint duration) => (_track, _scale, _before, _duration) = (track, scale, before, duration);

    public static LiveClock? Read(ReadOnlyMemory<byte> moov)
    {
        var boxes = LiveKeyframes.Boxes(moov).ToList();
        foreach (var (type, trak) in boxes)
        {
            if (type != "trak") continue;
            var parts = LiveKeyframes.Boxes(trak).ToList();
            var media = LiveKeyframes.Boxes(parts.Find(x => x.Type == "mdia").Body).ToList();
            var handler = media.Find(x => x.Type == "hdlr").Body;
            if (handler.Length < 12 || !handler.Span.Slice(8, 4).SequenceEqual("vide"u8)) continue;
            var head = parts.Find(x => x.Type == "tkhd").Body.Span;
            var clock = media.Find(x => x.Type == "mdhd").Body.Span;
            if (head.Length < 24 || clock.Length < 24) return null;
            var track = BinaryPrimitives.ReadUInt32BigEndian(head[(head[0] == 1 ? 20 : 12)..]);
            var scale = BinaryPrimitives.ReadUInt32BigEndian(clock[(clock[0] == 1 ? 20 : 12)..]);
            if (scale == 0) return null;
            uint duration = 0;
            foreach (var (name, body) in LiveKeyframes.Boxes(boxes.Find(x => x.Type == "mvex").Body))
                if (name == "trex" && body.Length >= 24 && BinaryPrimitives.ReadUInt32BigEndian(body.Span[4..]) == track) duration = BinaryPrimitives.ReadUInt32BigEndian(body.Span[12..]);
            return new(track, scale, LiveKeyframes.FirstShown(trak), duration);
        }

        return null;
    }

    /// <summary>The times of a fragment, from its whole « moof » box; both 0 when it has no video.</summary>
    public LiveFragment Of(ReadOnlyMemory<byte> moof)
    {
        foreach (var (_, traf) in LiveKeyframes.Boxes(LiveKeyframes.Boxes(moof).First().Body).Where(x => x.Type == "traf"))
        {
            var parts = LiveKeyframes.Boxes(traf).ToList();
            var head = parts.Find(x => x.Type == "tfhd").Body.Span;
            if (head.Length < 8 || BinaryPrimitives.ReadUInt32BigEndian(head[4..]) != _track) continue;
            var flags = BinaryPrimitives.ReadUInt32BigEndian(head) & 0xFFFFFF;
            var at = 8 + ((flags & 0x1) != 0 ? 8 : 0) + ((flags & 0x2) != 0 ? 4 : 0);
            var usual = (flags & 0x8) != 0 && head.Length >= at + 4 ? BinaryPrimitives.ReadUInt32BigEndian(head[at..]) : _duration;
            var time = parts.Find(x => x.Type == "tfdt").Body.Span;
            if (time.Length < 8) continue;
            var start = time[0] == 1 ? BinaryPrimitives.ReadInt64BigEndian(time[4..]) : BinaryPrimitives.ReadUInt32BigEndian(time[4..]);
            long shift = 0, length = 0;
            var first = true;
            foreach (var (_, run) in parts.Where(x => x.Type == "trun"))
            {
                var samples = run.Span;
                var has = BinaryPrimitives.ReadUInt32BigEndian(samples) & 0xFFFFFF;
                var count = BinaryPrimitives.ReadUInt32BigEndian(samples[4..]);
                var position = 8 + ((has & 0x1) != 0 ? 4 : 0) + ((has & 0x4) != 0 ? 4 : 0);
                var each = System.Numerics.BitOperations.PopCount(has & 0xF00) * 4;
                if (each == 0) { length += count * (long)usual; first = false; continue; }
                for (var i = 0; i < count && position + each <= samples.Length; i++, position += each)
                {
                    length += (has & 0x100) != 0 ? BinaryPrimitives.ReadUInt32BigEndian(samples[position..]) : usual;
                    if (first && (has & 0x800) != 0) shift = BinaryPrimitives.ReadInt32BigEndian(samples[(position + each - 4)..]);
                    first = false;
                }
            }

            var shown = (start + shift - _before) / _scale;
            return new(shown, shown + length / _scale);
        }

        return default;
    }
}
