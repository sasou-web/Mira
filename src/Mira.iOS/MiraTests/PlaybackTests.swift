import Foundation
import Testing
@testable import Mira

private final class Fixtures {
    /// A file of tests/fixtures, copied into the test bundle (project.yml).
    static func json(_ name: String) throws -> [String: Any] {
        let url = try #require(Bundle(for: Fixtures.self).url(forResource: name, withExtension: "json"))
        return try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
    }
}

@Suite("Lecture")
struct PlaybackTests {
    private func source(_ fields: (inout MediaSource) -> Void = { _ in }) -> MediaSource {
        var source = MediaSource(id: "abcdef0123456789abcdef0123456789", container: "mov,mp4,m4a", supportsDirectPlay: true)
        fields(&source)
        return source
    }

    private func subtitle(_ index: Int, _ language: String, text: Bool = true, codec: String = "subrip") -> MediaStream {
        MediaStream(index: index, type: "Subtitle", codec: codec, language: language, isTextSubtitleStream: text)
    }

    @Test("Qualité : les mêmes cas que Mira web, Windows et Mac (bitrate.json)")
    func knownBitrate() throws {
        let fixture = try Fixtures.json("bitrate")
        let now = Date()
        for case let entry as [Any] in try #require(fixture["known"] as? [Any]) {
            let choice = (entry[0] as? String) ?? String((entry[0] as? Int) ?? 0)
            let measure = (entry[2] as? [Double]).map { (at: now.addingTimeInterval(-$0[0] * 60), speed: $0[1]) }
            let expected = entry[4] as? Int
            let found = PlaybackPlan.knownBitrate(choice, atHome: entry[1] as? Bool ?? false, measure: measure, now: now, fileBitrate: entry[3] as? Int ?? 0)
            #expect(found == expected, "\(entry)")
        }
        for case let entry as [Any] in try #require(fixture["home"] as? [Any]) {
            let host = try #require(entry[0] as? String)
            let server = try #require(URL(string: "http://\(host):8096"))
            #expect(ServerAddress.isHome(server) == (entry[1] as? Bool), "\(host)")
        }
    }

    @Test("Données mobiles : plafond en 4G, en partage de connexion et en mode Données réduites, rien en Wi-Fi")
    func mobileCap() {
        #expect(PlaybackPlan.mobileCap("saver", expensive: false, constrained: false) == nil)
        #expect(PlaybackPlan.mobileCap("saver", expensive: true, constrained: false) == 2_000_000)
        #expect(PlaybackPlan.mobileCap("standard", expensive: true, constrained: false) == 6_000_000)
        #expect(PlaybackPlan.mobileCap("standard", expensive: true, constrained: true) == 2_000_000)
        #expect(PlaybackPlan.mobileCap("standard", expensive: false, constrained: true) == 2_000_000)
        #expect(PlaybackPlan.mobileCap("max", expensive: true, constrained: true) == nil)
        #expect(PlaybackPlan.capped(PlaybackPlan.fullBitrate, by: 2_000_000) == 2_000_000)
        #expect(PlaybackPlan.capped(1_500_000, by: 2_000_000) == 1_500_000)
        #expect(PlaybackPlan.capped(20_000_000, by: nil) == 20_000_000)
        #expect(!PlaybackPlan.measures(under: 2_000_000))
        #expect(PlaybackPlan.measures(under: 6_000_000))
        #expect(PlaybackPlan.measures(under: nil))
    }

    @Test("Données mobiles : la lecture suit le réseau qui change")
    func mobileReopens() {
        let full = PlaybackPlan.fullBitrate
        // Wi-Fi quitté pour la 4G : plus bas, même en groupe et même pour le fichier tel quel.
        #expect(PlaybackPlan.reopens(bitrate: full, askedUnder: nil, now: 2_000_000, directPlay: true, inGroup: true))
        // Déjà sous le plafond : rien.
        #expect(!PlaybackPlan.reopens(bitrate: 1_500_000, askedUnder: nil, now: 2_000_000, directPlay: false, inGroup: false))
        // Retour au Wi-Fi : plus haut seulement si le plafond tenait la conversion, jamais en groupe.
        #expect(PlaybackPlan.reopens(bitrate: 2_000_000, askedUnder: 2_000_000, now: nil, directPlay: false, inGroup: false))
        #expect(!PlaybackPlan.reopens(bitrate: 2_000_000, askedUnder: 2_000_000, now: nil, directPlay: false, inGroup: true))
        #expect(!PlaybackPlan.reopens(bitrate: 2_000_000, askedUnder: 2_000_000, now: nil, directPlay: true, inGroup: false))
        #expect(!PlaybackPlan.reopens(bitrate: 1_500_000, askedUnder: 2_000_000, now: nil, directPlay: false, inGroup: false))
        #expect(PlaybackPlan.reopens(bitrate: 2_000_000, askedUnder: 2_000_000, now: 6_000_000, directPlay: false, inGroup: false))
        #expect(!PlaybackPlan.reopens(bitrate: 2_000_000, askedUnder: 2_000_000, now: 2_000_000, directPlay: false, inGroup: false))
    }

    @Test("La cascade : tel quel, vidéo convertie, tout converti")
    func stages() {
        #expect(PlaybackPlan.stageRequest(0) == .init(lastResort: false, directPlay: true, directStream: true, videoCopy: true, audioCopy: true))
        #expect(PlaybackPlan.stageRequest(1) == .init(lastResort: false, directPlay: false, directStream: false, videoCopy: false, audioCopy: true))
        #expect(PlaybackPlan.stageRequest(2) == .init(lastResort: true, directPlay: false, directStream: false, videoCopy: false, audioCopy: false))
        #expect(PlaybackPlan.nextStage(0) == 1)
        #expect(PlaybackPlan.nextStage(2) == nil)
        #expect(PlaybackPlan.uncappedBitrate(source { $0.supportsDirectPlay = false }, stage: 0, bitrate: 8_000_000) == PlaybackPlan.fullBitrate)
        #expect(PlaybackPlan.uncappedBitrate(source(), stage: 0, bitrate: 8_000_000) == nil)
        #expect(PlaybackPlan.uncappedBitrate(source { $0.supportsDirectPlay = false }, stage: 1, bitrate: 8_000_000) == nil)
    }

    @Test("Un film en plusieurs versions : son propre fichier, celui que Jellyfin envoie et dont il compte la progression (Jellyfin 10.9 et 10.10 répondent la plus large d'abord)")
    func ownVersion() {
        let long = MediaSource(id: "long", container: "mkv"), own = MediaSource(id: "film", container: "mkv")
        #expect(Item(id: "film", mediaSources: [long, own]).ownSource?.id == "film")
        #expect(Item(id: "FILM", mediaSources: [long, own]).ownSource?.id == "film")
        #expect(Item(id: "film", mediaSources: [own, long]).ownSource?.id == "film")
        #expect(Item(id: "film", mediaSources: [long]).ownSource?.id == "long")
        #expect(Item(id: "film").ownSource == nil)
        // PlaybackInfo's answer when no version is asked: all of them, each with what Jellyfin decided for it.
        #expect(MediaSource.own([long, own], of: "film")?.id == "film")
        #expect(MediaSource.own([], of: "film") == nil)
        #expect(MediaSource.own(nil, of: "film") == nil)
    }

    @Test("Le fichier tel quel, en MP4")
    func directPlay() throws {
        let stream = try #require(PlaybackPlan.stream(source { $0.eTag = "e1" }, itemId: "item", deviceId: "phone 1", stage: 0, subtitleIndex: -1, miraHls: true))
        #expect(stream.path == "Videos/item/stream.mp4?Static=true&mediaSourceId=abcdef0123456789abcdef0123456789&deviceId=phone%201&Tag=e1")
        #expect(stream.playMethod == "DirectPlay")
        #expect(!stream.hls)
        // Past stage 0, never the file as it is.
        #expect(PlaybackPlan.stream(source(), itemId: "item", deviceId: "d", stage: 1, subtitleIndex: -1, miraHls: true) == nil)
    }

    @Test("Une conversion pour le lecteur d'Apple : les sous-titres texte dans le flux HLS, par l'extension en fMP4")
    func conversion() throws {
        let address = "/videos/abcdef01-2345-6789-abcd-ef0123456789/master.m3u8?DeviceId=d&MediaSourceId=abc&VideoCodec=h264&SegmentContainer=mp4&SubtitleMethod=Encode&TranscodeReasons=ContainerNotSupported"
        let file = source {
            $0.supportsDirectPlay = false
            $0.transcodingUrl = address
            $0.transcodingSubProtocol = "hls"
            $0.mediaStreams = [subtitle(2, "fre"), subtitle(3, "eng"), subtitle(4, "eng", text: false, codec: "PGSSUB")]
        }
        let stream = try #require(PlaybackPlan.stream(file, itemId: "item", deviceId: "d", stage: 0, subtitleIndex: 3, miraHls: true))
        #expect(stream.hls && stream.inband && !stream.lateSubtitles)
        #expect(stream.playMethod == "DirectStream")
        #expect(stream.path.hasPrefix("Mira/hls/abcdef01-2345-6789-abcd-ef0123456789/master.m3u8?"))
        #expect(!stream.path.contains("SubtitleMethod=Encode"))
        #expect(stream.path.contains("&SubtitleStreamIndex=3&SubtitleMethod=Hls&MiraNames="))
        // Without the extension, Jellyfin's own playlists: their WebVTT say MPEGTS:900000 (MPEG-TS segments start at
        // 10 s, fMP4 ones at 0, as Jellyfin 12.1 makes them), 10 s late in Apple's player: Mira draws them.
        let plain = try #require(PlaybackPlan.stream(file, itemId: "item", deviceId: "d", stage: 0, subtitleIndex: -1, miraHls: false))
        #expect(plain.path.hasPrefix("/videos/") && plain.path.hasSuffix("&SubtitleMethod=Hls"))
        #expect(plain.inband && plain.lateSubtitles)
        // MPEG-TS segments: in time, Apple's draw them.
        let ts = source {
            $0.supportsDirectPlay = false
            $0.transcodingUrl = address.replacingOccurrences(of: "SegmentContainer=mp4", with: "SegmentContainer=ts")
            $0.transcodingSubProtocol = "hls"
            $0.mediaStreams = [subtitle(2, "fre")]
        }
        let inTime = try #require(PlaybackPlan.stream(ts, itemId: "item", deviceId: "d", stage: 0, subtitleIndex: 2, miraHls: false))
        #expect(inTime.inband && !inTime.lateSubtitles)
        // Pictures chosen: Jellyfin draws them into the video, nothing in the stream.
        let burned = try #require(PlaybackPlan.stream(file, itemId: "item", deviceId: "d", stage: 0, subtitleIndex: 4, miraHls: true))
        #expect(burned.path == address && !burned.inband && !burned.lateSubtitles)
        let burnedHere = try #require(PlaybackPlan.stream(file, itemId: "item", deviceId: "d", stage: 0, subtitleIndex: 4, miraHls: false))
        #expect(!burnedHere.inband && !burnedHere.lateSubtitles)
    }

    @Test("Sous-titres dessinés par Mira : décalés, ou en retard dans le flux ; jamais en image dans l'image ni sur AirPlay")
    func drawnSubtitles() {
        #expect(!PlaybackPlan.drawsSubtitles(delay: 0, late: false, pictureInPicture: false, external: false))
        #expect(PlaybackPlan.drawsSubtitles(delay: 0, late: true, pictureInPicture: false, external: false))
        #expect(PlaybackPlan.drawsSubtitles(delay: -1.5, late: false, pictureInPicture: false, external: false))
        #expect(PlaybackPlan.drawsSubtitles(delay: 2, late: true, pictureInPicture: false, external: false))
        // Picture in Picture and an AirPlay television show only Apple's.
        #expect(!PlaybackPlan.drawsSubtitles(delay: 0, late: true, pictureInPicture: true, external: false))
        #expect(!PlaybackPlan.drawsSubtitles(delay: 2, late: false, pictureInPicture: false, external: true))
    }

    @Test("Vidéo copiée ou convertie, d'après TranscodeReasons")
    func copies() {
        #expect(PlaybackPlan.copiesVideo("/videos/x/master.m3u8?VideoCodec=h264&TranscodeReasons=AudioCodecNotSupported"))
        #expect(!PlaybackPlan.copiesVideo("/videos/x/master.m3u8?TranscodeReasons=VideoCodecNotSupported,AudioCodecNotSupported"))
        #expect(!PlaybackPlan.copiesVideo("/videos/x/master.m3u8?allowVideoStreamCopy=false"))
    }

    @Test("Reprise : là où le titre s'est arrêté, sauf presque fini ou depuis le début")
    func start() {
        var film = Item(id: "f")
        film.runTimeTicks = 1000 * ItemText.ticksPerSecond
        film.userData = UserData(playbackPositionTicks: 300 * ItemText.ticksPerSecond)
        #expect(PlaybackPlan.startTicks(film, fromStart: false) == 300 * ItemText.ticksPerSecond)
        #expect(PlaybackPlan.startTicks(film, fromStart: true) == 0)
        film.userData?.playbackPositionTicks = 980 * ItemText.ticksPerSecond
        #expect(PlaybackPlan.startTicks(film, fromStart: false) == 0)
        // Watched before, left halfway again: Jellyfin 12 keeps it watched, with the position of this new viewing.
        film.userData = UserData(playbackPositionTicks: 300 * ItemText.ticksPerSecond, played: true)
        #expect(PlaybackPlan.startTicks(film, fromStart: false) == 300 * ItemText.ticksPerSecond)
        film.userData?.playbackPositionTicks = 0
        #expect(PlaybackPlan.startTicks(film, fromStart: false) == 0)
    }

    @Test("« Réessayer » après une panne : là où le titre s'est arrêté, quoi que disent les réglages et son ancienne place (C5-3)")
    func retry() {
        let second = ItemText.ticksPerSecond
        var film = Item(id: "f")
        film.runTimeTicks = 1000 * second
        film.userData = UserData(playbackPositionTicks: 300 * second)
        for at in [0, 12 * second, 700 * second, 980 * second] {
            #expect(PlaybackPlan.startTicks(film, fromStart: false, back: 10, at: at) == at)
            #expect(PlaybackPlan.startTicks(film, fromStart: false, resume: false, at: at) == at)
        }
        #expect(PlaybackPlan.startTicks(film, fromStart: false, at: nil) == 300 * second)
    }

    @Test("Noms des pistes : langue, détails quand deux se ressemblent, forcés")
    func trackNames() {
        let english = Locale(identifier: "en_US")
        let file = source {
            $0.mediaStreams = [
                MediaStream(index: 1, type: "Audio", codec: "eac3", language: "jpn", channels: 6),
                MediaStream(index: 2, type: "Audio", codec: "aac", language: "fre", channels: 2),
                subtitle(3, "fre"), subtitle(4, "fre", codec: "ass"),
                MediaStream(index: 5, type: "Subtitle", codec: "subrip", language: "eng", title: "Signs", isForced: true, isTextSubtitleStream: true),
            ]
        }
        #expect(TrackNames.names(file.audio, locale: english) == [1: "Japanese", 2: "French"])
        #expect(TrackNames.menuNames(file, locale: english) == [3: "French (SRT)", 4: "French (ASS)", 5: "English"])
        #expect(TrackNames.text(file.subtitles[2], number: 3, locale: english).details.hasPrefix("Signs · SRT · "))
        // The language first, as on Windows and the Mac: a title that only says the format again is left out.
        let flac = MediaStream(index: 9, type: "Audio", codec: "flac", language: "jpn", title: "FLAC 2.0", channels: 2)
        #expect(TrackNames.text(flac, number: 1, locale: english).label == "Japanese" && !TrackNames.text(flac, number: 1, locale: english).details.contains("FLAC 2.0"))
        let commentary = MediaStream(index: 10, type: "Audio", codec: "aac", title: "Commentary")
        #expect(TrackNames.text(commentary, number: 2, locale: english).label == "Commentary")
        let next = [MediaStream(index: 7, type: "Subtitle", language: "fre", isForced: true), MediaStream(index: 8, type: "Subtitle", language: "fre")]
        #expect(TrackNames.same(file.subtitles[0], in: next)?.index == 8)
        #expect(TrackNames.same(nil, in: next) == nil)
        // The next episode names its tracks « ja » and « fra »: the same languages still (audit I2).
        let audio = [MediaStream(index: 1, type: "Audio", language: "fra"), MediaStream(index: 2, type: "Audio", language: "ja")]
        #expect(TrackNames.same(file.audio[0], in: audio)?.index == 2)
        #expect(TrackNames.same(file.subtitles[0], in: [MediaStream(index: 9, type: "Subtitle", language: "fr")])?.index == 9)
    }

    /// tests/fixtures/track-names.json, shared with Mira for Windows and Mac (PlayerText and MpvLists of Core).
    @Test("Noms des pistes : jamais deux lignes pareilles pour deux pistes différentes")
    func trackTitles() throws {
        let english = Locale(identifier: "en_US")
        let url = try #require(Bundle(for: Fixtures.self).url(forResource: "track-names", withExtension: "json"))
        let fixture = try JSONDecoder().decode(JSONValue.self, from: Data(contentsOf: url)).object
        guard case let .array(titles)? = fixture?["titles"], case let .array(lists)? = fixture?["lists"] else { Issue.record("track-names"); return }
        #expect(titles.count > 10 && lists.count > 3)
        /// What a line shows of a track: what is kept of its title, then its format, its channels, whether it is forced.
        func line(_ kept: JSONValue?, _ stream: MediaStream) -> String {
            var bare = stream
            bare.title = nil
            let rest = TrackNames.text(bare, number: 1, locale: english).details
            return [kept?.string, rest].compactMap { $0 }.joined(separator: " · ")
        }
        func stream(_ row: JSONValue, _ index: Int) -> MediaStream {
            let x = row.object ?? [:], audio = x["type"]?.string == "audio"
            return MediaStream(index: index, type: audio ? "Audio" : "Subtitle", codec: x["codec"]?.string, language: x["lang"]?.string, title: x["title"]?.string,
                               isForced: x["forced"]?.bool == true, channels: x["channels"]?.number.map { Int($0) })
        }
        for row in titles {
            let track = stream(row, 1)
            let shown = TrackNames.text(track, number: 1, locale: english).details
            #expect(shown == line(row.object?["kept"], track), "« \(track.title ?? "") »")
        }
        for row in lists {
            guard case let .array(tracks)? = row.object?["tracks"], case let .array(kept)? = row.object?["kept"] else { Issue.record("list"); continue }
            let streams = tracks.enumerated().map { stream($0.element, $0.offset) }
            #expect(TrackNames.lines(streams, locale: english).map(\.details) == zip(kept, streams).map(line), "\(row.object?["name"]?.string ?? "")")
        }
        // In a menu: the language alone until two look the same.
        let twins = [MediaStream(index: 1, type: "Subtitle", codec: "subrip", language: "eng", title: "English"),
                     MediaStream(index: 2, type: "Subtitle", codec: "subrip", language: "eng", title: "English [SDH]"),
                     MediaStream(index: 3, type: "Subtitle", codec: "subrip", language: "fre", title: "French")]
        #expect(TrackNames.names(twins, locale: english) == [1: "English (SRT)", 2: "English (SDH · SRT)", 3: "French"])
    }

    @Test("Le profil d'appareil : MP4 tel quel, HLS fMP4 H.264 d'abord, sous-titres texte dans le flux")
    func profile() throws {
        let profile = PlaybackProfile.make(bitrate: 20_000_000, device: .init(hevc: true, av1: false, hdr: true, hevcLevel: 156))
        #expect(profile["MaxStreamingBitrate"] as? Int == 20_000_000)
        let hls = try #require((profile["TranscodingProfiles"] as? [[String: Any]])?.first)
        #expect(hls["Protocol"] as? String == "hls" && hls["Container"] as? String == "mp4" && hls["VideoCodec"] as? String == "h264,hevc")
        let subtitles = try #require(profile["SubtitleProfiles"] as? [[String: Any]])
        #expect(subtitles.first?["Method"] as? String == "Hls")
        #expect(!subtitles.contains { $0["Method"] as? String == "External" })
        #expect(try JSONSerialization.data(withJSONObject: profile).count > 500)
        #expect(try JSONSerialization.data(withJSONObject: PlaybackProfile.lastResort(bitrate: 4_000_000)).count > 300)
    }

    @Test("HDR : HDR10, HLG et Dolby Vision 5 toujours, Dolby Vision 8 seulement avec Jellyfin 12.2 ou plus (étiquette hvc1)")
    func dolbyVision() throws {
        func ranges(_ device: PlaybackProfile.Device) throws -> [String] {
            let codecs = try #require(PlaybackProfile.make(bitrate: 20_000_000, device: device)["CodecProfiles"] as? [[String: Any]])
            let hevc = try #require(codecs.first { $0["Codec"] as? String == "hevc" })
            let conditions = try #require(hevc["Conditions"] as? [[String: Any]])
            let range = try #require(conditions.first { $0["Property"] as? String == "VideoRangeType" })
            return (range["Value"] as? String ?? "").split(separator: "|").map(String.init)
        }
        let recent = try ranges(.init(hevc: true, av1: false, hdr: true, hevcLevel: 156, dolbyVision8: true))
        #expect(["SDR", "HDR10", "HDR10Plus", "HLG", "DOVI", "DOVIWithHDR10", "DOVIWithHLG"].allSatisfy { recent.contains($0) })
        #expect(!recent.contains("DOVIWithEL") && !recent.contains("DOVIInvalid"))
        let older = try ranges(.init(hevc: true, av1: false, hdr: true, hevcLevel: 156, dolbyVision8: false))
        #expect(older.contains("DOVI") && older.contains("HDR10") && !older.contains { $0.hasPrefix("DOVIWith") })
        #expect(try ranges(.init(hevc: true, av1: false, hdr: false, hevcLevel: 156)) == ["SDR"])
        #expect(PlaybackProfile.dolbyVision8(server: "12.2.0") && PlaybackProfile.dolbyVision8(server: "12.4.1") && PlaybackProfile.dolbyVision8(server: "13.0.0"))
        #expect(!PlaybackProfile.dolbyVision8(server: "12.1.0") && !PlaybackProfile.dolbyVision8(server: "10.11.3") && !PlaybackProfile.dolbyVision8(server: nil) && !PlaybackProfile.dolbyVision8(server: ""))
    }
}

