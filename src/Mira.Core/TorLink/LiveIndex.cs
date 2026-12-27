using System.Buffers.Binary;
using System.IO;

namespace Mira.Core.TorLink;

/// <summary>
/// Where a player goes when it opens a video, past its pictures: the index of an MP4 written at its end (« moov »), what the
/// table of contents of an MKV (« SeekHead ») places there (index, tags). A small video's last piece, all that qBittorrent
/// takes of its end before the rest (<see cref="WatchNow.Ended"/>), doesn't always hold it: opened then, the player would wait
/// for the whole download with nothing on screen.
/// </summary>
public static class LiveIndex
{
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

    /// <summary>What of a file still being written has arrived; nothing while it can't be opened.</summary>
    public static long? StartOf(string path, LivePieces pieces)
    {
        try
        {
            // Never buffered, as in the extension: a buffer reads ahead, the zeros of what hasn't arrived.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 0);
            return Start((offset, count) =>
            {
                var most = (int)Math.Min(count, pieces.FileSize - offset);
                if (offset < 0 || most <= 0 || pieces.Available(offset) < most) return null;
                var bytes = new byte[most];
                stream.Position = offset;
                return stream.ReadAtLeast(bytes, most, false) == most ? bytes : null;
            }, pieces.FileSize);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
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
        at = inside;
        for (var i = 0; i < 64 && at < size; i++)
        {
            if (Element(read, at) is not { } element) return null;
            if (element.Id == 0x1F43B675) return places.Where(x => x > at).Append(size).Min();
            if (element.Length < 0) return null;
            if (element.Id == 0x114D9B74)
                for (var entry = element.Start; entry < element.Start + element.Length;)
                {
                    if (Element(read, entry) is not { Length: >= 0 } seek) return null;
                    for (var part = seek.Start; seek.Id == 0x4DBB && part < seek.Start + seek.Length;)
                    {
                        if (Element(read, part) is not { Length: >= 0 } field) return null;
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
