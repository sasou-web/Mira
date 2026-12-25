import Foundation

/// What the player asks Jellyfin for and what it does when a stream fails, as plain functions of their inputs
/// (stream.js and tracks.js of Mira web), so that the tests read them without a player.
enum PlaybackPlan {
    /// Full quality: the file as it is whenever Jellyfin can send it.
    static let fullBitrate = 120_000_000
    /// Asked when the connection could not be measured.
    static let unmeasuredBitrate = 8_000_000
    /// A connection that holds this many times the file's bitrate plays the file as it is.
    static let fullMargin = 1.5

    /// The bitrate known without measuring: the one chosen (« max », or bits per second), full quality at home on
    /// « auto », or what a measure younger than an hour allows for this file; nil when the connection must be measured
    /// (knownBitrate of Mira web, StreamQuality.KnownBitrate of Windows and Mac: tests/fixtures/bitrate.json).
    static func knownBitrate(_ choice: String, atHome: Bool, measure: (at: Date, speed: Double)?, now: Date = Date(), fileBitrate: Int) -> Int? {
        if let chosen = Int(choice), chosen > 0 { return chosen }
        if choice == "max" || atHome { return fullBitrate }
        if let measure, now.timeIntervalSince(measure.at) < 3600 { return autoBitrate(speed: measure.speed, fileBitrate: fileBitrate) }
        return nil
    }

    /// What a measured speed (bits per second) allows: the file as it is when the connection holds about one and a
    /// half times its bitrate, else 70 % of the speed, between 1.5 and 40 Mb/s (autoBitrate of Mira web).
    static func autoBitrate(speed: Double, fileBitrate: Int) -> Int {
        if fileBitrate > 0 && speed >= Double(fileBitrate) * fullMargin { return fullBitrate }
        return max(1_500_000, min(40_000_000, Int((speed * 0.7).rounded())))
    }

    // MARK: Mobile data
    // On a connection iOS calls expensive (cellular, a personal hotspot) or constrained (Low Data Mode), the quality is
    // capped by Settings → Playback & subtitles → Mobile data, « saver » by default: Netflix and Plex do the same. Nothing to set.

    static let mobileChoices = ["saver", "standard", "max"]
    /// About 0.9 GB an hour.
    static let saverBitrate = 2_000_000
    /// About 2.7 GB an hour.
    static let standardBitrate = 6_000_000

    /// The cap of this connection; nil: none (Wi-Fi or a cable, or « max » chosen). Low Data Mode keeps « saver ».
    static func mobileCap(_ choice: String, expensive: Bool, constrained: Bool) -> Int? {
        guard expensive || constrained, choice != "max" else { return nil }
        return choice == "standard" && !constrained ? standardBitrate : saverBitrate
    }

    /// The bitrate asked, under the cap of this connection.
    static func capped(_ bitrate: Int, by cap: Int?) -> Int { cap.map { min(bitrate, $0) } ?? bitrate }

    /// No measure of the connection (2 MB of Playback/BitrateTest) under the saver's cap: it could only lower 2 Mb/s
    /// to 1.5, for the data it costs.
    static func measures(under cap: Int?) -> Bool { cap.map { $0 > saverBitrate } ?? true }

    /// The connection changed while a title plays (Wi-Fi left for 4G, or back): whether its stream opens again at the
    /// same place for the new cap. Lower always; higher only when the cap held it (a converted stream at the old cap),
    /// never in a group (everyone would wait for this iPhone just for a better picture).
    static func reopens(bitrate: Int, askedUnder old: Int?, now new: Int?, directPlay: Bool, inGroup: Bool) -> Bool {
        if old == new { return false }
        if let new, bitrate > new { return true }
        guard let old, bitrate == old, !directPlay, !inGroup else { return false }
        return (new ?? fullBitrate) > old
    }

    // MARK: The cascade
    // Stage 0: as Jellyfin decides (the file as it is when it can, its video or audio copied into HLS); 1: its video
    // converted; 2: everything converted (PlaybackProfile.lastResort). Kept for the title, 0 for the next one.

