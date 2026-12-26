using System.IO;
using System.Text;

namespace Mira.Core;

/// <summary>
/// A file of Mira replaced whole: written beside, sent to the disk, then renamed over the old one. Renamed without being
/// sent first, it is safe from a stop of Mira but not from a power cut: Windows may have written the new name before the
/// contents, and the file comes back empty or full of zeros (settings lost, the home's password and profiles to set again).
/// Not for pictures and caches, made again anyway: the disk is waited for, a few milliseconds.
/// </summary>
public static class WholeFile
{
    public static void Write(string path, string text) => Write(path, Encoding.UTF8.GetBytes(text));

    /// <param name="beside">Added to the name while it is written.</param>
    /// <param name="mode">The rights it is created with (not Windows): private from its first byte.</param>
    /// <param name="open">For the tests: what opens the file written beside.</param>
    public static void Write(string path, ReadOnlySpan<byte> bytes, string beside = ".tmp", UnixFileMode? mode = null, Func<string, FileStreamOptions, FileStream>? open = null)
    {
        var next = path + beside;
        // Left by a Mira stopped in the middle: gone, its rights with it.
        File.Delete(next);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (mode is { } rights && !OperatingSystem.IsWindows()) options.UnixCreateMode = rights;
        try
        {
            using (var stream = open?.Invoke(next, options) ?? new FileStream(next, options))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(next, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(next); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
