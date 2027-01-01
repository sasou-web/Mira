import SwiftUI

/// The black under the status bar, over the posters that scroll there: the time stays readable. It eases out as the shade
/// behind the player's bars on Windows does (Core's PlayerShades); a straight fade stopped on a line across a light poster.
struct TopShade: View {
    /// The status bar's height; the shade ends a little below it.
    let statusBar: CGFloat

    nonisolated static let below: CGFloat = 28

    /// The black at `y`, 0 at the screen's edge and 1 where the shade ends: as dark behind the time as the straight fade was.
    nonisolated static func black(_ y: Double) -> Double {
        let t = min(1, max(0, y))
        return 0.7 * (1 - t * t * (3 - 2 * t))
    }

    private static let stops = (0...24).map { step in
        let y = Double(step) / 24
        return Gradient.Stop(color: Palette.bg.opacity(black(y)), location: y)
    }

    var body: some View {
        LinearGradient(stops: Self.stops, startPoint: .top, endPoint: .bottom)
            .frame(height: statusBar + Self.below)
            .ignoresSafeArea(edges: .top)
            .allowsHitTesting(false)
            .accessibilityHidden(true)
    }
}
