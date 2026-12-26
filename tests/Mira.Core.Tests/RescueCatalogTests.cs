using Mira.Core;
using Mira.Core.TorLink;
using static TestSupport;

/// <summary>The rescue catalog (RescueCatalog): what it keeps of each title, read back, and what a dead drive held.</summary>
internal static class RescueCatalogTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Catalogue de secours : films et épisodes avec leurs identifiants, leur qualité et le téléchargement d’origine, relu tel quel", () =>
        {
            MediaSource Source(string id, string path, int width, long size) => new() { Id = id, Path = path, Size = size, MediaStreams = [new() { Type = "Video", Width = width, Height = width * 9 / 16 }] };
            var dune = new MediaItem { Id = "m1", Name = "Dune", Type = "Movie", ProductionYear = 2021, ProviderIds = new() { ["Tmdb"] = "438631", ["Imdb"] = "tt1160419" }, MediaSources = [Source("m1", @"E:\Movies 4K\Dune (2021)\Dune (2021).mkv", 3840, 60_000_000_000)] };
            var sonic = new MediaItem { Id = "m2", Name = "Sonic 2", Type = "Movie", ProductionYear = 2022, Path = @"D:\Movies\Sonic 2 (2022)\Sonic 2 (2022).mkv" };
            var frieren = new MediaItem { Id = "e1", Name = "The Journey's End", Type = "Episode", SeriesId = "s1", SeriesName = "Frieren", ParentIndexNumber = 1, IndexNumber = 1, ProviderIds = new() { ["Tvdb"] = "9876" }, MediaSources = [Source("e1", @"D:\Anime\Frieren\Season 01\Frieren - S01E01.mkv", 1920, 1_400_000_000)] };
            var virtualEpisode = new MediaItem { Id = "e2", Name = "Coming", Type = "Episode", SeriesId = "s1", LocationType = "Virtual" };
            var series = new MediaItem { Id = "s1", Name = "Frieren", Type = "Series", ProviderIds = new() { ["Tmdb"] = "209867", ["Tvdb"] = "424536" } };
            var import = new TorLinkImportEntry { Id = "C12FE1C06BBA254A9DC9F519B335AA7C1367A88A", Name = "Frieren.S01E01.1080p.WEB", Source = "qbittorrent", Files = [new("Frieren.S01E01.1080p.WEB.mkv", @"D:\Anime\Frieren\Season 01\Frieren - S01E01.mkv", "episode")] };
            var catalog = RescueCatalog.Build("http://maison-pc:8096", DateTimeOffset.Parse("2026-12-04T22:00:00+01:00"), [dune, sonic, frieren, virtualEpisode], [series], [import]);
            Assert(catalog.Titles.Count == 3, "Virtual episode left out: " + catalog.Titles.Count);
            var movie = catalog.Titles.Single(x => x.Name == "Dune");
            Assert(movie is { Kind: "movie", Year: 2021, Tmdb: "438631", Imdb: "tt1160419", Size: 60_000_000_000, Hash: null } && movie.Quality == "4K", "Film: " + movie);
            Assert(catalog.Titles.Single(x => x.Name == "Sonic 2").Path.EndsWith("Sonic 2 (2022).mkv", StringComparison.Ordinal), "The title's path without its sources");
            var episode = catalog.Titles.Single(x => x.Kind == "episode");
            Assert(episode is { Series: "Frieren", Season: 1, Episode: 1, Tvdb: "9876", SeriesTmdb: "209867", SeriesTvdb: "424536", Quality: "1080p", Release: "Frieren.S01E01.1080p.WEB", Hash: "c12fe1c06bba254a9dc9f519b335aa7c1367a88a", Source: "qbittorrent" }, "Episode: " + episode);
            var text = RescueCatalog.Write(catalog);
            var back = RescueCatalog.Read(text);
            Assert(back is not null && back.Titles.SequenceEqual(catalog.Titles) && back.Server == catalog.Server && back.Saved == catalog.Saved, "Read back the same");
            Assert(!text.Contains("\"hash\": null", StringComparison.Ordinal) && text.Contains("\"tmdb\": \"438631\"", StringComparison.Ordinal), "Readable JSON, nulls left out");
            Assert(RescueCatalog.Read("{\"version\":2,\"titles\":[]}") is null && RescueCatalog.Read("not json") is null, "A newer or broken file isn't read");
            Assert(RescueCatalog.Summary(catalog).Length > 0 && RescueCatalog.Summary(new RescueCatalogFile()).Length > 0, "Summary");
            return Task.CompletedTask;
        });

        await Test("Catalogue de secours : ce que contenait un disque qui ne répond plus, par disque, le plus touché d’abord", () =>
        {
            Assert(RescueCatalog.Drive(@"E:\Movies\Dune.mkv") == @"E:\" && RescueCatalog.Drive(@"e:/x") == @"E:\" && RescueCatalog.Drive(@"\\NAS\media\Movies\Dune.mkv") == @"\\NAS\media\" && RescueCatalog.Drive("/mnt/media/x") == "", "Drives");
            var catalog = new RescueCatalogFile
            {
                Titles = [new() { Name = "Dune", Path = @"E:\Movies\Dune.mkv", Size = 10 }, new() { Name = "Akira", Path = @"E:\Movies\Akira.mkv", Size = 5 }, new() { Name = "Sonic 2", Path = @"D:\Movies\Sonic 2.mkv", Size = 3 }, new() { Name = "Arcane", Path = @"\\NAS\media\Arcane.mkv" }],
            };
            var lost = RescueCatalog.Lost(catalog, drive => drive == @"D:\");
            Assert(lost.Count == 2 && lost[0].Drive == @"E:\" && lost[0].Titles.Count == 2 && lost[0].Size == 15 && lost[1].Drive == @"\\NAS\media\", "Lost: " + string.Join(", ", lost.Select(x => $"{x.Drive} {x.Titles.Count}")));
            Assert(RescueCatalog.Lost(catalog, _ => true).Count == 0, "Every drive answers: nothing lost");
            return Task.CompletedTask;
        });
        await Test("Catalogue de secours : un disque monté dans un dossier, les titres revenus, l’ordre, la place et les dossiers déplacés", () =>
        {
            var media = @"C:\Users\Alex\Videos\MEDIAS\";
            var items = new MediaItem[]
            {
                new() { Id = "m1", Name = "Dune", Type = "Movie", ProductionYear = 2021, ProviderIds = new() { ["Tmdb"] = "438631" }, Path = media + @"FILMS\Dune (2021)\Dune.mkv", UserData = new() { Played = true } },
                new() { Id = "m2", Name = "Akira", Type = "Movie", ProductionYear = 1988, Path = media + @"FILMS\Akira (1988)\Akira.mkv", UserData = new() { IsFavorite = true } },
                new() { Id = "e1", Name = "Pilot", Type = "Episode", SeriesId = "s1", SeriesName = "Arcane", ParentIndexNumber = 1, IndexNumber = 1, Path = @"C:\Series\Arcane\S01E01.mkv" },
            };
            var series = new MediaItem { Id = "s1", Name = "Arcane", Type = "Series", ProviderIds = new() { ["Tvdb"] = "371028" } };
            RescueDrive? Volume(string folder) => folder.StartsWith(media.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? new(media, "WD Elements", 6_000_000_000_000) : new(@"C:\", "", 512_000_000_000);
            var catalog = RescueCatalog.Build("http://maison-pc:8096", DateTimeOffset.Now, items, [series], [], Volume);
            Assert(catalog.Drives.Count == 2 && RescueCatalog.RootOf(catalog, items[0].Path!) == media && RescueCatalog.RootOf(catalog, @"C:\Series\x.mkv") == @"C:\", "Drive mounted in a folder: " + string.Join(", ", catalog.Drives));
            Assert(catalog.DriveName(media) == @"WD Elements (C:\Users\Alex\Videos\MEDIAS)" && catalog.DriveName(@"C:\") == "C:", "Drive names");
            Assert(catalog.Titles.Single(x => x.Name == "Dune").Watched && catalog.Titles.Single(x => x.Name == "Akira").Favorite, "Watched and favorite kept");
            var lost = RescueCatalog.Lost(catalog, root => root == @"C:\");
            Assert(lost.Count == 1 && lost[0].Drive == media && lost[0].Titles.Count == 2, "Only the mounted drive is lost");

            var list = new RescueList { Drive = media, Destination = @"D:\", Titles = lost[0].Titles, Total = 2 };
            var again = new RescueCatalogFile { Drives = [new(@"D:\", "Seagate", 4_000_000_000_000)], Titles = [new() { Kind = "movie", Name = "Dune", Tmdb = "438631", Path = @"D:\FILMS\Dune (2021)\Dune.mkv" }, new() { Kind = "movie", Name = "Akira", Year = 1988, Path = media + @"FILMS\Akira (1988)\Akira.mkv" }] };
            var remaining = RescueCatalog.Remaining(list, again, root => root != media);
            Assert(remaining.Count == 1 && remaining[0].Name == "Akira", "Back by its id; still listed on the dead drive is not back");
            Assert(RescueCatalog.Back(new() { Kind = "episode", Series = "Arcane", SeriesTvdb = "371028", Season = 1, Episode = 1 }, new() { Titles = [new() { Kind = "episode", Name = "Pilot", Series = "Arcane (2021)", SeriesTvdb = "371028", Season = 1, Episode = 1, Path = @"D:\Arcane\1.mkv" }] }, _ => true), "Episode back by its series' id");
            Assert(!RescueCatalog.Back(new() { Kind = "episode", Series = "Arcane", Season = 1, Episode = 2 }, new() { Titles = [new() { Kind = "episode", Series = "Arcane", Season = 1, Episode = 1, Path = @"D:\a.mkv" }] }, _ => true), "Another episode isn't");

            RescueTitle T(string name, bool watched = false, bool favorite = false, long size = 10, string? series = null, int? episode = null) =>
                new() { Name = name, Watched = watched, Favorite = favorite, Size = size, Series = series, Season = series is null ? null : 1, Episode = episode };
            var titles = new[] { T("Zodiac", watched: true), T("Akira", favorite: true), T("Pilot 2", series: "Arcane", episode: 2), T("Pilot", series: "Arcane", episode: 1), T("Brazil") };
            Assert(string.Join(",", RescueCatalog.Sorted(titles, RescueCatalog.Order.Unwatched).Select(x => x.Name)) == "Akira,Pilot,Pilot 2,Brazil,Zodiac", "Unwatched first");
            Assert(RescueCatalog.Sorted(titles, RescueCatalog.Order.Favorites)[0].Name == "Akira" && RescueCatalog.Sorted(titles, RescueCatalog.Order.Name)[^1].Name == "Zodiac", "Favorites first, by name");
            Assert(RescueCatalog.Fitting(titles, 25) == 2 && RescueCatalog.Fitting(titles, 1000) == 5 && RescueCatalog.Fitting(titles, 0) == 0, "What fits");

            Assert(RescueCatalog.Moved(@"E:\Movies 4K", @"E:\", @"D:\") == @"D:\Movies 4K" && RescueCatalog.Moved(@"F:\Movies", @"E:\", @"D:\") == @"F:\Movies", "Moved folder");
            Assert(RescueCatalog.Moved(media + "FILMS", media, @"D:\MEDIAS") == @"D:\MEDIAS\FILMS" && RescueCatalog.Moved(media.TrimEnd('\\'), media, @"D:\MEDIAS") == @"D:\MEDIAS", "Moved from a mounted drive");
            Assert(RescueCatalog.Moved(@"C:\Users\Alex\Videos\MEDIAS2\X", media, @"D:\") == @"C:\Users\Alex\Videos\MEDIAS2\X", "A folder that only starts the same isn't on it");

            var rows = RescueCatalog.Rows([new() { Name = "Dune", Year = 2021, Quality = "4K", Size = 60L << 30 }, new() { Kind = "episode", Name = "Pilot", Series = "Arcane", Season = 1, Episode = 1, Size = 1L << 30 },
                new() { Kind = "episode", Name = "Two", Series = "Arcane", Season = 1, Episode = 2, Size = 1L << 30 }, new() { Kind = "episode", Name = "Other", Series = "Arcane", Season = 2, Episode = 1 }]);
            Assert(rows.Count == 3 && rows[0] is { Name: "Dune", Query: "Dune 2021", Detail: "2021 · 4K · 60 Go" } && rows[1] is { Name: "Arcane", Query: "Arcane S01", Count: 2, Detail: "Saison 1 · 2 épisodes · 2,0 Go" } && rows[2].Query == "Arcane S02",
                "Rows: " + string.Join(" | ", rows));
            var text = RescueCatalog.WriteList(list with { Label = "WD Elements", Started = DateTimeOffset.Parse("2026-12-05T10:00:00+01:00") });
            Assert(RescueCatalog.ReadList(text) is { Titles.Count: 2, Destination: @"D:\", Label: "WD Elements" } && RescueCatalog.ReadList("{") is null, "Rescue list read back");
            return Task.CompletedTask;
        });

        await Test("Disque perdu : le guide fermé en route attend un jour, sans autre disque le prochain lancement, débranché son retour", () =>
        {
            var now = DateTimeOffset.Parse("2026-12-22T20:00:00+01:00");
            var settings = new PlayerSettings(); var watch = new RescueWatch(); string[] lost = [@"E:\"];
            string? Asked(TimeSpan after) { now += after; watch.Seen(lost, settings, now); return watch.Due(lost, settings, now); }
            Assert(Asked(TimeSpan.Zero) is null && Asked(TimeSpan.FromMinutes(8)) is null, "Not at once: a drive may be slow to come back");
            Assert(Asked(TimeSpan.FromMinutes(2)) == @"E:\", "Asked after ten minutes");
            // « It's gone for good », then Cancel: it came back every two minutes.
            RescueWatch.AskLater(settings, now);
            Assert(Asked(TimeSpan.FromMinutes(2)) is null && Asked(TimeSpan.FromHours(23)) is null, "Not again the same day");
            Assert(Asked(TimeSpan.FromHours(1)) == @"E:\", "The next day");
            // No other drive: « open Mira again », as said.
            watch.NoOtherDrive(@"e:\");
            Assert(Asked(TimeSpan.FromMinutes(2)) is null && Asked(TimeSpan.FromDays(3)) is null, "Not while Mira stays open");
            watch = new();
            Assert(Asked(TimeSpan.Zero) is null && Asked(TimeSpan.FromMinutes(10)) == @"E:\", "Mira opened again");
            // Only unplugged: until it answered, then stopped again.
            settings.RescueUnplugged.Add(@"E:\");
            Assert(Asked(TimeSpan.FromDays(9)) is null, "Unplugged");
            lost = [];
            Assert(Asked(TimeSpan.FromMinutes(2)) is null && settings.RescueUnplugged.Count == 0, "Back: forgotten");
            lost = [@"E:\", @"F:\"];
            Assert(Asked(TimeSpan.Zero) is null && Asked(TimeSpan.FromMinutes(10)) == @"E:\", "Stopped again");
            watch.NoOtherDrive(@"E:\");
            Assert(Asked(TimeSpan.FromMinutes(2)) == @"F:\", "Another drive is still asked about");
            return Task.CompletedTask;
        });
        await Test("Disque perdu et remplacé : plus jamais redemandé, ses films morts hors du catalogue ; débranché, le catalogue suit les autres", () =>
        {
            const string media = @"C:\MEDIAS\";
            MediaItem Film(string name, string path) => new() { Id = name, Name = name, Type = "Movie", ProviderIds = new() { ["Tmdb"] = name }, Path = path };
            // Jellyfin goes on listing the titles of a library folder that is gone (12.4, 2026-12-25).
            var items = new List<MediaItem> { Film("Alpha", @"E:\Movies\Alpha.mkv"), Film("Bravo", @"E:\Movies\Bravo.mkv"), Film("Dune", @"D:\Movies\Dune.mkv"), Film("Akira", media + "Akira.mkv") };
            string[] silent = [@"E:\"]; bool Answers(string root) => !silent.Contains(root);
            // A drive mounted in a folder: once dead, its folder is the system drive's.
            RescueDrive Volume(string folder) => folder.StartsWith(@"C:\MEDIAS", StringComparison.Ordinal) && Answers(media) ? new(media, "WD Elements", 0) : new(folder[..3], "", 0);
            RescueCatalogFile Listed() => RescueCatalog.Build("http://maison-pc:8096", DateTimeOffset.Now, items, [], [], Volume);
            string Names(RescueCatalogFile x) => string.Join(",", x.Titles.Select(t => t.Name).Order(StringComparer.Ordinal));
            var settings = new PlayerSettings();
            silent = []; var catalog = Listed(); silent = [@"E:\"];
            Assert(RescueWatch.Lost(catalog, null, settings, Answers).Single().Drive == @"E:\", "Lost");
            // Only unplugged, for months: what is added on the others goes into the catalog, what it held stays there.
            settings.RescueUnplugged.Add(@"E:\");
            items.RemoveAll(x => x.Name is "Alpha" or "Bravo"); items.Add(Film("Heat", @"D:\Movies\Heat.mkv"));
            var followed = RescueCatalog.Kept(catalog, Listed(), RescueWatch.Lost(catalog, null, settings, Answers).Select(x => x.Drive), settings.RescueGone);
            Assert(Names(followed) == "Akira,Alpha,Bravo,Dune,Heat" && RescueWatch.Lost(followed, null, settings, Answers).Single() is { Drive: @"E:\", Titles.Count: 2 }, "Unplugged: " + Names(followed));
            silent = [@"E:\", media];
            followed = RescueCatalog.Kept(followed, Listed(), RescueWatch.Lost(followed, null, settings, Answers).Select(x => x.Drive), settings.RescueGone);
            Assert(Names(followed) == "Akira,Alpha,Bravo,Dune,Heat" && followed.DriveName(media).StartsWith("WD Elements", StringComparison.Ordinal)
                && RescueWatch.Lost(followed, null, settings, Answers).Select(x => x.Drive).Order(StringComparer.Ordinal).SequenceEqual([media, @"E:\"]), "A mounted drive dies too: " + Names(followed) + " " + string.Join(",", followed.Drives));
            // Gone for good: its titles came back on F, Jellyfin still lists the dead ones; the list is done, or forgotten.
            silent = [@"E:\"];
            items = [Film("Alpha", @"E:\Movies\Alpha.mkv"), Film("Bravo", @"E:\Movies\Bravo.mkv"), Film("Alpha", @"F:\Movies\Alpha.mkv"), Film("Dune", @"D:\Movies\Dune.mkv")];
            RescueWatch.Gone(settings, @"E:\"); RescueWatch.Gone(settings, @"e:\");
            Assert(settings.RescueGone.Count == 1 && settings.RescueUnplugged.Count == 0, "Said gone, once");
            Assert(RescueWatch.Lost(catalog, null, settings, Answers).Count == 0, "Never asked about again");
            var after = RescueCatalog.Kept(catalog, Listed(), [], settings.RescueGone);
            Assert(after.Titles.Select(x => x.Path).SequenceEqual([@"D:\Movies\Dune.mkv", @"F:\Movies\Alpha.mkv"]), "The dead titles are no longer catalogued: " + string.Join(", ", after.Titles.Select(x => x.Path)));
            Assert(!RescueWatch.Answered(settings, Answers) && settings.RescueGone.Count == 1, "Still silent");
            // The same letter one day, for a new drive: as any drive.
            silent = [];
            Assert(RescueWatch.Answered(settings, Answers) && settings.RescueGone.Count == 0 && !RescueWatch.Answered(settings, Answers), "It answers: a drive like the others");
            return Task.CompletedTask;
        });
    }
}
