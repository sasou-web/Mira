using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Core.Updates;
using Mira.Desktop.Services;
using static TestSupport;

/// <summary>TorLink: release names, files of a .torrent, history and library folders. Free of WPF: also run outside Windows.</summary>
internal static class TorLinkTests
{
    /// <summary>The files of nyaa's 1234625, « Danganronpa » (ogsas, 2026-12-31): paths and sizes as the torrent gives them.</summary>
    internal static List<(string Path, long Size)> DanganronpaPack()
    {
        double[] first = [197.8, 290.8, 167.1, 264.1, 274.2, 332.3, 431.5, 311.1, 248.3, 276.9, 352.5, 229.6, 285.9];
        double[] third = [209.7, 226.1, 188.4, 209.1, 203.0, 160.9, 226.9, 199.9, 178.5, 170.9, 110.7, 184.7, 212.1, 192.8, 110.3, 147.9, 160.2, 183.2, 136.5, 187.6, 198.3, 184.5, 169.5, 137.9];
        const string One = "Danganronpa/Danganronpa - 1 - Kibō no gakuen to zetsubō no kōkōsei - The Animation/", Animation = "[zza] Danganronpa - Kibo no gakuen to zetsubo no kokosei - The Animation - ";
        const string Three = "Danganronpa/Danganronpa - 3 - Ji Endo obu Kibōgamine Gakuen/", End = "/[zza] Danganronpa - Ji Endo obu Kibogamine Gakuen - ", Tail = " [1080p.x265].mkv";
        var files = new List<(string Path, double Size)> { (One + "OPED/" + Animation + "ED" + Tail, 60), (One + "OPED/" + Animation + "OP" + Tail, 50) };
        files.AddRange(first.Select((size, i) => ($"{One}{Animation}{i + 1:00}{Tail}", size))); files.Add((One + "folder.jpg", 0.3));
        foreach (var (arc, from, to) in new[] { ("Arc 1 - Futur", 1, 12), ("Arc 2 - Despair", 13, 23), ("Arc 3 - Hope", 24, 24) })
        {
            var folder = Three + "Danganronpa 3 - " + arc;
            files.AddRange(Enumerable.Range(from, to - from + 1).Select(n => ($"{folder}{End}{n:00}{Tail}", third[n - 1])));
            if (to < 24) files.AddRange([($"{folder}{End}{arc[8..]} - ED{Tail}", 40), ($"{folder}{End}{arc[8..]} - OP{Tail}", 30)]);
            files.Add((folder + "/folder.jpg", 0.3));
        }
        files.AddRange([("Danganronpa/Danganronpa - OVA - Komaeda Nagito to Sekai no Hakaisha/[zza] Super Danganronpa 2.5 OVA - Komaeda Nagito to Sekai no Hakaisha" + Tail, 148.2),
            ("Danganronpa/Danganronpa - OVA - Komaeda Nagito to Sekai no Hakaisha/cover.jpg", 0.6), ("Danganronpa/folder.jpg", 0.1)]);
        return files.Select(x => (x.Path, (long)(x.Size * 1048576))).ToList();
    }

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        var testRoot = run.Root;
        await Test("TorLink : Node.js installé par Mira depuis le zip officiel vérifié, TorLink figé et installé par npm sans scripts", async () =>
        {
            // A zip shaped like nodejs.org's: one top folder, node.exe, npm, corepack and scripts Mira leaves out.
            byte[] Zip(Action<System.IO.Compression.ZipArchive> fill)
            {
                using var memory = new MemoryStream();
                using (var zip = new System.IO.Compression.ZipArchive(memory, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true)) fill(zip);
                return memory.ToArray();
            }
            void Entry(System.IO.Compression.ZipArchive zip, string name, string text) { using var writer = new StreamWriter(zip.CreateEntry(name).Open()); writer.Write(text); }
            var good = Zip(zip =>
            {
                foreach (var (name, text) in new[] { ("node.exe", "faux node"), ("LICENSE", "MIT"), ("node_modules/npm/bin/npm-cli.js", "// npm"), ("node_modules/npm/package.json", "{}"),
                    ("node_modules/corepack/package.json", "{}"), ("npm.cmd", "@echo off"), ("install_tools.bat", "@echo off") })
                    Entry(zip, "node-v24.0.0-win-x64/" + name, text);
            });
            string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            NodePackage Package(byte[] bytes) => new("24.0.0", new("https://nodejs.example.test/dist/v24.0.0/node-v24.0.0-win-x64.zip"), bytes.Length, Sha(bytes));
            var served = good; var requests = 0;
            var handler = new Handler(_ => { Interlocked.Increment(ref requests); return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(served) }); });
            var profile = Path.Combine(testRoot, "node-profile");
            var node = await NodeInstaller.InstallAsync(profile, Package(good), handler);
            Assert(node == NodeInstaller.Executable(profile) && File.ReadAllText(node) == "faux node" && File.Exists(NodeInstaller.NpmCli(profile)) && NodeInstaller.IsInstalled(profile, Package(good)), "Node.js not installed");
            var kept = Directory.EnumerateFiles(NodeInstaller.Folder(profile), "*", SearchOption.AllDirectories).Select(x => Path.GetRelativePath(NodeInstaller.Folder(profile), x).Replace('\\', '/')).Order().ToArray();
            Assert(kept.SequenceEqual(new[] { "LICENSE", "node.exe", "node_modules/npm/bin/npm-cli.js", "node_modules/npm/package.json", "SOURCE.txt", "version.txt" }.Order()), "Unexpected files: " + string.Join(", ", kept));
            await NodeInstaller.InstallAsync(profile, Package(good), handler);
            Assert(requests == 1 && !Directory.EnumerateFileSystemEntries(profile).Any(x => x.EndsWith(".partial")), "Installed Node.js downloaded again, or a partial file left");
            async Task Refused(string folder, NodePackage package, byte[] bytes, string expected)
            {
                served = bytes; var target = Path.Combine(testRoot, folder);
                try { await NodeInstaller.InstallAsync(target, package, handler); throw new Exception("Installed: " + folder); }
                catch (InstallException ex) { Assert(ex.Message.Contains(expected), $"{folder}: {ex.Message}"); }
                Assert(!File.Exists(NodeInstaller.Executable(target)) && !Directory.Exists(NodeInstaller.NextFolder(target) + ".partial") && !Directory.Exists(NodeInstaller.NextFolder(target)), folder + " left Node.js behind");
            }
            var altered = good.ToArray(); altered[^30] ^= 0xFF;
            await Refused("node-altered", Package(good), altered, "ne correspond pas à la version vérifiée");
            var escape = Zip(zip => { Entry(zip, "node-v24.0.0-win-x64/node.exe", "x"); Entry(zip, "node-v24.0.0-win-x64/node_modules/npm/../../../../evil.txt", "x"); Entry(zip, "node-v24.0.0-win-x64/node_modules/npm/bin/npm-cli.js", "x"); });
            await Refused("node-escape", Package(escape), escape, "chemin inattendu");
            Assert(!File.Exists(Path.Combine(testRoot, "evil.txt")), "A file was written outside Node.js's folder");
            var empty = Zip(zip => Entry(zip, "autre/README.md", "x"));
            await Refused("node-empty", Package(empty), empty, "ne contient pas Node.js");
            Assert(NodeInstaller.MajorVersion("24.21.0") == 24 && NodeInstaller.MajorVersion("v22.15.0") == 22 && NodeInstaller.MajorVersion("") is null && NodeInstaller.MajorVersion(null) is null, "Node.js major version");
            var current = NodePackage.Current;
            Assert(current.Url.Host == "nodejs.org" && current.Url.Scheme == "https" && current.ArchiveName.EndsWith("-win-x64.zip") && current.Root == $"node-v{current.Version}-win-x64/"
                && current.Sha256.Length == 64 && current.Size > 20_000_000 && NodeInstaller.MajorVersion(current.Version) >= NodeInstaller.MinimumMajor, "Pinned Node.js");
            // TorLink: the tree of the lock shipped in Mira, into the folder being prepared, without install scripts.
            var arguments = Mira.Core.TorLink.TorLinkPackage.NpmArguments(@"C:\Mira\data\node\node_modules\npm\bin\npm-cli.js", @"C:\Mira\data\torlink-next.partial");
            Assert(arguments[0].EndsWith("npm-cli.js") && arguments[1] == "ci" && arguments.Contains("--omit=dev")
                && arguments.Contains("--ignore-scripts") && arguments[arguments.ToList().IndexOf("--prefix") + 1] == @"C:\Mira\data\torlink-next.partial", "npm arguments: " + string.Join(" ", arguments));
            Assert(System.Text.RegularExpressions.Regex.IsMatch(Mira.Core.TorLink.TorLinkPackage.Current.Version, @"^\d+\.\d+\.\d+$"), "TorLink version is not exact");
            var problems = new[]
            {
                Mira.Core.TorLink.TorLinkPackage.NpmProblem("npm error code ENOTFOUND\nnpm error syscall getaddrinfo\nnpm error A complete log of this run can be found in: C:\\x.log\n"),
                Mira.Core.TorLink.TorLinkPackage.NpmProblem("npm ERR! code E404\nnpm ERR! 404 Not Found - GET https://registry.npmjs.org/torlnk\n"),
                Mira.Core.TorLink.TorLinkPackage.NpmProblem("quelque chose\nune dernière ligne\n"),
                Mira.Core.TorLink.TorLinkPackage.NpmProblem(""),
            };
            Assert(problems[0] == "ENOTFOUND · syscall getaddrinfo" && problems[1] == "E404 · 404 Not Found - GET https://registry.npmjs.org/torlnk" && problems[2] == "une dernière ligne" && problems[3] is null,
                "npm problems: " + string.Join(" | ", problems));
        });
        await Test("TorLink : titres, années et épisodes lus dans des noms de sortie réels", () =>
        {
            void Movie(string name, string title, int? year) { var (t, y) = ReleaseName.Movie(name); Assert(t == title && y == year, $"Film mal lu : {name} → {t} ({y})"); }
            Movie("Helter Skelter (2012) [1080p] [BluRay] [5.1] [YTS.MX]", "Helter Skelter", 2012);
            Movie("L'argent.1983.Criterion.1080p.BluRay.x265.HEVC.FLAC-SARTRE", "L'argent", 1983);
            Movie("Torrenting.org   -   Beau.Travail.1999.iNTERNAL.BDRip.x264-MANiC", "Beau Travail", 1999);
            Movie("www.Torrenting.com - The Doom Generation 1995 UHD BluRay 1080p DDP 5 1 SDR x265-SM737", "The Doom Generation", 1995);
            Movie("2001.A.Space.Odyssey.1968.2160p.UHD.BluRay.x265-GROUP", "2001 A Space Odyssey", 1968);
            Movie("1917 (2019) [1080p] [WEBRip]", "1917", 2019);
            Movie("Call.Me.By.Your.Name.2017.1080p", "Call Me By Your Name", 2017);
            Movie("Kite.1998.DVDRip.x264", "Kite", 1998);
            // A picture's size is no year (« Sintel 2010 (1920) » in the library, a real torrent, 2026-12-27), a codec stuck to one is no size.
            foreach (var size in new[] { "Sintel.2010.1920x1080.H264", "Sintel (2010) 1920 x 816", "Sintel (2010) [1920×1080]", "Sintel_2010_1998x1080p", "Sintel.2010.1920x1080x264" }) Movie(size, "Sintel", 2010);
            Movie("Sintel.1920x1080.H264", "Sintel", null);
            Movie("Movie.2012x264", "Movie", 2012); Movie("Movie.2012.x265.1080p", "Movie", 2012); Movie("1917.2019.1920x800.BluRay", "1917", 2019); Movie("1920 (2020) 1920x1080", "1920", 2020);
            Assert(ReleaseName.Show("Some Show - 01 1920x1080") == ("Some Show", null) && ReleaseName.Episode("Some Show - 01 1920x1080.mkv", true) is { Season: 1, Episode: 1, Absolute: true } && ReleaseName.Episode("Show 12x105.mkv", false)?.Label == "S12E105"
                && ReleaseName.Episode("Show.1x05.1280x720.mkv", false)?.Label == "S01E05" && ReleaseName.AlternateTitles("[Group] Show - 01 (1920x1080 HEVC)").Count == 0, "Episodes beside a picture's size");
            var jojo = "JoJos.Bizarre.Adventure.S06E02.The.Sheriffs.Request.to.Mountain.Tim.1080p.NF.WEB-DL.DUAL.AAC2.0.H.264.MSubs-ToonsHub.mkv";
            Assert(ReleaseName.Show(jojo).Title == "JoJos Bizarre Adventure" && ReleaseName.Episode(jojo, false)?.Label == "S06E02", "SxxEyy episode misread");
            Assert(ReleaseName.Show("Doctor.Who.2005.S13E01.1080p") == ("Doctor Who", 2005), "Series year lost");
            Assert(ReleaseName.Episode("Show.Name.2019.S02E10E11.1080p.WEB.h264-GRP", false)?.Label == "S02E10-E11", "Double episode lost");
            var pack = "[Marin] My Dress-Up Darling - S01 [PROPER BD 1080p HEVC FLAC] [Dual-Audio]";
            Assert(ReleaseName.Show(pack) == ("My Dress-Up Darling", null) && ReleaseName.Season(pack) == 1, "Season pack misread");
            Assert(ReleaseName.Episode("[SubsPlease] Sousou no Frieren S2 - 05 (1080p) [ABCD1234].mkv", true) is { Season: 2, Episode: 5, Absolute: false }, "Fansub season and number misread");
            Assert(ReleaseName.Episode("[Group] Show - 07 [1080p].mkv", true) is { Season: 1, Episode: 7, Absolute: true }, "Absolute anime number misread");
            Assert(ReleaseName.Episode("Some.Film.2010.1080p.BluRay", false) is null && ReleaseName.Episode("[YTS] Film - 2014 [1080p]", true) is null, "A film or a year read as an episode");
            Assert(ReleaseName.Season("Show.S01-S03.Complete.1080p") is null, "A multi-season pack was given one season");
            return Task.CompletedTask;
        });
        await Test("TorLink : le batch d'un anime (« (01-28) ») rejoint sa série au lieu d'en faire une seconde", () =>
        {
            // The episodes of a batch in parentheses stayed in the title: « Sousou no Frieren 01-28 », a second series in
            // Jellyfin 12.1 beside « Sousou no Frieren » (two folders, two series).
            foreach (var (name, title) in new[]
            {
                ("[SubsPlease] Sousou no Frieren (01-28) (1080p) [Batch]", "Sousou no Frieren"), ("[DB] Cowboy Bebop (01-26) [Dual Audio 10bit 1080p][HEVC-x265]", "Cowboy Bebop"),
                ("[SubsPlease] One Piece (1071-1085) (1080p) [Batch]", "One Piece"), ("[Anime Time] Naruto Shippuden (001-500) [Dual Audio][1080p]", "Naruto Shippuden"),
                ("[Group] Show (01 ~ 12) [1080p]", "Show"), ("9-1-1.S07E05.1080p.WEB.h264-ETHEL", "9-1-1"), ("[Erai-raws] Shingeki no Kyojin - The Final Season - 01 ~ 16 [1080p]", "Shingeki no Kyojin - The Final Season"),
            })
                Assert(ReleaseName.Show(name) == (title, null), $"{name} → {ReleaseName.Show(name)}");
            // A range of years is not a batch: unchanged.
            Assert(ReleaseName.Readable("The Matrix Trilogy (1999-2003) 1080p", out _) == "The Matrix Trilogy 1999-2003 1080p", "Years");
            var dir = Path.Combine(testRoot, "torlink-batch"); var anime = Path.Combine(dir, "ANIME");
            Directory.CreateDirectory(Path.Combine(anime, "Sousou no Frieren", "Season 01"));
            const string Batch = "[SubsPlease] Sousou no Frieren (01-28) (1080p) [Batch]";
            SourceFile Episode(int number) => new(Path.Combine(dir, "downloads", $"{Batch}/[SubsPlease] Sousou no Frieren - {number:00} (1080p) [ABCD12{number:00}].mkv"), $"{Batch}/[SubsPlease] Sousou no Frieren - {number:00} (1080p) [ABCD12{number:00}].mkv", 1_400_000_000);
            var plan = MediaPlanner.Plan(Batch, "subsplease", [Episode(1), Episode(2)], new MediaLibraries(null, null, anime));
            Assert(plan.Kind == MediaKind.Anime && plan.Title == "Sousou no Frieren · 2 épisodes" && string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(anime, x.Destination).Replace('\\', '/')))
                == "Sousou no Frieren/Season 01/Sousou no Frieren - S01E01.mkv | Sousou no Frieren/Season 01/Sousou no Frieren - S01E02.mkv", "Batch: " + string.Join(" | ", plan.Operations.Select(x => x.Destination)));
            return Task.CompletedTask;
        });
        await Test("TorLink : une duologie « Part 1 », « Part 2 » rangée en deux films, les parties d'un même film (cd1, cd2) ensemble", () =>
        {
            // Two films numbered as parts in their own title (the Deathly Hallows, Mockingjay, Breaking Dawn) became one film of
            // two parts named after the torrent: Jellyfin 12.1 lists that folder as one title (PartCount 2), both films one
            // after the other under the length of the first.
            var dir = Path.Combine(testRoot, "torlink-parts"); var films = Path.Combine(dir, "FILMS");
            var libraries = new MediaLibraries(films, null, null);
            SourceFile File(string path, long size) => new(Path.Combine(dir, "downloads", path), path, size);
            string Targets(ImportPlan plan) => string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(films, x.Destination).Replace('\\', '/')));
            const string Hallows = "Harry.Potter.and.the.Deathly.Hallows.Part.1.and.2.2010-2011.1080p.BluRay.x264";
            var duology = MediaPlanner.Plan(Hallows, "x1337", [File($"{Hallows}/Harry.Potter.and.the.Deathly.Hallows.Part.1.2010.1080p.BluRay.x264.mkv", 9_000_000_000),
                File($"{Hallows}/Harry.Potter.and.the.Deathly.Hallows.Part.2.2011.1080p.BluRay.x264.mkv", 8_500_000_000), File($"{Hallows}/Harry.Potter.and.the.Deathly.Hallows.Part.2.2011.1080p.BluRay.x264.en.srt", 90_000)], libraries);
            Assert(duology.Title == "2 films" && Targets(duology) == "Harry Potter and the Deathly Hallows Part 1 (2010)/Harry Potter and the Deathly Hallows Part 1 (2010).mkv"
                + " | Harry Potter and the Deathly Hallows Part 2 (2011)/Harry Potter and the Deathly Hallows Part 2 (2011).mkv"
                + " | Harry Potter and the Deathly Hallows Part 2 (2011)/Harry Potter and the Deathly Hallows Part 2 (2011).en.srt", "Deathly Hallows: " + Targets(duology));
            var dawn = MediaPlanner.Plan("Twilight.Breaking.Dawn.Duology.1080p", "tpb", [File("Twilight.Breaking.Dawn.Part.1.2011.1080p.mkv", 2_000_000_000), File("Twilight.Breaking.Dawn.Part.2.2012.1080p.mkv", 2_100_000_000)], libraries);
            Assert(Targets(dawn) == "Twilight Breaking Dawn Part 2 (2012)/Twilight Breaking Dawn Part 2 (2012).mkv | Twilight Breaking Dawn Part 1 (2011)/Twilight Breaking Dawn Part 1 (2011).mkv", "Breaking Dawn: " + Targets(dawn));
            // The parts of one film stay one film, as Jellyfin stacks them: « CD1 » after the year, uneven parts, no year at all.
            const string Rip = "Some.Movie.2010.DVDRip.XviD-GRP";
            var cds = MediaPlanner.Plan(Rip, "tpb", [File($"{Rip}/{Rip}.CD1.avi", 700_000_000), File($"{Rip}/{Rip}.CD2.avi", 300_000_000)], libraries);
            Assert(Targets(cds) == "Some Movie (2010)/Some Movie (2010) - part1.avi | Some Movie (2010)/Some Movie (2010) - part2.avi", "CD1, CD2: " + Targets(cds));
            // Their subtitles follow each part (B7-O1): under the film's own name, Jellyfin gave them to neither.
            var subbed = MediaPlanner.Plan(Rip, "tpb", [File($"{Rip}/{Rip}.CD1.avi", 700_000_000), File($"{Rip}/{Rip}.CD2.avi", 690_000_000), File($"{Rip}/{Rip}.CD1.en.srt", 50_000), File($"{Rip}/{Rip}.CD2.en.srt", 50_000)], libraries);
            Assert(Targets(subbed).EndsWith(" | Some Movie (2010)/Some Movie (2010) - part1.en.srt | Some Movie (2010)/Some Movie (2010) - part2.en.srt", StringComparison.Ordinal), "Subtitles of CD1, CD2: " + Targets(subbed));
            var bare = MediaPlanner.Plan("Old.Film.DVDRip", null, [File("Old.Film.DVDRip/Old.Film.DVDRip.part2.avi", 690_000_000), File("Old.Film.DVDRip/Old.Film.DVDRip.part1.avi", 700_000_000)], libraries);
            Assert(Targets(bare) == "Old Film/Old Film - part1.avi | Old Film/Old Film - part2.avi", "Without a year: " + Targets(bare));
            var spaced = MediaPlanner.Plan("Film (2019) [1080p]", null, [File("Film (2019) [1080p]/Film (2019) - cd1.mkv", 4_000_000_000), File("Film (2019) [1080p]/Film (2019) - cd2.mkv", 3_000_000_000)], libraries);
            Assert(Targets(spaced) == "Film (2019)/Film (2019) - part1.mkv | Film (2019)/Film (2019) - part2.mkv", "cd1, cd2: " + Targets(spaced));
            return Task.CompletedTask;
        });
        await Test("TorLink : une collection de films (« Complete Collection », « Intégrale ») rangée en films, une saison aux fichiers « 01 - Titre » en épisodes", () =>
        {
            // Both were placed as a series whose every video went to its Extras folder: on Jellyfin 12.1, a series without
            // seasons or episodes, the films missing from Films and the episodes from the series, only bonus videos of it.
            var dir = Path.Combine(testRoot, "torlink-packs"); var films = Path.Combine(dir, "FILMS"); var series = Path.Combine(dir, "SERIES");
            var libraries = new MediaLibraries(films, series, null);
            SourceFile File(string path, long size) => new(Path.Combine(dir, "downloads", path), path, size);
            string Targets(ImportPlan plan) => string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(plan.LibraryRoot!, x.Destination).Replace('\\', '/')));
            const string Potter = "Harry.Potter.Complete.Collection.1080p.BluRay.x264";
            var potter = MediaPlanner.Plan(Potter, "x1337", [File($"{Potter}/Harry.Potter.and.the.Philosophers.Stone.2001.1080p.BluRay.x264.mkv", 9_000_000_000),
                File($"{Potter}/Harry.Potter.and.the.Chamber.of.Secrets.2002.1080p.BluRay.x264.mkv", 9_500_000_000), File($"{Potter}/Harry.Potter.and.the.Chamber.of.Secrets.2002.1080p.BluRay.x264.en.srt", 90_000)], libraries);
            Assert(potter.Kind == MediaKind.Movie && potter.Title == "2 films" && Targets(potter) == "Harry Potter and the Chamber of Secrets (2002)/Harry Potter and the Chamber of Secrets (2002).mkv"
                + " | Harry Potter and the Philosophers Stone (2001)/Harry Potter and the Philosophers Stone (2001).mkv"
                + " | Harry Potter and the Chamber of Secrets (2002)/Harry Potter and the Chamber of Secrets (2002).en.srt", "Complete Collection: " + Targets(potter));
            const string Indiana = "Indiana Jones Integrale 1981-2008 MULTi 1080p";
            var indiana = MediaPlanner.Plan(Indiana, "x1337", [File($"{Indiana}/Les Aventuriers de l'arche perdue (1981).mkv", 8_000_000_000), File($"{Indiana}/Indiana Jones et le Temple maudit (1984).mkv", 8_200_000_000)], libraries);
            Assert(indiana.Kind == MediaKind.Movie && Targets(indiana) == "Indiana Jones et le Temple maudit (1984)/Indiana Jones et le Temple maudit (1984).mkv | Les Aventuriers de l'arche perdue (1981)/Les Aventuriers de l'arche perdue (1981).mkv", "Intégrale: " + Targets(indiana));
            var saga = MediaPlanner.Plan("Star.Wars.Complete.Saga.1080p", "x1337", [File("Star.Wars.Complete.Saga.1080p/Star.Wars.Episode.IV.A.New.Hope.1977.1080p.mkv", 8_000_000_000),
                File("Star.Wars.Complete.Saga.1080p/Star.Wars.Episode.V.The.Empire.Strikes.Back.1980.1080p.mkv", 8_200_000_000)], libraries);
            Assert(saga.Kind == MediaKind.Movie && saga.Title == "2 films", "Complete Saga: " + Targets(saga));
            // A pack of every episode stays a show, its episodes numbered « Show - 01 ».
            var note = MediaPlanner.Plan("Death.Note.Complete.Series.1080p", "x1337-tv", [File("Death.Note.Complete.Series.1080p/Death Note - 01.mkv", 700_000_000), File("Death.Note.Complete.Series.1080p/Death Note - 02.mkv", 700_000_000)], libraries);
            Assert(note.Kind == MediaKind.Series && Targets(note) == "Death Note/Season 01/Death Note - S01E01.mkv | Death Note/Season 01/Death Note - S01E02.mkv", "Complete Series: " + Targets(note));

            // A season's files named by their number first, with or without a season folder.
            string Season(string torrent, params string[] names) => Targets(MediaPlanner.Plan(torrent, "x1337-tv", names.Select(n => File($"{torrent}/{n}", n.EndsWith(".srt") ? 50_000 : 700_000_000)).ToList(), libraries));
            Assert(Season("The.Office.US.S03.1080p.WEB-DL", "01 - Gay Witch Hunt.mkv", "02 - The Convention.mkv", "01 - Gay Witch Hunt.en.srt")
                == "The Office US/Season 03/The Office US - S03E01.mkv | The Office US/Season 03/The Office US - S03E02.mkv | The Office US/Season 03/The Office US - S03E01.en.srt", "« 01 - Title »");
            Assert(Season("Les.Simpson.Saison.1.FRENCH", "01. Noel mortel.avi", "E02 - Bart le genie.avi") == "Les Simpson/Season 01/Les Simpson - S01E01.avi | Les Simpson/Season 01/Les Simpson - S01E02.avi", "« 01. Title », « E02 - Title »");
            Assert(Season("The.Office.US.Complete", "Season 3/01 - Gay Witch Hunt.mkv", "Season 4/01 - Fun Run.mkv", "The.Office.US.S05.1080p/The Office - 01.mkv")
                == "The Office US/Season 03/The Office US - S03E01.mkv | The Office US/Season 04/The Office US - S04E01.mkv | The Office US/Season 05/The Office US - S05E01.mkv", "Season folders: " + Season("The.Office.US.Complete", "Season 3/01 - Gay Witch Hunt.mkv", "Season 4/01 - Fun Run.mkv", "The.Office.US.S05.1080p/The Office - 01.mkv"));
            Assert(Season("30.Rock.S01.1080p", "30 Rock 01 Pilot.mkv", "30 Rock 02 The Aftermath.mkv") == "30 Rock/Season 01/30 Rock - S01E01.mkv | 30 Rock/Season 01/30 Rock - S01E02.mkv", "« Show 01 Title »");
            // The digits of the show's title are no number: unnumbered files still go to Extras.
            Assert(Season("30.Rock.S01.1080p", "30 Rock - Pilot.mkv", "30 Rock - The Aftermath.mkv") == "30 Rock/Extras/30 Rock - Pilot.mkv | 30 Rock/Extras/30 Rock - The Aftermath.mkv", "« 30 Rock - Title »");
            // A season's subtitles in a folder per episode, as RARBG put them: the number of « 2_English » is the stream's, not
            // the episode's (they were never placed before).
            const string Web = "Show.Name.S01.1080p.WEB.H264-GRP";
            Assert(Season(Web, "Show.Name.S01E01.1080p.WEB.H264-GRP.mkv", "Show.Name.S01E02.1080p.WEB.H264-GRP.mkv", "Subs/Show.Name.S01E01.1080p.WEB.H264-GRP/2_English.srt",
                    "Subs/Show.Name.S01E01.1080p.WEB.H264-GRP/3_French.srt", "Subs/Show.Name.S01E02.1080p.WEB.H264-GRP/2_English.srt")
                == "Show Name/Season 01/Show Name - S01E01.mkv | Show Name/Season 01/Show Name - S01E02.mkv | Show Name/Season 01/Show Name - S01E01.en.srt"
                + " | Show Name/Season 01/Show Name - S01E01.fr.srt | Show Name/Season 01/Show Name - S01E02.en.srt", "Subtitles in a folder per episode");
            return Task.CompletedTask;
        });
        await Test("TorLink : « Second Season - 01 » rangé en saison 2 (Haikyuu!!), ses bonus dans Extras", () =>
        {
            var dir = Path.Combine(testRoot, "torlink-second-season"); var anime = Path.Combine(dir, "ANIME");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), anime);
            SourceFile File(string path, long size = 2_100_000_000) => new(Path.Combine(dir, "downloads", path), path, size);
            const string Pack = "[sam] Haikyuu!! Second Season [BD 1080p FLAC]";
            List<SourceFile> files = [.. Enumerable.Range(1, 25).Select(n => File($"{Pack}/[sam] Haikyuu!! Second Season - {n:00} [BD 1080p FLAC] [0B27365{n % 10}].mkv")),
                File($"{Pack}/Extras/[sam] Haikyuu!! Second Season - NCOP1 [BD 1080p FLAC] [11111111].mkv", 200_000_000),
                File($"{Pack}/Extras/[sam] Haikyuu!! Second Season - NCED1 [BD 1080p FLAC] [22222222].mkv", 200_000_000)];
            var plan = MediaPlanner.Plan(Pack, null, files, libraries);
            string Target(ImportOperation x) => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/');
            var targets = string.Join(" | ", plan.Operations.Select(Target));
            Assert(plan.Kind == MediaKind.Anime && plan.Operations.Count == 27, targets);
            foreach (var expected in new[] { "ANIME/Haikyuu!!/Season 02/Haikyuu!! - S02E01.mkv", "ANIME/Haikyuu!!/Season 02/Haikyuu!! - S02E25.mkv", "ANIME/Haikyuu!!/Extras/Haikyuu!! S2 - NCOP01.mkv", "ANIME/Haikyuu!!/Extras/Haikyuu!! S2 - NCED01.mkv" })
                Assert(plan.Operations.Any(x => Target(x) == expected), $"Missing {expected}: {targets}");
            // Seasons 1, 3 and 4 already in « SERIES/Haikyu!! » (one u): season 2 joins them.
            Directory.CreateDirectory(Path.Combine(dir, "SERIES", "Haikyu!!", "Season 01"));
            var joined = MediaPlanner.Plan(Pack, null, files, libraries);
            Assert(joined.Operations.Any(x => Target(x) == "SERIES/Haikyu!!/Season 02/Haikyu!! - S02E01.mkv"), "Joined: " + string.Join(" | ", joined.Operations.Take(3).Select(Target)));
            Assert(MediaPlanner.FindFolder(Path.Combine(dir, "SERIES"), "Haikyuu!!", null) is null && MediaPlanner.FindFolder(Path.Combine(dir, "SERIES"), "Haikyuu!!", null, loose: true) == "Haikyu!!", "Loose only when asked");
            const string Third = "Haikyu S03 MULTi 1080p WEB x264 AAC -Tsundere-Raws (CR)";
            var third = MediaPlanner.Plan(Third, null, [File($"{Third}/Haikyu S03E01 MULTi 1080p WEB x264 AAC -Tsundere-Raws (CR).mkv", 1_500_000_000)], libraries);
            Assert(third.Operations.Any(x => Target(x) == "SERIES/Haikyu!!/Season 03/Haikyu!! - S03E01.mkv"), "Third: " + string.Join(" | ", third.Operations.Select(Target)));
            Assert(ReleaseName.Season("Show Third Season") == 3 && ReleaseName.Season("Show 2nd Season") == 2 && ReleaseName.Show("Haikyuu!! Second Season - 01").Title == "Haikyuu!!", "Ordinal seasons");
            return Task.CompletedTask;
        });
        await Test("TorLink : un pack de franchise (un dossier par série, des films parmi elles) rangé titre par titre, jamais en un film", () =>
        {
            // « Monogatari Series » (2026-11-15): one film « Monogatari Series » in Films, its three Kizumonogatari films as
            // versions of it and its hundred episodes as extras: nothing Jellyfin could identify.
            var dir = Path.Combine(testRoot, "torlink-franchise"); var films = Path.Combine(dir, "FILMS"); var anime = Path.Combine(dir, "ANIME");
            var libraries = new MediaLibraries(films, Path.Combine(dir, "SERIES"), anime);
            SourceFile File(string path, long size) => new(Path.Combine(dir, "downloads", path), path, size);
            const string Pack = "Monogatari Series";
            var plan = MediaPlanner.Plan(Pack, null, [
                File($"{Pack}/01. Bakemonogatari/Bakemonogatari 01 - Hitagi Crab, Part 1.mkv", 1_500_000_000),
                File($"{Pack}/01. Bakemonogatari/Bakemonogatari 02 - Hitagi Crab, Part 2.mkv", 1_500_000_000),
                File($"{Pack}/01. Bakemonogatari/Bakemonogatari 02 - Hitagi Crab, Part 2.en.ass", 60_000),
                File($"{Pack}/02. Nisemonogatari/Nisemonogatari 01 - Karen Bee, Part 1.mkv", 1_400_000_000),
                File($"{Pack}/04. Monogatari Series Second Season/Monogatari Series Second Season 01 - Tsubasa Tiger, Part 1.mkv", 1_400_000_000),
                File($"{Pack}/07. Kizumonogatari/Kizumonogatari I - Tekketsu-hen.mkv", 6_400_000_000),
                File($"{Pack}/07. Kizumonogatari/Kizumonogatari II - Nekketsu-hen.mkv", 7_300_000_000),
                File($"{Pack}/07. Kizumonogatari/Kizumonogatari III - Reiketsu-hen.mkv", 7_500_000_000)], libraries);
            string Target(ImportOperation x) => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/');
            var targets = string.Join(" | ", plan.Operations.Select(Target));
            Assert(plan.Problem is null && plan.Kind == MediaKind.Anime && plan.LibraryRoot == anime && plan.Roots.Contains(films), "Libraries: " + plan.Kind + " " + plan.LibraryRoot);
            foreach (var expected in new[] {
                "ANIME/Bakemonogatari/Season 01/Bakemonogatari - S01E01.mkv", "ANIME/Bakemonogatari/Season 01/Bakemonogatari - S01E02.mkv", "ANIME/Bakemonogatari/Season 01/Bakemonogatari - S01E02.en.ass",
                "ANIME/Nisemonogatari/Season 01/Nisemonogatari - S01E01.mkv",
                "ANIME/Monogatari Series Second Season/Season 01/Monogatari Series Second Season - S01E01.mkv",
                "FILMS/Kizumonogatari I - Tekketsu-hen/Kizumonogatari I - Tekketsu-hen.mkv", "FILMS/Kizumonogatari II - Nekketsu-hen/Kizumonogatari II - Nekketsu-hen.mkv" })
                Assert(plan.Operations.Any(x => Target(x) == expected), $"Missing {expected}: {targets}");
            Assert(plan.Operations.Count == 8 && plan.Operations.All(x => x.RelativePath.StartsWith(Pack + "/", StringComparison.Ordinal)), "Every file once, named as the torrent names it: " + targets);
            Assert(plan.Title == "Monogatari Series · 3 séries, 3 films", "Title: " + plan.Title);
            // A season pack keeps its folders as seasons of one show.
            var office = MediaPlanner.Plan("The.Office.US.Complete", "x1337-tv", [File("The.Office.US.Complete/The.Office.US.S01.1080p/The Office - 01.mkv", 700_000_000),
                File("The.Office.US.Complete/The.Office.US.S02.1080p/The Office - 01.mkv", 700_000_000)], libraries);
            Assert(office.Operations.All(x => x.Destination.Contains("The Office US")) && office.OtherRoots is null, "Season pack: " + string.Join(" | ", office.Operations.Select(Target)));
            return Task.CompletedTask;
        });
        await Test("TorLink : un pack de franchise aux chemins de Windows (« \\ ») rangé titre par titre, les bonus d'un titre jamais pris pour un épisode ni un film", () =>
        {
            // Hunt of 2026-12-24 (B7-2): the pack was cut into its folders at « / » only, and Windows writes « \ »: there, never a
            // franchise, one film « Monogatari Series » in three versions, the episodes its extras.
            var dir = Path.Combine(testRoot, "torlink-franchise-windows");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            foreach (var separator in new[] { '/', '\\' })
            {
                SourceFile File(string path, long size) => new(Path.Combine(dir, "downloads", path), path.Replace('/', separator), size);
                string Targets(ImportPlan plan) => string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/')).Order(StringComparer.Ordinal));
                var pack = MediaPlanner.Plan("Monogatari Series", null, [
                    File("Monogatari Series/01. Bakemonogatari/Bakemonogatari 01 - Hitagi Crab, Part 1.mkv", 1_500_000_000),
                    File("Monogatari Series/01. Bakemonogatari/Bakemonogatari 02 - Hitagi Crab, Part 2.mkv", 1_500_000_000),
                    File("Monogatari Series/01. Bakemonogatari/Extras/Bakemonogatari 03 - Commentary.mkv", 300_000_000),
                    File("Monogatari Series/02. Nisemonogatari/Nisemonogatari 01 - Karen Bee, Part 1.mkv", 1_400_000_000),
                    File("Monogatari Series/07. Kizumonogatari/Kizumonogatari I - Tekketsu-hen.mkv", 6_400_000_000),
                    File("Monogatari Series/07. Kizumonogatari/Kizumonogatari II - Nekketsu-hen.mkv", 7_300_000_000),
                    File("Monogatari Series/07. Kizumonogatari/Extras/Making of.mkv", 6_000_000_000)], libraries);
                Assert(Targets(pack) == "ANIME/Bakemonogatari/Extras/Bakemonogatari 03 - Commentary.mkv | ANIME/Bakemonogatari/Season 01/Bakemonogatari - S01E01.mkv | ANIME/Bakemonogatari/Season 01/Bakemonogatari - S01E02.mkv"
                    + " | ANIME/Nisemonogatari/Season 01/Nisemonogatari - S01E01.mkv | FILMS/Kizumonogatari I - Tekketsu-hen/Kizumonogatari I - Tekketsu-hen.mkv | FILMS/Kizumonogatari II - Nekketsu-hen/Kizumonogatari II - Nekketsu-hen.mkv",
                    $"« {separator} »: {Targets(pack)}");
                Assert(pack.Operations.All(x => x.RelativePath.StartsWith("Monogatari Series" + separator, StringComparison.Ordinal)), "Each file named as the torrent names it");
                // Two shows numbered SxxEyy, a folder each: one show, the second's episodes left out as duplicates of the first's.
                var shows = MediaPlanner.Plan("Star Wars Collection", null, [
                    File("Star Wars Collection/01. The Mandalorian/The.Mandalorian.S01E01.1080p.mkv", 3_000_000_000), File("Star Wars Collection/02. Andor/Andor.S01E01.1080p.mkv", 3_000_000_000)], libraries);
                Assert(Targets(shows) == "SERIES/Andor/Season 01/Andor - S01E01.mkv | SERIES/The Mandalorian/Season 01/The Mandalorian - S01E01.mkv", $"« {separator} »: {Targets(shows)}");
            }
            // The same folders whoever writes the path: the window of a pasted link reads « / » (B7-3).
            foreach (var separator in new[] { "/", "\\" })
                Assert(ReleaseName.InExtrasFolder(string.Join(separator, "Show S02", "Featurettes", "03 - Costumes.mkv")) && ReleaseName.InSpecialsFolder(string.Join(separator, "Show", "Specials", "01.mkv"))
                    && !ReleaseName.InExtrasFolder(string.Join(separator, "Extras", "01.mkv")) && ReleaseName.IsSample(string.Join(separator, "Film", "Sample", "film.mkv")) && !ReleaseName.IsSample(string.Join(separator, "Sample This 2012", "film.mkv")), $"Folders cut at « {separator} »");
            var link = MagnetLinks.Read("Show S02 1080p", [new(0, "Show S02 1080p/Show S02E02.mkv", 2_000_000_000), new(1, "Show S02 1080p/Featurettes/03 - Costumes.mkv", 200_000_000)]);
            Assert(link.Episodes.Count == 1 && link.Episodes[0] is { Season: 2, Number: 2 }, "A featurette offered as an episode: " + string.Join(", ", link.Episodes.Select(x => x.Key)));
            return Task.CompletedTask;
        });
        await Test("TorLink : une collection de films aux tailles inégales, chacun rangé en film, jamais annoncé comme un bonus", () =>
        {
            // Hunt of 2026-12-24 (B7-6): a film under half the size of the largest was « 1 bonus non attribué »; with a single
            // large one, « Kill Bill Collection » became one film, its second volume among its extras.
            var dir = Path.Combine(testRoot, "torlink-uneven"); var films = Path.Combine(dir, "FILMS");
            var libraries = new MediaLibraries(films, Path.Combine(dir, "SERIES"), null);
            SourceFile File(string path, double gb) => new(Path.Combine(dir, "downloads", path), path, (long)(gb * 1_000_000_000));
            string Targets(ImportPlan plan) => plan.Kind + ": " + string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(plan.LibraryRoot!, x.Destination).Replace('\\', '/')).Order(StringComparer.Ordinal));
            string Alone(params string[] titles) => "Movie: " + string.Join(" | ", titles.Select(t => $"{t}/{t}.mkv").Order(StringComparer.Ordinal));
            (string, double)[] alien = [("Alien.1979.1080p.BluRay.mkv", 12), ("Aliens.1986.1080p.BluRay.mkv", 14), ("Alien.3.1992.1080p.BluRay.mkv", 6), ("Alien.Resurrection.1997.1080p.BluRay.mkv", 5.5)];
            string[] four = ["Alien (1979)", "Aliens (1986)", "Alien 3 (1992)", "Alien Resurrection (1997)"];
            foreach (var hint in new MediaKind?[] { null, MediaKind.Movie })
            {
                var quadrilogy = MediaPlanner.Plan("Alien Quadrilogy 1080p", null, [.. alien.Select(x => File("Alien Quadrilogy 1080p/" + x.Item1, x.Item2)), File("Alien Quadrilogy 1080p/Making of Alien (2003).mkv", 1),
                    File("Alien Quadrilogy 1080p/Extras/Alien Legacy (1999).mkv", 1), File("Alien Quadrilogy 1080p/Alien.3.1992.Assembly.Cut.Featurette.mkv", .5)], libraries, hint: hint);
                Assert(Targets(quadrilogy) == Alone(four) && quadrilogy.Notes.Contains("3 bonus non attribués laissés dans tes téléchargements"), $"{hint}: {Targets(quadrilogy)} {string.Join(", ", quadrilogy.Notes)}");
                var bill = MediaPlanner.Plan("Kill Bill Collection 1080p", null, [File("Kill Bill Collection 1080p/Kill.Bill.Vol.1.2003.mkv", 20), File("Kill Bill Collection 1080p/Kill.Bill.Vol.2.2004.mkv", 8)], libraries, hint: hint);
                Assert(Targets(bill) == Alone("Kill Bill Vol 1 (2003)", "Kill Bill Vol 2 (2004)"), $"{hint}: {Targets(bill)}");
                var complete = MediaPlanner.Plan("Kill Bill Complete Collection 1080p", null, [File("KB/Kill.Bill.Vol.1.2003.mkv", 20), File("KB/Kill.Bill.Vol.2.2004.mkv", 8)], libraries, hint: hint);
                Assert(Targets(complete) == Alone("Kill Bill Vol 1 (2003)", "Kill Bill Vol 2 (2004)"), $"Complete, {hint}: {Targets(complete)}");
            }
            // Each film in its own folder, as Windows writes the path too.
            foreach (var separator in new[] { '/', '\\' })
            {
                var folders = MediaPlanner.Plan("Alien Quadrilogy 1080p", null, alien.Select(x => File($"Alien Quadrilogy 1080p/{x.Item1[..^4]}/{x.Item1}", x.Item2)).Select(f => f with { RelativePath = f.RelativePath.Replace('/', separator) }).ToList(), libraries);
                Assert(Targets(folders) == Alone(four), $"A folder each, « {separator} »: {Targets(folders)}");
            }
            // The window of a pasted link announces, and downloads, the four of them.
            var link = MagnetLinks.Read("Alien Quadrilogy 1080p", [.. alien.Select((x, i) => new LinkFile(i, "Alien Quadrilogy 1080p/" + x.Item1, (long)(x.Item2 * 1_000_000_000)))]);
            Assert(link.FilmCount == 4 && link.Films.SequenceEqual([0, 1, 2, 3]), $"Pasted link: {link.FilmCount} films, files {string.Join(",", link.Films)}");
            // One film and its bonus, even with a year of its own: still one film.
            var one = MediaPlanner.Plan("Inception.2010.1080p.BluRay", null, [File("Inception.2010.1080p.BluRay/Inception.2010.1080p.BluRay.mkv", 12), File("Inception.2010.1080p.BluRay/Dreams Cinema of the Subconscious (2010).mkv", 1)], libraries);
            Assert(Targets(one) == "Movie: Inception (2010)/Extras/Dreams Cinema of the Subconscious (2010).mkv | Inception (2010)/Inception (2010).mkv", "One film: " + Targets(one));
            return Task.CompletedTask;
        });
        await Test("TorLink : une série dont ni le nom ni les dossiers ne disent la saison, aux fichiers « 01 », « S05 » ou « 01 - Titre », rangée en série", () =>
        {
            // The Dell, 2026-12-27: archive.org's « SherlockHolmes1954-55 », five episodes named « S05 » to « S24 », became one film,
            // « SherlockHolmes (1954) », and four versions of it.
            var dir = Path.Combine(testRoot, "torlink-numbers-alone");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            string Plan(string name, params string[] files) => Asked(name, null, null, files);
            string Lasting(int minutes, string name, params string[] files) => Asked(name, null, minutes, files);
            string Asked(string name, MediaKind? hint, int? minutes, params string[] files) => string.Join(" | ", MediaPlanner.Plan(name, null, files.Select(x => new SourceFile(Path.Combine(dir, "downloads", x), x, 180_000_000)).ToList(), libraries, hint: hint, lasts: _ => minutes is { } m ? TimeSpan.FromMinutes(m) : null)
                .Operations.Select(x => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/')));
            string Show(string title, params int[] episodes) => string.Join(" | ", episodes.Select(e => $"SERIES/{title}/Season 01/{title} - S01E{e:00}.mkv"));
            void Same(string got, string expected) => Assert(got == expected, $"{got}\nexpected: {expected}");
            Same(Plan("SherlockHolmes1954-55", [.. new[] { 5, 9, 14, 20, 24 }.Select(e => $"SherlockHolmes1954-55/S{e:00}.mkv")]), Show("SherlockHolmes1954-55", 5, 9, 14, 20, 24));
            Same(Plan("My Show", "My Show/01.mkv", "My Show/02.mkv", "My Show/03.mkv"), Show("My Show", 1, 2, 3));
            Same(Plan("My Show", "My Show/E01.mkv", "My Show/E02.mkv"), Show("My Show", 1, 2));
            Same(Plan("My Show", "My Show/1.mkv", "My Show/2.mkv"), Show("My Show", 1, 2));
            Same(Plan("My Show", "My Show/01 1080p BluRay x264-GRP.mkv", "My Show/02 1080p BluRay x264-GRP.mkv"), Show("My Show", 1, 2));
            // With a title, or after the show's, a number is a film's as often: how long they last tells (under an hour), or who asked for a show.
            foreach (var files in new string[][] { ["My Show/01 - The Start.mkv", "My Show/02 - The Rest.mkv"], ["My Show/01_TheStart.mkv", "My Show/02_TheRest.mkv"], ["My Show/My Show 01.mkv", "My Show/My Show 02 1080p.mkv"], ["My Show/My Show 01 1080p BluRay x264-GRP.mkv", "My Show/My Show 02 1080p BluRay x264-GRP.mkv"] })
            {
                Same(Lasting(24, "My Show", files), Show("My Show", 1, 2));
                Same(Asked("My Show", MediaKind.Series, null, files), Show("My Show", 1, 2));
                Assert(!Lasting(100, "My Show", files).Contains("SERIES/") && !Plan("My Show", files).Contains("SERIES/"), "As long as films, or nothing known of it");
            }
            // Some don't say how long they last: the others tell.
            var said = MediaPlanner.Plan("My Show", null, [.. Enumerable.Range(1, 4).Select(e => new SourceFile($"/dl/0{e} - Part.mkv", $"My Show/0{e} - {"ABCD"[e - 1]} Day.mkv", 1000))], libraries, lasts: x => x.Path.Contains("03") ? TimeSpan.FromMinutes(26) : null);
            Assert(said.Kind == MediaKind.Series && said.Operations.Count == 4, $"{said.Kind}, {said.Operations.Count}");
            // « Complete »: a show already, all of its episodes among its extras.
            Same(Plan("My Show Complete", "My Show/01.mkv", "My Show/02.mkv"), Show("My Show", 1, 2));
            // The same episode twice, in two files: placed once.
            Same(Plan("My Show", "My Show/01.mkv", "My Show/02.mkv", "My Show/02.mp4").Split(" | ")[..2] is var twice ? string.Join(" | ", twice) : "", Show("My Show", 1, 2));
            // What is no episode's number: films with their years, a pack that says several films, a number of the title, one film's
            // versions, one file alone; nor what was found among films.
            void Film(string name, MediaKind? hint, params string[] files) { var got = Asked(name, hint, 110, files); Assert(got.StartsWith("FILMS/", StringComparison.Ordinal) && !got.Contains("SERIES/"), $"{name}: {got}"); }
            Film("Alien", null, "Alien/01 - Alien (1979).mkv", "Alien/02 - Aliens (1986).mkv");
            Film("Alien Collection", null, "Alien/01 - Alien.mkv", "Alien/02 - Aliens.mkv");
            Film("Jump Street 1080p", null, "x/21 Jump Street 1080p.mkv", "x/22 Jump Street 1080p.mkv");
            Film("Toy Story", null, "x/Toy Story 1.mkv", "x/Toy Story 2.mkv", "x/Toy Story 3.mkv");
            Film("Star Wars", null, "x/1 - A New Hope.mkv", "x/2 - The Empire Strikes Back.mkv");
            Film("12 Angry Men", null, "x/12 Angry Men 1080p.mkv", "x/12 Angry Men 720p.mkv");
            Film("Star Wars", null, "x/Star Wars 01 The Phantom Menace.mkv", "x/Star Wars 02 Attack of the Clones.mkv");
            Film("Le Seigneur des Anneaux", null, "x/01 - La Communaute de l'anneau.mkv", "x/02 - Les Deux Tours.mkv", "x/03 - Le Retour du roi.mkv");
            Film("Rocky", null, "x/01 - Rocky.mkv", "x/02 - Rocky II.mkv", "x/03 - Rocky III.mkv");
            Film("Rocky", null, "x/Rocky 01 1080p.mkv", "x/Rocky 02 1080p.mkv");
            Film("Best films", null, "x/12 Angry Men.mkv", "x/21 Grams.mkv", "x/28 Days Later.mkv");
            Film("My Film", null, "My Film/01.mkv");
            Film("My Films", MediaKind.Movie, "x/01.mkv", "x/02.mkv");
            return Task.CompletedTask;
        });
        await Test("TorLink : une série aux épisodes « E01 » sans saison, « 01of11 » ou « Part 1 » rangée en série, jamais en un film à versions", () =>
        {
            // Hunt of 2026-12-24 (B7-4): Korean broadcasts, older documentaries and miniseries, found among shows, went to Films:
            // « Crash Landing on You (2019) », « - version 2 », « - version 3 ».
            var dir = Path.Combine(testRoot, "torlink-unseasoned");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            string Targets(ImportPlan plan) => string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/')));
            ImportPlan Plan(string name, MediaKind? hint, params string[] files) => MediaPlanner.Plan(name, null, files.Select(x => new SourceFile(Path.Combine(dir, "downloads", x), x, x.EndsWith(".srt") ? 50_000 : 1_500_000_000)).ToList(), libraries, hint: hint);
            string Show(string title, params string[] episodes) => string.Join(" | ", episodes.Select(e => $"SERIES/{title}/Season {e[1..3]}/{title} - {e}"));
            const string Crash = "Crash.Landing.on.You.2019.1080p.WEB-DL.AAC.H264";
            foreach (var hint in new MediaKind?[] { null, MediaKind.Series })
            {
                var crash = Plan(Crash, hint, $"{Crash}/Crash.Landing.on.You.E01.1080p.WEB-DL.mkv", $"{Crash}/Crash.Landing.on.You.E02.1080p.WEB-DL.mkv", $"{Crash}/Crash.Landing.on.You.E03-E04.1080p.WEB-DL.mkv", $"{Crash}/Crash.Landing.on.You.E02.1080p.WEB-DL.ko.srt");
                Assert(Targets(crash) == Show("Crash Landing on You (2019)", "S01E01.mkv", "S01E02.mkv", "S01E03-E04.mkv", "S01E02.ko.srt"), $"E01, {hint}: {Targets(crash)}");
                var tears = Plan("Queen.of.Tears.E05.240323.1080p-NEXT.mkv", hint, "Queen.of.Tears.E05.240323.1080p-NEXT.mkv");
                Assert(Targets(tears) == Show("Queen of Tears", "S01E05.mkv"), $"Alone, {hint}: {Targets(tears)}");
                var earth = Plan("Planet.Earth.2006.1080p.BluRay", hint, "Planet.Earth.2006/Planet.Earth.2006.01of11.From.Pole.to.Pole.1080p.mkv", "Planet.Earth.2006/Planet.Earth.2006.02of11.Mountains.1080p.mkv");
                Assert(Targets(earth) == Show("Planet Earth (2006)", "S01E01.mkv", "S01E02.mkv"), $"01of11, {hint}: {Targets(earth)}");
            }
            // « Part 1 »: an episode only when the search says a show, or the pack its season; never two films, nor one in two files.
            string[] manager = ["The.Night.Manager.2016/The.Night.Manager.2016.Part.1.720p.mkv", "The.Night.Manager.2016/The.Night.Manager.2016.Part.2.720p.mkv", "The.Night.Manager.2016/The.Night.Manager.2016.Part.2.720p.en.srt"];
            Assert(Targets(Plan("The.Night.Manager.2016.720p", MediaKind.Series, manager)) == Show("The Night Manager (2016)", "S01E01.mkv", "S01E02.mkv", "S01E02.en.srt"), "Part 1: " + Targets(Plan("The.Night.Manager.2016.720p", MediaKind.Series, manager)));
            Assert(Targets(Plan("The.Night.Manager.2016.Part.1.720p.mkv", MediaKind.Series, "The.Night.Manager.2016.Part.1.720p.mkv")) == Show("The Night Manager (2016)", "S01E01.mkv"), "Part 1 alone: " + Targets(Plan("The.Night.Manager.2016.Part.1.720p.mkv", MediaKind.Series, "The.Night.Manager.2016.Part.1.720p.mkv")));
            Assert(Targets(Plan("The.Night.Manager.S01.720p", null, manager)) == Show("The Night Manager", "S01E01.mkv", "S01E02.mkv", "S01E02.en.srt"), "Part 1 of a season: " + Targets(Plan("The.Night.Manager.S01.720p", null, manager)));
            Assert(Plan("The.Night.Manager.2016.720p", null, manager).Kind == MediaKind.Movie && Plan("The.Night.Manager.2016.720p", MediaKind.Movie, manager).Kind == MediaKind.Movie, "Parts, nothing said: a film as before");
            foreach (var hint in new MediaKind?[] { null, MediaKind.Series, MediaKind.Movie })
            {
                var hallows = Plan("Harry Potter Deathly Hallows 1080p", hint, "HP/Harry.Potter.and.the.Deathly.Hallows.Part.1.2010.mkv", "HP/Harry.Potter.and.the.Deathly.Hallows.Part.2.2011.mkv");
                Assert(hallows.Kind == MediaKind.Movie && hallows.Title == "2 films", $"Two films in parts, {hint}: {Targets(hallows)}");
                var dune = Plan("Dune.Part.2.2024.1080p.mkv", hint, "Dune.Part.2.2024.1080p.mkv");
                Assert(dune.Kind == MediaKind.Movie, $"One film, its part in its title, {hint}: {Targets(dune)}");
                var half = Plan("Show S04 Part 2 1080p.mkv", hint, "Show S04 Part 2 1080p.mkv");
                Assert(!Targets(half).Contains("S04E02"), $"Half a season, {hint}: {Targets(half)}");
                var movie = Plan("Show The Movie - Infinity Castle Part 1 1080p.mkv", hint, "Show The Movie - Infinity Castle Part 1 1080p.mkv");
                Assert(movie.Kind == MediaKind.Movie, $"One film without a year, {hint}: {Targets(movie)}");
                var disc = Plan("Old.Film.1950.DVDRip", hint, "Old.Film.1950.DVDRip/Old.Film.1950.CD1.avi", "Old.Film.1950.DVDRip/Old.Film.1950.CD2.avi");
                Assert(disc.Kind == MediaKind.Movie, $"CD1, CD2, {hint}: {Targets(disc)}");
            }
            // An old rip in two files, not found among shows: a film.
            Assert(Plan("Old.Film.1950.DVDRip", null, "Old.Film.1950.DVDRip/Old.Film.1950.1of2.avi", "Old.Film.1950.DVDRip/Old.Film.1950.2of2.avi").Kind == MediaKind.Movie, "1of2");
            // Several files found among shows, numbered as nothing Mira reads: in Shows, where they are looked for; an anime film and its bonus stay a film.
            Assert(Plan("Some.Documentary.DVDRip", MediaKind.Series, "Some.Documentary.DVDRip/The Beginning.avi", "Some.Documentary.DVDRip/The End.avi").Kind == MediaKind.Series, "Unnumbered, among shows");
            Assert(Plan("[Group] Some Film (BD 1080p)", MediaKind.Anime, "[Group] Some Film (BD 1080p)/[Group] Some Film.mkv", "[Group] Some Film (BD 1080p)/[Group] Some Film Menu.mkv").Kind == MediaKind.Movie, "Unnumbered, among anime");
            Assert(ReleaseName.Episode("WALL-E 2008 1080p", true) is null && ReleaseName.Episode("Area E51 2019 1080p", false) is null && ReleaseName.Episode("Film Part 1 of 4 1080p", true) is null
                && ReleaseName.Show("Show.E05.1080p") == ("Show", null) && ReleaseName.Episode("Show.S02E05.1080p", true) is { Season: 2, Episode: 5 }, "Names read as before");
            return Task.CompletedTask;
        });
        await Test("TorLink : un pack qui numérote une seule série d'un dossier à l'autre (ordre des romans de Monogatari) rangé en une série à saisons", () =>
        {
            // matheousse's « Monogatari Series Intégrale v3 » (2026-11-18): one folder per title, but episodes numbered as
            // TheTVDB's « Book Order » of one show (S01 Bakemonogatari, S03 Nisemonogatari…), for Jellyfin's alternate order.
            // Placed as a franchise, each title became a show of its own with a lone « Season 03 ».
            var dir = Path.Combine(testRoot, "torlink-book-order");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            SourceFile F(string path) => new(Path.Combine(dir, "downloads", path), path, 1_400_000_000);
            const string Root = "[matheousse] Monogatari Series Intégrale VOSTFR v3 (BD 1080p Opus)";
            string Target(ImportOperation x) => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/');
            foreach (var files in new List<SourceFile>[] {
                [F($"{Root}/01. Bakemonogatari/[matheousse] Monogatari Series - S01E01 (BD 1080p).mkv"), F($"{Root}/01. Bakemonogatari/[matheousse] Monogatari Series - S01E02 (BD 1080p).mkv"),
                 F($"{Root}/03. Nisemonogatari/[matheousse] Monogatari Series - S03E01 (BD 1080p).mkv"), F($"{Root}/03. Nisemonogatari/[matheousse] Monogatari Series - S03E02 (BD 1080p).mkv")],
                [F($"{Root}/Bakemonogatari/Bakemonogatari - S01E01.mkv"), F($"{Root}/Bakemonogatari/Bakemonogatari - S01E02.mkv"),
                 F($"{Root}/Nisemonogatari/Nisemonogatari - S03E01.mkv"), F($"{Root}/Nisemonogatari/Nisemonogatari - S03E02.mkv")] })
            {
                var plan = MediaPlanner.Plan(Root + " (Bakemonogatari, Nisemonogatari)", null, files, libraries);
                var targets = string.Join(" | ", plan.Operations.Select(Target));
                foreach (var expected in new[] { "ANIME/Monogatari Series/Season 01/Monogatari Series - S01E02.mkv", "ANIME/Monogatari Series/Season 03/Monogatari Series - S03E01.mkv" })
                    Assert(plan.Operations.Any(x => Target(x) == expected), $"Missing {expected}: {targets}");
                Assert(plan.Operations.Count == 4 && plan.OtherRoots is null, targets);
            }
            return Task.CompletedTask;
        });
        await Test("TorLink : une intégrale rangée en « Saison NN (Titre) » : films d'une saison numérotés par leur partie, génériques sous leur titre", () =>
        {
            // matheousse's « Monogatari Series Intégrale v3 » (2026-11-18): TheTVDB's Book Order as « Saison 02 (Kizumonogatari) »,
            // files « Title - NN »; the three films of season 2 went to Extras, and forty « NCOP01 » were all the show's.
            var dir = Path.Combine(testRoot, "torlink-saisons"); var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            SourceFile F(string path) => new(Path.Combine(dir, "downloads", path), path, 1_400_000_000);
            const string T = "[matheousse] Monogatari Series Intégrale VOSTFR v3 (BD 1080p Opus) (Bakemonogatari, Kizumonogatari, Nisemonogatari, Nekomonogatari Black, Monogatari Second Season, Hanamonogatari, Tsukimonogatari, Koyomimonogatari, Owarimonogatari, Zoku Owarimonogatari)";
            const string R = "Monogatari (BD 1080p)";
            List<SourceFile> files = [
                F($"{R}/Extras/[matheousse] Bakemonogatari - NCOP01 - staple stable [BD 1080p Opus] [078104B0].mkv"),
                F($"{R}/Extras/[matheousse] Nisemonogatari - NCOP01 - futakotome [BD 1080p Opus] [078104B1].mkv"),
                F($"{R}/Saison 01 (Bakemonogatari)/[matheousse] Bakemonogatari - 01 MULTi [BD 1080p Opus] [9C9FBA56].mkv"),
                F($"{R}/Saison 01 (Bakemonogatari)/[matheousse] Bakemonogatari - 15 MULTi [BD 1080p Opus] [9C9FBA57].mkv"),
                F($"{R}/Saison 02 (Kizumonogatari)/[matheousse] Kizumonogatari Part 1 VOSTFR [BD 1080p 1920x816 Opus 5.1] [A1FD3553].mkv"),
                F($"{R}/Saison 02 (Kizumonogatari)/[matheousse] Kizumonogatari Part 3 VOSTFR [BD 1080p 1920x816 Opus 5.1] [A1FD3555].mkv"),
                F($"{R}/Saison 03 (Nisemonogatari)/[matheousse] Nisemonogatari - 01 MULTi [BD 1080p Opus] [DF46A98C].mkv"),
                F($"{R}/Saison 05 (Nekomonogatari White)/[matheousse] Nekomonogatari White - 01 VOSTFR [BD 1080p Opus] [AB91212B].mkv"),
                F($"{R}/Saison 13 (Owarimonogatari)/[matheousse] Owarimonogatari - 20 VOSTFR [BD 1080p Opus] [B4DFE968].mkv"),
                F($"{R}/Saison 14 (Zoku Owarimonogatari)/[matheousse] Zoku Owarimonogatari - 06 VOSTFR [BD 1080p Opus 5.1] [E6ED595F].mkv"),
                F($"{R}/Monogatari Intégrale Subs + fonts.7z")];
            var plan = MediaPlanner.Plan(T, null, files, libraries);
            string Target(ImportOperation x) => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/');
            var targets = string.Join(" | ", plan.Operations.Select(Target));
            foreach (var expected in new[] {
                "ANIME/Monogatari Series/Season 01/Monogatari Series - S01E15.mkv",
                "ANIME/Monogatari Series/Season 02/Monogatari Series - S02E01.mkv",
                "ANIME/Monogatari Series/Season 02/Monogatari Series - S02E03.mkv",
                "ANIME/Monogatari Series/Season 13/Monogatari Series - S13E20.mkv",
                "ANIME/Monogatari Series/Extras/Bakemonogatari - NCOP01.mkv",
                "ANIME/Monogatari Series/Extras/Nisemonogatari - NCOP01.mkv" })
                Assert(plan.Operations.Any(x => Target(x) == expected), $"Missing {expected}: {targets}");
            Assert(plan.Operations.Count == 10, targets);
            return Task.CompletedTask;
        });
        await Test("TorLink : chaque titre d'un pack de franchise est sa propre série, arcs compris, jamais regroupés en saisons", () =>
        {
            // « Monogatari Series » (2026-11-16, ogsas): fifteen titles, fifteen cards, Kuro and Shiro apart, the arcs of
            // « Second Season » (Kabuki, Otori…) each alone too: the order fans watch them in is not the official one.
            var dir = Path.Combine(testRoot, "torlink-arcs"); var anime = Path.Combine(dir, "ANIME");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), anime);
            SourceFile File(string path) => new(Path.Combine(dir, "downloads", path), path, 1_400_000_000);
            const string Pack = "Monogatari Series";
            List<SourceFile> files = [
                File($"{Pack}/04. Nekomonogatari (Kuro)/Nekomonogatari (Kuro) 01.mkv"), File($"{Pack}/04. Nekomonogatari (Kuro)/Nekomonogatari (Kuro) 02.mkv"),
                File($"{Pack}/05. Nekomonogatari (Shiro)/Nekomonogatari (Shiro) 01.mkv"), File($"{Pack}/05. Nekomonogatari (Shiro)/Nekomonogatari (Shiro) 02.mkv"),
                File($"{Pack}/06. Kabukimonogatari/Kabukimonogatari 01.mkv"), File($"{Pack}/06. Kabukimonogatari/Kabukimonogatari 02.mkv"),
                File($"{Pack}/08. Otorimonogatari/Otorimonogatari 01.mkv")];
            var plan = MediaPlanner.Plan(Pack, null, files, libraries);
            string Target(ImportOperation x) => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/');
            var targets = string.Join(" | ", plan.Operations.Select(Target));
            foreach (var expected in new[] {
                "ANIME/Nekomonogatari Kuro/Season 01/Nekomonogatari Kuro - S01E02.mkv",
                "ANIME/Nekomonogatari Shiro/Season 01/Nekomonogatari Shiro - S01E01.mkv",
                "ANIME/Kabukimonogatari/Season 01/Kabukimonogatari - S01E02.mkv",
                "ANIME/Otorimonogatari/Season 01/Otorimonogatari - S01E01.mkv" })
                Assert(plan.Operations.Any(x => Target(x) == expected), $"Missing {expected}: {targets}");
            Assert(plan.Operations.Count == 7 && plan.Title == "Monogatari Series · 4 séries", $"{plan.Title}: {targets}");
            return Task.CompletedTask;
        });
        await Test("TorLink : deux séries numérotées chacune depuis 01 dans un même lien rangées à part, jamais mélangées ni à moitié laissées", () =>
        {
            // « Danganronpa » (ogsas, 2026-12-31): « The Animation » 01-13 and « Danganronpa 3 » 01-24 in one link, folders that say « 1 »
            // and « 3 » where the files don't. One show « Danganronpa » of 24 episodes, the larger file kept for each number: eleven
            // of the first show among thirteen of the second, and thirteen episodes left out without a word.
            var dir = Path.Combine(testRoot, "torlink-two-shows");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            SourceFile File(string path, long size = 1_000_000_000) => new(Path.Combine(dir, "downloads", path), path, size);
            string Target(ImportOperation x) => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/');
            string Targets(ImportPlan plan) => string.Join(" | ", plan.Operations.Select(Target).Order(StringComparer.Ordinal));
            IEnumerable<int> Numbers(ImportPlan plan, string folder) => plan.Operations.Where(x => x.Role == "video" && Target(x).StartsWith(folder + "/", StringComparison.Ordinal)).Select(x => ReleaseName.Episode(Path.GetFileName(x.Destination), allowAbsolute: false)!.Episode).Order();
            foreach (var separator in new[] { '/', '\\' })
            {
                var files = DanganronpaPack().Select(x => File(x.Path, x.Size)).Select(x => x with { RelativePath = x.RelativePath.Replace('/', separator) }).ToList();
                foreach (var ordered in new[] { files, files.AsEnumerable().Reverse().ToList() })
                {
                    var plan = MediaPlanner.Plan("Danganronpa", null, ordered, libraries);
                    const string First = "ANIME/Danganronpa - Kibo no gakuen to zetsubo no kokosei - The Animation", Third = "ANIME/Danganronpa - Ji Endo obu Kibogamine Gakuen";
                    Assert(plan.Kind == MediaKind.Anime && plan.Title == "Danganronpa · 2 séries, 1 film", $"{plan.Kind}, {plan.Title}");
                    Assert(Numbers(plan, First).SequenceEqual(Enumerable.Range(1, 13)) && Numbers(plan, Third).SequenceEqual(Enumerable.Range(1, 24)), Targets(plan));
                    // Each episode from its own show's file.
                    Assert(plan.Operations.Where(x => x.Role == "video" && Target(x).StartsWith(First, StringComparison.Ordinal)).All(x => x.RelativePath.Contains("The Animation -"))
                        && plan.Operations.Where(x => x.Role == "video" && Target(x).StartsWith(Third, StringComparison.Ordinal)).All(x => x.RelativePath.Contains("Ji Endo obu Kibogamine Gakuen -")), Targets(plan));
                    // The openings with their show; the OVA, which no name says of either, on its own.
                    Assert(plan.Operations.Count(x => x.Role == "extra" && Target(x).StartsWith(First + "/Extras/", StringComparison.Ordinal)) == 2 && plan.Operations.Count(x => x.Role == "extra" && Target(x).StartsWith(Third + "/Extras/", StringComparison.Ordinal)) == 4, Targets(plan));
                    Assert(plan.Operations.Any(x => Target(x) == "FILMS/Super Danganronpa 2.5 - Komaeda Nagito to Sekai no Hakaisha/Super Danganronpa 2.5 - Komaeda Nagito to Sekai no Hakaisha.mkv"), Targets(plan));
                    Assert(plan.Operations.Count == 37 + 6 + 1 && plan.Operations.Select(x => x.Destination).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 44 && !plan.Notes.Any(x => x.Contains("doublon")), string.Join(" · ", plan.Notes));
                    // Said once for the whole link, whatever title each goes with: « 1 extra file · 3 extra files » for six (Dell, 2026-12-31).
                    Assert(plan.Notes.SequenceEqual(["6 fichiers annexes laissés dans tes téléchargements", "6 vidéos sans numéro placées dans Extras"]), "Notes: " + string.Join(" · ", plan.Notes));
                    Assert(plan.Operations.All(x => files.Any(f => f.RelativePath == x.RelativePath && f.Path == x.Source)), "Each file named as the torrent names it");
                }
            }
            ImportPlan Pack(string name, params string[] paths) => MediaPlanner.Plan(name, null, paths.Select(x => File(x)).ToList(), libraries);
            static string[] Run(string pattern, int count, int from = 1) => Enumerable.Range(from, count).Select(n => string.Format(System.Globalization.CultureInfo.InvariantCulture, pattern, n)).ToArray();
            string Shows(ImportPlan plan) => string.Join(" | ", plan.Operations.Where(x => x.Role == "video").GroupBy(x => string.Join('/', Target(x).Split('/')[..2])).Select(g => $"{g.Key} {g.Count()}").Order(StringComparer.Ordinal));
            // No folder at all; one folder for both; one show's arcs in folders of their own, numbered on.
            Assert(Shows(Pack("Fate Pack", [.. Run("Fate Pack/[Grp] Fate Zero - {0:00}.mkv", 13), .. Run("Fate Pack/[Grp] Fate Apocrypha - {0:00}.mkv", 25)])) == "ANIME/Fate Apocrypha 25 | ANIME/Fate Zero 13", "Flat");
            Assert(Shows(Pack("Star Wars Shows", [.. Run("Star Wars Shows/The.Mandalorian.S01E{0:00}.1080p.mkv", 8), .. Run("Star Wars Shows/Andor.S01E{0:00}.1080p.mkv", 12)])) == "SERIES/Andor 12 | SERIES/The Mandalorian 8", "Flat, seasons said");
            Assert(Shows(Pack("Saga", [.. Run("Saga/Disc/[Grp] Saga Zero - {0:00}.mkv", 12), .. Run("Saga/Arc 1/[Grp] Saga Next - {0:00}.mkv", 12), .. Run("Saga/Arc 2/[Grp] Saga Next - {0:00}.mkv", 12, 13)])) == "ANIME/Saga Next 24 | ANIME/Saga Zero 12", "Arcs beside another show");
            Assert(Shows(Pack("Saga", [.. Run("Saga/1 - Saga Zero/[Grp] Saga Zero - {0:00}.mkv", 12), .. Run("Saga/Saga Next/A/[Grp] Saga Next - Dawn - {0:00}.mkv", 12), .. Run("Saga/Saga Next/B/[Grp] Saga Next - Dusk - {0:00}.mkv", 12, 13)])) == "ANIME/Saga Next 24 | ANIME/Saga Zero 12", "Arcs named in the files, one folder for the show");
            // One show: two dubs, two qualities, a mini-show beside it, numbers that go on, a season said by the pack. As before.
            foreach (var (name, plan) in new[] {
                ("dubs", Pack("Show", [.. Run("Show/VF/[Grp] Show VF - {0:00}.mkv", 12), .. Run("Show/VOSTFR/[Grp] Show VOSTFR - {0:00}.mkv", 12)])),
                ("qualities", Pack("Show", [.. Run("Show/1080p/[Grp] Show - {0:00} [1080p].mkv", 12), .. Run("Show/720p/[Grp] Show - {0:00} [720p].mkv", 12)])),
                ("mini", MediaPlanner.Plan("Show", null, [.. Run("Show/[Grp] Show - {0:00}.mkv", 12).Select(x => File(x)), .. Run("Show/Break Time/[Grp] Show Break Time - {0:00}.mkv", 12).Select(x => File(x, 60_000_000))], libraries)),
                ("one beside", Pack("Show", [.. Run("Show/[Grp] Show - {0:00}.mkv", 12), "Show/[Grp] Show Another Name - 01.mkv"])) })
                Assert(Shows(plan) == "ANIME/Show 12", name + ": " + Shows(plan));
            Assert(Shows(Pack("Show", [.. Run("Show/A/[Grp] Show Dawn - {0:00}.mkv", 12), .. Run("Show/B/[Grp] Show Dusk - {0:00}.mkv", 12, 13)])) == "ANIME/Show 24", "Numbered on: one show");
            // Its subtitles with each episode.
            var subtitled = Pack("Saga", [.. Run("Saga/[Grp] Saga Zero - {0:00}.mkv", 3), .. Run("Saga/[Grp] Saga Next - {0:00}.mkv", 3), "Saga/Subs/[Grp] Saga Next - 02.fr.ass", "Saga/[Grp] Saga Zero - 02.fr.ass"]);
            Assert(subtitled.Operations.Where(x => x.Role == "subtitle").Select(Target).Order(StringComparer.Ordinal).SequenceEqual(["ANIME/Saga Next/Season 01/Saga Next - S01E02.fr.ass", "ANIME/Saga Zero/Season 01/Saga Zero - S01E02.fr.ass"]), Targets(subtitled));
            return Task.CompletedTask;
        });
        await Test("TorLink : de vrais packs aux dossiers inattendus (deux séries « Titre 01 », disques dans une saison), chaque épisode à sa place", () =>
        {
            // Read from the file lists of real packs, nothing downloaded (ogsas, 2026-12-31).
            var dir = Path.Combine(testRoot, "torlink-odd-packs");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            string Target(ImportOperation x) => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/');
            ImportPlan Pack(string name, params string[] paths) => MediaPlanner.Plan(name, null, paths.Select(x => new SourceFile(Path.Combine(dir, "downloads", x), x, 1_000_000_000)).ToList(), libraries);
            static string[] Run(string pattern, int count, int from = 1) => Enumerable.Range(from, count).Select(n => string.Format(System.Globalization.CultureInfo.InvariantCulture, pattern, n)).ToArray();
            string Shows(ImportPlan plan) => string.Join(" | ", plan.Operations.Where(x => x.Role == "video").GroupBy(x => string.Join('/', Target(x).Split('/')[..^1])).Select(g => $"{g.Key} {g.Count()}").Order(StringComparer.Ordinal))
                + (plan.Operations.Count(x => x.Role == "extra") is > 0 and var extras ? $" | extras {extras}" : "");
            void Same(string expected, ImportPlan plan) => Assert(Shows(plan) == expected, $"{plan.Title}: {Shows(plan)}");
            // Two shows in folders of their names, their files « [Group]_Title_01_(…) »: one film in 49 versions before.
            const string Two = "[Grp] Clannad + Clannad After Story (1920x1080 Blu-ray FLAC)";
            Same("ANIME/Clannad After Story/Season 01 25 | ANIME/Clannad/Season 01 24", Pack(Two, [.. Run(Two + "/[Grp]_Clannad_(1920x1080_Blu-ray_FLAC)/[Grp]_Clannad_{0:00}_(1920x1080_Blu-ray_FLAC)_[ABCD12{0:00}].mkv", 24),
                .. Run(Two + "/[Grp]_Clannad_After_Story_(1920x1080_Blu-ray_FLAC)/[Grp]_Clannad_After_Story_{0:00}_(1920x1080_Blu-ray_FLAC)_[ABCD12{0:00}].mkv", 25)]));
            // The discs of each season: every episode an extra before.
            Same("SERIES/Columbo/Season 01 7 | SERIES/Columbo/Season 02 8", Pack("Columbo Complete", [.. Run("Columbo Complete/Season 1/Disc 1/{0:00} - Title.avi", 3), .. Run("Columbo Complete/Season 1/Disc 2/{0:00} - Title.avi", 4, 4),
                .. Run("Columbo Complete/Season 2/Disc 1/{0:00} - Title.avi", 4), .. Run("Columbo Complete/Season 2/Disc 2/{0:00} - Title.avi", 4, 5)]));
            // Digits of another script, which a regular expression takes and int.Parse does not: they stopped every search and sorting that met them.
            Same("ANIME/ドラえもん/Season 01 2 | ANIME/ドラえもん/Season 02 1", Pack("[Grp] ドラえもん", "[Grp] ドラえもん/[Grp] ドラえもん - １２.mkv", "[Grp] ドラえもん/[Grp] ドラえもん S０１E０２.mkv", "[Grp] ドラえもん/Season ２/[Grp] ドラえもん - ٠٣.mkv"));
            Assert(ReleaseName.SeasonOfFolder("Season ２") == 2 && ReleaseName.FolderYearOf("Show (２０１１)") == 2011 && ReleaseName.EpisodeSpanStart("Show (０１-２４)") == 1 && SearchSources.SeasonWords("Arcane S０２") == "Arcane Season 2", "Digits of another script");
            return Task.CompletedTask;
        });
        await Test("TorLink : un épisode « .5 » d'anime (récap, spécial) rangé dans les Extras de sa série, jamais en film ni à la place d'un épisode", () =>
        {
            // « Show - 07.5 » went to Films as a film « Show - 07.5 »; « Show S4 - 12.5 » too; « Show S3 - Episode 12.5 » and
            // « Show - Ep 12.5 » took the place of episode 12 (the real one, coming later, was never imported: the importer
            // never overwrites). Jellyfin 12.1 lists the videos of a series' Extras folder with the series.
            var dir = Path.Combine(testRoot, "torlink-halves");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIMES"));
            SourceFile File(string path, long size) => new(Path.Combine(dir, "downloads", path), path, size);
            string Targets(ImportPlan plan) => string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(plan.LibraryRoot!, x.Destination).Replace('\\', '/')));
            ImportPlan One(string name, string source = "nyaa") => MediaPlanner.Plan(name, source, [File(name, 1_400_000_000)], libraries);
            var recap = One("[SubsPlease] Solo Leveling - 07.5 (1080p) [9F8A2A07].mkv");
            Assert(recap.Kind == MediaKind.Anime && recap.Title == "Solo Leveling · 07.5" && Targets(recap) == "Solo Leveling/Extras/Solo Leveling - 07.5.mkv"
                && recap.Notes.SequenceEqual(["1 épisode « .5 » (récap, spécial) placé dans Extras"]), $"« - 07.5 »: {recap.Kind} {recap.Title} {Targets(recap)} {string.Join(", ", recap.Notes)}");
            foreach (var (name, expected) in new[] {
                ("[Erai-raws] Osomatsu-san S4 - 12.5 [1080p][Multiple Subtitle].mkv", "Osomatsu-san/Extras/Osomatsu-san - S04 12.5.mkv"),
                ("[ANi] Dr. Stone Season 2 - 12.5 [1080P][Baha][WEB-DL][AAC AVC][CHT].mp4", "Dr. Stone/Extras/Dr. Stone - S02 12.5.mp4"),
                ("[Doki] Dog Days S3 - Episode 12.5 OAD (1280x720 Hi10P AAC) [ABCDEF12].mkv", "Dog Days/Extras/Dog Days - S03 12.5.mkv"),
                ("[Group] Show Name - Ep 12.5 [1080p].mkv", "Show Name/Extras/Show Name - 12.5.mkv"),
                ("[Group] Show Name - 12.5v2 [1080p].mkv", "Show Name/Extras/Show Name - 12.5.mkv") })
                Assert(Targets(One(name)) == expected, $"« {name} »: {Targets(One(name))}");
            // A batch: the « .5 » next to the episodes, each with its subtitles; in a season pack, the pack's season.
            const string Batch = "[Group] Show Name (01-13) [Batch]";
            var batch = MediaPlanner.Plan(Batch, "nyaa", [File($"{Batch}/[Group] Show Name - 12 [1080p].mkv", 700_000_000), File($"{Batch}/[Group] Show Name - 12.5 [1080p].mkv", 700_000_000),
                File($"{Batch}/[Group] Show Name - 12 [1080p].ass", 50_000), File($"{Batch}/[Group] Show Name - 12.5 [1080p].ass", 50_000)], libraries);
            Assert(Targets(batch) == "Show Name/Season 01/Show Name - S01E12.mkv | Show Name/Extras/Show Name - 12.5.mkv | Show Name/Season 01/Show Name - S01E12.ass | Show Name/Extras/Show Name - 12.5.ass", "Batch: " + Targets(batch));
            const string Pack = "Show Name S02 1080p WEB-DL";
            var pack = MediaPlanner.Plan(Pack, "x1337-tv", [File($"{Pack}/Show Name - 12.mkv", 700_000_000), File($"{Pack}/Show Name - 12.5.mkv", 700_000_000)], libraries);
            Assert(Targets(pack) == "Show Name/Season 02/Show Name - S02E12.mkv | Show Name/Extras/Show Name - S02 12.5.mkv", "Season pack: " + Targets(pack));
            const string Folder = "[SubsPlease] Solo Leveling - 07.5 (1080p) [9F8A2A07]";
            var withSubtitle = MediaPlanner.Plan(Folder, "nyaa", [File($"{Folder}/{Folder}.mkv", 1_400_000_000), File($"{Folder}/{Folder}.en.srt", 50_000)], libraries);
            Assert(Targets(withSubtitle) == "Solo Leveling/Extras/Solo Leveling - 07.5.mkv | Solo Leveling/Extras/Solo Leveling - 07.5.en.srt", "Subtitle: " + Targets(withSubtitle));
            // A « 2.5 » in a title is no episode.
            Assert(Targets(One("2.5 Dimensional Seduction S01E24 VOSTFR 1080p WEB x264 AAC -Tsundere-Raws (ADN) (2.5-jigen no Ririsa).mkv")) == "2.5 Dimensional Seduction/Season 01/2.5 Dimensional Seduction - S01E24.mkv"
                && One("[Group] Kingdom Hearts 2.5 HD ReMIX [1080p].mkv").Kind == MediaKind.Movie && One("[Group] Evangelion 2.22 You Can (Not) Advance (2009) [1080p].mkv").Kind == MediaKind.Movie, "Titles with « 2.5 »");
            return Task.CompletedTask;
        });
        await Test("TorLink : rangement solide : packs « 1-64 », séries et animes, « Series 1 », « Livre I », « 101 », « Specials », « Overlord IV », « Saison N »", () =>
        {
            var dir = Path.Combine(testRoot, "torlink-sturdy");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            foreach (var folder in new[] { "SERIES/Breaking Bad/Saison 1", "ANIME/Overlord/Season 03", "ANIME/Mob Psycho 100/Season 02", "SERIES/Show Name 2019/Season 01", "SERIES/Planet Earth (2006)/Season 01" })
                Directory.CreateDirectory(Path.Combine(dir, folder));
            SourceFile File(string path, long size) => new(Path.Combine(dir, "downloads", path), path, size);
            string Targets(ImportPlan plan) => string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/')));
            ImportPlan Pack(string name, string? source, params string[] files) => MediaPlanner.Plan(name, source, files.Select(x => File(x, 900_000_000)).ToList(), libraries);
            // A pack without group nor « Complete », its episodes given as « 1-64 »: one film « … 1-64 Dual Audio » in versions before.
            var fma = Pack("Fullmetal Alchemist Brotherhood 1-64 Dual Audio", null, "FMAB/Fullmetal Alchemist Brotherhood - 01.mkv", "FMAB/Fullmetal Alchemist Brotherhood - 02.mkv");
            Assert(fma.Kind == MediaKind.Anime && Targets(fma) == "ANIME/Fullmetal Alchemist Brotherhood/Season 01/Fullmetal Alchemist Brotherhood - S01E01.mkv | ANIME/Fullmetal Alchemist Brotherhood/Season 01/Fullmetal Alchemist Brotherhood - S01E02.mkv", "1-64: " + Targets(fma));
            var naruto = Pack("Naruto Shippuden Episodes 001-500", null, "Naruto Shippuden/Naruto Shippuden - 001.mkv", "Naruto Shippuden/Naruto Shippuden - 002.mkv");
            Assert(naruto.Kind == MediaKind.Anime && Targets(naruto).StartsWith("ANIME/Naruto Shippuden/Season 01/Naruto Shippuden - S01E01.mkv"), "Episodes 001-500: " + Targets(naruto));
            // Files numbered one after the other, no range in the name: still episodes.
            var sequence = Pack("Some Show BD 1080p", null, "Some Show/Some Show - 01.mkv", "Some Show/Some Show - 02.mkv", "Some Show/Some Show - 03.mkv");
            Assert(sequence.Kind == MediaKind.Anime && sequence.Operations.Count == 3 && Targets(sequence).Contains("Some Show/Season 01/Some Show - S01E03.mkv"), "Sequence: " + Targets(sequence));
            // Numbered as a broadcaster does: a series, never an anime.
            var earth = Pack("Planet Earth II 2016 Complete", null, "Planet Earth II/Planet.Earth.II.Ep1.Islands.mkv", "Planet Earth II/Planet.Earth.II.Ep2.Mountains.mkv");
            Assert(earth.Kind == MediaKind.Series && Targets(earth).StartsWith("SERIES/Planet Earth II (2016)/Season 01/Planet Earth II (2016) - S01E01.mkv"), "Ep1: " + earth.Kind + " " + Targets(earth));
            // British seasons, books.
            var sherlock = Pack("Sherlock Series 1", null, "Sherlock Series 1/Sherlock - 1x01 - A Study in Pink.mkv", "Sherlock Series 1/Sherlock - 1x02 - The Blind Banker.mkv");
            Assert(sherlock.Kind == MediaKind.Series && Targets(sherlock).StartsWith("SERIES/Sherlock/Season 01/Sherlock - S01E01.mkv"), "Series 1: " + Targets(sherlock));
            var kaamelott = Pack("Kaamelott Livre II Integrale FRENCH DVDRip", null, "Kaamelott Livre II/Kaamelott - Livre II - 01 - Le Code de Chevalerie.avi", "Kaamelott Livre II/Kaamelott - Livre II - 02 - Le Sort Perdu.avi");
            Assert(kaamelott.Kind == MediaKind.Series && Targets(kaamelott).StartsWith("SERIES/Kaamelott/Season 02/Kaamelott - S02E01.avi"), "Livre II: " + kaamelott.Kind + " " + Targets(kaamelott));
            Assert(ReleaseName.Show("Monogatari Series").Title == "Monogatari Series" && ReleaseName.Season("Monogatari Series") is null && ReleaseName.Show("The Book of Boba Fett S01E01").Title == "The Book of Boba Fett"
                && ReleaseName.Season("Avatar The Last Airbender Book 2") == 2, "Words of titles read as seasons");
            // « monk.101 » in « Monk.S01 »: episode 1; a pack running from 001 to 101 keeps its numbers.
            var monk = Pack("Monk.S01.DVDRip.XviD", null, "Monk.S01.DVDRip.XviD/monk.101.dvdrip.xvid.avi", "Monk.S01.DVDRip.XviD/monk.102.dvdrip.xvid.avi");
            Assert(Targets(monk) == "SERIES/Monk/Season 01/Monk - S01E01.avi | SERIES/Monk/Season 01/Monk - S01E02.avi", "101: " + Targets(monk));
            var long_ = Pack("[Group] Long Show S01 (001-101)", "nyaa", "[Group] Long Show S01/[Group] Long Show - 001.mkv", "[Group] Long Show S01/[Group] Long Show - 101.mkv");
            Assert(Targets(long_).Contains("Long Show - S01E101.mkv") && Targets(long_).Contains("Long Show - S01E01.mkv"), "001 and 101: " + Targets(long_));
            // A pack of specials: the show's season 0.
            var specials = Pack("[Judas] Sousou no Frieren - Specials", "nyaa", "[Judas] Sousou no Frieren - Specials/[Judas] Sousou no Frieren - 01.mkv");
            Assert(Targets(specials) == "ANIME/Sousou no Frieren/Season 00/Sousou no Frieren - S00E01.mkv", "Specials: " + Targets(specials));
            // « Overlord IV » beside « Overlord »: its season 4. Without « Overlord », a show of its own as before.
            var overlord = Pack("[Erai-raws] Overlord IV - 03 [1080p][Multiple Subtitle].mkv", "nyaa", "[Erai-raws] Overlord IV - 03 [1080p][Multiple Subtitle].mkv");
            var mob = Pack("[SubsPlease] Mob Psycho 100 III - 07 (1080p).mkv", "nyaa", "[SubsPlease] Mob Psycho 100 III - 07 (1080p).mkv");
            var lupin = Pack("[Group] Lupin III - 05 [1080p].mkv", "nyaa", "[Group] Lupin III - 05 [1080p].mkv");
            Assert(Targets(overlord) == "ANIME/Overlord/Season 04/Overlord - S04E03.mkv" && Targets(mob) == "ANIME/Mob Psycho 100/Season 03/Mob Psycho 100 - S03E07.mkv"
                && Targets(lupin) == "ANIME/Lupin III/Season 01/Lupin III - S01E05.mkv", $"Sequels: {Targets(overlord)} {Targets(mob)} {Targets(lupin)}");
            // A season said in the name: another show beside the first one, never an episode of it (W4-1).
            var earth2 = Pack("Planet.Earth.II.S01E03.1080p.BluRay.x264-GROUP.mkv", null, "Planet.Earth.II.S01E03.1080p.BluRay.x264-GROUP.mkv");
            var overlord2 = Pack("[Group] Overlord II S01E01 [1080p].mkv", "nyaa", "[Group] Overlord II S01E01 [1080p].mkv");
            var earthPack = Pack("Planet.Earth.II.S01.1080p.BluRay", null, "Planet.Earth.II.S01.1080p.BluRay/Planet.Earth.II.S01E01.mkv", "Planet.Earth.II.S01.1080p.BluRay/Planet.Earth.II.S01E02.mkv");
            Assert(Targets(earth2) == "SERIES/Planet Earth II/Season 01/Planet Earth II - S01E03.mkv" && Targets(overlord2) == "ANIME/Overlord II/Season 01/Overlord II - S01E01.mkv"
                && Targets(earthPack).StartsWith("SERIES/Planet Earth II/Season 01/Planet Earth II - S01E01.mkv", StringComparison.Ordinal), $"A season said: {Targets(earth2)} {Targets(overlord2)} {Targets(earthPack)}");
            // A new season named as the others; the year before a dash; an old « Show Name 2019 » folder kept.
            var bad = Pack("Breaking.Bad.S02E04.FRENCH.1080p.WEB.x264-FRATERNiTY.mkv", null, "Breaking.Bad.S02E04.FRENCH.1080p.WEB.x264-FRATERNiTY.mkv");
            var hunter = Pack("Hunter x Hunter (2011) - Complete [BD 1080p]", "nyaa", "Hunter x Hunter (2011)/Hunter x Hunter (2011) - 001.mkv", "Hunter x Hunter (2011)/Hunter x Hunter (2011) - 148.mkv");
            var named = Pack("Show Name (2019) - S01E02 - Title.mkv", null, "Show Name (2019) - S01E02 - Title.mkv");
            Assert(Targets(bad) == "SERIES/Breaking Bad/Saison 2/Breaking Bad - S02E04.mkv" && Targets(hunter).StartsWith("ANIME/Hunter x Hunter (2011)/Season 01/")
                && Targets(named) == "SERIES/Show Name 2019/Season 01/Show Name 2019 - S01E02.mkv", $"Folders: {Targets(bad)} {Targets(hunter)} {Targets(named)}");
            // Films with their years, numbered: still films.
            var films = MediaPlanner.Plan("Harry Potter 1-8 1080p", null, [File("HP/Harry Potter - 01 - Philosopher's Stone (2001).mkv", 9_000_000_000), File("HP/Harry Potter - 02 - Chamber of Secrets (2002).mkv", 9_000_000_000)], libraries);
            Assert(films.Kind == MediaKind.Movie && films.Operations.Count == 2, "Numbered films: " + films.Kind + " " + Targets(films));
            return Task.CompletedTask;
        });
        await Test("TorLink : ce que la recherche a dit (films, séries, animes) décide de la bibliothèque, jamais contre une série déjà là", () =>
        {
            var dir = Path.Combine(testRoot, "torlink-hint");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            Directory.CreateDirectory(Path.Combine(dir, "SERIES/Dan Da Dan/Season 01"));
            SourceFile File(string path) => new(Path.Combine(dir, "downloads", path), path, 900_000_000);
            string Targets(ImportPlan plan) => string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/')));
            ImportPlan Plan(string name, MediaKind? hint, params string[] files) => MediaPlanner.Plan(name, null, files.Select(File).ToList(), libraries, hint: hint);
            // Which searches found it: among anime wins, only among films, only among shows; otherwise nothing said.
            Assert(RemoteDownloads.KindOf(["tv", "anime"]) == "anime" && RemoteDownloads.KindOf(["movies"]) == "movies" && RemoteDownloads.KindOf(["tv"]) == "tv"
                && RemoteDownloads.KindOf(["movies", "tv"]) is null && RemoteDownloads.KindOf([]) is null && RemoteDownloads.KindOf(["games"]) is null, "KindOf");
            Assert(MediaPlanner.HintOf("anime") == MediaKind.Anime && MediaPlanner.HintOf("tv") == MediaKind.Series && MediaPlanner.HintOf("movies") == MediaKind.Movie && MediaPlanner.HintOf("all") is null, "HintOf");
            // A web release of an anime, named as a series: a series before, an anime when found among anime.
            const string Frieren = "Frieren.Beyond.Journeys.End.S01E05.1080p.WEB.H264-VARYG.mkv";
            Assert(Plan(Frieren, null, Frieren).Kind == MediaKind.Series, "No hint: a series");
            var anime = Plan(Frieren, MediaKind.Anime, Frieren);
            Assert(anime.Kind == MediaKind.Anime && Targets(anime).StartsWith("ANIME/Frieren Beyond Journeys End/Season 01/"), "Anime hint: " + Targets(anime));
            // A show already in a library keeps its episodes, whatever the search said.
            const string Dandadan = "Dan.Da.Dan.S01E07.1080p.WEB.H264-VARYG.mkv";
            Assert(Targets(Plan(Dandadan, MediaKind.Anime, Dandadan)).StartsWith("SERIES/Dan Da Dan/Season 01/"), "Existing show wins");
            // Found only among shows: a series, even numbered as a fansub would be.
            var show = Plan("Some Documentary - 03.mkv", MediaKind.Series, "Some Documentary - 03.mkv");
            Assert(show.Kind == MediaKind.Series, "Series hint: " + show.Kind + " " + Targets(show));
            // An anime film found among anime stays a film.
            foreach (var name in new[] { "Jujutsu Kaisen 0 2021 1080p BluRay x264.mkv", "Suzume.2022.1080p.BluRay.x264.mkv", "Evangelion 3.0+1.0 Thrice Upon a Time 2021 1080p.mkv", "Perfect Blue 1997 1080p BluRay.mkv" })
                Assert(Plan(name, MediaKind.Anime, name).Kind == MediaKind.Movie, "Anime film: " + name + " " + Targets(Plan(name, MediaKind.Anime, name)));
            // Found only among films: a numbered film stays a film; a season and an episode still say a series.
            var film = Plan("Rocky 2 1979 1080p BluRay x264.mkv", MediaKind.Movie, "Rocky 2 1979 1080p BluRay x264.mkv");
            Assert(film.Kind == MediaKind.Movie && Targets(film).StartsWith("FILMS/"), "Movie hint: " + film.Kind + " " + Targets(film));
            Assert(Plan("The.Bear.S03E02.1080p.WEB.mkv", MediaKind.Movie, "The.Bear.S03E02.1080p.WEB.mkv").Kind == MediaKind.Series, "Movie hint, SxxEyy");
            // « Classer comme… » and a series followed win over it.
            Assert(MediaPlanner.Plan(Frieren, null, [File(Frieren)], libraries, MediaKind.Series, hint: MediaKind.Anime).Kind == MediaKind.Series, "Forced wins");
            return Task.CompletedTask;
        });
        await Test("TorLink : « Classer comme anime » emporte ce que Jellyfin a écrit à côté, aucune série vide ne reste (B4-O2)", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-reclassify"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data")); var downloads = Path.Combine(dir, "downloads");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, libraries.Movies!, libraries.Series!, libraries.Anime! }) Directory.CreateDirectory(folder);
            var importer = new TorLinkImporter(Path.Combine(dir, "profile")); var history = new List<object>();
            async Task<string> Place(char c, string name, string source)
            {
                System.IO.File.WriteAllBytes(Path.Combine(downloads, name), new byte[20]);
                history.Add(new { id = new string(c, 40), name, source, sizeBytes = 20, dir = downloads, completedAt = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds() });
                System.IO.File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(history));
                await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
                Assert(importer.Find(new string(c, 40)) is { State: TorLinkImportState.Imported }, name + ": " + importer.Find(new string(c, 40))?.Message);
                return new string(c, 40);
            }
            // As Jellyfin 12 leaves them once it has read the library, with the settings Mira gives it (MetadataBeside).
            void Beside(string root, params string[] files) { foreach (var x in files) { var path = Path.Combine(root, x); Directory.CreateDirectory(Path.GetDirectoryName(path)!); System.IO.File.WriteAllText(path, x); } }
            string All(string root) => string.Join(" | ", Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories).Where(x => System.IO.File.Exists(x) || !Directory.EnumerateFileSystemEntries(x).Any()).Select(x => Path.GetRelativePath(root, x).Replace('\\', '/')).Order(StringComparer.Ordinal));
            string[] written = ["Some Show/tvshow.nfo", "Some Show/poster.jpg", "Some Show/fanart.jpg", "Some Show/logo.png", "Some Show/season01-poster.jpg", "Some Show/extrafanart/fanart1.jpg", "Some Show/Season 01/season.nfo",
                "Some Show/Season 01/Some Show - S01E01.nfo", "Some Show/Season 01/Some Show - S01E01-thumb.jpg", "Some Show/Season 01/Some Show - S01E01.fr.srt", "Some Show/Season 01/Some Show - S01E01.trickplay/320 - 10x10/0.jpg"];
            var first = await Place('a', "Some.Show.S01E01.1080p.mkv", "eztv");
            var expected = string.Join(" | ", written.Append("Some Show/Season 01/Some Show - S01E01.mkv").Order(StringComparer.Ordinal));
            Beside(libraries.Series!, written);
            Assert(All(libraries.Series!) == expected, "Placed: " + All(libraries.Series!));
            await importer.ReclassifyAsync(first, MediaKind.Anime, libraries);
            Assert(All(libraries.Series!) == "" && All(libraries.Anime!) == expected, $"Series → anime: « {All(libraries.Series!)} » / {All(libraries.Anime!)}");
            // And back: the next episode goes with it, not to the folder the anime library kept.
            await importer.ReclassifyAsync(first, MediaKind.Series, libraries);
            var second = await Place('b', "Some.Show.S01E02.1080p.mkv", "eztv");
            Assert(All(libraries.Anime!) == "" && importer.Find(second) is { Kind: MediaKind.Series }, "Anime → series, then its next episode: " + All(libraries.Anime!));
            // An episode left there, and a file Jellyfin did not write: the show keeps what is its own, what is not Jellyfin's stays.
            Beside(libraries.Series!, "Some Show/Season 01/Some Show - S01E02.nfo");
            await importer.ReclassifyAsync(first, MediaKind.Anime, libraries);
            Assert(All(libraries.Series!) == string.Join(" | ", written.Where(x => !x.Contains("S01E01")).Concat(["Some Show/Season 01/Some Show - S01E02.mkv", "Some Show/Season 01/Some Show - S01E02.nfo"]).Order(StringComparer.Ordinal)),
                "The episode that stays lost the show's files: " + All(libraries.Series!));
            Beside(libraries.Series!, "Some Show/notes.txt"); Beside(libraries.Anime!, "Some Show/poster.jpg"); System.IO.File.WriteAllText(Path.Combine(libraries.Anime!, "Some Show/poster.jpg"), "theirs");
            await importer.ReclassifyAsync(second, MediaKind.Anime, libraries);
            Assert(All(libraries.Series!) == "Some Show/notes.txt" && System.IO.File.ReadAllText(Path.Combine(libraries.Anime!, "Some Show/poster.jpg")) == "theirs" && System.IO.File.Exists(Path.Combine(libraries.Anime!, "Some Show/tvshow.nfo")),
                "A file that isn't Jellyfin's went, or one there was replaced: " + All(libraries.Series!));
            // A film taken for a show: what Jellyfin wrote speaks of a show, and goes; a subtitle follows its video.
            var film = await Place('c', "Other.Thing.S01E01.1080p.mkv", "eztv");
            Beside(libraries.Series!, "Other Thing/tvshow.nfo", "Other Thing/poster.jpg", "Other Thing/Season 01/Other Thing - S01E01.nfo", "Other Thing/Season 01/Other Thing - S01E01.en.srt");
            await importer.ReclassifyAsync(film, MediaKind.Movie, libraries);
            Assert(All(libraries.Series!) == "Some Show/notes.txt" && All(libraries.Movies!).Split(" | ") is [var srt, var mkv] && srt.EndsWith(".en.srt") && mkv.EndsWith(".mkv"), $"Series → film: {All(libraries.Series!)} / {All(libraries.Movies!)}");
        });
        await Test("TorLink : « Classer comme anime » (et le retour) laisse le titre dans ses collections, Jellyfin en faisant un autre titre", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-reclassify-collections"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data")); var downloads = Path.Combine(dir, "downloads");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, libraries.Movies!, libraries.Series!, libraries.Anime! }) Directory.CreateDirectory(folder);
            System.IO.File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
            var profile = Path.Combine(dir, "profile");
            using var torlink = new TorLinkPlacement(state, new TorLinkImporter(profile)); var importer = torlink.Importer; torlink.Choose(libraries.Movies!, libraries.Series!, libraries.Anime!);
            string show = new('a', 40), film = new('b', 40);
            object Done(string id, string name, string source) { System.IO.File.WriteAllBytes(Path.Combine(downloads, name), new byte[20]); return new { id, name, source, sizeBytes = 20, dir = downloads, completedAt = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds() }; }
            System.IO.File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { Done(show, "Some.Show.S01E01.1080p.mkv", "eztv"), Done(film, "Other.Thing.S01E01.1080p.mkv", "eztv") }));
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            Assert(importer.Find(show) is { State: TorLinkImportState.Imported, Kind: MediaKind.Series } && importer.Find(film) is { State: TorLinkImportState.Imported, Kind: MediaKind.Series }, $"Placed: {importer.Find(show)} / {importer.Find(film)}");

            // Jellyfin, once it has read the library: a title's id follows its place, a title gone leaves its collections.
            var members = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal) { ["c1"] = [], ["c2"] = [], ["other"] = [] };
            var titles = new List<(string Id, string Folder, string Video, bool Film)>(); var refused = new Dictionary<string, HttpStatusCode>(); var added = new List<string>(); var down = false; var old = false;
            string IdOf(string path) => (path.StartsWith(libraries.Anime!, StringComparison.Ordinal) ? "anime-" : path.StartsWith(libraries.Movies!, StringComparison.Ordinal) ? "film-" : "series-") + Path.GetFileName(path).Replace(" ", "");
            void Read()
            {
                titles = [.. new[] { libraries.Movies!, libraries.Series!, libraries.Anime! }.SelectMany(root => Directory.EnumerateDirectories(root)).Select(x => (IdOf(x), x, Directory.EnumerateFiles(x, "*.mkv", SearchOption.AllDirectories).First(), x.StartsWith(libraries.Movies!, StringComparison.Ordinal)))];
                foreach (var held in members.Values) held.RemoveWhere(x => titles.All(t => t.Id != x));
            }
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                var uri = request.RequestUri!; var parts = uri.AbsolutePath.Trim('/').Split('/').Select(Uri.UnescapeDataString).ToArray();
                HttpResponseMessage Say(HttpStatusCode status) => new(status);
                if (down) throw new HttpRequestException("refused");
                if (parts is ["Items", var id, "Collections"])
                    return Task.FromResult(old || titles.All(x => x.Id != id) ? Say(HttpStatusCode.NotFound) : JsonResponse(new { Items = members.Where(x => x.Value.Contains(id)).Select(x => new { Id = x.Key, Name = x.Key, Type = "BoxSet" }) }));
                if (parts is ["Collections", var collection, "Items"] && request.Method == HttpMethod.Post)
                {
                    if (refused.TryGetValue(collection, out var status)) return Task.FromResult(Say(status));
                    var ids = Uri.UnescapeDataString(uri.Query.Split("ids=")[1]); members[collection].Add(ids); added.Add($"{collection}+{ids}"); return Task.FromResult(Say(HttpStatusCode.NoContent));
                }
                if (parts is ["Items"] && uri.Query.Contains("includeItemTypes=Series", StringComparison.Ordinal)) return Task.FromResult(JsonResponse(new { Items = titles.Where(x => !x.Film).Select(x => new { x.Id, Name = x.Id, Type = "Series", Path = x.Folder }) }));
                if (parts is ["Items"]) return Task.FromResult(JsonResponse(new { Items = titles.Select(x => new { Id = x.Film ? x.Id : x.Id + "-e1", Path = x.Video, SeriesId = x.Film ? null : x.Id }) }));
                return Task.FromResult(Say(HttpStatusCode.NoContent));
            }));
            async Task<bool> LookAsync() { await torlink.FindIndexedAsync(client, CancellationToken.None); return await torlink.KeepCollectionsAsync(client, CancellationToken.None); }
            string In(string id) => string.Join(",", members.Where(x => x.Value.Contains(id)).Select(x => x.Key).Order(StringComparer.Ordinal));
            Read(); await LookAsync();
            Assert(importer.Find(show)?.JellyfinId == "series-SomeShow" && added.Count == 0, "Found: " + importer.Find(show)?.JellyfinId);
            members["c1"].Add("series-SomeShow"); members["c2"].Add("series-SomeShow"); members["c2"].Add("series-OtherThing");

            // To anime: nothing before Jellyfin has the title at its new place, then in both its collections again, once.
            await torlink.ReclassifyAsync(show, MediaKind.Anime, client, CancellationToken.None);
            Assert(!await LookAsync() && added.Count == 0, "Put back before Jellyfin has it: " + string.Join(" ", added));
            Read(); Assert(In("series-SomeShow") == "" && In("anime-SomeShow") == "", "Jellyfin keeps the old title");
            Assert(await LookAsync() && In("anime-SomeShow") == "c1,c2" && added.Count == 2, "To anime, in: « " + In("anime-SomeShow") + " »");
            Assert(!await LookAsync() && added.Count == 2 && importer.Find(show)?.Collections is null, "Put back again and again: " + string.Join(" ", added));

            // Back to series, Mira closed before Jellyfin had it. Jellyfin made the title again meanwhile: the id kept is no longer its own.
            importer.MarkAvailable(show, "gone"); added.Clear();
            await torlink.ReclassifyAsync(show, MediaKind.Series, client, CancellationToken.None);
            Assert(new TorLinkImporter(profile).Find(show)?.Collections is { Count: 2 }, "Forgotten once Mira closes");
            Read();
            // Jellyfin restarts: tried again at the next look. A collection deleted, or this account may not: left at that.
            refused["c1"] = HttpStatusCode.ServiceUnavailable; refused["c2"] = HttpStatusCode.Forbidden;
            Assert(!await LookAsync() && importer.Find(show)?.Collections is ["c1"], "Restarting: " + string.Join(",", importer.Find(show)?.Collections ?? []));
            down = true; Assert(!await LookAsync() && importer.Find(show)?.Collections is ["c1"], "No answer: given up"); down = false;
            refused["c1"] = HttpStatusCode.NotFound;
            Assert(!await LookAsync() && importer.Find(show)?.Collections is null && added.Count == 0, "A collection deleted is asked for again");
            refused.Clear();

            // Two moves before Jellyfin has read anything: what waits is kept.
            members["c1"].Add("series-SomeShow");
            await torlink.ReclassifyAsync(show, MediaKind.Anime, client, CancellationToken.None); await torlink.ReclassifyAsync(show, MediaKind.Series, client, CancellationToken.None);
            members["c1"].Clear();
            Assert(await LookAsync() && In("series-SomeShow") == "c1", "There and back at once: « " + In("series-SomeShow") + " »");

            // A film taken for a show, and back.
            foreach (var kind in new[] { MediaKind.Movie, MediaKind.Series })
            {
                await torlink.ReclassifyAsync(film, kind, client, CancellationToken.None);
                Read(); await LookAsync();
                Assert(importer.Find(film) is { JellyfinId: { } now } moved && moved.Kind == kind && In(now) == "c2", $"To {kind}, in: « {In(importer.Find(film)?.JellyfinId ?? "")} » {importer.Find(film)}");
            }
            // Jellyfin older than 12.1, or not answering: the title moves all the same.
            old = true; await torlink.ReclassifyAsync(show, MediaKind.Anime, client, CancellationToken.None);
            Assert(importer.Find(show) is { Kind: MediaKind.Anime, Collections: null }, "Older Jellyfin: " + importer.Find(show));
            old = false; Read(); await LookAsync(); down = true; await torlink.ReclassifyAsync(show, MediaKind.Series, client, CancellationToken.None);
            Assert(importer.Find(show) is { Kind: MediaKind.Series, Collections: null }, "Jellyfin not answering, the title stayed: " + importer.Find(show));
        });
        await Test("TorLink : jamais une deuxième version d’un épisode ou d’un film déjà dans la bibliothèque, ses sous-titres non plus", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-owned");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            void Make(string relative, int size) { var path = Path.Combine(dir, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!); System.IO.File.WriteAllBytes(path, new byte[size]); }
            SourceFile Download(string relative, int size) { Make(Path.Combine("downloads", relative), size); return new(Path.Combine(dir, "downloads", relative), relative, size); }
            string Targets(ImportPlan plan) => string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/')));
            // The library has episode 1 as an .mp4 named otherwise, and a double episode 3-4.
            Make("SERIES/The Bear/Season 03/The.Bear.S03E01.720p.mp4", 10);
            Make("SERIES/The Bear/Season 03/The Bear - S03E03-E04.mkv", 10);
            const string Pack = "The.Bear.S03.1080p.WEB.h264-ETHEL";
            var files = new[] { $"{Pack}/the.bear.s03e01.mkv", $"{Pack}/the.bear.s03e02.mkv", $"{Pack}/the.bear.s03e03.mkv", $"{Pack}/the.bear.s03e01.en.srt", $"{Pack}/the.bear.s03e02.en.srt" }.Select(x => Download(x, 20)).ToList();
            var plan = MediaPlanner.Plan(Pack, null, files, libraries);
            Assert(Targets(plan) == "SERIES/The Bear/Season 03/The Bear - S03E02.mkv | SERIES/The Bear/Season 03/The Bear - S03E02.en.srt"
                && plan.Notes.Contains("2 épisodes déjà dans la bibliothèque laissés dans tes téléchargements"), "Episodes held: " + Targets(plan) + " / " + string.Join(", ", plan.Notes));
            // Placed, then planned again (a new attempt): its own file is no other version.
            var result = await MediaImporter.ExecuteAsync(plan, ImportMode.Share);
            var again = MediaPlanner.Plan(Pack, null, files, libraries);
            Assert(result.Placed.Count == 2 && Targets(again) == Targets(plan), "A new attempt took Mira's own file for another version: " + Targets(again));
            // Everything there: nothing placed, said why, final.
            var owned = MediaPlanner.Plan("The.Bear.S03E01.1080p.WEB.h264-ETHEL.mkv", null, [Download("The.Bear.S03E01.1080p.WEB.h264-ETHEL.mkv", 30)], libraries);
            Assert(owned.Ignored?.Contains("deuxième version") == true && owned.Operations.Count == 0, "Episode held: " + owned.Ignored);
            // A film whose folder holds its feature under another name; a trailer or a small clip is no feature.
            Make("FILMS/Dune (2021)/Dune.2021.720p.mkv", 60_000_000);
            var dune = MediaPlanner.Plan("Dune.2021.2160p.REMUX.mkv", null, [Download("Dune.2021.2160p.REMUX.mkv", 100)], libraries);
            Make("FILMS/Sintel (2010)/Sintel (2010)-trailer.mkv", 60_000_000);
            var sintel = MediaPlanner.Plan("Sintel.2010.1080p.mkv", null, [Download("Sintel.2010.1080p.mkv", 100)], libraries);
            Assert(dune.Ignored is not null && sintel.Ignored is null && Targets(sintel) == "FILMS/Sintel (2010)/Sintel (2010).mkv", $"Film held: {dune.Ignored} / {Targets(sintel)}");
            // The same film placed under its English name: Jellyfin's movie.nfo names it in French, with its year one off (2026-12-05).
            Make("FILMS/Jack and the Cuckoo-Clock Heart (2014)/Jack and the Cuckoo-Clock Heart (2014).mkv", 60_000_000);
            System.IO.File.WriteAllText(Path.Combine(dir, "FILMS/Jack and the Cuckoo-Clock Heart (2014)/movie.nfo"),
                "<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>\n<movie>\n  <plot><![CDATA[Né le jour le plus froid du monde…]]></plot>\n  <title>Jack et la mécanique du cœur</title>\n  <originaltitle>Jack et la mécanique du cœur</originaltitle>\n  <year>2014</year>\n  <premiered>2014-01-29</premiered>\n</movie>\n");
            const string Vf = "Jack et la mécanique du coeur (2013) VOF 1080p BluRay DTS-HD MA 5.1 x265-k7.mkv";
            var jack = MediaPlanner.Plan(Vf, "qbittorrent", [Download(Vf, 100)], libraries);
            // Another film of the same name, years apart, and one never placed: each its own folder.
            var remake = MediaPlanner.Plan("Jack.et.la.mecanique.du.coeur.1990.1080p.mkv", null, [Download("Jack.et.la.mecanique.du.coeur.1990.1080p.mkv", 100)], libraries);
            Assert(jack.Ignored?.Contains("deuxième version") == true && jack.Operations.Count == 0 && Targets(remake) == "FILMS/Jack et la mecanique du coeur (1990)/Jack et la mecanique du coeur (1990).mkv",
                $"Film under another name: {jack.Ignored} {Targets(jack)} / {Targets(remake)}");
            Assert(ReleaseName.Key("Jack et la Mécanique du Cœur (2014)") == ReleaseName.Key("Jack.et.la.Mecanique.du.Coeur"), "œ and oe: " + ReleaseName.Key("Jack et la Mécanique du Cœur"));
        });
        await Test("TorLink : noms de l’audit du 2026-11-19 (batch « S2 - 01~11 », « -720p », OVA, « - 00 », « Final Season », collections, homonymes, « Staffel 1 »)", () =>
        {
            var dir = Path.Combine(testRoot, "torlink-audit");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            void Make(string relative) { var path = Path.Combine(dir, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!); System.IO.File.WriteAllBytes(path, new byte[10]); }
            SourceFile Download(string relative, long size = 1_000_000_000) => new(Path.Combine(dir, "downloads", relative), relative, size);
            string Targets(ImportPlan plan) => string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/')));
            string First(ImportPlan plan) => plan.Operations.Count == 0 ? "" : Path.GetRelativePath(dir, plan.Operations[0].Destination).Replace('\\', '/');
            // R1: a batch of season 2 numbered from 01, its files without the season.
            const string Oshi = "[Judas] Oshi no Ko S2 - 01~11 [Batch]";
            var oshi = MediaPlanner.Plan(Oshi, "nyaa", Enumerable.Range(1, 11).Select(i => Download($"{Oshi}/[Judas] Oshi no Ko - {i:00}.mkv")).ToList(), libraries);
            Assert(First(oshi) == "ANIME/Oshi no Ko/Season 02/Oshi no Ko - S02E01.mkv" && ReleaseName.Season(Oshi) == 2, "R1: " + First(oshi));
            Assert(ReleaseName.Season("Show.S01-S03.1080p") is null && ReleaseName.Season("Show Season 1-2 [Batch]") is null, "Season ranges");
            // R4: an episode held under its number alone, in its season's folder.
            Make("ANIME/Sousou no Frieren/Season 01/[SubsPlease] Sousou no Frieren - 05 (1080p).mkv");
            Assert(MediaPlanner.Plan("[Erai-raws] Sousou no Frieren - 05 [1080p]", "nyaa", [Download("[Erai-raws] Sousou no Frieren - 05 [1080p].mkv")], libraries).Ignored is not null, "R4: held episode added again");
            // R5, R13.
            Assert(ReleaseName.Episode("Show.S01E05-720p.WEB", false)?.Label == "S01E05" && ReleaseName.Episode("Show.S01E01E02E03.1080p", false)?.Label == "S01E01-E03"
                && ReleaseName.Episode("Show.S01E01-E02.1080p", false)?.Label == "S01E01-E02", "R5, R13");
            // R7: the final season of a show already there, after its last season; « Cour 2 » keeps its number in the title.
            Make("ANIME/Shingeki no Kyojin/Season 03/Shingeki no Kyojin - S03E01.mkv");
            var final = MediaPlanner.Plan("[SubsPlease] Shingeki no Kyojin - The Final Season - 01 (1080p)", "nyaa", [Download("[SubsPlease] Shingeki no Kyojin - The Final Season - 01 (1080p).mkv")], libraries);
            Assert(First(final) == "ANIME/Shingeki no Kyojin/Season 04/Shingeki no Kyojin - S04E01.mkv", "R7: " + First(final));
            Assert(ReleaseName.Show("[SubsPlease] Jujutsu Kaisen Cour 2 - 03 (1080p)").Title == "Jujutsu Kaisen Cour 2" && ReleaseName.Show("Show Name - Season 2 - 05").Title == "Show Name", "Cour 2");
            // R8, R12: an OVA and an episode « 00 » are specials, numbered after those held.
            Make("ANIME/Kaguya-sama/Season 00/Kaguya-sama - S00E01.mkv");
            var ova = MediaPlanner.Plan("Kaguya-sama - OVA (1080p)", null, [Download("Kaguya-sama - OVA (1080p).mkv")], libraries);
            var zero = MediaPlanner.Plan("[SubsPlease] Mushoku Tensei S2 - 00 (1080p)", "nyaa", [Download("[SubsPlease] Mushoku Tensei S2 - 00 (1080p).mkv")], libraries);
            Assert(First(ova) == "ANIME/Kaguya-sama/Season 00/Kaguya-sama - S00E02.mkv" && First(zero) == "ANIME/Mushoku Tensei/Season 00/Mushoku Tensei - S00E01.mkv", $"R8, R12: {First(ova)} / {First(zero)}");
            Assert(ReleaseName.Season("Steins;Gate Season 1 + OVA + Movie Batch") == 1, "OVA beside a season");
            // R10: a collection of films without their years.
            const string Toy = "Toy Story 1-4 Collection 1080p";
            var toy = MediaPlanner.Plan(Toy, null, new[] { "Toy Story", "Toy Story 2", "Toy Story 3", "Toy Story 4" }.Select(x => Download($"{Toy}/{x}.mkv", 2_000_000_000)).ToList(), libraries);
            Assert(toy.Kind == MediaKind.Movie && toy.Folders.Count == 4 && !Targets(toy).Contains("version"), "R10: " + Targets(toy));
            // R11: « (101-110) » are the episodes' own numbers.
            const string Naruto = "Naruto Season 1 (101-110)";
            var naruto = MediaPlanner.Plan(Naruto, null, Enumerable.Range(101, 10).Select(i => Download($"{Naruto}/Naruto - {i}.mkv")).ToList(), libraries);
            Assert(First(naruto) == "SERIES/Naruto/Season 01/Naruto - S01E101.mkv", "R11: " + First(naruto));
            // R14: homonyms, a year one off.
            Directory.CreateDirectory(Path.Combine(dir, "SERIES", "Doctor Who (1963)")); Directory.CreateDirectory(Path.Combine(dir, "SERIES", "Doctor Who (2005)"));
            Assert(First(MediaPlanner.Plan("Doctor.Who.S01E01.1080p", null, [Download("Doctor.Who.S01E01.1080p.mkv")], libraries)).StartsWith("SERIES/Doctor Who (2005)/", StringComparison.Ordinal)
                && First(MediaPlanner.Plan("Doctor.Who.2006.S02E01.1080p", null, [Download("Doctor.Who.2006.S02E01.1080p.mkv")], libraries)).StartsWith("SERIES/Doctor Who (2005)/", StringComparison.Ordinal), "R14");
            // R15, R16: « Staffel 1 », « Temporada 1 » are season folders; a double episode held holds both.
            Make("SERIES/Dark/Staffel 1/Dark.S01E01.720p.mkv");
            Make("SERIES/Lost/Temporada 1/Lost - S01E03-E04.mkv");
            Assert(First(MediaPlanner.Plan("Dark.S01E02.1080p", null, [Download("Dark.S01E02.1080p.mkv")], libraries)) == "SERIES/Dark/Staffel 1/Dark - S01E02.mkv"
                && MediaPlanner.Plan("Dark.S01E01.1080p", null, [Download("Dark.S01E01.1080p.mkv")], libraries).Ignored is not null
                && MediaPlanner.Plan("Lost.S01E04.1080p", null, [Download("Lost.S01E04.1080p.mkv")], libraries).Ignored is not null, "R15, R16");
            return Task.CompletedTask;
        });
        await Test("TorLink : les épisodes spéciaux rejoignent leur série sous le numéro que dit la release (« Haikyu!! Land vs. Air | Riku vs. Kuu - S00E08-E09 »)", () =>
        {
            // On the Dell (2026-12-26): a second « Haikyu!! » in the anime, with S00E01 and S00E02 (« The Arrival of Lev », a film)
            // for TheTVDB's S00E08 and S00E09, beside the show with its four seasons.
            var dir = Path.Combine(testRoot, "torlink-specials");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            void Make(string relative) { var path = Path.Combine(dir, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!); System.IO.File.WriteAllBytes(path, new byte[10]); }
            string Plan(string name, params string[] files)
            {
                var plan = MediaPlanner.Plan(name, null, files.Select(x => new SourceFile(Path.Combine(dir, "downloads", x), x, 3_300_000_000)).ToList(), libraries);
                return string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/')));
            }
            void Same(string got, string expected) => Assert(got == expected, $"{got}\nexpected: {expected}");
            const string Release = "[sam] Haikyu!! Land vs. Air | Haikyuu!!: Riku vs. Kuu - S00E08-E09 v3 (OVA) (BD 1080p HEVC x265 10-bit FLAC) [Dual-Audio]";
            const string First = "[sam] Haikyuu!! Land vs. Air v3 [BD 1080p FLAC]/[sam] Haikyuu!! Land vs. Air - 01v3 [BD 1080p FLAC] [9213B3A3].mkv", Second = "[sam] Haikyuu!! Land vs. Air v3 [BD 1080p FLAC]/[sam] Haikyuu!! Land vs. Air - 02v3 [BD 1080p FLAC] [0E7AF213].mkv";
            // Without the show: a folder under one of its two names, never both.
            Same(Plan(Release, First, Second), "ANIME/Haikyu!! Land vs. Air/Season 00/Haikyu!! Land vs. Air - S00E08.mkv | ANIME/Haikyu!! Land vs. Air/Season 00/Haikyu!! Land vs. Air - S00E09.mkv");
            Make("SERIES/Haikyu!!/Season 01/Haikyu!! - S01E01.mkv");
            Same(Plan(Release, First, Second), "SERIES/Haikyu!!/Season 00/Haikyu!! - S00E08.mkv | SERIES/Haikyu!!/Season 00/Haikyu!! - S00E09.mkv");
            // One of the two alone (« Choose the episodes… »), and its subtitles beside it.
            Same(Plan(Release, Second, Second.Replace(".mkv", ".en.ass")), "SERIES/Haikyu!!/Season 00/Haikyu!! - S00E09.mkv | SERIES/Haikyu!!/Season 00/Haikyu!! - S00E09.en.ass");
            // The numbers its files give: the release's own, those of the show from its start, or the ones after « - ».
            Make("ANIME/Show Name/Season 01/Show Name - S01E01.mkv");
            Same(Plan("[Grp] Show Name S02E05-E06 [1080p]", "x/[Grp] Show Name - 05.mkv", "x/[Grp] Show Name - 06.mkv"), "ANIME/Show Name/Season 02/Show Name - S02E05.mkv | ANIME/Show Name/Season 02/Show Name - S02E06.mkv");
            Same(Plan("[Grp] Show Name S02E05-E06 [1080p]", "x/[Grp] Show Name - 17.mkv", "x/[Grp] Show Name - 18.mkv"), "ANIME/Show Name/Season 02/Show Name - S02E05.mkv | ANIME/Show Name/Season 02/Show Name - S02E06.mkv");
            Same(Plan("[Grp] Show Name S00E03 (OVA) [1080p]", "x/[Grp] Show Name - 01.mkv"), "ANIME/Show Name/Season 00/Show Name - S00E03.mkv");
            Same(Plan("[Grp] Show Name S02E01-E12 [1080p]", "x/[Grp] Show Name - 05.mkv"), "ANIME/Show Name/Season 02/Show Name - S02E05.mkv");
            // Never when a file says its own, nor for a range Mira cannot read as one.
            Same(Plan("Show Name S02E05-E06 1080p", "x/Show.Name.S02E07.mkv", "x/Show.Name.S02E08.mkv"), "ANIME/Show Name/Season 02/Show Name - S02E07.mkv | ANIME/Show Name/Season 02/Show Name - S02E08.mkv");
            Assert(ReleaseName.Code("Show S02E05~12") is null && ReleaseName.Code("Show S01 + S00E01-E03") is null && ReleaseName.Code("Show S01E01-E12 + S00E01") is null
                && ReleaseName.Code("Show S01E01-E12 + OVA")?.Label == "S01E01-E12" && ReleaseName.Code("Show.S02E05.720p") is { Season: 2, Episode: 5, LastEpisode: null }, "The release's own numbers");
            // Specials named after their show: joined when a sign closes the show's name, never by a space alone.
            Make("ANIME/Shingeki no Kyojin/Season 01/Shingeki no Kyojin - S01E01.mkv"); Make("ANIME/Naruto/Season 01/Naruto - S01E01.mkv");
            Same(Plan("[Judas] Shingeki no Kyojin - Lost Girls (OVA) [BD 1080p]", "x/[Judas] Shingeki no Kyojin - Lost Girls - 01.mkv"), "ANIME/Shingeki no Kyojin/Season 00/Shingeki no Kyojin - S00E01.mkv");
            // Numbered by its group: after the specials already there, never taken for one of them, its subtitles with it; tried
            // again, where the first attempt put it.
            Make("ANIME/Shingeki no Kyojin/Season 00/Shingeki no Kyojin - S00E01.mkv"); Make("ANIME/Shingeki no Kyojin/Season 00/Shingeki no Kyojin - S00E02 - Other.mkv");
            const string Lost = "x/[Judas] Shingeki no Kyojin - Lost Girls - 0";
            Same(Plan("[Judas] Shingeki no Kyojin - Lost Girls (OVA) [BD 1080p]", Lost + "1.mkv", Lost + "2.mkv", Lost + "2.en.ass"), "ANIME/Shingeki no Kyojin/Season 00/Shingeki no Kyojin - S00E03.mkv | ANIME/Shingeki no Kyojin/Season 00/Shingeki no Kyojin - S00E04.mkv | ANIME/Shingeki no Kyojin/Season 00/Shingeki no Kyojin - S00E04.en.ass");
            Make("ANIME/Shingeki no Kyojin/Season 00/Shingeki no Kyojin - S00E03.mkv");
            var again = MediaPlanner.Plan("[Judas] Shingeki no Kyojin - Lost Girls (OVA) [BD 1080p]", null, [new SourceFile(Path.Combine(dir, "downloads", Lost + "1.mkv"), Lost + "1.mkv", 11), new SourceFile(Path.Combine(dir, "downloads", Lost + "2.mkv"), Lost + "2.mkv", 12)], libraries,
                placed: [new TorLinkImportedFile(Lost + "1.mkv", Path.Combine(dir, "ANIME", "Shingeki no Kyojin", "Season 00", "Shingeki no Kyojin - S00E03.mkv"), "video")]);
            Assert(again.Operations.Select(x => Path.GetFileNameWithoutExtension(x.Destination)).SequenceEqual(["Shingeki no Kyojin - S00E03", "Shingeki no Kyojin - S00E04"]), "Tried again: " + string.Join(" | ", again.Operations.Select(x => x.Destination)));
            Same(Plan("[Grp] Naruto Shippuden - OVA [1080p]", "x/[Grp] Naruto Shippuden - OVA - 01.mkv"), "ANIME/Naruto Shippuden/Season 00/Naruto Shippuden - S00E01.mkv");
            Same(Plan("[Grp] Naruto: Shippuden - 01 [1080p]", "x/[Grp] Naruto Shippuden - 01.mkv"), "ANIME/Naruto - Shippuden/Season 01/Naruto - Shippuden - S01E01.mkv");
            return Task.CompletedTask;
        });
        await Test("TorLink : une release qui donne deux titres (« Kusuriya no Hitorigoto | The Apothecary Diaries ») : la série déjà là, sinon un seul des deux", () =>
        {
            var dir = Path.Combine(testRoot, "torlink-two-titles");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            string Plan(string name, params string[] files)
            {
                var plan = MediaPlanner.Plan(name, null, files.Select(x => new SourceFile(Path.Combine(dir, "downloads", x), x, 1_400_000_000)).ToList(), libraries);
                return string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/')));
            }
            void Same(string got, string expected) => Assert(got == expected, $"{got}\nexpected: {expected}");
            const string Kusuriya = "[Judas] Kusuriya no Hitorigoto | The Apothecary Diaries - S02E05 [1080p]", File = "[Judas] Kusuriya no Hitorigoto - S02E05.mkv";
            Same(Plan(Kusuriya, File), "ANIME/Kusuriya no Hitorigoto/Season 02/Kusuriya no Hitorigoto - S02E05.mkv");
            Directory.CreateDirectory(Path.Combine(dir, "ANIME", "The Apothecary Diaries"));
            Same(Plan(Kusuriya, File), "ANIME/The Apothecary Diaries/Season 02/The Apothecary Diaries - S02E05.mkv");
            Same(Plan("[Judas] Kusuriya no Hitorigoto - S02E05 [1080p] | The Apothecary Diaries", File), "ANIME/The Apothecary Diaries/Season 02/The Apothecary Diaries - S02E05.mkv");
            Same(Plan("[Grp] Sousou no Frieren / Frieren: Beyond Journey's End - S01 [1080p]", "x/[Grp] Sousou no Frieren - 01.mkv"), "ANIME/Sousou no Frieren/Season 01/Sousou no Frieren - S01E01.mkv");
            Same(Plan("[Grp] Kimi no Na wa | Your Name (2016) [BD 1080p]", "[Grp] Kimi no Na wa (2016).mkv"), "FILMS/Kimi no Na wa (2016)/Kimi no Na wa (2016).mkv");
            // A slash without spaces is the title's own; what names nothing is no title.
            Assert(ReleaseName.Show("Fate/stay night - 05").Title == "Fate/stay night" && ReleaseName.Show("Show Name (2011) | Other Name - S01") == ("Show Name", 2011) && ReleaseName.Show("Show Name | Other Name (2011) - S01") == ("Show Name", 2011)
                && ReleaseName.AlternateTitles("[Grp] Show Name S01 | 1080p | Dual Audio | Other Name").SequenceEqual(["Other Name"]), "Two titles");
            return Task.CompletedTask;
        });
        await Test("TorLink : un pack pris en plusieurs fois : un fichier déjà rangé garde sa place et son numéro, les suivants le suivent (B4-7, B7-8)", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-pack-again"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data")); var downloads = Path.Combine(dir, "downloads");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, libraries.Movies!, libraries.Series!, libraries.Anime! }) Directory.CreateDirectory(folder);
            var importer = new TorLinkImporter(Path.Combine(dir, "profile")); var history = new List<object>(); var size = 20;
            async Task<TorLinkImportEntry> Place(char c, string pack, params string[] files)
            {
                foreach (var file in files) { var path = Path.Combine(downloads, pack, file); Directory.CreateDirectory(Path.GetDirectoryName(path)!); System.IO.File.WriteAllBytes(path, new byte[size++]); }
                var id = new string(c, 40);
                if (importer.Find(id) is null) history.Add(new { id, name = pack, source = "nyaa", sizeBytes = 20, dir = downloads, completedAt = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds() });
                System.IO.File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(history));
                await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true, requested: new HashSet<string> { id });
                return importer.Find(id)!;
            }
            string All(string show) => string.Join(" | ", Directory.EnumerateFiles(Path.Combine(libraries.Anime!, show), "*", SearchOption.AllDirectories).Select(x => Path.GetRelativePath(Path.Combine(libraries.Anime!, show), x).Replace('\\', '/')).Order(StringComparer.Ordinal));
            // « Season 1-2 » numbered 1 to 5, a first season of 2: once the third is Jellyfin's S02E01, the next ones follow it.
            const string Pack = "[Grp] Show Name (Season 1-2) [Batch]";
            var entry = await Place('a', Pack, "[Grp] Show Name - 01.mkv", "[Grp] Show Name - 02.mkv", "[Grp] Show Name - 03.mkv", "[Grp] Show Name - 03.en.ass");
            Assert(All("Show Name") == "Season 01/Show Name - S01E01.mkv | Season 01/Show Name - S01E02.mkv | Season 01/Show Name - S01E03.en.ass | Season 01/Show Name - S01E03.mkv", "First: " + All("Show Name") + " " + entry.Message);
            var renames = entry.Files.Where(x => x.Destination.Contains("S01E03")).Select(x => (x.Destination, x.Destination.Replace("Season 01", "Season 02").Replace("S01E03", "S02E01"))).ToList();
            foreach (var (from, to) in renames) { Directory.CreateDirectory(Path.GetDirectoryName(to)!); System.IO.File.Move(from, to); }
            importer.MarkRenumbered(entry.Id, renames);
            const string Whole = "Season 01/Show Name - S01E01.mkv | Season 01/Show Name - S01E02.mkv | Season 02/Show Name - S02E01.en.ass | Season 02/Show Name - S02E01.mkv | Season 02/Show Name - S02E02.en.ass | Season 02/Show Name - S02E02.mkv";
            entry = await Place('a', Pack, "[Grp] Show Name - 04.mkv", "[Grp] Show Name - 04.en.ass");
            Assert(All("Show Name") == Whole && entry.State == TorLinkImportState.Imported && !entry.NumbersChecked, "Second: " + All("Show Name") + " " + entry.State + " " + entry.Message);
            // Asked again with nothing new: nothing moves, nothing doubles, its numbers stay as they are.
            importer.MarkNumbersChecked(entry.Id);
            entry = await Place('a', Pack);
            Assert(All("Show Name") == Whole && entry.State == TorLinkImportState.Imported && entry.NumbersChecked && entry.Files.Count == 6, "Third: " + All("Show Name") + " " + entry.State + " " + entry.Files.Count);
            // « Classer comme série »: the same numbers there.
            var (moved, _) = await importer.ReclassifyAsync(entry.Id, MediaKind.Series, libraries);
            Assert(string.Join(" | ", moved!.Files.Select(x => Path.GetRelativePath(Path.Combine(libraries.Series!, "Show Name"), x.Destination).Replace('\\', '/')).Order(StringComparer.Ordinal)) == Whole, "Reclassified: " + string.Join(" | ", moved.Files.Select(x => x.Destination)));
            // Specials without a number: each keeps the one Mira gave it, a new one comes after them, whatever its name.
            foreach (var x in new[] { "Season 01/Other Show - S01E01.mkv", "Season 00/Other Show - S00E01.mkv" }) { var path = Path.Combine(libraries.Anime!, "Other Show", x); Directory.CreateDirectory(Path.GetDirectoryName(path)!); System.IO.File.WriteAllBytes(path, new byte[5]); }
            await Place('b', "[Grp] Other Show - OVA [1080p]", "[Grp] Other Show - OVA - Beach.mkv");
            await Place('b', "[Grp] Other Show - OVA [1080p]", "[Grp] Other Show - OVA - Arcade.mkv", "[Grp] Other Show - OVA - Winter.mkv");
            var specials = importer.Find(new string('b', 40))!;
            string Number(string name) => ReleaseName.Episode(Path.GetFileName(specials.Files.Single(x => x.RelativePath.Contains(name)).Destination), allowAbsolute: false)!.Label;
            Assert(All("Other Show").Split(" | ").Length == 5 && (Number("Beach"), Number("Arcade"), Number("Winter")) == ("S00E02", "S00E03", "S00E04"), "Specials: " + All("Other Show"));
        });
        await Test("TorLink : « 01 - Titre » sans rien d’autre : une série quand ses vidéos durent moins d’une heure, sinon des films, d’après les fichiers eux-mêmes", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-numbers-lasting"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data")); var downloads = Path.Combine(dir, "downloads");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, libraries.Movies!, libraries.Series!, libraries.Anime! }) Directory.CreateDirectory(folder);
            var importer = new TorLinkImporter(Path.Combine(dir, "profile")); var history = new List<object>();
            async Task<string> Place(char c, string pack, int minutes, params string[] files)
            {
                Directory.CreateDirectory(Path.Combine(downloads, pack));
                foreach (var file in files) System.IO.File.WriteAllBytes(Path.Combine(downloads, pack, file), LivePlayTests.Lasting(minutes * 60));
                var id = new string(c, 40);
                history.Add(new { id, name = pack, source = "x1337", sizeBytes = 20, dir = downloads, completedAt = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds() });
                System.IO.File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(history));
                await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true, requested: new HashSet<string> { id });
                return string.Join(" | ", importer.Find(id)!.Files.Select(x => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/')).Order(StringComparer.Ordinal));
            }
            var show = await Place('a', "Harbour Lights", 26, "01 - The Start.mp4", "02 - The Rest.mp4");
            Assert(show == "SERIES/Harbour Lights/Season 01/Harbour Lights - S01E01.mp4 | SERIES/Harbour Lights/Season 01/Harbour Lights - S01E02.mp4", show);
            var films = await Place('b', "Old Heroes", 112, "01 - The Harbour.mp4", "02 - The Lights.mp4");
            Assert(films.StartsWith("FILMS/", StringComparison.Ordinal) && !films.Contains("SERIES/"), films);
        });
        await Test("TorLink : « 5-01 - Titre » est l’épisode 1 de la saison 5, et un téléchargement que Mira n’arrive pas à ranger n’arrête pas les autres (S-C1)", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-season-dash");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            foreach (var folder in new[] { libraries.Movies!, libraries.Series!, libraries.Anime! }) Directory.CreateDirectory(folder);
            string Plan(string name, params string[] files)
            {
                var plan = MediaPlanner.Plan(name, null, files.Select(x => new SourceFile(Path.Combine(dir, "downloads", x), x, 400_000_000)).ToList(), libraries);
                return string.Join(" | ", plan.Operations.Select(x => Path.GetFileNameWithoutExtension(x.Destination).Split(" - ")[^1] + (x.Role == "subtitle" ? " sub" : "")));
            }
            void Same(string got, string expected) => Assert(got == expected, $"{got}\nexpected: {expected}");
            // « Episodes 5 to 1 »: the whole download stayed on « Importing » for good.
            Same(Plan("Friends Season 5", "Friends Season 5/5-01 - The One After Ross Says Rachel.mkv", "Friends Season 5/5-02 - The One with All the Kissing.mkv", "Friends Season 5/5-07 - The One Where Ross Moves In.mkv", "Friends Season 5/5-07 - The One Where Ross Moves In.en.srt"), "S05E01 | S05E02 | S05E07 | S05E07.en sub");
            Same(Plan("The.Simpsons.S12", "The.Simpsons.S12/12-01 Treehouse of Horror XI.mkv", "The.Simpsons.S12/12-02 A Tale of Two Springfields.mkv"), "S12E01 | S12E02");
            Same(Plan("Doctor Who Season 4", "4-1 Partners in Crime.avi"), "S04E01");
            // Every one was episode 3: one placed, the others left as its doubles.
            Same(Plan("Buffy Season 3", "Buffy Season 3/03-01 - Anne.mkv", "Buffy Season 3/03-02 - Dead Man's Party.mkv", "Buffy Season 3/03-03 - Faith, Hope and Trick.mkv", "Buffy Season 3/03-04 - Beauty and the Beasts.mkv"), "S03E01 | S03E02 | S03E03 | S03E04");
            Same(Plan("Buffy Season 1", "Buffy - 1-01 - Welcome.mkv", "Buffy - 1-02 - The Harvest.mkv", "Buffy - 1-03 - The Witch.mkv"), "S01E01 | S01E02 | S01E03");
            Same(Plan("Buffy Complete", "Buffy/Season 1/1-01 Welcome.mkv", "Buffy/Season 1/1-02 The Harvest.mkv", "Buffy/Season 2/2-01 When She Was Bad.mkv", "Buffy/Season 2/2-02 Some Assembly Required.mkv"), "S01E01 | S01E02 | S02E01 | S02E02");
            // Two episodes in one file stay so.
            Same(Plan("Buffy Season 1", "01-02 - Welcome to the Hellmouth.mkv", "03 - The Witch.mkv", "04 - Teacher's Pet.mkv"), "S01E01-E02 | S01E03 | S01E04");
            Same(Plan("Buffy Season 1", "01-03 - Long Pilot.mkv", "04 - Teacher's Pet.mkv", "05 - Never Kill a Boy.mkv"), "S01E01-E03 | S01E04 | S01E05");
            Same(Plan("Buffy Season 3", "01-02 - A.mkv", "03-04 - B.mkv", "05-06 - C.mkv"), "S03E01-E02 | S03E03-E04 | S03E05-E06");
            Same(Plan("Buffy Season 3", "03-04 - B.mkv"), "S03E03-E04");
            // A second number that can be neither: the first one alone, never an error.
            Same(Plan("Buffy Season 3", "07-02 - A.mkv"), "S03E07");
            Assert(ReleaseName.Episode("Show - 07-02", allowAbsolute: true) is { Episode: 7, LastEpisode: null } && ReleaseName.Episode("Show.E07-E02", allowAbsolute: true) is { Episode: 7, LastEpisode: null }, "A range the wrong way round");
            // An error nobody foresaw in one download: said, kept, and the next one is placed.
            var downloads = Path.Combine(dir, "downloads"); var importer = new TorLinkImporter(Path.Combine(dir, "profile"));
            foreach (var name in new[] { "Bad.Film.2010.mkv", "Good.Film.2011.mkv" }) { Directory.CreateDirectory(downloads); System.IO.File.WriteAllBytes(Path.Combine(downloads, name), new byte[7]); }
            var source = new BrokenDownload([new(new string('a', 40), "Bad.Film.2010.mkv", "yts", 7, downloads, importer.Baseline.AddSeconds(5)), new(new string('b', 40), "Good.Film.2011.mkv", "yts", 7, downloads, importer.Baseline.AddSeconds(6))]);
            Assert(await importer.ProcessAsync(source, libraries, ImportMode.KeepSeeding, automatic: true) == 2, "Both looked at");
            var (bad, good) = (importer.Find(new string('a', 40))!, importer.Find(new string('b', 40))!);
            Assert(good.State == TorLinkImportState.Imported && System.IO.File.Exists(good.Files[0].Destination), "The next one: " + good.State);
            Assert(bad.State == TorLinkImportState.Failed && bad.RetryAt is null && bad.Message is { Length: > 0 } && !TorLinkImporter.RetryDue(bad, DateTimeOffset.UtcNow.AddDays(1)), "The first one: " + bad.State + " " + bad.Message);
            Assert(System.IO.File.ReadAllText(Path.Combine(dir, "profile", "errors.log")).Contains("InvalidOperationException"), "Written down");
            // Asked again once it can be read (« Try again », a newer Mira): placed.
            source.Broken = false;
            await importer.ProcessAsync(source, libraries, ImportMode.KeepSeeding, automatic: true, requested: new HashSet<string> { bad.Id });
            Assert(importer.Find(bad.Id)!.State == TorLinkImportState.Imported, "Tried again");
        });
        await Test("TorLink : « 01 - 3 Idiots » est l’épisode 1, « Lupin S1 - 01 » dit sa saison même dans un paquet au nom nu", () =>
        {
            var dir = Path.Combine(testRoot, "torlink-number-titles");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            string Plan(string name, params string[] files)
            {
                var plan = MediaPlanner.Plan(name, null, files.Select(x => new SourceFile(Path.Combine(dir, "downloads", x), x, 400_000_000)).ToList(), libraries);
                return plan.Kind + ": " + string.Join(" | ", plan.Operations.Select(x => Path.GetFileNameWithoutExtension(x.Destination)));
            }
            void Same(string got, string expected) => Assert(got == expected, $"{got}\nexpected: {expected}");
            // An episode's title that starts with a number: never « episodes 1 to 3 », which hid the second and the third.
            Same(Plan("[Grp] Dr. Stone", "[Grp] Dr. Stone - 01 - 3 Idiots.mkv", "[Grp] Dr. Stone - 02 - Other.mkv", "[Grp] Dr. Stone - 03 - 24 Hours Left [1080p].mkv"), "Anime: Dr Stone - S01E01 | Dr Stone - S01E02 | Dr Stone - S01E03");
            Same(Plan("Some Show Season 1", "01 - 24 Hours.mkv", "02 - 100 Years.mkv", "03 - Other.mkv"), "Series: Some Show - S01E01 | Some Show - S01E02 | Some Show - S01E03");
            Same(Plan("Some Show Season 1", "01 - 24 Hours.mkv"), "Series: Some Show - S01E01");
            Same(Plan("24 Season 1", "24 - 05.mkv", "24 - 06 - 12 Noon.mkv"), "Series: 24 - S01E05 | 24 - S01E06");
            // Already there under such a name, put by hand: never a second version.
            var hand = Path.Combine(dir, "SERIES", "Hand Show", "Season 01", "01 - 24 Hours.mkv"); Directory.CreateDirectory(Path.GetDirectoryName(hand)!); System.IO.File.WriteAllText(hand, "");
            Same(Plan("Hand.Show.S01.1080p", "Hand.Show.S01E01.mkv", "Hand.Show.S01E02.mkv"), "Series: Hand Show - S01E02");
            // Two episodes in one file, spaced as well: nothing follows, a tag, or their title after a dash.
            foreach (var (name, last) in new (string, int?)[] { ("[Grp] Show - 01 - 02", 2), ("[Grp] Show - 01 - 02 [1080p]", 2), ("[Grp] Show - 01 - 02 1080p", 2), ("[Grp] Show - 01 - 02 VOSTFR", 2), ("[Grp] Show - 01 - 02 - The Two of Them", 2), ("[Grp] Show - 01-02 The Two of Them", 2), ("[Grp] Show - 01 ~ 02 The Two of Them", 2), ("[Grp] Show - 01 - 12 Complete", 12), ("[Grp] Show - 01 - 3 Idiots", null), ("[Grp] Show - 01 - 100 Years", null) })
                Assert(ReleaseName.Episode(name, allowAbsolute: true) is { Episode: 1 } read && read.LastEpisode == last, name + ": " + ReleaseName.Episode(name, allowAbsolute: true));
            // A pasted link that says the show and nothing else: a film in two versions before.
            Same(Plan("Lupin", "Lupin/Lupin S1 - 01.mkv", "Lupin/Lupin S1 - 02.mkv"), "Series: Lupin - S01E01 | Lupin - S01E02");
            Same(Plan("Lupin", "Lupin/Lupin Season 2 - 01.mkv", "Lupin/Lupin Season 2 - 02-03.mkv"), "Series: Lupin - S02E01 | Lupin - S02E02-E03");
            Same(Plan("Some Film 2010", "Some Film 2010/Some Film - 01.mkv"), "Movie: Some Film (2010)");
            // Names Windows keeps for itself, with something after a dot too.
            Assert((ReleaseName.SafeName("Con"), ReleaseName.SafeName("Aux.sample"), ReleaseName.SafeName("Contact.1997")) == ("Con_", "Aux_.sample", "Contact.1997"), "Reserved: " + ReleaseName.SafeName("Aux.sample"));
            return Task.CompletedTask;
        });
        await Test("TorLink : les bonus de deux saisons, un Blu-ray complet, une série homonyme, un épisode double à moitié là", () =>
        {
            var dir = Path.Combine(testRoot, "torlink-second-wave");
            var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            void Make(string relative, string text = "") { var path = Path.Combine(dir, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!); System.IO.File.WriteAllText(path, text); }
            ImportPlan Read(string name, params (string Path, long Size)[] files) => MediaPlanner.Plan(name, null, files.Select(x => new SourceFile(Path.Combine(dir, "downloads", x.Path), x.Path, x.Size * 1_000_000)).ToList(), libraries);
            string Plan(string name, params string[] files) => Targets(Read(name, [.. files.Select(x => (x, 1_400L))]));
            string Targets(ImportPlan plan) => string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/')));
            void Same(string got, string expected) => Assert(got == expected, $"{got}\nexpected: {expected}");
            // Jujutsu Kaisen's seasons 2 and 3 in one evening (Dell, 2026-12-24): two « NCOP01 », the second never placed.
            Same(Plan("[Grp] Jujutsu Kaisen S2 [BD 1080p]", "x/[Grp] Jujutsu Kaisen S2 - 01.mkv", "x/NC/[Grp] Jujutsu Kaisen S2 - NCOP1.mkv"), "ANIME/Jujutsu Kaisen/Season 02/Jujutsu Kaisen - S02E01.mkv | ANIME/Jujutsu Kaisen/Extras/Jujutsu Kaisen S2 - NCOP01.mkv");
            Same(Plan("[Grp] Jujutsu Kaisen S01-S02 [BD 1080p]", "x/Season 1/[Grp] Jujutsu Kaisen S01E01.mkv", "x/Season 2/[Grp] Jujutsu Kaisen S02E01.mkv", "x/Season 1/NC/Jujutsu Kaisen - NCOP1.mkv", "x/Season 2/NC/Jujutsu Kaisen - NCOP1.mkv"),
                "ANIME/Jujutsu Kaisen/Season 01/Jujutsu Kaisen - S01E01.mkv | ANIME/Jujutsu Kaisen/Season 02/Jujutsu Kaisen - S02E01.mkv | ANIME/Jujutsu Kaisen/Extras/Jujutsu Kaisen - NCOP01.mkv | ANIME/Jujutsu Kaisen/Extras/Jujutsu Kaisen S2 - NCOP01.mkv");
            Assert(SeriesExtras.Read("Jujutsu Kaisen S2 - NCOP01", "Jujutsu Kaisen") is { Kind: "opening", Number: 1, From: "Jujutsu Kaisen S2" }, "What the page says of it");
            // A film's whole disc: the film, never an empty show with a hundred extras (B7-7).
            var disc = Read("Some.Film.2010.COMPLETE.BLURAY-GRP", ("Some.Film.2010.COMPLETE.BLURAY-GRP/BDMV/STREAM/00001.m2ts", 40), ("Some.Film.2010.COMPLETE.BLURAY-GRP/BDMV/STREAM/00002.m2ts", 21_000), ("Some.Film.2010.COMPLETE.BLURAY-GRP/BDMV/STREAM/00800.m2ts", 34_000),
                ("Some.Film.2010.COMPLETE.BLURAY-GRP/BDMV/index.bdmv", 1), ("Some.Film.2010.COMPLETE.BLURAY-GRP/CERTIFICATE/id.bdmv", 1));
            Assert(disc.Kind == MediaKind.Movie && disc.Operations is [{ RelativePath: var clip }] && clip.EndsWith("00800.m2ts") && Targets(disc) == "FILMS/Some Film (2010)/Some Film (2010).m2ts", "Disc: " + disc.Kind + " " + Targets(disc) + " " + string.Join(" · ", disc.Notes));
            Assert(Read("Some.Show.S01.COMPLETE.BLURAY-GRP", ("x/D1/BDMV/STREAM/00001.m2ts", 9_000), ("x/D1/BDMV/STREAM/00002.m2ts", 9_000)).Kind == MediaKind.Series, "A season's disc stays a show's");
            // « One Piece » of Netflix, the anime there in a folder without its year: a show of its own (B7-5).
            Make("ANIME/One Piece/Season 01/One Piece - S01E01.mkv"); Make("ANIME/One Piece/tvshow.nfo", "<?xml version=\"1.0\"?><tvshow><title>One Piece</title><year>1999</year><premiered>1999-10-20</premiered></tvshow>");
            Same(Plan("One.Piece.2023.S01E01.1080p.WEB.h264-GRP", "One.Piece.2023.S01E01.1080p.WEB.h264-GRP.mkv"), "SERIES/One Piece (2023)/Season 01/One Piece (2023) - S01E01.mkv");
            Same(Plan("[Grp] One Piece (1999) - 1100 [1080p]", "[Grp] One Piece (1999) - 1100 [1080p].mkv"), "ANIME/One Piece/Season 01/One Piece - S01E1100.mkv");
            Same(Plan("One.Piece.S01E02.1080p", "One.Piece.S01E02.1080p.mkv"), "ANIME/One Piece/Season 01/One Piece - S01E02.mkv");
            // Its first episodes sorted into the anime's folder by an older Mira: the next one joins them, the show is never cut in two.
            Same(Targets(MediaPlanner.Plan("One.Piece.2023.S01.1080p", null, [new SourceFile(Path.Combine(dir, "ANIME", "One Piece", "Season 01", "One Piece - S01E01.mkv"), "x/One.Piece.2023.S01E01.mkv", 9), new SourceFile(Path.Combine(dir, "downloads", "x", "One.Piece.2023.S01E02.mkv"), "x/One.Piece.2023.S01E02.mkv", 9)], libraries,
                placed: [new TorLinkImportedFile("x/One.Piece.2023.S01E01.mkv", Path.Combine(dir, "ANIME", "One Piece", "Season 01", "One Piece - S01E01.mkv"), "video")])), "ANIME/One Piece/Season 01/One Piece - S01E01.mkv | ANIME/One Piece/Season 01/One Piece - S01E02.mkv");
            // A season's own year, one year off, or nothing that says when the show began: the show already there.
            Make("SERIES/Some Show/Season 01/Some Show - S01E01.mkv"); Make("SERIES/Some Show/tvshow.nfo", "<tvshow><title>Some Show</title><year>2019</year></tvshow>"); Make("SERIES/Bare Show/Season 01/Bare Show - S01E01.mkv");
            Same(Plan("Some.Show.2024.S03E01.1080p", "Some.Show.2024.S03E01.1080p.mkv"), "SERIES/Some Show/Season 03/Some Show - S03E01.mkv");
            Same(Plan("Some.Show.2020.S01E02.1080p", "Some.Show.2020.S01E02.1080p.mkv"), "SERIES/Some Show/Season 01/Some Show - S01E02.mkv");
            Same(Plan("Bare.Show.2010.S01E02.1080p", "Bare.Show.2010.S01E02.1080p.mkv"), "SERIES/Bare Show/Season 01/Bare Show - S01E02.mkv");
            // A double episode whose first is there: left, saying what is still missing (B7-10).
            Make("SERIES/Pair Show/Season 01/Pair Show - S01E06.mkv");
            Assert(Read("Pair.Show.S01E06-E07.1080p", ("Pair.Show.S01E06-E07.1080p.mkv", 900)).Ignored is { } alone && alone.Contains("S01E06-E07") && alone.EndsWith("S01E07."), "Half there");
            var pack = Read("Pair.Show.S01.1080p", ("x/Pair.Show.S01E06-E07.mkv", 900), ("x/Pair.Show.S01E08.mkv", 900));
            Assert(Targets(pack) == "SERIES/Pair Show/Season 01/Pair Show - S01E08.mkv" && pack.Notes.Any(x => x.Contains("S01E07.")), "Half there, in a pack: " + string.Join(" · ", pack.Notes));
            return Task.CompletedTask;
        });
        await Test("TorLink : un fichier qui n’a pas pu être placé (pris, disque plein) est réessayé seul, de plus en plus tard", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-retry"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var films = Path.Combine(dir, "FILMS");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, films }) Directory.CreateDirectory(folder);
            var importer = new TorLinkImporter(Path.Combine(dir, "profile"));
            var id = new string('f', 40); var at = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds();
            System.IO.File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { new { id, name = "Busy.Film.2005.mkv", source = "yts", sizeBytes = 10, dir = downloads, completedAt = at } }));
            System.IO.File.WriteAllBytes(Path.Combine(downloads, "Busy.Film.2005.mkv"), new byte[10]);
            // Something in the way of the file (a folder under its name): the move fails as a file in use would.
            var blocker = Path.Combine(films, "Busy Film (2005)", "Busy Film (2005).mkv"); Directory.CreateDirectory(blocker);
            var libraries = new MediaLibraries(films, null, null);
            await importer.ProcessAsync(state, libraries, ImportMode.Move, automatic: true);
            var failed = importer.Find(id);
            Assert(failed is { State: TorLinkImportState.Failed, Attempts: 1, RetryAt: not null } && TorLinkImporter.RetryDue(failed, DateTimeOffset.UtcNow) && TorLinkImporter.NeedsFiles(failed), "Not tried again: " + failed?.State + " " + failed?.Message);
            Directory.Delete(blocker);
            await importer.ProcessAsync(state, libraries, ImportMode.Move, automatic: true);
            Assert(importer.Find(id) is { State: TorLinkImportState.Imported, Attempts: 0, RetryAt: null } && System.IO.File.Exists(blocker), "The new attempt did not place it: " + importer.Find(id)?.Message);
            Assert(TorLinkImporter.RetryDelay(1) == TimeSpan.Zero && TorLinkImporter.RetryDelay(2) < TorLinkImporter.RetryDelay(3) && TorLinkImporter.RetryDelay(5) == TimeSpan.FromHours(2)
                && !TorLinkImporter.RetryDue(failed! with { RetryAt = DateTimeOffset.UtcNow.AddMinutes(5) }, DateTimeOffset.UtcNow) && !TorLinkImporter.RetryDue(failed! with { Attempts = TorLinkImporter.MaxAttempts }, DateTimeOffset.UtcNow)
                && !TorLinkImporter.RetryDue(failed! with { RetryAt = null }, DateTimeOffset.UtcNow), "Retry schedule");
        });
        await Test("TorLink : historique sans lien magnet, activation, attente des fichiers, dossier manquant et journal rechargé", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-ledger"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var films = Path.Combine(dir, "FILMS");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, films }) Directory.CreateDirectory(folder);
            Assert(state.ReadHistory() is { Count: 0 } && state.DownloadDirectory() == TorLinkState.DefaultDownloadDirectory, "Missing TorLink files");
            File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
            File.WriteAllText(state.QueueFile, "[{\"id\":\"x\",\"status\":\"downloading\"},{\"id\":\"y\",\"status\":\"paused\"}]");
            Assert(state.DownloadDirectory() == downloads && state.ActiveDownloads() == 1, "TorLink config or queue misread");
            var custom = TorLinkState.ForCurrentUser(Path.Combine(dir, "portable"));
            Assert(custom.DataDirectory == Path.Combine(dir, "portable", "data") && custom.ConfigDirectory == Path.Combine(dir, "portable", "config"), "TORLINK_STATE_DIR layout");
            var profile = Path.Combine(dir, "profile"); var importer = new TorLinkImporter(profile);
            string Id(char c) => new(c, 40);
            var before = importer.Baseline.AddMinutes(-5).ToUnixTimeMilliseconds(); var after = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds();
            object Item(string id, string name, long at) => new { id, name, source = "yts", sizeBytes = 10, magnet = "magnet:?xt=urn:btih:" + id, dir = downloads, completedAt = at };
            void History(params object[] items) => File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(items));
            File.WriteAllText(state.HistoryFile, "[{\"id\":");
            Assert(state.ReadHistory() is null, "A half-written history must be retried, not read as empty");
            History(Item(Id('a'), "Old.Film.2001.mkv", before), Item(Id('b'), "New.Film.2002.mkv", after), new { id = "../../evil", name = "x", dir = downloads }, Item(Id('b'), "Duplicate.mkv", after));
            Assert(state.ReadHistory() is { Count: 2 } history && history.All(x => TorLinkState.IsInfoHash(x.Id)) && history.Single(x => x.Id == Id('b')).Name == "New.Film.2002.mkv", "Invalid or duplicate history entries");
            File.WriteAllBytes(Path.Combine(downloads, "Old.Film.2001.mkv"), new byte[10]);
            var libraries = new MediaLibraries(films, null, null);
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            Assert(importer.Find(Id('a')) is null, "A download finished before activation was imported automatically");
            Assert(importer.Find(Id('b')) is { State: TorLinkImportState.Waiting, Attempts: 1 }, "Missing files are not awaited");
            File.WriteAllBytes(Path.Combine(downloads, "New.Film.2002.mkv"), new byte[10]);
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            Assert(importer.Find(Id('b')) is { State: TorLinkImportState.Imported, Kind: MediaKind.Movie } && File.Exists(Path.Combine(films, "New Film (2002)", "New Film (2002).mkv")), "The awaited download was not imported");
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true, requested: [Id('a')]);
            Assert(importer.Find(Id('a'))?.State == TorLinkImportState.Imported, "An earlier download asked for was not imported");
            History(Item(Id('a'), "Old.Film.2001.mkv", before), Item(Id('b'), "New.Film.2002.mkv", after), Item(Id('c'), "Third.Film.2003.mkv", after));
            File.WriteAllBytes(Path.Combine(downloads, "Third.Film.2003.mkv"), new byte[10]);
            await importer.ProcessAsync(state, new MediaLibraries(null, null, null), ImportMode.KeepSeeding, automatic: true);
            Assert(importer.Find(Id('c'))?.State == TorLinkImportState.Blocked, "A missing library folder must block the import");
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            Assert(importer.Find(Id('c'))?.State == TorLinkImportState.Imported, "A blocked download is not retried once the folder is known");
            var reopened = new TorLinkImporter(profile);
            Assert(reopened.Entries.Count == 3 && reopened.Baseline == importer.Baseline && reopened.Find(Id('b'))!.Files.Count == 1, "The import log was not kept");
            Assert(!File.ReadAllText(Path.Combine(profile, "torlink-imports.json")).Contains("magnet:"), "Mira stored a magnet link");
        });
        await Test("TorLink : les bonus d'un titre rangés 4 par 4, le lot suivant quand Jellyfin a lu le précédent", async () =>
        {
            // ogsas, 2026-11-18: 48 textless credits placed at once, then 47 ffprobe of Jellyfin together (BaseItem.RefreshExtras).
            var dir = Path.Combine(testRoot, "torlink-extras"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var films = Path.Combine(dir, "FILMS");
            var release = Path.Combine(downloads, "Big.Film.2005.1080p");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, films, Path.Combine(release, "Extras") }) Directory.CreateDirectory(folder);
            File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
            File.WriteAllBytes(Path.Combine(release, "Big.Film.2005.1080p.mkv"), new byte[100]);
            for (var i = 1; i <= 6; i++) File.WriteAllBytes(Path.Combine(release, "Extras", $"Making of {i}.mkv"), new byte[10]);
            File.WriteAllBytes(Path.Combine(release, "cover.jpg"), new byte[10]);
            using var torlink = new TorLinkPlacement(state, new TorLinkImporter(Path.Combine(dir, "profile")));
            var importer = torlink.Importer; var id = new string('e', 40);
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { new { id, name = "Big.Film.2005.1080p", source = "yts", sizeBytes = 160, dir = downloads, completedAt = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds() } }));
            await importer.ProcessAsync(state, new MediaLibraries(films, null, null), ImportMode.Share, automatic: true);
            var title = Path.Combine(films, "Big Film (2005)"); var extras = Path.Combine(title, "Extras");
            string[] Placed() => Directory.Exists(extras) ? Directory.GetFiles(extras).Select(x => Path.GetFileName(x)).OrderBy(x => x).ToArray() : [];
            Assert(importer.Find(id) is { State: TorLinkImportState.Imported, Extras: { Operations.Count: 2, Mode: ImportMode.Share } } entry && entry.Message!.Contains("2 bonus de plus")
                && File.Exists(Path.Combine(title, "Big Film (2005).mkv")) && Placed().Length == 4, "First batch: " + importer.Find(id)?.Message + " · " + string.Join(", ", Placed()));
            // Jellyfin has read 3 of the 4: the next batch waits; all 4, it goes; then nothing left.
            var listed = Placed().Take(3).Select(x => Path.Combine(extras, x)).ToList(); var asked = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                var path = request.RequestUri!.AbsolutePath; asked.Add(path);
                if (path == "/Items") return Task.FromResult(JsonResponse(new { Items = new[] { new { Id = "film", Type = "Movie", Path = Path.Combine(title, "Big Film (2005).mkv") } } }));
                if (path == "/Items/film/SpecialFeatures") return Task.FromResult(JsonResponse(listed.Select(x => new { Id = x, Type = "Video", Path = x }).ToList()));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }));
            await torlink.ExtrasAsync(client, CancellationToken.None);
            Assert(Placed().Length == 4 && asked.Contains("/Items/film/SpecialFeatures") && importer.Find(id)!.Extras!.Operations.Count == 2, "Waits for Jellyfin: " + string.Join(", ", asked));
            listed = Placed().Select(x => Path.Combine(extras, x)).ToList();
            await torlink.ExtrasAsync(client, CancellationToken.None);
            // What the import left in the downloads stays said: 13 episodes of a pack were no longer told of once its credits were in (2026-12-31).
            Assert(Placed().Length == 6 && importer.Find(id) is { Extras: null, Message: "1 fichier annexe laissé dans tes téléchargements", Notified: false } done && done.Files.Count(f => f.Role == "extra") == 6, "Second batch: " + importer.Find(id)?.Message + " · " + string.Join(", ", Placed()));
            await torlink.ExtrasAsync(client, CancellationToken.None);
            // Rules: one title at a time, Jellyfin's list compared by path, the next batch anyway after the patience.
            ImportOperation Op(string owner, int n) => new($"/dl/{n}.mkv", $"/lib/{owner}/Extras/{n}.mkv", "extra", $"{n}.mkv");
            Assert(ExtrasBatches.Next([Op("A", 1), Op("B", 2), Op("A", 3), Op("A", 4), Op("A", 5), Op("A", 6)]).Select(x => x.RelativePath).SequenceEqual(["1.mkv", "3.mkv", "4.mkv", "5.mkv"]), "A title at a time");
            Assert(ExtrasBatches.Settled(["/lib/A/Extras/1.mkv"], ["/LIB/A/Extras/1.mkv", null]) && !ExtrasBatches.Settled(["/lib/A/Extras/1.mkv", "/lib/A/Extras/2.mkv"], ["/lib/A/Extras/1.mkv"]), "Listed by path");
            var held = new HeldExtras([Op("A", 1)], ImportMode.Move, DateTimeOffset.UtcNow.AddMinutes(-11));
            Assert(ExtrasBatches.Due(held, DateTimeOffset.UtcNow, settled: false) && !ExtrasBatches.Due(held with { At = DateTimeOffset.UtcNow }, DateTimeOffset.UtcNow, settled: false), "Patience");
        });
        await Test("TorLink : numéros revus une heure après le rangement, un épisode seul nommé S01E06 jamais dans une autre saison", async () =>
        {
            // Season 1 held up to its fifth episode, the last one just sorted; season 2 aired, none of it in the library. TheTVDB silent
            // when the file came: season 1 reads as five episodes long, and its last one as the first of season 2 (Dell, 2026-12-31).
            var dir = Path.Combine(testRoot, "torlink-numbers"); var series = Path.Combine(dir, "SERIES"); var downloads = Path.Combine(dir, "downloads");
            async Task<(string Finale, TorLinkImportEntry Entry)> LookAsync(string profile, string release, params (TimeSpan After, bool Described)[] looks)
            {
                var state = new TorLinkState(Path.Combine(dir, profile, "config"), Path.Combine(dir, profile, "data")); var library = Path.Combine(series, profile);
                foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, library }) Directory.CreateDirectory(folder);
                File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
                File.WriteAllBytes(Path.Combine(downloads, release), new byte[100]);
                using var torlink = new TorLinkPlacement(state, new TorLinkImporter(Path.Combine(dir, profile, "profile"))); var importer = torlink.Importer; var id = new string('a', 40);
                File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { new { id, name = release, source = "eztv", sizeBytes = 100, dir = downloads, completedAt = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds() } }));
                await importer.ProcessAsync(state, new MediaLibraries(null, library, null), ImportMode.Share, automatic: true);
                var placed = importer.Find(id)!.Files.Single(f => f.Role == "video").Destination; var described = false;
                object Episode(int season, int number, string? path, string? overview) => new { Id = $"{season}-{number}", Name = overview is null ? $"Show Name - S{season:00}E{number:00}" : "A title", Type = "Episode", SeriesId = "show", ParentIndexNumber = season, IndexNumber = number, Path = path, Overview = overview, LocationType = path is null ? "Virtual" : "FileSystem", PremiereDate = path is null ? "2020-01-01T00:00:00Z" : null, UserData = new { } };
                using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
                {
                    var (path, query) = (request.RequestUri!.AbsolutePath, request.RequestUri.Query);
                    if (path == "/Shows/show/Episodes")
                        return Task.FromResult(JsonResponse(new { Items = Enumerable.Range(1, 5).Select(n => Episode(1, n, $"/tv/{n}.mkv", "Told")).Append(Episode(1, 6, placed, described ? "Told" : null)) }));
                    if (path == "/Items" && query.Contains("includeItemTypes=Episode") && query.Contains("Virtual")) return Task.FromResult(JsonResponse(new { Items = Enumerable.Range(1, 6).Select(n => Episode(2, n, null, "Told")), TotalRecordCount = 6 }));
                    if (path == "/Items" && query.Contains("Movie,Episode")) return Task.FromResult(JsonResponse(new { Items = new[] { Episode(1, 6, placed, null) } }));
                    return Task.FromResult(new HttpResponseMessage(path == "/Library/Media/Updated" ? HttpStatusCode.NoContent : HttpStatusCode.NotFound));
                }));
                await torlink.FindIndexedAsync(client, CancellationToken.None);
                Assert(importer.Find(id)!.JellyfinId == "show", "Not found: " + importer.Find(id)!.JellyfinId);
                foreach (var (after, told) in looks) { described = told; await torlink.RenumberAsync(client, CancellationToken.None, importer.Find(id)!.UpdatedAt + after); }
                return (string.Join(" · ", Directory.GetFiles(library, "*.mkv", SearchOption.AllDirectories).Select(x => Path.GetFileName(x))), importer.Find(id)!);
            }
            const string Coded = "Show.Name.S01E06.1080p.mkv", Numbered = "[Group] Show Name - 06 (1080p).mkv";
            var (waiting, look) = await LookAsync("just-sorted", Numbered, (TimeSpan.FromSeconds(20), false), (TimeSpan.FromMinutes(59), false));
            Assert(waiting.EndsWith("S01E06.mkv") && !look.NumbersChecked, "Renamed within the hour: " + waiting);
            var (kept, done) = await LookAsync("described", Numbered, (TimeSpan.FromSeconds(20), false), (TimeSpan.FromMinutes(61), true));
            Assert(kept.EndsWith("S01E06.mkv") && done.NumbersChecked, "Described since, its number stays: " + kept);
            // Never described: « - 06 » may be numbered from the series' start, moved on as before; « S01E06 » says its season itself.
            var (moved, after) = await LookAsync("from-the-start", Numbered, (TimeSpan.FromMinutes(61), false));
            Assert(moved.EndsWith("S02E01.mkv") && after.NumbersChecked, "Never renamed: " + moved);
            var (own, still) = await LookAsync("says-its-season", Coded, (TimeSpan.FromMinutes(61), false), (TimeSpan.FromHours(23), false));
            Assert(own.EndsWith("S01E06.mkv") && !still.NumbersChecked, "Moved out of the season its name says: " + own);
            var (said, _) = await LookAsync("says-it-the-anime-way", "[Group] Show Name S1 - 06 (1080p).mkv", (TimeSpan.FromMinutes(61), false));
            Assert(said.EndsWith("S01E06.mkv"), "Moved out of the season its name says: " + said);
            var (left, over) = await LookAsync("never-described", Coded, (TimeSpan.FromMinutes(61), false), (TimeSpan.FromHours(25), false));
            Assert(left.EndsWith("S01E06.mkv") && over.NumbersChecked, "Looked at for good: " + left + " " + over.NumbersChecked);
        });
        await Test("TorLink : rangement automatique, dossiers choisis puis trouvés, tour redemandé et messages", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-placement"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var films = Path.Combine(dir, "FILMS");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, films }) Directory.CreateDirectory(folder);
            File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
            using var torlink = new TorLinkPlacement(state, new TorLinkImporter(Path.Combine(dir, "profile")));
            var id = new string('d', 40); var at = torlink.Importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds();
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { new { id, name = "Placed.Film.2004.mkv", source = "yts", sizeBytes = 10, dir = downloads, completedAt = at } }));
            File.WriteAllBytes(Path.Combine(downloads, "Placed.Film.2004.mkv"), new byte[10]);
            var rounds = 0;
            await torlink.PlaceAsync(() => (true, ImportMode.KeepSeeding), () => { rounds++; return Task.CompletedTask; }, CancellationToken.None);
            Assert(rounds == 0 && torlink.Importer.Entries.Count == 0, "Placed before Jellyfin's folders were looked for");
            await torlink.DetectLibrariesAsync(null, CancellationToken.None);
            Assert(torlink.Ready && torlink.Choose("", " ", "") == false && torlink.Summary(true).StartsWith("Choisis", StringComparison.Ordinal), "No folder found nor chosen");
            Assert(torlink.Choose(" " + films + " ", "", "") && torlink.Libraries == new MediaLibraries(films, null, null) && !torlink.Choose(films, "", ""), "Chosen folder, trimmed, changes once");
            Assert(torlink.Summary(true) == "Rangement automatique. Dossier Séries à choisir dans Réglages → Serveur → Téléchargements." && torlink.Summary(false).StartsWith("Rangement automatique désactivé", StringComparison.Ordinal), "Summary line");
            Assert(torlink.PlacementDue(), "A new history is not due");
            await torlink.PlaceAsync(() => (true, ImportMode.KeepSeeding), async () => { if (rounds++ == 0) await torlink.PlaceAsync(() => (true, ImportMode.KeepSeeding), () => Task.CompletedTask, CancellationToken.None); }, CancellationToken.None);
            Assert(rounds == 2, "A round asked for during another one runs after it, not at the same time: " + rounds);
            var entry = torlink.Importer.Find(id);
            Assert(entry is { State: TorLinkImportState.Imported } && File.Exists(Path.Combine(films, "Placed Film (2004)", "Placed Film (2004).mkv")) && !torlink.PlacementDue(), "The download was not placed");
            // Looked for in Jellyfin every 20 s until it has it: never with a session Jellyfin said is over.
            var known = false; var asked = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                asked.Add(request.RequestUri!.AbsolutePath);
                return Task.FromResult(known ? JsonResponse(new { Items = Array.Empty<object>() }) : new HttpResponseMessage(HttpStatusCode.Unauthorized));
            }));
            async Task LookAsync() { await torlink.NotifyAsync(client, CancellationToken.None); await torlink.FindIndexedAsync(client, CancellationToken.None); }
            Assert(!await client.SessionValidAsync(), "Over"); asked.Clear(); await LookAsync();
            Assert(asked.Count == 0, "Asked with a session that is over: " + string.Join(", ", asked));
            known = true; await client.SessionValidAsync(); asked.Clear(); await LookAsync();
            Assert(asked.SequenceEqual(["/Library/Media/Updated", "/Items"]), "Known again: " + string.Join(", ", asked));
            Assert(torlink.FirstOutcome(entry!) && !torlink.FirstOutcome(entry!) && !torlink.FirstOutcome(entry! with { State = TorLinkImportState.Waiting }), "One message per outcome");
            Assert(TorLinkPlacement.Outcome(entry!) == "« Placed Film (2004) » rejoint Films. Jellyfin l’ajoute à la bibliothèque." && TorLinkPlacement.DetailOf(entry!).StartsWith("Films · rangé", StringComparison.Ordinal), "Outcome: " + TorLinkPlacement.Outcome(entry!));
            Assert(TorLinkPlacement.Outcome(entry! with { JellyfinId = "j" }) == "« Placed Film (2004) » est disponible dans ta bibliothèque." && TorLinkPlacement.Outcome(entry! with { State = TorLinkImportState.Ignored }) is null, "Available or ignored");
        });
        await Test("TorLink : un épisode au nom japonais rejoint la série rangée sous son nom anglais", async () =>
        {
            Assert(ReleaseName.AlternateTitles("[ToonsHub] JoJos Bizarre Adventure S06E04 1080p NF WEB-DL DUAL AAC2.0 H.264 (JoJo no Kimyou na Bouken: Steel Ball Run - 2nd - 3rd STAGE, Dual-Audio, Multi-Subs)") is ["JoJo no Kimyou na Bouken: Steel Ball Run"]
                && ReleaseName.AlternateTitles("Dune (2021) [1080p] [BluRay]").Count == 0 && ReleaseName.AlternateTitles("[SubsPlease] Frieren - 05 (1080p) [ABCD1234].mkv").Count == 0, "Other names of a release");
            var dir = Path.Combine(testRoot, "torlink-aliases"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var anime = Path.Combine(dir, "ANIME"); var show = Path.Combine(anime, "JoJo's Bizarre Adventure (2012)");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, Path.Combine(show, "Season 05") }) Directory.CreateDirectory(folder);
            File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
            var importer = new TorLinkImporter(Path.Combine(dir, "profile"));
            var at = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds();
            // Real names, without the colon Windows refuses in a file name.
            const string English = "[ToonsHub] JoJos Bizarre Adventure S06E04 1080p NF WEB-DL DUAL AAC2.0 H.264 (JoJo no Kimyou na Bouken Steel Ball Run - 2nd - 3rd STAGE, Dual-Audio, Multi-Subs).mkv";
            const string Romaji = "[Erai-raws] JoJo no Kimyou na Bouken Steel Ball Run - 05 [1080p NF WEB-DL AVC AAC][MultiSub][9867D87D].mkv";
            object Item(char id, string name, long completed) => new { id = new string(id, 40), name, source = "nyaa", sizeBytes = 10, dir = downloads, completedAt = completed };
            var libraries = new MediaLibraries(null, null, anime);
            File.WriteAllBytes(Path.Combine(downloads, English), new byte[10]);
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { Item('e', English, at) }));
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            Assert(File.Exists(Path.Combine(show, "Season 06", "JoJo's Bizarre Adventure (2012) - S06E04.mkv")), "The English release did not join the show: " + string.Join(", ", importer.Entries.SelectMany(x => x.Files).Select(x => x.Destination)));
            File.WriteAllBytes(Path.Combine(downloads, Romaji), new byte[10]);
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { Item('e', English, at), Item('f', Romaji, at + 1000) }));
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            Assert(File.Exists(Path.Combine(show, "Season 06", "JoJo's Bizarre Adventure (2012) - S06E05.mkv")) && Directory.GetDirectories(anime).Length == 1,
                "The romaji release made its own show: " + string.Join(", ", Directory.GetFileSystemEntries(anime, "*", SearchOption.AllDirectories).Select(x => Path.GetRelativePath(anime, x))));

            // The same name placed in two folders: the one with the most episodes under it wins, whatever came last.
            var stray = Path.Combine(anime, "JoJo no Kimyou na Bouken Steel Ball Run", "Season 01"); Directory.CreateDirectory(stray);
            TorLinkImportEntry Placed(char id, string name, string destination, int minutes) => new()
            {
                Id = new string(id, 40), Name = name, Kind = MediaKind.Anime, LibraryRoot = anime, CompletedAt = DateTimeOffset.UnixEpoch.AddMinutes(minutes),
                Files = [new TorLinkImportedFile(name, destination, "video")]
            };
            var known = MediaPlanner.KnownShows([
                Placed('1', English.Replace("S06E04", "S06E03"), Path.Combine(show, "Season 06", "a.mkv"), 1), Placed('2', English, Path.Combine(show, "Season 06", "b.mkv"), 2),
                Placed('3', Romaji, Path.Combine(stray, "c.mkv"), 3)]);
            Assert(known.Single(x => x.Key == ReleaseName.Key("JoJo no Kimyou na Bouken Steel Ball Run")) is { Folder: "JoJo's Bizarre Adventure (2012)", Season: 6 }, "The stray folder won: " + string.Join(" | ", known));
        });
        await Test("TorLink : le disque de la bibliothèque débranché un moment, le téléchargement rangé dès son retour (W4-2)", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-unplugged"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var shows = Path.Combine(dir, "SERIES");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads }) Directory.CreateDirectory(folder);
            File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
            var importer = new TorLinkImporter(Path.Combine(dir, "profile"));
            const string Name = "Breaking.Bad.S02E04.1080p.WEB.x264-GROUP.mkv";
            File.WriteAllBytes(Path.Combine(downloads, Name), new byte[10]);
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { new { id = new string('c', 40), name = Name, source = "knaben", sizeBytes = 10, dir = downloads, completedAt = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds() } }));
            // The folder chosen in Settings, its drive unplugged: blocked, said as such, not « choose your folders ».
            var libraries = new MediaLibraries(null, shows, null);
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            var entry = importer.Entries.Single();
            Assert(entry is { State: TorLinkImportState.Blocked, LibraryRoot: { } root } && root == shows && !TorLinkImporter.RootBack(entry), "Blocked: " + entry);
            Assert(TorLinkPlacement.StatusOf(entry) == "dossier de bibliothèque introuvable", TorLinkPlacement.StatusOf(entry));
            // Same folders, the drive back: tried again at once, and placed.
            Directory.CreateDirectory(shows);
            Assert(TorLinkImporter.RootBack(importer.Entries.Single()), "Back");
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            Assert(importer.Entries.Single().State == TorLinkImportState.Imported && File.Exists(Path.Combine(shows, "Breaking Bad", "Season 02", "Breaking Bad - S02E04.mkv")),
                "Not placed once back: " + importer.Entries.Single());
        });
        await Test("TorLink : un titre rangé dont le fichier est parti de la bibliothèque quitte la liste, et y revient avec lui", async () =>
        {
            // ogsas, 2026-12-24: two releases of one film, the second « already in the library », then the film deleted: its
            // line stayed, as nothing had looked at the library again.
            var dir = Path.Combine(testRoot, "torlink-gone"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var films = Path.Combine(dir, "FILMS"); var profile = Path.Combine(dir, "profile");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, films }) Directory.CreateDirectory(folder);
            File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
            using var torlink = new TorLinkPlacement(state, new TorLinkImporter(profile)); var importer = torlink.Importer;
            object Item(char c, string name, int second) => new { id = new string(c, 40), name, source = "yts", sizeBytes = 10, dir = downloads, completedAt = importer.Baseline.AddSeconds(second).ToUnixTimeMilliseconds() };
            File.WriteAllBytes(Path.Combine(downloads, "Big.Film.2005.1080p.BluRay.mkv"), new byte[10]); File.WriteAllBytes(Path.Combine(downloads, "Big.Film.2005.1080p.WEB.mkv"), new byte[20]);
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { Item('a', "Big.Film.2005.1080p.BluRay.mkv", 5), Item('b', "Big.Film.2005.1080p.WEB.mkv", 6) }));
            var libraries = new MediaLibraries(films, null, null);
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            TorLinkImportEntry Of(char c) => importer.Find(new string(c, 40))!;
            string Listed() => string.Join(",", TorLinkRemote.Placed(importer.Entries).Select(x => x.Id[0]).Order());
            Assert(Of('a').State == TorLinkImportState.Imported && Of('b') is { State: TorLinkImportState.Conflict, JellyfinId: null }, $"Two releases of one film: {Of('a').State}, {Of('b').State}");
            importer.MarkAvailable(Of('a').Id, "film");
            await torlink.CheckPresentAsync(CancellationToken.None);
            Assert(Listed() == "a,b" && !Of('a').Gone && !Of('b').Gone, "The film is there: both listed, " + Listed());

            // The library's drive unplugged says nothing of what it holds.
            var away = films + "-away"; Directory.Move(films, away);
            await torlink.CheckPresentAsync(CancellationToken.None);
            Assert(Listed() == "a,b", "Drive unplugged: " + Listed());
            Directory.Move(away, films);

            // Deleted: neither is listed for any device, nothing is placed again by itself, and nothing is announced.
            var title = Path.Combine(films, "Big Film (2005)"); var bin = Path.Combine(dir, "bin"); Directory.Move(title, bin);
            await torlink.CheckPresentAsync(CancellationToken.None);
            Assert(Listed() == "" && Of('b') is { Gone: true, State: TorLinkImportState.Conflict } && TorLinkPlacement.StatusOf(Of('b')) == "fichier parti de la bibliothèque" && !torlink.FirstOutcome(Of('b')),
                "Deleted, still listed: " + Listed() + " · " + TorLinkPlacement.StatusOf(Of('b')));
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            Assert(!Directory.Exists(title) && new TorLinkImporter(profile).Entries.All(x => x.Gone), "A film deleted came back by itself, or the journal forgot it left");

            // Restored from the Recycle Bin: listed again.
            Assert(!torlink.FirstOutcome(Of('a')), "A title gone is announced");
            Directory.Move(bin, title);
            await torlink.CheckPresentAsync(CancellationToken.None);
            Assert(Listed() == "a,b" && TorLinkPlacement.StatusOf(Of('b')) == "déjà dans la bibliothèque", "Restored: " + Listed());

            // Asked again once deleted: placed, and listed.
            Directory.Delete(title, true);
            await torlink.CheckPresentAsync(CancellationToken.None);
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true, requested: [Of('b').Id]);
            Assert(Of('b') is { State: TorLinkImportState.Imported, Gone: false } && Listed() == "b", "Asked again: " + Of('b'));
            // Said each time it comes, once each time: deleted then asked for again, it came back without a word (Dell, 2026-12-27).
            var told = Of('b');
            Assert(torlink.FirstOutcome(told) && !torlink.FirstOutcome(told) && torlink.FirstOutcome(told with { JellyfinId = "j" }), "The first time");
            Assert(!torlink.FirstOutcome(told with { Gone = true }) && !torlink.FirstOutcome(told), "Put back from the Recycle Bin: nothing new");
            Assert(!torlink.FirstOutcome(told with { Gone = true }) && !torlink.FirstOutcome(told with { State = TorLinkImportState.Importing, Attempts = 1 }) && torlink.FirstOutcome(told) && !torlink.FirstOutcome(told), "Deleted, then asked for again without a word");
            Assert(!torlink.FirstOutcome(told with { State = TorLinkImportState.Waiting, Attempts = 0 }) && torlink.FirstOutcome(told), "Downloaded again without a word");
            // A file in use tried again and again says it once.
            var partial = told with { State = TorLinkImportState.Partial, Attempts = 1 };
            Assert(torlink.FirstOutcome(partial), "In part");
            foreach (var step in new[] { partial with { State = TorLinkImportState.Importing }, partial with { State = TorLinkImportState.Waiting, Attempts = 2 }, partial with { Attempts = 2 } }) Assert(!torlink.FirstOutcome(step), "The same outcome said again: " + step.State);

            // A journal of 0.9.33 kept only the title's folder of one « already in the library ».
            bool? Present(TorLinkImportEntry entry) => TorLinkImporter.Present(entry);
            var older = new TorLinkImportEntry { State = TorLinkImportState.Conflict, LibraryRoot = films, Folders = [title] };
            Assert(Present(older) == true && Present(older with { Folders = [Path.Combine(films, "Kraken (2026)")] }) == false && Present(older with { Folders = [] }) is null
                && Present(older with { LibraryRoot = Path.Combine(dir, "nowhere") }) is null && Present(older with { Occupied = [Path.Combine(title, "other.mkv")] }) == false, "Older journal");
            // A better version took an episode's place, then the whole show was deleted (A1-2): the entry names no library, the one that held it does.
            var better = Path.Combine(films, "Show", "Season 01", "Show - S01E01.mkv");
            var swapped = new TorLinkImportEntry { State = TorLinkImportState.Imported, Folders = [Path.GetDirectoryName(better)!], Files = [new("x.mkv", better, "video")], Replaced = better };
            bool? In(MediaLibraries where) => TorLinkImporter.Present(swapped, where);
            Assert(In(libraries) == false && In(new(Path.Combine(dir, "nowhere"), films, null)) == false && In(new(films + "2", null, null)) is null && TorLinkImporter.Present(swapped) is null, "A better version deleted");
            Directory.CreateDirectory(Path.GetDirectoryName(better)!); File.WriteAllBytes(better, new byte[3]);
            Assert(In(libraries) == true, "A better version there");
        });
        await Test("TorLink : un titre supprimé pendant que ses bonus arrivent n’en reçoit plus, et ne retient pas ceux des autres", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-gone-extras"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var films = Path.Combine(dir, "FILMS"); var profile = Path.Combine(dir, "profile");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, films }) Directory.CreateDirectory(folder);
            File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
            using var torlink = new TorLinkPlacement(state, new TorLinkImporter(profile)); var importer = torlink.Importer;
            var names = new[] { "Other.Film.2006.1080p", "Third.Film.2007.1080p", "Big.Film.2005.1080p" }; string Id(int n) => new((char)('a' + n), 40);
            string Folder(int n) => Path.Combine(films, new[] { "Other Film (2006)", "Third Film (2007)", "Big Film (2005)" }[n]);
            int Extras(int n) => Directory.Exists(Path.Combine(Folder(n), "Extras")) ? Directory.GetFiles(Path.Combine(Folder(n), "Extras")).Length : 0;
            for (var n = 0; n < 3; n++)
            {
                Directory.CreateDirectory(Path.Combine(downloads, names[n], "Extras")); File.WriteAllBytes(Path.Combine(downloads, names[n], names[n] + ".mkv"), new byte[100]);
                for (var i = 1; i <= 9; i++) File.WriteAllBytes(Path.Combine(downloads, names[n], "Extras", $"Making of {i}.mkv"), new byte[10]);
            }
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(names.Select((name, n) => new { id = Id(n), name, source = "yts", sizeBytes = 190, dir = downloads, completedAt = importer.Baseline.AddSeconds(5 + n).ToUnixTimeMilliseconds() })));
            await importer.ProcessAsync(state, new MediaLibraries(films, null, null), ImportMode.Share, automatic: true);
            for (var n = 0; n < 3; n++) { Assert(Extras(n) == 4 && importer.Find(Id(n))!.Extras!.Operations.Count == 5, "First batch of " + names[n]); importer.MarkAvailable(Id(n), "film" + n); }

            // Jellyfin no longer has the one deleted, nor the third under the id Mira knows (it made it again): 404 for both.
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/Items/film0/SpecialFeatures"
                ? JsonResponse(Directory.GetFiles(Path.Combine(Folder(0), "Extras")).Select(x => new { Id = x, Type = "Video", Path = x }).ToList()) : new HttpResponseMessage(HttpStatusCode.NotFound))));
            Directory.Delete(Folder(2), true);
            // Deleted a moment ago, not noticed yet: its next extras would have made its folder again.
            Assert(await importer.PlaceHeldAsync(Id(2)) is null && !Directory.Exists(Folder(2)) && importer.Find(Id(2)) is { Gone: true, Extras: null }, "Extras alone in the folder of a deleted film: " + importer.Find(Id(2)));

            Directory.Delete(Folder(1), true); await torlink.CheckPresentAsync(CancellationToken.None);
            Assert(importer.Find(Id(1)) is { Gone: true, Extras: null, Message: null }, "Its extras forgotten: " + importer.Find(Id(1)));
            for (var i = 0; i < 3; i++) await torlink.ExtrasAsync(client, CancellationToken.None);
            Assert(Extras(0) == 9 && importer.Find(Id(0)) is { Extras: null, Message: null } && !Directory.Exists(Folder(1)) && !Directory.Exists(Folder(2)), $"The others' extras go on: {Extras(0)} of 9");
        });
        await Test("TorLink : des bonus que Jellyfin ne trouve pas (titre refait sous un autre numéro) suivent quand même après dix minutes", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-extras-404"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var films = Path.Combine(dir, "FILMS"); var profile = Path.Combine(dir, "profile"); var release = Path.Combine(downloads, "Big.Film.2005.1080p"); var id = new string('e', 40);
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, films, Path.Combine(release, "Extras") }) Directory.CreateDirectory(folder);
            File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
            File.WriteAllBytes(Path.Combine(release, "Big.Film.2005.1080p.mkv"), new byte[100]); for (var i = 1; i <= 6; i++) File.WriteAllBytes(Path.Combine(release, "Extras", $"Making of {i}.mkv"), new byte[10]);
            var first = new TorLinkImporter(profile);
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { new { id, name = "Big.Film.2005.1080p", source = "yts", sizeBytes = 160, dir = downloads, completedAt = first.Baseline.AddSeconds(5).ToUnixTimeMilliseconds() } }));
            await first.ProcessAsync(state, new MediaLibraries(films, null, null), ImportMode.Share, automatic: true); first.MarkAvailable(id, "old-id");
            int Placed() => Directory.GetFiles(Path.Combine(films, "Big Film (2005)", "Extras")).Length;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
            using (var torlink = new TorLinkPlacement(state, first)) { await torlink.ExtrasAsync(client, CancellationToken.None); Assert(Placed() == 4, "Not before: " + Placed()); }
            // Eleven minutes later, as the journal tells it.
            var journal = Path.Combine(profile, "torlink-imports.json"); var log = JsonNode.Parse(File.ReadAllText(journal))!;
            log["Entries"]![0]!["Extras"]!["At"] = JsonSerializer.SerializeToNode(DateTimeOffset.UtcNow.AddMinutes(-11)); File.WriteAllText(journal, log.ToJsonString());
            using (var torlink = new TorLinkPlacement(state, new TorLinkImporter(profile))) { await torlink.ExtrasAsync(client, CancellationToken.None); Assert(Placed() == 6, "Kept waiting for good: " + Placed()); }
        });
        await Test("TorLink : un titre supprimé n’est jamais rangé de nouveau tout seul, et « Réessayer » dit ce qui se passe", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-gone-retry"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var films = Path.Combine(dir, "FILMS"); var profile = Path.Combine(dir, "profile"); var id = new string('c', 40);
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, films }) Directory.CreateDirectory(folder);
            File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads })); var download = Path.Combine(downloads, "Big.Film.2005.1080p.mkv"); File.WriteAllBytes(download, new byte[10]);
            var first = new TorLinkImporter(profile); var libraries = new MediaLibraries(films, null, null); var title = Path.Combine(films, "Big Film (2005)");
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { new { id, name = "Big.Film.2005.1080p.mkv", source = "yts", sizeBytes = 10, dir = downloads, completedAt = first.Baseline.AddSeconds(5).ToUnixTimeMilliseconds() } }));
            await first.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            // Sorted in part (a file in use), to try again at a time now past, as the journal tells it; then deleted.
            var journal = Path.Combine(profile, "torlink-imports.json"); var log = JsonNode.Parse(File.ReadAllText(journal))!; var kept = log["Entries"]![0]!;
            kept["State"] = JsonSerializer.SerializeToNode(TorLinkImportState.Partial, Json.Options); kept["Attempts"] = 1; kept["RetryAt"] = JsonSerializer.SerializeToNode(DateTimeOffset.UtcNow.AddMinutes(-1)); File.WriteAllText(journal, log.ToJsonString());
            var importer = new TorLinkImporter(profile); using var torlink = new TorLinkPlacement(state, importer); TorLinkImportEntry Now() => importer.Find(id)!;
            Assert(Now().State == TorLinkImportState.Partial && TorLinkImporter.RetryDue(Now(), DateTimeOffset.UtcNow) && TorLinkImporter.NeedsFiles(Now()), "Due while it is there: " + Now());
            Directory.Delete(title, true); await torlink.CheckPresentAsync(CancellationToken.None);
            Assert(Now().Gone && !TorLinkImporter.RetryDue(Now(), DateTimeOffset.UtcNow) && !TorLinkImporter.NeedsFiles(Now()), "Deleted, still due: " + Now());
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            Assert(!Directory.Exists(title), "A film deleted came back by itself");

            // « Try again », its download deleted too: the line says it waits for the files, not that they left the library.
            File.Delete(download); await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true, requested: [id]);
            Assert(Now() is { Gone: false, State: TorLinkImportState.Waiting } && TorLinkPlacement.StatusOf(Now()) != "fichier parti de la bibliothèque", "Said: " + TorLinkPlacement.StatusOf(Now()));
            // Another episode of a pack deleted since, asked for: sorted by itself once it is there.
            File.WriteAllBytes(download, new byte[10]); await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true, requested: [id]);
            Directory.Delete(title, true); await torlink.CheckPresentAsync(CancellationToken.None); Assert(Now().Gone, "Deleted again");
            importer.Reopen(id);
            Assert(!Now().Gone && TorLinkImporter.RetryDue(Now(), DateTimeOffset.UtcNow), "Asked for: " + Now());
        });
        await Test("TorLink : un titre supprimé puis téléchargé de nouveau, ou redemandé, est rangé ; le même téléchargement vérifié ne le ramène jamais", async () =>
        {
            // Seen on a real PC, 2026-12-27: a film deleted, its link pasted again; it downloaded, and never came to the library.
            var dir = Path.Combine(testRoot, "torlink-back"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var films = Path.Combine(dir, "FILMS"); var series = Path.Combine(dir, "SERIES"); var libraries = new MediaLibraries(films, series, null);
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, films, series }) Directory.CreateDirectory(folder);
            File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
            var importer = new TorLinkImporter(Path.Combine(dir, "profile")); using var torlink = new TorLinkPlacement(state, importer);
            var start = DateTimeOffset.UtcNow.AddHours(-3).ToUnixTimeSeconds();
            QBittorrentTorrent Torrent(char c, string name, int added, int done) => new(new string(c, 40), name, "stoppedUP", 1, 0, 0, 10, 10, 0, downloads, Path.Combine(downloads, name), QBittorrentSettings.Category, start + done, 0, Private: false, AddedOn: start + added);
            async Task Round(QBittorrentTorrent torrent, params string[] files)
            {
                foreach (var file in files) { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(downloads, file))!); if (!File.Exists(Path.Combine(downloads, file))) File.WriteAllBytes(Path.Combine(downloads, file), new byte[10]); }
                var history = await QBittorrentHistory.ReadAsync([torrent], (_, _) => Task.FromResult(files.Select(x => new TorrentFileEntry(x, 10)).ToList()), importer, libraries, CancellationToken.None);
                await importer.ProcessAsync(history, libraries, ImportMode.Share, automatic: false, history.ReadHistory()!.Select(x => x.Id).Where(x => importer.Find(x) is null).ToList());
                await torlink.CheckPresentAsync(CancellationToken.None);
            }
            const string film = "Big.Film.2005.1080p.mkv"; var title = Path.Combine(films, "Big Film (2005)"); TorLinkImportEntry Of(char c) => importer.Find(new string(c, 40))!;
            await Round(Torrent('a', film, 0, 60), film);
            Assert(Directory.Exists(title) && Of('a').State == TorLinkImportState.Imported, "First time: " + Of('a'));
            importer.MarkAvailable(Of('a').Id, "old-id");
            // Deleted: qBittorrent still has it, checks it, says it finished later. Nobody asked for it.
            Directory.Delete(title, true);
            foreach (var done in new[] { 60, 600 }) { await Round(Torrent('a', film, 0, done), film); Assert(!Directory.Exists(title) && Of('a').Gone, $"A deleted film came back by itself ({done})"); }
            // Its link downloaded again: in the library as the first time, and known to Jellyfin anew.
            await Round(Torrent('a', film, 1200, 1260), film);
            Assert(Directory.Exists(title) && Of('a') is { State: TorLinkImportState.Imported, Gone: false, JellyfinId: null }, "Downloaded again, never sorted: " + Of('a'));
            // Deleted once more, that same download doesn't bring it back either.
            Directory.Delete(title, true); await Round(Torrent('a', film, 1200, 1260), film); await Round(Torrent('a', film, 1200, 1300), film);
            Assert(!Directory.Exists(title) && Of('a').Gone, "It came back by itself after the second time");
            // Its link pasted again while qBittorrent still has all of it: nothing to download, only to sort.
            importer.AskedAgain(Of('a').Id, libraries); await Round(Torrent('a', film, 1200, 1300), film);
            Assert(Directory.Exists(title) && Of('a') is { State: TorLinkImportState.Imported, Gone: false }, "Asked for again, never sorted: " + Of('a'));
            // Still in the library: asked for or downloaded again, nothing moves.
            var before = Of('a'); importer.AskedAgain(before.Id, libraries); await Round(Torrent('a', film, 2000, 2060), film);
            Assert(Of('a') == before, "Still there, yet sorted again: " + Of('a'));
            // The library's drive unplugged: nothing says it was deleted.
            var away = films + "-away"; Directory.Move(films, away); importer.AskedAgain(before.Id, libraries); await Round(Torrent('a', film, 3000, 3060), film);
            Assert(Of('a') == before, "Drive unplugged, yet sorted again: " + Of('a')); Directory.Move(away, films);

            // An episode of a season deleted, the season downloaded again: that one comes back, the others stay as they are.
            string[] pack = [Path.Combine("Frieren.S01", "Frieren.S01E01.mkv"), Path.Combine("Frieren.S01", "Frieren.S01E02.mkv")];
            await Round(Torrent('b', "Frieren.S01", 0, 60), pack);
            string Episodes() => string.Join(",", Directory.EnumerateFiles(series, "*.mkv", SearchOption.AllDirectories).Select(x => Path.GetFileNameWithoutExtension(x)[^6..]).Order());
            Assert(Episodes() == "S01E01,S01E02", "The season: " + Episodes());
            File.Delete(Directory.EnumerateFiles(series, "*E02.mkv", SearchOption.AllDirectories).Single()); await Round(Torrent('b', "Frieren.S01", 0, 90), pack);
            Assert(Episodes() == "S01E01", "An episode deleted came back by itself: " + Episodes());
            await Round(Torrent('b', "Frieren.S01", 1200, 1260), pack);
            Assert(Episodes() == "S01E01,S01E02", "The season downloaded again: " + Episodes());

            // TorLink's: it writes a new end each time it downloads one, and only then.
            void History(int done) => File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { new { id = new string('c', 40), name = "Other.Film.2010.1080p.mkv", source = "yts", sizeBytes = 10, dir = downloads, completedAt = importer.Baseline.AddSeconds(done).ToUnixTimeMilliseconds() } }));
            var other = Path.Combine(films, "Other Film (2010)");
            // Moved into the library: each download writes its file anew.
            void Written() => File.WriteAllBytes(Path.Combine(downloads, "Other.Film.2010.1080p.mkv"), new byte[10]);
            Written(); History(5); await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true); Assert(Directory.Exists(other), "TorLink's first time");
            Directory.Delete(other, true); await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true); Assert(!Directory.Exists(other), "TorLink's came back by itself");
            Written(); History(900); await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: false); Assert(!Directory.Exists(other), "Sorted although Mira doesn't sort by itself");
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true); Assert(Directory.Exists(other), "TorLink's downloaded again, never sorted: " + Of('c'));
            Directory.Delete(other, true); await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true); Assert(!Directory.Exists(other), "TorLink's came back by itself after the second time");
        });
        await Test("TorLink : le journal des titres rangés tenu par un autre programme au démarrage : rien d’oublié, rien d’écrit, repris dès qu’il se lit (B4-10)", async () =>
        {
            var dir = Path.Combine(testRoot, "torlink-journal-held"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var films = Path.Combine(dir, "FILMS"); var profile = Path.Combine(dir, "profile"); var journal = Path.Combine(profile, "torlink-imports.json");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, films }) Directory.CreateDirectory(folder);
            var libraries = new MediaLibraries(films, null, null);
            var before = new TorLinkImporter(profile); var baseline = before.Baseline;
            object Item(char c, string name, int second) => new { id = new string(c, 40), name, source = "yts", sizeBytes = 10, dir = downloads, completedAt = baseline.AddSeconds(second).ToUnixTimeMilliseconds() };
            var history = new List<object> { Item('a', "First.Film.2005.1080p.mkv", 1) };
            void Finished() => File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(history));
            File.WriteAllBytes(Path.Combine(downloads, "First.Film.2005.1080p.mkv"), new byte[10]); Finished();
            await before.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            before.Hint(new string('d', 40), MediaKind.Anime);
            // Finished with Mira closed; the journal held as Mira starts again.
            File.WriteAllBytes(Path.Combine(downloads, "Second.Film.2006.1080p.mkv"), new byte[10]); history.Add(Item('b', "Second.Film.2006.1080p.mkv", 2)); Finished();
            var said = File.ReadAllText(journal);
            TorLinkPlacement torlink;
            using (new FileStream(journal, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                torlink = new TorLinkPlacement(state, new TorLinkImporter(profile)); torlink.Choose(films, "", "");
                Assert(torlink.Importer.Held && torlink.PlacementDue(), "Held, not said");
                Assert(await torlink.Importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true, requested: [new string('a', 40)]) == 0 && Directory.GetDirectories(films).Length == 1, "Placed without its journal");
                torlink.Importer.Hint(new string('c', 40), MediaKind.Movie);
            }
            using (torlink)
            {
                var importer = torlink.Importer;
                Assert(File.ReadAllText(journal) == said && Directory.GetFiles(profile, "*.bad-*").Length == 0, "Written over, or put aside");
                await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
                Assert(!importer.Held && importer.Baseline == baseline && importer.Find(new string('a', 40)) is { State: TorLinkImportState.Imported } && importer.Find(new string('b', 40)) is { State: TorLinkImportState.Imported }
                    && importer.HintFor(new string('c', 40)) == MediaKind.Movie && importer.HintFor(new string('d', 40)) == MediaKind.Anime, $"Read late: {string.Join(", ", importer.Entries.Select(x => x.Id[0] + " " + x.State))}, {importer.Baseline} for {baseline}");
                Assert(new TorLinkImporter(profile) is { Entries.Count: 2 } again && again.HintFor(new string('c', 40)) == MediaKind.Movie, "Kept");
            }
        });
        await Test("TorLink : une plateforme entre parenthèses (« (WKN) ») n’est pas un autre nom de série", () =>
        {
            // Real names of nyaa (Tsundere-Raws). Their batches gave Wakanim in parentheses: taken for another name of the
            // show, the second batch of the platform joined the first one's folder, L'Attaque des Titans S4 placed as
            // « Kemono Jihen - S04E01 ».
            var dir = Path.Combine(testRoot, "torlink-platform"); var anime = Path.Combine(dir, "ANIME"); var libraries = new MediaLibraries(null, null, anime);
            Directory.CreateDirectory(anime);
            var journal = new List<TorLinkImportEntry>();
            ImportPlan Batch(string torrent, string show, int count)
            {
                var files = Enumerable.Range(1, count).Select(i => $"{torrent}/[Tsundere-Raws] {show} - {i:00} VOSTFR [WEBRIP 1080p].mp4").Select(x => new SourceFile(Path.Combine(dir, "downloads", x), x, 700_000_000)).ToList();
                var plan = MediaPlanner.Plan(torrent, "nyaa", files, libraries, null, MediaPlanner.KnownShows(journal));
                foreach (var folder in plan.Operations.Select(x => Path.GetDirectoryName(x.Destination)!).Distinct()) Directory.CreateDirectory(folder);
                journal.Add(new() { Id = new string((char)('a' + journal.Count), 40), Name = torrent, Kind = plan.Kind, LibraryRoot = plan.LibraryRoot, Files = plan.Operations.Select(x => new TorLinkImportedFile(x.RelativePath, x.Destination, x.Role)).ToList() });
                return plan;
            }
            string Placed(ImportPlan plan) => Path.GetRelativePath(anime, plan.Operations[0].Destination).Replace('\\', '/');
            Assert(Placed(Batch("[Tsundere-Raws] Kemono Jihen - BATCH VOSTFR (WKN) [1080p]", "Kemono Jihen", 12)) == "Kemono Jihen/Season 01/Kemono Jihen - S01E01.mp4", "First batch");
            var titans = Batch("[Tsundere-Raws] Shingeki no Kyojin S4 - BATCH VOSTFR (WKN) [1080p]", "Shingeki no Kyojin S4", 16);
            Assert(Placed(titans) == "Shingeki no Kyojin/Season 04/Shingeki no Kyojin - S04E01.mp4", "The second batch of the platform joined the first one's show: " + Placed(titans));

            // The other name after the tags: « (VOSTFR, …) », « (READNFO, VOSTFR, …) », never the tag itself.
            foreach (var (name, other) in new[]
            {
                ("Battle Spirits Re ZEKKAI NO KU S01E06 SUBFRENCH 1080p CR WEB-DL AAC2.0 x264-Tsundere-Raws (VOSTFR, Battle Spirits Re Zekkai no Kuu)", "Battle Spirits Re Zekkai no Kuu"),
                ("A Returners Magic Should Be Special S02E06 REPACK SUBFRENCH 1080p CR WEB-DL AAC2.0 x264-Tsundere-Raws (READNFO, VOSTFR, Kikansha no Mahou wa Tokubetsu desu 2nd Season, Gwihwanja ui Mabeop eun Teukbyeol haeya Hamnida)", "Kikansha no Mahou wa Tokubetsu desu"),
                ("Magic Knight Rayearth (2026) S01E03 MULTi AD 1080p CR WEB-DL AAC2.0 x264-Tsundere-Raws (VF, FRENCH, SUBFRENCH, VOSTFR, Mahou Kishi Rayearth)", "Mahou Kishi Rayearth"),
                ("Reincarnated as a Sword S02E07 SUBFRENCH 1080p ADN WEB-DL AAC2.0 x264-Tsundere-Raws (VOSTFR, Multi Subs, Tensei shitara Ken deshita II, TenKen 2, Reincarnated as a Sword Season 2)", "Tensei shitara Ken deshita II"),
                ("[ToonsHub] JoJos Bizarre Adventure S06E05 1080p NF WEB-DL DUAL AAC2.0 H.264 (JoJo no Kimyou na Bouken: Steel Ball Run, Dual-Audio, Multi-Subs)", "JoJo no Kimyou na Bouken: Steel Ball Run"),
            })
                Assert(ReleaseName.AlternateTitles(name) is [var title] && title == other && ReleaseRanking.Parse(name).Alternate == other, $"{name} → {string.Join(" ; ", ReleaseName.AlternateTitles(name))} / {ReleaseRanking.Parse(name).Alternate}");
            foreach (var name in new[] { "[Tsundere-Raws] Kemono Jihen - BATCH VOSTFR (WKN) [1080p]", "[Group] Show (ADN) [1080p]", "[Group] Show (VOSTFR) [1080p]", "[Group] Show (MULTi) [1080p]", "[Group] Show (Season 2) [1080p]", "[Group] Show (Part 2) [1080p]", "[Group] Show (Dual Audio, 1080p, English Sub)" })
                Assert(ReleaseName.AlternateTitles(name).Count == 0 && ReleaseRanking.Parse(name).Alternate is null, $"{name} → {string.Join(" ; ", ReleaseName.AlternateTitles(name))} / {ReleaseRanking.Parse(name).Alternate}");
            return Task.CompletedTask;
        });
        await Test("TorLink : les épisodes de Judas (« (Weekly) », nom anglais entre parenthèses) rejoignent chacun leur série", () =>
        {
            // Real names of nyaa (Judas). « (Weekly) » was taken for another name of every show: the weekly episode of a second
            // show joined the first one's folder (« Shingeki no Kyojin - S04E30 » in « Kimetsu no Yaiba Demon Slayer/Season 04 »);
            // and the English name after the title stayed in it: a folder « Kimetsu no Yaiba Demon Slayer », a batch of a show
            // placed before under its own name in a second folder, a film « Kimi no Na wa Your Name Movie ».
            const string Kimetsu = "[Judas] Kimetsu no Yaiba (Demon Slayer) - S05E08 [1080p][HEVC x265 10bit][Multi-Subs] (Weekly)";
            Assert(ReleaseName.AlternateTitles(Kimetsu) is ["Demon Slayer"] && ReleaseName.Show(Kimetsu) == ("Kimetsu no Yaiba", null), $"{string.Join(" ; ", ReleaseName.AlternateTitles(Kimetsu))} / {ReleaseName.Show(Kimetsu)}");
            foreach (var (name, title, year) in new (string, string, int?)[]
            {
                ("[Judas] Kimi no Na wa (Your Name) [BD 1080p][HEVC x265 10bit][Dual-Audio][Multi-Subs] (Movie)", "Kimi no Na wa", null),
                ("[Judas] Project Itoh - Harmony (2015) [1080p][HEVC x265 10bit][Multi-Audio][Multi-Subs] (Movie)", "Project Itoh - Harmony", 2015),
                // Words in parentheses inside a title stay, and so does a name a group gives first.
                ("[Group] Evangelion 2.22 You Can (Not) Advance (2009) [1080p].mkv", "Evangelion 2.22 You Can Not Advance", 2009),
                ("[Raze] (Demon Slayer) Kimetsu no Yaiba - Infinity Castle (2025) (Web) x265 10bit 1080p 144fps", "Demon Slayer Kimetsu no Yaiba - Infinity Castle", 2025),
            })
                Assert(ReleaseName.Movie(name) == (title, year), $"{name} → {ReleaseName.Movie(name)}");
            Assert(ReleaseName.AlternateTitles("[Judas] Kimi no Na wa (Your Name) [BD 1080p][HEVC x265 10bit][Dual-Audio][Multi-Subs] (Movie)") is ["Your Name"]
                && ReleaseRanking.Parse("[Judas] Bubble (2022) [1080p][HEVC x265 10bit][Dual-Audio][Multi-Subs] (Movie)").Alternate is null, "A note taken for a name");

            var dir = Path.Combine(testRoot, "torlink-weekly"); var anime = Path.Combine(dir, "ANIME"); var libraries = new MediaLibraries(null, null, anime);
            Directory.CreateDirectory(anime);
            var journal = new List<TorLinkImportEntry>();
            string Get(string torrent, params string[] files)
            {
                var sources = files.Select(x => new SourceFile(Path.Combine(dir, "downloads", x), x, 700_000_000)).ToList();
                var plan = MediaPlanner.Plan(torrent, "nyaa", sources, libraries, null, MediaPlanner.KnownShows(journal));
                foreach (var folder in plan.Operations.Select(x => Path.GetDirectoryName(x.Destination)!).Distinct()) Directory.CreateDirectory(folder);
                journal.Add(new() { Id = new string((char)('a' + journal.Count), 40), Name = torrent, Kind = plan.Kind, LibraryRoot = plan.LibraryRoot, Files = plan.Operations.Select(x => new TorLinkImportedFile(x.RelativePath, x.Destination, x.Role)).ToList() });
                return string.Join(" | ", plan.Operations.Select(x => Path.GetRelativePath(anime, x.Destination).Replace('\\', '/')));
            }
            string Episode(string name) => Get(name + ".mkv", name + ".mkv");
            var kimetsu = Episode(Kimetsu);
            Assert(kimetsu == "Kimetsu no Yaiba/Season 05/Kimetsu no Yaiba - S05E08.mkv", "Kimetsu no Yaiba: " + kimetsu);
            var titans = Episode("[Judas] Shingeki no Kyojin (Attack on Titan) - S04E30 [1080p][HEVC x265 10bit][Multi-Subs] (Weekly)");
            Assert(titans == "Shingeki no Kyojin/Season 04/Shingeki no Kyojin - S04E30.mkv", "The second show's weekly episode joined the first one's folder: " + titans);
            // A show placed before under its own name (SubsPlease): Judas' batch joins it.
            var mushoku = Episode("[SubsPlease] Mushoku Tensei S3 - 01 (1080p) [ABCDEF12]");
            const string Batch = "[Judas] Mushoku Tensei (Jobless Reincarnation) (Season 03) [1080p][HEVC x265 10bit][Dual-Audio][Multi-Subs] (Batch)";
            var batch = Get(Batch, $"{Batch}/[Judas] Mushoku Tensei - S03E02.mkv", $"{Batch}/[Judas] Mushoku Tensei - S03E03.mkv");
            Assert(mushoku == "Mushoku Tensei/Season 03/Mushoku Tensei - S03E01.mkv" && batch == "Mushoku Tensei/Season 03/Mushoku Tensei - S03E02.mkv | Mushoku Tensei/Season 03/Mushoku Tensei - S03E03.mkv"
                && Directory.GetDirectories(anime).Length == 3, $"The batch made a second folder: {mushoku} / {batch}");
            return Task.CompletedTask;
        });
        await Test("TorLink : deux séries dont les sorties ont le même mot entre parenthèses (« (Fixed) ») ont chacune leur dossier", () =>
        {
            // « (WKN) », then « (Weekly) » were put on a list, one after the other; « (Fixed) », « (Digital) » and « (Multiple Subtitle) »
            // were on none (2026-12-31): the first episode of a new show went to the folder of another one.
            var dir = Path.Combine(testRoot, "torlink-same-words"); var anime = Path.Combine(dir, "ANIME"); var libraries = new MediaLibraries(null, null, anime);
            Directory.CreateDirectory(anime);
            var journal = new List<TorLinkImportEntry>();
            string Get(string name)
            {
                var plan = MediaPlanner.Plan(name, "nyaa", [new SourceFile(Path.Combine(dir, "downloads", name), name, 700_000_000)], libraries, null, MediaPlanner.KnownShows(journal));
                foreach (var folder in plan.Operations.Select(x => Path.GetDirectoryName(x.Destination)!).Distinct()) Directory.CreateDirectory(folder);
                journal.Add(new() { Id = new string((char)('a' + journal.Count), 40), Name = name, Kind = plan.Kind, LibraryRoot = plan.LibraryRoot, Files = plan.Operations.Select(x => new TorLinkImportedFile(x.RelativePath, x.Destination, x.Role)).ToList() });
                return Path.GetRelativePath(anime, plan.Operations.Single().Destination).Replace('\\', '/');
            }
            void Is(string name, string place) { var at = Get(name); Assert(at == place, $"{name} → {at}"); }
            Is("[Group] Jujutsu Kaisen - S02E05 [1080p] (Fixed).mkv", "Jujutsu Kaisen/Season 02/Jujutsu Kaisen - S02E05.mkv");
            Is("[Group] Dandadan - S01E05 [1080p] (Fixed).mkv", "Dandadan/Season 01/Dandadan - S01E05.mkv");
            // On no list either.
            Is("[Group] Jujutsu Kaisen - S02E06 [1080p] (Zebra Cut).mkv", "Jujutsu Kaisen/Season 02/Jujutsu Kaisen - S02E06.mkv");
            Is("[Group] Sakamoto Days - S01E05 [1080p] (Zebra Cut).mkv", "Sakamoto Days/Season 01/Sakamoto Days - S01E05.mkv");
            // One title going on from the other, with a word that names nothing: two shows.
            Is("[Group] Naruto - S01E05 [1080p] (Fixed).mkv", "Naruto/Season 01/Naruto - S01E05.mkv");
            Is("[Group] Naruto Shippuden - S01E05 [1080p] (Fixed).mkv", "Naruto Shippuden/Season 01/Naruto Shippuden - S01E05.mkv");
            // Another name of a show, still: the title of one release in the parentheses of the other, whichever came first; the same
            // parentheses when one title goes on from the other.
            Is("[Judas] Kimetsu no Yaiba (Demon Slayer) - S04E08 [1080p].mkv", "Kimetsu no Yaiba/Season 04/Kimetsu no Yaiba - S04E08.mkv");
            Is("Demon.Slayer.S05E01.1080p.WEB.H264-GRP.mkv", "Kimetsu no Yaiba/Season 05/Kimetsu no Yaiba - S05E01.mkv");
            Is("[Other] Kimetsu no Yaiba Hashira Geiko-hen (Demon Slayer) - S05E02 [1080p].mkv", "Kimetsu no Yaiba/Season 05/Kimetsu no Yaiba - S05E02.mkv");
            Is("[SubsPlease] Sousou no Frieren - S01E05 (1080p) [ABCDEF12].mkv", "Sousou no Frieren/Season 01/Sousou no Frieren - S01E05.mkv");
            Is("Frieren.S01E06.1080p.WEB.H264-GRP (Sousou no Frieren).mkv", "Sousou no Frieren/Season 01/Sousou no Frieren - S01E06.mkv");
            // Said by a title since (« Demon Slayer », above): a name of the show wherever it is given.
            Is("[Third] Blade of Demon Destruction (Demon Slayer) - S05E03 [1080p].mkv", "Kimetsu no Yaiba/Season 05/Kimetsu no Yaiba - S05E03.mkv");
            return Task.CompletedTask;
        });
        await Test("TorLink : un mot de tag dans un titre (« Charlottes Web », « The Bad Batch », « A Complete Unknown ») reste dans le titre", () =>
        {
            // « Web » and « Opus » ended a film's title, « Batch » and « Complete » a show's: « Charlottes (2006) », every episode
            // of « Star Wars The Bad Batch » in a folder « Star Wars The Bad », « A Complete Unknown » placed as a series « A ».
            foreach (var (name, title, year) in new (string, string, int?)[]
            {
                ("Charlottes.Web.2006.1080p.BluRay.x264-HANDJOB", "Charlottes Web", 2006), ("Mr.Hollands.Opus.1995.1080p.BluRay.x264-SiNNERS", "Mr Hollands Opus", 1995),
                ("Unfriended.Dark.Web.2018.1080p.BluRay.x264-DRONES", "Unfriended Dark Web", 2018), ("Old.Film.WEB.x264-GRP", "Old Film", null), ("Old.Film.Opus.x264-GRP", "Old Film", null),
            })
                Assert(ReleaseName.Movie(name) == (title, year), $"{name} → {ReleaseName.Movie(name)}");
            const string Episode = "Star.Wars.The.Bad.Batch.S03E15.1080p.WEB.h264-ETHEL";
            Assert(ReleaseName.Show(Episode) == ("Star Wars The Bad Batch", null) && !ReleaseName.IsCompletePack(Episode), "The Bad Batch: " + ReleaseName.Show(Episode));
            Assert(ReleaseName.Show("Star Wars The Bad Batch Complete Series 1080p") == ("Star Wars The Bad Batch", null), "The Bad Batch, every episode");
            // Every episode, still: « Complete » or « Batch » before nothing, a tag, a language, « Series » or years.
            foreach (var name in new[] { "The.Office.US.Complete.Series.1080p.BluRay.x264", "Breaking.Bad.Complete.1080p.BluRay.x264", "Kaamelott.Integrale.FRENCH.1080p.BluRay.x264", "Kaamelott.Integrale.2005-2009.1080p",
                "[Tsundere-Raws] Kemono Jihen - BATCH VOSTFR (WKN) [1080p]", "Show.Complete-GRP", "Show Complete" })
                Assert(ReleaseName.IsCompletePack(name), "Not every episode: " + name);
            Assert(ReleaseName.Show("Kaamelott.Integrale.2005-2009.1080p") == ("Kaamelott", null) && !ReleaseName.IsCompletePack("A.Complete.Unknown.2024.1080p.BluRay.x264-GRP"), "Kaamelott, A Complete Unknown");
            // Every film too: « Complete » or « Intégrale » before « Movie », « Films », « Trilogy », « 8-Film », « 1-4 » or « Livres ».
            foreach (var (name, title) in new[]
            {
                ("Harry.Potter.Complete.Movie.Collection.1080p.BluRay.x264-GRP", "Harry Potter"), ("Harry Potter Complete 8-Film Collection (2001-2011) 1080p BluRay", "Harry Potter"),
                ("The.Godfather.Complete.Trilogy.1080p.BluRay.x264-GRP", "The Godfather"), ("Toy Story Complete Movies 1-4 1080p", "Toy Story"), ("Scream Complete 1-5 1080p", "Scream"),
                ("Mad Max Complete Anthology 1080p", "Mad Max"), ("Kaamelott.Integrale.Livres.I.a.VI.FRENCH.1080p.BluRay.x264-GRP", "Kaamelott"),
                ("[AnimeRG] Broken Blade Complete Movie Series [DUAL-AUDIO] [1080p] [HEVC] [x265] [pseudo]", "Broken Blade"),
            })
                Assert(ReleaseName.IsCompletePack(name) && ReleaseName.Show(name).Title == title && ReleaseRanking.Parse(name) is { Pack: true } read && read.Title == title,
                    $"{name} → {ReleaseName.Show(name)}, {ReleaseRanking.Parse(name).Title}, pack {ReleaseRanking.Parse(name).Pack}");
            var dir = Path.Combine(testRoot, "torlink-title-words"); var films = Path.Combine(dir, "FILMS"); var series = Path.Combine(dir, "SERIES");
            var libraries = new MediaLibraries(films, series, null);
            SourceFile File(string path, long size) => new(Path.Combine(dir, "downloads", path), path, size);
            const string Unknown = "A.Complete.Unknown.2024.1080p.BluRay.x264-GRP";
            var film = MediaPlanner.Plan(Unknown, "x1337", [File($"{Unknown}/{Unknown}.mkv", 10_000_000_000), File($"{Unknown}/A.Complete.Unknown.2024.Featurette.mkv", 600_000_000)], libraries);
            Assert(film.Kind == MediaKind.Movie && film.Operations[0].Destination == Path.Combine(films, "A Complete Unknown (2024)", "A Complete Unknown (2024).mkv"),
                $"A Complete Unknown: {film.Kind} " + string.Join(" | ", film.Operations.Select(x => x.Destination)));
            var batch = MediaPlanner.Plan(Episode, "x1337-tv", [File($"{Episode}.mkv", 2_000_000_000)], libraries);
            Assert(batch.Operations.Single().Destination == Path.Combine(series, "Star Wars The Bad Batch", "Season 03", "Star Wars The Bad Batch - S03E15.mkv"), "The Bad Batch: " + batch.Operations.Single().Destination);
            // A pack of films numbered as episodes keeps its title without « Complete Movie Series » (AnimeRG on nyaa).
            const string Blades = "[AnimeRG] Broken Blade Complete Movie Series [DUAL-AUDIO] [1080p] [HEVC] [x265] [pseudo]";
            var blades = MediaPlanner.Plan(Blades, "x1337-tv", [File($"{Blades}/[AnimeRG] Broken Blade - 01 [1080p] [Dual-Audio] [HEVC] [x265] [pseudo].mkv", 600_000_000),
                File($"{Blades}/[AnimeRG] Broken Blade - 02 [1080p] [Dual-Audio] [HEVC] [x265] [pseudo].mkv", 600_000_000)], libraries);
            Assert(blades.Operations.Select(x => x.Destination).SequenceEqual([Path.Combine(series, "Broken Blade", "Season 01", "Broken Blade - S01E01.mkv"), Path.Combine(series, "Broken Blade", "Season 01", "Broken Blade - S01E02.mkv")]),
                "Broken Blade: " + string.Join(" | ", blades.Operations.Select(x => x.Destination)));
            return Task.CompletedTask;
        });
        await Test("TorLink : dossier de téléchargement sur le disque de la bibliothèque, choisi seulement si TorLink n’en a pas", () =>
        {
            var dir = Path.Combine(testRoot, "torlink-drive"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var chosen = Path.Combine(dir, "Téléchargements TorLink");
            Assert(state.ChooseDownloadDirectory(chosen) && state.DownloadDirectory() == Path.GetFullPath(chosen) && Directory.Exists(chosen), "First download folder");
            Assert(!state.ChooseDownloadDirectory(Path.Combine(dir, "other")) && state.DownloadDirectory() == Path.GetFullPath(chosen), "An existing choice was replaced");
            if (OperatingSystem.IsWindows())
            {
                var downloads = @"C:\Users\Toi\Downloads\torlink";
                string? Beside(string? movies, string? series = null, string? anime = null) => TorLinkState.DownloadFolderBeside(new(movies, series, anime), downloads);
                Assert(Beside(@"C:\Users\Toi\Videos\Jellyfin\Films", @"C:\Users\Toi\Videos\Jellyfin\Séries") is null, "Same drive: nothing to change");
                Assert(Beside(@"D:\Media\Films", @"D:\Media\Séries", @"D:\Media\Animes") == @"D:\Media\Téléchargements TorLink", "Beside the library folders");
                Assert(Beside(@"D:\Films") == @"D:\Téléchargements TorLink", "Library folder at the top of a drive");
                Assert(Beside(@"D:\Séries\Films", @"D:\Séries") == @"D:\Téléchargements TorLink", "A folder inside another library folder");
                Assert(Beside(@"D:\") is null, "A library at the root of a drive leaves no room");
                Assert(Beside(@"D:\Films", @"E:\Séries") is null, "Library folders on two drives");
                Assert(Beside(null) is null, "No library folder");
            }
            return Task.CompletedTask;
        });
        await Test("TorLink et qBittorrent : disque monté dans le dossier des bibliothèques (point de montage), téléchargements déplacés dessus", () =>
        {
            var dir = Path.Combine(testRoot, "mount-point"); var media = Path.Combine(dir, "MEDIAS");
            var films = Path.Combine(media, "FILMS"); var series = Path.Combine(media, "SERIES"); var anime = Path.Combine(media, "ANIME");
            // C: holds everything but MEDIAS, a drive of its own mounted there (Path.GetPathRoot sees one drive for both).
            string? VolumeOf(string path) => Path.GetFullPath(path) is var full && (full == media || full.StartsWith(media + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                ? media + Path.DirectorySeparatorChar : dir + Path.DirectorySeparatorChar;
            var libraries = new MediaLibraries(films, series, anime);
            var oldDownloads = Path.Combine(dir, "Downloads", "torlink"); var beside = Path.Combine(media, "Téléchargements TorLink");
            Assert(TorLinkState.DownloadFolderBeside(libraries, oldDownloads, VolumeOf) == beside, "Mount point taken for the same drive");
            Assert(TorLinkState.DownloadFolderBeside(libraries, beside, VolumeOf) is null, "Already on the library's volume");
            Assert(TorLinkState.DownloadFolderBeside(new(media, null, null), oldDownloads, VolumeOf) is null, "A library at the root of the mounted drive leaves no room");
            Assert(TorLinkState.DownloadFolderBeside(new(films, Path.Combine(dir, "Séries"), null), oldDownloads, VolumeOf) is null, "Library folders on two volumes");

            var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var mine = Path.Combine(dir, "Videos", "Téléchargements TorLink");
            Directory.CreateDirectory(state.ConfigDirectory); Directory.CreateDirectory(state.DataDirectory);
            File.WriteAllText(state.ConfigFile, new JsonObject { ["downloadDir"] = mine, ["trackers"] = new JsonArray("udp://tracker") }.ToJsonString());
            File.WriteAllText(state.QueueFile, """[{"id":"aa","status":"completed"},{"id":"bb","status":"paused"}]""");
            File.WriteAllText(state.SeedsFile, """[{"id":"aa","status":"paused"}]""");
            Assert(!state.MoveDownloadDirectory(beside) && state.DownloadDirectory() == mine, "Moved with a paused download in the queue");
            File.WriteAllText(state.QueueFile, """[{"id":"aa","status":"completed"}]""");
            File.WriteAllText(state.SeedsFile, """[{"id":"aa","status":"seeding"}]""");
            Assert(!state.MoveDownloadDirectory(beside) && state.DownloadDirectory() == mine, "Moved while TorLink shares from the old folder");
            File.WriteAllText(state.SeedsFile, """[{"id":"aa","status":"paused"}]""");
            Assert(state.MoveDownloadDirectory(beside) && state.DownloadDirectory() == Path.GetFullPath(beside) && Directory.Exists(beside), "Not moved once idle");
            Assert(JsonNode.Parse(File.ReadAllText(state.ConfigFile))!["trackers"]![0]!.GetValue<string>() == "udp://tracker", "The rest of TorLink's config was lost");
            Assert(TorLinkState.DownloadFolderBeside(libraries, state.DownloadDirectory(), VolumeOf) is null, "Moved again");
            File.WriteAllText(state.ConfigFile, new JsonObject { ["downloadDir"] = Path.Combine(dir, "Mes torrents") }.ToJsonString());
            Assert(!state.MoveDownloadDirectory(beside), "A folder the person chose was moved");
            Assert(TorLinkState.MiraMayMove(TorLinkState.DefaultDownloadDirectory) && TorLinkState.MiraMayMove(Path.Combine(dir, "TorLink downloads")), "TorLink's default or Mira's folder");

            var qb = Path.Combine(media, "Téléchargements qBittorrent");
            Assert(Mira.Core.TorLink.QBittorrentHistory.DownloadFolder(libraries, VolumeOf) == qb, "qBittorrent: beside the library");
            Assert(Mira.Core.TorLink.QBittorrentHistory.FolderToUse("", libraries, VolumeOf) == qb, "qBittorrent: first choice");
            Assert(Mira.Core.TorLink.QBittorrentHistory.FolderToUse(Path.Combine(dir, "Videos", "Téléchargements qBittorrent"), libraries, VolumeOf) == qb, "qBittorrent: kept on the system drive");
            Assert(Mira.Core.TorLink.QBittorrentHistory.FolderToUse(Path.Combine(media, "Autre"), libraries, VolumeOf) == Path.Combine(media, "Autre"), "qBittorrent: a folder on the library's volume was changed");
            // FILMS itself the mount point: its parent is on C:, the folder goes at the root of FILMS's volume, which is the library: nothing better.
            string? FilmsMounted(string path) => Path.GetFullPath(path) is var full && (full == films || full.StartsWith(films + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                ? films + Path.DirectorySeparatorChar : dir + Path.DirectorySeparatorChar;
            Assert(Mira.Core.TorLink.QBittorrentHistory.FolderToUse(Path.Combine(dir, "x"), new(films, null, null), FilmsMounted) == Path.Combine(dir, "x"), "qBittorrent: moved into the library");
            return Task.CompletedTask;
        });
        await Test("TorLink : le titre choisi dans la recherche nomme le film dont le torrent s’appelle autrement, jamais une série ni un titre déjà là", async () =>
        {
            // Real downloads on a real PC, 2026-12-27: « Big Buck Bunny (2008) » chosen, « Nishant BBB NhaNc3 » in the library, with no poster.
            const string bunny = "Big Buck Bunny (2008) 1080p BluRay x264", steel = "Tears of Steel (2012) [1080p]";
            void Named(string torrent, string? chosen, string expected) => Assert(ChosenName.Of(torrent, chosen) == expected, $"{torrent} | {chosen} → {ChosenName.Of(torrent, chosen)}");
            Named("Nishant BBB NhaNc3", bunny, bunny); Named("Tears of Steel", steel, steel); Named("tears_of_steel_1080p.mkv", steel, steel);
            Named("Spiderman.1080p", "Spider-Man (2002) 1080p", "Spider-Man (2002) 1080p");
            // Enough by itself: its title and its year, or nothing better was chosen.
            foreach (var enough in new[] { "Big.Buck.Bunny.2008.1080p.x265-GRP", "Bunny 2008" }) Named(enough, bunny, enough);
            foreach (var none in new[] { null, "", " ", "Nishant", "1080p", "My film", "Demon Slayer S01 (2019)", new string('a', 40) }) Named("Nishant BBB NhaNc3", none, "Nishant BBB NhaNc3");
            // « The » and « of » make two films one no more than they do two: another title, the one chosen.
            Named("The Fog of 1080p", "The Lord of War (2005)", "The Lord of War (2005)");
            // A show's release says its title and its numbers: never renamed, whatever was chosen, neither is a pack of films.
            foreach (var show in new[] { "Kimetsu.no.Yaiba.S05E01.1080p", "[Judas] Kimetsu no Yaiba - 05 [1080p]", "Kimetsu no Yaiba Season 5", "Kimetsu no Yaiba Complete Series", "Toy Story 1-4 Collection" })
                Named(show, "Demon Slayer (2019) 1080p", show);
            Named("Frieren", "Frieren S02 (2026) 1080p", "Frieren");
            // A film the library already has under the torrent's name stays that one: never two versions.
            Assert(ChosenName.Of("Sen to Chihiro no Kamikakushi 2001", "Spirited Away (2001)", (title, year) => title == "Sen to Chihiro no Kamikakushi" && year == 2001) == "Sen to Chihiro no Kamikakushi 2001", "Held under the torrent's name");

            var dir = Path.Combine(testRoot, "torlink-chosen"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var films = Path.Combine(dir, "FILMS"); var series = Path.Combine(dir, "SERIES"); var profile = Path.Combine(dir, "profile");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, films, series }) Directory.CreateDirectory(folder);
            var importer = new TorLinkImporter(profile);
            object Item(char c, string name, string chosen) => new { id = new string(c, 40), name, source = "yts", sizeBytes = 10, magnet = $"magnet:?xt=urn:btih:{new string(c, 40)}&dn={Uri.EscapeDataString(chosen)}&tr=udp%3A%2F%2Ftracker.example", dir = downloads, completedAt = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds() };
            void Written(params string[] files) { foreach (var file in files) { var path = Path.Combine(downloads, file); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, new byte[10]); } }
            Written(Path.Combine("Nishant BBB NhaNc3", "bbb.mp4"), Path.Combine("Nishant BBB NhaNc3", "bbb.srt"), Path.Combine("Kimetsu no Yaiba", "Kimetsu no Yaiba - S05E01.mkv"), Path.Combine("Kimetsu no Yaiba", "Kimetsu no Yaiba - S05E02.mkv"));
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { Item('a', "Nishant BBB NhaNc3", bunny), Item('b', "Kimetsu no Yaiba", "Kimetsu no Yaiba (2019)") }));
            var libraries = new MediaLibraries(films, series, null);
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            var film = importer.Find(new string('a', 40))!;
            Assert(film is { State: TorLinkImportState.Imported, Title: "Big Buck Bunny (2008)", Name: bunny } && File.Exists(Path.Combine(films, "Big Buck Bunny (2008)", "Big Buck Bunny (2008).mp4")) && File.Exists(Path.Combine(films, "Big Buck Bunny (2008)", "Big Buck Bunny (2008).srt")), "The film chosen: " + film);
            var episodes = Directory.EnumerateFiles(series, "*", SearchOption.AllDirectories).Select(x => Path.GetFileName(x)).Order().ToList();
            Assert(episodes is [var one, var two] && one.EndsWith("S05E01.mkv", StringComparison.Ordinal) && two.EndsWith("S05E02.mkv", StringComparison.Ordinal), "A pack's episodes keep their numbers: " + string.Join(", ", episodes));
            Assert(!File.ReadAllText(Path.Combine(profile, "torlink-imports.json")).Contains("magnet:"), "Mira stored a magnet link");

            // A show whose numbers are in its files alone, chosen under another name: with the episodes that come after, never apart.
            Written(Path.Combine("Sousou no Frieren", "Sousou no Frieren - S01E01.mkv"), Path.Combine("Sousou no Frieren", "Sousou no Frieren - S01E02.mkv"), Path.Combine("Sousou no Frieren S01E03 1080p", "Sousou no Frieren S01E03 1080p.mkv"));
            // Several films in one download: each its own.
            Written(Path.Combine("Blender", "Sintel (2010).mkv"), Path.Combine("Blender", "Cosmos Laundromat (2015).mkv"));
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { Item('d', "Sousou no Frieren", "Beyond Journeys End (2023) 1080p"), Item('f', "Blender", "Open Movies (2015) 1080p") }));
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { Item('e', "Sousou no Frieren S01E03 1080p", "Sousou no Frieren S01E03 1080p") }));
            await importer.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            Assert(importer.Find(new string('d', 40)) is { Name: "Sousou no Frieren" } && Directory.EnumerateFiles(series, "*S01E0?.mkv", SearchOption.AllDirectories).Where(x => x.Contains("Frieren")).Select(x => Path.GetDirectoryName(x)).Distinct().Count() == 1, "A show numbered by its files alone, cut in two: " + string.Join(", ", Directory.EnumerateDirectories(series)));
            Assert(Directory.Exists(Path.Combine(films, "Sintel (2010)")) && Directory.Exists(Path.Combine(films, "Cosmos Laundromat (2015)")), "Films of one download: " + string.Join(", ", Directory.EnumerateDirectories(films)));

            // Placed under the torrent's name by an older Mira, then a file more to place: it joins the film where it is.
            Written(Path.Combine("Old One", "old.mp4"), Path.Combine("Old One", "old.srt"));
            Directory.CreateDirectory(Path.Combine(films, "Old One")); File.WriteAllBytes(Path.Combine(films, "Old One", "Old One.mp4"), new byte[10]);
            var journal = Path.Combine(dir, "older"); Directory.CreateDirectory(journal);
            File.WriteAllText(Path.Combine(journal, "torlink-imports.json"), JsonSerializer.Serialize(new TorLinkImportLog
            {
                Entries = [new() { Id = new string('c', 40), Name = "Old One", State = TorLinkImportState.Waiting, Files = [new(Path.Combine("Old One", "old.mp4"), Path.Combine(films, "Old One", "Old One.mp4"), "video")] }]
            }));
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { Item('c', "Old One", "Elephants Dream (2006) 1080p") }));
            var older = new TorLinkImporter(journal); await older.ProcessAsync(state, libraries, ImportMode.KeepSeeding, automatic: true);
            Assert(File.Exists(Path.Combine(films, "Old One", "Old One.srt")) && !Directory.Exists(Path.Combine(films, "Elephants Dream (2006)")), "The rest went to another folder: " + older.Entries[0]);
        });
        await Test("TorLink et qBittorrent : la taille de l’image dans un nom (« 1920x1080 ») n’est jamais l’année d’un film ni ne coupe une série en films", () =>
        {
            var dir = Path.Combine(testRoot, "torlink-sizes"); var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));
            SourceFile F(string path) => new(Path.Combine(dir, "downloads", path), path, 1_400_000_000);
            void Placed(string torrent, string[] files, params string[] expected)
            {
                var plan = MediaPlanner.Plan(torrent, null, [.. files.Select(F)], libraries);
                var targets = plan.Operations.Select(x => Path.GetRelativePath(dir, x.Destination).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
                Assert(targets.SequenceEqual(expected), $"{torrent}: {string.Join(" | ", targets)}");
            }
            Placed("Sintel.2010.1920x1080.H264", ["Sintel.2010.1920x1080.H264/Sintel.2010.1920x1080.H264.mkv"], "FILMS/Sintel (2010)/Sintel (2010).mkv");
            Placed("Sintel.1920x1080.H264", ["Sintel.1920x1080.H264/Sintel.1920x1080.H264.mkv"], "FILMS/Sintel/Sintel.mkv");
            foreach (var show in new[] { "Some Show 1920x1080", "[Group] Some Show (1920x1080)" })
                Placed(show, [$"{show}/Some Show - 01 1920x1080.mkv", $"{show}/Some Show - 02 1920x1080.mkv"], "ANIME/Some Show/Season 01/Some Show - S01E01.mkv", "ANIME/Some Show/Season 01/Some Show - S01E02.mkv");
            return Task.CompletedTask;
        });
        await Test("TorLink : une liste de lecture que TorLink écrit ne retient pas le dossier d’une série rangée", async () =>
        {
            // Real download, 2026-12-27: each season left a folder in TorLink's holding « playlist.m3u » alone, TorLink's own file.
            var dir = Path.Combine(testRoot, "torlink-playlist"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var series = Path.Combine(dir, "SERIES");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, series }) Directory.CreateDirectory(folder);
            var importer = new TorLinkImporter(Path.Combine(dir, "profile"));
            object Item(char c, string name) => new { id = new string(c, 40), name, sizeBytes = 10, dir = downloads, completedAt = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds() };
            void Pack(string name, params string[] others)
            {
                foreach (var file in new[] { name + ".S01E01.mkv", name + ".S01E02.mkv", "playlist.m3u" }.Concat(others))
                { var path = Path.Combine(downloads, name + ".S01", file); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, new byte[10]); }
            }
            Pack("Alpha"); Pack("Beta", "notes.txt"); Pack("Gamma", Path.Combine("Season 1", "playlist.m3u"));
            File.WriteAllText(Path.Combine(downloads, "playlist.m3u"), "mine");
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { Item('a', "Alpha.S01"), Item('b', "Beta.S01"), Item('c', "Gamma.S01") }));
            await importer.ProcessAsync(state, new MediaLibraries(null, series, null), ImportMode.Move, automatic: true);
            Assert(importer.Entries.All(x => x.State == TorLinkImportState.Imported) && !Directory.Exists(Path.Combine(downloads, "Alpha.S01")), "A folder with TorLink's playlist alone stayed");
            Assert(File.Exists(Path.Combine(downloads, "Beta.S01", "notes.txt")) && File.Exists(Path.Combine(downloads, "Beta.S01", "playlist.m3u")), "Something else is there: nothing deleted");
            Assert(Directory.Exists(Path.Combine(downloads, "Gamma.S01", "Season 1")), "A folder inside: nothing deleted");
            Assert(File.ReadAllText(Path.Combine(downloads, "playlist.m3u")) == "mine", "TorLink's own folder is never touched");
        });
        await Test("TorLink : fichiers exacts du .torrent, chemins normalisés et fichiers incomplets attendus", () =>
        {
            var multi = Bencode.ReadTorrent(TorrentBytes("Film: Cut?", [(["a", "b?.mkv"], 1)]))!;
            Assert(multi.Name == "Film: Cut?" && multi.Files.Single().RelativePath == Path.Combine("Film: Cut?", "a", "b.mkv"), "Multi-file layout differs from WebTorrent");
            var single = Bencode.ReadTorrent(TorrentBytes("Film: Cut?.mkv", [([], 7)], single: true))!;
            Assert(single.Files.Single() == new TorrentFileEntry("Film Cut.mkv", 7), "Single-file name not sanitised like fs-chunk-store");
            Assert(Bencode.ReadTorrent(Encoding.ASCII.GetBytes("d4:infod4:name")) is null && Bencode.ReadTorrent(Encoding.ASCII.GetBytes("l99999999999:")) is null, "Corrupt metadata accepted");
            var dir = Path.Combine(testRoot, "torrent-files"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data")); var downloads = Path.Combine(dir, "downloads");
            var id = new string('d', 40); const string name = "Pack.2004";
            Directory.CreateDirectory(state.TorrentsDirectory); Directory.CreateDirectory(Path.Combine(downloads, name, "Subs"));
            File.WriteAllBytes(Path.Combine(state.TorrentsDirectory, id + ".torrent"), TorrentBytes(name, [(["Pack.2004.mkv"], 20), (["Subs", "English.srt"], 5), (["..", "..", "notes.txt"], 3)]));
            File.WriteAllBytes(Path.Combine(downloads, name, "Pack.2004.mkv"), new byte[20]); File.WriteAllBytes(Path.Combine(downloads, name, "Subs", "English.srt"), new byte[4]);
            var completion = new TorLinkCompletion(id, name, "yts", 25, downloads, DateTimeOffset.UtcNow);
            Assert(TorLinkImporter.DownloadedFiles(state, completion) is null, "An incomplete subtitle was accepted");
            File.WriteAllBytes(Path.Combine(downloads, name, "Subs", "English.srt"), new byte[5]);
            var files = TorLinkImporter.DownloadedFiles(state, completion);
            Assert(files is { Count: 2 } && files.Any(x => x.RelativePath == Path.Combine(name, "Subs", "English.srt")) && files.All(x => x.Path.StartsWith(downloads, StringComparison.OrdinalIgnoreCase)), "Torrent file list not used exactly");
            return Task.CompletedTask;
        });
    }

    /// <summary>Finished downloads whose first one can't be read, in a way nobody foresaw.</summary>
    private sealed class BrokenDownload(List<TorLinkCompletion> history) : IDownloadSource
    {
        public bool Broken = true;
        public List<TorLinkCompletion>? ReadHistory() => history;
        public TorrentInfo? ReadTorrent(string id, out bool refused)
        {
            refused = false;
            return Broken && id == history[0].Id ? throw new InvalidOperationException("Unforeseen") : null;
        }
    }
}
