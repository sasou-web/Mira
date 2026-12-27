using System.Buffers.Binary;
using System.IO;

namespace Mira.Core.TorLink;

/// <summary>
/// Where a player goes when it opens a video, past its pictures: the index of an MP4 written at its end (« moov »), what the
/// table of contents of an MKV (« SeekHead ») places there (index, tags). A small video's last piece, all that qBittorrent
/// takes of its end before the rest (<see cref="WatchNow.Ended"/>), doesn't always hold it: opened then, the player would wait
/// for the whole download with nothing on screen. And what the video lasts, which tells when it can start.
/// </summary>
public static class LiveIndex
{
    /// <summary>Fields read of one element at most: a real one has about twenty, a broken file could say millions.</summary>
    private const int Most = 512;

    /// <summary>Reads some bytes of the file (fewer at its end); null when they haven't arrived.</summary>
    public delegate byte[]? Reader(long offset, int count);

    /// <summary>
    /// Where what a player reads at the end starts, down to the end of the file: the file's size when it is all in front, null
    /// when Mira can't tell (another format, its start not here yet).
    /// </summary>
    public static long? Start(Reader read, long size)
    {
        try
        {
            if (read(0, 16) is not { Length: >= 16 } head) return null;
            var start = BinaryPrimitives.ReadUInt32BigEndian(head) == 0x1A45DFA3 ? Matroska(read, size) : head.AsSpan(4, 4).SequenceEqual("ftyp"u8) ? Mp4(read, size) : null;
            return start is { } at ? Math.Clamp(at, 0, size) : null;
        }
        // Not the file it says it is.
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException) { return null; }
    }

    /// <summary>What it lasts, as it says; null when it doesn't, or not yet.</summary>
    public static TimeSpan? Length(Reader read, long size)
    {
        try
        {
            if (read(0, 16) is not { Length: >= 16 } head) return null;
            var seconds = BinaryPrimitives.ReadUInt32BigEndian(head) == 0x1A45DFA3 ? MatroskaSeconds(read, size) : head.AsSpan(4, 4).SequenceEqual("ftyp"u8) ? Mp4Seconds(read, size) : null;
            // Between a second and two days: the rest is not a video's.
            return seconds is >= 1 and < 172_800 ? TimeSpan.FromSeconds(seconds.Value) : null;
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException) { return null; }
    }

    /// <summary><see cref="Start"/> of a file still being written, by what has arrived of it; nothing while it can't be opened.</summary>
    public static long? StartOf(string path, LivePieces pieces) => Arrived(path, pieces, Start);

    /// <summary><see cref="Length"/> of a file still being written, by what has arrived of it; nothing while it can't be opened.</summary>
    public static TimeSpan? LengthOf(string path, LivePieces pieces) => Arrived(path, pieces, Length);

    /// <summary><see cref="Length"/> of a whole file; nothing when it can't be opened.</summary>
    public static TimeSpan? LengthOf(string path) => Arrived(path, null, Length);

    private static T? Arrived<T>(string path, LivePieces? pieces, Func<Reader, long, T?> look) where T : struct
    {
        try
        {
            // Never buffered, as in the extension: a buffer reads ahead, the zeros of what hasn't arrived.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 0);
            var size = pieces?.FileSize ?? stream.Length;
            return look((offset, count) =>
            {
                var most = (int)Math.Min(count, size - offset);
                if (offset < 0 || most <= 0 || pieces?.Available(offset) < most) return null;
                var bytes = new byte[most];
                stream.Position = offset;
                return stream.ReadAtLeast(bytes, most, false) == most ? bytes : null;
            }, size);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // « mvhd », in « moov », wherever that is: its clock's ticks a second, then how many it lasts.
    private static double? Mp4Seconds(Reader read, long size)
    {
        if (Box(read, "moov"u8, 0, size) is not { } moov || Box(read, "mvhd"u8, moov.Start, moov.End) is not { } clock || read(clock.Start, 32) is not { } bytes) return null;
        var wide = bytes[0] == 1;
        double scale = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(wide ? 20 : 12)), ticks = wide ? BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(24)) : BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16));
        return scale > 0 ? ticks / scale : null;
    }

    private static (long Start, long End)? Box(Reader read, ReadOnlySpan<byte> type, long at, long end)
    {
        for (var i = 0; i < 64 && at + 8 <= end; i++)
        {
            if (read(at, 16) is not { Length: >= 8 } head) return null;
            long length = BinaryPrimitives.ReadUInt32BigEndian(head), content = 8;
            if (length == 1 && head.Length >= 16) (length, content) = ((long)BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(8)), 16);
            if (length == 0) length = end - at;
            if (length < content) return null;
            if (head.AsSpan(4, 4).SequenceEqual(type)) return (at + content, checked(at + length));
            at = checked(at + length);
        }
        return null;
    }

    // « Duration », in the « Info » before the first pictures: in ticks of a million nanoseconds unless it says others.
    private static double? MatroskaSeconds(Reader read, long size)
    {
        long at = 0;
        for (var i = 0; i < 64 && at < size; i++)
        {
            if (Element(read, at) is not { } element || element.Id == 0x1F43B675) return null;
            // Into the file's one segment, then past everything until « Info ».
            if (element.Id == 0x18538067) { at = element.Start; continue; }
            if (element.Length < 0) return null;
            if (element.Id != 0x1549A966) { at = checked(element.Start + element.Length); continue; }
            double ticks = 0, scale = 1_000_000;
            var fields = 0;
            for (var part = element.Start; part < element.Start + element.Length;)
            {
                if (++fields > Most || Element(read, part) is not { Length: >= 0 } field) return null;
                if (field.Id is 0x4489 or 0x2AD7B1 && field.Length is > 0 and <= 8 && read(field.Start, (int)field.Length) is { } value)
                {
                    if (field.Id == 0x2AD7B1) scale = value.Aggregate(0UL, (all, x) => all << 8 | x);
                    else if (value.Length is 4 or 8) ticks = value.Length == 4 ? BinaryPrimitives.ReadSingleBigEndian(value) : BinaryPrimitives.ReadDoubleBigEndian(value);
                }
                part = checked(field.Start + field.Length);
            }
            return ticks * scale / 1_000_000_000;
        }
        return null;
    }

    // Box after box: past the pictures (« mdat »), the first one not here yet is where the end starts.
    private static long? Mp4(Reader read, long size)
    {
        long at = 0;
        var pictures = false;
        for (var i = 0; i < 64 && at + 8 <= size; i++)
        {
            if (read(at, 16) is not { Length: >= 8 } head) return pictures ? at : null;
            long length = BinaryPrimitives.ReadUInt32BigEndian(head);
            if (length == 1 && head.Length >= 16) length = (long)BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(8));
            if (length == 0) length = size - at;
            if (length < 8) return null;
            if (head.AsSpan(4, 4).SequenceEqual("moov"u8)) return pictures ? at : size;
            pictures |= head.AsSpan(4, 4).SequenceEqual("mdat"u8);
            at = checked(at + length);
        }
        return null;
    }

    // What its table of contents places past the first pictures (« Cluster »): the first of them.
    private static long? Matroska(Reader read, long size)
    {
        long at = 0, inside = -1;
        for (var i = 0; i < 8 && at < size && inside < 0; i++)
        {
            if (Element(read, at) is not { } element || element.Length < 0 && element.Id != 0x18538067) return null;
            if (element.Id == 0x18538067) inside = element.Start;
            else at = element.Start + element.Length;
        }
        if (inside < 0) return null;
        var places = new List<long>();
        var fields = 0;
        at = inside;
        for (var i = 0; i < 64 && at < size; i++)
        {
            if (Element(read, at) is not { } element) return null;
            if (element.Id == 0x1F43B675) return places.Where(x => x > at).Append(size).Min();
            if (element.Length < 0) return null;
            if (element.Id == 0x114D9B74)
                for (var entry = element.Start; entry < element.Start + element.Length;)
                {
                    if (++fields > Most || Element(read, entry) is not { Length: >= 0 } seek) return null;
                    for (var part = seek.Start; seek.Id == 0x4DBB && part < seek.Start + seek.Length;)
                    {
                        if (++fields > Most || Element(read, part) is not { Length: >= 0 } field) return null;
                        if (field.Id == 0x53AC && field.Length is > 0 and <= 8 && read(field.Start, (int)field.Length) is { } place)
                            places.Add(checked(inside + (long)place.Aggregate(0UL, (value, x) => value << 8 | x)));
                        part = field.Start + field.Length;
                    }
                    entry = seek.Start + seek.Length;
                }
            at = checked(element.Start + element.Length);
        }
        return null;
    }

    /// <summary>An element of an MKV: its id, where its content starts and how long it is (-1: to the end, as written live).</summary>
    private static (uint Id, long Start, long Length)? Element(Reader read, long at)
    {
        if (read(at, 12) is not { Length: >= 2 } bytes) return null;
        var name = System.Numerics.BitOperations.LeadingZeroCount((uint)bytes[0]) - 23;
        if (name > 4 || name >= bytes.Length) return null;
        var size = System.Numerics.BitOperations.LeadingZeroCount((uint)bytes[name]) - 23;
        if (size > 8 || name + size > bytes.Length) return null;
        var id = bytes[..name].Aggregate(0u, (value, x) => value << 8 | x);
        long length = bytes[name] & (0xFF >> size), all = 0xFF >> size;
        for (var i = 1; i < size; i++) (length, all) = (length << 8 | bytes[name + i], all << 8 | 0xFF);
        return (id, at + name + size, length == all ? -1 : length);
    }
}
