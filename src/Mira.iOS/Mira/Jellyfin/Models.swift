import Foundation

/// A film, series, episode or library as Jellyfin describes it (BaseItemDto), with only what Mira shows. Jellyfin
/// writes its keys in PascalCase, and in camelCase for a few answers: `JSON.decoder` reads both.
struct Item: Codable, Sendable, Identifiable, Hashable {
    let id: String
    @TitleName var name: String?
    var type: String?
    var collectionType: String?
    var productionYear: Int?
    /// A title's name in its own language (« 葬送のフリーレン »), as releases may give it.
    var originalTitle: String?
    var runTimeTicks: Int64?
    /// When Jellyfin added it (fields=DateCreated): the mark of « New episode ».
    var dateCreated: String?
    var overview: String?
    var genres: [String]?
    var officialRating: String?
    var communityRating: Double?
    var childCount: Int?
    var seriesId: String?
    @TitleName var seriesName: String?
    var seasonId: String?
    /// An episode's season as Jellyfin names it (« Orokamonogatari »): TheTVDB's absent seasons by their name (SeasonNames.labels).
    var seasonName: String?
    var parentIndexNumber: Int?
    var indexNumber: Int?
    var indexNumberEnd: Int?
    /// Files of a title in several parts (« Film - cd1.mkv », « Film - cd2.mkv »), 2 or more; nil for one file. Its
    /// length, stream and progress are those of the first part (MovieParts).
    var partCount: Int?
    var imageTags: [String: String]?
    var backdropImageTags: [String]?
    var imageBlurHashes: [String: [String: String]]?
    var parentBackdropItemId: String?
    var parentBackdropImageTags: [String]?
    var parentThumbItemId: String?
    var parentThumbImageTag: String?
    var parentLogoItemId: String?
    var parentLogoImageTag: String?
    var seriesPrimaryImageTag: String?
    var userData: UserData?
    var mediaSources: [MediaSource]?
    /// The file's chapters (Items/{id} only): their titles name openings and credits (Timeline).
    var chapters: [Chapter]?
    /// Jellyfin's trickplay pictures (Items/{id} only), by file and by width: the thumbnails over the timeline.
    var trickplay: [String: [String: TrickplayInfo]]?
    /// Cast and crew (Items/{id} only): the actors under a title's summary, each opening their page (Credits).
    var people: [Person]?
    /// A person's birth and death (Items/{id} of a person), and where they were born.
    var premiereDate: String?
    var endDate: String?
    /// A series' state, « Ended » or « Continuing », with endDate the day it ended (TitleDates): from a metadata provider or a tvshow.nfo.
    var status: String?
    var productionLocations: [String]?
    /// A bonus video's kind (« Featurette »…, « Unknown » in an Extras folder): SeriesExtras sorts them by it.
    var extraType: String?
    /// How many bonus videos a film or series has (Items/{id} only): none, and its page asks for none (SeriesExtras).
    var specialFeatureCount: Int?
    /// Who made it (Items/{id} only): « More from <studio> » on its page (TitleRows).
    var studios: [Studio]?
    /// How many trailers its folder holds (Items/{id} only): « Trailer » plays the first one in Mira (Trailers).
    var localTrailerCount: Int?
    /// Its trailers on the web (Items/{id} only, YouTube from TMDb): opened in Safari, never in Mira.
    var remoteTrailers: [RemoteTrailer]?
    /// « Virtual » for an episode Jellyfin knows of without its file (TheTVDB's extension: EpisodeCalendar).
    var locationType: String?
    /// A collection's folder in Jellyfin's data (fields=Path): its name is taken (TitleCollections.nameProblem).
    var path: String?
    /// What identified a title or a saga elsewhere (fields=ProviderIds): a collection with them is a saga of TMDb,
    /// grouped in the library on its own (CollectionShelf.automatic).
    var providerIds: [String: String]?
    /// Episodes of a series (fields=RecursiveItemCount), said on a collection's page.
    var recursiveItemCount: Int?
    /// A collection grouped in the library (« L'étagère »): its titles, on its card in place of theirs; nil otherwise.
    var shelf: [Item]?

    var isEpisode: Bool { type == "Episode" }
    /// A film or an episode, never a bonus (a series' openings of its Extras folder, a trailer): only these are picked up
    /// in Continue watching (Counts of Core's ContinueWatching; Jellyfin keeps a bonus left halfway in UserItems/Resume).
    var counts: Bool { (type == "Movie" || type == "Episode") && (extraType ?? "").isEmpty }
    var isSeries: Bool { type == "Series" }
    /// Episodes left of a series under way, on its poster (EpisodesToWatch of Core): begun, not all watched; nil
    /// otherwise, and for a film.
    var episodesToWatch: Int? {
        guard isSeries, userData?.played != true, (userData?.playedPercentage ?? 0) > 0, let count = userData?.unplayedItemCount, count > 0 else { return nil }
        return count
    }
    /// The badge on the poster: « 3 », « 99+ ».
    var episodesToWatchBadge: String? { episodesToWatch.map { $0 > 99 ? "99+" : String($0) } }
    /// The title's own file among its versions (MediaSource.own); nil without its files.
    var ownSource: MediaSource? { MediaSource.own(mediaSources, of: id) }
}

