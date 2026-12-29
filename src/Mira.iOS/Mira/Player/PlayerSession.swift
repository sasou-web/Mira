import AVFoundation
import AVKit
import CoreImage
import MediaPlayer
import UIKit

/// One title playing in Mira's own player (PlayerController, full screen): its controls, the gestures on the picture,
/// Picture in Picture, AirPlay, the Lock Screen and Control Center. The session asks Jellyfin what to play
/// (PlaybackInfo), tells it where this iPhone is (Sessions/Playing), asks again with more converted when the player
/// refuses a stream (the cascade of Mira web), and goes on to the next episode of a series in the same player.
/// Reduced, it goes on in the bar over the tabs (MiniPlayer).
@MainActor
final class PlayerSession: NSObject {
    private(set) var item: Item
    private let client: JellyfinClient
    private weak var app: AppModel?
    /// The account whose copies this player tells where it is (Keeper.account when it opened).
    private let keptAccount: String?
    private var audioIndex: Int?
    private var subtitleIndex: Int?
    private var stage = 0
    /// Where the title was as its stream opens again (another audio track, quality, connection), until the new one starts.
    private var reopening: Double?
    /// Where the jump under way lands (`land`), until the player is there.
    private var landing: Double?
    private var source: MediaSource?
    private var playSessionId: String?
    private var playMethod = "DirectPlay"
    private var inband = false
    /// The stream's subtitles would come 10 s late in Apple's player (PlaybackPlan.Stream.lateSubtitles): Mira draws them.
    private var lateSubtitles = false
    /// A subtitle file came beside the title, or went, since this stream was opened (NewSubtitles): the stream has not the
    /// new one, and asks Jellyfin for the others by the numbers they had. Mira draws the one chosen itself, by its number now.
    private var tracksMoved = false
    /// How many times they did: what was asked by a number before is not what bears it now.
    private var numbering = 0
    /// The audio its address asked for, by Jellyfin's number then.
    private var askedAudio: Int?
    /// Jellyfin said the title changed since its tracks were last read; and whether they are being read.
    private var newSubtitlesDue = false
    private var readingNewSubtitles = false
    /// The person chose a track of this title themselves: a new file never takes its place.
    private var tracksTouched = false
    private var bitrate: Int?
    /// The cap of mobile data when the bitrate was chosen (nil: none): the stream follows a new one (capChanged).
    private var askedUnder: Int?
    private var miraHls: Bool?
    /// The subtitles' delay chosen in the player (seconds); kept from one episode to the next, until it closes.
    private var subtitleDelay: Double = 0
    /// The speed « Sync automatically » found for this title's subtitles (1: the file's own).
    private var subtitleSpeed: Double = 1
    /// What « Undo » puts back (delay, speed), for the title it was found for.
    private var syncUndo: (item: String, delay: Double, speed: Double)?
    /// What « Sync the season » of Windows and the Mac kept on Jellyfin for the title playing: where each of its tracks
    /// (Jellyfin's index) belongs, applied as the Delay and speed of Mira's drawing when that track shows.
    private var seasonSync: (item: String, tracks: [Int: SubtitleSyncAnswer])?
    private var seasonSyncAsked: String?
    /// The track and the values applied from what was kept: taken back when another track or title shows, unless Delay moved them since.
    private var seasonSyncApplied: (item: String, index: Int, delay: Double, speed: Double)?
    private var syncing = false
    /// Mira's extension on this server (« Sync automatically »): asked once per playback, nil until it answers.
    private var extensionThere: Bool?
    /// The text subtitle Mira draws itself (shifted, or late in the stream), read once: « item/source/index ».
    private var drawn: (key: String, cues: SubtitleCues)?
    /// AirPlay was on at the last look: the television draws Apple's subtitles, never Mira's.
    private var wasExternal = false
    private var device: PlaybackProfile.Device
    /// Jellyfin's version was read for `device.dolbyVision8`.
    private var serverRead = false

    let player: AVPlayer
    /// What the controls draw.
    let model: PlayerModel
    private let controller: PlayerController
    private var pip: AVPictureInPictureController?
    private var nowPlaying: MPNowPlayingSession?
    private var loop: Task<Void, Never>?
    private var clock: Any?
    private var observers: [NSObjectProtocol] = []
    /// The status of the item playing, watched: ready, it starts at once rather than at the next tick (up to 0.5 s later).
    private var statusWatch: NSKeyValueObservation?
    /// The first picture of a stream on the screen: the lights go up at once (HouseLights).
    private var pictureWatch: NSKeyValueObservation?
    /// The frames of the item playing, read for « Capture the picture »; the last picture made, given again while paused on it.
    private var frames: AVPlayerItemVideoOutput?
    private var captured: (time: Double, image: UIImage)?
    /// Bumped by each opening: what an older one finds afterwards is dropped.
    private var opening = 0
    /// The tracks to start with chosen, for the title playing.
    private var tracksChosen = false
    /// Where the stream being opened starts (seconds), until the player is ready for it.
    private var pendingStart: Double?
    /// The stream being opened stays paused there (another track or quality chosen while paused).
    private var pendingPaused = false
    private var started = false
    private var stopped = false
    private var closed = false
    private var wasPaused = false
    private var lastReport = Date.distantPast
    private var inPictureInPicture = false
    private var restoring = false
    /// Reduced to the bar over the tabs: the player left the screen, the title goes on.
    private(set) var minimized = false
    /// Over Mira's pages: neither reduced nor in Picture in Picture.
    var coversMira: Bool { !minimized && !inPictureInPicture }
    private var minimizing = false
    private var failure: String?
    /// The stream watched for stalls; the server asked about one, or waited for.
    private var look = StallWatch()
    private var askingServer = false
    private var waitingForServer = false
    /// The wait for the server under way: one that another title ended says nothing.
    private var waits = 0
    /// A title was seen in this player: a silent server is then waited for, no longer a failure.
    private var begun = false
    /// The openings that found no server since a title last played.
    private var unanswered = 0
    /// The next opening asks its quality again, under another cap of mobile data (capChanged).
    private var recaps = false
    private var capWatch: Task<Void, Never>?
    /// Where a stream opened again after a stall started (seconds), until it played on past it.
    private var reopenedAt: Double?
    // « Watch together »: what the player did itself, not to be told to the group as the person's (until this time);
    // the group's play to come; a seek told once the finger stops; a stall told to the group.
    private var quietUntil = Date.distantPast
    private var readyPending = false
    /// The Ready to come follows a stream opened again while the group played.
    private var readyPlaying = false
    private var groupPlay: Task<Void, Never>?
    private var groupSeek: Task<Void, Never>?
    /// Where the group last sent this iPhone: the jump that lands there is the group's, however late it comes.
    private var groupTarget: Double?
    private var waitingSince: Date?
    private var stallTold = false
    private var rateObserver: NSObjectProtocol?
    // The title's timeline (Timeline): its passages, those skipped by themselves, where it started, its next episode.
    private var passages: [Passage] = []
    private var passagesFor: String?
    private var skipped: Set<Passage> = []
    /// « Cancel » on the countdown: this episode plays to its end, and nothing follows by itself (SkipPlanner.Stay).
    private var stays = false
    private var startedAt: Double = 0
    private var nextItem: Item?
    private var nextAsked = false
    /// « Are you still watching? » (StillWatching): the episodes of this run, and the one waiting for an answer.
    private var stillWatching = StillWatching()
    private var waitingNext: Item?
    private var trickplay: TrickplayTiles?
    /// The thumbnail's place shown over the timeline: a finger that stays within it changes nothing on screen.
    private var previewCell: TrickplayCell?
    /// The copy kept on this iPhone being played (« Keep on this iPhone »): no Jellyfin needed but for the reports.
    private var kept: KeptCopy?
    /// The copy of this title did not play: Jellyfin's stream instead, until another title.
    private var keptRefused = false
    /// The title in several files playing (« cd1 », « cd2 »), its parts one after the other (MovieParts); nil otherwise.
    private var parts: MovieParts?
    /// A title still downloading to the server PC, played from what has arrived (LivePlay): a stream made by Mira's
    /// extension. Jellyfin has no such title yet: it is told nothing of it, and asked nothing.
    private let live: LiveWatch?
    /// Its stream, to end it, and the number the server PC had it under then (another one once it was asked again).
    private var liveStream: (live: String, id: String)?
    /// Its stream is being asked for.
    private var liveOpening = false
    /// The player is stopped at the end of what has arrived, since when, and since when what comes next is there.
    private var atEdge = false
    /// Apple's player has asked for a segment that had not come, and has not played since, paused or not. It keeps that
    /// request open for as long as it takes and, sent back meanwhile, asks for nothing and stands still, even over what it
    /// had played; the segment there at last, it may stand still all the same (CI, 2026-12-27).
    private var starved = false
    private var edgeSince: Date?
    private var arrivedSince: Date?
    /// Until when « Not here yet » stays after a jump past what has arrived.
    private var notHereUntil: Date?

