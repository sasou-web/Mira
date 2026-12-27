using System.Text.Json;

namespace Mira.Core;

/// <summary>
/// What became of a subtitle file to delete from Jellyfin. Gone: it was not there any more. Refused: Jellyfin lets only
/// its administrators delete one. NotDeleted: Jellyfin may only read the folder it is in.
/// </summary>
public enum SubtitleDeleted { Deleted, Gone, Refused, NotDeleted }

/// <summary>
/// The subtitles showing: mpv's number (« no » for none), their file on the server (null for a track of the video, or a
/// file only this device has), and the file of this device when the person loaded it.
/// </summary>
public sealed record ShownSubtitles(string? Id, string? Path, string? File = null);

/// <summary>
/// The subtitle files Jellyfin keeps for the title playing, by the player's track that shows each (« Delete this file? »
/// of the audio and subtitles menu, Windows and Mac). By their path on the server, never by Jellyfin's index: it numbers
/// the files beside a video first, so one added or deleted moves the number of every track after it.
/// </summary>
public sealed class BesideSubtitles
{
    private readonly Dictionary<string, string> _paths = [];
    /// <summary>The files of this device the person loaded during this title, each with its path on the server once Jellyfin keeps it.</summary>
    private readonly Dictionary<string, string?> _loaded = [];
    /// <summary>The tracks that show one of them.</summary>
    private readonly Dictionary<string, string> _here = [];

    /// <summary>Another title: nothing loaded for the last one goes with it.</summary>
    public void NewTitle() { _paths.Clear(); _loaded.Clear(); _here.Clear(); }
    /// <summary>
    /// A file of this device loaded by the person (« Load a file… »), in <paramref name="track"/>: for this playback only,
    /// so for each stream it is opened on again (after sleep, another quality), where mpv has it no more.
    /// </summary>
    public void Loaded(string? track, string file) { _loaded.TryAdd(file, null); if (track is { Length: > 0 }) _here[track] = file; }
    /// <summary>Jellyfin keeps the file loaded, at <paramref name="path"/>: it comes from there from now on.</summary>
    public void OnServer(string file, string? path)
    {
        if (path is not { Length: > 0 } || !_loaded.ContainsKey(file)) return;
        _loaded[file] = path;
        foreach (var track in _here.Where(x => x.Value == file)) _paths[track.Key] = path;
    }
    /// <summary>The files to give mpv again on a stream opened again: those only this device has.</summary>
    public IReadOnlyList<string> Files => [.. _loaded.Where(x => x.Value is null).Select(x => x.Key)];

    /// <summary>A stream opened: the files asked of Jellyfin, and those of this device, each found in mpv's <c>track-list</c> by the address it was asked at.</summary>
    public void Opened(string? trackList, IEnumerable<(string Address, MediaStream Stream)> asked)
    {
        _paths.Clear(); _here.Clear();
        var paths = new Dictionary<string, string>();
        foreach (var (address, stream) in asked) if (stream.Path is { Length: > 0 } path) paths[address] = path;
        if (paths.Count == 0 && _loaded.Count == 0) return;
        try
        {
            using var doc = JsonDocument.Parse(trackList ?? "[]");
            foreach (var track in doc.RootElement.EnumerateArray())
            {
                if (track.GetProperty("type").GetString() != "sub" || !track.TryGetProperty("external-filename", out var file) || file.GetString() is not { } address) continue;
                var id = track.GetProperty("id").ToString();
                if (paths.TryGetValue(address, out var path)) _paths[id] = path;
                else if (_loaded.Keys.FirstOrDefault(x => Written(x) == Written(address)) is { } mine) { _here[id] = mine; if (_loaded[mine] is { } kept) _paths[id] = kept; }
            }
        }
        catch (JsonException) { }
        // mpv may write a path of this computer its own way.
        static string Written(string path) => path.Replace('\\', '/').ToUpperInvariant();
    }
    /// <summary>A track added during the playback (a file loaded, or found by the search), once Jellyfin lists its file.</summary>
    public void Added(string? track, string? path) { if (track is { Length: > 0 } && path is { Length: > 0 }) _paths[track] = path; }
    /// <summary>The file on the server a track shows; null for a track of the video, or a file only this device has.</summary>
    public string? Of(string? track) => track is not null && _paths.TryGetValue(track, out var path) ? path : null;
    /// <summary>The track that shows a file of the server; null for none.</summary>
    public string? TrackOf(string path) => _paths.FirstOrDefault(x => x.Value == path).Key;
    /// <summary>The subtitles a track shows, for <see cref="Again"/> once the stream is opened again; on a conversion (<paramref name="converted"/>), a file beside the video is one of its own tracks.</summary>
    public ShownSubtitles Shown(string? track, ConvertedTracks? converted = null) => new(track, Of(track) ?? converted?.Beside(track), track is not null ? _here.GetValueOrDefault(track) : null);
    /// <summary>
    /// mpv's number, on the same file opened again (after sleep, the connection back), of the subtitles that showed: a file
    /// of the server or of this device by its path, a track of the video by its number. Never a file by its number: they are asked for all at
    /// once, and mpv numbers them as they come, in another order each time (the wrong language 12 times out of 18,
    /// 2026-12-25). Neither found, the same language and name (<paramref name="memory"/>); null: the player's own choice.
    /// Called once <see cref="Opened"/> has read <paramref name="trackList"/>.
    /// </summary>
    public string? Again(string? trackList, ShownSubtitles shown, TrackMemory? memory)
    {
        if (shown.Id is not { Length: > 0 } id) return null;
        if (ConvertedTracks.Off(id)) return "no";
        if (shown.File is { } file && _here.FirstOrDefault(x => x.Value == file).Key is { } mine) return mine;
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
        foreach (var track in tracks) { _paths.Remove(track); _here.Remove(track); }
        foreach (var file in _loaded.Where(x => x.Value == path).Select(x => x.Key).ToList()) _loaded.Remove(file);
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
