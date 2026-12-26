using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mira.Core;

/// <summary>
/// A film or an episode kept on this computer (« Garder sur ce PC »), to watch without Jellyfin: Jellyfin's own file,
/// its external subtitles and what Mira knew of the title. Described by the <see cref="OfflineCopies.Manifest"/> of its
/// folder, so that the folder alone is enough.
/// </summary>
public sealed record OfflineCopy
{
    /// <summary>The account it was kept for (<see cref="AccountData.LibraryProfile"/>): another account does not see it.</summary>
    public string Account { get; init; } = "";
    public MediaItem Item { get; init; } = new();
    /// <summary>The file as Jellyfin described it (its tracks), for the player and the page.</summary>
    public MediaSource? Source { get; init; }
    /// <summary>The video's name in the folder (« video.mkv »).</summary>
    public string File { get; init; } = "";
    /// <summary>Its size in bytes once complete; 0 until Jellyfin said.</summary>
    public long Size { get; init; }
    public bool Complete { get; init; }
    public List<OfflineSubtitle> Subtitles { get; init; } = [];
    /// <summary>A subtitle file kept that Jellyfin marks as forced (signs and foreign lines only).</summary>
    public bool Forced(OfflineSubtitle subtitle) => Source?.MediaStreams.Any(s => s.Type == "Subtitle" && s.Index == subtitle.Index && s.IsForced) == true;
    public DateTimeOffset Added { get; init; }
    /// <summary>Where it is: read from the disk, never written.</summary>
    [JsonIgnore] public string Folder { get; init; } = "";
    [JsonIgnore] public string VideoPath => Path.Combine(Folder, File);
    [JsonIgnore] public string PartPath => VideoPath + ".part";
    /// <summary>
    /// The other files of a title in several parts (« cd2 »…, <see cref="MovieParts"/>), in Jellyfin's order: each a copy
    /// of its own, in a folder of the title's (« part-2 »), fetched before the title's own file, so that a title is
    /// complete only whole. Read from the disk with the title, never written in its manifest.
    /// </summary>
    [JsonIgnore] public List<OfflineCopy> Parts { get; init; } = [];
    /// <summary>What the title takes once complete: its file and those of its other parts.</summary>
    [JsonIgnore] public long TotalSize => Size + Parts.Sum(x => x.Size);
    /// <summary>Its video and those of its other parts: the files the player may have open.</summary>
    [JsonIgnore] public IEnumerable<string> VideoPaths => [VideoPath, .. Parts.Select(x => x.VideoPath)];
    /// <summary>What is on the disk now, the part of a download and the title's other parts included.</summary>
    [JsonIgnore] public long BytesOnDisk => Folder.Length == 0 ? 0 : (Length(VideoPath) ?? Length(PartPath) ?? 0) + Subtitles.Sum(x => Length(Path.Combine(Folder, x.File)) ?? 0) + Parts.Sum(x => x.BytesOnDisk);
    private static long? Length(string path) { try { var file = new FileInfo(path); return file.Exists ? file.Length : null; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; } }
}
/// <summary>An external subtitle file kept beside the video (embedded ones are in the video).</summary>
public sealed record OfflineSubtitle(string File, int Index, string? Language, string? Title);

/// <summary>Jellyfin refused the download: this account may not download (its policy on Jellyfin).</summary>
public sealed class OfflineRefusedException() : IOException(L("Jellyfin ne permet pas à ce compte de télécharger ses vidéos. Dans Jellyfin, Tableau de bord → Utilisateurs → ce compte, autorise le téléchargement des médias, puis réessaie.", "Jellyfin doesn’t let this account download its videos. In Jellyfin, Dashboard → Users → this account, allow media downloads, then try again."));

/// <summary>
/// The films and episodes kept on this computer: where they are, how they are fetched from Jellyfin (resumed where a
/// previous try stopped) and what plays next without a connection. Free of WPF, tested on any system.
/// </summary>
public static class OfflineCopies
{
    public const string Manifest = "mira-copy.json";
    private static readonly JsonSerializerOptions Options = new(Json.Options) { WriteIndented = true };

