using System.Text;
using Mira.Core;
using static TestSupport;

/// <summary>Mira for Windows started elevated hands over to an unelevated start: when, and with which command line.</summary>
internal static class UnelevatedTests
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        await test("Administrateur : Mira se relance sans les droits seulement s’il en a d’autres, une seule fois, jamais pour un banc d’essai", () =>
        {
            const string installed = @"C:\Users\Alex\AppData\Local\Programs\Mira\";
            string?[] roots = [@"C:\Program Files", @"C:\Program Files (x86)", @"C:\Windows", null, ""];
            Assert(Unelevated.ShouldRestart(Unelevated.Token.Full, false, false, installed, roots), "Elevated beside unelevated rights: restarted without them");
            Assert(!Unelevated.ShouldRestart(Unelevated.Token.Default, false, false, installed, roots), "UAC off or the built-in Administrator: no other rights to go back to");
            Assert(!Unelevated.ShouldRestart(Unelevated.Token.Limited, false, false, installed, roots), "Already unelevated");
            Assert(!Unelevated.ShouldRestart(Unelevated.Token.Full, true, false, installed, roots), "Handed over once already: never a loop");
            Assert(!Unelevated.ShouldRestart(Unelevated.Token.Full, false, true, installed, roots), "A harness watches the process it started");
            Assert(!Unelevated.ShouldRestart(Unelevated.Token.Full, false, false, @"C:\Program Files\Mira", roots), "A copy only an administrator can update: kept elevated");
            Assert(!Unelevated.ShouldRestart(Unelevated.Token.Full, false, false, @"c:/windows/Mira/", roots), "Case and slashes do not matter");
            Assert(Unelevated.ShouldRestart(Unelevated.Token.Full, false, false, @"C:\Program Files Mira\", roots), "Only inside the folder itself, not a name that starts the same");
            Assert(Unelevated.ShouldRestart(Unelevated.Token.Full, false, false, @"D:\Mira", roots), "A portable copy elsewhere");

            var marked = Unelevated.WithoutMarker([Unelevated.Marker, "--open", "mira://join?x=1"], out var handedOver);
            Assert(handedOver && marked.SequenceEqual(["--open", "mira://join?x=1"]), "The marker comes off before anything else reads the arguments");
            var plain = Unelevated.WithoutMarker(["--open", Unelevated.Marker], out handedOver);
            Assert(!handedOver && plain.Length == 2, "Only as the first argument: a link never carries it in");
            Assert(Unelevated.WithoutMarker([], out handedOver).Length == 0 && !handedOver, "No arguments");

            string[] args = ["--updated-from", "0.9.29", "--by-the-clock", "--data", @"D:\Mira profile\", "", "say \"hi\"", @"a\\b", @"tail\", "mira://join?code=a b&x=\"1\"", "\t"];
            var exe = @"C:\Users\Alex\AppData\Local\Programs\Mira\Mira.exe";
            var line = Unelevated.CommandLine(exe, args);
            Assert(line.StartsWith("\"" + exe + "\" " + Unelevated.Marker + " --updated-from 0.9.29 --by-the-clock --data \"D:\\Mira profile\\\\\" \"\"", StringComparison.Ordinal), line);
            var back = Split(line[(exe.Length + 3)..]);
            Assert(back.SequenceEqual([Unelevated.Marker, .. args]), "Split again by Windows: " + string.Join(" | ", back));
            Assert(Unelevated.Quote("plain") == "plain" && Unelevated.Quote("") == "\"\"", "Quoted only when needed");
            // A relative profile (« --data profile », run as administrator from another folder): handed over as the full path read.
            string[] relative = ["--open", "mira://x", "--data", "profile"];
            Assert(Unelevated.WithProfile(relative, @"D:\Work\profile").SequenceEqual(["--open", "mira://x", "--data", @"D:\Work\profile"]) && relative[3] == "profile", "The profile as read, the arguments left as they were");
            Assert(Unelevated.WithProfile(["--open", "mira://x"], @"D:\Mira\data").SequenceEqual(["--open", "mira://x"]) && Unelevated.WithProfile(["--data"], "x").SequenceEqual(["--data"]), "No profile given: nothing added");
            return Task.CompletedTask;
        });
    }

    /// <summary>The arguments after the executable, split as <c>CommandLineToArgvW</c> does.</summary>
    private static List<string> Split(string line)
    {
        var result = new List<string>(); var i = 0;
        while (true)
        {
            while (i < line.Length && line[i] is ' ' or '\t') i++;
            if (i >= line.Length) return result;
            var arg = new StringBuilder(); var quoted = false;
            while (i < line.Length && (quoted || line[i] is not (' ' or '\t')))
            {
                var slashes = 0;
                while (i < line.Length && line[i] == '\\') { slashes++; i++; }
                if (i < line.Length && line[i] == '"')
                {
                    arg.Append('\\', slashes / 2);
                    if (slashes % 2 == 1) { arg.Append('"'); i++; }
                    else if (quoted && i + 1 < line.Length && line[i + 1] == '"') { arg.Append('"'); i += 2; }
                    else { quoted = !quoted; i++; }
                }
                else
                {
                    arg.Append('\\', slashes);
                    if (i < line.Length && (quoted || line[i] is not (' ' or '\t'))) { arg.Append(line[i]); i++; }
                }
            }
            result.Add(arg.ToString());
        }
    }
}
