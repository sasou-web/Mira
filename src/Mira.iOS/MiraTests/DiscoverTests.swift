import Foundation
import Testing
@testable import Mira

/// « Discover »: tests/fixtures/discover.json, shared with Mira for Windows and Mac (Discovery of Core): how TMDB's
/// answers are read and which films each row keeps.
@Suite("Découvrir")
struct DiscoverTests {
    private final class Bundled {}

    private func fixture() throws -> [String: Any] {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "discover", withExtension: "json"))
        return try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
    }

    private func film(_ id: String, tmdb: Int?, saga: Int? = nil, genres: [String] = [], _ people: [(String, String)] = []) throws -> Item {
        var ids: [String: String] = [:]
        if let tmdb { ids["Tmdb"] = String(tmdb) }
        if let saga { ids["TmdbCollection"] = String(saga) }
        let json: [String: Any] = [
            "Id": id, "Name": id, "Type": "Movie", "Genres": genres, "ProviderIds": ids,
            "People": people.map { ["Name": $0.0, "Id": "p-" + $0.0, "Type": $0.1] },
        ]
        return try JSON.decoder.decode(Item.self, from: JSONSerialization.data(withJSONObject: json))
    }

    @Test("Les films d’une personne (réalisés, jamais produits), sans ce que la bibliothèque a, sans film peu noté ni sans affiche ; ceux à venir après")
    func credits() throws {
        let x = try fixture()
        let today = try #require(x["today"] as? String)
        let titles = Discovery.credits(x["credits"], director: true)
        var shown = Set<Int>()
        let kept = Discovery.keep(titles, owned: [128], shown: &shown, reason: .person, today: today)
        #expect(kept.map(\.id) == x["creditsKept"] as? [Int])
        let spirited = try #require(kept.first)
        #expect(spirited.name == "Spirited Away" && spirited.originalName == "千と千尋の神隠し" && spirited.year == 2001)
        #expect(spirited.poster == "/sa.jpg" && spirited.backdrop == "/sab.jpg" && spirited.genres == [16, 10751, 14])
        #expect(Discovery.credits(x["credits"], director: false).isEmpty, "Acteur : seulement les premiers rôles (order < 6)")
    }

    @Test("Une saga dans son ordre, sans ce qu’on a ; un film déjà dans une rangée n’est pas répété")
    func collection() throws {
        let x = try fixture()
        let today = try #require(x["today"] as? String)
        #expect(Discovery.sagaName(x["collection"]) == "Spider-Verse Collection")
        let owned = Set(try #require(x["collectionOwned"] as? [Int]))
        var shown = Set<Int>()
        let kept = Discovery.keep(Discovery.titles(x["collection"], list: "parts"), owned: owned, shown: &shown, reason: .collection, today: today)
        #expect(kept.map(\.id) == x["collectionKept"] as? [Int])
        let last = try #require(kept.last)
        #expect(last.coming(today) && Discovery.line(last, today: today) == Discovery.coming(last), "Sans date : à venir")
        #expect(Discovery.keep(Discovery.titles(x["collection"], list: "parts"), owned: owned, shown: &shown, reason: .collection, today: today).isEmpty, "Déjà montrés")
    }

    @Test("La page d’un film : durée, genres, bande-annonce officielle sur YouTube, IMDb, classement du pays")
    func detail() throws {
        let x = try fixture()
        let expect = try #require(x["detailExpect"] as? [String: Any])
        let detail = try #require(Discovery.detail(x["detail"], region: "US"))
        #expect(detail.runtime == expect["runtime"] as? Int)
        #expect(detail.trailer == expect["trailer"] as? String)
        #expect(detail.imdb == expect["imdb"] as? String)
        #expect(detail.certification == expect["certificationUS"] as? String)
        #expect(detail.genreNames == expect["genres"] as? [String])
        #expect(Discovery.detail(x["detail"], region: "FR")?.certification == "U")
        #expect(Discovery.title(["id": 1, "title": "Show", "media_type": "tv"]) == nil, "Une série a un « name », jamais un « title »")
        #expect(Discovery.title(["id": 7, "name": "A show", "media_type": "tv"])?.show == true)
        #expect(Discovery.title(["id": 7, "name": "Someone", "media_type": "person"]) == nil)
        #expect(Discovery.title(["id": "1", "title": "x"]) == nil)
        #expect(Discovery.title(["id": 2, "title": "   "]) == nil)
        #expect(Discovery.title(["id": 3, "title": "Adult", "adult": true]) == nil)
        #expect(Discovery.title([Any]()) == nil)
    }

    @Test("Les genres de Jellyfin en anglais et en français, numérotés comme TMDB")
    func genres() throws {
        let rows = try #require(try fixture()["genres"] as? [[String: Any]])
        for row in rows {
            let name = try #require(row["name"] as? String)
            #expect(Discovery.genreId(name) == row["id"] as? Int, "\(name)")
        }
    }

    @Test("Les personnes dont la bibliothèque a au moins deux films ; les sagas ; le genre le plus vu")
    func library() throws {
        let films = [
            try film("totoro", tmdb: 8392, genres: ["Animation", "Family"], [("Hayao Miyazaki", "Director"), ("Hayao Miyazaki", "Writer"), ("Chika Sakamoto", "Actor")]),
            try film("kiki", tmdb: 16859, genres: ["Animation"], [("Hayao Miyazaki", "Director"), ("Kirsten Dunst", "Actor")]),
            try film("mononoke", tmdb: 128, genres: ["Animation"], [("Hayao Miyazaki", "Director"), ("Kirsten Dunst", "Actor"), ("Billy Crudup", "Actor")]),
            try film("into", tmdb: 324857, saga: 86311, genres: ["Animation", "Action"], [("Bob Persichetti", "Director"), ("Shameik Moore", "Actor")]),
            try film("across", tmdb: 569094, saga: 86311, genres: ["Animation"], [("Joaquim Dos Santos", "Director"), ("Shameik Moore", "Actor")]),
            try film("unknown", tmdb: nil, genres: ["Drame"], [("Someone", "Director")]),
            try film("extra", tmdb: 1, genres: [], [("A", "Actor"), ("B", "Actor"), ("C", "Actor"), ("Kirsten Dunst", "Actor")]),
        ]
        let people = Discovery.people(films)
        #expect(people.map(\.name) == ["Hayao Miyazaki", "Kirsten Dunst", "Shameik Moore"])
        #expect(people.map(\.owned) == [3, 2, 2] && people.map(\.director) == [true, false, false])
        #expect(Discovery.sagas(films).map { $0.id } == [86311] && Discovery.sagas(films).map { $0.owned } == [2])
        #expect(Discovery.topGenre(films)?.id == 16)
        // Named in Mira's language, never as Jellyfin keeps it (« Drame » in Mira in English, Dell, 2026-12-11).
        let drama = [try film("d1", tmdb: 11, genres: ["Drame"], []), try film("d2", tmdb: 12, genres: ["Drame", "Crime"], [])]
        #expect(Discovery.topGenre(drama)?.id == 18 && Discovery.topGenre(drama)?.name == Discovery.words("Drame", "Drama"))
        #expect(Discovery.genreName(10765, "x") == Discovery.words("Science-Fiction & Fantastique", "Sci-Fi & Fantasy") && Discovery.genreName(4242, "Kids") == "Kids")
        #expect(ItemText.duration(minutes: 120) == Discovery.words("2 h", "2 hr") && ItemText.duration(minutes: 125) == Discovery.words("2 h 05", "2 hr 5 min") && ItemText.duration(minutes: 59) == "59 min")
        #expect(Discovery.latin("Pedro Almodóvar") && Discovery.latin("Bong Joon-ho") && !Discovery.latin("梅津泰臣") && !Discovery.latin("Хабенский"))
        #expect(Discovery.personName("Hayao Miyazaki", nil) == "Hayao Miyazaki" && Discovery.personName("梅津泰臣", nil) == "梅津泰臣")
        #expect(Discovery.personName("梅津泰臣", ["name": "Yasuomi Umetsu"]) == "Yasuomi Umetsu")
        #expect(Discovery.personName("梅津泰臣", ["name": "梅津泰臣", "also_known_as": ["うめつ やすおみ", " Yasuomi Umetsu "]]) == "Yasuomi Umetsu")
        #expect(Discovery.owned(films) == [8392, 16859, 128, 324857, 569094, 1])
    }

    @Test("« Obtenir » cherche le titre original en lettres latines et l’année ; la bande-annonce sur YouTube ; les tailles d’image")
    func texts() throws {
        func title(_ name: String, _ original: String?, _ date: String?) -> DiscoverTitle {
            DiscoverTitle(id: 1, name: name, originalName: original, release: date, overview: nil, poster: nil, backdrop: nil, rating: 8.5, votes: 900,
                          popularity: 10, genres: [], language: nil)
        }
        #expect(Discovery.query(title("Le Voyage de Chihiro", "千と千尋の神隠し", "2001-07-20")) == "Le Voyage de Chihiro 2001")
        #expect(Discovery.query(title("Les Évadés", "The Shawshank Redemption", "1994-09-23")) == "The Shawshank Redemption 1994")
        #expect(Discovery.query(title("Dune : Deuxième partie", "Dune: Part Two", nil)) == "Dune Part Two")
        #expect(Discovery.trailerLink("ByXuk9QqQkk")?.absoluteString == "https://www.youtube.com/watch?v=ByXuk9QqQkk")
        #expect(Discovery.trailerLink("x\"><script>") == nil && Discovery.trailerLink(nil) == nil && Discovery.trailerLink("a/b/../c") == nil)
        #expect(Discovery.size(150) == "w185" && Discovery.size(185) == "w185" && Discovery.size(300) == "w342" && Discovery.size(1920) == "w1280" && Discovery.size(1) == "w92")
        let film = title("Spirited Away", nil, "2001-07-20")
        #expect(film.year == 2001 && !film.coming("2026-12-04") && title("Next", nil, "2027-01-01").coming("2026-12-04") && title("Undated", nil, nil).coming("2026-12-04"))
    }

    // MARK: « La une » (2026-12-10): Core's Magazine, the same cases

    private func seen(_ id: String, _ type: String, _ tmdb: Int, daysAgo: Int? = nil, favorite: Bool = false, played: Bool = true) throws -> Item {
        var data: [String: Any] = ["Played": played, "IsFavorite": favorite]
        if let daysAgo { data["LastPlayedDate"] = String(format: "2026-11-%02dT20:00:00Z", 30 - daysAgo) }
        let json: [String: Any] = ["Id": id, "Name": id, "Type": type, "ProviderIds": ["Tmdb": String(tmdb)], "UserData": data]
        return try JSON.decoder.decode(Item.self, from: JSONSerialization.data(withJSONObject: json))
    }

    @Test("Une série telle que TMDB la donne (nom, première diffusion, anime), sa page (épisode, saisons, créateurs, classement du pays)")
    func show() throws {
        let x = try fixture()
        let show = try #require(Discovery.title(x["show"], show: true))
        #expect(show.show && show.name == "Frieren: Beyond Journey's End" && show.originalName == "葬送のフリーレン" && show.year == 2023 && show.key == -209867 && show.anime)
        let detail = try #require(Discovery.detail(x["show"], region: "FR", show: true))
        #expect(detail.runtime == 24 && detail.seasons == 2 && detail.certification == "12" && detail.trailer == "qgQRSAxAU4o" && detail.makers == ["Kanehito Yamada"])
        let seasons = Discovery.words("2 saisons", "2 seasons")
        #expect(Discovery.facts(show, detail, today: "2026-12-10") == "2023  ·  \(seasons)  ·  Animation, Sci-Fi & Fantasy  ·  12  ·  ★ \(RemoteLines.decimal(8.8, 1))")
        #expect(Discovery.query(show) == "Frieren Beyond Journey's End")
        let series = try JSON.decoder.decode(Item.self, from: JSONSerialization.data(withJSONObject: ["Id": "s", "Name": "s", "Type": "Series", "ProviderIds": ["Tmdb": "129"]]))
        #expect(Discovery.owned([try film("f", tmdb: 129), series]) == [129, -129], "Le film 129 et la série 129 sont deux titres")
    }

    @Test("Le choix de la semaine (connu, sorti, avec un fond et un résumé), le même toute la semaine, un autre le lundi suivant")
    func pick() throws {
        func title(_ id: Int, _ rating: Double, _ votes: Int, backdrop: String? = "/b.jpg", release: String = "2020-01-01", show: Bool = false) -> DiscoverTitle {
            DiscoverTitle(id: id, name: "t\(id)", originalName: nil, release: release, overview: "Summary", poster: "/p.jpg", backdrop: backdrop, rating: rating, votes: votes,
                          popularity: 10, genres: [], language: "en", show: show)
        }
        let picks = [
            DiscoverPick(title: title(1, 8.0, 5000), why: "a"), DiscoverPick(title: title(2, 7.9, 4800), why: "b"), DiscoverPick(title: title(3, 6.0, 4000), why: "c"),
            DiscoverPick(title: title(4, 9.9, 50), why: "obscure"), DiscoverPick(title: title(5, 9.0, 9000, backdrop: nil), why: "no picture"),
            DiscoverPick(title: title(6, 9.0, 9000, release: "2030-01-01"), why: "to come"), DiscoverPick(title: title(7, 4.0, 300, show: true), why: "a show"),
        ]
        let days = (7...13).map { String(format: "2026-12-%02d", $0) }
        let week = Set(days.compactMap { Magazine.pick(picks, kind: .all, today: $0)?.title.id })
        #expect(week.count == 1 && [1, 2].contains(week.first ?? 0), "Une semaine, un choix : \(week)")
        let next = Magazine.pick(picks, kind: .all, today: "2026-12-14")?.title.id
        #expect(next != nil && [1, 2].contains(next!) && next != week.first, "Le lundi suivant, l’autre des deux meilleurs")
        #expect(Magazine.pick(picks, kind: .shows, today: "2026-12-07")?.title.id == 7 && Magazine.pick(picks, kind: .anime, today: "2026-12-07") == nil, "Par onglet")
        #expect(Magazine.week("2026-12-13") == Magazine.week("2026-12-07") && Magazine.week("2026-12-14") != Magazine.week("2026-12-13"), "La semaine commence le lundi")
    }

    @Test("Ce que « Parce que tu as regardé » prend (vus ou aimés, le dernier vu d’abord), les ambiances, l’anime de la bibliothèque, ce que garde chaque onglet")
    func magazine() throws {
        let seeds = Magazine.seeds([try seen("old", "Movie", 1, daysAgo: 29), try seen("liked", "Movie", 2, favorite: true, played: false), try seen("last", "Movie", 3, daysAgo: 1),
                                    try seen("unseen", "Movie", 4, played: false), try seen("frieren", "Series", 5, daysAgo: 2), try seen("arcane", "Series", 6, daysAgo: 9)])
        #expect(seeds.map(\.item.id) == ["last", "old", "frieren"])
        #expect(Magazine.moods.count == 5)
        func item(_ type: String, _ genres: [String]) throws -> Item {
            try JSON.decoder.decode(Item.self, from: JSONSerialization.data(withJSONObject: ["Id": "i", "Name": "i", "Type": type, "Genres": genres]))
        }
        let animeShow = try item("Series", ["Animation"]), animeFilm = try item("Movie", ["Anime"]), animation = try item("Movie", ["Animation"]), scifi = try item("Series", ["Science-Fiction"])
        #expect(Magazine.hasAnime([animeShow]) && Magazine.hasAnime([animeFilm]) && !Magazine.hasAnime([animation]))
        #expect(Magazine.topShowGenre([scifi])?.id == 10765)
        // Series' own genres, by TMDB's names in either language: counted, and brought to one number before the count (C6-6).
        func top(_ many: Int, _ most: [String], _ few: Int, _ others: [String]) throws -> Int? {
            Magazine.topShowGenre(Array(repeating: try item("Series", most), count: many) + Array(repeating: try item("Series", others), count: few))?.id
        }
        #expect(try top(8, ["Sci-Fi & Fantasy", "Action & Adventure"], 3, ["Comedy"]) == 10759)
        #expect(try top(8, ["Science-Fiction & Fantastique"], 2, ["Drame"]) == 10765)
        #expect(try top(3, ["Kids"], 1, ["Comedy"]) == 10762)
        #expect(try top(8, ["Sci-Fi & Fantasy", "Drama"], 1, ["Drama"]) == 18)
        #expect(Magazine.topShowGenre([try item("Series", ["Science Fiction", "Fantasy"]), try item("Series", ["Sci-Fi"]), try item("Series", ["Comedy"]), try item("Series", ["Comedy"])])?.id == 35, "Counted once per series")

        func title(_ id: Int, show: Bool = false, anime: Bool = false, release: String = "2020-01-01") -> DiscoverTitle {
            DiscoverTitle(id: id, name: "t\(id)", originalName: nil, release: release, overview: "Summary", poster: "/p.jpg", backdrop: "/b.jpg", rating: 7.5, votes: 1000,
                          popularity: 10, genres: anime ? [16] : [], language: anime ? "ja" : "en", show: show)
        }
        let person = DiscoverPerson(name: "Hayao Miyazaki", owned: 3, director: true)
        let films = (1...4).map { title($0) }, shows = (11...13).map { title($0, show: true) }, anime = (21...23).map { title($0, show: true, anime: true) }
        let page = DiscoverPage(hero: nil, heroWhy: nil, rows: [
            DiscoverRow(reason: .person, id: "person:hm", title: "More from Hayao Miyazaki", why: "", titles: films, person: person),
            DiscoverRow(reason: .genre, id: "genre-tv:18", title: "Shows", why: "", titles: shows),
            DiscoverRow(reason: .genre, id: "anime", title: "Anime", why: "", titles: anime),
            DiscoverRow(reason: .genre, id: "thin", title: "Two", why: "", titles: Array(films.prefix(2))),
        ], picks: films.map { DiscoverPick(title: $0, why: Magazine.by(person)) }, trending: (31...36).map { title($0) },
           coming: [DiscoverPick(title: title(41, release: "2030-01-01"), why: "x"), DiscoverPick(title: title(42, release: "2030-02-01"), why: "y")], films: 3, shows: 2)
        let all = Magazine.issue(page, kind: .all, today: "2026-12-10")
        #expect(all.focus?.person.name == "Hayao Miyazaki" && all.focus?.left == 4 && all.rows.map(\.id) == ["genre-tv:18", "anime"] && all.top.count == 6 && all.coming.count == 2)
        #expect(all.pick != nil && all.trending != nil && all.trending?.title.key != all.pick?.title.key)
        let shown = Magazine.issue(page, kind: .shows, today: "2026-12-10")
        #expect(shown.rows.map(\.id) == ["genre-tv:18"] && shown.top.isEmpty && shown.focus == nil && shown.coming.isEmpty && shown.pick == nil)
        #expect(Magazine.issue(page, kind: .anime, today: "2026-12-10").rows.map(\.id) == ["anime"])
    }

    @Test("Un titre une seule fois par page, le Top 10 et les sagas entiers")
    func once() throws {
        let x = try fixture()
        let today = try #require(x["today"] as? String)
        for c in try #require(x["issue"] as? [[String: Any]]) {
            let what = c["what"] as? String ?? ""
            let coming = try #require(c["coming"] as? [Int])
            func title(_ id: Int) -> DiscoverTitle {
                DiscoverTitle(id: id, name: "Film \(id)", originalName: nil, release: coming.contains(id) ? "2030-01-\(String(format: "%02d", id % 28 + 1))" : "2020-01-01", overview: "Summary",
                              poster: "/p.jpg", backdrop: "/b.jpg", rating: 7.5, votes: 1000, popularity: 10, genres: [], language: "en", show: false)
            }
            let person = DiscoverPerson(name: "Alex", owned: 3, director: true)
            let reasons: [String: DiscoverReason] = ["person": .person, "because": .because, "collection": .collection, "genre": .genre]
            var rows: [DiscoverRow] = []
            for (index, row) in try #require(c["rows"] as? [[String: Any]]).enumerated() {
                let reason = try #require(reasons[row["reason"] as? String ?? ""])
                let ids = try #require(row["titles"] as? [Int])
                rows.append(DiscoverRow(reason: reason, id: "row \(index)", title: "Row \(index)", why: "", titles: ids.map { title($0) }, person: reason == .person ? person : nil))
            }
            var sagas: [DiscoverSagaCard] = []
            if let next = c["saga"] as? Int { sagas = [DiscoverSagaCard(tmdbId: 7, name: "Saga", owned: 1, out: 2, next: title(next), backdrop: "/s.jpg")] }
            let page = DiscoverPage(hero: nil, heroWhy: nil, rows: rows, picks: [DiscoverPick(title: title(try #require(c["pick"] as? Int)), why: "why")], sagas: sagas,
                                    trending: try #require(c["trending"] as? [Int]).map { title($0) }, coming: coming.map { DiscoverPick(title: title($0), why: "why") }, films: 3, shows: 0)
            let issue = Magazine.issue(page, kind: .all, today: today)
            let expect = try #require(c["expect"] as? [String: Any])
            #expect(issue.trending?.title.id == expect["number1"] as? Int, "\(what)")
            #expect(issue.top.map(\.id) == expect["top"] as? [Int], "\(what)")
            #expect(issue.focus?.titles.map(\.id) == expect["focus"] as? [Int], "\(what)")
            #expect(issue.focus?.left == expect["left"] as? Int, "\(what)")
            #expect(issue.coming.map(\.title.id) == expect["coming"] as? [Int], "\(what)")
            #expect(issue.rows.map { $0.titles.map(\.id) } == expect["rows"] as? [[Int]], "\(what)")
        }
    }

    /// The same draws every run: SplitMix64.
    private struct Seeded: RandomNumberGenerator {
        var state: UInt64
        mutating func next() -> UInt64 {
            state &+= 0x9E37_79B9_7F4A_7C15
            var z = state
            z = (z ^ (z >> 30)) &* 0xBF58_476D_1CE4_E5B9
            z = (z ^ (z >> 27)) &* 0x94D0_49BB_1331_11EB
            return z ^ (z >> 31)
        }
    }

    @Test("« Surprends-moi » : ce qu’on peut tirer, les mieux notés plus souvent, jamais deux fois de suite, les 4 derniers, « Moins de 2 h », les refus gardés sur Jellyfin")
    func surprise() throws {
        func title(_ id: Int, _ rating: Double = 7.5, _ votes: Int = 1000, show: Bool = false, genres: [Int] = [18], release: String = "2020-01-01", backdrop: String? = "/b.jpg") -> DiscoverTitle {
            DiscoverTitle(id: id, name: "t\(id)", originalName: nil, release: release, overview: "Summary", poster: "/p.jpg", backdrop: backdrop, rating: rating, votes: votes,
                          popularity: 10, genres: genres, language: "en", show: show)
        }
        let person = DiscoverPerson(name: "Alex Martin", owned: 3, director: true)
        let page = DiscoverPage(hero: nil, heroWhy: nil, rows: [
            DiscoverRow(reason: .person, id: "person:am", title: "More from Alex Martin", why: "", titles: [title(1), title(2), title(3, release: "2030-01-01"), title(4, backdrop: nil)], person: person),
            DiscoverRow(reason: .because, id: "because:9", title: "Because you watched Night Train", why: "", titles: [title(2), title(5), title(6, show: true)]),
        ], trending: [title(7, genres: [16]), title(8)], owned: [8], genreName: "Animation", genreId: 16)
        let pool = Surprise.pool(page, kind: .all, refused: [], today: "2026-12-10")
        #expect(pool.map(\.title.key) == [1, 2, 5, -6, 7], "\(pool.map(\.title.key))")
        #expect(pool[0].why == Magazine.by(person) && pool[2].why == "Because you watched Night Train" && pool[4].why.hasPrefix("Animation, "))
        #expect(Surprise.pool(page, kind: .all, refused: [2], today: "2026-12-10").map(\.title.key) == [1, 5, -6, 7])
        #expect(Surprise.pool(page, kind: .shows, refused: [], today: "2026-12-10").map(\.title.key) == [-6])

        let draws = [SurpriseDraw(title: title(1, 8.5, 20000), why: ""), SurpriseDraw(title: title(2, 8.0, 15000), why: ""), SurpriseDraw(title: title(3, 2.0, 15), why: ""),
                     SurpriseDraw(title: title(4, 7.0, 3000, show: true), why: "")]
        var random = Seeded(state: 7)
        var counts: [Int: Int] = [:], last: [Int] = []
        for _ in 0..<400 {
            let drawn = try #require(Surprise.draw(draws, recent: last, using: &random))
            #expect(drawn.title.key != last.last)
            counts[drawn.title.id, default: 0] += 1
            last = [drawn.title.key]
        }
        #expect((counts[1] ?? 0) > (counts[3] ?? 0) && (counts[2] ?? 0) > (counts[3] ?? 0), "\(counts)")
        #expect(Surprise.draw(draws, recent: [1, 2, 3], using: &random)?.title.id == 4)
        #expect(Surprise.draw([draws[0]], recent: [1], using: &random) == nil && Surprise.draw([], recent: [], using: &random) == nil)
        var earlier: [SurpriseDraw] = []
        for draw in draws + [draws[0], draws[1]] { earlier = Surprise.remember(earlier, draw) }
        #expect(earlier.map(\.title.key) == [3, -4, 1, 2])

        func detail(_ draw: SurpriseDraw, _ minutes: Int?) -> DiscoverDetail {
            DiscoverDetail(title: draw.title, runtime: minutes, genreNames: [], trailer: nil, imdb: nil, tagline: nil, certification: nil)
        }
        #expect(Surprise.fits(detail(draws[0], 150), .any) && !Surprise.fits(detail(draws[0], 150), .short) && Surprise.fits(detail(draws[0], 120), .short)
                && !Surprise.fits(detail(draws[3], 30), .short) && Surprise.fits(detail(draws[3], 300), .any) && Surprise.fits(detail(draws[0], nil), .short) && Surprise.fits(nil, .short))
        // Under 2 hr: films only, the series out of the draw (Dell, 2026-12-11).
        #expect(Surprise.pool(page, kind: .all, refused: [], today: "2026-12-10", length: .short).map(\.title.key) == [1, 2, 5, 7])

        let text = Surprise.refuse([5, -6], 7)
        #expect(Surprise.read(.string(text)) == [5, -6, 7] && Surprise.read(.string(Surprise.forgive([5, -6, 7], -6))) == [5, 7])
        let many = Surprise.read(.string(Surprise.refuse(Array(1...Surprise.maxRefused), 9999)))
        #expect(many.count == Surprise.maxRefused && many.first == 2 && many.last == 9999)
        #expect(Surprise.read(.string("{oops")).isEmpty && Surprise.read(nil).isEmpty && Surprise.read(.array([.number(1), .string("x"), .number(0), .number(2)])) == [1, 2])
    }

    @Test("« Surprends-moi », le mur : 30 affiches au plus, chaque titre une fois, dans la place donnée ; elles s’éteignent toutes sauf la tirée ; aucun film trop long pour « Moins de 2 h »")
    func surpriseWall() throws {
        func draw(_ id: Int, poster: String? = "/p.jpg") -> SurpriseDraw {
            SurpriseDraw(title: DiscoverTitle(id: id, name: "t\(id)", originalName: nil, release: "2020-01-01", overview: "Summary", poster: poster, backdrop: "/b.jpg", rating: 7, votes: 900,
                                              popularity: 10, genres: [], language: "en", show: false), why: "")
        }
        // The same grid as Windows' in the mock-up's room; on an iPhone, every seat inside, larger with fewer titles.
        let full = SurpriseWall.grid(30, across: 1226, down: 517, gap: 14)
        #expect(full.columns == 10 && full.rows == 3 && abs(full.width - 110) < 0.5, "\(full)")
        var last = 0.0
        for count in (1...30).reversed() {
            let grid = SurpriseWall.grid(count, across: 362, down: 430)
            #expect(grid.across <= 362.01 && grid.down <= 430.01 && grid.columns * grid.rows >= count && grid.width >= last - 0.51, "\(count): \(grid)")
            #expect(Set((0..<count).map { "\(grid.seat($0))" }).count == count)
            last = grid.width
            // The first row may grow without going under the filters.
            let placed = SurpriseWall.place(count, across: 362, down: 430)
            #expect(placed.top - placed.grid.height * SurpriseWall.grown / 2 >= 3.9 && placed.top + placed.grid.down <= 430.01, "\(count): \(placed)")
        }
        var random = Seeded(state: 3)
        for count in 1...45 {
            let pool = (1...count).map { draw($0) }, drawn = pool[count / 2]
            let before = count > 2 && count % 3 > 0 ? pool[0] : nil
            let wall = SurpriseWall.seating(pool, candidates: [drawn], before: before, using: &random)
            let keys = wall.seats.compactMap { $0?.title.key }
            #expect(wall.seats.count == min(count, SurpriseWall.most) && Set(keys).count == keys.count && !keys.contains(drawn.title.key) && wall.seats[wall.drawn] == nil, "\(count): \(keys)")
            #expect(wall.before.flatMap { wall.seats[$0] } == before)
            let out = SurpriseWall.outAt(wall, span: 0.82)
            #expect(out[wall.drawn] == nil && out.compactMap { $0 }.count == wall.seats.count - 1 && out.compactMap { $0 }.allSatisfy { $0 >= 0 && $0 <= 0.82 })
        }
        // Refused, or out of the new filter: still there to close into, the first to go out.
        let gone = SurpriseWall.seating((1...40).map { draw($0) }, candidates: [draw(3)], before: draw(99), using: &random)
        #expect(gone.seats.count == SurpriseWall.most && gone.out.first == gone.before)

        let pool = (1...12).map { draw($0) } + [draw(20), draw(21)]
        let page = DiscoverPage(hero: nil, heroWhy: nil, rows: [], moods: [DiscoverMood(id: "short", name: "Under 100 minutes", titles: [pool[12].title, pool[13].title])])
        for _ in 0..<50 {
            let tried = SurpriseWall.candidates(pool, page, .short, recent: [], using: &random)
            #expect(!tried.isEmpty && tried.count <= Surprise.tries && tried.dropLast().allSatisfy { $0.title.key < 20 })
            let wall = SurpriseWall.seating(Surprise.reel(pool, page, .short), candidates: tried, before: nil, using: &random)
            #expect(wall.seats.compactMap { $0?.title.key }.allSatisfy { $0 >= 20 })
        }
        #expect(SurpriseWall.candidates([pool[0]], page, .any, recent: [1], using: &random).isEmpty)
    }
}
