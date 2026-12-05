using System.IO;

namespace Mira.Jellyfin;

/// <summary>
/// The ffmpeg program Jellyfin uses, as a path that exists. Started without « --ffmpeg » and with no EncoderAppPath in
/// encoding.xml, Jellyfin's EncoderPath is the bare name « ffmpeg » (its log: « FFmpeg: "ffmpeg" »), which Windows
/// starts from Jellyfin's folder or the PATH, adding « .exe ». File.Exists("ffmpeg") is false there, so « Sync
/// automatically » answered « no-reference » at once and automatic subtitles were never aligned (seen on the Dell's
/// Jellyfin 12.4, 2026-12-05). Free of Jellyfin, for the tests.
/// </summary>
public static class FfmpegPath
{
    /// <summary>Jellyfin's ffmpeg as a full path, or null when there is none.</summary>
    public static string? Resolve(string? configured) =>
        Resolve(configured, AppContext.BaseDirectory, Environment.CurrentDirectory, Environment.GetEnvironmentVariable("PATH"), OperatingSystem.IsWindows(), File.Exists);

    public static string? Resolve(string? configured, string program, string current, string? path, bool windows, Func<string, bool> exists)
    {
        if (string.IsNullOrWhiteSpace(configured)) return null;
        var names = windows && !Path.HasExtension(configured) ? new[] { configured, configured + ".exe" } : [configured];
        // A path with a folder in it is taken as it is (from the current folder when relative).
        if (Path.IsPathRooted(configured) || configured.IndexOfAny(['/', '\\']) >= 0)
            return names.Select(x => Path.IsPathRooted(x) ? x : Path.GetFullPath(Path.Combine(current, x))).FirstOrDefault(exists);
        // A bare name: where Windows looks for a program started by its name (the program's folder, the current folder,
        // then the PATH); Linux and macOS look in the PATH only.
        var folders = (windows ? new[] { program, current } : [])
            .Concat((path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.Trim('"')))
            .Where(x => x.Length > 0);
        return folders.SelectMany(folder => names.Select(name => Path.Combine(folder, name))).FirstOrDefault(exists);
    }
}
