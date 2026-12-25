import BackgroundTasks
import Foundation
import Observation
import UIKit

/// Why a copy stopped and waits for « Try again ».
enum KeepError: Error, Equatable {
    /// 403: Jellyfin doesn't let this account download (its policy).
    case refused
    /// Not enough room left on this iPhone: the bytes still needed.
    case noRoom(Int64)
    /// Jellyfin offers neither the file nor a conversion this iPhone plays.
    case cannotPlay
    /// 404: no longer on Jellyfin.
    case gone
    /// A piece of the file that is not the one asked (no size, another start, another length): something between the
    /// iPhone and Jellyfin changes its answers.
    case incomplete

    var text: String {
        switch self {
        case .refused:
            String(localized: "Jellyfin doesn’t let this account download its videos. In Jellyfin, Dashboard → Users → this account, allow media downloads, then try again.")
        case let .noRoom(bytes):
            String(localized: "Not enough room on this iPhone: it needs \(Keeper.size(bytes)) more. Remove a title kept here or free up some space, then try again.")
        case .cannotPlay:
            String(localized: "Jellyfin has no stream this iPhone can play for this title.")
        case .gone:
            String(localized: "This title is no longer on Jellyfin.")
        case .incomplete:
            String(localized: "Jellyfin’s answer for this title came back incomplete. Try again later.")
        }
    }
}

/// The connection became metered between two pieces of a copy (Keeper.onMobileData): it waits for Wi-Fi.
struct OnMobileData: Error {}

/// « Keep on this iPhone »: the films and episodes of the account kept here, fetched one at a time from Jellyfin, in
/// the order they were asked for, resumed where they stopped (Mira closed, the connection gone, iOS's time in the
/// background over). The file as it is when the iPhone plays it (Items/{id}/Download, in ranges), otherwise Jellyfin's
/// conversion of it (its HLS stream, the video copied when the iPhone reads it), segment after segment into one MP4;
/// then its text subtitles as WebVTT and its picture. Asked while Mira is on screen, it goes on in the background with
/// iOS's progress (BGContinuedProcessingTask) as long as iOS allows. Nothing goes anywhere but to the account's Jellyfin.
@MainActor @Observable
final class Keeper {
    /// The account's copies, complete or not, newest first.
    private(set) var copies: [KeptCopy] = []
    /// The title being fetched now.
    private(set) var current: String?
    /// Jellyfin out of reach while copies wait: they go on once a way to it comes back.
    private(set) var waiting = false
    /// On cellular, a personal hotspot or Low Data Mode, copies wait for Wi-Fi (unless Settings let them use mobile
    /// data): a copy is the whole film, gigabytes. They go on by themselves on Wi-Fi again.
    private(set) var waitingForWiFi = false
    @ObservationIgnored weak var app: AppModel?
    @ObservationIgnored private(set) var account: String?
    @ObservationIgnored private var task: Task<Void, Never>?
    /// Bumped by each run: an older one stopping does not end the one after it.
    @ObservationIgnored private var round = 0
    @ObservationIgnored private var later: Task<Void, Never>?
    @ObservationIgnored private var continued: BGContinuedProcessingTask?
    @ObservationIgnored private var grace: UIBackgroundTaskIdentifier = .invalid
    @ObservationIgnored private var sending = false
    /// Failures of Jellyfin itself (500…) for a title, one after the other: the third one stops it.
    @ObservationIgnored private var failures: [String: Int] = [:]
    private let device: PlaybackProfile.Device

    init() {
        device = PlaybackProfile.Device.read()
    }

    enum State: Equatable {
        case notKept
        /// Asked, waiting for its turn or for Jellyfin.
        case waiting
        case fetching(Double)
        case kept
        case failed(String)
    }

    func state(_ id: String) -> State {
        guard let copy = copies.first(where: { $0.id == id }) else { return .notKept }
        if copy.complete { return .kept }
        if let failure = copy.failure { return .failed(failure) }
        return current == id ? .fetching(KeptRules.fraction(copy)) : .waiting
    }

    /// Fetching or about to: Built-in Tailscale stays on in the background meanwhile.
    var busy: Bool { task != nil }

    var kept: [KeptCopy] { copies.filter(\.complete) }

    /// The copy a title plays from, complete and on the disk; none for a friend's party's guest. The id of one of the
    /// other files of a title in several files: that file, once the title is whole.
    func playable(_ id: String) -> KeptCopy? {
        guard app?.party.guest == nil, let found = KeptRules.locate(id, in: copies), found.title.complete else { return nil }
        return FileManager.default.fileExists(atPath: videoURL(found.copy).path) ? found.copy : nil
    }

