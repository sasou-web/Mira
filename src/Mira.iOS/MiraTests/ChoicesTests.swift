import Foundation
import Testing
@testable import Mira

/// « Tes choix gardés sur ton Jellyfin »: tests/fixtures/choices.json, shared with Mira web and Mira for Windows and
/// Mac. The cases are written for a Mira in French (tools/web/unit/fr.mjs).
@Suite("Tes choix gardés sur ton Jellyfin")
struct ChoicesTests {
    private final class Bundled {}

    private func fixture() throws -> [String: JSONValue] {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "choices", withExtension: "json"))
        let value = try JSONDecoder().decode(JSONValue.self, from: Data(contentsOf: url))
        return try #require(value.object)
    }

    private func local(_ value: JSONValue?) -> AccountChoices.Local {
        let x = value?.object ?? [:]
        var local = AccountChoices.Local()
        local.settings = (x["settings"]?.object ?? [:]).filter { $0.value != .null }
        local.tracks = x["tracks"]?.object ?? [:]
        local.hidden = (x["hidden"]?.object ?? [:]).compactMapValues(\.number)
        return local
    }

    @Test("Ce qui a changé sur cet appareil, avec son heure")
    func capture() throws {
        guard case let .array(rows)? = try fixture()["capture"] else { Issue.record("capture"); return }
        for row in rows {
            let x = row.object ?? [:]
            let got = AccountChoices.capture(x["doc"], local(x["local"]), now: x["now"]?.number ?? 0, language: "fr")
            #expect(JSONValue.object(got) == x["expected"], "\(x["name"]?.string ?? ""): \(JSONValue.object(got).text)")
        }
    }

    @Test("Cet appareil et Jellyfin ensemble, et s'il faut écrire")
    func merge() throws {
        guard case let .array(rows)? = try fixture()["merge"] else { Issue.record("merge"); return }
        for row in rows {
            let x = row.object ?? [:]
            let got = AccountChoices.merge(x["doc"], x["remote"])
            #expect(JSONValue.object(got) == x["expected"], "\(x["name"]?.string ?? ""): \(JSONValue.object(got).text)")
            let differs = AccountChoices.differs(.object(got), x["remote"])
            #expect(differs == x["differs"]?.bool, "\(x["name"]?.string ?? "")")
        }
    }

    @Test("Ce que l'appareil en utilise")
    func apply() throws {
        guard case let .array(rows)? = try fixture()["apply"] else { Issue.record("apply"); return }
        for row in rows {
            let x = row.object ?? [:]
            let expected = x["expected"]?.object ?? [:]
            let got = AccountChoices.apply(x["doc"], language: "fr")
            let name = x["name"]?.string ?? ""
            #expect(JSONValue.object(got.settings) == expected["settings"], "\(name)")
            #expect(JSONValue.object(Dictionary(uniqueKeysWithValues: got.tracks.map { ($0.id, $0.track) })) == expected["tracks"], "\(name)")
            #expect(JSONValue.object(got.hidden.mapValues { .number($0) }) == expected["hidden"], "\(name)")
            if case let .array(order)? = expected["order"] {
                #expect(got.tracks.map(\.id) == order.compactMap(\.string), "\(name)")
            }
        }
    }

    @Test("Seuls les plus récents, les mêmes sur chaque appareil")
    func limits() {
        var tracks: [String: JSONValue] = [:]
        for i in 0..<105 { tracks["s\(i)"] = .object(["audio": .string("jpn"), "subtitles": .bool(false), "at": .number(i == 0 ? 1000 : Double(i))]) }
        let merged = AccountChoices.merge(.object(["seen": .bool(true)]), .object(["tracks": .object(tracks)]))
        let kept = merged["tracks"]?.object ?? [:]
        #expect(kept.count == 100)
        for gone in ["s1", "s2", "s3", "s4", "s5"] { #expect(kept[gone] == nil, "\(gone)") }
        #expect(kept["s0"] != nil && kept["s6"] != nil && kept["s104"] != nil)
    }

    @Test("Les ordres des pistes avant tout choix suivent la langue de Mira")
    func languages() {
        #expect(AccountChoices.defaultAudioLanguages("en") == "jpn,ja,eng,en,fre,fra,fr")
        #expect(AccountChoices.defaultSubtitleLanguages("en") == "eng,en,fre,fra,fr")
        let english = AccountChoices.Local(settings: ["audioLanguages": .string("jpn,ja,eng,en,fre,fra,fr"), "subtitleLanguages": .string("eng,en,fre,fra,fr")])
        #expect(AccountChoices.capture(nil, english, now: 5, language: "en")["settings"] == .object([:]))
    }
}

