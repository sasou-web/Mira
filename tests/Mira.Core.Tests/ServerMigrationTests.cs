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
    }
}