@Suite("Toujours là")
struct StillWatchingTests {
    @Test("Les mêmes cas que Windows et Mac (still-watching.json)")
    func shared() throws {
        let fixture = try Fixtures.json("still-watching")
        #expect(fixture["episodes"] as? Int == StillWatching.episodes)
        let start = Date(timeIntervalSince1970: 1_800_000_000)
        for case let entry as [Any] in try #require(fixture["cases"] as? [Any]) {
            var watch = StillWatching()
            for case let played as [Any] in try #require(entry[0] as? [Any]) {
                let seconds = try #require(played[0] as? Double)
                watch.started(start.addingTimeInterval(seconds), byItself: try #require(played[1] as? Bool))
            }
            let input = (entry[1] as? Double).map { start.addingTimeInterval($0) }
            let asks = watch.asks(lastInput: input, enabled: try #require(entry[2] as? Bool))
            #expect(asks == (entry[3] as? Bool), "\(entry)")
        }
    }
}

@Suite("Minuterie")
struct SleepTimerTests {
    @Test("Les mêmes cas que Mira web, Windows et Mac (sleep.json)")
    func shared() throws {
        let fixture = try Fixtures.json("sleep")
        for case let entry as [Any] in try #require(fixture["durations"] as? [Any]) {
            let minutes = try #require(entry[0] as? Int)
            #expect(SleepTimer.duration(minutes, french: true) == entry[1] as? String, "\(entry)")
        }
        // In English, one writing of a length all over the app, Windows' and the Mac's (C6-11).
        for (minutes, text) in [(15, "15 min"), (60, "1 hr"), (90, "1 hr 30 min"), (125, "2 hr 5 min")] {
            #expect(SleepTimer.duration(minutes, french: false) == text && ItemText.duration(minutes: minutes, french: false) == text)
        }
        let start = Date(timeIntervalSince1970: 1_800_000_000)
        for case let entry as [Any] in try #require(fixture["status"] as? [Any]) {
            var timer = SleepTimer()
            timer.choose(entry[0] as? Int, now: start)
            let seconds = try #require(entry[1] as? Double)
            let now = start.addingTimeInterval(seconds)
            let due = timer.due(now)
            let status: String? = switch timer.status(now, french: true) {
            case nil: nil
            case .endOfEpisode: "Arrêt à la fin de l’épisode"
            case let .pause(left): "Pause dans \(left)"
            }
            #expect(status == entry[2] as? String, "\(entry)")
            #expect(due == (entry[3] as? Bool), "\(entry)")
        }
    }

    @Test("Ne met en pause qu'une fois")
    func once() {
        var timer = SleepTimer()
        let start = Date()
        timer.choose(15, now: start)
        let first = timer.due(start.addingTimeInterval(900))
        let again = timer.due(start.addingTimeInterval(901))
        #expect(first)
        #expect(!again)
        #expect(timer.chosen == nil)
    }
}

