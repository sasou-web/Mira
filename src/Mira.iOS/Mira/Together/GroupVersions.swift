import Foundation

/// One device of the group, as Mira's extension says it: its account, its app, that app's version (empty: not known).
struct GroupApp: Equatable, Sendable {
    let name: String
    let client: String
    let version: String
}

/// « Regarder ensemble »: which Mira each one of the group runs, with the rules of Windows and the Mac (GroupVersions
/// of Core, same cases: tests/fixtures/syncplay.json, versions). Versions are compared between apps of Mira only,
/// against the newest one of the group; another app is said by its name; what is not known is not said.
enum GroupVersions {
    /// One person: `says` = their Mira's version, else their app's name, else nil; `older` than the group's newest Mira.
    struct Line: Equatable, Identifiable {
        let name: String
        let me: Bool
        let says: String?
        let older: Bool
        var id: String { name }
    }

    /// The extension's answer; empty for anything else (an older extension answers /Mira/… with its page).
    static func parse(_ data: Data) -> [GroupApp] {
        guard let answer = try? JSONSerialization.jsonObject(with: data) as? [String: Any], let apps = answer["apps"] as? [Any] else { return [] }
        return apps.compactMap { entry in
            guard let fields = entry as? [String: Any], let name = text(fields["name"]), !name.isEmpty else { return nil }
            return GroupApp(name: name, client: text(fields["client"]) ?? "", version: text(fields["version"]) ?? "")
        }
    }

    /// A line per person, this account (`me`) first with this iPhone's own version (`mine`), the others in Jellyfin's
    /// order. An account with several devices in the group: its oldest Mira, the one to update.
    static func lines(_ people: [String], me: String?, mine: String, apps: [GroupApp]) -> [Line] {
        let others = people.filter { !same($0, me) }.map { name in
            let theirs = apps.filter { same($0.name, name) }
            let mira = theirs.filter { same($0.client, "Mira") }.compactMap { known($0.version) }.min { $0.lexicographicallyPrecedes($1) }
            let other = theirs.first { !same($0.client, "Mira") && !$0.client.trimmingCharacters(in: .whitespaces).isEmpty }?.client
            return (name: name, mira: mira, says: mira.map(written) ?? other)
        }
        // Nothing said by the extension: this Mira's own version would be alone, with nothing to compare it to.
        let own = apps.isEmpty ? nil : known(mine)
        let newest = (others.map { $0.mira } + [own]).compactMap { $0 }.max { $0.lexicographicallyPrecedes($1) } ?? []
        var lines = others.map { Line(name: $0.name, me: false, says: $0.says, older: $0.mira?.lexicographicallyPrecedes(newest) ?? false) }
        if let me {
            lines.insert(Line(name: people.first { same($0, me) } ?? me, me: true, says: own.map(written), older: own?.lexicographicallyPrecedes(newest) ?? false), at: 0)
        }
        return lines
    }

    /// This iPhone's Mira is the older one.
    static func behind(_ lines: [Line]) -> Bool { lines.contains { $0.me && $0.older } }

    /// A line as VoiceOver says it: « Sam, Mira 0.9.30, older » (the colour is not heard).
    static func spoken(_ line: Line) -> String {
        var said = [line.name]
        if line.me { said.append(String(localized: "you", comment: "After this account’s own name in the group’s list")) }
        if let says = line.says { said.append(known(says) == nil ? says : "Mira \(says)") }
        if line.older { said.append(String(localized: "older", comment: "VoiceOver, after the version of someone’s Mira: older than the others’")) }
        return said.joined(separator: ", ")
    }

    private static func text(_ value: Any?) -> String? { (value as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) }
    private static func same(_ a: String, _ b: String?) -> Bool { b.map { a.compare($0, options: .caseInsensitive) == .orderedSame } ?? false }
    private static func written(_ version: [Int]) -> String { version.map(String.init).joined(separator: ".") }
    /// x.y.z (or x.y.z.w); nil for anything else and for 0.0.0, what an app that does not know its version says.
    private static func known(_ text: String) -> [Int]? {
        let parts = text.split(separator: ".", omittingEmptySubsequences: false)
        let numbers = parts.compactMap { part in part.allSatisfy { $0.isASCII && $0.isNumber } ? Int(part) : nil }
        guard (3...4).contains(parts.count), numbers.count == parts.count, numbers.prefix(3).contains(where: { $0 > 0 }) else { return nil }
        return numbers
    }
}