    /// The parts of a title kept here whole (« cd1 », « cd2 »…), to play one after the other without Jellyfin
    /// (MovieParts); nil for a title kept in one file, or kept before its other files were.
    func keptParts(_ title: Item) -> MovieParts? {
        guard let copy = playable(title.id), let parts = copy.parts, !parts.isEmpty, parts.allSatisfy({ playable($0.id) != nil }) else { return nil }
        return MovieParts(title: title, others: parts.map(\.item))
    }

    func next(after episode: Item) -> KeptCopy? {
        guard app?.party.guest == nil else { return nil }
        return KeptRules.next(after: episode, in: copies)
    }

    func videoURL(_ copy: KeptCopy) -> URL { folder(copy).appending(path: copy.videoName) }
    func subtitleURL(_ copy: KeptCopy, _ subtitle: KeptSubtitle) -> URL { folder(copy).appending(path: subtitle.file) }

    /// The title's picture; for one of its other files, the title's.
    func pictureURL(_ copy: KeptCopy) -> URL? {
        let title = KeptRules.locate(copy.id, in: copies)?.title ?? copy
        return title.hasPicture ? folder(title).appending(path: "picture") : nil
    }

    /// What the copies take, and the room left.
    var used: Int64 { account.map(KeptStore.bytes) ?? 0 }

    /// A title's folder; one of its other files', in it.
    private func folder(_ copy: KeptCopy) -> URL {
        guard let found = KeptRules.locate(copy.id, in: copies), let part = found.part else { return KeptStore.folder(account: account ?? "_", item: copy.id) }
        return KeptStore.folder(account: account ?? "_", item: found.title.id).appending(path: KeptStore.partFolder(part), directoryHint: .isDirectory)
    }

    // MARK: The account

    /// The account signed in (nil: none): its copies; another account's are removed.
    func use(_ session: Session?, alsoKeeping others: Set<String> = []) {
        stop()
        guard let session else {
            account = nil
            copies = []
            return
        }
        let account = KeptStore.account(serverId: session.serverId, userId: session.userId)
        self.account = account
        KeptStore.erase(keepingAll: others.union([account]))
        copies = KeptStore.list(account: account)
    }

    /// Signed out on this iPhone: its copies go with the account's other data.
    func signedOut() {
        stop()
        KeptStore.erase(keeping: nil)
        account = nil
        copies = []
    }

    /// Nothing fetched for now (the session ended, a friend's party): the copies stay.
    func stop() {
        round += 1
        task?.cancel()
        task = nil
        later?.cancel()
        current = nil
        waiting = false
        waitingForWiFi = false
        endBackground(success: false)
    }

    /// The connection is metered now (cellular, a personal hotspot, Low Data Mode) and copies may not use it.
    private var onMobileData: Bool {
        guard let app, !app.preferences.keepOnMobileData else { return false }
        return app.cost.expensive || app.cost.constrained
    }

    /// Another connection, or « Keep over mobile data » changed: on Wi-Fi again, what waits goes on; on mobile data, the
    /// copy being fetched stops after its piece (fetch) and waits.
    func connectionChanged() {
        if onMobileData {
            if task == nil, copies.contains(where: { !$0.complete && $0.failure == nil }) { waitingForWiFi = true }
            return
        }
        waitingForWiFi = false
        run()
    }

    // MARK: Asked here

    /// Keeps films and episodes, after those asked before.
    func keep(_ items: [Item]) {
        guard let account, app?.party.guest == nil else { return }
        var at = Date()
        for item in items where item.isEpisode || item.type == "Movie" {
            guard !copies.contains(where: { $0.id == item.id }) else { continue }
            let copy = KeptCopy(item: item, added: at)
            // The order they were asked in, a season's episodes too.
            at = at.addingTimeInterval(0.001)
            do { try KeptStore.save(copy, account: account) } catch { continue }
            copies.insert(copy, at: 0)
        }
        run()
    }

    func retry(_ id: String) {
        guard var copy = copies.first(where: { $0.id == id }) else { return }
        copy.failure = nil
        failures[id] = nil
        update(copy)
        run()
    }

    /// Takes a copy off this iPhone, fetched or not; the next one goes on.
    func remove(_ id: String) {
        guard let account else { return }
        let running = current == id
        if running {
            round += 1
            task?.cancel()
            task = nil
            current = nil
        }
        copies.removeAll { $0.id == id }
        KeptStore.delete(id, account: account)
        if running { run() }
    }

    // MARK: Fetching

    /// Mira back on screen, or a way to Jellyfin found again: what waits goes on, what was watched here is told.
    func resume() {
        endGrace()
        run()
        Task {
            await sendProgress()
            await readPlaces()
        }
    }

    /// Mira leaves the screen: without iOS's progress in the background, the few seconds it grants end the piece
    /// being fetched cleanly; it goes on when Mira is back.
    func background() {
        guard task != nil, continued == nil, grace == .invalid else { return }
        grace = UIApplication.shared.beginBackgroundTask(withName: "Keep on this iPhone") { [weak self] in
            MainActor.assumeIsolated {
                self?.task?.cancel()
                self?.endGrace()
            }
        }
    }

