import MediaAccessibility
import SwiftUI

/// iOS's own subtitle styles (iPhone Settings → Accessibility → Subtitles & Captioning), offered in the player: iOS draws
/// Jellyfin's subtitles with the one chosen, in every app, and Mira draws its own the same way (`CaptionLook`).
enum CaptionStyles {
    struct Style: Identifiable, Equatable, Sendable {
        let id: String
        let name: String
    }

    static var all: [Style] {
        (MACaptionAppearanceCopyProfileIDs() as? [String] ?? []).map { Style(id: $0, name: name($0)) }.filter { !$0.name.isEmpty }
    }

    /// The one in use. Apple's header promises one, WebKit expects none at times: read as such.
    static var active: String {
        let id: CFString? = MACaptionAppearanceCopyActiveProfileID()
        return id.map { $0 as String } ?? ""
    }

    static func choose(_ id: String) {
        MACaptionAppearanceSetActiveProfileID(id as CFString)
    }

    private static func name(_ id: String) -> String {
        let name: CFString? = MACaptionAppearanceCopyProfileName(id as CFString)
        return name.map { $0 as String } ?? ""
    }
}

/// iOS's styles as the player's menu shows them: asked once, away from the main thread, and again when they change. The
/// controls are made again each time they show: asked there, iOS would be asked over and over, on the main thread.
@MainActor @Observable
final class CaptionStyleList {
    static let shared = CaptionStyleList()

    private(set) var styles: [CaptionStyles.Style] = []
    private(set) var active = ""
    @ObservationIgnored private var watching = false

    func load() {
        guard !watching else { return }
        watching = true
        // For as long as Mira runs: never taken off.
        _ = NotificationCenter.default.addObserver(forName: CaptionLook.changed, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated { CaptionStyleList.shared.read() }
        }
        read()
    }

    /// Ticked at once; iOS then says it changed, and it is read again.
    func choose(_ id: String) {
        active = id
        CaptionStyles.choose(id)
    }

    private func read() {
        Task {
            let (all, used) = await Task.detached(priority: .utility) { (CaptionStyles.all, CaptionStyles.active) }.value
            styles = all
            active = used
        }
    }
}

/// How the subtitles Mira draws look: iOS's style in use, read again when it changes.
struct CaptionLook {
    enum Edge { case none, outline, shadow }

    var text = Color.white
    var background = Color.black.opacity(0.45)
    /// Around the background, iOS's « window ».
    var window = Color.clear
    var edge = Edge.shadow
    /// 1: Mira's own size.
    var scale = 1.0
    var font: CTFontDescriptor?

    static let changed = NSNotification.Name(kMACaptionAppearanceSettingsChangedNotification as String)

    static var current: CaptionLook {
        CaptionLook(
            text: Color(cgColor: MACaptionAppearanceCopyForegroundColor(.user, nil).takeRetainedValue()).opacity(MACaptionAppearanceGetForegroundOpacity(.user, nil)),
            background: Color(cgColor: MACaptionAppearanceCopyBackgroundColor(.user, nil).takeRetainedValue()).opacity(MACaptionAppearanceGetBackgroundOpacity(.user, nil)),
            window: Color(cgColor: MACaptionAppearanceCopyWindowColor(.user, nil).takeRetainedValue()).opacity(MACaptionAppearanceGetWindowOpacity(.user, nil)),
            edge: edge(MACaptionAppearanceGetTextEdgeStyle(.user, nil)),
            scale: scale(MACaptionAppearanceGetRelativeCharacterSize(.user, nil)),
            font: MACaptionAppearanceCopyFontDescriptorForStyle(.user, nil, .default).takeRetainedValue())
    }

    static func edge(_ style: MACaptionAppearanceTextEdgeStyle) -> Edge {
        switch style {
        case .uniform: .outline
        case .raised, .depressed, .dropShadow: .shadow
        default: .none
        }
    }

    /// iOS goes from half to twice; anything else is not a size.
    static func scale(_ relative: CGFloat) -> Double {
        relative.isFinite && relative > 0 ? min(max(relative, 0.5), 2) : 1
    }

    func font(size: CGFloat) -> Font {
        font.map { Font(CTFontCreateWithFontDescriptor($0, size, nil)) } ?? .system(size: size, weight: .semibold)
    }
}

/// One subtitle drawn by Mira, in iOS's style.
struct CaptionText: View {
    let text: String
    let look: CaptionLook
    /// The letters' height before the style's own size.
    let size: CGFloat

    var body: some View {
        let height = size * look.scale
        Text(verbatim: text)
            .font(look.font(size: height))
            .multilineTextAlignment(.center)
            .foregroundStyle(look.text)
            .modifier(CaptionEdge(edge: look.edge, width: max(1, height * 0.05)))
            .padding(.horizontal, 10)
            .padding(.vertical, 4)
            .background(look.background, in: .rect(cornerRadius: 6))
            .background { look.window.clipShape(.rect(cornerRadius: 10)).padding(-6) }
    }
}

private struct CaptionEdge: ViewModifier {
    let edge: CaptionLook.Edge
    let width: CGFloat

    func body(content: Content) -> some View {
        switch edge {
        case .none:
            content
        case .shadow:
            content.shadow(color: .black.opacity(0.9), radius: 2, y: 1)
        case .outline:
            // Four hard shadows, each of the ones before it: a whole edge around the letters, corners included.
            content
                .shadow(color: .black, radius: 0, x: width)
                .shadow(color: .black, radius: 0, x: -width)
                .shadow(color: .black, radius: 0, y: width)
                .shadow(color: .black, radius: 0, y: -width)
        }
    }
}