    init(item: Item, client: JellyfinClient, app: AppModel, audioIndex: Int?, subtitleIndex: Int?, live: LiveWatch? = nil) {
        self.item = item
        self.live = live
        self.client = client
        self.app = app
        self.audioIndex = audioIndex
        self.subtitleIndex = subtitleIndex
        tracksTouched = audioIndex != nil || subtitleIndex != nil
        keptAccount = app.keeper.account
        device = PlaybackProfile.Device.read()
        let player = AVPlayer(), model = PlayerModel()
        self.player = player
        self.model = model
        controller = PlayerController(model: model, player: player)
        super.init()
        model.actions = self
        model.videoTime = { [weak player] in
            let seconds = player?.currentTime().seconds ?? 0
            return seconds.isFinite ? seconds : 0
        }
        model.onScrub = { [weak self] seconds in self?.showThumbnail(seconds) }
        controller.onDismissed = { [weak self] in self?.dismissed() }
        player.allowsExternalPlayback = true
        player.usesExternalPlaybackWhileExternalScreenIsActive = true
        let pip = AVPictureInPictureController(contentSource: .init(playerLayer: controller.video.playerLayer))
        pip.canStartPictureInPictureAutomaticallyFromInline = true
        pip.delegate = self
        self.pip = pip
        model.canPictureInPicture = AVPictureInPictureController.isPictureInPictureSupported()
        rateObserver = NotificationCenter.default.addObserver(forName: AVPlayer.rateDidChangeNotification, object: player, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.rateChanged() }
        }
        describe()
    }

    /// Never for a title still coming: the group's others have no such title.
    private var together: Together? { live == nil ? app?.together : nil }
    private var inGroup: Bool { together?.group != nil }
    /// The parts of the title playing, while `item` is one of them.
    private var playingParts: MovieParts? { parts?.holds(item.id) == true ? parts : nil }
    /// What plays as the library knows it: the title of a part.
    private var playingTitle: Item { playingParts?.title ?? item }

    /// Opens the player over the app, then the stream: where the title was left unless asked from the start, or from
    /// exactly `at` (« Try again »).
    func start(fromStart: Bool, at asked: Int64? = nil, groupStart: Int64? = nil) {
        try? AVAudioSession.sharedInstance().setCategory(.playback, mode: .moviePlayback)
        try? AVAudioSession.sharedInstance().setActive(true)
        lowerLights(over: false)
        pictureWatch = controller.video.playerLayer.observe(\.isReadyForDisplay, options: [.new]) { @Sendable [weak self] _, _ in
            Task { @MainActor in self?.refresh() }
        }
        present()
        TouchWatch.install()
        stillWatching.started(.now, byItself: false)
        setUpNowPlaying()
        loop = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .milliseconds(500))
                self?.tick()
            }
        }
        clock = player.addPeriodicTimeObserver(forInterval: CMTime(value: 1, timescale: 4), queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.refresh() }
        }
        let preferences = app?.preferences
        var ticks = PlaybackPlan.startTicks(item, fromStart: fromStart, resume: preferences?.resume ?? true, back: preferences?.resumeBack ?? 0, at: asked)
        if let together, together.group != nil {
            together.bind(self)
            if let groupStart {
                // The group's title: loading, then ready where the group starts it; it plays when Jellyfin says.
                ticks = groupStart
                readyPending = true
                together.buffering(Double(ticks) / Double(ItemText.ticksPerSecond), playing: false)
            }
        }
        if let live { ticks = Int64(live.left * Double(ItemText.ticksPerSecond)) }
        startedAt = Double(ticks) / Double(ItemText.ticksPerSecond)
        model.time = startedAt
        let chosen = groupStart == nil, first = ticks
        Task {
            var ticks = first
            // Kept here: it goes on from where the account left it, on another device maybe, not from this iPhone's last
            // place (KeptRules.known).
            if chosen, !fromStart, asked == nil, live == nil, let keeper = app?.keeper, keeper.playable(item.id) != nil {
                reopening = startedAt
                let place = await keeper.place(item.id)
                guard !closed else { return }
                if let place {
                    item.userData = place
                    ticks = resumes(item)
                }
            }
            // A title in several files: its parts one after the other, « Play » resuming in the part left halfway
            // (MovieParts). Not in a group, whose queue Jellyfin keeps. With no way to Jellyfin, those kept here with its
            // copy (a copy kept before its other files were: its first part, as before).
            if !inGroup, MovieParts.has(item), let parts = await partsOf(item), !closed {
                self.parts = parts
                let part = asked == nil ? parts.start(fromStart: fromStart) : item
                if part.id != item.id {
                    item = part
                    ticks = resumes(part)
                }
                describe()
            }
            await open(at: ticks)
            // A title chosen here while in a group is put on for the group, from where it starts here.
            if chosen, let together, together.group != nil, together.queue?.itemId != item.id {
                await together.start(item.id, startTicks: ticks)
            }
        }
    }

    /// Where this title was left, which the player starts from.
    private func resumes(_ title: Item) -> Int64 {
        let ticks = PlaybackPlan.startTicks(title, fromStart: false, resume: app?.preferences.resume ?? true, back: app?.preferences.resumeBack ?? 0)
        startedAt = Double(ticks) / Double(ItemText.ticksPerSecond)
        model.time = startedAt
        return ticks
    }

    /// The parts of a title in several files: Jellyfin's list; with no way to Jellyfin (or no answer), those kept here
    /// with its copy.
    private func partsOf(_ title: Item) async -> MovieParts? {
        if app?.way != nil || app?.keeper.playable(title.id) == nil, let others = try? await client.additionalParts(title.id) {
            return MovieParts(title: title, others: others)
        }
        return app?.keeper.keptParts(title)
    }

    /// The player over the app: sideways for a film on iPhone.
    private func present() {
        controller.prepareToShow()
        Self.topController()?.present(controller, animated: true)
    }

    // MARK: Opening a stream

    private func open(at ticks: Int64) async {
        opening += 1
        let attempt = opening
        // Where it opens, until its stream is there: what is told and kept if it does not open.
        let seconds = Double(ticks) / Double(ItemText.ticksPerSecond)
        reopening = seconds
        if recaps {
            recaps = false
            bitrate = nil
            stage = 0
        }
        // Opened again (another audio track, quality, connection): Jellyfin hears where it was, without the new stream
        // waiting for its answer (up to 10 s of black screen before, GPT-I05).
        if started { Task { await report(.progress) } }
        if let live {
            await openLive(live, at: seconds)
            return
        }
        // Kept on this iPhone: played from there, whatever the connection.
        if !keptRefused, let copy = app?.keeper.playable(item.id) {
            openKept(copy, at: ticks)
            return
        }
        kept = nil
        do {
            // A title known without its files (what Home's lists bring, its banner's Resume among them): read first, for
            // the file's bitrate, the tracks to choose from and the file to name. Jellyfin reads the tracks asked only for
            // the file named (MediaSourceId, 12.1): without it, it played its own audio under the one the menu showed.
            // Asked together, no longer one after the other before PlaybackInfo: the title as Items/{id} gives it (its
            // files, and the chapters and trickplay the timeline reads), Mira's extension and Jellyfin's version (both
            // kept per server while Mira runs, ServerFacts).
            let id = item.id, client = client
            let needsFiles = source == nil && item.ownSource?.mediaStreams?.isEmpty != false
            let full: Task<Item?, Never>? = needsFiles || passagesFor != id ? Task { try? await client.item(id) } : nil
            let knownHls = miraHls, readsVersion = !serverRead
            async let hls = Self.extensionHere(client, known: knownHls)
            serverRead = true
            async let version = Self.version(client, wanted: readsVersion)
            if needsFiles, let read = await full?.value, read.id == item.id, let files = read.mediaSources, !files.isEmpty { item.mediaSources = files }
            let fileBitrate = source?.bitrate ?? item.ownSource?.bitrate ?? 0
            if bitrate == nil {
                askedUnder = app?.mobileCap
                bitrate = await app?.bitrate(for: client, fileBitrate: fileBitrate) ?? PlaybackPlan.fullBitrate
            }
            miraHls = await hls
            let serverVersion = await version
            if readsVersion { device.dolbyVision8 = PlaybackProfile.dolbyVision8(server: serverVersion) }
            if !tracksChosen { chooseTracks() }
            if passagesFor != item.id { loadPassages(full) }
            guard attempt == opening, !closed else { return }
            func ask(_ limit: Int) async throws -> PlaybackInfo {
                try await client.playbackInfo(item.id, request: PlaybackRequest(
                    bitrate: limit, stage: stage, startTicks: ticks, audioIndex: audioIndex, subtitleIndex: subtitleIndex,
                    mediaSourceId: source?.id ?? item.ownSource?.id, device: device))
            }
            let limit = bitrate ?? PlaybackPlan.fullBitrate
            var info = try await ask(limit)
            // The title's own file (MediaSource.own), answered first by Jellyfin 12, among the others by 10.9 and 10.10.
            if info.errorCode == nil, let own = MediaSource.own(info.mediaSources, of: item.id), let full = PlaybackPlan.uncappedBitrate(own, stage: stage, bitrate: limit) {
                info = try await ask(full)
            }
            guard attempt == opening, !closed else { return }
            if let code = info.errorCode { throw PlayerError.refused(code) }
            guard let next = MediaSource.own(info.mediaSources, of: item.id) else { throw PlayerError.nothing }
            let previous = playSessionId, previousMethod = playMethod
            source = next
            tracksMoved = false
            playSessionId = info.playSessionId
            if let previous, previous != playSessionId, previousMethod != "DirectPlay" { Task { await client.stopEncoding(previous) } }
            audioIndex = audioIndex ?? next.defaultAudioStreamIndex
            askedAudio = audioIndex
            subtitleIndex = subtitleIndex ?? next.defaultSubtitleStreamIndex ?? -1
            guard let stream = PlaybackPlan.stream(next, itemId: item.id, deviceId: client.device.id, stage: stage, subtitleIndex: subtitleIndex, miraHls: miraHls ?? false),
                  let url = client.signed(stream.path) else { throw PlayerError.nothing }
            // On the way to the server taken now. Through Built-in Tailscale's relay (127.0.0.1), a television would look
            // for the stream at its own address over AirPlay: the iPhone keeps playing it then.
            let address = await Way.shared.map(url)
            guard attempt == opening, !closed else { return }
            player.allowsExternalPlayback = !WayPlan.isLoopback(address)
            playMethod = stream.playMethod
            inband = stream.inband
            lateSubtitles = stream.lateSubtitles
            let how = ["DirectPlay": "file as it is", "DirectStream": "repackaged"][stream.playMethod] ?? "converted (stage \(stage)) at \(limit / 1_000_000) Mb/s"
            Diagnostics.record(item, source: next, server: client.server, how: how + (WayPlan.isLoopback(address) ? " through the built-in Tailscale relay" : ""))
            describeTracks()
            attach(address, startSeconds: seconds)
        } catch is CancellationError {
        } catch JellyfinError.unauthorized {
            // The session ended meanwhile (signed out from Jellyfin's dashboard, password changed, a party's link taken
            // back while its guest watched): said as everywhere else, never as a wrong password.
            // Ended by JellyfinClient (`refused`), unless the token was of an account left since.
            guard attempt == opening, !closed else { return }
            close()
        } catch {
            guard attempt == opening, !closed else { return }
            // Jellyfin out of reach for a moment while a title plays here (Wi-Fi left, Jellyfin restarting), or as the next
            // one opens: waited for, as when a stream stops. What was read of it meanwhile is asked again then.
            if begun, Hiccup.isSilence(error), waitingForServer || unanswered < 3 {
                if !waitingForServer { unanswered += 1 }
                bitrate = nil
                miraHls = nil
                serverRead = false
                passagesFor = nil
                waitForServer(seconds)
                return
            }
            Diagnostics.record(item, source: source ?? item.ownSource, server: client.server, how: "not opened", error: error is PlayerError ? String(describing: error) : String(describing: type(of: error)))
            fail(PlayerError.text(error))
        }
    }

    /// The copy kept on this iPhone: its video, the tracks it has (a conversion carries one audio track), its
    /// subtitles drawn by Mira.
    private func openKept(_ copy: KeptCopy, at ticks: Int64) {
        if let previous = playSessionId, playMethod != "DirectPlay" { Task { await client.stopEncoding(previous) } }
        kept = copy
        source = copy.source ?? copy.item.ownSource
        tracksMoved = false
        playSessionId = nil
        playMethod = "DirectPlay"
        inband = false
        lateSubtitles = false
        if !tracksChosen {
            tracksChosen = true
            if audioIndex == nil, subtitleIndex == nil, let preferences = app?.preferences,
               let file = copy.source ?? copy.item.ownSource, file.mediaStreams?.isEmpty == false {
                let chosen = TrackChoice.choose(file, memory: preferences.tracks(for: item.seriesId), audioOrder: preferences.audioOrder, subtitleOrder: preferences.subtitleOrder)
                audioIndex = chosen.audio
                subtitleIndex = chosen.subtitle
            }
        }
        if copy.kind == .converted { audioIndex = copy.audioIndex ?? audioIndex }
        audioIndex = audioIndex ?? source?.defaultAudioStreamIndex
        // Only the subtitles kept with it.
        if let index = subtitleIndex, index >= 0, !copy.subtitles.contains(where: { $0.index == index }) { subtitleIndex = -1 }
        subtitleIndex = subtitleIndex ?? -1
        if passagesFor != item.id { loadPassages() }
        player.allowsExternalPlayback = true
        Diagnostics.record(item, source: source, server: client.server, how: copy.kind == .converted ? "kept on this iPhone (converted)" : "kept on this iPhone")
        describeTracks()
        attach(app?.keeper.videoURL(copy) ?? URL.temporaryDirectory, startSeconds: Double(ticks) / Double(ItemText.ticksPerSecond))
    }

    /// The stream of a title still coming, from what has arrived. Which tracks it has is in the first answer: the ones to
    /// start with are chosen then, and asked again when the stream made doesn't have them (another audio track, a picture
    /// subtitle to draw into the video).
    private func openLive(_ live: LiveWatch, at seconds: Double) async {
        let attempt = opening
        // Never past what has arrived; and told to the extension, which starts converting there.
        let asked = seconds
        let seconds = LivePlay.jump(seconds, live.state, duration: duration).to
        liveOpening = true
        defer { if attempt == opening { liveOpening = false } }
        do {
            if bitrate == nil {
                askedUnder = app?.mobileCap
                bitrate = await app?.bitrate(for: client, fileBitrate: source?.bitrate ?? LivePlay.bitrate(live.size, live.play)) ?? PlaybackPlan.fullBitrate
            }
            guard var opened = try await liveSource(live, attempt, at: seconds) else { return await openLanded(live, attempt, at: asked) }
            if !tracksChosen {
                tracksChosen = true
                if let preferences = app?.preferences {
                    let chosen = TrackChoice.choose(opened.source, memory: preferences.tracks(for: nil), audioOrder: preferences.audioOrder, subtitleOrder: preferences.subtitleOrder)
                    audioIndex = chosen.audio
                    subtitleIndex = chosen.subtitle
                }
                let drawn = opened.source.subtitles.contains { $0.index == subtitleIndex && $0.isTextSubtitleStream != true }
                if drawn || audioIndex.map({ $0 != opened.source.defaultAudioStreamIndex }) == true {
                    guard let again = try await liveSource(live, attempt, at: seconds) else { return await openLanded(live, attempt, at: asked) }
                    opened = again
                }
            }
            let next = opened.source
            source = next
            audioIndex = audioIndex ?? next.defaultAudioStreamIndex
            subtitleIndex = subtitleIndex ?? -1
            guard let path = next.transcodingUrl, let url = client.signed(LivePlay.address(path, next)) else { throw PlayerError.nothing }
            let address = await Way.shared.map(url)
            guard attempt == opening, !closed else { return }
            player.allowsExternalPlayback = !WayPlan.isLoopback(address)
            playMethod = next.supportsDirectStream == true ? "DirectStream" : "Transcode"
            inband = !next.textSubtitles.isEmpty && !next.subtitles.contains { $0.index == subtitleIndex && $0.isTextSubtitleStream != true }
            if passagesFor != item.id {
                passagesFor = item.id
                showChapters([], opened.chapters, total: next.runTimeTicks)
            }
            let how = next.supportsDirectStream == true ? "still downloading, repackaged by Mira's extension" : "still downloading, converted by Mira's extension (stage \(stage)) at \((bitrate ?? 0) / 1_000_000) Mb/s"
            Diagnostics.record(item, source: next, server: client.server, how: how)
            describeTracks()
            attach(address, startSeconds: seconds)
        } catch is CancellationError {
        } catch JellyfinError.unauthorized {
            guard attempt == opening, !closed else { return }
            close()
        } catch {
            guard attempt == opening, !closed else { return }
            Diagnostics.record(item, source: source, server: client.server, how: "still downloading, not opened", error: String(describing: type(of: error)))
            switch error {
            case PlayerError.nothing: fail(LivePlay.refused(422))
            case JellyfinError.http(let status): fail(LivePlay.refused(status))
            case JellyfinError.unreachable, JellyfinError.timeout, JellyfinError.tailscale: waitForServer(seconds)
            default: fail(PlayerError.text(error))
            }
        }
    }

    /// Its download ended while this iPhone slept: the title goes on from the library, at the same second; not shown there
    /// yet, that is said.
    private func openLanded(_ live: LiveWatch, _ attempt: Int, at seconds: Double) async {
        guard live.landed, attempt == opening, !closed else { return }
        let title = await app?.arriving.title(live)
        guard attempt == opening, !closed else { return }
        guard let title else { return fail(LivePlay.said(LivePlay.downloaded())) }
        app?.start(title, at: Int64(seconds * Double(ItemText.ticksPerSecond)))
    }

    /// One stream asked of the extension; waited for while the start of the film isn't there, or while the server PC is asked
    /// for it again (LiveWatch). The one before is let go. Nil when this opening is no longer the one wanted, or when its
    /// download has ended (openLanded).
    private func liveSource(_ live: LiveWatch, _ attempt: Int, at seconds: Double) async throws -> LiveSource? {
        while true {
            guard attempt == opening, !closed, !live.landed else { return nil }
            if let failure = live.failure {
                fail(LivePlay.said(failure))
                return nil
            }
            guard let id = live.id else { return nil }
            do {
                let made = try await client.liveStream(id, LiveRequest(device: device, bitrate: bitrate ?? PlaybackPlan.fullBitrate, stage: stage, audioIndex: audioIndex, subtitleIndex: subtitleIndex, from: seconds))
                let before = liveStream
                liveStream = made.source.id.map { (id, $0) }
                if let before { Task { await client.liveStreamEnd(before.live, before.id) } }
                guard attempt == opening, !closed else {
                    // Closed meanwhile: `close` let go of the one before only.
                    if closed { endLiveStream() }
                    return nil
                }
                return made
            } catch JellyfinError.http(let status) where status == 409 || status == 404 && live.state?.phase != .done {
                try await Task.sleep(for: .seconds(1))
            }
        }
    }

    private func endLiveStream() {
        guard let stream = liveStream else { return }
        liveStream = nil
        let client = client
        Task { await client.liveStreamEnd(stream.live, stream.id) }
    }

    /// Twice a second, for a title still coming: how far it plays, on the bar; a player stopped at the end of what has arrived
    /// waits for the download, not for the server, and goes on by itself. True while it does.
    private func watchArrival() -> Bool {
        guard let live else { return false }
        let edge = LivePlay.edge(live.state, duration: duration), at = resumeSeconds, now = Date()
        model.set(\.arrived, edge)
        let gone = player.currentItem == nil || player.currentItem?.status == .failed
        let waits = !liveOpening && (gone || pendingStart != nil || player.timeControlStatus == .waitingToPlayAtSpecifiedRate)
        // Once there, it is until it plays on: what comes meanwhile moves the end of what has arrived away from it.
        atEdge = waits && (atEdge || starved || edge.map { at >= $0 - LivePlay.near } == true)
        if player.timeControlStatus == .playing { starved = false } else if atEdge, !gone, pendingStart == nil { starved = true }
        guard atEdge else {
            edgeSince = nil
            // Paused there: Apple's player had its time once what comes next is there, and Play does not give it more.
            let there = edge.map { at > $0 - LivePlay.again } != true
            arrivedSince = starved && there ? arrivedSince ?? now : nil
            if let until = notHereUntil, until > now { return false }
            notHereUntil = nil
            model.set(\.note, nil)
            return false
        }
        if player.currentItem?.status == .failed { letGo(at) }
        // Paused while it waits: its stream opens again paused.
        let paused = isPaused
        if let edge, at > edge - LivePlay.again {
            look = StallWatch()
            arrivedSince = nil
            let since = edgeSince ?? now
            edgeSince = since
            if live.landed {
                atEdge = false
                player.replaceCurrentItem(with: nil)
                reopen(at, paused: paused)
            } else if let failure = live.failure {
                fail(LivePlay.said(failure))
            } else if now.timeIntervalSince(since) > 1.5 {
                model.set(\.note, LivePlay.holding(live.state, LivePlay.wait(until: at + LivePlay.again, live.state, duration: duration)))
            }
            return true
        }
        edgeSince = nil
        model.set(\.note, nil)
        // There now: Apple's player goes on by itself when it still waits for its segment, else its stream opens again. One
        // not started yet has the time any stream has to start (StallWatch).
        if !gone, pendingStart != nil { atEdge = false; return false }
        let since = arrivedSince ?? now
        arrivedSince = since
        guard gone || now.timeIntervalSince(since) > LivePlay.patience else { return true }
        atEdge = false
        arrivedSince = nil
        player.replaceCurrentItem(with: nil)
        reopen(at, paused: paused)
        return true
    }

    /// The stream ended or failed where what has arrived ends: opened again once more of it is there (watchArrival).
    private func cutAtEdge() -> Bool {
        guard let live, let edge = LivePlay.edge(live.state, duration: duration) else { return false }
        let at = resumeSeconds
        guard at >= edge - LivePlay.near else { return false }
        letGo(at)
        atEdge = true
        return true
    }

    /// The stream let go, the place kept, and whether it was paused there.
    private func letGo(_ at: Double) {
        pendingPaused = wasHeld
        pendingStart = nil
        reopening = at
        player.replaceCurrentItem(with: nil)
    }

    /// Stopped where what has arrived ends, paused there or not: its stream let go (`letGo`), or Apple's player waiting for
    /// the next segment (`starved`). Nothing plays until more of it is there, or its stream opens again at a jump back.
    private var waitsForArrival: Bool {
        guard live != nil, !liveOpening else { return false }
        return reopening != nil ? atEdge : starved && pendingStart == nil
    }

    /// Where a jump goes: there, or as far as the title has come, which is then said over the picture.
    private func reachable(_ seconds: Double) -> Double {
        guard let live else { return seconds }
        let jump = LivePlay.jump(seconds, live.state, duration: duration)
        if jump.short {
            notHereUntil = Date().addingTimeInterval(4)
            model.set(\.note, LivePlay.notHere(jump.wait))
            UIAccessibility.post(notification: .announcement, argument: LivePlay.notHere(jump.wait))
        }
        return jump.to
    }

    /// Mira's extension on the server, unless already known for this title.
    nonisolated private static func extensionHere(_ client: JellyfinClient, known: Bool?) async -> Bool {
        if let known { return known }
        return await client.hasMiraExtension()
    }

    /// Jellyfin's version, when it is still to read (`device.dolbyVision8`).
    nonisolated private static func version(_ client: JellyfinClient, wanted: Bool) async -> String? {
        guard wanted else { return nil }
        return await client.serverVersion()
    }

    /// Nothing chosen on the title's page: the series' last tracks, else the languages of Settings (TrackChoice, as
    /// Mira web), from the file's tracks.
    private func chooseTracks() {
        guard audioIndex == nil, subtitleIndex == nil else {
            tracksChosen = true
            return
        }
        guard let preferences = app?.preferences, let file = item.ownSource, file.mediaStreams?.isEmpty == false else { return }
        tracksChosen = true
        let chosen = TrackChoice.choose(file, memory: preferences.tracks(for: item.seriesId), audioOrder: preferences.audioOrder, subtitleOrder: preferences.subtitleOrder)
        audioIndex = chosen.audio
        subtitleIndex = chosen.subtitle
    }

    /// The tracks of the title that follows in this player (TrackChoice.following); chosen when it opens while its file is
    /// not known.
    private func chooseTracks(_ next: Item, _ file: MediaSource?, goesOn: Bool) {
        let preferences = app?.preferences
        let chosen = TrackChoice.following(file, goesOn: goesOn, playing: source, audio: audioIndex, subtitle: subtitleIndex,
                                           memory: preferences?.tracks(for: next.seriesId), audioOrder: preferences?.audioOrder ?? "",
                                           subtitleOrder: preferences?.subtitleOrder ?? "")
        audioIndex = chosen.audio
        subtitleIndex = chosen.subtitle
        tracksChosen = goesOn || chosen.subtitle != nil
        if !goesOn { tracksTouched = false }
    }

    private func attach(_ url: URL, startSeconds: Double) {
        for observer in observers { NotificationCenter.default.removeObserver(observer) }
        observers = []
        let next = AVPlayerItem(url: url)
        next.nowPlayingInfo = nowPlayingInfo()
        // The frames, for « Capture the picture »: read only when asked.
        let output = AVPlayerItemVideoOutput(pixelBufferAttributes: [kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA])
        next.add(output)
        frames = output
        captured = nil
        // Ready (or refused) told at once, from AVFoundation's thread to the main one: the tick then needs not to see it.
        let watched = ObjectIdentifier(next)
        statusWatch = next.observe(\.status, options: [.new]) { @Sendable [weak self] _, _ in
            Task { @MainActor in self?.statusChanged(watched) }
        }
        player.replaceCurrentItem(with: next)
        // The subtitles drawn for the stream before are not this one's (a picture subtitle now drawn into the video by
        // Jellyfin, another stream): drawn again once it is ready, if they are to be (chooseSubtitles, showKept).
        model.drawnSubtitles = nil
        pendingStart = startSeconds
        starved = false
        model.lights.attach()
        reopening = nil
        landing = nil
        look = StallWatch()
        let center = NotificationCenter.default
        observers.append(center.addObserver(forName: AVPlayerItem.didPlayToEndTimeNotification, object: next, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.ended() }
        })
        observers.append(center.addObserver(forName: AVPlayerItem.failedToPlayToEndTimeNotification, object: next, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.streamFailed() }
        })
        observers.append(center.addObserver(forName: AVPlayerItem.timeJumpedNotification, object: next, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.jumped() }
        })
        loadArtwork()
    }

    /// Twice a second: the stream ready (start it where it should), refused (the cascade), paused or played (told to
    /// Jellyfin at once), and every 10 s where it is.
    private func tick() {
        refresh()
        guard !closed, !askingServer, !waitingForServer else { return }
        let arriving = watchArrival()
        guard !closed, let current = player.currentItem else { return }
        // A copy on this iPhone never waits for the network.
        if kept == nil, !arriving { watchStream() }
        switch current.status {
        case .failed:
            streamFailed()
            return
        case .readyToPlay:
            startWhenReady()
        default:
            return
        }
        // The sleep timer's minutes are over: a pause, once.
        if app?.sleepOver(Date()) == true { player.pause() }
        watchPassages()
        if inGroup { watchGroupStall(); watchGroupDrift() } else if groupAnchor != nil { endGroupCatchup() }
        model.set(\.groupLine, groupLine())
        let paused = player.timeControlStatus == .paused
        // Nothing said for as long (the app put to sleep on its pause): Jellyfin ends its conversion after 60 s and would
        // start it again from the numbers its address had, another track's since (another language). Opened again instead.
        if playMethod != "DirectPlay", askedAudio != audioIndex, Date().timeIntervalSince(lastReport) >= 45 {
            openAgain()
            return
        }
        if paused != wasPaused || Date().timeIntervalSince(lastReport) >= 10 {
            wasPaused = paused
            Task { await report(.progress) }
        }
    }

    /// The item `watched` changed status: ready, it starts now; the tick does the rest (a refusal, the stalls).
    private func statusChanged(_ watched: ObjectIdentifier) {
        guard let current = player.currentItem, ObjectIdentifier(current) == watched, current.status == .readyToPlay else { return }
        startWhenReady()
        refresh()
    }

    /// The stream ready: started where it should, once (paused there in a group, which plays when Jellyfin says), its
    /// subtitles chosen, and Jellyfin told it started. The seek stays after readyToPlay: Apple's documentation does not
    /// say a seek before it holds, and a seek right after replaceCurrentItem froze streams on iOS 18.4.
    private func startWhenReady() {
        guard !closed, !askingServer, !waitingForServer, player.currentItem?.status == .readyToPlay, let start = pendingStart else { return }
        pendingStart = nil
        if inGroup {
            // In a group: there, paused, and ready; Jellyfin says when everyone plays.
            quiet(3)
            seekQuietly(start)
        } else {
            if start > 0 { land(start) }
            if pendingPaused { player.pause() } else { player.play() }
            wasPaused = pendingPaused
        }
        pendingPaused = false
        begun = true
        unanswered = 0
        if kept != nil { Task { await showKept() } } else if inband { Task { await chooseSubtitles() } }
        if !started {
            started = true
            Task { await report(.start) }
        }
    }

    /// What the controls show: where the title is, what came already, playing or not, loading, AirPlay.
    private func refresh() {
        guard !closed else { return }
        let now = playhead
        if !model.scrubbing { model.set(\.time, pendingStart ?? reopening ?? (now.isFinite ? max(0, now) : 0)) }
        model.set(\.duration, duration)
        if let range = player.currentItem?.loadedTimeRanges.last?.timeRangeValue {
            let end = range.end.seconds
            model.set(\.buffered, end.isFinite ? end : 0)
        }
        let status = player.timeControlStatus
        let playing = betweenStreams || askingServer ? !pendingPaused : status != .paused
        if playing != model.playing {
            model.playing = playing
            if playing { model.scheduleHide() } else { model.touched() }
        }
        let ready = player.currentItem?.status == .readyToPlay && pendingStart == nil
        let reason = player.reasonForWaitingToPlay
        let stalled = status == .waitingToPlayAtSpecifiedRate && (reason == .toMinimizeStalls || reason == .evaluatingBufferingRate)
        model.set(\.loading, !waitingForServer && (!ready || stalled))
        raiseLights(ready: ready)
        let television = AVAudioSession.sharedInstance().currentRoute.outputs.first { $0.portType == .airPlay }?.portName
        if player.isExternalPlaybackActive != wasExternal {
            wasExternal = player.isExternalPlaybackActive
            if drawsInband { Task { await chooseSubtitles() } }
        }
        model.set(\.externalName, player.isExternalPlaybackActive ? television ?? String(localized: "AirPlay") : nil)
        let sleep = app?.sleep
        model.set(\.sleep, sleep?.status(Date()))
        model.set(\.sleepChoice, sleep?.chosen ?? -1)
        model.set(\.inGroup, inGroup)
        model.set(\.groupName, together?.group?.groupName)
        model.set(\.quality, app?.preferences.quality ?? "auto")
        model.set(\.waitingForServer, waitingForServer)
    }

    /// Text subtitles in the HLS stream: the one chosen shown, or none.
    private func chooseSubtitles() async {
        if kept != nil {
            await showKeptSubtitles()
            return
        }
        guard let current = player.currentItem else { return }
        let asset = current.asset
        let group = try? await asset.loadMediaSelectionGroup(for: .legible)
        // A stream without subtitles: only a file that came since, which Mira draws.
        guard let source, group != nil || tracksMoved, player.currentItem === current else { return }
        func appleOff() {
            if let group, group.allowsEmptySelection { current.select(nil, in: group) }
        }
        guard let index = subtitleIndex, index >= 0, let stream = source.subtitles.first(where: { $0.index == index }) else {
            appleOff()
            model.drawnSubtitles = nil
            return
        }
        // Shifted, or late in the stream (Jellyfin's own playlists on fMP4: 10 s late in Apple's player): Mira draws them
        // itself, from the whole track, Apple's off at once (late or unshifted while the track loads). Not in Picture in
        // Picture nor on an AirPlay television, which only show Apple's.
        if stream.isTextSubtitleStream == true, drawsOwnSubtitles {
            appleOff()
            let asked = numbering
            let cues = await loadCues(index)
            guard asked == numbering else { return }
            if let cues, player.currentItem === current, subtitleIndex == index, drawsOwnSubtitles {
                model.drawnSubtitles = cues
                return
            }
        }
        guard player.currentItem === current, subtitleIndex == index else { return }
        model.drawnSubtitles = nil
        // Under other numbers in this stream, or not in it: Apple's would be another track's (Picture in Picture shows none
        // until the title is back in Mira; `onlyApple` where the stream can be opened again).
        guard !tracksMoved, let group else { return }
        let name = TrackNames.menuNames(source)[index]
        let language = TrackNames.language(stream.language)
        let option = group.options.first { $0.displayName == name }
            ?? group.options.first { language != nil && $0.displayName == language }
            ?? group.options.first { $0.extendedLanguageTag?.lowercased().hasPrefix(String((stream.language ?? "-").prefix(2)).lowercased()) == true }
        if let option { current.select(option, in: group) }
    }

    /// Mira draws the stream's text subtitle now (PlaybackPlan.drawsSubtitles): shifted, or late, and on this screen.
    private var drawsOwnSubtitles: Bool {
        PlaybackPlan.drawsSubtitles(delay: subtitlesShifted ? 1 : 0, late: lateSubtitles || tracksMoved, pictureInPicture: inPictureInPicture, external: player.isExternalPlaybackActive)
    }

    /// Only Apple's subtitles show there, and this stream has them no more: opened again for the one chosen.
    private var onlyApple: Bool { tracksMoved && (inPictureInPicture || player.isExternalPlaybackActive) }

    /// The stream's subtitles are Mira's own while on this screen: Picture in Picture and AirPlay switch them to Apple's.
    private var drawsInband: Bool { inband && (subtitlesShifted || lateSubtitles) || tracksMoved }

    /// Moved or stretched from where the file has them: Mira draws them.
    private var subtitlesShifted: Bool { subtitleDelay != 0 || subtitleSpeed != 1 }

    /// The whole text subtitle, as WebVTT from Jellyfin, read once per track; nil when Jellyfin does not give it.
    private func loadCues(_ index: Int) async -> SubtitleCues? {
        guard let sourceId = source?.id else { return nil }
        let key = "\(item.id)/\(sourceId)/\(index)"
        if let drawn, drawn.key == key { return drawn.cues }
        // Read out of the video by Jellyfin the first time: as long as it takes to read the whole file (minutes for tens of
        // GB). Jellyfin goes on when a request gives up: asked again, as long as it is the one chosen.
        let asked = numbering
        var data: Data?
        for _ in 0..<5 where data == nil {
            do { data = try await client.send("GET", "Videos/\(item.id)/\(sourceId)/Subtitles/\(index)/0/Stream.vtt", timeout: 180) }
            catch JellyfinError.timeout { guard subtitleIndex == index, asked == numbering, !closed else { return nil } }
            catch { return nil }
        }
        guard let data, asked == numbering, let text = String(data: data, encoding: .utf8) else { return nil }
        let cues = SubtitleCues(webVTT: text)
        guard !cues.cues.isEmpty else { return nil }
        drawn = (key, cues)
        return cues
    }

    /// The subtitles chosen can be shifted: text ones, in the stream (Mira can read them whole), or kept here.
    private func updateShiftable() {
        // Of a title still coming, only the subtitles in its stream: no track is whole before the file is.
        if live != nil { return }
        if let kept {
            model.canShiftSubtitles = kept.subtitles.contains { $0.index == subtitleIndex }
            offerSync()
            return
        }
        let chosen = source?.subtitles.first { $0.index == subtitleIndex }
        model.canShiftSubtitles = (inband || tracksMoved) && chosen?.isTextSubtitleStream == true
        offerSync()
    }

    /// « Sync automatically » under « Subtitle delay »: subtitles Mira can shift, on a server with Mira's extension
    /// (a party's guest never: its gateway lets no such request through).
    private func offerSync() {
        guard model.canShiftSubtitles, !SyncRules.isGuestServer(client.server) else { model.canSyncSubtitles = false; return }
        if let extensionThere { model.canSyncSubtitles = extensionThere; return }
        model.canSyncSubtitles = false
        let client = client
        Task { [weak self] in
            let there = await ServerFacts.shared.miraExtension(client)
            guard let self, !self.closed else { return }
            if let there { self.extensionThere = there }
            self.model.canSyncSubtitles = there == true && self.model.canShiftSubtitles
        }
    }

    /// A copy kept here, ready: its audio track chosen among the file's, Mira's subtitles.
    private func showKept() async {
        guard let kept, let current = player.currentItem else { return }
        if kept.kind == .file, let group = try? await current.asset.loadMediaSelectionGroup(for: .audible), player.currentItem === current,
           let source, let index = audioIndex, let position = source.audio.firstIndex(where: { $0.index == index }) {
            let stream = source.audio[position]
            let language = String((stream.language ?? "").prefix(2)).lowercased()
            let options = group.options
            // The file's audio tracks in their order, else by language.
            let option = options.count == source.audio.count ? options[position]
                : options.first { !language.isEmpty && $0.extendedLanguageTag?.lowercased().hasPrefix(language) == true }
            if let option { current.select(option, in: group) }
        }
        await showKeptSubtitles()
    }

    /// The subtitle chosen, read from this iPhone and drawn by Mira (the video carries none of its own); Apple's off.
    private func showKeptSubtitles() async {
        guard let kept, let current = player.currentItem else { return }
        if let group = try? await current.asset.loadMediaSelectionGroup(for: .legible), group.allowsEmptySelection, player.currentItem === current {
            current.select(nil, in: group)
        }
        guard let index = subtitleIndex, let subtitle = kept.subtitles.first(where: { $0.index == index }), let keeper = app?.keeper else {
            model.drawnSubtitles = nil
            return
        }
        let key = "kept/\(kept.id)/\(index)"
        if let drawn, drawn.key == key {
            model.drawnSubtitles = drawn.cues
            return
        }
        let file = keeper.subtitleURL(kept, subtitle)
        let text = await Task.detached(priority: .userInitiated) { try? String(contentsOf: file, encoding: .utf8) }.value
        guard let text, subtitleIndex == index, self.kept?.id == kept.id else { return }
        let cues = SubtitleCues(webVTT: text)
        drawn = (key, cues)
        model.drawnSubtitles = cues.cues.isEmpty ? nil : cues
    }

    // MARK: What the controls say

    /// The title, its line under it, and what the menus offer of it.
    private func describe() {
        model.title = heading.title
        model.subtitle = heading.subtitle
        model.isEpisode = playingTitle.isEpisode
        model.hasNext = false
        model.chapters = []
        model.barPassages = []
        model.passage = nil
        model.nextCountdown = nil
    }

    private func describeTracks() {
        guard let source else { return }
        var audio = source.audio, subtitles = source.subtitles
        if let kept {
            // What the copy has: a conversion one audio track, and the subtitles kept with it.
            if kept.kind == .converted, let index = audioIndex { audio = audio.filter { $0.index == index } }
            subtitles = subtitles.filter { stream in kept.subtitles.contains { $0.index == stream.index } }
        }
        let audioNames = TrackNames.names(audio), subtitleNames = TrackNames.names(subtitles)
        model.audio = audio.map { PlayerTrack(index: $0.index, name: audioNames[$0.index] ?? "") }
        model.subtitles = subtitles.map { PlayerTrack(index: $0.index, name: subtitleNames[$0.index] ?? "", isText: $0.isTextSubtitleStream == true) }
        model.audioIndex = audioIndex
        model.subtitleIndex = subtitleIndex ?? -1
        updateShiftable()
        if live == nil { loadSeasonSync() }
        if kept != nil {
            model.qualityNow = String(localized: "On this iPhone")
            return
        }
        switch playMethod {
        case "DirectPlay": model.qualityNow = String(localized: "Original file")
        case "DirectStream": model.qualityNow = String(localized: "Original quality")
        default:
            let rate = (Double(bitrate ?? PlaybackPlan.fullBitrate) / 1_000_000).formatted(.number.precision(.fractionLength(0...1)))
            model.qualityNow = if let askedUnder, bitrate == askedUnder {
                String(localized: "Mobile data · \(rate) Mb/s")
            } else if bitrate.map({ $0 < PlaybackPlan.fullBitrate }) == true {
                String(localized: "Converted · \(rate) Mb/s")
            } else {
                String(localized: "Converted")
            }
        }
    }

    // MARK: Failures

    /// The player refused the stream. The server silent: Mira waits for it, then opens the stream again where it was;
    /// the connection cut while it answers: opened again, once; otherwise asked again with more of it converted, from
    /// where it was, and after everything converted, « Can't play ».
    private func streamFailed() {
        guard !closed, !askingServer, let current = player.currentItem else { return }
        if kept != nil {
            // The copy does not play (cut, or a file AVPlayer refuses): Jellyfin's stream instead, from there.
            Diagnostics.record(item, source: source, server: client.server, how: "kept on this iPhone", error: current.error.map { String(describing: type(of: $0)) } ?? "refused")
            let at = resumeSeconds
            kept = nil
            keptRefused = true
            letGo(at)
            reopen(at, paused: pendingPaused)
            return
        }
        if cutAtEdge() { return }
        let error = current.error
        // A title still coming is asked again as it was first: its stream may only have waited too long.
        let cut = Self.cut(error) || live != nil
        let refused = error.map { String(localized: "The player refused this video, even fully converted by Jellyfin. (\($0.localizedDescription))") }
            ?? String(localized: "The player refused this video, even fully converted by Jellyfin.")
        let at = resumeSeconds
        // The place kept while the server is asked: closed meanwhile, Jellyfin would be told 0:00.
        letGo(at)
        if let live, let stream = liveStream, stream.live != live.id {
            // The server PC has it under another number since: its stream is of the one before.
            reopen(at, paused: pendingPaused)
            return
        }
        let attempt = opening
        askingServer = true
        Task {
            let up = await client.ping()
            askingServer = false
            guard attempt == opening, !closed else { return }
            if !up {
                waitForServer(at)
                return
            }
            if cut, reopenedAt == nil {
                reopenedAt = at
                reopen(at, paused: pendingPaused)
                return
            }
            guard let next = PlaybackPlan.nextStage(stage) else {
                fail(refused)
                return
            }
            stage = next
            reopen(at, paused: pendingPaused)
        }
    }

    /// An error of the way to the server, not of the video.
    private static func cut(_ error: Error?) -> Bool {
        guard let error else { return false }
        let list: [URLError.Code] = [.networkConnectionLost, .notConnectedToInternet, .timedOut, .cannotConnectToHost, .cannotFindHost, .dnsLookupFailed, .resourceUnavailable]
        let codes = Set(list.map(\.rawValue))
        let outer = error as NSError
        var chain: [NSError] = [outer]
        if let underlying = outer.userInfo[NSUnderlyingErrorKey] as? NSError { chain.append(underlying) }
        return chain.contains { $0.domain == NSURLErrorDomain && codes.contains($0.code) }
    }

    /// Where the title is, in seconds: where it was asked to start while it opens.
    private var resumeSeconds: Double {
        let now = playhead
        return pendingStart ?? reopening ?? max(0, now.isFinite ? now : 0)
    }

    /// No stream to pause or play: one opens, or the server is waited for. `pendingPaused` says then whether it stays paused.
    private var betweenStreams: Bool { pendingStart != nil || reopening != nil || waitingForServer }

    /// Paused by whoever watches: its stream opening, or the server waited for, whether it stays so then.
    private var isPaused: Bool { betweenStreams || askingServer ? pendingPaused : player.timeControlStatus == .paused }

    /// The same for a stream that just fell: how it was at the last tick, whatever the player's own rate becomes with it.
    private var wasHeld: Bool { betweenStreams ? pendingPaused : wasPaused }

    private func reopen(_ at: Double, paused: Bool = false) {
        // In a group: it waits for this iPhone, then everyone goes on together.
        if let together, together.group != nil {
            readyPending = true
            readyPlaying = true
            together.buffering(at, playing: true)
        }
        pendingPaused = paused && !inGroup
        // Where it was, until the new stream is there: what Jellyfin hears meanwhile (a stop if it fails to open) is that
        // place, never the 0 of a player emptied (GPT-I05: the resume point was lost).
        reopening = at
        Task { await open(at: Int64(at * Double(ItemText.ticksPerSecond))) }
    }

    // MARK: Stalls

    /// Twice a second (stream.js stallWatch): a stream that should play and stays still is stuck.
    private func watchStream() {
        let now = player.currentTime().seconds
        let at = now.isFinite ? now : -1
        let playing = player.timeControlStatus == .playing
        // Played on well past where it was opened again: the next stall is a first one.
        if let reopenedAt, playing, at > reopenedAt + StallWatch.forgiven { self.reopenedAt = nil }
        let expecting = pendingStart != nil || player.timeControlStatus != .paused
        // A jump (the timeline, ±10 s) starts the clock again: a conversion takes a while to start from there.
        let jumped = look.at >= 0 && at >= 0 && abs(at - look.at) > 3
        look = look.next(now: Date(), at: at, expecting: expecting, ready: playing, seeking: jumped)
        if look.stuck { stuck() }
    }

    /// A stall, the server asked: silent, Mira waits for it; answering, the stream is opened again where the title is,
    /// once; stuck again before it played on, « Can't play » (stream.js stallStep).
    private func stuck() {
        let attempt = opening, at = resumeSeconds, wasReopened = reopenedAt != nil
        look = StallWatch()
        // It should play, or it would not be stuck; paused while the server is asked, it opens again paused.
        if !betweenStreams { pendingPaused = false }
        askingServer = true
        Task {
            let up = await client.ping()
            askingServer = false
            guard attempt == opening, !closed else { return }
            switch StallWatch.step(up: up, reopened: wasReopened) {
            case .wait:
                // Not the person's pause: never the group's.
                quietPause()
                waitForServer(at)
            case .reopen:
                reopenedAt = at
                player.replaceCurrentItem(with: nil)
                reopen(at, paused: pendingPaused)
            case .fail:
                fail(String(localized: "Jellyfin answers, but the video no longer reaches this iPhone. Try again, or choose a lower quality if the connection is slow."))
            }
        }
    }

    /// The server is silent: said over the video, asked every 3 s, and the stream opened again where it was once it
    /// answers. Closing the player stops waiting.
    private func waitForServer(_ at: Double) {
        guard !waitingForServer else { return }
        waitingForServer = true
        model.waitingForServer = true
        model.scheduleHide()
        reopening = at
        waits += 1
        let mine = waits
        UIAccessibility.post(notification: .announcement, argument: String(localized: "Connection to the server lost. Playback resumes as soon as it answers."))
        Task { [weak self] in
            while true {
                try? await Task.sleep(for: .seconds(3))
                guard let self, self.waitsStill(mine) else { return }
                if await self.client.ping() { break }
            }
            guard let self, self.waitsStill(mine) else { return }
            let at = self.resumeSeconds
            self.endWait()
            self.player.replaceCurrentItem(with: nil)
            self.reopen(at, paused: self.pendingPaused)
        }
    }

    private func waitsStill(_ wait: Int) -> Bool { !closed && !stopped && waitingForServer && waits == wait }

    /// The server answers, or another title opens in this player.
    private func endWait() {
        guard waitingForServer else { return }
        waitingForServer = false
        model.waitingForServer = false
        model.scheduleHide()
    }

    /// Closes the player, then says why over the page it was started from.
    private func fail(_ message: String) {
        failure = message
        close()
    }

    // MARK: The end of a title

    /// Played to the end: watched; an episode goes on to the next one.
    private func ended() {
        // Played on once over, « Are you still watching? » asked: that is the answer (Picture in Picture's button).
        if waitingNext != nil { keepWatching() }
        guard !closed, !stopped, !askingServer, !waitingForServer else { return }
        let total = item.runTimeTicks ?? source?.runTimeTicks ?? position
        // Ended well before its end: the stream was cut, never watched nor followed by the next episode.
        if kept == nil, StallWatch.cut(position: position, total: total) {
            if !cutAtEdge() { stuck() }
            return
        }
        stopped = true
        if live != nil {
            close()
            return
        }
        let finished = state(position: max(total, position))
        // A title in several files: its next part at once, in the same player (« End of the episode » waits for its
        // last part, « Are you still watching? » never asks between two).
        let part = playingParts?.after(item.id)
        Task {
            await tell(.stop, finished)
            if playMethod != "DirectPlay", let id = playSessionId { await client.stopEncoding(id) }
            if let part {
                await switchTo(part, startedByItself: nil)
            } else {
                await nextEpisode()
            }
        }
    }

    /// `asked`: by the Next episode button, whatever Settings say; `automatic`: by the countdown all the same.
    private func nextEpisode(asked: Bool = false, automatic: Bool = false) async {
        let byItself = !asked || automatic
        // « End of the episode » on the sleep timer: this one was the last.
        if app?.sleep.atEnd == true && !asked {
            close()
            return
        }
        // « Cancel » on the countdown: this one was the last too, as on Windows and the Mac.
        if stays && !asked {
            close()
            return
        }
        // « Next episode automatically » off: the episode ends there (the group's choice in a group). A part of an
        // episode in several files: the episode after its title.
        let title = playingTitle
        var found = nextItem
        // No way to Jellyfin: the next episode kept here.
        if found == nil, title.isEpisode, app?.way == nil { found = app?.keeper.next(after: title)?.item }
        if found == nil, title.isEpisode { found = try? await client.episode(after: title) }
        if found == nil, title.isEpisode { found = app?.keeper.next(after: title)?.item }
        guard title.isEpisode, asked || app?.preferences.autoNext != false || inGroup, let next = found, !closed else {
            close()
            return
        }
        // In a group, every device reaches the end: the next one is put on for the group once, and comes back here.
        if let together, together.group != nil {
            // Someone pressed Cancel on the countdown (Windows, Mac): the group stays on this episode, which ends here.
            if !asked, together.stays {
                close()
                return
            }
            if together.queue?.itemId == item.id { await together.start(next.id, startTicks: 0) }
            return
        }
        // « Are you still watching? »: three episodes in a row with nothing touched, the next one waits for an answer.
        if byItself, asksStillWatching {
            askStillWatching(next)
            return
        }
        // The next episode in several files: its parts one after the other too.
        var nextParts: MovieParts?
        if MovieParts.has(next) { nextParts = await partsOf(next) }
        guard !closed else { return }
        parts = nextParts
        await switchTo(next, startedByItself: byItself)
    }

    /// Another title in the same player, from its start: the next episode, with its own tracks, or the next part of
    /// a title in several files (`startedByItself` nil: the same title goes on for « Are you still watching? »).
    private func switchTo(_ next: Item, startedByItself byItself: Bool?) async {
        let keptNext = app?.keeper.playable(next.id)
        let file: MediaSource?
        if let keptNext {
            file = keptNext.source ?? keptNext.item.ownSource
        } else {
            let fetched = try? await client.item(next.id)
            file = fetched?.ownSource ?? next.ownSource
        }
        guard !closed else { return }
        chooseTracks(next, file, goesOn: byItself == nil)
        item = keptNext?.item ?? next
        newTitle(at: 0)
        reopenedAt = nil
        source = nil
        playSessionId = nil
        playMethod = "DirectPlay"
        stage = 0
        started = false
        stopped = false
        app?.playbackChanged()
        if let byItself { stillWatching.started(.now, byItself: byItself) }
        await open(at: 0)
    }

    private var asksStillWatching: Bool {
        !inGroup && stillWatching.asks(lastInput: TouchWatch.last, enabled: app?.preferences.stillWatching != false)
    }

    /// The episode ended, watched: the player stays on its last picture and asks before `next`.
    private func askStillWatching(_ next: Item) {
        waitingNext = next
        player.pause()
        showPassage(nil)
        let code = ItemText.episodeCode(next)
        model.stillWatching = [code, next.name ?? ""].filter { !$0.isEmpty }.joined(separator: " · ")
        UIAccessibility.post(notification: .announcement, argument: String(localized: "Are you still watching?"))
    }

    /// « Keep watching »: the next episode, started by hand.
    func keepWatching() {
        guard waitingNext != nil, !closed else { return }
        waitingNext = nil
        model.stillWatching = nil
        Task { await nextEpisode(asked: true) }
    }

    // MARK: Passages and the next episode

    // MARK: The picture before the video

    /// The title's picture while its video is waited for. Not between two parts of a film: they follow each other.
    /// `over`: another title plays, and goes to black before its stream is let go (its sound would go on under it).
    private func lowerLights(over: Bool) {
        guard !over || playingParts == nil || playingParts?.title.id == item.id else { return }
        if let live {
            // TMDB's picture, which the extension gives to an account only.
            let authorization = client.authorization
            model.lights.lower(client.tmdbImage(live.picture?.backdrop, width: "w1280"), over: over) { await ImagePipeline.shared.image($0, pixels: 1280, authorization: authorization) }
            return
        }
        let art = Artwork.waiting(playingTitle)
        guard model.lights.lower(art.map { client.imageURL($0, width: 1920, scale: 1) }, over: over), over, !inPictureInPicture, let last = player.currentItem else { return }
        Task { [weak self] in
            try? await Task.sleep(for: .seconds(HouseLights.out))
            guard let self, !self.closed, self.player.currentItem === last, !self.model.lights.attached else { return }
            self.player.replaceCurrentItem(with: nil)
        }
    }

    /// Once the title asked for shows, where it starts; at once when nobody looks at the player, or on a television.
    /// A video that plays without ever saying it shows is not kept in the dark.
    private func raiseLights(ready: Bool) {
        let lights = model.lights
        guard lights.waiting, lights.attached, ready, landing == nil else { return }
        if minimized || inPictureInPicture || player.isExternalPlaybackActive {
            lights.clear()
        } else if controller.video.playerLayer.isReadyForDisplay || playhead > startedAt + 1.5 {
            lights.raise()
        }
    }

    /// Another title in the same player: its own timeline.
    private func newTitle(at seconds: Double) {
        keptRefused = false
        endWait()
        pendingPaused = false
        reopening = nil
        landing = nil
        passages = []
        passagesFor = nil
        skipped = []
        stays = false
        nextItem = nil
        nextAsked = false
        startedAt = seconds
        trickplay = nil
        // A speed « Sync automatically » found was the other title's subtitles' only; in a group too.
        subtitleSpeed = 1
        model.subtitleSpeed = 1
        syncUndo = nil
        model.syncLine = nil
        model.time = seconds
        describe()
        lowerLights(over: true)
    }

    /// Jellyfin's segments, filled by what the file's chapters name; its trickplay pictures; the next episode.
    /// `read`: the title as Items/{id} gives it, already asked by the opening (else asked here, beside the segments).
    private func loadPassages(_ read: Task<Item?, Never>? = nil) {
        let id = item.id, known = kept?.item ?? item, client = client
        passagesFor = id
        Task {
            async let segments = client.passages(id)
            let asked = await (read ?? Task { try? await client.item(id) }).value
            let full = asked.flatMap { $0.id == id ? $0 : nil } ?? known
            let server = await segments
            guard item.id == id, !closed else { return }
            showChapters(server, full.chapters, total: full.runTimeTicks ?? source?.runTimeTicks)
            if let set = TrickplaySet.pick(id, full.trickplay, sourceId: source?.id ?? full.ownSource?.id) {
                let tiles = TrickplayTiles(set: set, client: client)
                tiles.loaded = { [weak self] in
                    guard let self, self.model.scrubbing else { return }
                    self.showThumbnail(self.model.scrubTime)
                }
                trickplay = tiles
                previewCell = nil
                model.previewSize = CGSize(width: set.info.width ?? 16, height: set.info.height ?? 9)
                // The tile of where the title plays, before a finger is on the timeline.
                tiles.prefetch(model.time)
            }
        }
        // A part of an episode in several files: the episode after its title.
        let episode = playingParts?.title ?? known
        guard episode.isEpisode else { return }
        // No way to Jellyfin: the next episode kept here, at once.
        if app?.way == nil, let copy = app?.keeper.next(after: episode) {
            nextItem = copy.item
            model.hasNext = true
        }
        Task {
            let next = try? await client.episode(after: episode)
            guard item.id == id, !closed else { return }
            if nextItem == nil { nextItem = next ?? app?.keeper.next(after: episode)?.item }
            model.hasNext = nextItem != nil
        }
    }

    /// What Mira can skip and the chapters, on the bar.
    private func showChapters(_ server: [Passage], _ list: [Chapter]?, total: Int64?) {
        passages = Timeline.passages(server, chapters: list, totalTicks: total)
        model.barPassages = Timeline.onBar(passages)
        var chapters: [(start: Double, name: String?)] = []
        for chapter in list ?? [] {
            guard let ticks = chapter.startPositionTicks, ticks >= 0 else { continue }
            let name = chapter.name?.trimmingCharacters(in: .whitespaces) ?? ""
            chapters.append((start: Timeline.seconds(ticks), name: name.isEmpty ? nil : name))
        }
        model.chapters = chapters.sorted { $0.start < $1.start }
    }

    /// The thumbnail of that moment; the last one stays while the next one's tile comes.
    private func showThumbnail(_ seconds: Double) {
        guard let trickplay else {
            previewCell = nil
            model.preview = nil
            return
        }
        // The same thumbnail as the one shown: nothing cut or drawn again (each move of the finger did both).
        let cell = trickplay.set.cell(seconds)
        if cell == previewCell, model.preview != nil { return }
        if let image = trickplay.thumbnail(at: cell) {
            previewCell = cell
            model.preview = image
        }
    }

    private var duration: Double {
        if let ticks = item.runTimeTicks ?? source?.runTimeTicks, ticks > 0 { return Timeline.seconds(ticks) }
        let seconds = player.currentItem?.duration.seconds ?? 0
        return seconds.isFinite ? seconds : 0
    }

    /// Twice a second: an intro or recap skipped by itself, the Skip button over a passage, the Next episode button
    /// from the end credits (or the last seconds), and the next episode a countdown into credits (timeline.js).
    private func watchPassages() {
        let at = player.currentTime().seconds
        guard pendingStart == nil, !stopped, at.isFinite else { return }
        let end = duration
        let passage = Timeline.skippable(passages, at: at)
        // In a group, skips are the person's: the group follows them (never by themselves).
        if !inGroup, Timeline.skipsItself(passage, autoSkip: app?.preferences.autoSkip == true, skipped: skipped), let passage {
            skipped.insert(passage)
            land(reachable(passage.end))
            return
        }
        guard end > 0, playingTitle.isEpisode, live == nil else {
            showPassage(passage.flatMap { Timeline.skipLabel($0.type) })
            return
        }
        let nextFrom = Timeline.nextFrom(passages, end: end)
        if !nextAsked && at >= nextFrom - 30 {
            nextAsked = true
            let id = item.id, current = playingTitle
            Task {
                let next = try? await client.episode(after: current)
                if item.id == id, let next, app?.way != nil || nextItem == nil { nextItem = next }
                model.hasNext = nextItem != nil
            }
        }
        // A part of an episode in several files: its next part follows at its end, the next episode after the last one.
        if nextItem != nil && at >= nextFrom && playingParts?.after(item.id) == nil {
            let auto = !inGroup && !stays && app?.preferences.autoNext != false && app?.sleep.atEnd != true && !asksStillWatching
                ? Timeline.nativeNextAt(passages, end: end, startedAt: startedAt) : nil
            showPassage(String(localized: "Next episode"), next: true, countdown: auto.map { 1 - max(0, $0 - at) / Timeline.countdown })
            if let auto, at >= auto { goToNext(automatic: true) }
        } else {
            showPassage(passage.flatMap { Timeline.skipLabel($0.type) })
        }
    }

    private func showPassage(_ text: String?, next: Bool = false, countdown: Double? = nil) {
        if text != model.passage, let text { UIAccessibility.post(notification: .announcement, argument: text) }
        model.passage = text
        model.passageIsNext = next && text != nil
        model.nextCountdown = countdown
    }

    // MARK: The end, Picture in Picture, the bar over the tabs

    /// The next episode now: this one watched when the rest of it is credits (`ended`); otherwise where it stopped, as on
    /// Windows, and Jellyfin decides past 90 % (audit I2-1: « Next episode » touched halfway marked it watched).
    private func goToNext(automatic: Bool = false, ended: Bool = true) {
        guard !closed, !stopped, nextItem != nil else { return }
        stopped = true
        showPassage(nil)
        let finished = state(position: ended ? max(item.runTimeTicks ?? 0, position) : position)
        let encoding = playMethod != "DirectPlay" ? playSessionId : nil
        player.pause()
        Task {
            await tell(.stop, finished)
            if let encoding { await client.stopEncoding(encoding) }
            await nextEpisode(asked: true, automatic: automatic)
        }
    }

    /// The player is gone (closed, or a failure): Jellyfin told where it stopped, its conversion ended.
    func close() {
        guard !closed else { return }
        closed = true
        loop?.cancel()
        if let clock { player.removeTimeObserver(clock) }
        clock = nil
        capWatch?.cancel()
        model.waitingForServer = false
        showPassage(nil)
        groupPlay?.cancel()
        groupSeek?.cancel()
        if let rateObserver { NotificationCenter.default.removeObserver(rateObserver) }
        together?.unbind(self)
        for observer in observers { NotificationCenter.default.removeObserver(observer) }
        observers = []
        let last = state(position: position)
        let report = started && !stopped
        let encoding = playMethod != "DirectPlay" ? playSessionId : nil
        player.pause()
        if pip?.isPictureInPictureActive == true { pip?.stopPictureInPicture() }
        controller.giveBrightnessBack()
        let failure = failure
        if failure != nil, live == nil { app?.retry = PlaybackRetry(item: item, at: last.positionTicks) }
        endLiveStream()
        // The picture stays on the player while it fades away; emptied once it is gone (no black frame going).
        if controller.presentingViewController != nil && !controller.isBeingDismissed {
            controller.leave { [weak self] in
                self?.player.replaceCurrentItem(with: nil)
                self?.app?.playerMessage = failure
            }
        } else {
            player.replaceCurrentItem(with: nil)
            if let failure { app?.playerMessage = failure }
        }
        nowPlaying = nil
        try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
        let client = client
        let left = app?.player === self
        app?.playerLeft(self)
        if let live { app?.arriving.closed(live, at: Double(last.positionTicks) / Double(ItemText.ticksPerSecond), finished: stopped, failed: failure != nil) }
        Task {
            if report { await self.tell(.stop, last) }
            if let encoding { await client.stopEncoding(encoding) }
            self.app?.playerClosed(self, left: left)
        }
    }

    private func dismissed() {
        // Picture in Picture takes the video out of the player, which leaves the screen; reduced, it goes on in the
        // bar over the tabs: still playing.
        if minimizing {
            minimizing = false
            return
        }
        guard !inPictureInPicture, !restoring else { return }
        close()
    }

    /// Back to the full player, from the bar over the tabs.
    func expand() {
        guard !closed, minimized else { return }
        minimized = false
        app?.playerMinimized(self, false)
        present()
        model.showControls()
    }

    // MARK: Watch together

    /// What the player does itself for the next `seconds` is not the person's: not told to the group.
    private func quiet(_ seconds: TimeInterval) {
        quietUntil = max(quietUntil, Date().addingTimeInterval(seconds))
    }

    private func quietPause() {
        quiet(1.5)
        player.pause()
    }

    /// Where the group is, then « ready » once there when the group waits for it.
    private func seekQuietly(_ seconds: Double) {
        quiet(3)
        groupTarget = seconds
        let target = max(0, seconds)
        landing = target
        player.seek(to: CMTime(seconds: target, preferredTimescale: 600), toleranceBefore: .zero, toleranceAfter: .zero) { [weak self] _ in
            Task { @MainActor in
                self?.landed(target)
                self?.checkReady()
            }
        }
    }

    /// A jump of the player, kept as `landing` until it ends: AVPlayer's `currentTime()` stays at the old place until an
    /// exact seek is done (seen on the CI's simulator, audit I2-3), so two quick +10 s went to the same place, the bar
    /// came back during a jump and a close right after resuming told Jellyfin 0. Windows and Mac: `PlaybackSession.Hold`.
    private func land(_ seconds: Double) {
        let target = max(0, seconds)
        landing = target
        player.seek(to: CMTime(seconds: target, preferredTimescale: 600), toleranceBefore: .zero, toleranceAfter: .zero) { [weak self] _ in
            Task { @MainActor in self?.landed(target) }
        }
    }

    /// A jump ended, done or given up: a later jump has its own target and stays.
    private func landed(_ target: Double) {
        if landing == target { landing = nil }
    }

    /// Where the title is: where the jump under way lands, else the player's time.
    private var playhead: Double { landing ?? player.currentTime().seconds }

    private func checkReady() {
        guard readyPending, inGroup, !closed, player.currentItem?.status == .readyToPlay else { return }
        readyPending = false
        let reopened = readyPlaying, playing = player.timeControlStatus != .paused
        readyPlaying = false
        // Never « playing » while it stands still: Jellyfin then starts the others only, and this iPhone stayed paused after a
        // cut (C5-9). Told the truth, it sends this iPhone where the group is, then starts everyone (12.1 and 10.9.11,
        // 2026-12-26).
        together?.ready(groupPosition, playing: playing)
        // Its stream opened again while it played: the group plays from here, now (watchGroupStall).
        if reopened && playing { anchorGroupPlay(groupPosition) }
    }

    /// Paused or played in the player, from the Lock Screen or Control Center: for the whole group. Played, it waits
    /// until Jellyfin says when everyone plays.
    private func rateChanged() {
        // Picture in Picture's button, whose window does not show « Are you still watching? ».
        if waitingNext != nil, player.rate > 0 { keepWatching() }
        guard inGroup, !closed, pendingStart == nil, Date() >= quietUntil, player.currentItem?.status == .readyToPlay else { return }
        if player.rate == 0 {
            let total = player.currentItem?.duration.seconds ?? 0
            guard !(total.isFinite && total > 0 && groupPosition >= total - 1) else { return }
            groupPlay?.cancel()
            together?.pause()
        } else {
            quietPause()
            together?.unpause()
        }
    }

    /// Moved in the player: for the whole group, once the finger stops.
    private func jumped() {
        guard inGroup, !closed, pendingStart == nil, Date() >= quietUntil, !model.scrubbing else { return }
        // A seek the group asked for that lands late (a slow stream): sent back, it would pause and move the whole group
        // again, in a loop when a device is slow to seek.
        if let groupTarget, abs(groupPosition - groupTarget) < 1 { return }
        endGroupCatchup()
        groupSeek?.cancel()
        groupSeek = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(400))
            guard let self, !Task.isCancelled, !self.closed else { return }
            self.together?.seek(self.groupPosition)
        }
    }

    /// A stall of more than a moment while playing: the group waits for this iPhone, then goes on with it.
    private func watchGroupStall() {
        let stalled = player.timeControlStatus == .waitingToPlayAtSpecifiedRate && player.reasonForWaitingToPlay == .toMinimizeStalls
        // Not while the group already waits for this iPhone (opened or moved for it: its Ready comes once it is there).
        if stalled && Date() >= quietUntil && (stallTold || !readyPending) {
            let since = waitingSince ?? Date()
            waitingSince = since
            if !stallTold && Date().timeIntervalSince(since) > 1.5 {
                stallTold = true
                endGroupCatchup()
                together?.buffering(groupPosition, playing: true)
            }
        } else if player.timeControlStatus == .playing {
            waitingSince = nil
            if stallTold {
                stallTold = false
                together?.ready(groupPosition, playing: true)
                // Ready again while it plays: Jellyfin starts the others where this iPhone is and tells it nothing (Unpause to
                // the others only), so the group plays from here, now; otherwise no catching up until the next pause or seek
                // (as Windows and Mac: GroupRecovered).
                anchorGroupPlay(groupPosition)
            }
        }
    }

    // —— Keeping up with the group while it plays (as Windows and Mac: MainWindow.GroupCatchup.cs) ——
    // Its commands put this iPhone in place, but a stall under the group's wait (1.5 s), or a Windows PC playing a little
    // fast, left it behind or ahead until the next pause: once a second, its position is held against the group's
    // (SyncRules.catchup), caught up 5 % faster or slower (the pitch kept), or by a jump past 3 s. Nothing is said to the group.

    /// Where the group started playing, on Jellyfin's clock (milliseconds); nil while it does not play.
    private var groupAnchor: (position: Double, since: Double)?
    private var catchupSpeed: Double = 1
    private var catchupStrikes = 0
    private var catchupNext = Date.distantPast
    private var catchupJumped = Date.distantPast

    /// The group plays from `position`, now: checked from 2 s on, once its seek is done.
    private func anchorGroupPlay(_ position: Double) {
        guard let together else { return }
        groupAnchor = (position, together.serverNow)
        catchupStrikes = 0
        catchupNext = Date().addingTimeInterval(2)
    }

    private func endGroupCatchup() {
        groupAnchor = nil
        catchupStrikes = 0
        setCatchupSpeed(1)
    }

    private func setCatchupSpeed(_ speed: Double) {
        guard speed != catchupSpeed else { return }
        catchupSpeed = speed
        player.currentItem?.audioTimePitchAlgorithm = .timeDomain
        // Not the person's play or pause: never told to the group (rateChanged).
        quiet(1.5)
        if player.rate > 0 { player.rate = Float(speed) }
    }

    private func watchGroupDrift() {
        guard let anchor = groupAnchor, let together else { return }
        guard player.rate > 0 || player.timeControlStatus != .paused else { endGroupCatchup(); return }
        guard Date() >= catchupNext, player.timeControlStatus == .playing, !model.scrubbing else { return }
        catchupNext = Date().addingTimeInterval(1)
        let group = SyncRules.groupPosition(anchor.position, since: anchor.since, now: together.serverNow)
        let plan = SyncRules.catchup(drift: groupPosition - group, speed: catchupSpeed, strikes: catchupStrikes,
                                     canJump: Date().timeIntervalSince(catchupJumped) > 60)
        catchupStrikes = plan.strikes
        if plan.jump || plan.speed != catchupSpeed { Diagnostics.journal(Diagnostics.catchup(drift: groupPosition - group, plan)) }
        setCatchupSpeed(plan.speed)
        guard plan.jump else { return }
        catchupJumped = Date()
        catchupNext = Date().addingTimeInterval(3)
        seekQuietly(group)
    }

    /// The pill over the video: what the group does when it holds the picture, someone who came or went for 4 s.
    private func groupLine() -> String? {
        guard let together, let group = together.group else { return nil }
        if let member = together.member, Date().timeIntervalSince(member.at) < 4 { return member.text }
        let loading = readyPending || player.currentItem?.status != .readyToPlay
        let status = SyncRules.groupStatus(group, me: app?.session?.userName, loading: loading)
        return status.alert ? status.text : nil
    }

    // MARK: Reports

    private var position: Int64 {
        let seconds = pendingStart ?? reopening ?? playhead
        return seconds.isFinite ? Int64(max(0, seconds) * Double(ItemText.ticksPerSecond)) : 0
    }

    private func state(position: Int64) -> PlaybackState {
        PlaybackState(itemId: item.id, mediaSourceId: source?.id, playSessionId: playSessionId, positionTicks: position,
                      isPaused: player.timeControlStatus == .paused, playMethod: playMethod, audioIndex: audioIndex, subtitleIndex: subtitleIndex)
    }

    private func report(_ kind: JellyfinClient.Report) async {
        guard started, !stopped else { return }
        lastReport = Date()
        await tell(kind, state(position: position))
    }

    /// Told to Jellyfin, and to the copy kept here: played from it, where it was is kept at once and Jellyfin told
    /// without waiting (later, if it can't hear it now); played from Jellyfin, the copy follows what Jellyfin heard.
    private func tell(_ kind: JellyfinClient.Report, _ state: PlaybackState) async {
        guard live == nil else { return }
        // Another profile of the home opened meanwhile (this player closing as it does): its copies never take this
        // account's position (GPT-I01); Jellyfin hears it with this player's own session.
        guard let keeper = app?.keeper, keeper.account == keptAccount else {
            await client.report(kind, state)
            return
        }
        let finished = kind == .stop && KeptRules.finished(ticks: state.positionTicks, total: item.runTimeTicks ?? source?.runTimeTicks)
        guard kept != nil else {
            if await client.report(kind, state) { keeper.remember(state.itemId, ticks: state.positionTicks, finished: finished, heard: true) }
            return
        }
        let at = Date()
        keeper.remember(state.itemId, ticks: state.positionTicks, finished: finished, heard: false, at: at)
        let client = client
        Task {
            if await client.report(kind, state) { keeper.heard(state.itemId, at: at) }
        }
    }

    // MARK: What the Lock Screen and AirPlay show

    private var heading: (title: String, subtitle: String?) {
        // A part of a title in several files: its title, then which part (« 2018 · Part 2 of 2 »).
        let title = playingTitle, part = playingParts?.label(item.id) ?? ""
        func line(_ text: String?) -> String? {
            let joined = [text ?? "", part].filter { !$0.isEmpty }.joined(separator: " · ")
            return joined.isEmpty ? nil : joined
        }
        if title.isEpisode {
            let code = ItemText.episodeCode(title)
            return ([code, title.name ?? ""].filter { !$0.isEmpty }.joined(separator: " · "), line(title.seriesName))
        }
        return (title.name ?? "", line(title.productionYear.map(String.init)))
    }

    private func nowPlayingInfo(artwork: UIImage? = nil) -> [String: Any] {
        var info: [String: Any] = [
            MPMediaItemPropertyTitle: heading.title,
            MPNowPlayingInfoPropertyMediaType: MPNowPlayingInfoMediaType.video.rawValue,
        ]
        if let subtitle = heading.subtitle { info[MPMediaItemPropertyArtist] = subtitle }
        if let artwork {
            info[MPMediaItemPropertyArtwork] = MPMediaItemArtwork(boundsSize: artwork.size) { @Sendable _ in artwork }
        }
        return info
    }

    private func loadArtwork() {
        if let kept, let file = app?.keeper.pictureURL(kept) {
            let id = item.id
            Task {
                let image = await Task.detached(priority: .utility) { UIImage(contentsOfFile: file.path) }.value
                guard item.id == id, let image, let current = player.currentItem else { return }
                current.nowPlayingInfo = nowPlayingInfo(artwork: image)
            }
            return
        }
        if let live {
            guard let url = client.tmdbImage(live.picture?.backdrop ?? live.picture?.poster, width: "w780") else { return }
            let authorization = client.authorization
            Task {
                guard let image = await ImagePipeline.shared.image(url, pixels: 780, authorization: authorization), let current = player.currentItem else { return }
                current.nowPlayingInfo = nowPlayingInfo(artwork: image)
            }
            return
        }
        let title = playingTitle
        guard let art = Artwork.of(title, .wide) ?? Artwork.of(title, .poster) else { return }
        let url = client.imageURL(art, width: 640, scale: 1)
        let id = item.id
        Task {
            let address = await Way.shared.map(url)
            guard let answer = try? await JellyfinClient.session.data(from: address), item.id == id, let current = player.currentItem,
                  let image = UIImage(data: answer.0) else { return }
            current.nowPlayingInfo = nowPlayingInfo(artwork: image)
        }
    }

    /// The Lock Screen, Control Center and the headphones' buttons: Apple's player did this itself.
    private func setUpNowPlaying() {
        let session = MPNowPlayingSession(players: [player])
        session.automaticallyPublishesNowPlayingInfo = true
        let commands = session.remoteCommandCenter
        commands.playCommand.addTarget { @Sendable [weak self] _ in
            Task { @MainActor in TouchWatch.touched(); self?.hold(false) }
            return .success
        }
        commands.pauseCommand.addTarget { @Sendable [weak self] _ in
            Task { @MainActor in TouchWatch.touched(); self?.hold(true) }
            return .success
        }
        commands.togglePlayPauseCommand.addTarget { @Sendable [weak self] _ in
            Task { @MainActor in TouchWatch.touched(); self?.togglePlay() }
            return .success
        }
        commands.skipForwardCommand.preferredIntervals = [10]
        commands.skipForwardCommand.addTarget { @Sendable [weak self] _ in
            Task { @MainActor in TouchWatch.touched(); self?.skip(10) }
            return .success
        }
        commands.skipBackwardCommand.preferredIntervals = [10]
        commands.skipBackwardCommand.addTarget { @Sendable [weak self] _ in
            Task { @MainActor in TouchWatch.touched(); self?.skip(-10) }
            return .success
        }
        commands.changePlaybackPositionCommand.addTarget { @Sendable [weak self] event in
            guard let event = event as? MPChangePlaybackPositionCommandEvent else { return .commandFailed }
            let seconds = event.positionTime
            Task { @MainActor in TouchWatch.touched(); self?.seek(to: seconds) }
            return .success
        }
        nowPlaying = session
        session.becomeActiveIfPossible(completion: nil)
    }

    static func topController() -> UIViewController? {
        let scenes = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }
        let scene = scenes.first { $0.activationState == .foregroundActive } ?? scenes.first
        var top = scene?.keyWindow?.rootViewController
        while let next = top?.presentedViewController, !next.isBeingDismissed { top = next }
        return top
    }
}

