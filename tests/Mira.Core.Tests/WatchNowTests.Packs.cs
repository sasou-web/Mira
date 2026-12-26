using System.IO;
using System.Net.Http;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Jellyfin;
using static TestSupport;

/// <summary>
/// « Play » on one episode of a pack under way: that episode first, the rest of the pack after it, whoever watches, closes,
/// or restarts Mira meanwhile.
/// </summary>
internal static partial class WatchNowTests
{
    private const string First = "00000000000000000000000000000001", Second = "00000000000000000000000000000002";

    /// <summary>A season of three episodes (64 MB each, pieces of 4 MB: E01 0-15, E02 16-31, E03 32-47), its subtitles with it.</summary>
    private static FakeTorrent Season() => new()
    {
        Files = [("Show.S01/Show.S01E01.mkv", 64 * Mb), ("Show.S01/Show.S01E02.mkv", 64 * Mb), ("Show.S01/Show.S01E03.mkv", 64 * Mb), ("Show.S01/Show.S01E02.srt", 40_000)],
        PieceSize = 4 * Mb, Speed = 40 * Mb, Counted = true, Category = QBittorrentSettings.Category,
    };

    private static LiveWork Episode(string id, string hash, int episode, bool underWay = true, string name = "Show.S01.1080p.WEB-DL") =>
        new(id, [new($"magnet:?xt=urn:btih:{hash}&dn={name}", name, 192 * Mb, 0, "")], 1, episode, null, null, null, Download: underWay ? hash : null);

    /// <summary>The PC of Jellyfin of a test: its qBittorrent, its TorLink (what it was told), its agent, stepped second by second.</summary>
    private sealed class Pc : IDisposable
    {
        public DateTimeOffset Now = DateTimeOffset.Parse("2026-12-21T21:00:00Z");
        public FakeQBittorrent Qb { get; } = new();
        public List<string> TorLink { get; } = [];
        public Queue<LiveAgentWork> Work { get; } = new();
        /// <summary>The « Watch now » someone still reads.</summary>
        public List<string> Read { get; } = [];
        public LiveAgent Agent { get; private set; }
        /// <summary>The downloads placed before that Mira is told to sort again.</summary>
        public List<string> Again { get; } = [];
        /// <summary>What TorLink had of a download when it paused it, in percent (all its API says).</summary>
        public int Had { get; set; }
        private readonly QBittorrentClient _client;
        private readonly string? _ledger;

        public Pc(string? ledger = null) { _ledger = ledger; _client = new QBittorrentClient(18411, "secret", Qb); Agent = Start(); }

        /// <summary>Mira closed or crashed, then started again: only what is on disk is left of the « Watch now ».</summary>
        public void Restart() { Read.Clear(); TorLink.Clear(); Agent = Start(); }

        /// <summary>Mira closed as usual.</summary>
        public Task<bool> CloseAsync() => LiveAgent.CloseAsync(_client, [], Agent, TimeSpan.FromSeconds(2));

        private LiveAgent Start() => new(_ => Task.FromResult<QBittorrentClient?>(_client),
            (_, _) => Task.FromResult<LiveAgentWork?>(Work.Count > 0 ? Work.Dequeue() : new([], [], [.. Read], 1)), () => "/data/downloads", () => Now, _ => 100_000 * Mb,
            handover: (hash, _) => { TorLink.Add("pause " + hash[..1]); return Task.FromResult<LiveHandover?>(new(true, null, Had)); },
            handedBack: (hash, keep, _) => { TorLink.Add((keep ? "delete " : "resume ") + hash[..1]); return Task.CompletedTask; }, ledger: new LiveLedger(_ledger), again: Again.Add);

        /// <summary>Its link pasted again, these files chosen (null: all).</summary>
        public Task WantAsync(string hash, int[]? files) => Agent.WantAsync(_client, hash, files, CancellationToken.None);
        public async Task StepAsync(int seconds = 1) { Now += TimeSpan.FromSeconds(seconds); await Agent.StepAsync(CancellationToken.None); }
        public Task AskAsync(LiveWork work) { Read.Add(work.Id); Work.Enqueue(new([work], [], [.. Read], 1)); return StepAsync(); }
        public Task OrderAsync(string id, string action) { Work.Enqueue(new([], [new(id, action)], [.. Read], 1)); return StepAsync(); }
        public LiveState State(string id) => Agent.Reports.Single(x => x.State.Id == id).State;
        public void Dispose() => _client.Dispose();
    }

    private sealed class Watch(WatchNowTarget target) : ILiveWatch
    {
        public WatchNowTarget Target { get; } = target;
        public bool Playing { get; set; }
        public bool Ended { get; set; }
        public bool Over { get; set; }
    }

