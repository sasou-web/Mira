using System.Globalization;
using System.IO;
using Mira.Core;
using Mira.Core.TorLink;
using static TestSupport;

/// <summary>
/// Odd packs, their names taken from the file lists of 1,648 real ones, nothing downloaded (ogsas, 2026-12-31): several shows in
/// one link, numbers no name says alone, films in a row, folders of everything. Each as a search finds it and as a pasted link,
/// which says nothing of where it comes from; what the link's window counts is what is placed.
/// </summary>
internal static class PackTests
{
    private const long Mb = 1_000_000;

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        var dir = Path.Combine(run.Root, "odd-packs");
        var libraries = new MediaLibraries(Path.Combine(dir, "FILMS"), Path.Combine(dir, "SERIES"), Path.Combine(dir, "ANIME"));

        // The same words around a number, « {0:000} ».
        static string[] Row(string pattern, int count, int from = 1) => Enumerable.Range(from, count).Select(n => string.Format(CultureInfo.InvariantCulture, pattern, n)).ToArray();
        static (string, long)[] Sized(long size, params string[] paths) => paths.Select(x => (x, size * Mb)).ToArray();
        // « Show/Season 01 24 | FILMS/Film 1 », then the extras and what stays in the downloads. In the library of anime or of
        // shows: a pasted link does not always say which. A search's paths as this computer writes them, a link's with « / ».
        string Placed(string name, string? source, (string Path, long Size)[] files)
        {
            var plan = MediaPlanner.Plan(name, source, files.Select(x => (Path: source is null ? x.Path : x.Path.Replace('/', Path.DirectorySeparatorChar), x.Size)).Select(x => new SourceFile(Path.Combine(dir, "downloads", x.Path), x.Path, x.Size)).ToList(), libraries);
            string Folder(ImportOperation x) => Path.GetDirectoryName(Path.GetRelativePath(dir, x.Destination))!.Replace('\\', '/').Replace("ANIME/", "").Replace("SERIES/", "");
            var shows = plan.Operations.Where(x => x.Role == "video").GroupBy(Folder).Select(g => $"{g.Key} {g.Count()}").Order(StringComparer.Ordinal).ToList();
            if (plan.Operations.Count(x => x.Role == "extra") is > 0 and var extras) shows.Add($"extras {extras}");
            if (files.Length - plan.Operations.Select(x => x.RelativePath).Distinct().Count() is > 0 and var left) shows.Add($"left {left}");
            return string.Join(" | ", shows);
        }
        // From a search for anime, and pasted: the same.
        void Same(string expected, string name, params (string Path, long Size)[] files)
        {
            var found = Placed(name, "nyaa", files); var pasted = Placed(name, null, files);
            Assert(found == expected, $"{name}, found: {found}");
            Assert(pasted == expected, $"{name}, pasted: {pasted}");
        }
        // Pasted: the libraries of shows, then what the window counts.
        void Pasted(string expected, string window, string name, params (string Path, long Size)[] files)
        {
            var pasted = Placed(name, null, files);
            Assert(pasted == expected, $"{name}, pasted: {pasted}");
            var link = MagnetLinks.Read(name, files.Select((f, i) => new LinkFile(i, f.Path, f.Size)).ToList());
            var said = $"{link.Episodes.Select(x => x.Show).Distinct().Count()} show, {link.Episodes.Count} episodes, {link.FilmCount} films";
            Assert(said == window, $"{name}, window: {said}");
        }

        await Test("Packs : un numéro que seuls les fichiers côte à côte disent (« BanG.Dream.01.VOSTFR », « [001] », « 第001集 »)", () =>
        {
            Same("BanG Dream/Season 01 13", "BanG.Dream.VOSTFR.1080p.WEB-DL.AAC.x264-WKN", Sized(1395, Row("BanG.Dream.VOSTFR.1080p.WEB-DL.AAC.x264-WKN/BanG.Dream.{0:00}.VOSTFR.1080p.WEB-DL.AAC.x264-WKN.mp4", 13)));
            Same("Slam Dunk/Season 01 101", "Slam Dunk 001-101", Sized(271, Row("Slam Dunk 001-101/[52wy][SlamDunk][{0:000}][Jpn_Chs_Cht][x264_aac][DVDRip][7FE2C8{0:00}].mkv", 101)));
            Same("犬夜叉/Season 01 167", "犬夜叉", Sized(801, Row("犬夜叉/犬夜叉：第{0:000}集 - 穿越时空的少女.mp4", 167)));
            Same("Bleach/Season 01 120", "Bleach.110-229.FRENCH.720p.AC3.x264", Sized(614, Row("Bleach.110-229.FRENCH.720p.AC3.x264/Bleach.{0:000}.FRENCH.720p.AC3.x264-RaToN.mkv", 120, 110)));
            Same("Sailor Moon Crystal/Season 01 26", "Sailor Moon Crystal", Sized(600, Row("Sailor Moon Crystal/[S01.E{0:00}] Sailor Moon Crystal - Act.mkv", 26)));
            // Two shows whose files have dots for spaces.
            Same("Ojamajo Doremi/Season 01 51 | Ojamajo Doremi/Season 02 49", "Ojamajo Doremi", [.. Sized(221, Row("Ojamajo Doremi/S1 Ojamajo Doremi/[Doremi].Ojamajo.Doremi.{0:00}.[640x480].[7A1AB2{0:00}].v2.mkv", 51)), .. Sized(206, Row("Ojamajo Doremi/S2 Ojamajo Doremi Sharp/[Doremi].Ojamajo.Doremi.Sharp.{0:00}.[640x480].[D77B6D{0:00}].v2.mkv", 49))]);
            // Films numbered in a row, a single file, volumes: no episodes.
            Same("FILMS/Rocky 1 1 | FILMS/Rocky 2 1 | FILMS/Rocky 3 1 | FILMS/Rocky 4 1 | FILMS/Rocky 5 1", "Rocky Collection", Sized(4000, Row("Rocky Collection/Rocky {0}.mkv", 5)));
            Same("FILMS/Dr No (1962) 1 | FILMS/From Russia With Love (1963) 1 | FILMS/Goldfinger (1964) 1 | FILMS/Thunderball (1965) 1", "James Bond Collection", Sized(2000, "James Bond Collection/01 - Dr No (1962).mkv", "James Bond Collection/02 - From Russia With Love (1963).mkv", "James Bond Collection/03 - Goldfinger (1964).mkv", "James Bond Collection/04 - Thunderball (1965).mkv"));
            return Task.CompletedTask;
        });

