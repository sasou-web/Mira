import Foundation
import Testing
@testable import Mira

/// « Keep on this iPhone » (Kept/): what kind of copy a title gets, its pieces, the next episode and the order of the
/// list, what is told to Jellyfin of what was watched here, and its manifest.
@Suite("Garder sur cet iPhone")
struct KeptTests {
    private let base = URL(string: "http://jellyfin:8096/videos/abc/master.m3u8?ApiKey=k")!

    private func episode(_ id: String, series: String = "s", season: Int, number: Int) -> Item {
        Item(id: id, name: "E\(number)", type: "Episode", seriesId: series, seriesName: "Série", parentIndexNumber: season, indexNumber: number)
    }

    private func copy(_ item: Item, added: TimeInterval, complete: Bool = true) -> KeptCopy {
        var copy = KeptCopy(item: item, added: Date(timeIntervalSinceReferenceDate: added))
        copy.complete = complete
        return copy
    }

    @Test("Le fichier tel quel quand l'iPhone le lit, sinon la conversion de Jellyfin")
    func kind() {
        #expect(KeptRules.kind(MediaSource(container: "mov,mp4,m4a", supportsDirectPlay: true)) == .file)
        #expect(KeptRules.kind(MediaSource(container: "mkv", supportsDirectPlay: false, transcodingUrl: "/videos/a/master.m3u8?x=1", transcodingSubProtocol: "hls")) == .converted)
        #expect(KeptRules.kind(MediaSource(container: "mkv", supportsDirectPlay: false, transcodingUrl: "/videos/a/stream.ts", transcodingSubProtocol: "http")) == nil)
        #expect(KeptRules.kind(MediaSource(container: "mkv", supportsDirectPlay: false)) == nil)
    }

    @Test("L'extension que lit AVPlayer")
    func videoExtension() {
        #expect(KeptRules.videoExtension(MediaSource(container: "mov,mp4,m4a")) == "mp4")
        #expect(KeptRules.videoExtension(MediaSource(container: "mov")) == "mov")
        #expect(KeptRules.videoExtension(MediaSource(container: "m4v")) == "m4v")
        #expect(KeptRules.videoExtension(nil) == "mp4")
        var converted = KeptCopy(item: Item(id: "a"), added: .now)
        converted.kind = .converted
        converted.source = MediaSource(container: "mov")
        #expect(converted.videoName == "video.mp4")
    }

    @Test("Les morceaux d'un fichier, et sa taille dite par un 206")
    func ranges() {
        let ranges = KeptRules.ranges(size: 40, chunk: 16)
        #expect(ranges == [0...15, 16...31, 32...39])
        #expect(KeptRules.ranges(size: 16, chunk: 16) == [0...15])
        #expect(KeptRules.ranges(size: 0).isEmpty)
        #expect(KeptRules.rangeTotal("bytes 0-1023/52428800") == 52_428_800)
        #expect(KeptRules.rangeTotal("bytes 0-1023/*") == nil)
        #expect(KeptRules.rangeTotal(nil) == nil)
        #expect(KeptRules.rangeStart("bytes 16777216-33554431/52428800") == 16_777_216)
        #expect(KeptRules.rangeStart("bytes 0-1023/*") == 0)
        #expect(KeptRules.rangeStart("bytes */52428800") == nil)
        #expect(KeptRules.rangeStart(nil) == nil)
    }

    @Test("La place : la copie et la réserve, ou rien quand la place ne se lit pas")
    func room() {
        #expect(KeptRules.fits(1_000_000_000, free: 2_500_000_000))
        #expect(!KeptRules.fits(1_000_000_001, free: 2_500_000_000))
        #expect(KeptRules.fits(10_000_000_000, free: nil))
        let conversion = MediaSource(bitrate: 8_000_000, size: 1_000_000)
        // 8 Mb/s for 10 min: 600 MB, more than the file.
        #expect(KeptRules.estimate(conversion, kind: .converted, runTimeTicks: 600 * ItemText.ticksPerSecond) == 600_000_000)
        #expect(KeptRules.estimate(conversion, kind: .file, runTimeTicks: 600 * ItemText.ticksPerSecond) == 1_000_000)
    }

