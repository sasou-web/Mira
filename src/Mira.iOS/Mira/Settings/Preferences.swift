import Foundation
import Observation

/// What Settings changes, kept on this iPhone. The languages, the quality, the intros, the tracks of each series and the
/// titles removed from Continue watching also go to the account's Jellyfin (« Tes choix gardés sur ton Jellyfin »,
/// AccountChoices), as on Mira web, Windows and Mac; resuming, the next episode, mobile data and Home's rows stay this iPhone's.
@MainActor @Observable
final class Preferences {
    // MARK: This iPhone

    /// A title resumes where it was left (otherwise from the start).
    var resume: Bool { didSet { defaults.set(resume, forKey: Keys.resume) } }
    /// « Resume a little earlier », in seconds (0, 5, 10 or 15; resume.json).
    var resumeBack: Int { didSet { defaults.set(resumeBack, forKey: Keys.resumeBack) } }
    /// The next episode starts by itself at the end of one.
    var autoNext: Bool { didSet { defaults.set(autoNext, forKey: Keys.autoNext) } }
    /// « Are you still watching? » (StillWatching): after 3 episodes in a row untouched, the next one waits for an answer.
    var stillWatching: Bool { didSet { defaults.set(stillWatching, forKey: Keys.stillWatching) } }
    /// « Hide spoilers » (Spoilers): episodes not started show a blurred picture and no summary.
    var hideSpoilers: Bool { didSet { defaults.set(hideSpoilers, forKey: Keys.hideSpoilers); Spoilers.on = hideSpoilers } }
    /// « Show missing episodes » (EpisodeShelf): aired episodes the library lacks, between a season's own and as seasons
    /// of their own; off, only those coming. On by default.
    var showMissingEpisodes: Bool { didSet { defaults.set(showMissingEpisodes, forKey: Keys.showMissingEpisodes) } }
    /// Home's rows in order, « - » before one put away (HomeLayout); empty: as Mira shows them.
    var homeRows: String { didSet { defaults.set(homeRows, forKey: Keys.homeRows) } }
    /// The sort chosen on Movies and on Shows, kept from one launch to the next (SavedSorts); empty: each page's default.
    var sorts: String { didSet { defaults.set(sorts, forKey: Keys.sorts) } }
    /// The quality's cap on cellular, a personal hotspot or Low Data Mode: « saver » (by default), « standard », « max »
    /// (PlaybackPlan.mobileCap). This iPhone's: a computer has no mobile data.
    var mobileData: String { didSet { defaults.set(mobileData, forKey: Keys.mobileData) } }
    /// « Keep on this iPhone » goes on over cellular, a personal hotspot or Low Data Mode; off by default: a copy is
    /// the whole film, gigabytes, so it waits for Wi-Fi (Keeper).
    var keepOnMobileData: Bool { didSet { defaults.set(keepOnMobileData, forKey: Keys.keepOnMobileData) } }

    // MARK: Kept on Jellyfin too

    /// « auto », « max », or a bitrate in bits per second.
    var quality: String { didSet { defaults.set(quality, forKey: Keys.quality); changed() } }
    /// The audio languages in order (« jpn,ja,fre,fra,fr… »); nil: the order of this iPhone's language (TrackLanguages).
    var audioLanguages: String? { didSet { defaults.set(audioLanguages, forKey: Keys.audio); changed() } }
    var subtitleLanguages: String? { didSet { defaults.set(subtitleLanguages, forKey: Keys.subtitles); changed() } }
    /// Openings and recaps skipped without a touch.
    var autoSkip: Bool { didSet { defaults.set(autoSkip, forKey: Keys.autoSkip); changed() } }
    /// The tracks chosen for each series (AccountChoices.track), oldest first, for its next episodes; per account.
    private(set) var seriesTracks: [(id: String, track: JSONValue)] = []
    /// The films and series taken out of Continue watching, with when (ms); per account.
    private(set) var hidden: [String: Double] = [:]

