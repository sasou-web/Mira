import Foundation

/// « Surprise me »: any length, or titles under two hours (a series always fits: its episodes are short).
enum SurpriseLength: String, Sendable, Hashable, CaseIterable, Identifiable {
    case any, short
    var id: String { rawValue }
}

/// A drawn title and the line that says why it was offered (« Animation, like most of what you watch »).
struct SurpriseDraw: Sendable, Hashable {
    let title: DiscoverTitle
    let why: String
}

/// « Surprise me » on « Discover », Core's Surprise ported (cases checked by MiraTests): one title drawn among what the
/// page read, out, with a backdrop and a summary, not in the library and not refused (« Not my kind », kept on Jellyfin
/// for the account under `preference`). Nothing more is asked of TMDB to draw: only the drawn title's page.
enum Surprise {
    static let preference = "mira.notmykind"
    static let maxRefused = 500, earlier = 4, tries = 6
    static let shortMinutes = 120

    private static func words(_ fr: String, _ en: String) -> String { Discovery.words(fr, en) }

    /// What can be drawn for a tab: each title once, with the first reason the page gave it.
    static func pool(_ page: DiscoverPage, kind: DiscoverKind, refused: Set<Int>, today: String, length: SurpriseLength = .any) -> [SurpriseDraw] {
        var pool: [SurpriseDraw] = []
        var seen = Set<Int>()
        func add(_ title: DiscoverTitle, _ why: String) {
            guard Magazine.matches(title, kind), !title.coming(today), title.backdrop != nil, !(title.overview ?? "").isEmpty else { return }
            // Under 2 hr: films only, never a series (Dell, 2026-12-11: 15 seasons drawn under « Under 2 hr »).
            if length == .short, title.show { return }
            guard !page.owned.contains(title.key), !refused.contains(title.key), seen.insert(title.key).inserted else { return }
            pool.append(SurpriseDraw(title: title, why: Self.why(page, title, why)))
        }
        for pick in page.picks { add(pick.title, pick.why) }
        for row in page.rows where row.reason != .coming {
            let why: String
            switch row.reason {
            case .person: why = row.person.map(Magazine.by) ?? row.why
            case .because, .collection: why = row.title
            default: why = row.why
            }
            for title in row.titles { add(title, why) }
        }
        for title in page.trending { add(title, Magazine.trendingWhy) }
        for mood in page.moods { for title in mood.titles { add(title, mood.name) } }
        return pool
    }

    /// One title, the better rated more often; never one of `recent` (the title shown, the earlier draws) while another is left.
    static func draw<G: RandomNumberGenerator>(_ pool: [SurpriseDraw], recent: [Int], using random: inout G) -> SurpriseDraw? {
        var left = pool.filter { !recent.contains($0.title.key) }
        if left.isEmpty { left = pool.filter { recent.isEmpty || $0.title.key != recent.last } }
        guard !left.isEmpty else { return nil }
        let weights = left.map { max(1, $0.title.rating) * log10(Double(max(10, $0.title.votes))) }
        var roll = Double.random(in: 0..<weights.reduce(0, +), using: &random)
        for (index, weight) in weights.enumerated() {
            roll -= weight
            if roll < 0 { return left[index] }
        }
        return left.last
    }

    /// Whether a drawn title's page fits the length asked: under 2 hr, a film whose length TMDB does not know fits, a series never.
    static func fits(_ detail: DiscoverDetail?, _ length: SurpriseLength) -> Bool {
        guard length == .short, let detail else { return true }
        if detail.title.show { return false }
        guard let runtime = detail.runtime else { return true }
        return runtime <= shortMinutes
    }

    /// The posters on the wall while a title is drawn: under 2 hr, only films « Under 100 minutes » holds when the pool has
    /// some (The Godfather Part II went by under « Under 2 hr » on the Dell, 2026-12-11), else the whole pool.
    static func reel(_ pool: [SurpriseDraw], _ page: DiscoverPage, _ length: SurpriseLength) -> [SurpriseDraw] {
        guard length == .short else { return pool }
        let known = knownShort(page)
        let kept = pool.filter { known.contains($0.title.key) }
        return kept.isEmpty ? pool : kept
    }

    /// The films the page knows to be short, without reading their own page (« Under 100 minutes »).
    static func knownShort(_ page: DiscoverPage) -> Set<Int> {
        Set(page.moods.filter { $0.id == "short" }.flatMap(\.titles).map(\.key))
    }