// MARK: The controls' requests

extension PlayerSession: PlayerActions {
    func togglePlay() {
        guard !closed else { return }
        hold(waitingNext == nil && !isPaused)
        model.touched()
        refresh()
    }

    /// Pause and play of the player, its bar, the Lock Screen and the headphones. Between two streams, or the server asked:
    /// whether it plays once its stream is there. « Are you still watching? » asked: play is the answer, wherever it is.
    private func hold(_ paused: Bool) {
        guard waitingNext == nil else {
            if !paused { keepWatching() }
            return
        }
        if betweenStreams || askingServer { pendingPaused = paused }
        guard !betweenStreams else { return }
        if paused {
            player.pause()
        } else {
            player.play()
        }
    }

    func skip(_ seconds: Double) {
        let now = waitsForArrival ? resumeSeconds : playhead
        guard !closed, now.isFinite, waitsForArrival || player.currentItem?.status == .readyToPlay else { return }
        let end = duration
        seek(to: min(max(0, now + seconds), end > 0 ? end - 1 : now + seconds))
    }

    func seek(to seconds: Double) {
        guard !closed, waitsForArrival || player.currentItem?.status == .readyToPlay else { return }
        let seconds = reachable(seconds)
        model.time = seconds
        // Back to what has arrived: its stream opens again there.
        if waitsForArrival {
            let paused = isPaused
            atEdge = false
            edgeSince = nil
            arrivedSince = nil
            player.replaceCurrentItem(with: nil)
            reopen(seconds, paused: paused)
            model.touched()
            return
        }
        groupTarget = nil
        land(seconds)
        model.touched()
    }

