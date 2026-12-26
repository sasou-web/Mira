import Foundation
import Testing
@testable import Mira

/// « Accueil à ta main »: tests/fixtures/home.json, shared with Mira web and Mira for Windows and Mac.
@Suite("Accueil à ta main")
struct HomeLayoutTests {
    private final class Bundled {}

    private func fixture() throws -> [String: JSONValue] {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "home", withExtension: "json"))
        return try #require(try JSONDecoder().decode(JSONValue.self, from: Data(contentsOf: url)).object)
    }

    private func libraries(_ fixture: [String: JSONValue]) -> [HomeLibrary] {
        guard case let .array(list)? = fixture["libraries"] else { return [] }
        return list.compactMap { x in
            guard let o = x.object, let id = o["Id"]?.string else { return nil }
            return HomeLibrary(id: id, name: o["Name"]?.string ?? "", collectionType: o["CollectionType"]?.string)
        }
    }

    @Test("Les rangées, leur ordre, déplacées, montrées")
    func shared() throws {
        let fixture = try fixture()
        let libraries = libraries(fixture)
        guard case let .array(rows)? = fixture["rows"], case let .array(moves)? = fixture["moves"], case let .array(shows)? = fixture["shows"] else {
            Issue.record("fixture")
            return
        }
        for row in rows {
            guard case let .array(x) = row, let saved = x[0].string, case let .array(expected) = x[1] else { continue }
            let found = HomeLayout.rows(saved, libraries: libraries).map { ($0.shown ? "" : "-") + $0.key }
            #expect(found == expected.compactMap(\.string), "« \(saved) »")
        }
        for move in moves {
            guard case let .array(x) = move, let saved = x[0].string, let key = x[1].string, let step = x[2].number, let after = x[3].string else { continue }
            #expect(HomeLayout.move(saved, libraries: libraries, key: key, step: Int(step)) == after)
        }
        for show in shows {
            guard case let .array(x) = show, let saved = x[0].string, let key = x[1].string, let shown = x[2].bool, let after = x[3].string else { continue }
            #expect(HomeLayout.show(saved, libraries: libraries, key: key, shown: shown) == after)
        }
        guard case let .array(seeAll)? = fixture["seeAll"], !seeAll.isEmpty else {
            Issue.record("seeAll")
            return
        }
        for row in seeAll {
            guard case let .array(x) = row, let key = x[0].string, let received = x[1].number, let shown = x[2].number, let expected = x[3].bool else { continue }
            #expect(HomeLayout.seeAll(key, received: Int(received), shown: Int(shown)) == expected, "\(key) \(received) of \(shown)")
        }
    }

    /// As Core's « Accueil à ta main »: Jellyfin has not answered, so Settings shows the built-in rows alone.
    @Test("Une rangée déplacée ou montrée pendant que Jellyfin se tait : celles des bibliothèques restent")
    func unread() {
        let saved = "continue,latest,favorites,library:L1,collections,-library:L2"
        let shown = HomeLayout.show(saved, libraries: [], key: HomeLayout.favoritesKey, shown: false)
        #expect(HomeLayout.keepUnread(shown, saved: saved, libraries: []) == "continue,latest,-favorites,collections,library:L1,-library:L2")
        let moved = HomeLayout.move(saved, libraries: [], key: HomeLayout.collectionsKey, step: -1)
        #expect(HomeLayout.keepUnread(moved, saved: saved, libraries: []) == "continue,latest,collections,favorites,library:L1,-library:L2")
        // Music alone is no answer about films: kept too. Once Jellyfin gives a library, a row gone with its own goes.
        #expect(HomeLayout.keepUnread(shown, saved: saved, libraries: [HomeLibrary(id: "M", name: "Music", collectionType: "music")]).contains("library:L1"))
        let known = [HomeLibrary(id: "L1", name: "Films", collectionType: "movies")]
        #expect(HomeLayout.keepUnread(HomeLayout.show(saved, libraries: known, key: HomeLayout.favoritesKey, shown: false), saved: saved, libraries: known)
            == "continue,latest,-favorites,library:L1,collections")
        #expect(HomeLayout.keepUnread("continue,latest", saved: "", libraries: []) == "continue,latest")
    }
}
