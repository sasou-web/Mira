import Foundation

// « Anime lists »: AniList and MyAnimeList, kept by Mira's extension on the Jellyfin server (/Mira/lists). This iPhone never
// talks to either site: it opens the site's own approval page and hands what comes back to the server at once. Here, what
// the extension answers and the rules of an entry changed by hand, those of Core (AnimeLists/), ported with their cases
// (tests/fixtures/anime-lists.json).

/// The two sites Mira can keep a list on, by the names the extension and the apps exchange.
enum AnimeSites {
    static let aniList = "anilist", mal = "mal"
    static func known(_ site: String) -> Bool { site == aniList || site == mal }
    static func name(_ site: String) -> String { site == mal ? "MyAnimeList" : "AniList" }
    /// The page of an anime on the site.
    static func page(_ site: String, _ id: Int) -> URL { URL(string: (site == mal ? "https://myanimelist.net/anime/" : "https://anilist.co/anime/") + String(id))! }
    /// Someone's list on the site.
    static func list(_ site: String, _ name: String) -> URL? {
        guard let escaped = name.addingPercentEncoding(withAllowedCharacters: .alphanumerics.union(CharacterSet(charactersIn: "-_.~"))), !escaped.isEmpty else { return nil }
        return URL(string: site == mal ? "https://myanimelist.net/animelist/" + escaped : "https://anilist.co/user/" + escaped + "/animelist")
    }
    /// Where a sign-in is approved: only ever the site's own address.
    static func approval(_ site: String, _ address: String) -> URL? {
        guard let url = URL(string: address), url.scheme == "https", url.host()?.lowercased() == (site == mal ? "myanimelist.net" : "anilist.co") else { return nil }
        return url
    }
}

/// Where an anime is on a list, in AniList's words for both sites.
enum AnimeStatus: String, Codable, Sendable, CaseIterable, Identifiable {
    case planning = "Planning", watching = "Watching", completed = "Completed", paused = "Paused", dropped = "Dropped"
    var id: String { rawValue }
}

/// Why a site does not work for an account: its key ended, it does not answer, it refuses Mira's Client ID.
enum AnimeProblem: String, Codable, Sendable { case works = "None", signIn = "SignIn", down = "Down", refused = "Refused" }

/// An anime as a site describes it, the few things Mira shows.
struct AnimeTitle: Codable, Sendable, Hashable, Identifiable {
    let site: String
    let id: Int
    let name: String
    var romaji: String?
    var format: String?
    var year: Int?
    var episodes: Int?
    var cover: String?
    var rating: Double?
    var minutes: Int?
    /// Its number on the other site, when known.
    var other: Int?

    /// The ids a change goes to: this site's, and the other one's when known (the extension finds it otherwise).
    var ids: (aniList: Int?, mal: Int?) { site == AnimeSites.mal ? (other, id) : (id, other) }
}

/// An anime as it is on someone's list. `score`: out of 100 whatever the site, 0 for none.
struct AnimeEntry: Codable, Sendable, Hashable {
    var status: AnimeStatus
    var progress: Int
    var score = 0
    var again = false
    var updated: String?

    init(status: AnimeStatus, progress: Int, score: Int = 0, again: Bool = false, updated: String? = nil) {
        self.status = status
        self.progress = progress
        self.score = score
        self.again = again
        self.updated = updated
    }

    init(from decoder: Decoder) throws {
        let box = try decoder.container(keyedBy: CodingKeys.self)
        status = try box.decode(AnimeStatus.self, forKey: .status)
        progress = try box.decode(Int.self, forKey: .progress)
        score = try box.decodeIfPresent(Int.self, forKey: .score) ?? 0
        again = try box.decodeIfPresent(Bool.self, forKey: .again) ?? false
        updated = try box.decodeIfPresent(String.self, forKey: .updated)
    }
}

