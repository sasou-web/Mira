using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Mira.Core;
using Mira.Core.Updates;
using static TestSupport;

/// <summary>Mira's extension on Jellyfin follows this Mira, whichever account opens first (ExtensionUpkeep of Core, Windows and Mac).</summary>
internal static class ExtensionUpkeepTests
{
    /// <summary>One Jellyfin with Mira's extension, asked by several accounts and several Miras; its « Update Plugins » task does what 12.1's does.</summary>
    private sealed class Server(Version served)
    {
        public string Repository = MiraWeb.RepositoryFor(served);
        public Version Served = served; public Version? Waiting;
        public bool Silent, KeptFromUpdating; public int Tasks; public List<string> Calls = [];
        private int _ended;
        public JellyfinClient Open(string user, bool admin = true, string address = "http://192.168.1.42:8096/", string? origin = null) =>
            new(new(address, user, user, "secret", "device") { Origin = origin }, new Handler(async request =>
            {
                var path = request.RequestUri!.AbsolutePath.TrimStart('/');
                if (Silent) throw new HttpRequestException("Connection refused");
                lock (Calls) Calls.Add($"{request.Method} {path}");
                if (!admin) return new(HttpStatusCode.Forbidden);
                HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
                string Plugin(Version version, string status) => $$"""{"Name":"Mira","Version":"{{version}}.0","Id":"{{MiraWeb.PluginId:N}}","Status":"{{status}}"}""";
                switch (path)
                {
                    case "Repositories" when request.Method == HttpMethod.Get: return Json($$"""[{"Name":"Mira","Url":"{{Repository}}","Enabled":true}]""");
                    case "Repositories": Repository = JsonDocument.Parse(await request.Content!.ReadAsStringAsync()).RootElement.EnumerateArray().Single().GetProperty("Url").GetString()!; return new(HttpStatusCode.NoContent);
                    case "Plugins": return Json(Waiting is null ? $"[{Plugin(Served, "Active")}]" : $"[{Plugin(Served, "Superseded")},{Plugin(Waiting, "Restart")}]");
                    case "ScheduledTasks": return Json($$$"""[{"Key":"PluginUpdates","Id":"updates","State":"Idle","LastExecutionResult":{"EndTimeUtc":"{{{DateTimeOffset.UnixEpoch.AddDays(_ended):O}}}"}}]""");
                    case "ScheduledTasks/Running/updates":
                        Tasks++; _ended++;
                        if (!KeptFromUpdating && MiraWeb.PinnedVersion(Repository) is { } offered && offered > Served) Waiting = offered;
                        return new(HttpStatusCode.NoContent);
                    default: return new(HttpStatusCode.NotFound);
                }
            }));
        public Task Restart() { Restarts++; (Served, Waiting) = (Waiting!, null); return Task.CompletedTask; }
        public int Restarts;
        public string Take() { lock (Calls) { var all = string.Join(", ", Calls); Calls.Clear(); return all; } }
    }

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        var (before, now) = (new Version(0, 9, 34), new Version(0, 9, 35));
        // A Mira as it runs: its settings file, and what one run remembers.
        ExtensionUpkeep Mira(PlayerSettings settings, Version version, Action? save = null) => new(settings, save ?? (() => { }), () => Task.FromResult(MiraWeb.RepositoryFor(version))) { Wait = _ => TimeSpan.FromMilliseconds(30) };