    @Test("La conversion : la liste principale, son segment d'ouverture et ses segments, entière seulement")
    func playlists() throws {
        let master = "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=300000\nmain.m3u8?ApiKey=k&x=1\n"
        let variant = try #require(KeptRules.variant(master, base: base))
        #expect(variant.absoluteString == "http://jellyfin:8096/videos/abc/main.m3u8?ApiKey=k&x=1")
        let playlist = """
        #EXTM3U
        #EXT-X-TARGETDURATION:3
        #EXT-X-MAP:URI="hls1/main/-1.mp4?ApiKey=k"
        #EXTINF:3,
        hls1/main/0.mp4?ApiKey=k
        #EXTINF:3,
        hls1/main/1.mp4?ApiKey=k
        #EXT-X-ENDLIST
        """
        let pieces = try #require(KeptRules.segments(playlist, base: variant))
        #expect(pieces.initial?.absoluteString == "http://jellyfin:8096/videos/abc/hls1/main/-1.mp4?ApiKey=k")
        #expect(pieces.segments.map(\.lastPathComponent) == ["0.mp4", "1.mp4"])
        // Not ended: a live stream, or a playlist cut short.
        #expect(KeptRules.segments(playlist.replacingOccurrences(of: "#EXT-X-ENDLIST", with: ""), base: variant) == nil)
    }

    @Test("L'épisode suivant parmi les copies, dans l'ordre de la série")
    func next() {
        let copies = [
            copy(episode("e3", season: 1, number: 3), added: 1),
            copy(episode("e2", season: 1, number: 2), added: 2, complete: false),
            copy(episode("f1", season: 2, number: 1), added: 3),
            copy(episode("o1", series: "other", season: 1, number: 2), added: 4),
        ]
        #expect(KeptRules.next(after: episode("e1", season: 1, number: 1), in: copies)?.id == "e3")
        #expect(KeptRules.next(after: episode("e3", season: 1, number: 3), in: copies)?.id == "f1")
        #expect(KeptRules.next(after: episode("f1", season: 2, number: 1), in: copies) == nil)
        #expect(KeptRules.next(after: Item(id: "film", type: "Movie"), in: copies) == nil)
    }

    @Test("La liste : les épisodes d'une série ensemble et dans l'ordre, par la copie la plus récente")
    func ordered() {
        let film = copy(Item(id: "film", name: "Film", type: "Movie"), added: 5)
        let copies = [film, copy(episode("e2", season: 1, number: 2), added: 6), copy(episode("e1", season: 1, number: 1), added: 1),
                      copy(Item(id: "old", name: "Old", type: "Movie"), added: 0)]
        #expect(KeptRules.ordered(copies).map(\.id) == ["e1", "e2", "film", "old"])
    }

    @Test("Une saison gardée d’un coup : ses épisodes arrivent dans l’ordre demandé, après Mira fermée puis rouverte aussi")
    func addedInOrder() throws {
        let now = Date(timeIntervalSince1970: 1_000_000.9)
        var copies: [KeptCopy] = []
        for number in 1...8 {
            copies.insert(KeptCopy(item: episode("e\(number)", season: 1, number: number), added: KeptRules.added(after: copies, now: now)), at: 0)
        }
        // Another asked for before their time has passed: after them.
        copies.insert(KeptCopy(item: Item(id: "film", type: "Movie"), added: KeptRules.added(after: copies, now: now.addingTimeInterval(2))), at: 0)
        let read = try KeptStore.decoder.decode([KeptCopy].self, from: KeptStore.encoder.encode(copies.shuffled()))
        #expect(Set(read.map(\.added)).count == 9)
        #expect(read.sorted { $0.added < $1.added }.map(\.id) == (1...8).map { "e\($0)" } + ["film"])
        #expect(KeptRules.added(after: [], now: now) == now)
    }

