import Foundation
import Testing
@testable import Mira

@Suite("Films et Séries relus en place")
struct GridWatchTests {
    private let start = Date(timeIntervalSinceReferenceDate: 1000)
    private func at(_ seconds: TimeInterval) -> Date { start.addingTimeInterval(seconds) }

    @Test("De retour sur la page plus d'une minute après : relue, un titre a pu s'ajouter (B3-8)")
    func old() {
        var grid = GridWatch()
        // Its first page is being asked: nothing to read again.
        #expect(!grid.old(start))
        grid.read(asked: start)
        // Back from a title's page at once: the grid stays as it was (audit I1-1).
        #expect(!grid.old(at(20)))
        #expect(grid.old(at(61)))
        grid.read(asked: at(61))
        #expect(!grid.old(at(100)))
    }

    @Test("Un téléchargement fini : relue tout de suite, puis le temps que Jellyfin range le titre (A6-6)")
    func arrived() {
        var grid = GridWatch()
        grid.read(asked: start)
        grid.saw(["a", "b"], at: at(5))
        #expect(!grid.due(at(5)))
        // « a » is done: Jellyfin has it a minute or more later.
        grid.saw(["b"], at: at(25))
        #expect(grid.due(at(25)))
        grid.read(asked: at(25))
        #expect(!grid.due(at(45)))
        #expect(grid.due(at(85)))
        grid.read(asked: at(85))
        #expect(!grid.due(at(105)))
        #expect(grid.due(at(145)))
        grid.read(asked: at(145))
        #expect(grid.due(at(265)))
        grid.read(asked: at(265))
        #expect(!grid.due(at(10_000)))
        // One more to come: nothing left the page.
        grid.saw(["b", "c"], at: at(300))
        #expect(!grid.due(at(300)))
    }

    @Test("Fini pendant qu'on suivait la page Téléchargements : vu au retour, une seule relecture pour tout ce qui était dû")
    func arrivedElsewhere() {
        var grid = GridWatch()
        grid.read(asked: start)
        grid.saw(["a"], at: at(5))
        // Away for a while; the page's own memory of its cards says that one left.
        grid.saw([], at: at(300))
        #expect(grid.due(at(300)))
        grid.read(asked: at(300))
        #expect(!grid.due(at(310)))
        // Its tab left before the later readings: one makes up for those missed.
        #expect(grid.due(at(900)))
        grid.read(asked: at(900))
        #expect(!grid.due(at(900)))
    }

    @Test("Une lecture ou une marque pendant qu'une autre page était devant : due jusqu'à une relecture qui répond")
    func changed() {
        var grid = GridWatch()
        grid.read(asked: start)
        grid.changed(at: at(10))
        #expect(grid.due(at(10)))
        // Asked before the change: its answer may not have it.
        grid.read(asked: at(9))
        #expect(grid.due(at(11)))
        grid.read(asked: at(11))
        #expect(!grid.due(at(12)))
    }
}
