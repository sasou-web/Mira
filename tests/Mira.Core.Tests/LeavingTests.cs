using System.IO;
using System.Text.RegularExpressions;
using Mira.Core;
using static TestSupport;

/// <summary>Uninstalling Mira: what its uninstaller asks of it first, and what it takes away or says stays.</summary>
internal static class LeavingTests
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        await test("Désinstallation : le lien public se ferme avec la Mira qui l’a ouvert, jamais celui d’une autre", () =>
        {
            Assert(Leaving.ClosesLink(served: true, ownProfile: true, otherMiraOpen: false), "Open to the Internet, this Mira had a session here: closed");
            Assert(!Leaving.ClosesLink(served: false, ownProfile: true, otherMiraOpen: false), "Nothing open");
            Assert(!Leaving.ClosesLink(served: true, ownProfile: false, otherMiraOpen: false), "A trial install never used: it opened nothing");
            Assert(!Leaving.ClosesLink(served: true, ownProfile: true, otherMiraOpen: true), "Another Mira is open here: the link is that one's");
            return Task.CompletedTask;
        });
        await test("Désinstallation : Mira.iss ferme Mira d’abord, retire son démarrage et dit tout ce qui reste", () =>
        {
            var script = File.ReadAllText(Path.Combine(Repository() ?? throw new Exception("Repository not found"), "installer", "Mira.iss"));
            var code = script[script.IndexOf("[Code]", StringComparison.Ordinal)..];
            int Constant(string name) => Regex.Match(code, name + @" = (\d+);") is { Success: true } found ? int.Parse(found.Groups[1].Value) : throw new Exception("No " + name);
            Assert(code.Contains("'" + Leaving.Argument + "'", StringComparison.Ordinal), "Mira is asked first");
            Assert(Constant("StillOpen") == Leaving.StillOpen && Constant("LinkOpen") == Leaving.LinkOpen, "The exit codes Mira gives");
            // Setup tests AppMutex too, before it closes Mira: an update started by Mira while it closes would give up without a word.
            Assert(!Regex.IsMatch(script, "^AppMutex", RegexOptions.Multiline), "No AppMutex");
            var first = code.IndexOf("CurUninstallStep = usAppMutexCheck", StringComparison.Ordinal); var files = code.IndexOf("CurUninstallStep = usUninstall", StringComparison.Ordinal);
            Assert(first > 0 && first < files, "Before the files go");
            Assert(code.Contains("'" + SignInStart.RunKey + "'", StringComparison.Ordinal) && code.Contains("RegDeleteValue(HKCU", StringComparison.Ordinal), "Its start at sign-in");
            Assert(script.Contains(GuestLinks.FunnelOffArguments.Replace(" --yes", "", StringComparison.Ordinal), StringComparison.Ordinal), "The command that closes the public link");
            Assert(code.Contains(@"\" + DiskHealth.FolderName + "'", StringComparison.Ordinal) && Regex.Count(script, Regex.Escape($"schtasks /Delete /TN \"{DiskHealth.TaskName}\" /F")) == 2, "The disks' watch, in both languages");
            Assert(code.Contains(@"Data + '\qbittorrent'", StringComparison.Ordinal), "The qBittorrent of its own profile");
            return Task.CompletedTask;
        });
    }
}
