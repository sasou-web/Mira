import Foundation
import Observation

/// One title asked to play while it comes: followed every second from « Play » in its sheet until its player closes, and
/// a minute more (« Stop and delete », or asked again).
@MainActor @Observable
final class LiveWatch {
    let download: String
    let play: DownloadPlay
    let episode: Int?
    /// The size of the whole download, for the quality to ask before anything was read of it.
    let size: Int64?
    let client: JellyfinClient
    /// Its poster and its wide picture on TMDB, when found.
    fileprivate(set) var picture: DiscoverTitle?
    /// Its number on the PC of Jellyfin (/Mira/live/{id}).
    fileprivate(set) var id: String?
    fileprivate(set) var state: LiveState?
    fileprivate(set) var failure: LivePlay.Words?
    fileprivate(set) var playing = false
    /// Closed on the way: it goes on into the library.
    fileprivate(set) var ended = false
    /// Played once: waited for again then closed, it goes on too, never cancelled (which may delete it).
    @ObservationIgnored fileprivate var played = false
    /// Its download ended while nobody followed it (this iPhone slept paused for long): in the library, or about to be.
    @ObservationIgnored fileprivate(set) var landed = false
    /// Cancelled before the PC of Jellyfin answered « Play ».
    @ObservationIgnored fileprivate var cancelled = false
    /// Where its player was closed, in seconds: asked again within the minute, it starts from there.
    @ObservationIgnored fileprivate(set) var left: Double = 0
    @ObservationIgnored fileprivate var closes = 0
    @ObservationIgnored fileprivate var following: Task<Void, Never>?

    fileprivate init(_ download: RemoteLines.Download, _ play: DownloadPlay, episode: Int?, client: JellyfinClient) {
        self.download = download.id
        self.play = play
        self.episode = episode
        self.client = client
        size = download.size
    }

    /// Enough of it is there.
    var ready: Bool { state?.phase == .ready || state?.phase == .done }

    /// The title as the player shows it: Jellyfin has none for it yet.
    var item: Item {
        var item = Item(id: "live-\(id ?? download)", name: play.series ? Discovery.words("Épisode \(episode ?? 1)", "Episode \(episode ?? 1)") : play.title,
                        type: play.series ? "Episode" : "Movie")
        item.productionYear = play.year
        if play.series {
            item.seriesName = play.title
            item.parentIndexNumber = play.season
            item.indexNumber = episode
        }
        return item
    }
}

/// The titles still downloading to the server PC, as Movies and Shows show them first, and the one playing while it
/// comes. Only for the accounts that see Downloads (the relay refuses the others): before Jellyfin has a title, its age
/// rating is unknown.
@MainActor @Observable
final class ArrivingDownloads {
    @ObservationIgnored weak var app: AppModel?
    /// Those that can play while they come, as the relay last said; empty when this server or this account can't.
    private(set) var downloads: [RemoteLines.Download] = []
    /// The PC of Jellyfin plays them now: Mira open there, recent enough, as is the extension.
    private(set) var plays = false
    /// « Asking the server PC to pause… », by download.
    private(set) var asked: [String: String] = [:]
    /// The one whose sheet is open.
    var shown: RemoteLines.Download?
    /// The last one asked to play.
    private(set) var watch: LiveWatch?
    /// Its start is there: its player opens once the sheet is gone.
    @ObservationIgnored private var opening: LiveWatch?
    /// The notice of the last one closed, taken back with the account.
    @ObservationIgnored private var said: String?
    /// The account the relay refused (no Downloads, or no extension): not asked again while Mira runs.
    @ObservationIgnored private var refused: String?
    private var pictures: [String: DiscoverTitle] = [:]
    @ObservationIgnored private var searched: [String: Date] = [:]

    static let every: Duration = .seconds(20), closely: Duration = .seconds(3)

    // MARK: What is coming

    func look() async {
        guard let client = app?.ownClient, let token = client.token else { return took(nil) }
        guard refused != token else { return }
        do {
            let state = try await client.torLink()
            guard app?.ownClient?.token == token else { return }
            took(state)
        } catch let error as JellyfinError where error == .forbidden || error == .http(404) {
            refused = token
            took(nil)
        } catch {
            // Out of reach for a moment: the cards stay as they were.
        }
    }

    /// What the relay said (Downloads reads it too): only what changed is told to the screens.
    func took(_ state: RemoteLines.State?) {
        let coming = (state?.downloads ?? []).filter(DownloadPlays.playable)
        if coming != downloads { downloads = coming }
        if (state?.plays == true) != plays { plays.toggle() }
        let words = Dictionary((state?.controls ?? []).map { ($0.target, DownloadsView.asked($0.action)) }, uniquingKeysWith: { first, _ in first })
        if words != asked { asked = words }
        // It ended (in the library), or was cancelled elsewhere, while its sheet said how far it was.
        if state != nil, let shown, watching(shown) == nil, !coming.contains(where: { $0.id == shown.id }) { self.shown = nil }
    }