extension [Item] {
    /// The same titles, each as Jellyfin gives it now when it is among `fresh`: none added, moved or taken away.
    func renewed(by fresh: [Item]) -> [Item] {
        let now = Dictionary(fresh.map { ($0.id, $0) }) { first, _ in first }
        return map { now[$0.id] ?? $0 }
    }
}

/// Someone in a title's credits, as Jellyfin lists them: an actor and their role, a director.
struct Person: Codable, Sendable, Hashable {
    var id: String?
    var name: String?
    var role: String?
    var type: String?
    var primaryImageTag: String?
}

struct RemoteTrailer: Codable, Sendable, Hashable {
    var url: String?
    var name: String?
}

struct Chapter: Codable, Sendable, Hashable {
    var name: String?
    var startPositionTicks: Int64?
}

struct UserData: Codable, Sendable, Hashable {
    var playbackPositionTicks: Int64?
    var playedPercentage: Double?
    var played: Bool?
    var isFavorite: Bool?
    var unplayedItemCount: Int?
    var lastPlayedDate: String?

    /// What a button said at once and Jellyfin did not take, put back as it was `before`: only what that button changed
    /// (another one may have been touched meanwhile).
    mutating func undo(to before: UserData?, played: Bool, favorite: Bool) {
        if played {
            self.played = before?.played
            playbackPositionTicks = before?.playbackPositionTicks
            playedPercentage = before?.playedPercentage
        }
        if favorite { isFavorite = before?.isFavorite }
    }
}

/// A picture Jellyfin keeps for a title, with its size (Items/{id}/Images): what the banner needs to choose one that
/// stays sharp on a tall slide.
struct ImageInfo: Codable, Sendable, Hashable {
    var imageType: String?
    var imageIndex: Int?
    var imageTag: String?
    var width: Int?
    var height: Int?
    var blurHash: String?
}

struct ItemList: Codable, Sendable {
    var items: [Item]?
    var totalRecordCount: Int?
}

/// System/Info/Public: what a Jellyfin server says of itself before anyone signs in.
struct PublicInfo: Codable, Sendable, Hashable {
    var id: String?
    var serverName: String?
    var version: String?
    var productName: String?
    /// Jellyfin's address on the home network, as it sees it (Way tries it at home).
    var localAddress: String?
}

/// Users/AuthenticateByName's answer.
struct Authentication: Codable, Sendable {
    struct User: Codable, Sendable { let id: String; var name: String? }
    let user: User
    let accessToken: String
    var serverId: String?
}

/// The server found at an address the user typed.
struct ServerInfo: Sendable, Hashable {
    let address: URL
    let id: String
    let name: String
    let version: String
}

enum JSON {
    /// Jellyfin's keys, PascalCase or camelCase, read as Swift's camelCase: only the first letter changes.
    static var decoder: JSONDecoder {
        let decoder = JSONDecoder()
        decoder.keyDecodingStrategy = .custom { keys in
            let last = keys.last!.stringValue
            return Key(last.prefix(1).lowercased() + last.dropFirst())
        }
        return decoder
    }
    static var encoder: JSONEncoder { JSONEncoder() }

    struct Key: CodingKey {
        let stringValue: String
        var intValue: Int? { nil }
        init(_ string: String) { stringValue = string }
        init?(stringValue: String) { self.stringValue = stringValue }
        init?(intValue: Int) { return nil }
    }
}

/// Lengths and codes as the other Mira apps write them (dom.js of Mira web).
enum ItemText {
    static let ticksPerSecond: Int64 = 10_000_000

    static func duration(seconds: Int64) -> String { duration(minutes: max(1, Int((Double(seconds) / 60).rounded()))) }

    /// A length, written the same all over the app, as in the other Mira apps: « 45 min », « 1 h 05 », « 2 h »; « 45 min »,
    /// « 1 hr 5 min », « 2 hr » in English (the title's page said « 1h 05m », the sleep timer « 1 h 05 »: C6-11).
    static func duration(minutes: Int, french: Bool = RemoteLines.french) -> String {
        guard minutes >= 60 else { return "\(minutes) min" }
        let hours = minutes / 60, rest = minutes % 60
        if rest == 0 { return french ? "\(hours) h" : "\(hours) hr" }
        return french ? "\(hours) h " + (rest < 10 ? "0\(rest)" : "\(rest)") : "\(hours) hr \(rest) min"
    }

