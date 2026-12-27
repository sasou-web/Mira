import Foundation

/// A passage of a title: Jellyfin's segment (MediaSegments), or one the file's chapters name. Times in seconds.
struct Passage: Sendable, Hashable {
    /// Jellyfin's segment type: Intro, Recap, Preview, Commercial, Outro, Unknown.
    let type: String
    let start: Double
    let end: Double
}

/// The title's timeline in Apple's player: the passages to skip, when the next episode comes. The rules of Mira web
/// (player/timeline.js) and of Windows and Mac (PlaybackMarkers in Core), with the cases of tests/fixtures/chapters.json.
enum Timeline {
    /// Seconds the next episode is offered before it starts by itself.
    static let countdown: Double = 10
    /// Kinds with a button over them; intros and recaps are skipped by themselves when Settings say so.
    static let skippableKinds = ["Intro", "Recap", "Preview", "Commercial"]
    static let autoSkipKinds = ["Intro", "Recap"]
    /// Shorter passages are noise; a chapter longer than the second is no opening, recap or preview, whatever its title.
    static let minPassage: Double = 3
    static let maxShortPassage: Double = 360
    /// A chapter named as the opening shorter than this, past the first quarter of the title, is not one (an eyecatch named « Opening »).
    static let minOpening: Double = 20

    /// The button over a passage, by its kind.
    static func skipLabel(_ type: String) -> String? {
        switch type {
        case "Intro": String(localized: "Skip intro")
        case "Recap": String(localized: "Skip recap")
        case "Preview": String(localized: "Skip preview")
        case "Commercial": String(localized: "Skip ad")
        default: nil
        }
    }

    /// The passages the bar draws thinner: what Mira can skip, and the end credits (as PlaybackMarkers.OnBar).
    static func onBar(_ passages: [Passage]) -> [Passage] {
        passages.filter { (skippableKinds + ["Outro"]).contains($0.type) && $0.end > $0.start }.sorted { $0.start < $1.start }
    }

    /// What the finger's tip says over such a passage: its name and where it ends (« Intro · until 2:35 »), the name
    /// alone when it runs to the end (« Credits »); nil outside any (as PlaybackMarkers.BarText).
    static func barText(_ passages: [Passage], at seconds: Double, end: Double) -> String? {
        guard let passage = passages.first(where: { seconds >= $0.start && seconds < $0.end }) else { return nil }
        let name = switch passage.type {
        case "Intro": String(localized: "Intro")
        case "Outro": String(localized: "Credits")
        case "Recap": String(localized: "Recap")
        case "Preview": String(localized: "Preview")
        default: String(localized: "Ad")
        }
        if end > 0 && passage.end >= end - 1 { return name }
        let total = Int(max(0, passage.end.isFinite ? passage.end : 0))
        let until = total >= 3600 ? String(format: "%d:%02d:%02d", total / 3600, total / 60 % 60, total % 60) : String(format: "%d:%02d", total / 60, total % 60)
        return String(localized: "\(name) · until \(until)")
    }

