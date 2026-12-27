using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mira.Core;
using Mira.Core.Updates;
using Mira.Desktop.Services;
using static TestSupport;

/// <summary>The player: volume, skipped segments, chapters, tracks, scrolling and carousel. Free of WPF: also run outside Windows.</summary>
internal static class PlayerTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Capture de l’image : nom du fichier, dossier, doublons, commandes de mpv", () =>
        {
            var episode = new MediaItem { Id = "e", Type = "Episode", Name = "The Base Violence Necessary for Change", SeriesName = "Arcane", ParentIndexNumber = 1, IndexNumber = 3 };
            Assert(PictureCapture.Name(episode, 822.4) == "Arcane S1E3 13-42.png", PictureCapture.Name(episode, 822.4));
            Assert(PictureCapture.Name(new MediaItem { Id = "f", Type = "Movie", Name = "Dune: Part Two" }, 4325) == "Dune Part Two 1-12-05.png", PictureCapture.Name(new MediaItem { Id = "f", Type = "Movie", Name = "Dune: Part Two" }, 4325));
            Assert(PictureCapture.Name(null, double.NaN) == "Mira 00-00.png", "No title: " + PictureCapture.Name(null, double.NaN));
            Assert(PictureCapture.Name(new MediaItem { Id = "s", Type = "Episode", Name = "x", SeriesName = "Show", IndexNumber = 2 }, 5) == "Show E2 00-05.png", "No season");
            Assert(PictureCapture.Clean("a/b\\c?*  d. ") == "a b c d", PictureCapture.Clean("a/b\\c?*  d. "));
            Assert(PictureCapture.Name(new MediaItem { Id = "l", Type = "Movie", Name = new string('x', 120) }, 1).Length == 80 + " 00-01.png".Length, "Long title cut");
            var taken = new HashSet<string> { Path.Combine("dir", "a.png"), Path.Combine("dir", "a (2).png") };
            Assert(PictureCapture.Unique("dir", "a.png", taken.Contains) == Path.Combine("dir", "a (3).png"), PictureCapture.Unique("dir", "a.png", taken.Contains));
            Assert(PictureCapture.Unique("dir", "b.png", taken.Contains) == Path.Combine("dir", "b.png"), "Free name");
            Assert(PictureCapture.Folder(Path.Combine("home", "Pictures")) == Path.Combine("home", "Pictures", "Mira"), "Folder");
            Assert(PictureCapture.Command("p.png").SequenceEqual(["screenshot-to-file", "p.png", "subtitles"]), "Command: subtitles drawn, at the file's size");
            Assert(PictureCapture.Step(true)[0] == "frame-step" && PictureCapture.Step(false)[0] == "frame-back-step", "Steps");
            Assert(PictureCapture.PausedThrough(false, wasPaused: true, now: 1000, steppingUntil: 1400) && PictureCapture.PausedThrough(true, false, 0, 0)
                && !PictureCapture.PausedThrough(false, wasPaused: true, now: 1400, steppingUntil: 1400) && !PictureCapture.PausedThrough(false, wasPaused: false, now: 1000, steppingUntil: 1400), "A step's lifted pause taken for a resume (or a resume held back)");
            return Task.CompletedTask;
        });
        await Test("Aide aux raccourcis : claviers PC et Mac, AZERTY et QWERTY, touches du lecteur", () =>
        {
            Assert(PlayerKeyboard.FromWindowsLayout("0000040C") == PlayerKeyboard.Layout.PcAzerty && PlayerKeyboard.FromWindowsLayout("0001080c") == PlayerKeyboard.Layout.PcAzerty, "French and Belgian AZERTY");
            Assert(PlayerKeyboard.FromWindowsLayout("00000409") == PlayerKeyboard.Layout.PcQwerty && PlayerKeyboard.FromWindowsLayout("00001009") == PlayerKeyboard.Layout.PcQwerty && PlayerKeyboard.FromWindowsLayout("0000100C") == PlayerKeyboard.Layout.PcQwerty && PlayerKeyboard.FromWindowsLayout(null) == PlayerKeyboard.Layout.PcQwerty, "Others QWERTY");
            Assert(PlayerKeyboard.FromMacInputSource("com.apple.keylayout.French") == PlayerKeyboard.Layout.MacAzerty && PlayerKeyboard.FromMacInputSource("com.apple.keylayout.Belgian") == PlayerKeyboard.Layout.MacAzerty, "Mac AZERTY");
            Assert(PlayerKeyboard.FromMacInputSource("com.apple.keylayout.ABC") == PlayerKeyboard.Layout.MacQwerty && PlayerKeyboard.FromMacInputSource("com.apple.keylayout.SwissFrench") == PlayerKeyboard.Layout.MacQwerty && PlayerKeyboard.FromMacInputSource("com.apple.keylayout.Canadian-CSA") == PlayerKeyboard.Layout.MacQwerty, "Mac QWERTY");
            string[] read = ["Escape", "F", "D0", "D1", "D9", "E", "I", "P", "S", "J", "K", "L", "M", "C", "N", "OemComma", "OemPeriod", "Space", "RightShift", "Up", "Down", "Left", "Right"];
            foreach (var layout in Enum.GetValues<PlayerKeyboard.Layout>())
            {
                var rows = PlayerKeyboard.Rows(layout);
                Assert(rows.Count == 6, $"{layout}: six rows");
                // The main block ends at the same place on every row (15 keys on a PC, 14.5 on a Mac), the widest row is the keyboard.
                var main = PlayerKeyboard.IsMac(layout) ? 14.5 : 15;
                for (var r = 1; r < rows.Count; r++) Assert(Math.Abs(rows[r].TakeWhile(k => !k.Gap).Sum(k => k.Width) - main) < 1e-9, $"{layout}: row {r} of {rows[r].TakeWhile(k => !k.Gap).Sum(k => k.Width)} keys, not {main}");
                Assert(Math.Abs(rows.Max(row => row.Sum(k => k.Width)) - PlayerKeyboard.Units(layout)) < 1e-9 && rows.All(row => row.Sum(k => k.Width) <= PlayerKeyboard.Units(layout) + 1e-9), $"{layout}: width");
                var keys = PlayerKeyboard.Place(layout);
                foreach (var key in keys)
                {
                    Assert(key.X >= 0 && key.Y >= 0 && key.X + key.W <= PlayerKeyboard.Width(layout) + 1e-6 && key.Y + key.H <= PlayerKeyboard.Height(layout) + 1e-6, $"{layout}: {key.Key.Legend} out of the keyboard");
                    Assert(!keys.Any(o => !ReferenceEquals(o, key) && o.X < key.X + key.W && key.X < o.X + o.W && o.Y < key.Y + key.H && key.Y < o.Y + o.H), $"{layout}: {key.Key.Legend} over another key");
                }
                var lit = keys.Where(k => k.Action is not null).Select(k => k.Key.Name).ToHashSet();
                foreach (var name in read) Assert(lit.Contains(name), $"{layout}: {name} not lit");
                Assert(lit.Contains(PlayerKeyboard.IsMac(layout) ? "LWin" : "LeftCtrl"), $"{layout}: capture's modifier");
                Assert(lit.Contains("PageUp") != PlayerKeyboard.IsMac(layout) && lit.Contains("Fn") == PlayerKeyboard.IsMac(layout), $"{layout}: chapters");
                Assert(keys.Count(k => k.Key.Name == "OemComma") == 1 && keys.Single(k => k.Key.Name == "OemPeriod").Key.Legend == (PlayerKeyboard.IsAzerty(layout) ? ";" : "."), $"{layout}: frame keys");
                Assert(keys.Single(k => k.Key.Name == "D1").Key.Second == (PlayerKeyboard.IsAzerty(layout) ? "&" : "!"), $"{layout}: digit row");
                Assert(keys.Any(k => k.Key.Name == "A" && k.Key.Legend == "A"), $"{layout}: letters");
                Assert(PlayerKeyboard.Combos(layout).Count == 3 && PlayerKeyboard.Combos(layout)[0].Keys[0] == (PlayerKeyboard.IsMac(layout) ? "⌘" : "Ctrl"), $"{layout}: combos");
            }
            Assert(PlayerKeyboard.Rows(PlayerKeyboard.Layout.PcAzerty)[2][1].Legend == "A" && PlayerKeyboard.Rows(PlayerKeyboard.Layout.PcQwerty)[2][1].Legend == "Q", "First letter of the top row");
            // A key is called the same here and in Help, in the language of the app (Dell, 2026-12-27: « Esc » here, « Échap » there).
            string Called(PlayerKeyboard.Layout layout) => string.Join(" ", PlayerKeyboard.Place(layout).Where(k => k.Key.Name is "Escape" or "PageUp" or "PageDown").Select(k => k.Key.Legend));
            var french = Called(PlayerKeyboard.Layout.PcAzerty); Lang.Use(Lang.English); var english = Called(PlayerKeyboard.Layout.PcAzerty); Lang.Use(Lang.French);
            Assert(french == "Échap Pg préc. Pg suiv." && english == "Esc PgUp PgDn" && Called(PlayerKeyboard.Layout.MacAzerty) == "esc", $"Names of the keys: {french} | {english} | {Called(PlayerKeyboard.Layout.MacAzerty)}");
            Assert(PlayerKeyboard.Action("F11", PlayerKeyboard.Layout.PcAzerty) is not null && PlayerKeyboard.Action("F11", PlayerKeyboard.Layout.MacAzerty) is null, "F11 is Windows'");
            Assert(PlayerKeyboard.Action("Q", PlayerKeyboard.Layout.PcAzerty) is null && PlayerKeyboard.Action(null, PlayerKeyboard.Layout.PcAzerty) is null, "Keys the player never reads stay dark");
            return Task.CompletedTask;
        });
        await Test("Regarder ensemble : les prénoms en haut à droite du lecteur, l’attente, le rattrapage et la fin (GroupChips)", () =>
        {
            Together.Group Group(string state, params string[] people) => new("g", "Groupe de mira", [.. people], state);
            string Kinds(List<GroupChips.Chip> chips) => string.Join(" ", chips.Select(x => x.Kind == GroupChips.Kind.Person ? x.Letter + (x.Ring ? "*" : "") : x.Kind.ToString()));
            var two = Group("Playing", "mira", "Sam");
            Assert(GroupChips.For(two, "mira", false, controls: false).Count == 0, "all is well, no controls: nothing");
            Assert(Kinds(GroupChips.For(two, "MIRA", false, controls: true)) == "S", "with the controls: the others only");
            Assert(GroupChips.For(null, "mira", false, true).Count == 0 && Kinds(GroupChips.For(null, "mira", false, false, ended: true)) == "Ended", "out of the group: nothing, or « The group ended »");
            var waiting = Group("Waiting", "mira", "Sam");
            Assert(GroupChips.For(waiting, "mira", false, false) is [{ Kind: GroupChips.Kind.Person, Ring: true, Letter: "S" } alone] && alone.Text == "On attend Sam", "waiting for the only other, no controls: its chip alone, ringed");
            Assert(GroupChips.For(waiting, "mira", false, true) is [{ Ring: true, Note: "charge" }], "waiting, controls: its ring and « loading »");
            Assert(Kinds(GroupChips.For(waiting, "mira", true, false)) == "Loading" && GroupChips.For(waiting, "mira", true, false)[0].Text == "Chargement pour le groupe…", "this device loads: « Loading for the group… », nobody ringed");
            var three = Group("Waiting", "mira", "Sam", "Alex");
            Assert(Kinds(GroupChips.For(three, "mira", false, false)) == "Loading" && GroupChips.For(three, "mira", false, false)[0].Text == "On attend quelqu’un du groupe…", "three: Jellyfin never says who, nobody named");
            Assert(Kinds(GroupChips.For(three, "mira", false, true)) == "Loading S A", "three, controls: the sentence then everyone, no ring");
            Assert(Kinds(GroupChips.For(two, "mira", false, true, catchingUp: true)) == "CatchingUp S" && Kinds(GroupChips.For(two, "mira", false, false, catchingUp: true)) == "", "catching up: with the controls only");
            Assert(Kinds(GroupChips.For(two, "mira", false, false, catchingUp: true, back: true)) == "Back", "a jump: « Back with the group », even without the controls");
            var many = Group("Playing", "mira", "Alex", "Sam", "Noa", "Léa", "Zoé", "Éloi");
            Assert(GroupChips.For(many, "mira", false, true) is [_, _, _, { Kind: GroupChips.Kind.More, Text: "+3", Names: "Léa, Zoé et Éloi" }], "beyond three: « +3 », its names to hover");
            Assert(GroupChips.Initial(" éloi") == "É" && GroupChips.Initial("") == "?", "initials");
            // Top center, the pill (« Sam a rejoint le groupe »): beside the chips while there is room, under them otherwise (Dell, 2026-12-24).
            Assert(!GroupChips.PillBelow(1480, 200, 330) && GroupChips.PillBelow(960, 200, 370), "« Ta version est plus ancienne » and two names: beside in a normal window, under in the smallest");
            Assert(!GroupChips.PillBelow(960, 200, 348) && GroupChips.PillBelow(960, 200, 349), "8 between them at least");
            Assert(!GroupChips.PillBelow(960, 0, 900) && !GroupChips.PillBelow(960, 700, 0), "one of them alone keeps the row");
            Assert(GroupChips.WidestText(new(GroupChips.Kind.Person, "Sam", "S")) == 120 && GroupChips.WidestText(new(GroupChips.Kind.Person, "On attend Sam", "S", Ring: true)) == 280, "a name is cut before a sentence");
            return Task.CompletedTask;
        });
        await Test("Regarder ensemble : la version de chacun, sur le prénom et dans le menu du groupe (GroupVersions, tests/fixtures/syncplay.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "syncplay.json")));
            foreach (var row in fixture.RootElement.GetProperty("versions").EnumerateArray())
            {
                var (seen, me, mine) = (row[0], row[0].GetProperty("me").GetString(), row[0].GetProperty("mine").GetString()!);
                var people = seen.GetProperty("people").EnumerateArray().Select(x => x.GetString()!).ToList();
                var lines = GroupVersions.Lines(people, me, mine, [.. seen.GetProperty("apps").EnumerateArray().Select(x => new GroupVersions.App(x[0].GetString()!, x[1].GetString()!, x[2].GetString()!))]);
                var said = string.Join(" ", lines.Select(x => $"{x.Name}={x.Says ?? "-"}{(x.Older ? "!" : "")}"));
                Assert(said == string.Join(" ", row[1].EnumerateArray().Select(x => $"{x[0].GetString()}={x[1].GetString() ?? "-"}{(x[2].GetBoolean() ? "!" : "")}")), $"{seen}: {said}");
                Assert(lines.All(x => x.Me == (me is not null && string.Equals(x.Name, me, StringComparison.OrdinalIgnoreCase))), $"{seen}: whose line it is");
                Assert(GroupVersions.Behind(lines) == row[2].GetBoolean(), $"{seen}: this Mira older or not");
                // In the player: the name's version only when it is older than the group's newest and not this Mira's own.
                var chips = GroupChips.For(new("g", "Groupe de mira", people, "Playing"), me, false, controls: true, versions: lines);
                Assert(string.Join(" ", chips.Where(x => x.Note is not null).Select(x => $"{x.Text}={x.Note}")) == string.Join(" ", row[3].EnumerateObject().Select(x => $"{x.Name}=Mira {x.Value.GetString()}"))
                    && chips.All(x => x.Older == (x.Note is not null)), $"{seen}: {string.Join(" ", chips)}");
                Assert((chips is [{ Kind: GroupChips.Kind.Behind, Text: "Ta version est plus ancienne" }, ..]) == row[2].GetBoolean() && chips.Count(x => x.Kind == GroupChips.Kind.Behind) <= 1, $"{seen}: « Your Mira is older », first");
                Assert(GroupChips.For(new("g", "Groupe de mira", people, "Playing"), me, false, controls: false, versions: lines).Count == 0, $"{seen}: never without the controls");
            }
            // The one the group waits for: « loading » first, its version once it plays.
            var late = GroupVersions.Lines(["mira", "Sam"], "mira", "0.9.33", [new("Sam", "Mira", "0.9.30")]);
            Assert(GroupChips.For(new("g", "Groupe de mira", ["mira", "Sam"], "Waiting"), "mira", false, controls: true, versions: late) is [{ Note: "charge", Older: false }], "waited for: « loading »");
            // The menu's line as a screen reader says it.
            Assert(GroupVersions.Spoken(new("Alex", true, "0.9.30", true)) == "Alex, toi, Mira 0.9.30, plus ancienne" && GroupVersions.Spoken(new("Sam", false, "0.9.33", false)) == "Sam, Mira 0.9.33"
                && GroupVersions.Spoken(new("Léa", false, "Jellyfin Web", false)) == "Léa, Jellyfin Web" && GroupVersions.Spoken(new("Noa", false, null, false)) == "Noa", "said aloud");
            // What the extension answers, and an answer that is not one (an older extension's page is never read: GroupAppsAsync).
            using var answer = JsonDocument.Parse("""{"apps":[{"name":"Sam","client":"Mira","version":"0.9.30"},{"name":"Léa","client":"Jellyfin Web"},{"client":"Mira"},3]}""");
            Assert(GroupVersions.Parse(answer.RootElement).SequenceEqual([new("Sam", "Mira", "0.9.30"), new("Léa", "Jellyfin Web", "")]), "the extension's answer");
            using var other = JsonDocument.Parse("[]");
            Assert(GroupVersions.Parse(other.RootElement).Count == 0 && GroupVersions.Parse(default).Count == 0, "not an answer");
            return Task.CompletedTask;
        });
        await Test("Regarder ensemble : la version de chacun demandée à l’extension ; une extension plus ancienne ne dit rien", async () =>
        {
            string? asked = null; HttpStatusCode status = HttpStatusCode.OK; string type = "application/json", answer = """{"apps":[{"name":"Sam","client":"Mira","version":"0.9.30"}]}""";
            using var client = new JellyfinClient(new Connection("http://127.0.0.1:9/", "u", "Alex", "", "d"), new Handler(request =>
            {
                asked = request.Method + " " + request.RequestUri!.PathAndQuery;
                return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(answer, Encoding.UTF8, type) });
            }));
            Assert((await client.GroupAppsAsync()).SequenceEqual([new("Sam", "Mira", "0.9.30")]) && asked == "GET /Mira/group", "what the extension says: " + asked);
            // No extension, or one without this route: it answers « no such address », or its page to every address.
            foreach (var older in new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed, HttpStatusCode.Forbidden, HttpStatusCode.InternalServerError })
            { status = older; Assert((await client.GroupAppsAsync()).Count == 0, "nothing said: " + older); }
            status = HttpStatusCode.OK; type = "text/html"; answer = "<html>"; Assert((await client.GroupAppsAsync()).Count == 0, "its page as the answer");
        });
        await Test("Regarder ensemble : « Entrée » deux fois ou tenu sur « Rejoindre » ne lance pas le film (KeyHandover)", () =>
        {
            var keys = new KeyHandover();
            Assert(!keys.Ignores(true, 5), "nothing handed over: every key goes through");
            keys.Begin(1000);
            Assert(keys.Ignores(true, 1250), "a second Enter a quarter of a second later");
            for (var now = 1750L; now < 4000; now += 33) Assert(keys.Ignores(true, now), $"Enter held: {now}");
            Assert(!keys.Ignores(true, 5100), "Enter again after a second of quiet");
            keys.Begin(10_000);
            Assert(!keys.Ignores(false, 10_100) && !keys.Ignores(true, 10_200), "Tab, then Enter: chosen, it presses");
            return Task.CompletedTask;
        });
        await Test("Regarder ensemble : la pastille du groupe sur l’Accueil, le sien dit « Ton groupe » (GroupChips.Home)", () =>
        {
            Together.Group Open(string id, string name, params string[] people) => new(id, name, [.. people], "Playing");
            string Said(Together.Group group, string? me = "mira") => GroupChips.Home(group, me) is var x ? $"{string.Concat(x.Faces)} {x.Text} [{x.Join}]" : "";
            Assert(Said(Open("a", "Groupe de Sam", "Sam")) == "S Regarder avec Sam [Rejoindre]", "one person");
            Assert(Said(Open("a", "Groupe de Sam", "Sam", "Noa")) == "SN Regarder avec Sam et Noa [Rejoindre]", "two");
            Assert(Said(Open("a", "Groupe de Sam", "Sam", "Noa", "Alex", "Léa")) == "SNA Regarder avec Sam, Noa et 2 autres [Rejoindre]", "three faces at most");
            Assert(Said(Open("a", "Groupe de mira", "MIRA", "Sam")) == "S Regarder avec Sam [Rejoindre]", "this account, there from another device, left out");
            Assert(Said(Open("a", "Groupe de mira", "Mira")) == "M Ton groupe [Revenir]" && GroupChips.Home(Open("a", "Groupe de mira", "mira"), "mira").Name == "Revenir dans ton groupe", "alone in it: its own");
            Assert(Said(Open("a", "mira's group")) == "M Ton groupe [Revenir]" && Said(Open("a", "Sam's group")) == "S Regarder avec Sam [Rejoindre]", "no one named: the group's name says who");
            Assert(Said(Open("a", "Soirée film")) == "S Soirée film [Rejoindre]" && Said(Open("a", "Groupe de mira", "mira"), null) == "M Regarder avec mira [Rejoindre]", "a name Mira does not give, no account known");
            Assert(GroupChips.Home(Open("a", "Sam's group", "Sam"), "mira").Name == "Rejoindre « Groupe de Sam »" && GroupChips.Home(Open("a", "Soirée film", "Sam"), "mira").Name == "Rejoindre « Soirée film »", "to a screen reader, a group another Mira named in its own language is named in this one's");
            Together.Group mine = Open("a", "Groupe de mira", "mira"), sams = Open("b", "Groupe de Sam", "Sam");
            Assert(Together.HomeGroup([mine, sams], null, "mira") == sams && Together.HomeGroup([mine], null, "mira") == mine && Together.HomeGroup([mine, sams], "a", "mira") is null, "someone else's before its own, none while in one");
            return Task.CompletedTask;
        });
        await Test("Regarder ensemble : horloge du serveur, commandes du groupe, titre et mots, comme Mira web (tests/fixtures/syncplay.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "syncplay.json")));
            var root = fixture.RootElement;
            foreach (var row in root.GetProperty("times").EnumerateArray())
                Assert(Together.ServerTime(row[0].GetString()) == row[1].GetInt64(), $"{row[0]}: {Together.ServerTime(row[0].GetString())}");
            Assert(Together.ServerTime(null) is null && Together.ServerTime("x") is null, "Not a date");
            foreach (var row in root.GetProperty("clock").EnumerateArray())
            {
                var found = Together.ClockOffset(row[0].EnumerateArray().Select(x => new Together.ClockSample(x.GetProperty("sent").GetInt64(), x.GetProperty("received").GetInt64(), x.GetProperty("serverIn").GetInt64(), x.GetProperty("serverOut").GetInt64())));
                Assert(row[1].ValueKind == JsonValueKind.Null ? found is null : found == (row[1].GetInt64(), row[2].GetInt64()), $"Clock: {found}");
            }
            foreach (var row in root.GetProperty("commands").EnumerateArray())
            {
                var plan = Together.CommandPlan(row[2], row[0].GetInt64(), row[1].GetInt64());
                if (row[3].ValueKind == JsonValueKind.Null) { Assert(plan is null, "Unknown command: " + plan); continue; }
                Assert(plan is not null && plan.Action == row[3].GetProperty("action").GetString() && plan.Wait == row[3].GetProperty("wait").GetInt64()
                    && Math.Abs(plan.Position - row[3].GetProperty("position").GetDouble()) < 1e-6, $"{row[2]}: {plan}");
            }
            foreach (var row in root.GetProperty("queue").EnumerateArray())
            {
                var entry = Together.QueueItem(row[0]);
                Assert(row[1].ValueKind == JsonValueKind.Null ? entry is null
                    : entry == new Together.Entry(row[1].GetProperty("itemId").GetString()!, row[1].GetProperty("playlistItemId").GetString()!, row[1].GetProperty("startTicks").GetInt64()), $"Queue: {entry}");
            }
            // A member's « Annuler »: the group stays on its episode, said through its repeat mode.
            foreach (var row in root.GetProperty("stays").EnumerateArray())
                Assert(Together.StaysOn(row[0]) == (row[1].ValueKind == JsonValueKind.Null ? null : row[1].GetString()), $"Stays: {row[1]}");
            Assert(Together.StayModes is ["RepeatOne", "RepeatNone"], "Stays: RepeatOne, then the group as it was");
            foreach (var row in root.GetProperty("groups").EnumerateArray())
                Assert(Together.ParseGroup(row[0]) is { } group && Together.GroupText(group) == row[1].GetString(), $"Group: {row[1]}");
            foreach (var row in root.GetProperty("names").EnumerateArray())
                Assert(Together.NamesText([.. row[0].EnumerateArray().Select(x => x.GetString()!)]) == row[1].GetString(), $"Names: {row[1]}");
            foreach (var row in root.GetProperty("statuses").EnumerateArray())
                Assert(Together.ParseGroup(row[0]) is { } group && Together.GroupStatus(group, row[1].GetString(), row[2].GetBoolean()) is var status
                    && status.Text == row[3].GetProperty("text").GetString() && status.Alert == row[3].GetProperty("alert").GetBoolean(), $"Status: {row[3]} ≠ {(Together.ParseGroup(row[0]) is { } g ? Together.GroupStatus(g, row[1].GetString(), row[2].GetBoolean()) : null)}");
            // Catching up with the group while it plays (a stall under the group's wait, a player a little fast).
            foreach (var row in root.GetProperty("catchups").EnumerateArray())
            {
                var plan = Together.CatchupPlan(row[0].GetDouble(), row[1].GetDouble(), row[2].GetInt32(), row[3].GetBoolean());
                Assert(plan == new Together.Catchup(row[4].GetProperty("speed").GetDouble(), row[4].GetProperty("jump").GetBoolean(), row[4].GetProperty("strikes").GetInt32()), $"Catch-up: {row} → {plan}");
            }
            foreach (var row in root.GetProperty("groupPositions").EnumerateArray())
                Assert(Math.Abs(Together.GroupPosition(row[0].GetDouble(), row[1].GetInt64(), row[2].GetInt64()) - row[3].GetDouble()) < 1e-9, $"Group position: {row}");
            // The rail's group button: its count and what it says.
            foreach (var row in root.GetProperty("indicators").EnumerateArray())
                Assert(Together.ParseGroup(row[0]) is { } group && Together.CountText(group) == row[2].GetString() && Together.IndicatorText(group, row[1].GetString()) == row[3].GetString(),
                    $"Indicator: {row[3]} ≠ {(Together.ParseGroup(row[0]) is { } g ? Together.CountText(g) + " " + Together.IndicatorText(g, row[1].GetString()) : null)}");
            Assert(Together.MemberText("Marc", true) == "Marc a rejoint le groupe" && Together.MemberText("Marc", false) == "Marc a quitté le groupe", "Member");
            // Lecture in a group: its label, and the question before it replaces the title the group has on.
            foreach (var row in root.GetProperty("replaces").EnumerateArray())
            {
                var queue = row[1].ValueKind == JsonValueKind.Null ? null : new Together.Entry(row[1].GetProperty("itemId").GetString()!, row[1].GetProperty("playlistItemId").GetString()!, row[1].GetProperty("startTicks").GetInt64());
                var group = row[0].ValueKind == JsonValueKind.Null ? null : Together.ParseGroup(row[0]);
                Assert(Together.AsksToReplace(group, queue, row[2].GetString()!) == row[3].GetBoolean(), $"Replace: {group?.State} {queue?.ItemId} → {row[2]}");
            }
            // The rest of the group's series is put on without the question (after « Annuler » at an episode's end).
            foreach (var row in root.GetProperty("continues").EnumerateArray())
                Assert(Together.Continues(JsonSerializer.Deserialize<MediaItem>(row[0].GetRawText()), JsonSerializer.Deserialize<MediaItem>(row[1].GetRawText())!) == row[2].GetBoolean(), $"Continues: {row[0]} → {row[1]}");
            foreach (var row in root.GetProperty("titles").EnumerateArray())
                Assert(Together.TitleName(JsonSerializer.Deserialize<MediaItem>(row[0].GetRawText())!) == row[1].GetString(), $"Title: {row[1]}");
            foreach (var row in root.GetProperty("playLabels").EnumerateArray())
            {
                var label = Together.GroupPlayLabel(row[0].GetProperty("code").GetString()!, row[0].GetProperty("resumeAt").GetDouble(), row[0].GetProperty("groupTitle").GetBoolean());
                Assert(label == row[1].GetString(), $"Label: {label}");
            }
            foreach (var row in root.GetProperty("questions").EnumerateArray())
                Assert(Together.ReplaceQuestion(row[0].GetString()) == row[1].GetString(), $"Question: {row[1]}");
            Assert(Together.GroupName("mira") == "Groupe de mira" && Together.NeedsSeek(10, 10.6) && !Together.NeedsSeek(10, 10.4) && Together.NeedsSeek(10, 10.4, paused: true) && !Together.NeedsSeek(10, 10.03, paused: true), "Words, drift");
            // Home's line: the first group open on Jellyfin, none while this device is in one.
            List<Together.Group> open = [new("a", "Groupe de Marc", ["Marc"], "Playing"), new("b", "Groupe de Léa", [], "Idle")];
            Assert(Together.HomeGroup(open, null)?.GroupId == "a" && Together.HomeGroup(open, "b") is null && Together.HomeGroup([], null) is null, "Home group");
            // Without a party link (no Mira extension on Jellyfin): the group's mira:// link, read back as the same group.
            foreach (var row in root.GetProperty("invites").EnumerateArray())
            {
                var link = Together.AppLink(row[0].GetString()!, row[1].GetString()!, row[2].GetString());
                Assert(link == row[3].GetString() && Together.ParseAppLink(link)?.GroupId == row[1].GetString()
                    && Together.InviteSteps(row[0].GetString()!).SequenceEqual(row[4].EnumerateArray().Select(x => x.GetString())), $"Invite: {link} · {string.Join(" | ", Together.InviteSteps(row[0].GetString()!))}");
                Assert(!link.Contains("/Mira/"), "Never Mira web's page, gone with it");
            }
            // « Ouvrir dans Mira »: built by Mira web, read back by Mira for Windows and Mac, which refuse anything else.
            foreach (var row in root.GetProperty("appLinks").EnumerateArray())
            {
                var link = Together.AppLink(row[0].GetString()!, row[1].GetString()!, row[2].GetString());
                Assert(link == row[3].GetString() && Together.ParseAppLink(link) == new Together.Invitation(row[1].GetString()!, row[0].GetString()!.TrimEnd('/'), row[2].GetString()), $"App link: {link}");
            }
            foreach (var bad in root.GetProperty("badAppLinks").EnumerateArray())
                Assert(Together.ParseAppLink(bad.GetString()) is null, $"Refused: {bad.GetString()}");
            Assert(Together.ParseAppLink(null) is null, "No link");
            // A party link (its page's « Open in Mira »): the code and its Jellyfin, never a group yet.
            var partyLink = Mira.Jellyfin.PartyPage.AppLink("https://jellyfin-pc.tail1234.ts.net", "AbCdEfGhIjKlMnOpQr_-12", "0123456789abcdef0123456789abcdef");
            Assert(Together.ParseAppLink(partyLink) == new Together.Invitation("", "https://jellyfin-pc.tail1234.ts.net", null, "AbCdEfGhIjKlMnOpQr_-12"), $"Party link: {partyLink}");
            Assert(Together.ParseAppLink("mira://party/AbCdEfGhIjKlMnOpQr_-12?server=http%3A%2F%2Fpc.tail1234.ts.net")?.Server == "https://pc.tail1234.ts.net"
                && Together.ParseAppLink("mira://party/AbCdEfGhIjKlMnOpQr_-12?server=http%3A%2F%2Fpc.tail1234.ts.net%3A8096")?.Server == "http://pc.tail1234.ts.net:8096", "A Funnel name in http on port 80: https; its Jellyfin port stays");
            Assert(Together.ParseAppLink("mira://party/short?server=http%3A%2F%2F192.168.1.2%3A8096") is null, "Party code too short");
            Assert(Together.ParseAppLink("mira://party/AbCdEfGhIjKlMnOpQr_-12?server=file%3A%2F%2F%2Fetc") is null, "Party on no Jellyfin");
            var partyGroups = new List<Together.Group> { new("74644121-30f5-4334-a8a1-4638f0060cd6", "Groupe de ogsas", ["ogsas"], "Idle") };
            Assert(Together.Answer(Together.PartyInvitation("http://192.168.1.2:8096", "ogsas"), partyGroups, "http://192.168.1.2:8096", null) is { Kind: Together.InviteKind.Join, Group.GroupId: "74644121-30f5-4334-a8a1-4638f0060cd6" }, "Party: the host's group");
            Assert(Together.Answer(Together.PartyInvitation("http://192.168.1.2:8096", "ogsas"), [], "http://192.168.1.2:8096", null).Kind == Together.InviteKind.Waiting, "Party: waits for the host's group");
            // Found among the groups of this Jellyfin, whatever address it is reached at; else another Jellyfin, or gone.
            var invite = new Together.Invitation("7464412130f54334a8a14638f0060cd6", "http://100.101.102.103:8096");
            List<Together.Group> groups = [new("74644121-30f5-4334-a8a1-4638f0060cd6", "Groupe de mira", ["mira"], "Idle")];
            var answer = Together.Answer(invite, groups, "http://192.168.1.20:8096", null);
            Assert(answer.Kind == Together.InviteKind.Join && answer.Group == groups[0] && answer.Text == "On t’invite à regarder ensemble dans « Groupe de mira » (1 personne : mira).", answer.Text);
            Assert(Together.Answer(invite, groups, "http://192.168.1.20:8096", "7464412130f54334a8a14638f0060cd6").Kind == Together.InviteKind.Already, "Already in it");
            Assert(Together.Answer(invite, [], "http://192.168.1.20:8096", null).Kind == Together.InviteKind.OtherServer, "Another Jellyfin");
            Assert(Together.Answer(invite, [], "http://100.101.102.103:8096/", null).Kind == Together.InviteKind.Gone, "Gone");
            // A Jellyfin here: its Tailscale address first, else the home network's for localhost; any other keeps its own.
            Assert(Together.InviteServer("http://localhost:8096", true, "100.101.102.103", "192.168.1.20") == "http://100.101.102.103:8096", "Here, Tailscale");
            Assert(Together.InviteServer("http://127.0.0.1:8096/", true, null, "192.168.1.20") == "http://192.168.1.20:8096", "Here, home network");
            Assert(Together.InviteServer("http://192.168.1.20:8096", true, null, "192.168.1.20") == "http://192.168.1.20:8096", "Here, at its address");
            Assert(Together.InviteServer("https://films.example.org/jellyfin/", false, "100.101.102.103", null) == "https://films.example.org/jellyfin", "Elsewhere");
            // A report to the group: Jellyfin's clock, the position in ticks, never before 0.
            var report = Together.Report(1_764_892_800_250, 12.34567, true, "p1");
            Assert((string?)report["When"] == "2025-12-05T00:00:00.2500000Z" && (long?)report["PositionTicks"] == 123_456_700 && (bool?)report["IsPlaying"] == true
                && (string?)report["PlaylistItemId"] == "p1" && (long?)Together.Report(0, -1, false, "p1")["PositionTicks"] == 0, "Report");
            return Task.CompletedTask;
        });
        await Test("Regarder ensemble : un lien qui reste valable, groupe refait sous le même nom ou attendu, comme Mira web (tests/fixtures/syncplay.json)", async () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "syncplay.json")));
            var root = fixture.RootElement;
            static List<Together.Group> Groups(JsonElement list) => list.EnumerateArray().Select(Together.ParseGroup).OfType<Together.Group>().ToList();
            foreach (var row in root.GetProperty("hosts").EnumerateArray())
                Assert(Together.GroupHost(row[0].GetString()) == row[1].GetString(), $"Host of {row[0]}: {Together.GroupHost(row[0].GetString())}");
            foreach (var row in root.GetProperty("finds").EnumerateArray())
            {
                var found = Together.FindGroup(Groups(row[0]), row[1].GetString()!, row[2].GetString());
                Assert(found?.GroupId == row[3].GetString(), $"Find {row[1]} · {row[2]}: {found?.GroupId}");
            }
            foreach (var row in root.GetProperty("rejoins").EnumerateArray())
            {
                var lost = Together.ParseGroup(row[1])!;
                var plan = Together.RejoinPlan(Groups(row[0]), lost, row[2].GetBoolean());
                var expected = row[3].ValueKind == JsonValueKind.Null ? null
                    : new Together.Rejoin(row[3].TryGetProperty("join", out var j) ? j.GetString() : null, row[3].TryGetProperty("create", out var c) ? c.GetString() : null);
                Assert(plan == expected, $"Rejoin {lost.GroupName} · {row[2]}: {plan}");
            }
            Assert(Together.WaitingText("mira") == "mira n’a pas encore lancé la soirée", "Waiting words");
            // An invitation with its host: the group made again since is the one to join; none yet, Mira can wait for it.
            var invite = new Together.Invitation("7464412130f54334a8a14638f0060cd6", "http://100.101.102.103:8096", "mira");
            List<Together.Group> again = [new("b61818a0ff7c4c6eb39e2b73b85f3bcc", "Groupe de mira", ["mira"], "Idle")];
            var answer = Together.Answer(invite, again, "http://100.101.102.103:8096", null);
            Assert(answer.Kind == Together.InviteKind.Join && answer.Group == again[0], answer.Text);
            answer = Together.Answer(invite, [], "http://100.101.102.103:8096", null);
            Assert(answer.Kind == Together.InviteKind.Waiting && answer.Text == "mira n’a pas encore lancé la soirée : Mira peut t’y faire entrer dès que le groupe est ouvert.", answer.Text);
            Assert(Together.Answer(invite, [], "http://192.168.1.20:8096", null).Kind == Together.InviteKind.OtherServer, "Waiting is for this Jellyfin only");
            // Waited for: Jellyfin read again until the group opens; a time it does not answer changes nothing.
            var reads = 0;
            List<IReadOnlyList<Together.Group>?> answers = [[], null, [new Together.Group("11111111111111111111111111111111", "Groupe de léa", ["léa"], "Idle")], again];
            var waited = await Together.WaitForGroupAsync(_ => Task.FromResult(answers[Math.Min(reads++, answers.Count - 1)]), invite, TimeSpan.FromMilliseconds(5), CancellationToken.None);
            Assert(waited == again[0] && reads == 4, $"Waited: {waited.GroupId} after {reads} reads");
            using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(60));
            var stopped = false;
            try { await Together.WaitForGroupAsync(_ => Task.FromResult<IReadOnlyList<Together.Group>?>([]), invite, TimeSpan.FromMilliseconds(5), stop.Token); }
            catch (OperationCanceledException) { stopped = true; }
            Assert(stopped, "Waiting stops when canceled");
        });
        await Test("Toujours là : la question après 3 épisodes de suite sans rien toucher, allumée par défaut, comme l’iPhone (tests/fixtures/still-watching.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "still-watching.json")));
            Assert(fixture.RootElement.GetProperty("episodes").GetInt32() == StillWatching.Episodes && new PlayerSettings().StillWatching, "3 episodes, on by default");
            var start = new DateTimeOffset(2026, 11, 6, 23, 0, 0, TimeSpan.FromHours(1));
            foreach (var row in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var watch = new StillWatching();
                foreach (var played in row[0].EnumerateArray()) watch.Started(start.AddSeconds(played[0].GetDouble()), played[1].GetBoolean());
                var input = row[1].ValueKind == JsonValueKind.Null ? DateTimeOffset.MinValue : start.AddSeconds(row[1].GetDouble());
                var asks = watch.Asks(input, row[2].GetBoolean());
                Assert(asks == row[3].GetBoolean(), $"{row}: {asks}");
            }
            var pad = new StillWatching();
            pad.Started(start, false); pad.Started(start.AddMinutes(25), true); pad.Started(start.AddMinutes(50), true);
            Assert(pad.Asks(DateTimeOffset.MinValue, true), "Three untouched");
            pad.Touched(start.AddMinutes(60));
            Assert(!pad.Asks(DateTimeOffset.MinValue, true), "A controller press Mira read counts as someone there");
            pad.Clear(); Assert(!pad.Asks(DateTimeOffset.MinValue, true) && pad.Untouched(DateTimeOffset.MinValue) == 0, "Cleared with the player");
            Assert(StillWatching.Reason("S01 E04").EndsWith("S01 E04", StringComparison.Ordinal) && !StillWatching.Reason(null).Contains("suivre", StringComparison.Ordinal), StillWatching.Reason(null));
            return Task.CompletedTask;
        });
        await Test("Spoilers : un épisode pas commencé sans son image ni son résumé, réglage éteint par défaut, comme l’iPhone (tests/fixtures/spoilers.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "spoilers.json")));
            Assert(!new PlayerSettings().HideSpoilers, "Off by default");
            foreach (var row in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var item = new MediaItem { Id = "e", Type = row[0].GetString()!, UserData = new() { Played = row[1].GetBoolean(), PlaybackPositionTicks = row[2].GetInt64() } };
                Assert(Spoilers.Hides(item, row[3].GetBoolean()) == row[4].GetBoolean(), $"{row}");
            }
            // A wide card of an episode not started: its season's art or the series', never a still of its own.
            var next = new MediaItem
            {
                Id = "e", Type = "Episode", SeriesId = "series", SeasonId = "season", ImageTags = new() { ["Primary"] = "still", ["Thumb"] = "thumb" },
                ParentBackdropItemId = "series", ParentBackdropImageTags = ["backdrop"], ImageBlurHashes = new() { ["Primary"] = new() { ["still"] = "LEHV6nWB2yk8pyo0adR*.7kCMdnj" } },
            };
            var started = next with { UserData = new() { PlaybackPositionTicks = 1 } };
            try
            {
                Spoilers.On = true;
                Assert(Artwork.Landscape(next) == new ImageRef("series", "Backdrop", "backdrop") && Artwork.Landscape(started) == new ImageRef("e", "Thumb", "thumb"), "Wide card with spoilers hidden");
                Assert(Spoilers.Still(next) == new ImageRef("e", "Primary", "still") && BlurHash.Of(next, Spoilers.Still(next)) is not null, "The still's BlurHash stands in for it");
                // A series without art of its own (Jellyfin found no metadata for it: its episodes keep the frame it took
                // from each video, as « Bord Test » on Jellyfin 12.1): never the still either, on a wide card nor on a
                // banner (Home's, « À suivre » on top of Séries); no picture rather than the still.
                var bare = next with { ParentBackdropItemId = null, ParentBackdropImageTags = [] };
                var bareThumb = bare with { ImageTags = new() { ["Thumb"] = "thumb" } };
                Assert(Artwork.Landscape(bare) == Artwork.None && Artwork.Landscape(bareThumb) == Artwork.None && Artwork.Backdrop(bare) == Artwork.None
                    && Artwork.Backdrop(bareThumb with { BackdropImageTags = ["own"] }) == Artwork.None && BlurHash.Of(bare, Artwork.Landscape(bare)) is null,
                    $"Series without art: {Artwork.Landscape(bare)} | {Artwork.Landscape(bareThumb)} | {Artwork.Backdrop(bare)}");
                Assert(Artwork.Backdrop(next) == new ImageRef("series", "Backdrop", "backdrop") && Artwork.Backdrop(next with { BackdropImageTags = ["own"] }) == new ImageRef("series", "Backdrop", "backdrop"),
                    "Banner: the series' backdrop");
                // Its own title page, opened on purpose, shows everything; started, it shows as before.
                Assert(Artwork.Backdrop(bare, ownPage: true) == new ImageRef("e", "Thumb", "thumb") && Artwork.Backdrop(started with { ParentBackdropItemId = null, ParentBackdropImageTags = [] }) == new ImageRef("e", "Thumb", "thumb"),
                    "Title page, started");
                // A new episode's notice: the series' backdrop, else nothing; its still when spoilers are shown.
                Assert(NewEpisodes.Picture(next) == new ImageRef("series", "Backdrop", "backdrop") && NewEpisodes.Picture(bare) is null, $"Notice: {NewEpisodes.Picture(next)} | {NewEpisodes.Picture(bare)}");
            }
            finally { Spoilers.On = false; }
            Assert(Artwork.Landscape(next) == new ImageRef("e", "Thumb", "thumb") && Artwork.Backdrop(next with { ParentBackdropItemId = null }) == new ImageRef("e", "Thumb", "thumb")
                && NewEpisodes.Picture(next) == new ImageRef("e", "Primary", "still") && NewEpisodes.Picture(next with { ImageTags = [] }) is null, "Off: as before");
            return Task.CompletedTask;
        });
        await Test("Touches média du Mac : « Now Playing » redit seulement ce qui change, touches comme sous Windows", () =>
        {
            var at = new DateTimeOffset(2026, 11, 7, 21, 0, 0, TimeSpan.FromHours(1));
            var clock = new NowPlaying();
            var playing = new NowPlayingState("Arcane", "S01 E02", true, false, true, 100, 2400, 1);
            Assert(clock.Due(playing, at), "The first state is told");
            clock.Tell(playing, at);
            Assert(!clock.Due(playing with { Position = 110 }, at.AddSeconds(10)), "Playing on: the system moves the bar itself");
            Assert(!clock.Due(playing with { Position = 111 }, at.AddSeconds(10)), "A second off: still the system's");
            Assert(clock.Due(playing with { Position = 170 }, at.AddSeconds(10)), "A seek is told");
            Assert(clock.Due(playing with { Position = 110, Paused = true }, at.AddSeconds(10)), "A pause is told");
            Assert(clock.Due(playing with { Position = 120, Rate = 2 }, at.AddSeconds(10)), "Another speed is told");
            Assert(clock.Due(playing with { Position = 110, CanNext = false }, at.AddSeconds(10)) && clock.Due(playing with { Title = "Dune" }, at), "The next episode gone, another title: told");
            Assert(!clock.Due(playing with { Position = 110, Duration = 2400.4 }, at.AddSeconds(10)), "A length read again a little longer: not told");
            clock.Tell(playing with { Paused = true }, at);
            Assert(!clock.Due(playing with { Paused = true }, at.AddMinutes(5)) && clock.Due(playing with { Paused = true, Position = 103 }, at.AddMinutes(5)), "Paused, the bar stands still");
            var tidy = new NowPlayingState("x", "", true, false, false, double.NaN, double.PositiveInfinity, double.NaN).Tidy();
            Assert(tidy.Position == 0 && tidy.Duration == 0 && tidy.Rate == 1, $"Tidy: {tidy}");
            Assert((playing with { Position = 3000 }).Tidy().Position == 2400 && (playing with { Position = -4 }).Tidy().Position == 0, "Within the title");
            Assert(playing.Moving == 1 && (playing with { Paused = true }).Moving == 0 && (playing with { Ready = false }).Moving == 0, "Moving only while it plays");
            clock.Clear();
            Assert(clock.Told is null && clock.Due(playing, at), "Cleared: told from the start");
            foreach (var key in Enum.GetValues<MediaKey>()) Assert(!NowPlaying.Enabled(key, null) && !NowPlaying.Enabled(key, playing with { Ready = false }), $"{key}: nothing before the file is open");
            Assert(NowPlaying.Enabled(MediaKey.TogglePause, playing) && NowPlaying.Enabled(MediaKey.Seek, playing) && NowPlaying.Enabled(MediaKey.Next, playing), "Everything on an episode with a next one");
            var film = playing with { CanNext = false, Duration = 0 };
            Assert(!NowPlaying.Enabled(MediaKey.Next, film) && !NowPlaying.Enabled(MediaKey.Back, film) && !NowPlaying.Enabled(MediaKey.Seek, film) && NowPlaying.Enabled(MediaKey.Stop, film), "No next one, no length: no next track, no jumps");
            Assert(NowPlaying.Changes(MediaKey.Play, paused: true) && !NowPlaying.Changes(MediaKey.Play, paused: false) && NowPlaying.Changes(MediaKey.Pause, paused: false) && !NowPlaying.Changes(MediaKey.Pause, paused: true)
                && NowPlaying.Changes(MediaKey.TogglePause, paused: true) && NowPlaying.Changes(MediaKey.TogglePause, paused: false) && !NowPlaying.Changes(MediaKey.Seek, paused: true), "Play and Pause only when they change something");
            return Task.CompletedTask;
        });
        await Test("Minuterie : pause au bout des minutes, une seule fois, ou arrêt à la fin de l’épisode, comme Mira web (tests/fixtures/sleep.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "sleep.json")));
            foreach (var row in fixture.RootElement.GetProperty("durations").EnumerateArray())
                Assert(SleepTimer.Duration(row[0].GetInt32()) == row[1].GetString(), $"{row[0]}: {SleepTimer.Duration(row[0].GetInt32())}");
            var start = new DateTimeOffset(2026, 10, 14, 23, 0, 0, TimeSpan.FromHours(2));
            foreach (var row in fixture.RootElement.GetProperty("status").EnumerateArray())
            {
                var timer = new SleepTimer(); int? choice = row[0].ValueKind == JsonValueKind.Null ? null : row[0].GetInt32();
                timer.Choose(choice, start);
                var now = start.AddSeconds(row[1].GetInt32());
                var due = timer.Due(now); var status = timer.Status(now);
                Assert(due == row[3].GetBoolean() && status == (row[2].ValueKind == JsonValueKind.Null ? null : row[2].GetString()), $"{choice} after {row[1]} s: {due} « {status} »");
                if (due) Assert(timer.Chosen is null && !timer.AtEnd, "Off once due");
            }
            var end = new SleepTimer(); end.Choose(0, start);
            Assert(end.AtEnd && end.Chosen == 0 && !end.Due(start.AddHours(5)), "At the end: no pause");
            end.Clear();
            Assert(!end.AtEnd && end.Chosen is null && end.Status(start) is null && string.Join(",", SleepTimer.Choices) == "15,30,60,90,120", "Cleared");
            return Task.CompletedTask;
        });
        await Test("Reprise un peu avant l’arrêt, sauf sous 30 s de visionnage, comme Mira web (tests/fixtures/resume.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "resume.json")));
            Assert(string.Join(",", PlaybackSession.ResumeBackChoices) == string.Join(",", fixture.RootElement.GetProperty("choices").EnumerateArray().Select(x => x.GetInt32())), "The same choices");
            Assert(PlaybackSession.ResumeBackFrom == fixture.RootElement.GetProperty("from").GetDouble() && new PlayerSettings().ResumeBack == 5, "From 30 s watched, 5 s by default");
            foreach (var row in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var at = PlaybackSession.ResumeBack(row[0].GetDouble(), row[1].GetInt32());
                Assert(Math.Abs(at - row[2].GetDouble()) < 1e-9, $"{row[0]} s, {row[1]} s back: {at}");
            }
            var hour = TimeSpan.FromHours(1).Ticks;
            MediaItem Film(long position, bool played = false) => new() { Id = "a", RunTimeTicks = hour, UserData = new() { PlaybackPositionTicks = position, Played = played } };
            Assert(PlaybackSession.StartAt(Film(TimeSpan.FromMinutes(20).Ticks), remember: true, back: 5) == 1195, "Resumes 5 s before");
            Assert(PlaybackSession.StartAt(Film(TimeSpan.FromMinutes(20).Ticks), remember: false, back: 5) == 0, "Not remembered: from the start");
            Assert(PlaybackSession.StartAt(Film(TimeSpan.FromMinutes(56).Ticks), remember: true, back: 5) == 0, "Nearly finished: starts over");
            return Task.CompletedTask;
        });
        await Test("Volume : au-delà de 100 %, mpv reste à 100 et le filtre amplifie sans saturer", () =>
        {
            Assert(VolumeBoost.Split(80) == (80, 1) && VolumeBoost.Split(100) == (100, 1), "Up to 100, mpv's own volume and no gain");
            Assert(VolumeBoost.Split(150) is (100, var gain) && Math.Abs(gain - 3.375) < 1e-9, "150 is mpv's 150: 100 then 1.5³ of gain");
            Assert(VolumeBoost.Split(200) is (100, 8) && VolumeBoost.Split(260) is (100, 8), "The level stops at 200, 8 times louder (+18 dB)");
            Assert(VolumeBoost.Split(-5) == (0, 1) && VolumeBoost.Clamp(double.NaN) == 80, "Below zero is silence; a broken saved level is the default");
            Assert(VolumeBoost.Filter(3.375) == "@mira-boost:lavfi=[volume@gain=volume=3.375:precision=float,alimiter=limit=0.95:level=disabled]",
                "Gain in floating point, then a limiter at −0.4 dB without gain of its own, under a label for live changes");
            Assert(VolumeBoost.Filter(1.157625) == "@mira-boost:lavfi=[volume@gain=volume=1.1576:precision=float,alimiter=limit=0.95:level=disabled]", "Gain written with a dot, four decimals");
            Assert(VolumeBoost.Reported(150) == 100 && VolumeBoost.Reported(42.4) == 42, "Jellyfin's scale stops at 100");
            Assert(VolumeBoost.Text(135.2) == "135 %" && VolumeBoost.Text(0) == "0 %", "The level beside the slider");
            return Task.CompletedTask;
        });
        await Test("Son de nuit : un compresseur en tête de la chaîne, gardé, jamais avec le son envoyé à l’ampli (Windows et Mac)", () =>
        {
            Assert(!new PlayerSettings().NightSound, "Off by default");
            Assert(NightSound.Filter == "@mira-night:lavfi=[acompressor=threshold=0.0625:ratio=4:attack=10:release=300:makeup=2.5:knee=4,alimiter=limit=0.95:level=disabled]",
                "A compressor without look-ahead (no delay), +8 dB for what stays quiet, a limiter without gain of its own, under its own label");
            Assert(NightSound.Filter.StartsWith('@' + NightSound.Label + ':') && NightSound.Label != VolumeBoost.Label, "Its own label: the boost and it come and go apart");
            Assert(NightSound.Applies(true, AudioOutput.Off) && NightSound.Applies(true, null), "Chosen, sound decoded by Mira: on");
            Assert(!NightSound.Applies(true, AudioOutput.Optical) && !NightSound.Applies(true, AudioOutput.Hdmi) && !NightSound.Applies(false, AudioOutput.Off), "Never with passthrough, never unchosen");
            Assert(NightSound.Details(true, AudioOutput.Hdmi, refused: false) == "Pas avec le son envoyé à l’ampli", "Says why it does nothing with passthrough");
            Assert(NightSound.Details(true, AudioOutput.Off, refused: true) == "Ce lecteur ne sait pas le faire.", "Says when mpv refused it");
            Assert(NightSound.Details(false, AudioOutput.Off, refused: false) == "Explosions plus douces, voix plus claires", "Otherwise, what it does");
            var kept = System.Text.Json.JsonSerializer.Deserialize<PlayerSettings>(System.Text.Json.JsonSerializer.Serialize(new PlayerSettings { NightSound = true }));
            Assert(kept?.NightSound == true, "Kept with the settings");
            return Task.CompletedTask;
        });
        await Test("Sous-titres : taille, fond sombre, couleur, gras et hauteur donnés à mpv, ses défauts sinon (Windows et Mac)", () =>
        {
            var plain = SubtitleStyle.Options(new PlayerSettings());
            Assert(plain.Where(x => x.Value is not null).SequenceEqual([("sub-font-size", "40"), ("sub-ass-override", "force"), ("sub-ass-style-overrides", "")]), "Default style: " + string.Join(", ", plain));
            var options = SubtitleStyle.Options(new PlayerSettings { SubtitleSize = 52, SubtitleBackground = true, SubtitleColor = SubtitleStyle.Yellow, SubtitleBold = true, SubtitleHeight = 88 });
            var styled = options.ToDictionary(x => x.Name, x => x.Value);
            Assert(styled["sub-font-size"] == "52" && styled["sub-color"] == "#FFE14D" && styled["sub-bold"] == "yes" && styled["sub-pos"] == "88", "Text: " + string.Join(", ", options));
            Assert(styled["sub-border-style"] == "background-box" && styled["sub-back-color"] == SubtitleStyle.Box && styled["sub-shadow-offset"] == "4" && styled["sub-outline-size"] == "0", "Box: " + string.Join(", ", options));
            // An anime's styled ASS too (ogsas, 2026-12-21): its dialogue drawn as an SRT, in bold when chosen.
            Assert(styled["sub-ass-override"] == "force" && styled["sub-ass-style-overrides"] == "Bold=1", "Styled ASS: " + string.Join(", ", options));
            // The same options either way: turned off, what Mira set goes back to mpv's default.
            Assert(plain.Select(x => x.Name).SequenceEqual(options.Select(x => x.Name)), "Options: " + string.Join(", ", options));
            // Subtitles in pictures (PGS, DVD): their own size at 40, never so large that a long line is cut, in the small window too.
            Assert(SubtitleStyle.PictureScale(40) == 1 && SubtitleStyle.PictureScale(48) == 1.2 && SubtitleStyle.PictureScale(20) == .5 && SubtitleStyle.PictureScale(70) == SubtitleStyle.LargestPicture
                && SubtitleStyle.PictureScale(24, 1.5) == .9 && SubtitleStyle.PictureScale(40, 2) == SubtitleStyle.LargestPicture && SubtitleStyle.PictureScale(40, double.NaN) == 1, "Pictures' size");
            Assert(SubtitleStyle.LargestPicture * .78 < 1, "The longest line of a real film, 78 % of its picture, never cut");
            Assert(SubtitleStyle.Limits(false, false) is null && SubtitleStyle.Limits(true, false)!.Contains("images") && SubtitleStyle.Limits(true, true)!.Contains("Jellyfin"), "What pictures cannot follow is said");
            Assert(SubtitleStyle.Height(150) == 100 && SubtitleStyle.Height(95) == 94 && SubtitleStyle.Height(0) == 82 && SubtitleStyle.Heights[0] == (100, "En bas"), "Heights");
            Assert(SubtitleStyle.Color("White") == "#FFFFFF" && SubtitleStyle.Color("Rouge") == "#FFFFFF" && SubtitleStyle.Color("Cyan") == "#7FE3F2", "Colour");
            // « − » and « + » of the player's ⋮: a step each, never past the slider's ends, the value itself = the default.
            Assert(SubtitleStyle.Resized(40, 1) == 44 && SubtitleStyle.Resized(40, -1) == 36 && SubtitleStyle.Resized(68, 1) == 70 && SubtitleStyle.Resized(22, -1) == 20
                && SubtitleStyle.Resized(56, 0) == 40 && SubtitleStyle.Resized(62, 1, 24, 64) == 64 && SubtitleStyle.Resized(26, -1, 24, 64) == 24, "Size steps");
            return Task.CompletedTask;
        });
        await Test("Sous-titres : police, contour et fond donnés à mpv (Windows et Mac)", () =>
        {
            static Dictionary<string, string?> Of(Action<PlayerSettings> change) { var s = new PlayerSettings(); change(s); return SubtitleStyle.Options(s).ToDictionary(x => x.Name, x => x.Value); }
            var plain = Of(_ => { });
            Assert(plain["sub-font"] is null && plain["sub-outline-size"] is null && !plain.ContainsKey("sub-shadow-color"), "Nothing chosen: mpv's own font and outline, as before");
            Assert(Of(s => s.SubtitleOutline = SubtitleStyle.Thick)["sub-outline-size"] == "3" && Of(s => s.SubtitleOutline = SubtitleStyle.None)["sub-outline-size"] == "0", "Outline");
            Assert(Of(s => { s.SubtitleOutline = SubtitleStyle.Thick; s.SubtitleSize = 70; })["sub-outline-size"] == "5.25", "The thick outline grows with the text");
            // mpv 0.38 and later: sub-shadow-color is another name of sub-back-color, which must be put back before it; older:
            // sub-back-color would draw a box.
            var options = SubtitleStyle.Options(new PlayerSettings { SubtitleOutline = SubtitleStyle.Shadow }); var shadow = options.ToDictionary(x => x.Name, x => x.Value);
            Assert(shadow["sub-shadow-offset"] == "2.4" && shadow["sub-outline-size"] == "0.6" && shadow["sub-back-color"] is null && shadow["sub-border-style"] is null, "Shadow: " + string.Join(", ", options));
            Assert(options.ToList().FindIndex(x => x.Name == "sub-shadow-color") > options.ToList().FindIndex(x => x.Name == "sub-back-color"), "The shadow's colour comes last");
            var black = Of(s => { s.SubtitleBackground = s.SubtitleBlack = true; s.SubtitleOutline = SubtitleStyle.Shadow; });
            Assert(black["sub-back-color"] == "#FF000000" && black["sub-outline-size"] == "0" && black["sub-shadow-offset"] == SubtitleStyle.BoxMargin && !black.ContainsKey("sub-shadow-color"), "On a background: neither outline nor shadow");
            Assert(Of(s => s.SubtitleFont = "Typewriter")["sub-font"] == "Courier Prime" && Of(s => s.SubtitleFont = "Wingdings")["sub-font"] is null, "Font, an unknown one left out");
            // mpv counts a size in the height of a line, not of the letters: as large in every font, it is told more (Dell, 2026-12-24).
            Assert(plain["sub-font-size"] == "40" && Of(s => s.SubtitleFont = "Rounded")["sub-font-size"] == "49.3" && Of(s => { s.SubtitleFont = "Serif"; s.SubtitleSize = 52; })["sub-font-size"] == "61.7", "Letters as large in every font");
            return Task.CompletedTask;
        });
        await Test("Sous-titres, les looks : six en un clic, sans toucher à la taille ni à la hauteur, « Personnalisé » pour le reste", () =>
        {
            Assert(SubtitleLook.All.Select(x => x.Name).SequenceEqual(["Classic", "Outline", "Shadow", "BlackBox", "Cinema", "Typewriter"]), "Six looks");
            Assert(SubtitleLook.Of(new PlayerSettings())?.Name == "Classic" && SubtitleLook.State(new PlayerSettings()) == "Classique, 40", "What Mira always drew is the first");
            foreach (var look in SubtitleLook.All)
            {
                var settings = new PlayerSettings { SubtitleSize = 52, SubtitleHeight = 88 };
                foreach (var before in SubtitleLook.All) { before.Apply(settings); look.Apply(settings); Assert(SubtitleLook.Of(settings) == look, $"{look.Name} after {before.Name}"); }
                Assert(settings is { SubtitleSize: 52, SubtitleHeight: 88 }, look.Name + ": the size and the height stay");
                var kept = System.Text.Json.JsonSerializer.Deserialize<PlayerSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
                Assert(SubtitleLook.Of(kept) == look, look.Name + ": kept with the settings");
                Assert(SubtitleStyle.Options(settings).ToList() is var options && options.Count > 0 && SubtitleLook.All.Count(x => { var s = new PlayerSettings { SubtitleSize = 52, SubtitleHeight = 88 }; x.Apply(s); return SubtitleStyle.Options(s).SequenceEqual(options); }) == 1, look.Name + ": drawn unlike the others");
            }
            var own = new PlayerSettings { SubtitleColor = SubtitleStyle.Green };
            Assert(SubtitleLook.Of(own) is null && SubtitleLook.State(own) == "Personnalisé, 40", "Any other mix");
            // Settings of 0.9.33 and before: a dark box, whose outline was never drawn, keeps its look.
            var old = System.Text.Json.JsonSerializer.Deserialize<PlayerSettings>("{\"SubtitleBackground\":true,\"SubtitleColor\":\"Yellow\"}")!;
            Assert(SubtitleStyle.Background(old) == SubtitleStyle.Dark && SubtitleStyle.Options(old).First(x => x.Name == "sub-back-color").Value == SubtitleStyle.Box, "An older file's dark box");
            // On a background the outline is not drawn: it does not make another look.
            var box = new PlayerSettings { SubtitleOutline = SubtitleStyle.Thick }; SubtitleStyle.SetBackground(box, SubtitleStyle.Black);
            Assert(SubtitleLook.Of(box)?.Name == "BlackBox" && !SubtitleStyle.OutlineDrawn(box), "A black box, whatever outline was chosen before");
            SubtitleStyle.SetBackground(box, SubtitleStyle.None);
            Assert(SubtitleStyle.OutlineDrawn(box) && SubtitleStyle.Outline(box) == SubtitleStyle.Thick, "Without it, the outline chosen is back");
            return Task.CompletedTask;
        });
        await Test("Sous-titres : les polices de Mira écrites sur le disque pour mpv, une fois, réparées si elles ont changé", () =>
        {
            var folder = Path.Combine(run.Root, "subtitle-fonts"); var opened = 0;
            Stream Open(string file) { opened++; return new MemoryStream(System.Text.Encoding.UTF8.GetBytes("font " + file)); }
            var fonts = new SubtitleFonts(folder, Open);
            Assert(fonts.Ready() == folder && SubtitleFont.All.SelectMany(x => x.Files).All(x => File.ReadAllText(Path.Combine(folder, x)) == "font " + x), "Every file written");
            var count = opened; Assert(fonts.Ready() == folder && opened == count, "Written once");
            File.WriteAllText(Path.Combine(folder, "CourierPrime-Bold.ttf"), "x"); File.Delete(Path.Combine(folder, "PT_Serif-Web-Bold.ttf"));
            Assert(new SubtitleFonts(folder, Open).Ready() == folder && File.ReadAllText(Path.Combine(folder, "CourierPrime-Bold.ttf")) == "font CourierPrime-Bold.ttf" && File.Exists(Path.Combine(folder, "PT_Serif-Web-Bold.ttf")), "Cut short or gone: written again");
            Assert(new SubtitleFonts(Path.Combine(folder, "CourierPrime-Bold.ttf"), Open).Ready() is null, "Nowhere to write: no folder, mpv's own font");
            // The height of a line kept in Core is the one in the files (OS/2: winAscent and winDescent, as mpv reads it).
            var assets = Path.Combine(TestSupport.Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory), "src", "Mira.Desktop", "Assets", "Fonts");
            foreach (var (font, file) in SubtitleFont.All.SelectMany(x => x.Files.Select(file => (x, file))))
            {
                var bytes = File.ReadAllBytes(Path.Combine(assets, file.StartsWith("Nunito", StringComparison.Ordinal) ? "" : "Subtitles", file));
                int Short(int at) => bytes[at] << 8 | bytes[at + 1];
                int Table(string name) { for (var at = 12; ; at += 16) if (System.Text.Encoding.ASCII.GetString(bytes, at, 4) == name) return Short(at + 8) << 16 | Short(at + 10); }
                var line = (Short(Table("OS/2") + 74) + Short(Table("OS/2") + 76)) / (double)Short(Table("head") + 18);
                Assert(Math.Abs(line - font.Line) < .002, $"{file}: a line of {line:0.###}, {font.Line} in Core");
            }
            Assert(SubtitleFont.All.Select(x => x.Name).SequenceEqual(["Standard", "Rounded", "Condensed", "Serif", "Typewriter", "Comic"]) && SubtitleFont.Of("?").Name == "Standard", "Six fonts");
            return Task.CompletedTask;
        });
        await Test("Image dans l’image : ouverte en bas à droite de l’écran de Mira ou là où elle était, à la forme de la vidéo, à l’échelle de son écran (Windows et Mac)", () =>
        {
            ScreenFit.Screen Screen(double left, double top, double width, double height, double scale = 1) => new(new(left, top, width, height), scale);
            // A 1080p screen at 100 % (taskbar below), a smaller one on its right, and one at 150 % further right.
            var primary = Screen(0, 0, 1920, 1032); var small = Screen(1920, 0, 1366, 728); var scaled = Screen(3286, 0, 2560, 1392, 1.5);
            const double Wide = 16d / 9;
            Assert(PictureInPicture.Open([primary], null, (960, 500), Wide) is { Left: 1416, Top: 738, Width: 480, Height: 270 }, "First time: 480 × 270 at the bottom right, 24 px from the edges");
            Assert(PictureInPicture.Open([primary, small], null, (2500, 300), Wide) is { Left: 2782, Top: 434, Width: 480, Height: 270 }, "On the screen showing Mira's middle");
            Assert(PictureInPicture.Open([primary, small, scaled], null, (4000, 500), Wide) is { Left: 5090, Top: 951, Width: 720, Height: 405 }, "At 150 %: 480 device-independent pixels, 720 device pixels");
            Assert(PictureInPicture.Open([primary, small], null, (-5000, 0), Wide) is { Left: 1416, Top: 738 }, "Mira's middle on no screen: the first one");
            // Where it was left: kept while most of it is on a screen present, moved inside it; otherwise the first time's place.
            Assert(PictureInPicture.Open([primary], new(100, 100, 640), (960, 500), Wide) is { Left: 100, Top: 100, Width: 640, Height: 360 }, "Back where it was, as wide");
            Assert(PictureInPicture.Open([primary, small, scaled], new(3400, 100, 320), null, Wide) is { Left: 3400, Top: 100, Width: 480, Height: 270 }, "Its width at the scale of the screen it is on");
            Assert(PictureInPicture.Open([primary, small, scaled], new(5600, 100, 320), null, Wide) is { Left: 5366, Top: 100 }, "Mostly on its screen: moved inside it");
            Assert(PictureInPicture.Open([primary], new(-2000, 100, 480), null, Wide) is { Left: 1416, Top: 738 }, "Its screen unplugged: at the bottom right of one present");
            Assert(PictureInPicture.Open([primary], new(double.NaN, 100, 480), null, Wide) is { Left: 1416 } && PictureInPicture.Open([primary], new(100, 100, 0), null, Wide) is { Left: 1416 }, "A broken saved place is ignored");
            // The skip pill over the seek bar: the play button leaves it its row, or leaves (a window too low for both).
            foreach (var height in new[] { 144d, 162, 200, 240, 270, 340, 405, 620 })
            {
                var fit = PictureInPicture.ControlsFor(height * Wide, height);
                if (fit.RiseForSkip(height) is not { } rise) { Assert(height < 200, $"The play button leaves at {height}"); continue; }
                var top = height / 2 - fit.Play / 2 - rise; var bottom = top + fit.Play;
                Assert(rise >= 0 && top >= PictureInPicture.Controls.Margin + fit.Corner && bottom + 6 <= height - fit.SkipBottom - PictureInPicture.SkipHeight + .01, $"At {height}: play from {top} to {bottom}, rise {rise}");
            }
            Assert(PictureInPicture.ControlsFor(1100, 620).RiseForSkip(620) == 0, "Room enough: the play button stays in the middle");
            Assert(PictureInPicture.Open([], null, null, Wide) is null && PictureInPicture.Open([Screen(0, 0, 0, 0), Screen(0, 0, 1920, 1032, double.NaN)], null, null, Wide) is null, "No usable screen");
            // A tall video stays within 60 % of the screen's height; the narrowest keeps 144 on its shorter side.
            Assert(PictureInPicture.Open([primary], null, null, 9d / 16) is { Width: 348, Height: 619 }, "A portrait video, narrower");
            Assert(PictureInPicture.Widths(primary, Wide) is (256, > 1100 and < 1101) && PictureInPicture.Widths(primary, .5) is (144, > 309 and < 310), "Narrowest and widest");
            Assert(PictureInPicture.Aspect(0, 0) == Wide && PictureInPicture.Aspect(1920, 800) == 2.4 && PictureInPicture.Aspect(4000, 1000) == 2.4 && PictureInPicture.Aspect(100, 1000) == .5
                && PictureInPicture.Aspect(double.NaN, 5) == Wide && PictureInPicture.Aspect(720, 576) == 1.25, "The video's shape, 16:9 while unknown");
            // Where it was left, for the next time: its corner in device pixels, its width in device-independent pixels.
            Assert(PictureInPicture.Remember(new(5090, 951, 720, 405), scaled) == new PictureInPicture.Spot(5090, 951, 480), "Remembered at 150 %");
            return Task.CompletedTask;
        });
        await Test("Image dans l’image : agrandie ou réduite par un bord ou un coin à la forme de la vidéo, entre ses limites, et toujours sur un écran", () =>
        {
            var primary = new ScreenFit.Screen(new(0, 0, 1920, 1032), 1); var small = new ScreenFit.Screen(new(1920, 0, 1366, 728), 1);
            const double Wide = 16d / 9;
            var start = new ScreenFit.Pixels(1416, 738, 480, 270);
            ScreenFit.Pixels Pull(PictureInPicture.Edge edge, double dx, double dy) => PictureInPicture.Resize(start, edge, dx, dy, Wide, primary);
            Assert(Pull(PictureInPicture.Edge.Right, 160, 40) == new ScreenFit.Pixels(1416, 738, 640, 360), "The right edge: wider, the top left corner kept");
            Assert(Pull(PictureInPicture.Edge.Left, -160, 0) == new ScreenFit.Pixels(1256, 738, 640, 360), "The left edge: its right side kept");
            Assert(Pull(PictureInPicture.Edge.Top, 0, -90) == new ScreenFit.Pixels(1416, 648, 640, 360), "The top edge: its bottom kept");
            Assert(Pull(PictureInPicture.Edge.Bottom, 0, 90) == new ScreenFit.Pixels(1416, 738, 640, 360), "The bottom edge: its top kept");
            Assert(Pull(PictureInPicture.Edge.TopLeft, -160, -10) == new ScreenFit.Pixels(1256, 648, 640, 360), "A corner follows the way it was pulled the most, the opposite corner kept");
            Assert(Pull(PictureInPicture.Edge.BottomRight, -1000, -1000) == new ScreenFit.Pixels(1416, 738, 256, 144), "Never below 144 on its shorter side");
            Assert(Pull(PictureInPicture.Edge.Right, 5000, 0) is { Width: 1101, Height: 619 }, "Never above 60 % of the screen");
            // The edges and corners under the pointer, the corners reaching twice as far along the edges.
            Assert(PictureInPicture.EdgeAt(2, 100, 480, 270) == PictureInPicture.Edge.Left && PictureInPicture.EdgeAt(478, 100, 480, 270) == PictureInPicture.Edge.Right
                && PictureInPicture.EdgeAt(100, 2, 480, 270) == PictureInPicture.Edge.Top && PictureInPicture.EdgeAt(100, 268, 480, 270) == PictureInPicture.Edge.Bottom, "Sides");
            Assert(PictureInPicture.EdgeAt(2, 2, 480, 270) == PictureInPicture.Edge.TopLeft && PictureInPicture.EdgeAt(5, 12, 480, 270) == PictureInPicture.Edge.TopLeft && PictureInPicture.EdgeAt(470, 3, 480, 270) == PictureInPicture.Edge.TopRight
                && PictureInPicture.EdgeAt(3, 262, 480, 270) == PictureInPicture.Edge.BottomLeft && PictureInPicture.EdgeAt(478, 268, 480, 270) == PictureInPicture.Edge.BottomRight, "Corners");
            Assert(PictureInPicture.EdgeAt(5, 20, 480, 270) == PictureInPicture.Edge.Left && PictureInPicture.EdgeAt(240, 135, 480, 270) is null && PictureInPicture.EdgeAt(-1, 5, 480, 270) is null && PictureInPicture.EdgeAt(5, 5, 0, 0) is null, "Inside, outside");
            // Another shape (the next title): as wide, held by its side nearest the screen's edge.
            Assert(PictureInPicture.Refit(start, 4d / 3, primary) == new ScreenFit.Pixels(1416, 648, 480, 360), "At the bottom right: its bottom right corner kept");
            Assert(PictureInPicture.Refit(new(100, 100, 480, 270), 4d / 3, primary) == new ScreenFit.Pixels(100, 100, 480, 360), "At the top left: its top left corner kept");
            // Let go partly off the screens: inside the one showing most of it, or the nearest.
            Assert(PictureInPicture.Settle(new(1800, 900, 480, 270), [primary, small]) == new ScreenFit.Pixels(1440, 762, 480, 270), "Back inside its screen, above the taskbar");
            Assert(PictureInPicture.Settle(new(1700, 100, 480, 270), [primary, small]) == new ScreenFit.Pixels(1920, 100, 480, 270), "Across two screens: the one showing most of it");
            Assert(PictureInPicture.Settle(new(5000, 5000, 480, 270), [primary, small]) == new ScreenFit.Pixels(2806, 458, 480, 270), "Off every screen: the nearest");
            Assert(PictureInPicture.Settle(start, []) == start && PictureInPicture.ScreenOf(start, []) is null, "No screen: left as it is");
            return Task.CompletedTask;
        });
        await Test("Image dans l’image : sous-titres agrandis pour rester lisibles dans la petite fenêtre, jamais réduits", () =>
        {
            Assert(PictureInPicture.SubtitleScale(40, 270) == 1.33, $"480 × 270, size 40: {PictureInPicture.SubtitleScale(40, 270)}");
            Assert(PictureInPicture.SubtitleScale(40, 144) == 2, "The smallest window: at most doubled");
            Assert(PictureInPicture.SubtitleScale(40, 720) == 1 && PictureInPicture.SubtitleScale(60, 270) == 1, "Already large enough: mpv's own size");
            Assert(PictureInPicture.SubtitleScale(0, 270) == 1 && PictureInPicture.SubtitleScale(40, double.NaN) == 1 && PictureInPicture.SubtitleScale(40, 0) == 1, "Nothing known: mpv's own size");
            return Task.CompletedTask;
        });
        await Test("Image dans l’image : commandes à la taille de la petite fenêtre, sous-titres au-dessus d’elles, « 10 » au milieu de son cercle (Windows et Mac)", () =>
        {
            var large = PictureInPicture.ControlsFor(480, 270); var smallest = PictureInPicture.ControlsFor(256, 144); var narrow = PictureInPicture.ControlsFor(144, 256);
            Assert(large is { Small: false, Title: true, Jumps: true } && PictureInPicture.ControlsFor(340, 200) == large, "From 340 × 200: the player's own sizes");
            Assert(smallest is { Small: true, Title: false, Jumps: true } && PictureInPicture.ControlsFor(320, 180) is { Small: true, Title: true }, "Smaller: lighter, the title from 300 wide");
            Assert(narrow is { Small: true, Title: false, Jumps: false } && PictureInPicture.ControlsFor(double.NaN, 270).Small, "A narrow window keeps play alone; nothing known is small");
            // Every row fits the smallest window, clear of the band along the edges that resizes it.
            foreach (var (fit, width, height) in new[] { (large, 480d, 270d), (smallest, 256d, 144d), (narrow, 144d, 256d) })
            {
                var corners = PictureInPicture.Controls.Margin + fit.Corner;
                var middle = (fit.Jumps ? 2 * (fit.Jump + fit.Spacing) : 0) + fit.Play;
                Assert(PictureInPicture.Controls.Margin > PictureInPicture.Grip && height - 2 * corners - fit.Play >= 24 && width - middle >= 24 && fit.Bar > corners, $"{width} × {height}: rows and spaces"); Assert(height - corners - fit.SeekRoom >= (height + fit.Play) / 2 && fit.Bottom == fit.Bar + fit.SeekRoom, $"{width} × {height}: the seek bar clear of the play button");
                Assert(Math.Abs(fit.Inset - PictureInPicture.Controls.Margin - (fit.Corner - fit.CornerGlyph) / 2) < .01 && fit.Lift > corners - (fit.Corner - fit.CornerGlyph) / 2, $"{width} × {height}: insets and the subtitles' lift");
            }
            Assert(large.Inset == 16 && smallest.Inset == 14 && large.Lift == 59 && smallest.Lift == 51, "Insets and lifts: above the seek bar");
            Assert(PictureInPicture.SubtitleLift(41, 270, 100) == 84 && PictureInPicture.SubtitleLift(37, 144, 100) == 74 && PictureInPicture.SubtitleLift(27, 270, 100) == 90, "mpv's sub-pos, a share of the window");
            foreach (var (lift, height) in new[] { (41d, 270d), (37d, 144d), (41d, 1000d), (37d, 200d) })
            {
                var raised = height * (100 - PictureInPicture.SubtitleLift(lift, height, 100)!.Value) / 100;
                Assert(raised >= lift && raised < lift + height / 100, $"{height} high: the subtitles' bottom {lift} above the window's ({raised:0.0})");
            }
            Assert(PictureInPicture.SubtitleLift(41, 270, 82) is null && PictureInPicture.SubtitleLift(41, 270, 84) is null && PictureInPicture.SubtitleLift(37, 144, 82) == 74, "Their own height kept when it is already above the controls");
            Assert(PictureInPicture.SubtitleLift(500, 270, 100) == 50 && PictureInPicture.SubtitleLift(41, 0, 100) is null && PictureInPicture.SubtitleLift(double.NaN, 270, 100) is null, "Never above the middle, nothing when nothing is known");
            // The « 10 » centred on the arcs' centre: as far from both ends of each arc as their radius (8.5).
            foreach (var (kind, ends) in new[] { ("rewind", new[] { (4d, 8d), (3.5, 14d) }), ("forward", new[] { (20d, 8d), (20.5, 14d) }) })
            {
                var (x, y) = IconPaths.TenCentre(kind)!.Value;
                Assert(IconPaths.Strokes[kind].StartsWith(FormattableString.Invariant($"M{ends[0].Item1} {ends[0].Item2}A8.5 8.5"), StringComparison.Ordinal), kind + ": " + IconPaths.Strokes[kind]);
                Assert(ends.All(e => Math.Abs(Math.Sqrt(Math.Pow(e.Item1 - x, 2) + Math.Pow(e.Item2 - y, 2)) - 8.5) < .01), $"{kind}: centre ({x}, {y})");
            }
            Assert(IconPaths.TenCentre("play") is null, "Only the jumps carry it");
            return Task.CompletedTask;
        });
        await Test("Sélecteur segmenté : la pastille part en gelée (bord de devant d'abord, étirée puis rebond doux, posée sans bouger), pareille à 60 et 240 Hz (Windows et Mac)", () =>
        {
            Assert(SegmentedSwitch.At(0, 2, 220) == 0 && SegmentedSwitch.At(1, 2, 220) == 110 && SegmentedSwitch.At(5, 2, 220) == 110 && SegmentedSwitch.At(1, 1, 220) == 0, "Equal parts");
            Assert(SegmentedSwitch.Part(55, 2, 220) == .5 && SegmentedSwitch.Part(110, 2, 220) == 1 && SegmentedSwitch.Part(500, 2, 220) == 1 && SegmentedSwitch.Part(10, 2, 0) == 0, "Mid-slide, read back in parts");
            // From the first part (0-45) to the fourth (135-180), as Quality's « Auto » to « 10 ».
            var pill = new JellyPill(); pill.Put(0, 45); pill.Go(135, 180, 10);
            var stretched = 0d; var past = 0d; var shortest = 45d; var leadAhead = false; double? still = null;
            for (var i = 1; i <= 240; i++)
            {
                var now = 10 + i / 240d;
                var (left, right, height) = pill.At(now);
                Assert(right > left && height is > .7 and <= JellyPill.MaxSwell, $"A pill at {i}: {left}-{right}, {height}");
                Assert(right - left <= 45 * (1 + JellyPill.MaxStretch) + 1e-9 && right - left >= 45 * JellyPill.MinSquash - 1e-9, $"Within its stretch at {i}: {right - left}");
                stretched = Math.Max(stretched, right - left); shortest = Math.Min(shortest, right - left);
                past = Math.Max(past, left - 135);
                if (i == 12) leadAhead = right - 45 > (left - 0) * 1.5;
                if (still is null && !pill.Moving(now)) still = now - 10;
            }
            Assert(leadAhead, "The edge in front leads");
            Assert(stretched > 55 && stretched < 80, $"Stretched along the way: {stretched}");
            Assert(past > 1 && past < 8 && shortest < 45, $"A soft rebound: {past} past, {shortest} at its shortest");
            Assert(still is > .3 and < .55, $"Still within half a second: {still}");
            Assert(pill.At(11) == (135, 180, 1), "Landed exactly, at its height");
            // The same curve whatever the frame rate: solved, not stepped.
            var a = new JellyPill(); a.Put(0, 45); a.Go(135, 180, 0);
            var b = new JellyPill(); b.Put(0, 45); b.Go(135, 180, 0);
            for (var i = 1; i <= 4; i++) b.At(i / 240d);
            Assert(a.At(1 / 60d) == b.At(4 / 240d), "60 Hz and 240 Hz alike");
            // Another choice mid-way: from where the pill is, never a jump.
            var c = new JellyPill(); c.Put(0, 45); c.Go(270, 315, 0);
            var before = c.At(.08); c.Go(45, 90, .08); var after = c.At(.08);
            Assert(Math.Abs(before.Left - after.Left) < 1e-9 && Math.Abs(before.Right - after.Right) < 1e-9, $"Turned mid-way from where it was: {before} {after}");
            var back = c.At(.0833);
            Assert(back.Right > after.Right, "Still carried on a little by its speed");
            Assert(!c.Moving(2) && c.At(2) == (45, 90, 1), "Then lands on the new part");
            // Each part as wide as it needs, the others equal: « Auto » no longer cut beside « 6 ».
            var widths = SegmentedSwitch.Widths([47, 44, 42, 42, 32, 32, 42], 316);
            Assert(Math.Abs(widths.Sum() - 316) < 1e-9 && widths[0] >= 47 && widths[1] >= 44 && widths.Skip(2).All(w => Math.Abs(w - widths[2]) < 1e-9) && widths[2] > 44, string.Join(", ", widths));
            Assert(SegmentedSwitch.Widths([40, 40], 200).SequenceEqual([100d, 100d]), "Equal when all fit");
            var tight = SegmentedSwitch.Widths([100, 50], 75);
            Assert(Math.Abs(tight[0] - 50) < 1e-9 && Math.Abs(tight[1] - 25) < 1e-9, "Short of room: in proportion");
            Assert(SegmentedSwitch.Lit(0, 45, 0, 45) == 1 && SegmentedSwitch.Lit(45, 90, 0, 45) == 0 && SegmentedSwitch.Lit(22.5, 67.5, 0, 45) == .5, "Ink by the pill's cover");
            return Task.CompletedTask;
        });
        await Test("Titre coupé : défile au survol de sa place pour montrer sa fin, puis revient à son début (Windows et Mac)", () =>
        {
            static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);
            Assert(TitleSlide.IsCut(120.4, 100) && !TitleSlide.IsCut(100.3, 100) && !TitleSlide.IsCut(80, 100) && !TitleSlide.IsCut(double.PositiveInfinity, 100) && !TitleSlide.IsCut(120, 0), "Cut only past a pixel's rounding");
            var slide = new TitleSlide();
            Assert(slide.At(At(1)) == 0 && !slide.Whole && !slide.Moving && slide.Wakes is null, "At rest: its start, its « … »");
            slide.Enter(At(10), 90);
            Assert(slide.At(At(10.5)) == 0 && !slide.Whole && !slide.Moving && slide.Wakes == At(10) + TitleSlide.Rest, "Still for a moment under the pointer, its « … » kept");
            slide.Leave(At(10.6));
            Assert(slide.At(At(20)) == 0 && !slide.Whole && slide.Wakes is null, "A pointer passing by moves nothing");
            slide.Enter(At(30), 90);
            var start = At(30) + TitleSlide.Rest;
            Assert(slide.At(start) == 0 && slide.Whole && slide.Moving, "Then whole, setting off");
            var length = 90 / TitleSlide.Speed;
            Assert(slide.At(start + At(length * .05)) is var early && early < 90 * .05, "Eased off at the start");
            var last = 0d; var fastest = 0d;
            for (var i = 1; i <= 100; i++)
            {
                var at = slide.At(start + At(length * i / 100));
                Assert(at >= last - 1e-9 && at <= 90 + 1e-9, $"Along, never back: {i}% = {at}");
                fastest = Math.Max(fastest, (at - last) / (length / 100));
                last = at;
            }
            Assert(Math.Abs(last - 90) < 1e-9 && !slide.Moving && slide.Whole, "At its end, and it stays there");
            Assert(fastest < TitleSlide.Speed * 1.6, $"At a reading pace: {fastest:0} px/s at its fastest");
            Assert(slide.At(At(100)) == 90 && slide.Edges(90) is (0, 1) && slide.Edges(45) is (0, 0) && slide.Edges(TitleSlide.Fade / 2) is (.5, 0), "Its edges fade where it goes on under them");
            slide.Leave(At(100));
            Assert(slide.Moving && slide.Whole && slide.At(At(100)) == 90, "Left: back from its end");
            Assert(slide.At(At(100) + TitleSlide.Back * .5) < 90 * .2, "Back quickly");
            Assert(slide.At(At(100) + TitleSlide.Back) == 0 && !slide.Whole && !slide.Moving, "Back at its start, its « … » again");
            // On its way back, the pointer coming back takes it on from where it is, without its rest.
            slide.Enter(At(200), 90); slide.At(At(200) + TitleSlide.Rest + At(5));
            slide.Leave(At(210)); var halfway = slide.At(At(210) + TitleSlide.Back * .3);
            slide.Enter(At(210) + TitleSlide.Back * .3, 90);
            Assert(slide.Moving && slide.At(At(210) + TitleSlide.Back * .3) == halfway && slide.At(At(220)) == 90, "Back onto its end from where it was");
            // Cut by a letter: never a jump; its text changed to one that fits: stopped.
            slide.Stop(); slide.Enter(At(300), 2); var off = At(300) + TitleSlide.Rest;
            Assert(slide.At(off + TitleSlide.Shortest * .5) is > 0 and < 2 && slide.At(off + TitleSlide.Shortest) == 2, "A short way, still eased");
            slide.Resize(At(301), 0);
            Assert(!slide.Whole && slide.At(At(302)) == 0, "Fits again: still");
            slide.Enter(At(400), 0);
            Assert(!slide.Whole && slide.Wakes is null, "A name that fits never slides");
            slide.Enter(At(500), 60); slide.At(At(500) + TitleSlide.Rest + At(10));
            slide.Resize(At(511), 120);
            Assert(slide.Moving && slide.At(At(511)) == 60 && slide.At(At(530)) == 120, "Longer: on to its new end from where it was");
            return Task.CompletedTask;
        });
        await Test("Ouverture : le m cligne sur place, un trait de lumière qui s'éteint, le noir levé en 0,31 s (Windows et Mac)", () =>
        {
            Assert(OpeningBlink.Word(0) == 1 && OpeningBlink.Word(.09) == 0, "« mira » gone in 90 ms");
            Assert(OpeningBlink.Shade(0) == 1 && OpeningBlink.Shade(.09) == 1 && OpeningBlink.Shade(.31) < 1e-9, "The black lifts from 90 to 310 ms");
            Assert(OpeningBlink.Scale(0) == (1, 1) && OpeningBlink.Mark(0) == 1, "Whole and still at first");
            var shut = OpeningBlink.Scale(.12);
            Assert(Math.Abs(shut.X - 1.06) < 1e-12 && Math.Abs(shut.Y - .055) < 1e-12 && OpeningBlink.Mark(.12) == 1, $"Shut in 120 ms, a line a little wider: {shut}");
            Assert(OpeningBlink.Lid(.06) is > .2 and < .3, "Slow first, then quicker: a lid falling");
            Assert(OpeningBlink.Mark(.185) is > .4 and < .6 && OpeningBlink.Mark(.25) < 1e-9, "The line goes out from 120 to 250 ms");
            double last = 1;
            for (var i = 0; i <= 80; i++)
            {
                var t = i / 240d; var (x, y) = OpeningBlink.Scale(t);
                Assert(y <= last + 1e-12 && y >= .055 && x is >= 1 and <= 1.06, $"Always shutting at {i}: {x} × {y}");
                last = y;
            }
            Assert(!OpeningBlink.Done(.3) && OpeningBlink.Done(.31), "All over at 310 ms");
            return Task.CompletedTask;
        });
        await Test("Mini-lecteur : rangé tout seul contre le bord droit, un bout de la vidéo qui dépasse, sorti au survol, rangé de nouveau après (Windows et Mac)", () =>
        {
            static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);
            var dock = new MiniDock(); dock.Arrive(At(10));
            Assert(dock.Out && !dock.Update(At(11), over: false, held: false) && dock.Out, "Just shrunk: out, long enough to see where the film went");
            Assert(dock.Update(At(10) + MiniDock.FirstRest, over: false, held: false) && !dock.Out, "Then tucked away by itself");
            // The pointer passing by on its way to the edge does not pull it; resting on the sliver does.
            var passing = MiniDock.Dwell * .75;
            Assert(!dock.Update(At(20), over: true, held: false) && !dock.Update(At(20) + passing, over: true, held: false) && !dock.Out, "A pointer passing by");
            Assert(!dock.Update(At(20.06), over: false, held: false) && !dock.Update(At(20.1), over: true, held: false) && !dock.Update(At(20.1) + passing, over: true, held: false) && !dock.Out, "Off the sliver, the wait starts again");
            Assert(dock.Update(At(20.1) + MiniDock.Dwell, over: true, held: false) && dock.Out, "Resting on it: out");
            Assert(!dock.Update(At(30), over: true, held: false) && dock.Out, "Out as long as the pointer is on it");
            Assert(!dock.Update(At(31), over: false, held: false) && !dock.Update(At(31.5), over: true, held: false) && !dock.Update(At(32.5), over: false, held: false) && dock.Out, "A pointer that slips off its edge and back");
            Assert(dock.Update(At(32.5) + MiniDock.Linger, over: false, held: false) && !dock.Out, "Back once the pointer has left");
            // Dragged, a menu or a question open: out, whatever the pointer does, then back after the pointer has gone.
            Assert(dock.Update(At(40), over: false, held: true) && dock.Out && !dock.Update(At(50), over: false, held: true), "Held out");
            Assert(!dock.Update(At(50.1), over: false, held: false) && dock.Update(At(50.1) + MiniDock.Linger, over: false, held: false) && !dock.Out, "Let go: back after the linger");
            dock.Show(At(60));
            Assert(dock.Out && !dock.Update(At(60) + MiniDock.Linger * .5, over: false, held: false) && dock.Update(At(60) + MiniDock.Linger, over: false, held: false), "Shown at once, as after a drag");
            dock.Arrive(At(70));
            Assert(!dock.Update(At(70.1), over: true, held: false) && !dock.Update(At(80), over: true, held: false) && dock.Out, "Shrunk under the pointer: out until it leaves");
            // Quick under the pointer: out within a frame or so of resting on it, and gone soon after it has left.
            Assert(MiniDock.Dwell <= TimeSpan.FromMilliseconds(50) && MiniDock.Poll <= TimeSpan.FromMilliseconds(17) && MiniDock.Linger <= TimeSpan.FromMilliseconds(400), "Reactive");
            // Places: against the right edge, a sliver tucked away; down the window in proportion.
            Assert(MiniDock.Left(true, 1600) == 1600 - 20 - 384 && MiniDock.Left(false, 1600) == 1600 - 28, "Out, 20 from the edge; tucked, 28 showing");
            Assert(MiniDock.Catches(1590, 300, tucked: true, 200, 1600) && MiniDock.Catches(1562, 300, tucked: true, 200, 1600) && MiniDock.Catches(1565, 190, tucked: true, 200, 1600)
                && MiniDock.Catches(1600, 416 + 10, tucked: true, 200, 1600), "Tucked: found on the sliver and just short of it, above and below");
            Assert(!MiniDock.Catches(1555, 300, tucked: true, 200, 1600) && !MiniDock.Catches(1590, 180, tucked: true, 200, 1600) && !MiniDock.Catches(1590, 430, tucked: true, 200, 1600),
                "Tucked: the page's edge stays the page's");
            Assert(MiniDock.Catches(1600 - 20 - 384, 300, tucked: false, 200, 1600) && MiniDock.Catches(1595, 300, tucked: false, 200, 1600) && !MiniDock.Catches(1150, 300, tucked: false, 200, 1600)
                && !MiniDock.Catches(1300, 421, tucked: false, 200, 1600) && MiniDock.Catches(1300, 419, tucked: false, 200, 1600), "Out: the picture and the gap to the edge");
            Assert(MiniDock.Top(1, 42, 900) == 900 - 20 - 216 && MiniDock.Top(0, 42, 900) == 42 && MiniDock.Top(.5, 42, 900) == 42 + (664 - 42) / 2d, "Down the window");
            Assert(MiniDock.Top(1, 42, 200) == 42 && MiniDock.Top(double.NaN, 42, 900) == 664 && MiniDock.Top(3, 42, 900) == 664, "No room, or nothing known: under the title bar or at the bottom");
            Assert(MiniDock.Share(664, 42, 900) == 1 && MiniDock.Share(42, 42, 900) == 0 && MiniDock.Share(-50, 42, 900) == 0 && MiniDock.Share(353, 42, 900) == .5, "Let go: its share of the way down");
            Assert(MiniDock.Share(100, 42, 250) == 1 && MiniDock.Top(MiniDock.Share(353, 42, 900), 42, 1200) == 42 + (964 - 42) / 2d, "Kept in proportion when the window grows");
            return Task.CompletedTask;
        });
        await Test("Mini-lecteur : il dépasse un tout petit peu sa place et revient, en sortant comme en rentrant, demi-tour sans à-coup (Windows et Mac)", () =>
        {
            const double tucked = 1572, shown = 1196, frame = 1 / 240d;
            // One slide: where it is at each frame of a 240 Hz screen, until it is still.
            static List<double> Run(MiniSlide slide, double from, double until = 1)
            {
                var places = new List<double>();
                for (var t = from; t <= from + until; t += frame) { places.Add(slide.At(t).X); if (slide.Settled(t)) break; }
                return places;
            }
            foreach (var (start, end) in new[] { (shown, tucked), (tucked, shown) })
            {
                var slide = new MiniSlide(start, 300); slide.Go(end, 300, 5); var way = Math.Sign(end - start); var places = Run(slide, 5);
                Assert(places[0] == start && places[^1] == end && slide.At(5.2).Y == 300, "From where it was to its place, at its height");
                var past = places.Max(x => (x - end) * way);
                Assert(past is > 13 and < 15, $"A little past its place: {past:0.0}");
                var peak = places.FindIndex(x => (x - end) * way == past);
                Assert(places.Take(peak + 1).Zip(places.Skip(1).Take(peak), (a, c) => (c - a) * way).All(step => step >= 0) && places.Skip(peak).All(x => (x - end) * way > -1), "There, past it, back once, and still");
                // Tucked away, some of it always shows; nothing dry: no step as long as today's 0.9.34 (28 units a frame).
                Assert(MiniDock.Peek - past > 12 && places.Zip(places.Skip(1), (a, c) => Math.Abs(c - a)).Max() < 14, "Never a jump");
                Assert(places.FindIndex(x => Math.Abs(x - start) >= 188) * frame < .1 && places.Count * frame is > .35 and < .5, $"Half way at once, still soon: {places.Count * frame:0.00} s");
            }
            // Turned round on the way: no jump, and it goes on for a moment before it comes back.
            var turned = new MiniSlide(tucked, 300); turned.Go(shown, 300, 0); var before = Run(turned, 0, .1); turned.Go(tucked, 300, .1); var after = Run(turned, .1);
            Assert(Math.Abs(after[0] - turned.At(.1).X) < 1e-9 && Math.Abs(after[1] - after[0] - (before[^1] - before[^2])) < 1.5 && after[3] < after[0] && after[^1] == tucked, "As fast as it moved, then round");
            // Let go across the window after a drag: no further past its place, still by the time given.
            foreach (var from in new[] { 88d, 700, 1190, 1196, -4000 })
            {
                var dropped = new MiniSlide(from, 40); dropped.Go(shown, 60, 0); var most = Run(dropped, 0).Max();
                Assert(most < shown + MiniSlide.Past + .5 && dropped.Settled(MiniSlide.LongestMs / 1000d) && dropped.At(MiniSlide.LongestMs / 1000d) == (shown, 60), $"From {from}: {most - shown:0.0} past");
            }
            return Task.CompletedTask;
        });
        await Test("Mini-lecteur : l’interface retenue pendant qu’il glisse, il repart d’où il était, sans sauter (Windows et Mac)", () =>
        {
            const double tucked = 1572, shown = 1196;
            // Frames of so many ms, one after the other: where it is at each, until it is still, and how long that took.
            static (List<double> Places, double Seconds) Run(Func<int, double> ms)
            {
                var slide = new MiniSlide(tucked, 300); slide.Go(shown, 300, 2); var places = new List<double> { slide.At(2).X }; var now = 2d;
                for (var i = 0; i < 400 && !slide.Settled(now); i++) { now += ms(i) / 1000; places.Add(slide.At(now).X); }
                return (places, now - 2);
            }
            static double Longest(List<double> places) => places.Zip(places.Skip(1), (a, b) => Math.Abs(b - a)).Max();
            var smooth = Run(_ => 1000 / 60d);
            foreach (var at in new[] { 0, 1, 3, 6 })
            {
                var held = Run(i => i == at ? 100 : 1000 / 60d);
                Assert(Longest(held.Places) <= Longest(smooth.Places) + 1e-6 && held.Places[^1] == shown && held.Seconds < smooth.Seconds + .1, $"Held up 0.1 s at frame {at}: {Longest(held.Places):0} units at most in a step, {held.Seconds:0.00} s");
            }
            // A frame or two missed is made up for, and a slow screen has the same slide in the same time.
            Assert(Math.Abs(Run(i => i == 4 ? 2000 / 60d : 1000 / 60d).Seconds - smooth.Seconds) < .02 && Run(_ => 1000 / 24d).Seconds < .55 && Run(_ => 100).Seconds < .9, "By the clock otherwise");
            return Task.CompletedTask;
        });
        await Test("Lecture et pause au milieu de l’image : l’icône seule, là tout de suite, nette, puis partie vite en s’ouvrant, sans voile qui traîne (Windows et Mac)", () =>
        {
            Assert(PlayStateBadge.At(0) == (0, PlayStateBadge.FromScale), $"At the press: {PlayStateBadge.At(0)}");
            Assert(PlayStateBadge.At(PlayStateBadge.In).Opacity == 1 && PlayStateBadge.At(PlayStateBadge.Settle) == (1, 1) && PlayStateBadge.At(PlayStateBadge.Hold) == (1, 1), "Opaque from 70 ms, at its size from 160 ms, held until 360 ms");
            Assert(PlayStateBadge.At(PlayStateBadge.End) == (0, PlayStateBadge.ToScale) && PlayStateBadge.At(10_000) == (0, PlayStateBadge.ToScale) && PlayStateBadge.At(double.NaN).Opacity == 0, "Gone at 620 ms and after");
            // Leaving, it goes while it can still be seen: barely 50 ms faint (5 to 40 %), where the old badge left a
            // grey veil over the film for 150 ms.
            var faint = Enumerable.Range((int)PlayStateBadge.Hold, 400).Count(ms => PlayStateBadge.At(ms).Opacity is > .05 and < .4);
            Assert(faint <= 60, $"{faint} ms faint");
            // Smooth at 240 Hz: no jump from one frame to the next, and once it leaves it only fades and opens up.
            const double frame = 1000 / 240d;
            for (var ms = 0d; ms < PlayStateBadge.End; ms += frame)
            {
                var (a, s) = PlayStateBadge.At(ms); var (b, t) = PlayStateBadge.At(ms + frame);
                Assert(Math.Abs(a - b) < .15 && Math.Abs(s - t) < .01, $"{ms:0} ms: {a:0.00} then {b:0.00}, {s:0.000} then {t:0.000}");
                if (ms >= PlayStateBadge.Hold) Assert(b <= a && t >= s, $"{ms:0} ms: leaving, it never comes back");
            }
            // Pressed again while it shows: from the opacity it has, never off for a frame.
            Assert(PlayStateBadge.At(0, .6).Opacity == .6 && PlayStateBadge.At(35, .6).Opacity > .85 && PlayStateBadge.At(0, 2).Opacity == 1 && PlayStateBadge.At(0, double.NaN).Opacity == 0, "From the opacity it had");
            // At its largest, it and its wide shadow (three standard deviations around it) fit the room kept for them.
            Assert(PlayStateBadge.Glyph * PlayStateBadge.ToScale + 2 * (PlayStateBadge.Glow.Down + 3 * PlayStateBadge.Glow.Sigma) <= PlayStateBadge.Room, "Room for the shadow");
            return Task.CompletedTask;
        });
        await Test("Sous-titres gardés sur Jellyfin : langues, résultats, messages et nouvelle piste, comme Mira web (tests/fixtures/subtitles.json)", () =>
        {
            var repository = TestSupport.Repository() ?? throw new Exception("Repository not found");
            var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "subtitles.json")))!.AsObject();
            foreach (var x in fixture["searchLanguages"]!.AsArray())
                Assert(JellyfinSubtitles.SearchLanguages((string)x!["preferences"]!).SequenceEqual(x["languages"]!.AsArray().Select(l => (string)l!)), "Languages of " + x["preferences"]);
            Assert(JellyfinSubtitles.SearchCode("fr-FR") == "fre" && JellyfinSubtitles.SearchCode("deu") == "ger" && JellyfinSubtitles.SearchCode("und") is null, "Search codes");
            foreach (var x in fixture["remote"]!.AsArray())
            {
                var found = JellyfinSubtitles.FromJellyfin(x!["found"]!.AsObject(), "fre")!;
                Assert(JellyfinSubtitles.Describe(found) == ((string)x["label"]!, (string)x["details"]!), "Row: " + JellyfinSubtitles.Describe(found));
            }
            var sorted = JellyfinSubtitles.Sort(fixture["sort"]!["found"]!.AsArray().Select(x => JellyfinSubtitles.FromJellyfin(x!.AsObject(), "fre")).OfType<RemoteSubtitle>());
            Assert(sorted.Select(x => x.Id).SequenceEqual(fixture["sort"]!["order"]!.AsArray().Select(x => (string)x!)), "Order: " + string.Join(", ", sorted.Select(x => x.Id)));
            foreach (var x in fixture["privacy"]!.AsArray())
                Assert(JellyfinSubtitles.Privacy([.. x!["providers"]!.AsArray().Select(p => (string)p!)]) == (string)x["text"]!, "Privacy");
            foreach (var x in fixture["kept"]!.AsArray())
                Assert(JellyfinSubtitles.KeptText(Enum.Parse<SubtitleKept>((string)x!["kept"]!), (string)x["language"]!) == (string)x["text"]!, "Kept: " + x["kept"]);
            // A file's format from what it holds, not from what the search said (an ASS labelled « SRT » became an unreadable .srt).
            Assert(JellyfinSubtitles.FormatOf(Encoding.UTF8.GetBytes("[Script Info]\nScriptType: v4.00+\n\n[Events]\nDialogue: 0,0:02:16.00,0:02:18.00,Default,,0,0,0,,Bonjour"), "SRT", "fre") == "ass", "ASS labelled SRT");
            Assert(JellyfinSubtitles.FormatOf(Encoding.UTF8.GetBytes("1\n00:00:01,000 --> 00:00:02,000\nBonjour\n"), "ass", "fre") == "srt", "SRT labelled ASS");
            Assert(JellyfinSubtitles.FormatOf(Encoding.UTF8.GetBytes("WEBVTT\n\n00:01.000 --> 00:02.000\nHi\n"), null, "eng") == "vtt" && JellyfinSubtitles.FormatOf([1, 2, 3], "SRT", "fre") == "srt", "VTT; unknown content = what was said");
            Assert(JellyfinSubtitles.KeptText(SubtitleKept.Unavailable, "fre").Length > 0, "Unavailable said");
            List<MediaStream> Streams(string key) => [.. fixture["arrived"]![key]!.AsArray().Select(s => new MediaStream { Type = (string)s!["Type"]!, Index = (int)s["Index"]!, IsExternal = s["IsExternal"] is { } e && (bool)e!, Path = (string?)s["Path"] })];
            Assert(JellyfinSubtitles.Arrived(Streams("before"), Streams("now"))?.Index == (int)fixture["arrived"]!["index"]! && JellyfinSubtitles.Arrived(Streams("now"), Streams("now")) is null, "New track");
            foreach (var x in fixture["guess"]!.AsArray())
            {
                var guess = JellyfinSubtitles.Guess((string)x!["file"]!, (string)x["preferences"]!);
                var expected = x["format"] is null ? null : ((string)x["format"]!, (string)x["language"]!, (bool)x["forced"]!, (bool)x["hearingImpaired"]!) as (string, string, bool, bool)?;
                Assert(guess == expected, $"Guess of {x["file"]}: {guess}");
            }
            return Task.CompletedTask;
        });
        await Test("Sous-titres d’une saison : numéro lu dans le nom, épisode trouvé, .zip lu", async () =>
        {
            (int?, int)? N(string name) => SeasonSubtitles.Number(name);
            Assert(N("Monogatari.S10E03.Tsubasa.Tiger.fr.srt") == (10, 3) && N("Show 10x04.srt") == (10, 4) && N("Show.2013.E07.1080p.x264.fr.srt") == (null, 7), "S10E03, 10x04, E07 past a year");
            Assert(N("[Subs] Monogatari - 06 [FR].ass") == (null, 6) && N("86 Eighty Six - 03 [1080p].srt") == (null, 3) && N("Show - 03v2 [720p].srt") == (null, 3), "« - 06 », before the title's own number");
            Assert(N("Monogatari.06.srt") == (null, 6) && N("Shingeki no Kyojin - 27 (1080p) [ABCD1234].fr.ass") == (null, 27) && N("Ep 12 - Title.vtt") == (null, 12), "Bare, absolute, Ep");
            Assert(N("Show.S10.NCOP.fr.srt") is null && N("Show.H.264.AAC.5.1.srt") is null, "No episode: an opening, codecs and channels");
            List<MediaItem> season = [.. Enumerable.Range(1, 12).Select(i => new MediaItem { Id = "s2e" + i, Type = "Episode", ParentIndexNumber = 2, IndexNumber = i })];
            var matches = SeasonSubtitles.Match([new("Show.S02E03.fr.srt", [1]), new("Show - 27.en.ass", [1]), new("Show.S03E01.srt", [1]), new("Show.NCOP.srt", [1])], season, 2, 25, "fr");
            Assert(matches[0].Episode?.Id == "s2e2" && matches[0].Guess.Language == "eng" && matches[1].Episode?.Id == "s2e3" && matches[1].Guess.Language == "fre",
                "Absolute 27 (25 before) = E02, S02E03 = E03: " + string.Join(", ", matches.Select(x => x.File.Name + "→" + x.Episode?.Id)));
            Assert(matches.Skip(2).All(x => x.Episode is null), "Another season's, and an opening: left for a choice by hand");
            List<MediaItem> series = [.. Enumerable.Range(1, 25).Select(i => new MediaItem { Id = "s1e" + i, ParentIndexNumber = 1, IndexNumber = i }), new MediaItem { Id = "sp", ParentIndexNumber = 0, IndexNumber = 4 }, .. season];
            Assert(SeasonSubtitles.Before(series, 2) == 25 && SeasonSubtitles.Before(series, 1) == 0, "Before season 2: 25, specials left out");
            Assert(SeasonSubtitles.Pill("fre") == "FR" && SeasonSubtitles.Pill("jpn") == "JA", "Pills: " + SeasonSubtitles.Pill("jpn"));
            Assert(SeasonSubtitles.Lead(matches) == "2 fichiers sur 4 correspondent à un épisode · Anglais, Français" && SeasonSubtitles.Go(2) == "En garder 2 sur Jellyfin", "Lead: " + SeasonSubtitles.Lead(matches));
            var result = SeasonSubtitles.Result([(matches[0], SubtitleKept.Kept, true), (matches[1], SubtitleKept.NotWritten, false)]);
            Assert(result.StartsWith("1 sous-titre gardé sur Jellyfin, en anglais", StringComparison.Ordinal) && result.Contains("\nE03\u00A0: Jellyfin n’a pas pu enregistrer", StringComparison.Ordinal), "Result: " + result);
            // A number in the title: the episode is the one that changes from a file to the next (C6-4: twelve files all on episode 2).
            foreach (var name in new[] { "Haikyuu!! 2nd Season {0:00}.srt", "Show Season 2 {0:00}.srt", "Show Part 2 {0:00}.srt", "Show 2 {0:00}.srt", "2-{0:00}.srt", "7 Seeds {0:00}.srt", "Mob Psycho 100 {0:00}.ass", "Show 2 - {0:00}.srt", "{0:00} Part {0}.srt", "{0:00}.srt", "Show.S02E{0:00}.srt" })
            {
                var lot = SeasonSubtitles.Match(Enumerable.Range(1, 12).Select(i => new PackFile(string.Format(System.Globalization.CultureInfo.InvariantCulture, name, i), [1])), season, 2, 25, "fr");
                Assert(lot.Select(x => x.Episode?.IndexNumber).SequenceEqual(Enumerable.Range(1, 12).Select(i => (int?)i)) && SeasonSubtitles.Lead(lot).StartsWith("12 fichiers, chacun sur son épisode", StringComparison.Ordinal), $"« {name} » : " + string.Join(",", lot.Select(x => x.Episode?.IndexNumber)) + " · " + SeasonSubtitles.Lead(lot));
            }
            Assert(N("03 Part 2.srt") == (null, 3) && N("03 The 100 Days.srt") == (null, 3) && N("Haikyuu!! 2nd Season 03.srt") == (null, 3) && N("Saison 2 03.srt") == (null, 3) && N("Show Season 2.srt") is null, "One file alone: the first number, the season's aside");
            Assert(N("第０３話.srt") == (null, 3) && N("第03話.srt") == (null, 3) && N("٠٣.srt") is null, "Full-width digits read, others left out without an error");
            var both = SeasonSubtitles.Numbers([.. Enumerable.Range(1, 2).SelectMany(s => Enumerable.Range(1, 12).Select(i => $"Show {s} {i:00}.srt"))]);
            Assert(both.Select(x => x?.Episode).SequenceEqual(Enumerable.Range(1, 2).SelectMany(_ => Enumerable.Range(1, 12)).Select(i => (int?)i)), "Two seasons together: the number that changes the most");
            var languages = SeasonSubtitles.Match([.. Enumerable.Range(1, 3).SelectMany(i => new[] { "en", "fr", "en.forced" }.Select(l => new PackFile($"Show 2 {i:00}.{l}.srt", [1])))], season, 2, 25, "fr");
            Assert(!SeasonSubtitles.Doubled(languages) && languages.Select(x => x.Episode?.IndexNumber).SequenceEqual([1, 1, 1, 2, 2, 2, 3, 3, 3]), "Three files an episode, each its own: " + SeasonSubtitles.Lead(languages));
            var doubled = SeasonSubtitles.Match([new("Show S02E03.fr.srt", [1]), new("Show S02E03 v2.fr.srt", [1])], season, 2, 25, "fr");
            Assert(SeasonSubtitles.Lead(doubled) == "2 fichiers, dont plusieurs pour le même épisode : vérifie la liste · Français", "Two of a language on one episode: " + SeasonSubtitles.Lead(doubled));
            var folder = Path.Combine(Path.GetTempPath(), $"mira-pack-{Guid.NewGuid():N}"); Directory.CreateDirectory(folder);
            try
            {
                var zip = Path.Combine(folder, "pack.zip");
                using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                {
                    foreach (var name in new[] { "Season 2/Show.S02E01.fr.srt", "__MACOSX/Season 2/._Show.S02E01.fr.srt", "readme.txt", "Show.S02E02.fr.ass" })
                    {
                        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                        writer.Write("1\n00:00:01,000 --> 00:00:02,000\nSalut\n");
                    }
                }
                var loose = Path.Combine(folder, "Show.S02E03.fr.srt"); await File.WriteAllTextAsync(loose, "1\n00:00:01,000 --> 00:00:02,000\nSalut\n");
                var read = await SeasonSubtitles.ReadAsync([zip, loose, Path.Combine(folder, "missing.nfo")]);
                Assert(read.Select(x => x.Name).SequenceEqual(["Show.S02E01.fr.srt", "Show.S02E02.fr.ass", "Show.S02E03.fr.srt"]) && read.All(x => x.Data.Length > 0), "Read: " + string.Join(", ", read.Select(x => x.Name)));
            }
            finally { Directory.Delete(folder, true); }
        });
        await Test("Sous-titres automatiques : lignes du journal et attente, comme Mira web (tests/fixtures/subtitles-auto.json)", () =>
        {
            var repository = TestSupport.Repository() ?? throw new Exception("Repository not found");
            var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "subtitles-auto.json")))!.AsObject();
            foreach (var x in fixture["journal"]!.AsArray())
            {
                var entry = System.Text.Json.JsonSerializer.Deserialize<AutoSubtitleEntry>(x!["entry"]!.ToJsonString())!;
                Assert(AutoSubtitles.Line(entry) == (string)x["line"]!, "Line: " + AutoSubtitles.Line(entry));
            }
            foreach (var x in fixture["waiting"]!.AsArray())
            {
                var state = System.Text.Json.JsonSerializer.Deserialize<AutoSubtitleState>(x!["state"]!.ToJsonString())!;
                Assert(AutoSubtitles.Waiting(state) == (string)x["line"]!, "Waiting: " + AutoSubtitles.Waiting(state));
            }
            Assert(AutoSubtitles.Tried([new("OpenSubtitles", true, 1240), new("SubDL", false, Refused: true)]) == "OpenSubtitles répond (1\u00A0240 téléchargements restants) · SubDL : identifiants ou clé refusés", "Tried: " + AutoSubtitles.Tried([new("OpenSubtitles", true, 1240)]));
            Assert(AutoSubtitles.Tried([]) == "Aucune source allumée." && AutoSubtitles.LanguageName("spa") == "Espagnol" && AutoSubtitles.LanguageName("xyz") == "xyz", "Tried, names");
            Assert(AutoSubtitles.Languages.Distinct().Count() == AutoSubtitles.Languages.Count && AutoSubtitles.Languages.All(c => PlayerText.Language(c) is not null), "Languages offered");
            return Task.CompletedTask;
        });
        await Test("Sous-titres gardés sur Jellyfin : envoi, dossier du film en lecture seule, droit refusé et recherche", async () =>
        {
            // Jellyfin 12.1 with a media folder it only reads: 500, then the film library keeps them in its own data.
            var calls = new List<string>(); JsonObject? options = null; var sent = new List<JsonObject>(); var uploads = 0; var policy = "IsAdministrator"; var relayGives = false;
            HttpResponseMessage Answer(HttpRequestMessage request)
            {
                var path = request.RequestUri!.PathAndQuery; calls.Add(request.Method + " " + path);
                var body = request.Content?.ReadAsStringAsync().Result;
                if (path == "/Videos/film/Subtitles") { sent.Add(JsonNode.Parse(body!)!.AsObject()); return new(++uploads == 1 ? HttpStatusCode.InternalServerError : HttpStatusCode.NoContent); }
                if (path.StartsWith("/Items/film/Ancestors", StringComparison.Ordinal)) return JsonResponse(new object[] { new { Id = "lib-films", Type = "CollectionFolder" }, new { Id = "root", Type = "UserRootFolder" } });
                if (path == "/Library/VirtualFolders") return JsonResponse(new object[] { new { Name = "Séries", ItemId = "lib-series", LibraryOptions = new { SaveSubtitlesWithMedia = true } }, new { Name = "Films", ItemId = "lib-films", LibraryOptions = new { SaveSubtitlesWithMedia = true, EnableRealtimeMonitor = true } } });
                if (path == "/Library/VirtualFolders/LibraryOptions") { options = JsonNode.Parse(body!)!.AsObject(); return new(HttpStatusCode.NoContent); }
                if (path == "/Providers/Subtitles/Subtitles/os%2F1") return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("1\n00:00:01,000 --> 00:00:02,000\nÇa va ?\n")) };
                // « Can download »: the extension gives « Manage subtitles » before its relay answers.
                if (path == "/Mira/torlink") { if (relayGives) policy = "EnableSubtitleManagement"; return new(relayGives ? HttpStatusCode.OK : HttpStatusCode.Forbidden); }
                if (path == "/Users/Me") return JsonResponse(new { Policy = new Dictionary<string, bool> { [policy] = true } });
                if (path == "/Libraries/AvailableOptions?libraryContentType=movies") return JsonResponse(new { SubtitleFetchers = new[] { new { Name = "Open Subtitles", DefaultEnabled = true } } });
                if (path == "/Items/film/RemoteSearch/Subtitles/fre") return JsonResponse(new object[] { new { Id = "os/2", Name = "Vieux", ProviderName = "Open Subtitles", Format = "srt", DownloadCount = 900 }, new { Id = "os/1", Name = "Exact", ProviderName = "Open Subtitles", Format = "SRT", ThreeLetterISOLanguageName = "fre", IsHashMatch = true, DownloadCount = 3 } });
                return new(HttpStatusCode.NotFound);
            }
            // Its rights change from one read to the next here: nothing kept of Users/Me, as once MeKept has passed.
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request => Task.FromResult(Answer(request)))) { MeKept = TimeSpan.Zero };
            Assert((await client.SubtitleProvidersAsync()).SequenceEqual(["Open Subtitles"]), "Providers for an administrator");
            var found = await client.SearchSubtitlesAsync("film", "fre");
            Assert(found.Select(x => x.Id).SequenceEqual(["os/1", "os/2"]), "Found: " + string.Join(", ", found.Select(x => x.Id)));
            Assert(await client.KeepRemoteSubtitleAsync("film", found[0]) == SubtitleKept.KeptInJellyfinData, "Kept in Jellyfin's data");
            Assert(options?["Id"]?.GetValue<string>() == "lib-films" && options["LibraryOptions"]?["SaveSubtitlesWithMedia"]?.GetValue<bool>() == false
                && options["LibraryOptions"]?["EnableRealtimeMonitor"]?.GetValue<bool>() == true, "Library options: " + options?.ToJsonString());
            Assert(sent.Count == 2 && sent[1]["Language"]!.GetValue<string>() == "fre" && sent[1]["Format"]!.GetValue<string>() == "srt" && !sent[1]["IsForced"]!.GetValue<bool>()
                && Encoding.UTF8.GetString(Convert.FromBase64String(sent[1]["Data"]!.GetValue<string>())).Contains("Ça va ?"), "Sent: " + sent.LastOrDefault()?.ToJsonString());
            // Already in Jellyfin's data, and still refused to write: nothing more to change.
            uploads = 0; options = null;
            var upload = new SubtitleUpload("srt", "eng", true, false, [1, 2, 3]);
            using var data = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath switch
            {
                "/Videos/film/Subtitles" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
                "/Library/VirtualFolders" => JsonResponse(new object[] { new { ItemId = "lib-films", LibraryOptions = new { SaveSubtitlesWithMedia = false } } }),
                _ => request.RequestUri.AbsolutePath.StartsWith("/Items/film/Ancestors", StringComparison.Ordinal) ? JsonResponse(new object[] { new { Id = "lib-films" } }) : new HttpResponseMessage(HttpStatusCode.NotFound),
            })));
            Assert(await data.KeepSubtitleAsync("film", upload) == SubtitleKept.NotWritten && options is null, "Not written");
            using var refused = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))));
            Assert(await refused.KeepSubtitleAsync("film", upload) == SubtitleKept.Refused, "Refused");
            policy = "EnableSubtitleManagement"; Assert(await client.CanManageSubtitlesAsync() == true, "Allowed to manage subtitles");
            policy = "EnableMediaPlayback"; Assert(await client.CanManageSubtitlesAsync() == false && (await client.SubtitleProvidersAsync()).Count == 0, "No search without the right");
            relayGives = true; Assert(await client.CanManageSubtitlesAsync() == true && calls[^2] == "GET /Mira/torlink", "Given by the relay before it answers");
            // The file just kept, once Jellyfin lists it (by its path: it moved the index of the other one), and the
            // address mpv reads it from; nothing when Jellyfin never lists it.
            var looks = 0;
            using var listing = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(_ => Task.FromResult(JsonResponse(new
            {
                Id = "film", MediaSources = new[] { new { Id = "src", MediaStreams = ++looks < 2
                    ? new object[] { new { Index = 2, Type = "Subtitle", Codec = "subrip", IsExternal = true, Path = "/media/Film.en.srt" } }
                    : [new { Index = 2, Type = "Subtitle", Codec = "subrip", IsExternal = true, Path = "/config/metadata/Film.fre.srt" }, new { Index = 3, Type = "Subtitle", Codec = "subrip", IsExternal = true, Path = "/media/Film.en.srt" }] } },
            }))));
            var known = await listing.StreamsAsync("film", "src");
            var arrived = await listing.KeptSubtitleAsync("film", "src", known, TimeSpan.FromSeconds(5));
            Assert(arrived?.Path == "/config/metadata/Film.fre.srt" && listing.SubtitleUri("film", "src", arrived).AbsoluteUri == "http://localhost/Videos/film/src/Subtitles/2/0/Stream.srt",
                "Arrived: " + arrived?.Path);
            Assert(await listing.KeptSubtitleAsync("film", "src", await listing.StreamsAsync("film", "src"), TimeSpan.Zero) is null, "Never listed");
            // A file loaded during playback: read to be sent, unless it is too big to be subtitles.
            var file = Path.Combine(Path.GetTempPath(), $"mira-{Guid.NewGuid():N}.fr.srt");
            try
            {
                await File.WriteAllTextAsync(file, "1\n00:00:01,000 --> 00:00:02,000\nSalut\n");
                var guess = JellyfinSubtitles.Guess(Path.GetFileName(file), null)!.Value;
                Assert((await JellyfinSubtitles.ReadAsync(file, guess)) is { Language: "fre", Format: "srt", Data.Length: > 0 }, "Read");
                // « Garder sur Jellyfin » on (by default): sent at once, and « gardés » said only once Jellyfin lists the file.
                Assert(new PlayerSettings().KeepLoadedSubtitles, "Keep on Jellyfin: on by default");
                var steps = new List<string>(); var posted = 0; var listed = 0;
                using var keeper = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath switch
                {
                    "/Videos/ep/Subtitles" => new HttpResponseMessage(++posted > 0 ? HttpStatusCode.NoContent : HttpStatusCode.InternalServerError),
                    "/Users/user-1/Items/ep" or "/Items/ep" => JsonResponse(new
                    {
                        Id = "ep", MediaSources = new[] { new { Id = "src", MediaStreams = ++listed > 2 && posted > 0
                        ? new object[] { new { Index = 3, Type = "Subtitle", Codec = "subrip", IsExternal = true, Path = "/media/Ep.fr.srt" } } : [] } }
                    }),
                    _ => new HttpResponseMessage(HttpStatusCode.NotFound),
                })));
                var (said, failed, kept) = await JellyfinSubtitles.KeepLoadedAsync(keeper, "ep", "src", file, guess, steps.Add, TimeSpan.FromSeconds(10));
                Assert(!failed && posted == 1 && kept == "/media/Ep.fr.srt" && said == JellyfinSubtitles.KeptText(SubtitleKept.Kept, "fre") && steps.SequenceEqual([JellyfinSubtitles.SendingText, JellyfinSubtitles.ReadingText]), $"Kept and listed: {said} · {string.Join(" / ", steps)} · {posted}");
                // Sent, but never listed in the time given: said, not as a failure.
                listed = -100;
                (said, failed, kept) = await JellyfinSubtitles.KeepLoadedAsync(keeper, "ep", "src", file, guess, _ => { }, TimeSpan.Zero);
                Assert(!failed && kept is null && said.EndsWith(JellyfinSubtitles.NotListedText, StringComparison.Ordinal), "Not listed yet: " + said);
                using var refusing = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/Videos/ep/Subtitles"
                    ? new HttpResponseMessage(HttpStatusCode.Forbidden) : JsonResponse(new { Id = "ep", MediaSources = Array.Empty<object>() }))));
                Assert(await JellyfinSubtitles.KeepLoadedAsync(refusing, "ep", "src", file, guess, _ => { }, TimeSpan.Zero) is { Failed: true } refusal && refusal.Text == JellyfinSubtitles.KeptText(SubtitleKept.Refused, "fre"), "Refused: a failure");
                Assert(JellyfinSubtitles.KeepDetails.Length > 0 && JellyfinSubtitles.KeepName.Length > 0, "The setting says what it does");
                using (var stream = File.OpenWrite(file)) stream.SetLength(JellyfinSubtitles.MaxSize + 1);
                Assert(await JellyfinSubtitles.ReadAsync(file, guess) is null, "Too big");
                Assert(await JellyfinSubtitles.KeepLoadedAsync(keeper, "ep", "src", file, guess, _ => throw new Exception("No step for a file too big"), TimeSpan.Zero) == (JellyfinSubtitles.TooBigText, true, null), "Too big: nothing sent");
            }
            finally { File.Delete(file); }
        });
        await Test("Sous-titres ajoutés, supprimés de Jellyfin : le bon fichier même si sa piste a changé de numéro", async () =>
        {
            static object Beside(int index, string path) => new { Index = index, Type = "Subtitle", Codec = "subrip", IsExternal = true, Path = path };
            static object Inside(int index, string type) => new { Index = index, Type = type, Codec = "ass", IsExternal = false };
            // A file came since the playback started: the one to delete is not at the index the player knows any more. The
            // version playing (« src ») is a Jellyfin item of its own, and the file is one of its.
            var answer = HttpStatusCode.NoContent; var deleted = new List<string>(); var admin = true;
            // What Jellyfin lists once a file is deleted (null: the same as before, not read again yet).
            object[]? after = null; var gone = false; var unread = false;
            object[] streams = [Beside(0, "/media/Film.en.srt"), Beside(1, "/media/Film.fr.0.srt"), Beside(2, "/media/Film.fr.srt"), Inside(3, "Video"), Inside(4, "Audio"), Inside(5, "Subtitle")];
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                if (request.Method == HttpMethod.Delete) { gone = true; deleted.Add(request.RequestUri!.AbsolutePath); return Task.FromResult(new HttpResponseMessage(answer)); }
                var since = gone && after is not null ? after : streams;
                if (gone) { gone = false; if (unread) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)); }
                return Task.FromResult(request.RequestUri!.AbsolutePath == "/Users/Me" ? JsonResponse(new { Policy = new { IsAdministrator = admin, EnableSubtitleManagement = true } })
                    : JsonResponse(new { Id = "film", MediaSources = new[] { new { Id = "film", MediaStreams = Array.Empty<object>() }, new { Id = "src", MediaStreams = since } } }));
            }))
            { MeKept = TimeSpan.Zero };
            Assert(await client.CanDeleteSubtitlesAsync(), "An administrator deletes");
            admin = false; Assert(!await client.CanDeleteSubtitlesAsync(), "« Manage subtitles » is not enough for Jellyfin");
            var before = await client.StreamsAsync("film", "src");
            var (result, now) = await client.DeleteSubtitleAsync("film", "src", "/media/Film.fr.srt");
            Assert(result == SubtitleDeleted.Deleted && deleted.SequenceEqual(["/Videos/src/Subtitles/2"]), "Deleted: " + string.Join(", ", deleted));
            Assert(now.Select(s => (s.Index, s.Path)).SequenceEqual([(0, "/media/Film.en.srt"), (1, "/media/Film.fr.0.srt"), (2, null), (3, null), (4, null)]), "Renumbered as Jellyfin does");
            // The tracks known before, found again: a file by its path, a track of the video by its place.
            Assert(BesideSubtitles.IndexNow(before, now, 1) == 1 && BesideSubtitles.IndexNow(before, now, 2) is null && BesideSubtitles.IndexNow(before, now, 4) == 3 && BesideSubtitles.IndexNow(before, now, 5) == 4
                && BesideSubtitles.IndexNow(before, now, 9) is null, "Indexes now");
            // Jellyfin's own list is the one that counts, once it no longer has the file: pictures in two files (.idx, .sub),
            // one deleted, the other listed in its place, and no number moves.
            streams = [Beside(0, "/media/Film.idx"), Inside(1, "Video"), Inside(2, "Audio"), Inside(3, "Subtitle")];
            after = [Beside(0, "/media/Film.sub"), Inside(1, "Video"), Inside(2, "Audio"), Inside(3, "Subtitle")]; gone = false;
            (result, now) = await client.DeleteSubtitleAsync("film", "src", "/media/Film.idx");
            Assert(result == SubtitleDeleted.Deleted && now.Select(s => (s.Index, s.Path)).SequenceEqual([(0, "/media/Film.sub"), (1, null), (2, null), (3, null)]), "Read again: " + string.Join(", ", now.Select(s => $"{s.Index} {s.Path}")));
            // That reading failed: worked out from the list before.
            unread = true; (result, now) = await client.DeleteSubtitleAsync("film", "src", "/media/Film.idx"); unread = false; after = null;
            Assert(result == SubtitleDeleted.Deleted && now.Select(s => (s.Index, s.Path)).SequenceEqual([(0, null), (1, null), (2, null)]), "Not read again: worked out");
            streams = [Beside(0, "/media/Film.en.srt"), Beside(1, "/media/Film.fr.0.srt"), Beside(2, "/media/Film.fr.srt"), Inside(3, "Video"), Inside(4, "Audio"), Inside(5, "Subtitle")];
            // Gone already (another device): nothing to delete, and never the track that took its number.
            deleted.Clear();
            Assert((await client.DeleteSubtitleAsync("film", "src", "/media/Film.de.srt")).Result == SubtitleDeleted.Gone && deleted.Count == 0, "Gone");
            answer = HttpStatusCode.Forbidden; Assert((await client.DeleteSubtitleAsync("film", "src", "/media/Film.fr.srt")).Result == SubtitleDeleted.Refused, "Refused");
            answer = HttpStatusCode.InternalServerError; Assert((await client.DeleteSubtitleAsync("film", "src", "/media/Film.fr.srt")).Result == SubtitleDeleted.NotDeleted, "A folder Jellyfin only reads");
            Assert(JellyfinSubtitles.DeletedText(SubtitleDeleted.Deleted) is null && JellyfinSubtitles.DeletedText(SubtitleDeleted.Gone) is null
                && JellyfinSubtitles.DeletedText(SubtitleDeleted.Refused)!.Contains("administrateur") && JellyfinSubtitles.DeletedText(SubtitleDeleted.NotDeleted)!.Contains("dossier"), "Said only when it failed");
            // Several tracks in one file (.mks): deleting one would take the others.
            streams = [Beside(0, "/media/Film.mks"), Beside(1, "/media/Film.mks")];
            deleted.Clear();
            Assert((await client.DeleteSubtitleAsync("film", "src", "/media/Film.mks")).Result == SubtitleDeleted.NotDeleted && deleted.Count == 0, "A file of several tracks");
        });
        await Test("Sous-titres ajoutés dans le lecteur : la corbeille sur les fichiers de Jellyfin seulement", () =>
        {
            const string first = "http://jf/Videos/a/a/Subtitles/0/0/Stream.srt", second = "http://jf/Videos/a/a/Subtitles/1/0/Stream.srt";
            MediaStream Beside(int index, string path) => new() { Index = index, Type = "Subtitle", IsExternal = true, Path = path };
            List<MediaStream> streams = [Beside(0, "/media/a.srt"), Beside(1, "/media/b.srt"), Beside(2, "/media/c.mks"), Beside(3, "/media/c.mks"), new() { Index = 4, Type = "Subtitle" }];
            var files = new BesideSubtitles();
            files.Opened($$"""[{"id":1,"type":"audio"},{"id":1,"type":"sub"},{"id":2,"type":"sub","external":true,"external-filename":"{{second}}"},{"id":3,"type":"sub","external":true,"external-filename":"{{first}}"},{"id":4,"type":"sub","external":true,"external-filename":"C:\\Temp\\d.srt"}]""",
                [(first, streams[0]), (second, streams[1])]);
            Assert(files.Of("1") is null && files.Of("2") == "/media/b.srt" && files.Of("3") == "/media/a.srt" && files.Of("4") is null, "Each track's file");
            Assert(BesideSubtitles.Deletable(streams, files.Of("2")) && !BesideSubtitles.Deletable(streams, files.Of("1")) && !BesideSubtitles.Deletable(streams, "/media/c.mks"), "Which ones get a bin");
            // A file loaded here, once kept on Jellyfin; Jellyfin's list as the player knows it has it not yet.
            files.Added("4", "/config/d.srt");
            Assert(files.Of("4") == "/config/d.srt" && BesideSubtitles.Deletable(streams, files.Of("4")), "Loaded, then kept");
            files.Added("5", "/media/b.srt"); files.Added(null, "/media/x.srt"); files.Added("6", null);
            Assert(files.Forget("/media/b.srt").Order().SequenceEqual(["2", "5"]) && files.Of("2") is null && files.Of("3") == "/media/a.srt" && files.Of("6") is null, "Every track of the file deleted");
            files.Opened("[]", []); Assert(files.Of("3") is null, "Another stream starts afresh");
            files.Opened("not json", [(first, streams[0])]); Assert(files.Of("3") is null, "A list mpv did not give");
            return Task.CompletedTask;
        });
        await Test("Flux rouvert (veille, connexion revenue) : les mêmes sous-titres, que mpv numérote dans l’ordre où Jellyfin les livre", () =>
        {
            const string en = "http://jf/Videos/a/a/Subtitles/0/0/Stream.srt", fr = "http://jf/Videos/a/a/Subtitles/1/0/Stream.srt", es = "http://jf/Videos/a/a/Subtitles/2/0/Stream.srt";
            MediaStream Beside(int index, string path) => new() { Index = index, Type = "Subtitle", IsExternal = true, Path = path };
            (string, MediaStream)[] asked = [(en, Beside(0, "/media/Film.en.srt")), (fr, Beside(1, "/media/Film.fr.srt")), (es, Beside(2, "/media/Film.es.srt"))];
            // Two tracks of the video, then the files, numbered as they came.
            string List(params (string Address, string Language)[] files) => """[{"id":1,"type":"audio","lang":"eng","selected":true},{"id":1,"type":"sub","lang":"eng","title":"Forced","forced":true},{"id":2,"type":"sub","lang":"ger"}"""
                + string.Concat(files.Select((x, i) => $$""",{"id":{{i + 3}},"type":"sub","lang":"{{x.Language}}","external":true,"external-filename":"{{x.Address}}"}""")) + "]";
            string before = List((en, "eng"), (fr, "fre"), (es, "spa")), after = List((es, "spa"), (en, "eng"), (fr, "fre")), fewer = List((es, "spa"), (en, "eng"));
            var files = new BesideSubtitles(); files.Opened(before, asked);
            var french = files.Shown("4"); var german = files.Shown("2"); var none = files.Shown("no"); var memory = SeriesTracks.Remember(before, "1", "4");
            Assert(french == new ShownSubtitles("4", "/media/Film.fr.srt") && german == new ShownSubtitles("2", null), $"Shown before: {french} {german}");
            files.Opened(after, asked);
            Assert(files.Again(after, french, memory) == "5", "The French file, third to come this time: " + files.Again(after, french, memory));
            Assert(files.Again(after, german, null) == "2" && files.Again(after, none, memory) == "no", "A track of the video by its number, none for none");
            Assert(files.Again(after, new(null, null), null) is null && files.Again(after, new("", null), memory) is null, "Nothing known before: the player's own choice");
            // A file only this device had, loaded by the person, gone with the stream: its number is another file's now.
            Assert(files.Again(after, new("4", null), memory) == "5" && files.Again(after, new("4", null), null) is null, "A number that another file has now: by language and name, never by number");
            // The file deleted meanwhile, or not delivered: the same language, else the player's own choice.
            files.Opened(fewer, asked);
            Assert(files.Again(fewer, french, memory) is null && files.Again("not json", french, null) is null, "The French file gone: " + files.Again(fewer, french, memory));
            return Task.CompletedTask;
        });
        await Test("A subtitle file loaded from this computer: still there, and shown, once the stream is opened again", () =>
        {
            const string en = "http://jf/Videos/a/a/Subtitles/0/0/Stream.srt", mine = @"C:\Subs\Film mine.srt", other = @"C:\Subs\Other.srt";
            (string, MediaStream)[] asked = [(en, new() { Index = 0, Type = "Subtitle", IsExternal = true, Path = "/media/Film.en.srt" })];
            string List(params string[] files) => """[{"id":1,"type":"sub","lang":"ger"}""" + string.Concat(files.Select((x, i) => $$""",{"id":{{i + 2}},"type":"sub","external":true,"external-filename":{{JsonSerializer.Serialize(x)}}}""")) + "]";
            var files = new BesideSubtitles(); files.Opened(List(en), asked);
            files.Loaded("3", other); files.Loaded("4", mine); files.Loaded("5", mine);
            Assert(files.Files.SequenceEqual([other, mine]) && files.Of("4") is null, "To give mpv again, each once: " + string.Join(", ", files.Files));
            var shown = files.Shown("4");
            // After sleep: the files come in another order, mpv writes the path its own way.
            var after = List(mine.Replace('\\', '/'), en, other); files.Opened(after, asked);
            Assert(files.Again(after, shown, null) == "2" && files.Again(after, files.Shown("3"), null) == "3", "The one that showed, by its file: " + files.Again(after, shown, null));
            // Kept on Jellyfin meanwhile: it comes from there, under the path it has there, never twice.
            files.OnServer(mine, "/config/Film.mine.srt");
            Assert(files.Files.SequenceEqual([other]) && files.Of("2") == "/config/Film.mine.srt" && files.Shown("2").Path == "/config/Film.mine.srt", "Jellyfin's from now on");
            var both = List(other, en + "?kept"); files.Opened(both, [.. asked, (en + "?kept", new() { Index = 1, Type = "Subtitle", IsExternal = true, Path = "/config/Film.mine.srt" })]);
            Assert(files.Again(both, new(shown.Id, "/config/Film.mine.srt", mine), null) == "3", "Found again as Jellyfin's file");
            files.OnServer(@"C:\Subs\Never loaded.srt", "/config/x.srt"); Assert(files.Files.Count == 1, "Another title's file");
            files.Forget("/config/Film.mine.srt"); files.Opened(both, asked); Assert(files.Of("3") is null, "Deleted from Jellyfin: gone");
            files.NewTitle(); files.Opened(both, asked);
            Assert(files.Files.Count == 0 && files.Again(both, files.Shown("2"), null) is null, "Another title starts without them");
            return Task.CompletedTask;
        });
        await Test("Progression bornée et libellés d’épisodes", () =>
        {
            var item = new MediaItem { Id = "x", Name = "Le départ", SeriesName = "Les étoiles", Type = "Episode", ParentIndexNumber = 2, IndexNumber = 3, RunTimeTicks = 100, UserData = new() { PlaybackPositionTicks = 200 } };
            Assert(item.Progress == 1, "Progress overflow"); Assert(item.Subtitle.Contains("S02 · E03"), "Episode label missing"); return Task.CompletedTask;
        });
        await Test("Trackpad du Mac : sens des doigts, balayage Retour/Avant, axe, pincement", () =>
        {
            // Natural scrolling: the content follows the fingers; without it, the wheel goes the other way.
            Assert(Trackpad.Finger(1, -1, natural: true) == (1, 1) && Trackpad.Finger(1, -1, natural: false) == (-1, -1), "Finger direction");
            // Fingers to the right, in steps of 16 ms: the page follows them, and letting go past the reach goes back, once.
            var swipe = new TrackpadSwipe(); long time = 1000;
            for (var i = 0; i < 40; i++) swipe.Add(.15, .01, time += 16);
            Assert(swipe.Axis == SwipeAxis.Horizontal && swipe.Way == -1 && Math.Abs(swipe.Turn - 6) < 1e-9, $"Back swipe: {swipe.Axis} {swipe.Way} {swipe.Turn}");
            Assert(swipe.Release(rested: true) == -1 && swipe.Release(rested: true) == 0 && swipe.Turn == 0, "Back swipe let go");
            // A pause ends the gesture: the next one, to the left, goes forward.
            time += Trackpad.Gap + 1;
            for (var i = 0; i < 30; i++) swipe.Add(-.15, 0, time += 16);
            Assert(swipe.Way == 1 && Math.Abs(swipe.Turn - 4.5) < 1e-9 && swipe.Release(rested: true) == 1, $"Forward swipe: {swipe.Way} {swipe.Turn}");
            // Short of the reach, the fingers still before leaving: the page comes back. The same travel flicked: it turns.
            swipe = new TrackpadSwipe(); time = 0;
            for (var i = 0; i < 10; i++) swipe.Add(.2, 0, time += 16);
            Assert(swipe.Turn is > 1 and < Trackpad.Reach && swipe.Release(rested: true) == 0, $"Half a swipe: {swipe.Turn}");
            swipe = new TrackpadSwipe(); time = 0;
            for (var i = 0; i < 10; i++) swipe.Add(.3, 0, time += 16);
            Assert(swipe.Speed > Trackpad.Flick && swipe.Release(rested: false) == -1, $"A flick did not turn the page: {swipe.Speed}");
            // Past the reach, then flicked back: the page comes back. Fingers back toward where they started: never below nothing.
            swipe = new TrackpadSwipe(); time = 0;
            for (var i = 0; i < 30; i++) swipe.Add(.2, 0, time += 16);
            for (var i = 0; i < 3; i++) swipe.Add(-.6, 0, time += 16);
            Assert(swipe.Turn >= Trackpad.Reach && swipe.Release(rested: false) == 0, $"Flicked back, the page turned: {swipe.Turn} {swipe.Speed}");
            swipe = new TrackpadSwipe(); time = 0;
            for (var i = 0; i < 10; i++) swipe.Add(.2, 0, time += 16);
            for (var i = 0; i < 20; i++) swipe.Add(-.2, 0, time += 16);
            Assert(swipe.Way == -1 && swipe.Turn == 0 && swipe.Release(rested: true) == 0, $"Fingers back past the start: {swipe.Way} {swipe.Turn}");
            // A scroll down a page that drifts sideways is vertical, whatever the drift adds up to later.
            swipe = new TrackpadSwipe(); time = 0;
            for (var i = 0; i < 60; i++) swipe.Add(.08, -.2, time += 16);
            Assert(swipe.Axis == SwipeAxis.Vertical && swipe.Way == 0 && swipe.Turn == 0 && swipe.Release(rested: true) == 0, "Vertical drift went back");
            // Claimed by a row that scrolls: no page change.
            swipe = new TrackpadSwipe(); time = 0;
            for (var i = 0; i < 40; i++) { if (swipe.Add(.15, 0, time += 16)) swipe.Claim(); }
            Assert(swipe.Claimed && swipe.Turn == 0 && swipe.Release(rested: true) == 0, "A claimed swipe changed the page");
            // A clock that goes back starts a new gesture.
            swipe.Add(.1, 0, 5); Assert(!swipe.Claimed && swipe.Axis == SwipeAxis.Undecided, "Clock going back");
            // Pinch: once per gesture, either way; the grids' zoom stays within its bounds.
            var pinch = new TrackpadPinch(); time = 0; var pinched = new List<int>();
            for (var i = 0; i < 20; i++) { pinch.Add(.03, time += 16); if (pinch.Pinched() is var way and not 0) pinched.Add(way); }
            time += Trackpad.Gap + 1;
            for (var i = 0; i < 20; i++) { pinch.Add(-.03, time += 16); if (pinch.Pinched() is var way and not 0) pinched.Add(way); }
            Assert(pinched.SequenceEqual([1, -1]), "Pinch: " + string.Join(",", pinched));
            Assert(Trackpad.Zoom(1, 5) == Trackpad.ZoomMax && Trackpad.Zoom(1, -.9) == Trackpad.ZoomMin && Math.Abs(Trackpad.Zoom(1, .1) - 1.1) < 1e-9, "Zoom bounds");
            Assert(new PlayerSettings().GridZoom == 1, "Grid zoom default");
            return Task.CompletedTask;
        });
        await Test("Trackpad du Mac : l’élan de macOS ne compte pas dans le geste", () =>
        {
            // NSEventPhase and momentumPhase: a mouse's wheel says neither.
            Assert(Trackpad.Phase(1, 0) == ScrollPhase.Began && Trackpad.Phase(32, 0) == ScrollPhase.Began && Trackpad.Phase(4, 0) == ScrollPhase.Moved && Trackpad.Phase(2, 0) == ScrollPhase.Moved
                && Trackpad.Phase(8, 0) == ScrollPhase.Ended && Trackpad.Phase(16, 0) == ScrollPhase.Ended && Trackpad.Phase(0, 4) == ScrollPhase.Momentum && Trackpad.Phase(0, 0) == ScrollPhase.Unknown, "Phases");
            // Two thirds of the reach by the fingers, slower than a flick, then macOS's momentum. Read as before (no phase), the
            // momentum turned the page once it died out; with the phases, the fingers let go as the momentum began, short of
            // the reach: the page comes back, and nothing after it moves it.
            int Flick(bool phases)
            {
                var swipe = new TrackpadSwipe(); long time = 1000; var way = 0;
                for (var i = 0; i < 13; i++) swipe.Add(.15, 0, time += 16, phases ? ScrollPhase.Moved : ScrollPhase.Unknown);
                for (var i = 0; i < 30; i++)
                {
                    swipe.Add(.1, 0, time += 16, phases ? ScrollPhase.Momentum : ScrollPhase.Unknown);
                    if (phases && swipe.Coasting && !swipe.Done) way = swipe.Release(rested: false);
                }
                Assert(!phases || swipe.Coasting && swipe.Turn == 0, "The page left turned during the momentum");
                return phases ? way : swipe.Release(rested: true);
            }
            Assert(Flick(phases: false) == -1 && Flick(phases: true) == 0, "A flick's momentum turned the page");
            // The scrub's travel stops with the fingers.
            var scrub = new TrackpadSwipe(); long now = 0;
            for (var i = 0; i < 10; i++) scrub.Add(.2, 0, now += 16, ScrollPhase.Moved);
            var held = scrub.X;
            for (var i = 0; i < 20; i++) scrub.Add(.2, 0, now += 16, ScrollPhase.Momentum);
            Assert(Math.Abs(scrub.X - held) < 1e-9 && !scrub.Started, $"Momentum moved the scrub: {held} then {scrub.X}");
            // Fingers back during the momentum, their « began » never seen (it carries no travel): a new gesture all the same.
            scrub.Add(-.2, 0, now += 16, ScrollPhase.Moved);
            Assert(scrub.Started && !scrub.Coasting && Math.Abs(scrub.X + .2) < 1e-9, "Fingers back after the momentum: not a new gesture");
            // Within one gesture (fingers down), each event goes on with it.
            scrub.Add(-.2, 0, now += 16, ScrollPhase.Moved);
            Assert(!scrub.Started && Math.Abs(scrub.X + .4) < 1e-9, "One gesture cut in two");
            return Task.CompletedTask;
        });
        await Test("Défilement : même distance à 30, 60 et 144 images/s", () =>
        {
            var positions = new List<double>();
            foreach (var fps in new[] { 30, 60, 144 })
            {
                var motion = new ScrollMotion(); motion.Add(432, 1000);
                for (var frame = 0; frame < fps; frame++) motion.Step(.2 / fps, 1000);
                positions.Add(motion.Position);
                Assert(motion.Position > 300 && motion.Position < 432, "Scroll must interpolate rather than jump");
            }
            Assert(positions.Max() - positions.Min() < .001, "Frame rate changes the easing speed"); return Task.CompletedTask;
        });
        await Test("Défilement : arrêt net à la fin, rien qui traîne après", () =>
        {
            foreach (var fps in new[] { 30, 60, 144, 240 })
            {
                // One notch, then three quick ones: the list stands still at the end of the easing, never later.
                var motion = new ScrollMotion(); motion.Add(108, 5000);
                var frames = 0;
                while (motion.Moving) { motion.Step(1d / fps, 5000); frames++; }
                Assert(motion.Position == 108 && frames <= Math.Ceiling(ScrollMotion.Duration * fps) + 1, $"{fps} images/s : arrêt après {frames} images");
                motion.Add(108, 5000); motion.Step(.03, 5000); motion.Add(108, 5000); motion.Step(.03, 5000); motion.Add(108, 5000);
                frames = 0;
                while (motion.Moving) { motion.Step(1d / fps, 5000); frames++; }
                Assert(motion.Position == 432 && frames <= Math.Ceiling(ScrollMotion.Duration * fps) + 1, $"{fps} images/s : trois crans arrêtés après {frames} images");
            }
            return Task.CompletedTask;
        });
        await Test("Défilement : la vitesse suit la molette sans à-coup", () =>
        {
            // A notch every 30 to 150 ms, as a hand turns a wheel: from one frame to the next, the speed changes by 12 % at
            // most at 144 images/s and more, as the list eases between notches (a curve started again from rest at each
            // notch: 28 to 165 %), never backwards, never past.
            foreach (var (fps, gap) in new[] { 60, 144, 240 }.SelectMany(fps => new[] { .03, .045, .075, .11, .15 }.Select(gap => (fps, gap))))
            {
                var (positions, notches) = Wheel(fps, gap, 14);
                var speeds = positions.Zip(positions.Skip(1), (a, b) => b - a).ToList();
                Assert(speeds.All(x => x >= 0) && positions.Max() <= 14 * 108, $"{fps} images/s, cran toutes les {gap * 1000} ms : recul ou dépassement");
                // Between the third notch and the last: the list goes on, its speed even.
                var steady = Enumerable.Range(1, speeds.Count - 1).Where(i => i >= notches[2] && i < notches[^1]).ToList();
                var mean = steady.Average(i => speeds[i]);
                var jolt = steady.Max(i => Math.Abs(speeds[i] - speeds[i - 1])) / mean;
                Assert(jolt < (fps >= 144 ? .16 : .3), $"{fps} images/s, cran toutes les {gap * 1000} ms : la vitesse saute de {jolt:P0} d’une image à l’autre");
            }
            // From rest, the first notch moves as before: the cubic ease-out over Duration.
            var first = new ScrollMotion(); first.Add(108, 5000); first.Step(.05, 5000);
            Assert(Math.Abs(first.Position - 108 * (1 - Math.Pow(1 - .05 / ScrollMotion.Duration, 3))) < 1e-9, $"Premier cran : {first.Position}");
            return Task.CompletedTask;
        });
        await Test("Défilement : arrêt net après le dernier cran, même lancé vite", () =>
        {
            foreach (var fps in new[] { 60, 144, 240 })
            {
                // Spun fast (a notch every 45 ms): the list stands still the shortest curve after its last notch.
                var (positions, notches) = Wheel(fps, .045, 30);
                var still = positions.FindIndex(notches[^1], x => x == 30 * 108);
                Assert(still >= 0 && (still - notches[^1]) / (double)fps <= ScrollMotion.Shortest + 1.5 / fps, $"{fps} images/s : arrêt {(still - notches[^1]) * 1000d / fps:0} ms après le dernier cran");
                // Notches far apart: at most Duration after the last.
                (positions, notches) = Wheel(fps, .2, 5);
                still = positions.FindIndex(notches[^1], x => x == 5 * 108);
                Assert(still >= 0 && (still - notches[^1]) / (double)fps <= ScrollMotion.Duration + 1.5 / fps, $"{fps} images/s, crans espacés : arrêt {(still - notches[^1]) * 1000d / fps:0} ms après le dernier");
            }
            return Task.CompletedTask;
        });
        await Test("Défilement : au bout de la liste, les crans de plus n’allongent pas l’arrivée", () =>
        {
            foreach (var (fps, gap) in new[] { 60, 144, 240 }.SelectMany(fps => new[] { .045, .11, .15 }.Select(gap => (fps, gap))))
            {
                // 500 px to go, fourteen notches: the fifth reaches the end, the nine after it move nothing. The list stands
                // still at most Duration after the fifth (planned again at each notch, up to 290 ms, its last pixel creeping).
                var motion = new ScrollMotion(); double reached = double.NaN, still = double.NaN, before = 0; var given = 0;
                for (var frame = 1; frame < fps * 5 && double.IsNaN(still); frame++)
                {
                    var now = (frame - 1d) / fps;
                    while (given < 14 && given * gap <= now + 1e-9) { motion.Add(108, 500); given++; if (double.IsNaN(reached) && motion.Target == 500) reached = now; }
                    var at = motion.Step(1d / fps, 500);
                    Assert(at >= before && at <= 500, $"{fps} images/s : recul ou dépassement à {at}");
                    before = at;
                    if (at == 500 && !motion.Moving) still = frame / (double)fps;
                }
                Assert(still - reached <= ScrollMotion.Duration + 1.5 / fps, $"{fps} images/s, cran toutes les {gap * 1000} ms : arrêt {(still - reached) * 1000:0} ms après le cran qui touche le bout");
            }
            return Task.CompletedTask;
        });
        await Test("Molette : la courbe des navigateurs, douce au départ et à l’arrivée", () =>
        {
            // One notch at 100 %: half way at half time, still after 200 ms; at 175 %, 185 ms (175 pixels to go).
            foreach (var (scale, length) in new[] { (1d, .2), (1.75, .1847) })
            {
                var one = new WheelMotion { Scale = scale }; one.Add(WheelMotion.Notch, 5000);
                one.Step(length / 2, 5000); Assert(Math.Abs(one.Position - 50) < .2, $"{scale:P0} : {one.Position} à mi-temps");
                one.Step(length / 2 - .002, 5000); Assert(one.Moving && one.Position > 99, $"{scale:P0} : arrêté trop tôt");
                one.Step(.004, 5000); Assert(!one.Moving && one.Position == 100, $"{scale:P0} : pas arrêté à {length} s");
            }
            foreach (var (fps, gap) in new[] { 60, 144, 240 }.SelectMany(fps => new[] { .016, .03, .045, .075, .11, .15 }.Select(gap => (fps, gap))))
            {
                // Fourteen notches: never back, never past, the speed kept from one curve to the next, still soon after the last.
                var motion = new WheelMotion { Scale = 1.75 }; var given = 0; double before = 0, still = double.NaN;
                for (var frame = 1; frame < fps * 5 && double.IsNaN(still); frame++)
                {
                    var now = (frame - 1d) / fps;
                    while (given < 14 && given * gap <= now + 1e-9)
                    {
                        var speed = motion.Speed; motion.Add(WheelMotion.Notch, 5000); given++;
                        Assert(speed == 0 || Math.Abs(motion.Speed - speed) < speed * .001 + .01, $"{fps} images/s, cran toutes les {gap * 1000} ms : la vitesse passe de {speed} à {motion.Speed}");
                    }
                    var at = motion.Step(1d / fps, 5000);
                    Assert(at >= before && at <= given * WheelMotion.Notch, $"{fps} images/s, cran toutes les {gap * 1000} ms : recul ou dépassement à {at}");
                    before = at;
                    if (given == 14 && !motion.Moving) still = frame / (double)fps;
                }
                Assert(before == 1400 && still - 13 * gap <= WheelMotion.Longest + 1.5 / fps, $"{fps} images/s, cran toutes les {gap * 1000} ms : {before} après {still} s");
            }
            // Turned back: at once, from where the list stands; the content shrunk under it; the two ends.
            var back = new WheelMotion(); back.Reset(300); back.Add(600, 1000); back.Step(.04, 1000);
            var there = back.Position; back.Add(-100, 1000); back.Step(.05, 1000);
            Assert(back.Position < there && back.Target == there - 100, "La molette tournée dans l’autre sens continue dans l’ancien");
            back.Reset(300); back.Add(600, 1000); back.Step(.04, 1000);
            back.Step(.1, 120); Assert(back.Position <= 120 && back.Target <= 120, "Un contenu raccourci est dépassé");
            back.Add(-1000, 120); back.Step(10, 120); Assert(back.Position == 0 && !back.Moving, "Le haut n’est jamais atteint");
            back.Add(1000, 120); back.Step(10, 120); Assert(back.Position == 120 && !back.Moving, "Le bas n’est jamais atteint");
            Assert(new[] { 120, -120, 600, -240 }.All(WheelMotion.Notches) && !new[] { 6, -6, 40, -133 }.Any(WheelMotion.Notches), "Les petits pas d’un pavé tactile pris pour des crans");
            return Task.CompletedTask;
        });
        await Test("Défilement : une molette à crans est adoucie sur Mac, pas un trackpad", () =>
        {
            Assert(Trackpad.Notched(false, 0, -1.7) && !Trackpad.Notched(true, 0, -1), "Ce que macOS dit l’emporte");
            Assert(Trackpad.Notched(null, 0, -1) && Trackpad.Notched(null, 0, 3) && !Trackpad.Notched(null, 0, -.92) && !Trackpad.Notched(null, 0, 0), "Sans macOS : des lignes entières sont des crans");
            return Task.CompletedTask;
        });
        await Test("Défilement : inversion immédiate et bornes après changement du contenu", () =>
        {
            var motion = new ScrollMotion(); motion.Reset(300); motion.Add(600, 1000); motion.Step(.04, 1000);
            var before = motion.Position; motion.Add(-108, 1000);
            Assert(motion.Step(.016, 1000) < before, "Reversing the wheel continues in the old direction");
            motion.Step(.1, 120); Assert(motion.Position <= 120 && motion.Target <= 120, "Shrinking content overscrolls");
            motion.Add(-1000, 120); motion.Step(10, 120); Assert(motion.Position == 0 && !motion.Moving, "Top boundary never settles");
            motion.Add(1000, 120); motion.Step(10, 120); Assert(motion.Position == 120 && !motion.Moving, "Bottom boundary never settles");
            return Task.CompletedTask;
        });
        await Test("Carrousel : progression, pause, reprise et changement manuel", () =>
        {
            var timeline = new CarouselTimeline(8);
            Assert(!timeline.Advance(4, false) && timeline.Progress == .5, "Halfway marker is incorrect");
            Assert(!timeline.Advance(40, true) && timeline.Progress == .5, "Paused carousel advances");
            Assert(timeline.Advance(4, false) && timeline.Progress == 1, "Slide does not end after resumed duration");
            timeline.Reset(); Assert(timeline.Progress == 0 && !timeline.Advance(7.9, false), "Manual selection inherits previous duration");
            return Task.CompletedTask;
        });
        await Test("Segments Jellyfin : types demandés, passages inconnus ou trop courts ignorés", async () =>
        {
            Uri? requestUri = null;
            using var client = new JellyfinClient(new("http://localhost/jellyfin/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                requestUri = request.RequestUri;
                return Task.FromResult(JsonResponse(new
                {
                    Items = new object[]
                    {
                        new { Type = "Outro", StartTicks = 1_300 * TimeSpan.TicksPerSecond, EndTicks = 1_390 * TimeSpan.TicksPerSecond },
                        new { Type = "Intro", StartTicks = 60 * TimeSpan.TicksPerSecond, EndTicks = 150 * TimeSpan.TicksPerSecond },
                        new { Type = "Unknown", StartTicks = 0L, EndTicks = 30 * TimeSpan.TicksPerSecond },
                        new { Type = "Recap", StartTicks = 0L, EndTicks = TimeSpan.TicksPerSecond }
                    },
                    TotalRecordCount = 4
                }));
            }));
            var segments = PlaybackMarkers.FromJellyfin(await client.SegmentsAsync("episode 1"));
            Assert(requestUri!.AbsolutePath == "/jellyfin/MediaSegments/episode%201", "Segment path or escaping changed");
            foreach (var type in new[] { "Intro", "Outro", "Recap", "Preview", "Commercial" }) Assert(requestUri.Query.Contains("includeSegmentTypes=" + type), "Missing segment type " + type);
            Assert(segments.SequenceEqual(new[] { new SkipSegment(SkipKind.Intro, 60, 150), new SkipSegment(SkipKind.Outro, 1300, 1390) }), "Segments not filtered and ordered");
        });
        await Test("Chapitres nommés : opening, ending, récap, aperçu et générique selon sa position", () =>
        {
            var chapters = new List<ChapterMark> { new(0, "Récapitulatif"), new(45, "OP"), new(135, "Partie A"), new(700, "Chapitre 4"), new(1290, "Ending"), new(1380, "Next Episode Preview"), new(1410, null) };
            var passages = PlaybackMarkers.FromChapters(chapters, 1420);
            Assert(passages.SequenceEqual(new[] { new SkipSegment(SkipKind.Recap, 0, 45), new SkipSegment(SkipKind.Intro, 45, 135), new SkipSegment(SkipKind.Outro, 1290, 1380), new SkipSegment(SkipKind.Preview, 1380, 1410) }), "Named chapters misclassified: " + string.Join(", ", passages));
            Assert(PlaybackMarkers.Classify("Générique", 30, 1400) == SkipKind.Intro && PlaybackMarkers.Classify("Générique", 1300, 1400) == SkipKind.Outro, "Bare credits title ignores its position");
            Assert(PlaybackMarkers.Classify("Avant-générique") is null && PlaybackMarkers.Classify("Top Gun") is null && PlaybackMarkers.Classify("Opening Credits") == SkipKind.Intro, "Cold open or ordinary titles are skippable");
            Assert(PlaybackMarkers.FromChapters(new List<ChapterMark> { new(0, "Opening"), new(600, "Épisode") }, 1400).Count == 0, "A ten-minute chapter is not an opening");
            return Task.CompletedTask;
        });
        await Test("Passages : segments serveur prioritaires, passage actif et fin vers l’épisode suivant", () =>
        {
            var server = new List<SkipSegment> { new(SkipKind.Intro, 60, 150) };
            var guessed = new List<SkipSegment> { new(SkipKind.Intro, 50, 140), new(SkipKind.Outro, 1290, 1380), new(SkipKind.Preview, 1380, 1418) };
            var merged = PlaybackMarkers.Merge(server, guessed);
            Assert(merged.SequenceEqual(new[] { server[0], guessed[1], guessed[2] }), "Chapter guesses override the server");
            Assert(PlaybackMarkers.Active(merged, 59.8) == server[0] && PlaybackMarkers.Active(merged, 149.5) is null && PlaybackMarkers.Active(merged, 700) is null, "Active passage boundaries changed");
            Assert(PlaybackMarkers.EndsPlayback(merged, guessed[1], 1420) && !PlaybackMarkers.EndsPlayback(merged, server[0], 1420), "Credits followed by a preview should lead to the next episode");
            Assert(PlaybackMarkers.Label(SkipKind.Intro, true, false) == "Passer l’opening" && PlaybackMarkers.Label(SkipKind.Outro, false, false) == "Passer le générique" && PlaybackMarkers.Label(SkipKind.Outro, true, true) == "Épisode suivant", "Skip labels changed");
            return Task.CompletedTask;
        });
        await Test("Barre : les passages à passer, plus fins, et ce que dit la bulle", () =>
        {
            var passages = PlaybackMarkers.OnBar([new(SkipKind.Outro, 2240, 2412), new(SkipKind.Intro, 65, 155), new(SkipKind.Trailer, 0, 30), new(SkipKind.Recap, 0, 0)]);
            Assert(passages.Count == 2 && passages[0].Kind == SkipKind.Intro && passages[1].Kind == SkipKind.Outro, "Intro then credits; no trailer, nothing empty");
            Assert(PlaybackMarkers.BarText(passages, 100, 2412) == "Intro · jusqu’à 2:35", PlaybackMarkers.BarText(passages, 100, 2412) ?? "null");
            Assert(PlaybackMarkers.BarText(passages, 2300, 2412) == "Générique" && PlaybackMarkers.BarText(passages, 2300, 2500) == "Générique · jusqu’à 40:12", "Credits to the end: the name alone");
            Assert(PlaybackMarkers.BarText(passages, 155, 2412) is null && PlaybackMarkers.BarText(passages, 30, 2412) is null, "Outside a passage: nothing");
            return Task.CompletedTask;
        });

        await Test("Chapitres : la liste seulement quand un chapitre a un vrai nom", () =>
        {
            foreach (var title in new[] { "Chapter 3", "Chapitre 03", "chapter 12", "3", "00:12:30.000", "Ch. 2", "  ", null })
                Assert(PlaybackMarkers.IsNumbered(title), $"« {title} »: a number");
            foreach (var title in new[] { "Opening", "Part A", "Chapter 3: The Return", "Épilogue", "Ending 2" })
                Assert(!PlaybackMarkers.IsNumbered(title), $"« {title} »: a name");
            return Task.CompletedTask;
        });

        await Test("Chapitres : Page suivante et Page précédente vont au début du chapitre suivant, du chapitre en cours ou du précédent", () =>
        {
            List<ChapterMark> marks = [new(0, "Opening"), new(90, "Part A"), new(700, "Part B"), new(1300, "Ending")];
            Assert(PlaybackMarkers.ChapterJump(marks, 10, forward: true) == 90 && PlaybackMarkers.ChapterJump(marks, 89.8, forward: true) == 700, "Next chapter");
            Assert(PlaybackMarkers.ChapterJump(marks, 1310, forward: true) is null, "None past the last");
            Assert(PlaybackMarkers.ChapterJump(marks, 400, forward: false) == 90, "The start of the chapter playing");
            Assert(PlaybackMarkers.ChapterJump(marks, 91, forward: false) == 0, "The one before, within 3 s of its start");
            Assert(PlaybackMarkers.ChapterJump(marks, 1, forward: false) == 0, "The first: its start");
            Assert(PlaybackMarkers.ChapterJump([new(30, "Part A")], 10, forward: false) == 0, "Before the first chapter: the start");
            Assert(PlaybackMarkers.ChapterJump([], 10, forward: true) is null && PlaybackMarkers.ChapterJump([], 10, forward: false) is null, "No chapters");
            return Task.CompletedTask;
        });
        await Test("Qualité automatique : une connexion qui faiblit en cours de titre baisse la qualité, jamais ne la remonte", () =>
        {
            var start = DateTimeOffset.UnixEpoch.AddDays(20000);
            var slow = new SlowConnection();
            // Two short waits: nothing yet.
            slow.Waiting(true, start); slow.Waiting(false, start.AddSeconds(2));
            slow.Waiting(true, start.AddSeconds(30)); slow.Waiting(false, start.AddSeconds(33));
            Assert(!slow.Struggling(start.AddSeconds(40)), "two waits of 2 and 3 s in a minute");
            slow.Waiting(true, start.AddSeconds(60)); slow.Waiting(false, start.AddSeconds(61));
            Assert(slow.Struggling(start.AddSeconds(62)), "a third within two minutes");
            Assert(!slow.Struggling(start.AddSeconds(200)), "two minutes later, forgotten");
            slow.Reset();
            slow.Waiting(true, start); slow.Waiting(false, start.AddSeconds(12));
            Assert(!slow.Struggling(start.AddSeconds(13)), "one wait of 12 s");
            slow.Waiting(true, start.AddSeconds(50));
            Assert(slow.Struggling(start.AddSeconds(58)), "20 s of waiting in all, the last one still going");
            slow.Reset(); slow.Waiting(true, start); slow.Waiting(true, start.AddSeconds(5)); slow.Waiting(false, start.AddSeconds(6));
            Assert(!slow.Struggling(start.AddSeconds(7)), "one wait seen at two ticks is one wait");
            Assert(SlowConnection.Applies("auto", atHome: false) && !SlowConnection.Applies("auto", atHome: true) && !SlowConnection.Applies("6000000", atHome: false) && !SlowConnection.Applies("max", atHome: false), "Automatic away from home only");
            Assert(SlowConnection.Lower(10_000_000) == 6_000_000 && SlowConnection.Lower(120_000_000) == 24_000_000 && SlowConnection.Lower(2_000_000) == 1_500_000 && SlowConnection.Lower(1_500_000) is null, $"60 % of it, 1.5 Mb/s at least: {SlowConnection.Lower(10_000_000)}");
            var source = new MediaSource { Id = "s", Bitrate = 9_000_000 };
            Assert(SlowConnection.Carried(new ServerStream(source, "p", "u", null, false, null, null, StreamQuality.FullBitrate, [])) == 9_000_000
                && SlowConnection.Carried(new ServerStream(source, "p", "u", null, true, null, null, 4_000_000, [])) == 4_000_000, "What a stream carries");
            Assert(SlowConnection.LoweredText(4_000_000) == "Connexion plus lente : qualité baissée à 4 Mb/s", SlowConnection.LoweredText(4_000_000));
            return Task.CompletedTask;
        });
        await Test("Chapitres : le même classement que Mira web (tests/fixtures/chapters.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "chapters.json")));
            static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetString();
            foreach (var row in fixture.RootElement.GetProperty("titles").EnumerateArray().Concat(fixture.RootElement.GetProperty("stories").EnumerateArray()))
            {
                var kind = PlaybackMarkers.Classify(Text(row[0]))?.ToString();
                Assert(kind == Text(row[1]), $"« {Text(row[0])} » : {kind ?? "rien"} au lieu de {Text(row[1]) ?? "rien"}");
            }
            foreach (var row in fixture.RootElement.GetProperty("positions").EnumerateArray())
            {
                var kind = PlaybackMarkers.Classify(Text(row[0]), row[1].GetDouble(), row[2].GetDouble())?.ToString();
                Assert(kind == Text(row[3]), $"« {Text(row[0])} » à {row[1]} s sur {row[2]} s : {kind ?? "rien"}");
            }
            foreach (var episode in fixture.RootElement.GetProperty("episodes").EnumerateArray())
            {
                static List<SkipSegment> Segments(JsonElement list) => list.EnumerateArray().Select(p => new SkipSegment(Enum.Parse<SkipKind>(Text(p[0])!), p[1].GetDouble(), p[2].GetDouble())).ToList();
                var chapters = episode.GetProperty("chapters").EnumerateArray().Select(c => new ChapterMark(c[0].GetDouble(), Text(c[1]))).ToList();
                var duration = episode.GetProperty("duration").GetDouble();
                var server = episode.TryGetProperty("server", out var given) ? Segments(given) : [];
                var found = PlaybackMarkers.Passages(server, chapters, duration);
                Assert(found.SequenceEqual(Segments(episode.GetProperty("passages"))), "Passages : " + string.Join(", ", found));
                if (server.Count == 0) Assert(PlaybackMarkers.FromChapters(chapters, duration).SequenceEqual(found), "Chapters alone: " + string.Join(", ", found));
            }
            // An episode whose last chapter is « A Happy Ending », 11 minutes before its end: the next episode started 10 s into it.
            List<ChapterMark> story = [new(0, "Opening Scene"), new(300, "The Letter"), new(1900, "A Happy Ending")];
            Assert(PlaybackMarkers.FromChapters(story, 2600).Count == 0 && PlaybackMarkers.Offer([], 1905, 2600, hasNext: true, story) is null, "A story's last chapter taken for the credits");
            return Task.CompletedTask;
        });
        await Test("Passer les intros et les récaps : une fois chacun, jamais les endings ni les aperçus", () =>
        {
            var segments = new List<SkipSegment> { new(SkipKind.Recap, 0, 45), new(SkipKind.Intro, 45, 135), new(SkipKind.Outro, 1290, 1380), new(SkipKind.Preview, 1380, 1410) };
            var skipped = new HashSet<SkipSegment>();
            Assert(PlaybackMarkers.AutoSkip(segments, 50, enabled: false, skipped) is null && !new PlayerSettings().AutoSkip, "Skipped without the setting, or on by default");
            Assert(PlaybackMarkers.AutoSkip(segments, 10, enabled: true, skipped) == segments[0] && PlaybackMarkers.AutoSkip(segments, 50, enabled: true, skipped) == segments[1], "Recap or opening not skipped");
            Assert(PlaybackMarkers.AutoSkip(segments, 1300, enabled: true, skipped) is null && PlaybackMarkers.AutoSkip(segments, 1390, enabled: true, skipped) is null, "Credits or preview skipped by themselves");
            Assert(PlaybackMarkers.AutoSkip(segments, 300, enabled: true, skipped) is null && PlaybackMarkers.AutoSkip(segments, 134.5, enabled: true, skipped) is null, "Skipped outside a passage, or in its last second");
            skipped.Add(segments[1]);
            Assert(PlaybackMarkers.AutoSkip(segments, 50, enabled: true, skipped) is null, "Going back into a skipped opening skips it again");
            // The opening of the chapters skipped, then Jellyfin's segments replace it: going back still plays it.
            List<SkipSegment> rebuilt = [new(SkipKind.Recap, 0, 45), new(SkipKind.Intro, 46.2, 134.1)];
            Assert(PlaybackMarkers.AutoSkip(rebuilt, 50, enabled: true, skipped) is null && PlaybackMarkers.AutoSkip(rebuilt, 10, enabled: true, skipped) == rebuilt[0], "A rebuilt opening is skipped again");
            return Task.CompletedTask;
        });
        await Test("Lecteur : « Épisode 3 / 12 », pistes nommées en français et décalage", () =>
        {
            MediaItem Episode(string id, int season, int number, string name = "") => new() { Id = id, Type = "Episode", SeriesName = "Sword Art Online", Name = name, ParentIndexNumber = season, IndexNumber = number };
            var single = Enumerable.Range(1, 25).Select(n => Episode($"e{n}", 1, n, n == 1 ? "Le monde des épées" : $"Episode {n}")).ToList();
            Assert(PlayerText.Subtitle(single[0], single) == "Épisode 1 / 25 · Le monde des épées", "Episode line: " + PlayerText.Subtitle(single[0], single));
            Assert(PlayerText.Subtitle(single[2], single) == "Épisode 3 / 25", "A generic name is repeated: " + PlayerText.Subtitle(single[2], single));
            Assert(PlayerText.Subtitle(single[0]) == "Épisode 1 · Le monde des épées", "Before the episode list: " + PlayerText.Subtitle(single[0]));
            var seasons = single.Take(12).Concat(Enumerable.Range(1, 10).Select(n => Episode($"s2e{n}", 2, n))).Append(Episode("sp1", 0, 1, "OVA")).ToList();
            Assert(PlayerText.Subtitle(seasons[0], seasons) == "Saison 1 · Épisode 1 / 12 · Le monde des épées" && PlayerText.Subtitle(seasons[13], seasons) == "Saison 2 · Épisode 2 / 10"
                && PlayerText.Subtitle(seasons[^1], seasons) == "Épisodes spéciaux · Épisode 1 / 1 · OVA", "Seasons: " + PlayerText.Subtitle(seasons[13], seasons));
            Assert(PlayerText.Subtitle(Episode("e30", 1, 30), single.Take(10).ToList()) == "Épisode 30", "A partial list claims a total");
            var gap = new[] { Episode("g1", 1, 1), Episode("g2", 1, 2), Episode("g4", 1, 4) };
            Assert(PlayerText.Subtitle(gap[1], gap) == "Épisode 2 / 4" && PlayerText.Subtitle(gap[2], gap) == "Épisode 4 / 4", "A missing E03 counts to the last number: " + PlayerText.Subtitle(gap[1], gap));
            // A season without its first episodes counts to its last number too (E02 to E06: « 5 / 6 », then « 6 / 6 »);
            // absolute numbering (E26 to E37 for a season of 12) keeps no total.
            var late = Enumerable.Range(2, 5).Select(n => Episode($"l{n}", 1, n)).ToList();
            var later = Enumerable.Range(5, 8).Select(n => Episode($"m{n}", 1, n)).ToList();
            var absolute = Enumerable.Range(26, 12).Select(n => Episode($"a{n}", 2, n)).ToList();
            Assert(PlayerText.Subtitle(late[3], late) == "Épisode 5 / 6" && PlayerText.Subtitle(late[4], late) == "Épisode 6 / 6" && PlayerText.Subtitle(later[^1], later) == "Épisode 12 / 12"
                && PlayerText.Subtitle(absolute[4], absolute) == "Saison 2 · Épisode 30", "A season without its first episodes: " + PlayerText.Subtitle(late[4], late) + " | " + PlayerText.Subtitle(absolute[4], absolute));
            Assert(PlayerText.Subtitle(new MediaItem { Name = "Your Name", Type = "Movie", ProductionYear = 2016, RunTimeTicks = TimeSpan.FromMinutes(106).Ticks }) == "2016  ·  1 h 46", "Film line changed");
            Assert(PlayerText.Track("2", null, "jpn", "aac", 2) == ("Japonais", "AAC · stéréo") && PlayerText.Track("3", "Signs & Songs", "fre", "ass", forced: true) == ("Français", "Signs & Songs · ASS · forcés")
                && PlayerText.Track("4", "", "und", "") == ("Piste 4", "") && PlayerText.Track("5", "japanese", "pt-BR", "eac3", 6) == ("Portugais", "Japanese · Dolby Digital Plus · 5.1"), "Track names");
            // The language leads; a title that only says it again, or the format, is left out (« FLAC 2.0 », « English »).
            Assert(PlayerText.Track("1", "FLAC 2.0", "jpn", "flac", 2) == ("Japonais", "FLAC · stéréo") && PlayerText.Track("6", "English", "eng", "ass") == ("Anglais", "ASS")
                && PlayerText.Track("7", "Japonais", "jpn", "aac") == ("Japonais", "AAC") && PlayerText.Track("8", "Commentary", null, "aac", 2) == ("Commentary", "AAC · stéréo")
                && PlayerText.Track("9", "signs", "zzz", "ass") == ("Signs", "ASS"), "Track names, the language first: " + PlayerText.Track("1", "FLAC 2.0", "jpn", "flac", 2));
            // Every language of a WEB-DL is named (bul, hrv, per…); an unknown code still shows, never « Piste 14 ».
            Assert(PlayerText.Track("14", null, "bul", "subrip") == ("Bulgare", "SRT") && PlayerText.Track("15", null, "per", "subrip") == ("Persan", "SRT") && PlayerText.Track("16", "", "slo", "subrip") == ("Slovaque", "SRT")
                && PlayerText.Track("17", null, "kal", "subrip") == ("KAL", "SRT") && PlayerText.Track("18", null, "und", "subrip") == ("Piste 18", "SRT"), "More languages: " + PlayerText.Track("17", null, "kal", "subrip"));
            // Réglages → « Sound delay »: tenths of a second within ±0.5 s, none in the middle.
            Assert(AudioOutput.DelayChoices.Count == 11 && AudioOutput.DelayChoices[5].Key == "0" && AudioOutput.DelayChoices[0] == ("-0.5", "−0,5 s") && AudioOutput.DelayChoices[^1].Key == "0.5"
                && AudioOutput.Delay(.34) == .3 && AudioOutput.Delay(-3) == -.5 && AudioOutput.Delay(double.NaN) == 0, "Sound delay choices: " + string.Join(", ", AudioOutput.DelayChoices));
            Assert(PlayerText.Delay(.5) == "+0,5 s" && PlayerText.Delay(-1.5) == "−1,5 s" && PlayerText.Delay(0) == "0,0 s", "Offset formatting");
            return Task.CompletedTask;
        });
        await Test("Lecteur : jamais deux lignes pareilles pour deux pistes différentes, le titre gardé dès qu’il dit autre chose que la langue et le format (tests/fixtures/track-names.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "track-names.json")))!;
            var (titles, lists) = (fixture["titles"]!.AsArray(), fixture["lists"]!.AsArray());
            Assert(titles.Count > 10 && lists.Count > 3, "The shared cases");
            var wrong = new List<string>();
            foreach (var row in titles)
            {
                var forced = row!["forced"]?.GetValue<bool>() == true;
                var details = PlayerText.Track("1", row["title"]!.GetValue<string>(), row["lang"]!.GetValue<string>(), row["codec"]!.GetValue<string>(), 0, forced).Details;
                var expected = string.Join(" · ", new[] { row["kept"]?.GetValue<string>(), PlayerText.Codec(row["codec"]!.GetValue<string>()), forced ? "forcés" : null }.OfType<string>());
                if (details != expected) wrong.Add($"« {row["title"]} »: {details}, not {expected}");
            }
            foreach (var row in lists)
            {
                var tracks = row!["tracks"]!.AsArray();
                var list = new JsonArray([.. tracks.Select((t, i) => (JsonNode)new JsonObject
                {
                    ["id"] = i + 1, ["type"] = t!["type"]!.GetValue<string>(), ["title"] = t["title"]?.GetValue<string>(), ["lang"] = t["lang"]?.GetValue<string>(),
                    ["codec"] = t["codec"]?.GetValue<string>(), ["demux-channel-count"] = t["channels"]?.GetValue<int>() ?? 0,
                })]);
                var shown = MpvLists.Tracks(list.ToJsonString()).Select(t => t.Details).ToList();
                var expected = tracks.Select((t, i) => string.Join(" · ", new[]
                {
                    row["kept"]!.AsArray()[i]?.GetValue<string>().Replace("Track ", "Piste "), PlayerText.Codec(t!["codec"]!.GetValue<string>()), t["channels"]?.GetValue<int>() switch { 2 => "stéréo", 6 => "5.1", _ => null }
                }.OfType<string>())).ToList();
                if (!shown.SequenceEqual(expected)) wrong.Add($"{row["name"]}: {string.Join(" | ", shown)}, not {string.Join(" | ", expected)}");
            }
            Assert(wrong.Count == 0, string.Join("\n", wrong));
            return Task.CompletedTask;
        });
        await Test("Lecteur : pistes et chapitres lus de mpv de la même façon sur Windows et sur Mac", () =>
        {
            var tracks = MpvLists.Tracks("""
                [{"id":1,"type":"video","codec":"h264"},{"id":2,"type":"audio","lang":"fre","codec":"eac3","demux-channel-count":6,"title":null},
                 {"id":3,"type":"sub","lang":"eng","codec":"subrip","forced":true,"external":true},{"id":4,"type":"audio","title":"Commentaire"}]
                """);
            Assert(tracks.Select(x => x.Id).SequenceEqual(["2", "3", "4"]) && tracks.Select(x => x.Type).SequenceEqual(["audio", "sub", "audio"]), "Tracks: " + string.Join(", ", tracks));
            Assert(tracks[0] == new MpvTrack("2", "audio", PlayerText.Track("2", "", "fre", "eac3", 6, false, false).Label, PlayerText.Track("2", "", "fre", "eac3", 6, false, false).Details), "Audio track named otherwise: " + tracks[0]);
            Assert(tracks[1].Label == PlayerText.Track("3", "", "eng", "subrip", 0, true, true).Label, "Forced external subtitle: " + tracks[1]);
            Assert(MpvLists.Tracks(null).Count == 0 && MpvLists.Tracks("pas du JSON").Count == 0, "Unreadable track list");
            var chapters = MpvLists.Chapters("""[{"time":1300.5,"title":"Ending"},{"title":"sans heure"},{"time":0,"title":null},{"time":90,"title":7}]""");
            Assert(chapters.SequenceEqual([new ChapterMark(0, null), new ChapterMark(90, null), new ChapterMark(1300.5, "Ending")]), "Chapters: " + string.Join(", ", chapters));
            Assert(MpvLists.Chapters(null).Count == 0 && MpvLists.Chapters("{").Count == 0, "Unreadable chapter list");
            return Task.CompletedTask;
        });
        await Test("Lecteur : l’audio et les sous-titres choisis dans une série reviennent aux épisodes suivants (Windows et Mac)", () =>
        {
            // Episode 1: Japanese and the French dub; French subtitles « Panneaux » (forced) and « Complet ».
            const string first = """
                [{"id":1,"type":"video"},{"id":1,"type":"audio","lang":"jpn"},{"id":2,"type":"audio","lang":"fre","title":"VF"},
                 {"id":1,"type":"sub","lang":"fre","title":"Panneaux","forced":true},{"id":2,"type":"sub","lang":"fre","title":"Complet"},{"id":3,"type":"sub","lang":"eng"}]
                """;
            // Episode 2: another order, other codes for the same languages.
            const string second = """
                [{"id":1,"type":"audio","lang":"fra","title":"VF"},{"id":2,"type":"audio","lang":"ja"},
                 {"id":1,"type":"sub","lang":"fr","title":"Complet"},{"id":2,"type":"sub","lang":"fr","title":"Panneaux","forced":true}]
                """;
            var full = SeriesTracks.Remember(first, "1", "2");
            Assert(full == new TrackMemory("jpn", null, true, "fre", "Complet", false), "Memory: " + full);
            Assert(SeriesTracks.Choose(second, full!) == ("2", "1"), "« Complet » in Japanese not found again: " + SeriesTracks.Choose(second, full!));
            var signs = SeriesTracks.Remember(first, "1", "1")!;
            Assert(SeriesTracks.Choose(second, signs) == ("2", "2"), "« Panneaux » not found again: " + SeriesTracks.Choose(second, signs));
            var dub = SeriesTracks.Remember(first, "2", "no")!;
            Assert(!dub.Subtitles && SeriesTracks.Choose(second, dub) == ("1", "no"), "The French dub without subtitles: " + SeriesTracks.Choose(second, dub));
            // Names that change between releases: the same language, forced or not alike.
            const string renamed = """[{"id":1,"type":"audio","lang":"jpn"},{"id":1,"type":"sub","lang":"fre","title":"Signs","forced":true},{"id":2,"type":"sub","lang":"fre","title":"Full"}]""";
            Assert(SeriesTracks.Choose(renamed, full!) == ("1", "2") && SeriesTracks.Choose(renamed, signs) == ("1", "1"), "Renamed tracks: " + SeriesTracks.Choose(renamed, full!));
            // Signs only, then an episode without them: no subtitles, not the full ones.
            const string noSigns = """[{"id":1,"type":"audio","lang":"jpn"},{"id":1,"type":"sub","lang":"fre","title":"Complet"}]""";
            Assert(SeriesTracks.Choose(noSigns, signs) == ("1", "no") && SeriesTracks.Choose(noSigns, full!) == ("1", "1"), "Forced remembered, none in the next episode: " + SeriesTracks.Choose(noSigns, signs));
            // « Signs & Songs » that the file does not mark as forced (2026-12-25): the full ones of the memory stay the full
            // ones where the names change, the signs stay the signs, and an episode without them shows none.
            const string unmarked = """[{"id":1,"type":"audio","lang":"jpn"},{"id":1,"type":"sub","lang":"eng","title":"Signs & Songs"},{"id":2,"type":"sub","lang":"eng","title":"Full"}]""";
            const string next = """[{"id":1,"type":"audio","lang":"jpn"},{"id":1,"type":"sub","lang":"eng","title":"S&S [Group]"},{"id":2,"type":"sub","lang":"eng","title":"Dialogue"}]""";
            const string only = """[{"id":1,"type":"audio","lang":"jpn"},{"id":1,"type":"sub","lang":"eng","title":"Dialogue"}]""";
            var (whole, songs) = (SeriesTracks.Remember(unmarked, "1", "2")!, SeriesTracks.Remember(unmarked, "1", "1")!);
            Assert(SeriesTracks.Choose(next, whole) == ("1", "2") && SeriesTracks.Choose(next, songs) == ("1", "1"), "Unmarked signs, renamed: " + SeriesTracks.Choose(next, whole) + SeriesTracks.Choose(next, songs));
            Assert(SeriesTracks.Choose(only, songs) == ("1", "no"), "Unmarked signs, none in the next episode: " + SeriesTracks.Choose(only, songs));
            const string marked = """[{"id":1,"type":"audio","lang":"jpn"},{"id":1,"type":"sub","lang":"fre","title":"Forcés"},{"id":2,"type":"sub","lang":"fre","title":"Dialogues"}]""";
            Assert(SeriesTracks.Choose(marked, signs) == ("1", "1"), "Forced remembered, the next file names them without marking them: " + SeriesTracks.Choose(marked, signs));
            // Nothing alike: mpv keeps its own choice (the languages of the settings).
            const string english = """[{"id":1,"type":"audio","lang":"eng"},{"id":1,"type":"sub","lang":"eng"}]""";
            Assert(SeriesTracks.Choose(english, full!) == (null, null) && SeriesTracks.Choose(null, full!) == (null, null), "A track chosen without its language");
            Assert(SeriesTracks.Remember(first, "no", "2") is null && SeriesTracks.Remember("{", "1", "2") is null, "Remembered without an audio track");

            // Kept per account, the 100 series chosen in last, beyond the 30 days of the cache.
            var store = new LibraryStore(run.Root, "series-tracks");
            store.RememberTracks("show", full!); store.RememberTracks("other", dub); store.RememberTracks("show", signs);
            Assert(store.TracksOf("show") == signs && store.TracksOf("other") == dub && store.TracksOf("unknown") is null, "Tracks of each series: " + store.TracksOf("show"));
            for (var i = 0; i < 99; i++) store.RememberTracks($"series-{i}", full!);
            Assert(store.TracksOf("other") is null && store.TracksOf("show") == signs && store.TracksOf("series-98") == full, "The oldest choice was not the one forgotten");
            store.Prune(DateTimeOffset.UtcNow.AddDays(31));
            Assert(store.TracksOf("show") == signs, "Forgotten with the cache");
            return Task.CompletedTask;
        });
        await Test("Passages : l’épisode suivant proposé dans les 20 dernières secondes sans générique, compte à rebours en temps de lecture", () =>
        {
            SkipSegment intro = new(SkipKind.Intro, 0, 90), credits = new(SkipKind.Outro, 1380, 1500);
            Assert(PlaybackMarkers.Offer([intro], 30, 1500, hasNext: true) == intro, "The active passage first");
            Assert(PlaybackMarkers.Offer([], 1485, 1500, hasNext: true) == new SkipSegment(SkipKind.Outro, 1480, 1500), "Next episode not offered at the end");
            Assert(PlaybackMarkers.Offer([], 1485, 1500, hasNext: false) is null && PlaybackMarkers.Offer([], 1479, 1500, hasNext: true) is null
                && PlaybackMarkers.Offer([], 95, 100, hasNext: true) is null && PlaybackMarkers.Offer([], 0, 10, hasNext: true) is null, "Offered without a next episode, too early, or on a short clip");
            Assert(PlaybackMarkers.Offer([credits], 1400, 1500, hasNext: true) == credits, "The credits marker was not offered");
            Assert(PlaybackMarkers.CountdownEnd(1400, credits) == 1410 && PlaybackMarkers.CountdownEnd(1370, credits) == 1390, "Countdown counted from the wrong time");
            return Task.CompletedTask;
        });
        await Test("Passages : une scène après le générique, jusqu’au bout d’un épisode, n’est ni couverte ni coupée par le suivant", () =>
        {
            // Seen on Windows, 2026-12-26: the next episode's card over the scene 20 s before its end, the next one 10 s before.
            SkipPlanner Planned(params ChapterMark[] chapters)
            {
                var skips = new SkipPlanner { Next = new MediaItem { Id = "next", Type = "Episode" }, FileChapters = [.. chapters] };
                skips.Rebuild(1500); return skips;
            }
            bool Offers(SkipPlanner skips, double position) { skips.Offer(position, 1500, offering: true, autoNext: true); return skips.Active is not null; }
            var scene = Planned(new(0, "Part A"), new(1300, "Credits"), new(1400, "Post-Credits Scene"));
            Assert(Offers(scene, 1310) && !scene.ToNext && !scene.Counting && scene.Label(episode: true) == "Passer l’ending", "The credits are skipped to the scene");
            foreach (var position in new double[] { 1410, 1481, 1490, 1499 }) Assert(!Offers(scene, position) && scene.Due(position) is null, $"The scene is left alone at {position}");
            Assert(!Offers(Planned(new(0, "Part A"), new(1492, "Stinger")), 1485), "A short scene still to come is not cut either");
            var preview = Planned(new(0, "Part A"), new(1300, "Credits"), new(1400, "Post-Credits Scene"), new(1470, "Preview"));
            Assert(!Offers(preview, 1465) && Offers(preview, 1475) && preview.ToNext && preview.Counting, "Past the scene, the preview leads to the next episode");
            Assert(Offers(Planned(new(0, "Part A"), new(700, "Mid-Credits Scene"), new(760, "Part B")), 1485), "A scene long gone changes nothing at the end");
            return Task.CompletedTask;
        });
        await Test("Passages : l’offre, le compte à rebours et les intros sautées, communs à Windows et Mac", () =>
        {
            var skips = new SkipPlanner { Next = new MediaItem { Id = "next", Type = "Episode" } };
            skips.ServerSegments = [new(SkipKind.Intro, 45, 135)];
            skips.ServerChapters = [new(0, "Récap"), new(45, "Opening"), new(135, "Partie A"), new(1290, "Ending"), new(1380, "Preview")];
            skips.Rebuild(1410);
            Assert(skips.Segments.Select(s => s.Kind).SequenceEqual([SkipKind.Recap, SkipKind.Intro, SkipKind.Outro, SkipKind.Preview]), "Passages: " + string.Join(", ", skips.Segments));
            skips.FileChapters = [new(0, "Opening"), new(90, "Partie A")];
            Assert(skips.Chapters == skips.FileChapters, "The file's chapters come first");
            skips.Rebuild(1410);
            Assert(skips.Segments.Count == 1 && skips.Segments[0] == new SkipSegment(SkipKind.Intro, 45, 135), "A chapter guess over a server segment: " + string.Join(", ", skips.Segments));
            Assert(skips.AutoSkip(50, enabled: false) is null && skips.AutoSkip(50, enabled: true) == skips.Segments[0] && skips.AutoSkip(50, enabled: true) is null, "An opening is jumped over once, and only with the setting");
            Assert(skips.Offer(50, 1410, offering: true, autoNext: true) && skips.Label(episode: true) == "Passer l’opening" && !skips.Counting, "The opening is offered without a countdown");
            Assert(!skips.Offer(60, 1410, offering: true, autoNext: true), "The same passage is not offered again");
            Assert(skips.Offer(60, 1410, offering: false, autoNext: true) && skips.Active is null && skips.Label(episode: true) == "", "Nothing offered in the mini player");
            skips.Segments = [new(SkipKind.Outro, 1290, 1380), new(SkipKind.Preview, 1380, 1410)];
            Assert(skips.Offer(1300, 1410, offering: true, autoNext: true) && skips.ToNext && skips.Label(episode: true) == "Épisode suivant" && skips.CountdownEnd == 1310, "Credits then a preview lead to the next episode, with a countdown");
            Assert(skips.CountdownText(1302.5) == "Épisode suivant dans 8 s" && skips.CountdownDone(1302.5) == .25 && skips.CountdownDone(1290) == 0 && skips.Due(1309.5) is null && skips.Due(1310) == skips.Next && skips.CountdownEnd is null, "Countdown text or end");
            skips.Active = null; skips.Offer(1300, 1410, offering: true, autoNext: true);
            Assert(skips.SmallText(1302.5, episode: true) == "Épisode suivant · 8", "The small pill counts down: " + skips.SmallText(1302.5, episode: true));
            skips.Seeked(1311);
            Assert(skips.CountdownEnd == 1321 && skips.Due(1311.1) is null && skips.CountdownText(1311) == "Épisode suivant dans 10 s", "A seek forward during the countdown started the next episode");
            skips.Seeked(1305);
            Assert(skips.CountdownEnd == 1315 && skips.Due(1310) is null, "A seek back during the countdown did not start it over");
            skips.Seeked(1250); skips.Seeked(double.NaN);
            Assert(skips.CountdownEnd == 1315, "A seek out of the passage moved the countdown");
            Assert(skips.Offer(1250, 1410, offering: true, autoNext: true) && !skips.Counting, "Out of the passage, the countdown stops");
            var still = new SkipPlanner { Next = skips.Next, Segments = skips.Segments };
            still.Seeked(1300);
            Assert(still.CountdownEnd is null, "A seek with no countdown started one");
            skips.Active = null; skips.Offer(1300, 1410, offering: true, autoNext: true);
            Assert(skips.Cancel() == "Épisode suivant" && skips.Stay && !skips.Counting && skips.SmallText(1301, episode: true) == "Épisode suivant", "Cancelling stops the countdown");
            skips.Active = null; skips.Offer(1300, 1410, offering: true, autoNext: true);
            Assert(!skips.Counting && skips.CountdownText(1300) is null, "No countdown once the viewer stays on the episode");
            skips.Reset();
            Assert(skips.Next is null && !skips.Stay && skips.Segments.Count == 0 && skips.AutoSkipped.Count == 0 && skips.Active is null, "A new title starts clean");
            return Task.CompletedTask;
        });
        await Test("Passages : la pastille quelques secondes, puis seulement avec les commandes", () =>
        {
            var skips = new SkipPlanner { Next = new MediaItem { Id = "next", Type = "Episode" } };
            skips.Segments = [new(SkipKind.Intro, 45, 135), new(SkipKind.Outro, 1290, 1380), new(SkipKind.Preview, 1380, 1410)];
            Assert(!skips.Shows(10, controls: true, paused: false), "No passage, no pill");
            skips.Offer(45, 1410, offering: true, autoNext: true);
            Assert(skips.Shows(45, false, false) && skips.Shows(48.9, false, false), "Shown when the opening starts");
            Assert(!skips.Shows(49, false, false) && !skips.Shows(120, false, false), "Gone a few seconds into the opening");
            Assert(skips.Shows(120, controls: true, paused: false) && skips.Shows(120, controls: true, paused: true), "Back with the controls");
            Assert(!skips.Shows(46, controls: false, paused: true), "Paused, only with the controls");
            Assert(skips.Shows(47, false, false), "Going back to its start shows it again");
            skips.Offer(140, 1410, offering: true, autoNext: true);
            skips.Offer(100, 1410, offering: true, autoNext: true);
            Assert(skips.Shows(100, false, false) && !skips.Shows(104, false, false), "Landing in the middle of a passage shows it from there");
            skips.Offer(1300, 1410, offering: true, autoNext: true);
            Assert(skips.Counting && skips.Shows(1309, false, false), "The countdown stays shown");
            skips.Cancel();
            Assert(skips.Shows(1309, false, false) && skips.Shows(1370, false, false) && !skips.Shows(1370, false, paused: true) && skips.Shows(1370, true, true), "After « Annuler », the next episode stays shown without the controls (paused: with them)");
            skips.Active = null; skips.Offer(1300, 1410, offering: true, autoNext: true);
            Assert(!skips.Counting && skips.Shows(1350, false, false), "A member's « Annuler » heard before the credits: shown there without a countdown");
            skips.Segments = [new(SkipKind.Intro, 45, 135)]; skips.Active = null; skips.Offer(45, 1410, offering: true, autoNext: true);
            Assert(!skips.Shows(120, false, false), "Staying never keeps an opening's pill");
            skips.Reset();
            Assert(!skips.Shows(0, true, false) && double.IsNaN(skips.OfferedAt), "A new title starts clean");
            return Task.CompletedTask;
        });
        await Test("mpv : fin de fichier, échec, et fin sans sortie son sur Mac", () =>
        {
            Assert(MpvClient.Ending(0, 0, false) == (true, false) && MpvClient.Ending(2, 0, false) == (false, false), "End of file, or stopped");
            Assert(MpvClient.Ending(4, -13, true) == (false, true) && MpvClient.Ending(4, -14, false) == (false, true), "An error is a failure");
            Assert(MpvClient.Ending(4, -14, true) == (true, false), "Without a sound output, the picture played to its end (Mac)");
            return Task.CompletedTask;
        });
        await Test("Lecture : départ, saut en attente, rapport à Jellyfin, fin et titre vu partout", () =>
        {
            var hour = TimeSpan.FromHours(1).Ticks;
            MediaItem Film(long position, bool played = false) => new() { Id = "a", RunTimeTicks = hour, UserData = new() { PlaybackPositionTicks = position, Played = played } };
            Assert(PlaybackSession.StartAt(Film(TimeSpan.FromMinutes(20).Ticks), remember: true) == 1200, "Resumes where it was left");
            Assert(PlaybackSession.StartAt(Film(TimeSpan.FromMinutes(20).Ticks), remember: false) == 0, "Positions not remembered");
            Assert(PlaybackSession.StartAt(Film(TimeSpan.FromMinutes(56).Ticks), remember: true) == 0 && PlaybackSession.StartAt(Film(0, played: true), remember: true) == 0,
                "Nearly finished or watched: starts over");
            Assert(PlaybackSession.StartAt(Film(hour / 2, played: true), remember: true) == 1800 && Film(hour / 2, played: true).Resumable,
                "Watched before, left halfway again: Jellyfin 12 keeps it watched with the new position, and it resumes there");
            Assert(!Film(0, played: true).Resumable && !Film(TimeSpan.FromMinutes(56).Ticks, played: true).Resumable && !Film(0).Resumable, "Nothing to resume: watched, past 90 %, not started");
            var session = new PlaybackSession { Reported = true, Failure = "old" };
            session.Begin(Film(0), new MediaSource { Id = "s" }, "p", 30);
            Assert(session.Position == 30 && session.Duration == 3600 && !session.Reported && session.Failure is null, "A new playback starts clean, its length from Jellyfin");
            var now = DateTimeOffset.UtcNow; session.LastReport = now;
            session.Hold(600, now);
            Assert(session.Position == 600 && session.LastReport == DateTimeOffset.MinValue, "A seek moves at once and asks for a report");
            Assert(session.Settled(31, now + TimeSpan.FromMilliseconds(300)) == 600, "mpv's older position is not believed just after a seek");
            Assert(session.Settled(600.8, now + TimeSpan.FromMilliseconds(300)) == 600.8, "Caught up");
            Assert(session.Settled(31, now + PlaybackSession.SeekHold) == 31, "After the hold, mpv is right again");
            session.Paused = true;
            var report = session.Report(150, muted: true);
            Assert(report is { ItemId: "a", MediaSourceId: "s", PlaySessionId: "p", IsPaused: true, IsMuted: true, VolumeLevel: 100 } && report.PositionTicks == TimeSpan.FromSeconds(600).Ticks,
                "Report: item, source, session, position, pause, Jellyfin's volume scale");
            Assert(!session.Completes(loaded: true, ended: false) && session.Completes(loaded: true, ended: true) && !session.Completes(loaded: false, ended: true), "Stopped midway, ended, never loaded");
            session.Position = 3300;
            Assert(session.Completes(loaded: true, ended: false), "Stopped past 90 %: watched");
            var resume = new List<MediaItem> { Film(500), new() { Id = "b" } }; var next = new List<MediaItem> { Film(500) };
            var finished = Film(3300);
            PlaybackSession.MarkWatched(finished, resume.Concat(next).ToList(), resume, next);
            Assert(finished.UserData is { Played: true, PlaybackPositionTicks: 0 } && resume.Count == 1 && resume[0].Id == "b" && next.Count == 0, "Watched in every list, out of « Continuer à regarder » and « À suivre »");
            return Task.CompletedTask;
        });
        await Test("Aperçus de la barre : images trickplay de Jellyfin, case du moment visé, tuiles chargées une fois et peu gardées", async () =>
        {
            // As Jellyfin 12.1 answers for a film whose library extracts trickplay images.
            const string answer = """{"Id":"film","Chapters":[{"StartPositionTicks":0,"Name":"Début"}],"Trickplay":{"other":{"320":{"Width":320,"Height":180,"TileWidth":10,"TileHeight":10,"ThumbnailCount":4,"Interval":10000}},"src":{"160":{"Width":160,"Height":90,"TileWidth":10,"TileHeight":10,"ThumbnailCount":250,"Interval":10000},"320":{"Width":320,"Height":180,"TileWidth":10,"TileHeight":10,"ThumbnailCount":1000,"Interval":10000},"0":{"Width":0}}}}""";
            var fetched = new List<string>();
            using var client = new JellyfinClient(new Connection("http://nas:8096/", "user-1", "Alice", "token", "device-1"), new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                if (path == "/Items/film?userId=user-1") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) });
                fetched.Add(path);
                return Task.FromResult(path.Contains("/9.jpg") ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([(byte)path[^"?mediaSourceId=src".Length..][0]]) });
            }));
            var timeline = await client.TimelineAsync("film", "src");
            var set = timeline.Trickplay!;
            Assert(timeline.Chapters.Count == 1 && set.SourceId == "src" && set.Info.Width == 320 && set.TilePixelWidth == 3200, "The file played, the size above 240: " + set);
            Assert(set.TilePath(2) == "Videos/film/Trickplay/320/2.jpg?mediaSourceId=src", set.TilePath(2));
            Assert((await client.TimelineAsync("film")).Trickplay?.SourceId == "other" && TrickplaySet.Pick("x", null, null) is null && TrickplaySet.Pick("x", new Dictionary<string, Dictionary<string, TrickplayInfo>> { ["s"] = new() { ["0"] = new() } }, "s") is null, "First file without the one played; none without pictures");
            Assert(set.Cell(0) == new TrickplayCell(0, 0, 0, 320, 180) && set.Cell(125) == new TrickplayCell(0, 2 * 320, 1 * 180, 320, 180), "Cells: " + set.Cell(125));
            Assert(set.Cell(1005).Tile == 1 && set.Cell(1005) is { X: 0, Y: 0 } && set.Cell(99_999).Tile == 9 && set.Cell(99_999) is { X: 9 * 320, Y: 9 * 180 } && set.Cell(-3).Tile == 0 && set.Cell(double.NaN).Tile == 0, "Next tiles, the last thumbnail at most");

            var decoded = 0; var loaded = 0;
            using var tiles = new TrickplayTiles<byte[]>(set, (tile, ct) => client.TrickplayTileAsync(set, tile, ct), bytes => { Interlocked.Increment(ref decoded); return bytes; }, keep: 2);
            tiles.Loaded += () => Interlocked.Increment(ref loaded);
            async Task<(byte[] Picture, TrickplayCell Cell)?> Wait(double seconds) { for (var i = 0; i < 100; i++) { if (tiles.At(seconds) is { } hit) return hit; await Task.Delay(10); } return null; }
            Assert(tiles.At(5) is null && tiles.At(6) is null, "Asked for, not there yet");
            Assert(await Wait(5) is { } first && first.Cell.Tile == 0 && fetched.Count(x => x.Contains("/0.jpg")) == 1, "One request for a tile pointed at twice");
            await Wait(1005); await Wait(2005);
            Assert(await Wait(5) is not null && fetched.Count(x => x.Contains("/0.jpg")) == 2 && decoded == 4 && loaded == 4, "Two tiles kept: the oldest fetched again: " + string.Join(",", fetched));
            Assert(await Wait(9 * 1000 + 5) is null && fetched.Count(x => x.Contains("/9.jpg")) == 1, "A missing tile is asked for once: " + string.Join(",", fetched));
        });
    }

    /// <summary>
    /// <paramref name="notches"/> notches of 108 px, one every <paramref name="gap"/> s, as the Windows wheel steps a
    /// list (each between two frames, as WPF delivers it), drawn at <paramref name="fps"/>: the list's place at each frame
    /// until it stands still, and the frame before which each notch came.
    /// </summary>
    private static (List<double> Positions, List<int> Notches) Wheel(int fps, double gap, int notches)
    {
        var motion = new ScrollMotion(); var positions = new List<double> { 0 }; var at = new List<int>();
        var given = 0;
        for (var frame = 1; frame < fps * 30; frame++)
        {
            while (given < notches && given * gap <= (frame - 1d) / fps + 1e-9) { motion.Add(108, 100_000); at.Add(frame); given++; }
            positions.Add(motion.Step(1d / fps, 100_000));
            if (given == notches && !motion.Moving) break;
        }
        return (positions, at);
    }
}
