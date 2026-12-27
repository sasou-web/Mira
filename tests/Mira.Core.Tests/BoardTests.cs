using System.Net.Http;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Jellyfin;
using static TestSupport;

/// <summary>The Downloads page « Régie » of Windows and Mac (RemoteBoard): its queue, its series followed, the disk left.</summary>
internal static class BoardTests
{
    private const long GiB = 1L << 30, MiB = 1L << 20, TiB = 1L << 40;

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        var now = new DateTimeOffset(2026, 11, 14, 12, 0, 0, TimeSpan.Zero);
        const string taken = "Les.Etoiles.du.Nord.S01E04.MULTI.1080p.WEB-DL.H264-NOTAG";
        var follow = new RelayFollow("f1", "0123456789abcdef0123456789abcdef", "Les Étoiles du Nord", null, now.AddDays(-40), now.AddHours(-2), now.AddHours(4), false,
            new FollowNote("found", "S01E04"), "S01E03", [new("S01E04", taken, now.AddHours(-1))],
            [new("p1", "S01E05", "Les.Etoiles.du.Nord.S01E05.1080p.WEB.H264-NOTAG", 14 * GiB / 10, "waiting", now.AddMinutes(8), null)], new RelayAiring("S01E06", now.AddDays(1)));
        var quiet = new RelayFollow("f2", "fedcba9876543210fedcba9876543210", "Brume", "Brume (2024)", now.AddDays(-90), now.AddHours(-3), now.AddHours(3), false,
            new FollowNote("nothing", "S02E08"), "S02E08", [new("S02E08", "Brume.2024.S02E08.1080p.WEB-DL-NOTAG", now.AddDays(-6))], [], null);
        var status = new RelayStatus(new("SALON-PC", true, now, true, null, Free: 5 * TiB),
            [new("r1", "La.Riviere.Lente.2021.1080p.BluRay.x264-NOTAG", 9 * GiB / 2, new string('b', 40), "waiting", null, now, Replace: "aaaabbbbccccddddaaaabbbbccccdddd")], [],
            [new(new string('a', 40), taken, "downloading", 41, 9 * MiB, 34, 29 * GiB / 10, 12 * GiB / 10, 190),
             new(new string('c', 40), "La.Maison.du.Lac.2023.1080p.BluRay.x265.10bit-NOTAG", "paused", 63, 0, 0, 4 * GiB, 5 * GiB / 2),
             new(new string('e', 40), "Papier.Lune.2020.1080p.WEB-DL-NOTAG", "failed", 3, 0, 0, 2 * GiB, 0, null, "disk full")],
            [new("d", "Le Dernier Phare", "available", null, true)], [follow, quiet]);

