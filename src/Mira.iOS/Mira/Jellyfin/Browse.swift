import Foundation

/// What a grid of the library asks Jellyfin (api.js browse of Mira web): titles of one kind, sorted, filtered, a page
/// at a time.
struct BrowseQuery: Sendable, Hashable {
    enum Sort: String, Sendable, CaseIterable { case recent, title, year, rating, played, runtime }

    var types = "Movie,Series"
    var sort = Sort.recent
    /// Every name Jellyfin gives the genre picked, joined by « | » (GenreGroups).
    var genre: String?
    var year: String?
    /// Watched or not: nil for every title, false the unwatched ones, true the watched ones (Played of Core's CatalogQuery).
    var played: Bool?
    var favorite = false
    /// One library of this kind (Shows or Anime), nil for all of them.
    var library: String?
    var search: String?
    /// Only the titles of this actor or director (a person's page).
    var person: String?
    /// « 4k », « hd » or « sd » (LibraryFilters, as the next three).
    var quality: String?
    /// A language the title can be heard in, a key of LibraryFilters.languages.
    var audio: String?
    /// « any », « none » or a language.
    var subtitles: String?
    /// The community rating at least, out of 10.
    var minRating: Int?

    /// Whether a sort is offered for a list of `types`, as Core's CatalogQuery.Offered: « Recently watched » only for
    /// Movies or Shows, a series having no play date of its own (on a page mixing them, Jellyfin puts every series among
    /// the titles never played; checked on Jellyfin 12.1).
    static func offered(_ sort: Sort, types: String) -> Bool { sort != .played || types == "Movie" || types == "Series" }

    /// Only the titles of this studio (a studio found by Search), and its name, asked too (Studio.asked).
    var studio: String?
    var studioName: String?

    var filtered: Bool { genre != nil || year != nil || played != nil || favorite || quality != nil || audio != nil || subtitles != nil || minRating != nil }

    var parameters: [String: String?] {
        // A descending sort gives each key its own order (one order only would be given to the title too: titles of a
        // same year Z → A); « Recently watched » of shows sorts them by their last episode played, a series having no
        // play date of its own (Jellyfin 10.9 to 12.4). As Core's CatalogQuery, cases in tests/fixtures/filters.json.
        let (sortBy, order): (String, String) = switch sort {
        case .title: ("SortName", "Ascending")
        case .year: ("ProductionYear,SortName", "Descending,Ascending")
        case .rating: ("CommunityRating,SortName", "Descending,Ascending")
        case .played: (types == "Series" ? "SeriesDatePlayed,SortName" : "DatePlayed,SortName", "Descending,Ascending")
        case .recent: ("DateCreated,SortName", "Descending,Ascending")
        case .runtime: ("Runtime,SortName", "Ascending")
        }
        let base: [String: String?] = [
            "recursive": "true", "includeItemTypes": types, "sortBy": sortBy, "sortOrder": order,
            "genres": genre, "years": year, "isPlayed": played.map { $0 ? "true" : "false" }, "isFavorite": favorite ? "true" : nil,
            "parentId": library, "searchTerm": search, "personIds": person, "studioIds": studio,
            "studios": studio == nil ? nil : Studio.asked(studioName),
            // Every film and every series, even on a server set to « Group movies into collections » (or shows, from
            // Jellyfin 12; its dashboard, Libraries → Display): Jellyfin would otherwise list a collection in place of
            // its titles in Movies or Shows, sorted by date added, name, year or last played. Mira groups a collection
            // itself, for this account (CollectionShelf: its card opens its page; a collection plays nothing).
            "collapseBoxSetItems": "false",
        ]
        return base.merging(LibraryFilters.parameters(quality: quality, audio: audio, subtitles: subtitles, minRating: minRating).mapValues { Optional($0) }) { $1 }
    }
}