    static let lastStage = 2

    struct StageRequest: Equatable {
        var lastResort: Bool
        var directPlay: Bool
        var directStream: Bool
        var videoCopy: Bool
        var audioCopy: Bool
    }

    static func stageRequest(_ stage: Int) -> StageRequest {
        StageRequest(lastResort: stage >= 2, directPlay: stage == 0, directStream: stage == 0, videoCopy: stage == 0, audioCopy: stage < 2)
    }

    /// The stage after this one; nil once everything is converted.
    static func nextStage(_ stage: Int) -> Int? { stage >= lastStage ? nil : stage + 1 }

    /// Jellyfin offers neither the file nor a conversion at stage 0 (an account it does not let convert, a file above
    /// the quality asked): the bitrate to ask again with, the file as it is rather than nothing.
    static func uncappedBitrate(_ source: MediaSource, stage: Int, bitrate: Int) -> Int? {
        stage == 0 && source.supportsDirectPlay != true && source.transcodingUrl == nil && bitrate < fullBitrate ? fullBitrate : nil
    }

    struct Stream: Equatable {
        /// The address under the server's, before it is signed.
        var path: String
        var playMethod: String
        var hls: Bool
        /// Text subtitles come in the HLS stream itself.
        var inband: Bool
        /// Those subtitles are timed for MPEG-TS segments while the stream's are fMP4 (Jellyfin's own playlists, without
        /// Mira's extension): Apple's player would show every line 10 s late, Mira draws them itself (`drawsSubtitles`).
        var lateSubtitles = false
    }

    /// The stream to play from PlaybackInfo's media source: the file as it is at stage 0 when Jellyfin allows it (MP4
    /// first among its containers), else its conversion, with every text subtitle in the HLS stream for Apple's menu
    /// (appleStream). `miraHls`: Jellyfin's Mira extension answers, its playlists time those subtitles right on fMP4.
    static func stream(_ source: MediaSource, itemId: String, deviceId: String, stage: Int, subtitleIndex: Int?, miraHls: Bool) -> Stream? {
        if source.supportsDirectPlay == true, source.transcodingUrl == nil, stage == 0 {
            let containers = (source.container ?? "mp4").split(separator: ",").map(String.init)
            let container = containers.first { $0 == "mp4" } ?? containers.first ?? "mp4"
            var path = "Videos/\(itemId)/stream.\(container)?Static=true&mediaSourceId=\(encode(source.id ?? itemId))&deviceId=\(encode(deviceId))"
            if let tag = source.eTag, !tag.isEmpty { path += "&Tag=\(encode(tag))" }
            return Stream(path: path, playMethod: "DirectPlay", hls: false, inband: false)
        }
        guard let address = source.transcodingUrl else { return nil }
        let hls = source.transcodingSubProtocol?.lowercased() == "hls" || address.range(of: ".m3u8", options: .caseInsensitive) != nil
        var stream = Stream(path: address, playMethod: copiesVideo(address) ? "DirectStream" : "Transcode", hls: hls, inband: false)
        if hls { (stream.path, stream.inband, stream.lateSubtitles) = appleStream(address, source: source, subtitleIndex: subtitleIndex, miraHls: miraHls) }
        return stream
    }

    /// Why Jellyfin converts, as its address says (TranscodeReasons): none of these, and the video is copied as it is.
    static func copiesVideo(_ address: String) -> Bool {
        if address.range(of: "allowVideoStreamCopy=false", options: .caseInsensitive) != nil { return false }
        let reasons = URLComponents(string: "http://x/" + address.drop { $0 == "/" })?.queryItems?.first { $0.name == "TranscodeReasons" }?.value ?? ""
        return !["Video", "RefFrames", "ContainerBitrate", "SubtitleCodec"].contains { reasons.contains($0) }
    }

