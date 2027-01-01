import Testing
@testable import Mira

@Suite("Ombre sous l'heure")
struct TopShadeTests {
    /// The straight fade it replaces: .85 at the edge, gone 12 points under the status bar.
    func before(_ points: Double, statusBar: Double) -> Double { 0.85 * max(0, 1 - points / (statusBar + 12)) }
    func now(_ points: Double, statusBar: Double) -> Double { TopShade.black(points / (statusBar + TopShade.below)) }

    @Test("Aussi sombre qu'avant derrière l'heure, avec ou sans encoche", arguments: [62.0, 59, 47, 20])
    func behindTheTime(statusBar: Double) {
        // The time is in the middle of the bar, a little lower beside a Dynamic Island.
        for points in [statusBar * 0.5, statusBar * 0.55] {
            #expect(now(points, statusBar: statusBar) >= before(points, statusBar: statusBar))
        }
    }

    @Test("Elle se fond sans ligne là où elle finit")
    func noLine() {
        let values = (0...50).map { TopShade.black(Double($0) / 50) }
        let steps = zip(values, values.dropFirst()).map { $0 - $1 }
        #expect(steps.allSatisfy { $0 >= 0 })
        #expect(values.last == 0 && TopShade.black(2) == 0)
        #expect(steps.last! < steps.max()! / 10)
    }
}
