import Foundation

/// One genre as shown: its label in the iPhone's language, and every name Jellyfin gives it (« Comédie|Comedy », the value of
/// `BrowseQuery.genre`: Jellyfin reads `genres=` split on « | »).
struct GenreGroup: Hashable, Sendable {
    let label: String
    let value: String
}

/// Jellyfin keeps a genre under each name its metadata gave it: a library fed in French and in English listed « Comédie »
/// beside « Comedy », each hiding the titles of the other. Core's `GenreGroups` (Windows and Mac), the same names.
enum GenreGroups {
    // French and English names of the genres TMDb, TVDb and AniDB give, by a key without case, accents, spaces or « & ».
    private static let pairs: [(french: String, english: String)] = [
        ("Action", "Action"), ("Aventure", "Adventure"), ("Action & Aventure", "Action & Adventure"), ("Animation", "Animation"),
        ("Comédie", "Comedy"), ("Crime", "Crime"), ("Documentaire", "Documentary"), ("Drame", "Drama"), ("Familial", "Family"),
        ("Fantastique", "Fantasy"), ("Histoire", "History"), ("Horreur", "Horror"), ("Musique", "Music"), ("Mystère", "Mystery"),
        ("Romance", "Romance"), ("Science-Fiction", "Science Fiction"), ("Science-Fiction & Fantastique", "Sci-Fi & Fantasy"),
        ("Téléfilm", "TV Movie"), ("Thriller", "Thriller"), ("Guerre", "War"), ("Guerre & Politique", "War & Politics"),
        ("Western", "Western"), ("Enfants", "Kids"), ("Feuilleton", "Soap"), ("Téléréalité", "Reality"), ("Talk-show", "Talk"),
        ("Actualités", "News"), ("Biographie", "Biography"), ("Sport", "Sport"), ("Comédie musicale", "Musical"),
    ]
    private static let pairOf: [String: Int] = pairs.enumerated().reduce(into: [:]) { found, pair in
        for name in [pair.element.french, pair.element.english] where found[key(name)] == nil { found[key(name)] = pair.offset }
    }
    // Other sources' names of a same genre (TheTVDB « Children », AniList « Sports », « Reality-TV », Allociné).
    private static let others = ["scifi": "sciencefiction", "children": "kids", "sports": "sport", "realitytv": "reality", "epouvantehorreur": "horreur"]

    /// The same genre whatever its spelling: « Sci-Fi », « science fiction » and « Science-Fiction » meet.
    static func key(_ genre: String) -> String {
        let words = " \(genre.lowercased().replacingOccurrences(of: "&", with: " ")) "
            .replacingOccurrences(of: " and ", with: " ").replacingOccurrences(of: " et ", with: " ")
        let plain = String(words.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: Locale(identifier: "en_US_POSIX")).filter { $0.isLetter || $0.isNumber })
        return others[plain] ?? plain
    }

    /// The names of Jellyfin's filters, one line per genre, by label.
    static func groups(_ names: [String], french: Bool = RemoteLines.french) -> [GenreGroup] {
        var found: [String: Set<String>] = [:]
        for name in names.map({ $0.trimmingCharacters(in: .whitespacesAndNewlines) }) where !name.isEmpty { found[identity(name), default: []].insert(name) }
        return found.map { group($0.key, $0.value, french: french) }.sorted { $0.label.localizedCaseInsensitiveCompare($1.label) == .orderedAscending }
    }

    /// The group of a genre among those known (opened from a title's page): all its names, or itself alone.
    static func of(_ genre: String, _ known: [String], french: Bool = RemoteLines.french) -> GenreGroup {
        let names = (genre.split(separator: "|").map(String.init) + known).map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
        let id = identity(names.first ?? genre)
        return group(id, Set(names.filter { identity($0) == id }), french: french)
    }

    private static func identity(_ genre: String) -> String { pairOf[key(genre)].map { "#\($0)" } ?? key(genre) }

    private static func group(_ id: String, _ names: Set<String>, french: Bool) -> GenreGroup {
        // In the order of their letters' numbers, as Core: the same value on every device.
        let all = names.sorted { $0.unicodeScalars.lexicographicallyPrecedes($1.unicodeScalars) }
        let label = Int(id.dropFirst()).flatMap { id.hasPrefix("#") ? pairs[$0] : nil }.map { french ? $0.french : $0.english }
        return GenreGroup(label: label ?? all.first ?? "", value: all.joined(separator: "|"))
    }
}
