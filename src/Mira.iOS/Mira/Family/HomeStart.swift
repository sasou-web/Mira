import Foundation

/// What Mira opens at its start on an iPhone of a home (HomeStart.at).
enum HomeOpening: String, Sendable {
    /// « Who's watching? »: the first time, the last profile no longer here, or asked at every opening.
    case hall
    /// The profile open on this iPhone last time, with its saved session: straight to its Home.
    case lastProfile = "last-profile"
    /// Signed in last time with an account of its own (« I have my own account »): that account, as without a home.
    case ownAccount = "own-account"
}

/// « Straight to the last profile » (ogsas, 2026-12-10, « Tout droit sur le dernier profil »), the rule of Windows and
/// the Mac (HomeStart of Core), cases tests/fixtures/home-start.json: « Who's watching? » no longer stands between the
/// iPhone and its library at every opening. The profile open last time opens again with its session (no PIN asked
/// again, as a tap on its own tile never asked one). The hall stays for the first time, for switching (a long press on
/// Settings), when the session or the home says no, and at every opening once « Ask every time Mira opens » is on.
enum HomeStart {
    /// The device id the extension gives the sessions of a home's profiles (HomeController of Mira.Jellyfin).
    static let devicePrefix = "mira-home-"

    /// Whether a saved session is one of the home's profiles (its device id is the home's), not an account of its own.
    static func isProfileSession(_ session: Session?) -> Bool {
        session?.deviceId?.hasPrefix(devicePrefix) ?? false
    }

    /// Whether `profile` goes on with the session saved on this iPhone (no new session, no PIN): it is the profile the
    /// home says this iPhone has open, and the saved session is that account's, on the home's Jellyfin.
    static func resumes(_ home: HomeMembership, _ session: Session?, profile: String) -> Bool {
        guard let session else { return false }
        return profile == home.current && session.userId == profile && WayPlan.same(session.server, home.server)
    }

    static func at(_ home: HomeMembership, _ session: Session?) -> HomeOpening {
        if let session, !isProfileSession(session) { return .ownAccount }
        guard !home.asksEveryOpening, let current = home.current, !current.isEmpty else { return .hall }
        // A profile the home no longer offers (as last read): its session is likely gone with it; the hall says what is left.
        guard home.profiles.contains(where: { $0.id == current }) else { return .hall }
        return resumes(home, session, profile: current) ? .lastProfile : .hall
    }
}
