import Foundation
import Observation
import Security
import UIKit

/// « Le foyer » on the iPhone, as on Windows and Mac (ogsas, 2026-11-19: maquette A « Le hall », with the quick switch
/// of C): the iPhone joins a home with the home's password, at the address of its Jellyfin or from a home link
/// (mira://home#…, whose key brings the home's own Tailscale node in, HomeNode), then « Who's watching? » the first
/// time (after that, the last profile opens straight away, HomeStart), a profile's PIN checked by the extension, and the
/// profiles again from a long press on the Settings tab. Each profile is a real Jellyfin session of its account, opened by the extension (/Mira/home), under the home's
/// device id. Never an administrator's account.
@MainActor @Observable
final class Family {
    /// What a page over the app shows.
    enum Stage: Equatable {
        case none
        case hall
        case pin(HomeProfile)
        case join(JoinCard)
    }

    /// The join card: joining the home found at an address typed, or the one a link names.
    struct JoinCard: Equatable {
        var title: String
        var fromLink: Bool
        var heading: String
        var note: String
        var ownLabel: String
        var canJoin: Bool
        var server: URL
        var name: String
        var serverId: String?
        var link: HomeLink?
    }

    /// This iPhone in a home (nil in none): read at the start, kept in the Keychain as it changes.
    private(set) var membership: HomeMembership?
    private(set) var stage = Stage.none
    /// What a page says while something runs (« Opening Sam's profile… »).
    private(set) var busy: String?
    /// What the hall, the PIN or the join card says went wrong, and whether « Try again » helps.
    var said: String?
    private(set) var retry = false
    /// The PIN asked from the switch sheet, over the library: « Back » goes back to it, not to the hall.
    private(set) var pinFromMenu = false
    /// The quick switch's sheet (a long press on the Settings tab).
    var switching = false
    /// The server found at the address typed has a home, and the person chose their own account: not offered again.
    private var declined = false
    /// The device id the extension gives the sessions of a home's profiles (HomeController of Mira.Jellyfin).
    static let devicePrefix = HomeStart.devicePrefix

    @ObservationIgnored weak var app: AppModel?
    let node = HomeNode()
    /// How the home's requests go out (a stand-in in the tests).
    @ObservationIgnored var load: HomeAPI.Load = { try await HomeAPI.session.data(for: $0) }

    init() {
        membership = HomeStore.load()
    }

    var shown: Bool { stage != .none }

    /// The home waiting for a profile, none open here: the way leads to its Jellyfin meanwhile (AppModel.followServer). Not
    /// one joined from a link, which its own node reaches.
    var waiting: HomeMembership? {
        switch stage {
        case .hall, .pin: membership.flatMap { $0.throughTailnet ? nil : $0 }
        case .none, .join: nil
        }
    }

    /// Whether the session of this iPhone is one of the home's profiles (its device id is the home's).
    func isHomeSession(_ session: Session?) -> Bool {
        guard let session, let membership, let device = session.deviceId else { return false }
        return device.hasPrefix(Self.devicePrefix) && WayPlan.same(session.server, membership.server)
    }

    /// The home's API where its Jellyfin is reached now: its address, or through the home's node away from home.
    private func api(_ home: HomeMembership) -> HomeAPI? {
        guard let device = app?.device else { return nil }
        if home.throughTailnet {
            guard let base = node.base(home.server) else { return nil }
            return HomeAPI(base: base, device: device, load: load)
        }
        return HomeAPI(base: home.server, device: device, load: load)
    }

    /// A profile's picture for the hall and the switch sheet.
    func picture(_ profile: HomeProfile) -> URL? {
        guard let membership else { return nil }
        return api(membership)?.picture(profile)
    }

    // MARK: Opening Mira, and the hall

