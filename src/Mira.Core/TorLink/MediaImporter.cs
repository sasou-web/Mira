using System.Runtime.InteropServices;

namespace Mira.Core;

/// <summary>
/// Move: the download itself goes into the library. On the same drive it is renamed: instant, nothing written, no
/// extra space. Between two drives the data has to cross: each file is copied, then removed from TorLink's folder at
/// once, one file at a time. KeepSeeding: a hard link on the same NTFS drive, so TorLink keeps sharing without a
/// second copy; where no link is possible, the file moves as with Move. Neither mode leaves a download twice on disk.
/// </summary>
/// <summary>
/// KeepSeeding: a hard link where the drive allows it, otherwise moved. Move: moved. Share: never takes anything from the
/// download (qBittorrent may still share it: a private tracker's 72 hours): a hard link, otherwise a copy.
/// </summary>
public enum ImportMode { KeepSeeding, Move, Share }

/// <summary><paramref name="Transient"/>: a reason that passes (file in use, disk full, access refused): worth a new attempt later.</summary>
public sealed record ImportFailure(ImportOperation Operation, string Reason, bool Transient = false);

/// <summary>
/// Canceled: the pass stopped early (Mira closing); what is listed was done and stays done. Copied: a copy stayed
/// beside its source, which was in use and could not be removed. OtherDrive: files crossed from another drive.
/// Held: extras past the batch asked for, left where they are for later (<see cref="ExtrasBatches"/>).
/// </summary>
public sealed record ImportResult(IReadOnlyList<ImportOperation> Placed, IReadOnlyList<ImportOperation> AlreadyThere, IReadOnlyList<ImportFailure> Conflicts, IReadOnlyList<ImportFailure> Failures, bool Linked, bool Copied, bool Moved, bool Canceled = false, bool OtherDrive = false, IReadOnlyList<ImportOperation>? Held = null)
{
    public string? Method => Copied ? L("copie", "copy") : Moved ? (OtherDrive ? L("déplacement depuis un autre disque", "move from another drive") : L("déplacement", "move")) : Linked ? L("lien physique", "hard link") : null;
}

/// <summary>Executes an import plan. Never replaces an existing file and never writes outside the plan's library folder.</summary>
public static class MediaImporter
{
    /// <summary>Copies are written under this suffix, then renamed: Jellyfin never sees half a video.</summary>
    public const string PartialSuffix = ".mira-part";

    /// <summary>
    /// Places the plan's files; <paramref name="extras"/>: how many bonus videos not yet in the library it places at
    /// most, the others are held (<see cref="ImportResult.Held"/>).
    /// </summary>
    public static async Task<ImportResult> ExecuteAsync(ImportPlan plan, ImportMode mode, CancellationToken ct = default, int extras = int.MaxValue)
    {
        var placed = new List<ImportOperation>(); var already = new List<ImportOperation>(); var held = new List<ImportOperation>();
        var conflicts = new List<ImportFailure>(); var failures = new List<ImportFailure>();
        bool linked = false, copied = false, moved = false, canceled = false, otherDrive = false;
        if (plan.LibraryRoot is null) return new(placed, already, conflicts, failures, linked, copied, moved);
        var roots = plan.Roots.Select(x => Path.GetFullPath(x).TrimEnd('\\', '/') + Path.DirectorySeparatorChar).ToList();
        try
        {
            // Videos first: a subtitle never arrives before its film.
            foreach (var operation in plan.Operations.OrderBy(x => x.Role switch { "video" => 0, "extra" => 1, _ => 2 }))
            {
                ct.ThrowIfCancellationRequested();
                string destination;
                try { destination = Path.GetFullPath(operation.Destination); }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { failures.Add(new(operation, L("Nom de destination invalide.", "Invalid destination name."))); continue; }
                if (!roots.Any(root => destination.StartsWith(root, StringComparison.OrdinalIgnoreCase)) || !(ReleaseName.IsVideo(destination) || ReleaseName.IsSubtitle(destination)))
                { failures.Add(new(operation, L("Destination refusée.", "Destination refused."))); continue; }
                var source = new FileInfo(operation.Source);
                if (!source.Exists || source.Attributes.HasFlag(FileAttributes.ReparsePoint)) { failures.Add(new(operation, L("Fichier source introuvable.", "Source file not found."))); continue; }
                var target = new FileInfo(destination);
                if (target.Exists)
                {
                    // Same size: an earlier run already placed it. Otherwise it is someone else's file, left untouched.
                    if (target.Length == source.Length) already.Add(operation);
                    else conflicts.Add(new(operation, L("Un autre fichier porte déjà ce nom.", "Another file already has this name.")));
                    continue;
                }
                if (operation.Role == "extra" && extras-- <= 0) { held.Add(operation); continue; }
                try
                {
                    Directory.CreateDirectory(target.DirectoryName!);
                    if (mode is ImportMode.KeepSeeding or ImportMode.Share && TryHardLink(source.FullName, destination)) { linked = true; JellyfinServiceAccess.ShareWithFolder(destination); }
                    else if (mode == ImportMode.Share) { await CopyAsync(source.FullName, destination, ct); copied = true; JellyfinServiceAccess.ShareWithFolder(destination); }
                    else if (SameVolume(source.FullName, destination)) { await MoveAsync(source.FullName, destination, ct); moved = true; JellyfinServiceAccess.ShareWithFolder(destination); }
                    else
                    {
                        // Another drive: copied under a temporary name, then the download is removed right away, so at
                        // most one file exists twice, for the time of its copy.
                        await CopyAsync(source.FullName, destination, ct);
                        try { File.Delete(source.FullName); moved = otherDrive = true; }
                        // Still in use by another program: both stay, and the entry says it is a copy.
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { copied = true; }
                    }
                    placed.Add(operation);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add(new(operation, Reason(ex), Transient: true)); }
            }
        }
        // Closing Mira: the files already placed are reported, so that they stay tracked.
        catch (OperationCanceledException) { canceled = true; }
        return new(placed, already, conflicts, failures, linked, copied, moved, canceled, otherDrive, held);
    }