/// A site as Settings → Anime lists shows it. `offered`: this server can connect it. `waiting`: episodes finished, not yet ticked there.
struct AnimeSiteState: Codable, Sendable, Hashable, Identifiable {
    let site: String
    var offered: Bool
    var connected: Bool
    var name: String?
    var format: String?
    var problem: AnimeProblem
    var since: String?
    var waiting: Int
    var watching: Int
    var planning: Int
    var completed: Int
    var synced: String?
    var ends: String?
    var id: String { site }
}

struct AnimeChoices: Codable, Sendable, Hashable {
    var tick: Bool
    var `private`: Bool
    var discover: Bool
    var follows: String?
}

/// What Mira wrote lately: one line a title, both sites together. `kind`: « tick », « add », « edit », « move ».
struct AnimeSent: Codable, Sendable, Hashable, Identifiable {
    let id: String
    let at: String
    let kind: String
    let name: String
    let from: Int
    let to: Int
    let sites: [String]
    let status: AnimeStatus
    var undone: Bool
}

/// A season Mira could not tell the anime of: nothing is ticked until someone chooses.
struct AnimeUnsure: Codable, Sendable, Hashable, Identifiable {
    let key: String
    let itemId: String
    let name: String
    var season: Int?
    let episode: Int
    var said: Bool
    var id: String { key }
}

/// Everything Settings → Anime lists shows for the account signed in.
struct AnimeState: Codable, Sendable, Hashable {
    var sites: [AnimeSiteState]
    var choices: AnimeChoices
    var sent: [AnimeSent]
    var unsure: [AnimeUnsure]
    /// Both lists connected, and not said yet: how many anime differ from one to the other.
    var differ: Int?
    /// The first episode ever ticked, not said yet.
    var first: AnimeSent?
    var admin: Bool
    var ownClient: Bool

    var connected: [AnimeSiteState] { sites.filter(\.connected) }
    /// The list Discover and the titles' pages read.
    var followed: AnimeSiteState? { connected.first { $0.site == choices.follows } ?? connected.first }
    /// A list asks something of the person: sign in again, or it turned Mira away.
    var asks: Bool { connected.contains { $0.problem == .signIn || $0.problem == .refused } }
}

/// A title of « My list ». In the library: `itemId` (the film or the series), `playId` what plays next. Not in it: TMDB's id
/// when the server knows it, for its page in Discover and « Get ».
struct AnimeCard: Codable, Sendable, Hashable, Identifiable {
    let title: AnimeTitle
    var entry: AnimeEntry?
    var itemId: String?
    var playId: String?
    var season: Int?
    var episode: Int?
    var tmdb: Int?
    var tmdbShow: Bool
    var id: Int { title.id }

    /// How much of it was watched, from 0 to 1; 0 when its length is not known.
    var share: Double {
        guard let all = title.episodes, all > 0, let entry, entry.progress > 0 else { return 0 }
        return min(1, Double(entry.progress) / Double(all))
    }
    /// A title the library lacks, as Discover opens and gets its own: found by its name, then its romaji one.
    var discovered: DiscoverTitle {
        DiscoverTitle(id: tmdb ?? 0, name: title.name, originalName: title.romaji, release: title.year.map { String(format: "%04d-01-01", $0) }, overview: nil, poster: nil, backdrop: nil,
                      rating: title.rating ?? 0, votes: 0, popularity: 0, genres: [16], language: "ja", show: tmdbShow || tmdb == nil && title.episodes != 1)
    }
}

/// « My list » in Discover, arranged by what to do with each title, by the server.
struct AnimePage: Codable, Sendable, Hashable {
    let site: String
    let name: String
    var format: String?
    var ready: [AnimeCard]
    var toGet: [AnimeCard]
    var next: [AnimeCard]
    var finished: [AnimeCard]
    var watching: Int
    var planning: Int
    var completed: Int
    var synced: String?
    var problem: AnimeProblem

