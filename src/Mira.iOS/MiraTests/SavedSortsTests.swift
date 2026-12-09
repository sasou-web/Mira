import Foundation
import Testing
@testable import Mira

/// The sort kept from one launch to the next: tests/fixtures/sorts.json, shared with Core (SavedSorts).
@Suite("Tri gardé")
struct SavedSortsTests {
    private final class Bundled {}

    private func fixture() throws -> [String: Any] {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "sorts", withExtension: "json"))
        return try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
    }

    @Test("Page par page, le tri par défaut jamais écrit, un tri inconnu ou plus proposé lu comme le défaut")
    func shared() throws {
        let fixture = try fixture()
        let pages = try #require(fixture["pages"] as? [[Any]]), reads = try #require(fixture["reads"] as? [[Any]]), writes = try #require(fixture["writes"] as? [[Any]])
        #expect(!pages.isEmpty && !reads.isEmpty && !writes.isEmpty)
        for row in pages {
            #expect(SavedSorts.page(row[0] as? String ?? "", library: row[1] as? String) == row[2] as? String, "\(row)")
        }
        for row in reads {
            #expect(SavedSorts.of(row[0] as? String ?? "", page: row[1] as? String, types: row[2] as? String ?? "") == row[3] as? String, "\(row)")
        }
        for row in writes {
            #expect(SavedSorts.with(row[0] as? String ?? "", page: row[1] as? String, sort: row[2] as? String ?? "") == row[3] as? String, "\(row)")
        }
    }
}
