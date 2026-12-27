using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mira.Core;

/// <summary>A download that TorLink recorded as finished in its history.</summary>
/// <param name="AddedAt">When the downloader was given it, when it says (qBittorrent).</param>
/// <param name="Chosen">The name its link gave it, as chosen in the search; <paramref name="Name"/> is its torrent's, which its files are found by.</param>
public sealed record TorLinkCompletion(string Id, string Name, string? Source, long SizeBytes, string Directory, DateTimeOffset CompletedAt, DateTimeOffset? AddedAt = null, string? Chosen = null);

/// <summary>
/// View of TorLink's own state files, at the places TorLink itself uses (env-paths "torlink":
/// %APPDATA%\torlink\Config and %LOCALAPPDATA%\torlink\Data, or TORLINK_STATE_DIR). TorLink stays the owner of its
/// queue and history. Mira writes only two things, and only while TorLink is closed: a download folder when TorLink
/// has none yet (<see cref="ChooseDownloadDirectory"/>), and a pause on the sharing of downloads it moved (<see cref="PauseSeeds"/>).
/// </summary>
public sealed partial class TorLinkState : IDownloadSource
{
    public string ConfigDirectory { get; }
    public string DataDirectory { get; }
    public TorLinkState(string configDirectory, string dataDirectory) { ConfigDirectory = configDirectory; DataDirectory = dataDirectory; }
    public static TorLinkState ForCurrentUser(string? stateOverride = null)
    {
        var custom = stateOverride ?? Environment.GetEnvironmentVariable("TORLINK_STATE_DIR");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            var root = Path.GetFullPath(custom);
            return new(Path.Combine(root, "config"), Path.Combine(root, "data"));
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roaming = Environment.GetEnvironmentVariable("APPDATA") is { Length: > 0 } a ? a : Path.Combine(home, "AppData", "Roaming");
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } l ? l : Path.Combine(home, "AppData", "Local");
        return new(Path.Combine(roaming, "torlink", "Config"), Path.Combine(local, "torlink", "Data"));
    }
    public string ConfigFile => Path.Combine(ConfigDirectory, "config.json");
    public string HistoryFile => Path.Combine(DataDirectory, "history.json");
    public string QueueFile => Path.Combine(DataDirectory, "queue.json");
    public string SeedsFile => Path.Combine(DataDirectory, "seeds.json");
    public string TorrentsDirectory => Path.Combine(DataDirectory, "torrents");
    /// <summary>The list TorLink writes in each folder it downloads several videos to: nothing once they are in the library.</summary>
    internal const string Playlist = "playlist.m3u";
    public static string DefaultDownloadDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "torlink");
    [GeneratedRegex("^[0-9a-fA-F]{40}$")] private static partial Regex InfoHash();
    public static bool IsInfoHash(string value) => InfoHash().IsMatch(value);

    /// <summary>TorLink's download folder from its config.json, or TorLink's default.</summary>
    public string DownloadDirectory()
    {
        try
        {
            using var doc = JsonDocument.Parse(ReadShared(ConfigFile));
            if (doc.RootElement.ValueKind == JsonValueKind.Object && Text(doc.RootElement, "downloadDir") is { Length: > 0 } dir) return dir;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return DefaultDownloadDirectory;
    }

    /// <summary>
    /// A download moved into the library is no longer in TorLink's folder: started again, TorLink would look for it on
    /// the network for a few seconds and write pieces back before giving up. Its sharing is set to "paused" in
    /// seeds.json, as TorLink's Seeding tab does with p; the person can resume it there. Only while TorLink is closed:
    /// it keeps this file in memory and writes it again. Returns the downloads found in the file, paused now or before.
    /// </summary>
    public IReadOnlyList<string> PauseSeeds(IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0) return [];
        JsonArray seeds;
        try { if (JsonNode.Parse(ReadShared(SeedsFile)) is not JsonArray parsed) return []; seeds = parsed; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
        var wanted = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = new List<string>(); var changed = false;
        for (var i = 0; i < seeds.Count; i++)
        {
            // TorLink writes {"id", "status"}; older versions wrote the bare id of a download being shared.
            var (id, status) = seeds[i] switch
            {
                JsonValue value when value.TryGetValue<string>(out var bare) => (bare, "seeding"),
                JsonObject item when item["id"] is JsonValue idValue && idValue.TryGetValue<string>(out var text) =>
                    (text, item["status"] is JsonValue statusValue && statusValue.TryGetValue<string>(out var s) ? s : null),
                _ => (null, null)
            };
            if (id is null || !wanted.Contains(id)) continue;
            found.Add(id.ToLowerInvariant());
            if (status != "seeding") continue;
            seeds[i] = new JsonObject { ["id"] = id, ["status"] = "paused" };
            changed = true;
        }
        if (changed && !Replace(SeedsFile, seeds.ToJsonString(new JsonSerializerOptions { WriteIndented = true }))) return [];
        return found;
    }

    /// <summary>
    /// Sets TorLink's download folder when it has none yet (no config.json: TorLink has never been set up), so that
    /// downloads land on the drive of the library and move there by a rename. An existing choice is never changed.
    /// </summary>
    public bool ChooseDownloadDirectory(string folder)
    {
        if (File.Exists(ConfigFile)) return false;
        try
        {
            Directory.CreateDirectory(folder); Directory.CreateDirectory(ConfigDirectory);
            var temporary = ConfigFile + ".mira.tmp";
            File.WriteAllText(temporary, new JsonObject { ["downloadDir"] = Path.GetFullPath(folder), ["trackers"] = new JsonArray() }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            try { File.Move(temporary, ConfigFile, false); return true; }
            catch (IOException) { File.Delete(temporary); return false; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>
    /// A download folder on the library's volume when TorLink's is on another one, beside the library folders (never
    /// inside one, where Jellyfin would list unfinished files): "Téléchargements TorLink". Volumes are told by
    /// <paramref name="volumeOf"/> (<see cref="Volumes.Of"/>): a drive mounted in a folder of C: is not C:. Null when the
    /// volume is the same already, or when the library folders are spread over several volumes.
    /// </summary>
    public static string? DownloadFolderBeside(MediaLibraries libraries, string downloads, Func<string, string?>? volumeOf = null)
    {
        volumeOf ??= Volumes.Of;
        try
        {
            var full = new[] { libraries.Movies, libraries.Series, libraries.Anime }.OfType<string>().Where(x => x.Trim().Length > 0)
                .Select(x => Path.GetFullPath(x.Trim())).ToList();
            var volumes = full.Select(volumeOf).Select(x => x is null ? null : Path.TrimEndingDirectorySeparator(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (volumes is not [{ Length: > 0 } volume] || Volumes.Same(volume, volumeOf(Path.GetFullPath(downloads)))) return null;
            var roots = full.Select(x => x.TrimEnd('\\', '/')).ToList();
            var name = L("Téléchargements TorLink", "TorLink downloads");
            bool InsideLibrary(string folder) => roots.Any(root => folder.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || string.Equals(folder, root, StringComparison.OrdinalIgnoreCase));
            // Beside the first library folder, otherwise at the root of its volume; a library at the root of a volume leaves no room.
            // A library folder that is a mount point itself has its parent on another volume: the root of its own then.
            return new[] { Path.GetDirectoryName(roots[0]) is { Length: > 0 } parent ? Path.Combine(parent, name) : null, Path.Combine(Volumes.Folder(volume), name) }
                .OfType<string>().FirstOrDefault(x => !InsideLibrary(x) && Volumes.Same(volumeOf(x), volume));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    /// <summary>
    /// TorLink's folder moved to <paramref name="folder"/> (on the library's volume) when it is TorLink's default or one Mira
    /// chose before (a folder the person picked is theirs), and only while nothing of TorLink still lives there: TorLink
    /// closed (the caller's part), every download of its queue finished, nothing shared. Finished files already in the
    /// old folder stay there (TorLink's history points at them) and are still sorted from there; new downloads arrive in
    /// the new folder, where sorting is a rename.
    /// </summary>
    public bool MoveDownloadDirectory(string folder)
    {
        if (!File.Exists(ConfigFile) || !MiraMayMove(DownloadDirectory()) || !Idle()) return false;
        try
        {
            if (JsonNode.Parse(ReadShared(ConfigFile)) is not JsonObject config) return false;
            Directory.CreateDirectory(folder);
            config["downloadDir"] = Path.GetFullPath(folder);
            return Replace(ConfigFile, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>TorLink's default folder, or one named as Mira names its own (in either language): Mira may move it.</summary>
    public static bool MiraMayMove(string folder)
    {
        try
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            return string.Equals(full, Path.GetFullPath(DefaultDownloadDirectory), StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(full) is "Téléchargements TorLink" or "TorLink downloads";
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>
    /// Nothing of TorLink needs its folder: every entry of queue.json finished (a paused, stopped, queued or failed one has
    /// its pieces there), no download shared in seeds.json. False when either file cannot be read.
    /// </summary>
    public bool Idle()
    {
        try
        {
            if (File.Exists(QueueFile))
            {
                using var queue = JsonDocument.Parse(ReadShared(QueueFile));
                if (queue.RootElement.ValueKind != JsonValueKind.Array || queue.RootElement.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.Object || Text(x, "status") != "completed")) return false;
            }
            if (File.Exists(SeedsFile))
            {
                using var seeds = JsonDocument.Parse(ReadShared(SeedsFile));
                if (seeds.RootElement.ValueKind != JsonValueKind.Array || seeds.RootElement.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String
                    || x.ValueKind == JsonValueKind.Object && Text(x, "status") == "seeding")) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    /// <summary>Finished downloads, newest first. Null while the file cannot be read yet (TorLink replaces it atomically: try again).</summary>
    public List<TorLinkCompletion>? ReadHistory()
    {
        string raw;
        try { raw = ReadShared(HistoryFile); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            var list = new List<TorLinkCompletion>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                // Of the magnet link, only the name it gives (ChosenName): the link itself is never kept nor sent anywhere.
                if (Text(item, "id") is not { } id || !IsInfoHash(id) || Text(item, "name") is not { Length: > 0 } name || Text(item, "dir") is not { Length: > 0 } dir) continue;
                var completed = item.TryGetProperty("completedAt", out var at) && at.ValueKind == JsonValueKind.Number && at.TryGetInt64(out var ms)
                    ? DateTimeOffset.FromUnixTimeMilliseconds(Math.Clamp(ms, 0, 253_402_300_799_999)) : DateTimeOffset.MinValue;
                var size = item.TryGetProperty("sizeBytes", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var bytes) ? Math.Max(0, bytes) : 0;
                list.Add(new(id.ToLowerInvariant(), name, Text(item, "source"), size, dir, completed, Chosen: TorLink.RemoteDownloads.DisplayName(Text(item, "magnet"))));
            }
            return list.DistinctBy(x => x.Id).OrderByDescending(x => x.CompletedAt).ToList();
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Downloads still running in TorLink, according to the queue it persists on each change.</summary>
    public int ActiveDownloads()
    {
        try
        {
            using var doc = JsonDocument.Parse(ReadShared(QueueFile));
            return doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().Count(x => x.ValueKind == JsonValueKind.Object && Text(x, "status") == "downloading") : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return 0; }
    }

    /// <summary>queue.json as TorLink last wrote it (at each change), for « Télécharger sur le PC serveur »; null when unreadable.</summary>
    public string? ReadQueue()
    {
        try { return ReadShared(QueueFile); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The file list TorLink saved for a torrent (its .torrent metadata), laid out as WebTorrent writes it.</summary>
    public TorrentInfo? ReadTorrent(string id) => ReadTorrent(id, out _);
    /// <summary><paramref name="refused"/>: the .torrent is over <see cref="Bencode"/>'s limits and was not read.</summary>
    public TorrentInfo? ReadTorrent(string id, out bool refused)
    {
        refused = false;
        if (!IsInfoHash(id)) return null;
        try
        {
            var file = new FileInfo(Path.Combine(TorrentsDirectory, id.ToLowerInvariant() + ".torrent"));
            if (!file.Exists) return null;
            if (file.Length > Bencode.MaxFileSize) { refused = true; return null; }
            using var stream = OpenShared(file.FullName);
            // One byte more than announced: a file that grew meanwhile past the limit is refused too.
            var bytes = new byte[Math.Min(file.Length, Bencode.MaxFileSize) + 1];
            var read = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            return Bencode.ReadTorrent(bytes.AsSpan(0, read), out refused);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // TorLink replaces its files by renaming a new copy over them: a reader that does not share delete access
    // would make that rename fail, and TorLink would lose the write. Mira's reads never get in its way.
    private static FileStream OpenShared(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    private static string ReadShared(string path)
    {
        using var reader = new StreamReader(OpenShared(path), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>Written beside, then renamed over the file, as TorLink writes its own.</summary>
    private static bool Replace(string path, string content)
    {
        try { WholeFile.Write(path, System.Text.Encoding.UTF8.GetBytes(content), ".mira.tmp"); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
