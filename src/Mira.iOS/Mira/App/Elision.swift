import Foundation

/// French words that lose their vowel before a name that starts with one: « Code d’Alex », « Plus d’Uma Thurman », « En
/// attente qu’Emma ouvre », but « de Sam », « de Yann », « de Hugo » (Core's Elision, the same rule). Only for the French
/// half of a sentence. A group's own name stays « Groupe de Alex »: every Mira and the extension read its host in it.
enum Elision {
    /// « d’Alex », « de Sam »; « D’Alex » at the start of a line.
    static func de(_ name: String, start: Bool = false) -> String { (start ? "D" : "d") + (vowel(name) ? "’" : "e ") + name }

    /// A sentence of the catalog written with its name, whose French says « de » or « que » before it.
    static func mend(_ text: String, _ name: String, french: Bool = RemoteLines.french) -> String {
        guard french, vowel(name) else { return text }
        return text.replacingOccurrences(of: " de \(name)", with: " d’\(name)").replacingOccurrences(of: " que \(name)", with: " qu’\(name)")
    }

    /// The name starts with a vowel heard as one: accents left aside, « Yves » too (a y before a consonant), never « Yann »
    /// nor an h (nothing in the letters tells « Hélène » from « Hamza », and « de » is never wrong to read).
    static func vowel(_ name: String) -> Bool {
        let letters = name.trimmingCharacters(in: .whitespaces).decomposedStringWithCanonicalMapping.unicodeScalars
            .filter { $0.properties.generalCategory != .nonspacingMark }.prefix(2).map { Character($0.properties.lowercaseMapping) }
        guard let first = letters.first else { return false }
        if "aeiouœæ".contains(first) { return true }
        return first == "y" && letters.count > 1 && letters[1].isLetter && !"aeiouy".contains(letters[1])
    }
}
