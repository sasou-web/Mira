import Foundation
import Observation

/// What Home shows, as Mira web's Home (views/home.js): a banner, then Continue watching, Recently added and Your
/// favorites.
struct HomeContent: Codable, Sendable, Equatable {
    var resume: [Item] = []
    var next: [Item] = []
    var history: [Item] = []
    var latest: [Item] = []
    var favorites: [Item] = []
    /// The series of the first titles of Continue watching, for their artwork in the banner.
    var series: [String: Item] = [:]
    /// The pictures of the banner's titles and their sizes, by title (BannerPicture); nil in a Home kept by an older
    /// Mira.
    var pictures: [String: [ImageInfo]]?
    /// The account's libraries, and the latest titles of those whose row is shown (« New in … », HomeLayout).
    var libraries: [HomeLibrary] = []
    var libraryRows: [String: [Item]] = [:]
    /// The account's collections, sagas and those made by hand, when the Collections row is shown; nil in a Home kept
    /// by an older Mira.
    var collections: [Item]?

    /// Continue watching, without the films and series taken out of it (`hidden`: their ids, or their series', with
    /// when, in ms), unless played again since (withoutHidden of Mira web).
    func continueWatching(hidden: [String: Double] = [:]) -> [Item] {
        let ordered = HomeContent.orderContinue(resume: resume, next: next, history: history)
        guard !hidden.isEmpty else { return ordered }
        func group(_ item: Item) -> String { item.seriesId ?? item.id }
        func played(_ item: Item) -> Double { (item.userData?.lastPlayedDate.flatMap(HomeContent.parseDate)?.timeIntervalSince1970 ?? 0) * 1000 }
        return ordered.filter { item in
            guard let when = hidden[group(item)], when > 0 else { return true }
            return played(item) > when || history.contains { group($0) == group(item) && played($0) > when }
        }
    }

    func isEmpty(hidden: [String: Double]) -> Bool { continueWatching(hidden: hidden).isEmpty && latest.isEmpty && favorites.isEmpty }

    /// The banner, as on Windows (HeroCandidates of Mira.Core): the titles of Continue watching (an episode under its
    /// series), then the latest additions, one per series, five at most, only those with a picture to show; each with
    /// the sizes of its pictures when Jellyfin gave them (BannerPicture).
    static let bannerLead = 2

    func banner(hidden: [String: Double]) -> [BannerEntry] {
        var entries: [BannerEntry] = [], seen = Set<String>()
        func add(_ item: Item, play: Item?, key: String) {
            guard entries.count < 5, Artwork.of(item, .backdrop) != nil, seen.insert(key).inserted else { return }
            entries.append(BannerEntry(item: item, play: play, pictures: pictures?[item.id] ?? [],
                                       playPictures: play.flatMap { $0.id == item.id ? nil : pictures?[$0.id] } ?? []))
        }
        func resume(_ play: Item) {
            let item = play.isEpisode ? (play.seriesId.flatMap { series[$0] } ?? play) : play
            add(item, play: play, key: play.seriesId ?? item.id)
        }
        // « The mix », as Core's Catalog.Banner on Windows and Mac: two titles of Continue watching, the latest titles
        // (one per series, never one already shown), then the rest of the row while there is room.
        var rest: [Item] = []
        for play in continueWatching(hidden: hidden) {
            if entries.count < HomeContent.bannerLead { resume(play) } else { rest.append(play) }
        }
        for item in latest { add(item, play: item.isSeries ? nil : item, key: item.id) }
        for play in rest { resume(play) }
        return entries
    }

    /// The titles whose pictures the banner asks the sizes of: each slide's film or series, and an episode's own still.
    func bannerPictureIds(hidden: [String: Double]) -> [String] {
        banner(hidden: hidden).flatMap { entry in [entry.item.id] + (entry.play.map { $0.id == entry.item.id ? [] : [$0.id] } ?? []) }
    }