        await Test("Téléchargements « Régie » : la file lit chaque nom, marque les épisodes d’une série suivie et ne montre que les images de Jellyfin", () =>
        {
            var queue = RemoteBoard.Queue(status);
            Assert(queue.Select(x => x.Key[0]).SequenceEqual(['r', 'p', 'd', 'd', 'd']), "Demandes, épisodes choisis, puis TorLink : " + string.Join(",", queue.Select(x => x.Key)));
            var request = queue[0];
            Assert(request is { Title: "La Riviere Lente", Year: 2021, Episode: "", Followed: false, Episodic: false } && request.PosterId == "aaaabbbbccccddddaaaabbbbccccdddd",
                $"Un film demandé pour remplacer un titre : son affiche à lui ({request.Title}, {request.Year}, {request.PosterId}).");
            Assert(queue[1] is { Followed: true, Episode: "S01E05", Episodic: true } && queue[1].PosterId == follow.SeriesId, "L’épisode choisi par une série suivie : « Suivie », l’affiche de la série.");
            Assert(queue[2] is { Followed: true, Episode: "S01E04" } && queue[2].PosterId == follow.SeriesId, "Le téléchargement de l’épisode pris par une série suivie (même nom) : « Suivie ».");
            Assert(queue[3] is { Followed: false, PosterId: null, Year: 2023 } && queue[3].Quality.Length > 0, "Un film sans titre de Jellyfin : aucune image, sa qualité lue : " + queue[3].Quality);
            Assert(RemoteBoard.Summary(queue) == "1 en cours · 9,0 Mo/s · 1 en pause · 2 en attente · 1 en échec", "Résumé : " + RemoteBoard.Summary(queue));
            Assert(RemoteBoard.Summary(queue, rate: false) == "1 en cours · 1 en pause · 2 en attente · 1 en échec", "Beside a search: no speed, " + RemoteBoard.Summary(queue, rate: false));
            Assert(RemoteBoard.Summary([]) == "", "Rien en cours : rien à résumer.");
            var season = ReleaseRanking.Parse("The.Bear.S03.COMPLETE.1080p.WEB.h264-ETHEL"); string label;
            Lang.Use("en"); try { label = ReleaseRanking.EpisodeLabel(season); } finally { Lang.Use("fr"); }
            Assert(label == "Season 3, complete", "A whole season says its number first, a narrow row cuts the end: " + label);
            string Short(string name) { var line = RemoteBoard.Queue(status with { Requests = [], Follows = [], Downloads = [queue[2].Download! with { Name = name }] })[0]; return $"{line.Episode} → {line.EpisodeShort}"; }
            // Two episodes of an anime numbered since its beginning read « Épisod… » both (Dell, 2026-12-27).
            foreach (var (name, said) in new[] { ("[SubsPlease] One Piece - 1071 (1080p) [ABCD1234].mkv", "Épisode 1071 → E1071"), ("The.Bear.S01E01-E02.1080p.WEB.h264-ETHEL", "S01E01-E02 → S01E01-02"), ("The.Bear.COMPLETE.SERIES.1080p.WEB.h264-ETHEL", "Toutes les saisons → Tout") })
                Assert(Short(name) == said, $"In a line too narrow, {name}: {Short(name)}");
            var pack = Short("The.Bear.S03.COMPLETE.1080p.WEB.h264-ETHEL"); var one = Short("The.Bear.S03E02.1080p.WEB.h264-ETHEL");
            Assert(pack == "Saison 3 complète → S03" && one == "S03E02 → S03E02", $"A line too narrow for « Season 3, complete » says « S03 », an episode stays as it is: {pack} ; {one}");
            return Task.CompletedTask;
        });
        await Test("Téléchargements « Régie » : une ligne est refaite quand le vrai nom arrive, pas quand elle avance", () =>
        {
            // A link pasted without a name is called by its code until qBittorrent reads its content: nothing else changes when the name comes (Dell, 2026-12-27).
            string Shape(RelayDownload download) { var of = status with { Requests = [], Follows = [], Downloads = [download] }; return RemoteBoard.Shape(RemoteBoard.Queue(of)[0], of); }
            var unnamed = new RelayDownload(new string('f', 40), new string('f', 40), "downloading", 0, 0, 0, 0, 0);
            Assert(Shape(unnamed) != Shape(unnamed with { Name = "La.Maison.du.Lac.2023.1080p.BluRay.x265.10bit-NOTAG" }), "The real name of a pasted link: its line drawn again, " + Shape(unnamed));
            Assert(Shape(unnamed with { Name = "Papier Lune 2020 720p" }) != Shape(unnamed with { Name = "Papier Lune 2020 1080p" }), "Its quality too, read from the same name.");
            Assert(Shape(unnamed) == Shape(unnamed with { Progress = 12, Speed = 9 * MiB, Peers = 4 }), "Only its progress: the line stays, its figures change in place.");
            Assert(Shape(unnamed) != Shape(unnamed with { Status = "paused" }) && Shape(unnamed) != Shape(unnamed with { Progress = 100 }), "Paused, or whole and being checked: other buttons.");
            return Task.CompletedTask;
        });