    private func run() {
        guard task == nil, account != nil, app?.client != nil, app?.party.guest == nil,
              copies.contains(where: { !$0.complete && $0.failure == nil }) else { return }
        later?.cancel()
        waiting = false
        // Gigabytes: not over mobile data unless Settings allow it; Wi-Fi again starts it (connectionChanged).
        waitingForWiFi = onMobileData
        guard !waitingForWiFi else { return }
        askToContinue()
        round += 1
        let round = round
        task = Task { [weak self] in
            await self?.loop()
            self?.ended(round)
        }
    }

    private func loop() async {
        while !Task.isCancelled, let next = copies.filter({ !$0.complete && $0.failure == nil }).min(by: { $0.added < $1.added }) {
            guard let client = app?.client, app?.party.guest == nil else { return }
            if onMobileData {
                waitingForWiFi = true
                return
            }
            current = next.id
            do {
                try await fetch(next, client)
                failures[next.id] = nil
            } catch {
                // Taken off meanwhile, the next one may already be fetched by a new loop: only this one's mark goes.
                if current == next.id { current = nil }
                // Taken off meanwhile: the next one.
                guard copies.contains(where: { $0.id == next.id }) else { continue }
                if Task.isCancelled || error is CancellationError { return }
                switch error {
                case is OnMobileData:
                    // Left the Wi-Fi: the piece fetched is kept, the rest waits for Wi-Fi again.
                    waitingForWiFi = true
                    return
                case let error as KeepError:
                    fail(next.id, error.text)
                case JellyfinError.unauthorized:
                    // Jellyfin refused this account's token: its session ends, unless another one was opened since.
                    if let token = client.token { app?.refused(token) }
                    return
                case JellyfinError.forbidden:
                    fail(next.id, KeepError.refused.text)
                case JellyfinError.http, JellyfinError.notJellyfin:
                    // Jellyfin itself fails (a conversion that does not start): tried again, then said.
                    failures[next.id, default: 0] += 1
                    if failures[next.id, default: 0] >= 3 {
                        fail(next.id, Messages.text(error))
                    } else {
                        try? await Task.sleep(for: .seconds(5))
                    }
                case let error as CocoaError where error.code == .fileWriteOutOfSpace:
                    let now = copies.first { $0.id == next.id } ?? next
                    fail(next.id, KeepError.noRoom(now.files.reduce(0) { $0 + max(0, $1.size - $1.bytes) }).text)
                default:
                    // The way to Jellyfin: tried again when one comes back, and every minute meanwhile.
                    waiting = true
                    later = Task { [weak self] in
                        try? await Task.sleep(for: .seconds(60))
                        guard !Task.isCancelled else { return }
                        self?.run()
                    }
                    return
                }
            }
        }
    }

    private func ended(_ round: Int) {
        guard round == self.round else { return }
        task = nil
        current = nil
        endBackground(success: !copies.contains { !$0.complete && $0.failure == nil })
        app?.keepingEnded()
    }

    private func fail(_ id: String, _ text: String) {
        guard var copy = copies.first(where: { $0.id == id }) else { return }
        copy.failure = text
        update(copy)
    }

    /// Written to its folder, if it is still kept (taken off meanwhile, nothing comes back).
    private func update(_ copy: KeptCopy) {
        guard let account, let index = copies.firstIndex(where: { $0.id == copy.id }) else { return }
        copies[index] = copy
        try? KeptStore.save(copy, account: account)
        if copy.id == current { continued?.progress.completedUnitCount = Int64(KeptRules.fraction(copy) * 1000) }
    }

    /// One of the other files of a title written into it, if both are still kept.
    private func update(part: KeptCopy, of id: String, at index: Int) {
        guard var title = copies.first(where: { $0.id == id }), var parts = title.parts, parts.indices.contains(index), parts[index].id == part.id else { return }
        parts[index] = part
        title.parts = parts
        update(title)
    }

    private var authorization: String { app?.client?.authorization ?? "" }

