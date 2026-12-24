import MediaAccessibility
import Testing
@testable import Mira

@Suite("Styles de sous-titres d'iOS", .serialized)
struct CaptionStyleTests {
    @Test("iOS donne ses styles, chacun avec son nom ; en choisir un le met en service")
    func choosesAStyle() throws {
        let styles = CaptionStyles.all
        #expect(styles.count > 1)
        #expect(Set(styles.map(\.id)).count == styles.count)
        let before = CaptionStyles.active
        let other = try #require(styles.first { $0.id != before })
        CaptionStyles.choose(other.id)
        #expect(CaptionStyles.active == other.id)
        if !before.isEmpty {
            CaptionStyles.choose(before)
            #expect(CaptionStyles.active == before)
        }
    }

    @MainActor
    @Test("La liste du lecteur : lue une fois, sans attendre, et cochée dès le choix")
    func listsThemForThePlayer() async throws {
        let list = CaptionStyleList.shared
        list.load()
        for _ in 0..<100 where list.styles.isEmpty { try await Task.sleep(for: .milliseconds(50)) }
        #expect(list.styles == CaptionStyles.all)
        let before = list.active
        let other = try #require(list.styles.first { $0.id != before })
        list.choose(other.id)
        #expect(list.active == other.id)
        if !before.isEmpty { list.choose(before) }
    }

    @Test("Le contour et la taille du style, pour les sous-titres que Mira dessine")
    func readsTheLook() {
        #expect(CaptionLook.edge(.uniform) == .outline)
        #expect(CaptionLook.edge(.dropShadow) == .shadow)
        #expect(CaptionLook.edge(.none) == .none)
        #expect(CaptionLook.scale(1.5) == 1.5)
        #expect(CaptionLook.scale(9) == 2)
        #expect(CaptionLook.scale(0) == 1)
        #expect(CaptionLook.scale(.nan) == 1)
        #expect(CaptionLook.current.font != nil)
    }
}
