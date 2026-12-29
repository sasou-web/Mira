import Foundation
import Testing
@testable import Mira

/// A subtitle file added to the title playing, or deleted, while it plays: tests/fixtures/subtitle-news.json, shared with
/// Mira for Windows and Mac (NewSubtitles of Core).
@Suite("Sous-titres ajoutés pendant la lecture")
struct NewSubtitlesTests {
    private final class Bundled {}

    private func rows(_ name: String) throws -> [[String: JSONValue]] {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "subtitle-news", withExtension: "json"))
        let value = try JSONDecoder().decode(JSONValue.self, from: Data(contentsOf: url))
        guard case let .array(rows)? = value.object?[name] else { return [] }
        return rows.compactMap(\.object)
    }

    private func list(_ value: JSONValue?) -> [JSONValue] {
        guard case let .array(items)? = value else { return [] }
        return items
    }

    /// « index type language », then « * » and its path for a file beside the video, « ! » for forced.
    private func streams(_ value: JSONValue?) -> [MediaStream] {
        list(value).compactMap(\.string).map { line in
            let star = line.firstIndex(of: "*")
            let words = line[..<(star ?? line.endIndex)].split(separator: " ").map(String.init)
            let language = words.count > 2 ? words[2] : nil
            let subtitle = words[1] == "Subtitle"
            var stream = MediaStream(index: Int(words[0]) ?? -1, type: words[1], codec: subtitle ? "subrip" : nil, language: language?.replacingOccurrences(of: "!", with: ""),
                                     isForced: language?.hasSuffix("!") == true, isExternal: star != nil, isTextSubtitleStream: subtitle)
            stream.path = star.map { String(line[line.index(after: $0)...]) }
            return stream
        }
    }

    @Test("Ce qui change, et où vont les pistes")
    func changes() throws {
        let cases = try rows("changes")
        #expect(cases.count > 5)
        for row in cases {
            let name = row["name"]?.string ?? "", before = streams(row["before"]), now = streams(row["now"])
            let change = NewSubtitles.between(before, now)
            guard row["added"] != nil else {
                #expect(change == nil, "\(name)")
                continue
            }
            #expect(change?.added.map(\.index) == list(row["added"]).compactMap { $0.number.map { Int($0) } }, "\(name)")
            #expect(change?.gone == list(row["gone"]).compactMap(\.string), "\(name)")
            for pair in list(row["moved"]).map(list) {
                let from = Int(pair[0].number ?? -1), to = pair[1].number.map { Int($0) }
                #expect(NewSubtitles.indexNow(before, now, from) == to, "\(name): \(from)")
            }
        }
    }

    @Test("Celui qui s'affiche tout seul")
    func byItself() throws {
        let cases = try rows("byItself")
        #expect(cases.count > 9)
        for row in cases {
            let now = streams(row["now"]), numbers = list(row["added"]).compactMap { $0.number.map { Int($0) } }
            let found = NewSubtitles.byItself(MediaSource(mediaStreams: now), added: now.filter { numbers.contains($0.index) }, audio: row["audio"]?.number.map { Int($0) },
                                              showing: row["shown"] != nil, shown: row["shown"]?.string, memory: row["memory"], subtitleOrder: row["order"]?.string ?? "")
            #expect(found?.index == row["expected"]?.number.map { Int($0) }, "\(row["name"]?.string ?? ""): \(found?.path ?? "none")")
        }
    }

    @Test("Le message de Jellyfin : les titres relus, le même quel que soit l'écriture de son identifiant")
    func message() throws {
        func said(_ text: String) throws -> [String] { NewSubtitles.titles(try #require(JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any])) }
        #expect(try said(#"{"MessageType":"LibraryChanged","Data":{"ItemsUpdated":["a","b"],"ItemsAdded":["c"]}}"#) == ["a", "b"])
        #expect(try said(#"{"MessageType":"LibraryChanged","Data":{}}"#).isEmpty)
        #expect(try said(#"{"MessageType":"LibraryChanged"}"#).isEmpty)
        #expect(NewSubtitles.same("3CBCDFC3-31E5-07F9-CE99-A1913B218C18", "3cbcdfc331e507f9ce99a1913b218c18") && !NewSubtitles.same("a", "b") && !NewSubtitles.same("a", nil))
    }
}
