import Foundation
import Testing
@testable import Mira

/// Core's cases (tests/Mira.Core.Tests/FilmFrontTests.cs): the real logos measured on 2026-12-10.
@Suite("Logo presque noir")
struct DarkLogoTests {
    /// 100 opaque pixels of these colours, each its share.
    private func mixed(_ colours: (Int, Int)...) -> [UInt8] {
        colours.flatMap { rgb, count in (0..<count).flatMap { _ in [UInt8(rgb >> 16), UInt8(rgb >> 8 & 255), UInt8(rgb & 255), 255] } }
    }

    private func light(_ p: ArraySlice<UInt8>) -> Double {
        func linear(_ c: UInt8) -> Double { let v = Double(c) / 255; return v <= 0.04045 ? v / 12.92 : pow((v + 0.055) / 1.055, 2.4) }
        let p = Array(p)
        return 0.2126 * linear(p[0]) + 0.7152 * linear(p[1]) + 0.0722 * linear(p[2])
    }

    @Test("Ceux qu'on ne lit plus sur du noir, et eux seuls")
    func dark() {
        #expect(DarkLogo.isDark(mixed((0x000000, 90), (0xFF1F00, 10))), "Swing Girls")
        #expect(DarkLogo.isDark(mixed((0xFEEA01, 40), (0x470203, 23), (0x390101, 17), (0xFEF202, 14), (0x550406, 6))), "Les Bronzés")
        #expect(DarkLogo.isDark(mixed((0xB92528, 59), (0x262D85, 21), (0x27327B, 20))), "Dr. Strangelove")
        #expect(!DarkLogo.isDark(mixed((0xBE0100, 89), (0xC30100, 11))), "Taxi Driver")
        #expect(!DarkLogo.isDark(mixed((0xF43423, 85), (0x300000, 15))), "Ichi")
        #expect(!DarkLogo.isDark(mixed((0xE7E2E2, 73), (0x382B2D, 16), (0x242121, 10), (0x000000, 1))), "Vivre sa vie")
        #expect(!DarkLogo.isDark(mixed((0xDAD9DC, 79), (0x2A2A29, 18), (0x363636, 3))), "American Psycho")
        #expect(!DarkLogo.isDark(mixed((0xE8A759, 80), (0x4A0101, 20))), "Jack")
        #expect(!DarkLogo.isDark(mixed((0xFFFFFF, 100))))
        #expect(!DarkLogo.isDark([UInt8](repeating: 0, count: 400)), "Rien d'opaque")
        #expect(!DarkLogo.isDark([]))
        // Premultiplied, at 78 %: near black, then white.
        #expect(DarkLogo.isDark((0..<100).flatMap { _ in [13, 13, 13, 200] as [UInt8] }))
        #expect(!DarkLogo.isDark((0..<100).flatMap { _ in [200, 200, 200, 200] as [UInt8] }))
    }

    @Test("Le noir éclairci, sa couleur gardée, le reste tel quel")
    func lifted() {
        var logo = mixed((0x470203, 1), (0xFEEA01, 1), (0x262D85, 1), (0xB92528, 1), (0x000000, 1))
        logo += [0, 0, 0, 0, 0, 0, 0, 100]
        let drawn = logo
        DarkLogo.lift(&logo)
        #expect(light(logo[0..<4]) > 0.2 && logo[0] > logo[1] + 40 && logo[0] > logo[2] + 40 && logo[3] == 255, "Bordeaux : un rouge clair")
        #expect(logo[4..<8] == drawn[4..<8], "Jaune")
        #expect(light(logo[8..<12]) > 0.2 && logo[10] > logo[8] + 40 && logo[10] < 255, "Bleu marine : un bleu clair")
        #expect(logo[12..<16] == drawn[12..<16], "Rouge")
        #expect(logo[16] == logo[17] && logo[17] == logo[18] && (206..<235).contains(logo[16]), "Noir : un blanc cassé")
        #expect(logo[20..<24] == [0, 0, 0, 0], "Transparent")
        #expect(logo[24] == logo[26] && (81..<93).contains(logo[24]) && logo[27] == 100, "Un bord, à sa transparence")
    }
}
