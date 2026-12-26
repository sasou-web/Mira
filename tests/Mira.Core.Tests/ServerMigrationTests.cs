using System.Net;
using System.Net.Http;
using System.Text.Json;
using Mira.Core;
using static TestSupport;

/// <summary>« Move to another server » (ServerMigration): accounts carried, titles found again, what is sent for each.</summary>
internal static class ServerMigrationTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Déménager : comptes emportés (ni désactivés ni invités), titres retrouvés par identifiants puis par nom, n’ajoute que", () =>
        {
            var users = JsonDocument.Parse("""
                [{"Id":"a","Name":"Alex","Policy":{"IsAdministrator":true}},{"Id":"b","Name":"Sam","Policy":{"IsDisabled":true}},
                 {"Id":"c","Name":"Guest 4","Policy":{"IsHidden":true,"BlockedTags":["mira-guest"]}},{"Id":"d","Name":"Camille","Policy":{}}]
                """).RootElement;
            Assert(ServerMigration.Accounts(users).Select(x => x.Name).SequenceEqual(["Alex", "Camille"]), "Accounts");

            var from = new List<MediaItem>
            {
                new() { Id = "m1", Type = "Movie", Name = "Dune", ProductionYear = 2021, ProviderIds = new() { ["Tmdb"] = "438631" } },
                new() { Id = "m2", Type = "Movie", Name = "Akira", ProductionYear = 1988 },
                new() { Id = "m3", Type = "Movie", Name = "Brazil", ProductionYear = 1985, ProviderIds = new() { ["Imdb"] = "tt0088846" } },
                new() { Id = "s1", Type = "Series", Name = "Arcane", ProviderIds = new() { ["Tvdb"] = "371028" } },
                new() { Id = "e1", Type = "Episode", Name = "Welcome", SeriesId = "s1", SeriesName = "Arcane", ParentIndexNumber = 1, IndexNumber = 1 },
                new() { Id = "e2", Type = "Episode", Name = "Some", SeriesId = "s1", SeriesName = "Arcane", ParentIndexNumber = 1, IndexNumber = 2 },
            };
            var to = new List<MediaItem>
            {
                new() { Id = "M1", Type = "Movie", Name = "Dune: Part One", ProductionYear = 2021, ProviderIds = new() { ["Tmdb"] = "438631" } },
                new() { Id = "M2", Type = "Movie", Name = "AKIRA", ProductionYear = 1988 },
                new() { Id = "S1", Type = "Series", Name = "Arcane (2021)", ProviderIds = new() { ["Tvdb"] = "371028", ["Tmdb"] = "94605" } },
                new() { Id = "E1", Type = "Episode", Name = "Welcome", SeriesId = "S1", SeriesName = "Arcane (2021)", ParentIndexNumber = 1, IndexNumber = 1 },
            };
            var matches = ServerMigration.Match(from, to);
            Assert(matches["m1"] == ("M1", false) && matches["m2"] == ("M2", true) && matches["s1"] == ("S1", false) && matches["e1"] == ("E1", false), "Matches: " + string.Join(", ", matches));
            Assert(!matches.ContainsKey("m3") && !matches.ContainsKey("e2"), "Not there: nothing");

            var last = DateTimeOffset.Parse("2026-12-01T21:00:00Z");
            var watched = ServerMigration.Merge(new UserData { Played = true, PlayCount = 2, LastPlayedDate = last }, null);
            Assert(watched is not null && (bool)watched["Played"]! && (int)watched["PlayCount"]! == 2 && watched["LastPlayedDate"] is not null, "Watched carried");
            Assert(ServerMigration.Merge(new UserData { Played = true }, new UserData { Played = true }) is null, "Already watched there: nothing");
            Assert(ServerMigration.Merge(new UserData(), new UserData { Played = true, IsFavorite = true }) is null, "Only adds: nothing taken away");
            var resume = ServerMigration.Merge(new UserData { PlaybackPositionTicks = 500, LastPlayedDate = last }, new UserData { PlaybackPositionTicks = 100, LastPlayedDate = last.AddDays(-1) });
            Assert(resume is not null && (long)resume["PlaybackPositionTicks"]! == 500, "Newer resume point taken");
            Assert(ServerMigration.Merge(new UserData { PlaybackPositionTicks = 500, LastPlayedDate = last.AddDays(-2) }, new UserData { PlaybackPositionTicks = 100, LastPlayedDate = last }) is null, "Older one left");
            Assert(ServerMigration.Merge(new UserData { PlaybackPositionTicks = 500 }, new UserData { Played = true }) is null, "Watched there: no resume point");
            Assert(ServerMigration.Merge(new UserData { IsFavorite = true }, new UserData()) is { } favorite && (bool)favorite["IsFavorite"]! && favorite.Count == 1, "Favorite");

            Assert(ServerMigration.HandMade(new MediaItem { Type = "BoxSet", Name = "Soirées" }) && !ServerMigration.HandMade(new MediaItem { Type = "BoxSet", Name = "Dune - Saga", ProviderIds = new() { ["TmdbCollection"] = "726871" } }), "Hand-made collections only");
            var account = new MoveAccount("a", "Alex", null, [("m1", new UserData { Played = true }), ("m2", new UserData { PlaybackPositionTicks = 9, IsFavorite = true })]);
            Assert(account is { Watched: 1, Resume: 1, Favorites: 1 } && ServerMigration.Line(account).StartsWith("1 vus", StringComparison.Ordinal), "Counts: " + ServerMigration.Line(account));
            return Task.CompletedTask;
        });

        await Test("Déménager : coupé puis réessayé, le compte créé au premier essai est repris, et dit créé", async () =>
        {
            var there = new NewServer(titles: ["T1", "T2"]) { CutAfter = 1 };
            using var to = there.Client();
            var preview = Preview(new MoveAccount("a", "Alex", null, Seen("t1", "t2")), new MoveAccount("b", "Sam", null, Seen("t1", "t2")));
            await Throws<HttpRequestException>(() => ServerMigration.CarryAsync(to, preview));
            there.CutAfter = null;
            var result = await ServerMigration.CarryAsync(to, preview);
            Assert(result.Failed.Count == 0, "Refused: " + string.Join(", ", result.Failed));
            Assert(result.Created.SequenceEqual(["Alex", "Sam"]), "Made, and locked: " + string.Join(", ", result.Created));
            Assert(result.Accounts == 2 && there.Watched("Alex") == 2 && there.Watched("Sam") == 2, $"Carried: Alex {there.Watched("Alex")}, Sam {there.Watched("Sam")}");
        });

        await Test("Déménager : un nom vraiment refusé est dit, un compte ouvert là-bas entre-temps n’est pas dit créé", async () =>
        {
            var there = new NewServer(titles: ["T1"]) { Refused = "Camille" };
            there.Add("Sam", ["T1"]);
            using var to = there.Client();
            var result = await ServerMigration.CarryAsync(to, Preview(new MoveAccount("a", "Camille", null, Seen("t1")), new MoveAccount("b", "Sam", null, Seen("t1"))));
            Assert(result.Failed.SequenceEqual(["Camille"]) && result.Created.Count == 0, $"Refused {string.Join(", ", result.Failed)}, made {string.Join(", ", result.Created)}");
            Assert(there.Watched("Sam") == 1, "Sam carried");
        });

        await Test("Déménager : un titre que le compte ne voit pas là-bas est sauté et dit, le reste part", async () =>
        {
            var there = new NewServer(titles: ["T1", "T2", "T3"]);
            var zoe = there.Add("Zoé", ["T3"]); var alex = there.Add("Alex", ["T1", "T2", "T3"]);
            using var to = there.Client();
            var preview = Preview(new MoveAccount("z", "Zoé", zoe, Seen("t1", "t2", "t3")), new MoveAccount("a", "Alex", alex, Seen("t1", "t2")));
            var result = await ServerMigration.CarryAsync(to, preview);
            Assert(result.Accounts == 2 && result.Titles == 3 && there.Watched("Zoé") == 1 && there.Watched("Alex") == 2, $"{result.Accounts} accounts, {result.Titles} titles");
            Assert(result.Unseen is [("Zoé", 2)], "Left out, by account: " + string.Join(", ", result.Unseen));
            Assert(ServerMigration.UnseenLine(result, "NAS") is { } line && line.Contains("Zoé (2 titres)", StringComparison.Ordinal) && line.Contains("NAS", StringComparison.Ordinal), "Said");
            Assert(ServerMigration.UnseenLine(result with { Unseen = [] }, "NAS") is null, "Nothing to say");
        });
    }

    private static List<(string, UserData)> Seen(params string[] titles) => titles.Select(x => (x, new UserData { Played = true })).ToList();

    /// <summary>What goes: these accounts, each title « t1 » being « T1 » on the new server.</summary>
    private static MovePreview Preview(params MoveAccount[] accounts) =>
        new(accounts, [], accounts.SelectMany(x => x.Titles).Select(x => x.Id).Distinct().ToDictionary(x => x, x => (x.ToUpperInvariant(), false)), [], []);

    /// <summary>The new Jellyfin: its accounts with what each sees and has watched. A title an account does not see answers 404, as Jellyfin does.</summary>
    private sealed class NewServer(string[] titles)
    {
        private readonly Dictionary<string, (string Name, string[] Sees, HashSet<string> Watched)> _accounts = [];
        /// <summary>Titles taken before the network goes; null: it holds.</summary>
        public int? CutAfter { get; set; }
        public string? Refused { get; init; }
        public string Add(string name, string[] sees) { var id = "id-" + _accounts.Count; _accounts[id] = (name, sees, []); return id; }
        public int Watched(string name) => _accounts.Values.Single(x => x.Name == name).Watched.Count;
        public JellyfinClient Client() => new(new Connection("http://127.0.0.1:9/", "admin", "Admin", "", "d"), new Handler(async request =>
        {
            var path = request.RequestUri!.AbsolutePath; var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            if (path == "/Users") return JsonResponse(_accounts.Select(x => new { Id = x.Key, x.Value.Name, Policy = new { } }));
            if (path == "/Users/New")
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                var name = body.RootElement.GetProperty("name").GetString()!;
                return name == Refused || _accounts.Values.Any(x => x.Name == name) ? new HttpResponseMessage(HttpStatusCode.BadRequest) : JsonResponse(new { Id = Add(name, titles), Name = name });
            }
            var account = _accounts[query["userId"]!];
            if (path == "/Items") return JsonResponse(new { TotalRecordCount = account.Sees.Length, Items = account.Sees.Select(x => new { Id = x, Type = "Movie", Name = x, UserData = new { Played = account.Watched.Contains(x) } }) });
            var title = path.Split('/')[2];
            if (!account.Sees.Contains(title)) return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (CutAfter is { } left) { if (left == 0) throw new HttpRequestException("The network is gone"); CutAfter = left - 1; }
            account.Watched.Add(title);
            return JsonResponse(new { Played = true });
        }));
    }
}