    /// The address of a conversion for Apple's player: every text subtitle in the HLS stream, the chosen one first.
    /// Jellyfin lists them there only with SubtitleMethod=Hls; it writes SubtitleMethod=Encode even with none chosen.
    /// Never for pictures: Jellyfin draws those into the video. Jellyfin times these subtitles for MPEG-TS segments
    /// (X-TIMESTAMP-MAP=MPEGTS:900000, 10 s late on fMP4 in Apple's player): fMP4 goes through Mira's extension, which
    /// serves the same playlists with the subtitles in time and with Mira's names. Without it, they come late (the
    /// third value): Mira draws them itself, Apple's are left for Picture in Picture and AirPlay.
    static func appleStream(_ address: String, source: MediaSource, subtitleIndex: Int?, miraHls: Bool) -> (String, Bool, Bool) {
        let chosen = source.subtitles.first { $0.index == subtitleIndex }
        if source.textSubtitles.isEmpty || (chosen != nil && chosen?.isTextSubtitleStream != true) { return (address, false, false) }
        var next = address.replacingOccurrences(of: "&SubtitleMethod=[^&]*", with: "", options: [.regularExpression, .caseInsensitive])
        if let chosen, next.range(of: "[?&]SubtitleStreamIndex=", options: [.regularExpression, .caseInsensitive]) == nil {
            next += "&SubtitleStreamIndex=\(chosen.index)"
        }
        next += (next.contains("?") ? "&" : "?") + "SubtitleMethod=Hls"
        let fmp4 = next.range(of: "[?&]SegmentContainer=mp4", options: [.regularExpression, .caseInsensitive]) != nil
        if miraHls, fmp4 {
            next = next.replacingOccurrences(of: "^/?videos/([0-9a-fA-F-]+)/master\\.m3u8", with: "Mira/hls/$1/master.m3u8", options: [.regularExpression, .caseInsensitive])
            let names = TrackNames.menuNames(source).sorted { $0.key < $1.key }.map { "\($0.key):\($0.value.replacingOccurrences(of: "|", with: "/"))" }.joined(separator: "|")
            next += "&MiraNames=\(encode(names))"
            return (next, true, false)
        }
        return (next, true, fmp4)
    }

    /// Mira draws the chosen text subtitle itself, from the whole track, Apple's off: shifted by the person, or late in
    /// the stream (`Stream.lateSubtitles`). Never in Picture in Picture nor on an AirPlay television, which show only
    /// Apple's.
    static func drawsSubtitles(delay: Double, late: Bool, pictureInPicture: Bool, external: Bool) -> Bool {
        (delay != 0 || late) && !pictureInPicture && !external
    }

    // MARK: Where a title starts

    /// Under this much watched (seconds), a title resumes exactly where it was left (resume.json).
    static let resumeBackFrom: Double = 30

    /// « Resume a little earlier »: `back` seconds before where the title was left, to pick up the thread rather than
    /// land mid-sentence; exactly there under 30 s (resumeBack of Mira web, PlaybackSession.ResumeBack of Core).
    static func resumeBack(_ position: Double, back: Double) -> Double {
        back > 0 && position >= resumeBackFrom ? max(0, position - back) : position
    }

    /// Where a title starts (ticks): where it was left, `back` seconds before, unless asked from the start, resuming
    /// is off, or it is not worth resuming (ItemText.resumable: its first minute, its last 10 %; StartAt of Core).
    /// `asked`: exactly there, whatever the title and Settings say (« Try again », from where it failed).
    static func startTicks(_ item: Item, fromStart: Bool, resume: Bool = true, back: Int = 0, at asked: Int64? = nil) -> Int64 {
        if let asked { return max(0, asked) }
        guard !fromStart, resume, ItemText.resumable(item), let position = item.userData?.playbackPositionTicks else { return 0 }
        let seconds = Double(position) / Double(ItemText.ticksPerSecond)
        let at = resumeBack(seconds, back: Double(back))
        return at == seconds ? position : Int64((at * Double(ItemText.ticksPerSecond)).rounded())
    }

    static func encode(_ text: String) -> String {
        text.addingPercentEncoding(withAllowedCharacters: CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "-._~"))) ?? text
    }
}