    @Test("Vu : à 90 % de sa durée")
    func finished() {
        #expect(KeptRules.finished(ticks: 90, total: 100))
        #expect(!KeptRules.finished(ticks: 89, total: 100))
        #expect(!KeptRules.finished(ticks: 50, total: nil))
    }

    @Test("Ce qui est dit à Jellyfin de ce qui a été regardé ici : rien quand il a été regardé ailleurs depuis")
    func progress() {
        let at = Date(timeIntervalSinceReferenceDate: 1000)
        let stopped = KeptWatch(ticks: 42, finished: false, at: at)
        #expect(KeptRules.progressStep(stopped, serverLastPlayed: nil) == .position(42))
        #expect(KeptRules.progressStep(stopped, serverLastPlayed: at.addingTimeInterval(-60)) == .position(42))
        #expect(KeptRules.progressStep(stopped, serverLastPlayed: at.addingTimeInterval(60)) == .drop)
        #expect(KeptRules.progressStep(KeptWatch(ticks: 0, finished: true, at: at), serverLastPlayed: nil) == .played)
    }

    @Test("Un sous-titre lent ou coupé se redemande ; seul un non de Jellyfin le laisse de côté (C5-O1)")
    func subtitleLeftOut() {
        // Jellyfin's own answer: this track can't be given, the copy goes without it.
        for answer in [JellyfinError.http(404), .http(500), .http(400), .forbidden, .notJellyfin] {
            #expect(KeptRules.leavesOut(answer, tries: 1), "\(answer)")
        }
        // The connection, Jellyfin restarting, iOS's time over, the session ended: the copy isn't finished.
        for silence in [JellyfinError.unreachable, .http(503), .tailscale("offline"), .unauthorized] {
            #expect(!KeptRules.leavesOut(silence, tries: 9), "\(silence)")
        }
        #expect(!KeptRules.leavesOut(CancellationError(), tries: 9))
        // Still reading the file: asked again, not for ever.
        #expect(!KeptRules.leavesOut(JellyfinError.timeout, tries: 1))
        #expect(!KeptRules.leavesOut(JellyfinError.timeout, tries: 2))
        #expect(KeptRules.leavesOut(JellyfinError.timeout, tries: 3))
    }

    @Test("Une copie regardée plus loin sur un autre appareil repart de là-bas, pas de sa vieille place (B1-6)")
    func placeElsewhere() {
        let at = Date(timeIntervalSinceReferenceDate: 1000)
        func place(_ ticks: Int64, _ date: Date) -> UserData { UserData(playbackPositionTicks: ticks, lastPlayedDate: date.formatted(.iso8601)) }
        var copy = KeptCopy(item: Item(id: "film", name: "Film", type: "Movie"), added: at)
        copy.item.userData = place(20, at)
        // Jellyfin knows better: further, watched to its end, or marked as not watched.
        #expect(KeptRules.known(copy, server: place(60, at.addingTimeInterval(3600)))?.playbackPositionTicks == 60)
        #expect(KeptRules.known(copy, server: UserData(playbackPositionTicks: 0, played: true))?.played == true)
        #expect(KeptRules.known(copy, server: UserData(playbackPositionTicks: 0, played: false))?.playbackPositionTicks == 0)
        // It said nothing: the copy's own place.
        #expect(KeptRules.known(copy, server: nil)?.playbackPositionTicks == 20)
        // Watched here since without Jellyfin hearing it: this iPhone's place, unless another device played it later.
        copy.watched = KeptWatch(ticks: 20, finished: false, at: at)
        #expect(KeptRules.known(copy, server: place(10, at.addingTimeInterval(-60)))?.playbackPositionTicks == 20)
        #expect(KeptRules.known(copy, server: place(60, at.addingTimeInterval(60)))?.playbackPositionTicks == 60)
    }

