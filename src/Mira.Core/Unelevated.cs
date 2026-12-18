using System.Text;

namespace Mira.Core;

/// <summary>
/// Mira for Windows never stays « Run as administrator » (Dell, 2026-12-11: the installed 0.9.29 ran elevated, and every
/// update by the clock kept it so, Setup and the Mira it reopens inheriting its rights). Started elevated while the
/// person's own unelevated rights exist beside them (a split token, UAC on), Mira starts itself again with them, through
/// the shell's token (<c>Services/UnelevatedStart.cs</c>), and the elevated start ends. What Mira really needs as an
/// administrator (Jellyfin's service and firewall, an installer) is asked for one step at a time, by Windows' prompt.
/// </summary>
public static class Unelevated
{
    /// <summary>First argument of the unelevated start: it never tries again, even if Windows elevated it anyway.</summary>
    public const string Marker = "--unelevated";

    /// <summary>Windows' <c>TOKEN_ELEVATION_TYPE</c>.</summary>
    public enum Token
    {
        /// <summary>No second token: UAC off, the built-in Administrator account or a standard account.</summary>
        Default = 1,
        /// <summary>Elevated, the unelevated rights of the same sign-in existing beside them.</summary>
        Full = 2,
        Limited = 3,
    }

    /// <summary>
    /// Whether this start of Mira should hand over to an unelevated one: only when elevated beside unelevated rights, not
    /// already handed over, not a harness (it watches the very process it started) and not a copy kept in a folder that
    /// only an administrator can write (Program Files, Windows: such a copy could no longer update itself).
    /// </summary>
    public static bool ShouldRestart(Token token, bool handedOver, bool harness, string appFolder, IEnumerable<string?> protectedFolders)
    {
        if (token != Token.Full || handedOver || harness) return false;
        var folder = Normal(appFolder);
        return !protectedFolders.Any(root => !string.IsNullOrWhiteSpace(root) && folder.StartsWith(Normal(root), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The arguments of a start without the <see cref="Marker"/> that only <see cref="ShouldRestart"/> reads.</summary>
    public static string[] WithoutMarker(string[] args, out bool handedOver)
    {
        handedOver = args.Length > 0 && args[0] == Marker;
        return handedOver ? args[1..] : args;
    }

    /// <summary>
    /// The arguments handed over, a profile folder given by <c>--data</c> as the full path this start read it as
    /// (<paramref name="profile"/>): the unelevated start begins in Mira's own folder, where a relative one named
    /// another profile, without a word (GPT-S06).
    /// </summary>
    public static string[] WithProfile(string[] args, string profile)
    {
        var at = Array.IndexOf(args, "--data");
        if (at < 0 || at + 1 >= args.Length) return args;
        var handed = (string[])args.Clone(); handed[at + 1] = profile;
        return handed;
    }

    /// <summary>
    /// The command line of the unelevated start: the executable, the <see cref="Marker"/> then the same arguments, each quoted
    /// the way Windows splits them again (<c>CommandLineToArgvW</c>): a mira:// link or a profile path arrives unchanged.
    /// </summary>
    public static string CommandLine(string executable, IEnumerable<string> args)
    {
        // The executable always in quotes, never escaped: Windows reads its own name that way (a path holds no quote).
        var line = new StringBuilder("\"").Append(executable).Append("\" ").Append(Marker);
        foreach (var arg in args) line.Append(' ').Append(Quote(arg));
        return line.ToString();
    }

    public static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0) return arg;
        var quoted = new StringBuilder("\"");
        for (var i = 0; ; i++)
        {
            var slashes = 0;
            while (i < arg.Length && arg[i] == '\\') { slashes++; i++; }
            // Backslashes before the closing quote or a quote of the text are doubled; elsewhere they stay as they are.
            if (i == arg.Length) { quoted.Append('\\', slashes * 2); break; }
            if (arg[i] == '"') quoted.Append('\\', slashes * 2 + 1).Append('"');
            else quoted.Append('\\', slashes).Append(arg[i]);
        }
        return quoted.Append('"').ToString();
    }

    private static string Normal(string path) => path.Replace('/', '\\').TrimEnd('\\') + "\\";
}