/// The names of a file's tracks, in Mira's words (trackText of Mira web): its title, else its language, with what tells
/// two apart.
enum TrackNames {
    /// The ISO 639-2 « bibliographic » codes Jellyfin also writes (fre, ger…), as the codes Apple reads.
    private static let bibliographic = [
        "fre": "fr", "ger": "de", "chi": "zh", "dut": "nl", "cze": "cs", "gre": "el", "per": "fa", "rum": "ro", "slo": "sk",
        "alb": "sq", "arm": "hy", "baq": "eu", "bur": "my", "geo": "ka", "ice": "is", "mac": "mk", "mao": "mi", "may": "ms",
        "tib": "bo", "wel": "cy",
    ]

    static func language(_ code: String?, locale: Locale = .current) -> String? {
        guard var code = code?.trimmingCharacters(in: .whitespaces).lowercased(), !code.isEmpty, code != "und", code != "mis", code != "zxx" else { return nil }
        code = String(code.split(whereSeparator: { $0 == "-" || $0 == "_" }).first ?? "")
        code = bibliographic[code] ?? code
        // ISO 639-2 (jpn, eng) as the two letters Apple names best.
        if code.count == 3, let short = Locale.LanguageCode(code).identifier(.alpha2) { code = short }
        return locale.localizedString(forLanguageCode: code).map { $0.prefix(1).uppercased() + $0.dropFirst() }
    }

    private static let codecs = [
        "aac": "AAC", "ac3": "Dolby Digital", "eac3": "Dolby Digital Plus", "truehd": "Dolby TrueHD", "dts": "DTS", "flac": "FLAC",
        "mp3": "MP3", "opus": "Opus", "vorbis": "Vorbis", "alac": "ALAC", "pcm_s16le": "PCM", "pcm_s24le": "PCM",
        "subrip": "SRT", "srt": "SRT", "ass": "ASS", "ssa": "SSA", "webvtt": "WebVTT", "vtt": "WebVTT", "mov_text": "MP4",
        "pgssub": "PGS", "hdmv_pgs_subtitle": "PGS", "dvdsub": "DVD", "dvd_subtitle": "DVD", "dvbsub": "DVB",
    ]

    static func channels(_ count: Int) -> String {
        switch count {
        case 1: String(localized: "Mono")
        case 2: String(localized: "Stereo")
        case 6: "5.1"
        case 8: "7.1"
        default: String(localized: "\(count) channels")
        }
    }

    /// « English », « English (Commentary · AAC · Stereo) »: the label and its details, the language first as on Windows and
    /// the Mac (`PlayerText.Track`, panel A of 2026-12-10). What the title says beside the language and the format goes to
    /// the details (`beside`); a track of no known language is named by its title, else « Track n ». `whole`: the title as it
    /// is, unless it only says the language again; `region`: the region of its language's code; `numbered`: « Track n »
    /// first: when another track would show the same line (`lines`).
    static func text(_ stream: MediaStream, number: Int, locale: Locale = .current, whole: Bool = false, region: String? = nil, numbered: Bool = false) -> (label: String, details: String) {
        let name = language(stream.language, locale: locale)
        let title = (stream.title ?? "").trimmingCharacters(in: .whitespaces)
        let format = stream.codec.flatMap { codecs[$0.lowercased()] }
        let label = name ?? (!title.isEmpty ? title : String(localized: "Track \(number)"))
        var details = numbered ? [String(localized: "Track \(number)")] : []
        if let name, !title.isEmpty {
            let languages = [name] + ["fr", "en"].compactMap { language(stream.language, locale: Locale(identifier: $0)) }
            let said = languages.contains { $0.compare(title, options: .caseInsensitive) == .orderedSame }
            if let kept = whole && !said ? title : beside(title, languages: languages, format: format, forced: stream.isForced == true) {
                details.append(kept.prefix(1).uppercased() + kept.dropFirst())
            }
        }
        if let region { details.append(region) }
        if let format { details.append(format) }
        if stream.type == "Audio", let count = stream.channels, count > 0 { details.append(channels(count)) }
        if stream.isForced == true { details.append(String(localized: "forced")) }
        if stream.isExternal == true { details.append(String(localized: "external file")) }
        return (label.prefix(1).uppercased() + label.dropFirst(), details.joined(separator: " · "))
    }

