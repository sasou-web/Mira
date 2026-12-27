using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Mira.Jellyfin;
using static TestSupport;

/// <summary>
/// « Inviter par lien »: what a guest's page may ask of Jellyfin through the extension's gateway (GuestRoutes), what a
/// request from Tailscale Funnel may reach at all, the links' address tried as from the Internet (TunnelCheck), and the
/// links themselves (GuestInvites, on a clock of their own): one device each, taken back, gone after a week unused.
/// </summary>
internal static class GuestTests
{
    private const string Item = "90892981f28a0ccb86a6e55a3a0039c6", Dashed = "90892981-f28a-0ccb-86a6-e55a3a0039c6", Source = "0123456789abcdef0123456789abcdef";

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Ta party : un lien Funnel qui ne répond plus n’est pas dit « partout »", () =>
        {
            static Mira.Core.PartyLink Read(string json) => System.Text.Json.JsonSerializer.Deserialize<Mira.Core.PartyLink>(json)!;
            var open = Read("{\"code\":\"c\",\"link\":\"https://maison-pc.tail1234.ts.net/Mira/party/c\",\"reach\":\"internet\",\"note\":\"Partout.\",\"tunnel\":{\"state\":\"closed\",\"text\":\"OK\"}}");
            var unknown = Read("{\"code\":\"c\",\"link\":\"l\",\"reach\":\"internet\",\"note\":\"Partout.\"}");
            var dead = Read("{\"code\":\"c\",\"link\":\"l\",\"reach\":\"internet\",\"note\":\"Partout.\",\"tunnel\":{\"state\":\"unreachable\",\"text\":\"Funnel ne répond pas.\"}}");
            var home = Read("{\"code\":\"c\",\"link\":\"l\",\"reach\":\"home\",\"note\":\"À la maison.\"}");
            Assert(open.Everywhere && open.Said == "Partout." && unknown.Everywhere, "Funnel qui répond, ou pas encore essayé : partout");
            Assert(!dead.Everywhere && dead.Said == "Funnel ne répond pas.", $"Funnel éteint : pas partout, et pourquoi ({dead.Said})");
            Assert(!home.Everywhere && home.Said == "À la maison.", "À la maison");
            return Task.CompletedTask;
        });
        await Test("Inviter par lien : le jeton d’un invité lu comme Jellyfin le lit, encodé, espacé, partout où il le lit", () =>
        {
            // AuthorizationContext of Jellyfin 10.9.11, 10.10.7 and 12.x: name trimmed, value URL-decoded, an empty value
            // keeping the name for the next one. Each of these is the guest's session for Jellyfin: TunnelGuard must see it.
            const string token = "ab0123456789abcdef0123456789abcd";
            static List<string> Read(Dictionary<string, string?[]> headers, Dictionary<string, string?[]>? query = null)
            {
                var h = new Dictionary<string, string?[]>(headers, StringComparer.OrdinalIgnoreCase);
                var q = new Dictionary<string, string?[]>(query ?? [], StringComparer.OrdinalIgnoreCase);
                return [.. SessionTokens.Of(name => h.TryGetValue(name, out var v) ? v : [], name => q.TryGetValue(name, out var v) ? v : []).Distinct(StringComparer.Ordinal)];
            }

            var disguised = new (string Header, string Value)[]
            {
                ("Authorization", "MediaBrowser Token=\"%61b0123456789abcdef0123456789abcd\""),
                ("Authorization", "MediaBrowser Token =\"" + token + "\""),
                ("Authorization", "MediaBrowser Client=\"Mira\", Token=,\"" + token + "\""),
                ("Authorization", "MediaBrowser Client=\"Mira\",Token\t=%61%62" + token[2..]),
                ("authorization", "mediabrowser DeviceId=\"x\", Token=\"" + token[..30] + "%63%64\""),
                ("X-Emby-Authorization", "Emby Device=\"x\", Token =\"%61b" + token[2..] + "\""),
            };
            foreach (var (header, value) in disguised)
            {
                Assert(Read(new() { [header] = [value] }).Contains(token), $"{header}: {value}");
            }

            Assert(Read(new() { ["Authorization"] = ["MediaBrowser Client=\"Mira\"", "MediaBrowser Token=\"%61b" + token[2..] + "\""] }).Contains(token), "le deuxième en-tête Authorization aussi");
            Assert(Read(new() { ["x-emby-token"] = [token] }).Contains(token) && Read(new() { ["X-MediaBrowser-Token"] = [token] }).Contains(token), "X-Emby-Token, X-MediaBrowser-Token");
            Assert(Read([], new() { ["apikey"] = [token] }).Contains(token) && Read([], new() { ["API_KEY"] = [token] }).Contains(token), "ApiKey, api_key dans la requête");
            Assert(Read([], new() { ["ApiKey"] = ["x", "y"] }).Contains("x,y"), "deux valeurs jointes par une virgule, comme Jellyfin les lit");

            // An app's own header: its one token, whatever the other parts say (the gateway wants exactly one).
            var app = Read(new() { ["Authorization"] = ["MediaBrowser Client=\"Mira\", Device=\"T%C3%A9l%C3%A9phone de L%C3%A9a\", DeviceId=\"d\", Version=\"1\", Token=\"" + token + "\""] });
            Assert(app.SequenceEqual([token]), $"en-tête d’une app : {string.Join(" | ", app)}");
            Assert(Read(new() { ["Authorization"] = ["MediaBrowser Client=\"Mira\""] }).Count == 0, "sans jeton : aucun");

            var parts = SessionTokens.Parts("Client=\"a,b\", Device=\"T%C3%A9l+1\", Token=").ToList();
            Assert(parts.SequenceEqual([("Client", "a,b"), ("Device", "Tél 1")]), $"parties : {string.Join(" | ", parts)}");
            return Task.CompletedTask;
        });
        await Test("Inviter par lien : la version de l’invité est celle de son app, jamais celle de l’extension (GuestRoutes.AppVersion)", () =>
        {
            Assert(GuestRoutes.AppVersion(["MediaBrowser Client=\"Mira\", Device=\"iPhone\", DeviceId=\"d\", Version=\"0.9.30\", Token=\"t\""]) == "0.9.30", "its header's");
            Assert(GuestRoutes.AppVersion([null, "Bearer x", "MediaBrowser Client=\"Mira\", version =\"0.10.2.1\""]) == "0.10.2.1", "written otherwise, after another header");
            // Not said (a stream asked by its address alone): nothing, and Jellyfin keeps the one it knows.
            Assert(GuestRoutes.AppVersion([]) is null && GuestRoutes.AppVersion(["MediaBrowser Client=\"Mira\", DeviceId=\"d\""]) is null, "not said");
            foreach (var odd in new[] { "", "dev", "1", "0.9.30-beta", "1.2.3.4.5", "99999999.1", "%0d%0a0.9.30" })
                Assert(GuestRoutes.AppVersion([$"MediaBrowser Client=\"Mira\", Version=\"{odd}\""]) is null, $"« {odd} » taken for a version");
            return Task.CompletedTask;
        });
        await Test("Inviter par lien : la passerelle ne laisse passer que la séance", () =>
        {
            static GuestRoutes.Access For(string method, string path, string? seriesId = null, string? size = null) =>
                GuestRoutes.For(method, path, name => name == "seriesId" ? seriesId : name == "size" ? size : null);
            var open = new (string Method, string Path, GuestRoutes.Access Access)[]
            {
                ("GET", "System/Info/Public", GuestRoutes.Access.Public), ("GET", "System/Ping", GuestRoutes.Access.Public),
                ("GET", $"Items/{Item}", GuestRoutes.Access.Title), ("GET", $"Items/{Dashed}/Images/Primary", GuestRoutes.Access.Title),
                ("GET", $"Items/{Item}/Images/Backdrop/0", GuestRoutes.Access.Title), ("POST", $"Items/{Item}/PlaybackInfo", GuestRoutes.Access.Title),
                ("GET", $"Videos/{Item}/stream.mkv", GuestRoutes.Access.Title), ("HEAD", $"videos/{Item}/stream", GuestRoutes.Access.Title),
                ("GET", $"videos/{Dashed}/master.m3u8", GuestRoutes.Access.Title), ("GET", $"videos/{Item}/main.m3u8", GuestRoutes.Access.Title),
                ("GET", $"videos/{Item}/hls1/main/-1.mp4", GuestRoutes.Access.Title), ("GET", $"videos/{Item}/hls1/main/12.ts", GuestRoutes.Access.Title),
                ("GET", $"Videos/{Item}/{Source}/Subtitles/3/0/Stream.vtt", GuestRoutes.Access.Title), ("GET", $"Videos/{Item}/{Source}/Subtitles/3/subtitles.m3u8", GuestRoutes.Access.Title),
                ("GET", $"Videos/{Item}/Trickplay/320/4.jpg", GuestRoutes.Access.Title), ("DELETE", "Videos/ActiveEncodings", GuestRoutes.Access.Guest),
                ("GET", $"Mira/hls/{Item}/master.m3u8", GuestRoutes.Access.Title), ("GET", $"Mira/hls/{Item}/{Source}/Subtitles/2/subtitles.m3u8", GuestRoutes.Access.Title),
                ("GET", $"Shows/{Item}/Episodes", GuestRoutes.Access.Title), ("GET", $"MediaSegments/{Item}", GuestRoutes.Access.Title),
                ("POST", "Sessions/Playing", GuestRoutes.Access.Guest), ("POST", "Sessions/Playing/Progress", GuestRoutes.Access.Guest),
                ("POST", "Sessions/Playing/Stopped", GuestRoutes.Access.Guest), ("POST", "Sessions/Capabilities", GuestRoutes.Access.Guest),
                ("GET", "GetUtcTime", GuestRoutes.Access.Guest), ("GET", "SyncPlay/List", GuestRoutes.Access.Groups),
                ("GET", $"SyncPlay/{Dashed}", GuestRoutes.Access.Group), ("POST", "SyncPlay/Join", GuestRoutes.Access.Join),
                ("POST", "SyncPlay/Ready", GuestRoutes.Access.Guest), ("POST", "SyncPlay/SetIgnoreWait", GuestRoutes.Access.Guest),
                // « Annuler » the countdown to the next episode: the whole group stays (Together.StayModes).
                ("POST", "SyncPlay/SetRepeatMode", GuestRoutes.Access.Guest),
                // The version of Mira of each one in their group (GroupController).
                ("GET", "Mira/group", GuestRoutes.Access.Guest),
            };
            foreach (var (method, path, access) in open)
                Assert(For(method, path) == access, $"{method} {path}: {For(method, path)}");
            Assert(For("GET", "Shows/NextUp", seriesId: Item) == GuestRoutes.Access.Title && For("GET", "Shows/NextUp") == GuestRoutes.Access.None, "Next up: of one series only");
            Assert(For("GET", "Playback/BitrateTest", size: "4000000") == GuestRoutes.Access.Guest && For("GET", "Playback/BitrateTest", size: "900000000") == GuestRoutes.Access.None
                && For("GET", "Playback/BitrateTest") == GuestRoutes.Access.None, "Connection test: 10 MB at most");
            // The library, the accounts, the server's settings, the queue, downloads: never.
            foreach (var (method, path) in new[]
            {
                ("GET", "Items"), ("GET", "Users"), ("GET", "Users/Public"), ("POST", "Users/AuthenticateByName"), ("GET", "Library/VirtualFolders"),
                ("GET", $"Items/{Item}/Similar"), ("GET", $"Items/{Item}/Download"), ("GET", $"Items/{Item}/File"), ("DELETE", $"Items/{Item}"),
                ("GET", "UserViews"), ("GET", "Sessions"), ("POST", "SyncPlay/New"), ("POST", "SyncPlay/SetNewQueue"), ("POST", "SyncPlay/Queue"),
                ("GET", "System/Info"), ("GET", "System/Configuration"), ("GET", "Mira/torlink"), ("GET", "Mira/invites"), ("POST", "Mira/guest/open"),
                ("GET", $"Items/{Item}/../../Users"), ("GET", $"Items/{Item}%2f..%2fUsers"), ("GET", "Items/not-an-id"), ("GET", $"Videos/{Item}/stream.mkv/x"),
                ("PUT", $"Items/{Item}"), ("POST", $"Items/{Item}"), ("GET", ""), ("GET", "/Users"), ("GET", $"Items//{Item}"),
            })
                Assert(For(method, path) == GuestRoutes.Access.None, $"{method} {path} let through");
            Assert(GuestRoutes.IsId(Item) && GuestRoutes.IsId(Dashed) && !GuestRoutes.IsId("x") && !GuestRoutes.IsId(null), "Ids");
            return Task.CompletedTask;
        });

        await Test("Ta party : un invité ne lit que le titre de son groupe, sa série et ses épisodes", () =>
        {
            static Guid G(int n) => new($"{n:x8}-0000-0000-0000-000000000000");
            static IReadOnlyList<Guid>? Titles(string path, string? seasonId = null, string? seriesId = null) =>
                GuestRoutes.Titles(path, name => name == "seasonId" ? seasonId : name == "seriesId" ? seriesId : null);
            var item = Guid.Parse(Item);
            Assert(Titles($"Items/{Item}") is [var a] && a == item && Titles($"videos/{Dashed}/stream.mkv") is [var b] && b == item
                && Titles($"Videos/{Item}/{Source}/Subtitles/3/0/Stream.vtt") is [var c] && c == item && Titles($"Mira/hls/{Item}/master.m3u8") is [var d] && d == item,
                "The title of the path, not its media source");
            Assert(Titles($"Shows/{Item}/Episodes", seasonId: Source) is [var e, var f] && e == item && f == Guid.Parse(Source)
                && Titles("Shows/NextUp", seriesId: Dashed) is [var g] && g == item, "And those of the query Jellyfin reads");
            Assert(Titles($"Shows/{Item}/Episodes", seasonId: "../Users") is null, "A value of the query that is no id: refused");
            // The trickplay's list reads the title of « mediaSourceId » (Jellyfin's TrickplayController): checked too there.
            static IReadOnlyList<Guid>? WithSource(string path, string? source) => GuestRoutes.Titles(path, name => name == "mediaSourceId" ? source : null);
            Assert(WithSource($"Videos/{Item}/Trickplay/320/tiles.m3u8", Source) is [var t1, var t2] && t1 == item && t2 == Guid.Parse(Source)
                && WithSource($"videos/{Item}/trickplay/320/0.jpg", Dashed) is [_, _] && WithSource($"Videos/{Item}/Trickplay/320/0.jpg", "x") is null
                && WithSource($"Videos/{Item}/stream", Source) is [var t3] && t3 == item, "A trickplay's source checked as a title; elsewhere it names no other title");

            // A film playing (1); a series (10) with its seasons (11, 12) and episodes (111, 112, 121); another series (20).
            var seriesOf = new Dictionary<Guid, Guid> { [G(11)] = G(10), [G(12)] = G(10), [G(111)] = G(10), [G(112)] = G(10), [G(121)] = G(10), [G(21)] = G(20), [G(211)] = G(20) };
            Guid? Of(Guid id) => seriesOf.TryGetValue(id, out var series) ? series : null;
            bool Film(params Guid[] named) => GuestRoutes.InParty(named, [G(1)], [], Of);
            bool Series(params Guid[] named) => GuestRoutes.InParty(named, [G(112)], [G(10)], Of);
            Assert(Film(G(1)) && !Film(G(2)) && !Film(G(10)) && !Film(G(111)) && !Film(G(1), G(2)), "A film: that film, nothing else");
            Assert(Series(G(112)) && Series(G(10)) && Series(G(11)) && Series(G(121)) && Series(G(10), G(12)), "A series: its episodes, seasons and itself");
            Assert(!Series(G(20)) && !Series(G(21)) && !Series(G(211)) && !Series(G(1)) && !Series(G(10), G(21)), "Not another series, nor a season of it in the query");
            Assert(!GuestRoutes.InParty([G(1)], [], [], Of) && !GuestRoutes.InParty([], [G(1)], [], Of), "No group, or a request naming no title: nothing");
            return Task.CompletedTask;
        });

        await Test("Inviter par lien : par Funnel, seulement la page et la passerelle", () =>
        {
            static GuestRoutes.Tunnel Through(string method, string path, string baseUrl = "", bool upgrade = false) => GuestRoutes.ThroughTunnel(method, path, baseUrl, upgrade);
            foreach (var (method, path) in new[] { ("GET", "/Mira"), ("GET", "/Mira/"), ("HEAD", "/Mira/"), ("GET", "/Mira/manifest.webmanifest"), ("GET", "/mira/v/abc/js/app.js") })
                Assert(Through(method, path) == GuestRoutes.Tunnel.Page, $"{method} {path}: {Through(method, path)}");
            foreach (var (method, path) in new[] { ("POST", "/Mira/guest/open"), ("GET", $"/Mira/guest/Items/{Item}"), ("DELETE", "/Mira/guest/Videos/ActiveEncodings"), ("GET", "/MIRA/GUEST/System/Info/Public") })
                Assert(Through(method, path) == GuestRoutes.Tunnel.Gateway, $"{method} {path}: {Through(method, path)}");
            Assert(Through("GET", "/Mira/guest/socket", upgrade: true) == GuestRoutes.Tunnel.Socket, "WebSocket at the gateway: for a guest's session only");
            Assert(Through("GET", "/jellyfin/Mira/guest/Users/Me", "/jellyfin") == GuestRoutes.Tunnel.Gateway && Through("GET", "/jellyfin/Mira/", "/jellyfin/") == GuestRoutes.Tunnel.Page
                && Through("GET", "/Mira/", "/jellyfin") == GuestRoutes.Tunnel.None, "Under a base URL");
            // Jellyfin itself, the extension's other parts, a WebSocket anywhere else, the page written to: never.
            foreach (var (method, path, upgrade) in new[]
            {
                ("GET", "/System/Info/Public", false), ("GET", "/web/", false), ("GET", "/Users/Public", false), ("POST", "/Users/AuthenticateByName", false), ("GET", "/", false), ("GET", "", false),
                ("GET", "/Mira/invites", false), ("PUT", "/Mira/invites/address", false), ("GET", "/Mira/torlink", false), ("GET", $"/Mira/hls/{Item}/master.m3u8", false), ("GET", "/Mira/subtitles", false),
                ("GET", "/Mira/identify/image", false), ("POST", "/Mira/", false), ("GET", "/Mira/guest", false), ("GET", "/Miraguest/x", false), ("GET", "/Mira%2Fguest/x", false), ("GET", "/Mira/guest%2F..%2FSystem", false),
                ("GET", "/socket", true), ("GET", "/Mira/socket", true), ("GET", "/Mira/", true), ("GET", "/Mira/v/x/socket", true),
            })
                Assert(Through(method, path, upgrade: upgrade) == GuestRoutes.Tunnel.None, $"{method} {path}{(upgrade ? " (WebSocket)" : "")} let through");
            Assert(GuestRoutes.FunnelHeader == "Tailscale-Funnel-Request", "Tailscale's own header (ipn/ipnlocal/serve.go)");
            return Task.CompletedTask;
        });

        await Test("Inviter par lien : l’adresse des liens essayée comme depuis Internet", async () =>
        {
            const string Me = "36b069f8-2dc3-4050-a793-0eb75a7373ea";
            static string Card(string id) => $"{{\"ServerName\":\"pc\",\"Version\":\"12.1.0\",\"Id\":\"{id}\"}}";
            // A stand-in for the address: each request line kept as it came, a card where `answer` gives one.
            static async Task<(TunnelCheck.Result Result, List<string> Targets)> TryAsync(Func<string, string?> answer, bool listening = true)
            {
                using var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
                var port = ((IPEndPoint)listener.LocalEndpoint).Port;
                if (!listening) listener.Stop();
                var targets = new List<string>();
                using var stop = new CancellationTokenSource();
                var serving = !listening ? Task.CompletedTask : Task.Run(async () =>
                {
                    while (true)
                    {
                        TcpClient connection;
                        // Windows: stopped as it starts to listen again, it says « aborted » (995) and not « cancelled ».
                        try { connection = await listener.AcceptTcpClientAsync(stop.Token); } catch (Exception ex) when (ex is OperationCanceledException or SocketException && stop.IsCancellationRequested) { return; }
                        _ = Task.Run(async () =>
                        {
                            using var held = connection; var stream = connection.GetStream(); var reader = new StreamReader(stream, Encoding.ASCII);
                            var line = await reader.ReadLineAsync() ?? ""; while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }
                            var target = line.Split(' ') is [_, var t, ..] ? t : ""; lock (targets) targets.Add(target);
                            var body = answer(target);
                            await stream.WriteAsync(Encoding.UTF8.GetBytes(body is null ? "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                                : $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}"));
                        });
                    }
                });
                using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
                var result = await TunnelCheck.RunAsync(client, $"http://127.0.0.1:{port}/", Me, DateTimeOffset.UnixEpoch, CancellationToken.None);
                stop.Cancel(); await serving; listener.Stop();
                lock (targets) return (result, [.. targets]);
            }
            // What Jellyfin's server makes of a path: « %2e » read as « . », then « . » and « .. » gone.
            static string Normalized(string target) => new Uri("http://x" + target.Replace("%2e", ".", StringComparison.OrdinalIgnoreCase)).AbsolutePath;

            // Funnel opened for /Mira only: Mira at the gateway, nothing else; each path sent as written.
            var (closed, sent) = await TryAsync(target => target == TunnelCheck.Inside ? Card(Me.Replace("-", "", StringComparison.Ordinal)) : null);
            Assert(closed.State == TunnelCheck.State.Closed && closed.Path is null, $"Only Mira: {closed}");
            Assert(TunnelCheck.Detours.All(sent.Contains) && sent.Contains(TunnelCheck.Inside) && sent.Contains("/Mira/%2e%2e/System/Info/Public") && sent.Contains("/Mira/../System/Info/Public"),
                "Sent as written: " + string.Join(" ", sent));
            // Funnel opened for all of Jellyfin, or a tunnel that hands « /Mira/%2e%2e/… » on as it is to Jellyfin.
            var (whole, _) = await TryAsync(target => Normalized(target) is "/System/Info/Public" or "/Mira/guest/System/Info/Public" ? Card(Me) : null);
            Assert(whole.State == TunnelCheck.State.Open && whole.Path == "/System/Info/Public", $"All of Jellyfin: {whole}");
            var (dotted, _) = await TryAsync(target => target == TunnelCheck.Inside || target == "/Mira/%2e%2e/System/Info/Public" ? Card(Me) : null);
            Assert(dotted.State == TunnelCheck.State.Open && dotted.Path == "/Mira/%2e%2e/System/Info/Public", $"A path out of /Mira: {dotted}");
            // Another server there, or none.
            var (other, _) = await TryAsync(target => Normalized(target).EndsWith("/System/Info/Public", StringComparison.Ordinal) ? Card("0123456789abcdef0123456789abcdef") : null);
            Assert(other.State == TunnelCheck.State.Unreachable, $"Another Jellyfin: {other}");
            var (none, _) = await TryAsync(_ => null, listening: false);
            Assert(none.State == TunnelCheck.State.Unreachable, $"Nothing there: {none}");

            Assert(TunnelCheck.ServerId(Card(Me)) == Me && TunnelCheck.ServerId("<html>") is null && TunnelCheck.ServerId("[1]") is null && TunnelCheck.ServerId("{\"Id\":3}") is null, "Card read");
            var at = DateTimeOffset.Parse("2026-10-29T10:00:00Z");
            TunnelCheck.Result Was(TunnelCheck.State state) => new("https://pc.ts.net", state, at);
            Assert(TunnelCheck.Stale(null, at, TimeSpan.FromHours(6), TimeSpan.FromMinutes(1)) && !TunnelCheck.Stale(Was(TunnelCheck.State.Closed), at.AddHours(5), TimeSpan.FromHours(6), TimeSpan.FromMinutes(1))
                && TunnelCheck.Stale(Was(TunnelCheck.State.Unreachable), at.AddMinutes(2), TimeSpan.FromHours(6), TimeSpan.FromMinutes(1))
                && TunnelCheck.Stale(Was(TunnelCheck.State.Open), at, TimeSpan.FromMinutes(10), TimeSpan.Zero), "Tried again when due");
            TunnelCheck.Keep(Was(TunnelCheck.State.Closed));
            Assert(TunnelCheck.Last("https://pc.ts.net") is { State: TunnelCheck.State.Closed } && TunnelCheck.Last("https://autre.ts.net") is null && TunnelCheck.Last(null) is null, "Kept for its address");
            var open = new TunnelCheck.Result("https://pc.ts.net", TunnelCheck.State.Open, at, "/Mira/%2e%2e/System/Info/Public");
            Assert(TunnelCheck.Text(open, true).Contains("https://pc.ts.net/Mira/%2e%2e/System/Info/Public", StringComparison.Ordinal) && TunnelCheck.Text(open, false).StartsWith("The tunnel lets more than Mira through", StringComparison.Ordinal)
                && TunnelCheck.Text(Was(TunnelCheck.State.Closed), true).StartsWith("Adresse vérifiée", StringComparison.Ordinal) && TunnelCheck.Text(Was(TunnelCheck.State.Unreachable), false).StartsWith("Mira doesn’t answer", StringComparison.Ordinal), "Texts");

            // What stays at home, asked with Funnel's mark on the loopback address: refused by the guard, or no public link.
            Assert(GuestRoutes.ThroughTunnel("GET", TunnelCheck.Private, "", false) == GuestRoutes.Tunnel.None, "The card asked is one the guard refuses");
            Assert(TunnelCheck.Guarded(404, second: false) == true && TunnelCheck.Guarded(200, second: false) == false && TunnelCheck.Guarded(404, second: true) == false && TunnelCheck.Guarded(200, second: true) == false, "The guard holds, or not");
            Assert(new[] { 0, 401, 500, 502, 503 }.All(status => TunnelCheck.Guarded(status, second: false) is null), "Nothing to judge by");
            var unguarded = new TunnelCheck.Result("https://pc.ts.net", TunnelCheck.State.Open, at, TunnelCheck.Private);
            Assert(TunnelCheck.Text(unguarded, true).StartsWith("La protection du lien public", StringComparison.Ordinal) && TunnelCheck.Text(unguarded, false).StartsWith("The public link’s protection", StringComparison.Ordinal)
                && !TunnelCheck.Text(unguarded, false).Contains("funnel status", StringComparison.Ordinal), "Said for what it is");
        });

        await Test("Inviter par lien : les playlists passent par la passerelle", () =>
        {
            var master = "#EXTM3U\n#EXT-X-MEDIA:TYPE=SUBTITLES,URI=\"/jf/Mira/hls/a/b/Subtitles/3/subtitles.m3u8?ApiKey=t\"\n#EXT-X-STREAM-INF:BANDWIDTH=1\n/jf/videos/a/main.m3u8?ApiKey=t\n";
            var through = GuestRoutes.Playlist(master, "/jf");
            Assert(through.Contains("URI=\"/jf/Mira/guest/Mira/hls/a/b/Subtitles/3/subtitles.m3u8?ApiKey=t\"", StringComparison.Ordinal)
                && through.Contains("\n/jf/Mira/guest/videos/a/main.m3u8?ApiKey=t\n", StringComparison.Ordinal), "Absolute addresses through the gateway: " + through);
            Assert(GuestRoutes.Playlist(through, "/jf") == through, "Already through: unchanged");
            var relative = "#EXTM3U\r\n#EXT-X-MAP:URI=\"hls1/main/-1.mp4?x=1\"\r\nhls1/main/0.mp4?x=1\r\nhttps://elsewhere.example/x.mp4\r\n//elsewhere/x\r\n";
            Assert(GuestRoutes.Playlist(relative, "") == relative.Replace("\r\n", "\n", StringComparison.Ordinal), "Relative and other addresses: as they are");
            Assert(GuestRoutes.Playlist("#EXTM3U\n/videos/a/main.m3u8\n", "") == "#EXTM3U\n/Mira/guest/videos/a/main.m3u8\n", "Without a base URL");
            return Task.CompletedTask;
        });

        await Test("Inviter par lien : seulement les groupes de l'hôte, un compte d'invité sans rien d'autre", () =>
        {
            static JsonNode Group(string name, params string[] people) => new JsonObject { ["GroupId"] = "g", ["GroupName"] = name, ["Participants"] = new JsonArray([.. people.Select(x => (JsonNode)x)]) };
            Assert(GuestRoutes.HostsGroup(Group("Groupe de ogsas"), "ogsas") && GuestRoutes.HostsGroup(Group("ogsas’s group"), "ogsas") && GuestRoutes.HostsGroup(Group("ogsas's group"), "ogsas"), "Named after the host, in either language");
            Assert(GuestRoutes.HostsGroup(Group("Soirée", "marc", "ogsas"), "ogsas") && !GuestRoutes.HostsGroup(Group("Groupe de marc", "marc"), "ogsas")
                && !GuestRoutes.HostsGroup(Group("Groupe de ogsas2"), "ogsas") && !GuestRoutes.HostsGroup(null, "ogsas") && !GuestRoutes.HostsGroup(Group("Groupe de "), ""), "Another's group");
            var policy = new JsonObject
            {
                ["IsAdministrator"] = true, ["EnableAllFolders"] = false, ["EnableContentDownloading"] = true, ["EnableContentDeletion"] = true,
                ["EnableRemoteControlOfOtherUsers"] = true, ["SyncPlayAccess"] = "CreateAndJoinGroups", ["MaxActiveSessions"] = 0, ["AuthenticationProviderId"] = "Default",
                ["EnableContentDeletionFromFolders"] = new JsonArray("a"),
            };
            var guest = GuestRoutes.Policy(policy);
            Assert(guest["IsAdministrator"]!.GetValue<bool>() == false && guest["IsHidden"]!.GetValue<bool>() && guest["EnableAllFolders"]!.GetValue<bool>()
                && guest["EnableAllDevices"]!.GetValue<bool>() && !guest["EnableContentDownloading"]!.GetValue<bool>() && !guest["EnableContentDeletion"]!.GetValue<bool>()
                && !guest["EnableRemoteControlOfOtherUsers"]!.GetValue<bool>() && !guest["EnableUserPreferenceAccess"]!.GetValue<bool>() && !guest["EnableSyncTranscoding"]!.GetValue<bool>()
                && guest["SyncPlayAccess"]!.GetValue<string>() == "JoinGroups" && guest["MaxActiveSessions"]!.GetValue<int>() == 1
                && guest["AuthenticationProviderId"]!.GetValue<string>() == "Default" && ((JsonArray)guest["EnableContentDeletionFromFolders"]!).Count == 0
                && guest["BlockedTags"] is JsonArray { Count: 1 } tags && tags[0]!.GetValue<string>() == GuestRoutes.GuestTag, "Guest policy: " + guest.ToJsonString());
            Assert(GuestRoutes.Policy(guest)["BlockedTags"] is JsonArray { Count: 1 }, "Marked once");
            Assert(GuestRoutes.IsGuestAccount(new JsonObject { ["Policy"] = guest.DeepClone() }) && !GuestRoutes.IsGuestAccount(new JsonObject { ["Policy"] = policy.DeepClone() })
                && !GuestRoutes.IsGuestAccount(null), "A guest's account known by its mark");
            var marked = (JsonObject)guest.DeepClone();
            marked["IsAdministrator"] = true;
            Assert(!GuestRoutes.IsGuestAccount(new JsonObject { ["Policy"] = marked }) && GuestRoutes.IsAdministrator(new JsonObject { ["Policy"] = marked.DeepClone() }), "Never an administrator, marked or not");
            Assert(policy["IsAdministrator"]!.GetValue<bool>(), "Jellyfin's policy left as it was");
            Assert(GuestRoutes.GuestName(" Léa ", "Invité", ["admin"]) == "Léa" && GuestRoutes.GuestName("", "Invité", ["invité"]) == "Invité 2"
                && GuestRoutes.GuestName("Léa", "Invité", ["léa", "Léa 2"]) == "Léa 3" && GuestRoutes.GuestName("Léa ’O", "Invité", []) == "Léa 'O"
                && GuestRoutes.GuestName("a/b", "Invité", []) is null && GuestRoutes.GuestName(new string('a', 41), "Invité", []) is null, "Names");
            var code = GuestRoutes.NewCode();
            Assert(GuestRoutes.IsCode(code) && code != GuestRoutes.NewCode() && !GuestRoutes.IsCode(code + "a") && !GuestRoutes.IsCode("aaaaaaaaaaaaaaaaaaaaa/") && !GuestRoutes.IsCode(null), "Codes");
            Assert(GuestRoutes.TokenHash("abc") == GuestRoutes.TokenHash("abc") && GuestRoutes.TokenHash("abc") != GuestRoutes.TokenHash("abd") && !GuestRoutes.TokenHash("abc").Contains("abc", StringComparison.Ordinal), "Tokens kept by their hash");
            return Task.CompletedTask;
        });

        await Test("Inviter par lien : un appareil par lien, retiré à la main ou après une semaine sans servir", () =>
        {
            var now = DateTimeOffset.Parse("2026-10-23T20:00:00Z");
            var file = Path.Combine(run.Root, "guests", "Mira.invites.json");
            var invites = new GuestInvites(file, () => now);
            Assert(invites.Address is null && invites.SetAddress("https://PC.tail1.ts.net/Mira/") && invites.Address == "https://pc.tail1.ts.net", "Address");
            foreach (var bad in new[] { "http://pc.tail1.ts.net", "https://100.64.0.1", "https://pc.ts.net/autre", "https://u:p@pc.ts.net", "https://pc.ts.net/?x=1", "pc.ts.net" })
                Assert(!invites.SetAddress(bad) && invites.Address == "https://pc.tail1.ts.net", "Address refused: " + bad);

            var lea = invites.Add("Léa", Item, "host-id", "ogsas");
            Assert(invites.Open(lea.Code, "device-a", "1.2.3.4") is (GuestInvites.Opening.Opened, { Name: "Léa" }), "Opened");
            Assert(invites.ByToken("token-a") is null, "No session before Jellyfin gave one");
            Assert(invites.Opened(lea.Id, "device-a", "iPhone", "token-a") && invites.ByToken("token-a") is { Id: var found, Device: "device-a" } && found == lea.Id, "The device's session");
            Assert(invites.Open(lea.Code, "device-b", "1.2.3.4").Result == GuestInvites.Opening.OtherDevice && !invites.Opened(lea.Id, "device-b", "Chrome", "token-b"), "Another device refused");
            Assert(invites.Open(lea.Code, "device-a", "1.2.3.4").Result == GuestInvites.Opening.Opened && invites.Opened(lea.Id, "device-a", "iPhone", "token-a2")
                && invites.ByToken("token-a") is null && invites.ByToken("token-a2") is not null, "The same device again: its new session only");
            Assert(invites.Open("AAAAAAAAAAAAAAAAAAAAAA", "device-a", "1.2.3.4").Result == GuestInvites.Opening.Unknown && invites.Open("x", "device-a", "1.2.3.4").Result == GuestInvites.Opening.Unknown, "Unknown code");
            Assert(!File.ReadAllText(file).Contains("token-a2", StringComparison.Ordinal), "Session kept by its hash only");

            // Kept through a restart of Jellyfin.
            var again = new GuestInvites(file, () => now);
            Assert(again.Address == "https://pc.tail1.ts.net" && again.ByToken("token-a2") is { Name: "Léa" } && again.All().Single().DeviceName == "iPhone", "Read back");

            // In use, its end moves; unused for a week, it stops and its account is to delete.
            now = now.Add(GuestInvites.Unused - TimeSpan.FromMinutes(1));
            Assert(invites.ByToken("token-a2") is not null && invites.Sweep().Count == 0, "Used just in time");
            now = now.Add(GuestInvites.Unused - TimeSpan.FromMinutes(1));
            Assert(invites.Sweep().Count == 0 && invites.All().Count == 1, "A week after its last use, not after it was made");
            now = now.AddMinutes(2);
            Assert(invites.ByToken("token-a2") is null && invites.Open(lea.Code, "device-a", "1.2.3.4").Result == GuestInvites.Opening.Unknown, "Gone unused: refused");
            Assert(invites.Sweep().SequenceEqual([Item]) && invites.All().Count == 0, "Its account to delete");
            Assert(invites.Sweep().SequenceEqual([Item]), "Still to delete until Jellyfin did");
            invites.Deleted(Item);
            Assert(invites.Sweep().Count == 0, "Deleted");

            // Taken back by the host: at once.
            var marc = invites.Add("Marc", Dashed, "host-id", "ogsas");
            invites.Opened(marc.Id, "device-m", "Android", "token-m");
            Assert(invites.Remove(marc.Id) is { Name: "Marc" } && invites.ByToken("token-m") is null && invites.Remove(marc.Id) is null && invites.Sweep().SequenceEqual([Dashed]), "Taken back");
            // Its session no longer opens the gateway, but stays a guest's (never Jellyfin's API outside it) until its
            // account is deleted there, through a restart too.
            Assert(invites.IsGuestToken("token-m") && new GuestInvites(file, () => now).IsGuestToken("token-m") && !File.ReadAllText(file).Contains("token-m", StringComparison.Ordinal), "Still a guest's until deleted");
            invites.Deleted(Dashed);
            Assert(!invites.IsGuestToken("token-m") && invites.Sweep().Count == 0 && !new GuestInvites(file, () => now).IsGuestToken("token-m"), "Deleted: a token of nobody");

            // Too many tries: from one address, then from all.
            var tries = new GuestInvites(null, () => now);
            for (var i = 0; i < GuestInvites.TriesPerAddress; i++) tries.Open("x", "d", "5.6.7.8");
            Assert(tries.Open("x", "d", "5.6.7.8").Result == GuestInvites.Opening.TooMany && tries.Open("x", "d", "9.9.9.9").Result == GuestInvites.Opening.Unknown, "Ten a minute from one address");
            now = now.AddMinutes(1);
            Assert(tries.Open("x", "d", "5.6.7.8").Result == GuestInvites.Opening.Unknown, "A minute later");
            for (var i = 0; i < GuestInvites.TriesInAll; i++) tries.Open("x", "d", $"10.0.0.{i}");
            Assert(tries.Open("x", "d", "10.1.1.1").Result == GuestInvites.Opening.TooMany, "Sixty a minute in all");

            // A guest's session is known as one (what may reach Jellyfin only through the gateway), no use counted.
            var known = new GuestInvites(null, () => now);
            var sam = known.Add("Sam", Item, "host-id", "ogsas");
            known.Opened(sam.Id, "device-s", "iPhone", "token-s");
            Assert(known.IsGuestToken("token-s") && !known.IsGuestToken("token-x") && !known.IsGuestToken(null), "A guest's session");

            // Accounts marked as a guest's that no link holds: to delete; one being made, or held, is not.
            const string Lost = "11111111222233334444555555555555", Making = "66666666777788889999aaaaaaaaaaaa";
            known.Made(Making);
            Assert(known.Orphans([Item.ToUpperInvariant(), Lost, Making, "x"]) == 1 && known.Sweep().SequenceEqual([Lost]), "Only the lost one");
            Assert(known.Orphans([Lost]) == 0 && known.Sweep().Count == 1, "Counted once");
            known.Add("Alex", Making, "host-id", "ogsas");
            now = now.AddMinutes(20);
            Assert(known.Orphans([Making]) == 0, "Held by its link now");

            // An unreadable file is put aside, the links start again; the accounts and the key it still names are kept.
            var hostId = "abcdefabcdefabcdefabcdefabcdefab";
            File.WriteAllText(file, $$"""{ "key": "0123456789abcdef0123456789abcdef", "invites": [ { "userId": "{{Dashed}}", "hostId": "{{hostId}}" }, { "userId": "{{Lost}}", "hos""");
            var fresh = new GuestInvites(file, () => now);
            Assert(fresh.All().Count == 0 && Directory.GetFiles(Path.GetDirectoryName(file)!, "Mira.invites.json.bad-*").Length == 1, "Unreadable file put aside");
            Assert(fresh.Key == "0123456789abcdef0123456789abcdef" && fresh.Sweep().Order().SequenceEqual(new[] { Dashed, Lost }.Order()), "Its guests' accounts to delete, its key kept, never the host");
            Assert(new GuestInvites(file, () => now).Sweep().Count == 2, "Written down at once");
            Assert(GuestInvites.Salvage("""{ "gone": [ "11111111222233334444555555555555", "x" ], "hostId": "abcdefabcdefabcdefabcdefabcdefab" }""").Gone.SequenceEqual([Lost])
                && GuestInvites.Salvage(null).Gone.Count == 0, "Those still to delete");
            return Task.CompletedTask;
        });

        await Test("Ta party : un lien par hôte, un invité par appareil, refait = les anciens partent", () =>
        {
            var now = new DateTimeOffset(2026, 10, 31, 1, 0, 0, TimeSpan.Zero);
            var file = Path.Combine(run.Root, "party", "Mira.invites.json");
            var invites = new GuestInvites(file, () => now);
            var party = invites.PartyOf("host-id", "ogsas");
            Assert(GuestRoutes.IsCode(party.Code) && invites.PartyOf("host-id", "ogsas").Code == party.Code, "The same link each time");
            Assert(invites.PartyOf("other", "Alex").Code != party.Code, "One per host");
            Assert(new GuestInvites(file, () => now).Party(party.Code) is { HostName: "ogsas" }, "Kept through a restart");
            Assert(invites.Party("x") is null && invites.Party(GuestRoutes.NewCode()) is null, "Any other code: none");

            Assert(invites.OpenParty(party.Code, "device-a", "1.2.3.4") is { Result: GuestInvites.Opening.Join, Invite: null, Party.HostId: "host-id" }, "A new device: a guest to make");
            var lea = invites.Add("Léa", Item, "host-id", "ogsas", party.Code, "device-a");
            Assert(invites.OpenParty(party.Code, "device-a", "1.2.3.4") is { Result: GuestInvites.Opening.Opened, Invite.Id: var id } && id == lea.Id, "The same device: its guest again");
            Assert(invites.OpenParty(party.Code, "device-b", "1.2.3.4").Result == GuestInvites.Opening.Join, "Another device: one more guest");
            Assert(invites.Opened(lea.Id, "device-b", "Chrome", "t") == false && invites.Opened(lea.Id, "device-a", "iPhone", "token-a"), "A guest stays its device's");
            Assert(invites.Guests(party.Code).Count == 1 && invites.Guests(invites.PartyOf("other", "Alex").Code).Count == 0, "Guests of each party");
            Assert(invites.OpenParty(GuestRoutes.NewCode(), "device-a", "1.2.3.4").Result == GuestInvites.Opening.Unknown, "Unknown party");

            for (var i = 1; i < GuestInvites.MaxPartyGuests; i++) invites.Add($"G{i}", Guid.NewGuid().ToString("N"), "host-id", "ogsas", party.Code, $"device-{i}");
            Assert(invites.OpenParty(party.Code, "device-z", "4.4.4.4").Result == GuestInvites.Opening.Full, "Full");

            // Checked again once the account is made: full, a second tap of the same device, a party made again.
            Assert(invites.JoinParty("Late", "late-id", party.Code, "device-z") is null && invites.Sweep().Contains("late-id"), "Full meanwhile: refused, account to delete");
            Assert(invites.JoinParty("Twice", "twice-id", party.Code, "device-a") is { Id: var twice } && twice == lea.Id && invites.Sweep().Contains("twice-id"), "Same device twice: its guest, the extra account to delete");
            Assert(invites.JoinParty("Old", "old-id", GuestRoutes.NewCode(), "device-y") is null && invites.Sweep().Contains("old-id"), "Party gone meanwhile: refused");

            // Made again: the old link stops, its guests' accounts go.
            var again = invites.NewParty("host-id", "ogsas");
            Assert(again.Code != party.Code && invites.Party(party.Code) is null && invites.ByToken("token-a") is null && invites.Guests(again.Code).Count == 0, "Old link and guests gone");
            Assert(invites.IsGuestToken("token-a"), "Their sessions still a guest's until their accounts are deleted");
            Assert(invites.Sweep().Count == GuestInvites.MaxPartyGuests + 3 && invites.Sweep().Contains(Item), "Their accounts to delete");
            invites.Add("Mia", Guid.NewGuid().ToString("N"), "host-id", "ogsas", again.Code, "device-m");
            Assert(invites.PartyOf("host-id", "ogsas-renamed") is { HostName: "ogsas-renamed" } p && p.Code == again.Code, "A host renamed keeps the link");
            var let = invites.Guests(again.Code);
            Assert(let.Count > 0 && let.All(x => x.HostName == "ogsas-renamed"), "The guests already there look for their group under the new name");
            Assert(invites.HostNamed("host-id", "ogsas") && !invites.HostNamed("host-id", "ogsas") && !invites.HostNamed("host-id", "") && invites.Guests(again.Code).All(x => x.HostName == "ogsas")
                && invites.PartyOf("other", "Alex").HostName == "Alex", "Its own guests only, nothing without a name");

            // A host deleted from Jellyfin: their party and the guests it let in go; nothing goes when the accounts are unread.
            var hosts = new GuestInvites(Path.Combine(run.Root, "party-gone", "Mira.invites.json"), () => now);
            string alex = Guid.NewGuid().ToString("N"), sam = Guid.NewGuid().ToString("N"), guest = Guid.NewGuid().ToString("N");
            var alexParty = hosts.PartyOf(alex, "Alex"); var samParty = hosts.PartyOf(sam, "Sam");
            var lea2 = hosts.Add("Léa", guest, alex, "Alex", alexParty.Code, "device-a");
            hosts.Opened(lea2.Id, "device-a", "iPhone", "token-l");
            Assert(hosts.HostsGone([]) == 0 && hosts.Party(alexParty.Code) is not null, "Accounts unread: nothing goes");
            Assert(hosts.HostsGone([Guid.Parse(sam).ToString(), Guid.NewGuid().ToString("N")]) == 1 && hosts.Party(alexParty.Code) is null && hosts.Party(samParty.Code) is not null, "The host gone: their party only");
            Assert(hosts.Guests(alexParty.Code).Count == 0 && hosts.Sweep().Contains(guest) && hosts.IsGuestToken("token-l"), "Their guests' accounts to delete, their sessions still a guest's");
            Assert(hosts.HostGone(sam) && hosts.Party(samParty.Code) is null && !hosts.HostGone(sam), "One host, once");
            return Task.CompletedTask;
        });

        await Test("Ta party : la page, sa carte et le lien des apps", () =>
        {
            Assert(GuestRoutes.ThroughTunnel("GET", "/Mira/party/" + GuestRoutes.NewCode(), "", false) == GuestRoutes.Tunnel.Page
                && GuestRoutes.ThroughTunnel("GET", "/Mira/party/" + GuestRoutes.NewCode() + "/image", "", false) == GuestRoutes.Tunnel.Page, "The page and its image through Funnel");
            foreach (var path in new[] { "/Mira/party", "/Mira/party/", "/Mira/party/new", "/Mira/party/" + GuestRoutes.NewCode() + "/x", "/Mira/party/../invites" })
                Assert(GuestRoutes.ThroughTunnel("GET", path, "", false) == GuestRoutes.Tunnel.None, $"{path} let through");
            Assert(GuestRoutes.ThroughTunnel("POST", "/Mira/party/new", "", false) == GuestRoutes.Tunnel.None, "Never the host's own calls");

            var sessions = JsonNode.Parse($$"""
                [ { "UserId": "{{Source}}", "NowPlayingItem": { "Id": "{{Item}}", "Name": "Other" } },
                  { "UserId": "{{Dashed}}" },
                  { "UserId": "{{Item}}", "NowPlayingItem": { "Id": "{{Source}}", "Type": "Episode", "Name": "Welcome", "SeriesName": "Arcane", "SeriesId": "{{Dashed}}", "ParentIndexNumber": 1, "IndexNumber": 3 } } ]
                """);
            Assert(PartyPage.WatchingOf(sessions, Dashed) == new PartyPage.Watching("Arcane · S1 E3", Dashed, Source), $"An episode, its show's poster, else its own picture: {PartyPage.WatchingOf(sessions, Dashed)}");
            Assert(PartyPage.WatchingOf(sessions, Source) == new PartyPage.Watching("Other", Item) && PartyPage.WatchingOf(sessions, "nobody") is null && PartyPage.WatchingOf(null, Item) is null, "A film, nothing");
            Assert(PartyPage.Description("ogsas", null) == "ogsas invites you to watch together in Mira."
                && PartyPage.Description("ogsas", new("Dune", Item)) == "ogsas is watching Dune. Join in Mira.", "The card's line");
            Assert(PartyPage.Link("https://pc.tail.ts.net", "abc") == "https://pc.tail.ts.net/Mira/party/abc"
                && PartyPage.AppLink("http://100.1.2.3:8096/", "abc", "srv") == "mira://party/abc?server=http%3A%2F%2F100.1.2.3%3A8096&id=srv", "Links");
            Assert(PartyPage.Origin(true, "https", "pc.tail.ts.net", "http", "pc.tail.ts.net", "") == "https://pc.tail.ts.net"
                && PartyPage.Origin(true, "https", null, "http", "pc.tail.ts.net", "/jf") == "https://pc.tail.ts.net/jf", "Behind Tailscale Serve or Funnel: https, never port 80");
            Assert(PartyPage.Origin(false, "https", "evil.example", "http", "192.168.1.2:8096", "") == "http://192.168.1.2:8096"
                && PartyPage.Origin(true, null, "pc.tail.ts.net", "http", "127.0.0.1:8096", "") == "http://127.0.0.1:8096"
                && PartyPage.Origin(true, "https", "a/b@c", "http", "127.0.0.1:8096", "") == "http://127.0.0.1:8096", "Anyone else's forwarded headers, or a strange name: the request's own address");
            Assert(PartyPage.Render("<p title=\"{{a}}\">{{a}} {{b}}</p>", new Dictionary<string, string?> { ["a"] = "<x\" & y>", ["b"] = null }) == "<p title=\"&lt;x&quot; &amp; y&gt;\">&lt;x&quot; &amp; y&gt; </p>", "Written for HTML");
            Assert(PartyPage.TailnetAddress([IPAddress.Parse("192.168.1.2"), IPAddress.Parse("100.63.1.1"), IPAddress.Parse("100.88.12.34")]) == "100.88.12.34"
                && PartyPage.TailnetAddress([IPAddress.Parse("100.128.0.1")]) is null, "Tailscale's range only");

            var repository = new DirectoryInfo(AppContext.BaseDirectory);
            while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "Mira.sln"))) repository = repository.Parent;
            var files = WebFiles.FromFolder(Path.Combine((repository ?? new DirectoryInfo(Environment.CurrentDirectory)).FullName, "src", "Mira.Jellyfin", "Pages"));
            Assert(files.TryGet("party.html", out var page) && System.Text.Encoding.UTF8.GetString(page.Content) is var html
                && html.Contains($"v/{files.Revision}/pages.js", StringComparison.Ordinal) && html.Contains("{{description}}", StringComparison.Ordinal)
                && !html.Contains("#/party", StringComparison.Ordinal), "The template, its revision written, no Mira web");
            return Task.CompletedTask;
        });
    }
}