    func scrubbing(_ active: Bool) {
        model.scrubbing = active
        if active {
            model.showControls()
            showThumbnail(model.scrubTime)
        } else {
            model.preview = nil
            model.scheduleHide()
        }
    }

    func selectAudio(_ index: Int) {
        guard index != audioIndex, !closed else { return }
        tracksTouched = true
        audioIndex = index
        model.audioIndex = index
        rememberTracks()
        // Kept here: another track of the file, without opening it again.
        if kept != nil {
            Task { await showKept() }
            return
        }
        // Another audio track: Jellyfin sends the file again with it (copied into HLS when it is not the first).
        let paused = isPaused
        let at = resumeSeconds
        player.replaceCurrentItem(with: nil)
        reopen(at, paused: paused)
    }

    func selectSubtitles(_ index: Int) {
        guard index != (subtitleIndex ?? -1), !closed else { return }
        tracksTouched = true
        let target = source?.subtitles.first { $0.index == index }
        let current = source?.subtitles.first { $0.index == subtitleIndex }
        // Pictures are drawn into the video by Jellyfin: leaving them needs a new stream, as does choosing them.
        let burned = current != nil && current?.isTextSubtitleStream != true && playMethod != "DirectPlay"
        subtitleIndex = index
        model.subtitleIndex = index
        rememberTracks()
        updateShiftable()
        applySeasonSync()
        if kept != nil {
            Task { await showKeptSubtitles() }
            return
        }
        if (inband || tracksMoved) && !burned && (index < 0 || target?.isTextSubtitleStream == true && !onlyApple) {
            Task { await chooseSubtitles() }
            Task { await report(.progress) }
            return
        }
        if index < 0 && !burned {
            return
        }
        openAgain()
    }