@Suite("Coupures")
struct StallWatchTests {
    private struct Look {
        var t: Int
        var at: Double
        var expecting = true
        var ready = true
        var seeking = false
    }

    /// The looks the player takes, one a second here; the second the stream is stuck, or nil (as stream.test.mjs).
    private func watch(_ looks: [Look]) -> Int? {
        var last = StallWatch()
        let start = Date(timeIntervalSince1970: 1_800_000_000)
        for look in looks {
            last = last.next(now: start.addingTimeInterval(Double(look.t)), at: look.at, expecting: look.expecting, ready: look.ready, seeking: look.seeking)
            if last.stuck { return look.t }
        }
        return nil
    }

    private func seconds(_ from: Int, _ to: Int, _ look: (Int) -> Look) -> [Look] { (from...to).map(look) }

    @Test("Un flux qui avance, ou qu'on n'attend pas, n'est jamais bloqué")
    func playing() {
        #expect(watch(seconds(1, 120) { Look(t: $0, at: Double($0)) }) == nil)
        #expect(watch(seconds(1, 300) { Look(t: $0, at: 12, expecting: false) }) == nil)
    }

    @Test("Lu, puis immobile 15 s")
    func still() {
        let looks = seconds(1, 10) { Look(t: $0, at: Double($0)) } + seconds(11, 60) { Look(t: $0, at: 10, ready: false) }
        #expect(watch(looks) == 11 + Int(StallWatch.stallLimit))
    }

