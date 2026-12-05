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
        #expect(Discovery.title(["id": 1, "title": "Show", "media_type": "tv"]) == nil)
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
}