    /// Sizes kept from before still describe `item`'s pictures: its first backdrop and its own picture have the same tags.
    static func picturesCurrent(_ infos: [ImageInfo], of item: Item) -> Bool {
        let tags = Set(infos.compactMap(\.imageTag))
        let wanted = [item.backdropImageTags?.first, item.imageTags?.first { $0.key.caseInsensitiveCompare("Primary") == .orderedSame }?.value].compactMap { $0 }
        return !wanted.isEmpty && wanted.allSatisfy(tags.contains)
    }

    /// Continue watching as Mira orders it everywhere: a real resume point wins over the next episode of the same
    /// series (unless the series went on past it since: `leftBehind`), and each film or series stands where its last
    /// activity puts it (Order of Core). A title watched again and left halfway is resumed too: Jellyfin 12 keeps it
    /// watched, with its position (ItemText.progress).
    static func orderContinue(resume: [Item], next: [Item], history: [Item]) -> [Item] {
        func group(_ item: Item) -> String { item.seriesId ?? item.id }
        func played(_ item: Item) -> Date { item.userData?.lastPlayedDate.flatMap(parseDate) ?? .distantPast }
        let history = history.filter(\.counts)
        var activity: [String: Date] = [:]
        for item in history { activity[group(item)] = max(activity[group(item)] ?? .distantPast, played(item)) }
        let upNext = next.filter { $0.userData?.played != true && $0.counts }
        let resumed = resume.filter { ItemText.resumable($0) && $0.counts && !leftBehind($0, next: upNext, history: history) }
            .enumerated().sorted { played($0.element) > played($1.element) || played($0.element) == played($1.element) && $0.offset < $1.offset }.map(\.element)
        var seen = Set<String>(), candidates: [Item] = []
        for item in resumed + upNext where seen.insert(group(item)).inserted {
            candidates.append(item)
        }
        func key(_ item: Item) -> Date { max(played(item), activity[group(item)] ?? .distantPast) }
        return candidates.enumerated().sorted { key($0.element) > key($1.element) || key($0.element) == key($1.element) && $0.offset < $1.offset }.map(\.element)
    }

    /// An episode left halfway that its series went on past: Jellyfin offers one after it (NextUp), and an episode after
    /// it was played since it was left (skipped with the next-episode button, finished on another device). Its series is
    /// where that episode left it (LeftBehind of Core; checked on Jellyfin 12.1: S01E02 left at 30 %, then S01E03 and
    /// S01E04 watched, keeps S01E02 in UserItems/Resume while Shows/NextUp says S01E05).
    static func leftBehind(_ resumed: Item, next: [Item], history: [Item]) -> Bool {
        guard resumed.isEpisode, let series = resumed.seriesId, let left = resumed.userData?.lastPlayedDate.flatMap(parseDate) else { return false }
        func later(_ episode: Item) -> Bool {
            (episode.parentIndexNumber ?? 0, episode.indexNumber ?? 0) > (resumed.parentIndexNumber ?? 0, resumed.indexNumber ?? 0)
        }
        func played(_ item: Item) -> Date { item.userData?.lastPlayedDate.flatMap(parseDate) ?? .distantPast }
        return next.contains { $0.seriesId == series && later($0) }
            && history.contains { $0.seriesId == series && $0.id != resumed.id && later($0) && played($0) > left }
    }

    /// Jellyfin's dates: « 2026-10-27T21:14:03.1234567Z », seven decimals that ISO8601DateFormatter does not read.
    static func parseDate(_ text: String) -> Date? {
        // Jellyfin writes seven digits of a second, which the ISO 8601 parser refuses: read apart, then added back
        // (episodes added within the same second are told apart by them).
        var text = text, fraction = 0.0
        if let dot = text.firstIndex(of: ".") {
            let end = text[dot...].firstIndex { $0 == "Z" || $0 == "+" || $0 == "-" } ?? text.endIndex
            fraction = Double("0" + text[dot..<end]) ?? 0
            text.removeSubrange(dot..<end)
        }
        return (try? Date(text, strategy: .iso8601))?.addingTimeInterval(fraction)
    }
}