    /// A title: its other files first when Jellyfin put several together (« cd1 », « cd2 »…), each into a folder of the
    /// title's, then its own; complete only whole.
    private func fetch(_ start: KeptCopy, _ client: JellyfinClient) async throws {
        guard let account else { return }
        var title = start
        let id = title.id, folder = KeptStore.folder(account: account, item: id)
        let fresh = title.kind == nil
        if fresh {
            // What Jellyfin knows of the title now (its files and tracks, its chapters).
            do { title.item = try await client.item(id) } catch JellyfinError.http(404) { throw KeepError.gone }
        }
        if title.parts == nil, MovieParts.has(title.item) {
            // Jellyfin's file of the title (Items/{id}/Download) and its conversion are its first file alone (checked
            // on 12.1): its other files are kept with it.
            title.parts = KeptRules.parts(of: title, others: try await client.additionalParts(id))
            update(title)
        }
        for index in (title.parts ?? []).indices {
            guard let part = title.parts?[index], !part.complete else { continue }
            // Taken off meanwhile: no folder made again.
            try Task.checkCancellation()
            let place = folder.appending(path: KeptStore.partFolder(index), directoryHint: .isDirectory)
            try FileManager.default.createDirectory(at: place, withIntermediateDirectories: true)
            title.parts?[index] = try await fetchVideo(part, client, folder: place, read: true, picture: false) { [weak self] saved in
                self?.update(part: saved, of: id, at: index)
            }
        }
        _ = try await fetchVideo(title, client, folder: folder, read: false, picture: true) { [weak self] copy in self?.update(copy) }
    }

    /// One file of a title into `folder`: the title's own (its item read by `fetch`), or one of its other files (read
    /// here). The file as it is when the iPhone plays it, otherwise Jellyfin's conversion of it; then its text subtitles
    /// (and the title's picture). `save` writes where it came.
    private func fetchVideo(_ start: KeptCopy, _ client: JellyfinClient, folder: URL, read: Bool, picture withPicture: Bool,
                            save: (KeptCopy) -> Void) async throws -> KeptCopy {
        var copy = start
        let part = folder.appending(path: "video.part")
        if copy.total > 0, copy.pieces >= copy.total, !FileManager.default.fileExists(atPath: part.path) {
            // Every piece fetched and moved into place, then Mira closed while its subtitles came: only those are asked
            // again (removing the film to move a part that is no longer there left the copy waiting for ever).
            if KeptRules.videoInPlace(copy, videoSize: Self.size(folder.appending(path: copy.videoName))), let source = copy.source {
                copy.size = copy.bytes
                copy.subtitles = try await subtitles(copy, source, client, folder: folder)
                copy.complete = true
                copy.failure = nil
                save(copy)
                return copy
            }
            // Neither the part nor the film: from the start.
            copy.pieces = 0
            copy.bytes = 0
        }
        if copy.kind == nil {
            // What Jellyfin knows of the file now (its tracks), and whether the account may keep it: the download right
            // of Jellyfin's policy, for a conversion too.
            if read {
                do { copy.item = try await client.item(copy.id) } catch JellyfinError.http(404) { throw KeepError.gone }
            }
            try await Self.allowed(client.url("Items/\(copy.id)/Download"), authorization: client.authorization)
            if let preferences = app?.preferences {
                let chosen = TrackChoice.choose(copy.item.ownSource, memory: preferences.tracks(for: copy.item.seriesId),
                                                audioOrder: preferences.audioOrder, subtitleOrder: preferences.subtitleOrder)
                copy.audioIndex = chosen.audio
            }
        }
        // Asked each time: a conversion's session is new each time (its segments are numbered the same).
        let info: PlaybackInfo
        do {
            info = try await client.playbackInfo(copy.id, request: PlaybackRequest(
                bitrate: PlaybackPlan.fullBitrate, stage: 0, startTicks: 0, audioIndex: copy.audioIndex, subtitleIndex: -1,
                mediaSourceId: copy.item.ownSource?.id, device: device))
        } catch JellyfinError.http(404) { throw KeepError.gone }
        if info.errorCode == "NotAllowed" { throw KeepError.refused }
        guard info.errorCode == nil, let source = MediaSource.own(info.mediaSources, of: copy.id), let kind = KeptRules.kind(source) else { throw KeepError.cannotPlay }
        if copy.kind != kind {
            // First time, or Jellyfin decides otherwise now (its settings changed): from the start.
            copy.kind = kind
            copy.pieces = 0
            copy.bytes = 0
            copy.total = 0
            copy.size = KeptRules.estimate(source, kind: kind, runTimeTicks: copy.item.runTimeTicks)
            try? FileManager.default.removeItem(at: folder.appending(path: "video.part"))
        }
        copy.source = source
        guard KeptRules.fits(max(0, copy.size - copy.bytes), free: KeptStore.freeSpace()) else { throw KeepError.noRoom(max(0, copy.size - copy.bytes)) }
        save(copy)
        if withPicture, !copy.hasPicture, await picture(copy, client, to: folder.appending(path: "picture")) {
            copy.hasPicture = true
            save(copy)
        }
        switch kind {
        case .file: copy = try await fetchFile(copy, client, part: part, save: save)
        case .converted:
            defer { if let session = info.playSessionId { Task { await client.stopEncoding(session) } } }
            copy = try await fetchConversion(copy, source, client, part: part, save: save)
        }
        try Task.checkCancellation()
        let video = folder.appending(path: copy.videoName)
        try? FileManager.default.removeItem(at: video)
        try FileManager.default.moveItem(at: part, to: video)
        copy.size = copy.bytes
        copy.subtitles = try await subtitles(copy, source, client, folder: folder)
        copy.complete = true
        copy.failure = nil
        save(copy)
        return copy
    }