    /// The cards of Movies (films) or Shows (episodes and packs); none when they can't play from here.
    func cards(series: Bool) -> [(download: RemoteLines.Download, play: DownloadPlay)] {
        guard plays else { return [] }
        return downloads.compactMap { download in DownloadPlays.of(download).flatMap { $0.series == series ? (download, $0) : nil } }
    }

    /// Those of Movies or Shows still coming, whether or not they can play from here.
    func ids(series: Bool) -> Set<String> { Set(downloads.filter { DownloadPlays.of($0)?.series == series }.map(\.id)) }

    /// Its sheet can be opened from Downloads.
    func opens(_ download: RemoteLines.Download) -> Bool { plays && downloads.contains { $0.id == download.id } }

    /// Paused, resumed: asked of the server PC, then read again.
    func control(_ download: RemoteLines.Download, _ action: String) async throws {
        guard let client = app?.ownClient else { return }
        try await client.torLinkControl(download.id, action)
        await look()
    }

    // MARK: Pictures

    private static func key(_ play: DownloadPlay) -> String { "\(play.series ? "tv" : "movie")|\(play.title.lowercased())|\(play.year ?? 0)" }

    func picture(_ play: DownloadPlay) -> DiscoverTitle? { pictures[Self.key(play)] }

    /// Its poster, found on TMDB by the server from its name and year (ogsas, 2026-12-20): asked once, again ten minutes
    /// after a miss.
    func find(_ play: DownloadPlay) async {
        let key = Self.key(play)
        guard pictures[key] == nil, searched[key].map({ Date().timeIntervalSince($0) > 600 }) ?? true, let client = app?.ownClient else { return }
        searched[key] = Date()
        let search = DownloadPlays.search(play)
        guard let data = try? await client.tmdb(search.path, search.query), let answer = try? JSONSerialization.jsonObject(with: data) else { return }
        if let found = DownloadPlays.picture(answer, play) { pictures[key] = found }
    }

    // MARK: « Play »

    /// The one the sheet of this download waits for, or says why it did not start.
    func watching(_ download: RemoteLines.Download) -> LiveWatch? {
        guard let watch, watch.download == download.id, !watch.playing, !watch.ended else { return nil }
        return watch
    }

    func play(_ download: RemoteLines.Download, _ play: DownloadPlay, episode: Int?) {
        guard let client = app?.ownClient else { return }
        if let watch, watch.failure == nil, watch.download == download.id, watch.episode == episode {
            // The same one again: its player back, or taken up where it was closed (its « Stop and delete » with it).
            if let said, app?.together.notice == said { app?.together.notice = nil }
            if watch.playing {
                shown = nil
                app?.player?.expand()
                return
            }
            watch.closes += 1
            watch.ended = false
            if watch.ready { open(watch) }
            return
        }
        // Another one that plays reduced goes on until this one opens (AppModel.play closes it).
        let next = LiveWatch(download, play, episode: episode, client: client)
        watch = next
        next.following = Task { [weak self] in await self?.follow(next) }
    }

    private func follow(_ live: LiveWatch) async {
        let client = live.client
        do {
            let id = try await ask(live)
            live.id = id
            if live.cancelled {
                _ = try? await client.liveOrder(id, "stop")
                return
            }
        } catch {
            if !live.cancelled { live.failure = (LivePlay.couldNot(), Messages.text(error)) }
            return
        }
        var misses = 0
        while !Task.isCancelled, let id = live.id {
            do {
                let state = try await client.liveState(id)
                misses = 0
                if state.phase == .failed {
                    // The server PC lost it while it plays: this iPhone slept paused for more than ten minutes and nobody
                    // read it any more (WatchNow.Forgotten), or Mira restarted there. The download went on: asked again.
                    if state.failure == .agent, live.playing {
                        if await renew(live) { continue }
                        if live.landed { return }
                    }
                    live.state = state
                    if state.failure == .cancelled, watch === live, !live.playing {
                        shown = nil
                        watch = nil
                    } else {
                        live.failure = LivePlay.words(state)
                    }
                    return
                }
                if state != live.state { live.state = state }
                if live.ready, watch === live, !live.playing, !live.ended { open(live) }
                // All here: nothing more to follow.
                if state.phase == .done { return }
            } catch JellyfinError.unauthorized {
                return
            } catch JellyfinError.http(404) {
                // Jellyfin restarted: it keeps these in memory.
                if live.playing {
                    if await renew(live) { continue }
                    if live.landed { return }
                }
                live.failure = LivePlay.lost()
                return
            } catch {
                if Task.isCancelled { return }
                misses += 1
                // A hiccup of the connection is said only when it lasts; the player says its own.
                if misses == 10, !live.playing {
                    live.failure = (LivePlay.couldNot(), Messages.text(error))
                    return
                }
            }
            try? await Task.sleep(for: .seconds(misses > 10 ? 5 : 1))
        }
    }

