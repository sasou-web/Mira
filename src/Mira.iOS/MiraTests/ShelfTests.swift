import Foundation
import Testing
@testable import Mira

/// « L'étagère »: tests/fixtures/shelf.json, shared with Mira for Windows and Mac (CollectionShelf of Core): a
/// collection grouped or not, the choices kept on Jellyfin, the watch order, the cards in a page of the library.
@Suite("Collections groupées")
struct ShelfTests {
    private final class Bundled {}

    private func fixture() throws -> [String: Any] {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "shelf", withExtension: "json"))
        return try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
    }

    private func titles(_ x: [String: Any]) throws -> [String: Item] {
        let items = try JSON.decoder.decode([Item].self, from: JSONSerialization.data(withJSONObject: x["titles"] ?? []))
        return Dictionary(uniqueKeysWithValues: items.map { ($0.id, $0) })
    }

    @Test("Regroupée : une saga de TMDb d'elle-même, sinon le choix du compte")
    func grouped() throws {
        let rows = try #require(try fixture()["grouped"] as? [[Any]])
        for row in rows {
            let box = Item(id: "b", type: "BoxSet", providerIds: row[0] as? [String: String])
            let choice = (row[1] as? Bool).map { CollectionShelf.Choice(grouped: $0) }
            #expect(CollectionShelf.grouped(box, choice) == (row[2] as? Bool), "\(row)")
        }
    }

    @Test("Fiche d'un titre : la rangée de sa collection, regroupée d'abord sans demande, sinon celle que Jellyfin nomme ; ordre choisi, sans le titre")
    func rowOf() {
        // The cases of RowOf in Core's CollectionShelfTests.
        func title(_ id: String, _ type: String, _ year: Int) -> Item {
            var item = Item(id: id, name: id, type: type)
            item.productionYear = year
            return item
        }
        func box(_ id: String) -> Item { Item(id: id, name: id, type: "BoxSet") }
        let bake = title("bake", "Series", 2009), nise = title("nise", "Series", 2012), kizu1 = title("kizu1", "Movie", 2016), neko = title("neko", "Series", 2012)
        let choices = ["mono": CollectionShelf.Choice(grouped: true, order: ["bake", "kizu1", "nise"])]
        let grouped = CollectionShelf.Shelf(box: box("mono"), titles: [nise, kizu1, bake, neko])
        let fromGrouped = CollectionShelf.rowOf("nise", grouped: grouped, asked: Saga(box: box("other"), items: [nise, title("x", "Movie", 2000)]), choices: choices)
        #expect(fromGrouped?.box.id == "mono" && fromGrouped?.items.map(\.id) == ["bake", "kizu1", "neko"], "Regroupée")
        let all = Saga(box: box("mono"), items: [nise, kizu1, bake, neko])
        #expect(CollectionShelf.rowOf("bake", grouped: nil, asked: all, choices: choices)?.items.map(\.id) == ["kizu1", "nise", "neko"], "Demandée, une série")
        #expect(CollectionShelf.rowOf("kizu1", grouped: nil, asked: all, choices: nil)?.items.map(\.id) == ["bake", "neko", "nise"], "Sans choix : la sortie")
        #expect(CollectionShelf.rowOf("bake", grouped: nil, asked: Saga(box: box("mono"), items: [bake]), choices: choices) == nil, "Seul titre : pas de rangée")
        #expect(CollectionShelf.rowOf("bake", grouped: nil, asked: nil, choices: choices) == nil, "Aucune collection : pas de rangée")
    }

    @Test("La fiche montre le studio et les titres similaires sans ceux de la collection, ni le titre")
    func shownRows() {
        func item(_ id: String) -> Item { Item(id: id, name: id, type: "Movie") }
        let saga = Saga(box: Item(id: "box", name: "box", type: "BoxSet"), items: [item("a"), item("b")])
        let shown = TitleRows.shown(titleId: "t", saga: saga, studio: (studio: Studio(name: "Ghibli", id: "g"), items: [item("a"), item("c")]),
                                    extras: [], similar: [item("T"), item("b"), item("d")])
        #expect(shown.studio?.items.map(\.id) == ["c"] && shown.similar.map(\.id) == ["d"])
        let none = TitleRows.shown(titleId: "t", saga: saga, studio: (studio: Studio(name: "Ghibli", id: "g"), items: [item("a")]), extras: [], similar: [])
        #expect(none.studio == nil, "Un studio dont tous les titres sont dans la collection : pas de rangée")
    }

    @Test("Choix relus et écrits comme Windows et Mac les écrivent")
    func choices() throws {
        let rows = try #require(try fixture()["read"] as? [[String]])
        for row in rows {
            #expect(CollectionShelf.write(CollectionShelf.read(.string(row[0]))) == row[1], "\(row[0])")
        }
    }

    @Test("Ordre de sortie, ordre de visionnage, un titre déplacé, à suivre, barre, faits")
    func order() throws {
        let x = try fixture()
        let all = try titles(x)
        let release = try #require(x["release"] as? [String])
        let list = release.compactMap { all[$0] }
        let shuffled = Array(list.reversed())
        #expect(CollectionShelf.byRelease(shuffled).map(\.id) == release)
        for row in try #require(x["order"] as? [[Any]]) {
            #expect(CollectionShelf.inOrder(shuffled, row[0] as? [String]).map(\.id) == row[1] as? [String], "\(row[0])")
        }
        for row in try #require(x["move"] as? [[Any]]) {
            #expect(CollectionShelf.move(list, row[0] as! Int, row[1] as! Int) == row[2] as? [String], "\(row)")
        }
        for row in try #require(x["upNext"] as? [[Any]]) {
            #expect(CollectionShelf.upNext(CollectionShelf.inOrder(list, row[0] as? [String])) == row[1] as? Int, "\(row[0])")
        }
        let share = try #require(x["share"] as? Double)
        #expect(abs(CollectionShelf.share(list) - share) < 1e-6)
        let facts = try #require(x["facts"] as? [String])
        #expect(CollectionShelf.facts(list, french: true) == facts[0])
        #expect(CollectionShelf.facts(list, french: false) == facts[1])
    }

    @Test("La carte prend la place des titres d'une page, une fois, dès deux titres du genre de la page")
    func collapse() throws {
        let x = try fixture()
        let all = try titles(x)
        let shelves = try #require(x["shelves"] as? [String: [String]])
        let index = CollectionShelf.Index(shelves.map { id, titles in
            CollectionShelf.Shelf(box: Item(id: id, name: id, type: "BoxSet"), titles: titles.compactMap { all[$0] })
        })
        for row in try #require(x["collapse"] as? [[Any]]) {
            var placed = Set(try #require(row[2] as? [String]))
            let page = try #require(row[1] as? [String]).compactMap { all[$0] }
            let shown = CollectionShelf.collapse(page, index, try #require(row[0] as? String), placed: &placed)
            #expect(shown.map(\.id) == row[3] as? [String], "\(row[1])")
        }
    }

    @Test("Le menu d’une collection ouverte avant Films : regroupée selon son choix lu, sinon une saga l’est d’elle-même")
    @MainActor
    func groupedBeforeMovies() {
        let client = JellyfinClient(server: URL(string: "http://127.0.0.1:9")!, device: DeviceIdentity(id: "d1", name: "iPhone", version: "1.0.0"), token: "t0k", userId: "u1")
        var box = Item(id: "saga", name: "Saga", type: "BoxSet")
        let grouping = ShelfGrouping()
        #expect(!grouping.isGrouped(client, box))
        #expect(grouping.isGrouped(client, box, chosen: .init(grouped: true, order: nil)))
        box.providerIds = ["Tmdb": "10"]
        #expect(grouping.isGrouped(client, box))
        #expect(grouping.isGrouped(client, box, chosen: .init(grouped: nil, order: ["a", "b"])))
        let kept = grouping.isGrouped(client, box, chosen: .init(grouped: false, order: nil))
        #expect(!kept)
    }

    @Test("Compte de la grille : les titres et les collections, une collection seule sans « 0 films » (comme Windows et Mac)")
    func gridCount() {
        #expect(CollectionShelf.gridCount(25, 1, movies: true, french: false) == "25 movies  ·  1 collection")
        #expect(CollectionShelf.gridCount(0, 2, movies: true, french: false) == "2 collections")
        #expect(CollectionShelf.gridCount(0, 1, movies: false, french: true) == "1 collection")
        #expect(CollectionShelf.gridCount(3, 0, movies: false, french: true) == "3 séries")
    }

    @Test("Pas de carte de collection sous un filtre, Favoris ou un tri qui mesure un titre")
    func groups() throws {
        for row in try #require(try fixture()["groups"] as? [[Any]]) {
            let shown = CollectionShelf.groups(place: try #require(row[0] as? Bool), favorites: try #require(row[1] as? Bool), filtered: try #require(row[2] as? Bool), sort: try #require(row[3] as? String))
            #expect(shown == row[4] as? Bool, "\(row)")
        }
        var query = BrowseQuery(types: "Movie")
        #expect(CollectionShelf.groups(query))
        query.played = false
        #expect(!CollectionShelf.groups(query))
        query.played = nil; query.library = "anime"; query.sort = .year
        #expect(CollectionShelf.groups(query))
        query.sort = .rating
        #expect(!CollectionShelf.groups(query))
    }
}