    /// The same title on a new stream, where it is.
    private func openAgain() {
        let paused = isPaused
        let at = resumeSeconds
        player.replaceCurrentItem(with: nil)
        reopen(at, paused: paused)
    }

    // MARK: Subtitles added while it plays (NewSubtitles)

    /// The titles Jellyfin read again (its socket, open in a group): the one playing among them, its tracks are read again.
    func titlesChanged(_ titles: [String]) {
        if titles.contains(where: { NewSubtitles.same($0, item.id) || NewSubtitles.same($0, source?.id) }) { lookForNewSubtitles() }
    }

    /// Once at a time: what is said meanwhile is read in the next turn. A copy on this iPhone keeps the files kept with it.
    func lookForNewSubtitles() {
        guard !closed, live == nil, kept == nil, source != nil else { return }
        newSubtitlesDue = true
        guard !readingNewSubtitles else { return }
        readingNewSubtitles = true
        Task { [weak self] in
            while let self, self.newSubtitlesDue, !self.closed, self.kept == nil {
                // Not while the stream opens: it comes with the tracks of that moment.
                guard self.canTakeNewSubtitles else {
                    try? await Task.sleep(for: .milliseconds(500))
                    continue
                }
                self.newSubtitlesDue = false
                let title = self.item.id, attempt = self.opening
                // Jellyfin out of reach for a moment: its socket opening again asks once more.
                guard let sources = try? await self.client.sources(of: title), !self.closed else { break }
                guard self.item.id == title, attempt == self.opening, self.canTakeNewSubtitles else {
                    self.newSubtitlesDue = true
                    continue
                }
                let own = sources.first { NewSubtitles.same($0.id ?? "", self.source?.id) } ?? MediaSource.own(sources, of: title)
                self.takeNewSubtitles(own?.mediaStreams ?? [])
            }
            self?.readingNewSubtitles = false
        }
    }

