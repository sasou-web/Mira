import Foundation

/// A subtitle file added to the title playing, or deleted from it, while it plays (ogsas, 2026-12-28), as on Windows and the
/// Mac (NewSubtitles of Core, cases shared in tests/fixtures/subtitle-news.json): Jellyfin says the title changed, the
/// player reads its tracks again and lists the file, nobody leaves the film. Heard while in a group only: alone, this
/// iPhone keeps no socket open to Jellyfin.
enum NewSubtitles {
    struct Change: Equatable, Sendable {
        /// The subtitle files that were not there, by their numbers now.
        var added: [MediaStream]
        /// The paths of those no longer there.
        var gone: [String]
    }

    /// What changed beside a title between two lists of Jellyfin, by path: a file added or deleted moves the number of
    /// every other track. Nil when nothing did, or when the video itself is another one (its own tracks are not as many).
    static func between(_ before: [MediaStream], _ now: [MediaStream]) -> Change? {
        func inside(_ streams: [MediaStream]) -> Int { streams.count(where: { $0.isExternal != true }) }
        func files(_ streams: [MediaStream]) -> [MediaStream] { streams.filter { $0.type == "Subtitle" && $0.isExternal == true && $0.path?.isEmpty == false } }
        guard !now.isEmpty, inside(before) == inside(now) else { return nil }
        let known = files(before).compactMap(\.path), listed = files(now).compactMap(\.path)
        let change = Change(added: files(now).filter { !known.contains($0.path ?? "") }, gone: known.filter { !listed.contains($0) })
        return change.added.isEmpty && change.gone.isEmpty ? nil : change
    }

    /// The number a track of `before` has `now`: a file by its path, a track of the video by its place in it; nil once
    /// gone (BesideSubtitles.IndexNow of Core).
    static func indexNow(_ before: [MediaStream], _ now: [MediaStream], _ index: Int) -> Int? {
        guard let track = before.first(where: { $0.index == index }) else { return nil }
        if track.isExternal == true { return now.first { $0.isExternal == true && $0.path == track.path }?.index }
        let place = before.count(where: { $0.isExternal != true && $0.index < index })
        let inside = now.filter { $0.isExternal != true }.sorted { $0.index < $1.index }
        return place < inside.count ? inside[place].index : nil
    }

    /// The file just added that shows by itself: the one this title, opened now, would start with (its series' choice,
    /// else the settings' languages), where nothing in that language shows yet. Never asked once the person chose a track
    /// themselves. `audio`: the number of the audio playing; `shown`: the language of the subtitles showing (nil: not said).
    static func byItself(_ source: MediaSource, added: [MediaStream], audio: Int?, showing: Bool, shown: String?,
                         memory: JSONValue?, subtitleOrder: String) -> MediaStream? {
        var file = source
        file.defaultSubtitleStreamIndex = nil
        // The audio playing is the one that counts, whatever the settings would choose; the video's own tracks first, as
        // everywhere else in Mira.
        file.mediaStreams = (source.mediaStreams ?? []).filter { $0.type != "Audio" || $0.index == audio }
            .sorted { ($0.isExternal == true ? 1 : 0, $0.index) < ($1.isExternal == true ? 1 : 0, $1.index) }
        let start = TrackChoice.choose(file, memory: memory, audioOrder: "", subtitleOrder: subtitleOrder).subtitle
        guard start >= 0, let found = added.first(where: { $0.index == start }) else { return nil }
        if showing, TrackChoice.key(shown) == nil || TrackChoice.same(shown, found.language) { return nil }
        return found
    }

    /// « New subtitles: French · SRT »; several by their names alone.
    static func said(_ added: [MediaStream]) -> String {
        let lines = TrackNames.lines(added.map { stream in
            var stream = stream
            stream.isExternal = false
            return stream
        })
        var names: [String] = []
        for line in lines where !names.contains(line.label) { names.append(line.label) }
        let text = lines.count == 1 ? [lines[0].label, lines[0].details].filter { !$0.isEmpty }.joined(separator: " · ") : names.joined(separator: ", ")
        return String(localized: "New subtitles: \(text)")
    }

    /// The same title or file, however its id is written.
    static func same(_ a: String, _ b: String?) -> Bool {
        func plain(_ id: String) -> String { id.replacingOccurrences(of: "-", with: "").lowercased() }
        return b.map { plain(a) == plain($0) } ?? false
    }

    /// The titles « LibraryChanged » of Jellyfin's socket says it read again.
    static func titles(_ message: [String: Any]) -> [String] { (message["Data"] as? [String: Any])?["ItemsUpdated"] as? [String] ?? [] }
}