    /// At Mira's start, in a home (HomeStart, « Tout droit sur le dernier profil », ogsas 2026-12-10): the profile open
    /// last time goes on with its session, straight to its Home, the home's profiles read again behind it; « Who's
    /// watching? » the first time, when that profile cannot go on, or at every start once « Ask every time Mira opens »
    /// is on. The home's node carries the profile's Jellyfin when it was joined from a link. Signed in last time with an
    /// account of its own (« I have my own account »): that account opens, as it would without a home; the hall stays in
    /// the switch sheet.
    func start() {
        guard let membership else { return }
        switch HomeStart.at(membership, app?.session) {
        case .ownAccount:
            if let session = app?.session, membership.throughTailnet, WayPlan.same(session.server, membership.server) { node.route(membership.name) }
        case .lastProfile:
            guard membership.throughTailnet else {
                Task { await refresh() }
                return
            }
            node.route(membership.name)
            // Away from home, the profile's Jellyfin is only reached through the home's node: the hall says why when it cannot.
            Task {
                guard await reach(membership, key: nil, hallOnFailure: true) else { return }
                await refresh()
            }
        case .hall:
            if membership.throughTailnet, isHomeSession(app?.session) { node.route(membership.name) }
            showHall()
            Task { await refresh() }
        }
    }

    /// « Ask every time Mira opens », of this iPhone: kept with the home, read at the next start (HomeStart).
    var asksEveryOpening: Bool {
        get { membership?.asksEveryOpening ?? false }
        set {
            guard var home = membership, home.asksEveryOpening != newValue else { return }
            home.askEveryOpening = newValue
            save(home)
        }
    }

    func showHall(_ text: String? = nil, retry: Bool = false) {
        guard let membership else { return }
        pinFromMenu = false
        said = text ?? (membership.profiles.isEmpty ? HomeText.noProfiles : nil)
        self.retry = retry
        stage = .hall
    }

    /// The home's profiles as it says now; the hall says why not when it cannot (the home's node, the network, out of the home).
    /// `opened`: the new link of this home just opened, which brings this iPhone back when it is no longer in it.
    func refresh(opened: HomeLink? = nil) async {
        guard let home = membership else { return }
        if case .hall = stage, said == HomeText.unreachable(home.name) { said = nil; retry = false }
        guard await reach(home, key: nil, opened: opened), let api = api(home) else { return }
        do {
            let now = try await api.profiles(token: home.token)
            guard membership == home else { return }
            var read = home
            read.deviceId = now.deviceId
            read.profiles = now.profiles
            read.current = now.current
            save(read)
            if stage == .hall { showHall() }
        } catch let refused as HomeRefused where refused.kind == .outOfHome {
            await outOfHome(home, api, refused.message, opened: opened)
        } catch let refused as HomeRefused where refused.kind == .noHome {
            hallSays(refused.message, retry: false)
        } catch {
            hallSays(HomeText.unreachable(home.name), retry: true)
        }
    }

    private func hallSays(_ text: String, retry: Bool) {
        guard stage == .hall else { return }
        said = text
        self.retry = retry
    }

    /// The home's Jellyfin reachable: through the home's node when it was joined from a link (the link's key the first
    /// time, then its saved state). False, said on the page shown, when the node cannot take this iPhone there; with
    /// `hallOnFailure` (the last profile opened at Mira's start), said on the hall, shown for it. Signed out while `opened`,
    /// a new link of this home, was opened: that link's card instead, its key to use.
    private func reach(_ home: HomeMembership, key: String?, hallOnFailure: Bool = false, opened: HomeLink? = nil) async -> Bool {
        guard home.throughTailnet || key != nil else { return true }
        // What was under way goes on being said after it (« Opening Sam's profile… »), its buttons still off.
        let before = busy
        if node.relay == nil { busy = HomeText.reaching(home.name) }
        let code = await node.start(key: key, for: home.server)
        busy = before
        guard let code else { return true }
        if let opened, opened.bringsBack(code), stage == .hall {
            askPassword(opened, name: home.name)
            return false
        }
        let text = HomeText.node(code, name: home.name, withKey: key != nil)
        switch stage {
        // The card of a link opened meanwhile (Mira started by it) keeps its own words.
        case let .join(card): if card.link?.key == key { said = text }
        case .none where !hallOnFailure: app?.together.notice = text
        default: showHall(text, retry: code != "needs-login")
        }
        return false
    }

    // MARK: A profile chosen

    /// A tile, or a profile of the switch sheet: the profile open on this iPhone goes on with its session; another one
    /// asks for its PIN when it has one, then the extension opens its session.
    func choose(_ profile: HomeProfile, fromMenu: Bool = false) async {
        guard busy == nil, let home = membership, let app else { return }
        if profile.id == home.current, let session = app.session, session.userId == profile.id, isHomeSession(session) {
            if home.throughTailnet, !(await reach(home, key: nil)) { return }
            stage = .none
            return
        }
        if profile.pin {
            pinFromMenu = fromMenu
            askPin(profile)
            return
        }
        await open(profile, pin: nil)
    }