    /// What a track's title says beside the rest of its line: nil when it only says its language (in French or English), its
    /// format, channels or bitrate again; what follows them when it starts with them, without its brackets (« English
    /// [SDH] »: « SDH », « Français (VFF) »: « VFF »); the whole title otherwise. As PlayerText.Beside of Core, cases shared
    /// in tests/fixtures/track-names.json.
    private static func beside(_ title: String, languages: [String], format: String?, forced: Bool) -> String? {
        let escaped = { (text: String) in NSRegularExpression.escapedPattern(for: text) }
        var formats = formatWords
        if let format, format.range(of: "^(?:\(formatWords))$", options: loosely) == nil { formats += "|" + escaped(format) }
        let said = "^(?:(?:\(languages.map(escaped).joined(separator: "|"))|\(formats)|\(trackWords)\(forced ? "|forced|forcée?s?" : ""))(?!\\p{L})|\(soundWords))"
        func after(_ text: String) -> String {
            var text = text, before = ""
            while text != before {
                before = text
                text = text.trimmingCharacters(in: separators)
                if text.range(of: #"^[(\[{][^()\[\]{}]*[)\]}]$"#, options: .regularExpression) != nil { text = String(text.dropFirst().dropLast()) }
                text = text.replacingOccurrences(of: said, with: "", options: loosely)
            }
            return text
        }
        // Brackets that say nothing more, wherever they are: « Commentary (English AAC 2.0) ».
        var rest = "", left = title[...]
        while let brackets = left.range(of: #"[(\[{][^()\[\]{}]*[)\]}]"#, options: .regularExpression) {
            let inside = left[brackets]
            rest += left[..<brackets.lowerBound] + (after(String(inside.dropFirst().dropLast())).isEmpty ? " " : inside)
            left = left[brackets.upperBound...]
        }
        rest = after(rest + left)
        // The format at the end too (« Signs & Songs ASS »), not the language: « Commentary in English ».
        var before = ""
        while rest != before {
            before = rest
            rest = rest.replacingOccurrences(of: "\\s+(?:(?:\(formats))|\(soundWords))$", with: "", options: loosely)
            while let last = rest.unicodeScalars.last, separators.contains(last) { rest.unicodeScalars.removeLast() }
        }
        return rest.isEmpty ? nil : rest
    }

    private static let loosely: String.CompareOptions = [.regularExpression, .caseInsensitive]
    private static let separators = CharacterSet(charactersIn: " \t\u{a0}-–—:|/\\·•,._~+&@")
    /// The formats as titles write them; « DTS:X » says more than « DTS ».
    private static let formatWords = #"dolby(?:\s*digital)?(?:\s*plus|\+)?(?:\s*true-?hd)?|true-?hd|dts(?![\s:-]*x\b)(?:[\s-]*(?:hd|es)\b)?(?:[\s-]*(?:ma|hra|master\s+audio)\b)?|e-?ac-?3|ac-?3|ddp?\+?|(?:he-?)?aac(?:[\s-]*lc\b)?|flac|l?pcm|mp3|opus|vorbis|subrip|srt|ass|ssa|pgs|sup|vobsub|web-?vtt|hdmv"#
    private static let trackWords = #"subtitles?|subs?|sous-titres?|audio(?![\s-]*descri)|track|piste"#
    private static let soundWords = #"(?:st[eé]r[eé]o|mono|surround)(?!\p{L})|\d\.\d(?:\.\d)?(?!\d)(?:\s*(?:ch|channels?|canaux)\b)?|\d\s*(?:ch|channels?|canaux)\b|\d+(?:[.,]\d+)?\s*(?:kb(?:ps|/s|it/s)|k?hz|bits?)\b"#

    /// The region or script of a language's code (« pt-BR »: « BR », « zh-hant »: « Hant »); nil without one.
    private static func region(_ code: String?) -> String? {
        let parts = (code ?? "").trimmingCharacters(in: .whitespaces).split(omittingEmptySubsequences: false) { $0 == "-" || $0 == "_" }
        guard parts.count > 1, let last = parts.last, (2...4).contains(last.count), last.allSatisfy({ $0.isASCII && ($0.isLetter || $0.isNumber) }) else { return nil }
        return last.count == 4 ? last.prefix(1).uppercased() + last.dropFirst().lowercased() : last.uppercased()
    }

    /// The lines of tracks of one list. Two that would show the same line show their whole titles (« DTS-HD MA 5.1 »,
    /// « DTS 5.1 »), then the region of their languages (« BR », « PT »), when these tell them apart; otherwise their numbers
    /// (a DTS-HD MA track and its DTS core, both « English »). MpvLists.Tracks of Core.
    static func lines(_ streams: [MediaStream], among all: [MediaStream]? = nil, locale: Locale = .current) -> [(label: String, details: String)] {
        let numbers = streams.enumerated().map { ((all ?? streams).firstIndex(of: $0.element) ?? $0.offset) + 1 }
        var lines = zip(streams, numbers).map { text($0, number: $1, locale: locale) }
        func tell(_ apart: (MediaStream) -> String, _ region: (MediaStream) -> String?, numbered: Bool = false) {
            for twins in Dictionary(grouping: streams.indices, by: { [streams[$0].type ?? "", lines[$0].label, lines[$0].details] }).values
            where Set(twins.map { apart(streams[$0]).lowercased() }).count > 1 {
                for index in twins { lines[index] = text(streams[index], number: numbers[index], locale: locale, whole: true, region: region(streams[index]), numbered: numbered) }
            }
        }
        tell({ ($0.title ?? "").trimmingCharacters(in: .whitespaces) }, { _ in nil })
        tell({ region($0.language) ?? "" }, { region($0.language) })
        tell({ String($0.index) }, { region($0.language) }, numbered: true)
        return lines
    }

    /// A track's name in a list of its kind: its label alone, with its details when another one has the same (`lines` tells
    /// them apart). Numbered « Track n » by their place among `all` (the list they come from).
    static func names(_ streams: [MediaStream], among all: [MediaStream]? = nil, locale: Locale = .current) -> [Int: String] {
        let texts = zip(streams, lines(streams, among: all, locale: locale)).map { (stream: $0, text: $1) }
        var names: [Int: String] = [:]
        for entry in texts {
            let twin = texts.contains { $0.stream.index != entry.stream.index && $0.text.label == entry.text.label }
            names[entry.stream.index] = twin && !entry.text.details.isEmpty ? "\(entry.text.label) (\(entry.text.details))" : entry.text.label
        }
        return names
    }

    /// Each text subtitle's name in Apple's menu, by Jellyfin index (menuNames of Mira web).
    static func menuNames(_ source: MediaSource, locale: Locale = .current) -> [Int: String] {
        names(source.textSubtitles, among: source.subtitles, locale: locale)
    }

    /// The track of the same language in another episode's file (and forced or not alike, for subtitles), to keep the
    /// languages chosen from one episode to the next; nil when it has none.
    static func same(_ stream: MediaStream?, in streams: [MediaStream]) -> MediaStream? {
        // One language whatever its code: « ja » in one file, « jpn » in the next (TrackChoice.key, as Core).
        guard let stream, TrackChoice.key(stream.language) != nil else { return nil }
        let alike = streams.filter { TrackChoice.same($0.language, stream.language) }
        return alike.first { ($0.isForced ?? false) == (stream.isForced ?? false) && ($0.title ?? "") == (stream.title ?? "") }
            ?? alike.first { ($0.isForced ?? false) == (stream.isForced ?? false) } ?? alike.first
    }
}
