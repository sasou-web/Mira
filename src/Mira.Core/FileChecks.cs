using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>What happened to a file read again (<see cref="FileChecks.Judge"/>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FileTrouble>))]
public enum FileTrouble { Damaged, CutShort, Gone }

/// <summary>A file of the library as Mira last read it: its size, its date, its fingerprint (SHA-256), when.</summary>
public sealed record CheckedFile
{
    public string Path { get; init; } = "";
    public long Size { get; init; }
    /// <summary>Last written, UTC ticks: a file changed on purpose (replaced, re-encoded) has a new date.</summary>
    public long Written { get; init; }
    public string Hash { get; init; } = "";
    public DateTimeOffset Checked { get; init; }
}

/// <summary>A file to replace: the title it holds, what happened, since when.</summary>
public sealed record FileProblem
{
    public string Path { get; init; } = "";
    public string ItemId { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Quality { get; init; }
    public FileTrouble Kind { get; init; }
    public DateTimeOffset Since { get; init; }
    /// <summary>When it last read the same.</summary>
    public DateTimeOffset LastGood { get; init; }
    /// <summary>Its size now and before (a file cut short).</summary>
    public long Size { get; init; }
    public long Was { get; init; }
}

/// <summary>A title's file to read (<see cref="FileChecks.Due"/>).</summary>
public sealed record CheckTarget(string ItemId, string Title, string Path, string? Quality);

/// <summary>Mira's record of the library's files (<c>mira-file-checks.json</c> in Mira's data on Jellyfin's PC).</summary>
public sealed record FileCheckBook
{
    public int Version { get; init; } = 1;
    public List<CheckedFile> Files { get; init; } = [];
    public List<FileProblem> Problems { get; init; } = [];
    /// <summary>The pass under way: when it began, how many files it had to read, how many are read.</summary>
    public DateTimeOffset? PassStarted { get; init; }
    public int PassTotal { get; init; }
    public int PassDone { get; init; }
    /// <summary>The last pass ended: when, and how many files read the same.</summary>
    public DateTimeOffset? PassEnded { get; init; }
    public int Same { get; init; }
}

/// <summary>
/// Files checked over time (idea 5 of 2026-11-18, maquette 5 B, ogsas, 2026-12-04): at night (1:00 to 7:00) on Jellyfin's
/// PC, while nobody watches, Mira reads each file of the library and keeps its fingerprint, then reads it again every three
/// months. A file whose fingerprint changed while its size and date didn't is damaged (the drive, not a person, changed
/// it); smaller with the same date, cut short; missing while its drive answers, gone. A file with a new date was changed
/// on purpose: its new fingerprint is kept without a word.
/// </summary>
public static class FileChecks
{
    public const string FileName = "mira-file-checks.json";
    /// <summary>A file read again three months after its last reading.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromDays(90);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static string Write(FileCheckBook book) => JsonSerializer.Serialize(book, Json);
    public static FileCheckBook? Read(string text)
    {
        try { return JsonSerializer.Deserialize<FileCheckBook>(text, Json) is { Version: 1 } book ? book : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>The night's hours: from 1:00 to 7:00, local time.</summary>
    public static bool Night(DateTime local) => local.Hour is >= 1 and < 7;

    /// <summary>
    /// The files to read now, never read first, then the longest unread; read less than <see cref="Every"/> ago: not due, except a file to replace (each night: replaced, it leaves the list).
    /// A file listed twice (two titles, one file) once.
    /// </summary>
    public static List<CheckTarget> Due(FileCheckBook book, IEnumerable<CheckTarget> targets, DateTimeOffset now)
    {
        var known = book.Files.GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var troubled = book.Problems.Select(x => x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return targets.Where(x => x.Path.Length > 0).DistinctBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .Select(x => (Target: x, Last: known.GetValueOrDefault(x.Path)?.Checked))
            .Where(x => x.Last is null || now - x.Last >= Every || troubled.Contains(x.Target.Path) && now - x.Last >= TimeSpan.FromHours(12))
            .OrderBy(x => x.Last ?? DateTimeOffset.MinValue).ThenBy(x => x.Target.Path, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Target).ToList();
    }

    /// <summary>
    /// The file read again: <paramref name="exists"/> false = gone (asked only while its drive answers, its record kept: still the reference if it comes back); a new date =
    /// changed on purpose; same date, other size = cut short (smaller) or damaged; same date and size: its fingerprint
    /// (<paramref name="hash"/>, read only then) decides. The record to keep (null for a file never read and not there) and the trouble, if any.
    /// </summary>
    public static (CheckedFile? Record, FileTrouble? Trouble) Judge(CheckedFile? before, string path, bool exists, long size, long written, Func<string> hash, DateTimeOffset now)
    {
        if (!exists) return (before, before is null ? null : FileTrouble.Gone);
        if (before is not null && before.Written == written && before.Size != size)
            return (before, size < before.Size ? FileTrouble.CutShort : FileTrouble.Damaged);
        var fingerprint = hash();
        var record = new CheckedFile { Path = path, Size = size, Written = written, Hash = fingerprint, Checked = now };
        if (before is null || before.Written != written) return (record, null);
        return string.Equals(before.Hash, fingerprint, StringComparison.OrdinalIgnoreCase) ? (record, null) : (before, FileTrouble.Damaged);
    }

    /// <summary>
    /// <paramref name="book"/> with the file's reading: its record kept, its problem added (once, its first date kept)
    /// or taken away when it reads well again.
    /// </summary>
    public static FileCheckBook Note(FileCheckBook book, CheckTarget target, CheckedFile? before, CheckedFile? record, FileTrouble? trouble, long size, DateTimeOffset now)
    {
        var files = book.Files.Where(x => !string.Equals(x.Path, target.Path, StringComparison.OrdinalIgnoreCase)).ToList();
        // A damaged or cut file keeps its good fingerprint: still the reference once it is replaced by the same file.
        if (record is not null) files.Add(trouble is null ? record : record with { Checked = now });
        var problems = book.Problems.Where(x => !string.Equals(x.Path, target.Path, StringComparison.OrdinalIgnoreCase)).ToList();
        if (trouble is { } kind)
        {
            var earlier = book.Problems.FirstOrDefault(x => string.Equals(x.Path, target.Path, StringComparison.OrdinalIgnoreCase) && x.Kind == kind);
            problems.Add(earlier ?? new FileProblem
            {
                Path = target.Path, ItemId = target.ItemId, Title = target.Title, Quality = target.Quality, Kind = kind, Since = now,
                LastGood = before?.Checked ?? now, Size = size, Was = before?.Size ?? 0,
            });
        }
        return book with { Files = files, Problems = problems };
    }

    /// <summary>« It's fine, keep it »: the problem gone, the file forgotten (read again the next night as a new one).</summary>
    public static FileCheckBook Keep(FileCheckBook book, string path) => book with
    {
        Files = book.Files.Where(x => !string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)).ToList(),
        Problems = book.Problems.Where(x => !string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)).ToList(),
    };

    /// <summary>Files no longer in the library (a title deleted, replaced by a better version): forgotten, with their problems.</summary>
    public static FileCheckBook Prune(FileCheckBook book, IEnumerable<CheckTarget> targets)
    {
        var paths = targets.Select(x => x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A gone file whose title Jellyfin still lists stays a problem; once Jellyfin forgot it, so does Mira.
        return book with { Files = book.Files.Where(x => paths.Contains(x.Path)).ToList(), Problems = book.Problems.Where(x => paths.Contains(x.Path)).ToList() };
    }

    /// <summary>A file's SHA-256, read to its end.</summary>
    public static string Fingerprint(Stream stream, CancellationToken ct = default)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 20];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) { ct.ThrowIfCancellationRequested(); hash.AppendData(buffer, 0, read); }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>What happened, on the row of « To replace ».</summary>
    public static string Line(FileProblem problem) => problem.Kind switch
    {
        FileTrouble.Damaged => L($"Abîmé : ne se relit plus pareil depuis le {Day(problem.Since)}. Il se relisait bien le {Day(problem.LastGood)}, et personne ne l’a réécrit.",
            $"Damaged: no longer reads the same since {Day(problem.Since)}. It did on {Day(problem.LastGood)}, and nothing has rewritten it."),
        FileTrouble.CutShort => L($"Tronqué : {OfflineCopies.SizeText(problem.Size)} alors qu’il faisait {OfflineCopies.SizeText(problem.Was)}.",
            $"Cut short: {OfflineCopies.SizeText(problem.Size)} where it had {OfflineCopies.SizeText(problem.Was)}."),
        _ => L($"Disparu : le fichier n’est plus là depuis le {Day(problem.Since)}. Jellyfin liste encore le titre.",
            $"Gone: the file has not been there since {Day(problem.Since)}. Jellyfin still lists the title."),
    };

    /// <summary>The line beside the queue: the pass under way, else the last one.</summary>
    public static string Summary(FileCheckBook book, bool reading)
    {
        if (book.PassStarted is not null && book.PassTotal > 0)
            return L($"Vérification des fichiers · {book.PassDone.ToString("N0", Culture)} sur {book.PassTotal.ToString("N0", Culture)}", $"Checking files · {book.PassDone.ToString("N0", Culture)} of {book.PassTotal.ToString("N0", Culture)}")
                + (reading ? "" : L(" · reprend cette nuit", " · goes on tonight"));
        if (book.PassEnded is not { } ended) return L("Les fichiers seront lus cette nuit", "Files will be read tonight");
        return book.Problems.Count == 0
            ? L($"Les {Count(book.Same, "fichier relu", "fichiers relus", "file reads", "files read")} à l’identique · {Day(ended)}", $"All {Count(book.Same, "file reads", "files read", "file reads", "files read")} the same · {Day(ended)}")
            : L($"{Count(book.Same, "autre fichier relu", "autres fichiers relus", "other file reads", "other files read")} à l’identique · {Day(ended)}", $"{Count(book.Same, "other file reads", "other files read", "other file reads", "other files read")} the same · {Day(ended)}");
    }
}