    func open(_ profile: HomeProfile, pin: String?) async {
        guard busy == nil, let home = membership, let app else { return }
        if case .pin = stage { said = nil }
        busy = Elision.mend(String(localized: "Opening \(profile.name)’s profile…"), profile.name)
        defer { busy = nil }
        guard await reach(home, key: nil), let api = api(home) else { return }
        do {
            let opened = try await api.open(token: home.token, profile: profile.id, pin: pin)
            guard membership == home else { return }
            var now = home
            now.current = profile.id
            now.deviceId = opened.deviceId
            save(now)
            let previous = app.session
            if home.throughTailnet { node.route(home.name) } else { node.route(nil) }
            app.switchSession(Session(server: home.server, serverId: opened.serverId ?? home.serverId ?? "", serverName: home.name, userId: opened.userId,
                                      userName: opened.userName, token: opened.token, deviceId: opened.deviceId),
                              typed: home.throughTailnet ? nil : home.server.absoluteString)
            pinFromMenu = false
            stage = .none
            // Signed in with an account of its own before: that session ends on its Jellyfin, nothing here could end it later.
            if let previous, !(previous.deviceId?.hasPrefix(Self.devicePrefix) ?? false),
               !(WayPlan.same(previous.server, home.server) && previous.userId == opened.userId) {
                let client = JellyfinClient(server: previous.server, device: app.device, token: previous.token, userId: previous.userId)
                Task { await client.signOut() }
            }
        } catch let refused as HomeRefused {
            switch refused.kind {
            case .pinAsked: askPin(profile)
            case .pinWrong: askPin(profile, HomeText.pinLeft(refused.left ?? 0))
            case .pinWait: askPin(profile, HomeText.pinWait(refused.wait ?? 300))
            case .outOfHome: await outOfHome(home, api, refused.message)
            default:
                failed(refused.message)
                await refresh()
            }
        } catch {
            failed(HomeText.unreachable(home.name))
        }
    }

    /// A failure said where the person is: on the PIN page, the hall, the join card, or as a notice from the sheet.
    private func failed(_ text: String) {
        switch stage {
        case .none: app?.together.notice = text
        case .hall: hallSays(text, retry: true)
        default: said = text
        }
    }

    // MARK: The PIN

    private func askPin(_ profile: HomeProfile, _ error: String? = nil) {
        said = error
        stage = .pin(profile)
    }

    func pinBack() {
        said = nil
        // Opened from the switch sheet, over the library: back to it.
        if pinFromMenu, app?.session != nil {
            pinFromMenu = false
            stage = .none
            return
        }
        showHall()
    }

    /// The hall over the library goes away (a profile already open here).
    func closeHall() {
        guard app?.session != nil, isHomeSession(app?.session) || membership == nil else { return }
        stage = .none
    }

    // MARK: Joining

    /// A home link opened in Mira (mira://home#…, from its page): the home's card, its password asked.
    func openLink(_ text: String) {
        guard let link = HomeLink.read(text) else {
            if shown { said = HomeText.linkBroken } else { app?.say(HomeText.linkBroken) }
            return
        }
        // Already in this home: its hall, and this link's card once it says this iPhone is no longer in it.
        if let membership, link.is(membership.serverId) {
            showHall()
            Task { await refresh(opened: link) }
            return
        }
        // One node of the kind per iPhone: the home joined by a link holds it, this one's key would not move it and the
        // card would only say « isn't answering » (audit of 2026-12-22, H-1). Said as a friend's invite says it.
        if !link.expired(), let membership, membership.throughTailnet, !WayPlan.same(link.address, membership.server) {
            app?.friend.refuse(HomeText.join(link.name), HomeText.inHomeAlready)
            return
        }
        askPassword(link, name: link.name)
    }

