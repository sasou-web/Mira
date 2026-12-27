import Foundation
import Testing
@testable import Mira

/// A title still downloading, played while it comes (tests/fixtures/arriving.json, shared with Mira.Core DownloadPlays and
/// WatchNow), then what only the iPhone does: its stream made by the extension (LivePlay).
@Suite("Lire en téléchargeant")
struct ArrivingTests {
    private final class Bundled {}

    private func fixture() throws -> [String: Any] {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "arriving", withExtension: "json"))
        return try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
    }

    private func cases(_ key: String) throws -> [[String: Any]] {
        let found = try #require(try fixture()[key] as? [[String: Any]])
        #expect(!found.isEmpty)
        return found
    }

    private func download(_ name: String, _ status: String = "downloading", _ progress: Double = 5, eta: Double? = nil, files: [[Int]] = []) throws -> RemoteLines.Download {
        var fields: [String: Any] = ["id": "a", "name": name, "status": status, "progress": progress]
        if let eta { fields["eta"] = eta }
        if !files.isEmpty { fields["episodes"] = files.map { ["season": $0[0], "episode": $0[1], "progress": 0] } }
        return try JSON.decoder.decode(RemoteLines.Download.self, from: JSONSerialization.data(withJSONObject: fields))
    }

    private func state(_ fields: [String: Any]) throws -> LiveState {
        try JSON.decoder.decode(LiveState.self, from: JSONSerialization.data(withJSONObject: ["id": "a", "phase": 4].merging(fields) { _, new in new }))
    }

    /// The French percentage has a narrow no-break space here, a plain one in Mira for Windows and Mac.
    private func plain(_ text: String) -> String { text.replacingOccurrences(of: "\u{202f}", with: " ").replacingOccurrences(of: "\u{a0}", with: " ") }

    @Test("Ce qu'un téléchargement lit, et les mots de sa carte")
    func downloads() throws {
        for one in try cases("downloads") {
            let name = one["name"] as? String ?? ""
            let download = try download(name, one["status"] as? String ?? "", (one["progress"] as? NSNumber)?.doubleValue ?? 0, files: one["files"] as? [[Int]] ?? [])
            #expect(DownloadPlays.playable(download) == one["playable"] as? Bool, "\(name) \(download.status)")
            guard let expected = one["play"] as? [String: Any] else { continue }
            let play = try #require(DownloadPlays.of(download))
            let range = expected["episodes"] as? [Int] ?? []
            let several = (expected["several"] as? [Int]).map { Releases.Seasons(first: $0[0], last: $0[1]) }
            #expect(play == DownloadPlay(title: expected["title"] as? String ?? "", year: expected["year"] as? Int, series: expected["series"] as? Bool ?? false, season: expected["season"] as? Int,
                                         episode: expected["episode"] as? Int, episodes: range.count == 2 ? Array(range[0]...range[1]) : [], anime: expected["anime"] as? Bool ?? false, several: several), "\(name)")
            for (index, french) in [false, true].enumerated() {
                func wanted(_ key: String) -> String? { (one[key] as? [String])?[index] }
                #expect(plain(DownloadPlays.pill(download, french: french)) == wanted("pill"), "\(name)")
                #expect(DownloadPlays.under(download, play, french: french) == wanted("under"), "\(name)")
                #expect(DownloadPlays.whole(play, french: french) == wanted("whole"), "\(name)")
            }
        }
    }

    /// The cases of Core (WatchNowTests, ArrivingSeriesTests).
    @Test("Quel épisode ? Ceux de ses fichiers, sinon de son nom")
    func packs() throws {
        func pack(_ name: String, _ files: [(season: Int?, episode: Int)] = [], _ status: String = "downloading", _ progress: Double = 5, checked: Int? = nil) throws -> RemoteLines.Download {
            var fields: [String: Any] = ["id": "a", "name": name, "status": status, "progress": progress]
            if !files.isEmpty { fields["episodes"] = files.map { file -> [String: Any] in file.season.map { ["season": $0, "episode": file.episode, "progress": 0] } ?? ["episode": file.episode, "progress": 0] } }
            if let checked { fields["checked"] = checked }
            return try JSON.decoder.decode(RemoteLines.Download.self, from: JSONSerialization.data(withJSONObject: fields))
        }
        func of(_ name: String, _ files: [(season: Int?, episode: Int)] = []) throws -> DownloadPlay { try #require(DownloadPlays.of(try pack(name, files))) }
        func under(_ name: String, _ files: [(season: Int?, episode: Int)] = []) throws -> String { DownloadPlays.under(try pack(name, files), try of(name, files), french: false) }
        // Its name says which: one is chosen, never the first alone.
        let ranged = try of("Show.S01E01-E08.1080p.WEB-DL-GRP")
        #expect(ranged.pack && ranged.season == 1 && ranged.episode == nil && ranged.episodes == Array(1...8))
        #expect(try of("[Judas] Show (Season 4) - S04E29-31").episodes == [29, 30, 31])
        #expect(try under("Show.S02E01-E12.1080p") == "S2 · E1–12 · arriving")
        // Its files say how many, never 24.
        let twelve = (1...12).reversed().map { (season: Int?.some(3), episode: $0) }
        #expect(try of("Paper.Lanterns.S03.1080p.WEB.x264", twelve).episodes == Array(1...12))
        #expect(try of("Paper.Lanterns.S03.1080p.WEB.x264", [(nil, 4), (nil, 2)]).episodes == [2, 4], "Files without a season are of the pack's own")
        #expect(try of("Paper.Lanterns.S03.1080p.WEB.x264", [(3, 1), (3, 2), (0, 1)]).episodes == [1, 2], "A special isn't an episode of the season")
        #expect(try of("Paper.Lanterns.S03.1080p.WEB.x264", [(1, 1)]).episodes.count == DownloadPlays.guessed, "Files of another season say nothing of this one")
        // Several seasons: the first there is.
        #expect(try under("Show.S01-S05.1080p.BluRay") == "Seasons 1 to 5 · arriving")
        #expect(try under("Show.Complete.Series.1080p.BluRay") == "Complete series · arriving")
        #expect(DownloadPlays.whole(try of("Show.S01-S05.1080p.BluRay"), french: false) == "Show · Seasons 1 to 5")
        #expect(try of("Show.S02-S03.1080p").season == 2)
        let both = (1...10).map { (season: Int?.some(2), episode: $0) } + (1...12).map { (season: Int?.some(3), episode: $0) }
        #expect(try of("Show.Integrale.1080p", both).season == 2 && of("Show.Integrale.1080p", both).episodes.count == 10)
        #expect(try under("Show.Integrale.1080p", both) == "Seasons 2 to 3 · arriving")
        #expect(try under("Show.Complete.Series.1080p", (1...10).map { (season: Int?.some(1), episode: $0) }) == "Season 1 · arriving", "One season after all")
        // TorLink says what a download holds, not how much of each is there.
        func held(_ more: [String: Any]) throws -> [Int] {
            let fields: [String: Any] = ["id": "a", "name": "Paper.Lanterns.S03.1080p.WEB.x264", "status": "downloading", "progress": 5]
            let read = try JSON.decoder.decode(RemoteLines.Download.self, from: JSONSerialization.data(withJSONObject: fields.merging(more) { $1 }))
            return try #require(DownloadPlays.of(read)).episodes
        }
        let holds: [[String: Any]] = [["season": 3, "episode": 2], ["episode": 1], ["season": 0, "episode": 1]]
        #expect(try held(["holds": holds]) == [1, 2])
        #expect(try held(["holds": holds, "episodes": [["season": 3, "episode": 7, "progress": 10]]]) == [7], "Its files first")
        #expect(try held([:]).count == DownloadPlays.guessed, "Neither, from an older Mira on the server PC")
    }

    @Test("Tout est arrivé, ses morceaux encore vérifiés : il se regarde toujours")
    func checking() throws {
        func film(_ progress: Double, checked: Int?, speed: Double = 0, status: String = "downloading") throws -> RemoteLines.Download {
            var fields: [String: Any] = ["id": "a", "name": "Dune.2021.2160p.WEB-DL.HEVC", "status": status, "progress": progress, "speed": speed]
            if let checked { fields["checked"] = checked }
            return try JSON.decoder.decode(RemoteLines.Download.self, from: JSONSerialization.data(withJSONObject: fields))
        }
        let checked = try film(100, checked: 30), play = try #require(DownloadPlays.of(checked))
        #expect(DownloadPlays.playable(checked) && DownloadPlays.pill(checked, french: false) == "30%" && DownloadPlays.under(checked, play, french: false) == "2021 · checking")
        // An older Mira there does not say how far the check is.
        let unsaid = try film(100, checked: nil)
        #expect(DownloadPlays.playable(unsaid) && DownloadPlays.pill(unsaid, french: false) == "99%")
        #expect(try !DownloadPlays.playable(film(100, checked: nil, status: "completed")) && !DownloadPlays.playable(film(100, checked: nil, status: "seeding")))
    }

    @Test("L'affiche de TMDB : celle de son année, sinon la première")
    func posters() throws {
        for one in try cases("posters") {
            let play = try #require(DownloadPlays.of(try download(one["download"] as? String ?? "")))
            #expect(DownloadPlays.picture(one["answer"], play)?.poster == one["file"] as? String, "\(one)")
        }
        let film = try #require(DownloadPlays.of(try download("Dune.2021.2160p.WEB-DL"))), show = try #require(DownloadPlays.of(try download("Arcane.S02E04.1080p.WEB")))
        #expect(DownloadPlays.search(film).path == "/3/search/movie" && DownloadPlays.search(film).query["year"] == "2021" && DownloadPlays.search(film).query["query"] == "Dune")
        #expect(DownloadPlays.search(show).path == "/3/search/tv" && DownloadPlays.search(show).query["first_air_date_year"] == nil)
    }

    @Test("Les mots de l'attente")
    func words() throws {
        for one in try cases("states") {
            let state = try state(one["state"] as? [String: Any] ?? [:])
            for (index, french) in [false, true].enumerated() {
                #expect(LivePlay.words(state, french: french).title == (one["title"] as? [String])?[index], "\(one)")
            }
        }
        for row in try fixture()["waits"] as? [[Any]] ?? [] {
            let seconds = (row[0] as? NSNumber)?.doubleValue ?? -1
            #expect(LivePlay.about(seconds, french: false) == row[1] as? String && LivePlay.about(seconds, french: true) == row[2] as? String, "\(row)")
        }
        #expect(LivePlay.words(try state(["phase": 2, "eta": 5]), french: false).detail == "about 5 s")
        #expect(LivePlay.holding(try state(["phase": 5]), 30, french: false) == "The source has stopped sending")
        #expect(LivePlay.holding(try state([:]), 95, french: false) == "Not here yet · about 2 min" && LivePlay.holding(nil, nil, french: true) == "Pas encore arrivé")
        #expect(LivePlay.said(("Couldn’t start it", "")) == "Couldn’t start it" && LivePlay.said(("A", "b")) == "A\nb")
    }

    @Test("Sous le titre de la feuille : l'épisode choisi, la qualité")
    func facts() throws {
        let film = try download("Blade.Runner.2049.2017.1080p.BluRay.REMUX"), pack = try download("Arcane.S02.1080p.WEB.x264")
        let play = try #require(DownloadPlays.of(film)), season = try #require(DownloadPlays.of(pack))
        #expect(DownloadPlays.facts(film, play, french: false).hasPrefix("2017 · 1080p"))
        #expect(DownloadPlays.facts(pack, season, french: false).hasPrefix("Season 2 · 1080p") && DownloadPlays.facts(pack, season, episode: 7, french: false).hasPrefix("S2 · E7 · 1080p"))
    }

    // MARK: How far it plays

    @Test("Jusqu'où le film se lit : les secondes de l'extension, sinon la part du fichier")
    func edge() throws {
        #expect(LivePlay.edge(nil, duration: 6000) == nil)
        #expect(LivePlay.edge(try state(["seconds": 540.0]), duration: 6000) == 540)
        #expect(LivePlay.edge(try state(["size": 1000, "edge": 250]), duration: 6000) == 1500)
        // All here: nothing to hold the player back.
        #expect(LivePlay.edge(try state(["phase": 6, "seconds": 540.0]), duration: 6000) == nil)
        #expect(LivePlay.edge(try state(["seconds": 5999.6]), duration: 6000) == nil)
        #expect(LivePlay.edge(try state(["size": 1000, "edge": 1000]), duration: 6000) == nil)
        #expect(LivePlay.edge(try state(["seconds": 540.0]), duration: 0) == nil)
    }

    @Test("Un saut s'arrête un peu avant ce qui est arrivé, et dit quand la suite sera là")
    func jump() throws {
        let coming = try state(["seconds": 600.0, "size": 6_000_000_000, "speed": 2_000_000])
        #expect(LivePlay.jump(300, coming, duration: 6000) == (300, false, nil))
        let far = LivePlay.jump(1200, coming, duration: 6000)
        // 610 s still to come at 1 MB a second of film, 2 MB a second received.
        #expect(far.to == 590 && far.short && far.wait == 305)
        #expect(LivePlay.jump(1200, try state(["phase": 6]), duration: 6000) == (1200, false, nil))
        #expect(LivePlay.jump(5, try state(["seconds": 4.0]), duration: 6000) == (0, true, nil))
    }

    @Test("Le débit supposé avant d'avoir lu le fichier")
    func bitrate() throws {
        let film = DownloadPlay(title: "x", series: false), anime = DownloadPlay(title: "x", series: true, episode: 3, anime: true), pack = DownloadPlay(title: "x", series: true, episodes: [1, 2])
        #expect(LivePlay.bitrate(6_600_000_000, film) == 8_000_000 && LivePlay.bitrate(1_440_000_000, anime) == 8_000_000)
        #expect(LivePlay.bitrate(9_000_000_000, pack) == 0 && LivePlay.bitrate(nil, film) == 0)
    }

    // MARK: Its stream

    @Test("La réponse de l'extension, lue comme une source de Jellyfin")
    func source() throws {
        let text = #"{"id":"0f","container":"matroska","size":10,"bitrate":8000000,"runTimeTicks":60000000000,"supportsDirectPlay":false,"supportsDirectStream":true,"transcodingUrl":"/Mira/live/aa/hls/0f/master.m3u8","transcodingSubProtocol":"hls","defaultAudioStreamIndex":1,"mediaStreams":[{"index":0,"type":"Video","codec":"hevc","width":1920,"height":1080,"videoRangeType":"HDR10"},{"index":1,"type":"Audio","codec":"eac3","language":"jpn","channels":6},{"index":2,"type":"Subtitle","codec":"subrip","language":"eng","isTextSubtitleStream":true}],"chapters":[{"startPositionTicks":0,"name":"Intro"},{"startPositionTicks":900000000,"name":null}]}"#
        let live = try JSON.decoder.decode(LiveSource.self, from: Data(text.utf8))
        #expect(live.source.runTimeTicks == 60_000_000_000 && live.source.audio.first?.language == "jpn" && live.source.textSubtitles.map(\.index) == [2])
        #expect(live.chapters?.count == 2 && live.chapters?.first?.name == "Intro")
        let address = LivePlay.address(live.source.transcodingUrl ?? "", live.source)
        #expect(address.hasPrefix("/Mira/live/aa/hls/0f/master.m3u8?MiraNames=2%3A"), "\(address)")
        var bare = live.source
        bare.mediaStreams = bare.mediaStreams?.filter { $0.type != "Subtitle" }
        #expect(LivePlay.address("/x.m3u8", bare) == "/x.m3u8")
    }

    @Test("Ce qui est demandé à l'extension")
    func request() throws {
        var asked = LiveRequest(device: PlaybackProfile.Device(), bitrate: 8_000_000, stage: 0, audioIndex: nil, subtitleIndex: -1, from: 12)
        #expect(asked.body["audio"] == nil && asked.body["subtitle"] == nil && asked.body["from"] as? Double == 12)
        asked.audioIndex = 2
        asked.subtitleIndex = 4
        #expect(asked.body["audio"] as? Int == 2 && asked.body["subtitle"] as? Int == 4)
    }

    @Test("Les cartes seulement où tout suit : l'extension, Mira sur le PC serveur, ouvert")
    func plays() throws {
        func state(_ agent: [String: Any]?, streams: Bool?) throws -> RemoteLines.State {
            var fields: [String: Any] = [:]
            if let agent { fields["agent"] = agent }
            if let streams { fields["streams"] = streams }
            return try JSON.decoder.decode(RemoteLines.State.self, from: JSONSerialization.data(withJSONObject: fields))
        }
        let agent: [String: Any] = ["name": "MAISON-PC", "online": true, "accepting": true, "live": true, "handover": true]
        #expect(try state(agent, streams: true).plays)
        #expect(try !state(agent, streams: nil).plays && !state(nil, streams: true).plays)
        #expect(try !state(agent.merging(["handover": false]) { _, new in new }, streams: true).plays)
        #expect(try !state(agent.merging(["online": false]) { _, new in new }, streams: true).plays)
    }

    @Test("Fini pendant une longue pause : reconnu à sa place dans la bibliothèque, ou en route pour y être (A6-9)")
    func landed() throws {
        func state(_ fields: [String: Any]) throws -> RemoteLines.State {
            try JSON.decoder.decode(RemoteLines.State.self, from: JSONSerialization.data(withJSONObject: fields))
        }
        func placed(_ id: String, _ ok: Bool) -> [String: Any] { ["id": id, "title": "Sintel (2010)", "status": "available in Jellyfin", "itemId": "f1", "ok": ok] }
        let underWay: [String: Any] = ["id": "a1", "name": "Sintel.2010.mkv", "status": "downloading"]
        #expect(try LivePlay.landed("a1", in: state(["placed": [placed("b2", true), placed("a1", true)]])))
        #expect(try LivePlay.landed("a1", in: state(["downloads": [], "sorting": ["a1"]])))
        // Not put in its place, unknown (cancelled, or an older extension that doesn't say), or still coming.
        #expect(try !LivePlay.landed("a1", in: state(["placed": [placed("a1", false)]])))
        #expect(try !LivePlay.landed("a1", in: state(["placed": [placed("b2", true)]])))
        #expect(try !LivePlay.landed("a1", in: state(["downloads": [underWay], "placed": [placed("a1", true)]])))
    }

    @Test("L'épisode d'un téléchargement fini, retrouvé dans sa série")
    func landedEpisode() {
        let episodes = [(1, 1), (1, 2), (2, 1), (2, 2), (2, 3)].map { Item(id: "s\($0.0)e\($0.1)", type: "Episode", parentIndexNumber: $0.0, indexNumber: $0.1) }
        func play(_ season: Int?) -> DownloadPlay { DownloadPlay(title: "Pioneer One", series: true, season: season) }
        #expect(LivePlay.episode(play(2), 2, in: episodes)?.id == "s2e2")
        #expect(LivePlay.episode(play(2), 9, in: episodes) == nil)
        // No season in its name: only when a single episode has that number.
        #expect(LivePlay.episode(play(nil), 3, in: episodes)?.id == "s2e3")
        #expect(LivePlay.episode(play(nil), 1, in: episodes) == nil)
        #expect(LivePlay.episode(play(1), nil, in: episodes) == nil)
    }
}
