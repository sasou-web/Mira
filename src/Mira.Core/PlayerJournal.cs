namespace Mira.Core;

/// <summary>
/// The player in the diagnostic report: why mpv gave up on a file (« mpv couldn’t play this media »), in its own words,
/// the last <see cref="Kept"/> failures of this run of Mira, kept in memory only. Without it a report said only that a
/// playback failed (a friend away from home, 2026-12-05: nothing told a stream that never came from a file mpv refused).
/// The report redacts each line (addresses, tokens), as the rest.
/// </summary>
public static class PlayerJournal
{
    public const int Kept = 10;
    /// <summary>mpv's messages kept before a failure, the newest.</summary>
    public const int Said = 6;
    private static readonly LinkedList<string> _lines = new();
    private static readonly object _gate = new();

    public static void Add(DateTimeOffset at, string what)
    {
        lock (_gate)
        {
            _lines.AddLast($"{at.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)} {what}");
            while (_lines.Count > Kept) _lines.RemoveFirst();
        }
    }

    public static IReadOnlyList<string> All { get { lock (_gate) return [.. _lines]; } }

    public static void Clear() { lock (_gate) _lines.Clear(); }

    /// <summary>
    /// A failure as mpv ended the file: its error (« loading failed », « unrecognized file format »…) and its code, then
    /// the last things it said, oldest first, one line each: « mpv failed: loading failed (-13) · [ffmpeg] tcp: … ».
    /// </summary>
    public static string Failure(int error, string? errorText, IEnumerable<string> said)
    {
        var heard = said.Select(x => x.Replace('\r', ' ').Replace('\n', ' ').Trim()).Where(x => x.Length > 0).TakeLast(Said).ToList();
        var line = $"mpv failed: {(string.IsNullOrWhiteSpace(errorText) ? "error" : errorText.Trim())} ({error})";
        return heard.Count == 0 ? line + " · mpv said nothing" : line + " · " + string.Join(" · ", heard);
    }
}
