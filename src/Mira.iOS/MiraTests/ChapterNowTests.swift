import Observation
import Synchronization
import Testing
@testable import Mira

/// The chapter playing as the player's « ⚙ » menu names it (PlayerModel.chapterNow).
@Suite("Chapitre en cours du lecteur")
@MainActor
struct ChapterNowTests {
    @Test("Le menu « ⚙ » d’un film en lecture ne se redessine pas sous le doigt, sauf quand le chapitre change")
    func drawnOnlyWhenTheChapterChanges() {
        let model = PlayerModel(), drawn = Mutex(0)
        func watch() {
            withObservationTracking { _ = model.chapterNow } onChange: { drawn.withLock { $0 += 1 } }
        }
        model.chapters = [(0, "Prologue"), (10, "Scales"), (20, nil)]
        watch()
        // The player's clock: four times a second.
        for tick in 0..<36 { model.set(\.time, Double(tick) / 4) }
        #expect(model.chapterNow == 0)
        #expect(drawn.withLock { $0 } == 0, "The time that moves draws the menu again")
        model.set(\.time, 10)
        #expect(model.chapterNow == 1 && drawn.withLock { $0 } == 1)
        // Back by hand, then another title in the same player: no chapter left behind.
        model.time = 3
        #expect(model.chapterNow == 0)
        model.time = 25
        #expect(model.chapterNow == 2)
        model.chapters = []
        #expect(model.chapterNow == 0)
        model.chapters = [(0, "Prologue"), (10, "Scales")]
        #expect(model.chapterNow == 1, "Chapters read once the film is under way: the one playing at once")
    }
}