/// The filters beyond genre, year and progress, as Mira.Core's LibraryFilters (Windows and Mac): picture, audio and
/// subtitle languages, community rating; every one a parameter of Jellyfin's Items request, combined with the others.
/// Cases shared in tests/fixtures/filters.json.
enum LibraryFilters {
    /// The languages offered, with every code Jellyfin may have stored for them (seen on 12.1), all asked: « fre » in a
    /// file's tag, « fra » for a « .fr.srt » beside it, and the regions Jellyfin knows in lower case (« .fr-CA.srt » is
    /// « fr-ca », likewise « es-419 », « zh-cn », « zh-tw », « zh-hk », « zh-hans », « zh-hant »). Other regions
    /// (« .fr-FR.srt », « .en-US.srt ») are stored without a language: no filter can find them.
    static let languages: [(key: String, codes: String)] = [
        ("fr", "fre,fra,fr-ca"), ("en", "eng"), ("ja", "jpn"), ("es", "spa,es-419"), ("de", "ger,deu"), ("it", "ita"), ("ko", "kor"),
        ("zh", "chi,zho,zh-cn,zh-tw,zh-hk,zh-hans,zh-hant"),
    ]
    static let qualities = ["4k", "hd", "sd"]
    static let ratings = [6, 7, 8]

    static func codes(_ key: String?) -> String? { languages.first { $0.key == key }?.codes }

    /// Jellyfin filters by audio and subtitle language from 12 on; 10.11 and before ignore it and would give everything.
    static func languagesSupported(_ version: String?) -> Bool {
        guard let version, let major = version.split(separator: ".").first.flatMap({ Int($0) }) else { return false }
        return major >= 12
    }

    /// Whether « Picture » and « Subtitles » are offered on a page of `types` (FilesSupported of Core): they look at a
    /// title's file, and before 12 Jellyfin looks at none of a series' episodes (10.9 to 10.11: no series in 4K, in HD,
    /// with or without subtitles; all of them in SD on 10.11). There, on the films' page alone. An unknown version: as
    /// before 12.
    static func filesSupported(_ version: String?, types: String) -> Bool { types == "Movie" || languagesSupported(version) }

    static func parameters(quality: String?, audio: String?, subtitles: String?, minRating: Int?) -> [String: String] {
        var asked: [String: String] = [:]
        switch quality {
        case "4k": asked["is4K"] = "true"
        // Right on every Jellyfin: before 10.11 isHd and is4K only set a width bound, the later overriding the earlier.
        case "hd": asked["isHd"] = "true"; asked["is4K"] = "false"
        case "sd": asked["isHd"] = "false"
        default: break
        }
        if let spoken = codes(audio) { asked["audioLanguages"] = spoken }
        switch subtitles {
        case "any": asked["hasSubtitles"] = "true"
        case "none": asked["hasSubtitles"] = "false"
        default: if let written = codes(subtitles) { asked["subtitleLanguages"] = written }
        }
        if let minRating { asked["minCommunityRating"] = String(minRating) }
        return asked
    }
}

/// A library of the account (UserViews): Films, Séries, Animes…
struct Library: Sendable, Hashable, Identifiable {
    let id: String
    let name: String
    /// Jellyfin's CollectionType: « movies », « tvshows », « mixed » or none (a mixed library too).
    let kind: String?

    /// The libraries Mira shows films and series of: films, series and mixed ones (Browsed of Core's LibrarySection).
    static func browsed(_ kind: String?) -> Bool { kind == nil || ["movies", "tvshows", "mixed"].contains(kind) }
    /// One to offer on Movies (`series` false) or on Shows: its own kind, or a mixed one (Holds of Core).
    static func holds(_ kind: String?, series: Bool) -> Bool { browsed(kind) && kind != (series ? "movies" : "tvshows") }
}

/// « Random » (point 19, mock-up A, 2026-12-02), as Core's RandomTitle: the page of a title drawn among the grid's
/// (its filters, library, favorites), nothing played. Jellyfin draws two (`sortBy=Random`, checked on 12.1 with a genre
/// and Favorites), and the one not opened last time is taken; never a collection's card.
enum RandomTitle {
    static let drawn = 2

    /// The grid's request in Jellyfin's random order, without collections, its search or its sort.
    static func parameters(_ query: BrowseQuery) -> [String: String?] {
        var asked = query.parameters
        let kinds = query.types.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty && $0 != "BoxSet" }
        asked["includeItemTypes"] = kinds.isEmpty ? "Movie,Series" : kinds.joined(separator: ",")
        asked["sortBy"] = "Random"
        asked["sortOrder"] = nil
        asked["searchTerm"] = nil
        return asked
    }

    /// The first drawn that is not the last one opened (else the only one), never a collection.
    static func pick(_ drawn: [Item], last: String?) -> Item? {
        let titles = drawn.filter { $0.type != "BoxSet" }
        return titles.first { $0.id.caseInsensitiveCompare(last ?? "") != .orderedSame } ?? titles.first
    }
}