    private var canTakeNewSubtitles: Bool {
        begun && !askingServer && !waitingForServer && reopening == nil && pendingStart == nil && player.currentItem?.status == .readyToPlay
    }

    private func takeNewSubtitles(_ now: [MediaStream]) {
        guard var file = source, let change = NewSubtitles.between(file.mediaStreams ?? [], now) else { return }
        let before = file.mediaStreams ?? []
        func moved(_ index: Int?) -> Int? { index.flatMap { NewSubtitles.indexNow(before, now, $0) } }
        let shown = file.subtitles.first { $0.index == subtitleIndex }
        audioIndex = moved(audioIndex) ?? audioIndex
        subtitleIndex = moved(subtitleIndex) ?? -1
        file.defaultAudioStreamIndex = moved(file.defaultAudioStreamIndex)
        file.defaultSubtitleStreamIndex = moved(file.defaultSubtitleStreamIndex)
        file.mediaStreams = now
        source = file
        tracksMoved = true
        numbering += 1
        drawn = nil
        // The timings « Sync the season » kept, under the numbers of now.
        if let kept = seasonSync {
            seasonSync = (kept.item, Dictionary(kept.tracks.compactMap { index, answer in moved(index).map { ($0, answer) } }, uniquingKeysWith: { first, _ in first }))
        }
        if let applied = seasonSyncApplied { seasonSyncApplied = (applied.item, moved(applied.index) ?? -2, applied.delay, applied.speed) }
        describeTracks()
        if shown != nil, subtitleIndex == -1 { showSyncLine(SyncLine(text: String(localized: "These subtitles were just deleted from the server."))) }
        // Pictures of that very file, drawn into the conversion, go only with another one. Otherwise nobody's film stops: a
        // conversion keeps the tracks it started with for as long as it runs (as on Windows and the Mac).
        if let shown, shown.isTextSubtitleStream != true, playMethod != "DirectPlay", subtitleIndex == -1 {
            openAgain()
            return
        }
        let text = NewSubtitles.said(change.added)
        let itself = change.added.isEmpty || tracksTouched || inPictureInPicture || player.isExternalPlaybackActive ? nil
            : NewSubtitles.byItself(file, added: change.added, audio: audioIndex, showing: shown != nil && subtitleIndex != -1, shown: shown?.language,
                                    memory: app?.preferences.tracks(for: playingTitle.seriesId), subtitleOrder: app?.preferences.subtitleOrder ?? "")
        // Pictures are drawn in by another conversion, which everyone would wait for: only when asked.
        if let itself, itself.isTextSubtitleStream == true, shown == nil || shown?.isTextSubtitleStream == true {
            subtitleIndex = itself.index
            model.subtitleIndex = itself.index
            updateShiftable()
            applySeasonSync()
            showSyncLine(SyncLine(text: text), seconds: 6)
        } else if let offered = change.added.first?.path {
            showSyncLine(SyncLine(text: text, show: offered), seconds: 10)
        }
        // Those showing, from their number of now.
        if onlyApple, let index = subtitleIndex, index >= 0 { openAgain() } else { Task { await chooseSubtitles() } }
    }