        await Test("Téléchargements « Régie » : colonnes d’un téléchargement, ligne de ce qui attend", () =>
        {
            var queue = RemoteBoard.Queue(status);
            var (amount, rate, left, peers) = RemoteBoard.Columns(queue[2].Download!);
            Assert(RemoteBoard.Percent(queue[2].Download!) == "41 %" && amount.Length > 0 && rate == "9,0 Mo/s" && left.StartsWith("reste ", StringComparison.Ordinal) && peers == "34 pairs",
                $"En cours : {amount} | {rate} | {left} | {peers}");
            Assert(RemoteBoard.Columns(queue[3].Download!) is { Rate: "En pause", Left: "", Peers: "" }, "En pause : ni temps restant ni pairs.");
            Assert(RemoteBoard.Columns(queue[2].Download! with { Speed = 0, Peers = 0 }).Rate == "Recherche de pairs…", "Rien ne vient, aucun pair.");
            var whole = queue[2].Download! with { Progress = 100, Speed = 0, Peers = 14 };
            Assert(RemoteBoard.Columns(whole) is { Rate: "Vérification…", Left: "", Peers: "" } && RemoteLines.Brief(whole).EndsWith("vérification…", StringComparison.Ordinal),
                "Tout est arrivé, rien ne vient : le téléchargeur vérifie ses morceaux (pas « en attente de données ») : " + RemoteBoard.Columns(whole).Rate);
            var part = whole with { Checked = 30, Eta = 3900 };
            Assert(RemoteBoard.Percent(whole) == "100 %" && RemoteBoard.Percent(part) == "30 %" && RemoteLines.Share(part) == 30 && RemoteBoard.Columns(part) is { Rate: "Vérification…", Left: "reste 1 h 05", Peers: "" },
                "Vérifiés à 30 % : la part, la barre et le temps restant le disent, pas un « 100 % » qui ne bouge plus : " + RemoteBoard.Columns(part));
            // Under a minute, « reste moins d’une minute » held neither in its column nor beside a search (Dell, 2026-12-27).
            var ending = queue[2].Download! with { Eta = 20 };
            Assert(RemoteBoard.Columns(ending).Left == "reste 1 min" && RemoteLines.Brief(ending).EndsWith(" · reste 1 min", StringComparison.Ordinal) && RemoteLines.Download(ending, column: true).Contains(" · reste 1 min · ") && RemoteLines.Download(ending).Contains(" · reste moins d’une minute · "),
                "Moins d’une minute : court dans une colonne, en toutes lettres dans la phrase : " + RemoteBoard.Columns(ending).Left + " | " + RemoteLines.Brief(ending) + " | " + RemoteLines.Download(ending));
            Assert(RemoteLines.Brief(part) == "vérification à 30 % · reste 1 h 05" && RemoteLines.Share(part with { Checked = 100 }) == 99, "Colonne étroite ; jamais 100 % avant la fin : " + RemoteLines.Brief(part));
            Assert(RemoteLines.Share(part with { Speed = 5 }) == 100 && RemoteLines.Share(part with { Progress = 41 }) == 41 && RemoteLines.Share(part with { Status = "paused" }) == 100, "Un morceau redemandé, un téléchargement en cours ou en pause : ce qui est arrivé.");
            Assert(RemoteBoard.Summary([queue[2] with { Download = part }]) == "1 en vérification" && RemoteBoard.Summary([queue[2], queue[3] with { Download = part }]) == "1 en cours · 9,0 Mo/s · 1 en vérification",
                "Résumé : ce qui est vérifié n’est plus « en cours » : " + RemoteBoard.Summary([queue[2] with { Download = part }]));
            Assert(RemoteBoard.Waiting(queue[2], now) is null && RemoteBoard.Waiting(queue[4], now) is { Length: > 0 }, "Un téléchargement en cours a ses colonnes ; un échec, sa phrase.");
            var pick = RemoteBoard.Waiting(queue[1], now)!;
            Assert(pick.StartsWith("En attente · 1,4 Go · part dans 8\u00a0min", StringComparison.Ordinal) && pick.EndsWith("série que tu suis", StringComparison.Ordinal), "Épisode choisi : " + pick);
            Assert(RemoteBoard.Waiting(queue[0], now) is { Length: > 0 }, "Une demande : ce qu’elle attend.");
            return Task.CompletedTask;
        });
        await Test("Téléchargements « Régie » : séries suivies (en cours, prochain épisode, prochaine recherche)", () =>
        {
            var rows = RemoteBoard.Follows(status, now);
            Assert(rows.Count == 2 && rows[0].Live && rows[0].Line.Contains("S01E05", StringComparison.Ordinal), "Un épisode choisi qui attend : la ligne en direct : " + rows[0].Line);
            Assert(rows[0].NextEpisode == "S01E06" && rows[0].Airs.StartsWith("sort ", StringComparison.Ordinal) && rows[0].NextSearch == "dans 4\u00a0h", $"Prochain : {rows[0].NextEpisode} {rows[0].Airs} {rows[0].NextSearch}");
            Assert(!rows[1].Live && !rows[1].Warning && rows[1].Line.Contains("S02E08", StringComparison.Ordinal) && rows[1].Line.Contains("Pris il y a 6 jours", StringComparison.Ordinal), "Rien de nouveau : " + rows[1].Line);
            Assert(rows[1].NextEpisode == "" && rows[1].Airs == "pas encore de date", "Sans date de sortie.");
            var taking = RemoteBoard.Follows(status with { Follows = [follow with { Picks = [] }] }, now)[0];
            Assert(taking.Live && taking.Line == "S01E04 · téléchargement, 41 %", "L’épisode pris que TorLink télécharge : " + taking.Line);
            var gone = RemoteBoard.Follows(status with { Follows = [quiet with { Note = new FollowNote("missing") }] }, now)[0];
            Assert(gone.Warning && !gone.Live, "Une série partie de Jellyfin : en avertissement.");
            Assert(RemoteBoard.Coming(status.Follows, now) == "Les Étoiles du Nord S01E06 sort demain", "Ligne repliée : " + RemoteBoard.Coming(status.Follows, now));
            var shelf = RemoteBoard.Shelf([new("1", "Arcane · S02E06", "", "e6", true), new("2", "Flow", "", "f", true), new("3", "Arcane · S02E05", "", "e5", true),
                new("4", "Arcane · S02E07", "", null, true), new("5", "Le Col · S01E01", "", "c1", true), new("6", "arcane · S02E04", "", "e4", true)]);
            Assert(shelf.Select(x => x.Title).SequenceEqual(["Arcane · 3 épisodes", "Flow", "Arcane · S02E07", "Le Col · S01E01"]) && shelf[0].ItemId == "e6",
                "Rangés : une affiche par série, à la place de son épisode le plus récent ; celui que Jellyfin ajoute encore à part : " + string.Join(" | ", shelf.Select(x => x.Title)));
            // Two seasons placed at once, whatever language their PC wrote them in, and a double episode: their episodes, not their lines.
            var packs = RemoteBoard.Shelf([new("1", "Arcane · 9 episodes", "", "s2", true), new("2", "Arcane · 9 épisodes", "", "s1", true), new("3", "Arcane · S03E01-E02", "", "e1", true), new("4", "Le Col · 6 episodes", "", "c", true), new("5", "Flow · 2 · Extra", "", "f", true)]);
            Assert(packs.Select(x => x.Title).SequenceEqual(["Arcane · 20 épisodes", "Le Col · 6 episodes", "Flow · 2 · Extra"]), "Saisons entières : " + string.Join(" | ", packs.Select(x => x.Title)));
            var present = RemoteBoard.Present([new("1", "Flow", "", "f", true), new("2", "Monogatari Series", "", "m", true), new("3", "Nimona", "", null, true), new("4", "Le Col", "", null, false)], new HashSet<string>(["M"], StringComparer.OrdinalIgnoreCase));
            Assert(present.Select(x => x.Title).SequenceEqual(["Flow", "Nimona", "Le Col"]), "Rangés : un titre que Jellyfin ne trouve plus quitte la liste, ceux sans titre encore restent : " + string.Join(" | ", present.Select(x => x.Title)));
            Assert(RemoteBoard.Latest([new("1", "Flow", "", null, true), new("2", "Nimona", "", null, true), new("3", "Arcane · S02E05", "", null, true), new("4", "Le Col", "", null, true)]) == "Flow, Nimona, Arcane · S02E05…", "Derniers rangés.");
            return Task.CompletedTask;
        });
        await Test("Téléchargements « En images » : une seule ligne sous une série suivie, la même raison d’abord", () =>
        {
            var bare = follow with { Picks = [], Note = null };
            FollowTile Tile(RelayFollow of, params RelayDownload[] downloads) => RemoteBoard.Tile(status with { Downloads = [.. downloads] }, of, now);
            RelayDownload Of(string state, int progress = 64) => new(new string('a', 40), taken, state, progress, 0, 0);
            Assert(Tile(follow, Of("downloading") with { Progress = 100, Speed = 0, Checked = 30 }) is { Line: "S01E04 en vérification, 30 %", Progress: 30, Warning: false }, "L’épisode reçu en entier, encore vérifié.");
            Assert(Tile(follow, Of("downloading")) is { Line: "S01E04 en téléchargement, 64 %", Progress: 64, Paused: false, Warning: false }, "L’épisode qui arrive passe avant celui qui attend : " + Tile(follow, Of("downloading")).Line);
            Assert(Tile(bare, Of("paused")) is { Line: "S01E04 en pause, 64 %", Progress: 64, Paused: true } && Tile(bare, Of("queued")) is { Line: "S01E04 en file d’attente", Progress: null }, "En pause, en file.");
            Assert(Tile(follow).Line == RemoteLines.Pick(follow.Picks[0], now), "L’épisode choisi : " + Tile(follow).Line);
            Assert(Tile(bare with { Checking = true }).Line == "Recherche en cours sur le PC serveur…", "Une recherche en cours.");
            Assert(Tile(bare, Of("completed", 100)).Line == "S01E06 · sort demain", "Fini : le prochain épisode.");
            foreach (var kind in new[] { "held", "failed", "missing", "unknown" })
                Assert(Tile(bare with { Note = new FollowNote(kind, "S01E06") }) is { Progress: null } tile && tile.Line == RemoteLines.FollowNote(new FollowNote(kind, "S01E06")) && tile.Warning == (kind != "held"), kind + " : sa phrase, en avertissement sauf « held ».");
            Assert(Tile(bare with { Airs = new("S01E07", now.AddDays(-1)) }).Line == "S01E07 · sorti hier, toujours cherché", "Déjà diffusé : " + Tile(bare with { Airs = new("S01E07", now.AddDays(-1)) }).Line);
            var none = RemoteBoard.Tile(status, quiet, now);
            Assert(none.Line == "Pas encore de date pour le prochain épisode" && none.Said == "Rien de nouveau après S02E08. S02E08 pris il y a 6 jours. Cherchée sous « Brume (2024) ».", "Sans date ; le reste seulement lu : " + none.Said);
            Assert(RemoteBoard.NextSearch(status.Follows, true, now).Replace('\u00a0', ' ') == "Prochaine recherche dans 3 h" && RemoteBoard.NextSearch(status.Follows, false, now) == "" && RemoteBoard.NextSearch([], true, now) == ""
                && RemoteBoard.NextSearch([quiet, bare with { Checking = true }], true, now) == "Recherche…", "La plus proche de toutes ; rien si le PC est fermé : " + RemoteBoard.NextSearch(status.Follows, true, now));
            return Task.CompletedTask;
        });
        await Test("Téléchargements « En images » : 3, 4 et 6 séries de front, deux fois plus d’affiches, jamais plus large que la page", () =>
        {
            foreach (var (window, columns) in new[] { (960, 3), (1347, 4), (2194, 6), (400, 2), (4000, 6) })
            {
                double page = window - 160;
                var (series, wide) = RemoteBoard.FollowRow(page); var (posters, tall) = RemoteBoard.PosterRow(page);
                Assert(series == columns && posters == 2 * columns, $"Fenêtre de {window} : {series} séries, {posters} affiches.");
                Assert(wide == Math.Floor(wide) && series * wide + (series - 1) * RemoteBoard.FollowGap <= page && posters * tall + (posters - 1) * RemoteBoard.PosterGap <= page, $"Fenêtre de {window} : {wide} et {tall} dans {page}.");
            }
            return Task.CompletedTask;
        });
        await Test("Téléchargements : Mira fermée sur le PC serveur, ni vitesse ni temps restant figés, et jamais « jamais ouvert » pour un PC qui suit des séries", async () =>
        {
            var at = DateTimeOffset.Parse("2026-12-26T21:00:00Z"); var clock = at;
            var relay = new TorLinkRelay(() => clock);
            var coming = new RelayDownload(new string('a', 40), "Arcane.S01E07.1080p.WEB-GRP", "downloading", 41, 9_437_184, 34, Size: 3L << 30, Downloaded: 1L << 30, Eta: 180);
            relay.Exchange("pc-1", new AgentReport("PC-SALON", true, null, [coming], null, null, null, null));
            Assert(RemoteBoard.Summary(RemoteBoard.Queue(relay.Status())).StartsWith("1 en cours · ", StringComparison.Ordinal), "Ouverte : ce qu’elle télécharge.");
            clock += TimeSpan.FromHours(9);
            var closed = relay.Status(); var line = RemoteBoard.Queue(closed).Single(); var left = line.Download!;
            Assert(closed.Agent is { Online: false } && RemoteBoard.Summary([line]).Length == 0, "Fermée : rien en cours : " + RemoteBoard.Summary([line]));
            Assert(RemoteLines.Download(left) == "41 % · 1,0 Go sur 3,0 Go" && RemoteLines.Brief(left) == "41 %" && RemoteBoard.Columns(left) == ("1,0 Go sur 3,0 Go", "", "", ""), $"{RemoteLines.Download(left)} | {RemoteLines.Brief(left)} | {RemoteBoard.Columns(left)}");
            Assert(RemoteLines.Controllable(left) && !RemoteLines.Paused(left) && !DownloadPlays.Playable(left), "Pause et annulation l’attendent, « Lire » non.");
            var arcane = new RelayFollow("f", new string('1', 32), "Arcane", null, at, null, null, false, null, null, [new("S01E07", "Arcane.S01E07.1080p.WEB-GRP", at)], []);
            var tile = RemoteBoard.Tile(closed with { Follows = [arcane] }, arcane, clock);
            Assert(tile is { Line: "S01E07 à 41 %", Progress: 41 } && RemoteBoard.Follows(closed with { Follows = [arcane] }, clock).Single().Line == "S01E07 · 41 %", $"La série suivie : {tile.Line} | {RemoteBoard.Follows(closed with { Follows = [arcane] }, clock).Single().Line}");
            // Jellyfin restarted: its relay no longer knows that PC, whose series it still follows.
            async Task<ServerHead> Restarted(IReadOnlyList<RelayFollow> follows)
            {
                using var client = new JellyfinClient(new("http://192.168.1.42:8096/", "user-1", "Alice", "secret", "device"), new Handler(_ => Task.FromResult(
                    new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = System.Net.Http.Json.JsonContent.Create(new RelayStatus(null, [], [], [], [], [.. follows]), options: RemoteProtocol.Json) })));
                Assert(client.ServerAgent is null, "Rien de lu encore.");
                var status = await client.TorLinkStatusAsync();
                Assert(ReferenceEquals(client.ServerAgent, status.Agent), "La dernière réponse du relais fait foi, d’où qu’elle vienne.");
                return RemoteLines.Head(status.Agent, clock);
            }
            Assert(await Restarted([arcane]) is { Name: "PC serveur", Text: "Mira déconnecté", Placeholder: "Ouvre ou reconnecte Mira sur le PC serveur pour chercher. Un lien magnet l’attend." }, "Elle y a déjà été ouverte.");
            Assert(await Restarted([]) is { Text: "jamais ouvert" }, "Rien ne le dit : jamais ouvert.");
            Assert(RemoteLines.Agent(new("", false, default, false, null), clock).Text.StartsWith("Mira est fermé ou déconnecté sur le PC serveur : ", StringComparison.Ordinal), RemoteLines.Agent(new("", false, default, false, null), clock).Text);
        });
        await Test("Téléchargements : ce que le PC serveur a rangé se dit dans la langue de cet appareil", () =>
        {
            foreach (var (from, french, english) in new[]
            {
                ("library folder not found", "dossier de bibliothèque introuvable", "library folder not found"), ("dossier de bibliothèque introuvable", "dossier de bibliothèque introuvable", "library folder not found"),
                ("Arcane · 9 episodes", "Arcane · 9 épisodes", "Arcane · 9 episodes"), ("Arcane · 9 épisodes", "Arcane · 9 épisodes", "Arcane · 9 episodes"), ("Arcane · S01E07", "Arcane · S01E07", "Arcane · S01E07"),
            })
            {
                string Said() => from.Contains('·') ? RemoteLines.PlacedTitle(from) : RemoteLines.Placed(from);
                Assert(Said() == french, $"{from} : {Said()}");
                Lang.Use("en"); try { Assert(Said() == english, $"{from}: {Said()}"); } finally { Lang.Use("fr"); }
            }
            return Task.CompletedTask;
        });
        await Test("Images larges : le fond ou la vignette d’une série, jamais son affiche étirée", () =>
        {
            var series = new MediaItem { Id = "s", Name = "Brume", Type = "Series", ImageTags = new() { ["Primary"] = "p" } };
            Assert(Artwork.Wide(series) == Artwork.None, "Sans image large : rien.");
            Assert(Artwork.Wide(series with { ImageTags = new() { ["Primary"] = "p", ["Thumb"] = "t" } }).Type == "Thumb" && Artwork.Wide(series with { BackdropImageTags = ["b"] }).Type == "Backdrop", "Sa vignette, son fond.");
            return Task.CompletedTask;
        });
        await Test("Téléchargements : dans une ligne trop courte, le nom cède avant l’épisode ou la saison", () =>
        {
            Assert(NameFit.Widths(200, 104, 60) == (104, 60), "Tout tient : chacun à sa largeur.");
            Assert(NameFit.Widths(136, 104, 60) == (76, 60), "Colonne étroite : « S01E04 » entier, le nom coupé : " + NameFit.Widths(136, 104, 60));
            Assert(NameFit.Widths(100, 104, 130) == (40, 60), "« Saison 3, complète » trop long : le nom garde deux cinquièmes, la fin de la saison est coupée : " + NameFit.Widths(100, 104, 130));
            Assert(NameFit.Widths(100, 104, 80, shortest: true) == (25, 75), "« S01E01-02 », déjà au plus court : le nom ne garde qu’un quart : " + NameFit.Widths(100, 104, 80, shortest: true));
            Assert(NameFit.Widths(100, 24, 130) == (24, 76), "Un nom court n’est jamais coupé : " + NameFit.Widths(100, 24, 130));
            Assert(NameFit.Widths(double.PositiveInfinity, 104, 60) == (104, 60), "Sans limite : chacun à sa largeur.");
            return Task.CompletedTask;
        });
        await Test("Téléchargements « Régie » : place libre des disques des bibliothèques, chaque disque une fois", () =>
        {
            var free = new Dictionary<string, long?> { ["D:\\"] = 4 * TiB, ["E:\\"] = 900 * GiB, ["F:\\"] = null };
            string? Root(string path) => path.Length > 2 ? path[..3] : null;
            Assert(RemoteBoard.FreeSpace(["D:\\Films", "D:\\Séries", "E:\\Animes"], Root, x => free[Root(x)!]) == 4 * TiB + 900 * GiB, "Deux disques, le premier une seule fois.");
            Assert(RemoteBoard.FreeSpace(["F:\\Films", null, ""], Root, x => free[Root(x)!]) is null, "Aucun disque qui réponde : rien.");
            // A disk mounted in a folder of C: and as M: : one volume, its own space, never C:'s.
            var volumes = new Dictionary<string, string> { ["C:\\Users\\Toi\\Videos\\MEDIAS\\FILMS"] = "WD", ["M:\\SERIES"] = "WD", ["C:\\Animes"] = "SSD" };
            var room = new Dictionary<string, long> { ["C:\\Users\\Toi\\Videos\\MEDIAS\\FILMS"] = 5 * TiB, ["M:\\SERIES"] = 5 * TiB, ["C:\\Animes"] = 398 * GiB };
            Assert(RemoteBoard.FreeSpace(volumes.Keys, x => volumes[x], x => room[x]) == 5 * TiB + 398 * GiB, "Un disque monté dans un dossier compte pour lui, une seule fois.");
            var relay = new TorLinkRelay(() => now);
            relay.Exchange("pc-1", new AgentReport("PC-SALON", true, null, null, null, null, null, null, Free: 3 * TiB));
            Assert(relay.Status().Agent?.Free == 3 * TiB, "Le relais garde ce que l’agent a dit.");
            relay.Exchange("pc-1", new AgentReport("PC-SALON", true, null, null, null, null, null, null, Free: -1));
            Assert(relay.Status().Agent?.Free is null, "Un nombre impossible n’est pas gardé.");
            relay.Exchange("pc-1", new AgentReport("PC-SALON", true, null, null, null, null, null, null));
            Assert(relay.Status().Agent?.Free is null, "Un agent de la 0.9.8 ne dit rien : rien de montré.");
            // Mira closed on that PC while a download runs: how far it was stays, not the speed nor the time left of that moment.
            var clock = now; var closed = new TorLinkRelay(() => clock);
            RelayDownload[] running = [new(new string('a', 40), "Dune", "downloading", 41, 9_000_000, 34, 3 * GiB, GiB, 240), new(new string('b', 40), "Alien", "paused", 10, 0, 0, GiB, GiB / 10)];
            closed.Exchange("pc-1", new AgentReport("PC-SALON", true, null, [.. running], null, null, null, null, null));
            Assert(closed.Status() is { Agent.Online: true, Downloads: [{ Speed: 9_000_000, Eta: 240, Peers: 34 }, _] }, "Mira ouverte : tel qu’elle le dit.");
            clock += TorLinkRelay.Online;
            Assert(closed.Status() is { Agent.Online: false, Downloads: [{ Status: "downloading", Progress: 41, Speed: 0, Eta: null, Peers: 34 }, { Status: "paused", Progress: 10 }] } still
                && RemoteLines.Download(still.Downloads[0]) is var line && !line.Contains("/s", StringComparison.Ordinal), "Mira fermée là-bas : ni vitesse ni temps restant.");
            closed.Exchange("pc-1", new AgentReport("PC-SALON", true, null, [.. running], null, null, null, null, null));
            Assert(closed.Status().Downloads[0].Speed == 9_000_000, "Rouverte : la vitesse revient.");
            Assert(RemoteBoard.Free(5 * TiB + 4 * TiB / 10) == "5,4 To libres" && RemoteBoard.Free(850 * GiB) == "850 Go libres", $"{RemoteBoard.Free(5 * TiB + 4 * TiB / 10)} / {RemoteBoard.Free(850 * GiB)}");
            return Task.CompletedTask;
        });
    }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => answer(request);
    }
}
