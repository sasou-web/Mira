using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Mira.Core;
using static TestSupport;

/// <summary>A subtitle file added to the title playing, or deleted, while it plays (NewSubtitles): the cases shared with the iPhone, and what Jellyfin's socket says of it.</summary>
internal static partial class NewSubtitlesTests
{
    [GeneratedRegex(@"^(\d+) (Video|Audio|Subtitle)(?: ([a-z]{3})(!)?)?(?: \*(.+))?$")]
    private static partial Regex Line();
    private static MediaStream Stream(JsonNode? line)
    {
        var said = Line().Match(line!.GetValue<string>());
        if (!said.Success) throw new Exception("Not a track: " + line);
        string? Part(int group) => said.Groups[group].Success ? said.Groups[group].Value : null;
        return new MediaStream
        {
            Index = int.Parse(said.Groups[1].Value, CultureInfo.InvariantCulture), Type = said.Groups[2].Value, Language = Part(3), IsForced = Part(4) is not null,
            IsExternal = Part(5) is not null, Path = Part(5), Codec = said.Groups[2].Value == "Subtitle" ? "subrip" : null, IsTextSubtitleStream = said.Groups[2].Value == "Subtitle"
        };
    }
    private static List<MediaStream> Streams(JsonNode? lines) => [.. lines!.AsArray().Select(Stream)];