    /// « Show them » on that line: chosen, as in the menu.
    func showNewSubtitles(_ path: String) {
        model.syncLine = nil
        guard !closed, let stream = source?.subtitles.first(where: { $0.path == path }) else { return }
        selectSubtitles(stream.index)
    }

    private func rememberTracks() {
        guard let series = playingTitle.seriesId, let source else { return }
        app?.preferences.remember(TrackChoice.memory(source, audio: audioIndex, subtitle: subtitleIndex), for: series)
    }

    func setSubtitleDelay(_ seconds: Double) {
        let value = min(60, max(-60, (seconds * 10).rounded() / 10))
        // Back to 0: the speed « Sync automatically » may have set goes back to the file's own too.
        let speed = value == 0 ? 1 : subtitleSpeed
        guard value != subtitleDelay || speed != subtitleSpeed, !closed else { return }
        shiftSubtitles(delay: value, speed: speed)
    }

    private func shiftSubtitles(delay: Double, speed: Double) {
        subtitleDelay = delay
        subtitleSpeed = speed
        model.subtitleDelay = delay
        model.subtitleSpeed = speed
        Task { await chooseSubtitles() }
    }

    func syncSubtitles() {
        Task { await runSync() }
    }

    /// Asked once per title (nothing without it: an older extension, none kept); applied at once when known.
    private func loadSeasonSync() {
        let title = item.id, client = client
        guard seasonSyncAsked != title else {
            applySeasonSync()
            return
        }
        seasonSyncAsked = title
        Task {
            guard let data = try? await client.send("GET", "Mira/subtitles/sync/kept", ["ids": title], refusalEndsSession: false),
                  let found = try? JSONDecoder().decode([String: [KeptSubtitleSync]].self, from: data),
                  !closed, item.id == title else { return }
            let tracks = found.first { $0.key.caseInsensitiveCompare(title) == .orderedSame }?.value ?? []
            seasonSync = (title, Dictionary(tracks.map { ($0.stream, $0.answer) }, uniquingKeysWith: { first, _ in first }))
            applySeasonSync()
        }
    }

    private func applySeasonSync() {
        guard !closed else { return }
        let index = subtitleIndex ?? -1
        if let applied = seasonSyncApplied {
            if applied.item == item.id, applied.index == index { return }
            seasonSyncApplied = nil
            if abs(subtitleDelay - applied.delay) < 0.001 { shiftSubtitles(delay: 0, speed: 1) }
        }
        guard let kept = seasonSync, kept.item == item.id, let answer = kept.tracks[index], SubtitleSync.moves(answer) else { return }
        shiftSubtitles(delay: min(90, max(-90, answer.shift)), speed: answer.ratio)
        seasonSyncApplied = (item.id, index, subtitleDelay, subtitleSpeed)
    }

