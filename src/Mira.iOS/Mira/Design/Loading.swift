import SwiftUI

/// Something on its way, as Windows and the Mac show it: grey shapes where the content will be, breathing slowly.
/// Still with Reduce Motion.
struct Pulse: ViewModifier {
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var dim = false

    func body(content: Content) -> some View {
        content
            .opacity(dim ? 0.45 : 1)
            .onAppear {
                guard !reduceMotion else { return }
                withAnimation(.easeInOut(duration: 0.9).repeatForever(autoreverses: true)) { dim = true }
            }
    }
}

extension View {
    func pulsing() -> some View { modifier(Pulse()) }
}

/// A grid of posters still loading (Films, Shows, Search, a collection, a person): the grid's own columns, a poster
/// and its title's line each, in place of a lone spinner.
struct LoadingGrid: View {
    let count: Int
    let width: CGFloat
    var rows = 3

    var body: some View {
        LazyVGrid(columns: Array(repeating: GridItem(.fixed(width), spacing: 12, alignment: .top), count: max(1, count)), alignment: .leading, spacing: 18) {
            ForEach(0..<max(1, count) * rows, id: \.self) { _ in
                VStack(alignment: .leading, spacing: 8) {
                    RoundedRectangle(cornerRadius: Radius.card, style: .continuous).fill(Palette.raised).frame(width: width, height: width * 3 / 2)
                    RoundedRectangle(cornerRadius: 4, style: .continuous).fill(Palette.raised).frame(width: width * 0.7, height: 12)
                }
            }
        }
        .padding(.horizontal, 16)
        .pulsing()
        .accessibilityElement()
        .accessibilityLabel(Text("Loading"))
        .accessibilityIdentifier("loading.grid")
    }
}
