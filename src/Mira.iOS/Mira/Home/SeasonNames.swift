import Foundation

/// The name of a season's pill from the name Jellyfin gives it, as Windows and the Mac (EpisodePages.Named of Core,
/// ogsas 2026-11-19): its own name (« Bakemonogatari »), else Mira's « Saison N » when it says nothing but the season
/// (« Season 2 », « L'attaque des Titans saison 2 »); its own season and a part = Mira's « Saison N » too; another season's part, or the final season, in Mira's words.
/// Cases of tests/fixtures/season-names.json.
enum SeasonNames {
    private static let word = "(?:season|saison|staffel|temporada|stagione|seizoen)"
    private static let before = "(?:^|[\\s\\-–—:·,(])"

    /// The pill of season `season` named `name` by Jellyfin, alone (see `labels` for a whole series).
    static func label(_ season: Int, _ name: String?, series: String? = nil, french: Bool = EpisodeShelf.french) -> String {
        own(season, name, series: series, french: french) ?? (french ? "Saison \(season)" : "Season \(season)")
    }

    /// The pill of each numbered season of a series, decided for the whole series (EpisodePages.Labels of Core): a
    /// season's own name only when every season has one; some named and others not (Haikyu!! on the Dell, 2026-12-10)
    /// = « Season N » everywhere, numbers and titles never mixed in one row; Mira's own words (« Final Season ») stay.
    /// `seasons`: every season of the row, TheTVDB's absent ones included with the name Jellyfin gives their episodes
    /// (Monogatari's 15 to 18 named: names kept; Bleach's 1 to 16 numbered: numbers). Cases « series » of season-names.json.
    static func labels(_ seasons: [(Int, String?)], series: String?, french: Bool = EpisodeShelf.french) -> [Int: String] {
        var order: [Int] = []
        for (season, _) in seasons where !order.contains(season) { order.append(season) }
        let own: [(season: Int, label: String?, free: Bool)] = order.map { season in
            let named = seasons.first { $0.0 == season && !($0.1 ?? "").trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }?.1
            let found = kind(season, named, series: series, french: french)
            return (season, found.label, found.free)
        }
        let mixed = own.contains { $0.free } && own.contains { $0.label == nil }
        var labels: [Int: String] = [:]
        for x in own { labels[x.season] = (mixed && x.free ? nil : x.label) ?? (french ? "Saison \(x.season)" : "Season \(x.season)") }
        return labels
    }

    /// `episodes` with the name of their season item (by seasonId, a « Season » with a name), else as they are (Core's
    /// EpisodePages.NamedBySeason): a virtual episode keeps « Season 17 » when its season was named afterwards.
    static func bySeason(_ episodes: [Item], seasons: [Item]) -> [Item] {
        var names: [String: String] = [:]
        for season in seasons where season.type == "Season" {
            if let name = season.name, !name.trimmingCharacters(in: .whitespaces).isEmpty { names[season.id.lowercased()] = name }
        }
        return episodes.map { episode in
            guard let id = episode.seasonId?.lowercased(), let name = names[id] else { return episode }
            var named = episode
            named.seasonName = name
            return named
        }
    }

    /// Its own name, or nil for Mira's « Saison N ».
    static func own(_ season: Int, _ name: String?, series: String? = nil, french: Bool) -> String? {
        kind(season, name, series: series, french: french).label
    }

    /// Its own name, or nil; `free`: Jellyfin's own words, not Mira's.
    private static func kind(_ season: Int, _ name: String?, series: String?, french: Bool) -> (label: String?, free: Bool) {
        guard var name = name?.trimmingCharacters(in: .whitespacesAndNewlines), !name.isEmpty else { return (nil, false) }
        // A title and its year (AniDB's entry for each season: « The Apothecary Diaries (2026) ») or the series' own
        // name says nothing of the season.
        if groups("\\s*\\((?:19|20)\\d\\d\\)$", name, ignoringCase: false) != nil { return (nil, false) }
        if let series, flat(name).caseInsensitiveCompare(flat(series)) == .orderedSame { return (nil, false) }
        // The series' name before or after the season's (« JoJo's Bizarre Adventure: Stardust Crusaders »): the season's alone.
        name = withoutSeries(name, series)
        let number = String(season)
        if let part = groups(before + word + "\\s*0*(\\d+)\\s*[\\-–—:·,]?\\s*(?:part|partie|teil|parte|cour)\\s*0*(\\d+)\\s*\\)?$", name), !part.isEmpty {
            // Its own season and a part names where the name came from, not what the season holds (both parts of
            // Attack on Titan's season 3 on the Dell): Mira's « Saison N ». Another season's part, in Mira's words.
            if part[0] == number { return (nil, false) }
            return (french ? "Saison \(part[0]) · partie \(part[1])" : "Season \(part[0]) · part \(part[1])", false)
        }
        if groups(before + "(?:" + word + "\\s+finale?|(?:the\\s+)?final\\s+season|la\\s+saison\\s+finale|finale)\\s*\\)?$", name) != nil {
            return (french ? "Saison finale" : "Final Season", false)
        }
        if let ending = groups(before + word + "\\s*0*(\\d+)\\s*\\)?$", name), ending[0] == number { return (nil, false) }
        if let bare = groups("^\\p{L}+(?:\\s\\p{L}+)?\\s*0*(\\d+)$", name, ignoringCase: false), bare[0] == number { return (nil, false) }
        return (name, true)
    }

    /// Trimmed, with ’ as '.
    private static func flat(_ text: String) -> String {
        text.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: "’", with: "'")
    }

    /// `name` without the series' name and its colon or dash before or after it; itself when it has neither.
    private static func withoutSeries(_ name: String, _ series: String?) -> String {
        guard let series = series.map(flat), !series.isEmpty else { return name }
        let escaped = NSRegularExpression.escapedPattern(for: series)
        let text = flat(name)
        if let rest = groups("^" + escaped + "\\s*[:\\-–—]\\s*(.+)$", text), let first = rest.first, !first.isEmpty {
            return String(name.suffix(first.count)).trimmingCharacters(in: .whitespacesAndNewlines)
        }
        if let rest = groups("^(.+?)\\s*[:\\-–—]\\s*" + escaped + "$", text), let first = rest.first, !first.isEmpty {
            return String(name.prefix(first.count)).trimmingCharacters(in: .whitespacesAndNewlines)
        }
        return name
    }

    /// The captured groups of `pattern` in `text`, or nil when it does not match.
    private static func groups(_ pattern: String, _ text: String, ignoringCase: Bool = true) -> [String]? {
        guard let expression = try? NSRegularExpression(pattern: pattern, options: ignoringCase ? [.caseInsensitive] : []),
              let match = expression.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)) else { return nil }
        return (1..<match.numberOfRanges).map { index in Range(match.range(at: index), in: text).map { String(text[$0]) } ?? "" }
    }
}
