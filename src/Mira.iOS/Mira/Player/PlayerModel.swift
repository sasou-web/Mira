import Foundation
import Observation
import UIKit

/// What Mira's player asks of the title playing (PlayerSession): the controls and gestures call these.
@MainActor
protocol PlayerActions: AnyObject {
    func togglePlay()
    func skip(_ seconds: Double)
    func seek(to seconds: Double)
    /// The finger is on the timeline (or sweeps the picture): the picture follows, the group hears of it once it stops.
    func scrubbing(_ active: Bool)
    func selectAudio(_ index: Int)
    func selectSubtitles(_ index: Int)
    /// The subtitles later (positive) or earlier, in seconds; 0 for Apple's own drawing of them again.
    func setSubtitleDelay(_ seconds: Double)
    /// « Sync automatically »: the subtitles aligned on the dialogue by Mira's extension, and « Undo » of it.
    func syncSubtitles()
    func undoSubtitleSync()
    func showNewSubtitles(_ path: String)
    /// Held down on the picture: twice as fast while the finger stays.
    func boost(_ on: Bool)
    func setQuality(_ quality: String)
    func setSleep(_ minutes: Int?)
    func passageTapped()
    func playNext()
    /// « Cancel » on the next episode's countdown: stays on this one.
    func cancelNext()
    /// « Keep watching » after « Are you still watching? ».
    func keepWatching()
    /// The picture on screen (without the controls, nor the subtitles Mira draws) to the share sheet: Copy, Save Image, AirDrop.
    func capturePicture()
    func pictureInPicture()
    func minimize()
    func close()
    func leaveGroup()
}

/// One track in the player's menus: its Jellyfin index and its name in Mira's words.
struct PlayerTrack: Identifiable, Hashable, Sendable {
    let index: Int
    let name: String
    /// Subtitles in text: drawn on this iPhone, in its look. Pictures (PGS, DVD) come already drawn, in the video.
    var isText = true
    var id: Int { index }
}

/// Everything Mira's player draws over the picture, and what the gestures on it have under way. The session
/// (PlayerSession) fills what plays; the controls (PlayerChrome) and the gestures (PlayerController) read and change
/// the rest.
@MainActor @Observable
final class PlayerModel {
    // MARK: What plays

    var title = ""
    var subtitle: String?
    /// Where the title is, in seconds; where the finger is while it moves on the timeline.
    var time: Double = 0 {
        didSet { followChapter() }
    }
    var duration: Double = 0
    var buffered: Double = 0
    /// How far a title still downloading has come, in seconds (nil: all of it, as any title of the library).
    var arrived: Double?
    /// Said over the picture while a title still downloading isn't there yet, or after a jump past what has come.
    var note: String?
    /// Playing, or about to (the person has not paused it).
    var playing = false
    /// The picture waits for its data: a spinner where the play button is.
    var loading = true
    /// The title's picture while its video is waited for.
    let lights = HouseLights()
    /// Chapters' starts, drawn as gaps in the timeline, and their names under the thumbnail.
    var chapters: [(start: Double, name: String?)] = [] {
        didSet { followChapter() }
    }
    /// The chapter playing, by its place in the list. Apart from `time`, which moves four times a second: the « ⚙ » menu
    /// names it, and a menu drawn again under the finger loses its touches (2026-12-27).
    private(set) var chapterNow = 0
    /// What Mira can skip and the end credits (Timeline.onBar): the bar is half as thick over them.
    var barPassages: [Passage] = []
    /// « Skip intro », « Next episode »: over the picture while it applies.
    var passage: String?
    var passageIsNext = false
    /// How far the countdown into the next episode is, 0 to 1, while it counts.
    var nextCountdown: Double?
    /// The group's line: « Waiting for Marc… », someone who came or went.
    var groupLine: String?
    /// Connection to Jellyfin lost: said over the picture while Mira waits for it.
    var waitingForServer = false
    /// Playing on a television (AirPlay): its name, said where the picture was.
    var externalName: String?
    /// The episode after this one, offered at the bottom.
    var hasNext = false
    /// « Are you still watching? »: the next episode waiting for an answer (« S01E04 · Its name »), nil otherwise.
    var stillWatching: String?

    // MARK: The controls