        await Test("Packs : une série entière d'un lien collé, avec ses films, ses spéciaux ou un récap : des épisodes, jamais un film en plusieurs versions", () =>
        {
            const string Naruto = "[Anime Time] Naruto Complete (001-220 + Movies) [BD] [Dual Audio][1080p][HEVC 10bit x265][AAC][Eng Sub]";
            Pasted("Naruto/Season 01 57 | Naruto/Season 02 43 | extras 2", "1 show, 100 episodes, 0 films", Naruto, [.. Sized(306, Row(Naruto + "/Season 01/[Anime Time] Naruto - {0:000} - Title.mkv", 57)), .. Sized(284, Row(Naruto + "/Season 02/[Anime Time] Naruto - {0:000} - Title.mkv", 43, 58)),
                .. Sized(1717, Naruto + "/Movies/[Anime Time] Naruto The Movie - Guardians Of The Crescent Moon Kingdom (2006).mkv", Naruto + "/Movies/[Anime Time] Naruto The Movie - Ninja Clash In The Land Of Snow (2004).mkv")]);
            const string Beside = "Kaze no Kuni BD 1080p";
            Pasted("Kaze no Kuni/Season 01 25 | extras 1 | left 1", "1 show, 25 episodes, 0 films", Beside, [.. Sized(900, Row(Beside + "/Kaze no Kuni - {0:00} [1080p].mkv", 25)), .. Sized(900, Beside + "/Kaze no Kuni - Recap [1080p].mkv", Beside + "/Kaze no Kuni - 01 [Uncut].mkv")]);
            // Nothing but « 01 Title », larger than most episodes but all alike: a link's window has nothing to measure them by.
            Pasted("To Love-Ru Trouble/Season 01 26", "1 show, 26 episodes, 0 films", "To Love-Ru Trouble", Row("To Love-Ru Trouble/{0:00} Title.mkv", 26).Select((x, i) => (x, (5600 + i * 7) * Mb)).ToArray());
            Pasted("FILMS/Star Wars Episode 4 A New Hope (1977) 1 | FILMS/Star Wars Episode 5 The Empire Strikes Back (1980) 1 | FILMS/Star Wars Episode 6 Return of the Jedi (1983) 1", "0 show, 0 episodes, 3 films", "Star Wars M01 E04", Sized(9000, "Star Wars M01 E04/Star Wars Episode 4 A New Hope (1977).mkv", "Star Wars M01 E04/Star Wars Episode 5 The Empire Strikes Back (1980).mkv", "Star Wars M01 E04/Star Wars Episode 6 Return of the Jedi (1983).mkv"));
            return Task.CompletedTask;
        });

        await Test("Packs : la saison dite par le dossier (« Livre I », « 2º Temporada », « 2 - Saison 2 », « Series 1 (…) », S1940E20)", () =>
        {
            Same("Kaamelott/Season 01 20 | Kaamelott/Season 02 20 | Kaamelott/Season 04 20", "Kaamelott Integrale", [.. Sized(40, Row("Kaamelott Integrale/Livre I/{0:00} - Titre.avi", 20)), .. Sized(40, Row("Kaamelott Integrale/Livre II/{0:00} - Titre.avi", 20)), .. Sized(40, Row("Kaamelott Integrale/Livre IV/{0:00} - Titre.avi", 20))]);
            Same("Natsume Yuujinchou/Season 01 13 | Natsume Yuujinchou/Season 02 13", "Natsume Yuujinchou", [.. Sized(194, Row("Natsume Yuujinchou/Natsume Yuujinchou 1º Temporada/Natsume Yuujinchou {0:00}.avi", 13)), .. Sized(194, Row("Natsume Yuujinchou/Natsume Yuujinchou 2º Temporada/Natsume Yuujinchou {0:00}.mkv", 13))]);
            Same("Rabbit/Season 01 12 | Rabbit/Season 02 12", "Rabbit Integrale", [.. Sized(300, Row("Rabbit Integrale/1 - Rabbit/{0:00}.mp4", 12)), .. Sized(300, Row("Rabbit Integrale/2 - Saison 2/Rabbit S02E{0:00}.mp4", 12))]);
            Same("The Black Adder/Season 01 6 | The Black Adder/Season 02 6", "The Black Adder", [.. Sized(350, Row("The Black Adder/01-Series 1 (The Black Adder)/{0:00} - Title.avi", 6)), .. Sized(350, Row("The Black Adder/02-Series 2 (Blackadder II)/{0:00} - Title.avi", 6))]);
            Same("Tom and Jerry/Season 1940 3 | Tom and Jerry/Season 1941 4", "Tom and Jerry", [.. Sized(90, Row("Tom and Jerry/Season 1940/Tom and Jerry - S1940E{0:00} - Title.mkv", 3)), .. Sized(90, Row("Tom and Jerry/Season 1941/Tom and Jerry - S1941E{0:00} - Title.mkv", 4))]);
            return Task.CompletedTask;
        });

        await Test("Packs : plusieurs séries dans un lien, leurs fichiers rien que des numéros, leurs dossiers « OVA » et « Movies »", () =>
        {
            Same("Index I/Season 01 24 | Index II/Season 01 24 | Railgun/Season 01 24", "Index+Railgun 1080p", [.. Sized(755, Row("Index+Railgun 1080p/Index I 1080p/{0:00} - Title.mkv", 24)), .. Sized(820, Row("Index+Railgun 1080p/Index II 1080p/{0:00} - Title.mkv", 24)), .. Sized(903, Row("Index+Railgun 1080p/Railgun 1080p/{0:00} - Title.mkv", 24))]);
            // Three films lie beside the two folders.
            Same("Dirty Pair Flash/Season 01 16 | Dirty Pair/Season 01 26 | FILMS/Dirty Pair Affair of Nolandia 1 | FILMS/Dirty Pair Project Eden 1", "Dirty Pair Anime - Complete Collection (Dual Audio)", [.. Sized(900, Row("Dirty Pair Anime - Complete Collection (Dual Audio)/Dirty Pair/{0:00} Title.mkv", 26)), .. Sized(826, Row("Dirty Pair Anime - Complete Collection (Dual Audio)/Dirty Pair Flash/{0:00} Title.mkv", 16)),
                .. Sized(2040, "Dirty Pair Anime - Complete Collection (Dual Audio)/Dirty Pair  Affair of Nolandia.mkv", "Dirty Pair Anime - Complete Collection (Dual Audio)/Dirty Pair  Project Eden.mkv")]);
            // One show, its episodes cut in two folders; its parts in folders: never two shows.
            Same("InuYasha/Season 01 100", "InuYasha", [.. Sized(241, Row("InuYasha/TV 1-50/InuYasha_{0:000}_(a4e).ogm", 50)), .. Sized(243, Row("InuYasha/TV 51-100/InuYasha_{0:000}_(a4e).ogm", 50, 51))]);
            // What a folder « OVA » holds goes with the main show; a film in « Movies » is a film.
            Same("FILMS/The Fuma Conspiracy 1 | Kaze no Kuni Flash/Season 01 13 | Kaze no Kuni/Season 01 26", "Kaze no Kuni Complete", [.. Sized(500, Row("Kaze no Kuni Complete/Kaze no Kuni/[Grp] Kaze no Kuni - {0:00}.mkv", 26)), .. Sized(500, Row("Kaze no Kuni Complete/Kaze no Kuni Flash/[Grp] Kaze no Kuni Flash - {0:00}.mkv", 13)),
                .. Sized(1500, "Kaze no Kuni Complete/Movies, Specials & OVA/(1987) The Fuma Conspiracy/The Fuma Conspiracy.mkv")]);
            return Task.CompletedTask;
        });

