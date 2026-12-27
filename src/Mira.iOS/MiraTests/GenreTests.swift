import Foundation
import Testing
@testable import Mira

/// Jellyfin's genres kept in two languages (C6-O2), as Core's `GenreGroups` and its test.
@Suite("Genres de Jellyfin")
struct GenreTests {
    @Test("Français et anglais réunis en une ligne, demandée sous chacun de leurs noms, dans la langue de l'iPhone")
    func groups() {
        let names = ["Comédie", "Drame", "Comedy", "Drama", "Science-Fiction", "Sci-Fi", "Animation", "Action & Adventure", "Action", "Isekai", " "]
        let french = GenreGroups.groups(names, french: true)
        #expect(french.map(\.label) == ["Action", "Action & Aventure", "Animation", "Comédie", "Drame", "Isekai", "Science-Fiction"])
        #expect(french.first { $0.label == "Comédie" }?.value == "Comedy|Comédie" && french.first { $0.label == "Science-Fiction" }?.value == "Sci-Fi|Science-Fiction")
        #expect(GenreGroups.groups(names, french: false).map(\.label) == ["Action", "Action & Adventure", "Animation", "Comedy", "Drama", "Isekai", "Science Fiction"])
        // The names other sources give a same genre make one line (TheTVDB « Children », AniList « Sports »…).
        let synonyms = GenreGroups.groups(["Children", "Kids", "Sport", "Sports", "Reality", "Reality-TV", "Horreur", "Épouvante-horreur"], french: false)
        #expect(synonyms.map(\.label) == ["Horror", "Kids", "Reality", "Sport"] && synonyms[1].value == "Children|Kids")
        #expect(GenreGroups.groups([]).isEmpty)
    }

    @Test("Le genre d'une fiche : tous ses noms connus, ou lui seul")
    func opened() {
        #expect(GenreGroups.of("Horreur", ["Horror", "Drama"], french: true) == GenreGroup(label: "Horreur", value: "Horreur|Horror"))
        #expect(GenreGroups.of("Horreur|Horror", [], french: false) == GenreGroup(label: "Horror", value: "Horreur|Horror"))
        #expect(GenreGroups.of("Isekai", []) == GenreGroup(label: "Isekai", value: "Isekai"))
    }
}

/// French words before a name that starts with a vowel (C3-12), as Core's `Elision` and its test.
@Suite("Français")
struct ElisionTests {
    @Test("« d’Alex », « de Sam », « qu’Emma », « que Yann »")
    func names() {
        for name in ["Alex", "alex", "Emma", "Uma Thurman", "Élise", "Îles", "Œdipe", "Æon Flux", "Yves", "Yvonne", " Alex"] {
            #expect(Elision.de(name) == "d’\(name)" && Elision.de(name, start: true) == "D’\(name)", "\(name)")
            #expect(Elision.mend("Code de \(name)", name, french: true) == "Code d’\(name)" && Elision.mend("dès que \(name) le lance", name, french: true) == "dès qu’\(name) le lance", "\(name)")
        }
        for name in ["Sam", "Yann", "Yoko", "Hugo", "Zoé", "9-1-1", "Y", "", "東京"] {
            #expect(Elision.de(name) == "de \(name)" && Elision.de(name, start: true) == "De \(name)", "\(name)")
            #expect(Elision.mend("Code de \(name)", name, french: true) == "Code de \(name)" && Elision.mend("dès que \(name) le lance", name, french: true) == "dès que \(name) le lance", "\(name)")
        }
        #expect(Elision.mend("Profil de Alex", "Alex", french: false) == "Profil de Alex", "Another language keeps its words")
    }
}
