using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using Mira.Core;
using Mira.Core.Subtitles;
using Mira.Jellyfin;
using static TestSupport;

/// <summary>
/// What the extension keeps on the server when another program (antivirus, backup, copy) holds a file as it is read
/// (ServerFile, ReadOnce): waited for, never taken for a damaged or an empty one, never written over. And the account of
/// OpenSubtitles, signed in once for every request.
/// </summary>
internal static class HeldFileTests
{
    private const string Item = "90892981f28a0ccb86a6e55a3a0039c6";

    /// <summary>A file of the extension: written sound, opened then changed as Jellyfin would, and whether what it held is there.</summary>
    private sealed record Kept(string Name, Action<string> Write, Action<string> OpenAndChange, Func<string, bool> Sound);

    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-21T20:00:00Z");

    private static List<Kept> Files()
    {
        string Token(string file) => File.ReadAllText(file + ".token");
        return
        [
            new("Mira.home.json", f => new HomeFamily(f, () => Now, 1000).SetPassword("famille-ok"), f => new HomeFamily(f, () => Now, 1000).SetDownload(Item, true),
                f => new HomeFamily(f, () => Now, 1000).On),
            new("Mira.home-tailnet.json", f => new HomeTailnet(f, () => Now).SetClient("kAbC123CNTRL", "tskey-client-kAbC123CNTRL-secret"), f => new HomeTailnet(f, () => Now).RemoveAll(),
                f => new HomeTailnet(f, () => Now).Client == ("kAbC123CNTRL", "tskey-client-kAbC123CNTRL-secret")),
            new("Mira.invites.json", f => new GuestInvites(f, () => Now).PartyOf("h", "Sam"), f => new GuestInvites(f, () => Now).SetAddress("https://maison-pc.tail1234.ts.net"),
                f => File.ReadAllText(f).Contains("\"Sam\"", StringComparison.Ordinal)),
            new("Mira.friends.json", f => File.WriteAllText(f + ".token", new FriendInvites(f, () => Now).Invite(Item, "Alex", "kKey1", HomeTailnet.FriendTag, Now + FriendInvites.Life)!.Value.Token),
                f => new FriendInvites(f, () => Now).FriendTagRefused = true, f => Token(f).Length > 0 && new FriendInvites(f, () => Now).Invites().Count == 1),
            new("Mira.follows.json", f => new TorLinkRelay(() => Now, f).Follow(Item, "Frieren", null), f => new TorLinkRelay(() => Now, f).Follow(Item.Replace('9', '8'), "Dandadan", null),
                f => new TorLinkRelay(() => Now, f).Follows().Any(x => x.Name == "Frieren")),
            new("Mira.subtitles.json", f => new SubtitleConfig(f).Update(new() { ["subDl"] = new System.Text.Json.Nodes.JsonObject { ["apiKey"] = "subdl-key" } }), f => new SubtitleConfig(f).Update(new() { ["enabled"] = true }),
                f => new SubtitleConfig(f).Current.SubDl.ApiKey == "subdl-key"),
            new("Mira.subtitles-queue.json", f => new SubtitleQueue(f, () => Now).Add(Item, "fre"), f => new SubtitleQueue(f, () => Now).Add("other", "fre"), f => new SubtitleQueue(f, () => Now).Count >= 1
                && File.ReadAllText(f).Contains(Item, StringComparison.Ordinal)),
            new("Mira.subtitles-journal.json", f => new SubtitleJournal(f).Add(new(Now, Item, "Dune", "fre", "kept")), f => new SubtitleJournal(f).Add(new(Now, "other", "Alien", "fre", "kept")),
                f => new SubtitleJournal(f).Recent().Any(x => x.Name == "Dune")),
            new("Mira.subtitles-sync.json", f => new SubtitleSyncKept(f).Keep(Guid.Parse(Item), new("in:2", "1-1", 0.2, 1)), f => new SubtitleSyncKept(f).Keep(Guid.NewGuid(), new("in:3", "1-1", 0.2, 1)),
                f => new SubtitleSyncKept(f).Of(Guid.Parse(Item)).Count == 1),
            new("Mira.proof.key", f => File.WriteAllBytes(f + ".token", ProofSecrets.Read(f)!), f => ProofSecrets.Read(f), f => ProofSecrets.Read(f)!.SequenceEqual(File.ReadAllBytes(f + ".token"))),
        ];
    }

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Fichiers de l’extension : tenus par un autre programme, jamais pris pour abîmés ni réécrits", () =>
        {
            var root = Path.Combine(run.Root, "held-files");
            Directory.CreateDirectory(root);
            var patience = ServerFile.Patience;
            ServerFile.Patience = TimeSpan.FromMilliseconds(100);
            var lost = new List<string>();
            foreach (var kept in Files())
            {
                var file = Path.Combine(root, kept.Name);
                kept.Write(file);
                var before = File.ReadAllBytes(file);
                using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    // Not known for now: said so (IOException), or kept in memory only.
                    try { kept.OpenAndChange(file); }
                    catch (IOException) { }
                }
                if (Directory.GetFiles(root, kept.Name + ".bad-*").Length > 0) lost.Add(kept.Name + ": put aside");
                else if (!File.ReadAllBytes(file).SequenceEqual(before)) lost.Add(kept.Name + ": written over");
                else if (!kept.Sound(file)) lost.Add(kept.Name + ": forgotten");
            }
            ServerFile.Patience = patience;
            Assert(lost.Count == 0, string.Join(", ", lost));
            return Task.CompletedTask;
        });

        await Test("Fichiers de l’extension : attendus un instant, puis relus une fois libres, sans attendre derrière chaque demande", async () =>
        {
            var root = Path.Combine(run.Root, "held-files-later");
            Directory.CreateDirectory(root);
            var (patience, again) = (ServerFile.Patience, ReadOnce<HomeFamily>.Again);
            try
            {
                // Freed while it is waited for: read as if nothing had happened.
                var home = Path.Combine(root, "Mira.home.json");
                new HomeFamily(home, () => Now, 1000).SetPassword("famille-ok");
                ServerFile.Patience = TimeSpan.FromSeconds(20);
                var holder = new FileStream(home, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                var opening = Task.Run(() => new HomeFamily(home, () => Now, 1000).On);
                await Task.Delay(200);
                Assert(!opening.IsCompleted, "Waited for");
                holder.Dispose();
                Assert(await opening, "Read once free");

                // Held longer: said each time, tried once, then read.
                ServerFile.Patience = TimeSpan.Zero;
                ReadOnce<HomeFamily>.Again = TimeSpan.FromHours(1);
                var tries = 0;
                var once = new ReadOnce<HomeFamily>(() => { tries++; return new HomeFamily(home, () => Now, 1000); });
                string Said() { try { return once.Value.On ? "on" : "off"; } catch (FileHeldException ex) { return Path.GetFileName(ex.File); } }
                using (new FileStream(home, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert(Said() == "Mira.home.json" && Said() == "Mira.home.json" && tries == 1, "Said held, tried once: " + tries);
                ReadOnce<HomeFamily>.Again = TimeSpan.Zero;
                Assert(Said() == "on" && Said() == "on" && tries == 2, "Read once free, then kept: " + tries);

                // The journal, never in the way: what it adds meanwhile comes after what its file already said.
                ReadOnce<List<SubtitleJournalEntry>>.Again = TimeSpan.Zero;
                var journal = Path.Combine(root, "Mira.subtitles-journal.json");
                new SubtitleJournal(journal).Add(new(Now, Item, "Dune", "fre", "kept"));
                var running = new SubtitleJournal(journal);
                using (new FileStream(journal, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    running.Add(new(Now, Item, "Alien", "fre", "kept"));
                    Assert(running.Recent().Select(x => x.Name).SequenceEqual(["Alien"]), "Held");
                }
                running.Add(new(Now, Item, "Heat", "fre", "kept"));
                Assert(new SubtitleJournal(journal).Recent().Select(x => x.Name).SequenceEqual(["Heat", "Alien", "Dune"]), "All of it, in order: " + string.Join(", ", new SubtitleJournal(journal).Recent().Select(x => x.Name)));
            }
            finally { ServerFile.Patience = patience; ReadOnce<HomeFamily>.Again = again; ReadOnce<List<SubtitleJournalEntry>>.Again = again; }
        });

        await Test("Fichiers de l’extension : vraiment abîmés, mis de côté comme avant", () =>
        {
            var root = Path.Combine(run.Root, "damaged-files");
            Directory.CreateDirectory(root);
            foreach (var kept in Files().Take(5))
            {
                var file = Path.Combine(root, kept.Name);
                File.WriteAllText(file, "{ \"password\": ");
                kept.OpenAndChange(file);
                Assert(Directory.GetFiles(root, kept.Name + ".bad-*") is [var bad] && File.ReadAllText(bad) == "{ \"password\": ", kept.Name + ": put aside");
            }
            return Task.CompletedTask;
        });

        await Test("OpenSubtitles : le compte connecté une seule fois pour toutes les demandes", async () =>
        {
            int logins = 0, downloads = 0;
            var ended = false;
            var sent = new List<string>();
            using var http = new HttpClient(new Handler(async request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                var auth = request.Headers.Authorization?.Parameter;
                sent.Add($"{path} {auth}".Trim());
                if (path == "/api/v1/login")
                {
                    logins++;
                    return (await request.Content!.ReadAsStringAsync()).Contains("wrong", StringComparison.Ordinal) ? new(HttpStatusCode.Unauthorized) { Content = new StringContent("""{"message":"Error, invalid username/password"}""") } : JsonResponse(new { token = "jwt-" + logins });
                }
                if (path == "/api/v1/download")
                {
                    downloads++;
                    return ended && auth == "jwt-1" ? new(HttpStatusCode.Unauthorized) : JsonResponse(new { link = "http://os.test/files/1.srt", remaining = 10 });
                }
                if (path == "/api/v1/subtitles") return JsonResponse(new { total_pages = 1, data = Array.Empty<object>() });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("1\n00:00:01,000 --> 00:00:02,000\nOui\n")) };
            }));
            OpenSubtitlesApi Source(string password = "secret") => new(http, "key", "Mira v0", "alex", password, "http://os.test/api/v1/");
            // As MiraSubtitleProvider: a source made again for each subtitle.
            for (var i = 0; i < 3; i++) await Source().FetchAsync("1", null, null, default);
            Assert(logins == 1 && downloads == 3 && sent.Count(x => x == "/api/v1/download jwt-1") == 3, "Signed in once: " + string.Join(", ", sent));
            // Two at once from a cold start too, and a search never says whose account it is.
            await Task.WhenAll(Source("other").FetchAsync("1", null, null, default), Source("other").FetchAsync("1", null, null, default));
            Assert(logins == 2, "Two at once: " + string.Join(", ", sent));
            await Source("other").SearchAsync(new SubtitleQuery(false, null, null, "tt0133093", null, null, null, null, null, null, null), "en", default);
            Assert(sent[^1] == "/api/v1/subtitles", "Search: " + sent[^1]);

            // The token ended before its day: signed in again, once.
            logins = 0; ended = true;
            await Source().FetchAsync("1", null, null, default);
            await Source().FetchAsync("1", null, null, default);
            Assert(logins == 2, "Signed in again once: " + logins);

            // A refused account is not asked again for each subtitle; « Test » asks, and a password changed in the settings too.
            logins = 0; ended = false;
            for (var i = 0; i < 3; i++)
            {
                try { await Source("wrong").FetchAsync("1", null, null, default); throw new Exception("Not refused"); }
                catch (SubtitleSourceException ex) { Assert(ex.Refused && ex.Message.Contains("invalid username", StringComparison.Ordinal), "Refused: " + ex.Message); }
            }
            Assert(logins == 1, "Refused once: " + logins);
            try { await Source("wrong").LoginAsync(default, again: true); } catch (SubtitleSourceException) { }
            await Source("right").FetchAsync("1", null, null, default);
            Assert(logins == 3, "Asked by « Test », then the new password: " + logins);
        });
    }
}
