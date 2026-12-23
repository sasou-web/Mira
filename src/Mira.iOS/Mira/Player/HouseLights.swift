import SwiftUI
import UIKit

/// A playback opening on the title's own picture, its lights down, in place of a black screen (decision of 2026-12-23,
/// as Windows and the Mac: Core's HouseLights). The title is already written at the top with the controls. Once the
/// video is there the picture goes to black, and the video rises from it: never the two one through the other.
/// With « Reduce Motion », or without a picture, the player opens as before.
@MainActor @Observable
final class HouseLights {
    /// Seconds: the player before, then the picture, to black; the video from black; the picture as it comes.
    nonisolated static let out = 0.15, rise = 0.32, coming = 0.26
    /// How bright the picture is, as on Windows; more under the controls, which darken it themselves.
    nonisolated static let dimmed = 0.42, underControls = 0.6

    /// The black over the video, 0 to 1.
    private(set) var black: Double = 0
    private(set) var image: UIImage?
    private(set) var lit = false
    /// The picture at rest, from a little larger.
    private(set) var settled = false
    /// A title is waited for, and whether its stream is the player's by now (before, the last one may still show).
    @ObservationIgnored private(set) var waiting = false
    @ObservationIgnored private(set) var attached = false
    @ObservationIgnored private var run = 0

    /// Down, until `raise`. `over`: another title was playing, and goes to black first. False: nothing to show, as before.
    @discardableResult
    func lower(_ url: URL?, over: Bool, still: Bool = UIAccessibility.isReduceMotionEnabled,
               load: @escaping @Sendable (URL) async -> UIImage? = { await ImagePipeline.shared.image($0, pixels: 1920) }) -> Bool {
        run += 1
        let mine = run
        guard let url, !still else {
            clear()
            return false
        }
        waiting = true
        attached = false
        withAnimation(over ? .easeOut(duration: Self.out) : nil) {
            black = 1
            lit = false
        }
        Task {
            async let loaded = load(url)
            if over { try? await Task.sleep(for: .seconds(Self.out)) }
            let picture = await loaded
            guard let picture, run == mine, waiting else { return }
            settled = false
            image = picture
            // A frame with the picture there, dark: what follows moves from it.
            try? await Task.sleep(for: .milliseconds(16))
            guard run == mine, waiting else { return }
            withAnimation(.easeInOut(duration: Self.coming)) { lit = true }
            withAnimation(.easeOut(duration: 0.9)) { settled = true }
        }
        return true
    }

    /// The title waited for is in the player: its first picture may raise the lights.
    func attach() { attached = true }

    /// The video is there.
    func raise() {
        guard waiting else { return }
        waiting = false
        run += 1
        let mine = run, shown = lit
        withAnimation(.easeOut(duration: Self.out)) { lit = false }
        Task {
            if shown { try? await Task.sleep(for: .seconds(Self.out)) }
            guard run == mine else { return }
            image = nil
            withAnimation(.easeOut(duration: Self.rise)) { black = 0 }
        }
    }

    /// Nothing over the video, at once.
    func clear() {
        run += 1
        waiting = false
        black = 0
        lit = false
        image = nil
    }
}

/// Over the video, under the controls.
struct HouseLightsView: View {
    let lights: HouseLights
    /// The controls show, and darken what is under them.
    let controls: Bool

    var body: some View {
        ZStack {
            Color.black.opacity(lights.black)
            Color.clear
                .overlay {
                    if let image = lights.image {
                        Image(uiImage: image).resizable().scaledToFill().transition(.identity)
                    }
                }
                .scaleEffect(lights.settled ? 1 : 1.03)
                .clipped()
                .opacity(lights.lit ? (controls ? HouseLights.underControls : HouseLights.dimmed) : 0)
        }
        .ignoresSafeArea()
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}
