import Foundation
import Observation
import Synchronization
import Testing
@testable import Mira

/// The sleep timer as the player reads it, twice a second (AppModel.sleepOver).
@Suite("Minuterie lue par le lecteur")
@MainActor
struct SleepOverTests {
    @Test("Lue sans rien réécrire tant qu’elle n’est pas finie : le menu « … » d’une fiche ne se redessine pas sous le doigt")
    func readsWithoutWriting() {
        let app = AppModel(), now = Date(timeIntervalSince1970: 1_000_000)
        let drawn = Mutex(0)
        func watch() {
            withObservationTracking { _ = app.sleep.chosen } onChange: { drawn.withLock { $0 += 1 } }
        }
        watch()
        #expect(!app.sleepOver(now))
        #expect(drawn.withLock { $0 } == 0, "Off, it draws again whatever shows it")
        app.sleep.choose(15, now: now)
        watch()
        let before = drawn.withLock { $0 }
        #expect(!app.sleepOver(now.addingTimeInterval(60)))
        #expect(drawn.withLock { $0 } == before, "Not over yet, it draws again whatever shows it")
        #expect(app.sleepOver(now.addingTimeInterval(15 * 60)))
        #expect(app.sleep.chosen == nil && drawn.withLock { $0 } == before + 1)
        #expect(!app.sleepOver(now.addingTimeInterval(16 * 60)), "Once only")
    }
}
