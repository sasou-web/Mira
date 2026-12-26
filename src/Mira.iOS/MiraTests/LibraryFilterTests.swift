import Foundation
import Testing
@testable import Mira

/// Filters of Films and Shows beyond genre, year and progress: tests/fixtures/filters.json, shared with Core
/// (LibraryFilters, CatalogQuery).
@Suite("Filtres de la bibliothèque")
struct LibraryFilterTests {
    private final class Bundled {}

    private func fixture() throws -> [String: Any] {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "filters", withExtension: "json"))
        return try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
    }

    private static let names = ["is4K", "isHd", "audioLanguages", "subtitleLanguages", "hasSubtitles", "minCommunityRating", "isPlayed"]

    @Test("4K, HD, langues, sous-titres et note dans la requête de Jellyfin, ensemble")
    func queries() throws {
        let rows = try #require(try fixture()["queries"] as? [[String: Any]])
        #expect(!rows.isEmpty)
        for row in rows {
            let choices = try #require(row["choices"] as? [String: Any])
            let wanted = try #require(row["parameters"] as? [String: String])
            var query = BrowseQuery(types: "Movie")
            query.quality = choices["quality"] as? String
            query.audio = choices["audio"] as? String
            query.subtitles = choices["subtitles"] as? String
            query.minRating = choices["rating"] as? Int
            query.played = choices["played"] as? Bool
            var asked: [String: String] = [:]
            for (name, value) in query.parameters where Self.names.contains(name) {
                if let value { asked[name] = value }
            }
            #expect(asked == wanted, "\(choices)")
            #expect(query.filtered == !choices.isEmpty, "\(choices)")
        }
    }

    @Test("Tris : plus courts d'abord, ex æquo de A à Z, séries par leur dernier épisode vu")
    func sorts() throws {
        let rows = try #require(try fixture()["sort"] as? [[String: String]])
        #expect(!rows.isEmpty)
        for row in rows {
            let types = try #require(row["types"])
            let sort = try #require(row["sort"])
            var query = BrowseQuery(types: types)
            query.sort = try #require(BrowseQuery.Sort(rawValue: sort))
            let parameters = query.parameters
            for name in ["sortBy", "sortOrder"] {
                #expect((parameters[name] ?? nil) == row[name], "\(row) → \(name)")
            }
        }
    }

    /// As Core's CatalogQuery (LibraryTests.cs, « Studios »): a studio Jellyfin has no page for yet is found by its name only.
    @Test("Un studio demandé par son numéro et par son nom")
    func studioByName() {
        var query = BrowseQuery(types: "Movie,Series")
        query.studioName = "Toei & Co, Arts"
        #expect((query.parameters["studios"] ?? nil) == nil)
        query.studio = "st 1"
        #expect((query.parameters["studioIds"] ?? nil) == "st 1" && (query.parameters["studios"] ?? nil) == "Toei & Co, Arts")
        for name in ["A|B", " ", ""] {
            query.studioName = name
            #expect((query.parameters["studios"] ?? nil) == nil, "« \(name) »")
        }
    }

    /// Jellyfin 12.1 with « Group movies into collections » (or shows) on lists a collection in place of its titles
    /// unless asked not to, for Movie or Series alone sorted by date added, name, year or last played.
    @Test("Chaque film et chaque série, même sur un serveur qui les regroupe en collections")
    func noCollections() {
        for types in ["Movie", "Series", "Movie,Series"] {
            for sort in BrowseQuery.Sort.allCases {
                var query = BrowseQuery(types: types)
                query.sort = sort
                #expect((query.parameters["collapseBoxSetItems"] ?? nil) == "false", "\(types) \(sort)")
                query.audio = "fr"
                #expect((query.parameters["collapseBoxSetItems"] ?? nil) == "false", "\(types) \(sort) audio")
            }
        }
    }

    /// Home's rows too: the latest titles (of every library, of one) and the favourites.
    @Test("Les rangées de l'Accueil : chaque film et chaque série, même sur un serveur qui les regroupe en collections")
    func homeRowsNoCollections() {
        for favorites in [false, true] {
            for library in [nil, "library-1"] as [String?] {
                let asked = JellyfinClient.homeRow(favorites: favorites, library: library, limit: 24)
                #expect((asked["collapseBoxSetItems"] ?? nil) == "false", "\(favorites) \(library ?? "all")")
                #expect((asked["parentId"] ?? nil) == library && (asked["isFavorite"] ?? nil) == (favorites ? "true" : nil))
                #expect((asked["includeItemTypes"] ?? nil) == (favorites ? "Movie,Series,BoxSet" : "Movie,Series"), "Your favorites lists the collections made favourites too")
            }
        }
    }

    @Test("« Recently watched » seulement pour les films ou les séries, comme CatalogQuery.Offered")
    func playedOffered() {
        #expect(BrowseQuery.offered(.played, types: "Movie") && BrowseQuery.offered(.played, types: "Series"))
        #expect(!BrowseQuery.offered(.played, types: "Movie,Series"))
        #expect(BrowseQuery.Sort.allCases.filter { $0 != .played }.allSatisfy { BrowseQuery.offered($0, types: "Movie,Series") })
    }

    @Test("Langues seulement avec Jellyfin 12 ou plus")
    func languages() throws {
        let rows = try #require(try fixture()["languages"] as? [[Any]])
        for row in rows {
            let version = row[0] as? String
            let wanted = try #require(row[1] as? Bool)
            #expect(LibraryFilters.languagesSupported(version) == wanted, "\(version ?? "null")")
            // A series' files are its episodes': before 12, Jellyfin looks at none of them (0 series in 4K, all in SD).
            #expect(LibraryFilters.filesSupported(version, types: "Movie"), "\(version ?? "null")")
            #expect(LibraryFilters.filesSupported(version, types: "Series") == wanted, "\(version ?? "null")")
            #expect(LibraryFilters.filesSupported(version, types: "Movie,Series") == wanted, "\(version ?? "null")")
        }
        let offered = try #require(try fixture()["offered"] as? [String: Any])
        #expect(LibraryFilters.languages.map(\.key) == offered["audio"] as? [String])
        #expect(LibraryFilters.ratings == offered["ratings"] as? [Int])
    }

    @Test("Épisodes à voir sur l'affiche d'une série commencée, rien avant ni une fois toute vue (EpisodesToWatch de Core)")
    func episodesToWatch() throws {
        func item(_ json: String) throws -> Item { try JSON.decoder.decode(Item.self, from: Data(json.utf8)) }
        let started = try item(#"{"Id":"s1","Name":"Title","Type":"Series","UserData":{"PlayedPercentage":33.3,"UnplayedItemCount":2,"Played":false}}"#)
        #expect(started.episodesToWatch == 2 && started.episodesToWatchBadge == "2")
        #expect(try item(#"{"Id":"s2","Name":"Title","Type":"Series","UserData":{"PlayedPercentage":95,"UnplayedItemCount":1}}"#).episodesToWatch == 1)
        #expect(try item(#"{"Id":"s3","Name":"Title","Type":"Series","UserData":{"PlayedPercentage":1,"UnplayedItemCount":1040}}"#).episodesToWatchBadge == "99+")
        for json in [#"{"Id":"s4","Name":"Title","Type":"Series","UserData":{"PlayedPercentage":0,"UnplayedItemCount":12}}"#,
                     #"{"Id":"s5","Name":"Title","Type":"Series","UserData":{"UnplayedItemCount":12}}"#,
                     #"{"Id":"s6","Name":"Title","Type":"Series","UserData":{"PlayedPercentage":100,"UnplayedItemCount":0,"Played":true}}"#,
                     #"{"Id":"m1","Name":"Title","Type":"Movie","UserData":{"PlayedPercentage":40,"UnplayedItemCount":1}}"#] {
            let shown = try item(json)
            #expect(shown.episodesToWatch == nil && shown.episodesToWatchBadge == nil, "\(json)")
        }
    }

    @Test("Bibliothèques : films, séries et mixtes ; musique, photos, livres jamais (LibrarySection de Core)")
    func libraries() {
        let shown: [String?] = [nil, "movies", "tvshows", "mixed"]
        let hidden: [String?] = ["music", "homevideos", "photos", "books", "livetv", "musicvideos", "boxsets", "playlists"]
        #expect(shown.allSatisfy(Library.browsed) && !hidden.contains(where: Library.browsed))
        #expect(Library.holds("movies", series: false) && !Library.holds("movies", series: true))
        #expect(Library.holds("tvshows", series: true) && !Library.holds("tvshows", series: false))
        #expect(Library.holds(nil, series: false) && Library.holds("mixed", series: true) && !Library.holds("music", series: false))
    }
}
