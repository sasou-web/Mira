using System.IO;
using System.Text.RegularExpressions;
using static TestSupport;

/// <summary>The Windows installer: Mira's own pages on Inno Setup's, its words, and what an installed copy counts on.</summary>
internal static class InstallerTests
{
    // Every way French says "vous": the word, its possessives, and the verbs' ending (chez, assez and nez are not verbs).
    private static readonly Regex Vous = new(@"\b(vous|votre|vos|vôtres?)\b|\b(?!(?:ch|ass|n|r)ez\b)\p{L}+ez\b", RegexOptions.IgnoreCase);
    // What Windows' code page 1252 has beyond Latin 1: the uninstaller shows "?" for anything else.
    private const string Windows1252 = "€‚ƒ„…†‡ˆ‰Š‹ŒŽ‘’“”•–—˜™š›œžŸ";

    public static async Task RunAsync(Func<string, Func<Task>, Task> test)
    {
        var folder = Path.Combine(Repository() ?? throw new Exception("Repository not found"), "installer");
        var script = File.ReadAllText(Path.Combine(folder, "Mira.iss")); var french = File.ReadAllLines(Path.Combine(folder, "French.isl"));

        await test("Installateur : il dit « tu », et rien que Windows ne sache écrire", () =>
        {
            Assert(Vous.IsMatch("Cliquez ici") && Vous.IsMatch("sur votre PC") && !Vous.IsMatch("chez toi, assez de place, clique"), "What the test looks for");
            Assert(script.Contains("MessagesFile: \"compiler:Languages\\French.isl,French.isl\"", StringComparison.Ordinal), "Mira's words, over the compiler's");
            var said = french.Where(x => !x.StartsWith(';')).Concat(script.Split('\n').Where(x => x.StartsWith("french.", StringComparison.Ordinal))).ToList();
            var formal = said.Where(x => Vous.IsMatch(x)).ToList();
            Assert(said.Count > 80 && formal.Count == 0, "Said to « vous »: " + string.Join(" | ", formal));
            var lost = said.Concat(script.Split('\n').Where(x => x.StartsWith("english.", StringComparison.Ordinal))).Where(x => x.Any(c => c > 0xFF && !Windows1252.Contains(c))).ToList();
            Assert(lost.Count == 0, "Not in code page 1252: " + string.Join(" | ", lost));
            var names = french.Where(x => x.Contains('=') && !x.StartsWith(';')).Select(x => x[..x.IndexOf('=')]).ToList();
            Assert(names.Count == names.Distinct().Count(), "Said twice: " + string.Join(", ", names.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key)));
            return Task.CompletedTask;
        });
        await test("Installateur : le grand m a son image à chaque échelle, claire et sombre", () =>
        {
            foreach (var (name, width, height) in new[] { ("side", 202, 432), ("mark", 58, 58) }) foreach (var theme in new[] { "light", "dark" })
            {
                Assert(Regex.IsMatch(script, $@"^Wizard(Small)?ImageFile{(theme == "dark" ? "DynamicDark" : "")}=images\\{name}-{theme}-\*\.png\r?$", RegexOptions.Multiline), $"{name}, {theme}: named in Mira.iss");
                foreach (var scale in new[] { 100, 125, 150, 175, 200, 250 })
                {
                    var png = File.ReadAllBytes(Path.Combine(folder, "images", $"{name}-{theme}-{scale}.png")); int Read(int at) => png[at] << 24 | png[at + 1] << 16 | png[at + 2] << 8 | png[at + 3];
                    Assert(Math.Abs(Read(16) - width * scale / 100.0) <= 1 && Math.Abs(Read(20) - height * scale / 100.0) <= 1, $"{name}, {theme}, at {scale} %: {Read(16)} x {Read(20)}");
                }
            }
            // Colours set by hand would be unreadable with a contrast theme: Inno Setup's own pages show there.
            Assert(Regex.IsMatch(script, @"if HighContrastActive then Exit;\s+DressPages\(\);\s+Dressed := True;"), "A contrast theme keeps Windows' colours");
            return Task.CompletedTask;
        });
        await test("Installateur : une mise à jour ne s’annule plus pendant la copie, avec un thème contrasté aussi", () =>
        {
            // Real updates, 2026-12-27: cancelled halfway, Inno Setup keeps the files already replaced: two versions mixed.
            var pages = Regex.Match(script, @"procedure CurPageChanged\(CurPageID: Integer\);.*?^end;", RegexOptions.Singleline | RegexOptions.Multiline).Value;
            var greyed = Regex.Match(pages, @"if Updating and \(CurPageID = wpInstalling\) then WizardForm\.CancelButton\.Enabled := False;");
            Assert(greyed.Success && greyed.Index < pages.IndexOf("if not Dressed then", StringComparison.Ordinal), "Cancel while the files change");
            Assert(Regex.Matches(script, @"CancelButton\.Enabled").Count == 1 && !script.Contains("AllowCancelDuringInstall", StringComparison.Ordinal), "A first installation can still be cancelled");
            return Task.CompletedTask;
        });
        await test("Installateur : ce sur quoi une Mira déjà installée compte ne bouge pas", () =>
        {
            // The identity, the folder and the rights: an update finds the copy already there, without a question.
            foreach (var line in new[] { "AppId={{7D5E2C41-9B8A-4F63-A1E7-3C5B9D2F8A64}", @"DefaultDirName={autopf}\Mira", "PrivilegesRequired=lowest", "SetupMutex=MiraSetup", "CloseApplications=yes", "RestartApplications=no" })
                Assert(Regex.IsMatch(script, "^" + Regex.Escape(line) + "\r?$", RegexOptions.Multiline), line);
            Assert(!Regex.IsMatch(script, "^(UsePrevious|DisableDirPage)", RegexOptions.Multiline), "The previous folder, language and choices kept, as Inno Setup does by itself");
            // Named by /MERGETASKS, and in the registry of every copy installed since they exist.
            Assert(Regex.Matches(script, @"^Name: ""(\w+)""; Description:", RegexOptions.Multiline).Select(m => m.Groups[1].Value).SequenceEqual(["desktopicon", "mpvengine"]), "The two choices");
            // Mira opened once: by "Open Mira" for someone who installs, by DeinitializeSetup when Mira updates itself (silent).
            var opens = script.Split('\n').Where(x => x.StartsWith(@"Filename: ""{app}\Mira.exe"";", StringComparison.Ordinal) && !x.Contains("Parameters:", StringComparison.Ordinal)).ToList();
            Assert(opens is [var one] && one.Contains("postinstall skipifsilent", StringComparison.Ordinal) && one.Contains("nowait", StringComparison.Ordinal), "Opened once: " + string.Join(" | ", opens));
            return Task.CompletedTask;
        });
    }
}
