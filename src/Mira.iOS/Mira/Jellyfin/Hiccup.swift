import Foundation

/// One reading that failed, or Jellyfin's no: one rule for every page that asks again and again (audit of 2026-12-22,
/// I-1 to I-5: a single failed reading stopped a loop, or froze what a page said).
enum Hiccup {
    /// Jellyfin's own no: signed out, not allowed, or nothing there (a server without Mira's extension). Asking again
    /// changes nothing; anything else (the network, Tailscale hesitating, Jellyfin restarting) may pass.
    static func isRefusal(_ error: Error) -> Bool {
        switch error as? JellyfinError {
        case .unauthorized, .forbidden, .http(404): true
        default: false
        }
    }

    /// Jellyfin isn't there for now: out of reach, too long to answer, or restarting (502 to 504, as its own ping says).
    static func isSilence(_ error: Error) -> Bool {
        switch error as? JellyfinError {
        case .unreachable, .timeout, .tailscale, .http(502), .http(503), .http(504): true
        default: false
        }
    }

    /// Jellyfin answers that there is no such title: deleted since, or no longer in a library this account sees.
    static func isGone(_ error: Error) -> Bool { error as? JellyfinError == .http(404) }

    /// How long to wait after so many readings failed in a row: 3 s, 10 s, then every 30 s.
    static func wait(after misses: Int) -> TimeInterval {
        switch misses {
        case ...1: 3
        case 2: 10
        default: 30
        }
    }
}

/// What a page read again every few seconds says went wrong. A reading that failed is said until the next one that
/// works; what Jellyfin answered to a command stays until the next command goes through.
struct PageTrouble: Equatable {
    private var answer: String?
    private var hiccup: String?

    var text: String? { answer ?? hiccup }

    /// A reading that worked: the hiccup is over.
    mutating func read() { hiccup = nil }

    /// A reading that failed.
    mutating func missed(_ words: String) { hiccup = words }

    /// A command that went through.
    mutating func sent() {
        answer = nil
        hiccup = nil
    }

    /// A command that failed: Jellyfin's answer, or a hiccup on the way as any reading's.
    mutating func failed(_ error: Error, _ words: String) {
        switch error as? JellyfinError {
        case .unreachable, .timeout, .tailscale: hiccup = words
        default: answer = words
        }
    }
}
