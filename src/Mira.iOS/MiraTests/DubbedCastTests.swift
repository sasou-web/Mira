import Foundation
import Testing
@testable import Mira

/// A cast filled with the voices of every dub: tests/fixtures/cast.json, shared with Core (DubbedCast).
@Suite("Distribution doublée")
struct DubbedCastTests {
    private final class Bundled {}

    @Test("Un personnage, une carte, sa voix d’origine")
    func shared() throws {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "cast", withExtension: "json"))
        let fixture = try #require(try JSONDecoder().decode(JSONValue.self, from: Data(contentsOf: url)).object)
        guard case let .array(cases)? = fixture["cases"] else { Issue.record("cases"); return }
        #expect(cases.count > 5)
        func texts(_ value: JSONValue?) -> [String] { if case let .array(x)? = value { x.compactMap(\.string) } else { [] } }
        for entry in cases {
            let x = try #require(entry.object)
            guard case let .array(rows)? = x["people"] else { Issue.record("people"); continue }
            let voices = rows.map { row in
                let person = texts(row)
                return Person(id: "id \(person[0])", name: person[0], role: person[1], type: "Actor")
            }
            let kept = DubbedCast.of(voices + [Person(id: "d1", name: "Réa Lisatrice", type: "Director")], originals: Set(texts(x["originals"]).map { "id \($0)" }))
            var item = Item(id: "t")
            item.people = kept
            #expect(Credits.of(item, directors: 0).map(\.name) == texts(x["cast"]), "\(x["name"]?.string ?? "")")
            #expect(Credits.of(item).first?.id == "d1")
            #expect(DubbedCast.toAsk(kept).isEmpty)
        }
    }

    @Test("Les voix demandées : celles des personnages à plusieurs voix, rien pour un autre titre")
    func asked() {
        func voice(_ name: String, _ role: String) -> Person { Person(id: "id-\(name)", name: name, role: role, type: "Actor") }
        let dubs = [voice("Steven", "Mugen"), voice("Kazuya", "Mugen"), voice("Kirk", "Jin"), voice("Ginpei", "Jin"), voice("Ayako", "Fuu"), voice("Kari", "Fuu"), voice("Seul", "Narrateur")]
        #expect(DubbedCast.toAsk(dubs) == ["id-Steven", "id-Kazuya", "id-Kirk", "id-Ginpei", "id-Ayako", "id-Kari"])
        #expect(DubbedCast.toAsk([voice("Ana", "Self"), voice("Ben", "Self")]).isEmpty)
    }
}
