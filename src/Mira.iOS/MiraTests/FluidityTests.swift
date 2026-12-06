import Foundation
import Testing
@testable import Mira

/// The fluidity pass of 2026-12-06 (lot 4): what can be held without a Jellyfin or a screen.
@Suite("Fluidité")
struct FluidityTests {
    private func titles(_ count: Int) -> [Item] { (0..<count).map { Item(id: "t\($0)") } }

    @Test("La page suivante est demandée quelques rangées avant la fin de la grille")
    func paging() {
        let items = titles(60)
        #expect(GridPaging.ahead == 24)
        #expect(GridPaging.asks("t59", in: items))
        #expect(GridPaging.asks("t36", in: items))
        #expect(!GridPaging.asks("t35", in: items))
        #expect(!GridPaging.asks("t0", in: items))
        #expect(!GridPaging.asks("ailleurs", in: items))
        // A short grid: every poster is among the last ones.
        #expect(GridPaging.asks("t0", in: titles(10)))
        #expect(!GridPaging.asks("t0", in: []))
    }

    @Test("L'accueil gardé : lu après ce qui a été écrit, effacé après un enregistrement")
    func keptHome() async {
        let account = "fluidite-\(UUID().uuidString)"
        let first = HomeContent(latest: [Item(id: "a")]), second = HomeContent(latest: [Item(id: "b")])
        HomeCache.store(first, userId: account)
        HomeCache.store(second, userId: account)
        // The newer Home, never the older one written over it.
        #expect(await HomeCache.read(userId: account) == second)
        // A sign-out's clear right after a save: nothing kept.
        HomeCache.store(first, userId: account)
        HomeCache.clear(userId: account)
        #expect(await HomeCache.read(userId: account) == nil)
    }

    @Test("Plusieurs titres d'un coup : aucun demandé, aucune requête")
    func noIds() async throws {
        // An address nothing answers at: an empty list is given without asking it.
        let client = JellyfinClient(server: URL(string: "http://127.0.0.1:9")!, device: DeviceIdentity(id: "d1", name: "iPhone", version: "0.9.26"), token: "t0k", userId: "u1")
        #expect(try await client.items(ids: []).isEmpty)
    }

    @Test("Une case d'aperçu identique pour deux instants voisins")
    func sameCell() throws {
        let info = TrickplayInfo(width: 320, height: 180, tileWidth: 10, tileHeight: 10, thumbnailCount: 100, interval: 10000)
        let set = TrickplaySet(itemId: "film", sourceId: "src", info: info)
        // A thumbnail every 10 s: a finger between 20 s and 29.9 s points at the same one.
        #expect(set.cell(20) == set.cell(29.9))
        #expect(set.cell(20) != set.cell(30))
    }
}