    /// The subtitles on screen (Jellyfin's WebVTT of the track, or the copy kept here) sent to Mira's extension with where
    /// the video is; its answer drawn by Mira, said over the picture with « Undo ».
    private func runSync() async {
        guard !syncing, !closed, model.canSyncSubtitles, let index = subtitleIndex, index >= 0 else { return }
        syncing = true
        defer { syncing = false }
        let title = item.id
        let before = (delay: subtitleDelay, speed: subtitleSpeed)
        let at = model.time
        model.syncLine = SyncLine(text: String(localized: "Listening to the dialogue…"), working: true)
        var text: String?
        if let kept, let subtitle = kept.subtitles.first(where: { $0.index == index }), let keeper = app?.keeper {
            let file = keeper.subtitleURL(kept, subtitle)
            text = await Task.detached(priority: .userInitiated) { try? String(contentsOf: file, encoding: .utf8) }.value
        } else if let sourceId = source?.id,
                  // Never read before, Jellyfin extracts the track from the file first: 31 s on the Dell's USB drive, up to
                  // 2 minutes with several at once (2026-12-19). As long as the sync itself.
                  let data = try? await client.send("GET", "Videos/\(item.id)/\(sourceId)/Subtitles/\(index)/0/Stream.vtt", timeout: 120) {
            text = String(data: data, encoding: .utf8)
        }
        guard !closed, item.id == title else { return }
        guard let text, !text.isEmpty else {
            showSyncLine(SyncLine(text: String(localized: "These subtitles have no lines to match. Nothing changed.")))
            return
        }
        // A track inside the video: left out of what the lines are aligned on.
        let embedded = source?.subtitles.first { $0.index == index }?.isExternal == false
        var fields: [String: Any] = ["itemId": item.id, "at": at, "subtitles": text]
        if embedded, kept == nil { fields["stream"] = index }
        do {
            let body = try JSONSerialization.data(withJSONObject: fields)
            let data = try await client.send("POST", "Mira/subtitles/sync", body: body, timeout: 120, refusalEndsSession: false)
            let answer = try JSON.decoder.decode(SubtitleSyncAnswer.self, from: data)
            guard !closed, item.id == title, subtitleIndex == index else { return }
            let said = SubtitleSync.said(answer, delay: before.delay, speed: before.speed)
            guard said.moved else {
                showSyncLine(SyncLine(text: said.text))
                return
            }
            syncUndo = (title, before.delay, before.speed)
            shiftSubtitles(delay: min(90, max(-90, answer.shift)), speed: answer.ratio)
            showSyncLine(SyncLine(text: said.text, undo: true), seconds: 10)
        } catch JellyfinError.http(404), JellyfinError.http(405) {
            if !closed { showSyncLine(SyncLine(text: String(localized: "Update Mira’s extension on Jellyfin to sync subtitles."))) }
        } catch JellyfinError.unreachable, JellyfinError.timeout {
            if !closed { showSyncLine(SyncLine(text: String(localized: "Jellyfin didn’t answer. Nothing changed."))) }
        } catch JellyfinError.http(let code) {
            // Not « couldn't match »: the extension failed (a body over its limit was a 500 until 2026-12-07).
            if !closed { showSyncLine(SyncLine(text: String(localized: "Jellyfin ran into an error (\(code)). Nothing changed."))) }
        } catch {
            if !closed { showSyncLine(SyncLine(text: String(localized: "Couldn’t match these subtitles to the dialogue. Nothing changed."))) }
        }
    }

    func undoSubtitleSync() {
        guard let undo = syncUndo, undo.item == item.id, !closed else {
            model.syncLine = nil
            return
        }
        syncUndo = nil
        shiftSubtitles(delay: undo.delay, speed: undo.speed)
        showSyncLine(SyncLine(text: String(localized: "Subtitles back where they were.")), seconds: 4)
    }

    /// The line over the picture, gone after a while unless another replaced it.
    private func showSyncLine(_ line: SyncLine, seconds: Double = 8) {
        model.syncLine = line
        Task { [weak self] in
            try? await Task.sleep(for: .seconds(seconds))
            guard let self, self.model.syncLine == line else { return }
            self.model.syncLine = nil
        }
    }

    func boost(_ on: Bool) {
        if on {
            guard !inGroup, player.timeControlStatus == .playing else { return }
            model.boosted = true
            player.rate = 2
            UIImpactFeedbackGenerator(style: .light).impactOccurred()
        } else if model.boosted {
            model.boosted = false
            if player.rate > 0 { player.rate = 1 }
        }
    }

    func setQuality(_ quality: String) {
        guard !closed, let app else { return }
        app.preferences.quality = quality
        model.quality = quality
        // Asked again from scratch: the file as it is when the new quality allows it.
        bitrate = nil
        stage = 0
        let paused = isPaused
        let at = resumeSeconds
        player.replaceCurrentItem(with: nil)
        reopen(at, paused: paused)
    }

    /// Another connection, or Mobile data chosen in Settings: the stream opens again at the same place under the new
    /// cap when it must (PlaybackPlan.reopens), from scratch, as for another quality. Only once Jellyfin answers by that
    /// connection: until then what already came plays on (a home left for a moment, out of Jellyfin's reach on 4G).
    func capChanged(_ cap: Int?) {
        capWatch?.cancel()
        recaps = false
        guard !closed, let bitrate else { askedUnder = cap; return }
        guard kept == nil else {
            // The copy on this iPhone asks nothing of the connection: what follows it does.
            self.bitrate = nil
            return
        }
        guard PlaybackPlan.reopens(bitrate: bitrate, askedUnder: askedUnder, now: cap, directPlay: playMethod == "DirectPlay", inGroup: inGroup) else {
            askedUnder = cap
            return
        }
        recaps = true
        capWatch = Task { [weak self] in
            while let self, self.recapsStill {
                if await self.client.ping() {
                    guard self.recapsStill else { return }
                    let paused = self.isPaused
                    let at = self.resumeSeconds
                    self.player.replaceCurrentItem(with: nil)
                    self.reopen(at, paused: paused)
                    return
                }
                try? await Task.sleep(for: .seconds(3))
            }
        }
    }

    /// The stream still opens again for the new cap: nothing else opened it since, nor is about to (each opening asks).
    private var recapsStill: Bool { recaps && !Task.isCancelled && !closed && !stopped && !waitingForServer && !askingServer }

    func setSleep(_ minutes: Int?) {
        app?.sleep.choose(minutes, now: .now)
        refresh()
    }

    func passageTapped() {
        let at = playhead
        guard !closed, at.isFinite else { return }
        if model.passageIsNext {
            goToNext()
        } else if let passage = Timeline.skippable(passages, at: at) {
            skipped.insert(passage)
            showPassage(nil)
            groupTarget = nil
            land(reachable(passage.end))
        }
    }

    /// « Next episode » at the bottom, shown at any moment of an episode: watched only from its credits on.
    func playNext() {
        goToNext(ended: model.passageIsNext)
    }

    /// « Cancel » on the countdown: the episode goes on, « Next episode » stays without counting (SkipPlanner.Cancel).
    func cancelNext() {
        guard !closed, model.nextCountdown != nil else { return }
        stays = true
        model.nextCountdown = nil
    }

    /// The frame on screen to the share sheet. Paused, the video output gives a frame once: the same picture asked again
    /// is the one kept from the first time.
    func capturePicture() {
        guard !closed, let frames, let current = player.currentItem else { return }
        let time = current.currentTime()
        var picture: UIImage?
        if let buffer = frames.copyPixelBuffer(forItemTime: time, itemTimeForDisplay: nil) {
            let image = CIImage(cvPixelBuffer: buffer)
            if let made = CIContext().createCGImage(image, from: image.extent) { picture = UIImage(cgImage: made) }
        } else if let captured, abs(captured.time - time.seconds) < 0.05 {
            picture = captured.image
        }
        guard let picture else {
            // Over the film: said in the app, it waited under the player and came out on another page, the sign-in's too.
            showSyncLine(SyncLine(text: String(localized: "The picture couldn’t be captured.")), seconds: 4)
            return
        }
        captured = (time.seconds, picture)
        model.hideControls()
        let share = UIActivityViewController(activityItems: [picture], applicationActivities: nil)
        share.popoverPresentationController?.sourceView = controller.view
        share.popoverPresentationController?.sourceRect = CGRect(x: controller.view.bounds.midX, y: controller.view.bounds.midY, width: 1, height: 1)
        controller.present(share, animated: true)
    }

    func pictureInPicture() {
        guard let pip, pip.isPictureInPicturePossible else { return }
        pip.startPictureInPicture()
    }

    /// Reduced to the bar over the tabs (MiraTabBar).
    func minimize() {
        guard !closed else { return }
        minimizing = true
        minimized = true
        model.hideControls()
        app?.playerMinimized(self, true)
        controller.leave()
    }

    /// A friend's party guest leaves the party with its group, as on Windows: out of the group alone, they were back in it as
    /// soon as the host played.
    func leaveGroup() {
        Task {
            if let party = app?.party, party.guest != nil { await party.leave() } else { await together?.leave() }
        }
    }
}

extension PlayerSession: @preconcurrency AVPictureInPictureControllerDelegate {
    func pictureInPictureControllerWillStartPictureInPicture(_ pictureInPictureController: AVPictureInPictureController) {
        inPictureInPicture = true
        model.hideControls()
        // Its window shows only Apple's subtitles: those, unshifted (late without Mira's extension), while it is there.
        if drawsInband { Task { await chooseSubtitles() } }
    }

    /// In its window, the title leaves the player: the app is free under it.
    func pictureInPictureControllerDidStartPictureInPicture(_ pictureInPictureController: AVPictureInPictureController) {
        controller.leave()
    }

    func pictureInPictureControllerDidStopPictureInPicture(_ pictureInPictureController: AVPictureInPictureController) {
        inPictureInPicture = false
        if drawsInband { Task { await chooseSubtitles() } }
        // Closed from its window, not brought back into the app: the title stops there.
        if !restoring && controller.presentingViewController == nil && !minimized { close() }
        restoring = false
    }

    func pictureInPictureController(_ pictureInPictureController: AVPictureInPictureController,
                                    restoreUserInterfaceForPictureInPictureStopWithCompletionHandler completionHandler: @escaping (Bool) -> Void) {
        guard controller.presentingViewController == nil else {
            completionHandler(true)
            return
        }
        restoring = true
        if minimized {
            minimized = false
            app?.playerMinimized(self, false)
        }
        controller.prepareToShow()
        model.hideControls()
        guard let top = Self.topController() else {
            completionHandler(true)
            return
        }
        // No slide: the player is there at once, turned sideways, and the small window flies back into a picture that
        // holds still (into one that slides and turns, it jumped).
        top.present(controller, animated: false) { [weak self] in
            guard let self else {
                completionHandler(true)
                return
            }
            self.controller.whenSettled {
                completionHandler(true)
                self.model.showControls()
            }
        }
    }
}

enum PlayerError: Error {
    case refused(String)
    case nothing

    static func text(_ error: Error) -> String {
        switch error {
        case PlayerError.refused("NotAllowed"):
            return String(localized: "Jellyfin doesn’t allow this account to play this title.")
        case PlayerError.refused("NoCompatibleStream"):
            return String(localized: "Jellyfin has no stream this iPhone can play for this title.")
        case PlayerError.refused(let code):
            return String(localized: "Jellyfin refused to play this title (\(code)).")
        case PlayerError.nothing:
            return String(localized: "Jellyfin has no stream this iPhone can play for this title.")
        default:
            return Messages.text(error)
        }
    }
}

extension PlayerSession: GroupPlayer {
    /// Nil for a title still coming: never the group's.
    var groupItemId: String? { closed || live != nil ? nil : item.id }

    var groupPosition: Double { resumeSeconds }

    var groupPaused: Bool { isPaused }

    func groupPrepare(_ startTicks: Int64) {
        guard !closed else { return }
        groupPlay?.cancel()
        endGroupCatchup()
        quietPause()
        readyPending = true
        let seconds = Double(startTicks) / Double(ItemText.ticksPerSecond)
        if pendingStart != nil { pendingStart = seconds } else { seekQuietly(seconds) }
    }

    /// A title the group put on, asked again once a second later: a moment's failure (Wi-Fi to cellular) no longer holds
    /// the whole group.
    static func groupTitle(_ itemId: String, _ client: JellyfinClient) async throws -> Item {
        do {
            return try await client.item(itemId)
        } catch is CancellationError {
            throw CancellationError()
        } catch {
            try await Task.sleep(for: .seconds(1))
            return try await client.item(itemId)
        }
    }

    func groupSwitch(to itemId: String, startTicks: Int64) {
        guard !closed else { return }
        groupPlay?.cancel()
        endGroupCatchup()
        quietPause()
        Task {
            let next: Item
            do {
                next = try await Self.groupTitle(itemId, client)
            } catch {
                guard !closed, !(error is CancellationError), together?.queue?.itemId == itemId else { return }
                together?.titleMissed(error)
                close()
                return
            }
            // Two titles put on quickly (B, then C): B's late answer never opens it over C (GPT-I05).
            guard !closed, together?.queue?.itemId == itemId else { return }
            if started && !stopped { await report(.stop) }
            chooseTracks(next, next.ownSource, goesOn: false)
            item = next
            parts = nil
            newTitle(at: Double(startTicks) / Double(ItemText.ticksPerSecond))
            reopenedAt = nil
            source = nil
            playSessionId = nil
            playMethod = "DirectPlay"
            stage = 0
            started = false
            stopped = false
            readyPending = true
            app?.playbackChanged()
            await open(at: startTicks)
        }
    }

    func groupCommand(_ plan: SyncPlan) {
        guard !closed else { return }
        groupPlay?.cancel()
        endGroupCatchup()
        switch plan.action {
        case .stop:
            together?.notice = String(localized: "The group stopped playback.")
            close()
        case .pause:
            quietPause()
            if SyncRules.needsSeek(groupPosition, plan.position, paused: true) { seekQuietly(plan.position) }
        case .seek:
            quietPause()
            readyPending = true
            seekQuietly(plan.position)
        case .play:
            // There at the moment Jellyfin set, from where the others are.
            if SyncRules.needsSeek(groupPosition, plan.position) { seekQuietly(plan.position) }
            groupPlay = Task { [weak self] in
                if plan.wait > 0 { try? await Task.sleep(for: .seconds(plan.wait)) }
                guard let self, !Task.isCancelled, !self.closed else { return }
                self.quiet(1.5)
                self.player.play()
                self.anchorGroupPlay(plan.position)
            }
        }
    }

    func groupChanges() {
        groupPlay?.cancel()
        groupSeek?.cancel()
        endGroupCatchup()
    }

    func groupLeft() {
        groupPlay?.cancel()
        endGroupCatchup()
        if !closed { together?.notice = String(localized: "You left the group: playback goes on here only.") }
    }
}

