using System.Text.Json;

namespace Mira.Core.Subtitles;

/// <summary>
/// « Sync the season » (the series page, Windows and Mac, ogsas 2026-12-18): where each subtitle track of a title belongs,
/// found by Mira's extension and kept on the server, so that every player of every account applies it when that track
/// shows (mpv's sub-delay and sub-speed, the iPhone's offset); no subtitle file is ever written. A track is known by what
/// stays when another file is added beside the video (Jellyfin then numbers its tracks again): one of the video's own by
/// its number in the file (« in:2 »), a file beside it by its name (« file:Show.S01E03.fr.srt »). Each goes with the date
/// and size of the file it was read from, a file beside the video with the video's size too: a video or a subtitle file
/// replaced is no longer matched, and is synced again.
/// One file on the server (the extension's), read once, written whole at each change.
/// </summary>
public sealed class SubtitleSyncKept(string? file)
{
    /// <summary>A track's place: its key (<see cref="InFile"/>, <see cref="Beside"/>), the file's stamp, time × Ratio + Shift.</summary>
    public sealed record Track(string Key, string Stamp, double Shift, double Ratio);

    private readonly object _gate = new();
    // Held by another program: thrown (ServerFile), never taken for an empty one that the next track would replace.
    private readonly ReadOnce<Dictionary<string, List<Track>>> _items = new(() => Load(file));

    /// <summary>One of the video's own tracks, by its number in the file (ffmpeg's, not Jellyfin's).</summary>
    public static string InFile(int fileIndex) => $"in:{fileIndex}";
    /// <summary>A subtitle file beside the video, by its name.</summary>
    public static string Beside(string path) => "file:" + Path.GetFileName(path);
    /// <summary>A file as it was read: its date and its size.</summary>
    public static string Stamp(DateTime writtenUtc, long length) => $"{writtenUtc.Ticks}-{length}";
    /// <summary>
    /// The stamp of a file beside the video, with the video it was aligned on: « Replace with a better version » puts another
    /// one in its place under the same name and leaves the subtitles beside it, whose old shift then moved them for nothing.
    /// </summary>
    public static string Stamp(string file, long video) => $"{file}/{video}";
    /// <summary>Whether a track kept stands for the files of now (<paramref name="stamp"/>). One kept by 0.9.35 or before doesn't say its video: its own file is enough.</summary>
    public static bool Stands(Track kept, string? stamp) =>
        stamp is not null && (kept.Stamp == stamp || !kept.Stamp.Contains('/') && stamp.StartsWith(kept.Stamp + "/", StringComparison.Ordinal));

    private static string Id(Guid item) => item.ToString("N");

    /// <summary>The tracks kept for a title.</summary>
    public IReadOnlyList<Track> Of(Guid item)
    {
        lock (_gate) return _items.Value.TryGetValue(Id(item), out var tracks) ? [.. tracks] : [];
    }

    /// <summary>Keeps where a track belongs (the one with the same key replaced).</summary>
    public void Keep(Guid item, Track track)
    {
        lock (_gate)
        {
            var items = _items.Value;
            if (!items.TryGetValue(Id(item), out var tracks)) items[Id(item)] = tracks = [];
            tracks.RemoveAll(x => x.Key == track.Key);
            tracks.Add(track);
            Save();
        }
    }

    private static Dictionary<string, List<Track>> Load(string? file)
    {
        try { return ServerFile.Read(file) is { } text ? JsonSerializer.Deserialize<Dictionary<string, List<Track>>>(text) ?? [] : []; }
        catch (JsonException) { return []; }
    }

    private void Save()
    {
        if (file is null) return;
        try
        {
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_items.Value));
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