    /// Told of each change of what goes to Jellyfin (a look at Jellyfin 2 s later).
    @ObservationIgnored var onChange: (() -> Void)?
    @ObservationIgnored private var applying = false
    @ObservationIgnored private let defaults = UserDefaults.standard
    @ObservationIgnored private(set) var account: String?

    static let resumeBackChoices = [0, 5, 10, 15]
    static let qualities = ["auto", "max", "20000000", "10000000", "6000000", "3000000", "1500000"]

    /// The line of the sorts kept, as a page opening reads it before the app's model is at hand (LibraryView's init).
    nonisolated static var savedSorts: String { UserDefaults.standard.string(forKey: "mira.sorts") ?? "" }

    init() {
        resume = defaults.object(forKey: Keys.resume) as? Bool ?? true
        resumeBack = defaults.object(forKey: Keys.resumeBack) as? Int ?? 5
        autoNext = defaults.object(forKey: Keys.autoNext) as? Bool ?? true
        stillWatching = defaults.object(forKey: Keys.stillWatching) as? Bool ?? true
        hideSpoilers = defaults.bool(forKey: Keys.hideSpoilers)
        showMissingEpisodes = defaults.object(forKey: Keys.showMissingEpisodes) as? Bool ?? true
        homeRows = defaults.string(forKey: Keys.homeRows) ?? ""
        sorts = Self.savedSorts
        mobileData = defaults.string(forKey: Keys.mobileData).flatMap { PlaybackPlan.mobileChoices.contains($0) ? $0 : nil } ?? "saver"
        keepOnMobileData = defaults.bool(forKey: Keys.keepOnMobileData)
        quality = defaults.string(forKey: Keys.quality) ?? "auto"
        audioLanguages = defaults.string(forKey: Keys.audio)
        subtitleLanguages = defaults.string(forKey: Keys.subtitles)
        autoSkip = defaults.bool(forKey: Keys.autoSkip)
        Spoilers.on = hideSpoilers
    }

    var audioOrder: String { audioLanguages ?? AccountChoices.defaultAudioLanguages(TrackLanguages.start) }
    var subtitleOrder: String { subtitleLanguages ?? AccountChoices.defaultSubtitleLanguages(TrackLanguages.start) }
    /// Whether the tracks are wanted in French: which releases of TorLink's results go first.
    var prefersFrench: Bool { TrackLanguages.inFrench(audio: audioOrder, subtitles: subtitleOrder) }
    /// The languages listened in: a dub alone in any other goes last.
    var spokenLanguages: [String] { TrackLanguages.spoken(audioOrder) }

    private func changed() { if !applying { onChange?() } }

    // MARK: The account's

    /// The account signed in: its series' tracks and its titles removed, read from this iPhone; and its settings when
    /// the ones here were another account's.
    func use(account: String?) {
        self.account = account
        applying = true
        defer { applying = false }
        seriesTracks = []
        hidden = [:]
        guard let account else { return }
        let applied = defaults.string(forKey: Keys.document(account)).map { AccountChoices.apply(.string($0)) }
        // The settings kept on Jellyfin are this iPhone's for one account at a time: another account opened here (a
        // profile of the home, another sign-in) takes its own, as this iPhone last kept them, or Mira's when it has none
        // here yet; never those the account before left, which its next look at Jellyfin sent as its own (audit I1-3).
        let owner = defaults.string(forKey: Keys.settingsAccount)
        defaults.set(account, forKey: Keys.settingsAccount)
        if let owner, owner != account { take(applied?.settings ?? [:]) }
        seriesTracks = applied?.tracks ?? []
        hidden = applied?.hidden ?? [:]
    }

    /// An account's settings on this iPhone (Mira's for those it never changed).
    private func take(_ settings: [String: JSONValue]) {
        audioLanguages = settings["audioLanguages"]?.string
        subtitleLanguages = settings["subtitleLanguages"]?.string
        autoSkip = settings["autoSkip"]?.bool ?? false
        switch settings["quality"] {
        case let .string(value)?: quality = value
        case let .number(value)?: quality = String(Int(value))
        default: quality = "auto"
        }
    }