struct BannerEntry: Sendable, Hashable, Identifiable {
    /// The film or series shown.
    let item: Item
    /// What a tap plays: the film, the episode to resume or watch next; nil for a series added lately.
    let play: Item?
    /// The pictures of `item`, and of the episode `play` (its still), with their sizes: empty when not known.
    var pictures: [ImageInfo] = []
    var playPictures: [ImageInfo] = []
    var id: String { item.id }
}

@MainActor @Observable
final class HomeModel {
    enum State: Equatable {
        case loading
        case loaded
        case failed(JellyfinError)
    }

    private(set) var content: HomeContent?
    private(set) var state: State = .loading
    private(set) var loadedAt: Date?
    /// Loads started: one that ends after a later one began says nothing (the later one answers).
    @ObservationIgnored private var loads = 0

    /// The account's last Home, shown at once while Jellyfin is asked again: read and decoded off the main thread (a
    /// Home of long rows is a few hundred kilobytes of JSON, read while Mira's opening draws its « m »).
    func start(userId: String) async {
        guard content == nil else { return }
        let kept = await HomeCache.read(userId: userId)
        if content == nil { content = kept }
    }

    /// `rows`: Home's rows on this iPhone (HomeLayout): only the libraries whose row is shown are asked. `hidden`: the
    /// titles taken out of Continue watching (the banner leaves them out too). True when this load said where Home is
    /// (loaded or failed); false when a later load replaced it, or it was cancelled.
    @discardableResult
    func load(_ client: JellyfinClient, rows: String, hidden: [String: Double] = [:]) async -> Bool {
        loads += 1
        let mine = loads
        if content == nil { state = .loading }
        let kept = content
        do {
            async let resume = client.resume()
            async let next = client.nextUp()
            async let history = client.history()
            async let latest = client.browse()
            // One more than a row shows: « See all » beside its title when it came (HomeLayout.seeAll).
            async let favorites = client.browse(favorites: true, limit: HomeLayout.rowShown + 1)
            // The libraries' own rows as soon as the libraries answer, beside the rest (they waited for every other row,
            // then the series and the pictures waited for them).
            let keptLibraries = kept?.libraries ?? []
            async let shelves = Self.shelves(client, rows: rows, kept: keptLibraries)
            // The Collections row, when shown (by name, as on Windows and Mac): a failure leaves the one kept.
            let wantsCollections = HomeLayout.rows(rows, libraries: []).contains { $0.key == HomeLayout.collectionsKey && $0.shown }
            async let collections = Self.collections(client, wanted: wantsCollections)
            var fresh = try await HomeContent(resume: resume, next: next, history: history.filter { $0.userData?.lastPlayedDate != nil },
                                              latest: latest, favorites: favorites)
            // The series of the first titles of Continue watching, in one request (Items?ids=, five Items/{id} before);
            // those kept from before when Jellyfin does not answer it.
            var seriesIds: [String] = []
            for id in fresh.continueWatching(hidden: hidden).compactMap(\.seriesId) where !seriesIds.contains(id) && seriesIds.count < 5 { seriesIds.append(id) }
            if let found = try? await client.items(ids: seriesIds) {
                for item in found where seriesIds.contains(item.id) { fresh.series[item.id] = item }
            } else {
                for id in seriesIds { fresh.series[id] = kept?.series[id] }
            }
            // The sizes of the banner's pictures: asked again only for a title whose pictures changed since.
            let known = kept?.pictures ?? [:]
            var titles: [String: Item] = [:]
            for item in fresh.resume + fresh.next + fresh.latest + Array(fresh.series.values) { titles[item.id] = item }
            let pictureIds = fresh.bannerPictureIds(hidden: hidden), current = titles
            fresh.pictures = await withTaskGroup(of: (String, [ImageInfo]?).self) { group in
                for id in pictureIds {
                    if let kept = known[id], let item = current[id], HomeContent.picturesCurrent(kept, of: item) {
                        group.addTask { (id, kept) }
                    } else {
                        group.addTask { (id, try? await client.images(id)) }
                    }
                }
                var found: [String: [ImageInfo]] = [:]
                for await (id, infos) in group { if let infos { found[id] = infos } }
                return found
            }
            let foundCollections = await collections
            fresh.collections = wantsCollections ? (foundCollections ?? kept?.collections) : nil
            let shelf = await shelves
            fresh.libraries = shelf.libraries
            fresh.libraryRows = shelf.rows
            guard mine == loads else { return false }
            state = .loaded
            loadedAt = .now
            // Kept for the next opening only when it changed (encoded and written each time before).
            if fresh != content {
                content = fresh
                if let userId = client.userId { HomeCache.store(fresh, userId: userId) }
            }
            return true
        } catch is CancellationError {
            return false
        } catch JellyfinError.unauthorized {
            // Ended by JellyfinClient (AppModel.refused), unless the token was of an account left since.
            return false
        } catch let error as JellyfinError {
            guard mine == loads else { return false }
            state = .failed(error)
            return true
        } catch {
            guard mine == loads else { return false }
            state = .failed(.unreachable)
            return true
        }
    }