    /// <summary>
    /// Removes the folders a move left empty, walking up to the nearest library root. A root is never removed,
    /// even when one library folder sits inside another (an anime folder inside the series one).
    /// </summary>
    /// <param name="leftover">A file that goes with its folder when nothing else is in it (<see cref="TorLinkState.Playlist"/>).</param>
    public static void PruneEmptyFolders(IEnumerable<string?> folders, IEnumerable<string?> roots, string? leftover = null)
    {
        var limits = roots.OfType<string>().Where(x => x.Trim().Length > 0).Select(x => Path.GetFullPath(x).TrimEnd('\\', '/')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool Inside(string folder) => limits.Any(root => folder.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        bool IsRoot(string folder) => limits.Any(root => string.Equals(folder, root, StringComparison.OrdinalIgnoreCase));
        foreach (var start in folders.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Length))
        {
            var folder = Path.GetFullPath(start).TrimEnd('\\', '/');
            while (folder.Length > 0 && Inside(folder) && !IsRoot(folder))
            {
                try
                {
                    if (!Directory.Exists(folder)) break;
                    var left = Directory.EnumerateFileSystemEntries(folder).Take(2).ToList();
                    if (left is [var only] && string.Equals(Path.GetFileName(only), leftover, StringComparison.OrdinalIgnoreCase) && File.Exists(only)) File.Delete(only);
                    else if (left.Count > 0) break;
                    Directory.Delete(folder);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { break; }
                folder = (Path.GetDirectoryName(folder) ?? "").TrimEnd('\\', '/');
            }
        }
    }

    /// <summary>
    /// A rename on the same drive. A file just finished is often read for a moment by an antivirus or an indexer that
    /// does not allow it to move: tried again a few times over about 7 seconds before giving up.
    /// </summary>
    internal static async Task MoveAsync(string source, string destination, CancellationToken ct, bool overwrite = false)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { File.Move(source, destination, overwrite); return; }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33 && attempt < 3) { await Task.Delay(TimeSpan.FromSeconds(1 << attempt), ct); }
        }
    }

    private static async Task CopyAsync(string source, string destination, CancellationToken ct)
    {
        var temporary = destination + PartialSuffix;
        try
        {
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.Asynchronous))
            {
                output.SetLength(input.Length);
                await input.CopyToAsync(output, 1 << 20, ct);
            }
            File.SetLastWriteTimeUtc(temporary, File.GetLastWriteTimeUtc(source));
            File.Move(temporary, destination, false);
        }
        catch
        {
            try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>True when both paths name the same file on disk: the same path, or hard links of one file.</summary>
    public static bool IsSameFile(string a, string b)
    {
        try
        {
            if (string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase)) return true;
            if (!OperatingSystem.IsWindows() || !SameVolume(a, b)) return false;
            using var first = File.OpenHandle(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var second = File.OpenHandle(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return GetFileInformationByHandle(first, out var x) && GetFileInformationByHandle(second, out var y)
                && x.VolumeSerial == y.VolumeSerial && x.IndexHigh == y.IndexHigh && x.IndexLow == y.IndexLow;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>
    /// Both existing files are on one volume, mount points and junctions followed (Windows: the volume serial number of
    /// each file, elsewhere their path root): a rename between their folders moves no data. False when it cannot be told.
    /// </summary>
    public static bool OnSameVolume(string a, string b)
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return SameVolume(Path.GetFullPath(a), Path.GetFullPath(b));
            using var first = File.OpenHandle(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var second = File.OpenHandle(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return GetFileInformationByHandle(first, out var x) && GetFileInformationByHandle(second, out var y) && x.VolumeSerial == y.VolumeSerial;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>A second name for <paramref name="source"/> (Windows, same drive); false when none could be made.</summary>
    public static bool TryHardLink(string source, string destination) =>
        OperatingSystem.IsWindows() && SameVolume(source, destination) && CreateHardLink(Extended(destination), Extended(source), IntPtr.Zero);
    // The real volume, mount points followed: a library on a drive mounted in a folder of C: is not on C:.
    private static bool SameVolume(string a, string b) => Volumes.Shared(a, b);
    // Win32 calls need the extended prefix beyond MAX_PATH; .NET adds it itself for its own file APIs.
    private static string Extended(string path) => path.Length < 240 || path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path
        : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    private static string Reason(Exception ex) => ex switch
    {
        UnauthorizedAccessException => L("Accès refusé au dossier de la bibliothèque.", "Access to the library folder denied."),
        IOException io when (io.HResult & 0xFFFF) is 112 or 39 => L("Espace disque insuffisant.", "Not enough disk space."),
        IOException io when (io.HResult & 0xFFFF) is 32 or 33 => L("Fichier utilisé par une autre application.", "File in use by another app."),
        _ => L("Le fichier n’a pas pu être placé dans la bibliothèque.", "The file couldn’t be put in the library.")
    };

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);
    // BY_HANDLE_FILE_INFORMATION: FILETIME fields are 4-byte aligned.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FileInformation
    {
        public uint Attributes; public long Created, Accessed, Written; public uint VolumeSerial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, out FileInformation information);
}
