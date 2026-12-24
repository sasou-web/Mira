using System.IO;
namespace Mira.Jellyfin;

/// <summary>An HTTP Range of a file being served (one range, bytes); null when it can't be served.</summary>
public sealed record LiveRange(long From, long To, bool Partial)
{
    public static LiveRange? Parse(string? header, long size)
    {
        if (size <= 0) return null;
        if (string.IsNullOrWhiteSpace(header)) return new(0, size - 1, false);
        var text = header.Trim();
        if (!text.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || text.Contains(',', StringComparison.Ordinal)) return null;
        var parts = text[6..].Split('-', 2);
        if (parts.Length != 2) return null;
        if (parts[0].Length == 0)
        {
            // « bytes=-500 »: the last 500 bytes.
            if (!long.TryParse(parts[1], out var tail) || tail <= 0) return null;
            return new(Math.Max(0, size - tail), size - 1, true);
        }

        if (!long.TryParse(parts[0], out var from) || from < 0 || from >= size) return null;
        var to = size - 1;
        if (parts[1].Length > 0 && (!long.TryParse(parts[1], out to) || to < from)) return null;
        return new(from, Math.Min(to, size - 1), true);
    }

    /// <summary>
    /// A file still being written by qBittorrent, for reading what of it has arrived: shared for writing and deleting (a « Stop
    /// and delete » never waits for a reader). Never buffered: a buffer reads ahead, so it kept the zeros of what had not arrived yet
    /// and gave them once it had (a broken picture, a second lost, in Watch now until 0.9.33).
    /// </summary>
    public static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 0, FileOptions.Asynchronous);

    public static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mkv" => "video/x-matroska",
        ".mp4" or ".m4v" => "video/mp4",
        ".webm" => "video/webm",
        ".avi" => "video/x-msvideo",
        ".mov" => "video/quicktime",
        ".ts" or ".m2ts" => "video/mp2t",
        _ => "application/octet-stream",
    };
}