    /// The file as it is, a range at a time: the first one says its size.
    private func fetchFile(_ start: KeptCopy, _ client: JellyfinClient, part: URL, save: (KeptCopy) -> Void) async throws -> KeptCopy {
        var copy = start
        let address = client.url("Items/\(copy.id)/Download")
        while copy.total == 0 || copy.pieces < copy.total {
            try Task.checkCancellation()
            if onMobileData { throw OnMobileData() }
            try roomLeft(copy)
            let ranges = KeptRules.ranges(size: copy.size)
            let range = copy.total > 0 && copy.pieces < ranges.count ? ranges[copy.pieces] : 0...(KeptRules.chunk - 1)
            let (piece, response) = try await Self.download(address, range: range, authorization: client.authorization, folder: part.deletingLastPathComponent())
            if response.statusCode == 200 {
                // Sent whole (no range): that is the file, moved in place rather than copied.
                copy.bytes = try await Self.place(piece, at: part)
                copy.size = copy.bytes
                copy.pieces = 1
                copy.total = 1
                save(copy)
                return copy
            }
            // A range with no size, or not the one asked, would go round on the same piece or leave a hole of zeros.
            let header = response.value(forHTTPHeaderField: "Content-Range")
            guard let size = KeptRules.rangeTotal(header), size > 0, KeptRules.rangeStart(header) == range.lowerBound else {
                try? FileManager.default.removeItem(at: piece)
                throw KeepError.incomplete
            }
            if size != copy.size || copy.total == 0 {
                // Its size known now, or the file changed on Jellyfin since: from the start.
                copy.size = size
                copy.total = KeptRules.ranges(size: size).count
                copy.pieces = 0
                copy.bytes = 0
                guard KeptRules.fits(size, free: KeptStore.freeSpace()) else {
                    try? FileManager.default.removeItem(at: piece)
                    throw KeepError.noRoom(size)
                }
                guard range.lowerBound == 0 else {
                    try? FileManager.default.removeItem(at: piece)
                    continue
                }
            }
            guard Self.length(piece) == min(range.upperBound, size - 1) - range.lowerBound + 1 else {
                try? FileManager.default.removeItem(at: piece)
                throw KeepError.incomplete
            }
            copy.bytes = try await Self.append(piece, to: part, at: range.lowerBound)
            copy.pieces += 1
            save(copy)
        }
        return copy
    }

    /// Jellyfin's conversion, its playlist read, then its init segment and each segment after it, into one fragmented
    /// MP4 (the same file Apple's player reads segment by segment).
    private func fetchConversion(_ start: KeptCopy, _ source: MediaSource, _ client: JellyfinClient, part: URL, save: (KeptCopy) -> Void) async throws -> KeptCopy {
        var copy = start
        guard let path = source.transcodingUrl, let master = client.signed(path) else { throw KeepError.cannotPlay }
        let first = try await Self.text(master, authorization: client.authorization)
        var playlist = first, base = master
        if !first.contains("#EXTINF") {
            guard let variant = KeptRules.variant(first, base: master) else { throw KeepError.cannotPlay }
            playlist = try await Self.text(variant, authorization: client.authorization)
            base = variant
        }
        guard let list = KeptRules.segments(playlist, base: base) else { throw KeepError.cannotPlay }
        let pieces = (list.initial.map { [$0] } ?? []) + list.segments
        if copy.total != pieces.count {
            // Another length of segments, or another title: from the start.
            copy.total = pieces.count
            copy.pieces = 0
            copy.bytes = 0
        }
        while copy.pieces < pieces.count {
            try Task.checkCancellation()
            if onMobileData { throw OnMobileData() }
            try roomLeft(copy)
            // Jellyfin converts as the segments are asked: a slow one is not a lost connection.
            let (piece, _) = try await Self.download(pieces[copy.pieces], range: nil, authorization: client.authorization, folder: part.deletingLastPathComponent(), timeout: 180)
            copy.bytes = try await Self.append(piece, to: part, at: copy.bytes)
            copy.pieces += 1
            if copy.pieces > 1 { copy.size = max(copy.bytes, copy.bytes / Int64(copy.pieces) * Int64(copy.total)) }
            save(copy)
        }
        return copy
    }

    private func roomLeft(_ copy: KeptCopy) throws {
        if let free = KeptStore.freeSpace(), free < KeptRules.reserve / 2 { throw KeepError.noRoom(max(KeptRules.chunk, copy.size - copy.bytes)) }
    }