    private(set) var controlsShown = true
    var locked = false {
        didSet { if locked { hideControls() } }
    }
    /// The padlock shown for a moment over locked controls, to unlock them.
    var lockHint = false
    /// The finger moves on the timeline: the thumbnail over it, the time it would go to.
    var scrubbing = false
    var scrubTime: Double = 0 {
        didSet { if scrubbing { onScrub?(scrubTime) } }
    }
    var preview: UIImage?
    var previewSize = CGSize(width: 16, height: 9)
    /// Brightness or volume, as the finger sweeps one side of the picture: 0 to 1.
    var level: Level?
    /// The pill of a double tap: which side, how many seconds so far.
    var skipFlash: SkipFlash?
    /// Twice as fast while held down.
    var boosted = false
    /// The picture fills the screen (pinched open), else it fits.
    var fills = false
    /// The picture follows the finger down, before Mira reduces it to the bar over the tabs.
    var pulled: CGFloat = 0

    // MARK: The menus

    var audio: [PlayerTrack] = []
    var subtitles: [PlayerTrack] = []
    var audioIndex: Int?
    var subtitleIndex = -1
    var quality = "auto"
    /// What the quality is now: « Original file », « Converted · 8 Mb/s ».
    var qualityNow: String?
    /// The subtitles' delay (seconds, later when positive), and whether the chosen ones can be shifted (text ones).
    var subtitleDelay: Double = 0
    var canShiftSubtitles = false
    /// The subtitles chosen are text: iOS's look changes them (a title still downloading too, which cannot be shifted).
    var subtitlesAreText: Bool { subtitles.contains { $0.index == subtitleIndex && $0.isText } }
    /// The speed « Sync automatically » found for them (1: the file's own): shown at (time − delay) / speed.
    var subtitleSpeed: Double = 1
    /// « Sync automatically » offered: text subtitles Mira can read, a server with Mira's extension.
    var canSyncSubtitles = false
    /// Its line on the picture, while it listens and after.
    var syncLine: SyncLine?
    /// The subtitles Mira draws itself (shifted, late in the stream, kept on this iPhone); nil when Apple's player draws them.
    var drawnSubtitles: SubtitleCues?
    var sleep: SleepTimer.Status?
    /// The sleep timer's choice: minutes, 0 for the end of the episode, -1 when off.
    var sleepChoice = -1
    var isEpisode = false
    var inGroup = false
    var groupName: String?
    var canPictureInPicture = false
    /// The interface turned sideways, or upright.
    var landscape = false

    @ObservationIgnored weak var actions: PlayerActions?
    /// Where the video is now (seconds), read as often as the drawn subtitles need it.
    @ObservationIgnored var videoTime: (() -> Double)?
    /// The controls appeared or went: the status bar and the home bar follow them.
    @ObservationIgnored var onControls: (() -> Void)?
    /// The finger moved on the timeline: the thumbnail of that moment.
    @ObservationIgnored var onScrub: ((Double) -> Void)?
    /// The interface should turn: sideways when true.
    @ObservationIgnored var onRotate: ((Bool) -> Void)?
    @ObservationIgnored private var hideTask: Task<Void, Never>?
    @ObservationIgnored private var hintTask: Task<Void, Never>?
    @ObservationIgnored private var flashTask: Task<Void, Never>?
    @ObservationIgnored private var levelTask: Task<Void, Never>?
    /// A menu or a button was touched: the controls stay until the picture is touched again.
    @ObservationIgnored var held = false
    /// The UI tests' captures (debug builds): the held state shown.
    @ObservationIgnored var showcaseStep = 0
    /// Where the controls are on the screen (window points), by name: a touch there is theirs, not the picture's.
    @ObservationIgnored var regions: [String: CGRect] = [:]

    /// A touch at this point of the window lands on a control.
    func onControl(_ point: CGPoint) -> Bool {
        regions.values.contains { $0.insetBy(dx: -4, dy: -4).contains(point) }
    }

    /// A touch at this point lands on that control.
    func onControl(_ point: CGPoint, in name: String) -> Bool {
        regions[name]?.insetBy(dx: -4, dy: -4).contains(point) ?? false
    }

    struct Level: Equatable {
        enum Kind { case brightness, volume }
        let kind: Kind
        let value: Double
    }

    struct SkipFlash: Equatable {
        let forward: Bool
        let seconds: Int
        /// Bumped by each tap, so that the arrows bounce again.
        let tap: Int
    }

    // MARK: Showing and hiding the controls

    /// Shown, then hidden again after a while if the title plays.
    func showControls() {
        guard !locked else {
            showLockHint()
            return
        }
        if !controlsShown {
            controlsShown = true
            onControls?()
        }
        scheduleHide()
    }