        await Test("Packs : des films, chacun le sien (année devant, entre crochets, ordre, aucun an)", () =>
        {
            Same("FILMS/Castle in the Sky (1986) 1 | FILMS/Grave of the Fireflies (1988) 1 | FILMS/My Neighbor Totoro (1988) 1 | FILMS/Nausicaa of the Valley of the Wind (1984) 1", "Studio.Ghibli.-.Movie.00-03.-.[1984-1988].[1080p.BluRay.x264].[DHD]", Sized(6000, "G/Studio.Ghibli.-.Movie.00.-.Nausicaa.of.the.Valley.of.the.Wind.[1984].[1080p.BluRay.x264].[DHD].mkv", "G/Studio.Ghibli.-.Movie.01.-.Castle.in.the.Sky.[1986].[1080p.BluRay.x264].[DHD].mkv",
                "G/Studio.Ghibli.-.Movie.02.-.Grave.of.the.Fireflies.[1988].1080p.BluRay.x264.DHD.mkv", "G/Studio.Ghibli.-.Movie.03.-.My.Neighbor.Totoro.[1988].1080p.BluRay.x264.DHD.mkv"));
            Same("FILMS/Grave of the Fireflies (1988) 1 | FILMS/Laputa Castle in the Sky (1986) 1 | FILMS/Porco Rosso (1992) 1", "Studio Ghibli Movies 720p", Sized(5000, "S/(1986) Laputa Castle in the Sky (720p Blu-ray 8bit Dual Audio) [NoobSubs] [F037638F].mkv", "S/(1988) Grave of the Fireflies (720p Blu-ray 8bit Dual Audio) [NoobSubs] [3E904CC4].mkv", "S/(1992) Porco Rosso (720p Blu-ray 8bit Dual Audio) [NoobSubs] [5F2E500A].mkv"));
            Same("FILMS/Kiki's Delivery Service 1 | FILMS/Porco Rosso (1992) 1 | FILMS/Spirited Away 1 | FILMS/Tonari no Totoro 1", "Studio Ghibli - Hayao Miyazaki Collection [BD 720P]", Sized(1200, "H/[Omar Hidan] Kiki's Delivery Service [BD x264 720p AAC][F9A0AC16].mkv", "H/[Omar Hidan] Spirited Away [BD 720p x264 AAC][4B5D1CE4].mkv", "H/[Omar Hidan] Tonari no Totoro [BD x264 720p AAC][52AF7505].mkv", "H/[Omar Hidan] Porco Rosso 1992 [BD x264 720p AAC][4489E1C3].mkv"));
            Same("FILMS/Fantasia (1940) 1 | FILMS/Fantasia 2000 (1999) 1 | FILMS/Moana (2016) 1 | FILMS/Zootopia (2016) 1", "Disney Classics", Sized(700, "Disney Classics/1940 - Fantasia.mkv", "Disney Classics/1999 - Fantasia 2000.mkv", "Disney Classics/2016 - Zootopia.mkv", "Disney Classics/2016 - Moana.mkv"));
            Same("FILMS/Ant-Man 1 | FILMS/Black Panther 1 | FILMS/Iron Man 3 1 | FILMS/Thor - Ragnarok 1 | FILMS/Thor 1", "Marvel Collection", [.. Sized(1600, "Marvel Collection/17. Thor - Ragnarok.mkv", "Marvel Collection/18. Black Panther.mkv"), .. Sized(1100, "Marvel Collection/07. Iron Man 3.mkv", "Marvel Collection/10. Ant-Man.mkv"), .. Sized(720, "Marvel Collection/04. Thor.mkv")]);
            return Task.CompletedTask;
        });

        await Test("Packs : « Clannad.2007.TV » rangé sous le nom de la série, et ses vieux .ogm rangés comme les autres vidéos", () =>
        {
            Same("Clannad (2007)/Season 01 24", "Clannad.2007.TV.BDRIP.1080P.X264.DTS-HDMA.[5.1CH]", Sized(900, Row("Clannad.2007.TV.BDRIP.1080P.X264.DTS-HDMA.[5.1CH]/Clannad.2007.TV.BDRIP.1080P.X264.DTS-HDMA.[5.1CH].EP{0:00}.mkv", 24)));
            Same("Black Clover/Season 01 24", "Black Clover TV", Sized(300, Row("Black Clover TV/Black Clover - {0:00} (1280x720 x264 AAC).mkv", 24)));
            // A show whose name ends so says its seasons.
            Same("Life on TV/Season 01 6", "Life on TV S01 1080p WEB-DL", Sized(900, Row("Life on TV S01 1080p WEB-DL/Life.on.TV.S01E{0:00}.1080p.WEB-DL.mkv", 6)));
            return Task.CompletedTask;
        });

