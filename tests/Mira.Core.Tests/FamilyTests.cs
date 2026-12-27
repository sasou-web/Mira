using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Mira.Core;
using Mira.Core.Family;
using Mira.Core.Tailscale;
using Mira.Jellyfin;
using static TestSupport;

/// <summary>
/// « Le foyer » in the apps: the home link the extension makes read back (and nothing else taken for one), the family's
/// side of /Mira/home and its refusals as the apps show them, the home's own Tailscale node and the one host it reaches.
/// </summary>
internal static class FamilyTests
{
    private const string Id = "0123456789abcdef0123456789abcdef";

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        var until = DateTimeOffset.UtcNow.AddHours(48);
        string Made(string address = "http://100.88.12.34:8096", string key = "tskey-auth-kAbC123CNTRL-0123456789abcdef", string name = "Maison") =>
            HomeTailnet.Link(new HomeTailnet.LinkData(1, name, Id, address, key, until.ToUnixTimeSeconds()));

        await Test("Foyer : le lien que fait l’extension se relit, sur sa page comme dans Mira", () =>
        {
            var page = Made();
            Assert(page.StartsWith(HomeLink.Page, StringComparison.Ordinal), "The link's page");
            foreach (var text in new[] { page, HomeLink.App + page[(page.IndexOf('#') + 1)..], "mira://home/#" + page[(page.IndexOf('#') + 1)..] })
            {
                var link = HomeLink.Read(text);
                Assert(link is { Name: "Maison", ServerId: Id, Address: "http://100.88.12.34:8096/", Key: "tskey-auth-kAbC123CNTRL-0123456789abcdef" }, "Read back: " + text[..20]);
                Assert(link!.Host == "100.88.12.34" && !link.Expired(DateTimeOffset.UtcNow) && link.Expired(until.AddSeconds(1)), "Its host and its end");
                Assert(link.Is("01234567-89ab-cdef-0123-456789ABCDEF") && !link.Is("ffffffffffffffffffffffffffffffff") && !link.Is(null), "The server's id, with or without dashes");
            }
            Assert(HomeLink.Read(Made(address: "http://100.88.12.34:8096/jellyfin"))?.Address == "http://100.88.12.34:8096/jellyfin/", "A Jellyfin under a path");
            return Task.CompletedTask;
        });

        await Test("Foyer : le lien d’un autre foyer refusé tant que cet appareil est dans un foyer rejoint par un lien, celui de ce foyer ouvre le hall", () =>
        {
            var link = HomeLink.Read(Made())!;
            HomeMembership In(string server, string? id, bool tailnet = true) => new() { Server = server, ServerId = id, Name = "Maison", Token = "t", DeviceId = "mira-home-0011", ThroughTailnet = tailnet };
            var other = In("http://100.88.12.35:8096/", "ffffffffffffffffffffffffffffffff");
            Assert(link.Blocked(other) && !link.Of(other), "Another home: its node would not move, said before the password");
            Assert(!link.Blocked(null) && !link.Blocked(other with { ThroughTailnet = false }), "No home, or one of this network: the link can be joined");
            Assert(link.Of(In("http://100.88.12.34:8096/", Id)) && !link.Blocked(In("http://100.88.12.34:8096/", Id)), "The same home");
            // A short link says no id: its address.
            var brief = HomeLink.Read(JoinLink.Make(JoinLink.HomeKind, System.Net.IPAddress.Parse("100.88.12.34"), 8096, null, "tskey-auth-kAbC123CNTRL-0123456789abcdef"))!;
            Assert(brief.ServerId.Length == 0 && brief.Of(In("http://100.88.12.34:8096/", Id)) && brief.Blocked(other) && brief.Blocked(In("http://100.88.12.34:8097/", Id)), "The same home by its address");
            Assert(HomeText.InHomeAlready.Contains("rouvre le lien"), HomeText.InHomeAlready);
            return Task.CompletedTask;
        });