    /// Every text subtitle of the title, as WebVTT (Jellyfin reads those inside the file too); one Jellyfin can't give
    /// is only missing from the list (KeptRules.leavesOut).
    private func subtitles(_ copy: KeptCopy, _ source: MediaSource, _ client: JellyfinClient, folder: URL) async throws -> [KeptSubtitle] {
        var kept: [KeptSubtitle] = []
        let sourceId = source.id ?? copy.id
        for stream in source.subtitles where stream.isTextSubtitleStream == true {
            let name = "subtitle-\(stream.index).vtt"
            guard let data = try await subtitle("Videos/\(copy.id)/\(sourceId)/Subtitles/\(stream.index)/0/Stream.vtt", client), !data.isEmpty,
                  (try? data.write(to: folder.appending(path: name), options: .atomic)) != nil else { continue }
            kept.append(KeptSubtitle(file: name, index: stream.index))
        }
        try Task.checkCancellation()
        return kept
    }

    /// One text subtitle; nil when Jellyfin can't give it.
    private func subtitle(_ path: String, _ client: JellyfinClient) async throws -> Data? {
        var tries = 0
        while true {
            tries += 1
            do { return try await client.send("GET", path, timeout: 180) } catch {
                if KeptRules.leavesOut(error, tries: tries) { return nil }
                // Too long, with Jellyfin there: it goes on reading the file, and answers once that is done.
                guard error as? JellyfinError == .timeout, await client.ping() else { throw error }
            }
        }
    }

    /// The title's wide picture, for the list and the Lock Screen without Jellyfin.
    private func picture(_ copy: KeptCopy, _ client: JellyfinClient, to file: URL) async -> Bool {
        guard let art = Artwork.of(copy.item, .wide) ?? Artwork.of(copy.item, .poster) else { return false }
        let address = await Way.shared.map(client.imageURL(art, width: 400, scale: 2))
        guard let answer = try? await JellyfinClient.session.data(from: address), (answer.1 as? HTTPURLResponse)?.statusCode == 200,
              UIImage(data: answer.0) != nil else { return false }
        return (try? answer.0.write(to: file, options: .atomic)) != nil
    }

    // MARK: Requests

    /// Copies take their own connections: nothing kept in the pictures' cache, long waits for a conversion.
    nonisolated private static let session: URLSession = {
        let configuration = URLSessionConfiguration.default
        configuration.timeoutIntervalForRequest = 60
        configuration.urlCache = nil
        configuration.requestCachePolicy = .reloadIgnoringLocalCacheData
        configuration.waitsForConnectivity = false
        return URLSession(configuration: configuration)
    }()

    /// One piece (a range of the file, a segment) into a file of the copy's folder, on the way to Jellyfin taken now.
    nonisolated private static func download(_ url: URL, range: ClosedRange<Int64>?, authorization: String, folder: URL, timeout: TimeInterval = 60) async throws -> (URL, HTTPURLResponse) {
        let address = await Way.shared.map(url)
        var request = URLRequest(url: address, timeoutInterval: timeout)
        request.setValue(authorization, forHTTPHeaderField: "Authorization")
        if let range { request.setValue("bytes=\(range.lowerBound)-\(range.upperBound)", forHTTPHeaderField: "Range") }
        let (file, response): (URL, URLResponse)
        do { (file, response) = try await session.download(for: request) } catch {
            await Way.shared.lost(address)
            throw JellyfinClient.failure(error)
        }
        let piece = folder.appending(path: "piece.tmp")
        try? FileManager.default.removeItem(at: piece)
        do { try FileManager.default.moveItem(at: file, to: piece) } catch {
            try? FileManager.default.removeItem(at: file)
            throw error
        }
        guard let http = response as? HTTPURLResponse else { throw JellyfinError.notJellyfin }
        do { try check(http, address) } catch {
            try? FileManager.default.removeItem(at: piece)
            throw error
        }
        return (piece, http)
    }

    /// A playlist of the conversion.
    nonisolated private static func text(_ url: URL, authorization: String) async throws -> String {
        let address = await Way.shared.map(url)
        var request = URLRequest(url: address, timeoutInterval: 120)
        request.setValue(authorization, forHTTPHeaderField: "Authorization")
        let (data, response): (Data, URLResponse)
        do { (data, response) = try await session.data(for: request) } catch {
            await Way.shared.lost(address)
            throw JellyfinClient.failure(error)
        }
        guard let http = response as? HTTPURLResponse else { throw JellyfinError.notJellyfin }
        try check(http, address)
        return String(decoding: data, as: UTF8.self)
    }

    /// The account may download this title: its first byte asked (403 when Jellyfin's policy says no).
    nonisolated private static func allowed(_ url: URL, authorization: String) async throws {
        let address = await Way.shared.map(url)
        var request = URLRequest(url: address, timeoutInterval: 30)
        request.setValue(authorization, forHTTPHeaderField: "Authorization")
        request.setValue("bytes=0-0", forHTTPHeaderField: "Range")
        // Only the headers: a server that sends the whole file anyway is not read to its end.
        let (bytes, response): (URLSession.AsyncBytes, URLResponse)
        do { (bytes, response) = try await session.bytes(for: request) } catch {
            await Way.shared.lost(address)
            throw JellyfinClient.failure(error)
        }
        bytes.task.cancel()
        guard let http = response as? HTTPURLResponse else { throw JellyfinError.notJellyfin }
        try check(http, address)
    }

