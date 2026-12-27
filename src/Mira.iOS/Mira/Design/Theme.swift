import SwiftUI
import UIKit

/// Mira's palette: the tokens of Mira web (`:root` of app.css) and of Mira for Windows (Themes/Cinema.xaml), same
/// names. Dark only, as everywhere else in Mira.
enum Palette {
    /// True black: the screen off on an OLED (ogsas, 2026-11-12).
    static let bg = Color(hex: 0x000000)
    static let surface = Color(hex: 0x111111)
    static let raised = Color(hex: 0x1C1C1C)
    static let raised2 = Color(hex: 0x242424)
    /// Edges of cards and menus; 3:1 on black with « Increase Contrast » (the fields' edge, FieldEdge on Windows).
    static let line = Color(hex: 0x2A2A2A, increased: 0x666666)
    /// The edge of a chosen cell, the hall's monograms and the outline of the Top 10's ranks on Discover (LineStrong on
    /// Windows and the Mac): never for text that must be read.
    static let lineStrong = Color(hex: 0x3F3F3F)
    // Neutral greys, R = G = B, the values of Windows (ogsas, 2026-10-31: a blue tint shows on an OLED screen).
    static let ink = Color(hex: 0xF5F5F5)
    static let muted = Color(hex: 0xA3A3A3, increased: 0xE5E5E5)
    /// Small labels and hints: the dimmest text that still reads at 4.5:1 on Mira's surfaces (Faint on Windows).
    static let faint = Color(hex: 0x8C8C8C, increased: 0xD6D6D6)
    /// Never for text: glyphs and dots only (Dim on Windows).
    static let dim = Color(hex: 0x757575)
    static let accent = Color(hex: 0xF5F5F5)
    static let onAccent = Color(hex: 0x121212)
    static let danger = Color(hex: 0xF3AD99)
    static let warning = Color(hex: 0xD5B787)
    /// Something going well: in a group of Watch together (Success of Mira for Windows).
    static let success = Color(hex: 0x86C6A2)
    /// The track of a progress line under its light fill: dark over artwork (ProgressTrack on Windows and the Mac).
    static let progressTrack = Color.black.opacity(0.55)
    /// The same on the page itself, where a dark one can't be seen (ProgressTrackPage on Windows).
    static let progressTrackPage = Color.white.opacity(0.22)
}

/// Mira's radii, the names and values of Windows' `Cinema.xaml` (`tests/fixtures/design-tokens.json`): a field or a
/// key, a button, a card or a poster, a menu, a popover, a sheet.
enum Radius {
    static let small: CGFloat = 6
    static let control: CGFloat = 10
    static let card: CGFloat = 12
    static let menu: CGFloat = 14
    static let popover: CGFloat = 16
    static let sheet: CGFloat = 20
}

extension Color {
    init(hex: UInt32) {
        self.init(.sRGB, red: Double(hex >> 16 & 0xFF) / 255, green: Double(hex >> 8 & 0xFF) / 255, blue: Double(hex & 0xFF) / 255)
    }

    /// A colour that brightens with « Increase Contrast » (Accessibility, Display & Text Size), as Windows' high
    /// contrast and the Mac's « Increase contrast » do: secondary text as bright as the rest, edges at 3:1.
    init(hex: UInt32, increased: UInt32) {
        self.init(uiColor: UIColor { traits in
            let value = traits.accessibilityContrast == .high ? increased : hex
            return UIColor(red: CGFloat(value >> 16 & 0xFF) / 255, green: CGFloat(value >> 8 & 0xFF) / 255, blue: CGFloat(value & 0xFF) / 255, alpha: 1)
        })
    }
}

/// Nunito, Mira's typeface (the Latin subset of Mira web), scaled with Dynamic Type from each text style's size.
enum MiraFont {
    static func regular(_ size: CGFloat, _ style: Font.TextStyle) -> Font { .custom("Nunito-Regular", size: size, relativeTo: style) }
    static func semibold(_ size: CGFloat, _ style: Font.TextStyle) -> Font { .custom("Nunito-SemiBold", size: size, relativeTo: style) }
    static func bold(_ size: CGFloat, _ style: Font.TextStyle) -> Font { .custom("Nunito-Bold", size: size, relativeTo: style) }
    static func extraBold(_ size: CGFloat, _ style: Font.TextStyle) -> Font { .custom("Nunito-ExtraBold", size: size, relativeTo: style) }

    static let largeTitle = extraBold(34, .largeTitle)
    static let title = extraBold(28, .title)
    static let section = bold(21, .title3)
    static let headline = bold(17, .headline)
    static let body = regular(17, .body)
    static let callout = semibold(16, .callout)
    static let subheadline = semibold(15, .subheadline)
    static let footnote = semibold(13, .footnote)

    /// The navigation bars' titles in Nunito too. Only their text: the bars keep the system's Liquid Glass.
    @MainActor static func applyToNavigationBars() {
        let bar = UINavigationBar.appearance()
        if let large = UIFont(name: "Nunito-ExtraBold", size: 34) {
            bar.largeTitleTextAttributes = [.font: UIFontMetrics(forTextStyle: .largeTitle).scaledFont(for: large)]
        }
        if let inline = UIFont(name: "Nunito-Bold", size: 17) {
            bar.titleTextAttributes = [.font: UIFontMetrics(forTextStyle: .headline).scaledFont(for: inline)]
        }
    }
}

