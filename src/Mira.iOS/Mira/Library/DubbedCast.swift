import Foundation

/// The cast of a title Jellyfin filled with the voices of every dub: its AniList extension keeps them one after another
/// under the same character (« Maomao » eight times), with nothing saying the language, and the twelve places of a
/// title's page went to the dubs of two characters. Told here by the list itself; then each character comes once, with
/// its original voice when known: a person AniDB knows (its extension names the original cast only). Any other title
/// keeps its cast as it is. Same rules as Windows and the Mac (Core's DubbedCast), cases shared in tests/fixtures/cast.json.
enum DubbedCast {
    /// Fewer characters than this with several voices, and it is a film's own cast (« Legionnaire », « Self »).
    static let leastShared = 3
    /// The characters whose voices are asked about: the twelve of a page, and a few for the ones left out.
    static let asked = 20
    /// Jellyfin's name for AniDB's id of a person.
    static let originalProvider = "AniDB"

    /// Several voices for at least three characters, and for half of them or more.
    static func isOne(_ people: [Person]) -> Bool { isOne(roles(people)) }

    private static func isOne(_ roles: [Role]) -> Bool {
        let shared = roles.count { $0.voices.count > 1 }
        return shared >= leastShared && shared * 2 >= roles.count
    }

    /// The ids whose AniDB id settles who the original voice is: empty when the cast is not a list of dubs.
    static func toAsk(_ people: [Person]) -> [String] {
        let roles = roles(people)
        guard isOne(roles) else { return [] }
        var seen = Set<String>()
        return roles.prefix(asked).filter { $0.voices.count > 1 }.flatMap(\.voices).compactMap(\.id).filter { !$0.isEmpty && seen.insert($0).inserted }
    }

    /// Each character once, where its first voice was: the first of its voices among `originals`, else the first listed.
    /// One card a person, everyone else in place. An original voice of several characters goes to the first Jellyfin lists
    /// for it that has no original yet, and the others are left out: Jellyfin gives a person's characters together, so a
    /// small part shared with a dub's voice came before the main one. A character without a known original takes its next
    /// voice not shown yet.
    static func of(_ people: [Person], originals: Set<String> = []) -> [Person] {
        let roles = roles(people)
        guard isOne(roles) else { return people }
        func original(_ person: Person) -> Bool { originals.contains(person.id ?? "") }
        var chosen: [String: Person] = [:], placed = Set<String>()
        for person in people where original(person) {
            guard let key = key(person), chosen[key] == nil, placed.insert(who(person)).inserted else { continue }
            chosen[key] = person
        }
        var shown = Set<String>(), voices: [Int: Person] = [:]
        for role in roles {
            let voice = chosen[role.key] ?? (role.voices.contains(where: original) ? nil : role.voices.first { !shown.contains(who($0)) })
            if let voice, shown.insert(who(voice)).inserted { voices[role.first] = voice }
        }
        return people.enumerated().compactMap { index, person in key(person) == nil ? person : voices[index] }
    }

    /// A character: where its first voice is in the list, and its voices, one a person.
    private struct Role {
        let key: String
        let first: Int
        var voices: [Person]
    }

    private static func roles(_ people: [Person]) -> [Role] {
        var roles: [Role] = [], places: [String: Int] = [:]
        for (index, person) in people.enumerated() {
            guard let key = key(person) else { continue }
            if let place = places[key] {
                if !roles[place].voices.contains(where: { who($0) == who(person) }) { roles[place].voices.append(person) }
            } else {
                places[key] = roles.count
                roles.append(Role(key: key, first: index, voices: [person]))
            }
        }
        return roles
    }

    private static func who(_ person: Person) -> String { (person.name ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }

    /// The character an actor plays, « Nagara (voice) » being « Nagara »; nil for the crew, or without a name or a role.
    private static func key(_ person: Person) -> String? {
        guard person.type?.caseInsensitiveCompare("Actor") == .orderedSame, !who(person).isEmpty else { return nil }
        var role = (person.role ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if role.hasSuffix(")"), let at = role.lastIndex(of: "("), at > role.startIndex { role = role[..<at].trimmingCharacters(in: .whitespacesAndNewlines) }
        return role.isEmpty ? nil : role.lowercased()
    }
}

/// The original voices already asked, by title, while the app runs: a page read again (after a playback, a mark) asks
/// nothing more.
actor OriginalVoices {
    static let shared = OriginalVoices()
    private var known: [String: Set<String>] = [:]

    /// Those of these people AniDB knows. A title's credits don't say it: asked by ids, a hundred a request. Empty when
    /// Jellyfin does not answer, or not in three seconds: the page shows the first voice listed, and the next reading
    /// asks again.
    func of(_ title: String, _ people: [String], _ client: JellyfinClient) async -> Set<String> {
        let key = "\(client.server.absoluteString)|\(title)"
        if let voices = known[key] { return voices }
        var voices = Set<String>()
        for start in stride(from: 0, to: people.count, by: 100) {
            guard let found = try? await client.originalVoices(among: Array(people[start..<min(start + 100, people.count)])) else { return [] }
            voices.formUnion(found)
        }
        known[key] = voices
        return voices
    }
}

extension JellyfinClient {
    func originalVoices(among ids: [String]) async throws -> [String] {
        let data = try await send("GET", "Items", [
            "userId": userId, "ids": ids.joined(separator: ","), "fields": "ProviderIds", "enableImages": "false", "enableUserData": "false", "enableTotalRecordCount": "false",
        ], timeout: 3)
        return (try JSON.decoder.decode(ItemList.self, from: data).items ?? []).filter { person in
            person.providerIds?.contains { $0.key.caseInsensitiveCompare(DubbedCast.originalProvider) == .orderedSame && !$0.value.trimmingCharacters(in: .whitespaces).isEmpty } == true
        }.map(\.id)
    }
}
