import Foundation
import Testing
@testable import Mira

/// « Share a report »: tests/fixtures/diagnostics.json, shared with Mira for Windows and Mac (DiagnosticReport).
@Suite("Rapport de diagnostic")
struct DiagnosticsTests {
    private final class Bundled {}

    private func fixture() throws -> [String: Any] {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "diagnostics", withExtension: "json"))
        let object = try JSONSerialization.jsonObject(with: Data(contentsOf: url))
        return try #require(object as? [String: Any])
    }

    @Test("Rien de privé ne sort")
    func redacts() throws {
        let rows = try #require(try fixture()["redact"] as? [[String]])
        for row in rows { #expect(Diagnostics.redact(row[0]) == row[1], "\(row[0])") }
    }

    /// The cases of Core's DiagnosticsTests.
    @Test("Un nom de compte en deux mots part en entier du chemin")
    func accountFolder() {
        for (line, expected) in [
            (#"Cannot open file 'C:\Users\Jean Dupont\Videos\x.mkv': Permission denied"#, #"Cannot open file 'C:\Users\…\Videos\x.mkv': Permission denied"#),
            (#"C:\Users\Shaun O'Hara Smith\Videos and C:\Users\Alex"#, #"C:\Users\…\Videos and C:\Users\…"#),
            ("/Users/Jean Dupont/Library/Mira", "/Users/…/Library/Mira"),
            ("'/home/alex' opened, '/mnt/films/x.mkv' not", "'/home/…' opened, '/mnt/films/x.mkv' not"),
        ] { #expect(Diagnostics.redact(line) == expected, "\(line)") }
    }

    @Test("Réseau nommé par sa sorte")
    func networks() throws {
        let rows = try #require(try fixture()["network"] as? [[Any]])
        for row in rows {
            let server = row[0] as? String
            #expect(Diagnostics.network(server) == row[1] as? String, "\(server ?? "nil")")
        }
    }

    @Test("Les lignes du groupe « Regarder ensemble », comme sur Windows et Mac")
    func groupLines() throws {
        let rows = try #require(try fixture()["group"] as? [[String: Any]])
        for row in rows {
            let found: String?
            if let sent = row["sent"] as? [Any] {
                found = Diagnostics.sent(sent[0] as! String, positionTicks: (sent[1] as? NSNumber)?.int64Value, playing: sent[2] as? Bool)
            } else if let heard = row["heard"] as? [Any] {
                let action = try #require(SyncPlan.Action(rawValue: heard[0] as! String))
                found = Diagnostics.heard(SyncPlan(action: action, wait: (heard[1] as! NSNumber).doubleValue / 1000, position: (heard[2] as! NSNumber).doubleValue))
            } else if let update = row["update"] as? [Any] {
                found = Diagnostics.update(update[0] as? String, update[1], people: (update[2] as? NSNumber)?.intValue)
            } else if let catchup = row["catchup"] as? [Any] {
                found = Diagnostics.catchup(drift: (catchup[0] as! NSNumber).doubleValue, SyncRules.Catchup(speed: (catchup[1] as! NSNumber).doubleValue, jump: catchup[2] as! Bool, strikes: 0))
            } else { found = nil }
            #expect(found == row["line"] as? String, "\(row)")
        }
    }

    @Test("Le journal du groupe : dans le rapport seulement après un groupe, sans nom")
    @MainActor func groupReport() {
        Diagnostics.clearJournal()
        for index in 0..<(Diagnostics.groupKept + 5) { Diagnostics.journal("line \(index)") }
        #expect(Diagnostics.group.count == Diagnostics.groupKept)
        #expect(Diagnostics.group.last?.hasSuffix("line \(Diagnostics.groupKept + 4)") == true)
        let text = Diagnostics.build(version: "0.9.20", server: nil, jellyfin: nil, facts: [], playbacks: [], now: Date(), names: ["Sam"],
                                     group: ["21:00:00.000 group UserJoined: someone", "21:00:01.000 sent Pause"])
        #expect(text.contains("Watch together (this run of Mira") && text.contains("sent Pause"))
        #expect(!Diagnostics.build(version: "0.9.20", server: nil, jellyfin: nil, facts: [], playbacks: [], now: Date(), names: []).contains("Watch together"))
        Diagnostics.clearJournal()
    }

    @Test("Le rapport ne nomme ni le compte ni le serveur")
    func report() {
        let text = Diagnostics.build(version: "0.9.5", server: "http://100.88.12.34:8096", jellyfin: "12.1.0",
                                     facts: [("Device", "ogsas’s iPhone"), ("Quality", "auto")], playbacks: ["2026-11-06 20:00 Episode · mkv · file as it is · Tailscale"],
                                     now: Date(), names: ["ogsas", nil])
        #expect(text.contains("Reached by: Tailscale"))
        #expect(text.contains("Jellyfin: 12.1.0"))
        #expect(text.contains("Device: [name]’s iPhone"))
        #expect(!text.contains("ogsas") && !text.contains("100.88"))
        #expect(Diagnostics.fileName(Date()).hasPrefix("mira-report-"))
    }

    @Test("Les gels gardés : les derniers, dans le rapport")
    func freezes() {
        func line(_ minute: Int) -> String { "2026-12-02 01:\(String(format: "%02d", minute)) Mira did not answer for 6 s, opening" }
        var text = ""
        for minute in 1...25 { text = FreezeWatch.adding(line(minute), to: text) }
        let lines = text.split(separator: "\n").map(String.init)
        #expect(lines.count == FreezeWatch.kept)
        #expect(lines.first == line(26 - FreezeWatch.kept))
        #expect(lines.last == line(25))
        let report = Diagnostics.build(version: "0.9.19", server: nil, jellyfin: nil, facts: [], playbacks: [], freezes: lines, now: Date(), names: [])
        #expect(report.contains("Freezes\n  \(line(26 - FreezeWatch.kept))\n"))
        #expect(Diagnostics.build(version: "0.9.19", server: nil, jellyfin: nil, facts: [], playbacks: [], now: Date(), names: []).contains("Freezes\n  none\n"))
    }
}