    @Test("Revu à moitié ici, un titre déjà vu le reste : la position seule part à Jellyfin")
    func positionKeepsWatched() {
        let body = KeptRules.positionBody(ticks: 42, at: Date(timeIntervalSinceReferenceDate: 1000))
        #expect(body["Played"] == nil)
        #expect(body["PlaybackPositionTicks"] as? Int64 == 42)
        #expect(body["LastPlayedDate"] as? String == "2001-01-01T00:16:40Z")
        #expect(KeptRules.positionBody(ticks: -5, at: .now)["PlaybackPositionTicks"] as? Int64 == 0)
    }

    @Test("Où en est une copie")
    func fraction() {
        var copy = KeptCopy(item: Item(id: "a"), added: .now)
        #expect(KeptRules.fraction(copy) == 0)
        copy.total = 4
        copy.pieces = 1
        #expect(KeptRules.fraction(copy) == 0.25)
        copy.pieces = 4
        #expect(KeptRules.fraction(copy) == 0.99)
        copy.complete = true
        #expect(KeptRules.fraction(copy) == 1)
    }

    @Test("Un film en plusieurs fichiers : ses autres fichiers gardés avec lui, chacun sa part du chemin")
    func parts() {
        var title = KeptCopy(item: Item(id: "cd1", name: "Film", type: "Movie"), added: Date(timeIntervalSinceReferenceDate: 7))
        // Jellyfin's list of the title's other files: the title itself, or a file twice, never kept twice.
        let others = [Item(id: "cd2", type: "Video"), Item(id: "cd1", type: "Movie"), Item(id: "cd3", type: "Video"), Item(id: "cd2", type: "Video")]
        let parts = KeptRules.parts(of: title, others: others)
        #expect(parts.map(\.id) == ["cd2", "cd3"])
        #expect(parts.allSatisfy { $0.added == title.added && !$0.complete && $0.parts == nil })
        title.parts = parts
        #expect(title.files.map(\.id) == ["cd2", "cd3", "cd1"])
        #expect(KeptStore.partFolder(0) == "part-2")
        #expect(KeptStore.partFolder(1) == "part-3")
        // Each file found by its id: its title, and its place among the title's other files.
        let copies = [KeptCopy(item: Item(id: "film", type: "Movie"), added: .now), title]
        #expect(KeptRules.locate("cd3", in: copies)?.title.id == "cd1")
        #expect(KeptRules.locate("cd3", in: copies)?.copy.id == "cd3")
        #expect(KeptRules.locate("cd3", in: copies)?.part == 1)
        #expect(KeptRules.locate("cd1", in: copies)?.copy.id == "cd1")
        #expect(KeptRules.locate("cd1", in: copies)?.part == nil)
        #expect(KeptRules.locate("film", in: copies)?.title.id == "film")
        #expect(KeptRules.locate("cd4", in: copies) == nil)
        // How far: each file its share, whole only once the title's own file is.
        #expect(KeptRules.fraction(title) == 0)
        title.parts?[0].complete = true
        title.parts?[1].total = 4
        title.parts?[1].pieces = 2
        #expect(KeptRules.fraction(title) == 0.5)
        title.parts?[1].complete = true
        title.total = 4
        title.pieces = 4
        #expect(KeptRules.fraction(title) == 0.99)
        title.complete = true
        #expect(KeptRules.fraction(title) == 1)
        // What it takes on this iPhone: every file of it.
        title.size = 100
        title.parts?[0].size = 150
        title.parts?[1].size = 50
        #expect(title.totalSize == 300)
    }

    @Test("Le film déjà à sa place (Mira fermée pendant ses sous-titres) : ni retéléchargé ni effacé")
    func videoInPlace() {
        var copy = KeptCopy(item: Item(id: "a"), added: .now)
        copy.kind = .file
        copy.total = 3
        copy.pieces = 3
        copy.bytes = 40
        #expect(KeptRules.videoInPlace(copy, videoSize: 40))
        // Nothing there, or another file under its name: fetched again.
        #expect(!KeptRules.videoInPlace(copy, videoSize: nil))
        #expect(!KeptRules.videoInPlace(copy, videoSize: 39))
        // Pieces still to come.
        copy.pieces = 2
        #expect(!KeptRules.videoInPlace(copy, videoSize: 40))
        copy.pieces = 3
        copy.kind = nil
        #expect(!KeptRules.videoInPlace(copy, videoSize: 40))
        copy.kind = .converted
        #expect(KeptRules.videoInPlace(copy, videoSize: 40))
    }

