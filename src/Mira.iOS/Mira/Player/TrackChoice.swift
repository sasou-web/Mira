import Foundation

/// The audio and subtitle tracks a title starts with: the tracks last chosen for its series (same languages), then the
/// language orders of Settings, then Jellyfin's own choice. Subtitles by the rule of Mira for Windows and Mac
/// (StartSubtitles of Core, cases shared in tests/fixtures/subtitle-start.json): in the audio's language, forced ones
/// only; audio in the first language of the order (one's own), nothing else; otherwise the first language of the order
/// with full subtitles, those named for their signs and songs only where no language of it has any.
enum TrackChoice {
    /// The languages Mira knows by their codes: one key per language, whatever its code (« fre », « fra », « fr »).
    private static let codes: [String: String] = {
        let languages = [
            "ja": "jpn ja", "fr": "fra fre fr", "en": "eng en", "de": "deu ger de", "es": "spa es", "it": "ita it", "pt": "por pt",
            "ru": "rus ru", "ko": "kor ko", "zh": "zho chi zh", "ar": "ara ar", "hi": "hin hi", "pl": "pol pl", "nl": "nld dut nl",
            "sv": "swe sv", "no": "nor nob no nb", "da": "dan da", "fi": "fin fi", "tr": "tur tr", "he": "heb he", "th": "tha th",
            "vi": "vie vi", "id": "ind id", "uk": "ukr uk", "cs": "ces cze cs", "hu": "hun hu", "el": "ell gre el", "ro": "ron rum ro",
            "ca": "cat ca", "ms": "msa may ms", "fil": "fil", "tl": "tgl",
        ]
        var map: [String: String] = [:]
        for (key, list) in languages { for code in list.split(separator: " ") { map[String(code)] = key } }
        return map
    }()

    static func key(_ code: String?) -> String? {
        let main = (code ?? "").trimmingCharacters(in: .whitespaces).split(whereSeparator: { $0 == "-" || $0 == "_" }).first.map { String($0).lowercased() } ?? ""
        guard !main.isEmpty, !["und", "zxx", "mis", "mul"].contains(main) else { return nil }
        return codes[main] ?? main
    }

    static func same(_ a: String?, _ b: String?) -> Bool {
        guard let key = key(a) else { return false }
        return key == self.key(b)
    }

    private static func rank(_ code: String?, _ order: String) -> Int? {
        guard let key = key(code) else { return nil }
        return order.split(separator: ",").firstIndex { self.key(String($0)) == key }
    }

    /// The best stream in an order: its language first, then the one the file marks as default, then the file's order.
    private static func best(_ streams: [MediaStream], _ order: String) -> MediaStream? {
        streams.enumerated().compactMap { offset, stream in rank(stream.language, order).map { (stream, offset, $0) } }
            .min { a, b in
                if a.2 != b.2 { return a.2 < b.2 }
                let da = a.0.isDefault == true, db = b.0.isDefault == true
                if da != db { return da }
                return a.1 < b.1
            }?.0
    }

    /// The same name, whatever its case and spaces (SameTitle of Core).
    static func sameTitle(_ a: String?, _ b: String?) -> Bool {
        let a = a?.trimmingCharacters(in: .whitespacesAndNewlines) ?? "", b = b?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return !a.isEmpty && !b.isEmpty && a.localizedCaseInsensitiveCompare(b) == .orderedSame
    }

    /// The track of a series' last choice in this file (Best of SeriesTracks in Core): the same language (or, without
    /// one, the same name); among them the same name first (« Full » rather than « Signs & Songs », both English), then
    /// signs only or not alike, then the order given.
    private static func remembered(_ streams: [MediaStream], language: String?, title: String?, signs: Bool?) -> MediaStream? {
        let wanted = key(language)
        let alike = streams.filter { wanted != nil ? key($0.language) == wanted : title != nil && key($0.language) == nil && sameTitle($0.title, title) }
        return alike.enumerated().min { a, b in
            let ta = sameTitle(a.element.title, title), tb = sameTitle(b.element.title, title)
            if ta != tb { return ta }
            let sa = signs.map { Self.signs(a.element) == $0 } ?? true, sb = signs.map { Self.signs(b.element) == $0 } ?? true
            if sa != sb { return sa }
            return a.offset < b.offset
        }?.element
    }