    /// The account's libraries (those kept when Jellyfin does not answer), and the latest titles of those whose row is
    /// shown (« New in … »).
    nonisolated private static func shelves(_ client: JellyfinClient, rows: String, kept: [HomeLibrary]) async -> (libraries: [HomeLibrary], rows: [String: [Item]]) {
        let libraries = (try? await client.homeLibraries()) ?? kept
        let wanted = HomeLayout.rows(rows, libraries: libraries).compactMap { $0.shown ? $0.library : nil }
        let found = await withTaskGroup(of: (String, [Item]?).self) { group in
            for id in wanted { group.addTask { (id, try? await client.browse(library: id, limit: HomeLayout.rowShown + 1)) } }
            var found: [String: [Item]] = [:]
            for await (id, items) in group { if let items { found[id] = items } }
            return found
        }
        return (libraries, found)
    }

    /// The Collections row's collections, when it is shown; nil when not wanted or not answered.
    nonisolated private static func collections(_ client: JellyfinClient, wanted: Bool) async -> [Item]? {
        guard wanted else { return nil }
        return try? await client.homeCollections()
    }

    /// Asked again when the app comes back after a minute or more.
    var isStale: Bool { loadedAt.map { Date.now.timeIntervalSince($0) > 60 } ?? true }
}

/// The last Home of each account, in the app's caches: the app opens on it at once, even with the server away. Read,
/// written and cleared on a queue of its own, in the order asked (a sign-out's clear after a save still under way).
enum HomeCache {
    private static let queue = DispatchQueue(label: "app.miracinema.Mira.home-cache", qos: .utility)

    /// `load`, off the main thread, after the saves asked before.
    static func read(userId: String) async -> HomeContent? {
        await withCheckedContinuation { done in queue.async { done.resume(returning: load(userId: userId)) } }
    }

    /// `save` (encoded and written) off the main thread, after what was asked before: a newer Home is never written over
    /// by an older one, and a sign-out's clear comes after it.
    static func store(_ content: HomeContent, userId: String) {
        queue.async { save(content, userId: userId) }
    }

    private static var folder: URL { URL.cachesDirectory.appending(path: "home", directoryHint: .isDirectory) }
    private static func file(_ userId: String) -> URL { folder.appending(path: "\(userId.filter { $0.isLetter || $0.isNumber }).json") }

    static func load(userId: String) -> HomeContent? {
        guard let data = try? Data(contentsOf: file(userId)) else { return nil }
        return try? JSON.decoder.decode(HomeContent.self, from: data)
    }

    static func save(_ content: HomeContent, userId: String) {
        guard let data = try? JSON.encoder.encode(content) else { return }
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        try? data.write(to: file(userId), options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
    }

    static func clear(userId: String) {
        let file = file(userId)
        queue.async { try? FileManager.default.removeItem(at: file) }
    }

    static func clearAll() {
        let folder = folder
        queue.async { try? FileManager.default.removeItem(at: folder) }
    }
}
