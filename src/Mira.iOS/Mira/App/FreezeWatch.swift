import Foundation
import Observation
import Synchronization

/// Watches the main thread from a thread of its own, as InterfaceWatchdog of Mira for Windows and Mac: a small call sent
/// to it every half second must run. None for `frozen` (when the screen stops answering touches for good): a freeze,
/// written once it ends (« Share a report for a problem » lists them); one past `remembered` is written while it lasts
/// (iOS, or the person, may end Mira before it comes back) and said at the next start. Nothing else is written: no
/// title, no address, only what Mira was about (`describe`: opening, playing). Mira off screen is no freeze (iOS stops
/// every thread there): the watch stops with it, and a watch that itself slept far past its half second starts over.
final class FreezeWatch: Sendable {
    static let shared = FreezeWatch()
    static let tick: Duration = .milliseconds(500)
    static let frozen: Duration = .seconds(5)
    static let remembered: Duration = .seconds(15)
    /// Freezes kept, the latest last.
    static let kept = 20

    /// What Mira is about, read on the main thread at each answer (a plain word, never a title).
    @MainActor static var describe: @MainActor () -> String? = { nil }

    private struct State: Sendable {
        var on = false
        /// The watching thread's turn: one from an earlier start stops.
        var turn = 0
        /// When the call on its way to the main thread was sent; nil once it ran.
        var sent: ContinuousClock.Instant?
        var answered = ContinuousClock.now
        var doing: String?
        /// The main thread's longest wait since Mira started.
        var longest: Duration = .zero
    }

    private let state = Mutex(State())

    /// Mira on screen: the watch starts, or goes on.
    func start() {
        let turn: Int? = state.withLock { state in
            guard !state.on else { return nil }
            state.on = true
            state.turn += 1
            state.sent = nil
            state.answered = .now
            return state.turn
        }
        guard let turn else { return }
        let thread = Thread { [self] in watch(turn) }
        thread.name = "Mira freeze watch"
        thread.qualityOfService = .userInitiated
        thread.start()
    }

    /// Mira off screen: iOS stops every thread there, which is no freeze.
    func stop() {
        state.withLock { $0.on = false }
    }

    /// The main thread's longest wait since Mira started.
    var longest: Duration { state.withLock { $0.longest } }

    private func watch(_ turn: Int) {
        let clock = ContinuousClock()
        var last = clock.now
        var since: ContinuousClock.Instant?
        var remembered = false
        while true {
            Thread.sleep(forTimeInterval: 0.5)
            let now = clock.now
            let seen = state.withLock { state in (going: state.on && state.turn == turn, sent: state.sent, answered: state.answered, doing: state.doing) }
            guard seen.going else { return }
            // Mira stood still as a whole (suspended, a debugger): nothing to say about the main thread, asked afresh.
            if now - last > Self.tick * 4 + .seconds(2) {
                last = now
                since = nil
                remembered = false
                state.withLock { state in
                    state.sent = nil
                    state.answered = now
                }
                continue
            }
            last = now
            if let sent = seen.sent {
                let waiting = now - sent
                guard waiting >= Self.frozen else { continue }
                since = sent
                if !remembered, waiting >= Self.remembered {
                    remembered = true
                    Self.note("still not answering after \(Self.seconds(waiting)) s", doing: seen.doing, remember: true)
                }
                continue
            }
            if let start = since {
                Self.note("did not answer for \(Self.seconds(seen.answered - start)) s", doing: seen.doing, remember: false)
                since = nil
                remembered = false
            }
            send(now)
        }
    }

    private func send(_ now: ContinuousClock.Instant) {
        state.withLock { $0.sent = now }
        DispatchQueue.main.async { [self] in
            MainActor.assumeIsolated {
                let doing = FreezeWatch.describe()
                if let longest = answer(doing) { StallMeter.shared.seen(longest) }
            }
        }
    }

    /// The call ran: the main thread's wait, when it is the longest yet.
    private func answer(_ doing: String?) -> Duration? {
        let now = ContinuousClock.now
        return state.withLock { state in
            guard let sent = state.sent else { return nil }
            state.sent = nil
            state.answered = now
            state.doing = doing
            guard now - sent > state.longest else { return nil }
            state.longest = now - sent
            return state.longest
        }
    }

    private static func seconds(_ duration: Duration) -> Int { Int(duration.components.seconds) }

    // MARK: What is kept

    private static var folder: URL { URL.applicationSupportDirectory.appending(path: "Diagnostics", directoryHint: .isDirectory) }
    private static var log: URL { folder.appending(path: "freezes.txt") }
    private static var trouble: URL { folder.appending(path: "last-freeze") }

    /// « 2026-12-02 01:24 Mira did not answer for 7 s, opening ».
    private static func note(_ what: String, doing: String?, remember: Bool) {
        let line = Diagnostics.stamp(Date()) + " Mira " + what + (doing.map { ", " + $0 } ?? "")
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let before = (try? String(contentsOf: log, encoding: .utf8)) ?? ""
        try? adding(line, to: before).write(to: log, atomically: true, encoding: .utf8)
        if remember { try? Data().write(to: trouble) }
    }

    /// The freezes kept with `line` added: the latest `kept`, one a line.
    static func adding(_ line: String, to text: String) -> String {
        let lines = text.split(separator: "\n").map(String.init) + [line]
        return lines.suffix(kept).joined(separator: "\n") + "\n"
    }

    /// The freezes kept, for the report.
    static func lines() -> [String] {
        ((try? String(contentsOf: log, encoding: .utf8)) ?? "").split(separator: "\n").map(String.init)
    }

    /// Whether Mira froze for long last time (`remembered`), said once: the mark goes as it is read.
    static func takeTrouble() -> Bool {
        guard FileManager.default.fileExists(atPath: trouble.path(percentEncoded: false)) else { return false }
        try? FileManager.default.removeItem(at: trouble)
        return true
    }

    /// The UI tests start from nothing.
    static func erase() {
        try? FileManager.default.removeItem(at: folder)
    }
}

/// The main thread's longest wait since Mira started (FreezeWatch), as the views can follow it: Debug builds say it to
/// the UI tests (RootView).
@MainActor @Observable
final class StallMeter {
    static let shared = StallMeter()
    private(set) var longest: Duration = .zero

    func seen(_ longest: Duration) {
        // Each tenth of a second, not each answer: nothing redrawn for the measure itself.
        guard longest - self.longest >= .milliseconds(100) else { return }
        self.longest = longest
    }

    var milliseconds: Int { Int(longest / .milliseconds(1)) }
}