/// The tracks a title starts with: the cases of tools/web/unit/tracks.test.mjs.
@Suite("Pistes au départ")
struct TrackChoiceTests {
    private let source = MediaSource(defaultAudioStreamIndex: 1, mediaStreams: [
        MediaStream(index: 0, type: "Video"),
        MediaStream(index: 1, type: "Audio", codec: "aac", language: "jpn", channels: 2),
        MediaStream(index: 2, type: "Audio", codec: "eac3", language: "fre", channels: 6),
        MediaStream(index: 3, type: "Subtitle", codec: "ass", language: "fre", isTextSubtitleStream: true),
        MediaStream(index: 4, type: "Subtitle", codec: "ass", language: "fre", isForced: true, isTextSubtitleStream: true),
        MediaStream(index: 5, type: "Subtitle", codec: "subrip", language: "eng", isExternal: true, isTextSubtitleStream: true),
        MediaStream(index: 6, type: "Subtitle", codec: "PGSSUB", language: "fre", isTextSubtitleStream: false),
    ])

    @Test("Japonais puis français, sous-titres français : japonais et sous-titres complets")
    func orders() {
        let first = TrackChoice.choose(source, memory: nil, audioOrder: "jpn,ja,fre,fra,fr", subtitleOrder: "fre,fra,fr,eng,en")
        #expect(first.audio == 1 && first.subtitle == 3)
        // French audio with French subtitles first: only the forced ones.
        let french = TrackChoice.choose(source, memory: nil, audioOrder: "fre,fra,fr", subtitleOrder: "fre,fra,fr,eng,en")
        #expect(french.audio == 2 && french.subtitle == 4)
    }

    @Test("Le dernier choix de la série l'emporte, et se retient par langues")
    func remembered() {
        let none = AccountChoices.track(.object(["audio": .string("jpn"), "subtitles": .bool(false)]))
        let chosen = TrackChoice.choose(source, memory: none, audioOrder: "", subtitleOrder: "")
        #expect(chosen.audio == 1 && chosen.subtitle == -1)
        let memory = TrackChoice.memory(source, audio: 1, subtitle: 4)
        #expect(memory == AccountChoices.track(.object(["audio": .string("jpn"), "subtitles": .bool(true), "subtitle": .string("fre"), "forced": .bool(true)])))
        let again = TrackChoice.choose(source, memory: memory, audioOrder: "fre,fra,fr", subtitleOrder: "eng,en")
        #expect(again.audio == 1 && again.subtitle == 4)
        // Signs only, then an episode without them: no subtitles, not the full French ones.
        let noSigns = MediaSource(defaultAudioStreamIndex: 1, defaultSubtitleStreamIndex: 99, mediaStreams: [
            MediaStream(index: 0, type: "Video"), MediaStream(index: 1, type: "Audio", codec: "aac", language: "jpn", channels: 2),
            MediaStream(index: 2, type: "Subtitle", codec: "subrip", language: "fre", isDefault: false, isForced: false, isTextSubtitleStream: true),
        ])
        #expect(TrackChoice.choose(noSigns, memory: memory, audioOrder: "", subtitleOrder: "").subtitle == -1)
    }

