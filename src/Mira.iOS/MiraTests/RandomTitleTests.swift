import Foundation
import Testing
@testable import Mira

/// « Random » (point 19), as Core's RandomTitle: the grid's request in Jellyfin's random order, and the title opened.
@Suite("Au hasard")
struct RandomTitleTests {
    @Test("la requête de la grille, au hasard, sans collection, sans recherche ni ordre")
    func parameters() {
        var query = BrowseQuery(types: "Movie,Series,BoxSet")
        query.genre = "Comedy"
        query.favorite = true
        query.search = "brume"
        let asked = RandomTitle.parameters(query)
        #expect(asked["includeItemTypes"] == "Movie,Series")
        #expect(asked["sortBy"] == "Random")
        #expect(asked["sortOrder"] ?? nil == nil)
        #expect(asked["searchTerm"] ?? nil == nil)
        #expect(asked["genres"] == "Comedy")
        #expect(asked["isFavorite"] == "true")
        #expect(asked["collapseBoxSetItems"] == "false")
        #expect(RandomTitle.parameters(BrowseQuery(types: "BoxSet"))["includeItemTypes"] == "Movie,Series")
    }

    @Test("jamais deux fois de suite le même titre, jamais une collection")
    func pick() {
        let a = Item(id: "a", type: "Movie"), b = Item(id: "b", type: "Movie"), box = Item(id: "box", type: "BoxSet")
        #expect(RandomTitle.pick([a, b], last: "a")?.id == "b")
        #expect(RandomTitle.pick([a, b], last: "B")?.id == "a")
        #expect(RandomTitle.pick([a, b], last: nil)?.id == "a")
        #expect(RandomTitle.pick([a], last: "a")?.id == "a")
        #expect(RandomTitle.pick([box, a], last: nil)?.id == "a")
        #expect(RandomTitle.pick([box], last: nil) == nil)
        #expect(RandomTitle.pick([], last: nil) == nil)
    }
}
