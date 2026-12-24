using System.Text.Json;

namespace Mira.Core;

/// <summary>
/// What became of a subtitle file to delete from Jellyfin. Gone: it was not there any more. Refused: Jellyfin lets only
/// its administrators delete one. NotDeleted: Jellyfin may only read the folder it is in.
/// </summary>
public enum SubtitleDeleted { Deleted, Gone, Refused, NotDeleted }

/// <summary>
/// The subtitle files Jellyfin keeps for the title playing, by the player's track that shows each (« Delete this file? »
/// of the audio and subtitles menu, Windows and Mac). By their path on the server, never by Jellyfin's index: it numbers
/// the files beside a video first, so one added or deleted moves the number of every track after it.
/// </summary>
public sealed class BesideSubtitles
{
    private readonly Dictionary<string, string> _paths = [];

    /// <summary>A stream opened: the files asked of Jellyfin, each found in mpv's <c>track-list</c> by the address it was asked at.</summary>
    public void Opened(string? trackList, IEnumerable<(string Address, MediaStream Stream)> asked)
    {
        _paths.Clear();
        var paths = new Dictionary<string, string>();
        foreach (var (address, stream) in asked) if (stream.Path is { Length: > 0 } path) paths[address] = path;
        if (paths.Count == 0) return;
        try
        {
            using var doc = JsonDocument.Parse(trackList ?? "[]");
            foreach (var track in doc.RootElement.EnumerateArray())
                if (track.GetProperty("type").GetString() == "sub" && track.TryGetProperty("external-filename", out var file) && file.GetString() is { } address && paths.TryGetValue(address, out var path))
                    _paths[track.GetProperty("id").ToString()] = path;
        }
        catch (JsonException) { }
    }
    /// <summary>A track added during the playback (a file loaded, or found by the search), once Jellyfin lists its file.</summary>
    public void Added(string? track, string? path) { if (track is { Length: > 0 } && path is { Length: > 0 }) _paths[track] = path; }
    /// <summary>The file on the server a track shows; null for a track of the video, or a file only this device has.</summary>
    public string? Of(string? track) => track is not null && _paths.TryGetValue(track, out var path) ? path : null;
    /// <summary>A file deleted: the tracks that showed it, for the player to remove.</summary>
    public IReadOnlyList<string> Forget(string path)
    {
        var tracks = _paths.Where(x => x.Value == path).Select(x => x.Key).ToList();
        foreach (var track in tracks) _paths.Remove(track);
        return tracks;
    }

    /// <summary>A file of its own: one that holds several tracks (.mks) would take them all with it.</summary>
    public static bool Deletable(IEnumerable<MediaStream> streams, string? path) => path is { Length: > 0 } && streams.Count(s => s.IsExternal && s.Path == path) < 2;
    /// <summary>Jellyfin's list once a file is deleted: without it, every track after it one number lower.</summary>
    internal static IReadOnlyList<MediaStream> Without(IReadOnlyList<MediaStream> streams, MediaStream deleted) =>
        [.. streams.Where(s => s != deleted).Select(s => s.Index > deleted.Index ? s with { Index = s.Index - 1 } : s)];
    /// <summary>The number a track of <paramref name="before"/> has <paramref name="now"/>: a file by its path, a track of the video by its place in it; null once gone.</summary>
    public static int? IndexNow(IReadOnlyList<MediaStream> before, IReadOnlyList<MediaStream> now, int index)
    {
        if (before.FirstOrDefault(s => s.Index == index) is not { } track) return null;
        if (track.IsExternal) return now.FirstOrDefault(s => s.IsExternal && s.Path == track.Path)?.Index;
        return now.Where(s => !s.IsExternal).OrderBy(s => s.Index).ElementAtOrDefault(before.Count(s => !s.IsExternal && s.Index < index))?.Index;
    }
}