    var empty: Bool { watching + planning + completed == 0 && ready.isEmpty && toGet.isEmpty && next.isEmpty && finished.isEmpty }
}

struct AnimeOnSite: Codable, Sendable, Hashable {
    let site: String
    let title: AnimeTitle
    var entry: AnimeEntry?
    var format: String?
    var problem: AnimeProblem
}

/// What « My list » says on a title's page. `state`: « linked », « unsure » or « none » (not an anime: no line).
struct AnimeOnTitle: Codable, Sendable, Hashable {
    let state: String
    var key: String?
    var season: Int?
    var sites: [AnimeOnSite]?
    var follows: String?
    /// Linked by hand.
    var chosen: Bool
    /// What Mira ticked there for this season, still in place.
    var ticked: Int

    var main: AnimeOnSite? { sites?.first { $0.site == follows } ?? sites?.first }
    /// Another list that says something else.
    var different: AnimeOnSite? {
        guard let main else { return nil }
        return sites?.first { $0.site != main.site && $0.problem == .works && ($0.entry?.progress != main.entry?.progress || $0.entry?.status != main.entry?.status) }
    }
    /// Its page has a line: linked, in doubt, or « not linked » by hand.
    var shown: Bool { state == "unsure" || state == "none" && chosen || state == "linked" && main != nil }
}

/// What a title's page, or a season Mira could not tell, asks the lists about.
struct AnimeAsk: Sendable, Hashable, Identifiable {
    let itemId: String
    let name: String
    var season: Int?
    let episode: Int
    var id: String { "\(itemId)|\(season ?? -1)|\(episode)" }
}

/// The address a site sends the sign-in back to (« mira://anilist#access_token=… », « mira://mal?code=…&state=… »), handed
/// at once to the extension, never kept nor written anywhere.
struct AnimeReturn: Sendable, Equatable {
    let site: String
    var token: String?
    var seconds: Int?
    var code: String?
    var state: String?
    var refused = false

    static func read(_ link: String) -> AnimeReturn? {
        guard let parts = URLComponents(string: link.trimmingCharacters(in: .whitespacesAndNewlines)), parts.scheme?.lowercased() == "mira",
              let site = parts.host?.lowercased(), AnimeSites.known(site) else { return nil }
        var values: [String: String] = [:]
        for pair in "\(parts.percentEncodedQuery ?? "")&\(parts.percentEncodedFragment ?? "")".split(separator: "&") {
            guard let equal = pair.firstIndex(of: "="), equal > pair.startIndex else { continue }
            let name = String(pair[..<equal]), value = pair[pair.index(after: equal)...].replacingOccurrences(of: "+", with: " ")
            if values[name] == nil { values[name] = value.removingPercentEncoding ?? value }
        }
        func value(_ name: String, _ most: Int) -> String? { values[name].flatMap { !$0.isEmpty && $0.count <= most ? $0 : nil } }
        let seconds = value("expires_in", 12).flatMap { $0.allSatisfy(\.isNumber) ? Int($0) : nil }
        let read = AnimeReturn(site: site, token: site == AnimeSites.aniList ? value("access_token", 8192) : nil, seconds: seconds,
                               code: site == AnimeSites.mal ? value("code", 4096) : nil, state: value("state", 200), refused: values["error"] != nil)
        return read.token == nil && read.code == nil && !read.refused ? nil : read
    }
}

// MARK: The rules of an entry changed by hand

enum AnimeRules {
    /// An entry someone changed, made consistent: Completed has every episode, and the last episode makes it Completed.
    static func edit(_ now: AnimeEntry?, status: AnimeStatus? = nil, progress: Int? = nil, score: Int? = nil, episodes: Int?) -> AnimeEntry {
        var next = now ?? AnimeEntry(status: .planning, progress: 0)
        let all = episodes.flatMap { $0 > 0 ? $0 : nil }
        if let score { next.score = min(100, max(0, score)) }
        if let progress {
            let p = max(0, all.map { min(progress, $0) } ?? progress)
            next.progress = p
            // Only when the episodes are what changed: a status chosen with them wins.
            if status == nil {
                if let all, p >= all {
                    next.status = .completed
                    next.again = false
                } else if p > 0, next.status == .planning || next.status == .completed {
                    next.status = .watching
                }
            }
        }
        if let status {
            next.status = status
            next.again = next.again && status == .watching
            if status == .completed, let all { next.progress = all }
        }
        return next
    }