    @Test("Deux pistes de la même langue : celle du même nom revient (SeriesTracks de Core)")
    func sameLanguage() {
        let episode = MediaSource(defaultAudioStreamIndex: 1, mediaStreams: [
            MediaStream(index: 0, type: "Video"),
            MediaStream(index: 1, type: "Audio", codec: "aac", language: "jpn", title: "Japanese", channels: 2),
            MediaStream(index: 2, type: "Audio", codec: "aac", language: "jpn", title: "Commentary", channels: 2),
            MediaStream(index: 3, type: "Subtitle", codec: "ass", language: "eng", title: "Signs & Songs", isTextSubtitleStream: true),
            MediaStream(index: 4, type: "Subtitle", codec: "ass", language: "eng", title: " full ", isTextSubtitleStream: true),
            MediaStream(index: 5, type: "Subtitle", codec: "ass", title: "Karaoke", isTextSubtitleStream: true),
        ])
        let full = AccountChoices.track(.object(["audio": .string("jpn"), "audioTitle": .string("Commentary"), "subtitles": .bool(true),
                                                 "subtitle": .string("eng"), "subtitleTitle": .string("Full")]))
        let chosen = TrackChoice.choose(episode, memory: full, audioOrder: "jpn,ja", subtitleOrder: "eng,en")
        #expect(chosen.audio == 2 && chosen.subtitle == 4)
        // A track whose language the file does not say: found again by its name.
        let karaoke = AccountChoices.track(.object(["audio": .string("jpn"), "subtitles": .bool(true), "subtitleTitle": .string("karaoke")]))
        #expect(TrackChoice.choose(episode, memory: karaoke, audioOrder: "", subtitleOrder: "").subtitle == 5)
        // No name kept: full ones, not the « Signs & Songs » that the file lists first without marking them (as Core).
        let english = AccountChoices.track(.object(["audio": .string("jpn"), "subtitles": .bool(true), "subtitle": .string("eng")]))
        #expect(TrackChoice.choose(episode, memory: english, audioOrder: "", subtitleOrder: "").subtitle == 4)
    }

    private func episode(_ subtitles: MediaStream...) -> MediaSource {
        MediaSource(defaultAudioStreamIndex: 1, mediaStreams: [MediaStream(index: 1, type: "Audio", codec: "aac", language: "jpn", channels: 2)] + subtitles)
    }

    private func words(_ index: Int, _ language: String, forced: Bool = false) -> MediaStream {
        MediaStream(index: index, type: "Subtitle", codec: "subrip", language: language, isForced: forced, isTextSubtitleStream: true)
    }

    @Test("Épisode suivant : un épisode sans ta langue n'éteint pas les sous-titres des suivants (C5-4)")
    func following() {
        let french = episode(words(2, "fre")), english = episode(words(2, "eng"))
        func next(_ file: MediaSource, after playing: MediaSource, subtitle: Int?, memory: JSONValue? = nil) -> (audio: Int?, subtitle: Int?) {
            TrackChoice.following(file, goesOn: false, playing: playing, audio: 1, subtitle: subtitle, memory: memory, audioOrder: "jpn,ja", subtitleOrder: "fre,fra,fr,eng,en")
        }
        // French, English only, French again: the languages of Settings each time, as from each episode's page.
        let second = next(english, after: french, subtitle: 2)
        #expect(second.audio == 1 && second.subtitle == 2)
        #expect(next(french, after: english, subtitle: second.subtitle).subtitle == 2)
        #expect(next(french, after: episode(), subtitle: -1).subtitle == 2)
        // The choice made by hand for the series, not what an episode without it played.
        let off = AccountChoices.track(.object(["audio": .string("jpn"), "subtitles": .bool(false)]))
        #expect(next(french, after: french, subtitle: -1, memory: off).subtitle == -1)
        let signs = TrackChoice.memory(episode(words(2, "fre", forced: true)), audio: 1, subtitle: 2)
        #expect(next(french, after: episode(words(2, "fre", forced: true)), subtitle: 2, memory: signs).subtitle == -1)
        #expect(next(episode(words(2, "fre"), words(3, "fre", forced: true)), after: french, subtitle: -1, memory: signs).subtitle == 3)
    }

    @Test("La partie suivante d'un même film garde les pistes en cours")
    func nextPart() {
        let first = episode(words(2, "fre"), words(3, "eng")), second = episode(words(5, "eng"), words(6, "fre"))
        func next(_ subtitle: Int) -> Int? {
            TrackChoice.following(second, goesOn: true, playing: first, audio: 1, subtitle: subtitle, memory: nil, audioOrder: "jpn,ja", subtitleOrder: "fre,fra,fr").subtitle
        }
        #expect(next(3) == 5)
        #expect(next(2) == 6)
        #expect(next(-1) == -1)
    }