    @Test("mira-copy.json se relit tel quel, le dossier d'un compte ne nomme pas le serveur")
    func manifest() throws {
        var kept = KeptCopy(item: episode("e1", season: 1, number: 1), added: Date(timeIntervalSince1970: 1_800_000_000))
        kept.kind = .converted
        kept.source = MediaSource(id: "e1", container: "mkv", size: 123)
        kept.audioIndex = 2
        kept.size = 123
        kept.bytes = 123
        kept.pieces = 3
        kept.total = 3
        kept.complete = true
        kept.subtitles = [KeptSubtitle(file: "subtitle-3.vtt", index: 3)]
        kept.hasPicture = true
        kept.watched = KeptWatch(ticks: 5, finished: false, at: Date(timeIntervalSince1970: 1_800_000_100))
        let data = try KeptStore.encoder.encode(kept)
        #expect(try KeptStore.decoder.decode(KeptCopy.self, from: data) == kept)
        let account = KeptStore.account(serverId: "B6C2F1A0-D4E9-4C0A-9F3E-2D1C0B9A8F7E", userId: "f0e1")
        #expect(account.count == 16)
        #expect(account == KeptStore.account(serverId: "b6c2f1a0d4e94c0a9f3e2d1c0b9a8f7e", userId: "F0E1"))
        #expect(account != KeptStore.account(serverId: "b6c2f1a0d4e94c0a9f3e2d1c0b9a8f7e", userId: "f0e2"))
        #expect(KeptStore.safeName("../etc") == "_")
        #expect(KeptStore.safeName("a1b2-c3") == "a1b2-c3")
        #expect(KeptStore.safeName("") == "_")
    }

    @Test("mira-copy.json d'un film en plusieurs fichiers se relit tel quel ; celui d'une copie gardée avant, sans eux")
    func manifestWithParts() throws {
        let folder = URL.temporaryDirectory.appending(path: "kept-\(UUID().uuidString)", directoryHint: .isDirectory).appending(path: "cd1", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder.deletingLastPathComponent()) }
        var kept = KeptCopy(item: Item(id: "cd1", name: "Film", type: "Movie"), added: Date(timeIntervalSince1970: 1_800_000_000))
        var part = KeptCopy(item: Item(id: "cd2", type: "Video"), added: kept.added)
        part.kind = .file
        part.size = 42
        part.subtitles = [KeptSubtitle(file: "subtitle-2.vtt", index: 2)]
        part.watched = KeptWatch(ticks: 5, finished: false, at: Date(timeIntervalSince1970: 1_800_000_100))
        kept.parts = [part]
        try KeptStore.encoder.encode(kept).write(to: folder.appending(path: KeptStore.manifest))
        #expect(KeptStore.read(folder) == kept)
        // A subtitle of another file named outside its folder: the manifest is not read.
        var outside = kept
        outside.parts?[0].subtitles = [KeptSubtitle(file: "../../x.vtt", index: 2)]
        try KeptStore.encoder.encode(outside).write(to: folder.appending(path: KeptStore.manifest))
        #expect(KeptStore.read(folder) == nil)
        // Kept before Mira kept the other files: no « parts » in its manifest, the title alone.
        kept.parts = nil
        let before = try KeptStore.encoder.encode(kept)
        #expect(!String(decoding: before, as: UTF8.self).contains("\"parts\""))
        try before.write(to: folder.appending(path: KeptStore.manifest))
        #expect(KeptStore.read(folder)?.files.map(\.id) == ["cd1"])
    }
}