    /// « S2 · É5 » (« S2 · E5 » in English), « É5 » without a season.
    static func episodeCode(_ item: Item) -> String {
        var parts: [String] = []
        if let season = item.parentIndexNumber { parts.append("S\(season)") }
        if let number = item.indexNumber {
            let range = item.indexNumberEnd.map { "\(number)–\($0)" } ?? "\(number)"
            parts.append(String(localized: "E\(range)", comment: "An episode's number: É5 in French"))
        }
        return parts.joined(separator: " · ")
    }

    /// Time left from where the title was stopped, « reste 32 min »; nil before it was started.
    static func remaining(_ item: Item) -> String? {
        guard let total = item.runTimeTicks, let done = item.userData?.playbackPositionTicks, total > 0, done > 0, done < total else { return nil }
        return String(localized: "\(duration(seconds: (total - done) / ticksPerSecond)) left")
    }

    /// How far it was watched, 0 to 1; 0 when not started, or watched to its end (Jellyfin then zeroes the position).
    /// A title watched before and started again has one: Jellyfin 12 keeps it watched, with the position of this new
    /// viewing (Jellyfin 10 made it unwatched as it started; checked on 12.1, Resumable of Core).
    static func progress(_ item: Item) -> Double {
        guard let total = item.runTimeTicks, let done = item.userData?.playbackPositionTicks, total > 0, done > 0 else { return 0 }
        return min(1, Double(done) / Double(total))
    }

    /// Worth « Resume » (Resumable of Core): started, past its first minute (5 % of a title under 20 min: a few seconds
    /// watched start over, as Jellyfin keeps no position under its own floor), short of its last 10 % (it starts over).
    /// Continue watching, a series' episode to resume and the player's start all go by it, as on Windows and the Mac.
    static func resumable(_ item: Item) -> Bool {
        let position = item.userData?.playbackPositionTicks ?? 0
        let minute = 60 * ticksPerSecond, total = item.runTimeTicks ?? 0
        return position > 0 && position >= min(minute, total > 0 ? total / 20 : minute) && progress(item) < 0.9
    }

    /// « ★ 7.8 · PG-13 »: Jellyfin's community rating and the age rating, on a title's page.
    static func ratings(_ item: Item) -> String {
        var parts: [String] = []
        if let rating = item.communityRating, rating > 0 { parts.append("★ " + rating.formatted(.number.precision(.fractionLength(1)))) }
        if let official = item.officialRating, !official.isEmpty { parts.append(official) }
        return parts.joined(separator: " · ")
    }

    /// « 1962 · 1 h 24 · ★ 7.7 · FR-TP · 1.2 GB », « 2013 – 2023 · Ended · 6 seasons »: what a title is, in one line on its page (its genres come at the
    /// end of the page, as links), the room it takes on the server last once known (StorageSize).
    /// `seasons`: a series' own count once its page read them (`seasons(_:)`); Jellyfin's until then.
    static func facts(_ item: Item, size: Int64? = nil, seasons: Int? = nil) -> String {
        var parts: [String] = []
        parts.append(contentsOf: TitleDates.years(item))
        if item.isSeries, let seasons = seasons ?? item.childCount, seasons > 0 { parts.append(String(localized: "\(seasons) seasons")) }
        else if let ticks = item.runTimeTicks, ticks > 0 { parts.append(duration(seconds: ticks / ticksPerSecond)) }
        let rated = ratings(item)
        if !rated.isEmpty { parts.append(rated) }
        if let size = StorageSize.text(size) { parts.append(size) }
        return parts.joined(separator: " · ")
    }

    /// How many seasons a series has, its Specials and a file outside any season not counted: Jellyfin's own number counts
    /// both (« 2 seasons » for one season and its Specials, A3-6). Nil when none has a number.
    static func seasons(_ read: [Item]) -> Int? {
        let numbered = Set(read.compactMap(\.indexNumber).filter { $0 > 0 }).count
        return numbered > 0 ? numbered : nil
    }

    /// « 2024 · 2 h 05 · Animation, Adventure » for a film, the seasons for a series.
    static func meta(_ item: Item) -> String {
        var parts: [String] = []
        if let year = item.productionYear { parts.append(String(year)) }
        if item.isSeries, let seasons = item.childCount, seasons > 0 { parts.append(String(localized: "\(seasons) seasons")) }
        else if let ticks = item.runTimeTicks, ticks > 0 { parts.append(duration(seconds: ticks / ticksPerSecond)) }
        if let genres = item.genres, !genres.isEmpty { parts.append(genres.prefix(2).joined(separator: ", ")) }
        return parts.joined(separator: " · ")
    }
}