    /// A chapter without a real name: none, or its number only (« Chapter 3 », « 3 », « 00:12:30.000 »), as
    /// PlaybackMarkers.IsNumbered.
    static func isNumbered(_ title: String?) -> Bool {
        let text = (title ?? "").trimmingCharacters(in: .whitespaces)
        guard !text.isEmpty else { return true }
        return text.range(of: #"^(?:(?:chapter|chapitre|chap\.?|ch\.?)\s*)?[\d:.]+$"#, options: [.regularExpression, .caseInsensitive]) != nil
    }

    /// The passage that can be skipped at this point (until its last second), if any.
    static func skippable(_ passages: [Passage], at: Double) -> Passage? {
        passages.first { skippableKinds.contains($0.type) && at >= $0.start && at < $0.end - 1 }
    }

    /// Skipped by itself (intro, recap) when Settings say so, once: going back into it plays it. One of the same kind
    /// over a passage already skipped is that passage.
    static func skipsItself(_ passage: Passage?, autoSkip: Bool, skipped: Set<Passage>) -> Bool {
        guard let passage, autoSkip, autoSkipKinds.contains(passage.type) else { return false }
        return !skipped.contains { $0.type == passage.type && $0.start < passage.end && passage.start < $0.end }
    }

    /// Where the next episode is offered: from end credits that only credits or a preview follow, else over the last
    /// seconds, so that nothing of the end is cut.
    static func nextFrom(_ passages: [Passage], end: Double) -> Double {
        creditsFrom(passages, end: end) ?? end - countdown
    }

    static func creditsFrom(_ passages: [Passage], end: Double) -> Double? {
        passages.first { $0.type == "Outro" && endsPlayback(passages, $0, end: end) }?.start
    }

    /// When the next episode starts by itself: a countdown into such credits; nil when it waits for the end of the
    /// title (no such credits, too short), and for a title started in its credits (the person came back to them).
    static func nativeNextAt(_ passages: [Passage], end: Double, startedAt: Double = 0) -> Double? {
        guard let from = creditsFrom(passages, end: end), startedAt < from - 1, from + countdown < end - 1 else { return nil }
        return from + countdown
    }

    private static func endsPlayback(_ passages: [Passage], _ passage: Passage, end: Double) -> Bool {
        var last = passage.end
        for p in passages.sorted(by: { $0.start < $1.start })
        where p.start >= passage.start && p.start <= last + 2 && (p.type == "Outro" || p.type == "Preview") {
            last = max(last, p.end)
        }
        return end - last < 5
    }

    // MARK: Chapters

    // .NET's \b and \d know every alphabet and digit: so do these, with the joiners .NET's \b counts as letters.
    private static let word = "[\\p{L}\\p{Nd}\\p{Pc}\\u200C\\u200D]"
    private static let recap = "recap|recapitulatif|previously|precedemment|resume de l[^\\n]episode precedent"
    private static let preview = "preview|next episode|prochain episode|apercu|bande annonce|yokoku"
    // An opening by its name; « Intro » alone is weaker: many releases call the cold open « Intro » and the theme « OP ».
    private static let opening = "theme song|op\\p{Nd}{1,2}|opening (?:credits?|titles?|theme|song|sequence)|(?:theme|chanson|sequence|credits?|generique) d[^\\n]ouverture|generique (?:de )?debut"
    private static let introWord = "intro"
    // Words a story's own chapters carry too (« Ed Gets a Job », « Opening Night », « A Happy Ending »): they name a
    // passage only where a part of the title says nothing else, but for a number or a small word (« ED 2 », « The Ending
    // Theme », « Opening - Unravel »), or when « OP » and « ED » stand in capitals before the song's name (« OP Unravel »).
    private static let before = "^(?:(?:the|l|le|main|first|second|new|creditless|clean|\\p{Nd}{1,2}(?:st|nd|rd|th)?)[\\s.]+)*"
    private static let after = "(?:\\s?#?\\p{Nd}{1,2})?(?:\\s+(?:credits?|theme|song|titles?|sequence|animation|music|movie|video|version|logos?|part|tv|vf|vo|v?\\p{Nd}{1,2}))*$"
    private static let openingAlone = "opening|ouverture|op", endingAlone = "ending|ed", introductionAlone = "introduction"
    private static let parts = "[:|/()\\[\\]\"“”«»「」『』【】・~–—]|\\s-\\s"
    // The cold open, before the opening: part of the story, never skipped (« Avant-générique », « Pre-OP », « Prologue »).
    private static let coldOpen = "cold open|prologue|avant generique|(?:pre|before|avant)\\s*(?:l[^\\n]|le\\s+|the\\s+)?(?:opening|op|intro|generique)"
    // After the credits, or in the middle of them: a scene of its own, never a passage (« Post-Credits Scene », « Post-ED »).
    private static let afterCredits = "stinger|(?:post|after|mid|apres)\\s*(?:l[^\\n]|le\\s+|the\\s+)?(?:end\\s+)?(?:credits?|ending|outro|ed\\s?\\p{Nd}{0,2}|opening|op\\s?\\p{Nd}{0,2}|intro|generique)"
    private static let outro = "ending (?:theme|song|sequence)|outro|credits|end credits|ed\\p{Nd}{1,2}|generique (?:de )?fin"
    private static let generic = "generique"

    private static func plain(_ text: String) -> String {
        let marks = text.decomposedStringWithCanonicalMapping.unicodeScalars.filter { $0.properties.generalCategory != .nonspacingMark }
        return String(String.UnicodeScalarView(marks)).replacingOccurrences(of: "[_\\-’]", with: " ", options: .regularExpression).lowercased()
    }

    /// One of the words, not inside another word (a chapter title is short: compiled each time).
    private static func finds(_ alternatives: String, _ text: String) -> Bool {
        guard let expression = try? NSRegularExpression(pattern: "(?<!\(word))(?:\(alternatives))(?!\(word))") else { return false }
        return expression.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)) != nil
    }

    private static func matches(_ pattern: String, _ text: String) -> Bool {
        guard let expression = try? NSRegularExpression(pattern: pattern) else { return false }
        return expression.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)) != nil
    }

    private static func parts(of title: String) -> [String] {
        title.replacingOccurrences(of: parts, with: "\n", options: .regularExpression).components(separatedBy: "\n")
    }

    /// A part of the title (« Chapter 1: Opening », « Opening - Unravel ») that is one of the words and nothing of a story.
    private static func alone(_ words: String, _ title: String) -> Bool {
        parts(of: title).contains { matches("\(before)(?:\(words))\(after)", plain($0).trimmingCharacters(in: CharacterSet(charactersIn: " .,!?…"))) }
    }

    /// « OP » or « ED » in capitals before a song's name, unless the whole title is in capitals (« ED GETS A JOB »).
    private static func inCapitals(_ word: String, _ title: String) -> Bool {
        parts(of: title).contains { matches("^\\s*\(word)\\s(?!(?:[^\\p{Ll}]*\\p{Lu})[^\\p{Ll}]*$)", $0) }
    }

    private static func namesOpening(_ title: String, _ text: String) -> Bool {
        finds(opening, text) || alone(openingAlone, title) || inCapitals("OP", title)
    }

    /// The kind of passage a chapter title names; a bare « Générique » is the opening before the middle, the credits after.
    static func chapterKind(_ title: String?, start: Double = 0, duration: Double = 0) -> String? {
        guard let title, !title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return nil }
        let text = plain(title)
        if finds(recap, text) { return "Recap" }
        if finds(preview, text) { return "Preview" }
        if finds(coldOpen, text) || finds(afterCredits, text) { return nil }
        if namesOpening(title, text) || finds(introWord, text) || alone(introductionAlone, title) { return "Intro" }
        if finds(outro, text) || alone(endingAlone, title) || inCapitals("ED", title) { return "Outro" }
        if finds(generic, text) { return duration > 0 && start > duration / 2 ? "Outro" : "Intro" }
        return nil
    }

    private static func isColdOpen(_ title: String?) -> Bool {
        guard let title, !title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return false }
        return finds(coldOpen, plain(title))
    }

    /// « Intro » or « Introduction » without a word that names the opening itself.
    private static func isBareIntro(_ title: String?) -> Bool {
        guard let title, !title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return false }
        let text = plain(title)
        return (finds(introWord, text) || alone(introductionAlone, title)) && !namesOpening(title, text) && !finds(generic, text)
    }

    /// A chapter with an end: its passage when it names one, and whether it is the cold open.
    private struct ReadChapter {
        let start: Double
        let end: Double
        let kind: String?
        let cold: Bool
    }

    /// The chapters with an end, their kind and whether they are the cold open: a title that says so (« Avant-générique »,
    /// « Pre-OP », « Prologue »), or an « Intro » that a chapter named as the opening follows (« Intro », « OP », « Part A »:
    /// the cold open, then the theme). A lone « Intro » stays the opening. As PlaybackMarkers of Core.
    private static func readChapters(_ chapters: [Chapter]?, totalTicks: Int64?) -> [ReadChapter] {
        let ordered = (chapters ?? []).compactMap { c in c.startPositionTicks.flatMap { $0 >= 0 ? (c, $0) : nil } }.sorted { $0.1 < $1.1 }
        // Without the title's length, the last chapter has no end.
        let duration = totalTicks.map(seconds) ?? 0
        var kinds: [(start: Double, end: Double, kind: String?, name: String?)] = []
        for (i, (chapter, startTicks)) in ordered.enumerated() {
            let start = seconds(startTicks)
            guard let endTicks = i + 1 < ordered.count ? ordered[i + 1].1 : totalTicks else { continue }
            let end = seconds(endTicks)
            guard end - start >= minPassage else { continue }
            var kind = chapterKind(chapter.name, start: start, duration: duration)
            if let k = kind, k != "Outro", end - start > maxShortPassage { kind = nil }
            if kind == "Intro", end - start < minOpening, duration > 0, start > duration / 4 { kind = nil }
            kinds.append((start, end, kind, chapter.name))
        }
        return kinds.enumerated().map { i, c in
            let openingFollows = kinds[(i + 1)...].contains { $0.kind == "Intro" && !isBareIntro($0.name) }
            let cold = isColdOpen(c.name) || (c.kind == "Intro" && isBareIntro(c.name) && openingFollows)
            return ReadChapter(start: c.start, end: c.end, kind: c.kind, cold: cold)
        }
    }

    /// Jellyfin's chapters as passages, without the cold open.
    static func chapterPassages(_ chapters: [Chapter]?, totalTicks: Int64?) -> [Passage] {
        readChapters(chapters, totalTicks: totalTicks).compactMap { c in
            guard let kind = c.kind, !c.cold else { return nil }
            return Passage(type: kind, start: c.start, end: c.end)
        }
    }

    /// The passages of a title: Jellyfin's segments, then the chapters' (`withChapters`). One exception: a server opening
    /// that is the chapters' cold open while they name the opening elsewhere (a segment provider that reads chapter names
    /// takes « Intro » for the opening): the chapters' opening replaces it.
    static func passages(_ server: [Passage], chapters: [Chapter]?, totalTicks: Int64?) -> [Passage] {
        let marks = readChapters(chapters, totalTicks: totalTicks)
        let openings = marks.filter { $0.kind == "Intro" && !$0.cold }
        let cold = marks.filter(\.cold)
        func overlap(_ a: Double, _ b: Double, _ c: Double, _ d: Double) -> Double { max(0, min(b, d) - max(a, c)) }
        let kept = openings.isEmpty ? server : server.filter { s in
            s.type != "Intro"
                || openings.contains { overlap(s.start, s.end, $0.start, $0.end) > 0 }
                || !cold.contains { overlap(s.start, s.end, $0.start, $0.end) >= 0.8 * (s.end - s.start) }
        }
        return withChapters(kept, chapterPassages(chapters, totalTicks: totalTicks))
    }

    /// Jellyfin's segments are authoritative, those of 3 s or more: a chapter's passage only fills a kind and a time
    /// they leave empty.
    static func withChapters(_ server: [Passage], _ fromChapters: [Passage]) -> [Passage] {
        let kept = server.filter { $0.start >= 0 && $0.end - $0.start >= minPassage }
        let filled = fromChapters.filter { c in kept.allSatisfy { $0.type != c.type && (c.end <= $0.start || c.start >= $0.end) } }
        return (kept + filled).sorted { $0.start < $1.start }
    }

    static func seconds(_ ticks: Int64) -> Double { Double(ticks) / Double(ItemText.ticksPerSecond) }
}

struct MediaSegment: Codable, Sendable {
    var type: String?
    var startTicks: Int64?
    var endTicks: Int64?
}

private struct MediaSegments: Codable, Sendable {
    var items: [MediaSegment]?
}

extension JellyfinClient {
    /// The title's passages marked by Jellyfin (10.10 and later; none before, or when nothing marked them).
    func passages(_ itemId: String) async -> [Passage] {
        guard let list = try? await get("MediaSegments/\(itemId)", [:], as: MediaSegments.self) else { return [] }
        return (list.items ?? []).compactMap { s in
            guard let type = s.type, let start = s.startTicks, let end = s.endTicks else { return nil }
            return Passage(type: type, start: Timeline.seconds(start), end: Timeline.seconds(end))
        }
    }
}