    func hideControls() {
        hideTask?.cancel()
        held = false
        guard controlsShown else { return }
        controlsShown = false
        onControls?()
    }

    func toggleControls() {
        if controlsShown { hideControls() } else { showControls() }
    }

    /// Something was touched on the controls: they stay a while longer.
    func touched(holding: Bool = false) {
        if holding { held = true }
        scheduleHide()
    }

    /// The controls go by themselves 4 s after the last touch while the title plays; never with VoiceOver, never while
    /// the server is waited for, a menu is open or the finger is on the timeline, never under the UI tests
    /// (`-mira-controls-stay`), which read them at their own pace: a button found, then gone before the tap, and the tap
    /// lands on the picture.
    func scheduleHide() {
        hideTask?.cancel()
        guard playing, !waitingForServer, !scrubbing, !held, !UIAccessibility.isVoiceOverRunning, !Self.controlsStay else { return }
        hideTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(4))
            guard let self, !Task.isCancelled, self.playing, !self.waitingForServer, !self.scrubbing, !self.held else { return }
            self.hideControls()
        }
    }

    func showLockHint() {
        lockHint = true
        hintTask?.cancel()
        hintTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(3))
            guard !Task.isCancelled else { return }
            self?.lockHint = false
        }
    }

    /// One more tap of a double tap: 10 s more each, the pill on that side.
    func flash(forward: Bool) {
        let seconds = skipFlash.map { $0.forward == forward ? $0.seconds + 10 : 10 } ?? 10
        skipFlash = SkipFlash(forward: forward, seconds: seconds, tap: (skipFlash?.tap ?? 0) + 1)
        flashTask?.cancel()
        flashTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(900))
            guard !Task.isCancelled else { return }
            self?.skipFlash = nil
        }
    }

    func show(_ level: Level) {
        self.level = level
        levelTask?.cancel()
    }

    /// The finger left the side: the level stays a moment.
    func levelDone() {
        levelTask?.cancel()
        levelTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(700))
            guard !Task.isCancelled else { return }
            self?.level = nil
        }
    }

    /// Changed only when it differs: what the session reads several times a second redraws nothing when it stays.
    func set<T: Equatable>(_ path: ReferenceWritableKeyPath<PlayerModel, T>, _ value: T) {
        if self[keyPath: path] != value { self[keyPath: path] = value }
    }

    // MARK: Text

    /// « 1:05:09 », « 4:07 ».
    static func clock(_ seconds: Double) -> String {
        let total = Int(max(0, seconds.isFinite ? seconds : 0))
        let h = total / 3600, m = total / 60 % 60, s = total % 60
        return h > 0 ? String(format: "%d:%02d:%02d", h, m, s) : String(format: "%d:%02d", m, s)
    }

    /// At least one chapter has a real name: the chapter list is offered (« Chapter 1 »… alone stay on the bar).
    var hasNamedChapters: Bool {
        chapters.contains { !Timeline.isNumbered($0.name) }
    }

    private func followChapter() {
        let now = chapters.lastIndex { $0.start <= time + 0.25 } ?? 0
        if now != chapterNow { chapterNow = now }
    }

    /// The chapter at this moment, by its name.
    func chapter(at seconds: Double) -> String? {
        chapters.last { $0.start <= seconds }?.name
    }

    /// Under the finger: the passage and where it ends (« Intro · until 2:35 »), else the chapter.
    func barText(at seconds: Double) -> String? {
        if let arrived, seconds > arrived { return LivePlay.notHere(nil) }
        return Timeline.barText(barPassages, at: seconds, end: duration) ?? chapter(at: seconds)
    }

    private static let controlsStay = ProcessInfo.processInfo.arguments.contains("-mira-controls-stay")
}

#if DEBUG
extension PlayerModel {
    /// For the UI tests' captures only: what a finger holds, which a test cannot hold while it captures the screen
    /// (the timeline and its thumbnail, the volume, twice as fast, the padlock), one after the other.
    func showcase() {
        showcaseStep += 1
        switch showcaseStep {
        case 1:
            showControls()
            scrubTime = time
            actions?.scrubbing(true)
            scrubTime = duration * 0.62
        case 2:
            actions?.scrubbing(false)
            show(Level(kind: .volume, value: 0.65))
        case 3:
            level = nil
            boosted = true
        case 4:
            boosted = false
            locked = true
            lockHint = true
        default:
            showcaseStep = 0
            locked = false
            lockHint = false
            showControls()
        }
    }
}
#endif