/// When a grid of posters asks its next page: once one of its last `ahead` posters shows (about eight rows of three,
/// two screens on a phone), rather than when the very last one does, so that scrolling on finds the next ones there.
enum GridPaging {
    static let ahead = 24

    /// The poster `id` is among the last `ahead` of `items`.
    static func asks(_ id: String, in items: [Item]) -> Bool {
        items.suffix(ahead).contains { $0.id == id }
    }
}

extension JellyfinClient {
    /// One page of titles; the first with how many there are in all (Jellyfin counts them again for each page asked
    /// with it, and the next pages only add to the grid).
    func browse(_ query: BrowseQuery, start: Int, limit: Int = 60) async throws -> ItemList {
        try await get("Items", query.parameters.merging([
            "userId": userId, "startIndex": String(start), "limit": String(limit), "enableTotalRecordCount": start == 0 ? "true" : "false",
            "fields": "ChildCount,RecursiveItemCount", "enableImageTypes": "Primary,Backdrop,Thumb,Logo", "imageTypeLimit": "1",
        ]) { $1 })
    }

    /// « Random »: two titles of the grid drawn by Jellyfin (RandomTitle).
    func random(_ query: BrowseQuery) async throws -> [Item] {
        let list: ItemList = try await get("Items", RandomTitle.parameters(query).merging([
            "userId": userId, "limit": String(RandomTitle.drawn), "enableImageTypes": "Primary,Backdrop,Thumb,Logo", "imageTypeLimit": "1",
            "enableTotalRecordCount": "false",
        ]) { $1 })
        return list.items ?? []
    }

    /// The account's libraries of films (« movies »), series (« tvshows ») and mixed ones (Library.browsed).
    func libraries() async throws -> [Library] {
        let views: ItemList = try await get("UserViews", ["userId": userId])
        return (views.items ?? []).compactMap { view in
            guard Library.browsed(view.collectionType) else { return nil }
            return Library(id: view.id, name: view.name ?? "", kind: view.collectionType)
        }
    }

    /// Studios by their name, for Search (StudiosAsync of Core): 12 at most.
    func studios(_ text: String) async throws -> [Item] {
        try await get("Studios", ["userId": userId, "searchTerm": text, "limit": "12", "enableImages": "false", "enableTotalRecordCount": "false"], as: ItemList.self).items ?? []
    }

    /// The genres of the titles of a kind (Items/Filters2).
    func genres(_ types: String) async throws -> [String] {
        struct Filters: Decodable, Sendable { struct Genre: Decodable, Sendable { var name: String? }; var genres: [Genre]? }
        let filters: Filters = try await get("Items/Filters2", ["userId": userId, "includeItemTypes": types, "recursive": "true"])
        return (filters.genres ?? []).compactMap(\.name)
    }

    /// The years titles of a kind came out, newest first.
    func years(_ types: String) async throws -> [String] {
        let list: ItemList = try await get("Years", [
            "userId": userId, "includeItemTypes": types, "recursive": "true", "enableImages": "false", "sortBy": "SortName", "sortOrder": "Descending",
        ])
        return (list.items ?? []).compactMap(\.name)
    }

    /// Actors and directors by their name, for Search: those of the titles this account can see.
    func persons(_ text: String) async throws -> [Item] {
        try await get("Persons", ["userId": userId, "searchTerm": text, "limit": "12", "enableImageTypes": "Primary"], as: ItemList.self).items ?? []
    }

    /// Episodes by their own name, for Search (those Jellyfin lists as missing left out).
    func searchEpisodes(_ text: String) async throws -> [Item] {
        try await get("Items", [
            "userId": userId, "recursive": "true", "includeItemTypes": "Episode", "searchTerm": text, "limit": "12", "isMissing": "false",
            "enableImageTypes": "Primary,Backdrop,Thumb", "imageTypeLimit": "1", "enableTotalRecordCount": "false",
        ], as: ItemList.self).items ?? []
    }
}