    /// A home link's card: the home's password, then its key brings this iPhone in.
    private func askPassword(_ link: HomeLink, name: String) {
        let expired = link.expired()
        said = expired ? HomeText.linkExpired(name) : nil
        stage = .join(JoinCard(title: HomeText.join(name), fromLink: true, heading: HomeText.fromLink(name), note: HomeText.fromLinkNote,
                               ownLabel: HomeText.ownAccount, canJoin: !expired, server: link.address, name: name, serverId: link.serverId.isEmpty ? nil : link.serverId, link: link))
    }

    /// The sign-in found a server at the address typed, and it has a home: its password, no account to type (« Use my
    /// own account » goes back to the form). True when the card shows.
    @discardableResult
    func offer(_ found: ServerInfo) async -> Bool {
        guard !declined, membership == nil, let app, app.session == nil, !app.party.shown, case .none = stage else { return false }
        guard await HomeAPI(base: found.address, device: app.device).on() == true, app.session == nil, case .none = stage else { return false }
        said = nil
        stage = .join(JoinCard(title: String(localized: "Sign in"), fromLink: false, heading: HomeText.homeOf(found.name), note: HomeText.foundHere,
                               ownLabel: String(localized: "Use my own account"), canJoin: true, server: found.address, name: found.name, serverId: found.id, link: nil))
        return true
    }

    /// The home no longer knows this iPhone (401): turned off, which only its extension says, there is no password left to
    /// type; otherwise (removed, its password changed, or no answer) the password again, on the card of the link `opened`.
    private func outOfHome(_ home: HomeMembership, _ api: HomeAPI, _ text: String, opened: HomeLink? = nil) async {
        let off = await api.on() == false
        guard membership == home else { return }
        if off {
            await turnedOff(home)
        } else if let opened, !opened.expired() {
            askPassword(opened, name: home.name)
        } else {
            askPasswordAgain(home, text)
        }
    }

    /// The home turned off: forgotten here, then the usual sign-in, which says why. An account of one's own stays open.
    private func turnedOff(_ home: HomeMembership) async {
        await forget(home)
        guard let app else { return }
        // The profile's session ended with the home, on the server.
        if let session = app.session, session.deviceId?.hasPrefix(Self.devicePrefix) == true { app.refused(session.token, atOnce: true) }
        let text = HomeText.turnedOffSignIn(home.name)
        app.say(text)
        if app.session == nil { app.followServer() }
    }

    /// Out of the home (removed, its password changed): the password again, where it was.
    private func askPasswordAgain(_ home: HomeMembership, _ text: String) {
        said = text
        stage = .join(JoinCard(title: HomeText.join(home.name), fromLink: home.throughTailnet, heading: HomeText.homeOf(home.name),
                               note: home.throughTailnet ? HomeText.fromLinkNote : HomeText.foundHere, ownLabel: HomeText.ownAccount, canJoin: true,
                               server: home.server, name: home.name, serverId: home.serverId, link: nil))
    }

    func join(_ password: String) async {
        guard busy == nil, case let .join(card) = stage, app != nil else { return }
        guard !password.isEmpty else {
            said = String(localized: "Type the home’s password.")
            return
        }
        if let link = card.link, link.expired(), membership?.throughTailnet != true {
            said = HomeText.linkExpired(link.name)
            return
        }
        said = nil
        busy = String(localized: "Signing in…")
        defer { busy = nil }
        let through = card.link != nil || (membership?.throughTailnet == true && membership.map { WayPlan.same($0.server, card.server) } == true)
        let trial = HomeMembership(server: card.server, serverId: card.serverId, name: card.name, token: "", deviceId: "", throughTailnet: through)
        if through, !(await reach(trial, key: card.link?.key)) { return }
        guard let api = api(trial) else { return }
        // The Jellyfin the link names, and no other: its own id first.
        let info = await api.serverInfo()
        let id = info?.id
        if let wanted = card.serverId, HomeLink.plain(id ?? "") != HomeLink.plain(wanted) {
            said = id == nil ? HomeText.unreachable(card.name) : HomeText.notThisServer(card.name)
            return
        }
        do {
            let joined = try await api.join(password: password, name: String(localized: "Mira on \(UIDevice.current.model)"))
            // A short link names no server: its own name, read from it.
            let named = card.serverId == nil ? info?.serverName.flatMap { $0.isEmpty ? nil : $0 } : nil
            save(HomeMembership(server: card.server, serverId: id ?? card.serverId, name: named ?? card.name, token: joined.token, deviceId: joined.deviceId,
                                throughTailnet: through, profiles: joined.profiles, current: nil).withChoices(of: membership))
            showHall()
        } catch let refused as HomeRefused {
            said = refused.message
        } catch {
            said = HomeText.unreachable(card.name)
        }
    }