    /// <summary>The folder of an account's copies under <paramref name="root"/>, named like its artwork's (no server name on the disk).</summary>
    public static string AccountFolder(string root, Connection connection) =>
        Path.Combine(root, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JellyfinClient.NormalizeServer(connection.Account) + connection.UserId)))[..16]);
    /// <summary>
    /// A new copy of <paramref name="item"/>, not fetched yet: its manifest is written at once, so that a closed Mira resumes
    /// it. A title in several files (« cd1 », « cd2 ») keeps its other <paramref name="parts"/> with it, each in a folder of
    /// its own inside the title's, written first.
    /// </summary>
    public static OfflineCopy Plan(string root, Connection connection, MediaItem item, MediaSource source, DateTimeOffset now, IReadOnlyList<(MediaItem Item, MediaSource Source)>? parts = null)
    {
        var folder = Path.Combine(AccountFolder(root, connection), SafeName(item.Id));
        OfflineCopy New(MediaItem title, MediaSource file, string where) =>
            new() { Account = AccountData.LibraryProfile(connection), Item = title with { MediaSources = null }, Source = file, File = "video." + Extension(file), Size = file.Size ?? 0, Added = now, Folder = where };
        // Jellyfin may give the title again among its parts (MovieParts): never fetched twice.
        var kept = (parts ?? []).Where(x => x.Item.Id != item.Id).Select((x, i) => New(x.Item, x.Source, Path.Combine(folder, PartFolder(i + 2)))).ToList();
        foreach (var part in kept) { Directory.CreateDirectory(part.Folder); Save(part); }
        var copy = New(item, source, folder) with { Parts = kept };
        Directory.CreateDirectory(folder);
        Save(copy);
        return copy;
    }
    /// <summary>The folder of a title's <paramref name="number"/>th file (2 for « cd2 »), in the title's.</summary>
    private static string PartFolder(int number) => "part-" + number.ToString(CultureInfo.InvariantCulture);
    /// <summary>Every copy of this account under these folders, newest first; a folder that does not read is left out.</summary>
    public static List<OfflineCopy> List(IEnumerable<string> roots, Connection connection)
    {
        var account = AccountData.LibraryProfile(connection); var copies = new List<OfflineCopy>();
        foreach (var root in roots.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var folder = AccountFolder(root, connection);
            try
            {
                if (!Directory.Exists(folder)) continue;
                foreach (var title in Directory.EnumerateDirectories(folder))
                    if (Read(title) is { } copy && copy.Account == account) copies.Add(copy);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return copies.GroupBy(x => x.Item.Id).Select(x => x.OrderByDescending(c => c.Complete).First()).OrderByDescending(x => x.Added).ToList();
    }
    /// <summary>A copy from its folder, with the other files of a title in several parts (none for one kept before them).</summary>
    public static OfflineCopy? Read(string folder)
    {
        if (ReadOne(folder) is not { } copy) return null;
        var parts = new List<OfflineCopy>();
        for (var number = 2; number <= Math.Min(copy.Item.PartCount ?? 0, 99); number++)
        {
            if (ReadOne(Path.Combine(folder, PartFolder(number))) is not { } part) break;
            parts.Add(part);
        }
        return parts.Count == 0 ? copy : copy with { Parts = parts };
    }
    private static OfflineCopy? ReadOne(string folder)
    {
        try
        {
            var path = Path.Combine(folder, Manifest);
            if (!System.IO.File.Exists(path)) return null;
            var copy = JsonSerializer.Deserialize<OfflineCopy>(System.IO.File.ReadAllText(path), Options);
            // A name from the disk stays in its folder.
            if (copy is null || copy.Item.Id.Length == 0 || SafeName(copy.File) != copy.File || copy.Subtitles.Any(x => SafeName(x.File) != x.File)) return null;
            copy = copy with { Folder = folder };
            // A whole video since cut or grown from outside (GPT-G06): fetched again. A file that isn't there (a drive
            // unplugged) stays as it is: Jellyfin streams it meanwhile.
            return copy is { Complete: true, Size: > 0 } && new FileInfo(copy.VideoPath) is { Exists: true } video && video.Length != copy.Size ? copy with { Complete = false } : copy;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
    /// <summary>Written whole or not at all: a manifest cut by a crash would lose the copy.</summary>
    public static void Save(OfflineCopy copy)
    {
        lock (Manifests) WholeFile.Write(Path.Combine(copy.Folder, Manifest), JsonSerializer.Serialize(copy, Options));
    }
    /// <summary>
    /// « Watched » (from the start next time) or a favourite changed in Mira, kept with the copies too: their details date from
    /// when they were kept, and the page drawn from them undid the mark at once (B1-7). <paramref name="copies"/>: the app's
    /// own list, which follows at once, then the manifests. <paramref name="id"/>: a title, or a series for its episodes
    /// watched. Null leaves it. Writes on the disk: not from the interface's thread.
    /// </summary>
    public static void Mark(IEnumerable<OfflineCopy> copies, string id, bool? played = null, bool? favorite = null)
    {
        foreach (var copy in copies.ToList())
        {
            var own = copy.Item.Id == id;
            if (!own && (played is null || copy.Item.SeriesId != id)) continue;
            // The files of a title in several parts are watched with it.
            foreach (var file in copy.Parts.Prepend(copy))
            {
                Put(file);
                lock (Manifests)
                    try { if (ReadOne(file.Folder) is { } read) { Put(read); Save(read); } }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            void Put(OfflineCopy file)
            {
                if (played is { } seen) { file.Item.UserData.Played = seen; file.Item.UserData.PlaybackPositionTicks = 0; }
                if (own && favorite is { } liked) file.Item.UserData.IsFavorite = liked;
            }
        }
    }
    /// <summary>One manifest written at a time: a copy ending while it is marked must not lose its end, nor the mark.</summary>
    private static readonly Lock Manifests = new();
    /// <summary>
    /// Removes a copy and its folder. False when a file is still in use (playing, or open in another program): the copy then
    /// still reads (<see cref="Read"/>), to be listed and removed later.
    /// </summary>
    public static bool Delete(OfflineCopy copy) => DeleteTitle(copy.Folder, copy.VideoPaths);
    /// <summary>
    /// The videos first, the manifests last: a video that will not go keeps its manifest. Without it, its gigabytes stayed
    /// on the disk with nothing left in Mira to say so, nor to remove them (B4-5).
    /// </summary>
    private static bool DeleteTitle(string folder, IEnumerable<string> videos)
    {
        try
        {
            if (!Directory.Exists(folder)) return true;
            // System.IO.File.Delete says nothing of a file that isn't there, but throws for a folder that isn't.
            foreach (var video in videos) if (System.IO.File.Exists(video)) System.IO.File.Delete(video);
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(x => Path.GetFileName(x) != Manifest).ToList()) System.IO.File.Delete(file);
            Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
    /// <summary>Every copy of an account, as its other data on sign-out (<see cref="AccountData"/>). False when one stayed.</summary>
    public static bool Erase(IEnumerable<string> roots, Connection connection)
    {
        var erased = true;
        foreach (var root in roots.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var folder = AccountFolder(root, connection);
            try
            {
                if (!Directory.Exists(folder)) continue;
                var stayed = false;
                foreach (var title in Directory.EnumerateDirectories(folder).ToList()) stayed |= !DeleteTitle(title, Read(title)?.VideoPaths ?? []);
                if (stayed) erased = false; else Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { erased = false; }
        }
        return erased;
    }

    /// <summary>
    /// Every file of a title: the other files of a title in several parts first, each read again from its folder (one
    /// already whole is not fetched again), then its own, which completes it (<see cref="FetchAsync"/>).
    /// <paramref name="progress"/> gets the bytes of all of them.
    /// </summary>
    public static async Task<OfflineCopy> FetchTitleAsync(JellyfinClient client, OfflineCopy copy, IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        if (copy.Parts.Count == 0) return await FetchAsync(client, copy, progress, ct);
        var parts = copy.Parts.Select(x => ReadOne(x.Folder) ?? x).ToList();
        long before = 0;
        for (var i = 0; i < parts.Count; i++)
        {
            var after = parts.Skip(i + 1).Sum(x => x.Size) + copy.Size;
            parts[i] = await FetchAsync(client, parts[i], progress is null ? null : new Within(progress, before, after), ct);
            before += parts[i].Size;
        }
        return await FetchAsync(client, copy with { Parts = parts }, progress is null ? null : new Within(progress, before, 0), ct);
    }
    /// <summary>One file's progress as its title's: the files before it come, those after it still to come.</summary>
    private sealed class Within(IProgress<(long Done, long Total)> title, long before, long after) : IProgress<(long Done, long Total)>
    {
        public void Report((long Done, long Total) value) => title.Report((before + value.Done, before + value.Total + after));
    }
    /// <summary>
    /// What a finished copy lacks: its file deleted by hand, or its folder out of sight (its drive unplugged). Null when it is
    /// there, or not finished. Said when Jellyfin cannot stream the title instead (B2-8).
    /// </summary>
    public static string? Missing(OfflineCopy copy) =>
        !copy.Complete || File.Exists(copy.VideoPath) ? null
        : Directory.Exists(copy.Folder) ? L($"Le fichier gardé de « {copy.Item.DisplayTitle} » n’est plus là : retire ce titre, puis garde-le de nouveau quand Jellyfin répondra.", $"The kept file of “{copy.Item.DisplayTitle}” is gone: remove the title, then keep it again once Jellyfin answers.")
        : L($"« {copy.Item.DisplayTitle} » est gardé sur un disque introuvable : rebranche-le.", $"“{copy.Item.DisplayTitle}” is kept on a drive that can’t be found: plug it back in.");
    /// <summary>The copy kept under this id: a title, or one of the other files of a title in several parts.</summary>
    public static OfflineCopy? Find(IEnumerable<OfflineCopy> copies, string id)
    {
        foreach (var copy in copies)
        {
            if (copy.Item.Id == id) return copy;
            if (copy.Parts.FirstOrDefault(x => x.Item.Id == id) is { } part) return part;
        }
        return null;
    }

    /// <summary>
    /// Fetches the video (resumed from its part when Jellyfin allows it), then the external subtitles, and marks the copy
    /// complete. <paramref name="progress"/> gets the bytes done and the total.
    /// </summary>
    public static async Task<OfflineCopy> FetchAsync(JellyfinClient client, OfflineCopy copy, IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        if (copy.Complete && System.IO.File.Exists(copy.VideoPath)) return copy;
        Directory.CreateDirectory(copy.Folder);
        // The video came whole before, and only its subtitles did not (Mira closed, Jellyfin gone): never fetched again.
        if (VideoDone(copy) is { } whole) { progress?.Report((whole, whole)); return await FetchSubtitlesAsync(client, copy with { Size = whole }, ct); }
        var done = System.IO.File.Exists(copy.PartPath) ? new FileInfo(copy.PartPath).Length : 0;
        // The size of the file the part comes from, kept in the manifest (the copy in hand may be older than it).
        var before = Read(copy.Folder) is { Size: > 0 } saved ? saved.Size : copy.Size;
        // All of it received, and only its last step failed (an antivirus held the file, Mira closed right then): asked for
        // what follows its end, Jellyfin refuses, and the whole film came a second time.
        if (done > 0 && done == before) return await FinishAsync(client, copy with { Size = done }, done, progress, ct);
        var response = await client.DownloadAsync(copy.Item.Id, done, ct);
        try
        {
            // Jellyfin sent the whole file again (no range), or the part is no longer of this file: from the start.
            if (done > 0 && response.StatusCode != HttpStatusCode.PartialContent)
            {
                done = 0;
                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    response.Dispose();
                    // The part goes first (GPT-G01): cut again before the new start, its old bytes would be taken for this file's.
                    StartOver(copy);
                    copy = await ReadAgainAsync(client, copy, ct);
                    response = await client.DownloadAsync(copy.Item.Id, 0, ct);
                }
            }
            // The part is the start of the file Jellyfin had then: a file of another size now (a better version put in its
            // place) starts over, its tracks read again, never the end of one after the start of the other (as the iPhone).
            else if (done > 0 && before > 0 && response.Content.Headers.ContentRange?.Length is { } now && now != before)
            {
                response.Dispose(); done = 0;
                StartOver(copy);
                copy = await ReadAgainAsync(client, copy, ct);
                response = await client.DownloadAsync(copy.Item.Id, 0, ct);
            }
            var total = response.Content.Headers.ContentRange?.Length ?? (response.Content.Headers.ContentLength is { } length ? length + done : copy.Size);
            if (total > 0 && total != copy.Size) { copy = copy with { Size = total }; Save(copy); }
            if (FreeSpace(copy.Folder) is { } free && total - done > free - Reserve)
                throw new IOException(L($"Pas assez de place sur le disque pour garder « {copy.Item.DisplayTitle} » : il faut {SizeText(total - done)}, il reste {SizeText(Math.Max(0, free))}. Libère de la place ou choisis un autre dossier dans les Réglages.", $"Not enough disk space to keep “{copy.Item.DisplayTitle}”: it needs {SizeText(total - done)}, {SizeText(Math.Max(0, free))} is left. Free up some space or choose another folder in Settings."));
            progress?.Report((done, total));
            await using (var output = new FileStream(copy.PartPath, done > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16, useAsync: true))
            await using (var input = await response.Content.ReadAsStreamAsync(ct))
            {
                var buffer = new byte[1 << 17]; var reported = DateTime.UtcNow;
                while (true)
                {
                    // A connection that stops sending without closing would wait forever: a minute without a byte ends it.
                    using var silence = CancellationTokenSource.CreateLinkedTokenSource(ct); silence.CancelAfter(TimeSpan.FromMinutes(1));
                    int read;
                    try { read = await input.ReadAsync(buffer, silence.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new HttpRequestException(L("Jellyfin a cessé d’envoyer le fichier.", "Jellyfin stopped sending the file.")); }
                    if (read == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, read), ct); done += read;
                    if (DateTime.UtcNow - reported > TimeSpan.FromMilliseconds(250)) { reported = DateTime.UtcNow; progress?.Report((done, total)); }
                }
            }
            if (total > 0 && done < total) throw new HttpRequestException(L("Le fichier a été coupé avant la fin. Mira le reprendra là où il s’est arrêté.", "The file was cut off before the end. Mira will pick it up where it stopped."));
        }
        finally { response.Dispose(); }
        return await FinishAsync(client, copy, done, progress, ct);
    }
    /// <summary>The video, all received, takes its name (tried again while an antivirus or an indexer reads it), then its subtitles.</summary>
    private static async Task<OfflineCopy> FinishAsync(JellyfinClient client, OfflineCopy copy, long size, IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        await global::Mira.Core.MediaImporter.MoveAsync(copy.PartPath, copy.VideoPath, ct, overwrite: true);
        progress?.Report((size, size));
        return await FetchSubtitlesAsync(client, copy, ct);
    }
    /// <summary>A part of another file than Jellyfin's now: deleted before the new size is written down.</summary>
    private static void StartOver(OfflineCopy copy)
    {
        try { System.IO.File.Delete(copy.PartPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    /// <summary>The copy with the file Jellyfin describes now (its tracks, its external subtitles), when it changed since.</summary>
    private static async Task<OfflineCopy> ReadAgainAsync(JellyfinClient client, OfflineCopy copy, CancellationToken ct)
    {
        if ((await client.ItemAsync(copy.Item.Id, ct)).OwnSource is not { } source) return copy;
        copy = copy with { Source = source, Size = source.Size ?? 0 };
        Save(copy);
        return copy;
    }
    /// <summary>
    /// The video's size when it is already whole in the folder: named so only once complete, at the size Jellyfin said, which
    /// its manifest keeps (the copy in hand may be older than that answer). Null otherwise.
    /// </summary>
    private static long? VideoDone(OfflineCopy copy)
    {
        var size = Read(copy.Folder) is { Size: > 0 } saved ? saved.Size : copy.Size;
        try { return size > 0 && new FileInfo(copy.VideoPath) is { Exists: true } video && video.Length == size ? size : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
    /// <summary>The external subtitles beside the video, then the copy marked complete.</summary>
    private static async Task<OfflineCopy> FetchSubtitlesAsync(JellyfinClient client, OfflineCopy copy, CancellationToken ct)
    {
        var subtitles = new List<OfflineSubtitle>();
        foreach (var stream in copy.Source?.MediaStreams.Where(x => x.Type == "Subtitle" && x.IsExternal) ?? [])
        {
            var name = $"subtitle-{stream.Index}.{SubtitleExtension(stream.Codec)}";
            try
            {
                var bytes = await client.SubtitleFileAsync(copy.Item.Id, copy.Source!.Id, stream.Index, SubtitleExtension(stream.Codec), ct);
                await System.IO.File.WriteAllBytesAsync(Path.Combine(copy.Folder, name), bytes, ct);
                subtitles.Add(new(name, stream.Index, stream.Language, stream.DisplayTitle));
            }
            // A subtitle Jellyfin cannot give, or not within its 12 s, leaves the film watchable: it is only missing from the list.
            catch (Exception ex) when (ex is HttpRequestException or HttpIOException || ex is OperationCanceledException && !ct.IsCancellationRequested) { }
        }
        copy = copy with { Complete = true, Subtitles = subtitles };
        Save(copy);
        return copy;
    }
    /// <summary>Kept free beyond the file, so that a copy never fills the disk.</summary>
    public const long Reserve = 1L << 30;
    /// <summary>Free bytes on the disk of <paramref name="folder"/> itself (<see cref="Volumes.FreeSpace"/>), or null when it cannot be told.</summary>
    public static long? FreeSpace(string folder) => Volumes.FreeSpace(folder);

    /// <summary>
    /// The episode after <paramref name="episode"/> among the copies, in the order of the series: what plays next when
    /// Jellyfin is out of reach.
    /// </summary>
    public static OfflineCopy? NextEpisode(IEnumerable<OfflineCopy> copies, MediaItem episode) =>
        episode.Type != "Episode" || episode.SeriesId is not { } series ? null : copies
            .Where(x => x.Complete && x.Item.Type == "Episode" && x.Item.SeriesId == series && Order(x.Item).CompareTo(Order(episode)) > 0)
            .OrderBy(x => Order(x.Item)).FirstOrDefault();
    private static (int, int) Order(MediaItem item) => (item.ParentIndexNumber ?? 0, item.IndexNumber ?? 0);
    /// <summary>The copies as the « Sur ce PC » page lists them: a series' episodes together, in order, films by date kept.</summary>
    public static List<OfflineCopy> Ordered(IEnumerable<OfflineCopy> copies)
    {
        var list = copies.ToList();
        var newest = list.GroupBy(x => x.Item.SeriesId ?? x.Item.Id).ToDictionary(x => x.Key, x => x.Max(c => c.Added));
        return list.OrderByDescending(x => newest[x.Item.SeriesId ?? x.Item.Id]).ThenBy(x => x.Item.SeriesId ?? x.Item.Id).ThenBy(x => Order(x.Item)).ToList();
    }

    /// <summary>« 850 Mo », « 4,2 Go », « 12 Go », « 1,4 To » (a whole series: TitleStorage).</summary>
    public static string SizeText(long bytes) => bytes >= 1L << 40
        ? (bytes / (double)(1L << 40)).ToString(bytes >= 10L << 40 ? "0" : "0.0", Culture) + L(" To", " TB")
        : bytes >= 1L << 30
        ? (bytes / (double)(1L << 30)).ToString(bytes >= 10L << 30 ? "0" : "0.0", Culture) + L(" Go", " GB")
        : Math.Max(1, (int)Math.Round(bytes / (double)(1L << 20))) + L(" Mo", " MB");
    /// <summary>The video's extension: that of Jellyfin's file, else its container (« mkv », « mp4 »).</summary>
    public static string Extension(MediaSource source)
    {
        var fromPath = source.Path is { } path ? Path.GetExtension(path.Replace('\\', '/')).TrimStart('.') : "";
        foreach (var candidate in new[] { fromPath }.Concat((source.Container ?? "").Split(',')))
        {
            var extension = candidate.Trim().ToLowerInvariant();
            if (extension.Length is > 0 and <= 5 && extension.All(char.IsAsciiLetterOrDigit)) return extension;
        }
        return "mkv";
    }
    /// <summary>A subtitle kept in its own format when mpv reads it, else converted to SubRip by Jellyfin.</summary>
    public static string SubtitleExtension(string? codec) => codec?.ToLowerInvariant() switch
    {
        "ass" => "ass",
        "ssa" => "ssa",
        "webvtt" or "vtt" => "vtt",
        _ => "srt"
    };
    private static string SafeName(string name) => new string(name.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_').ToArray()) is { Length: > 0 } safe && !safe.StartsWith('.') ? safe : "_";
}