    nonisolated private static func check(_ http: HTTPURLResponse, _ address: URL) throws {
        if let code = JellyfinClient.relayFailure(http) { throw JellyfinError.tailscale(code) }
        switch http.statusCode {
        case 200..<300: return
        case 401: throw JellyfinError.unauthorized
        case 403: throw KeepError.refused
        case 404: throw KeepError.gone
        default: throw JellyfinError.http(http.statusCode)
        }
    }

    /// A file's length, nil when there is none.
    nonisolated private static func size(_ file: URL) -> Int64? {
        (try? file.resourceValues(forKeys: [.fileSizeKey]))?.fileSize.map(Int64.init)
    }

    /// The piece written after the first `offset` bytes of the part (what came after them, from a piece cut short, is
    /// dropped); the part's new length.
    /// Off the main thread (async and nonisolated): 16 MiB copied there at every piece made the app stutter (audit I2-4).
    nonisolated private static func append(_ piece: URL, to part: URL, at offset: Int64) async throws -> Int64 {
        defer { try? FileManager.default.removeItem(at: piece) }
        if !FileManager.default.fileExists(atPath: part.path), !FileManager.default.createFile(atPath: part.path, contents: nil) {
            throw CocoaError(.fileNoSuchFile)
        }
        let output = try FileHandle(forWritingTo: part)
        defer { try? output.close() }
        try output.truncate(atOffset: UInt64(max(0, offset)))
        try output.seekToEnd()
        let input = try FileHandle(forReadingFrom: piece)
        defer { try? input.close() }
        while let data = try input.read(upToCount: 4 << 20), !data.isEmpty { try output.write(contentsOf: data) }
        return Int64(try output.offset())
    }

    /// A file sent whole: it becomes the copy's file, with no copy of its bytes.
    nonisolated private static func place(_ piece: URL, at part: URL) async throws -> Int64 {
        try? FileManager.default.removeItem(at: part)
        try FileManager.default.moveItem(at: piece, to: part)
        return length(part)
    }

    nonisolated private static func length(_ file: URL) -> Int64 {
        ((try? FileManager.default.attributesOfItem(atPath: file.path))?[.size] as? NSNumber)?.int64Value ?? -1
    }

    // MARK: What was watched here

    /// Where a title kept here (or one of the other files of a title in several files) was left: its page and the next
    /// playback start there; Jellyfin is told later when it did not hear it (`heard`).
    func remember(_ id: String, ticks: Int64, finished: Bool, heard: Bool, at: Date = Date()) {
        change(id) { copy in
            var data = copy.item.userData ?? UserData()
            data.playbackPositionTicks = finished ? 0 : ticks
            if finished { data.played = true }
            // When, as Jellyfin says it: « Play » of a title in several files starts in the part left last (MovieParts).
            data.lastPlayedDate = at.formatted(.iso8601)
            copy.item.userData = data
            copy.watched = heard ? nil : KeptWatch(ticks: ticks, finished: finished, at: at)
            return true
        }
    }

    /// Jellyfin heard where the title was at `at`: nothing left to tell it from then.
    func heard(_ id: String, at: Date) {
        change(id) { copy in
            guard let watch = copy.watched, watch.at <= at else { return false }
            copy.watched = nil
            return true
        }
    }

    /// The copy of this id, a title kept here or one of its other files, changed (when `apply` says so) and written
    /// into its title.
    private func change(_ id: String, _ apply: (inout KeptCopy) -> Bool) {
        guard let found = KeptRules.locate(id, in: copies) else { return }
        var title = found.title
        if let index = found.part {
            guard var parts = title.parts else { return }
            guard apply(&parts[index]) else { return }
            title.parts = parts
        } else {
            guard apply(&title) else { return }
        }
        update(title)
    }

    /// What was watched here while Jellyfin heard nothing, told to it now: unless it was watched elsewhere since.
    func sendProgress() async {
        guard !sending, let client = app?.client, app?.party.guest == nil else { return }
        sending = true
        defer { sending = false }
        var told = false
        for id in copies.flatMap(\.files).filter({ $0.watched != nil }).map(\.id) {
            guard let watch = KeptRules.locate(id, in: copies)?.copy.watched else { continue }
            let server: Item
            do { server = try await client.item(id) } catch JellyfinError.http(404) {
                clearWatched(id, watch)
                continue
            } catch { return }
            let last = server.userData?.lastPlayedDate.flatMap(HomeContent.parseDate)
            do {
                switch KeptRules.progressStep(watch, serverLastPlayed: last) {
                case .drop: break
                case .played:
                    try await client.setPlayed(id, true)
                    told = true
                case let .position(ticks):
                    let body = try JSONSerialization.data(withJSONObject: KeptRules.positionBody(ticks: ticks, at: watch.at))
                    try await client.send("POST", "UserItems/\(id)/UserData", ["userId": client.userId], body: body)
                    told = true
                }
            } catch { return }
            clearWatched(id, watch)
        }
        if told { app?.playbackChanged() }
    }