        await Test("Packs : une année à venir, un pack « TV + OVA », un « Re-encode », des dossiers d'extras numérotés", () =>
        {
            Same("Bubblegum Crisis 2040/Season 01 26", "Bubblegum Crisis 2040", Sized(361, Row("Bubblegum Crisis 2040/Bubblegum Crisis 2040 - {0} (DVD 640x480 x264 AAC).mkv", 26)));
            Same("Kaze no Kuni/Season 01 13", "Kaze no Kuni TV + OVA", Sized(361, Row("Kaze no Kuni TV + OVA/Kaze no Kuni - {0:00}.mkv", 13)));
            Same("Hellsing Ultimate/Season 01 10 | extras 1", "Hellsing Ultimate", [.. Sized(1024, Row("Hellsing Ultimate/2a. Ultimate/Hellsing Ultimate - S01E{0:00} (1080p).mkv", 10)), .. Sized(1395, "Hellsing Ultimate/2d. Extras/Anime Vegas 2010 Panel (1080p).mkv")]);
            Assert(ReleaseName.Show("Archer.S07E06.WEB-DL.Re-encode.mkv").Title == "Archer" && ReleaseName.Show("King.of.the.Hill.S15E06.Ch-Ch-Ch-Changes.mkv").Title == "King of the Hill" && ReleaseName.Show("Hellsing (2001) (Dual Audio) DVD Remux (glm8892)") == ("Hellsing", 2001)
                && ReleaseName.Season("Kaze no Kuni TV + OVA") is null && ReleaseName.Season("Kaguya-sama - OVA") == 0, "Names");
            return Task.CompletedTask;
        });