    public static async Task RunAsync(TestRun run)
    {
        await run.Test("Sous-titres ajoutés pendant la lecture : ce qui change, et celui qui s’affiche tout seul (tests/fixtures/subtitle-news.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "subtitle-news.json")))!;
            var changes = fixture["changes"]!.AsArray(); var itself = fixture["byItself"]!.AsArray();
            Assert(changes.Count > 5 && itself.Count > 9, "The shared cases");
            foreach (var row in changes)
            {
                var name = row!["name"]!.GetValue<string>(); var (before, now) = (Streams(row["before"]), Streams(row["now"]));
                var change = NewSubtitles.Between(before, now);
                if (row["added"] is null) { Assert(change is null, $"{name}: {change}"); continue; }
                Assert(change is not null && change.Added.Select(s => s.Index).SequenceEqual(row["added"]!.AsArray().Select(x => x!.GetValue<int>())) && change.Gone.SequenceEqual(row["gone"]!.AsArray().Select(x => x!.GetValue<string>())),
                    $"{name}: {string.Join(", ", change?.Added.Select(s => s.Path) ?? [])} / {string.Join(", ", change?.Gone ?? [])}");
                foreach (var pair in row["moved"]!.AsArray())
                    Assert(BesideSubtitles.IndexNow(before, now, pair![0]!.GetValue<int>()) == pair[1]?.GetValue<int>(), $"{name}: {pair[0]} is {BesideSubtitles.IndexNow(before, now, pair[0]!.GetValue<int>())}");
            }
            foreach (var row in itself)
            {
                var name = row!["name"]!.GetValue<string>(); var now = Streams(row["now"]);
                var added = row["added"]!.AsArray().Select(x => now.Single(s => s.Index == x!.GetValue<int>())).ToList();
                var memory = row["memory"] is { } kept ? new TrackMemory(kept["audio"]?.GetValue<string>(), null, kept["subtitles"]!.GetValue<bool>(), kept["subtitle"]?.GetValue<string>(), null, false) : null;
                var found = NewSubtitles.ByItself(new MediaSource { Id = "source-1", MediaStreams = now }, added, now.Single(s => s.Index == row["audio"]!.GetValue<int>()).Language,
                    row.AsObject().ContainsKey("shown"), row["shown"]?.GetValue<string>(), memory, row["order"]!.GetValue<string>());
                Assert(found?.Index == row["expected"]?.GetValue<int>(), $"{name}: {found?.Path ?? "none"}");
            }
            return Task.CompletedTask;
        });
        await run.Test("Sous-titres ajoutés pendant la lecture : la ligne sur la vidéo, et les fichiers qu’on peut déposer sur le lecteur", () =>
        {
            var source = new MediaSource { Id = "source-1" };
            MediaStream File(int index, string? language, string codec = "subrip", string? title = null) => new() { Index = index, Type = "Subtitle", Language = language, Codec = codec, Title = title, IsExternal = true, Path = $"/m/{index}.srt" };
            Assert(NewSubtitles.Said(source, [File(0, "fre")]) == L("Nouveaux sous-titres : Français · SRT", "New subtitles: French · SRT"), NewSubtitles.Said(source, [File(0, "fre")]));
            Assert(NewSubtitles.Said(source, [File(0, "fre"), File(1, "eng", "ass"), File(2, "eng")]) == L("Nouveaux sous-titres : Français, Anglais", "New subtitles: French, English"), NewSubtitles.Said(source, [File(0, "fre"), File(1, "eng", "ass"), File(2, "eng")]));
            Assert(NewSubtitles.Dropped(["/tmp/Film.fr.SRT", "/tmp/Film.mkv", "/tmp/a folder", "/tmp/Film.ass", "/tmp/notes.txt"]).SequenceEqual(["/tmp/Film.fr.SRT", "/tmp/Film.ass"]) && NewSubtitles.Dropped(null).Count == 0, "Subtitle files only");
            return Task.CompletedTask;
        });
        await run.Test("Sous-titres ajoutés pendant la lecture : celui d’un autre arrivé pendant l’envoi du sien est pris aussi, et jamais pour le sien", () =>
        {
            const string english = "/m/Film.en.srt", mine = "/m/Film.fre.srt", theirs = "/m/Film.es.srt";
            var before = Streams(new JsonArray("0 Subtitle eng *" + english, "1 Video", "2 Audio jpn"));
            var now = Streams(new JsonArray("0 Subtitle eng *" + english, "1 Subtitle spa *" + theirs, "2 Subtitle fre *" + mine, "3 Video", "4 Audio jpn"));
            var session = new PlaybackSession();
            NewSubtitles.Change? Left() => NewSubtitles.Between(session.SubtitleFiles, session.Source!.MediaStreams, now);
            session.Begin(new MediaItem { Id = "film" }, new MediaSource { Id = "source-1", MediaStreams = before }, "play-1", 0);
            // Its own sent and listed: the tracks take their new numbers, theirs with them.
            session.Took(mine); session.Renumbered(now);
            Assert(Left() is { Gone.Count: 0 } left && left.Added.Select(s => s.Path).SequenceEqual([theirs]), "Theirs is still to take");
            session.Took(theirs); Assert(Left() is null, "Both are there");
            // Its own deleted here while theirs goes too: only theirs is left to take out.
            session.Lost(mine); now = before; session.Renumbered(now);
            Assert(Left() is { Added.Count: 0 } gone && gone.Gone.SequenceEqual([theirs]), "Theirs is still to take out");
            session.Reopened(new MediaSource { Id = "source-1", MediaStreams = now }, "play-2", "Transcode"); Assert(Left() is null, "Another stream comes with every file of now");

            now = Streams(new JsonArray("0 Subtitle spa *" + theirs, "1 Subtitle fra *" + mine, "2 Subtitle fre */m/Film.fre.ass", "3 Video", "4 Audio jpn"));
            Assert(JellyfinSubtitles.Arrived([], now, "fre", "srt")?.Path == mine, "Its own, by its language and format: " + JellyfinSubtitles.Arrived([], now, "fre", "srt")?.Path);
            Assert(JellyfinSubtitles.Arrived([], now[..1], "fre", "srt") is null && JellyfinSubtitles.Arrived([], now[2..], "fre", "srt") is null, "Someone else's alone is not it: still waited for");
            Assert(JellyfinSubtitles.Arrived([], now, "fre")?.Path == mine && JellyfinSubtitles.Arrived([], now[..1], "fre")?.Path == theirs, "Found by the search: its language first, whatever Jellyfin names it otherwise");
            Assert(JellyfinSubtitles.CanBe(now[1] with { Language = null }, "fre", "SRT"), "A language Jellyfin does not say");
            return Task.CompletedTask;
        });
        await run.Test("Écoute de Jellyfin : les titres relus sont dits par leurs identifiants, un message sans liste n’en dit aucun", async () =>
        {
            using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
            using var server = new HttpListener(); server.Prefixes.Add($"http://127.0.0.1:{port}/"); server.Start();
            var serving = Task.Run(async () =>
            {
                var socket = (await (await server.GetContextAsync()).AcceptWebSocketAsync(null)).WebSocket;
                foreach (var data in new[] { """{"ItemsUpdated":["film-1","film-2"],"ItemsAdded":["film-3"]}""", "{}", """{"ItemsUpdated":[]}""", """{"ItemsUpdated":null}""", """{"ItemsUpdated":["film-4"]}""" })
                    await socket.SendAsync(Encoding.UTF8.GetBytes($"{{\"MessageType\":\"LibraryChanged\",\"Data\":{data}}}"), System.Net.WebSockets.WebSocketMessageType.Text, true, default);
                await Task.Delay(500);
            });
            using var client = new JellyfinClient(new Connection($"http://127.0.0.1:{port}/", "user-1", "Alice", "token", "device-1"));
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10)); var heard = new List<string>(); var library = 0;
            var listening = client.ListenAsync(() => { }, stop.Token, library: () => library++, titles: ids => { heard.Add(string.Join("+", ids)); if (ids.Contains("film-4")) stop.Cancel(); });
            try { await listening; } catch (OperationCanceledException) { }
            await serving.WaitAsync(TimeSpan.FromSeconds(5)); server.Stop();
            Assert(heard.SequenceEqual(["film-1+film-2", "film-4"]) && library == 5, $"Heard: {string.Join(", ", heard)}; library {library}");
        });
    }
}