    /// <summary>Runs <paramref name="closing"/> as a window does: one thread, each « await » comes back to it.</summary>
    private static T OnWindowThread<T>(Func<Task<T>> closing)
    {
        var posted = new System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Call, object? State)>();
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new WindowContext(posted));
        try
        {
            var task = closing();
            task.ContinueWith(_ => posted.CompleteAdding(), TaskScheduler.Default);
            foreach (var (call, state) in posted.GetConsumingEnumerable()) call(state);
            return task.GetAwaiter().GetResult();
        }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
    }

    private sealed class WindowContext(System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback, object?)> posted) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { try { posted.Add((d, state)); } catch (InvalidOperationException) { } }
    }

    private static string Skipped(FakeTorrent torrent) => string.Join(",", torrent.Skipped.Order());

    private static async Task PacksAsync(TestRun run)
    {
        var Test = run.Test;
        var pack = new string('a', 40);

        await Test("Lire un téléchargement en cours : l'épisode d'un pack d'abord, puis tout le reste du pack", async () =>
        {
            using var pc = new Pc();
            await pc.AskAsync(Episode(First, pack, 2));
            var show = pc.Qb.Torrents[pack] = Season();
            (show.Sequential, show.FirstLast) = (true, true);
            show.Priorities[2] = 6;
            await pc.StepAsync();
            Assert(Skipped(show) == "0,2", "The other episodes wait while this one arrives: " + Skipped(show));
            // Putting them aside lost « first and last pieces first »: without its end, the episode only plays once all of it is there.
            await pc.StepAsync();
            Assert(show is { Ends: true, FirstLast: true, Sequential: true }, "Its end first too, asked again");
            pc.Qb.Arrive(pack, 16, 6); pc.Qb.Arrive(pack, 30, 2);
            await pc.StepAsync();
            Assert(pc.State(First).Phase == LivePhase.Ready && pc.TorLink.SequenceEqual(["pause a", "delete a"]), "Plays, TorLink's copy gone: " + string.Join(", ", pc.TorLink));
            Assert(Skipped(show) == "0,2", "Still waiting");
            pc.Qb.Arrive(pack, 16, 16);
            await pc.StepAsync();
            Assert(pc.State(First).Phase == LivePhase.Done, "The episode is all there");
            Assert(Skipped(show) == "" && show.Priorities[2] == 6, $"The rest of the season downloads, as it was asked: skipped {Skipped(show)}");
            await pc.StepAsync();
            Assert(!show.Sequential && pc.Qb.Deleted.Count == 0, "A plain download again");
        });

        await Test("Lire un téléchargement en cours : un morceau à moitié reçu des épisodes mis de côté n'arrête plus qBittorrent quand ils reprennent", async () =>
        {
            var folder = Directory.CreateTempSubdirectory("mira-parts-").FullName;
            try
            {
                var parts = Path.Combine(folder, $".{pack}.parts");
                // Its header, one whole piece, then the first 64 KB of another one.
                byte[] Half() { var bytes = new byte[1024 + 4 * Mb + (64 << 10)]; Array.Fill(bytes, (byte)7); return bytes; }
                async Task<FakeTorrent> CheckAsync(Pc pc, FakeTorrent show, Func<Task> again)
                {
                    await File.WriteAllBytesAsync(parts, Half());
                    await again();
                    var bytes = await File.ReadAllBytesAsync(parts);
                    Assert(show.State != "error" && bytes.Length == 1024 + 8 * Mb && bytes.AsSpan(0, Half().Length).SequenceEqual(Half()), $"{show.State}, {bytes.Length} bytes");
                    return show;
                }
                foreach (var closed in new[] { false, true })
                {
                    using var pc = new Pc();
                    pc.Qb.Folder = folder;
                    await pc.AskAsync(Episode(First, pack, 2));
                    var show = pc.Qb.Torrents[pack] = Season();
                    await pc.StepAsync();
                    if (!closed) pc.Qb.Arrive(pack, 16, 16);
                    await CheckAsync(pc, show, async () => { if (closed) Assert(await pc.CloseAsync(), "Closed in time"); else await pc.StepAsync(); });
                    Assert(Skipped(show) == "", "The others wanted again: " + Skipped(show));
                }

                // An episode left out until someone watches it.
                using var other = new Pc();
                other.Qb.Folder = folder;
                var left = other.Qb.Torrents[pack] = Season();
                left.Skipped.AddRange([1, 2]);
                await CheckAsync(other, left, () => other.AskAsync(Episode(First, pack, 2, underWay: false)));
                Assert(!left.Skipped.Contains(1), "Watched: " + Skipped(left));

                // Held by another program: wanted again all the same.
                using (var held = new Pc())
                {
                    held.Qb.Folder = folder;
                    var show = held.Qb.Torrents[pack] = Season();
                    show.Skipped.Add(1);
                    await File.WriteAllBytesAsync(parts, Half());
                    using (new FileStream(parts, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) await held.AskAsync(Episode(First, pack, 2, underWay: false));
                    Assert(!show.Skipped.Contains(1) && new FileInfo(parts).Length == Half().Length, "Wanted, the file left alone: " + Skipped(show));
                }

                // Whole already, or its header alone: left as it is.
                foreach (var length in new long[] { 0, 1024, 1024 + 4 * Mb })
                {
                    await File.WriteAllBytesAsync(parts, new byte[length]);
                    QBittorrentClient.FillParts(parts, 49, 4 * Mb);
                    Assert(new FileInfo(parts).Length == length, $"{length} changed");
                }
            }
            finally { Directory.Delete(folder, recursive: true); }
        });

        await Test("Lire un téléchargement en cours : l'épisode suivant d'un pack arrive dans l'ordre lui aussi, sa fin déjà là ou non", async () =>
        {
            foreach (var ended in new[] { false, true })
            {
                using var pc = new Pc();
                var show = pc.Qb.Torrents[pack] = Season();
                show.Skipped.AddRange([1, 2]);
                pc.Qb.Arrive(pack, 0, 16);
                if (ended) pc.Qb.Arrive(pack, 28, 4);
                await pc.AskAsync(Episode(First, pack, 2, underWay: false));
                Assert(!show.Skipped.Contains(1), "Wanted: " + Skipped(show));
                await pc.StepAsync();
                Assert(show is { InOrder: true, Sequential: true, Ends: true, FirstLast: true }, $"In order, its end first: {show.InOrder}, {show.Ends}");
            }
        });

        await Test("Lire un téléchargement en cours : la fin d'un épisode redemandée quand le début avance sans elle (disque occupé), pas à chaque lecture", async () =>
        {
            using var pc = new Pc();
            await pc.AskAsync(Episode(First, pack, 2));
            var show = pc.Qb.Torrents[pack] = Season();
            (show.Sequential, show.FirstLast, pc.Qb.Slow) = (true, true, true);
            await pc.StepAsync(); await pc.StepAsync();
            Assert(!show.Ends, "Asked too early");
            pc.Qb.Slow = false;
            await pc.StepAsync(12);
            Assert(!show.Ends, "Nothing says so yet");
            pc.Qb.Arrive(pack, 16, 6);
            await pc.StepAsync();
            Assert(show is { Ends: true, FirstLast: true }, "The start is there, its end isn't: asked again");
            show.Ends = false;
            await pc.StepAsync(5);
            Assert(!show.Ends, "Not at each step");
            await pc.StepAsync(5);
            Assert(show.Ends && pc.State(First).Phase == LivePhase.Loading, "10 s later");
        });

        await Test("Lire un téléchargement en cours : l'épisode d'un pack fermé en route, tout le pack continue ; annulé, un pack déjà là aussi", async () =>
        {
            using var pc = new Pc();
            await pc.AskAsync(Episode(First, pack, 2));
            var show = pc.Qb.Torrents[pack] = Season();
            await pc.StepAsync();
            pc.Qb.Arrive(pack, 16, 6); pc.Qb.Arrive(pack, 30, 2);
            await pc.StepAsync();
            Assert(pc.State(First).Phase == LivePhase.Ready && Skipped(show) == "0,2", "Plays: " + pc.State(First));
            await pc.OrderAsync(First, "keep");
            Assert(Skipped(show) == "" && pc.Qb.Deleted.Count == 0, "Closed on the way: the season downloads on: skipped " + Skipped(show));

            // « Cancel » as it becomes ready, before the player shows: TorLink's copy is gone already, the season isn't thrown away.
            var late = new string('c', 40); const string third = "00000000000000000000000000000003";
            await pc.AskAsync(Episode(third, late, 2));
            var ready = pc.Qb.Torrents[late] = Season();
            await pc.StepAsync();
            pc.Qb.Arrive(late, 16, 6); pc.Qb.Arrive(late, 30, 2);
            await pc.StepAsync();
            await pc.OrderAsync(third, "stop");
            Assert(pc.State(third) is { Phase: LivePhase.Failed, Failure: LiveFailure.Cancelled } && pc.Qb.Deleted.Count == 0 && Skipped(ready) == "", "Cancelled at the last second: the season downloads on");
            // « Stop and delete », once it was watched: all of it goes.
            await pc.AskAsync(Episode(First, new string('d', 40), 2));
            pc.Qb.Torrents[new string('d', 40)] = Season();
            await pc.StepAsync();
            pc.Qb.Arrive(new string('d', 40), 16, 6); pc.Qb.Arrive(new string('d', 40), 30, 2);
            await pc.StepAsync();
            await pc.StepAsync(30);
            await pc.OrderAsync(First, "stop");
            Assert(pc.Qb.Deleted.SequenceEqual([new string('d', 40)]), "Stop and delete");
            pc.Qb.Deleted.Clear();

            // Already in qBittorrent before « Play »: in the torrent's order, E01 would come first and E02 never start.
            var there = new string('b', 40);
            var other = pc.Qb.Torrents[there] = Season();
            await pc.AskAsync(Episode(Second, there, 2));
            Assert(Skipped(other) == "0,2", "Already there: the others wait too: " + Skipped(other));
            await pc.OrderAsync(Second, "stop");
            Assert(Skipped(other) == "" && pc.Qb.Deleted.Count == 0, "Cancelled: as it was before");
        });

        await Test("Lire un téléchargement en cours : un deuxième épisode du même pack se lit aussi", async () =>
        {
            using var pc = new Pc();
            await pc.AskAsync(Episode(First, pack, 1));
            var show = pc.Qb.Torrents[pack] = Season();
            await pc.StepAsync();
            pc.Qb.Arrive(pack, 0, 6); pc.Qb.Arrive(pack, 14, 2);
            await pc.StepAsync();
            await pc.OrderAsync(First, "keep");
            await pc.AskAsync(Episode(Second, pack, 3));
            await pc.StepAsync();
            Assert(Skipped(show) == "0,1", "The third one now: " + Skipped(show));
            pc.Qb.Arrive(pack, 32, 16);
            await pc.StepAsync();
            await pc.StepAsync();
            Assert(pc.State(Second).Phase == LivePhase.Done && Skipped(show) == "" && pc.Qb.Deleted.Count == 0, "Then the rest: " + pc.State(Second));

            // A « Watch now » of an episode the library lacks takes only it from a season's pack; another one asked later is wanted too.
            var season = new string('b', 40);
            const string third = "00000000000000000000000000000003", fourth = "00000000000000000000000000000004";
            await pc.AskAsync(Episode(third, season, 1, underWay: false));
            var lone = pc.Qb.Torrents[season] = Season();
            await pc.StepAsync();
            pc.Qb.Arrive(season, 0, 16);
            await pc.StepAsync();
            await pc.StepAsync();
            Assert(pc.State(third).Phase == LivePhase.Done && Skipped(lone) == "1,2", "Only the episode asked: " + Skipped(lone));
            lone.State = "stoppedDL";
            pc.Read.Remove(third);
            await pc.StepAsync(60);
            await pc.AskAsync(Episode(fourth, season, 2, underWay: false));
            await pc.StepAsync();
            Assert(Skipped(lone) == "2" && lone.State == "downloading", $"The second one now, its download started again: skipped {Skipped(lone)}, {lone.State}");
            // Stopped as finished at the very moment it was asked: qBittorrent said so only afterwards, and nobody ever sent it.
            lone.State = "stoppedDL";
            await pc.StepAsync();
            Assert(lone.State == "downloading", "Stopped on its way: started again");
            await pc.OrderAsync(fourth, "stop");
            Assert(Skipped(lone) == "1,2", "Given up: as it was, skipped " + Skipped(lone));
            // Paused by hand a moment before « Play »: the same, and paused again once given up.
            var held = pc.Qb.Torrents[new string('c', 40)] = Season();
            await pc.AskAsync(Episode("00000000000000000000000000000005", new string('c', 40), 2));
            held.State = "stoppedDL";
            await pc.StepAsync();
            Assert(held.State == "downloading", "Paused on its way: started");
            await pc.OrderAsync("00000000000000000000000000000005", "stop");
            Assert(held.State == "stoppedDL" && Skipped(held) == "" && pc.Qb.Deleted.Count == 0, $"As it was: {held.State}, skipped {Skipped(held)}");
        });

        await Test("Lire un téléchargement en cours : « Arrêter et supprimer » supprime toujours, déjà dans qBittorrent ou lu une deuxième fois", async () =>
        {
            // TorLink's: played, closed, a minute passes; played again later, then « Stop and delete ».
            using var pc = new Pc();
            await pc.AskAsync(Episode(First, pack, 2));
            var show = pc.Qb.Torrents[pack] = Season();
            await pc.StepAsync();
            pc.Qb.Arrive(pack, 16, 6); pc.Qb.Arrive(pack, 30, 2);
            await pc.StepAsync();
            await pc.OrderAsync(First, "keep");
            pc.Read.Clear();
            await pc.StepAsync(60);
            await pc.AskAsync(Episode(Second, pack, 2));
            await pc.StepAsync();
            Assert(pc.State(Second).Phase == LivePhase.Ready && pc.Qb.Deleted.Count == 0, "Played again: " + pc.State(Second));
            await pc.OrderAsync(Second, "delete");
            Assert(pc.Qb.Deleted.SequenceEqual([pack]) && pc.State(Second) is { Phase: LivePhase.Failed, Failure: LiveFailure.Cancelled }, "The second time too: " + pc.State(Second));
            await pc.StepAsync();
            Assert(!pc.Agent.Unfinished(pack) && !pc.Agent.Busy, "Nothing left of it");

            // In qBittorrent before « Play » (a pasted link, a private site's).
            var there = new string('b', 40); const string third = "00000000000000000000000000000003";
            pc.Qb.Torrents[there] = Season();
            await pc.AskAsync(Episode(third, there, 2));
            pc.Qb.Arrive(there, 16, 6); pc.Qb.Arrive(there, 30, 2);
            await pc.StepAsync();
            await pc.OrderAsync(third, "delete");
            Assert(pc.Qb.Deleted.SequenceEqual([pack, there]), "There before: deleted too, " + string.Join(", ", pc.Qb.Deleted));

            // Someone else watches it: theirs stays, and the last one decides.
            var both = new string('c', 40); const string fourth = "00000000000000000000000000000004", fifth = "00000000000000000000000000000005";
            pc.Qb.Torrents[both] = Season();
            await pc.AskAsync(Episode(fourth, both, 1));
            await pc.AskAsync(Episode(fifth, both, 2));
            await pc.OrderAsync(fourth, "delete");
            Assert(pc.Qb.Deleted.Count == 2 && pc.State(fifth).Phase != LivePhase.Failed, "Watched by someone else: left");
            await pc.OrderAsync(fifth, "delete");
            Assert(pc.Qb.Deleted.SequenceEqual([pack, there, both]), "The last one deletes it");

            // Finished without this episode (left out of it): only the episode goes, the rest is in the library and shared.
            var done = new string('d', 40); const string sixth = "00000000000000000000000000000006";
            var partial = pc.Qb.Torrents[done] = Season();
            partial.Skipped.Add(1); pc.Qb.Arrive(done, 0, 16); pc.Qb.Arrive(done, 32, 17);
            partial.State = "stalledUP";
            await pc.AskAsync(Episode(sixth, done, 2));
            Assert(Skipped(partial) == "", "Wanted now: " + Skipped(partial));
            await pc.OrderAsync(sixth, "delete");
            Assert(pc.Qb.Deleted.Count == 3 && Skipped(partial) == "1", $"Only the episode: {pc.Qb.Deleted.Count} deleted, skipped {Skipped(partial)}");

            // TorLink didn't answer yet that its copy goes: it goes too, never taken up again.
            using var late = new Pc();
            await late.AskAsync(Episode(First, pack, 2));
            late.Qb.Torrents[pack] = Season();
            await late.StepAsync();
            await late.OrderAsync(First, "delete");
            Assert(late.Qb.Deleted.SequenceEqual([pack]) && late.TorLink.SequenceEqual(["pause a", "delete a"]), "TorLink's copy too: " + string.Join(", ", late.TorLink));
        });

        await Test("Lire un téléchargement en cours : « Annuler » sur un titre déjà lu le laisse se télécharger ; l'ordre « delete » passe par le relais", async () =>
        {
            var now = DateTimeOffset.Parse("2026-12-25T12:00:00Z");
            LiveState At(LivePhase phase) => new(First, phase, 0, null, 0, 0, 0, 0, null, null, 1, 1, null);
            Assert(!WatchNow.HasPlayed(0, null) && !WatchNow.HasPlayed(0, At(LivePhase.Loading)) && !WatchNow.HasPlayed(0, At(LivePhase.Slow)), "Never played: given up");
            Assert(WatchNow.HasPlayed(1, At(LivePhase.Loading)) && WatchNow.HasPlayed(0, At(LivePhase.Stalled)), "Closed once, or its source silent since: it downloads on");

            var relay = new TorLinkRelay(() => now);
            const string me = "0123456789abcdef0123456789abcdef";
            LiveRelease Film(char hash) => new($"magnet:?xt=urn:btih:{new string(hash, 40)}&dn=Film", "Film.2024.1080p", 1, 9, "yts");
            relay.LiveExchange("pc-1", new LiveAgentReport([]));
            var (id, _) = relay.LiveStartReleases(me, true, [Film('a')], null, null, null, null);
            relay.LiveExchange("pc-1", new LiveAgentReport([]));
            relay.LiveExchange("pc-1", new LiveAgentReport([new(At(LivePhase.Ready) with { Id = id! }, null, 0, 0, null)]));
            Assert(relay.LiveOrder(id!, me, false, "delete") == true, "Taken");
            Assert(relay.LiveExchange("pc-1", new LiveAgentReport([])).Controls is [{ Action: "stop" }], "A Mira older than the order: told to stop, as before");
            var (other, _) = relay.LiveStartReleases(me, true, [Film('b')], null, null, null, null);
            relay.LiveExchange("pc-1", new LiveAgentReport([], Deletes: true));
            relay.LiveExchange("pc-1", new LiveAgentReport([new(At(LivePhase.Ready) with { Id = other! }, null, 0, 0, null)], Deletes: true));
            Assert(relay.LiveOrder(other!, me, false, "delete") == true, "Taken");
            // Cancelled, then « Play » at once: a new one, not the one that is stopping (it closed by itself a second later).
            var (again, _) = relay.LiveStartReleases(me, true, [Film('b')], null, null, null, null);
            Assert(again is not null && again != other, "Asked again: a new one");
            var told = relay.LiveExchange("pc-1", new LiveAgentReport([], Deletes: true));
            Assert(told.Controls is [{ Action: "delete" }] && told.Starts.Count == 1 && told.Next == 1, "Handed: " + string.Join(", ", told.Controls));
            Assert(relay.LiveStartReleases(me, true, [Film('b')], null, null, null, null).Id == again, "Its order taken by the agent, still the new one");

            // An extension older than the order doesn't know its address: « stop », as before.
            foreach (var older in new[] { true, false })
            {
                var asked = new List<string>();
                using var client = new JellyfinClient(new Connection("http://nas:8096/", "u", "Alex", "t", "d"), new Handler(request =>
                {
                    asked.Add(request.RequestUri!.Segments[^1]);
                    return Task.FromResult(new HttpResponseMessage(older && asked[^1] == "delete" ? System.Net.HttpStatusCode.NotFound : System.Net.HttpStatusCode.NoContent));
                }));
                Assert(await client.LiveDeleteAsync(First) && asked.SequenceEqual(older ? ["delete", "stop"] : ["delete"]), "Asked: " + string.Join(", ", asked));
            }
        });

        await Test("Lire un téléchargement en cours : à deux sur le même téléchargement, l'un annule, l'autre garde le sien", async () =>
        {
            using var pc = new Pc();
            await pc.AskAsync(Episode(First, pack, 1));
            var show = pc.Qb.Torrents[pack] = Season();
            await pc.AskAsync(Episode(Second, pack, 2));
            await pc.StepAsync();
            Assert(pc.TorLink.SequenceEqual(["pause a"]) && Skipped(show) == "2", $"Both episodes first, TorLink asked once: {string.Join(", ", pc.TorLink)}, skipped {Skipped(show)}");
            await pc.OrderAsync(First, "stop");
            Assert(pc.Qb.Deleted.Count == 0 && pc.TorLink.Count == 1 && pc.State(Second).Phase != LivePhase.Failed, "The other one still watches: " + string.Join(", ", pc.TorLink));
            Assert(Skipped(show) == "0,2", "Only its episode first now: " + Skipped(show));
            pc.Qb.Arrive(pack, 16, 6); pc.Qb.Arrive(pack, 30, 2);
            await pc.StepAsync();
            Assert(pc.State(Second).Phase == LivePhase.Ready && pc.TorLink.SequenceEqual(["pause a", "delete a"]), "Plays: " + string.Join(", ", pc.TorLink));
            await pc.OrderAsync(Second, "keep");
            Assert(Skipped(show) == "" && pc.Qb.Deleted.Count == 0, "Then the whole season");

            // In the torrent's order, the third episode waits for the first one someone else watches: not « nobody sends it ».
            using var queue = new Pc();
            await queue.AskAsync(Episode(First, pack, 1));
            queue.Qb.Torrents[pack] = Season();
            await queue.AskAsync(Episode(Second, pack, 3));
            for (var i = 0; i < 9; i++) { queue.Qb.Arrive(pack, i, 1); await queue.StepAsync(10); }
            Assert(queue.State(Second).Phase == LivePhase.Loading && queue.State(First).Phase != LivePhase.Failed, "Its turn comes: " + queue.State(Second));
            await queue.StepAsync(60);
            Assert(queue.State(Second) is { Phase: LivePhase.Failed, Failure: LiveFailure.Nobody }, "Nobody sends anything any more: " + queue.State(Second));

            // Both give up before anything played: qBittorrent's copy goes with the last one, TorLink takes it up again.
            using var none = new Pc();
            await none.AskAsync(Episode(First, pack, 1));
            none.Qb.Torrents[pack] = Season();
            await none.AskAsync(Episode(Second, pack, 1));
            await none.OrderAsync(First, "stop");
            Assert(none.Qb.Deleted.Count == 0 && none.TorLink.Count == 1, "Not yet: " + string.Join(", ", none.TorLink));
            await none.OrderAsync(Second, "stop");
            Assert(none.Qb.Deleted.SequenceEqual([pack]) && none.TorLink.SequenceEqual(["pause a", "resume a"]), "With the last one: " + string.Join(", ", none.TorLink));
        });

        await Test("Lire un téléchargement en cours : Mira relancé en pleine séance, ni pack amputé, ni TorLink en pause pour toujours, ni deux copies", async () =>
        {
            var folder = Path.Combine(run.Root, "live-ledger"); Directory.CreateDirectory(folder);
            // It played, then Mira stopped: TorLink's copy is gone already, the other episodes download again at the next start.
            using var pc = new Pc(Path.Combine(folder, "played.json"));
            await pc.AskAsync(Episode(First, pack, 2));
            var show = pc.Qb.Torrents[pack] = Season();
            await pc.StepAsync();
            pc.Qb.Arrive(pack, 16, 6); pc.Qb.Arrive(pack, 30, 2);
            await pc.StepAsync();
            Assert(Skipped(show) == "0,2" && pc.Agent.Unfinished(pack), "They wait");
            pc.Restart();
            Assert(pc.Agent.Unfinished(pack), "Known from the start: never placed without them");
            await pc.StepAsync();
            Assert(Skipped(show) == "" && pc.Qb.Deleted.Count == 0 && pc.TorLink.Count == 0, $"Back: skipped {Skipped(show)}, {string.Join(", ", pc.TorLink)}");
            await pc.StepAsync();
            Assert(!pc.Agent.Unfinished(pack) && File.ReadAllText(Path.Combine(folder, "played.json")) == "[]", "Nothing left to put back");
            // Asked again and cancelled: it was kept, it stays.
            await pc.AskAsync(Episode(Second, pack, 3));
            await pc.StepAsync();
            await pc.OrderAsync(Second, "stop");
            Assert(pc.Qb.Deleted.Count == 0 && Skipped(show) == "", "Never removed by a cancel");

            // The same before qBittorrent counts the others again: what was left to put back doesn't make it « Watch now »'s own.
            using var replay = new Pc(Path.Combine(folder, "replay.json"));
            await replay.AskAsync(Episode(First, pack, 1));
            var season = replay.Qb.Torrents[pack] = Season();
            await replay.StepAsync();
            replay.Qb.Arrive(pack, 0, 16);
            await replay.StepAsync();
            replay.Restart();
            season.Stale = 1;
            await replay.StepAsync();
            Assert(replay.Agent.Unfinished(pack), "Not counted yet");
            await replay.AskAsync(Episode(Second, pack, 3));
            await replay.OrderAsync(Second, "stop");
            season.Stale = null;
            await replay.StepAsync();
            Assert(replay.Qb.Deleted.Count == 0 && Skipped(season) == "", $"Never removed: {replay.Qb.Deleted.Count}, skipped {Skipped(season)}");

            // Closed as usual, the others back already: a plain download again too, no longer in order.
            using var closed = new Pc(Path.Combine(folder, "closed.json"));
            await closed.AskAsync(Episode(First, pack, 2));
            var plain = closed.Qb.Torrents[pack] = Season();
            (plain.Sequential, plain.FirstLast) = (true, true);
            await closed.StepAsync();
            closed.Qb.Arrive(pack, 16, 6); closed.Qb.Arrive(pack, 30, 2);
            await closed.StepAsync();
            Assert(await closed.CloseAsync() && Skipped(plain) == "", "Closed");
            closed.Restart();
            await closed.StepAsync();
            Assert(!plain.Sequential && !plain.FirstLast && !closed.Agent.Unfinished(pack), "No longer in order");

            // Nothing had played: the copy that has the most goes on. TorLink's, with half of it…
            using var early = new Pc(Path.Combine(folder, "early.json")) { Had = 50 };
            await early.AskAsync(Episode(First, pack, 2));
            early.Qb.Torrents[pack] = Season();
            await early.StepAsync();
            early.Qb.Arrive(pack, 16, 2);
            early.Restart();
            Assert(early.Agent.Handing, "TorLink still waits");
            await early.StepAsync();
            Assert(early.TorLink.SequenceEqual(["resume a"]) && early.Qb.Deleted.SequenceEqual([pack]) && !early.Agent.Handing, "TorLink takes it up again: " + string.Join(", ", early.TorLink));

            // …or qBittorrent's.
            using var late = new Pc(Path.Combine(folder, "late.json")) { Had = 2 };
            await late.AskAsync(Episode(First, pack, 2));
            var further = late.Qb.Torrents[pack] = Season();
            await late.StepAsync();
            late.Qb.Arrive(pack, 16, 2);
            late.Restart();
            // qBittorrent starting: it doesn't list it at once.
            further.Hidden = true;
            await late.StepAsync();
            Assert(late.TorLink.Count == 0 && late.Agent.Handing, "Waited for: " + string.Join(", ", late.TorLink));
            further.Hidden = false;
            await late.StepAsync();
            Assert(late.TorLink.SequenceEqual(["delete a"]) && late.Qb.Deleted.Count == 0 && Skipped(further) == "", "qBittorrent's goes on, whole: " + string.Join(", ", late.TorLink));

            // Taken out of qBittorrent meanwhile: TorLink's.
            using var gone = new Pc(Path.Combine(folder, "gone.json"));
            await gone.AskAsync(Episode(First, pack, 2));
            gone.Restart();
            gone.Qb.Torrents.Clear();
            await gone.StepAsync();
            await gone.StepAsync(45);
            Assert(gone.TorLink.SequenceEqual(["resume a"]) && !gone.Agent.Handing, "TorLink's: " + string.Join(", ", gone.TorLink));

            // Paused before « Play », started for it: paused again.
            using var paused = new Pc(Path.Combine(folder, "paused.json"));
            var still = paused.Qb.Torrents[pack] = Season();
            still.State = "stoppedDL";
            await paused.AskAsync(Episode(First, pack, 2));
            await paused.StepAsync();
            Assert(still.State == "downloading" && Skipped(still) == "0,2", "Started");
            paused.Restart();
            await paused.StepAsync();
            Assert(still.State == "stoppedDL" && Skipped(still) == "", $"As it was: {still.State}, skipped {Skipped(still)}");

            // The file held by another program as Mira starts (B4-10): never written over, and put back once it can be read.
            paused.Restart(); still.State = "stoppedDL";
            await paused.AskAsync(Episode(Second, pack, 2));
            await paused.StepAsync();
            var ledgerFile = Path.Combine(folder, "paused.json"); var said = File.ReadAllText(ledgerFile);
            using (new FileStream(ledgerFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                paused.Restart();
                await paused.StepAsync();
                Assert(Skipped(still) == "0,2", "Nothing known yet: " + Skipped(still));
            }
            Assert(File.ReadAllText(ledgerFile) == said, "Written over while held");
            await paused.StepAsync();
            Assert(still.State == "stoppedDL" && Skipped(still) == "", $"Read late: {still.State}, skipped {Skipped(still)}");

            // A file damaged: nothing to put back, nothing thrown.
            File.WriteAllText(Path.Combine(folder, "bad.json"), "{ not");
            Assert(new LiveLedger(Path.Combine(folder, "bad.json")).Load().Count == 0, "Damaged");
        });

        await Test("Lire un téléchargement en cours : ni arrêté ni rangé tant que le reste du pack n'est pas recompté ; un épisode ajouté après coup est rangé à son tour", async () =>
        {
            using var pc = new Pc();
            await pc.AskAsync(Episode(First, pack, 1));
            var show = pc.Qb.Torrents[pack] = Season();
            await pc.StepAsync();
            pc.Qb.Arrive(pack, 0, 16);
            await pc.StepAsync();
            // qBittorrent still says « finished » for a moment, with the one episode it had to download.
            show.Stale = 1;
            await pc.StepAsync();
            Assert(Skipped(show) == "" && pc.Agent.Unfinished(pack), "Not counted again yet");
            show.Stale = null;
            await pc.StepAsync();
            Assert(!pc.Agent.Unfinished(pack) && pc.Again.Count == 0, "Counted: a download like any other");

            // Finished with its one episode and stopped on its own before the others were wanted again: started again.
            var stopped = new string('b', 40);
            await pc.AskAsync(Episode(Second, stopped, 2));
            var ended = pc.Qb.Torrents[stopped] = Season();
            await pc.StepAsync();
            pc.Qb.Arrive(stopped, 16, 16); pc.Qb.Arrive(stopped, 48, 1);
            ended.State = "stoppedDL";
            await pc.StepAsync();
            Assert(ended.State == "downloading" && Skipped(ended) == "", $"Started again: {ended.State}, skipped {Skipped(ended)}");

            // One episode of a season, placed in the library; another one watched later: the download is sorted again.
            using var lone = new Pc();
            var season = lone.Qb.Torrents[pack] = Season();
            season.Skipped.AddRange([1, 2]);
            lone.Qb.Arrive(pack, 0, 16);
            await lone.AskAsync(Episode(First, pack, 2, underWay: false));
            await lone.StepAsync();
            Assert(Skipped(season) == "2" && lone.Agent.Unfinished(pack) && lone.Again.Count == 0, "Wanted now: " + Skipped(season));
            lone.Qb.Arrive(pack, 16, 16);
            await lone.StepAsync();
            Assert(lone.State(First).Phase == LivePhase.Done && lone.Again.SequenceEqual([pack]) && !lone.Agent.Unfinished(pack), "Sorted again: " + string.Join(", ", lone.Again));
            // Given up before it was there: left out again, as before.
            await lone.AskAsync(Episode(Second, pack, 3, underWay: false));
            await lone.StepAsync();
            Assert(Skipped(season) == "", "Wanted");
            await lone.OrderAsync(Second, "stop");
            Assert(Skipped(season) == "2" && lone.Again.Count == 1 && lone.Qb.Deleted.Count == 0, "Left out again: " + Skipped(season));
        });

        await Test("Un lien déjà pris recollé avec d'autres épisodes : ils s'ajoutent, repris et rangé à nouveau une fois recompté", async () =>
        {
            var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            try
            {
                using var pc = new Pc(file);
                // Episode 1 alone was chosen: there, placed, stopped.
                var show = pc.Qb.Torrents[pack] = Season();
                show.Skipped.AddRange([1, 2]); show.State = "stoppedDL";
                pc.Qb.Arrive(pack, 0, 16); pc.Qb.Arrive(pack, 48, 1);
                Assert(show.Says == "stoppedUP", show.Says);
                await pc.WantAsync(pack, [1]);
                Assert(Skipped(show) == "2" && show.State == "downloading", $"Episode 2 beside the first, started again: {Skipped(show)} {show.State}");
                show.Stale = 1;
                await pc.StepAsync();
                Assert(pc.Agent.Unfinished(pack) && pc.Again.Count == 0, "Not placed again before qBittorrent counted it");
                // Mira closed meanwhile: not forgotten.
                pc.Restart();
                Assert(pc.Agent.Unfinished(pack), "Kept through a restart");
                show.Stale = null;
                await pc.StepAsync();
                Assert(!pc.Agent.Unfinished(pack) && pc.Again.SequenceEqual([pack]) && Skipped(show) == "2", "Sorted again, once: " + string.Join(", ", pc.Again));
                // The same choice once more: nothing to do, a pause of someone's is left alone.
                show.State = "stoppedDL";
                await pc.WantAsync(pack, [0, 1]); await pc.StepAsync();
                Assert(pc.Again.Count == 1 && show.State == "stoppedDL", "Nothing new");
                // All of it, under way and paused by hand: the rest too, and it goes on.
                await pc.WantAsync(pack, null);
                Assert(Skipped(show) == "" && show.State == "downloading", $"All of it: {Skipped(show)} {show.State}");
                await pc.StepAsync();
                Assert(pc.Again.Count == 2 && !pc.Agent.Unfinished(pack), "Sorted again with the rest");
            }
            finally { File.Delete(file); }
        });

        await Test("Un lien déjà pris recollé pendant qu'un de ses épisodes est regardé : l'épisode d'abord, les autres après, rien d'effacé s'il est annulé", async () =>
        {
            using var pc = new Pc();
            // « Watch now » added the pack for episode 2 alone.
            await pc.AskAsync(Episode(First, pack, 2, underWay: false));
            var show = pc.Qb.Torrents[pack];
            (show.Files, show.PieceSize, show.Speed, show.Counted) = (Season().Files, 4 * Mb, 40 * Mb, true);
            await pc.StepAsync();
            Assert(Skipped(show) == "0,2", "Only the one watched: " + Skipped(show));
            await pc.WantAsync(pack, [2]);
            await pc.StepAsync();
            Assert(Skipped(show) == "0,2" && pc.Agent.Unfinished(pack), "It waits for the one watched: " + Skipped(show));
            await pc.OrderAsync(First, "stop");
            Assert(pc.Qb.Deleted.Count == 0 && Skipped(show) == "0", $"Given up: nothing removed, episode 3 downloads. Skipped {Skipped(show)}, deleted {pc.Qb.Deleted.Count}");
            await pc.StepAsync();
            Assert(!pc.Agent.Unfinished(pack), "A plain download");

            // Left out of a pack, watched, then asked for: given up, it is no longer left out again.
            using var other = new Pc();
            var kept = other.Qb.Torrents[pack] = Season();
            kept.Skipped.AddRange([1, 2]);
            await other.AskAsync(Episode(First, pack, 2, underWay: false));
            await other.StepAsync();
            Assert(Skipped(kept) == "0,2", "Watched: " + Skipped(kept));
            await other.WantAsync(pack, [1]);
            await other.OrderAsync(First, "stop"); await other.StepAsync();
            Assert(Skipped(kept) == "2" && other.Again.SequenceEqual([pack]), $"Wanted now: skipped {Skipped(kept)}, again {other.Again.Count}");
        });

        await Test("Lire un téléchargement en cours : Mira se ferme, le reste du pack repart sans attendre", async () =>
        {
            using var pc = new Pc();
            await pc.AskAsync(Episode(First, pack, 2));
            var show = pc.Qb.Torrents[pack] = Season();
            show.Priorities[0] = 6;
            await pc.StepAsync();
            Assert(Skipped(show) == "0,2", "They wait");
            using var client = new QBittorrentClient(18411, "secret", pc.Qb);
            await pc.Agent.ReleaseAsync(client, CancellationToken.None);
            Assert(Skipped(show) == "" && show.Priorities[0] == 6 && show.Priorities[2] == 1, "Back, as they were");
        });

        await Test("Lire un téléchargement en cours : Mira se ferme, qBittorrent reçoit tout sans bloquer la fenêtre, deux secondes au plus", () =>
        {
            using var pc = new Pc();
            string one = new('c', 40), two = new('d', 40);
            foreach (var hash in new[] { one, two }) (pc.Qb.Torrents[hash] = Season()).State = "stoppedDL";
            pc.Qb.Delay = TimeSpan.FromMilliseconds(100);
            using var client = new QBittorrentClient(18411, "secret", pc.Qb);
            // As a window closes: on its one thread, where every « await » of the closing comes back.
            Assert(OnWindowThread(() => LiveAgent.CloseAsync(client, [one, two], pc.Agent, TimeSpan.FromSeconds(2))), "All told");
            Assert(pc.Qb.Torrents[one].State == "downloading" && pc.Qb.Torrents[two].State == "downloading", "Going on");
            // qBittorrent that doesn't answer: Mira closes all the same, and says it isn't sure.
            pc.Qb.Delay = TimeSpan.FromSeconds(30);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Assert(!OnWindowThread(() => LiveAgent.CloseAsync(client, [one], pc.Agent, TimeSpan.FromMilliseconds(300))) && clock.Elapsed < TimeSpan.FromSeconds(5), "Not sure, but closed: " + clock.Elapsed);
            return Task.CompletedTask;
        });

        await Test("Regarder maintenant : un autre titre demandé pendant qu'un joue, le premier reste, jamais annulé à la place du second", () =>
        {
            var watches = new LiveWatches<Watch>();
            Watch dune = new(new("Dune", 2021, false)), arrival = new(new("Arrival", 2016, false));
            Assert(watches.Ask(dune.Target) == (null, null), "Nothing under way");
            watches.Start(dune); dune.Playing = true;
            // Dune plays in the mini-player: Arrival has its own curtain, Dune is still followed.
            Assert(watches.Ask(arrival.Target) == (null, null) && watches.Aside == dune && watches.Current is null, "Dune beside");
            watches.Start(arrival);
            Assert(watches.Has(dune) && watches.Has(arrival) && watches.Current == arrival, "Both followed");
            // Arrival cancelled: Dune is the one under way again.
            watches.Forget(arrival);
            Assert(watches.Current == dune && watches.Aside is null, "Dune again");
            // Dune asked again: the same one, never a second.
            Assert(watches.Ask(dune.Target) == (dune, null) && watches.Current == dune, "The same");

            // Arrival opens in Dune's place: Dune, closed on the way, is followed a minute more, and can be taken up again.
            watches.Ask(arrival.Target); watches.Start(arrival);
            (arrival.Playing, dune.Playing, dune.Ended) = (true, false, true);
            Assert(watches.Ask(dune.Target) == (dune, null) && !dune.Ended && watches.Current == dune && watches.Aside == arrival, "Taken up again, Arrival plays on");
            watches.Forget(dune); watches.Forget(arrival);
            Assert(watches.Current is null && watches.Aside is null && !watches.Has(dune), "Nothing left");

            // Still on its way without a player: let go, it downloads on.
            dune = new(dune.Target); watches.Start(dune);
            Assert(watches.Ask(arrival.Target) == (null, dune) && !watches.Has(dune), "Let go");
            // Failed: the same title starts anew.
            watches.Start(dune); dune.Over = true;
            Assert(watches.Ask(dune.Target) == (null, null) && !watches.Has(dune), "Anew");
            return Task.CompletedTask;
        });

        await Test("Watch now: a title closed on the way starts again where it was left, as far as it has arrived", () =>
        {
            var watches = new LiveWatches<Watch>();
            WatchNowTarget dune = new("Dune", 2021, false), again = new(" dune", 2021, false, RuntimeTicks: 5);
            LiveState At(LivePhase phase, long edge) => new("id", phase, 50, null, 0, 1, 1000, edge, null, null, 1, 1, null, Edge: edge);
            Assert(watches.PlaceOf(dune, At(LivePhase.Done, 1000), true, 0) == 0, "Never opened");
            watches.Left(dune, 2400, 9000);
            // The same title, asked again from another page.
            Assert(watches.PlaceOf(again, At(LivePhase.Ready, 600), true, 0) == 2400, "Where it was left");
            Assert(watches.PlaceOf(again, At(LivePhase.Ready, 600), true, 10) == 2390, "« Resume a little earlier »");
            Assert(watches.PlaceOf(again, At(LivePhase.Ready, 600), false, 0) == 0, "Positions not remembered");
            // Another release of it, whose start only is here: from the start, rather than waiting on a black picture.
            Assert(watches.PlaceOf(dune, At(LivePhase.Ready, 100), true, 0) == 0 && watches.PlaceOf(dune, At(LivePhase.Done, 100), true, 0) == 2400, "Not here yet, then all here");
            Assert(watches.PlaceOf(new("Dune", 1984, false), At(LivePhase.Done, 1000), true, 0) == 0, "Another film");
            // A few seconds, or its end: from the start, as any title.
            watches.Left(dune, 20, 9000); Assert(watches.PlaceOf(dune, At(LivePhase.Done, 1000), true, 0) == 0, "Barely started");
            watches.Left(dune, 8900, 9000); Assert(watches.PlaceOf(dune, At(LivePhase.Done, 1000), true, 0) == 0, "Watched");
            // Another account opened: nothing of the one before.
            watches.Left(dune, 2400, 9000); watches.ForgetPlaces();
            Assert(watches.PlaceOf(dune, At(LivePhase.Done, 1000), true, 0) == 0, "Forgotten");
            return Task.CompletedTask;
        });

        await Test("Regarder maintenant : le relais, une séance dont Mira a été relancé recommence au lieu d'échouer encore", () =>
        {
            var now = DateTimeOffset.Parse("2026-12-21T21:00:00Z");
            var relay = new TorLinkRelay(() => now);
            const string me = "0123456789abcdef0123456789abcdef";
            LiveRelease[] releases = [new($"magnet:?xt=urn:btih:{pack}&dn=S", "Show.S01.1080p.WEB-DL", 192 * Mb, 5, "")];
            relay.LiveExchange("pc-1", new LiveAgentReport([]));
            var (id, _) = relay.LiveStartReleases(me, true, releases, 1, 2, null, null);
            relay.LiveExchange("pc-1", new LiveAgentReport([]));
            relay.LiveExchange("pc-1", new LiveAgentReport([new(new LiveState(id!, LivePhase.Loading, 10, null, 0, 1, 64 * Mb, 0, "Show", null, 1, 1, null), null, 0, 0, null)]));
            // Mira restarted on the PC of Jellyfin: it knows nothing of it any more.
            for (var i = 0; i < 6; i++) { now += TimeSpan.FromSeconds(5); relay.LiveExchange("pc-1", new LiveAgentReport([])); }
            Assert(relay.LiveStateOf(id!, me, false) is { Phase: LivePhase.Failed, Failure: LiveFailure.Agent }, "Said");
            var (again, error) = relay.LiveStartReleases(me, true, releases, 1, 2, null, null);
            Assert(again is not null && again != id && error is null, "Asked again: a new one: " + error);
            Assert(relay.LiveExchange("pc-1", new LiveAgentReport([])).Starts.Single().Id == again && relay.LiveStateOf(again!, me, false) is { Phase: LivePhase.Waiting }, "Given to the agent");
            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// A season of three episodes shared by a real qBittorrent, downloading in TorLink (played by this test), its second
    /// episode watched: it comes first and in order, the two others after it, and the season is placed whole, never the one
    /// episode alone. Then one episode of another season, and a second one asked once the first is placed.
    /// </summary>
    private static async Task RealPackAsync(string program)
    {
        var root = Directory.CreateTempSubdirectory("mira-pack-").FullName;
        using var clients = new RealClients(program, root);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            var ct = timeout.Token;
            // Two that share: finished with one episode, qBittorrent leaves the one it had, and only comes back to it a minute
            // later. Each at its own address of this PC: qBittorrent knows one peer by address.
            var started = await Task.WhenAll(clients.StartAsync("seeder", ct), clients.StartAsync("seeder-2", ct), clients.StartAsync("pc", ct));
            var (seeders, pc) = (started[..2], started[2]);
            async Task LimitAsync(int megabytes) { foreach (var seeder in seeders) await seeder.Client.SetPreferencesAsync(new Dictionary<string, object> { ["up_limit"] = megabytes << 20 }, ct); }
            await LimitAsync(12);
            var own = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Where(x => x.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                .SelectMany(x => x.GetIPProperties().UnicastAddresses).Select(x => x.Address).FirstOrDefault(x => x.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(x))?.ToString() ?? "127.0.0.1";
            // Given again every few seconds while something is awaited from it: a connection lost at its start (a busy machine) isn't tried again by itself.
            Task PeerAsync(string hash, int from) => pc.Client.AddPeersAsync(hash, [$"{(from == 0 ? "127.0.0.1" : own)}:{seeders[from].Peers}"], ct);

            // Episodes just over what « Watch now » leaves alone in a pack (50 MB), in pieces of 1 MB.
            const int piece = 1 << 20, size = 52 << 20;
            var shared = Directory.CreateDirectory(Path.Combine(root, "seeder", "shared")).FullName;
            async Task<string> ShareAsync(string name, string code)
            {
                var files = Enumerable.Range(1, 3).Select(e => $"{code}E0{e}.1080p.WEB-DL-X.mkv").ToList();
                var folder = Directory.CreateDirectory(Path.Combine(shared, name)).FullName;
                var content = System.Security.Cryptography.RandomNumberGenerator.GetBytes(3 * size);
                for (var i = 0; i < 3; i++) await File.WriteAllBytesAsync(Path.Combine(folder, files[i]), content.AsMemory(i * size, size), ct);
                var info = new Dictionary<string, object>
                {
                    ["name"] = name, ["piece length"] = (long)piece, ["pieces"] = content.Chunk(piece).SelectMany(System.Security.Cryptography.SHA1.HashData).ToArray(),
                    ["files"] = files.Select(x => (object)new Dictionary<string, object> { ["length"] = (long)size, ["path"] = new List<object> { x } }).ToList(),
                };
                var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(Ben(info)));
                foreach (var seeder in seeders)
                {
                    Assert(await seeder.Client.AddAsync(null, Ben(new Dictionary<string, object> { ["announce"] = "http://127.0.0.1:9/announce", ["info"] = info }), shared, ct), "Shared");
                    while ((await seeder.Client.TorrentAsync(hash, ct)) is not { } s || !QBittorrentDownloads.Finished(s)) await Task.Delay(100, ct);
                }
                return hash;
            }
            const string frieren = "Frieren.S01.1080p.WEB-DL-X", meshi = "Dungeon.Meshi.S01.1080p.WEB-DL-X";
            var season = await ShareAsync(frieren, "Frieren.S01");

            var torlink = new List<string>(); var again = new List<string>(); var work = new Queue<LiveAgentWork>(); var read = new List<string>();
            var profile = Path.Combine(root, "profile"); var series = Directory.CreateDirectory(Path.Combine(root, "SERIES")).FullName;
            var importer = new TorLinkImporter(profile);
            var agent = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(pc.Client), (_, _) => Task.FromResult<LiveAgentWork?>(work.Count > 0 ? work.Dequeue() : new([], [], [.. read], 1)), () => pc.Downloads,
                handover: (_, _) => { torlink.Add("pause"); return Task.FromResult<LiveHandover?>(new(true, null)); }, handedBack: (_, keep, _) => { torlink.Add(keep ? "delete" : "resume"); return Task.CompletedTask; },
                ledger: new LiveLedger(Path.Combine(profile, "live-torrents.json")), again: hash => { again.Add(hash); importer.Reopen(hash); });
            // What Mira does beside it every few seconds: stops what is finished, places it.
            async Task PlaceAsync()
            {
                var torrents = (await pc.Client.TorrentsAsync(ct)).Where(x => !agent.Unfinished(x.Hash)).ToList();
                foreach (var done in torrents.Where(QBittorrentDownloads.StopsSharing)) await pc.Client.ControlAsync(done.Hash, "pause", ct);
                var history = await QBittorrentHistory.ReadAsync(torrents, pc.Client.FilesAsync, importer.Entries.Where(x => !TorLinkImporter.NeedsFiles(x)).Select(x => x.Id).ToHashSet(), ct);
                var fresh = history.ReadHistory()!.Select(x => x.Id).Where(x => importer.Find(x) is null).ToList();
                await importer.ProcessAsync(history, new MediaLibraries(null, series, null), ImportMode.Share, automatic: false, fresh, ct);
            }
            // What came is what was shared, to the last byte.
            async Task SameAsync(string name)
            {
                // Each download in a folder of its own (QBittorrentDownloads.FolderFor).
                foreach (var file in Directory.EnumerateFiles(Directory.EnumerateDirectories(pc.Downloads, name, SearchOption.AllDirectories).Single(), "*.mkv"))
                {
                    byte[] came = await File.ReadAllBytesAsync(file, ct), was = await File.ReadAllBytesAsync(Path.Combine(shared, name, Path.GetFileName(file)), ct);
                    Assert(came.AsSpan().SequenceEqual(was), Path.GetFileName(file) + " isn't what was shared");
                }
            }
            string Placed(string show) => string.Join(",", Directory.Exists(Path.Combine(series, show)) ? Directory.EnumerateFiles(Path.Combine(series, show), "*.mkv", SearchOption.AllDirectories).Select(x => Path.GetFileName(x)[^10..^4]).Order() : []);
            // Watches an episode until it is all there, checking what arrives meanwhile.
            async Task WatchAsync(string id, string hash, string name, int episode, bool underWay, int from, Func<Task> meanwhile)
            {
                read.Add(id); work.Enqueue(new([Episode(id, hash, episode, underWay, name)], [], [.. read], 1));
                var asked = DateTime.MinValue; var early = false; var edge = 0L;
                while (true)
                {
                    await agent.StepAsync(ct);
                    if (DateTime.UtcNow - asked > TimeSpan.FromSeconds(5) && await pc.Client.TorrentAsync(hash, ct) is { } there && (from == 0 || !QBittorrentDownloads.Finished(there))) { await PeerAsync(hash, from); asked = DateTime.UtcNow; }
                    var report = agent.Reports.Single(x => x.State.Id == id);
                    Assert(report.State.Phase is not (LivePhase.Failed or LivePhase.Stalled), $"{report.State} — {await pc.Client.TorrentAsync(hash, ct)} — {clients.Output}");
                    if (LivePieces.FromBits(report.PieceSize, report.FileOffset, size, report.Bits) is { } pieces)
                    {
                        // In order: all but its last pieces and the few under way.
                        Assert(pieces.Whole || pieces.Bytes - pieces.Available(0) <= 12L * piece, $"In order: {pieces.Available(0) / piece} from the start, {pieces.Bytes / piece} in all");
                        edge = Math.Max(edge, pieces.Available(0));
                        early |= report.State.Phase == LivePhase.Ready && !pieces.Whole;
                    }
                    await meanwhile();
                    if (report.State.Phase == LivePhase.Done) break;
                    await Task.Delay(250, ct);
                }
                Assert(edge == size, $"All of it: {edge}");
                // Its end comes with its start, or it could only play once all of it is there (seen on a real PC, 2026-12-21).
                Assert(early, "Ready on the way, not only once it is all there");
            }

            await WatchAsync(First, season, frieren, 2, underWay: true, 0, async () =>
            {
                if (agent.Reports.Single().State.Phase == LivePhase.Done) return;
                var layout = await pc.Client.LayoutAsync(season, ct);
                Assert(layout.Count == 0 || agent.Reports.Single().State.Phase == LivePhase.Connecting || layout.Where(x => x.Index != 1).All(x => x.Priority == 0 && x.Progress < 0.2), "The other episodes wait: " + string.Join(", ", layout.Select(x => $"{x.Priority}/{x.Progress:0.00}")));
            });
            Assert(torlink.SequenceEqual(["pause", "delete"]), "TorLink's copy gone: " + string.Join(", ", torlink));
            await LimitAsync(40);
            while (agent.Unfinished(season)) { await agent.StepAsync(ct); await PlaceAsync(); await Task.Delay(100, ct); }
            for (var asked = DateTime.MinValue; importer.Find(season) is null;)
            {
                if (DateTime.UtcNow - asked > TimeSpan.FromSeconds(5)) { await PeerAsync(season, 1); asked = DateTime.UtcNow; }
                await agent.StepAsync(ct); await PlaceAsync(); await Task.Delay(100, ct);
            }
            Assert(Placed("Frieren") == "S01E01,S01E02,S01E03" && importer.Find(season)!.State == TorLinkImportState.Imported, "The season placed whole: " + Placed("Frieren") + " " + importer.Find(season));
            Assert((await pc.Client.LayoutAsync(season, ct)).All(x => x is { Priority: 1, Progress: >= 1 }), "All of it, as before");
            await SameAsync(frieren);

            // One episode the library lacks, taken alone from a season's pack, placed and stopped; then another one of it.
            var other = await ShareAsync(meshi, "Dungeon.Meshi.S01");
            await LimitAsync(12);
            await WatchAsync(Second, other, meshi, 1, underWay: false, 0, () => Task.CompletedTask);
            while (importer.Find(other) is not { State: TorLinkImportState.Imported }) { await agent.StepAsync(ct); await PlaceAsync(); await Task.Delay(100, ct); }
            Assert(Placed("Dungeon Meshi") == "S01E01", "Only the one asked: " + Placed("Dungeon Meshi"));
            await WatchAsync("00000000000000000000000000000003", other, meshi, 3, underWay: false, 1, PlaceAsync);
            while (Placed("Dungeon Meshi") != "S01E01,S01E03") { await agent.StepAsync(ct); await PlaceAsync(); await Task.Delay(100, ct); }
            Assert(again.SequenceEqual([other]) && importer.Find(other) is { State: TorLinkImportState.Imported }, "Placed with the first one: " + importer.Find(other));
        }
        finally
        {
            clients.Dispose();
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }
}