    /// The earlier draws after a new one: the newest last, `earlier` at most, each once.
    static func remember(_ earlier: [SurpriseDraw], _ shown: SurpriseDraw) -> [SurpriseDraw] {
        Array((earlier.filter { $0.title.key != shown.title.key } + [shown]).suffix(Self.earlier))
    }

    // MARK: Refusals kept on Jellyfin

    static func read(_ value: JSONValue?) -> [Int] {
        var node = value
        if case let .string(text)? = value { node = JSONValue.parse(text) }
        guard case let .array(list)? = node else { return [] }
        var keys: [Int] = []
        for case let .number(number) in list where number.rounded() == number && number != 0 && abs(number) < 1e9 {
            let key = Int(number)
            if !keys.contains(key) { keys.append(key) }
        }
        return keys
    }

    static func refuse(_ refused: [Int], _ key: Int) -> String { write(refused.filter { $0 != key } + [key]) }
    static func forgive(_ refused: [Int], _ key: Int) -> String { write(refused.filter { $0 != key }) }
    private static func write(_ keys: [Int]) -> String { "[" + keys.suffix(maxRefused).map(String.init).joined(separator: ",") + "]" }

    // MARK: Words

    static func why(_ page: DiscoverPage, _ title: DiscoverTitle, _ reason: String) -> String {
        guard let name = page.genreName, let id = page.genreId, title.genres.contains(id) else { return reason }
        return words("\(name), comme la plupart de ce que tu regardes", "\(name), like most of what you watch")
    }

    static var button: String { words("Surprends-moi", "Surprise me") }
    static var kicker: String { words("TA SURPRISE", "YOUR SURPRISE") }
    static var picking: String { words("On t’en choisit un…", "Picking one for you…") }
    static func among(_ count: Int, _ kind: DiscoverKind) -> String {
        let what: String
        switch kind {
        case .movies: what = Magazine.count(count, "film", "films", "film", "films")
        case .shows: what = Magazine.count(count, "série", "séries", "show", "shows")
        case .anime: what = Magazine.count(count, "anime", "anime", "anime", "anime")
        case .all: what = Magazine.count(count, "titre", "titres", "title", "titles")
        }
        return words("Parmi \(what) que tu n’as pas, proches de ce que tu regardes", "Among \(what) you don’t have, close to what you watch")
    }
    static func kind(_ kind: DiscoverKind) -> String { kind == .all ? words("Tout", "Anything") : Magazine.kind(kind) }
    static func length(_ length: SurpriseLength) -> String { length == .any ? words("Toute durée", "Any length") : words("Moins de 2 h", "Under 2 hr") }
    static var another: String { words("Un autre", "Another one") }
    static var notMyKind: String { words("Pas mon genre", "Not my kind") }
    static var earlierDraws: String { words("Tirés avant", "Earlier draws") }
    /// « Shows » with « Under 2 hr » is always empty (never a series under two hours): said as such, as Surprise.cs.
    static func nothing(_ kind: DiscoverKind, _ length: SurpriseLength) -> (title: String, text: String) {
        if kind == .shows, length == .short {
            return (words("Aucune série en moins de 2 h", "No series under 2 hr"),
                    words("« Moins de 2 h » ne tire que des films : enlève-le pour tirer une série.", "“Under 2 hr” only draws films: take it off to draw a series."))
        }
        return (words("Plus rien à tirer", "Nothing left to draw"),
                words("Essaie un autre filtre, ou reviens la semaine prochaine : Découvrir aura changé.", "Try another filter, or come back next week: Discover will have changed."))
    }
    static func refused(_ name: String) -> String { words("\(name) ne sera plus proposé sur ce compte", "\(name) won’t be offered to this account again") }
    static var undo: String { words("Annuler", "Undo") }
}

extension JellyfinClient {
    /// The titles this account said « Not my kind » to.
    func notMyKind() async throws -> [Int] {
        Surprise.read(try await choices().object?["CustomPrefs"]?.object?[Surprise.preference])
    }

    /// A title refused, or taken back by « Undo »; Mira's other preferences read just before and sent back whole.
    @discardableResult
    func setNotMyKind(_ key: Int, refused: Bool) async throws -> [Int] {
        var preferences = try await choices().object ?? [:]
        var custom = preferences["CustomPrefs"]?.object ?? [:]
        let kept = Surprise.read(custom[Surprise.preference])
        let text = refused ? Surprise.refuse(kept, key) : Surprise.forgive(kept, key)
        custom[Surprise.preference] = .string(text)
        preferences["CustomPrefs"] = .object(custom)
        try await saveChoices(.object(preferences))
        return Surprise.read(.string(text))
    }
}