    /// The tracks last chosen for a series.
    func tracks(for series: String?) -> JSONValue? {
        guard let series else { return nil }
        return seriesTracks.last { $0.id == series }?.track
    }

    /// Tracks chosen for a series: its next episodes start with the same languages, here and on the other devices.
    func remember(_ track: JSONValue, for series: String) {
        let track = AccountChoices.track(track)
        if tracks(for: series) == track { return }
        seriesTracks.removeAll { $0.id == series }
        seriesTracks.append((id: series, track: track))
        if seriesTracks.count > 100 { seriesTracks.removeFirst(seriesTracks.count - 100) }
        changed()
    }

    /// A film or series taken out of Continue watching (its id, or its series' for an episode), or put back.
    func hide(_ group: String, _ hide: Bool) {
        if hide { hidden[group] = Date().timeIntervalSince1970 * 1000 } else { hidden[group] = nil }
        changed()
    }

    /// What this iPhone uses now, as AccountChoices.capture reads it.
    var local: AccountChoices.Local {
        var settings: [String: JSONValue] = [
            "audioLanguages": .string(audioOrder), "subtitleLanguages": .string(subtitleOrder), "autoSkip": .bool(autoSkip),
        ]
        settings["quality"] = Double(quality).map { JSONValue.number($0) } ?? .string(quality)
        return AccountChoices.Local(settings: settings, tracks: Dictionary(seriesTracks.map { ($0.id, $0.track) }, uniquingKeysWith: { $1 }), hidden: hidden)
    }

    /// The document of choices of this iPhone for the account, with the time of each.
    func document() -> JSONValue? { account.flatMap { defaults.string(forKey: Keys.document($0)) }.map(JSONValue.string) }

    func keep(_ doc: AccountChoices.Document) {
        guard let account else { return }
        defaults.set(JSONValue.object(doc).text, forKey: Keys.document(account))
    }

    /// What the account's Jellyfin brought, in this iPhone's settings (no new look at Jellyfin for them).
    func apply(_ doc: AccountChoices.Document) {
        let used = AccountChoices.apply(.object(doc))
        applying = true
        defer { applying = false }
        if let value = used.settings["audioLanguages"]?.string, value != audioOrder { audioLanguages = value }
        if let value = used.settings["subtitleLanguages"]?.string, value != subtitleOrder { subtitleLanguages = value }
        if let value = used.settings["autoSkip"]?.bool, value != autoSkip { autoSkip = value }
        switch used.settings["quality"] {
        case let .string(value)?: if value != quality { quality = value }
        case let .number(value)?: if String(Int(value)) != quality { quality = String(Int(value)) }
        default: break
        }
        if used.tracks.map(\.id) != seriesTracks.map(\.id) || used.tracks.map(\.track) != seriesTracks.map(\.track) { seriesTracks = used.tracks }
        if used.hidden != hidden { hidden = used.hidden }
    }

    /// Signed out: the account's document goes with it.
    func forget(account: String) {
        defaults.removeObject(forKey: Keys.document(account))
        if self.account == account { use(account: nil) }
    }

    private enum Keys {
        static let resume = "mira.resume"
        static let resumeBack = "mira.resumeBack"
        static let autoNext = "mira.autoNext"
        static let stillWatching = "mira.stillWatching"
        static let hideSpoilers = "mira.hideSpoilers"
        static let showMissingEpisodes = "mira.showMissingEpisodes"
        static let homeRows = "mira.homeRows"
        static let sorts = "mira.sorts"
        static let mobileData = "mira.mobileData"
        static let keepOnMobileData = "mira.keepOnMobileData"
        static let quality = "mira.quality"
        static let audio = "mira.audioLanguages"
        static let subtitles = "mira.subtitleLanguages"
        static let autoSkip = "mira.autoSkip"
        /// The account whose settings this iPhone holds now.
        static let settingsAccount = "mira.settingsAccount"
        static func document(_ account: String) -> String { "mira.choices.\(account)" }
    }
}