    /// « I have my own account »: the usual sign-in (or the account open), the home left aside (a home of this iPhone stays).
    func ownAccount() {
        // The link of another home set aside: a profile open under its card goes on.
        var profileStays = false
        if case let .join(card) = stage {
            // The home found at the address typed, set aside: not offered again this time (a link's card may come back).
            if !card.fromLink { declined = true }
            profileStays = membership?.isAt(card.server, id: card.serverId) == false
        }
        // From the hall: the sign-in looks for its own server. From the card of a server found, its way stays.
        let fromHall = waiting != nil
        said = nil
        stage = .none
        // The last profile's library is under « Who's watching? » (« Ask every time Mira opens », the home's link opened
        // again): that profile signed out here, or its library would open in place of the sign-in.
        if !profileStays, isHomeSession(app?.session) {
            app?.signOut(hall: false)
            return
        }
        // An account of one's own on the home's Jellyfin may be reached through the home's node: its way stays.
        if app?.session == nil { node.route(nil) }
        if fromHall { app?.followServer() }
    }

    // MARK: Leaving

    /// « Leave this home »: the extension told, the home's node off the tailnet and its state gone, the profile's
    /// session closed here.
    func leave() async {
        guard busy == nil, let home = membership, let app else { return }
        busy = String(localized: "Leaving the home…")
        var told = false
        if await reach(home, key: nil), let api = api(home) { told = await api.leave(token: home.token) }
        await forget(home)
        let text = told ? HomeText.left(home.name) : HomeText.leftHere(home.name)
        // The profile's session was the home's: it ended with the device on the server.
        if let session = app.session, session.deviceId?.hasPrefix(Self.devicePrefix) == true {
            app.signOut()
            app.notice = text
        } else {
            app.say(text)
            app.followServer()
        }
    }

    /// No home on this iPhone any more: its node off the tailnet and its state gone, its pages closed.
    private func forget(_ home: HomeMembership) async {
        if home.throughTailnet { await node.leave() } else { node.route(nil) }
        membership = nil
        HomeStore.delete()
        busy = nil
        said = nil
        stage = .none
    }

    /// The profile's session ended (signed out here, or Jellyfin refused its token): the hall again, unless the sign-in was
    /// asked for (« I have my own account »).
    func sessionClosed(_ text: String? = nil, hall: Bool = true) {
        guard membership != nil else { return }
        node.route(nil)
        var home = membership
        home?.current = nil
        if let home { save(home) }
        if hall { showHall(text) }
    }

    // MARK: Mira on and off the screen

    func foreground() async {
        guard let home = membership, home.throughTailnet, isHomeSession(app?.session) else { return }
        await node.foreground()
    }

    func background(playing: Bool) {
        guard membership?.throughTailnet == true else { return }
        node.background(playing: playing)
    }

    private func save(_ home: HomeMembership) {
        membership = home
        HomeStore.save(home)
    }

    /// The UI tests start from nothing: no home, its node's state gone.
    nonisolated static func reset() {
        HomeStore.delete()
        HomeNode.forget()
    }
}

/// This iPhone's home in the Keychain, readable after the first unlock, on this device only.
enum HomeStore {
    private static var query: [String: Any] {
        [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: "Mira", kSecAttrAccount as String: "home"]
    }

    static func load() -> HomeMembership? {
        var request = query
        request[kSecReturnData as String] = true
        request[kSecMatchLimit as String] = kSecMatchLimitOne
        var found: CFTypeRef?
        guard SecItemCopyMatching(request as CFDictionary, &found) == errSecSuccess, let data = found as? Data else { return nil }
        return try? JSONDecoder().decode(HomeMembership.self, from: data)
    }

    static func save(_ home: HomeMembership) {
        guard let data = try? JSONEncoder().encode(home) else { return }
        delete()
        var item = query
        item[kSecValueData as String] = data
        item[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        SecItemAdd(item as CFDictionary, nil)
    }

    static func delete() {
        SecItemDelete(query as CFDictionary)
    }
}