        await Test("Packs : un nom tout entre crochets (« [DBD-Raws][BanG Dream! Ave Mujica][01][1080P] ») : son titre, et ce que le fichier est", () =>
        {
            Same("BanG Dream! Ave Mujica/Season 01 13", "[DBD-Raws][BanG Dream! Ave Mujica][01-13TV全集+特典映像][1080P][BDRip][HEVC-10bit][FLAC][MKV]", Sized(900, Row("[DBD-Raws][BanG Dream! Ave Mujica][01-13TV全集]/[DBD-Raws][BanG Dream! Ave Mujica][{0:00}][1080P][BDRip][HEVC-10bit][FLAC].mkv", 13)));
            // The name metadata knows, when only the files give it.
            Same("Lucky Star/Season 01 24 | extras 1", "[DBD-Raws][幸运星][01-24TV全集+OVA+SP][1080P][BDRip][FLACx2][MKV]", [.. Sized(700, Row("[DBD-Raws][幸运星]/[DBD-Raws][Lucky Star][{0:00}][1080P][BDRip][FLACx2].mkv", 24)), ("[DBD-Raws][幸运星]/[DBD-Raws][Lucky Star][NCOP][1080P][BDRip][FLACx2].mkv", 60 * Mb)]);
            // « Black Butler 2 »: its number is its title's, its OVAs never the second episode of « Black Butler ».
            Same("Black Butler 2/Season 01 12 | Black Butler/Season 01 24 | extras 7", "[philosophy-raws][Black Butler]", [.. Sized(2200, Row("[philosophy-raws][Black Butler]/[philosophy-raws][Black Butler][{0:00}][BDRIP][1920X1080].mkv", 24)),
                .. Sized(2200, Row("[philosophy-raws][Black Butler]/[philosophy-raws][Black Butler 2][{0:00}][BDRIP][1920X1080].mkv", 12)), .. Sized(2200, Row("[philosophy-raws][Black Butler]/[philosophy-raws][Black Butler 2][OVA{0}][BDRIP][1920X1080].mkv", 6)),
                ("[philosophy-raws][Black Butler]/[philosophy-raws][Black Butler][OVA][BDRIP][1920X1080].mkv", 2200 * Mb)]);
            Assert(ReleaseName.Show("[1080P][DBD-Raws][数码宝贝5：拯救者][01-48TV全集+SP][Remux][MKV]").Title == "数码宝贝5：拯救者" && ReleaseName.Show("[初音岛1][28]").Title == "初音岛1" && ReleaseName.Show("[冷番补完字幕组][银河铁道999][銀河鉄道999][Galaxy Express 999][1080p][内封简繁中字]").Title == "Galaxy Express 999" && ReleaseName.Show("[FatCatRAW][D.C.][BDBOX][BDRIP]").Title == "D.C", "Titles in brackets");
            Assert(ReleaseName.Show("[Erai-raws][Batch] Show - 01 [1080p].mkv").Title == "Show" && ReleaseName.Show("[Group][Other Group] Show - 01 [1080p].mkv").Title == "Show", "A title beside the brackets");
            Assert(ReleaseName.Show("[Kawaiika-Raws] (2006) Bartender [BDRip 1920x1080 HEVC FLAC]") == ("Bartender", 2006) && ReleaseName.Movie("(1986) Castle in the Sky.mkv") == ("Castle in the Sky", 1986) && ReleaseName.Movie("(500) Days of Summer (2009).mkv").Year == 2009, "The year first");
            return Task.CompletedTask;
        });
        await Test("Packs : une saison dans un dossier à elle (« Jujutsu Kaisen S2 », « Yama no Susume Second Season ») : une saison de la série, pas une autre", () =>
        {
            Same("FILMS/Gekijouban Jujutsu Kaisen 0 1 | Jujutsu Kaisen/Season 01 24 | Jujutsu Kaisen/Season 02 23", "[VCB-Studio] Jujutsu Kaisen", [.. Sized(1500, Row("[VCB-Studio] Jujutsu Kaisen/[VCB-Studio] Jujutsu Kaisen [Ma10p_1080p]/[VCB-Studio] Jujutsu Kaisen [{0:00}][Ma10p_1080p][x265_flac].mkv", 24)),
                .. Sized(1500, Row("[VCB-Studio] Jujutsu Kaisen/[VCB-Studio] Jujutsu Kaisen S2 [Ma10p_1080p]/[VCB-Studio] Jujutsu Kaisen S2 [{0:00}][Ma10p_1080p][x265_flac].mkv", 23)),
                ("[VCB-Studio] Jujutsu Kaisen/[VCB-Studio] Gekijouban Jujutsu Kaisen 0 [Ma10p_1080p]/[VCB-Studio] Gekijouban Jujutsu Kaisen 0 [Ma10p_1080p][x265_flac].mkv", 9000 * Mb)]);
            Same("Yama no Susume/Season 01 12 | Yama no Susume/Season 02 24", "[VCB-Studio] Yama no Susume", [.. Sized(300, Row("[VCB-Studio] Yama no Susume/[VCB-Studio] Yama no Susume [Ma10p_1080p]/[VCB-Studio] Yama no Susume [{0:00}][Ma10p_1080p][x265_flac].mkv", 12)),
                .. Sized(800, Row("[VCB-Studio] Yama no Susume/[VCB-Studio] Yama no Susume Second Season [Ma10p_1080p]/[VCB-Studio] Yama no Susume Second Season [{0:00}][Ma10p_1080p][x265_flac].mkv", 24))]);
            // A year each and the same name: two shows.
            Same("K-ON! 2009/Season 01 14 | K-ON!! 2010/Season 01 27", "K-ON! All", [.. Sized(2500, Row("K-ON! All/K-ON! 2009 [BD 1920x1080 AVC FLAC]/K-ON! 2009 - EP{0:00} [BD 1920x1080 AVC FLACx3].mkv", 14)), .. Sized(2500, Row("K-ON! All/K-ON!! 2010 [BD 1920x1080 AVC FLAC]/K-ON!! 2010 - EP{0:00} [BD 1920x1080 AVC FLACx3].mkv", 27))]);
            // In an order of its own, each folder stays a title (2026-11-16).
            Same("Owarimonogatari 2nd Season/Season 01 7 | Owarimonogatari/Season 01 12", "Monogatari", [.. Sized(1500, Row("Monogatari/13. Owarimonogatari/Owarimonogatari {0:00} - Ougi Formula.mkv", 12)), .. Sized(1500, Row("Monogatari/14. Owarimonogatari 2nd Season/Owarimonogatari 2nd Season {0:00} - Mayoi Hell.mkv", 7))]);
            return Task.CompletedTask;
        });
        await Test("Packs : un même titre et une même année après chaque numéro : des épisodes ; des films courts et des films numérotés : des films", () =>
        {
            Same("Princess Tutu (2002)/Season 01 26", "Princess Tutu (2002) [kuchikirukia]", Sized(1900, Row("Princess Tutu (2002) [kuchikirukia]/{0:00}. Princess Tutu (2000) [BD 1080p Hi10P][kuchikirukia].mkv", 26)));
            Same("FILMS/Byousoku 5 Centimeter 1 | FILMS/Hoshi wo Ou Kodomo 1 | FILMS/Kotonoha no Niwa 1 | FILMS/Kumo no Mukou 1", "[Kamigami] 新海誠 Shinkai Makoto", ("Shinkai/[Kamigami] Byousoku 5 Centimeter [BD x264 1920x1080].mkv", 5300 * Mb), ("Shinkai/[Kamigami] Hoshi wo Ou Kodomo [BD x264 1920x1080].mkv", 8000 * Mb),
                ("Shinkai/[Kamigami] Kumo no Mukou [BD x264 1920x1080].mkv", 7000 * Mb), ("Shinkai/[Kamigami] Kotonoha no Niwa [BD x264 1920x1080].mkv", 3500 * Mb));
            Same(string.Join(" | ", Row("FILMS/Gekijouban Kara no Kyoukai - {0}. Fuukei {0} 1", 7)), "[TPN] Kara no Kyoukai", Sized(3900, Row("[TPN] Kara no Kyoukai/[TPN] Gekijouban Kara no Kyoukai - {0}. Fuukei {0} [BD 1920x1080 x264 FLAC].mkv", 7)));
            return Task.CompletedTask;
        });
        await Test("Packs : menus, pubs et clips d'un disque : jamais des épisodes spéciaux ni des films ; deux séries dans un dossier ; un générique sans nom de série", () =>
        {
            Same("Show/Season 01 12 | extras 8", "[VCB-Studio] Show [Ma10p_1080p]", [.. Sized(900, Row("[VCB-Studio] Show/[VCB-Studio] Show [{0:00}][Ma10p_1080p][x265_flac].mkv", 12)), .. Sized(20, Row("[VCB-Studio] Show/SPs/[VCB-Studio] Show [CM{0:00}][Ma10p_1080p][x265_flac].mkv", 5)), .. Sized(40, Row("[VCB-Studio] Show/SPs/[VCB-Studio] Show [Menu{0:00}][Ma10p_1080p][x265_flac].mkv", 3))]);
            Same("Show/Season 01 12 | extras 30", "[ReinForce] Show (BDRip 1920x1080 x264 FLAC)", [.. Sized(900, Row("[ReinForce] Show/[ReinForce] Show - {0:00} (BDRip 1920x1080 x264 FLAC).mkv", 12)), .. Sized(300, Row("[ReinForce] Show/10-th Anniversary BD-BOX/Menu/Disc {0:00}.mkv", 20)), .. Sized(50, Row("[ReinForce] Show/10-th Anniversary BD-BOX/PV/PV{0:00}.mkv", 10))]);
            Assert(!Placed("Show BD-BOX", null, Sized(3000, Row("Show BD-BOX/BDMV/STREAM/{0:00000}.m2ts", 6, 4))).Contains("FILMS/00004", StringComparison.Ordinal), "A disc's clips are no films");
            Same("Show 3 - Mirai Hen/Season 01 12 | Show 3 - Zetsubou Hen/Season 01 11 | Show/Season 01 13", "[LoliHouse] Show", [.. Sized(700, Row("[LoliHouse] Show/[LoliHouse] Show [BDRip 1080p]/[LoliHouse] Show - {0:00} [BDRip 1080p].mkv", 13)),
                .. Sized(700, Row("[LoliHouse] Show/[LoliHouse] Show 3 [BDRip 1080p]/[LoliHouse] Show 3 - Mirai Hen - {0:00} [BDRip 1080p].mkv", 12)), .. Sized(700, Row("[LoliHouse] Show/[LoliHouse] Show 3 [BDRip 1080p]/[LoliHouse] Show 3 - Zetsubou Hen - {0:00} [BDRip 1080p].mkv", 11))]);
            var files = Row("Mirai Nikki/Mirai Nikki - {0:00}.mkv", 3).Append("Mirai Nikki/NC/NCED1 - Blood Teller.mkv").Select(x => new SourceFile(Path.Combine(dir, "downloads", x), x, 900 * Mb)).ToList();
            var extras = string.Join(", ", MediaPlanner.Plan("Mirai Nikki", "nyaa", files, libraries).Operations.Where(x => x.Role == "extra").Select(x => Path.GetFileName(x.Destination)));
            Assert(extras == "Mirai Nikki - NCED01.mkv", $"An ending takes its show's name: {extras}");
            return Task.CompletedTask;
        });
        await Test("Packs : deux séries dans un même dossier, leur « 18.5 », leur « 00 » et leurs bandes-annonces ; un même nom et une autre année", () =>
        {
            const string Sao = "[ReinForce] Sword Art Online (BDRip 1920x1080 x264 FLAC)";
            Same("Sword Art Online ~Alicization/Season 01 24 | Sword Art Online ~Alicization~ War of Underworld/Season 00 1 | Sword Art Online ~Alicization~ War of Underworld/Season 01 23 | Sword Art Online/Season 01 25 | extras 10", Sao, [.. Sized(1503, Row(Sao + "/[ReinForce] Sword Art Online I/[ReinForce] Sword Art Online - {0:00} (BDRip 1920x1080 x264 FLAC).mkv", 25)),
                .. Sized(2430, Row(Sao + "/[ReinForce] Sword Art Online ~Alicization~/[ReinForce] Sword Art Online ~Alicization~ {0:00} (BDRip 1920x1080 x264 FLAC).mkv", 24)),
                .. Sized(1505, Row(Sao + "/[ReinForce] Sword Art Online ~Alicization~/[ReinForce] Sword Art Online ~Alicization~ War of Underworld {0:00} (BDRip 1920x1080 x264 FLAC).mkv", 24, 0)),
                .. Sized(1400, Sao + "/[ReinForce] Sword Art Online ~Alicization~/[ReinForce] Sword Art Online ~Alicization~ 18.5 (BDRip 1920x1080 x264 FLAC).mkv"),
                .. Sized(70, Row(Sao + "/[ReinForce] Sword Art Online ~Alicization~/Extra/PV/PV{0:00}.mkv", 9))]);
            Same("Rozen Maiden 2013/Season 01 13 | Rozen Maiden ~Träumend/Season 01 12 | Rozen Maiden/Season 01 12", "Rozen Maiden", [.. Sized(786, Row("Rozen Maiden/Rozen Maiden/[ReinForce] Rozen Maiden - {0:00} (BDRip 1280x720 x264 FLAC).mkv", 12)), .. Sized(726, Row("Rozen Maiden/Rozen Maiden ~Träumend~/[ReinForce] Rozen Maiden ~Träumend~ {0:00} (BDRip 1280x720 x264 FLAC).mkv", 12)),
                .. Sized(1183, Row("Rozen Maiden/Rozen Maiden ~Zurückspulen~/[ReinForce] Rozen Maiden ~2013~ {0:00} (BDRip 1920x1080 x264 FLAC).mkv", 13))]);
            Same("K-ON! 2009/Season 01 14 | K-ON!!/Season 01 27", "K-ON! All", [.. Sized(943, Row("K-ON! All/K-ON! 2009 [BD 1920x1080 AVC FLAC]/K-ON! 2009 - EP{0:00} [BD 1920x1080 AVC FLACx3].mkv", 14)), .. Sized(1355, Row("K-ON! All/[philosophy-raws][K-ON!!]/[philosophy-raws][K-ON!!][{0:00}][BDRIP][Hi10P FLAC][1920X1080].mkv", 27))]);
            return Task.CompletedTask;
        });
        await Test("Packs : une série et ses films dans un nom (« Ranma ½ TV + Movies + OVAs »), neuf courts sans titre, la lettre d'un titre devant son numéro", () =>
        {
            const string Ranma = "[Refha] Ranma ½ TV + Movies + OVAs [BD 1080p HEVC FLAC+AAC] [Multiple languages]";
            Same("Ranma ½/Season 01 161 | extras 4", Ranma, [.. Sized(1576, Row(Ranma + "/[Refha] Ranma ½ {0:000} [9E3779B1].mkv", 161)), .. Sized(4000, Ranma + "/Movies/[Refha] Ranma ½ Movie 1 - Big Trouble in Nekonron, China.mkv"), .. Sized(62, Row(Ranma + "/Bonus/Specials/Ranma ½ Special - Fever {0:00}.mkv", 3))]);
            const string Kindaichi = "[1080P][DBD-Raws][金田一少年事件簿][001-148TV全集+剧场版+SP][Remux][简繁外挂][AC3][MKV]";
            Same("Kindaichi Shounen no Jikenbo/Season 01 148", Kindaichi, Sized(3355, Row(Kindaichi + "/[1080P][DBD-Raws][Kindaichi Shounen no Jikenbo][{0:000}][Remux][ENG][AC3].mkv", 148)));
            Same("Appleseed/Season 01 13 | extras 1", "[1988-2014] Appleseed_OVA.MOVIE.TV", [.. Sized(2104, Row("[1988-2014] Appleseed_OVA.MOVIE.TV/[2011.06.03] Appleseed_APPLESEED XIII_TV.U2/[philosophy-raws][appleseed XIII][{0:00}][BDRIP][Hi10P FLAC][1920X1080].mkv", 13)),
                .. Sized(7093, "[1988-2014] Appleseed_OVA.MOVIE.TV/[2011.06.13] Appleseed XIII_MOVIE.U2/[2011.10][philosophy-raws][Appleseed XIII Movie][Ouranos][BDRIP][Hi10P FLAC][1920X1080].mkv")]);
            Same("The Animatrix (2003)/Season 01 9", "[Kawaiika-Raws] (2003) The Animatrix [BDRip 1920x804 HEVC FLAC]", Sized(600, Row("[Kawaiika-Raws] (2003) The Animatrix [BDRip 1920x804 HEVC FLAC]/[Kawaiika-Raws] The Animatrix {0:00} [BDRip 1920x804 HEVC FLAC].mkv", 9)));
            Same("A Certain Scientific Railgun 2009/Season 01 24 | A Certain Scientific Railgun S 2013/Season 01 24", "[NoobSubs] Toaru Series", [.. Sized(434, Row("[NoobSubs] Toaru Series/2. A Certain Scientific Railgun (2009)/[NoobSubs] Toaru Kagaku no Railgun {0:00} (720p Blu-ray 8bit AAC).mp4", 24)), .. Sized(397, Row("[NoobSubs] Toaru Series/5. A Certain Scientific Railgun S (2013)/[NoobSubs] Toaru Kagaku no Railgun S {0:00} (720p Blu-ray 8bit AAC).mp4", 24))]);
            return Task.CompletedTask;
        });
        await Test("Packs : des films numérotés dans une franchise ; les clips d'un disque dits en japonais, par leur piste ou « IV01 »", () =>
        {
            Same("FILMS/Gekijouban Soushuuhen Made in Abyss 01 - Tabidachi no Yoake 1 | FILMS/Gekijouban Soushuuhen Made in Abyss 02 - Hourou Suru Tasogare 1 | Made in Abyss Retsujitsu no Ougonkyou/Season 01 12 | Made in Abyss/Season 01 13", "[S3rNx] Made in Abyss", [.. Sized(2254, Row("[S3rNx] Made in Abyss/[S3rNx] Made in Abyss (BDRip)/[S3rNx] Made in Abyss {0:00} (BDRip 1920x1080 x264 FLAC).mkv", 13)), .. Sized(2254, Row("[S3rNx] Made in Abyss/[S3rNx] Made in Abyss Retsujitsu no Ougonkyou (BDRip)/[S3rNx] Made in Abyss Retsujitsu no Ougonkyou {0:00} (BDRip 1920x1080 x264 FLAC).mkv", 12)),
                .. Sized(9000, "[S3rNx] Made in Abyss/[S3rNx] Gekijouban Soushuuhen Made in Abyss (BDRip)/[S3rNx] Gekijouban Soushuuhen Made in Abyss 01 - Tabidachi no Yoake (BDRip 1920x1080 x264 FLAC).mkv", "[S3rNx] Made in Abyss/[S3rNx] Gekijouban Soushuuhen Made in Abyss (BDRip)/[S3rNx] Gekijouban Soushuuhen Made in Abyss 02 - Hourou Suru Tasogare (BDRip 1920x1080 x264 FLAC).mkv")]);
            Same("Record of Lodoss War/Season 01 27 | extras 10", "[Techmod] Record of Lodoss War", [.. Sized(1503, Row("[Techmod] Record of Lodoss War/[Techmod] Record of Lodoss War - {0:00} [9E3779B1].mkv", 27)), .. Sized(142, Row("[Techmod] Record of Lodoss War/specials/disc 01-{0:000} [5C5581D4].mkv", 10))]);
            Assert(ReleaseName.IsClip("[LoliHouse] Danganronpa 3 - IV01 [BDRip 1080p].mkv") && ReleaseName.IsClip("[アニメ BD] 魔法少女リリカルなのはA's Disc6 映像特典 ノンテロップED.mkv") && ReleaseName.IsClip("[AI-Raws] 天地無用！魎皇鬼 第四期 ノンクレジットED#2.mkv")
                && !ReleaseName.IsClip("Final Fantasy IV 01.mkv") && !ReleaseName.IsClip("Rocky IV.mkv") && !ReleaseName.IsClip("[AI-Raws] 天地無用！魎皇鬼 #01.mkv"), "Clips");
            return Task.CompletedTask;
        });
        await Test("Packs : un nombre dans le titre d'une série (« 100 Years Quest 06 »), des saisons au nom plus long dans « S2/ », la même série en plusieurs éditions", () =>
        {
            const string Tail = "[anime4life.] Fairy Tail Complete Series + 100 Years Quest + Movies BD_1080p";
            Same("FILMS/Fairy Tail Phoenix Priestess Movie 01 1 | Fairy Tail 100 Years Quest/Season 01 25 | Fairy Tail/Season 01 328", Tail, [.. Sized(1100, Row(Tail + "/Season 01/[anime4life.] Fairy Tail {0:000} [BD_1080p].mkv", 328)), .. Sized(1400, Row(Tail + "/100 Years Quest/[anime4life.] Fairy Tail 100 Years Quest {0:00} [BD_1080p].mkv", 25)),
                .. Sized(5200, Tail + "/Movies/[anime4life.] Fairy Tail Phoenix Priestess Movie 01 [BD_1080p].mkv")]);
            const string Sins = "[ReinForce] Nanatsu no Taizai (BDRip 1920x1080 x264 FLAC)";
            Same("Nanatsu no Taizai/Season 01 24 | Nanatsu no Taizai/Season 02 24 | Nanatsu no Taizai/Season 03 24", Sins, [.. Sized(1900, Row(Sins + "/S1/[ReinForce] Nanatsu no Taizai - {0:00} (BDRip 1920x1080 x264 FLAC).mkv", 24)), .. Sized(1900, Row(Sins + "/S2/[ReinForce] Nanatsu no Taizai ~Imashime no Fukkatsu~ {0:00} (BDRip 1920x1080 x264 FLAC).mkv", 24)),
                .. Sized(1900, Row(Sins + "/S3/[ReinForce] Nanatsu no Taizai ~Kamigami no Gekirin~ {0:00} (BDRip 1920x1080 x264 FLAC).mkv", 24))]);
            // The folder that gives a season a title of its own: a page of its own.
            Same("Mo〜tto! Ojamajo Doremi/Season 03 50 | Ojamajo Doremi Na-i-sho/Season 03 13 | Ojamajo Doremi Sharp/Season 02 49 | Ojamajo Doremi/Season 01 51", "Ojamajo Doremi (Complete)", [.. Sized(300, Row("Ojamajo Doremi (Complete)/S1 Ojamajo Doremi/[Doremi].Ojamajo.Doremi.{0:00}.[640x480].mkv", 51)), .. Sized(300, Row("Ojamajo Doremi (Complete)/S2 Ojamajo Doremi #/[Doremi].Ojamajo.Doremi.Sharp.{0:00}.[640x480].mkv", 49)),
                .. Sized(300, Row("Ojamajo Doremi (Complete)/S3 Mo〜tto! Ojamajo Doremi/Mo〜tto! Ojamajo Doremi - {0:00} - [HDTV AAC x264 720p].mkv", 50)), .. Sized(300, Row("Ojamajo Doremi (Complete)/S3∞ Ojamajo Doremi Na・i・sho/[s4s] Ojamajo Doremi Na-i-sho {0:00}.mkv", 13))]);
            const string Hell = "Hellsing_TV.OVA/[2001-2002] HELLSING_TV", Ultimate = "Hellsing_TV.OVA/[2006-2012] Hellsing Ultimate OVA Series_OVA";
            Same("Hellsing/Season 00 10 | Hellsing/Season 01 13 | extras 1 | left 23", "Hellsing_TV.OVA", [.. Sized(137, Row(Hell + "/DVDRip.656x480/[Hellsing][{0:00}][DVDRIP][H264_MP3].mkv", 13)), .. Sized(260, Row(Hell + "/DVDRip.720x480/Hellsing - {0:00} (R2DVD 720x480 x264 AC3).mkv", 13)),
                .. Sized(1000, Row(Ultimate + "/BDRip.1080P/[SAIO-Raws] Hellsing Ultimate {0:00} [BD 1920x1080 HEVC-10bit OPUS ASSx2].mkv", 10)), .. Sized(4500, Row(Ultimate + "/BDRip.1080P.RAW/[Hellsing][{0:00}][BDRIP][1080P][H264_FLACx2].mkv", 10)), .. Sized(120, Ultimate + "/BDRip.1080P.RAW/[Hellsing][Vol.06][SP01][EP06 Yokoku][BDRIP][1080P][H264_FLACx2].mkv")]);
            Same("Amagami SS/Season 01 26 | extras 13", "Amagami SS", [.. Sized(1300, Row("Amagami SS/[ReinForce] Amagami SS - {0:00} (BD 1920x1080 x264 FLAC).mkv", 26)), .. Sized(1500, Row("Amagami SS/[ReinForce] Amagami SS+ {0:00} (BD 1920x1080 x264 FLAC).mkv", 13))]);
            return Task.CompletedTask;
        });
        await Test("Packs : tout entre crochets, en chinois : deux ou quatre épisodes que leur dossier compte, des films du même nom", () =>
        {
            const string Group = "[DBD-Raws][头文字D", Tags = "[1080P][BDRip][HEVC-10bit][FLAC]", Pack = Group + "][全六季+特别篇+剧场版]" + Tags;
            Same("FILMS/头文字D 新剧场版1 1 | FILMS/头文字D 新剧场版2 1 | FILMS/头文字D 第三季 1 | 头文字D 最终季/Season 01 4 | 头文字D 番外篇/Season 01 2 | 头文字D 第一季/Season 01 26 | extras 2", Pack, [.. Sized(800, Row($"{Pack}/{Group} 第一季][01-26TV全集]{Tags}/{Group} 第一季][{{0:00}}]{Tags}.mkv", 26)),
                .. Sized(1700, Row($"{Pack}/{Group} 最终季][01-04TV全集]{Tags}/{Group} 最终季][{{0:00}}]{Tags}.mkv", 4)), .. Sized(1600, Row($"{Pack}/{Group} 番外篇][01-02合集]{Tags}/{Group} 番外篇][{{0:00}}]{Tags}.mkv", 2)), .. Sized(4700, $"{Pack}/{Group} 第三季][剧场版]{Tags}/{Group} 第三季][剧场版]{Tags}.mkv"),
                .. Sized(3000, $"{Pack}/{Group}][新剧场版1][觉醒]{Tags}/{Group}][新剧场版1][觉醒]{Tags}.mkv", $"{Pack}/{Group}][新剧场版2][斗走]{Tags}/{Group}][新剧场版2][斗走]{Tags}.mkv"),
                .. Sized(40, $"{Pack}/{Group}][新剧场版1][觉醒]{Tags}/PV/{Group}][新剧场版1][觉醒][PV][01]{Tags}.mkv", $"{Pack}/{Group}][新剧场版2][斗走]{Tags}/PV/{Group}][新剧场版2][斗走][PV][01]{Tags}.mkv")]);
            return Task.CompletedTask;
        });
        await Test("Packs : des films numérotés, courts, chacun dans un dossier qui dit « MOVIE », à côté de leur série : jamais des épisodes", () =>
        {
            const string Root = "[1972-2014] Mazinger_鐵金剛系列(マジンガー)_TV.MOVIE.OVA", Tv = Root + "/[1972-1974] Mazinger_無敵鐵金剛(マジンガーZ)_TV (raw)/";
            string[] films = ["[1973.07] Mazinger_対デビルマン_MOVIE/01. Mazinger Z Vs Devilman", "[1974.07] Mazinger_対暗黒大将軍_MOVIE/02. Mazinger Z Vs Ankoku Daishogun", "[1975.03.21] Great Mazinger_対ゲッターロボ_MOVIE/03. Great Mazinger Vs Getter Robo", "[1975.07.26] Great Mazinger_空中大激突_MOVIE/04. Great Mazinger Vs Getter Robo G",
                "[1976.03] Grendizer_対グレートマジンガー_MOVIE/05. UFO Robo Grendizer Vs Great Mazinger", "[1976.07] Grendizer_決戦! 大海獣_MOVIE/06. Decisive Battle! The Great Sea Monster", "[1975.03.21] UFO_空飛ぶ円盤_MOVIE/07. That's a UFO! The Flying Saucer", "[1973.03] Mazinger_無敵鐵金剛(マジンガーZ)_MOVIE/08. Mazinger Z!",
                "[1974.03] Mazinger_対ドクターヘル_MOVIE/09. Mazinger Z Vs Dr Hell", "[1975.07.26] Gattaiger_宇宙円盤大戦争_MOVIE/11. The Great Battle Of The Flying Saucers"];
            (string Path, long Size)[] files = [.. Sized(240, Row(Tv + "[アニメ] マジンガーＺ 第{0:00}話 「T」 (DVD 640x480 WMV9).avi", 92)), .. Sized(390, Row(Root + "/[1990-1991] CB Character_CBキャラ_OVA/[CB.Character.Go.Nagai.World][DVDRIP][X264_AACx2][OVA][{0:00}].mkv", 3)),
                .. Sized(260, films.Select(x => $"{Root}/{x}.avi").ToArray()), .. Sized(8, films.Where(x => !x.Contains("/08", StringComparison.Ordinal) && !x.Contains("/09", StringComparison.Ordinal)).Select(x => $"{Root}/{x} Trailer.avi").ToArray())];
            Same("Mazinger 鐵金剛系列 マジンガー TV MOVIE/Season 00 3 | Mazinger 鐵金剛系列 マジンガー TV MOVIE/Season 01 92 | extras 18", Root, files);
            return Task.CompletedTask;
        });
        await Test("Packs : des milliers de sous-titres et de scans, lus en moins de cinq secondes", () =>
        {
            var files = Row("Moon/Moon.S01E01.1080p.mkv", 1).Concat(Row("Moon/Subs/Moon.S01E01.{0}.ass", 20_000)).Select(x => new SourceFile(Path.Combine(dir, "downloads", x), x, 300_000)).ToList();
            var apart = Row("Two/A/Alpha - {0:00}.mkv", 12).Concat(Row("Two/B/Beta - {0:00}.mkv", 12)).Concat(Row("Two/A/Scans/{0:00000}.jpg", 20_000)).Select(x => new SourceFile(Path.Combine(dir, "downloads", x), x, 300_000)).ToList();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Assert(MediaPlanner.Plan("Moon.S01E01.1080p", "eztv", files, libraries).Operations.Select(x => x.Destination).Distinct(StringComparer.OrdinalIgnoreCase).Count() == files.Count, "Each subtitle under its own name");
            Assert(MediaPlanner.Plan("Two", "nyaa", apart, libraries).Folders.Count == 2, "Two shows");
            Assert(clock.Elapsed < TimeSpan.FromSeconds(5), $"{clock.Elapsed.TotalSeconds:0.0} s");
            return Task.CompletedTask;
        });
    }
}