    @Test("Un titre dont le fichier n'est pas encore lu : ses pistes se choisissent à son ouverture")
    func notRead() {
        let found = TrackChoice.following(MediaSource(), goesOn: false, playing: episode(words(2, "fre")), audio: 1, subtitle: 2, memory: nil, audioOrder: "", subtitleOrder: "fre")
        #expect(found.audio == nil && found.subtitle == nil)
    }
}

/// The subtitles a title starts with by the settings' order: tests/fixtures/subtitle-start.json, shared with Mira for
/// Windows and Mac (StartSubtitles of Core).
@Suite("Sous-titres au départ")
struct SubtitleStartTests {
    private final class Bundled {}

    @Test("Les cas communs")
    func shared() throws {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "subtitle-start", withExtension: "json"))
        let value = try JSONDecoder().decode(JSONValue.self, from: Data(contentsOf: url))
        guard case let .array(cases)? = value.object?["cases"] else { Issue.record("cases"); return }
        // Those with titles: « Signs & Songs », which files do not mark as forced, is not a full track.
        guard case let .array(titled)? = value.object?["titled"] else { Issue.record("titled"); return }
        #expect(cases.count > 10 && titled.count > 5)
        for row in cases + titled {
            let x = row.object ?? [:]
            var streams = [MediaStream(index: 0, type: "Video"), MediaStream(index: 1, type: "Audio", codec: "aac", language: x["audio"]?.string, channels: 2)]
            if case let .array(subtitles)? = x["subtitles"] {
                for (offset, subtitle) in subtitles.enumerated() {
                    let s = subtitle.object ?? [:]
                    streams.append(MediaStream(index: 10 + offset, type: "Subtitle", codec: "subrip", language: s["lang"]?.string, title: s["title"]?.string,
                                               isDefault: s["default"]?.bool == true, isForced: s["forced"]?.bool == true, isTextSubtitleStream: true))
                }
            }
            // Jellyfin's own choice, where the player keeps its own: 99.
            let source = MediaSource(defaultAudioStreamIndex: 1, defaultSubtitleStreamIndex: 99, mediaStreams: streams)
            let chosen = TrackChoice.choose(source, memory: nil, audioOrder: "", subtitleOrder: x["order"]?.string ?? "")
            let expected = x["expected"]?.number.map { 10 + Int($0) } ?? (x["expected"]?.string == "player" ? 99 : -1)
            #expect(chosen.audio == 1 && chosen.subtitle == expected, "\(x["name"]?.string ?? ""): \(chosen.subtitle)")
        }
    }

    /// As SeriesTracks of Core: the full ones of a series' last choice stay the full ones where the names change, the signs
    /// stay the signs, and an episode without them shows none.
    @Test("« Signs & Songs » que le fichier ne marque pas : la mémoire d'une série ne les prend pas pour des complets")
    func remembered() {
        func file(_ titles: [String], _ language: String = "eng") -> MediaSource {
            MediaSource(defaultAudioStreamIndex: 1, mediaStreams: [MediaStream(index: 1, type: "Audio", language: "jpn")] + titles.enumerated().map {
                MediaStream(index: 2 + $0.offset, type: "Subtitle", codec: "ass", language: language, title: $0.element, isTextSubtitleStream: true)
            })
        }
        let unmarked = file(["Signs & Songs", "Full"])
        let full = TrackChoice.memory(unmarked, audio: 1, subtitle: 3), signs = TrackChoice.memory(unmarked, audio: 1, subtitle: 2)
        func chosen(_ source: MediaSource, _ memory: JSONValue) -> Int { TrackChoice.choose(source, memory: memory, audioOrder: "", subtitleOrder: "eng").subtitle }
        let next = file(["S&S [Group]", "Dialogue"])
        #expect(chosen(next, full) == 3)
        #expect(chosen(next, signs) == 2)
        #expect(chosen(file(["Dialogue"]), signs) == -1)
        // Marked as forced in the first file, only named so in the next.
        let marked = MediaSource(mediaStreams: [MediaStream(index: 1, type: "Audio", language: "jpn"),
                                                MediaStream(index: 2, type: "Subtitle", language: "fre", isForced: true, isTextSubtitleStream: true)])
        #expect(chosen(file(["Dialogues", "Forcés"], "fre"), TrackChoice.memory(marked, audio: 1, subtitle: 2)) == 3)
    }

    @Test("Une piste nommée pour ses panneaux et ses chansons, en anglais ou en français")
    func signsOnly() {
        for title in ["Signs & Songs", "Forced", "S&S [Commie]", "Panneaux", "Panneaux et chansons", "Forcés", "Français (forcé)", "FR Forces", "Chansons"] {
            #expect(TrackChoice.signsOnly(title), "\(title)")
        }
        for title in ["Full Subs with Signs & Songs", "Dubtitle", "Complet", "Complets + panneaux", "Dialogues et chansons", "Intégrale avec chansons", "Air Force One"] {
            #expect(!TrackChoice.signsOnly(title), "\(title)")
        }
        #expect(!TrackChoice.signsOnly(nil))
    }
}

