import Foundation

/// When the grid of Movies or Shows, already read, is read again in place (LibraryView): the iPhone hears nothing of what
/// is added to Jellyfin while Mira stays open, unlike Windows and the Mac (its LibraryChanged).
struct GridWatch: Equatable {
    /// Back on the page, or on Mira, this long after the last reading: read again, as Home (HomeModel.isStale). Sooner, it
    /// stays as it was (audit I1-1).
    static let fresh: TimeInterval = 60
    /// A download that ended leaves the list at once, but its title comes later: put in its place within 15 s, then shown
    /// by Jellyfin a minute after it was told of it (measured on 12.4). Read at once, then again until it is there.
    static let landing: [TimeInterval] = [0, 60, 120, 240]

    private var readAt: Date?
    /// The cards of what is still coming, as this page last showed them: the list itself is also read by Downloads, where a
    /// title that ended meanwhile is already gone.
    private var coming: Set<String> = []
    /// The readings still owed, each at its time.
    private var owed: [Date] = []

    /// A reading asked at this time was answered: it makes up for all those owed until then.
    mutating func read(asked: Date) {
        readAt = max(readAt ?? asked, asked)
        owed.removeAll { $0 <= asked }
    }

    /// A playback or a mark changed what the grid says, while another page was in front.
    mutating func changed(at now: Date) { owed.append(now) }

    /// What is still coming now: whatever left it since is in the library, or about to be.
    mutating func saw(_ coming: Set<String>, at now: Date) {
        if !self.coming.isSubset(of: coming) { owed += Self.landing.map(now.addingTimeInterval) }
        self.coming = coming
    }

    /// A reading owed has come to its time.
    func due(_ now: Date) -> Bool { owed.contains { $0 <= now } }

    /// Back on the page: read too long ago. Never before its first page, which is being asked.
    func old(_ now: Date) -> Bool { readAt.map { now.timeIntervalSince($0) > Self.fresh } ?? false }
}
