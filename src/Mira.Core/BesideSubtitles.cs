using System.Text.Json;

namespace Mira.Core;

/// <summary>
/// What became of a subtitle file to delete from Jellyfin. Gone: it was not there any more. Refused: Jellyfin lets only
/// its administrators delete one. NotDeleted: Jellyfin may only read the folder it is in.
/// </summary>
public enum SubtitleDeleted { Deleted, Gone, Refused, NotDeleted }

/// <summary>The subtitles showing: mpv's number (« no » for none), and their file on the server; null for a track of the video, or a file only this device has.</summary>
public sealed record ShownSubtitles(string? Id, string? Path);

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
    /// <summary>The subtitles a track shows, for <see cref="Again"/> once the stream is opened again.</summary>
    public ShownSubtitles Shown(string? track) => new(track, Of(track));
    /// <summary>
    /// mpv's number, on the same file opened again (after sleep, the connection back), of the subtitles that showed: a file
    /// of the server by its path, a track of the video by its number. Never a file by its number: they are asked for all at
    /// once, and mpv numbers them as they come, in another order each time (the wrong language 12 times out of 18,
    /// 2026-12-25). Neither found, the same language and name (<paramref name="memory"/>); null: the player's own choice.
    /// Called once <see cref="Opened"/> has read <paramref name="trackList"/>.
    /// </summary>
    public string? Again(string? trackList, ShownSubtitles shown, TrackMemory? memory)
    {
        if (shown.Id is not { Length: > 0 } id) return null;
        if (ConvertedTracks.Off(id)) return "no";
        if (shown.Path is { } path) { if (_paths.FirstOrDefault(x => x.Value == path).Key is { } track) return track; }
        else if (OfVideo(trackList, id)) return id;
        return memory is null ? null : SeriesTracks.Choose(trackList, memory).Subtitle;
    }
    private static bool OfVideo(string? trackList, string id)
    {
        try
        {
            using var doc = JsonDocument.Parse(trackList ?? "[]");
            return doc.RootElement.EnumerateArray().Any(t => t.GetProperty("type").GetString() == "sub" && t.GetProperty("id").ToString() == id && !(t.TryGetProperty("external", out var beside) && beside.ValueKind == JsonValueKind.True));
        }
        catch (JsonException) { return false; }
    }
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