/// A symbol in a box of its own: the column before a row's words (Settings, the home), a round button, a badge on a
/// poster. Symbol and box grow with the text, together, up to the largest size outside Accessibility, as the tab bar and
/// a title's round buttons do: in a box that stayed the same, it came out of its row or its circle at the large sizes.
struct BoxedSymbol: View {
    let name: String
    var side: CGFloat = 26
    /// As high as it is wide, for a circle.
    var square = false

    var body: some View { Box(name: name, side: side, square: square).dynamicTypeSize(...DynamicTypeSize.xxxLarge) }

    /// Apart: the measure has to read the size that `body` limits.
    private struct Box: View {
        let name: String
        let square: Bool
        @ScaledMetric private var side: CGFloat

        init(name: String, side: CGFloat, square: Bool) {
            self.name = name
            self.square = square
            _side = ScaledMetric(wrappedValue: side, relativeTo: .body)
        }

        var body: some View { Image(systemName: name).frame(width: side, height: square ? side : nil) }
    }
}

/// Mira's mark, the « m » of its icon (mark.svg of Mira web), drawn in a 24 × 24 box.
struct MiraMark: Shape {
    func path(in rect: CGRect) -> Path {
        let p = Self.place(in: rect)
        var path = Path()
        path.move(to: p(6.3, 16.5))
        path.addLine(to: p(6.3, 10.6))
        path.addCurve(to: p(12, 10.6), control1: p(6.3, 6.3), control2: p(12, 6.3))
        path.addLine(to: p(12, 15.6))
        path.move(to: p(12, 10.6))
        path.addCurve(to: p(17.7, 10.6), control1: p(12, 6.3), control2: p(17.7, 6.3))
        path.addLine(to: p(17.7, 16.5))
        return path.strokedPath(StrokeStyle(lineWidth: Self.lineWidth(in: rect), lineCap: .round, lineJoin: .round))
    }

    /// The width of the mark's line in `rect`.
    nonisolated static func lineWidth(in rect: CGRect) -> CGFloat { 2.65 * min(rect.width, rect.height) / 24 }

    /// The middle of the mark's line as one pen would draw it, without lifting: up the first leg, over the first arch,
    /// down the middle leg and back up it, over the second arch, down the last leg (Mira's opening writes it so).
    nonisolated static func pen(in rect: CGRect) -> Path {
        let p = place(in: rect)
        var path = Path()
        path.move(to: p(6.3, 16.5))
        path.addLine(to: p(6.3, 10.6))
        path.addCurve(to: p(12, 10.6), control1: p(6.3, 6.3), control2: p(12, 6.3))
        path.addLine(to: p(12, 15.6))
        path.addLine(to: p(12, 10.6))
        path.addCurve(to: p(17.7, 10.6), control1: p(12, 6.3), control2: p(17.7, 6.3))
        path.addLine(to: p(17.7, 16.5))
        return path
    }

    /// A point of the 24 × 24 box, in `rect`: the box centred, as large as fits.
    nonisolated private static func place(in rect: CGRect) -> (CGFloat, CGFloat) -> CGPoint {
        let s = min(rect.width, rect.height) / 24
        let x0 = rect.midX - 12 * s, y0 = rect.midY - 12 * s
        return { x, y in CGPoint(x: x0 + x * s, y: y0 + y * s) }
    }
}

/// The middle of the mark's line, one stroke (MiraMark.pen): what Mira's opening trims and strokes.
struct MiraPen: Shape {
    func path(in rect: CGRect) -> Path { MiraMark.pen(in: rect) }
}

/// The app's icon as a view: the mark on the icon's dark gradient, rounded like an icon of the Home Screen.
struct MiraIcon: View {
    var size: CGFloat = 72
    var body: some View {
        RoundedRectangle(cornerRadius: size * 0.225, style: .continuous)
            .fill(LinearGradient(colors: [Color(hex: 0x262626), Color(hex: 0x0E0E0E)], startPoint: .top, endPoint: .bottom))
            .overlay { MiraMark().fill(Palette.accent).padding(size * 0.02) }
            .overlay { RoundedRectangle(cornerRadius: size * 0.225, style: .continuous).strokeBorder(.white.opacity(0.08), lineWidth: 1) }
            .frame(width: size, height: size)
            .accessibilityHidden(true)
    }
}

/// Buttons side by side, or one under the other when they do not fit (the largest text sizes, a long language name):
/// never a label cut in the middle.
struct ChipRow<Content: View>: View {
    @ViewBuilder let content: Content

    var body: some View {
        ViewThatFits(in: .horizontal) {
            HStack(spacing: 10) { content }
            VStack(alignment: .leading, spacing: 10) { content }
        }
    }
}

extension View {
    /// A picture at the top of a page that follows a pull down: it grows from its bottom edge to fill what opens above
    /// it, never a black gap. Measured against the nearest vertical scroll view (0 at rest, the page's top).
    func stretchesWhenPulled(height: CGFloat) -> some View {
        visualEffect { content, proxy in
            let pulled = max(0, proxy.frame(in: .scrollView(axis: .vertical)).minY)
            return content.scaleEffect(pulled > 0 ? (height + pulled) / max(1, height) : 1, anchor: .bottom)
        }
    }
}
