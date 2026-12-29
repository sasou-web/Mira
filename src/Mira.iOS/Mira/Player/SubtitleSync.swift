import Foundation

/// « Sync automatically » (mockup A, ogsas 2026-12-05), as on Windows and the Mac (Core's SubtitleSyncText): Mira's
/// extension aligns the subtitles on screen on a few minutes of the video around where it is (another text track of the
/// file, else its sound, on the server) and answers a shift and a speed, which Mira's own drawing of them applies.
struct SubtitleSyncAnswer: Decodable, Sendable, Equatable {
    let confident: Bool
    let changes: Bool
    /// Seconds: the lines show at time × ratio + shift.
    let shift: Double
    let ratio: Double
    let kind: String?
    /// Why nothing was found: « no-lines », « no-reference », « no-speech ».
    let reason: String?
}

/// Where « Sync the season » (Windows and the Mac) found a track of a title belongs, kept on Jellyfin by Mira's extension
/// (`GET Mira/subtitles/sync/kept`): Jellyfin's index of the track, time × ratio + shift.
struct KeptSubtitleSync: Decodable, Sendable {
    let stream: Int
    let shift: Double
    let ratio: Double

    var answer: SubtitleSyncAnswer { SubtitleSyncAnswer(confident: true, changes: true, shift: shift, ratio: ratio, kind: nil, reason: nil) }
}

enum SubtitleSync {
    /// Worth applying: a tenth of a second or more from where they are (`delay`, `speed`), or another speed.
    static func moves(_ answer: SubtitleSyncAnswer, delay: Double = 0, speed: Double = 1) -> Bool {
        answer.confident && (abs(answer.shift - delay) >= 0.1 || abs(answer.ratio - speed) > 1e-6)
    }

    /// What the picture says of the answer, and whether the subtitles moved (then « Undo » goes with it).
    /// The answer is where the lines belong in the file; said from where the player has them now (Delay already used).
    static func said(_ answer: SubtitleSyncAnswer, delay: Double = 0, speed: Double = 1) -> (text: String, moved: Bool) {
        if answer.confident, !moves(answer, delay: delay, speed: speed) { return (String(localized: "Subtitles already match the dialogue."), false) }
        if answer.confident { return (moved(answer, delay: delay, speed: speed), true) }
        switch answer.reason {
        case "no-reference": return (String(localized: "Jellyfin couldn’t read this video’s sound. Nothing changed."), false)
        case "no-lines": return (String(localized: "These subtitles have no lines to match. Nothing changed."), false)
        default: return (String(localized: "Couldn’t match these subtitles to the dialogue. Nothing changed."), false)
        }
    }

    /// « Subtitles moved 1.4 s later », « … and stretched to fit » for another speed.
    static func moved(_ answer: SubtitleSyncAnswer, delay: Double = 0, speed: Double = 1) -> String {
        let shift = answer.shift - delay
        let stretched = abs(answer.ratio - speed) > 1e-6
        if abs(shift) < 0.05 { return String(localized: "Subtitles stretched to the video’s speed.") }
        let seconds = abs(shift).formatted(.number.precision(.fractionLength(1)))
        switch (shift > 0, stretched) {
        case (true, false): return String(localized: "Subtitles moved \(seconds) s later.")
        case (false, false): return String(localized: "Subtitles moved \(seconds) s earlier.")
        case (true, true): return String(localized: "Subtitles moved \(seconds) s later and stretched to fit.")
        case (false, true): return String(localized: "Subtitles moved \(seconds) s earlier and stretched to fit.")
        }
    }
}

/// The line « Sync automatically » puts on the picture: while it listens, then what it found, with « Undo » when it moved them.
/// Subtitles added by someone else while the title plays (NewSubtitles) are said there too, with « Show ».
struct SyncLine: Equatable, Sendable {
    let text: String
    var working = false
    var undo = false
    /// The subtitle file « Show » turns on, by its path on the server.
    var show: String?
}