    /// The scores one press of − or + goes through, in the account's format (0, none, first).
    static func steps(_ format: String?) -> [Int] {
        switch format {
        case "POINT_100": Array(0...100)
        case "POINT_10_DECIMAL": (0...20).map { $0 * 5 }
        case "POINT_5": [0, 20, 40, 60, 80, 100]
        // AniList keeps its three faces as 35, 60 and 85.
        case "POINT_3": [0, 35, 60, 85]
        default: (0...10).map { $0 * 10 }
        }
    }

    /// The next score up or down from `score`, which may lie between two steps.
    static func step(_ score: Int, up: Bool, _ format: String?) -> Int {
        let steps = steps(format)
        return up ? steps.first { $0 > score } ?? steps[steps.count - 1] : steps.last { $0 < score } ?? 0
    }

    /// The score as the account reads it: « 87 », « 8.5 », « 9 », « 4 / 5 »; empty without one.
    static func score(_ score: Int, _ format: String?, french: Bool = AnimeText.french) -> String {
        guard score > 0 else { return "" }
        switch format {
        case "POINT_100": return String(score)
        case "POINT_10_DECIMAL":
            let text = score % 10 == 0 ? String(score / 10) : "\(score / 10).\(score % 10)"
            return french ? text.replacingOccurrences(of: ".", with: ",") : text
        case "POINT_5": return "\((score + 19) / 20) / 5"
        case "POINT_3": return score <= 47 ? "🙁" : score <= 72 ? "😐" : "🙂"
        default: return String(min(10, max(1, (score + 5) / 10)))
        }
    }
}

/// An entry being changed: what the sheet shows at once, and what is left to send. The presses of − and + come in a row:
/// sent together a moment after the last one.
struct AnimeEditing: Sendable {
    let title: AnimeTitle
    let format: String?
    /// The entry as it will be; nil while the anime is on no list and nothing was chosen.
    private(set) var now: AnimeEntry?
    private var status: AnimeStatus?
    private var progress: Int?
    private var given: Int?

    struct Change: Sendable, Equatable {
        var status: AnimeStatus?
        var progress: Int?
        var score: Int?
    }

    init(title: AnimeTitle, entry: AnimeEntry?, format: String?) {
        self.title = title
        self.format = format
        now = entry
    }

    var changed: Bool { status != nil || progress != nil || given != nil }

    mutating func choose(_ status: AnimeStatus) {
        guard now?.status != status else { return }
        self.status = status
        now = AnimeRules.edit(now, status: status, episodes: title.episodes)
    }

    mutating func step(up: Bool) {
        let from = now?.progress ?? 0, wanted = from + (up ? 1 : -1)
        let to = max(0, title.episodes.map { $0 > 0 ? min($0, wanted) : wanted } ?? wanted)
        guard to != from else { return }
        progress = to
        now = AnimeRules.edit(now, progress: to, episodes: title.episodes)
        // A status chosen before the episodes were: it is the episodes' now, said with them.
        if status != nil { status = now?.status }
    }

    mutating func rate(up: Bool) {
        let from = now?.score ?? 0, to = AnimeRules.step(from, up: up, format)
        guard to != from else { return }
        given = to
        now = AnimeRules.edit(now, score: to, episodes: title.episodes)
    }

    /// What to send now, once.
    mutating func take() -> Change {
        let change = Change(status: status, progress: progress, score: given)
        (status, progress, given) = (nil, nil, nil)
        return change
    }
}