    /// Where the account left this title kept here, asked of Jellyfin as it opens (KeptRules.known); nil when Jellyfin
    /// can't say within 3 s: the copy plays without it.
    func place(_ id: String) async -> UserData? {
        guard app?.way != nil, app?.party.guest == nil, KeptRules.locate(id, in: copies) != nil else { return nil }
        let (answers, answer) = AsyncStream.makeStream(of: Bool.self)
        Task {
            answer.yield(await readPlaces(of: id))
            answer.finish()
        }
        Task {
            try? await Task.sleep(for: .seconds(3))
            answer.finish()
        }
        for await read in answers where read { return KeptRules.locate(id, in: copies)?.copy.item.userData }
        return nil
    }

    /// Every copy's place as Jellyfin has it (or this title's, its other files with it), kept with the copy: to go on from
    /// there without Jellyfin too. Whether it answered.
    @discardableResult
    private func readPlaces(of id: String? = nil) async -> Bool {
        guard app?.way != nil, app?.party.guest == nil, let client = app?.client, let account else { return false }
        let titles = id.flatMap { KeptRules.locate($0, in: copies) }.map { [$0.title] } ?? kept
        let files = titles.flatMap(\.files), ids = files.map(\.id)
        // Told to Jellyfin while it is asked: its answer may be from before.
        let telling = Dictionary(files.compactMap { file in file.watched.map { (file.id, $0) } }) { first, _ in first }
        for start in stride(from: 0, to: ids.count, by: 100) {
            guard let read = try? await client.places(Array(ids[start..<min(ids.count, start + 100)])), self.account == account else { return false }
            for (id, server) in read {
                change(id) { copy in
                    var own = copy
                    own.watched = copy.watched ?? telling[id]
                    let known = KeptRules.known(own, server: server)
                    guard known != copy.item.userData else { return false }
                    copy.item.userData = known
                    return true
                }
            }
        }
        return true
    }

    private func clearWatched(_ id: String, _ watch: KeptWatch) {
        change(id) { copy in
            guard copy.watched == watch else { return false }
            copy.watched = nil
            return true
        }
    }

    // MARK: In the background

    /// Asked while Mira is on screen: iOS shows the progress and lets it go on once Mira leaves it.
    private func askToContinue() {
        guard continued == nil, UIApplication.shared.applicationState == .active else { return }
        let identifier = "app.miracinema.Mira.keep." + UUID().uuidString.lowercased().replacingOccurrences(of: "-", with: "")
        let registered = BGTaskScheduler.shared.register(forTaskWithIdentifier: identifier, using: nil) { [weak self] task in
            let handed = Handed(task: task)
            Task { @MainActor in self?.started(handed.task) }
        }
        guard registered else { return }
        let request = BGContinuedProcessingTaskRequest(identifier: identifier, title: String(localized: "Keeping on this iPhone"),
                                                       subtitle: String(localized: "To watch without a connection"))
        try? BGTaskScheduler.shared.submit(request)
    }

    private func started(_ task: BGTask) {
        guard let task = task as? BGContinuedProcessingTask, self.task != nil, continued == nil else {
            task.setTaskCompleted(success: true)
            return
        }
        continued = task
        task.progress.totalUnitCount = 1000
        task.progress.completedUnitCount = Int64((copies.first { $0.id == current }.map(KeptRules.fraction) ?? 0) * 1000)
        task.expirationHandler = { [weak self] in
            Task { @MainActor in
                // iOS's time is over: the piece being fetched stops, the rest when Mira is back.
                self?.task?.cancel()
                self?.continued?.setTaskCompleted(success: false)
                self?.continued = nil
            }
        }
        endGrace()
    }

    private func endBackground(success: Bool) {
        continued?.setTaskCompleted(success: success)
        continued = nil
        endGrace()
    }

    private func endGrace() {
        guard grace != .invalid else { return }
        UIApplication.shared.endBackgroundTask(grace)
        grace = .invalid
    }

    /// « 850 MB », « 4.2 GB ».
    nonisolated static func size(_ bytes: Int64) -> String { ByteCountFormatter.string(fromByteCount: max(0, bytes), countStyle: .file) }
}

/// iOS's task, handed from its queue to the main actor (it is only used there).
private struct Handed: @unchecked Sendable {
    let task: BGTask
}
