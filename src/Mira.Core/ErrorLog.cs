using System.Diagnostics;

namespace Mira.Core;

/// <summary>
/// errors.log in the profile: the type of an unexpected error, the method that failed and the way there through Mira's
/// own code, enough to find the fault from one line. Never the message: HTTP errors can contain credentials or private
/// media paths; never a file of the build either. 256 KB at most.
/// </summary>
public static class ErrorLog
{
    /// <summary>Mira's own methods kept on the way to the failure, the closest first.</summary>
    public const int Frames = 6;

    public static void Append(string directory, Exception exception) => Write(directory, Line(exception));

    /// <summary>An error nothing could catch (another thread): written before the process ends, so that the next start can tell.</summary>
    public static void AppendFatal(string directory, Exception exception) { Write(directory, "Fatal: " + Line(exception)); Remember(directory, Trouble.Closed); }

    /// <summary>What went wrong last time, said at the next start with a way to export a report (<see cref="Trouble"/>).</summary>
    public enum Trouble { None, Froze, Closed }

    /// <summary>
    /// Remembers that Mira froze or ended on an error, for the next start (<see cref="TakeTrouble"/>): the person who saw it
    /// is told where the report is, which a friend would never find in Help by themselves. An end wins over a freeze.
    /// </summary>
    public static void Remember(string directory, Trouble trouble)
    {
        try
        {
            var file = Path.Combine(directory, TroubleFile);
            if (trouble == Trouble.Froze && File.Exists(file)) return;
            Directory.CreateDirectory(directory); File.WriteAllText(file, trouble.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>What <see cref="Remember"/> kept, once: the file goes as it is read.</summary>
    public static Trouble TakeTrouble(string directory)
    {
        var file = Path.Combine(directory, TroubleFile);
        try
        {
            if (!File.Exists(file)) return Trouble.None;
            var text = File.ReadAllText(file).Trim(); File.Delete(file);
            return Enum.TryParse<Trouble>(text, out var trouble) && trouble != Trouble.None ? trouble : Trouble.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Trouble.None; }
    }
    private const string TroubleFile = "last-trouble";

    /// <summary>Something Mira put right by itself, worth knowing when it comes back: names of types, never anything of the person's.</summary>
    public static void Note(string directory, string note) => Write(directory, note);

    /// <summary>
    /// « Type Declaring.Method · in Mira's methods &lt; … » then the same for the inner error that the outer one only carries
    /// (an AggregateException, a static constructor, a call through reflection, a XAML parse), two levels at most: one line, the format of every older line kept.
    /// </summary>
    public static string Line(Exception exception)
    {
        var parts = new List<string>();
        for (var (current, depth) = (exception, 0); current is not null && depth < 3; current = Inner(current), depth++)
        {
            var site = current.TargetSite is { } method ? $" {method.DeclaringType?.FullName}.{method.Name}" : "";
            var way = Way(current);
            parts.Add((depth == 0 ? "" : "inner ") + current.GetType().Name + site + (way.Count == 0 ? "" : " · in " + string.Join(" < ", way)));
        }
        return string.Join(" · ", parts);
    }

    private static Exception? Inner(Exception exception) =>
        exception is AggregateException { InnerExceptions.Count: > 0 } many ? many.InnerExceptions[0] : exception.InnerException;

    /// <summary>Mira's methods on the stack, by name only (no file, no line: they would name the build's folders).</summary>
    private static List<string> Way(Exception exception)
    {
        var way = new List<string>();
        try
        {
            foreach (var frame in new StackTrace(exception, false).GetFrames())
            {
                if (frame.GetMethod() is not { DeclaringType: { } type } method || type.Namespace?.StartsWith("Mira", StringComparison.Ordinal) != true) continue;
                var name = Name(type, method.Name);
                if (way.Count == 0 || way[^1] != name) way.Add(name);
                if (way.Count == Frames) break;
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException) { }
        return way;
    }

    /// <summary>
    /// An async method or a lambda the way it was written: <c>MainWindow+&lt;ActivateConnectionAsync&gt;d__1063.MoveNext</c> is
    /// <c>MainWindow.ActivateConnectionAsync</c>, <c>MainWindow+&lt;&gt;c__DisplayClass12_0.&lt;Open&gt;b__0</c> is <c>MainWindow.Open (lambda)</c>.
    /// </summary>
    internal static string Name(Type type, string method)
    {
        var lambda = false;
        while (type.Name.StartsWith('<') && type.DeclaringType is { } outer)
        {
            // <Name>d__12: an async method or an iterator, named by its own type.
            var end = type.Name.IndexOf('>');
            if (end > 1 && method is "MoveNext") { method = type.Name[1..end]; }
            else lambda = true;
            type = outer;
        }
        if (method.StartsWith('<'))
        {
            var end = method.IndexOf('>');
            if (end > 1) method = method[1..end];
            lambda = true;
        }
        var owner = type.DeclaringType is { } parent ? parent.Name + "." + type.Name : type.Name;
        return $"{owner}.{method}" + (lambda ? " (lambda)" : "");
    }

    private static void Write(string directory, string line)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var log = Path.Combine(directory, "errors.log");
            if (File.Exists(log) && new FileInfo(log).Length > 256 * 1024) File.Move(log, log + ".old", true);
            File.AppendAllText(log, $"{DateTimeOffset.Now:O} {line}\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