    @Test("Ouvert ou déplacé, rien lu depuis : 45 s")
    func opened() {
        #expect(watch(seconds(1, 120) { Look(t: $0, at: $0 < 3 ? 0 : 600, ready: false) }) == 1 + Int(StallWatch.startLimit))
        #expect(watch(seconds(1, 40) { Look(t: $0, at: 600, ready: false) }) == nil)
        #expect(watch(seconds(1, 120) { Look(t: $0, at: $0 < 5 ? Double($0) : 300, seeking: $0 >= 5) }) == 5 + Int(StallWatch.startLimit))
    }

    @Test("Après une pause, le délai court ; le temps en pause ne compte pas")
    func afterPause() {
        let looks = seconds(1, 10) { Look(t: $0, at: Double($0)) } + seconds(11, 200) { Look(t: $0, at: 10, expecting: false) }
            + seconds(201, 260) { Look(t: $0, at: 10, ready: false) }
        #expect(watch(looks) == 201 + Int(StallWatch.stallLimit))
    }

    @Test("Le serveur interrogé, muet ou qui répond ; une fin avant 90 % n'en est pas une")
    func steps() {
        #expect(StallWatch.step(up: false, reopened: false) == .wait)
        #expect(StallWatch.step(up: false, reopened: true) == .wait)
        #expect(StallWatch.step(up: true, reopened: false) == .reopen)
        #expect(StallWatch.step(up: true, reopened: true) == .fail)
        #expect(StallWatch.forgiven > StallWatch.stallLimit)
        #expect(StallWatch.cut(position: 500, total: 1000))
        #expect(!StallWatch.cut(position: 950, total: 1000))
        #expect(!StallWatch.cut(position: 10, total: 0))
    }
}