    private func ask(_ live: LiveWatch) async throws -> String {
        try await live.client.livePlay(live.download, season: live.play.series ? live.play.season ?? 1 : nil, episode: live.episode)
    }

    /// Asked again while its player plays on with what it has: true once the server PC has it again (another number: the
    /// player opens its stream again when it needs it). Given up after half a minute, or once its download is found to have
    /// ended meanwhile: the player goes on from the library when it needs more (`landed`, PlayerSession.openLanded).
    private func renew(_ live: LiveWatch) async -> Bool {
        for _ in 0..<10 {
            guard live.playing, !Task.isCancelled else { return false }
            do {
                live.id = try await ask(live)
                return true
            } catch JellyfinError.refused {
                if let state = try? await live.client.torLink(), LivePlay.landed(live.download, in: state) {
                    live.landed = true
                    live.failure = LivePlay.downloaded()
                    return false
                }
            } catch {}
            try? await Task.sleep(for: .seconds(3))
        }
        return false
    }

    /// The title of a download that ended, in the library: the film, or its episode; nil until Jellyfin shows it.
    func title(_ live: LiveWatch) async -> Item? {
        let client = live.client
        guard let id = (try? await client.torLink())?.placed?.first(where: { $0.id == live.download })?.itemId else { return nil }
        guard live.play.series else { return try? await client.item(id) }
        guard let episodes = try? await client.episodeNumbers(id), let episode = LivePlay.episode(live.play, live.episode, in: episodes) else { return nil }
        return try? await client.item(episode.id)
    }

    /// Its start is there: the sheet goes, then its player comes.
    private func open(_ live: LiveWatch) {
        guard opening !== live else { return }
        if shown == nil {
            begin(live)
        } else {
            opening = live
            shown = nil
        }
    }

    private func begin(_ live: LiveWatch) {
        live.picture = picture(live.play)
        live.playing = true
        live.played = true
        app?.play(live)
    }

    /// The sheet is gone: its player opens, or what it waited for is given up; played before, it downloads on, as when its
    /// player closes (« Cancel » would delete what was watched).
    func sheetGone() {
        if let live = opening {
            opening = nil
            begin(live)
        } else if let watch, !watch.playing, !watch.ended {
            if watch.played || watch.state?.phase == .stalled { closed(watch, at: watch.left, finished: false, failed: false) } else { cancel(watch) }
        }
    }

    /// « Cancel » while it waited: TorLink takes its download up again.
    func cancel(_ live: LiveWatch) {
        if watch === live { watch = nil }
        live.cancelled = true
        guard let id = live.id else { return }
        live.following?.cancel()
        guard live.failure == nil else { return }
        Task { _ = try? await live.client.liveOrder(id, "stop") }
    }

    /// Its player closed: watched to its end, it simply ends; otherwise it downloads on into the library, said with « Stop
    /// and delete », the only thing that deletes. A minute later nobody follows it any more. `failed`: the player said why.
    func closed(_ live: LiveWatch, at seconds: Double, finished: Bool, failed: Bool) {
        live.playing = false
        live.ended = true
        live.closes += 1
        live.left = seconds
        guard let id = live.id, live.failure == nil, live.state?.phase != .done, !finished else { return forget(live) }
        // Another title took its place, or this one can't play: nothing to take up again.
        if failed || watch !== live { return letGo(live, id) }
        let close = live.closes
        let text = LivePlay.keepsDownloading(live.play.title)
        said = text
        app?.together.say(text, label: LivePlay.stopAndDelete()) { [weak self] in
            Task { try? await live.client.liveDelete(id) }
            self?.forget(live)
        }
        Task { [weak self] in
            try? await Task.sleep(for: .seconds(60))
            guard live.closes == close, !live.cancelled else { return }
            self?.letGo(live, id)
        }
    }

    /// It downloads on as a plain download.
    private func letGo(_ live: LiveWatch, _ id: String) {
        Task { _ = try? await live.client.liveOrder(id, "keep") }
        forget(live)
    }

    private func forget(_ live: LiveWatch) {
        live.cancelled = true
        live.following?.cancel()
        if watch === live { watch = nil }
    }

    /// Another account, or a friend's party (its player is closed by then): nothing of this one stays on screen, and what it
    /// had under way goes on into the library.
    func leave() {
        shown = nil
        opening = nil
        if let live = watch, let id = live.id, live.failure == nil, live.state?.phase != .done { letGo(live, id) } else if let watch { forget(watch) }
        if let said, app?.together.notice == said { app?.together.notice = nil }
        said = nil
        refused = nil
        pictures = [:]
        searched = [:]
        took(nil)
    }
}