    /// A track named for its signs and songs only (« Signs & Songs », « Forced », « Panneaux »), which most files of an anime
    /// do not mark as forced: no full subtitles (SubtitleAlign.SignsOnly of Core).
    static func signsOnly(_ title: String?) -> Bool {
        guard let title else { return false }
        func says(_ words: String) -> Bool { title.range(of: "\\b(\(words))\\b", options: [.regularExpression, .caseInsensitive]) != nil }
        return says(#"signs?|songs?|forced|karaok[eé]|s\s*&\s*s|lyrics|panneaux|chansons?|forc(és?|ées?|es)"#)
            && !says("full|dialogues?|complete|complets?|int[eé]grale?s?")
    }

    /// Signs and songs only: marked as forced, or named so.
    private static func signs(_ stream: MediaStream) -> Bool { stream.isForced == true || signsOnly(stream.title) }

    /// Jellyfin's indexes of the audio and subtitles to start with (-1: no subtitles). `memory` is the series' last
    /// choice (AccountChoices.track): its tracks found again by language and name, as on Windows and the Mac (audit
    /// I2-2: the first of two tracks of the same language came back, whatever had been chosen).
    static func choose(_ source: MediaSource?, memory: JSONValue?, audioOrder: String, subtitleOrder: String) -> (audio: Int?, subtitle: Int) {
        let audios = source?.audio ?? [], subtitles = source?.subtitles ?? []
        let fallback = audios.first { $0.index == source?.defaultAudioStreamIndex } ?? audios.first
        let remembered = memory?.object
        let audio = remembered.flatMap { Self.remembered(audios, language: $0["audio"]?.string, title: $0["audioTitle"]?.string, signs: nil) }
            ?? best(audios, audioOrder) ?? fallback
        // Text before pictures: pictures need a conversion that draws them into the video.
        let readable = subtitles.enumerated().sorted { a, b in
            let ta = a.element.isTextSubtitleStream == true, tb = b.element.isTextSubtitleStream == true
            return ta != tb ? ta : a.offset < b.offset
        }.map(\.element)
        func forced(in language: String?) -> MediaStream? { readable.first { $0.isForced == true && same($0.language, language) } }

        var subtitle: Int?
        if let remembered {
            if remembered["subtitles"]?.bool != true {
                subtitle = -1
            } else {
                let title = remembered["subtitleTitle"]?.string
                let wantSigns = remembered["forced"]?.bool == true || signsOnly(title)
                let found = Self.remembered(readable, language: remembered["subtitle"]?.string, title: title, signs: wantSigns)
                // Signs only (forced) chosen: an episode without them shows none, never its full subtitles in their place.
                if wantSigns, let found, !signs(found), !sameTitle(found.title, title) {
                    subtitle = -1
                } else {
                    subtitle = found?.index
                }
            }
        }
        // Then the settings' order. Left to Jellyfin's choice when no language of it has subtitles and the audio's is
        // not one of them (subtitles whose language is not said, marked as the file's default).
        if subtitle == nil, let first = subtitleOrder.split(separator: ",").compactMap({ key(String($0)) }).first {
            let spoken = key(audio?.language)
            let spokenForced = forced(in: spoken)
            let others = readable.filter { $0.isForced != true && key($0.language) != spoken }
            if spoken == first {
                // A film in one's own language: no subtitles but its forced ones, whatever other languages it has.
                subtitle = spokenForced?.index ?? -1
            } else if let found = best(others.filter { !signsOnly($0.title) }, subtitleOrder) ?? best(others, subtitleOrder) {
                // « Signs & Songs » alone, in a file that does not mark it: better than nothing.
                subtitle = found.index
            } else if let spokenForced {
                subtitle = spokenForced.index
            } else if let spoken, rank(spoken, subtitleOrder) != nil {
                subtitle = -1
            }
        }
        return (audio?.index, subtitle ?? source?.defaultSubtitleStreamIndex ?? -1)
    }

    /// The tracks of a title that follows another in the same player: chosen as from its page (the choice made by hand for
    /// the series, then the languages of Settings), never those that played: an episode without one's subtitles showed
    /// none, and turned them off for every episode after it. Nil while its file is not known: chosen once it is read.
    /// `goesOn`: the next part of the same title (« cd2 ») keeps the tracks playing.
    static func following(_ file: MediaSource?, goesOn: Bool, playing: MediaSource?, audio: Int?, subtitle: Int?,
                          memory: JSONValue?, audioOrder: String, subtitleOrder: String) -> (audio: Int?, subtitle: Int?) {
        guard goesOn else {
            guard let file, file.mediaStreams?.isEmpty == false else { return (nil, nil) }
            let chosen = choose(file, memory: memory, audioOrder: audioOrder, subtitleOrder: subtitleOrder)
            return (chosen.audio, chosen.subtitle)
        }
        let heard = playing?.audio.first { $0.index == audio }, read = playing?.subtitles.first { $0.index == subtitle }
        return (TrackNames.same(heard, in: file?.audio ?? [])?.index,
                subtitle == -1 ? -1 : TrackNames.same(read, in: file?.subtitles ?? [])?.index ?? -1)
    }

    /// What a choice of tracks leaves for the next episodes of the series: languages and names, not indexes.
    static func memory(_ source: MediaSource?, audio: Int?, subtitle: Int?) -> JSONValue {
        let streams = source?.mediaStreams ?? []
        let a = streams.first { $0.type == "Audio" && $0.index == audio }
        let s = streams.first { $0.type == "Subtitle" && $0.index == subtitle }
        func text(_ value: String?) -> JSONValue { value.flatMap { $0.isEmpty ? nil : JSONValue.string($0) } ?? .null }
        return AccountChoices.track(.object([
            "audio": text(a?.language), "audioTitle": text(a?.title), "subtitles": .bool(s != nil),
            "subtitle": text(s?.language), "subtitleTitle": text(s?.title), "forced": .bool(s?.isForced == true),
        ]))
    }
}
