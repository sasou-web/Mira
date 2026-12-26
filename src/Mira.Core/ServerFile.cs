using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Mira.Core;

/// <summary>
/// A file the extension keeps on the server could not be read for now (an antivirus, a backup or a copy holds it, or its
/// account may not read it): nothing is known of what is in it. Neither damaged nor empty: read again later.
/// </summary>
public sealed class FileHeldException(string file, Exception? cause = null)
    : IOException($"Mira: {Path.GetFileName(file)} could not be read for now{(cause is null ? "" : ": " + cause.Message)}", cause)
{
    public string File { get; } = file;
}

/// <summary>
/// The files the extension keeps beside the plugins' settings (the home, the guests' links, the series followed…), read;
/// those Mira for Windows keeps in its profile too (the downloads sorted, « Watch now »'s, the files checked).
/// One held for an instant is waited for; one still held is said (<see cref="FileHeldException"/>), never taken for a
/// damaged or an empty one: whoever reads it must then keep nothing and write nothing (<see cref="ReadOnce{T}"/>).
/// </summary>
public static class ServerFile
{
    /// <summary>How long a held file is waited for.</summary>
    public static TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The text of the file; null when there is none. <paramref name="patience"/>: how long a held one is waited for (<see cref="Patience"/>).</summary>
    public static string? Read(string? file, TimeSpan? patience = null)
    {
        if (file is null) return null;
        var until = Environment.TickCount64 + (long)(patience ?? Patience).TotalMilliseconds;
        while (true)
        {
            try { return File.ReadAllText(file, Encoding.UTF8); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (Environment.TickCount64 >= until) throw new FileHeldException(file, ex);
                Thread.Sleep(50);
            }
        }
    }

    /// <summary>
    /// The lists of a file, once read: one missing, or holding nothing somewhere, was never written by Mira (changed by
    /// hand, or half brought back). Said as a damaged file is, for its reader to put it aside: read as it is, it stopped
    /// every request to Jellyfin.
    /// </summary>
    public static void Whole(params System.Collections.IEnumerable?[] lists)
    {
        foreach (var list in lists) if (list is null || list.Cast<object?>().Any(x => x is null)) throw new JsonException("Mira: a list of the file is not whole");
    }

    /// <summary>A damaged file (read, but not what Mira writes) put aside under « .bad-date », to be looked at by hand. Never throws.</summary>
    public static void PutAside(string file, DateTimeOffset now)
    {
        try { File.Move(file, file + ".bad-" + now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture), true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// What is made from a file of the server, read the first time it is needed and kept. While the file is held, nothing is
/// kept: each use says so (<see cref="FileHeldException"/>), at once for <see cref="Again"/> after a try (a request of
/// Jellyfin never waits behind each of the ones before it), then the file is read again.
/// </summary>
public sealed class ReadOnce<T>(Func<T> read) where T : class
{
    /// <summary>The time between two tries of a held file.</summary>
    public static TimeSpan Again { get; set; } = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private T? _value;
    private FileHeldException? _held;
    private long _heldAt;

    public T Value
    {
        get
        {
            lock (_gate)
            {
                if (_value is not null) return _value;
                if (_held is not null && Environment.TickCount64 - _heldAt < Again.TotalMilliseconds) throw new FileHeldException(_held.File, _held.InnerException);
                try { _value = read(); _held = null; return _value; }
                catch (FileHeldException ex) { _held = ex; _heldAt = Environment.TickCount64; throw; }
            }
        }
    }
}