        await Test("Foyer : à l’ouverture, le dernier profil tout droit, le hall seulement quand il le faut (tests/fixtures/home-start.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "home-start.json")));
            foreach (var row in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var why = row.GetProperty("why").GetString();
                var h = row.GetProperty("home");
                var home = new HomeMembership
                {
                    Server = "http://192.168.1.42:8096/", Name = "Maison", Token = "t", DeviceId = "mira-home-0011",
                    Current = h.GetProperty("current").GetString(), AskEveryOpening = h.GetProperty("ask").GetBoolean(),
                    Profiles = [.. h.GetProperty("profiles").EnumerateArray().Select(x => new Mira.Core.Family.HomeProfile(x.GetString()!, x.GetString()!, null, false))],
                };
                var s = row.GetProperty("saved");
                Connection? saved = s.ValueKind == JsonValueKind.Null ? null
                    : new(s.GetProperty("server").GetString()!, s.GetProperty("user").GetString()!, "x", "token", s.GetProperty("device").GetString()!);
                var opens = HomeStart.At(home, saved) switch { HomeOpening.LastProfile => "last-profile", HomeOpening.OwnAccount => "own-account", _ => "hall" };
                Assert(opens == row.GetProperty("opens").GetString(), $"{why}: {opens}");
            }
            // « Ask every time Mira opens » kept with the home, off for a home saved before it existed.
            var read = JsonSerializer.Deserialize<HomeMembership>("""{"server":"http://192.168.1.42:8096/","name":"Maison","token":"t","deviceId":"d","current":"sam"}""", Json.Options)!;
            Assert(!read.AskEveryOpening, "Off at first");
            var again = JsonSerializer.Deserialize<HomeMembership>(JsonSerializer.Serialize(read with { AskEveryOpening = true }, Json.Options), Json.Options)!;
            Assert(again.AskEveryOpening, "Kept once on");
            return Task.CompletedTask;
        });

        await Test("Foyer : Jellyfin à une autre adresse, c’est toujours le même foyer, et son adresse suit la session (tests/fixtures/home-start.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "home-start.json")));
            string? Text(JsonElement x, string name) => x.TryGetProperty(name, out var value) ? value.GetString() : null;
            var wrong = new List<string>();
            foreach (var row in fixture.RootElement.GetProperty("moved").EnumerateArray())
            {
                var (why, h, s) = (row.GetProperty("why").GetString(), row.GetProperty("home"), row.GetProperty("saved"));
                var home = new HomeMembership
                {
                    Server = Text(h, "server")!, ServerId = Text(h, "id"), Name = "Maison", Token = "t", DeviceId = "mira-home-0011", ThroughTailnet = h.TryGetProperty("link", out _),
                    Current = "sam", Profiles = [new("sam", "Sam", null, false), new("lina", "Lina", null, false)],
                };
                var saved = new Connection(Text(s, "server")!, Text(s, "user")!, "x", "token", Text(s, "device") ?? "mira-home-0011") { ServerId = Text(s, "id"), Origin = Text(s, "origin"), Home = Text(s, "home") };
                string Opens(HomeMembership x) => HomeStart.At(x, saved) switch { HomeOpening.LastProfile => "last-profile", HomeOpening.OwnAccount => "own-account", _ => "hall" };
                var followed = HomeMove.Follow(home, saved);
                if (Opens(home) != Text(row, "opens") || Opens(followed) != Text(row, "opens")) wrong.Add($"{why}: opens {Opens(home)}, then {Opens(followed)}");
                if (followed.Server != Text(row, "follows")) wrong.Add($"{why}: the home at {followed.Server}");
                // Unchanged: the very same membership, so nothing is written for nothing. Moved: nothing else of it changes.
                if (followed.Server == home.Server ? !ReferenceEquals(followed, home) : !followed.SameHome(home with { ServerId = followed.ServerId }) || !ReferenceEquals(HomeMove.Follow(followed, saved), followed)) wrong.Add($"{why}: another home");
            }
            Assert(wrong.Count == 0, string.Join("\n", wrong));
            return Task.CompletedTask;
        });

        await Test("Foyer : le compte à soi déplacé une deuxième fois emmène encore le foyer", () =>
        {
            var home = new HomeMembership { Server = "http://192.168.1.57:8096/", ServerId = Id, Name = "Maison", Token = "t", DeviceId = "mira-home-0011" };
            var before = new Connection(home.Server, "alex", "Alex", "token", "own-device") { ServerId = Id, Origin = "http://192.168.1.42:8096/" };
            var moved = ServerMove.Moved(before, "http://192.168.1.60:8096/");
            Assert(HomeMove.Follow(home, moved, before).Server == moved.Server, "The home left at " + HomeMove.Follow(home, moved, before).Server);
            // Through Tailscale for now: the home's address stays; an account that was elsewhere takes the home nowhere.
            Assert(ReferenceEquals(HomeMove.Follow(home, ServerMove.Away(before, "http://100.88.12.34:8096/"), before), home), "The home taken to Tailscale");
            var elsewhere = before with { Server = "http://192.168.1.50:8096/" };
            Assert(ReferenceEquals(HomeMove.Follow(home, ServerMove.Moved(elsewhere, "http://192.168.1.60:8096/"), elsewhere), home), "The home taken from an address that was not its own");
            return Task.CompletedTask;
        });

        await Test("Foyer : « Qui regarde ? » cherche Jellyfin ailleurs avant de dire que la maison ne répond pas, par la même preuve", async () =>
        {
            const string user = "5f0c8e0e2b6f4c7a9d1e3b2a4c6d8e0f", other = "7a0c8e0e2b6f4c7a9d1e3b2a4c6d8e0f";
            byte[] secret = [.. Enumerable.Range(0, 32).Select(x => (byte)x)];
            string Key(string of) => Convert.ToBase64String(ServerProof.Key(secret, of));
            var home = new HomeMembership { Server = "http://192.168.1.42:8096/", ServerId = Id, Name = "Maison", Token = "home-token", DeviceId = "mira-home-0011", Current = user, Profiles = [new(user, "Sam", null, false), new(other, "Alex", null, true)] };
            var sam = new Connection(home.Server, user, "Sam", "token-of-sam", home.DeviceId) { ServerId = Id, ServerProof = Key(user) };
            var own = new List<(IPAddress, int)> { (IPAddress.Parse("192.168.1.10"), 24) };
            var asked = new System.Collections.Concurrent.ConcurrentBag<string>();
            Handler Answers(Dictionary<string, string> servers, string? impostor = null) => new(request =>
            {
                var uri = request.RequestUri!; asked.Add(uri.Host);
                Assert(!request.Headers.Contains("Authorization") && !request.Headers.Contains(JellyfinClient.HomeHeader), "A token sent while Jellyfin is looked for: " + uri);
                if (uri.AbsolutePath == "/Mira/proof")
                {
                    var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                    return Task.FromResult(JsonResponse(new { proof = uri.Host == impostor ? Convert.ToBase64String(new byte[32]) : ServerProof.Prove(ServerProof.Key(secret, query["user"]!), query["nonce"]!, uri.Authority) }));
                }
                return servers.TryGetValue(uri.Host, out var server) ? Task.FromResult(JsonResponse(new { ServerName = "MAISON-PC", Version = "12.1.0", ProductName = "Jellyfin Server", Id = server })) : throw new HttpRequestException("refusé");
            });
            Task<IReadOnlyList<ServerSearch.Found>> Nobody(CancellationToken _) => Task.FromResult<IReadOnlyList<ServerSearch.Found>>([]);
            Task<HomeMove.Found?> Find(HomeMembership at, string from, Connection?[] known, Handler handler, string[]? tailnet = null) => HomeMove.FindAsync(at, from, known, handler, Nobody, own, tailnet);

            // The profile open last time proves it (its session kept), or any other opened from this device, closed since.
            var moved = await Find(home, home.Server, [null, sam], Answers(new() { ["192.168.1.57"] = Id, ["192.168.1.20"] = "nas" }));
            Assert(moved == new HomeMove.Found("http://192.168.1.57:8096/", false), "By the session kept: " + moved);
            var closed = KnownAccounts.With([], sam with { UserId = other, ServerProof = Key(other) });
            Assert(closed.Single() is { Token: "", UserName: "" } && await Find(home, home.Server, [null, .. closed], Answers(new() { ["192.168.1.57"] = Id })) == moved, "By an account closed since");
            // An impostor with the public id, another Jellyfin of the house, or no proof key on this device: never taken.
            Assert(await Find(home, home.Server, [sam], Answers(new() { ["192.168.1.57"] = Id }, impostor: "192.168.1.57")) is null, "An impostor taken");
            Assert(await Find(home, home.Server, [sam], Answers(new() { ["192.168.1.20"] = "nas" })) is null, "Another Jellyfin taken");
            asked.Clear();
            Assert(await Find(home, home.Server, [null, sam with { ServerProof = null }], Answers(new() { ["192.168.1.57"] = Id })) is null && !asked.Any(x => x.StartsWith("192.168.", StringComparison.Ordinal)), "The home network asked without a proof key: " + string.Join(", ", asked));
            Assert(await Find(home, home.Server, [sam with { Server = "http://192.168.1.50:8096/", ServerId = "nas" }], Answers(new() { ["192.168.1.57"] = Id })) is null, "Proved by an account of another Jellyfin");
            // Another Jellyfin took the address the home's had, an account open on it: it neither proves for the home nor goes there.
            var elsewhere = sam with { UserId = other, Token = "token-of-the-other", DeviceId = "own-device", ServerId = "nas", ServerProof = Convert.ToBase64String(new byte[32]) };
            Assert(await Find(home, home.Server, [elsewhere, .. KnownAccounts.With([], sam)], Answers(new() { ["192.168.1.57"] = Id })) == moved, "The home not found for an account of another Jellyfin at its old address");
            Assert(HomeMove.Moved(home, elsewhere, moved!.Address) == elsewhere, "The session of another Jellyfin sent to the home's: " + HomeMove.Moved(home, elsewhere, moved.Address));
            // It refused for the home's: silence, not « no longer in the home ». The home's own word, or a PIN's, stays what it says.
            async Task<bool> Elsewhere(HomeRefusal kind, string there, HomeMembership? of = null)
            {
                using var client = new JellyfinClient(new(home.Server, "", "", "", "own-device"), new Handler(_ => Task.FromResult(JsonResponse(new { ServerName = "NAS", Id = there }))));
                return await HomeMove.RefusedElsewhereAsync(of ?? home, new HomeRefusedException("Non", HttpStatusCode.Unauthorized, kind), client);
            }
            Assert(await Elsewhere(HomeRefusal.OutOfHome, "nas") && await Elsewhere(HomeRefusal.NoHome, "nas"), "Another Jellyfin's refusal taken for the home's");
            Assert(!await Elsewhere(HomeRefusal.OutOfHome, Id.ToUpperInvariant()) && !await Elsewhere(HomeRefusal.PinWrong, "nas") && !await Elsewhere(HomeRefusal.OutOfHome, "nas", home with { ServerId = null }), "The home's own refusal not believed");
            // Turned off, or its password changed: asked where it refused, and only the home's own Jellyfin is believed.
            async Task<bool> TurnedOff(bool on, string there, HomeMembership? of = null)
            {
                using var client = new JellyfinClient(new("http://100.88.12.34:8096/", "", "", "", "own-device"), new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/Mira/home" ? JsonResponse(new { home = on }) : JsonResponse(new { ServerName = "MAISON-PC", Id = there }))));
                return await HomeMove.TurnedOffAsync(of ?? home, client);
            }
            Assert(await TurnedOff(false, Id) && !await TurnedOff(true, Id) && !await TurnedOff(false, "nas") && await TurnedOff(false, "nas", home with { ServerId = null }), "Turned off, or another Jellyfin");
            using (var refusing = new JellyfinClient(new("http://100.88.12.34:8096/", "", "", "", "own-device"), new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") }))))
                try { await refusing.HomeProfilesAsync("t"); Assert(false, "Refused"); }
                catch (HomeRefusedException ex) { Assert(ex is { Kind: HomeRefusal.OutOfHome, At: "http://100.88.12.34:8096/" }, "Refused at " + ex.At); }
            // Joined again there: the home keeps its own address, but for another one, or the first time.
            var again = home with { Server = "http://100.88.12.34:8096/", Token = "new" };
            Assert(HomeMove.Rejoined(again, home) == again with { Server = home.Server } && HomeMove.Rejoined(again, null) == again && HomeMove.Rejoined(again with { ServerId = "nas" }, home).Server == again.Server
                && HomeMove.Rejoined(again with { Server = "http://192.168.1.57:8096/" }, home).Server == "http://192.168.1.57:8096/" && HomeMove.Rejoined(again with { ThroughTailnet = true }, home).Server == again.Server, "Joined again: " + HomeMove.Rejoined(again, home).Server);
            // A profile of the home refused: never « Sign in to your Jellyfin account again ».
            // The session unknown to Jellyfin (401): the app told at once, whatever was asked; never for a 403.
            foreach (var (status, profile, said) in new[] { (HttpStatusCode.Forbidden, true, JellyfinClient.AccountRefused), (HttpStatusCode.Unauthorized, true, HomeText.ProfileEnded), (HttpStatusCode.Forbidden, false, null), (HttpStatusCode.Unauthorized, false, null) })
            {
                using var refused = new JellyfinClient(sam with { DeviceId = profile ? "mira-home-0011" : "own-device" }, new Handler(_ => Task.FromResult(new HttpResponseMessage(status))));
                var told = 0; refused.SessionRefused += () => told++;
                try { await refused.PhotoAsync(64); Assert(false, "Refused"); }
                catch (JellyfinRefusedException ex) { Assert(ex.Status == status && (said is null ? ex.Message.Contains("Reconnecte ton compte", StringComparison.Ordinal) : ex.Message == said), status + ": " + ex.Message); }
                Assert(told == (status == HttpStatusCode.Unauthorized ? 1 : 0), $"{status}, profile {profile}: told {told} times");
            }
            // Away from home, on the person's Tailscale: for now only. Back home while the session still went through it: home first.
            var away = await Find(home, home.Server, [sam], Answers(new() { ["100.88.12.34"] = Id }), ["100.88.12.34"]);
            Assert(away == new HomeMove.Found("http://100.88.12.34:8096/", true), "Through Tailscale: " + away);
            var gone = ServerMove.Away(sam, away!.Address);
            Assert(HomeMove.Address(home, gone) == away.Address && HomeMove.Address(home, sam) == home.Server && HomeMove.Address(home, null) == home.Server
                && HomeMove.Address(home, gone with { ServerId = "nas", Origin = null, Home = "http://192.168.1.50:8096/" }) == home.Server, "Asked first at: " + HomeMove.Address(home, gone));
            Assert(await Find(home, away.Address, [gone], Answers(new() { ["192.168.1.42"] = Id })) == new HomeMove.Found(home.Server, false), "Home again");
            Assert(await Find(home, away.Address, [gone], Answers(new() { ["192.168.1.57"] = Id })) == moved, "Home again, at another address");
            // A home joined from a link: its own node's business.
            Assert(await Find(home with { Server = "http://100.88.12.34:8096/", ThroughTailnet = true }, "http://100.88.12.34:8096/", [sam], Answers(new() { ["192.168.1.57"] = Id })) is null, "A link's home looked for");
        });

        await Test("Foyer : après un changement d’adresse, chaque profil retrouve ses données sur cet appareil", () =>
        {
            var home = new HomeMembership { Server = "http://192.168.1.42:8096/", ServerId = Id, Name = "Maison", Token = "t", DeviceId = "mira-home-0011", Current = "alex", Profiles = [new("alex", "Alex", null, false), new("sam", "Sam", null, false)] };
            Connection Open(HomeMembership at, string server, string user) => HomeMove.Opened(at, new Connection(server, user, user, "token", at.DeviceId) { ServerId = Id });
            var alex = Open(home, home.Server, "alex"); var sam = Open(home, home.Server, "sam");
            var (alexData, samData) = (AccountData.LibraryProfile(alex), AccountData.LibraryProfile(sam));
            // Alex's session finds Jellyfin at its new address: the home follows, its profiles known by the address it leaves.
            var moved = ServerMove.Moved(alex with { ServerProof = "key" }, "http://192.168.1.57:8096/");
            var there = HomeMove.Follow(home, moved);
            var known = KnownAccounts.With([], home);
            // Sam opens for the first time since, then Alex again.
            var samNow = KnownAccounts.Continue(Open(there, there.Server, "sam"), [moved, .. known]);
            Assert(samNow is { Server: "http://192.168.1.57:8096/", Home: null, ServerProof: null } && AccountData.LibraryProfile(samNow) == samData, "Sam's data: " + samNow);
            known = KnownAccounts.With(known, moved);
            var alexNow = KnownAccounts.Continue(Open(there, there.Server, "alex"), [samNow, .. known]);
            Assert(alexNow.Server == "http://192.168.1.57:8096/" && AccountData.LibraryProfile(alexNow) == alexData, "Alex's data: " + alexNow);
            // Opened through Tailscale, away from home: the home address to go back to, never Tailscale's to name the data.
            var away = KnownAccounts.Continue(Open(there, "http://100.88.12.34:8096/", "sam"), [alexNow, .. known]);
            Assert(away is { Server: "http://100.88.12.34:8096/", Home: "http://192.168.1.57:8096/" } && AccountData.LibraryProfile(away) == samData, "Sam away: " + away);
            var first = KnownAccounts.Continue(Open(home, "http://100.88.12.34:8096/", "lina"), []);
            Assert(ServerMove.Back(first, home.Server) is { Home: null, Origin: null } back && back.Account == first.Account && first.Account == home.Server, "A profile first opened away: " + first);
            // The session kept goes with the home when « Who's watching? » found it, from Tailscale too; another server's stays.
            Assert(HomeMove.Moved(home, alex, "http://192.168.1.57:8096") == moved with { ServerProof = null } && HomeMove.Moved(home, ServerMove.Away(alex, "http://100.88.12.34:8096/"), "http://192.168.1.57:8096/") == moved with { ServerProof = null }, "The session kept: " + HomeMove.Moved(home, alex, "http://192.168.1.57:8096"));
            var public_ = new Connection("https://jellyfin.example.com/", "alex", "Alex", "t", "d") { ServerId = Id };
            Assert(HomeMove.Moved(home, public_, "http://192.168.1.57:8096/") == public_, "An account signed in elsewhere moved");
            return Task.CompletedTask;
        });

        await Test("Foyer : rien d’autre n’est pris pour un lien du foyer", () =>
        {
            Assert(HomeLink.Read(Made(address: "http://192.168.1.42:8096")) is null, "An address outside Tailscale's: the home's node reaches only the tailnet");
            Assert(HomeLink.Read(Made(address: "http://jellyfin.example.com")) is null, "A name, which could be anywhere");
            Assert(HomeLink.Read(Made(address: "http://alex:secret@100.88.12.34:8096")) is null, "Credentials in the address");
            Assert(HomeLink.Read(Made(key: "not-a-key")) is null, "A key that is not Tailscale's");
            var page = Made();
            Assert(HomeLink.Read(page[..^6]) is null, "Cut short");
            Assert(HomeLink.Read(page + "<script>") is null, "Something after it");
            Assert(HomeLink.Read("mira://party/abc") is null && HomeLink.Read("https://example.com/home#" + page[(page.IndexOf('#') + 1)..]) is null, "Another link, another site");
            Assert(HomeLink.Read(HomeLink.App + Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"v\":2,\"name\":\"x\",\"id\":\"" + Id + "\",\"url\":\"http://100.88.12.34:8096\",\"key\":\"tskey-auth-x\",\"until\":1}"))) is null, "Another version");
            var odd = HomeLink.Read(Made(name: "Chez\u0007 Alex " + new string('x', 120)));
            Assert(odd is not null && !odd.Name.Contains('\u0007') && odd.Name.Length <= 80, "A name cleaned and kept short");
            return Task.CompletedTask;
        });

        await Test("Foyer : rejoindre, les profils, ouvrir avec un code, comme l’extension répond", async () =>
        {
            var seen = new List<(string Path, string? Token, string Body)>();
            var answers = new Queue<HttpResponseMessage>();
            HttpResponseMessage Json(HttpStatusCode status, object body) => new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
            var handler = new Handler(async request =>
            {
                var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync();
                seen.Add((request.RequestUri!.AbsolutePath, request.Headers.TryGetValues(JellyfinClient.HomeHeader, out var values) ? values.Single() : null, body));
                return answers.Dequeue();
            });
            using var client = new JellyfinClient(new("http://100.88.12.34:8096", "", "", "", "app-device-0001"), handler);
            answers.Enqueue(Json(HttpStatusCode.OK, new { home = true }));
            Assert(await client.HomeOnAsync() == true, "The home is on");
            answers.Enqueue(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("", Encoding.UTF8, "text/html") });
            Assert(await client.HomeOnAsync() is null, "No extension, or an older one: no home");

            answers.Enqueue(Json(HttpStatusCode.Unauthorized, new { error = "Ce n’est pas le mot de passe du foyer." }));
            var wrong = await Throws<HomeRefusedException>(() => client.HomeJoinAsync("mauvais", "app-device-0001", "Mira on MAISON-PC"));
            Assert(wrong.Kind == HomeRefusal.Wrong && wrong.Message == "Ce n’est pas le mot de passe du foyer.", "A wrong password, in the extension's words");
            answers.Enqueue(Json(HttpStatusCode.TooManyRequests, new { error = "Trop d’essais : attends quelques minutes." }));
            Assert((await Throws<HomeRefusedException>(() => client.HomeJoinAsync("x", "app-device-0001", "x"))).Kind == HomeRefusal.TooMany, "Too many tries");
            answers.Enqueue(Json(HttpStatusCode.Conflict, new { error = "Le foyer a déjà trop d’appareils." }));
            Assert((await Throws<HomeRefusedException>(() => client.HomeJoinAsync("x", "app-device-0001", "x"))).Kind == HomeRefusal.Full, "A full home");
            answers.Enqueue(Json(HttpStatusCode.NotFound, new { error = "Ce Jellyfin n’a pas de foyer." }));
            Assert((await Throws<HomeRefusedException>(() => client.HomeJoinAsync("x", "app-device-0001", "x"))).Kind == HomeRefusal.NoHome, "No home any more");

            answers.Enqueue(Json(HttpStatusCode.OK, new { token = "home-token", profiles = new[] { new { id = "u1", name = "Sam", imageTag = (string?)null, pin = false }, new { id = "u2", name = "Lina", imageTag = (string?)"tag", pin = true } }, current = (string?)null, deviceId = "mira-home-d1" }));
            var joined = await client.HomeJoinAsync("le bon mot de passe", "app-device-0001", "Mira on MAISON-PC");
            Assert(joined is { Token: "home-token", DeviceId: "mira-home-d1", Profiles: [{ Name: "Sam", Pin: false }, { Name: "Lina", Pin: true, ImageTag: "tag" }] }, "Joined: the token, the profiles");
            Assert(seen[^1].Path == "/Mira/home/join" && seen[^1].Token is null && seen[^1].Body.Contains("\"device\":\"app-device-0001\"", StringComparison.Ordinal), "The app's own id, no token yet");

            answers.Enqueue(Json(HttpStatusCode.Forbidden, new { error = "Ce profil a un code.", pin = true, left = 5 }));
            Assert((await Throws<HomeRefusedException>(() => client.HomeOpenAsync("home-token", "u2", null))).Kind == HomeRefusal.PinAsked, "A PIN asked");
            Assert(seen[^1].Token == "home-token", "The home token in its header");
            answers.Enqueue(Json(HttpStatusCode.Forbidden, new { error = "Ce n’est pas le bon code.", pin = true, left = 3 }));
            var bad = await Throws<HomeRefusedException>(() => client.HomeOpenAsync("home-token", "u2", "1111"));
            Assert(bad is { Kind: HomeRefusal.PinWrong, Left: 3 }, "A wrong PIN, the tries left");
            answers.Enqueue(Json(HttpStatusCode.TooManyRequests, new { error = "Trop d’essais.", pin = true, wait = 280 }));
            Assert(await Throws<HomeRefusedException>(() => client.HomeOpenAsync("home-token", "u2", "1111")) is { Kind: HomeRefusal.PinWait, Wait: 280 }, "Locked a while");
            answers.Enqueue(Json(HttpStatusCode.Unauthorized, new { error = "Cet appareil n’est plus dans le foyer." }));
            Assert((await Throws<HomeRefusedException>(() => client.HomeProfilesAsync("home-token"))).Kind == HomeRefusal.OutOfHome, "Out of the home: its password again");

            // A device of the administrator's list gone since it was read (back with the new password under another id, its node
            // deleted): nothing left to remove, never « update the plugin ». Anything else is still said.
            answers.Enqueue(Json(HttpStatusCode.NotFound, new { title = "Not Found", status = 404 }));
            await client.HomeRemoveDeviceAsync("d0c1");
            Assert(seen[^1].Path == "/Mira/home/devices/d0c1", "Asked for");
            answers.Enqueue(Json(HttpStatusCode.BadGateway, new { error = "Jellyfin n’a pas répondu." }));
            Assert((await Throws<Mira.Core.TorLink.RelayRefusedException>(() => client.HomeRemoveDeviceAsync("d0c1"))).Message == "Jellyfin n’a pas répondu.", "A refusal is said");

            answers.Enqueue(Json(HttpStatusCode.OK, new { accessToken = "jellyfin-token", userId = "u2", userName = "Lina", serverId = Id, deviceId = "mira-home-d1" }));
            var opened = await client.HomeOpenAsync("home-token", "u2", "2468");
            Assert(opened is { Server: "http://100.88.12.34:8096/", UserId: "u2", UserName: "Lina", Token: "jellyfin-token", DeviceId: "mira-home-d1", ServerId: Id }, "The profile's own session, under the home's device id");
            Assert(seen[^1].Body.Contains("\"pin\":\"2468\"", StringComparison.Ordinal), "Its PIN sent");

            answers.Enqueue(new HttpResponseMessage(HttpStatusCode.NoContent));
            Assert(await client.HomeLeaveAsync("home-token"), "Left");
            answers.Enqueue(Json(HttpStatusCode.Unauthorized, new { error = "Cet appareil n’est plus dans le foyer." }));
            Assert(await client.HomeLeaveAsync("home-token"), "Already out: left all the same");
        });

        await Test("Foyer : un lien refusé à l’administrateur dit pourquoi (politique Tailscale)", async () =>
        {
            var handler = new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = new StringContent("{\"error\":\"Ta politique Tailscale laisse les appareils du foyer aller ailleurs.\",\"policy\":\"too-open\",\"open\":[{\"section\":\"acls\",\"number\":1,\"sources\":[\"*\"]}]}", Encoding.UTF8, "application/json"),
            }));
            using var client = new JellyfinClient(new("http://192.168.1.42:8096", "admin", "Alex", "token", "device-0001"), handler);
            var refused = await Throws<HomeLinkRefusedException>(() => client.HomeLinkAsync());
            Assert(refused is { Policy: "too-open", Open: [{ Section: "acls", Number: 1, Sources: ["*"] }] }, "Its verdict and the rule at fault");
            Assert(HomeText.Policy("too-open") != HomeText.Policy("ok") && HomeText.Policy(null).Length > 0, "Each verdict said");
        });

        await Test("Foyer : un lien fait est montré à nouveau tant qu’il attend, plus une fois qu’un appareil est entré", () =>
        {
            var made = new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero); var link = new HomeLinkMade("https://miracinema.app/join#x", made.AddHours(48));
            HomeDeviceInfo Device(DateTimeOffset joined) => new("d", "Mira on MAISON-PC", joined, joined, null, null);
            Assert(link.Waits([], made.AddHours(1)) && link.Waits([Device(made.AddDays(-2))], made.AddHours(47)), "Nobody came in since: still the one to send");
            Assert(!link.Waits([Device(made.AddDays(-2)), Device(made.AddMinutes(10))], made.AddHours(1)), "A device came in since: a link works once");
            Assert(!link.Waits([], made.AddHours(48)), "Ended");
            return Task.CompletedTask;
        });

        await Test("Ami : un serveur d’ami muet se dit pour l’ami, jamais « ton réseau Tailscale » ni « Jellyfin met trop de temps »", () =>
        {
            var was = Lang.Code;
            try
            {
                foreach (var language in new[] { Lang.French, Lang.English })
                {
                    Lang.Use(language);
                    foreach (var code in TailnetCodes.All.Cast<string?>().Append(null))
                    {
                        var said = FriendText.Unanswered(code);
                        Assert(said.Length > 0 && !said.Contains("Tailscale network", StringComparison.Ordinal) && !said.Contains("réseau Tailscale", StringComparison.Ordinal), $"{code ?? "silent"}: said without the friend's tailnet as yours ({said})");
                        Assert(!said.Contains("Jellyfin is taking", StringComparison.Ordinal) && !said.Contains("Jellyfin met", StringComparison.Ordinal), $"{code ?? "silent"}: not Jellyfin's timeout");
                    }
                    Assert(FriendText.Unanswered(TailnetCodes.NeedsLogin) == FriendText.Removed && FriendText.Unanswered(TailnetCodes.Expired) == FriendText.Removed, "Signed out: the friend took this device off");
                    Assert(FriendText.Unanswered(TailnetCodes.PeerOffline) != FriendText.Unanswered(null), "The friend's PC off: said as such");
                }
                Lang.Use(Lang.English);
                Assert(FriendText.Unanswered(null) == "Your friend’s server isn’t answering right now. What’s already loaded stays available.", "A plain silence: the friend's server");
                Assert(!FriendText.Retries(null) && !FriendText.Retries(TailnetCodes.NeedsLogin) && FriendText.Retries(TailnetCodes.Starting) && FriendText.Retries(TailnetCodes.Helper), "« Try again » only when starting the node again can help");
            }
            finally { Lang.Use(was); }
            return Task.CompletedTask;
        });

        await Test("Loin de chez toi : un seul état, celui du foyer pour son administrateur, sinon celui de cet appareil", () =>
        {
            var set = new HomeTailnetState { Connected = true, Policy = "ok" };
            Assert(AwayFromHome.For(set, true, youReach: false).Level == AwayLevel.Ready, "The home's Tailscale set up: ready, whatever this PC does");
            Assert(AwayFromHome.For(new HomeTailnetState(), true, youReach: true).Level == AwayLevel.Off, "Not set up: to set up, even signed in here");
            Assert(AwayFromHome.For(set with { Policy = "open" }, true, false).Level == AwayLevel.Attention, "A policy to fix");
            Assert(AwayFromHome.For(set with { Broad = true }, true, false).Level == AwayLevel.Attention, "A client that can do too much");
            Assert(AwayFromHome.For(null, true, youReach: true) is { Level: AwayLevel.Ready, Word: "Prêt" }, "No home: this device's own way");
            Assert(AwayFromHome.For(null, true, youReach: false).Level == AwayLevel.Off, "Neither");
            Assert(AwayFromHome.For(null, false, youReach: false) is { Level: AwayLevel.Unknown, Word: "" }, "Still reading: nothing said");
            // Jellyfin's own PC, without the Tailscale app: that first, never « sign in to built-in Tailscale », which leads nowhere there.
            Assert(AwayFromHome.For(null, true, youReach: true, appMissing: true) is { Level: AwayLevel.Off } first && first.Title == AwayFromHome.InstallTitle, "Built-in Tailscale signed in on Jellyfin's PC lets nobody in");
            Assert(AwayFromHome.For(new HomeTailnetState(), true, false, appMissing: true).Title == AwayFromHome.InstallTitle && AwayFromHome.For(null, false, false, appMissing: true).Title == AwayFromHome.InstallTitle, "Before the home's guide, whose first step is in Tailscale's console");
            Assert(AwayFromHome.For(set, true, false, appMissing: true).Level == AwayLevel.Ready, "The home's links set up: what they say stays");
            return Task.CompletedTask;
        });

        await Test("Foyer : seul le Jellyfin du foyer passe par le nœud du foyer", () =>
        {
            var network = new TailnetNetwork(() => [], computer: null);
            var home = new StandIn { Unavailable = TailnetCodes.Starting, Status = new() { State = TailnetStates.Starting } };
            network.FollowHome(home, "100.88.12.34");
            Assert(network.Choose("100.88.12.34") is { Path: TailnetPath.Fail, Code: TailnetCodes.Starting }, "Its node starting: it waits for it");
            Assert(network.Choose("100.88.12.35").Path == TailnetPath.Direct && network.Choose("192.168.1.42").Path == TailnetPath.Direct, "Nothing else of the tailnet through it");
            home.Status = new() { State = TailnetStates.Running }; home.Proxy = new("127.0.0.1:40001", "u", "p"); home.Change();
            Assert(network.Choose("100.88.12.34").Path == TailnetPath.Node && network.IsTailnet("100.88.12.34"), "On the tailnet: through it");
            Assert(network.ForPlayer(new Uri("http://100.88.12.34:8096/Videos/1/stream"))?.Proxy.Contains("127.0.0.1:40001", StringComparison.Ordinal) == true, "mpv through the home's proxy");
            // The person's own Tailscale, on another tailnet: it keeps its devices, never the home's Jellyfin.
            var own = new StandIn { Status = new() { State = TailnetStates.Running }, Proxy = new("127.0.0.1:40002", "u", "p") };
            network.Follow(own);
            Assert(network.ForPlayer(new Uri("http://100.88.12.34:8096/x"))?.Proxy.Contains("40001", StringComparison.Ordinal) == true, "The home's Jellyfin through the home's node");
            Assert(network.ForPlayer(new Uri("http://100.64.0.2:8096/x"))?.Proxy.Contains("40002", StringComparison.Ordinal) == true, "The person's own devices through their own");
            home.Status = new() { State = TailnetStates.NeedsLogin }; home.Change();
            Assert(network.Choose("100.88.12.34") is { Path: TailnetPath.Fail, Code: TailnetCodes.NeedsLogin }, "Removed from the tailnet: said, never through the person's own");
            network.FollowHome(null, null); network.Follow(null);
            Assert(network.Choose("100.88.12.34").Path == TailnetPath.Direct && network.HomeHost is null, "Out of the home: as before");
            return Task.CompletedTask;
        });

        await Test("Foyer : le nœud du foyer entre par la clé du lien, une clé usée le dit", async () =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "mira-home-node-" + Guid.NewGuid().ToString("N"));
            var (executable, arguments) = FakeTailnet.Command();
            var network = new TailnetNetwork(() => [], computer: null);
            HomeNode Node() => new(new()
            {
                Locate = () => (executable, null), Arguments = arguments, Directory = folder, StateKey = () => new byte[32], AppVersion = "test", Network = network,
                Forget = () => { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }, JoinWait = TimeSpan.FromSeconds(20),
            });
            try
            {
                await using (var spent = Node())
                {
                    Assert(await spent.StartAsync("100.64.0.2", "tskey-auth-spent") == TailnetCodes.NeedsLogin, "A spent key: said");
                    Assert(network.Choose("100.64.0.2") is { Path: TailnetPath.Fail, Code: TailnetCodes.NeedsLogin }, "And nothing goes elsewhere meanwhile");
                    await spent.StopAsync();
                }
                Assert(network.HomeHost is null, "Stopped: the network forgets it");
                var node = Node();
                Assert(await node.StartAsync("100.64.0.2", "tskey-auth-good") is null, "A good key: on the tailnet");
                Assert(network.Choose("100.64.0.2").Path == TailnetPath.Node && network.HomeHost == "100.64.0.2", "The home's Jellyfin through it");
                Assert(await node.StartAsync("100.64.0.2", null) is null, "Started again for the same home: as it is");
                await node.LeaveAsync();
                Assert(!Directory.Exists(folder) && network.HomeHost is null, "Left: its state gone, the network as before");
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        });

        await Test("Foyer : un nouveau lien ramène un appareil retiré du réseau du foyer", async () =>
        {
            var link = HomeLink.Read(JoinLink.App + JoinLink.Make(JoinLink.HomeKind, System.Net.IPAddress.Parse("100.64.0.2"), 8096, null, "tskey-auth-kGood-0123456789")![JoinLink.Page.Length..])!;
            var home = new HomeMembership { Server = "http://100.64.0.2:8096/", Name = "Maison", Token = "t1", DeviceId = "d1", ServerId = "abc", ThroughTailnet = true };
            var now = DateTimeOffset.UtcNow;
            Assert(link.Of(home) && !link.Blocked(home), "The same home");
            Assert(link.BringsBack(TailnetCodes.NeedsLogin, now) && link.BringsBack(TailnetCodes.Expired, now), "Signed out: the link's key logs it in again");
            Assert(!link.BringsBack(TailnetCodes.Helper, now) && !link.BringsBack(TailnetCodes.Offline, now) && !link.BringsBack(TailnetCodes.Unreachable, now), "Its key changes nothing to the rest");
            Assert(!(link with { Until = now }).BringsBack(TailnetCodes.NeedsLogin, now), "A link that has ended brings nobody back");
            foreach (var state in new[] { TailnetStates.NeedsLogin, TailnetStates.Expired })
            {
                var folder = Path.Combine(Path.GetTempPath(), "mira-home-node-" + Guid.NewGuid().ToString("N"));
                var (executable, arguments) = FakeTailnet.Command("--state", state);
                await using var node = new HomeNode(new()
                {
                    Locate = () => (executable, null), Arguments = arguments, Directory = folder, StateKey = () => new byte[32], AppVersion = "test", Network = new TailnetNetwork(() => [], computer: null),
                    Forget = () => { }, JoinWait = TimeSpan.FromSeconds(20),
                });
                try
                {
                    var code = await node.StartAsync(link.Host, null);
                    Assert(code == TailnetRoute.Failure(state, null) && link.BringsBack(code!, now), $"{state}: signed out ({code})");
                    Assert(await node.StartAsync(link.Host, link.Key) is null && node.State == TailnetStates.Running, $"{state}: back on the tailnet by the link's key ({node.State})");
                }
                finally { await node.StopAsync(); if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
            }
        });

        await Test("Foyer : un appareil retiré, son premier lien déjà utilisé, le dit ; le lien suivant le ramène sans rouvrir Mira", async () =>
        {
            HomeNode Node(string state, string folder)
            {
                var (executable, arguments) = FakeTailnet.Command("--state", state);
                return new(new()
                {
                    Locate = () => (executable, null), Arguments = arguments, Directory = folder, StateKey = () => new byte[32], AppVersion = "test", Network = new TailnetNetwork(() => [], computer: null),
                    Forget = () => { }, JoinWait = TimeSpan.FromSeconds(3),
                });
            }
            var folder = Path.Combine(Path.GetTempPath(), "mira-home-node-" + Guid.NewGuid().ToString("N"));
            try
            {
                await using (var node = Node(TailnetStates.NeedsLogin, folder))
                {
                    Assert(await node.StartAsync("100.64.0.2", null) == TailnetCodes.NeedsLogin, "Taken off the home's network");
                    // Tailscale refuses the key and never says so: the node keeps « starting » (tried with 1.106.7).
                    var code = await node.StartAsync("100.64.0.2", "tskey-auth-refused");
                    Assert(code == TailnetCodes.NeedsLogin && HomeText.Node(code, "Maison") == HomeText.LinkUsed("Maison"), $"A link already used: said, not « isn't answering » ({code})");
                    Assert(await node.StartAsync("100.64.0.2", null) == TailnetCodes.NeedsLogin, "The next link opened: its card, asked for at once");
                    Assert(await node.StartAsync("100.64.0.2", "tskey-auth-good") is null, $"Its key brings the device back ({node.State})");
                }
                // The password typed while the node is still starting without a key (Mira opened by the link), or its helper is: the key is used all the same.
                foreach (var after in new[] { 1000, 0 })
                {
                    await using var node = Node(TailnetStates.Starting, folder);
                    var opening = node.StartAsync("100.64.0.2", null);
                    await Task.Delay(after);
                    Assert(await node.StartAsync("100.64.0.2", "tskey-auth-good") is null, $"The key used, not waited for in a node without it ({node.State})");
                    Assert(await opening == TailnetCodes.Stopped, "The start it takes the place of ends");
                    var there = node.Node;
                    Assert(await node.StartAsync("100.64.0.2", "tskey-auth-other") is null && ReferenceEquals(there, node.Node), "On the tailnet: no other key used");
                }
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        });

        await Test("Foyer : ce que la liste des appareils dit de chacun, le nouveau mot de passe attendu compris", () =>
        {
            HomeSettings Read(string device) => JsonSerializer.Deserialize<HomeSettings>("{\"home\":true,\"changed\":null,\"minPassword\":8,\"profiles\":[],\"devices\":[{\"id\":\"d1\",\"name\":\"Mira on MAISON-PC\",\"joined\":\"2026-12-01T20:00:00Z\",\"seen\":\"2026-12-02T20:00:00Z\"," + device + "}]}", Json.Options)!;
            Assert(HomeText.Has(Read("\"profile\":\"u1\",\"profileName\":\"Sam\"").Devices[0]) == "Profil Sam", "An older extension: as before");
            Assert(HomeText.Has(Read("\"profile\":null,\"profileName\":null,\"waiting\":false").Devices[0]) == "Aucun profil ouvert", "In the home, no profile open");
            Assert(HomeText.Has(Read("\"profile\":null,\"profileName\":null,\"waiting\":true").Devices[0]) == "Attend le nouveau mot de passe", "Put out by the new password");
            return Task.CompletedTask;
        });

        await Test("Foyer : un profil ouvert pendant que le hall relit les profils reste ouvert", () =>
        {
            var home = new HomeMembership { Server = "http://192.168.1.42:8096", Name = "Maison", Token = "t1", DeviceId = "d1" };
            var read = home with { Profiles = [new Mira.Core.Family.HomeProfile("u1", "Alex", null, false)], Current = "u1", DeviceId = "d2" };
            Assert(read.SameHome(home) && home.SameHome(read with { AskEveryOpening = true }), "Read again, still the same home");
            // Found at another address meanwhile: still this home; another Jellyfin's, not.
            Assert((home with { ServerId = "a1" }).SameHome(home with { ServerId = "A1", Server = "http://192.168.1.57:8096" }) && !(home with { ServerId = "a1" }).SameHome(home with { ServerId = "b2", Server = "http://192.168.1.57:8096" }), "Moved to another address");
            Assert(!home.SameHome(null) && !home.SameHome(home with { Token = "t2" }) && !home.SameHome(home with { Server = "http://100.88.12.34:8096" }), "Left, joined again or another home: not the same");
            return Task.CompletedTask;
        });

        await Test("Foyer : ce qui est choisi sur un appareil reste quand il revient dans le même foyer", () =>
        {
            var before = new HomeMembership { Server = "http://192.168.1.42:8096", ServerId = "a1b2", Name = "Maison", Token = "t1", DeviceId = "d1", AskEveryOpening = true };
            var back = new HomeMembership { Server = "http://192.168.1.42:8096/", ServerId = "A1-B2", Name = "Maison", Token = "t2", DeviceId = "d2" };
            Assert(back.WithChoicesOf(before) is { AskEveryOpening: true, Token: "t2", DeviceId: "d2" }, "Its new password typed: « Ask every time Mira opens » stays on");
            Assert(back.WithChoicesOf(before with { Server = "http://100.88.12.34:8096" }).AskEveryOpening, "By a link, at another address");
            Assert((back with { ServerId = null }).WithChoicesOf(before).AskEveryOpening && back.WithChoicesOf(before with { ServerId = null }).AskEveryOpening, "Its id not known: the same address");
            Assert(!back.WithChoicesOf(before with { AskEveryOpening = false }).AskEveryOpening && !back.WithChoicesOf(null).AskEveryOpening, "Off, or a first time: off");
            Assert(!(back with { ServerId = "c3" }).WithChoicesOf(before).AskEveryOpening && !(back with { ServerId = null, Server = "http://192.168.1.57:8096" }).WithChoicesOf(before).AskEveryOpening, "Another home: its own");
            return Task.CompletedTask;
        });

        await Test("Inviter par lien : d’un ami à un autre, l’appareil quitte le premier réseau avant d’entrer dans le second", async () =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "mira-home-node-" + Guid.NewGuid().ToString("N")); var state = Path.Combine(folder, "state.bin");
            var (executable, arguments) = FakeTailnet.Command("--state", TailnetStates.Running);
            var network = new TailnetNetwork(() => [], computer: null); var forgotten = 0;
            HomeNode Node() => new(new()
            {
                Locate = () => (executable, null), Arguments = arguments, Directory = folder, StateKey = () => new byte[32], AppVersion = "test", Network = network,
                Forget = () => { forgotten++; if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }, JoinWait = TimeSpan.FromSeconds(20),
            });
            try
            {
                await using (var node = Node())
                {
                    Assert(await node.StartAsync("100.64.0.2", "tskey-auth-alex") is null && forgotten == 0, "On Alex's network");
                    File.WriteAllText(state, "Alex");
                    // Signed out of Alex's server, Sam's invite opened at once: the sign-out still going on takes nothing from it.
                    var leaving = node.LeaveAsync();
                    var code = await node.StartAsync("100.88.12.34", "tskey-auth-sam"); await leaving;
                    Assert(code is null && node.State == TailnetStates.Running && network.HomeHost == "100.88.12.34" && Directory.Exists(folder) && !File.Exists(state) && forgotten == 1, $"On Sam's network ({code}, {node.State}, erased {forgotten})");
                    File.WriteAllText(state, "Sam");
                    Assert(await node.StartAsync("100.88.12.34", "tskey-auth-sam") is null && forgotten == 1, "Its invite pressed again: as it is");
                }
                await using (var node = Node())
                {
                    // Mira opened again: Sam's session, then Sam's invite once more, a lost answer. The key is spent, its state is what counts.
                    Assert(await node.StartAsync("100.88.12.34", null) is null && File.Exists(state), "Its state kept for the next start");
                    await node.StopAsync();
                    Assert(await node.StartAsync("100.88.12.34", "tskey-auth-sam") is null && File.Exists(state) && forgotten == 1, "The same server: its state kept");
                    // Left without a sign-out (its session ended), then Alex's new invite: Sam's state would make Tailscale ignore the key.
                    await node.StopAsync();
                    Assert(await node.StartAsync("100.64.0.2", "tskey-auth-alex2") is null && !File.Exists(state) && forgotten == 2, "Another server: a new login");
                }
                // A state from Mira before 1.0, which didn't write whose it is: with a key a new login, without one its own server's.
                await using (var node = Node())
                {
                    File.WriteAllText(state, "before 1.0"); File.Delete(Path.Combine(folder, "server.txt"));
                    Assert(await node.StartAsync("100.64.0.2", null) is null && File.Exists(state) && forgotten == 2, "The session it has goes on");
                    await node.StopAsync(); File.Delete(Path.Combine(folder, "server.txt"));
                    Assert(await node.StartAsync("100.64.0.2", "tskey-auth-alex3") is null && !File.Exists(state) && forgotten == 3, "Whose it is, unknown: a new login");
                    // Left twice, a start between the two: nothing runs.
                    var first = node.LeaveAsync(); var starting = node.StartAsync("100.64.0.2", "tskey-auth-alex3"); var second = node.LeaveAsync();
                    Assert(await starting == TailnetCodes.Stopped, "Left again while it waited"); await first; await second;
                    Assert(node.Node is null && !Directory.Exists(folder), "Nothing left");
                }
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        });

        await Test("Foyer : quitter le foyer pendant que son nœud démarre, il ne repart pas", async () =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "mira-home-node-" + Guid.NewGuid().ToString("N"));
            var (executable, arguments) = FakeTailnet.Command();
            var network = new TailnetNetwork(() => [], computer: null);
            using var looking = new ManualResetEventSlim(); using var found = new ManualResetEventSlim();
            var node = new HomeNode(new()
            {
                Locate = () => { looking.Set(); found.Wait(TimeSpan.FromSeconds(20)); return (executable, null); },
                Arguments = arguments, Directory = folder, StateKey = () => new byte[32], AppVersion = "test", Network = network,
                Forget = () => { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }, JoinWait = TimeSpan.FromSeconds(20),
            });
            try
            {
                // A Retry, or the hall at Mira's start, is starting the node while the person leaves the home.
                var starting = node.StartAsync("100.64.0.2", "tskey-auth-good");
                Assert(looking.Wait(TimeSpan.FromSeconds(20)), "The node is being made");
                await node.LeaveAsync();
                found.Set();
                Assert(await starting == TailnetCodes.Stopped, "Its start says it was stopped");
                Assert(node.Node is null && network.HomeHost is null, "No helper running, the home's Jellyfin goes nowhere");
                Assert(!Directory.Exists(folder), "Its state stays gone");
                Assert(await node.StartAsync("100.64.0.2", "tskey-auth-good") is null, "Joined again later: it starts as before");
            }
            finally
            {
                found.Set();
                await node.DisposeAsync();
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
        });
    }

    private sealed class StandIn : ITailnetNode
    {
        public TailnetStatus? Status { get; set; }
        public TailnetProxy? Proxy { get; set; }
        public string? Unavailable { get; set; }
        public event Action? Changed;
        public void Change() => Changed?.Invoke();
    }
}
