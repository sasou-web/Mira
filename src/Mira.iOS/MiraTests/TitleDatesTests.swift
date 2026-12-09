import Foundation
import Testing
@testable import Mira

/// A title's dates: tests/fixtures/title-dates.json, shared with Core (TitleDates). The English column: the tests run
/// in the catalog's source language.
@Suite("Dates d’une fiche")
struct TitleDatesTests {
    private final class Bundled {}

    private func fixture() throws -> [String: Any] {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "title-dates", withExtension: "json"))
        return try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
    }

    @Test("Années d’une série et son état, jour où un film ou un épisode a été vu")
    func shared() throws {
        let fixture = try fixture()
        let years = try #require(fixture["years"] as? [[Any]]), watched = try #require(fixture["watched"] as? [[Any]])
        #expect(!years.isEmpty && !watched.isEmpty)
        for row in years {
            let got = TitleDates.years(type: row[0] as? String, year: row[1] as? Int, status: row[2] as? String, end: row[3] as? String).joined(separator: " · ")
            #expect(got == row[4] as? String, "\(row)")
        }
        let utc = TimeZone(identifier: "UTC")!, english = Locale(identifier: "en_US")
        for row in watched {
            let now = try #require(HomeContent.parseDate(row[3] as? String ?? ""))
            let got = TitleDates.watchedOn(type: row[0] as? String, played: row[1] as? Bool ?? false, last: row[2] as? String, now: now, locale: english, timeZone: utc)
            #expect(got == row[4] as? String, "\(row)")
        }
    }
}
