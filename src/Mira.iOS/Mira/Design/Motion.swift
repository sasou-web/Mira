import SwiftUI

/// Mira's pace, with the names Windows and the Mac give it (`Views/Motion.cs` on both): four durations, two curves, one
/// rise. And the one way an animation or a sliding entrance goes through, so that « Reduce Motion » holds everywhere:
/// with it, an animation becomes none and a slide becomes a fade.
enum Motion {
    /// A press, a small change of state.
    static let quick: Double = 0.14
    /// A fade, an element that appears.
    static let normal: Double = 0.2
    /// A page, a sheet.
    static let slow: Double = 0.3
    /// The banner and the opening, the longest.
    static let banner: Double = 0.4
    /// How far an element rises as it comes in.
    static let rise: CGFloat = 12

    /// Something comes in: fast, then settles (Windows' `Motion.Enter`).
    static func enter(_ duration: Double = normal) -> Animation { .timingCurve(0.16, 1, 0.3, 1, duration: duration) }
    /// Something leaves: slow, then goes (Windows' `Motion.Exit`).
    static func exit(_ duration: Double = quick) -> Animation { .timingCurve(0.32, 0, 0.67, 0, duration: duration) }
}

extension View {
    /// `animation(_:value:)`, none with « Reduce Motion ».
    func motion<Value: Equatable>(_ animation: Animation?, value: Value) -> some View {
        modifier(MotionAnimation(animation: animation, value: value))
    }
}

extension AnyTransition {
    /// `.move(edge:)` with a fade, a fade alone with « Reduce Motion ».
    static func arrive(from edge: Edge) -> AnyTransition { AnyTransition(Slide(edge: edge)) }
    /// `.scale` with a fade, a fade alone with « Reduce Motion ».
    static var grow: AnyTransition { AnyTransition(Grow()) }
}

/// Runs `change` animated, or not at all animated with « Reduce Motion ».
@MainActor func withMotion(_ reduced: Bool, _ animation: Animation, _ change: () -> Void) {
    if reduced { change() } else { withAnimation(animation, change) }
}

private struct MotionAnimation<Value: Equatable>: ViewModifier {
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let animation: Animation?
    let value: Value

    func body(content: Content) -> some View { content.animation(reduceMotion ? nil : animation, value: value) }
}

private struct Slide: Transition {
    let edge: Edge

    func body(content: Content, phase: TransitionPhase) -> some View {
        content.modifier(SlideShift(edge: edge, away: !phase.isIdentity))
    }
}

private struct SlideShift: ViewModifier {
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let edge: Edge
    let away: Bool

    func body(content: Content) -> some View {
        let moved = away && !reduceMotion
        let edge = edge
        return content
            .visualEffect { view, geometry in
                // As `.move(edge:)`: the whole of its own size, towards that edge.
                let size = geometry.size
                return view.offset(
                    x: !moved ? 0 : edge == .leading ? -size.width : edge == .trailing ? size.width : 0,
                    y: !moved ? 0 : edge == .top ? -size.height : edge == .bottom ? size.height : 0)
            }
            .opacity(away ? 0 : 1)
    }
}

private struct Grow: Transition {
    func body(content: Content, phase: TransitionPhase) -> some View {
        content.modifier(GrowScale(away: !phase.isIdentity))
    }
}

private struct GrowScale: ViewModifier {
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let away: Bool

    func body(content: Content) -> some View {
        content.scaleEffect(away && !reduceMotion ? 0.01 : 1).opacity(away ? 0 : 1)
    }
}
