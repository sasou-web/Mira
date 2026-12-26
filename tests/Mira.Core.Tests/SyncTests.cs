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

/// <summary>Playback reports to Jellyfin: durable queue, outages, end of playback, rhythms. Free of WPF: also run outside Windows.</summary>
internal static class SyncTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        var testRoot = run.Root;
        LibraryStore Store(string name) => new(testRoot, name);
        await Test("File durable : démarrage et arrêt préservés, progression coalescée", () =>
        {
            var store = Store("outbox"); store.Enqueue("start", Report());
            for (var i = 1; i <= 100; i++) store.Enqueue("progress", Report(i));
            store.Enqueue("stop", Report(101)); Assert(store.PendingCount == 3, "Unexpected number of queued reports");
            var reopened = Store("outbox"); var kinds = new List<string>(); var positions = new List<long>();
            while (reopened.Peek() is { } entry) { kinds.Add(entry.Kind); positions.Add(entry.Report.PositionTicks); reopened.Acknowledge(entry.Id); }
            Assert(kinds.SequenceEqual(new[] { "start", "progress", "stop" }), "Ordering lost");
            Assert(positions.SequenceEqual(new long[] { 0, 100, 101 }), "Latest position lost"); return Task.CompletedTask;
        });
        await Test("Une réponse ancienne ne supprime pas une progression plus récente", () =>
        {
            var store = Store("inflight"); store.Enqueue("progress", Report(10)); var old = store.Peek()!;
            store.Enqueue("progress", Report(20)); store.Acknowledge(old.Id);
            Assert(store.Peek()?.Report.PositionTicks == 20, "In-flight acknowledgment deleted fresh progress"); return Task.CompletedTask;
        });
        await Test("Reprise locale et séparation des comptes", () =>
        {
            var store = Store("profile-a"); store.Save("items", new[] { new MediaItem { Id = "item-1", Name = "Film" } }); store.Enqueue("progress", Report(300));
            var items = store.Load<MediaItem[]>("items")!; store.ApplyLocalProgress(items); Assert(items[0].UserData.PlaybackPositionTicks == 300, "Local resume not applied");
            Assert(Store("profile-b").Load<MediaItem[]>("items") is null, "Cross-profile cache leak"); return Task.CompletedTask;
        });
        await Test("Un serveur lent ne bloque pas la sauvegarde de progression", async () =>
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(async _ => { await gate.Task; return new(HttpStatusCode.ServiceUnavailable); }));
            var store = Store("slow-server"); await using var sync = new SyncService(client, store);
            var watch = Stopwatch.StartNew(); await sync.RecordAsync("start", Report()); await sync.RecordAsync("progress", Report(55)); await sync.RecordAsync("stop", Report(55));
            Assert(watch.Elapsed < TimeSpan.FromSeconds(1), "Saving progress waited for network"); Assert(store.PendingCount == 3, "Reports not durable before response");
            gate.SetResult(); await WaitUntil(() => sync.Error is not null); Assert(store.PendingCount == 3, "Failed report was deleted");
        });
        await Test("Envois refusés : à un profil du foyer, jamais « Reconnecte ton compte »", async () =>
        {
            foreach (var (status, device, said) in new[] { (HttpStatusCode.Forbidden, "mira-home-0011", "Jellyfin refuse ce profil pour l’instant"), (HttpStatusCode.Unauthorized, "mira-home-0011", "La session de ce profil a pris fin"), (HttpStatusCode.Forbidden, "device", "Reconnecte ton compte") })
            {
                using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", device), new Handler(_ => Task.FromResult(new HttpResponseMessage(status))));
                var store = Store("refused-" + (int)status + device); await using var sync = new SyncService(client, store);
                await sync.RecordAsync("stop", Report(55)); await sync.FlushAsync(); await WaitUntil(() => sync.Error is not null);
                Assert(sync.Error == said && store.PendingCount == 1, $"{status}, {device}: {sync.Error}, {store.PendingCount} waiting");
            }
        });
        await Test("Session refusée : les rapports attendent sans rien redemander à Jellyfin, et partent une fois reconnecté", async () =>
        {
            var known = false; var asked = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(request =>
            {
                lock (asked) asked.Add(request.RequestUri!.AbsolutePath);
                return Task.FromResult(new HttpResponseMessage(known ? HttpStatusCode.OK : HttpStatusCode.Unauthorized) { Content = new StringContent("{}", Encoding.UTF8, "application/json") });
            }));
            // Waiting for longer than a minute: the title itself is asked for first.
            var store = Store("session-over"); store.Enqueue("stop", Report(55), DateTimeOffset.UtcNow.AddHours(-1));
            await using var sync = new SyncService(client, store);
            Assert(!await client.SessionValidAsync() && client.SessionOver, "The session is over");
            lock (asked) asked.Clear();
            for (var i = 0; i < 5; i++) await sync.FlushAsync();
            lock (asked) Assert(asked.Count == 0 && store.PendingCount == 1 && sync.Error == "Reconnecte ton compte", $"{string.Join(", ", asked)}; {store.PendingCount} waiting; {sync.Error}");
            known = true; Assert(await client.SessionValidAsync(), "Known again");
            await sync.FlushAsync(); await WaitUntil(() => store.PendingCount == 0);
        });
        await Test("Coupure puis reconnexion : livraison ordonnée sans perte", async () =>
        {
            var online = false; var received = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(request =>
            { if (!online) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)); received.Add(request.RequestUri!.AbsolutePath); return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)); }));
            var store = Store("recovery"); await using var sync = new SyncService(client, store);
            await sync.RecordAsync("start", Report()); await sync.RecordAsync("progress", Report(88)); await sync.RecordAsync("stop", Report(90));
            Assert(store.PendingCount == 3, "Offline reports missing"); online = true; await sync.FlushAsync(); await WaitUntil(() => store.PendingCount == 0);
            Assert(received.SequenceEqual(new[] { "/Sessions/Playing", "/Sessions/Playing/Progress", "/Sessions/Playing/Stopped" }), "Protocol ordering incorrect");
        });
        await Test("Rapports en attente d’un titre revu ailleurs depuis : laissés, il ne revient pas dans « Continuer à regarder »", async () =>
        {
            // Watched here without Jellyfin yesterday (a copy kept on this PC): the start, then where it was left.
            var store = Store("watched-elsewhere"); var played = DateTimeOffset.UtcNow.AddHours(-20);
            store.Enqueue("start", Report(), played.AddMinutes(-40)); store.Enqueue("progress", Report(24_000), played); store.Enqueue("stop", Report(24_000), played);
            // Two others watched here since, without Jellyfin either: one not played anywhere since, one Jellyfin no longer has.
            store.Enqueue("stop", Report(5) with { ItemId = "item-2" }, played.AddHours(2)); store.Enqueue("stop", Report(7) with { ItemId = "item-3" }, played.AddHours(3));
            var sent = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                lock (sent) sent.Add(request.Method + " " + path);
                // item-1 was watched to the end on another device this morning.
                if (path == "/Items/item-1") return Task.FromResult(JsonResponse(new { Id = "item-1", UserData = new { Played = true, LastPlayedDate = DateTimeOffset.UtcNow.AddHours(-3) } }));
                if (path == "/Items/item-2") return Task.FromResult(JsonResponse(new { Id = "item-2", UserData = new { Played = false, LastPlayedDate = played.AddDays(-3) } }));
                if (path == "/Items/item-3") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }));
            await using var sync = new SyncService(client, store);
            await sync.FlushAsync(); await WaitUntil(() => store.PendingCount == 0);
            Assert(sent.SequenceEqual(new[] { "GET /Items/item-1", "GET /Items/item-2", "POST /Sessions/Playing/Stopped", "GET /Items/item-3", "POST /Sessions/Playing/Stopped" }), string.Join(", ", sent));
            Assert(sync.Discarded == 3 && sync.Error is null, $"Dropped {sync.Discarded}, {sync.Error}");
        });
        await Test("Rapports en attente coupés en route : la suite part quand même, la lecture qu’ils ont donnée à Jellyfin n’est pas d’ailleurs", async () =>
        {
            var store = Store("late-halfway"); var clock = new HandClock(DateTimeOffset.UtcNow); var played = clock.Now.AddHours(-20);
            store.Enqueue("start", Report(), played.AddMinutes(-40)); store.Enqueue("stop", Report(24_000), played);
            var online = true; DateTimeOffset? last = played.AddDays(-2); var sent = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path == "/Items/item-1") return Task.FromResult(JsonResponse(new { Id = "item-1", UserData = new { LastPlayedDate = last } }));
                if (!Volatile.Read(ref online)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                lock (sent) sent.Add(path);
                // Jellyfin dates the last play when it hears of it, as 12.1 does; the connection goes right after the start.
                last = clock.Now; if (path == "/Sessions/Playing") Volatile.Write(ref online, false);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }));
            await using var sync = new SyncService(client, store, clock);
            await sync.FlushAsync(); Assert(sent.SequenceEqual(new[] { "/Sessions/Playing" }) && store.PendingCount == 1, "First try: " + string.Join(", ", sent));
            // Ten minutes later: Jellyfin's last play is the start sent then, not a play elsewhere.
            clock.Now = clock.Now.AddMinutes(10); Volatile.Write(ref online, true);
            await sync.FlushAsync(); await WaitUntil(() => store.PendingCount == 0);
            Assert(sent.SequenceEqual(new[] { "/Sessions/Playing", "/Sessions/Playing/Stopped" }) && sync.Discarded == 0, "Second try: " + string.Join(", ", sent));
        });
        await Test("Fini sans Jellyfin, envoyé bien plus tard : la copie gardée reste vue (B1) ; revu en partie, la position reste", async () =>
        {
            // Watched to the end on a train, Jellyfin back three hours later: the reports go, the copy opened offline again.
            var store = Store("finished-offline"); var runtime = 3_600 * TimeSpan.TicksPerSecond; var ended = DateTimeOffset.UtcNow.AddHours(-3);
            store.Enqueue("start", Report(), ended.AddHours(-1)); store.Enqueue("complete", Report(runtime), ended);
            // Another finished, then started again and left at 20 min, all of it offline: its new position counts, not its end.
            store.Enqueue("complete", Report(runtime) with { ItemId = "again" }, ended); store.Enqueue("stop", Report(1_200 * TimeSpan.TicksPerSecond) with { ItemId = "again" }, ended.AddHours(1));
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(request => Task.FromResult(
                request.Method == HttpMethod.Get ? JsonResponse(new { Id = request.RequestUri!.Segments[^1], UserData = new { LastPlayedDate = ended.AddDays(-3) } }) : new HttpResponseMessage(HttpStatusCode.NoContent))));
            await using var sync = new SyncService(client, store);
            await sync.FlushAsync(); await WaitUntil(() => store.PendingCount == 0);
            var copy = new MediaItem { Id = "item-1", RunTimeTicks = runtime }; var again = new MediaItem { Id = "again", RunTimeTicks = runtime };
            store.ApplyLocalProgress([copy, again], kept: true);
            Assert(copy.UserData.Played && copy.UserData.PlaybackPositionTicks == 0, "The film finished offline shows unwatched on its copy");
            Assert(!again.UserData.Played && again.UserData.PlaybackPositionTicks == 1_200 * TimeSpan.TicksPerSecond, $"Watched again: {again.UserData.Played} {again.UserData.PlaybackPositionTicks}");
        });
        await Test("Fin de lecture locale : au-delà de 90 %, titre vu et reprise à zéro", () =>
        {
            var store = Store("finished"); var runtime = 1_000 * TimeSpan.TicksPerSecond;
            store.Enqueue("stop", Report(runtime) with { ItemId = "done" }); store.Enqueue("stop", Report(runtime / 2) with { ItemId = "half" });
            var items = new[] { new MediaItem { Id = "done", RunTimeTicks = runtime }, new MediaItem { Id = "half", RunTimeTicks = runtime } };
            store.ApplyLocalProgress(items);
            Assert(items[0].UserData.Played && items[0].UserData.PlaybackPositionTicks == 0 && items[0].Progress == 0, "A title stopped at the credits resumes at the credits");
            Assert(!items[1].UserData.Played && items[1].UserData.PlaybackPositionTicks == runtime / 2, "Partial progress was lost");
            return Task.CompletedTask;
        });
        await Test("Générique terminé avant 90 % : vu et reprise effacée, même après redémarrage hors ligne", () =>
        {
            var store = Store("completed-outro"); var runtime = 1_000 * TimeSpan.TicksPerSecond;
            store.Enqueue("start", Report()); store.Enqueue("complete", Report(runtime * 83 / 100));
            var reopened = Store("completed-outro");
            var item = new MediaItem { Id = "item-1", RunTimeTicks = runtime };
            reopened.ApplyLocalProgress([item]);
            Assert(item.UserData.Played && item.Progress == 0, "Credits completion below threshold was lost");
            var kinds = new List<string>();
            while (reopened.Peek() is { } entry) { kinds.Add(entry.Kind); reopened.Acknowledge(entry.Id); }
            Assert(kinds.SequenceEqual(new[] { "start", "stop", "watched" }), "Completion must atomically persist stop then watched");
            reopened.ForgetProgress(item.Id);
            var reset = item with { UserData = new() }; reopened.ApplyLocalProgress([reset]);
            Assert(!reset.UserData.Played && reset.Progress == 0, "Manual unwatched retains a local completion override");
            return Task.CompletedTask;
        });
        await Test("Non vu à la main : un « vu » d'une fin encore en attente ne repart plus (GPT-G02), l'arrêt oui", () =>
        {
            var store = Store("unwatched-pending"); var runtime = 1_000 * TimeSpan.TicksPerSecond;
            store.Enqueue("complete", Report(runtime));
            // The stop went, the « watched » waits (Jellyfin out of reach at the end).
            var stop = store.Peek()!; Assert(stop.Kind == "stop", "Stop first"); store.Acknowledge(stop.Id);
            Assert(store.Peek() is { Kind: "watched" }, "Watched waiting");
            store.ForgetProgress("item-1");
            Assert(store.Peek() is null && store.PendingCount == 0, "Marked unwatched by hand: the old « watched » would undo it");
            // A stop still waiting stays: it is the playback, not the mark.
            store.Enqueue("stop", Report(runtime / 3)); store.ForgetProgress("item-1");
            Assert(store.Peek() is { Kind: "stop" }, "The stop of a playback still goes");
            return Task.CompletedTask;
        });
        await Test("Série marquée vue ou non vue : les places et les « vu » de ses épisodes partent avec, ceux des autres titres restent (B1-8)", () =>
        {
            var store = Store("series-unwatched"); var runtime = 1_000 * TimeSpan.TicksPerSecond; var now = DateTimeOffset.UtcNow;
            MediaItem Episode(string id, string series) => new() { Id = id, Type = "Episode", SeriesId = series, RunTimeTicks = runtime, UserData = new() { LastPlayedDate = now } };
            // Played here: a first episode to its end and sent, a second one halfway, a third one to its end out of reach of Jellyfin.
            store.RememberPlayback(Episode("e1", "show")); store.Enqueue("complete", Report(runtime) with { ItemId = "e1" }, now.AddDays(-3));
            while (store.Peek() is { } entry) store.Acknowledge(entry.Id);
            store.RememberPlayback(Episode("e2", "show")); store.Enqueue("stop", Report(runtime / 2) with { ItemId = "e2" }, now.AddDays(-2));
            store.RememberPlayback(Episode("o1", "other")); store.Enqueue("complete", Report(runtime) with { ItemId = "o1" }, now.AddDays(-1));
            store.RememberPlayback(Episode("e3", "show")); store.Enqueue("complete", Report(runtime) with { ItemId = "e3" }, now.AddDays(-1));
            // Long after, once 64 other titles took their place in the playback history, and Mira was closed since.
            for (var i = 0; i < 70; i++) store.RememberPlayback(new() { Id = "film-" + i, Type = "Movie", UserData = new() { LastPlayedDate = now.AddMinutes(i + 1) } });
            store = Store("series-unwatched"); Assert(store.RecentPlayback().All(x => x.SeriesId is null), "Out of the history");

            store.ForgetProgress("show");
            MediaItem[] kept = [Episode("e1", "show"), Episode("e2", "show"), Episode("e3", "show"), Episode("o1", "other")];
            foreach (var item in kept) item.UserData = new();
            store.ApplyLocalProgress(kept, kept: true);
            var said = string.Join(" ", kept.Select(x => $"{x.Id}:{x.UserData.Played}@{x.UserData.PlaybackPositionTicks}"));
            Assert(said == "e1:False@0 e2:False@0 e3:False@0 o1:True@0", "After « unwatched »: " + said);
            var waiting = new List<string>(); while (store.Peek() is { } entry) { waiting.Add(entry.Kind + " " + entry.Report.ItemId); store.Acknowledge(entry.Id); }
            Assert(waiting.SequenceEqual(["stop e2", "stop o1", "watched o1", "stop e3"]), "Sent later: " + string.Join(", ", waiting));
            return Task.CompletedTask;
        });
        await Test("Série marquée : les épisodes lus avant cette version de Mira, connus par l'historique seul, aussi (B1-8)", () =>
        {
            var store = Store("series-before"); var runtime = 1_000 * TimeSpan.TicksPerSecond;
            store.Enqueue("complete", Report(runtime) with { ItemId = "old" });
            store.Save("recent-playback", new List<MediaItem> { new() { Id = "old", Type = "Episode", SeriesId = "show", RunTimeTicks = runtime, UserData = new() { LastPlayedDate = DateTimeOffset.UtcNow } } });
            store.ForgetProgress("show");
            var item = new MediaItem { Id = "old", Type = "Episode", SeriesId = "show", RunTimeTicks = runtime }; store.ApplyLocalProgress([item], kept: true);
            Assert(!item.UserData.Played && store.Peek() is { Kind: "stop" }, "Still watched here");
            store.Acknowledge(store.Peek()!.Id); Assert(store.Peek() is null, "The old « watched » would still go");
            return Task.CompletedTask;
        });
        await Test("Revu après une fin en attente : la nouvelle position gagne (GPT-G05) ; une copie gardée garde la position de ce PC (GPT-G04)", () =>
        {
            var store = Store("watched-again"); var runtime = 3_600 * TimeSpan.TicksPerSecond; var now = DateTimeOffset.UtcNow;
            store.Enqueue("complete", Report(runtime) with { ItemId = "again" }, now.AddMinutes(-30));
            store.Enqueue("stop", Report(1_200 * TimeSpan.TicksPerSecond) with { ItemId = "again" }, now.AddMinutes(-5));
            var item = new MediaItem { Id = "again", RunTimeTicks = runtime };
            store.ApplyLocalProgress([item]);
            Assert(!item.UserData.Played && item.UserData.PlaybackPositionTicks == 1_200 * TimeSpan.TicksPerSecond, $"Watched again: {item.UserData.Played} {item.UserData.PlaybackPositionTicks}");
            // A film stopped at 20 min two days ago, delivered: the library goes by Jellyfin; the copy kept here by this PC.
            store.Enqueue("stop", Report(1_200 * TimeSpan.TicksPerSecond) with { ItemId = "kept", PlaySessionId = "session-2" }, now.AddDays(-2));
            while (store.Peek() is { } entry) store.Acknowledge(entry.Id);
            var library = new MediaItem { Id = "kept", RunTimeTicks = runtime }; var copy = new MediaItem { Id = "kept", RunTimeTicks = runtime };
            var older = new MediaItem { Id = "kept", RunTimeTicks = runtime, UserData = new() { LastPlayedDate = now.AddDays(-1), PlaybackPositionTicks = 60 * TimeSpan.TicksPerSecond } };
            store.ApplyLocalProgress([library]); store.ApplyLocalProgress([copy, older], kept: true);
            Assert(library.UserData.PlaybackPositionTicks == 0 && copy.UserData.PlaybackPositionTicks == 1_200 * TimeSpan.TicksPerSecond, $"Kept copy: {library.UserData.PlaybackPositionTicks} {copy.UserData.PlaybackPositionTicks}");
            Assert(older.UserData.PlaybackPositionTicks == 60 * TimeSpan.TicksPerSecond, "A later play elsewhere wins");
            return Task.CompletedTask;
        });
        await Test("Reprise : la place est redemandée au lancement, celle de l'iPhone gagne, même sur une copie gardée (B1-5, B1-6)", async () =>
        {
            var store = Store("place-again"); var runtime = 7_200 * TimeSpan.TicksPerSecond; var minute = 60 * TimeSpan.TicksPerSecond; var now = DateTimeOffset.UtcNow;
            // Left at 20 min here two days ago, delivered since; at 1 h 10 on the iPhone last night.
            store.Enqueue("stop", Report(20 * minute) with { ItemId = "film" }, now.AddDays(-2));
            while (store.Peek() is { } entry) store.Acknowledge(entry.Id);
            var asked = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(request =>
            {
                asked.Add(request.RequestUri!.PathAndQuery);
                return Task.FromResult(JsonResponse(new
                {
                    Items = new object[]
                {
                    new { Id = "film", UserData = new { PlaybackPositionTicks = 70 * minute, LastPlayedDate = now.AddHours(-10) } },
                    new { Id = "seen", UserData = new { Played = true, PlaybackPositionTicks = 0L, LastPlayedDate = now.AddHours(-9) } }
                }
                }));
            }));
            MediaItem Copy(string id) => new() { Id = id, RunTimeTicks = runtime, UserData = new() { PlaybackPositionTicks = 20 * minute, LastPlayedDate = now.AddDays(-2) } };
            var film = Copy("film"); var seen = Copy("seen"); var gone = Copy("gone");
            Assert(PlaybackSession.StartAt(film, remember: true) == 1_200, "The place of the copy first");
            Assert(await LastPlace.AskAsync(client, store, [film, seen, gone], kept: true), "Something changed");
            Assert(PlaybackSession.StartAt(film, remember: true) == 4_200, $"The iPhone's place: {PlaybackSession.StartAt(film, remember: true)}");
            Assert(seen.UserData.Played && PlaybackSession.StartAt(seen, remember: true) == 0, "Finished elsewhere: from the start");
            Assert(PlaybackSession.StartAt(gone, remember: true) == 1_200, "Not on Jellyfin any more: the copy's place stays");
            Assert(asked.Count == 1 && asked[0].Contains("ids=film,seen,gone") && asked[0].Contains("userId=u"), "One request: " + string.Join(" ", asked));
            Assert(!await LastPlace.AskAsync(client, store, [film, seen], kept: true), "The same answer: nothing to draw again");
        });
        await Test("Reprise : ce qui vient de s'arrêter ici, ou attend encore d'être envoyé, gagne sur Jellyfin", async () =>
        {
            var store = Store("place-here"); var runtime = 7_200 * TimeSpan.TicksPerSecond; var minute = 60 * TimeSpan.TicksPerSecond; var now = DateTimeOffset.UtcNow;
            // Stopped here ten seconds ago (delivered); an episode watched offline three hours ago, not sent yet.
            store.Enqueue("stop", Report(50 * minute) with { ItemId = "just" }, now.AddSeconds(-10));
            while (store.Peek() is { } entry) store.Acknowledge(entry.Id);
            store.Enqueue("stop", Report(15 * minute) with { ItemId = "waiting" }, now.AddHours(-3));
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(_ => Task.FromResult(JsonResponse(new
            {
                Items = new object[]
            {
                new { Id = "just", UserData = new { PlaybackPositionTicks = 40 * minute, LastPlayedDate = now.AddMinutes(-20) } },
                new { Id = "waiting", UserData = new { PlaybackPositionTicks = 5 * minute, LastPlayedDate = now.AddDays(-1) } }
            }
            }))));
            var just = new MediaItem { Id = "just", RunTimeTicks = runtime }; var waiting = new MediaItem { Id = "waiting", RunTimeTicks = runtime };
            await LastPlace.AskAsync(client, store, [just, waiting], kept: false);
            Assert(just.UserData.PlaybackPositionTicks == 50 * minute && waiting.UserData.PlaybackPositionTicks == 15 * minute, $"This device's: {just.UserData.PlaybackPositionTicks / minute} and {waiting.UserData.PlaybackPositionTicks / minute} min");
        });
        await Test("Reprise : Jellyfin muet ou en panne, la place connue sert sans attendre plus que la patience", async () =>
        {
            var store = Store("place-silent"); var minute = 60 * TimeSpan.TicksPerSecond;
            store.Enqueue("stop", Report(30 * minute) with { ItemId = "film" }, DateTimeOffset.UtcNow.AddDays(-1));
            while (store.Peek() is { } entry) store.Acknowledge(entry.Id);
            MediaItem Copy() => new() { Id = "film", RunTimeTicks = 120 * minute, UserData = new() { PlaybackPositionTicks = 10 * minute, LastPlayedDate = DateTimeOffset.UtcNow.AddDays(-3) } };
            var late = new TaskCompletionSource<HttpResponseMessage>();
            using var silent = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(_ => late.Task));
            var clock = System.Diagnostics.Stopwatch.StartNew(); var kept = Copy();
            await LastPlace.AskAsync(silent, store, [kept], kept: true, TimeSpan.FromMilliseconds(80));
            Assert(clock.ElapsedMilliseconds < 1_500 && kept.UserData.PlaybackPositionTicks == 30 * minute, $"The place this device last had: {kept.UserData.PlaybackPositionTicks / minute} min in {clock.ElapsedMilliseconds} ms");
            // The answer that comes once the title plays changes nothing under it.
            late.SetResult(JsonResponse(new { Items = new[] { new { Id = "film", UserData = new { PlaybackPositionTicks = minute } } } })); await Task.Delay(60);
            Assert(kept.UserData.PlaybackPositionTicks == 30 * minute, "A late answer is dropped");
            using var broken = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))));
            kept = Copy(); await LastPlace.AskAsync(broken, store, [kept], kept: true);
            Assert(kept.UserData.PlaybackPositionTicks == 30 * minute, "Jellyfin starting: this device's place");
            kept = Copy(); await LastPlace.AskAsync(null, store, [kept], kept: true);
            Assert(kept.UserData.PlaybackPositionTicks == 30 * minute, "No account open: this device's place");
        });
        await Test("Fiche ouverte : redessinée quand une place, un « vu », un favori ou un épisode change, pas sinon (B1-5)", () =>
        {
            MediaItem Episode(string id, long ticks = 0, bool played = false, bool favorite = false, DateTimeOffset? at = null) =>
                new() { Id = id, Name = "Episode " + id, Type = "Episode", UserData = new() { PlaybackPositionTicks = ticks, Played = played, IsFavorite = favorite, LastPlayedDate = at } };
            var drawn = LastPlace.Marks([Episode("1"), Episode("2")]);
            Assert(drawn == LastPlace.Marks([Episode("1", at: DateTimeOffset.UtcNow), Episode("2")]), "The date of the last play alone shows nothing");
            foreach (var other in new[] { new[] { Episode("1", ticks: 5), Episode("2") }, [Episode("1", played: true), Episode("2")], [Episode("1", favorite: true), Episode("2")], [Episode("1")], [Episode("1"), Episode("2") with { Name = "Renamed" }] })
                Assert(drawn != LastPlace.Marks(other), "Said the same: " + LastPlace.Marks(other));
            return Task.CompletedTask;
        });
        await Test("Marquage vu : échec puis reprise sans renvoyer l’arrêt déjà livré", async () =>
        {
            var online = false; var stops = 0; var marks = 0;
            using var client = new JellyfinClient(new("http://localhost/jellyfin/", "u", "Alice", "token", "device"), new Handler(request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("Stopped")) { Interlocked.Increment(ref stops); return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)); }
                Assert(request.Method == HttpMethod.Post && request.RequestUri.PathAndQuery == "/jellyfin/UserPlayedItems/item-1?userId=u", "Incorrect watched API request");
                if (online) Interlocked.Increment(ref marks);
                return Task.FromResult(new HttpResponseMessage(online ? HttpStatusCode.NoContent : HttpStatusCode.ServiceUnavailable));
            }));
            var store = Store("watched-retry"); await using var sync = new SyncService(client, store);
            await sync.RecordAsync("complete", Report(830)); await WaitUntil(() => sync.Error is not null);
            Assert(stops == 1 && store.PendingCount == 1 && store.Peek()?.Kind == "watched", "Successful stop must not be retried");
            var item = new MediaItem { Id = "item-1", RunTimeTicks = 1000 }; store.ApplyLocalProgress([item]);
            Assert(item.UserData.Played && item.Progress == 0, "Waiting for watched request lost the local mark");
            online = true; await sync.FlushAsync(); await WaitUntil(() => store.PendingCount == 0);
            Assert(stops == 1 && marks == 1, "Watched retry duplicated the stop or lost the mark");
        });
        await Test("Synchronisation : un rapport refusé définitivement ne bloque pas la file", async () =>
        {
            var received = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(request =>
            {
                received.Add(request.RequestUri!.AbsolutePath);
                return Task.FromResult(new HttpResponseMessage(received.Count == 1 ? HttpStatusCode.NotFound : HttpStatusCode.NoContent));
            }));
            var store = Store("permanent-refusal"); await using var sync = new SyncService(client, store);
            await sync.RecordAsync("start", Report()); await sync.RecordAsync("stop", Report(9));
            await WaitUntil(() => store.PendingCount == 0);
            Assert(received.Contains("/Sessions/Playing/Stopped") && sync.Discarded == 1 && sync.PendingCount == 0, "A 404 report blocked later deliveries");
        });
        await Test("Synchronisation : l’arrêt final part avant la fermeture", async () =>
        {
            var received = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(async request =>
            { await Task.Delay(120); lock (received) received.Add(request.RequestUri!.AbsolutePath); return new HttpResponseMessage(HttpStatusCode.NoContent); }));
            var store = Store("final-stop"); var sync = new SyncService(client, store);
            await sync.RecordAsync("start", Report()); await sync.RecordAsync("stop", Report(12));
            await sync.DisposeAsync();
            Assert(received.Contains("/Sessions/Playing/Stopped") && store.PendingCount == 0, "Closing cancelled the stop report");
        });
        await Test("Stockage local en panne : rien ne remonte au lecteur, l’erreur est affichée et la fermeture ne bloque pas", async () =>
        {
            var folder = Path.Combine(testRoot, "broken-storage"); var store = new LibraryStore(folder, "panne");
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent))));
            var sync = new SyncService(client, store);
            // Then the database becomes unopenable (a folder where the file was): every SQLite call fails from now on.
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            var database = Directory.GetFiles(folder, "library-*.db").Single();
            foreach (var file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.CreateDirectory(database);
            await new SyncService(client, store).DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            await sync.RecordAsync("start", Report()).WaitAsync(TimeSpan.FromSeconds(5));
            await sync.RecordAsync("progress", Report(40)).WaitAsync(TimeSpan.FromSeconds(5));
            await sync.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert(sync.Error == SyncService.StorageError, "Storage failure not reported: " + sync.Error);
            // The flush lock must be released even though counting failed, or closing Mira waits for it forever.
            await sync.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        });
        await Test("Rythmes : secours 45 s sans WebSocket et 5 min avec, progression toutes les 10 s en lecture, rien en pause", () =>
        {
            var now = DateTimeOffset.UtcNow;
            Assert(Cadence.RefreshDue(false, now.AddSeconds(-45), now) && Cadence.RefreshDue(false, now.AddSeconds(-42), now) && !Cadence.RefreshDue(false, now.AddSeconds(-30), now), "Without the WebSocket");
            Assert(!Cadence.RefreshDue(true, now.AddSeconds(-45), now) && !Cadence.RefreshDue(true, now.AddMinutes(-4), now) && Cadence.RefreshDue(true, now.AddMinutes(-5), now), "With the WebSocket");
            Assert(Cadence.RefreshDue(true, DateTimeOffset.MinValue, now), "Never refreshed");
            // Offline, the WebSocket open (Jellyfin back from a restart opens it before it answers the pages): not 5 min of « Offline ».
            Assert(Cadence.RefreshDue(true, now.AddSeconds(-45), now, offline: true) && !Cadence.RefreshDue(true, now.AddSeconds(-30), now, offline: true) && Cadence.RefreshDue(false, now.AddSeconds(-45), now, offline: true), "Offline, WebSocket open");
            Assert(Cadence.StartingRetry < TimeSpan.FromSeconds(5) && Cadence.StartingRetry * Cadence.StartingTries >= Cadence.RefreshUnheard, "Jellyfin starting: asked again until the usual pace takes over");
            Assert(Cadence.ProgressDue(false, false, now.AddSeconds(-10), now) && !Cadence.ProgressDue(false, false, now.AddSeconds(-9), now), "Every 10 s while it plays");
            Assert(!Cadence.ProgressDue(false, true, now.AddMinutes(-10), now), "Reported while it stays paused");
            Assert(Cadence.ProgressDue(true, true, now, now) && Cadence.ProgressDue(true, false, now, now), "Pause and resume not reported at once");
            Assert(Cadence.ProgressDue(false, true, DateTimeOffset.MinValue, now), "A seek while paused not reported");
            Assert(new[] { 0, 1, 2, 3, 4, 5, 50 }.Select(x => Cadence.RetryDelay(x).TotalSeconds).SequenceEqual(new double[] { 3, 3, 6, 12, 24, 30, 30 }), "Retry delays");
            return Task.CompletedTask;
        });
        await Test("Ligne d’état : « Hors connexion » gardé jusqu’à ce que Jellyfin réponde de nouveau", () =>
        {
            var failed = DateTimeOffset.Now;
            var (text, warning) = SyncStatus.Describe(0, null, null, failed);
            Assert(text == "○  Hors connexion · cache local" && warning, text);
            // The retry loop's own updates (an older delivery, its error) leave it in place.
            (text, _) = SyncStatus.Describe(0, null, failed.AddMinutes(-1), failed); Assert(text == "○  Hors connexion · cache local", text);
            (text, _) = SyncStatus.Describe(2, "En attente de Jellyfin", null, failed); Assert(text == "○  Hors connexion · 2 envois en attente", text);
            // A report delivered after the failure: Jellyfin answers again.
            (text, warning) = SyncStatus.Describe(0, null, failed.AddSeconds(5), failed); Assert(text.StartsWith("●  Synchronisé à ") && !warning, text);
            (text, warning) = SyncStatus.Describe(0, null, null, null); Assert(text == "●  Connecté à Jellyfin" && !warning, text);
            (text, warning) = SyncStatus.Describe(1, SyncService.StorageError, null, null); Assert(text == "◌  1 envoi en attente · " + SyncService.StorageError && warning, text);
            (text, warning) = SyncStatus.Describe(0, SyncService.StorageError, null, null); Assert(text == "◌  " + SyncService.StorageError && warning, text);
            return Task.CompletedTask;
        });
        await Test("Synchronisation : un envoi échoué est réessayé seul, et aussitôt quand Jellyfin répond de nouveau", async () =>
        {
            var online = false; TaskCompletionSource? stall = null;
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(async _ =>
            {
                // Jellyfin's answer is settled when the request leaves; a stalled one comes back later all the same.
                var answer = Volatile.Read(ref online) ? HttpStatusCode.NoContent : HttpStatusCode.ServiceUnavailable;
                if (Interlocked.Exchange(ref stall, null) is { } held) await held.Task;
                return new HttpResponseMessage(answer);
            }));
            var store = Store("retry-signal"); await using var sync = new SyncService(client, store);
            await sync.RecordAsync("start", Report()); await WaitUntil(() => sync.Error is not null);
            // Nothing new recorded: the loop tries again by itself, 3 s later.
            Volatile.Write(ref online, true); await WaitUntil(() => store.PendingCount == 0, 6);
            // A flush that finds another one under way (a wake while a failed send is ending: its error written, its turn
            // not yet given back) is not lost: the one under way tries once more when it ends, without waiting 3 s for the loop.
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref online, false); Volatile.Write(ref stall, gate);
            await sync.RecordAsync("progress", Report(4)); await WaitUntil(() => Volatile.Read(ref stall) is null);
            Volatile.Write(ref online, true); var skipped = Stopwatch.StartNew();
            await sync.FlushAsync().WaitAsync(TimeSpan.FromSeconds(1)); gate.SetResult();
            await WaitUntil(() => store.PendingCount == 0, 6);
            Assert(skipped.Elapsed < TimeSpan.FromSeconds(1.5), "A flush skipped while another failed was lost: " + skipped.Elapsed);
            // Offline again, a failure, then Jellyfin answers: Wake sends at once, without waiting for the next try,
            // even right after the failure, while the loop is still waking up for that report: a wake lost there waited 3 s.
            // Every core kept busy, as on a loaded runner, so that the loop wakes up late.
            var busy = true;
            var spinners = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => new Thread(() => { while (Volatile.Read(ref busy)) { } }) { IsBackground = true }).ToList();
            spinners.ForEach(x => x.Start());
            try
            {
                for (var round = 0; round < 20; round++)
                {
                    Volatile.Write(ref online, false); await sync.RecordAsync("progress", Report(5 + round)); await WaitUntil(() => sync.Error is not null && sync.PendingCount == 1);
                    Volatile.Write(ref online, true); var watch = Stopwatch.StartNew(); sync.Wake();
                    await WaitUntil(() => store.PendingCount == 0, 6);
                    Assert(watch.Elapsed < TimeSpan.FromSeconds(1.5), $"Wake did not send at once (round {round}): " + watch.Elapsed);
                }
            }
            finally { Volatile.Write(ref busy, false); spinners.ForEach(x => x.Join()); }
        });
        await Test("Tes choix gardés sur ton Jellyfin : ce qui change ici, le plus récent l'emporte, comme Mira web (tests/fixtures/choices.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            var fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "choices.json")))!;
            foreach (var row in fixture["capture"]!.AsArray())
            {
                var got = AccountChoices.Capture(row!["doc"], (JsonObject)row["local"]!, row["now"]!.GetValue<long>());
                Assert(AccountChoices.Same(got, row["expected"]), $"{row["name"]}: {got.ToJsonString()}");
            }
            foreach (var row in fixture["merge"]!.AsArray())
            {
                var got = AccountChoices.Merge(row!["doc"], row["remote"]);
                Assert(AccountChoices.Same(got, row["expected"]), $"{row["name"]}: {got.ToJsonString()}");
                Assert(AccountChoices.Differs(got, row["remote"]) == row["differs"]!.GetValue<bool>(), $"{row["name"]}: Jellyfin told or not");
            }
            foreach (var row in fixture["apply"]!.AsArray())
            {
                var got = AccountChoices.Apply(row!["doc"]); var expected = row["expected"]!;
                Assert(AccountChoices.Same(got["settings"], expected["settings"]) && AccountChoices.Same(got["tracks"], expected["tracks"]) && AccountChoices.Same(got["hidden"], expected["hidden"]), $"{row["name"]}: {got.ToJsonString()}");
                Assert(((JsonObject)got["tracks"]!).Select(x => x.Key).SequenceEqual(expected["order"]!.AsArray().Select(x => x!.GetValue<string>())), "Tracks out of order: " + got["tracks"]!.ToJsonString());
            }
            // The newest only, by name on a tie: the same entries go on every device.
            var many = new JsonObject();
            for (var i = 0; i < AccountChoices.TrackLimit + 5; i++) many["s" + i] = new JsonObject { ["audio"] = "jpn", ["subtitles"] = false, ["at"] = i == 0 ? 1000 : i };
            var kept = (JsonObject)AccountChoices.Merge(new JsonObject { ["seen"] = true }, new JsonObject { ["tracks"] = many })["tracks"]!;
            Assert(kept.Count == AccountChoices.TrackLimit && kept.ContainsKey("s0") && kept.ContainsKey("s6") && !kept.ContainsKey("s5") && !kept.ContainsKey("s1"), "Tracks kept: " + kept.Count);
            var tied = new JsonObject();
            for (var i = 0; i <= AccountChoices.HiddenLimit; i++) tied[$"m{i:000}"] = new JsonObject { ["hidden"] = true, ["at"] = 5 };
            var hidden = (JsonObject)AccountChoices.Merge(null, new JsonObject { ["hidden"] = tied })["hidden"]!;
            Assert(hidden.ContainsKey("m000") && !hidden.ContainsKey($"m{AccountChoices.HiddenLimit}"), "Hidden kept on a tie");
            // A series' tracks, as Windows and Mac keep them, and back.
            var memory = new TrackMemory("jpn", "Japonais", true, "fre", "Panneaux", true);
            Assert(AccountChoices.Memory(AccountChoices.Track(memory)) == memory && AccountChoices.Memory(AccountChoices.Track(memory with { Subtitles = false })) == new TrackMemory("jpn", "Japonais", false, null, null, false), "Tracks changed on the way");
            return Task.CompletedTask;
        });
        await Test("Tes choix gardés sur ton Jellyfin : un appareil les envoie, l'autre les retrouve, les autres préférences de Jellyfin restent", async () =>
        {
            var stored = """{"Id":"x","SortBy":"SortName","CustomPrefs":{"chromecastVersion":"stable","skipForwardLength":"30000"},"Client":"mira"}""";
            var posts = 0; var paths = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(async request =>
            {
                paths.Add(request.Method + " " + request.RequestUri!.PathAndQuery);
                if (request.Method == HttpMethod.Post) { stored = await request.Content!.ReadAsStringAsync(); posts++; return new HttpResponseMessage(HttpStatusCode.NoContent); }
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(stored, Encoding.UTF8, "application/json") };
            }));
            const string Audio = "jpn,ja,fre,fra,fr,eng,en", Subtitles = "fre,fra,fr,eng,en";
            // The PC: a choice of tracks and a title removed before this version, French audio chosen in its settings.
            var pc = Store("choices-pc");
            pc.RememberTracks("serie-1", new TrackMemory("jpn", null, true, "fre", "Complet", false));
            pc.HideFromResume("film-1", DateTimeOffset.FromUnixTimeMilliseconds(1_760_000_000_000));
            var update = await AccountChoices.SyncAsync(client, pc, () => ("fre,fra,fr", Subtitles, false), CancellationToken.None);
            Assert(posts == 1 && !update.SettingsChanged && update.Hidden is null, "First sync of the PC: " + posts);
            Assert(paths[0] == "GET /DisplayPreferences/mira?userId=user-1&client=mira", paths[0]);
            var sent = JsonNode.Parse(stored)!;
            Assert(sent["SortBy"]!.GetValue<string>() == "SortName" && sent["CustomPrefs"]!["chromecastVersion"]!.GetValue<string>() == "stable", "Jellyfin's own preferences lost: " + stored);
            // Nothing new: Jellyfin is not told again.
            await AccountChoices.SyncAsync(client, pc, () => ("fre,fra,fr", Subtitles, false), CancellationToken.None);
            Assert(posts == 1, "Told Jellyfin without a change");
            // The Mac, signed in for the first time: what Jellyfin keeps wins over its defaults.
            var mac = Store("choices-mac");
            update = await AccountChoices.SyncAsync(client, mac, () => (Audio, Subtitles, false), CancellationToken.None);
            Assert(update.AudioLanguage == "fre,fra,fr" && update.SubtitleLanguage is null && update.AutoSkip is null, "Mac settings: " + update);
            Assert(mac.TracksOf("serie-1") == new TrackMemory("jpn", null, true, "fre", "Complet", false), "Mac tracks: " + mac.TracksOf("serie-1"));
            Assert(update.Hidden is { } macHidden && macHidden.Keys.SequenceEqual(["film-1"]) && mac.HiddenFromResume()["film-1"].ToUnixTimeMilliseconds() == 1_760_000_000_000, "Mac hidden");
            // The Mac puts the film back and turns the intros on: the PC follows.
            mac.HideFromResume("film-1", null);
            await AccountChoices.SyncAsync(client, mac, () => ("fre,fra,fr", Subtitles, true), CancellationToken.None);
            update = await AccountChoices.SyncAsync(client, pc, () => ("fre,fra,fr", Subtitles, false), CancellationToken.None);
            Assert(update.AutoSkip == true && update.Hidden is { Count: 0 } && pc.HiddenFromResume().Count == 0, "PC after the Mac: " + update);
        });
        await Test("Tes choix gardés sur ton Jellyfin : deux profils sur un PC, chacun garde ses langues et « Passer les génériques »", async () =>
        {
            const string Japanese = "jpn,ja,eng,en", French = "fre,fra,fr,eng,en", German = "ger,deu,de,eng,en";
            var jellyfin = new AccountsOnJellyfin(); var pc = new SharedPc(jellyfin, Store, "profiles-");
            // Alex on this PC: Japanese first, the openings skipped.
            pc.Open("alex"); await pc.SyncAsync();
            pc.Choose(Japanese, "eng,en", skip: true); await pc.SyncAsync();
            Assert(jellyfin.Kept("alex") == (Japanese, "eng,en", true), "Alex's choices on Jellyfin: " + jellyfin.Kept("alex"));

            // Sam's profile, who never chose anything: Mira's own settings, and nothing sent in Sam's name.
            pc.Open("sam");
            Assert(pc.Uses == (PlayerSettings.DefaultAudioLanguage, PlayerSettings.DefaultSubtitleLanguage, false), "Sam's profile opened with: " + pc.Uses);
            await pc.SyncAsync();
            Assert(jellyfin.Posts("sam") == 0, "Sent for Sam, who chose nothing: " + jellyfin.Kept("sam"));
            pc.Choose(French, "fre,fra,fr", skip: false); await pc.SyncAsync();
            Assert(jellyfin.Kept("sam") == (French, "fre,fra,fr", null), "Sam's choices on Jellyfin: " + jellyfin.Kept("sam"));

            // Back to Alex, nothing touched: Alex's at once, before Jellyfin is asked, and Jellyfin is told nothing.
            var posts = jellyfin.Posts("alex");
            pc.Open("alex");
            Assert(pc.Uses == (Japanese, "eng,en", true), "Back to Alex's profile, this PC uses: " + pc.Uses);
            await pc.SyncAsync();
            Assert(pc.Uses == (Japanese, "eng,en", true) && jellyfin.Kept("alex") == (Japanese, "eng,en", true) && jellyfin.Posts("alex") == posts, $"Back to Alex's profile, Jellyfin has: {jellyfin.Kept("alex")}, told {jellyfin.Posts("alex") - posts} time(s)");

            // Alex's iPhone changed the audio while Sam watched here: it wins over what this PC had kept.
            pc.Open("sam"); await pc.SyncAsync();
            jellyfin.Choose("alex", "audioLanguages", German);
            pc.Open("alex"); await pc.SyncAsync();
            Assert(pc.Uses == (German, "eng,en", true) && jellyfin.Kept("alex") == (German, "eng,en", true), $"After the iPhone: here {pc.Uses}, Jellyfin {jellyfin.Kept("alex")}");

            // Noa, never opened here, who chose on another device: hers come, nothing goes.
            jellyfin.Choose("noa", "subtitleLanguages", German);
            pc.Open("noa"); await pc.SyncAsync();
            Assert(pc.Uses == (PlayerSettings.DefaultAudioLanguage, German, false) && jellyfin.Posts("noa") == 0, $"Noa's profile: {pc.Uses}, told {jellyfin.Posts("noa")} time(s)");

            // Chosen just before the profile is left, no sync yet: kept with its account, sent at its next opening.
            pc.Choose(French, German, skip: false); pc.Leave(); pc.Open("sam");
            Assert(pc.Uses == (French, "fre,fra,fr", false), "Sam after Noa: " + pc.Uses);
            await pc.SyncAsync(); pc.Open("noa");
            Assert(pc.Uses == (French, German, false), "Noa's last choice, made as her profile was left: " + pc.Uses);
            await pc.SyncAsync();
            Assert(jellyfin.Kept("noa") == (French, German, null), "Noa's last choice on Jellyfin: " + jellyfin.Kept("noa"));

            // A month without Alex's profile: what this PC kept of it is not forgotten with the pages.
            pc.Cache("alex").Prune(DateTimeOffset.UtcNow.AddDays(31)); pc.Open("alex");
            Assert(pc.Uses == (German, "eng,en", true), "Alex after a month away: " + pc.Uses);
        });
        await Test("Tes choix gardés sur ton Jellyfin : le profil change pendant que Jellyfin répond, rien de l'un n'est noté pour l'autre", async () =>
        {
            const string Japanese = "jpn,ja,eng,en", French = "fre,fra,fr,eng,en";
            var jellyfin = new AccountsOnJellyfin(); var pc = new SharedPc(jellyfin, Store, "late-");
            pc.Open("sam"); pc.Choose(French, "fre,fra,fr", skip: false); await pc.SyncAsync();
            pc.Leave(); pc.Open("alex"); pc.Choose(Japanese, "eng,en", skip: true); await pc.SyncAsync();
            var posts = jellyfin.Posts("alex");
            jellyfin.Answering = () => pc.Open("sam");
            var stopped = false;
            try { await pc.SyncAsync(); } catch (OperationCanceledException) { stopped = true; }
            jellyfin.Answering = null;
            var kept = AccountChoices.Apply(AccountChoices.Document(pc.Cache("alex")))["settings"]!;
            Assert(stopped && (string?)kept["audioLanguages"] == Japanese && jellyfin.Posts("alex") == posts, $"Alex's kept audio: {kept["audioLanguages"]}, told {jellyfin.Posts("alex") - posts} time(s), stopped {stopped}");
            pc.Open("alex"); await pc.SyncAsync();
            Assert(jellyfin.Kept("alex") == (Japanese, "eng,en", true), "Alex's choices on Jellyfin: " + jellyfin.Kept("alex"));
        });
        await Test("Tes choix gardés sur ton Jellyfin : un envoi refusé ou coupé ne fait pas passer les anciens réglages pour un choix fait ici", async () =>
        {
            const string Japanese = "jpn,ja,eng,en", French = "fre,fra,fr,eng,en", German = "ger,deu,de,eng,en";
            var jellyfin = new AccountsOnJellyfin(); var pc = new SharedPc(jellyfin, Store, "refused-");
            async Task<bool> StoppedAsync() { try { await pc.SyncAsync(); return false; } catch (HttpRequestException) { return true; } }
            pc.Open("alex"); await pc.SyncAsync(); pc.Choose(Japanese, "eng,en", skip: false); await pc.SyncAsync();
            // German on Alex's iPhone, then the openings skipped here: both to put together, and Jellyfin refuses what is sent.
            jellyfin.Choose("alex", "audioLanguages", German); pc.Choose(Japanese, "eng,en", skip: true);
            jellyfin.Sending = () => throw new HttpRequestException("refused");
            var stopped = await StoppedAsync(); jellyfin.Sending = null;
            await pc.SyncAsync();
            Assert(stopped && pc.Uses == (German, "eng,en", true) && jellyfin.Kept("alex") == (German, "eng,en", true), $"After a refused sending ({stopped}): here {pc.Uses}, Jellyfin {jellyfin.Kept("alex")}");

            // The same cut by the account being left, one more choice made as Jellyfin was told; Alex opened again at once
            // (another address of the same Jellyfin, a party left).
            jellyfin.Choose("alex", "subtitleLanguages", French); pc.Choose(Japanese, "eng,en", skip: true);
            jellyfin.Sending = () => { pc.Choose(Japanese, "eng,en", skip: false); pc.Leave(); throw new HttpRequestException("cut"); };
            stopped = await StoppedAsync(); jellyfin.Sending = null;
            pc.Open("alex"); await pc.SyncAsync();
            Assert(stopped && pc.Uses == (Japanese, French, false) && jellyfin.Kept("alex") == (Japanese, French, false), $"Left while Jellyfin was told ({stopped}): here {pc.Uses}, Jellyfin {jellyfin.Kept("alex")}");
        });
        await Test("Tes choix gardés sur ton Jellyfin : réglages de la 0.9.34, qui ne disent pas à quel compte ils sont", async () =>
        {
            const string Japanese = "jpn,ja,eng,en", French = "fre,fra,fr,eng,en", German = "ger,deu,de,eng,en";
            static PlayerSettings Old(string audio, bool skip = false) => JsonSerializer.Deserialize<PlayerSettings>(JsonSerializer.Serialize(new { AudioLanguage = audio, SubtitleLanguage = "eng,en", AutoSkip = skip }), Mira.Core.Json.Options)!;
            Assert(Old(French).ChoicesOf == "" && JsonSerializer.Deserialize<PlayerSettings>(JsonSerializer.Serialize(new PlayerSettings { ChoicesOf = "alex" }, Mira.Core.Json.Options), Mira.Core.Json.Options)!.ChoicesOf == "alex", "The account of the settings, read and kept");

            // One account, as nearly everyone: signed in when the previous version closed (LoadSettings says whose they are),
            // with a change of its last second. Nothing moves here, and that change goes to Jellyfin.
            var jellyfin = new AccountsOnJellyfin(); var pc = new SharedPc(jellyfin, Store, "one-") { Settings = Old(French) };
            pc.Settings.ChoicesOf = "alex"; pc.Open("alex"); await pc.SyncAsync();
            pc.Settings = Old(French, skip: true); pc.Settings.ChoicesOf = "alex";
            pc.Open("alex"); await pc.SyncAsync();
            Assert(pc.Uses == (French, "eng,en", true) && jellyfin.Kept("alex") == (French, "eng,en", true), $"One account: here {pc.Uses}, Jellyfin {jellyfin.Kept("alex")}");

            // Signed out before the update: the first account opened takes them. Never opened here, what its Jellyfin keeps wins…
            jellyfin = new(); jellyfin.Choose("alex", "audioLanguages", German);
            pc = new SharedPc(jellyfin, Store, "first-") { Settings = Old(French) }; pc.Open("alex");
            Assert(pc.Uses == (French, "eng,en", false) && pc.Settings.ChoicesOf == "alex", "First account opened: " + pc.Uses);
            await pc.SyncAsync();
            Assert(pc.Uses == (German, "eng,en", false) && jellyfin.Kept("alex").Audio == German, $"Jellyfin's, newer: here {pc.Uses}, Jellyfin {jellyfin.Kept("alex")}");
            // … and with nothing on Jellyfin, they stay.
            jellyfin = new(); pc = new SharedPc(jellyfin, Store, "kept-") { Settings = Old(French) }; pc.Open("alex"); await pc.SyncAsync();
            Assert(pc.Uses == (French, "eng,en", false) && jellyfin.Kept("alex").Audio == French, $"Kept: here {pc.Uses}, Jellyfin {jellyfin.Kept("alex")}");

            // An account this PC already knows: what it kept of it, not whatever the file holds (another profile's, or
            // Mira's own after a file that could not be read).
            pc.Settings = Old(Japanese, skip: true); pc.Open("alex"); await pc.SyncAsync();
            Assert(pc.Uses == (French, "eng,en", false) && jellyfin.Kept("alex") == (French, "eng,en", null), $"Already known here: {pc.Uses}, Jellyfin {jellyfin.Kept("alex")}");
        });
    }
}
/// <summary>What Jellyfin keeps for each account (its display preferences « mira »), as « Tes choix gardés » reads and writes it.</summary>
internal sealed class AccountsOnJellyfin
{
    private readonly Dictionary<string, string> _preferences = []; private readonly Dictionary<string, int> _posts = [];
    /// <summary>Done while Jellyfin answers, once: another profile opened meanwhile.</summary>
    public Action? Answering { get; set; }
    /// <summary>Done as something is sent to Jellyfin, before it takes it: refused, or cut, by throwing.</summary>
    public Action? Sending { get; set; }
    public int Posts(string account) => _posts.GetValueOrDefault(account);
    public JellyfinClient Client(string account) => new(new("http://localhost/", account, account, "secret", "pc"), new Handler(async request =>
    {
        if (request.Method == HttpMethod.Post) { Sending?.Invoke(); _preferences[account] = await request.Content!.ReadAsStringAsync(); _posts[account] = Posts(account) + 1; return new HttpResponseMessage(HttpStatusCode.NoContent); }
        Answering?.Invoke();
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(_preferences.GetValueOrDefault(account, """{"Id":"x","CustomPrefs":{}}"""), Encoding.UTF8, "application/json") };
    }));
    /// <summary>What it keeps of an account's settings; null: nothing.</summary>
    public (string? Audio, string? Subtitles, bool? Skip) Kept(string account)
    {
        var settings = AccountChoices.Read(JsonNode.Parse(_preferences.GetValueOrDefault(account, "{}"))?["CustomPrefs"]?[AccountChoices.Preference])["settings"]!;
        return ((string?)settings["audioLanguages"]?["value"], (string?)settings["subtitleLanguages"]?["value"], (bool?)settings["autoSkip"]?["value"]);
    }
    /// <summary>A choice made now on another device of the account.</summary>
    public void Choose(string account, string setting, string value)
    {
        var whole = JsonNode.Parse(_preferences.GetValueOrDefault(account, """{"Id":"x","CustomPrefs":{}}"""))!;
        var choices = AccountChoices.Read(whole["CustomPrefs"]![AccountChoices.Preference]);
        choices["settings"]![setting] = new JsonObject { ["value"] = value, ["at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1 };
        whole["CustomPrefs"]![AccountChoices.Preference] = choices.ToJsonString(); _preferences[account] = whole.ToJsonString();
    }
}
/// <summary>A PC as Mira for Windows and Mac hold it: one file of settings for every account opened on it, one cache for each.</summary>
internal sealed class SharedPc(AccountsOnJellyfin jellyfin, Func<string, LibraryStore> store, string name)
{
    private string _account = "";
    public PlayerSettings Settings { get; set; } = new();
    public (string Audio, string Subtitles, bool Skip) Uses => (Settings.AudioLanguage, Settings.SubtitleLanguage, Settings.AutoSkip);
    public LibraryStore Cache(string account) => store(name + account);
    public void Open(string account) { _account = account; AccountChoices.Open(Settings, account, AccountChoices.Document(Cache(account))); }
    public void Leave() { if (AccountChoices.Of(Settings, _account) is { } choices) AccountChoices.Keep(Cache(_account), choices); }
    // Two choices in the same millisecond would be a tie, which a person never makes.
    public void Choose(string audio, string subtitles, bool skip) { Thread.Sleep(5); (Settings.AudioLanguage, Settings.SubtitleLanguage, Settings.AutoSkip) = (audio, subtitles, skip); }
    public async Task SyncAsync()
    {
        var account = _account; using var client = jellyfin.Client(account);
        var update = await AccountChoices.SyncAsync(client, Cache(account), () => AccountChoices.Of(Settings, account), CancellationToken.None);
        (Settings.AudioLanguage, Settings.SubtitleLanguage, Settings.AutoSkip) = (update.AudioLanguage ?? Settings.AudioLanguage, update.SubtitleLanguage ?? Settings.SubtitleLanguage, update.AutoSkip ?? Settings.AutoSkip);
    }
}
/// <summary>A clock the tests move by hand.</summary>
internal sealed class HandClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}
