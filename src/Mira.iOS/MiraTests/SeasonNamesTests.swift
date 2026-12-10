import Foundation
import Testing
@testable import Mira

/// The pills' season names: the cases of tests/fixtures/season-names.json, shared with Windows and the Mac.
@Suite("Noms des saisons")
struct SeasonNamesTests {
    private final class Bundled {}

    @Test("Les cas communs")
    func shared() throws {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "season-names", withExtension: "json"))
        let fixture = try #require(try JSONDecoder().decode(JSONValue.self, from: Data(contentsOf: url)).object)
        guard case let .array(cases)? = fixture["cases"] else { Issue.record("cases"); return }
        for entry in cases {
            guard case let .array(x) = entry, x.count >= 5, let season = x[1].number else { continue }
            let what = x[0].string ?? ""
            let series = x.count > 5 ? x[5].string : nil
            #expect(SeasonNames.own(Int(season), x[2].string, series: series, french: true) == x[3].string, "\(what) (fr)")
            #expect(SeasonNames.own(Int(season), x[2].string, series: series, french: false) == x[4].string, "\(what) (en)")
        }
        #expect(SeasonNames.label(2, "Season 2", french: true) == "Saison 2")
    }

    @Test("Une série entière : des noms seulement si chaque saison en a un")
    func series() throws {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "season-names", withExtension: "json"))
        let fixture = try #require(try JSONDecoder().decode(JSONValue.self, from: Data(contentsOf: url)).object)
        guard case let .array(cases)? = fixture["series"] else { Issue.record("series"); return }
        for entry in cases {
            guard case let .array(x) = entry, x.count >= 5, case let .array(rows) = x[2], case let .array(fr) = x[3], case let .array(en) = x[4] else { Issue.record("case"); continue }
            func pairs(_ rows: [JSONValue]) -> [(Int, String?)] {
                rows.compactMap { row in
                    guard case let .array(pair) = row, let number = pair.first?.number else { return nil }
                    return (Int(number), pair.count > 1 ? pair[1].string : nil)
                }
            }
            let seasons = pairs(rows)
            var absent: [(Int, String?)] = []
            if x.count > 5, case let .array(more) = x[5] { absent = pairs(more) }
            for (french, want) in [(true, fr), (false, en)] {
                let labels = SeasonNames.labels(seasons + absent, series: x[1].string, french: french)
                #expect(seasons.map { labels[$0.0] } == want.map(\.string), "\(x[0].string ?? "") (\(french ? "fr" : "en"))")
            }
        }
        #expect(SeasonNames.labels([(1, "Bakemonogatari"), (2, nil)], series: nil, french: false) == [1: "Season 1", 2: "Season 2"])
        var stale = Item(id: "e17")
        stale.seasonId = "S17"
        stale.seasonName = "Season 17"
        var season = Item(id: "s17")
        season.type = "Season"
        season.name = "Nademonogatari"
        #expect(SeasonNames.bySeason([stale], seasons: [season]).first?.seasonName == "Nademonogatari")
        #expect(EpisodeShelf.seasonLabel(15, virtuals: [], today: EpisodeCalendar.Day(number: 0), french: false, name: "Orokamonogatari") == "Orokamonogatari · coming")
    }
}