extension JellyfinClient {
    /// Mira's display preferences of the account (« mira » of the client « mira »), whole: sent back whole, since
    /// Jellyfin replaces them all.
    func choices() async throws -> JSONValue {
        let data = try await send("GET", "DisplayPreferences/mira", ["userId": userId, "client": "mira"])
        do { return try JSONDecoder().decode(JSONValue.self, from: data) } catch { throw JellyfinError.notJellyfin }
    }

    func saveChoices(_ preferences: JSONValue) async throws {
        let body = try JSONEncoder().encode(preferences)
        try await send("POST", "DisplayPreferences/mira", ["userId": userId, "client": "mira"], body: body)
    }

    /// A title's resume point, set by hand: 0 when it is taken out of Continue watching, as on Mira web.
    func setPosition(_ itemId: String, ticks: Int64) async throws {
        let body = try JSONSerialization.data(withJSONObject: ["PlaybackPositionTicks": max(0, ticks)])
        try await send("POST", "UserItems/\(itemId)/UserData", ["userId": userId], body: body)
    }
}

/// The look at Jellyfin: what changed here goes, what changed on the other devices comes (account-choices.js).
@MainActor
final class ChoicesSync {
    private let preferences: Preferences
    private var running: Task<Void, Never>?
    /// The look asked for while another one was under way: with the account it is for (a profile switched meanwhile).
    private var next: JellyfinClient?
    private var soonTask: Task<Void, Never>?
    private var lastAt = Date.distantPast

    init(preferences: Preferences) { self.preferences = preferences }

    /// A change here goes a moment later: several together go at once.
    func soon(_ client: @escaping @MainActor () -> JellyfinClient?, after delay: Duration = .seconds(2)) {
        soonTask?.cancel()
        soonTask = Task { [weak self] in
            try? await Task.sleep(for: delay)
            guard !Task.isCancelled, let client = client() else { return }
            self?.run(client)
        }
    }

    /// Back on the screen after a while: what changed on the other devices meanwhile.
    func lookAgain(_ client: @escaping @MainActor () -> JellyfinClient?) {
        if Date().timeIntervalSince(lastAt) > 60 { soon(client, after: .zero) }
    }

    func stop() {
        soonTask?.cancel()
        next = nil
        lastAt = .distantPast
    }

    /// Never throws: Jellyfin not answering keeps what changed here, with its time, for the next look.
    func run(_ client: JellyfinClient) {
        if running != nil { next = client; return }
        let account = client.userId
        lastAt = Date()
        running = Task { [weak self] in
            guard let self else { return }
            let now = { Date().timeIntervalSince1970 * 1000 }
            let doc = AccountChoices.capture(preferences.document(), preferences.local, now: now())
            preferences.keep(doc)
            if let fetched = try? await client.choices(), preferences.account == account {
                var whole = fetched.object ?? [:]
                let custom = whole["CustomPrefs"]?.object ?? [:]
                let remote = custom[AccountChoices.preference] ?? .null
                // A choice made here while Jellyfin answered counts too.
                let merged = AccountChoices.merge(.object(AccountChoices.capture(.object(doc), preferences.local, now: now())), remote)
                preferences.apply(merged)
                preferences.keep(merged)
                if AccountChoices.differs(.object(merged), remote) {
                    var shared = merged
                    shared["seen"] = nil
                    var prefs = custom
                    prefs[AccountChoices.preference] = .string(JSONValue.object(shared).text)
                    whole["CustomPrefs"] = .object(prefs)
                    try? await client.saveChoices(.object(whole))
                }
            }
            running = nil
            if let next {
                self.next = nil
                run(next)
            }
        }
    }
}
