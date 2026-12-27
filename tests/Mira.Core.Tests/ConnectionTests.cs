using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mira.Core;
using Mira.Core.Tailscale;
using Mira.Core.Updates;
using Mira.Desktop.Services;
using static TestSupport;

/// <summary>Connecting to a server: typed address, discovery, certificate, password over http, session and Mac profile. Free of WPF: also run outside Windows.</summary>
internal static class ConnectionTests
{
    /// <summary>The extension's secret, an account's id and its key (tests/fixtures/server-proof.json).</summary>
    private static readonly byte[] ProofSecret = [.. Enumerable.Range(0, 32).Select(x => (byte)x)];
    private const string ProofUser = "5f0c8e0e2b6f4c7a9d1e3b2a4c6d8e0f";
    private static readonly string ProofKey = Convert.ToBase64String(ServerProof.Key(ProofSecret, ProofUser));
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        var testRoot = run.Root;
        await Test("URL de serveur : sous-chemin conservé, URL invalide refusée", () =>
        {
            Assert(JellyfinClient.NormalizeServer(" https://example.test/jellyfin ") == "https://example.test/jellyfin/", "Base path lost");
            foreach (var bad in new[] { "file:///tmp/video", "http://user:secret@localhost", "http://localhost?api_key=x", "localhost:8096" })
            { try { JellyfinClient.NormalizeServer(bad); throw new Exception("Accepted invalid URI"); } catch (ArgumentException) { } }
            return Task.CompletedTask;
        });
        await Test("Adresse saisie : sans http://, avec port, ou copiée depuis la page web de Jellyfin ou de Mira", () =>
        {
            void Expect(string input, params string[] expected)
            { var actual = ServerAddress.Candidates(input); Assert(actual.SequenceEqual(expected), $"{input} → {string.Join(" ; ", actual)}"); }
            Expect("192.168.1.20", "https://192.168.1.20/", "http://192.168.1.20:8096/", "http://192.168.1.20/");
            Expect(" nas:8096 ", "http://nas:8096/", "https://nas:8096/");
            Expect("jellyfin.example.test:8920", "https://jellyfin.example.test:8920/", "http://jellyfin.example.test:8920/");
            Expect("example.test/jellyfin", "https://example.test/jellyfin/", "http://example.test:8096/jellyfin/", "http://example.test/jellyfin/");
            Expect("http://192.168.1.20:8096/web/#/home.html", "http://192.168.1.20:8096/");
            Expect("https://example.test/jellyfin/web/index.html#!/details?id=1", "https://example.test/jellyfin/");
            Expect("localhost:8096/web", "http://localhost:8096/", "https://localhost:8096/");
            Expect("http://web:8096/", "http://web:8096/");
            // Mira web's address, which its people still have since it ended (the iPhone takes it too).
            Expect("http://192.168.1.20:8096/Mira/#/titre/abc", "http://192.168.1.20:8096/");
            Expect("192.168.1.20:8096/Mira", "http://192.168.1.20:8096/", "https://192.168.1.20:8096/");
            Expect("https://example.test/jellyfin/mira/", "https://example.test/jellyfin/");
            Expect("http://mira:8096/miracle", "http://mira:8096/miracle/");
            Expect("[::1]:8096", "http://[::1]:8096/", "https://[::1]:8096/");
            foreach (var bad in new[] { "", "   ", "http://user:secret@localhost", "ftp://example.test" })
            { try { ServerAddress.Candidates(bad); throw new Exception("Accepted invalid address: " + bad); } catch (ArgumentException) { } }
            Assert(ServerAddress.ParseVersion("10.11.0-rc2") == new Version(10, 11, 0) && ServerAddress.ParseVersion("inconnue") is null, "Server version parsing");
            return Task.CompletedTask;
        });
        await Test("Erreurs attendues : une saisie refusée est dite, une ArgumentException de Mira ou de .NET est un défaut signalé", async () =>
        {
            // What the person typed: refused with a message written for them, and counted as expected on Windows and Mac.
            foreach (var input in Inputs())
            {
                try { input(); throw new Exception("Accepted"); }
                catch (UserInputException ex) { Assert(ExpectedErrors.Are(ex) && ex.Message.Length > 0 && !ex.Message.Contains("Parameter"), "Input refusal: " + ex.Message); }
            }
            try { await JellyfinSetup.ConfigureAsync(new Uri("http://127.0.0.1:1/"), "", "secret", MediaFolders.Under(Path.Combine(testRoot, "setup-input"))); throw new Exception("Accepted"); }
            catch (UserInputException) { }
            // Anything else from the Argument family is a bug: it reaches the app's handler (errors.log) instead of a quiet catch.
            foreach (var bug in new Exception[] { new ArgumentException("x"), new ArgumentNullException("x"), new ArgumentOutOfRangeException("x"), new InvalidOperationException(), new NullReferenceException() })
                Assert(!ExpectedErrors.Are(bug), bug.GetType().Name + " counted as expected");
            foreach (var expected in new Exception[] { new HttpRequestException(), new IOException(), new ServerDiscoveryException("x"), new UnauthorizedAccessException(), new TaskCanceledException(), new JsonException(), new Microsoft.Data.Sqlite.SqliteException("x", 11) })
                Assert(ExpectedErrors.Are(expected), expected.GetType().Name + " not counted as expected");
            static Action[] Inputs() => [() => ServerAddress.Candidates("  "), () => JellyfinClient.NormalizeServer("http://user:secret@localhost")];
        });
        await Test("Installation de Jellyfin : aucun dossier dans OneDrive, proposé ailleurs quand OneDrive sauvegarde Vidéos", () =>
        {
            var home = Path.Combine(testRoot, "Alex"); var cloud = Path.Combine(home, "OneDrive");
            var before = Environment.GetEnvironmentVariable("OneDrive");
            Environment.SetEnvironmentVariable("OneDrive", cloud + Path.DirectorySeparatorChar);
            try
            {
                Assert(MediaFolders.Refusal(cloud) is not null && MediaFolders.Refusal(Path.Combine(cloud, "Vidéos", "Jellyfin")) is { } refusal && refusal.Contains("OneDrive"), "In OneDrive, however deep");
                Assert(MediaFolders.Refusal(Path.Combine(home, "OneDrive films")) is null && MediaFolders.Refusal(Path.Combine(home, "Videos", "Jellyfin")) is null, "Beside it, a name that starts the same: fine");
                Assert(MediaFolders.Default(Path.Combine(cloud, "Vidéos"), home) == Path.Combine(home, "Videos", "Jellyfin"), "Videos backed up: the profile's own");
                Assert(MediaFolders.Default(Path.Combine(home, "Vidéos"), home) == Path.Combine(home, "Vidéos", "Jellyfin") && MediaFolders.Default("", home) == Path.Combine(home, "Videos", "Jellyfin"), "Videos where they were, or unknown");
            }
            finally { Environment.SetEnvironmentVariable("OneDrive", before); }
            return Task.CompletedTask;
        });
        await Test("Installation de Jellyfin : la suite part dès que Jellyfin répond, même si son installateur attend une réponse", async () =>
        {
            var server = new Uri("http://127.0.0.1:8096/");
            var ready = false; var probes = 0;
            var handler = new Handler(request =>
            {
                probes++;
                if (!ready) throw new HttpRequestException("Connection refused");
                return Task.FromResult(request.RequestUri!.AbsolutePath == "/System/Ping" ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("\"Jellyfin Server\"") }
                    : JsonResponse(new { Id = "a", Version = "12.1.0", StartupWizardCompleted = false }));
            });
            // « Could not start the Jellyfin Server service » left unanswered: the installer never ends, Jellyfin starts.
            var asking = new TaskCompletionSource<int>(); var waited = new List<int>();
            var wait = JellyfinSetup.AwaitInstallerAsync(asking.Task, server, new SyncProgress<int>(n => { waited.Add(n); if (n == 3) ready = true; }), handler, TimeSpan.FromMilliseconds(5));
            var answered = await wait.WaitAsync(TimeSpan.FromSeconds(5));
            Assert(answered is { ExitCode: null, State: { Version: "12.1.0", WizardCompleted: false } } && waited.SequenceEqual([1, 2, 3]), $"Jellyfin answering while the installer asks: {answered}, {string.Join(",", waited)}");
            // The installer ends first, Jellyfin not yet started: its exit code, for the wait that follows.
            ready = false; probes = 0;
            var ended = new TaskCompletionSource<int>();
            var exit = JellyfinSetup.AwaitInstallerAsync(ended.Task, server, new SyncProgress<int>(n => { if (n == 1) ended.SetResult(2); }), handler, TimeSpan.FromSeconds(30));
            Assert(await exit.WaitAsync(TimeSpan.FromSeconds(5)) == new InstallerWait(2, null) && probes == 1, "Installer ending before Jellyfin answers");
            // Already ended: nothing asked of Jellyfin.
            probes = 0;
            Assert(await JellyfinSetup.AwaitInstallerAsync(Task.FromResult(0), server, null, handler) == new InstallerWait(0, null) && probes == 0, "Ended installer");
        });
        await Test("Recherche du serveur : première adresse Jellyfin dans l’ordre, autres serveurs et versions anciennes refusés", async () =>
        {
            HttpResponseMessage Info(string version = "10.10.3", string product = "Jellyfin Server") => JsonResponse(new { ServerName = "Salon", Version = version, ProductName = product, Id = "server-1" });
            Handler Serve(Func<Uri, HttpResponseMessage> answer) => new(request => Task.FromResult(answer(request.RequestUri!)));
            var asked = new System.Collections.Concurrent.ConcurrentBag<string>();
            // The HTTPS port is closed and port 80 is a router page: the server is on 8096.
            var found = await ServerAddress.DiscoverAsync("nas", Serve(uri =>
            {
                asked.Add(uri.AbsoluteUri);
                return uri.Scheme == "https" ? throw new HttpRequestException("refusé") : uri.Port == 8096 ? Info() : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>routeur</html>") };
            }));
            Assert(found == new ServerInfo("http://nas:8096/", "Salon", "10.10.3", "server-1"), "Wrong server: " + found);
            Assert(asked.All(x => x.EndsWith("/System/Info/Public")), "Something other than the public information was requested");
            // Both answer: HTTPS wins.
            Assert((await ServerAddress.DiscoverAsync("nas", Serve(_ => Info()))).Address == "https://nas/", "HTTPS not preferred");
            // HTTPS never answers (a firewall dropping it): port 8096 is used after a short grace, not the whole timeout.
            var clock = Stopwatch.StartNew();
            var silent = await ServerAddress.DiscoverAsync("nas", new Handler(async request =>
            {
                if (request.RequestUri!.Scheme == "https") await Task.Delay(Timeout.Infinite);
                return request.RequestUri.Port == 8096 ? Info() : new HttpResponseMessage(HttpStatusCode.NotFound);
            }));
            Assert(silent.Address == "http://nas:8096/" && clock.Elapsed < ServerAddress.ProbeTimeout - TimeSpan.FromSeconds(2), $"Waited {clock.Elapsed} for {silent.Address}");
            // A proxy redirecting to HTTPS: the final address is kept.
            var redirected = await ServerAddress.DiscoverAsync("http://example.test/jellyfin", Serve(uri =>
            { var response = Info(); response.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.test/jellyfin/System/Info/Public"); return response; }));
            Assert(redirected.Address == "https://example.test/jellyfin/", "Redirected address not kept: " + redirected.Address);
            async Task Refused(string input, Handler handler, string expected)
            {
                try { await ServerAddress.DiscoverAsync(input, handler); throw new Exception("Accepted: " + input); }
                catch (ServerDiscoveryException ex) { Assert(ex.Message.Contains(expected), $"Unexpected message for {input}: {ex.Message}"); }
            }
            await Refused("http://nas:8096", Serve(_ => Info("4.8.10", "Emby Server")), "pas un serveur Jellyfin");
            await Refused("http://nas:8096", Serve(_ => new HttpResponseMessage(HttpStatusCode.NotFound)), "pas un serveur Jellyfin");
            await Refused("http://nas:8096", Serve(_ => Info("10.8.13")), "10.8.13");
            // Jellyfin refusing this device's address (remote connections off, an address outside its local networks): an empty
            // 503 to everything (12.4), never « not a Jellyfin server »; its 503 while it starts is a page.
            await Refused("http://nas:8096", Serve(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)), "Autoriser les connexions à distance");
            await Refused("http://nas:8096", Serve(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("<html>Jellyfin Server is loading</html>", System.Text.Encoding.UTF8, "text/html") }), "pas un serveur Jellyfin");
            // A Jellyfin whose setup wizard was never finished: no account exists, the sign-in would only say « wrong password ».
            await Refused("http://nas:8096", Serve(_ => JsonResponse(new { ServerName = "Salon", Version = "12.4.0", ProductName = "Jellyfin Server", Id = "server-1", StartupWizardCompleted = false })), "pas encore configuré");
            // On this Windows PC, Mira's own « Installer Jellyfin » finishes it: said before the page in a browser.
            Assert(ServerAddress.NotSetUp("http://localhost:8096/", here: true) is var here && here.Contains("« Installer Jellyfin »") && here.Contains("http://localhost:8096/web") && !ServerAddress.NotSetUp("http://nas:8096/", here: false).Contains("Installer Jellyfin"), "Jellyfin installed here, not set up: " + ServerAddress.NotSetUp("http://localhost:8096/", here: true));
            Assert((await ServerAddress.DiscoverAsync("http://nas:8096", Serve(_ => JsonResponse(new { ServerName = "Salon", Version = "12.4.0", ProductName = "Jellyfin Server", Id = "server-1", StartupWizardCompleted = true })))).Configured, "A set up Jellyfin read as not set up");
            await Refused("https://nas", Serve(_ => throw new HttpRequestException("TLS", new System.Security.Authentication.AuthenticationException())), "certificat");
            await Refused("nas", Serve(_ => throw new HttpRequestException("refusé")), "Aucun serveur Jellyfin");
            // Every address fails at the same instant, while the search looks at them (Mira's Tailscale node refuses ports 443
            // and 80 at once): said in words each time, never an error of the search itself.
            for (var round = 0; round < 300; round++)
            {
                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var together = Refused("nas", new Handler(async _ => { await gate.Task; throw new HttpRequestException("refusé"); }), "Aucun serveur Jellyfin");
                gate.SetResult();
                await together;
            }
        });
        await Test("Serveur trouvé sans le taper : réponse de Jellyfin sur le réseau, appareils Tailscale, ordre et adresse gardée", () =>
        {
            var lan = IPAddress.Parse("192.168.1.42");
            byte[] Bytes(string json) => Encoding.UTF8.GetBytes(json);
            // Jellyfin 12.1's answer, as read in its container: the address it is reached at from that network.
            var reply = ServerSearch.Reply(Bytes("""{"Address":"http://192.168.1.42:8096","Id":"0d07f480c3c54c588da1d5ba7c7a1662","Name":"MAISON-PC","EndpointAddress":null}"""), lan);
            Assert(reply == new ServerSearch.Found("http://192.168.1.42:8096/", "MAISON-PC", "0d07f480c3c54c588da1d5ba7c7a1662", ServerSearch.Place.Home), "Answer: " + reply);
            // An address on no network is the one the answer came from; a published one is kept.
            Assert(ServerSearch.Reply(Bytes("""{"Address":"http://127.0.0.1:8096","Id":"a","Name":"nas"}"""), lan)?.Address == "http://192.168.1.42:8096/"
                && ServerSearch.Reply(Bytes("""{"Address":"http://0.0.0.0:8096/jellyfin","Id":"a"}"""), lan) is { Address: "http://192.168.1.42:8096/jellyfin/", Name: "Jellyfin" }
                && ServerSearch.Reply(Bytes("""{"Address":"https://jellyfin.example.test","Id":"a","Name":"nas"}"""), lan)?.Address == "https://jellyfin.example.test/", "Address of the answer");
            foreach (var bad in new[] { "", "Who is JellyfinServer?", "[]", """{"Address":"http://192.168.1.42:8096"}""", """{"Address":"ftp://nas","Id":"a"}""", """{"Address":"nas:8096","Id":"a"}""", """{"Address":"http://u:p@nas","Id":"a"}""", """{"Address":7,"Id":"a"}""" })
                Assert(ServerSearch.Reply(Bytes(bad), lan) is null, "Accepted: " + bad);

            // Each server once, at the address that serves best: Tailscale's also works at home, and wherever either goes.
            ServerSearch.Found At(string id, string name, string address, ServerSearch.Place where) => new(address, name, id, where);
            var ranked = ServerSearch.Ranked([
                At("far", "Chez Léa", "http://100.70.0.9:8096/", ServerSearch.Place.Tailnet),
                At("nas", "Salon", "http://192.168.1.20:8096/", ServerSearch.Place.Home),
                At("pc", "PC", "http://192.168.1.42:8096/", ServerSearch.Place.Home), At("PC", "PC", "http://100.88.12.34:8096/", ServerSearch.Place.Tailnet),
                At("here", "Ici", "http://192.168.1.10:8096/", ServerSearch.Place.Home), At("here", "Ici", "http://127.0.0.1:8096/", ServerSearch.Place.ThisComputer),
            ]);
            Assert(ranked.Select(x => x.Address).SequenceEqual(["http://127.0.0.1:8096/", "http://100.88.12.34:8096/", "http://192.168.1.20:8096/", "http://100.70.0.9:8096/"]), "Ranked: " + string.Join(" ; ", ranked));

            // Tailscale: the devices that may run Jellyfin, online, never a VPN's exit nodes.
            const string status = """
                {"BackendState":"Running","Self":{"HostName":"nouveau-pc","TailscaleIPs":["100.80.0.2"]},"Peer":{
                 "k1":{"HostName":"MAISON-PC","DNSName":"maison-pc.tail1234.ts.net.","OS":"windows","TailscaleIPs":["fd7a:115c:a1e0::1","100.88.12.34"],"Online":true},
                 "k2":{"HostName":"iPhone","OS":"iOS","TailscaleIPs":["100.80.0.3"],"Online":true},
                 "k3":{"HostName":"vieux-pc","OS":"windows","TailscaleIPs":["100.80.0.4"],"Online":false},
                 "k4":{"HostName":"se-got-wg-001","DNSName":"se-got-wg-001.mullvad.ts.net.","OS":"linux","TailscaleIPs":["100.90.0.1"],"Online":true,"Location":{"Country":"Sweden"}},
                 "k5":{"HostName":"nas","OS":"linux","TailscaleIPs":["100.80.0.5"],"Online":true},
                 "k6":{"HostName":"ip6","OS":"linux","TailscaleIPs":["fd7a:115c:a1e0::6"],"Online":true}}}
                """;
            Assert(ServerSearch.TailnetDevices(status).SequenceEqual(["100.88.12.34", "100.80.0.5"]), "Devices: " + string.Join(", ", ServerSearch.TailnetDevices(status)));
            Assert(ServerSearch.TailnetDevices(null).Count == 0 && ServerSearch.TailnetDevices("not json").Count == 0 && ServerSearch.TailnetDevices("""{"BackendState":"Stopped"}""").Count == 0, "No Tailscale");
            var many = "{\"Peer\":{" + string.Join(",", Enumerable.Range(1, 50).Select(i => $"\"k{i}\":{{\"OS\":\"linux\",\"TailscaleIPs\":[\"100.80.1.{i}\"],\"Online\":true}}")) + "}}";
            Assert(ServerSearch.TailnetDevices(many).Count == ServerSearch.MaxDevices, "A large tailnet asked device by device");
            // The same from Mira's own node (« Tailscale intégré »), once it is signed in.
            var node = new TailnetStatus
            {
                State = TailnetStates.Running,
                Peers =
                [
                    new() { HostName = "MAISON-PC", DnsName = "maison-pc.tail1234.ts.net", Os = "windows", Ips = ["100.88.12.34", "fd7a:115c:a1e0::1"], Online = true },
                    new() { HostName = "iPhone", Os = "iOS", Ips = ["100.80.0.3"], Online = true },
                    new() { HostName = "vieux-pc", Os = "windows", Ips = ["100.80.0.4"], Online = false },
                    new() { HostName = "se-got-wg-001", DnsName = "se-got-wg-001.mullvad.ts.net", Os = "linux", Ips = ["100.90.0.1"], Online = true },
                    new() { HostName = "nas", Os = "linux", Ips = ["100.80.0.5"], Online = true },
                    new() { HostName = "ip6", Os = "linux", Ips = ["fd7a:115c:a1e0::6"], Online = true },
                ],
            };
            Assert(ServerSearch.NodeDevices(node).SequenceEqual(["100.88.12.34", "100.80.0.5"]), "Devices of the node: " + string.Join(", ", ServerSearch.NodeDevices(node)));
            Assert(ServerSearch.NodeDevices(node with { State = TailnetStates.NeedsLogin }).Count == 0 && ServerSearch.NodeDevices(null).Count == 0, "A node not signed in has devices");

            // Where the question is broadcast: each network's own broadcast address, none for Tailscale or a single address.
            IPAddress? Broadcast(string address, string mask) => ServerSearch.Broadcast(IPAddress.Parse(address), IPAddress.Parse(mask));
            Assert(Broadcast("192.168.1.20", "255.255.255.0")?.ToString() == "192.168.1.255" && Broadcast("10.0.5.3", "255.255.0.0")?.ToString() == "10.0.255.255"
                && Broadcast("100.88.12.34", "255.192.0.0") is null && Broadcast("192.168.1.20", "255.255.255.255") is null && Broadcast("169.254.3.4", "255.255.0.0") is null
                && ServerSearch.Broadcast(IPAddress.Parse("fe80::1"), IPAddress.Parse("255.255.255.0")) is null && ServerSearch.Broadcast(IPAddress.Parse("192.168.1.20"), null) is null, "Broadcast addresses");

            // What the login screen says.
            Assert(ServerSearch.Said(ranked[0], "ce PC") == "Jellyfin trouvé sur ce PC." && ServerSearch.Said(ranked[2], "ce PC") == "Trouvé sur ton réseau : Salon."
                && ServerSearch.Said(ranked[1], "ce PC").StartsWith("Trouvé par Tailscale : PC.") && ServerSearch.Choice(ranked[2]) == "Salon · 192.168.1.20", "Texts");
            return Task.CompletedTask;
        });
        await Test("Serveur trouvé sans le taper : ce PC, le réseau et Tailscale demandés ensemble, un appareil muet n’attend pas plus que la recherche", async () =>
        {
            HttpResponseMessage Info(string id, string name) => JsonResponse(new { ServerName = name, Version = "12.1.0", ProductName = "Jellyfin Server", Id = id });
            var asked = new System.Collections.Concurrent.ConcurrentBag<string>();
            var handler = new Handler(async request =>
            {
                asked.Add(request.RequestUri!.GetLeftPart(UriPartial.Path));
                return request.RequestUri.Host switch
                {
                    "100.88.12.34" => Info("pc", "MAISON-PC"),
                    "100.80.0.5" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>routeur</html>") },
                    "100.80.0.6" => await Task.Delay(Timeout.Infinite, CancellationToken.None).ContinueWith(_ => Info("x", "x")),
                    _ => throw new HttpRequestException("refusé"),
                };
            });
            var home = (CancellationToken _) => Task.FromResult<IReadOnlyList<ServerSearch.Found>>([
                new("http://192.168.1.42:8096/", "MAISON-PC", "pc", ServerSearch.Place.Home), new("http://192.168.1.20:8096/", "Salon", "nas", ServerSearch.Place.Home)]);
            var clock = Stopwatch.StartNew();
            var found = await ServerSearch.FindAsync(["100.88.12.34", "100.80.0.5", "100.80.0.6"], handler, home);
            Assert(clock.Elapsed < ServerSearch.Wait + TimeSpan.FromSeconds(2), $"Waited {clock.Elapsed}");
            Assert(found.Select(x => (x.Address, x.Where)).SequenceEqual([("http://100.88.12.34:8096/", ServerSearch.Place.Tailnet), ("http://192.168.1.20:8096/", ServerSearch.Place.Home)]), "Found: " + string.Join(" ; ", found));
            Assert(asked.All(x => x.EndsWith("/System/Info/Public")) && asked.Contains("http://127.0.0.1:8096/System/Info/Public") && asked.Count == 4, "Asked: " + string.Join(", ", asked));
            // Jellyfin on this PC comes first, at 127.0.0.1.
            var here = await ServerSearch.FindAsync([], new Handler(request => Task.FromResult(request.RequestUri!.IsLoopback ? Info("pc", "MAISON-PC") : throw new HttpRequestException("refusé"))), home);
            Assert(here.Select(x => x.Address).SequenceEqual(["http://127.0.0.1:8096/", "http://192.168.1.20:8096/"]) && here[0].Where == ServerSearch.Place.ThisComputer, "This PC: " + string.Join(" ; ", here));
        });
        await Test("Serveur qui change d’adresse : cas communs avec l’iPhone (tests/fixtures/server-move.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "server-move.json")));
            foreach (var row in fixture.RootElement.GetProperty("movable").EnumerateArray())
            {
                var connection = new Connection(row[0].GetString()!, ProofUser, "Alex", "t", "d") { ServerId = "0d07f480c3c54c588da1d5ba7c7a1662", ServerProof = ProofKey };
                Assert(ServerMove.Movable(connection) == row[1].GetBoolean(), "Movable: " + row);
            }
            Assert(!ServerMove.Movable(new Connection("http://192.168.1.42:8096/", ProofUser, "Alex", "t", "d") { ServerProof = ProofKey }), "Movable without its id");
            // Without the extension's key, nothing proves a server found elsewhere is this one: never moved.
            Assert(!ServerMove.Movable(new Connection("http://192.168.1.42:8096/", ProofUser, "Alex", "t", "d") { ServerId = "a" }), "Movable without its proof key");
            Assert(!ServerMove.Movable(new Connection("http://192.168.1.42:8096/Mira/guest/", ProofUser, "Alex", "t", "d") { ServerId = "a", ServerProof = ProofKey }), "A party's guest movable");
            foreach (var row in fixture.RootElement.GetProperty("neighbours").EnumerateArray())
            {
                var asked = ServerMove.Neighbours(row[0].GetString()!, IPAddress.Parse(row[1].GetString()!), row[2].GetInt32());
                Assert(asked.Count == row[3].GetInt32() && asked.FirstOrDefault() == row[4].GetString() && asked.LastOrDefault() == row[5].GetString() && asked.Distinct().Count() == asked.Count,
                    $"Neighbours of {row}: {asked.Count}, {asked.FirstOrDefault()} … {asked.LastOrDefault()}");
            }
            return Task.CompletedTask;
        });
        await Test("Serveur qui change d’adresse : la preuve de l’extension, cas communs avec l’iPhone (tests/fixtures/server-proof.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "server-proof.json")));
            var root = fixture.RootElement;
            var key = ServerProof.Key(Convert.FromBase64String(root.GetProperty("secret").GetString()!), root.GetProperty("user").GetString()!);
            Assert(Convert.ToBase64String(key) == root.GetProperty("key").GetString(), "Key: " + Convert.ToBase64String(key));
            foreach (var row in root.GetProperty("proofs").EnumerateArray())
            {
                var (nonce, host, proof) = (row[0].GetString()!, row[1].GetString()!, row[2].GetString()!);
                Assert(ServerProof.Prove(key, nonce, host) == proof && ServerProof.Holds(Convert.ToBase64String(key), nonce, host, proof), "Proof: " + row);
                Assert(!ServerProof.Holds(Convert.ToBase64String(key), nonce, "192.168.1.58:8096", proof) && !ServerProof.Holds(Convert.ToBase64String(key), nonce + "x", host, proof)
                    && !ServerProof.Holds(Convert.ToBase64String(new byte[32]), nonce, host, proof) && !ServerProof.Holds(null, nonce, host, proof) && !ServerProof.Holds(Convert.ToBase64String(key), nonce, host, "pas du base64"), "Another host, nonce or key: " + row);
            }
            var nonces = Enumerable.Range(0, 20).Select(_ => ServerProof.NewNonce()).ToList();
            Assert(nonces.Distinct().Count() == 20 && nonces.All(ServerProof.IsNonce) && !ServerProof.IsNonce("court") && !ServerProof.IsNonce(new string('a', 40) + "&x=1"), "Nonces: " + nonces[0]);
            Assert(ServerProof.PlainId(root.GetProperty("user").GetString()) == "5f0c8e0e2b6f4c7a9d1e3b2a4c6d8e0f" && ServerProof.PlainId("u1") is null, "User ids");
            // Waiting less and less often when nothing is found (a network that is not the home's).
            Assert(ServerMove.After(0) == ServerMove.Every && ServerMove.After(1) == ServerMove.Every && ServerMove.After(2) == TimeSpan.FromMinutes(4) && ServerMove.After(5) == TimeSpan.FromMinutes(30) && ServerMove.After(50) == TimeSpan.FromMinutes(30), "After");
            return Task.CompletedTask;
        });
        await Test("Serveur qui change d’adresse : le même id ailleurs chez toi, le compte et ses données gardés", () =>
        {
            const string id = "0d07f480c3c54c588da1d5ba7c7a1662";
            var connection = new Connection("http://192.168.1.42:8096/", "u1", "Alex", "t", "d") { ServerId = id };
            ServerSearch.Found At(string address, string server, ServerSearch.Place where) => new(address, "MAISON-PC", server, where);
            // Its id, written with dashes or in capitals, at another address; never another server, nor through Tailscale.
            Assert(ServerMove.Found(connection, [At("http://192.168.1.20:8096/", "nas", ServerSearch.Place.Home), At("http://100.88.12.34:8096/", id, ServerSearch.Place.Tailnet),
                At("http://192.168.1.57:8096/", "0D07F480-C3C5-4C58-8DA1-D5BA7C7A1662", ServerSearch.Place.Home)]) == "http://192.168.1.57:8096/", "Found at home");
            Assert(ServerMove.Found(connection, [At("http://192.168.1.57:8096/", id, ServerSearch.Place.Home), At("http://127.0.0.1:8096/", id, ServerSearch.Place.ThisComputer)]) == "http://127.0.0.1:8096/", "This PC first");
            Assert(ServerMove.Found(connection, [At("http://192.168.1.42:8096/", id, ServerSearch.Place.Home), At("http://100.88.12.34:8096/", id, ServerSearch.Place.Tailnet)]) is null, "Same address or Tailscale taken");
            Assert(ServerMove.Found(connection with { Server = "https://192.168.1.42:8920/" }, [At("http://192.168.1.57:8096/", id, ServerSearch.Place.Home)]) is null
                && ServerMove.Found(connection with { Server = "https://192.168.1.42:8920/" }, [At("https://192.168.1.57:8920/", id, ServerSearch.Place.Home)]) == "https://192.168.1.57:8920/", "https:// for https:// only");

            // Moved: the address signed in at still names its cache, artwork and copies, however often it moves.
            var moved = ServerMove.Moved(connection, "http://192.168.1.57:8096");
            var again = ServerMove.Moved(moved, "http://192.168.1.60:8096/");
            Assert(moved.Server == "http://192.168.1.57:8096/" && moved.Origin == "http://192.168.1.42:8096/" && again.Origin == moved.Origin && again.ServerId == id, "Moved: " + again);
            Assert(AccountData.LibraryProfile(again) == AccountData.LibraryProfile(connection) && AccountData.ImageFolder("p", again) == AccountData.ImageFolder("p", connection)
                && OfflineCopies.AccountFolder("c", again) == OfflineCopies.AccountFolder("c", connection), "Account data renamed by the move");
            // Kept with the session, and read from a session written before (neither then).
            var saved = JsonSerializer.Deserialize<Connection>(JsonSerializer.Serialize(again, Json.Options), Json.Options)!;
            var old = JsonSerializer.Deserialize<Connection>("""{"Server":"http://192.168.1.42:8096/","UserId":"u1","UserName":"Alex","Token":"t","DeviceId":"d"}""", Json.Options)!;
            Assert(saved == again && !JsonSerializer.Serialize(again, Json.Options).Contains("Account") && old.ServerId is null && old.Origin is null && old.Account == old.Server, "Session file: " + saved);
            var was = Lang.Code; Lang.Use(Lang.English);
            try { Assert(ServerMove.Said(connection.Server, moved.Server) == "Your router gave Jellyfin’s PC another address (192.168.1.42 → 192.168.1.57): Mira found it again on its own.", ServerMove.Said(connection.Server, moved.Server)); }
            finally { Lang.Use(was); }
            return Task.CompletedTask;
        });
        await Test("Tailscale sur Mac : le programme de son app répond en ligne de commande, même Mira ouverte depuis le Dock", () =>
        {
            // A stand-in for Tailscale.app's program, which opens the app unless its environment says a terminal runs it: the
            // Dock gives none of it (macOS and Linux; Windows has no such program).
            if (OperatingSystem.IsWindows()) return Task.CompletedTask;
            var program = Path.Combine(testRoot, "Tailscale");
            File.WriteAllText(program, """
                #!/bin/sh
                [ "$TAILSCALE_BE_CLI" = 1 ] || { echo "The Tailscale app opens."; exit 0; }
                [ "$1 $2" = "status --json" ] && echo '{"Peer":{"a":{"Online":true,"OS":"windows","TailscaleIPs":["100.88.12.34"]}}}'
                """.ReplaceLineEndings("\n"));
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var said = Mira.Mac.Services.TailscaleCli.Status(program);
            Assert(ServerSearch.TailnetDevices(said).SequenceEqual(["100.88.12.34"]), "Tailscale's app said: " + said);
            return Task.CompletedTask;
        });
        await Test("Serveur qui change d’adresse : retrouvé par Jellyfin sur le réseau, sinon adresse par adresse, jamais un autre", async () =>
        {
            const string id = "0d07f480c3c54c588da1d5ba7c7a1662";
            var connection = new Connection("http://192.168.1.42:8096/", ProofUser, "Alex", "t", "d") { ServerId = id, ServerProof = ProofKey };
            HttpResponseMessage Info(string server) => JsonResponse(new { ServerName = "MAISON-PC", Version = "12.1.0", ProductName = "Jellyfin Server", Id = server });
            var asked = new System.Collections.Concurrent.ConcurrentBag<string>();
            // The real server signs with the extension's secret; an impostor answers with the id it read, and a proof of its own.
            Handler Answers(Dictionary<string, string> servers, string? impostor = null, string? relayedTo = null) => new(request =>
            {
                var uri = request.RequestUri!;
                asked.Add(uri.Host);
                // No token leaves while it is looked for.
                Assert(request.Headers.Authorization is null && !request.Headers.Contains("Authorization"), "Token sent to " + uri);
                if (uri.AbsolutePath == "/Mira/proof")
                {
                    var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                    if (uri.Host == impostor) return Task.FromResult(JsonResponse(new { proof = Convert.ToBase64String(new byte[32]) }));
                    var key = ServerProof.Key(ProofSecret, query["user"]!);
                    return Task.FromResult(JsonResponse(new { proof = ServerProof.Prove(key, query["nonce"]!, relayedTo ?? uri.Authority) }));
                }
                return servers.TryGetValue(uri.Host, out var server) ? Task.FromResult(Info(server)) : throw new HttpRequestException("refusé");
            });
            var own = new List<(IPAddress, int)> { (IPAddress.Parse("192.168.1.10"), 24) };
            // Jellyfin's discovery answers from its new address.
            var found = await ServerMove.FindAsync(connection, Answers(new() { ["192.168.1.57"] = id }),
                _ => Task.FromResult<IReadOnlyList<ServerSearch.Found>>([new("http://192.168.1.57:8096/", "MAISON-PC", id, ServerSearch.Place.Home)]), own);
            Assert(found is { Server: "http://192.168.1.57:8096/", Origin: "http://192.168.1.42:8096/", Token: "t" }, "By discovery: " + found);
            // Silent to discovery (in a container): each address of the network, the other Jellyfin of the house left alone.
            asked.Clear();
            var clock = Stopwatch.StartNew();
            found = await ServerMove.FindAsync(connection, Answers(new() { ["192.168.1.20"] = "nas", ["192.168.1.57"] = id }),
                _ => Task.FromResult<IReadOnlyList<ServerSearch.Found>>([new("http://192.168.1.20:8096/", "Salon", "nas", ServerSearch.Place.Home)]), own);
            Assert(found?.Server == "http://192.168.1.57:8096/" && clock.Elapsed < ServerSearch.Wait + ServerMove.Wait + TimeSpan.FromSeconds(3), $"Address by address: {found} in {clock.Elapsed}");
            Assert(!asked.Contains("192.168.1.10") && !asked.Contains("192.168.1.42") && asked.All(x => x.StartsWith("192.168.1.", StringComparison.Ordinal) || x == "127.0.0.1"), "Asked: " + string.Join(", ", asked.Order()));
            // Nowhere, another home's network, or nothing to look for: null.
            Assert(await ServerMove.FindAsync(connection, Answers(new() { ["192.168.1.20"] = "nas" }), _ => Task.FromResult<IReadOnlyList<ServerSearch.Found>>([]), own) is null, "Another server taken");
            Assert(await ServerMove.FindAsync(connection, Answers(new() { ["192.168.0.57"] = id }), _ => Task.FromResult<IReadOnlyList<ServerSearch.Found>>([]), [(IPAddress.Parse("192.168.0.10"), 24)]) is null, "Another network asked");
            asked.Clear();
            Assert(await ServerMove.FindAsync(connection with { ServerId = null }, Answers(new() { ["192.168.1.57"] = id }), _ => Task.FromResult<IReadOnlyList<ServerSearch.Found>>([]), own) is null && asked.IsEmpty, "Looked for without its id");
            // A device that answers with the server's public id, at a hotel on 192.168.1.x too: no proof, no token.
            Assert(await ServerMove.FindAsync(connection, Answers(new() { ["192.168.1.57"] = id }, impostor: "192.168.1.57"),
                _ => Task.FromResult<IReadOnlyList<ServerSearch.Found>>([new("http://192.168.1.57:8096/", "MAISON-PC", id, ServerSearch.Place.Home)]), own) is null, "An impostor with the public id taken");
            // One that passes the question on to the real server by another way: signed for another address, refused.
            Assert(await ServerMove.FindAsync(connection, Answers(new() { ["192.168.1.57"] = id }, relayedTo: "jellyfin.example.test"), _ => Task.FromResult<IReadOnlyList<ServerSearch.Found>>([]), own) is null, "A relayed proof taken");
            asked.Clear();
            Assert(await ServerMove.FindAsync(connection with { ServerProof = null }, Answers(new() { ["192.168.1.57"] = id }), _ => Task.FromResult<IReadOnlyList<ServerSearch.Found>>([]), own) is null
                && !asked.Any(x => x.StartsWith("192.168.1.", StringComparison.Ordinal)), "Home network asked without its proof key: " + string.Join(", ", asked));
        });
        await Test("Serveur qui change d’adresse : loin de chez toi par Tailscale, puis l’adresse de la maison dès qu’elle répond", async () =>
        {
            const string id = "0d07f480c3c54c588da1d5ba7c7a1662";
            var connection = new Connection("http://192.168.1.42:8096/", ProofUser, "Alex", "t", "d") { ServerId = id };
            HttpResponseMessage Info(string server) => JsonResponse(new { ServerName = "MAISON-PC", Version = "12.1.0", ProductName = "Jellyfin Server", Id = server });
            var asked = new System.Collections.Concurrent.ConcurrentBag<string>();
            Handler Answers(Dictionary<string, string> servers) => new(request =>
            {
                var uri = request.RequestUri!;
                asked.Add(uri.Host);
                Assert(request.Headers.Authorization is null, "Token sent to " + uri);
                if (uri.AbsolutePath == "/Mira/proof")
                {
                    var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                    return Task.FromResult(JsonResponse(new { proof = ServerProof.Prove(ServerProof.Key(ProofSecret, query["user"]!), query["nonce"]!, uri.Authority) }));
                }
                return servers.TryGetValue(uri.Host, out var server) ? Task.FromResult(Info(server)) : throw new HttpRequestException("refusé");
            });
            var nobody = (Func<CancellationToken, Task<IReadOnlyList<ServerSearch.Found>>>)(_ => Task.FromResult<IReadOnlyList<ServerSearch.Found>>([]));
            var hotel = new List<(IPAddress, int)> { (IPAddress.Parse("10.20.0.7"), 24) };
            // At a friend's: the home address silent, the PC's Tailscale address answers (even without the extension's key).
            Assert(ServerMove.Searchable(connection) && !ServerMove.Movable(connection), "Searchable without its key");
            var away = await ServerMove.FindAsync(connection, Answers(new() { ["100.88.12.34"] = id, ["100.90.1.3"] = "autre" }), nobody, hotel, ["100.90.1.3", "100.88.12.34"]);
            Assert(away is { Server: "http://100.88.12.34:8096/", Home: "http://192.168.1.42:8096/", Origin: "http://192.168.1.42:8096/", Token: "t" }, "Away: " + away);
            Assert(AccountData.LibraryProfile(away!) == AccountData.LibraryProfile(connection) && !StreamQuality.AtHome(away!.Server), "Account data, quality away");
            // On a phone's hotspot, its first answer through a relay of Tailscale comes after the 2.5 s of the home network.
            var relay = new Handler(async request => { await Task.Delay(TimeSpan.FromSeconds(4)); return await new HttpMessageInvoker(Answers(new() { ["100.88.12.34"] = id })).SendAsync(request, default); });
            Assert(ServerSearch.TailnetWait > TimeSpan.FromSeconds(4) && await ServerMove.FindAsync(connection, relay, nobody, hotel, ["100.88.12.34"]) is { Server: "http://100.88.12.34:8096/" }, "Slow relay not waited for");
            // At home, one request took too long but Jellyfin still answers there, slowly: never through Tailscale for that (C7-2).
            var busy = new Handler(async request => { if (request.RequestUri!.Host == "192.168.1.42") await Task.Delay(TimeSpan.FromSeconds(3)); return await new HttpMessageInvoker(Answers(new() { ["192.168.1.42"] = id, ["100.88.12.34"] = id })).SendAsync(request, default); });
            var stayed = await ServerMove.FindAsync(connection, busy, nobody, [(IPAddress.Parse("192.168.1.10"), 24)], ["100.88.12.34"]);
            Assert(stayed is null, "A slow Jellyfin at home left for Tailscale: " + stayed);
            // A laptop waking at home: its Wi-Fi comes back during the search, after the home address was refused at once, and
            // Tailscale (its adapter always there) answers a connection asked before it: home all the same.
            var woke = Stopwatch.StartNew();
            var waking = new Handler(async request =>
            {
                var home = request.RequestUri!.Host == "192.168.1.42";
                if (home && woke.Elapsed < TimeSpan.FromSeconds(1.5)) throw new HttpRequestException("The network is unreachable.");
                if (request.RequestUri.Host == "100.88.12.34" && woke.Elapsed < TimeSpan.FromSeconds(1.5)) await Task.Delay(TimeSpan.FromSeconds(3));
                return await new HttpMessageInvoker(Answers(new() { ["192.168.1.42"] = id, ["100.88.12.34"] = id })).SendAsync(request, default);
            });
            stayed = await ServerMove.FindAsync(connection, waking, nobody, [(IPAddress.Parse("192.168.1.10"), 24)], ["100.88.12.34"]);
            Assert(stayed is null, "A laptop waking at home sent through Tailscale: " + stayed);
            // Another server of the tailnet is never taken; a tailnet that does not answer, nothing.
            Assert(await ServerMove.FindAsync(connection, Answers(new() { ["100.90.1.3"] = "autre" }), nobody, hotel, ["100.90.1.3"]) is null, "Another device taken");
            // With the key, a device of the tailnet proves it too: one that answers with the id only is not taken.
            Assert(await ServerMove.FindAsync(connection with { ServerProof = Convert.ToBase64String(new byte[32]) }, Answers(new() { ["100.88.12.34"] = id }), nobody, hotel, ["100.88.12.34"]) is null, "Proof skipped on the tailnet");
            // Back home: the home address answers again, Tailscale's forgotten.
            Assert(await ServerMove.HomeAgainAsync(away!, Answers(new() { ["100.88.12.34"] = id })) is null, "Home again while it is silent");
            var back = await ServerMove.HomeAgainAsync(away!, Answers(new() { ["192.168.1.42"] = id }));
            Assert(back is { Server: "http://192.168.1.42:8096/", Home: null, Origin: null } && back.Account == connection.Account && StreamQuality.AtHome(back.Server), "Back: " + back);
            Assert(await ServerMove.HomeAgainAsync(away! with { ServerId = "autre" }, Answers(new() { ["192.168.1.42"] = id })) is null && await ServerMove.HomeAgainAsync(connection, Answers(new() { ["192.168.1.42"] = id })) is null, "Home again: another server, or not away");
            // Through Tailscale when Mira closed, the home address answering as it opens: the search goes home first.
            var opened = await ServerMove.FindAsync(away!, Answers(new() { ["192.168.1.42"] = id, ["100.88.12.34"] = id }), nobody, hotel, ["100.88.12.34"]);
            Assert(opened is { Server: "http://192.168.1.42:8096/", Home: null }, "Home first: " + opened);
            // Kept with the session.
            var saved = JsonSerializer.Deserialize<Connection>(JsonSerializer.Serialize(away, Json.Options), Json.Options)!;
            Assert(saved == away, "Session file: " + saved);
            // Searched again less and less often, never through Tailscale for a party's guest.
            Assert(!ServerMove.Searchable(new Connection("http://192.168.1.42:8096/Mira/guest/", ProofUser, "Alex", "t", "d") { ServerId = id }) && !ServerMove.Searchable(connection with { ServerId = null }), "Guest or no id");
        });
        await Test("Serveur qui change d’adresse : une nouvelle box, Tailscale qui répond aussi, et Mira revient quand même à la maison", async () =>
        {
            const string id = "0d07f480c3c54c588da1d5ba7c7a1662", old = "http://192.168.1.42:8096/", through = "http://100.88.12.34:8096/";
            var connection = new Connection(old, ProofUser, "Alex", "t", "d") { ServerId = id, ServerProof = ProofKey };
            Handler Answers(params string[] hosts) => new(request =>
            {
                var uri = request.RequestUri!;
                Assert(request.Headers.Authorization is null, "Token sent to " + uri);
                if (!hosts.Contains(uri.Host)) throw new HttpRequestException("refusé");
                if (uri.AbsolutePath != "/Mira/proof") return Task.FromResult(JsonResponse(new { ServerName = "MAISON-PC", Version = "12.1.0", ProductName = "Jellyfin Server", Id = id }));
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                return Task.FromResult(JsonResponse(new { proof = ServerProof.Prove(ServerProof.Key(ProofSecret, query["user"]!), query["nonce"]!, uri.Authority) }));
            });
            Func<CancellationToken, Task<IReadOnlyList<ServerSearch.Found>>> Discovered(params string[] addresses) => _ => Task.FromResult<IReadOnlyList<ServerSearch.Found>>([.. addresses.Select(x => new ServerSearch.Found(x, "MAISON-PC", id, ServerSearch.Place.Home))]);
            var here = new List<(IPAddress, int)> { (IPAddress.Parse("192.168.0.10"), 24) };
            // A new box, 192.168.1.x now 192.168.0.x: Jellyfin found at home, although the tailnet's address of its PC answers too.
            var found = await ServerMove.FindAsync(connection, Answers("192.168.0.12", "100.88.12.34"), Discovered("http://192.168.0.12:8096/"), here, ["100.88.12.34"]);
            Assert(found is { Server: "http://192.168.0.12:8096/", Home: null, Origin: old }, "A new box, Tailscale on: " + found);
            // Gone through Tailscale (away, or before this version): home again at the new address, without waiting for the old one.
            var away = ServerMove.Away(connection, through);
            Assert(ServerMove.Movable(away) && !ServerMove.Movable(away with { ServerProof = null }) && !ServerMove.Movable(away with { Home = "https://jellyfin.example.com/" }), "Movable through Tailscale");
            var back = await ServerMove.HomeAgainAsync(away, Answers("192.168.0.12", "100.88.12.34"), Discovered("http://192.168.0.12:8096/"));
            Assert(back is { Server: "http://192.168.0.12:8096/", Home: null, Origin: old } && back.Account == connection.Account, "Home again at the new address: " + back);
            Assert(await ServerMove.HomeAgainAsync(away, Answers("192.168.1.42", "192.168.0.12"), Discovered("http://192.168.0.12:8096/")) is { Server: old, Home: null, Origin: null }, "The address known first");
            // Never without its proof, nor another server's, nor while nothing at home answers.
            Assert(await ServerMove.HomeAgainAsync(away with { ServerProof = Convert.ToBase64String(new byte[32]) }, Answers("192.168.0.12"), Discovered("http://192.168.0.12:8096/")) is null
                && await ServerMove.HomeAgainAsync(away with { ServerId = "autre" }, Answers("192.168.0.12"), Discovered("http://192.168.0.12:8096/")) is null
                && await ServerMove.HomeAgainAsync(away, Answers("100.88.12.34"), Discovered()) is null, "Taken home without its proof");
            // Its address changed while Mira was away, Tailscale cut once back: by discovery, or address by address.
            found = await ServerMove.FindAsync(away, Answers("192.168.1.57"), Discovered("http://192.168.1.57:8096/"), here, []);
            Assert(found is { Server: "http://192.168.1.57:8096/", Home: null, Origin: old }, "Tailscale cut, at home: " + found);
            found = await ServerMove.FindAsync(away, Answers("192.168.1.57"), Discovered(), [(IPAddress.Parse("192.168.1.10"), 24)], []);
            Assert(found is { Server: "http://192.168.1.57:8096/", Home: null, Origin: old }, "Tailscale cut, address by address: " + found);
            // Still away, Tailscale answering: it stays as it is.
            Assert(await ServerMove.FindAsync(away, Answers("100.88.12.34"), Discovered(), [(IPAddress.Parse("10.20.0.7"), 24)], ["100.88.12.34"]) is null, "Moved while still away");
        });
        await Test("Jellyfin lent ou absent : un rafraîchissement discret qui expire ne dit « Hors connexion » qu’après un changement de réseau sans réponse, ou s’il l’était déjà", async () =>
        {
            // Jellyfin's PC: whether it is reached at all, and whether its library answers in time (a scan under way).
            var (reached, slow) = (true, false); var pings = 0; var refusals = 0;
            using var client = new JellyfinClient(new("http://192.168.1.42:8096/", ProofUser, "Alex", "t", "d"), new Handler(async request =>
            {
                var ping = request.RequestUri!.AbsolutePath == "/System/Ping";
                if (ping) pings++;
                if (ping && refusals-- > 0) throw new HttpRequestException("The network is unreachable.");
                if (reached && ping) return new HttpResponseMessage(HttpStatusCode.OK);
                // Neither a refusal nor an answer: HttpClient gives up after its 12 s, sooner here.
                if (!reached && ping) await Task.Delay(TimeSpan.FromSeconds(30));
                if (!reached || slow) throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException());
                return JsonResponse(new { Items = Array.Empty<object>(), TotalRecordCount = 0 });
            }));
            var silence = new JellyfinSilence(TimeSpan.FromSeconds(1.5));
            var offline = false;
            // What RefreshAsync of Windows does of a background refresh, and the network's change before it (AskOnNewNetworkAsync).
            async Task<string> Refresh()
            {
                try { await client.BrowseAsync(); silence.Answered(); offline = false; return "answered"; }
                catch (OperationCanceledException) when (!silence.Counts(offline)) { return "kept"; }
                catch (OperationCanceledException) { offline = true; return "searched"; }
            }
            async Task<string> NewNetwork() => offline || await silence.NetworkChangedAsync(client.PingAsync) ? await Refresh() : "nothing";
            // Slow at home, on the same network or as its Wi-Fi comes back: the page stays, nothing is said.
            slow = true;
            var home = new[] { await Refresh(), await Refresh(), await NewNetwork(), await Refresh() };
            Assert(home.SequenceEqual(["kept", "kept", "nothing", "kept"]), "Slow at home: " + string.Join(", ", home));
            // The laptop wakes at home, its Wi-Fi a moment later: refused at once, then answered.
            (refusals, slow) = (2, false); var woken = await NewNetwork();
            Assert(woken == "nothing" && !silence.Counts(false) && pings == 4, $"Waking at home: {woken}, {pings} pings");
            // The laptop opened elsewhere: no answer to the ping, then none to the page; looked for at once, and again at each refresh while offline.
            (reached, slow) = (false, false);
            var away = new[] { await NewNetwork(), await Refresh(), await NewNetwork() };
            Assert(away.SequenceEqual(["searched", "searched", "searched"]), "Away: " + string.Join(", ", away));
            Assert(pings == 5, $"{pings - 4} pings for two changes of network: one, none more once offline");
            // Back: answered, then only slow again.
            reached = true; var back = await Refresh(); slow = true;
            Assert(back == "answered" && await Refresh() == "kept", "Back, then slow: " + back);
            // The ping missed while a film plays, say: the page's next refresh counts, and an answer meanwhile forgets it.
            reached = false; var missed = await silence.NetworkChangedAsync(client.PingAsync); var counted = silence.Counts(false);
            silence.Answered(); Assert(missed && counted && !silence.Counts(false), $"Missed {missed}, counted {counted}, then forgotten {!silence.Counts(false)}");
            // Two networks in a row, or Jellyfin heard during the ping: the older ping says nothing. The account closed: nor does it.
            var first = silence.NetworkChangedAsync(client.PingAsync); reached = true; var second = await silence.NetworkChangedAsync(client.PingAsync);
            Assert(!second && !await first && !silence.Counts(false), "The older network's ping counted");
            reached = false; first = silence.NetworkChangedAsync(client.PingAsync); silence.Answered();
            using var closed = new CancellationTokenSource(); var leaving = new JellyfinSilence().NetworkChangedAsync(client.PingAsync, closed.Token); closed.Cancel();
            Assert(!await first && !silence.Counts(false) && !await leaving, "A ping that no longer matters counted");
        });
        await Test("Certificat HTTPS refusé : pas de repli en http:// pour un nom d’Internet, et la raison est dite", async () =>
        {
            HttpResponseMessage Info() => JsonResponse(new { ServerName = "Salon", Version = "10.10.3", ProductName = "Jellyfin Server", Id = "server-1" });
            HttpRequestException Untrusted() => new("TLS", new System.Security.Authentication.AuthenticationException("certificat refusé"));
            async Task Refused(string input, Handler handler, params string[] expected)
            {
                try { await ServerAddress.DiscoverAsync(input, handler); throw new Exception("Accepted: " + input); }
                catch (ServerDiscoveryException ex) { Assert(expected.All(ex.Message.Contains), $"Unexpected message for {input}: {ex.Message}"); }
            }
            // HTTPS shows a certificate the computer refuses while HTTP answers: someone on the way could stage exactly this.
            await Refused("jellyfin.example.test", new Handler(request => request.RequestUri!.Scheme == "https" ? throw Untrusted() : Task.FromResult(Info())), "certificat", "en clair", "http://jellyfin.example.test:8096");
            // At home, a NAS keeps its own self-signed certificate on 443 while Jellyfin answers on 8096: found, as before.
            foreach (var home in new[] { "nas", "192.168.1.20", "nas.lan" })
                Assert((await ServerAddress.DiscoverAsync(home, new Handler(request => request.RequestUri!.Scheme == "https" ? throw Untrusted() : Task.FromResult(Info())))).Address == $"http://{home}:8096/", "Home refused: " + home);
            // HTTP redirected to a valid https:// address: what answered is encrypted, so nothing is refused.
            var moved = await ServerAddress.DiscoverAsync("example.test", new Handler(request =>
            {
                if (request.RequestUri!.Scheme == "https") throw Untrusted();
                var response = Info(); response.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://www.example.test/System/Info/Public"); return Task.FromResult(response);
            }));
            Assert(moved.Address == "https://www.example.test/", "Redirect to HTTPS refused: " + moved.Address);
            // The certificate is refused after HTTP has already answered, within the moment HTTPS is given: refused all the same.
            await Refused("jellyfin.example.test", new Handler(async request =>
            {
                if (request.RequestUri!.Scheme == "https") { await Task.Delay(300); throw Untrusted(); }
                return Info();
            }), "certificat", "http://jellyfin.example.test:8096");
            // Nothing answers in HTTP: the certificate is still the reason given, with the address to type at home.
            await Refused("nas", new Handler(request => throw (request.RequestUri!.Scheme == "https" ? Untrusted() : new HttpRequestException("refusé"))), "certificat", "http://nas:8096");
            // A port typed for HTTP: HTTP comes first, and HTTPS failing on it (TLS spoken to a plain port) changes nothing.
            Assert((await ServerAddress.DiscoverAsync("nas:8096", new Handler(request => request.RequestUri!.Scheme == "https" ? throw Untrusted() : Task.FromResult(Info())))).Address == "http://nas:8096/", "HTTP refused on its own port");
            // http:// typed in full is a choice: it is the only address tried.
            Assert((await ServerAddress.DiscoverAsync("http://nas:8096", new Handler(_ => Task.FromResult(Info())))).Address == "http://nas:8096/", "Typed http:// refused");
        });
        await Test("Mot de passe en http:// : demandé seulement hors de chez toi (adresses résolues), jamais pour le réseau local ni Tailscale", async () =>
        {
            var looked = new List<string>();
            var names = new Dictionary<string, string[]>
            {
                ["nas"] = ["192.168.1.20", "fe80::1"], ["localhost"] = ["::1", "127.0.0.1"], ["jellyfin.example.com"] = ["203.0.113.7"],
                ["mixte.example.com"] = ["192.168.1.20", "203.0.113.7"], ["vide.example.com"] = [], ["nas.example.com"] = ["192.168.1.20"], ["nas.lan"] = ["192.168.1.20"]
            };
            Task<IPAddress[]> Resolve(string host, CancellationToken ct)
            {
                looked.Add(host);
                return names.TryGetValue(host, out var found) ? Task.FromResult(found.Select(IPAddress.Parse).ToArray()) : throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound);
            }
            foreach (var home in new[] { "https://jellyfin.example.com/", "http://nas:8096/", "http://localhost:8096/", "http://127.0.0.1:8096/", "http://10.0.0.5:8096/", "http://172.16.0.1/",
                "http://172.31.255.254/", "http://192.168.1.20:8096/jellyfin/", "http://169.254.10.1:8096/", "http://100.101.102.103:8096/", "http://[fd7a:115c:a1e0::1]:8096/",
                "http://[fe80::1]:8096/", "http://[::1]:8096/", "http://[::ffff:192.168.1.20]:8096/", "http://pc.tail1234.ts.net:8096/", "http://NAS.local.:8096/", "http://nas.lan:8096/" })
                Assert(!await ServerAddress.ExposesPasswordAsync(home, Resolve), "Asked for a home address: " + home);
            Assert(looked.SequenceEqual(["nas", "localhost", "nas.lan"]), "Looked up: " + string.Join(", ", looked));
            foreach (var internet in new[] { "http://jellyfin.example.com:8096/", "http://mixte.example.com/", "http://vide.example.com/", "http://inconnu.example.com/",
                "http://8.8.8.8:8096/", "http://172.32.0.1/", "http://100.128.0.1/", "http://[2001:db8::1]:8096/", "http://nas.example.com:8096/" })
                Assert(await ServerAddress.ExposesPasswordAsync(internet, Resolve), "Not asked for an Internet address: " + internet);
            // A name of the Internet is never looked up: the DNS of a hotspot could place it at home.
            Assert(!looked.Any(x => x.EndsWith(".example.com", StringComparison.Ordinal)), "Looked up: " + string.Join(", ", looked));
            // Home networks also give each device a global IPv6 address: one on this computer's own /64 stays at home.
            (IPAddress, int)[] own = [(IPAddress.Parse("2a01:e0a:1f2:3c40::12"), 64)];
            Assert(LocalNetwork.SharesNetwork(IPAddress.Parse("2a01:e0a:1f2:3c40:aaaa::5"), own) && !LocalNetwork.SharesNetwork(IPAddress.Parse("2a01:e0a:1f2:3c41::5"), own), "Same /64");
            Assert(!LocalNetwork.SharesNetwork(IPAddress.Parse("2a01:e0a:1f2:3c41::5"), [(IPAddress.Parse("2a01:e0a:1f2:3c40::12"), 48)]), "A /48 counted as one house");
            Assert(LocalNetwork.SharesNetwork(IPAddress.Parse("2a01:e0a::7"), [(IPAddress.Parse("2a01:e0a::7"), 128)]) && !LocalNetwork.SharesNetwork(IPAddress.Parse("2a01:e0a::8"), [(IPAddress.Parse("2a01:e0a::7"), 127)]), "Prefix bits");
            Assert(!LocalNetwork.SharesNetwork(IPAddress.Parse("10.0.0.1"), own), "IPv4 compared with IPv6");
        });
        await Test("Écoute de Jellyfin : la session part dans l’en-tête, jamais dans l’adresse (Jellyfin 10.11 et suivants)", async () =>
        {
            // Jellyfin 10.11+ answers 403 "Token is required" to /socket?api_key=… unless legacy authorization is on.
            using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
            using var server = new HttpListener(); server.Prefixes.Add($"http://127.0.0.1:{port}/"); server.Start();
            string? url = null, authorization = null;
            var serving = Task.Run(async () =>
            {
                var context = await server.GetContextAsync();
                url = context.Request.RawUrl; authorization = context.Request.Headers["Authorization"];
                var socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
                await socket.SendAsync(Encoding.UTF8.GetBytes("{\"MessageType\":\"LibraryChanged\",\"Data\":{}}"), System.Net.WebSockets.WebSocketMessageType.Text, true, default);
                await Task.Delay(500);
            });
            using var client = new JellyfinClient(new Connection($"http://127.0.0.1:{port}/", "user-1", "Alice", "jeton-secret", "device-1"));
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10)); var changed = 0;
            var listening = client.ListenAsync(() => { changed++; stop.Cancel(); }, stop.Token);
            try { await listening; } catch (OperationCanceledException) { }
            await serving.WaitAsync(TimeSpan.FromSeconds(5)); server.Stop();
            Assert(changed == 1, "The library change was not received");
            Assert(url == "/socket" && authorization is { } header && header.Contains("Token=\"jeton-secret\"") && header.Contains("Client=\"Mira\""), $"Socket request: {url} | {authorization}");
        });
        await Test("Écoute de Jellyfin : une bibliothèque changée est dite à part, jamais un « vu » ni une place (B1-16)", async () =>
        {
            using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
            using var server = new HttpListener(); server.Prefixes.Add($"http://127.0.0.1:{port}/"); server.Start();
            var serving = Task.Run(async () =>
            {
                var socket = (await (await server.GetContextAsync()).AcceptWebSocketAsync(null)).WebSocket;
                foreach (var type in new[] { "UserDataChanged", "LibraryChanged", "UserDataChanged" })
                    await socket.SendAsync(Encoding.UTF8.GetBytes($"{{\"MessageType\":\"{type}\",\"Data\":{{}}}}"), System.Net.WebSockets.WebSocketMessageType.Text, true, default);
                await Task.Delay(500);
            });
            using var client = new JellyfinClient(new Connection($"http://127.0.0.1:{port}/", "user-1", "Alice", "token", "device-1"));
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10)); var heard = new List<string>();
            var listening = client.ListenAsync(() => { heard.Add("changed"); if (heard.Count(x => x == "changed") == 3) stop.Cancel(); }, stop.Token, library: () => heard.Add("library"));
            try { await listening; } catch (OperationCanceledException) { }
            await serving.WaitAsync(TimeSpan.FromSeconds(5)); server.Stop();
            Assert(heard.SequenceEqual(["changed", "library", "changed", "changed"]), "Heard: " + string.Join(", ", heard));
        });
        await Test("Écoute de Jellyfin : session refusée (mot de passe changé), l’écoute s’arrête et le dit, au lieu de redemander toutes les 30 s", async () =>
        {
            // As Jellyfin 12.1 answers a token it no longer knows: 403 to /socket, 401 to Users/Me (342 times in 2 h 20 on a server PC, 2026-12-24).
            using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
            using var server = new HttpListener(); server.Prefixes.Add($"http://127.0.0.1:{port}/"); server.Start();
            int sockets = 0, asked = 0; var known = false;
            _ = Task.Run(async () =>
            {
                while (server.IsListening)
                {
                    HttpListenerContext context;
                    try { context = await server.GetContextAsync(); } catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { return; }
                    if (context.Request.Url!.AbsolutePath == "/socket") { Interlocked.Increment(ref sockets); context.Response.StatusCode = 403; }
                    else { Interlocked.Increment(ref asked); context.Response.StatusCode = known ? 200 : 401; }
                    context.Response.Close();
                }
            });
            async Task<(int Sockets, int Refused)> ListenAsync()
            {
                sockets = asked = 0; var refused = 0;
                using var client = new JellyfinClient(new Connection($"http://127.0.0.1:{port}/", "user-1", "Alice", "jeton-perdu", "device-1"));
                client.SessionRefused += () => Interlocked.Increment(ref refused);
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(7));
                try { await client.ListenAsync(() => { }, stop.Token); } catch (OperationCanceledException) { }
                return (sockets, refused);
            }
            var over = await ListenAsync();
            Assert(over is (1, > 0) && asked == 1, $"Asked once, and the app told: {over}, Users/Me {asked}");
            known = true;
            var (tries, told) = await ListenAsync();
            Assert(tries > 1 && told == 0, $"Refused while the session is still known (its hours): tried again, as before: {tries}, {told}");
            // Nobody signs in again on a server PC left alone: Jellyfin is asked now and then, and Mira comes back by itself if it was wrong.
            known = false; sockets = asked = 0;
            using (var client = new JellyfinClient(new Connection($"http://127.0.0.1:{port}/", "user-1", "Alice", "jeton-perdu", "device-1")) { OverAskedAgain = TimeSpan.FromMilliseconds(150) })
            {
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20)); var listening = client.ListenAsync(() => { }, stop.Token);
                await WaitUntil(() => Volatile.Read(ref asked) >= 3); Assert(sockets == 1 && client.SessionOver, $"Still over: only Users/Me is asked: {sockets}");
                known = true; await WaitUntil(() => Volatile.Read(ref sockets) > 1); Assert(!client.SessionOver, "Known again: listened to as before");
                stop.Cancel(); try { await listening; } catch (OperationCanceledException) { }
            }
            server.Stop();
        });
        await Test("Session refusée : ce que Mira redemande toute seule (relais, « Watch now », qui regarde) ne part plus, le reste si", async () =>
        {
            // 61 refusals in 2 min 10 s on Jellyfin's PC between a password change and the next sign-in (2026-12-26).
            var asked = new List<string>(); var known = false;
            using var client = new JellyfinClient(new("http://localhost/jellyfin/", "user-1", "Alice", "jeton-perdu", "device-1"), new Handler(request =>
            {
                lock (asked) asked.Add(request.RequestUri!.AbsolutePath["/jellyfin/".Length..]);
                return Task.FromResult(new HttpResponseMessage(known ? HttpStatusCode.OK : HttpStatusCode.Unauthorized)
                { Content = new StringContent(request.RequestUri!.AbsolutePath.EndsWith("/Sessions", StringComparison.Ordinal) ? "[]" : "{}", Encoding.UTF8, "application/json") });
            }));
            var told = 0; client.SessionRefused += () => told++;
            async Task<bool> RefusedAsync(Func<Task> ask) { try { await ask(); return false; } catch (UnauthorizedAccessException) { return true; } }
            var report = new Mira.Core.TorLink.AgentReport("MAISON-PC", true, null, [], [], [], [], []);
            var live = new Mira.Core.TorLink.LiveAgentReport([]);
            // Downloads opened behind the sign-in form reads the relay every 3 s; a film that goes on reports where it is.
            async Task<bool> PollAsync() => await RefusedAsync(() => client.ViewersAsync()) & await RefusedAsync(() => client.TorLinkExchangeAsync(report)) & await RefusedAsync(() => client.LiveExchangeAsync(live))
                & await RefusedAsync(() => client.TorLinkStatusAsync()) & await RefusedAsync(() => client.ReportAsync("progress", new PlaybackReport { ItemId = "item-1" }));
            Assert(await RefusedAsync(() => client.ViewersAsync()), "The first refusal was not said");
            for (var i = 0; i < 40 && !asked.Contains("Users/Me"); i++) await Task.Delay(25);
            await Task.Delay(50);
            Assert(string.Join(", ", asked) == "Sessions, Users/Me", "Users/Me says whether it is over: " + string.Join(", ", asked));
            asked.Clear(); told = 0;
            for (var i = 0; i < 5; i++) Assert(await PollAsync(), "Refused, as Jellyfin would");
            Assert(asked.Count == 0 && told > 0, $"Asked again with a session that is over: {string.Join(", ", asked)}; the app told {told}");
            Assert(await RefusedAsync(() => client.ResumeAsync()) && asked.Count == 1, "What the person asks still goes: " + string.Join(", ", asked));
            known = true;
            Assert(await client.SessionValidAsync() && !await PollAsync(), "Known again (an account turned back on): asked as before");
        });
        await Test("Authentification : corps JSON, jeton dans l’en-tête, recherche encodée", async () =>
        {
            var requests = new List<(string Url, string Header, string Body)>();
            using var client = new JellyfinClient(new("http://localhost/jellyfin/", "", "", "", "device"), new Handler(async request =>
            {
                var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync();
                requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.TryGetValues("Authorization", out var values) ? values.Single() : "", body));
                return JsonResponse(request.RequestUri.AbsolutePath.EndsWith("AuthenticateByName") ? new { AccessToken = "test-secret", User = new { Id = "user-1", Name = "Alice" } } : new { Items = Array.Empty<object>(), TotalRecordCount = 0 });
            }));
            await client.LoginAsync("Alice", "password-test"); await client.BrowseAsync(search: "été & lune");
            Assert(requests[0].Body.Contains("password-test"), "Missing authentication body");
            Assert(requests[1].Header.Contains("test-secret"), "Missing authorization header");
            Assert(requests[1].Url.Contains("/jellyfin/Items?"), "Lost reverse-proxy path");
            Assert(!requests.Any(r => r.Url.Contains("test-secret") || r.Url.Contains("password-test")), "Credential in request URI");
            Assert(requests[1].Url.Contains("%26"), "Search not escaped");
        });
        await Test("Connexion : 401 = mot de passe faux, 403 = compte refusé par Jellyfin", async () =>
        {
            async Task<string> SignIn(HttpStatusCode status)
            {
                using var client = new JellyfinClient(new("http://nas:8096/", "", "", "", "device"), new Handler(_ => Task.FromResult(new HttpResponseMessage(status))));
                try { await client.LoginAsync("Sam", "secret"); return "accepted"; } catch (UnauthorizedAccessException ex) { return ex.Message; }
            }
            Assert((await SignIn(HttpStatusCode.Unauthorized)).Contains("mot de passe incorrect"), "401 not a wrong password");
            var refused = await SignIn(HttpStatusCode.Forbidden);
            Assert(refused == JellyfinClient.AccountRefused && !refused.Contains("mot de passe"), "403 said as a wrong password: " + refused);
        });
        await Test("Hors de chez toi : adresse Tailscale de ce PC, et Jellyfin qui accepte ses appareils sans s’ouvrir à Internet", async () =>
        {
            Assert(new[] { "100.64.0.1", "100.101.102.103", "100.127.255.254" }.All(LocalNetwork.IsTailnet) && !new[] { "100.63.255.255", "100.128.0.1", "192.168.1.20", "fd7a:115c:a1e0::1", "x" }.Any(LocalNetwork.IsTailnet), "Tailscale's range");
            Assert(LocalNetwork.TailnetIPv4([("100.70.0.9", "Ethernet Realtek PCIe"), ("192.168.1.20", "Tailscale Tailscale Tunnel"), ("100.101.102.103", "Tailscale Tailscale Tunnel")]) == "100.101.102.103", "Only an address of the Tailscale adapter counts");
            Assert(LocalNetwork.TailnetIPv4([("100.70.0.9", "Ethernet Realtek PCIe")], mac: false) is null, "A 100.64 address from the Internet provider is not Tailscale");
            // macOS names every tunnel utunN, Tailscale's app too, and .NET says no more of it (« utun4 utun4 »).
            Assert(LocalNetwork.TailnetIPv4([("192.168.1.10", "en0 en0"), ("100.70.0.9", "en7 en7"), ("fe80::1", "utun0 utun0"), ("10.8.0.2", "utun3 utun3"), ("100.88.12.34", "utun4 utun4")], mac: true) == "100.88.12.34", "Tailscale's app not seen on a Mac");
            Assert(LocalNetwork.TailnetIPv4([("100.70.0.9", "en0 en0"), ("10.8.0.2", "utun3 utun3")], mac: true) is null && LocalNetwork.TailnetIPv4([("100.88.12.34", "utun4 utun4")], mac: false) is null, "Another address, or another system's, taken for Tailscale's app");
            Assert(LocalNetwork.ForOtherDevices("http://127.0.0.1:8096", "100.101.102.103") == "http://100.101.102.103:8096", "Address on Tailscale");
            Assert(LocalNetwork.WithTailnet([]).SequenceEqual(LocalNetwork.JellyfinDefaultSubnets.Append(LocalNetwork.TailnetRange)), "Jellyfin's defaults kept, Tailscale added");
            Assert(LocalNetwork.WithTailnet(["192.168.1.0/24"]).SequenceEqual(["192.168.1.0/24", LocalNetwork.TailnetRange]) && LocalNetwork.WithTailnet(["100.64.0.0/10"]).Count == 1, "A chosen list is kept; no duplicate");

            // Jellyfin's network settings, read then written back whole with only the local networks changed.
            var stored = """{"EnableRemoteAccess":false,"LocalNetworkSubnets":[],"KnownProxies":["10.0.0.1"],"EnableHttps":false,"InternalHttpPort":8096}""";
            var admin = true; string? posted = null;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(async request =>
            {
                if (!admin && request.Method == HttpMethod.Post) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                if (request.Method == HttpMethod.Post) { stored = posted = await request.Content!.ReadAsStringAsync(); return new HttpResponseMessage(HttpStatusCode.NoContent); }
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(stored, Encoding.UTF8, "application/json") };
            }));
            Assert(await client.TailnetAllowedAsync() == false, "Tailscale allowed before being asked");
            Assert(await client.AllowTailnetAsync() && await client.TailnetAllowedAsync() == true, "Tailscale not allowed after being asked");
            var sent = JsonDocument.Parse(posted!).RootElement;
            Assert(sent.GetProperty("LocalNetworkSubnets").EnumerateArray().Select(x => x.GetString()).SequenceEqual(LocalNetwork.WithTailnet([])) && !sent.GetProperty("EnableRemoteAccess").GetBoolean()
                && sent.GetProperty("KnownProxies")[0].GetString() == "10.0.0.1" && sent.GetProperty("InternalHttpPort").GetInt32() == 8096, "Other network settings changed: " + posted);
            stored = """{"EnableRemoteAccess":true,"LocalNetworkSubnets":[]}""";
            Assert(await client.TailnetAllowedAsync() == true, "Access from elsewhere already on lets Tailscale in");
            admin = false; stored = """{"EnableRemoteAccess":false,"LocalNetworkSubnets":[]}""";
            Assert(!await client.AllowTailnetAsync(), "A guest changed Jellyfin's network settings");
            // The account's policy says who may install Mira web and let Tailscale in.
            foreach (var (user, expected) in new (string, bool?)[] { ("""{"Name":"Alice","Policy":{"IsAdministrator":true}}""", true), ("""{"Policy":{"IsAdministrator":false}}""", false), ("""{"Name":"Alice"}""", null), ("[]", null) })
            {
                // Another answer each time: read now, not the one kept (exact).
                stored = user;
                Assert(await client.IsAdministratorAsync(exact: true) == expected, $"Administrator read from {user}");
            }
        });
        await Test("Téléchargement : un administrateur, ou un compte que le relais de TorLink laisse entrer (« Can download »), a toutes les options", async () =>
        {
            foreach (var (admin, relay, expected) in new (bool?, HttpStatusCode, bool?)[]
            {
                (true, HttpStatusCode.NotFound, true), (false, HttpStatusCode.OK, true), (false, HttpStatusCode.Forbidden, false),
                (false, HttpStatusCode.NotFound, false), (false, HttpStatusCode.BadGateway, null), (null, HttpStatusCode.OK, null),
            })
            {
                var asked = false;
                using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
                {
                    if (request.RequestUri!.AbsolutePath.EndsWith("/Mira/torlink", StringComparison.Ordinal)) { asked = true; return Task.FromResult(new HttpResponseMessage(relay)); }
                    var policy = admin is { } a ? "{\"Policy\":{\"IsAdministrator\":" + (a ? "true" : "false") + "}}" : "{}";
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(policy, Encoding.UTF8, "application/json") });
                }));
                Assert(await client.CanDownloadAsync() == expected, $"Download options for admin={admin}, relay {(int)relay}: expected {expected}");
                Assert(asked == (admin == false), $"Relay asked for admin={admin}: {asked}");
            }
        });
        await Test("Serveur muet : le délai de Jellyfin (12 s) lève une annulation qui laisse intact le jeton de Mira", async () =>
        {
            // The premise of the window's filters, which only skip a cancellation when (ct.IsCancellationRequested): those
            // filters themselves need the WPF window and are not run here.
            // Never answers: only HttpClient's own limit ends the request, shortened from its real 12 s for the test.
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(_ => new TaskCompletionSource<HttpResponseMessage>().Task));
            var http = (HttpClient)typeof(JellyfinClient).GetField("_http", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(client)!;
            Assert(http.Timeout == TimeSpan.FromSeconds(12), "Jellyfin's time limit changed: " + http.Timeout);
            http.Timeout = TimeSpan.FromSeconds(1);
            using var refresh = new CancellationTokenSource(); var clock = Stopwatch.StartNew();
            try { await client.BrowseAsync(ct: refresh.Token); throw new Exception("A silent server answered"); }
            // This one must reach the offline notice, not leave the skeleton on screen.
            catch (OperationCanceledException ex) { Assert(!refresh.IsCancellationRequested && ex.InnerException is TimeoutException && clock.Elapsed > TimeSpan.FromSeconds(.9), $"Timeout not told apart from a cancellation ({clock.Elapsed})"); }
            using var replaced = new CancellationTokenSource(); var pending = client.BrowseAsync(ct: replaced.Token); replaced.Cancel();
            try { await pending; throw new Exception("A cancelled refresh completed"); }
            catch (OperationCanceledException) { Assert(replaced.IsCancellationRequested, "Mira's own cancellation was lost"); }
        });
        await Test("Déconnexion : Jellyfin oublie la session (Sessions/Logout), sans jamais bloquer ni lever", async () =>
        {
            string? asked = null, header = null;
            using (var client = new JellyfinClient(new("http://localhost/jellyfin/", "u", "Alice", "jeton-secret", "device"), new Handler(request =>
            {
                asked = $"{request.Method} {request.RequestUri!.AbsolutePath}"; header = request.Headers.TryGetValues("Authorization", out var values) ? values.Single() : null;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            })))
                Assert(await client.LogoutAsync(), "Logout not confirmed");
            Assert(asked == "POST /jellyfin/Sessions/Logout" && header is { } sent && sent.Contains("Token=\"jeton-secret\""), $"Logout request: {asked} | {header}");
            JellyfinClient Answering(Func<Task<HttpResponseMessage>> answer) => new(new("http://localhost/", "u", "Alice", "jeton", "device"), new Handler(_ => answer()));
            // Already revoked from Jellyfin's dashboard: nothing is left to close.
            using (var client = Answering(() => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)))) Assert(await client.LogoutAsync(), "A revoked session reported as still open");
            using (var client = Answering(() => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)))) Assert(!await client.LogoutAsync(), "A server error reported as closed");
            using (var client = Answering(() => throw new HttpRequestException("refusé"))) Assert(!await client.LogoutAsync(), "A refused connection reported as closed");
            // A server that never answers (the PC that hosts it is off): the sign-out goes on after a few seconds.
            var clock = Stopwatch.StartNew();
            using (var client = Answering(() => new TaskCompletionSource<HttpResponseMessage>().Task)) Assert(!await client.LogoutAsync(), "A silent server reported as closed");
            Assert(clock.Elapsed < JellyfinClient.LogoutTimeout + TimeSpan.FromSeconds(2), $"Logout waited {clock.Elapsed}");
            // Never signed in: nothing to send.
            var requested = false;
            using (var client = new JellyfinClient(new("http://localhost/", "", "", "", "device"), new Handler(_ => { requested = true; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)); })))
                Assert(!await client.LogoutAsync() && !requested, "Logout sent without a session");
            Assert(AccountData.SignedOut("ce PC", true, null) == "Session fermée sur ce PC et sur Jellyfin.", "Sign-out message");
            Assert(AccountData.SignedOut("ce Mac", false, true) is var message && message.Contains("Appareils") && message.EndsWith("effacées de ce Mac."), "Sign-out message: " + message);
        });
        await Test("Autoriser un appareil (Quick Connect) : code à 6 chiffres, inconnu, désactivé sans fin de session", async () =>
        {
            foreach (var (typed, code) in new[] { ("458128", "458128"), (" 458 128 ", "458128"), ("458-128", "458128"), ("458\u202f128", "458128"), ("45812", null), ("4581289", null), ("458a28", null), ("", null), (null, null) })
                Assert(JellyfinClient.QuickConnectCode(typed) == code, $"Code « {typed} » → {JellyfinClient.QuickConnectCode(typed)}");
            var asked = new List<string>();
            JellyfinClient Server(bool enabled, HttpStatusCode authorize) => new(new("http://localhost/jellyfin/", "u1", "Alice", "jeton", "device"), new Handler(request =>
            {
                asked.Add($"{request.Method} {request.RequestUri!.PathAndQuery}");
                return Task.FromResult(request.RequestUri.AbsolutePath.EndsWith("/QuickConnect/Enabled")
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(enabled ? "true" : "false") }
                    : new HttpResponseMessage(authorize) { Content = new StringContent(authorize == HttpStatusCode.OK ? "true" : "") });
            }));
            using (var client = Server(true, HttpStatusCode.OK)) Assert(await client.ApproveCodeAsync("458128") == CodeApproval.Approved, "Code not approved");
            Assert(asked.SequenceEqual(["GET /jellyfin/QuickConnect/Enabled", "POST /jellyfin/QuickConnect/Authorize?code=458128&userId=u1"]), string.Join(" | ", asked));
            using (var client = Server(true, HttpStatusCode.NotFound)) Assert(await client.ApproveCodeAsync("000000") == CodeApproval.Unknown, "Unknown code");
            // Turned off, Jellyfin answers 401 to Authorize: never asked, so that the session is not taken for ended.
            asked.Clear();
            using (var client = Server(false, HttpStatusCode.Unauthorized)) Assert(await client.ApproveCodeAsync("458128") == CodeApproval.Disabled && asked.Count == 1, "Disabled: " + string.Join(" | ", asked));
            using (var client = Server(true, HttpStatusCode.Unauthorized))
            { try { await client.ApproveCodeAsync("458128"); throw new Exception("A refused session went unnoticed"); } catch (UnauthorizedAccessException) { } }
            // An administrator approves a friend's phone for the friend's account.
            asked.Clear();
            using (var client = Server(true, HttpStatusCode.OK)) Assert(await client.ApproveCodeAsync("458128", "ami 2") == CodeApproval.Approved && asked[^1] == "POST /jellyfin/QuickConnect/Authorize?code=458128&userId=ami%202", string.Join(" | ", asked));
        });
        await Test("Inviter un ami : adresse de la maison ou de Tailscale, partage lu dans tailscale status, réponse absente expliquée", () =>
        {
            Assert(FriendReach.Of("http://192.168.1.42:8096/") == FriendReach.Kind.Home && FriendReach.Of("10.0.0.5") == FriendReach.Kind.Home && FriendReach.Of("172.20.1.1:8096") == FriendReach.Kind.Home
                && FriendReach.Of("nas.local") == FriendReach.Kind.Home && FriendReach.Of("http://100.88.12.34:8096") == FriendReach.Kind.Tailnet && FriendReach.Of("maison-pc.tail1234.ts.net") == FriendReach.Kind.Tailnet
                && FriendReach.Of("100.128.0.1") == FriendReach.Kind.Other && FriendReach.Of("172.32.0.1") == FriendReach.Kind.Other && FriendReach.Of("jellyfin.example.test") == FriendReach.Kind.Other && FriendReach.Of("") == FriendReach.Kind.Other, "Kinds");
            // Jellyfin on this PC, reached at 127.0.0.1: this PC's addresses, same port; another server, its own address if it says where it is.
            Assert(FriendReach.HomeAddress("http://127.0.0.1:8096/", true, "192.168.1.42") == "http://192.168.1.42:8096", "Home here");
            Assert(FriendReach.AwayAddress("http://127.0.0.1:8096/", true, "100.88.12.34") == "http://100.88.12.34:8096" && FriendReach.AwayAddress("http://127.0.0.1:8096/", true, null) is null, "Away here");
            Assert(FriendReach.HomeAddress("http://192.168.1.42:8096/jf/", false, null) == "http://192.168.1.42:8096/jf" && FriendReach.HomeAddress("http://100.88.12.34:8096/", false, null) is null, "Home elsewhere");
            Assert(FriendReach.AwayAddress("http://100.88.12.34:8096/", false, null) == "http://100.88.12.34:8096" && FriendReach.AwayAddress("http://192.168.1.42:8096/", false, null) is null, "Away elsewhere");
            const string status = """{"BackendState":"Running","Self":{"HostName":"MAISON-PC"},"Peer":{"k1":{"HostName":"pc","UserID":1},"k2":{"HostName":"iphone","UserID":42,"ShareeNode":true},"k3":{"HostName":"mac","UserID":42,"ShareeNode":true},"k4":{"HostName":"x","UserID":7,"ShareeNode":true}},"User":{"1":{"DisplayName":"Moi"},"42":{"DisplayName":"Sam"}}}""";
            Assert(string.Join(",", FriendReach.Sharees(status)!) == "Sam,quelqu’un", "Sharees: " + string.Join(",", FriendReach.Sharees(status)!));
            // Tagged machines are no one's: neither by their tags nor by Tailscale's « Tagged Devices » owner.
            const string tagged = """{"BackendState":"Running","Peer":{"k1":{"UserID":9,"ShareeNode":true},"k2":{"UserID":42,"ShareeNode":true,"Tags":["tag:server"]},"k3":{"UserID":42,"ShareeNode":true}},"User":{"9":{"LoginName":"tagged-devices","DisplayName":"Tagged Devices"},"42":{"DisplayName":"Sam"}}}""";
            Assert(string.Join(",", FriendReach.Sharees(tagged)!) == "Sam", "Tagged: " + string.Join(",", FriendReach.Sharees(tagged)!));
            Assert(FriendReach.Sharees("""{"BackendState":"Running","Peer":{"k1":{"UserID":1}}}""")!.Count == 0 && FriendReach.Sharees(null) is null && FriendReach.Sharees("pas du JSON") is null, "No sharee");
            Assert(FriendReach.NoAnswer("http://192.168.1.42:8096/")!.Contains("192.168.1.42 est une adresse de maison") && FriendReach.NoAnswer("http://100.88.12.34:8096/")!.Contains("adresse Tailscale")
                && FriendReach.NoAnswer("https://jellyfin.example.test/") is null, "No answer");
            // Aide's guide speaks of « ton ami », at the start of a sentence too.
            // « Juste pour ce soir ? » says when the link given stops at home: a friend somewhere else would open nothing.
            var party = new PartyLink("abc", "http://192.168.1.42:8096/Mira/party/abc", null, "home", "Ce lien ne marche qu’à la maison.");
            Assert(FriendReach.PartyLine(party) == FriendReach.Party + " Ce lien ne marche qu’à la maison." && FriendReach.PartyLine(party with { Reach = "internet" }) == FriendReach.Party, "Party line");
            // Settings says the same on the link's own line, and once it is copied; nothing from an extension that says no reach.
            Assert(party.Reaches == "Chez toi seulement" && party.Copied() == "Lien copié. Ce lien ne marche qu’à la maison." && party.Copied(unfolded: true) == "Lien copié.", "Home link: " + party.Reaches + " / " + party.Copied());
            Assert(new[] { party with { Reach = "internet" }, party with { Reach = null } }.All(x => x.Reaches == "" && x.Copied() == "Lien copié : envoie-le à qui tu veux."), "Link for everyone");
            var down = party with { Reach = "internet", Tunnel = new("unreachable", "Le tunnel ne répond pas.") };
            Assert(down.Reaches == "Ne répond pas" && down.Copied() == "Lien copié. Le tunnel ne répond pas.", "Tunnel down");
            Assert(FriendReach.Capital(FriendReach.AFriend) == "Ton ami" && FriendReach.Capital("Sam") == "Sam" && FriendReach.Capital("") == "", "Capital");
            return Task.CompletedTask;
        });
        await Test("Ajouter un ami : son compte ne voit que les bibliothèques choisies, ne télécharge rien, retiré si ses droits ne passent pas", async () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            var made = File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "jellyfin-new-user.json"));
            var policy = (JsonNode.Parse(made)!["policy"] as JsonObject)!;
            VirtualFolder[] folders = [new("Animes", "tvshows", [], "a1"), new("Films", "movies", [], "f1"), new("Séries", "tvshows", [], "s1"), new("Collections", "boxsets", [], "c1"), new("Sans id", "movies", [])];
            Assert(string.Join(",", Friends.Choices(folders).Select(x => x.Name)) == "Animes,Films,Séries", "Choices");
            Assert(string.Join(",", Friends.Folders(folders, ["f1", "S1"])) == "f1,s1,c1" && Friends.Folders(folders, []).Count == 0 && Friends.Folders(folders, ["c1"]).Count == 0, "Folders");
            var friend = Friends.Policy(policy, ["f1", "c1"]);
            Assert(friend["EnableAllFolders"]!.GetValue<bool>() == false && string.Join(",", friend["EnabledFolders"]!.AsArray().Select(x => x!.GetValue<string>())) == "f1,c1"
                && friend["EnableContentDownloading"]!.GetValue<bool>() == false && friend["EnableSyncTranscoding"]!.GetValue<bool>() == false && friend["EnableMediaConversion"]!.GetValue<bool>() == false
                && friend["IsAdministrator"]!.GetValue<bool>() == false, "Friend policy: " + friend.ToJsonString());
            // Everything else as Jellyfin set it (sent back whole), and the policy read left as it was.
            Assert(friend.Count == policy.Count && friend["IsHidden"]!.GetValue<bool>() && friend["SyncPlayAccess"]!.GetValue<string>() == "CreateAndJoinGroups"
                && friend["AuthenticationProviderId"]!.GetValue<string>() == policy["AuthenticationProviderId"]!.GetValue<string>() && policy["EnableAllFolders"]!.GetValue<bool>(), "Rest of the policy");
            foreach (var (name, problem) in new[] { ("Léa", null), ("  Marc-André ", null), ("o’neil", null), ("名前", null), ("", "Écris son prénom."), ("a/b", "ces signes"), ("a,b", "ces signes"), ("ami mira", "existe déjà"), ("Ami Mira ", "existe déjà") })
                Assert(Friends.NameProblem(name, ["Ami Mira", "mira"]) is var found && (problem is null ? found is null : found?.Contains(problem) == true), $"Name « {name} » → {Friends.NameProblem(name, ["Ami Mira", "mira"])}");
            Assert(Friends.CleanName("  o’neil ") == "o'neil", "Clean name");
            Assert(Friends.Joined(["Films"]) == "Films" && Friends.Joined(["Films", "Séries"]) == "Films et Séries" && Friends.Joined(["Animes", "Films", "Séries"]) == "Animes, Films et Séries", "Joined");
            var passwords = Enumerable.Range(0, 50).Select(_ => Friends.NewPassword()).ToList();
            Assert(passwords.Distinct().Count() == 50 && passwords.All(x => x.Length == 19 && x.Split('-') is { Length: 4 } parts && parts.All(p => p.Length == 4 && p.All(Friends.Alphabet.Contains))), "Passwords: " + passwords[0]);
            // Created, its policy read and sent back; refused, the account is removed again; a refused name in words.
            var asked = new List<string>();
            JellyfinClient Server(HttpStatusCode create, HttpStatusCode setPolicy) => new(new("http://localhost/", "u1", "Alice", "jeton", "device"), new Handler(async request =>
            {
                var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync();
                asked.Add($"{request.Method} {request.RequestUri!.PathAndQuery}");
                var path = request.RequestUri.AbsolutePath;
                if (path == "/Users/New") return new HttpResponseMessage(create) { Content = new StringContent(create == HttpStatusCode.OK ? "{\"Name\":\"Léa\",\"Id\":\"ami1\"}" : "Error processing request.") };
                if (path == "/Users/ami1" && request.Method == HttpMethod.Get) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{{\"Name\":\"Léa\",\"Id\":\"ami1\",\"Policy\":{policy.ToJsonString()}}}") };
                if (path == "/Users/ami1/Policy")
                {
                    var sent = JsonNode.Parse(body)!.AsObject();
                    asked[^1] += sent["EnableAllFolders"]!.GetValue<bool>() ? " all" : " " + string.Join(",", sent["EnabledFolders"]!.AsArray().Select(x => x!.GetValue<string>()));
                    return new HttpResponseMessage(setPolicy);
                }
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }));
            using (var client = Server(HttpStatusCode.OK, HttpStatusCode.NoContent))
                Assert((await client.CreateFriendAsync("Léa", "k7mq-t3vx-9hcw-p2ra", ["f1", "c1"])).Id == "ami1" && asked.SequenceEqual(["POST /Users/New", "GET /Users/ami1", "POST /Users/ami1/Policy f1,c1"]), string.Join(" | ", asked));
            asked.Clear();
            using (var client = Server(HttpStatusCode.OK, HttpStatusCode.InternalServerError))
            {
                try { await client.CreateFriendAsync("Léa", "k7mq-t3vx-9hcw-p2ra", ["f1"]); throw new Exception("A policy refused went unnoticed"); }
                catch (HttpRequestException) { }
                Assert(asked.SequenceEqual(["POST /Users/New", "GET /Users/ami1", "POST /Users/ami1/Policy f1", "DELETE /Users/ami1"]), "Removed again: " + string.Join(" | ", asked));
            }
            using (var client = Server(HttpStatusCode.BadRequest, HttpStatusCode.NoContent))
            {
                try { await client.CreateFriendAsync("Léa", "k7mq-t3vx-9hcw-p2ra", ["f1"]); throw new Exception("A refused name went unnoticed"); }
                catch (UserInputException ex) { Assert(ex.Message.Contains("« Léa »"), ex.Message); }
            }
            asked.Clear();
            using (var client = Server(HttpStatusCode.OK, HttpStatusCode.NoContent))
            {
                try { await client.CreateFriendAsync("Léa", "k7mq-t3vx-9hcw-p2ra", []); throw new Exception("An account without library made"); }
                catch (UserInputException) { Assert(asked.Count == 0, "Asked: " + string.Join(" | ", asked)); }
            }
        });
        await Test("Collection d’un titre : la collection et tous ses titres, rien sans collection ni d’un Jellyfin qui ne sait pas le dire", async () =>
        {
            var asked = new List<string>();
            JellyfinClient Server(HttpStatusCode collections, string boxes) => new(new("http://localhost/", "u1", "Alice", "jeton", "device"), new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery; asked.Add(path);
                if (path.StartsWith("/Items/f2/Collections")) return Task.FromResult(new HttpResponseMessage(collections) { Content = new StringContent(boxes) });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"Items":[{"Id":"f1","Name":"Un","Type":"Movie"},{"Id":"f2","Name":"Deux","Type":"Movie"},{"Id":"f3","Name":"Trois","Type":"Movie"}]}""") });
            }));
            using (var client = Server(HttpStatusCode.OK, """{"Items":[{"Id":"b1","Name":"Trilogie - Saga","Type":"BoxSet"}]}"""))
            {
                var saga = await client.SagaAsync("f2");
                Assert(saga is { Name: "Trilogie - Saga", Box.Id: "b1" } && saga.Items.Select(x => x.Id).SequenceEqual(["f1", "f2", "f3"]), $"Saga: {saga?.Name} {string.Join(",", saga?.Items.Select(x => x.Id) ?? [])}");
                Assert(asked.Count == 2 && asked[0] == "/Items/f2/Collections?userId=u1&limit=1" && asked[1].StartsWith("/Items?userId=u1&parentId=b1&fields="), string.Join(" | ", asked));
            }
            using (var client = Server(HttpStatusCode.OK, """{"Items":[]}""")) Assert(await client.SagaAsync("f2") is null, "A saga without a collection");
            using (var client = Server(HttpStatusCode.OK, """{"Items":[{"Id":"p1","Name":"Liste","Type":"Playlist"}]}""")) Assert(await client.SagaAsync("f2") is null, "A playlist taken for a saga");
            using (var client = Server(HttpStatusCode.NotFound, "")) Assert(await client.SagaAsync("f2") is null, "An older Jellyfin (404): no saga");
        });
        await Test("Effacer les données d’un compte : son cache et ses affiches seulement, ni les autres comptes ni les réglages", async () =>
        {
            var folder = Path.Combine(testRoot, "erase-account");
            Connection Account(string user) => new("http://nas:8096/", user, user, "jeton-" + user, "device");
            var (alice, bob) = (Account("alice"), Account("bob"));
            // The names already on disk: a cache written by an earlier version is the one erased.
            Assert(AccountData.LibraryProfile(alice) == "http://nas:8096/|alice", "Library cache renamed");
            Assert(AccountData.ImageFolder(folder, alice) == Path.Combine(folder, "images", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("http://nas:8096/alice")))[..16]), "Artwork folder renamed");
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(folder).FullName, "settings.json"), "{}"); File.WriteAllText(Path.Combine(folder, "device-id"), "device");
            LibraryStore Fill(Connection account)
            {
                var store = new LibraryStore(folder, AccountData.LibraryProfile(account));
                store.Save("home", new ItemsResult { TotalRecordCount = 1 }); store.Enqueue("start", Report());
                File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(AccountData.ImageFolder(folder, account)).FullName, "affiche.img"), [1, 2, 3]);
                return store;
            }
            var before = Directory.GetFiles(folder).ToHashSet();
            var kept = Fill(alice);
            var aliceFiles = Directory.GetFiles(folder).Where(x => !before.Contains(x)).ToList();
            // A copy set aside as damaged is this account's too.
            var damaged = aliceFiles.Single(x => x.EndsWith(".db")) + ".bad-20261010120000"; File.WriteAllText(damaged, "abîmée"); aliceFiles.Add(damaged);
            Fill(bob);
            // The store is still referenced, its connections pooled, as when Mira has just closed the session.
            Assert(await AccountData.EraseAsync(folder, alice), "Erase reported a file left");
            Assert(aliceFiles.All(x => !File.Exists(x)) && !Directory.Exists(AccountData.ImageFolder(folder, alice)), "Alice's data left: " + string.Join(", ", aliceFiles.Where(File.Exists)));
            var other = new LibraryStore(folder, AccountData.LibraryProfile(bob));
            Assert(other.Load<ItemsResult>("home") is { TotalRecordCount: 1 } && other.PendingCount == 1 && File.Exists(Path.Combine(AccountData.ImageFolder(folder, bob), "affiche.img")), "Bob's data touched");
            Assert(File.Exists(Path.Combine(folder, "settings.json")) && File.Exists(Path.Combine(folder, "device-id")), "Settings or device identity erased");
            var fresh = new LibraryStore(folder, AccountData.LibraryProfile(alice));
            Assert(fresh.Load<ItemsResult>("home") is null && fresh.PendingCount == 0 && fresh.DamagedCopy is null, "Alice's cache came back");
            GC.KeepAlive(kept);
            // Nothing to erase is not a failure.
            Assert(await AccountData.EraseAsync(Path.Combine(testRoot, "erase-nothing"), alice), "Erasing nothing failed");
        });
        await Test("Mac : jeton de session dans le trousseau, repris du fichier, gardé dans le fichier si le trousseau refuse", () =>
        {
            var folder = Path.Combine(testRoot, "mac-profile"); var session = Path.Combine(folder, "session.json"); var keychain = new TokenStandIn();
            string InFile() => JsonDocument.Parse(File.ReadAllBytes(session)).RootElement.GetProperty("Token").GetString() ?? "";
            // Written by a Mira without the keychain: the token is in the file.
            var before = new Mira.Mac.Services.Profile(folder); var connection = new Connection("http://nas:8096/", "user", "Alice", "token-1", before.DeviceId);
            before.SaveConnection(connection);
            Assert(InFile() == "token-1" && before.LoadConnection() == connection, "Session without a keychain not kept in its file");
            // First read with it: moved to the keychain, then out of the file.
            var profile = new Mira.Mac.Services.Profile(folder, keychain);
            Assert(profile.LoadConnection() == connection && keychain.Tokens[folder] == "token-1" && InFile() == "", "Token not moved to the keychain");
            Assert(profile.LoadConnection() == connection && new Mira.Mac.Services.Profile(folder).LoadConnection() is null, "Token not read back from the keychain alone");
            profile.SaveConnection(connection with { Token = "token-2" });
            Assert(InFile() == "" && keychain.Tokens[folder] == "token-2" && profile.LoadConnection()?.Token == "token-2", "A new token not kept in the keychain");
            // Refused (locked, question declined): sign in again, and the file keeps the token until the keychain takes it.
            keychain.Refuse = true;
            Assert(profile.LoadConnection() is null, "A session without its token opened");
            profile.SaveConnection(connection with { Token = "token-3" });
            Assert(InFile() == "token-3" && profile.LoadConnection()?.Token == "token-3" && InFile() == "token-3", "Token lost when the keychain refused it");
            // Refused by this version: not asked again at each launch, only at the next sign-in.
            keychain.Refuse = false;
            Assert(profile.LoadConnection()?.Token == "token-3" && InFile() == "token-3" && keychain.Tokens[folder] == "token-2", "The keychain asked again at launch");
            profile.SaveConnection(connection with { Token = "token-3" });
            Assert(profile.LoadConnection()?.Token == "token-3" && InFile() == "" && keychain.Tokens[folder] == "token-3", "Token left in the file once the keychain took it");
            // Signed out: in neither place.
            profile.ClearConnection();
            Assert(!File.Exists(session) && !keychain.Tokens.ContainsKey(folder) && profile.LoadConnection() is null, "Session left after signing out");
            // Signed out while the keychain kept the token: removed at a later launch.
            profile.SaveConnection(connection with { Token = "token-4" }); keychain.Refuse = true; profile.ClearConnection();
            Assert(!File.Exists(session) && keychain.Tokens[folder] == "token-4", "Stand-in: the delete was not refused");
            keychain.Refuse = false;
            Assert(profile.LoadConnection() is null && !keychain.Tokens.ContainsKey(folder), "Token left in the keychain after signing out");
            return Task.CompletedTask;
        });
        await Test("Reconnexion au même Jellyfin à une autre adresse : « Sur ce PC », progression en attente et recherches gardées ; rien d’un autre compte ni d’un autre serveur", async () =>
        {
            const string id = "0d07f480c3c54c588da1d5ba7c7a1662";
            var folder = Path.Combine(testRoot, "sign-in-again"); var copies = Path.Combine(folder, "copies");
            var profile = new Mira.Mac.Services.Profile(folder, new TokenStandIn());
            // As the sign-in form does: a session of its own, then what this computer knows of the account.
            async Task<Connection> SignIn(string address, string user = ProofUser, string server = id)
            {
                using var client = new JellyfinClient(new(address, "", "", "", profile.DeviceId), new Handler(_ => Task.FromResult(JsonResponse(new { AccessToken = "token", User = new { Id = user, Name = "Alex" }, ServerId = server }))));
                return profile.Continue(await client.LoginAsync("Alex", "password-test"));
            }
            int Copies(Connection x) => OfflineCopies.List([copies], x).Count;
            int Waiting(Connection x) => new LibraryStore(folder, AccountData.LibraryProfile(x)).PendingCount;

            var before = await SignIn("http://192.168.1.42:8096");
            profile.SaveConnection(before);
            Assert(before is { Server: "http://192.168.1.42:8096/", Origin: null, Home: null }, "First sign-in: " + before);
            OfflineCopies.Plan(copies, before, new MediaItem { Id = "film", Name = "Dune", Type = "Movie" }, new MediaSource { Id = "film", Container = "mkv" }, DateTimeOffset.Now);
            new LibraryStore(folder, AccountData.LibraryProfile(before)).Enqueue("progress", new PlaybackReport { ItemId = "film", PositionTicks = 10 });
            Assert(Copies(before) == 1 && Waiting(before) == 1, "Nothing kept to lose");

            // The router moved Jellyfin, Mira followed it, then the session ended: closed on this Mac before the form shows.
            var moved = ServerMove.Moved(before with { ServerProof = ProofKey }, "http://192.168.1.57:8096/");
            profile.SaveConnection(moved);
            var expired = await SignIn("http://192.168.1.57:8096");
            Assert(expired.Origin == before.Server && Copies(expired) == 1 && Waiting(expired) == 1, "Over the session of before: " + expired);
            // The extension installed anew since gives another proof key: signed in again, it is the one learned.
            var anew = Convert.ToBase64String([.. Enumerable.Repeat((byte)7, 32)]);
            using (var client = new JellyfinClient(expired, new Handler(_ => Task.FromResult(JsonResponse(new { key = anew })))))
                Assert(await client.LearnServerProofAsync() == anew, "The proof key of an extension that is gone kept: " + client.Connection.ServerProof);
            profile.ClearConnection();
            var again = await SignIn("http://192.168.1.57:8096");
            Assert(profile.LoadConnection() is null && again == expired && again.Token == "token" && Copies(again) == 1 && Waiting(again) == 1, $"After it was closed: {again}, {Copies(again)} kept, {Waiting(again)} waiting");
            Assert(!File.ReadAllText(Path.Combine(folder, "accounts.json")).Contains("token", StringComparison.OrdinalIgnoreCase) || KnownAccounts.Read(File.ReadAllBytes(Path.Combine(folder, "accounts.json"))).All(x => x.Token.Length == 0 && x.UserName.Length == 0), "A token or a name remembered");
            if (!OperatingSystem.IsWindows()) Assert((File.GetUnixFileMode(Path.Combine(folder, "accounts.json")) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)) == 0, "accounts.json readable by others");

            // Another person on this computer meanwhile: nothing of Alex's; Alex back: his own again.
            profile.SaveConnection(again);
            var sam = await SignIn("http://192.168.1.57:8096", user: "6e0c8e0e2b6f4c7a9d1e3b2a4c6d8e0f");
            Assert(sam is { Origin: null, Home: null, ServerProof: null } && Copies(sam) == 0, "Another account: " + sam);
            profile.SaveConnection(sam);
            Assert(await SignIn("http://192.168.1.57:8096") == again, "Alex after Sam");
            // Another Jellyfin at the same address (its id), whatever it calls its accounts: nothing either.
            Assert(await SignIn("http://192.168.1.57:8096", server: "autre") is { Origin: null, ServerProof: null }, "Another server");

            // Through Tailscale when it ended: the home address to go back to, unless signed in at home again or by a name.
            profile.SaveConnection(ServerMove.Away(again, "http://100.88.12.34:8096/")); profile.ClearConnection();
            var away = await SignIn("http://100.88.12.34:8096");
            Assert(away.Home == "http://192.168.1.57:8096/" && away.Origin == before.Server && Copies(away) == 1, "Away: " + away);
            // Its proof key is learned at home only: away, the one it had goes on.
            profile.SaveConnection(ServerMove.Away(again with { ServerProof = ProofKey }, "http://100.88.12.34:8096/")); profile.ClearConnection();
            Assert((await SignIn("http://100.88.12.34:8096")).ServerProof == ProofKey, "Away, its proof key lost");
            Assert((await SignIn("http://100.90.1.3:8096")).Home == away.Home, "Another address of Tailscale's");
            var here = await SignIn("http://192.168.1.42:8096"); var named = await SignIn("https://jellyfin.example.com");
            Assert(here is { Home: null, Origin: null } && Copies(here) == 1 && named.Home is null && Copies(named) == 1, $"At home: {here}; by a name: {named}");

            // Erased with its data: forgotten; a damaged file, or one of a newer Mira: as without one.
            profile.ForgetAccount(again);
            Assert(await SignIn("http://192.168.1.57:8096") is { Origin: null, ServerProof: null } && profile.LoadAccounts().All(x => x.UserId != ProofUser), "Remembered after its data was erased");
            File.WriteAllText(Path.Combine(folder, "accounts.json"), "[{\"new\":1},null,{\"UserId\":\"" + ProofUser + "\"}]");
            Assert(profile.LoadAccounts().Count == 0 && await SignIn("http://192.168.1.57:8096") is { Origin: null }, "Entries without a server");
            File.WriteAllText(Path.Combine(folder, "accounts.json"), "{");
            profile.SaveConnection(moved); profile.ClearConnection();
            Assert((await SignIn("http://192.168.1.57:8096")).Origin == before.Server, "Damaged file not replaced");
        });
        await Test("Mac : clé de Tailscale intégré dans le trousseau, dans un fichier privé s’il la refuse, jamais remplacée quand elle est illisible", () =>
        {
            var folder = Path.Combine(testRoot, "mac-tailnet"); var keychain = new TokenStandIn();
            var profile = new Mira.Mac.Services.Profile(folder, keychain); var account = profile.TailnetDirectory;
            var file = Path.Combine(folder, "tailscale.key");
            // The keychain does not take it: a file of this account only, read again until the keychain takes it.
            keychain.RefuseStore = true;
            var first = profile.TailnetKey();
            Assert(first is { Length: 32 } && File.Exists(file) && !keychain.Tokens.ContainsKey(account), "Key not kept in its file when the keychain refused it");
            if (!OperatingSystem.IsWindows()) Assert((File.GetUnixFileMode(file) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)) == 0, "Key file readable by others");
            Assert(profile.TailnetKey()!.SequenceEqual(first!), "Key file not read back");
            keychain.RefuseStore = false;
            Assert(profile.TailnetKey()!.SequenceEqual(first!) && keychain.Tokens[account] == Convert.ToBase64String(first!) && keychain.Labels[account] == "Mira (Tailscale)" && !File.Exists(file),
                "Key not moved to the keychain once it took it");
            Assert(profile.TailnetKey()!.SequenceEqual(first!) && new Mira.Mac.Services.Profile(folder).TailnetKey() is { } other && !other.SequenceEqual(first!), "Key not read back from the keychain alone");
            File.Delete(file);
            // There but unreadable now (locked keychain, question declined): no new key, which would sign the node out.
            keychain.Refuse = true;
            Assert(profile.TailnetKey() is null && !File.Exists(file), "An unreadable key was replaced");
            keychain.Refuse = false;
            // The session's own item is another one: signing out of Jellyfin leaves the node signed in.
            profile.SaveConnection(new Connection("http://nas:8096/", "user", "Alice", "token-1", profile.DeviceId)); profile.ClearConnection();
            Assert(profile.TailnetKey()!.SequenceEqual(first!), "Signing out of Jellyfin took the node's key");
            // Signed out of Tailscale: key and state gone, a new key next time.
            Directory.CreateDirectory(account); File.WriteAllText(Path.Combine(account, "state.bin"), "état");
            profile.ForgetTailnet();
            Assert(!keychain.Tokens.ContainsKey(account) && !Directory.Exists(account), "Key or state left after signing out of Tailscale");
            var second = profile.TailnetKey()!;
            Assert(second is { Length: 32 } && !second.SequenceEqual(first!) && keychain.Tokens[account] == Convert.ToBase64String(second), "No new key after signing out of Tailscale");
            // Signed out while the keychain kept the key: never read again; removed once it lets go.
            keychain.RefuseDelete = true; profile.ForgetTailnet();
            var third = profile.TailnetKey()!;
            Assert(third is { Length: 32 } && !third.SequenceEqual(second) && File.Exists(file) && keychain.Tokens[account] == Convert.ToBase64String(second), "The forgotten key was used again");
            keychain.RefuseDelete = false;
            Assert(profile.TailnetKey()!.SequenceEqual(third) && keychain.Tokens[account] == Convert.ToBase64String(third) && !File.Exists(file), "The forgotten key stayed in the keychain");
            // A damaged item: a new key.
            keychain.Tokens[account] = "pas une clé";
            Assert(profile.TailnetKey() is { Length: 32 } fourth && keychain.Tokens[account] == Convert.ToBase64String(fourth), "A damaged key was not replaced");
            return Task.CompletedTask;
        });
        await Test("Mac : réglages avec des « null », et un disque qui les refuse", () =>
        {
            var folder = Path.Combine(testRoot, "mac-settings"); var profile = new Mira.Mac.Services.Profile(folder); var refusals = 0; profile.SettingsNotSaved += () => refusals++;
            File.WriteAllText(Path.Combine(folder, "settings.json"), "{\"Volume\":45,\"ChoicesOf\":null,\"AudioLanguage\":null,\"Discord\":null}");
            var read = profile.LoadSettings(); var usual = new PlayerSettings();
            Assert(read.Volume == 45 && read.ChoicesOf.Length == 0 && read.AudioLanguage == usual.AudioLanguage && read.Discord is not null && !profile.SettingsUnreadable, "A null in the settings was not replaced by the usual value");
            // A folder where the file being written goes: refused whoever runs the tests.
            var refused = Path.Combine(folder, "settings.json.tmp"); Directory.CreateDirectory(refused);
            Assert(!profile.SaveSettings(new() { Volume = 20 }) && !profile.SaveSettings(new() { Volume = 30 }) && refusals == 1, "Refused settings thrown, or said more than once");
            Assert(profile.LoadSettings().Volume == 45, "The settings kept were damaged by a refused save");
            Directory.Delete(refused);
            Assert(profile.SaveSettings(new() { Volume = 30 }) && profile.LoadSettings().Volume == 30, "Settings not saved once the disk takes them again");
            Directory.CreateDirectory(refused); Assert(!profile.SaveSettings(new()) && refusals == 2, "A second refusal after a save was not said");
            return Task.CompletedTask;
        });
        await Test("Mac : le foyer gardé sur ce Mac, son jeton dans le trousseau, la clé de son nœud à part de Tailscale intégré", () =>
        {
            var folder = Path.Combine(testRoot, "mac-home"); var keychain = new TokenStandIn();
            var profile = new Mira.Mac.Services.Profile(folder, keychain); var file = Path.Combine(folder, "home.json");
            var home = new Mira.Core.Family.HomeMembership
            {
                Server = "http://100.88.12.34:8096/", ServerId = "server-1", Name = "MAISON-PC", Token = "home-token-1", DeviceId = "mira-home-1", ThroughTailnet = true,
                Profiles = [new("user-sam", "Sam", null, false), new("user-alex", "Alex", "tag", true)], Current = "user-sam",
            };
            Assert(profile.LoadHome() is null, "A home without having joined one");
            profile.SaveHome(home);
            Assert(File.Exists(file) && !File.ReadAllText(file).Contains("home-token-1") && keychain.Tokens.ContainsValue("home-token-1"), "Home token left in home.json while the keychain took it");
            var read = profile.LoadHome();
            Assert(read is { Token: "home-token-1", Current: "user-sam", ThroughTailnet: true } && read.Profiles.Count == 2 && read.Profiles[1].Pin, "Home not read back");
            // The keychain refuses it: in the file, of this account only.
            keychain.RefuseStore = true; profile.SaveHome(home with { Token = "home-token-2" }); keychain.RefuseStore = false;
            Assert(File.ReadAllText(file).Contains("home-token-2") && profile.LoadHome()?.Token == "home-token-2", "Home token not kept in the file when the keychain refused it");
            profile.SaveHome(home);
            // Unreadable keychain: no home rather than one without its token (the password again).
            keychain.Refuse = true;
            Assert(profile.LoadHome() is null, "A home without its token");
            keychain.Refuse = false;
            // Its own node: another key than « Tailscale intégré »'s, gone when the Mac leaves the home.
            var nodeKey = profile.HomeNodeKey(); var tailnetKey = profile.TailnetKey();
            Assert(nodeKey is { Length: 32 } && tailnetKey is { Length: 32 } && !nodeKey.SequenceEqual(tailnetKey) && profile.HomeNodeKey()!.SequenceEqual(nodeKey), "The home's node shares Built-in Tailscale's key");
            Directory.CreateDirectory(profile.HomeNodeDirectory); File.WriteAllText(Path.Combine(profile.HomeNodeDirectory, "state.bin"), "état");
            profile.ForgetHomeNode(); profile.ClearHome();
            Assert(!Directory.Exists(profile.HomeNodeDirectory) && profile.LoadHome() is null && !File.Exists(file) && !keychain.Tokens.ContainsValue("home-token-1"), "Home left on this Mac after leaving it");
            Assert(profile.TailnetKey()!.SequenceEqual(tailnetKey!), "Leaving the home took Built-in Tailscale's key");
            return Task.CompletedTask;
        });
        await Test("Mac : un seul élément du trousseau pour la session et Tailscale intégré, repris des deux d’avant", () =>
        {
            var folder = Path.Combine(testRoot, "mac-vault"); var keychain = new TokenStandIn();
            var tailnet = Path.Combine(folder, "tailscale"); var key = Convert.ToBase64String(new byte[32].Select((_, i) => (byte)i).ToArray());
            // As an earlier version left them: the bare token in « Mira », the node's key in « Mira (Tailscale) ».
            keychain.Tokens[folder] = "token-1"; keychain.Tokens[tailnet] = key;
            var connection = new Connection("http://nas:8096/", "user", "Alice", "", "device");
            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(folder).FullName, "session.json"), JsonSerializer.SerializeToUtf8Bytes(connection, Mira.Core.Json.Options));
            var profile = new Mira.Mac.Services.Profile(folder, new Mira.Mac.Services.KeychainVault(keychain, folder));
            Assert(profile.LoadConnection()?.Token == "token-1" && Convert.ToBase64String(profile.TailnetKey()!) == key, "Secrets of the earlier items not read");
            Assert(!keychain.Tokens.ContainsKey(tailnet) && keychain.Tokens.Keys.Single() == folder, "The earlier Tailscale item was left");
            // The next version: one item read, once, whatever is asked for.
            keychain.Reads.Clear();
            var next = new Mira.Mac.Services.Profile(folder, new Mira.Mac.Services.KeychainVault(keychain, folder));
            Assert(next.LoadConnection()?.Token == "token-1" && Convert.ToBase64String(next.TailnetKey()!) == key && next.LoadConnection()?.Token == "token-1", "Secrets not read back from the one item");
            Assert(keychain.Reads.SequenceEqual([folder]), $"The keychain was read more than once: {string.Join(", ", keychain.Reads)}");
            // Unreadable (question declined): nothing written over the other secret, nothing new made.
            keychain.Refuse = true;
            var refused = new Mira.Mac.Services.Profile(folder, new Mira.Mac.Services.KeychainVault(keychain, folder));
            Assert(refused.LoadConnection() is null && refused.TailnetKey() is null, "A secret was replaced while the item was unreadable");
            keychain.Refuse = false;
            // Signing out of one leaves the other.
            next.ClearConnection();
            var after = new Mira.Mac.Services.KeychainVault(keychain, folder);
            Assert(after.Read(folder) is null && after.Missing && after.Read(tailnet) == key, "Signing out of Jellyfin took the node's key, or kept the token");
            next.ForgetTailnet();
            Assert(keychain.Tokens.Count == 0, "Item left once both secrets were gone");
            return Task.CompletedTask;
        });
        await Test("Mac : la version que Mira installe reçoit le trousseau de la précédente, sans que macOS demande le mot de passe", () =>
        {
            var folder = Path.Combine(testRoot, "mac-handover"); var keychain = new TokenStandIn();
            var tailnet = Path.Combine(folder, "tailscale");
            var handOver = Path.Combine(folder, Mira.Mac.Services.KeychainVault.HandOverName);
            Mira.Mac.Services.Profile Launch() => new(folder, new Mira.Mac.Services.KeychainVault(keychain, folder));
            var profile = Launch();
            // Nothing read in this launch: nothing to give, the item stays as it is.
            Assert(!profile.HandOverKeychain() && !File.Exists(handOver), "Handed over an item never read");
            profile.SaveConnection(new Connection("http://nas:8096/", "user", "Alice", "token-1", profile.DeviceId));
            var key = Convert.ToBase64String(profile.TailnetKey()!);
            // The quit that installs the new version: the entries leave the item, which only this copy reads without a question.
            Assert(profile.HandOverKeychain() && File.Exists(handOver) && keychain.Tokens.Count == 0, "Entries not handed over, or left in an item the new version cannot read");
            if (!OperatingSystem.IsWindows())
                Assert((File.GetUnixFileMode(handOver) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite)) == 0, "Handed-over file open to others");
            // The new version: an item of its own, made from the file, the old one never read (macOS would ask the password).
            keychain.Reads.Clear();
            var next = Launch();
            Assert(next.LoadConnection()?.Token == "token-1" && Convert.ToBase64String(next.TailnetKey()!) == key, "Secrets lost in the handover");
            Assert(!keychain.Reads.Contains(folder) && !File.Exists(handOver) && keychain.Tokens.Keys.Single() == folder, $"Old item read, or file left: {string.Join(", ", keychain.Reads)}");
            // The keychain refuses the new item (locked): the secrets are used from the file, and move in at a later launch.
            next.HandOverKeychain(); keychain.RefuseStore = true;
            Assert(Launch().LoadConnection()?.Token == "token-1" && File.Exists(handOver), "Secrets lost when the keychain refused them");
            keychain.RefuseStore = false;
            var later = Launch();
            Assert(later.LoadConnection()?.Token == "token-1" && !File.Exists(handOver) && keychain.Tokens.ContainsKey(folder), "Handed-over secrets never moved back into the keychain");
            // Signed out while the keychain refused them: the token leaves at the next launch and is never used again.
            later.HandOverKeychain(); keychain.RefuseStore = true;
            var signedOut = Launch();
            signedOut.LoadConnection(); signedOut.ClearConnection(); keychain.RefuseStore = false;
            Assert(Launch().LoadConnection() is null, "A signed-out session came back from the handed-over file");
            var after = new Mira.Mac.Services.KeychainVault(keychain, folder);
            Assert(after.Read(folder) is null && after.Read(tailnet) == key && !File.Exists(handOver), "Signed-out token kept, or the node's key lost");
            return Task.CompletedTask;
        });
    }
}