        await Test("Extension Mira : regardée à chaque ouverture d’un compte sur Windows et sur Mac, pas seulement au démarrage de Mira", () =>
        {
            // The one way an account opens in each app: Mira's start, « Who's watching? », the sign-in form, back from a party.
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            foreach (var (file, opening, asks) in new[]
            {
                ("src/Mira.Desktop/MainWindow.xaml.cs", "    private async Task ActivateConnectionAsync(", "KeepMiraWebCurrentAsync()"),
                ("src/Mira.Mac/Views/MainWindow.cs", "    public async Task ActivateAsync(", "KeepExtensionCurrentAsync(Session)"),
            })
            {
                var source = File.ReadAllText(Path.Combine(repository, file)).ReplaceLineEndings("\n");
                var start = source.IndexOf(opening, StringComparison.Ordinal);
                Assert(start >= 0 && source[start..source.IndexOf("\n    }\n", start, StringComparison.Ordinal)].Contains(asks, StringComparison.Ordinal), $"{file}: an account opens without looking after the extension");
            }
            // And the one way it closes: « Restart now » and « Jellyfin is restarting… » were its administrator's, not the next profile's.
            foreach (var (file, closing, forgets) in new[]
            {
                ("src/Mira.Desktop/MainWindow.xaml.cs", "    private async Task DisconnectServicesAsync(", "ForgetMiraWebNotices()"),
                ("src/Mira.Mac/Views/MainWindow.cs", "    private async Task CloseSessionAsync(", "ForgetExtensionNotices()"),
            })
            {
                var source = File.ReadAllText(Path.Combine(repository, file)).ReplaceLineEndings("\n");
                var start = source.IndexOf(closing, StringComparison.Ordinal);
                Assert(start >= 0 && source[start..source.IndexOf("\n    }\n", start, StringComparison.Ordinal)].Contains(forgets, StringComparison.Ordinal), $"{file}: an account closes and leaves the extension's messages to the next");
            }
            return Task.CompletedTask;
        });
        await Test("Extension Mira : l’administrateur ouvert après un profil d’enfant la met à la version de Mira, une seule fois par version et par serveur", async () =>
        {
            var home = new Server(before); var settings = new PlayerSettings(); var saved = 0; var mira = Mira(settings, now, () => saved++);
            // Sam's profile, not an administrator: Jellyfin refuses the first question, nothing else is asked, nothing is kept.
            await mira.FollowAsync(home.Open("sam", admin: false), now, home.Restart, CancellationToken.None);
            Assert(home.Take() == "GET Repositories" && saved == 0 && home.Repository == MiraWeb.RepositoryFor(before) && home.Restarts == 0, "A simple account changed something, or was taken for the last word");
            // Alex, the administrator, chosen in the same run: brought in, Jellyfin restarted a single time.
            await mira.FollowAsync(home.Open("alex"), now, home.Restart, CancellationToken.None);
            Assert(home.Repository == MiraWeb.RepositoryFor(now) && home.Served == now && home is { Tasks: 1, Restarts: 1 }, $"The administrator opened second doesn’t bring it: {home.Repository}, serves {home.Served}, {home.Tasks} tasks, {home.Restarts} restarts");
            home.Take();
            // Every other opening of the same run: not a request.
            await mira.FollowAsync(home.Open("sam", admin: false), now, home.Restart, CancellationToken.None);
            await mira.FollowAsync(home.Open("alex"), now, home.Restart, CancellationToken.None);
            // The same server reached through Tailscale away from home (Connection.Origin).
            await mira.FollowAsync(home.Open("alex", address: "http://100.88.12.34:8096/", origin: "http://192.168.1.42:8096/"), now, home.Restart, CancellationToken.None);
            Assert(home.Take() == "" && home.Restarts == 1, "Asked again on the same server");
            // Mira started again: served, said once in the settings; from then on, nothing.
            await Mira(settings, now).FollowAsync(home.Open("alex"), now, home.Restart, CancellationToken.None);
            Assert(home.Take() == "GET Plugins" && settings.MiraWebServed == "0.9.35 http://192.168.1.42:8096/" && settings.MiraWebUpdated == settings.MiraWebServed, "Not kept as served, in the words Mira already wrote: " + settings.MiraWebServed);
            await Mira(settings, now).FollowAsync(home.Open("alex"), now, home.Restart, CancellationToken.None);
            Assert(home.Take() == "" && home.Restarts == 1, "Asked again once served");
            // Another Jellyfin is another question.
            var other = new Server(before);
            await mira.FollowAsync(other.Open("alex", address: "http://192.168.1.43:8096/"), now, other.Restart, CancellationToken.None);
            Assert(other.Served == now && other.Restarts == 1, "A second server left behind");
        });
        await Test("Extension Mira : dépôt avancé puis compte fermé avant l’installation, le profil d’enfant ouvert ensuite ne passe pas pour le dernier mot", async () =>
        {
            // Alex left while Jellyfin's update task was about to run: the repository moved, nothing installed yet.
            var home = new Server(before) { Repository = MiraWeb.RepositoryFor(now) };
            var settings = new PlayerSettings { MiraWebUpdated = "0.9.35 http://192.168.1.42:8096/" }; var mira = Mira(settings, now);
            // Sam may not read the plugins: that answer is his, not the server's.
            await mira.FollowAsync(home.Open("sam", admin: false), now, home.Restart, CancellationToken.None);
            Assert(home.Take() == "GET Plugins" && home.Restarts == 0, "A simple account asked more than the plugins");
            await mira.FollowAsync(home.Open("alex"), now, home.Restart, CancellationToken.None);
            Assert(home.Served == now && home is { Tasks: 1, Restarts: 1 }, $"Left behind once the administrator opens: serves {home.Served}, {home.Tasks} tasks, {home.Restarts} restarts");
        });
        await Test("Extension Mira : un Mira ancien et un nouveau sur le même Jellyfin ne se la disputent pas", async () =>
        {
            var home = new Server(new(0, 9, 33));
            await Mira(new(), now).FollowAsync(home.Open("alex"), now, home.Restart, CancellationToken.None);
            Assert(home.Served == now && home.Restarts == 1, "The newer Mira brings its version");
            home.Take();
            // The Mac still in 0.9.34, several times: it only looks.
            for (var i = 0; i < 3; i++) await Mira(new(), before).FollowAsync(home.Open("alex"), before, home.Restart, CancellationToken.None);
            Assert(home.Served == now && home.Repository == MiraWeb.RepositoryFor(now) && home is { Tasks: 1, Restarts: 1 } && !home.Take().Contains("POST"), "An older Mira took the extension back");
            // Pinned by the newer one, not installed yet (Jellyfin without Internet for a moment): the older leaves it too.
            var waiting = new Server(new(0, 9, 33)) { Repository = MiraWeb.RepositoryFor(now), KeptFromUpdating = true };
            await Mira(new(), before).FollowAsync(waiting.Open("alex"), before, waiting.Restart, CancellationToken.None);
            Assert(waiting.Repository == MiraWeb.RepositoryFor(now) && waiting.Restarts == 0, "An older Mira moved the repository back");
        });
        await Test("Extension Mira : mises à jour coupées par l’administrateur, la tâche de Jellyfin n’est pas relancée à chaque profil choisi", async () =>
        {
            var home = new Server(before) { KeptFromUpdating = true }; var settings = new PlayerSettings(); var mira = Mira(settings, now);
            for (var i = 0; i < 4; i++) await mira.FollowAsync(home.Open("alex"), now, home.Restart, CancellationToken.None);
            Assert(home is { Tasks: 1, Restarts: 0 } && home.Served == before && settings.MiraWebServed == "", $"{home.Tasks} tasks, {home.Restarts} restarts");
        });
        await Test("Extension Mira : Jellyfin muet redemandé tant que le compte reste ouvert, rien après un autre compte, une release non vérifiée laissée à la prochaine ouverture", async () =>
        {
            // Jellyfin's service not started yet: tried again, then brought in.
            var home = new Server(before) { Silent = true }; var mira = Mira(new(), now);
            var following = mira.FollowAsync(home.Open("alex"), now, home.Restart, CancellationToken.None);
            await Task.Delay(100); Assert(!following.IsCompleted, "Given up while Jellyfin starts");
            home.Silent = false; await following;
            Assert(home.Served == now && home.Restarts == 1, "Not brought once Jellyfin answers");
            // The account closed while Jellyfin is silent: over, nothing asked later in its name.
            home = new(before) { Silent = true }; using var closed = new CancellationTokenSource();
            following = Mira(new(), now).FollowAsync(home.Open("alex"), now, home.Restart, closed.Token);
            await Task.Delay(100); closed.Cancel(); await following.WaitAsync(TimeSpan.FromSeconds(2));
            home.Silent = false; await Task.Delay(100);
            Assert(home.Take() == "", "Asked after the account closed");
            // Closed, its client with it, while GitHub is asked: Jellyfin's repository stays as it was.
            home = new(before); using var other = new CancellationTokenSource(); var settings = new PlayerSettings(); var client = home.Open("alex");
            await new ExtensionUpkeep(settings, () => { }, () => { other.Cancel(); client.Dispose(); return Task.FromResult(MiraWeb.RepositoryFor(now)); }).FollowAsync(client, now, home.Restart, other.Token);
            Assert(home.Repository == MiraWeb.RepositoryFor(before) && home.Restarts == 0 && settings.MiraWebUpdated == "", "Moved for an account that is closed");
            // Not published yet (or GitHub not answering): nothing changes, asked again at the next opening.
            var published = false; settings = new();
            var early = new ExtensionUpkeep(settings, () => { }, () => published ? Task.FromResult(MiraWeb.RepositoryFor(now)) : throw new UpdateException("not published"));
            await early.FollowAsync(home.Open("alex"), now, home.Restart, CancellationToken.None);
            Assert(home.Repository == MiraWeb.RepositoryFor(before) && settings.MiraWebUpdated == "", "Moved without a checked release");
            published = true; await early.FollowAsync(home.Open("alex"), now, home.Restart, CancellationToken.None);
            Assert(home.Served == now && home.Restarts == 1, "Not tried again at the next opening");
            // GitHub out of reach (this PC's Internet not there yet), limiting requests or down: tried again while the account
            // stays open, as Jellyfin's silence is. A release not signed or not there waits for the next opening.
            foreach (var (what, refusal, again) in new (string, UpdateException, bool)[]
            {
                ("unreachable", new("no route", network: true), true), ("limited", new("limit", HttpStatusCode.Forbidden), true), ("too many", new("limit", HttpStatusCode.TooManyRequests), true),
                ("down", new("down", HttpStatusCode.BadGateway), true), ("not there", new("not found", HttpStatusCode.NotFound), false), ("not signed", new("not signed"), false),
            })
            {
                home = new(before); var asked = 0; settings = new();
                var mended = new ExtensionUpkeep(settings, () => { }, () => ++asked == 1 ? throw refusal : Task.FromResult(MiraWeb.RepositoryFor(now))) { Wait = _ => TimeSpan.FromMilliseconds(5) };
                await mended.FollowAsync(home.Open("alex"), now, home.Restart, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
                Assert(asked == (again ? 2 : 1) && (home.Served == now) == again, $"GitHub {what}: asked {asked} times, Jellyfin serves {home.Served}");
            }
            Assert(ExtensionUpkeep.Retry(0) == TimeSpan.FromMinutes(1) && ExtensionUpkeep.Retry(2) == TimeSpan.FromMinutes(5) && ExtensionUpkeep.Retry(9) == TimeSpan.FromMinutes(15), "The wait between two tries");
        });
    }
}