/// « Reprendre un peu avant »: tests/fixtures/resume.json, shared with Mira web and Mira for Windows and Mac.
@Suite("Reprendre un peu avant")
struct ResumeBackTests {
    private final class Bundled {}

    @Test("Les cas communs") @MainActor
    func shared() throws {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "resume", withExtension: "json"))
        let fixture = try #require(try JSONDecoder().decode(JSONValue.self, from: Data(contentsOf: url)).object)
        #expect(fixture["choices"] == .array(Preferences.resumeBackChoices.map { .number(Double($0)) }))
        #expect(fixture["from"]?.number == PlaybackPlan.resumeBackFrom)
        guard case let .array(cases)? = fixture["cases"] else { Issue.record("cases"); return }
        for row in cases {
            guard case let .array(x) = row, x.count == 3, let left = x[0].number, let back = x[1].number, let at = x[2].number else { Issue.record("case"); continue }
            #expect(abs(PlaybackPlan.resumeBack(left, back: back) - at) < 0.0001, "\(left) - \(back)")
        }
    }
}

@Suite("Réglages d’un compte à l’autre")
struct AccountSettingsTests {
    /// Another account opened on this iPhone (a profile of the home) never takes the settings the one before left, which
    /// its next look at Jellyfin would send as its own (audit I1-3); each finds its own again.
    @Test("Un profil ne prend jamais les réglages du précédent") @MainActor
    func profiles() {
        let defaults = UserDefaults.standard
        let keys = ["mira.quality", "mira.audioLanguages", "mira.subtitleLanguages", "mira.autoSkip", "mira.settingsAccount",
                    "mira.choices.test-a", "mira.choices.test-b"]
        let before = keys.map { defaults.object(forKey: $0) }
        defer { for (key, value) in zip(keys, before) { if let value { defaults.set(value, forKey: key) } else { defaults.removeObject(forKey: key) } } }
        for key in keys { defaults.removeObject(forKey: key) }

        let preferences = Preferences()
        preferences.use(account: "test-a")
        preferences.quality = "3000000"
        preferences.subtitleLanguages = "fre,fra,fr"
        preferences.autoSkip = true
        preferences.keep(AccountChoices.capture(preferences.document(), preferences.local, now: 1000))

        // B, never opened here: Mira's own settings, and nothing of A's in what B sends.
        preferences.use(account: "test-b")
        #expect(preferences.quality == "auto")
        #expect(preferences.subtitleLanguages == nil)
        #expect(!preferences.autoSkip)
        let sent = AccountChoices.capture(preferences.document(), preferences.local, now: 2000)
        #expect(sent["settings"]?.object?["quality"] == nil)
        #expect(sent["settings"]?.object?["autoSkip"] == nil)

        // Back to A: its own, as this iPhone kept them.
        preferences.use(account: "test-a")
        #expect(preferences.quality == "3000000")
        #expect(preferences.subtitleLanguages == "fre,fra,fr")
        #expect(preferences.autoSkip)

        // The same account opened again keeps what this iPhone has, even a change not sent yet.
        preferences.quality = "max"
        preferences.use(account: "test-a")
        #expect(preferences.quality == "max")
    }
}
