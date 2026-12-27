import Foundation
import Observation
import Security
import UIKit

/// The account this iPhone is signed in with: the server, who, and the session's token.
struct Session: Codable, Sendable, Hashable {
    var server: URL
    var serverId: String
    var serverName: String
    var userId: String
    var userName: String
    var token: String
    /// The account's proof key from Mira's extension (ServerProof), learned once a way reaches Jellyfin: what Jellyfin
    /// found at another address of the home network must sign with before the token goes there.
    var proofKey: String? = nil
    /// The device id this session was opened under, when it is not this installation's: a profile of « Le foyer »,
    /// opened by Mira's extension under the home's device id (mira-home-…).
    var deviceId: String? = nil

    /// What the way to Jellyfin asks of a server found elsewhere (nil without the key).
    var wayProof: Way.Proof? { proofKey.map { Way.Proof(user: userId, key: $0) } }

    /// The same session under the account's new name, when Jellyfin's administrator renamed it; nil while it is the same.
    func renamed(_ account: AccountInfo) -> Session? {
        guard account.id == userId, let name = account.name, !name.isEmpty, name != userName else { return nil }
        var session = self
        session.userName = name
        return session
    }
}

/// What the whole app shares: the session, kept in the Keychain (only on this iPhone, never in a backup), and this
/// installation's device id.
@MainActor @Observable
final class AppModel {
    private(set) var session: Session?
    /// Sessions opened since Mira started: the tabs start afresh with each, the same account's included.
    private(set) var openings = 0
    /// Said once on the sign-in screen when Jellyfin ended the session (401).
    var notice: String?
    /// A QR code of « Mira on your iPhone » (Windows, Mac) opened while signed out: the sign-in screen fills it in.
    var connectLink: ConnectLink?
    let device: DeviceIdentity
    /// The title playing, in Mira's player, reduced over the tabs, or in Picture in Picture.
    private(set) var player: PlayerSession?
    /// The title playing reduced to the bar over the tabs (MiniPlayer).
    private(set) var minimizedPlayer: PlayerSession?
    /// Why a title could not play, said over the page it was started from.
    var playerMessage: String?
    /// A title asked to play over the group's other title: what Mira asks first (MainView's question), naming the
    /// group's title.
    var replacing: GroupReplace?
    /// A collection's page to open in the tab shown (« View collection » after Add to a collection…): MainView takes it.
    var shownCollection: ShelfRoute?
    /// The title that could not play, for « Try again » (Jellyfin back, Tailscale awake): from where it failed.
    var retry: PlaybackRetry?
    /// « Watch together »: the group this iPhone is in, Jellyfin's SyncPlay.
    let together = Together()
    /// « Ta party » of another Jellyfin, joined as its guest: while it lasts, `client` is the guest's.
    let party = Party()
    /// The sleep timer, chosen on a title's page, read by the player it opens.
    var sleep = SleepTimer()
    /// Settings, some of them kept on the account's Jellyfin too (choices).
    let preferences: Preferences
    let choices: ChoicesSync
    /// What is new in the series followed, said when Mira opens (NewEpisodes).
    let newEpisodes = NewEpisodesWatch()
    /// Mira's opening, over everything until Home is drawn (OpeningView).
    let opening = Opening()
    /// « Keep on this iPhone »: films and episodes to watch without Jellyfin.
    let keeper = Keeper()
    /// « Le foyer »: the home this iPhone is in, « Who's watching? » and its profiles.
    let family: Family
    /// A friend's invite (mira://join#…): its page, then the wait for the friend to let this iPhone in.
    let friend = FriendInvite()
    /// « Anime lists »: the account's AniList and MyAnimeList, kept by Mira's extension.
    let lists = AnimeLists()
    /// The titles still downloading to the server PC, and the one playing while it comes.
    let arriving = ArrivingDownloads()
    /// Why Jellyfin refused to mark a title watched or a favorite.
    var actionMessage: String?
    /// What this account may do with collections (TitleCollections), read once from Users/Me for the account signed in.
    private(set) var collectionRights: (user: String, rights: TitleCollections.Rights)?
    @ObservationIgnored private var collectionRightsAsked: String?
    /// Bumped when a title stops or another one starts, or is marked watched or a favorite: every page reads Jellyfin again.
    private(set) var playback = 0
    /// The last measure of the connection to Jellyfin (bits per second), kept an hour.
    @ObservationIgnored private var measure: (at: Date, speed: Double, server: URL, way: WayPlan.Kind?)?
    /// Built-in Tailscale: Jellyfin away from home without Tailscale's app.
    let tailnet: Tailnet
    /// The way to Jellyfin taken now (Way), and what to say while there is none.
    private(set) var way: WayPlan.Route?
    private(set) var wayHint: WayPlan.Hint?
    @ObservationIgnored private let network = NetworkWatch()
    /// What the connection costs now (cellular, a personal hotspot, Low Data Mode): the quality's cap.
    private(set) var cost = NetworkWatch.Cost()
    @ObservationIgnored private var costSettling: Task<Void, Never>?
    @ObservationIgnored private var inBackground = false
    /// The session's token Jellyfin refused while a title played: ended once the player has closed or is reduced (`refused`).
    @ObservationIgnored private var refusedWhilePlaying: String?
    /// Players closed whose stop Jellyfin has not heard yet (Built-in Tailscale stays on for it).
    @ObservationIgnored private var closing = 0
    /// Mira froze for long last time (FreezeWatch): said once the opening has gone.
    @ObservationIgnored var frozeLastTime = false

    init() {
        let preferences = Preferences()
        self.preferences = preferences
        choices = ChoicesSync(preferences: preferences)
        let defaults = UserDefaults.standard
        // The UI tests start from nothing: no account, no address typed before.
        let arguments = ProcessInfo.processInfo.arguments
        if arguments.contains("-mira-reset") {
            SessionStore.delete()
            defaults.removeObject(forKey: Keys.lastServer)
            HomeCache.clearAll()
            Tailnet.reset()
            Way.forgetAll()
            KeptStore.erase(keeping: nil)
            defaults.removeObject(forKey: "mira.tailnet.outageHidden")
            Family.reset()
            FriendInvite.reset()
            FreezeWatch.erase()
        }
        frozeLastTime = FreezeWatch.takeTrouble()
        family = Family()
        // Once the UI tests' reset is done: it reads whether it is on.
        tailnet = Tailnet()
        var id = defaults.string(forKey: Keys.deviceId) ?? ""
        if id.isEmpty {
            id = UUID().uuidString.lowercased()
            defaults.set(id, forKey: Keys.deviceId)
        }
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0.0.0"
        device = DeviceIdentity(id: id, name: UIDevice.current.model, version: version)
        session = SessionStore.load()
        together.app = self
        party.app = self
        keeper.app = self
        family.app = self
        // In a home: « Who's watching? » first, its node carrying the profile's Jellyfin when it came from a link.
        family.start()
        friend.app = self
        lists.app = self
        arriving.app = self
        // A wait for a friend's « Let in » goes on; a friend's session has the node carry its Jellyfin.
        friend.start()
        JellyfinClient.refused = { [weak self] token in self?.refused(token) }
        keeper.use(session, alsoKeeping: homeAccounts(session))
        preferences.use(account: session?.userId)
        preferences.onChange = { [weak self] in self?.choices.soon { [weak self] in self?.ownClient } }
        // The UI tests reach the stand-in Jellyfin only through Built-in Tailscale, though it is on this Mac.
        var only: Set<WayPlan.Kind>?
        #if DEBUG
        if arguments.contains("-mira-way-builtin") { only = [.builtIn] }
        #endif
        followServer()
        Task { [weak self, only] in
            await Way.shared.setup(readTailnet: { await TailscaleLibrary.snapshot() }, onChange: { route, hint in
                Task { @MainActor in self?.wayChanged(route, hint) }
            }, only: only)
            await Way.shared.wake()
        }
        network.start { [weak self] network, interface, cost in
            Task { await Way.shared.network(network) }
            if let interface { Task { await TailscaleLibrary.network(interface) } }
            // No connection says nothing of the next one's cost.
            if network != .none { Task { @MainActor in self?.costChanged(cost) } }
        }
        Task { await tailnet.start() }
        // The main thread watched from the start: a freeze is written, a long one said at the next start.
        FreezeWatch.describe = { [weak self] in
            guard let self else { return nil }
            if opening.phase != .gone { return "opening" }
            return player == nil ? nil : "playing"
        }
        FreezeWatch.shared.start()
    }

    /// The way leads to the Jellyfin signed in to; at « Who's watching? » with no profile open, to the home's, at its
    /// addresses known (the box may have given its PC another one since this iPhone joined).
    func followServer() {
        if let session {
            Way.select(session.server, id: session.serverId, proof: session.wayProof)
        } else {
            let home = family.waiting
            Way.select(home?.server, id: home?.serverId)
        }
    }

    private func wayChanged(_ route: WayPlan.Route?, _ hint: WayPlan.Hint?) {
        // A way to Jellyfin again: the copies that wait go on, what was watched here is told.
        if route != nil, route != way { keeper.resume() }
        if route != nil {
            learnProof()
            learnName()
        }
        if route != way { way = route }
        if hint != wayHint { wayHint = hint }
    }

    /// Mira back on screen: Built-in Tailscale started again (or its relay checked), the way to Jellyfin looked at.
    func foreground() {
        let wasAway = inBackground
        inBackground = false
        FreezeWatch.shared.start()
        guard wasAway else { return }
        Task {
            await tailnet.foreground(playing: player != nil || keeper.busy)
            await family.foreground()
            await friend.foreground()
            await Way.shared.wake()
            keeper.resume()
        }
    }

    /// Mira off screen: its Tailscale nodes stop, unless a title plays on (Picture in Picture, AirPlay) or copies are
    /// being kept on this iPhone.
    func background() {
        inBackground = true
        FreezeWatch.shared.stop()
        keeper.background()
        // A player closing still tells Jellyfin where it stopped, on the way it has.
        leaveNetworks(playing: player != nil || closing > 0 || keeper.busy)
    }

    /// The copies all fetched (or stopped) while Mira is off screen: Built-in Tailscale stops now.
    func keepingEnded() { nothingLeft() }

    /// Off screen, the last thing that kept Mira going has ended: every node stops, the home's or a friend's as well
    /// (I-1 of the 2026-12-21 analysis: only the person's own did, the other one stayed on).
    private func nothingLeft() {
        if inBackground, player == nil, closing == 0, !keeper.busy { leaveNetworks(playing: false) }
    }

    /// Mira's nodes as it leaves the screen: Built-in Tailscale, and the home's or a friend's.
    private func leaveNetworks(playing: Bool) {
        tailnet.background(playing: playing)
        family.background(playing: playing)
        friend.background(playing: playing)
    }

    /// What is new in the series followed: at the start, and back after 15 minutes away.
    func lookForNewEpisodes(comingBack: Bool = false) async {
        guard let client, let account = newsAccount else { return }
        await newEpisodes.look(client, account: account, comingBack: comingBack) { [weak self] in self?.newsAccount }
    }

    /// Whose new episodes can be said now: nobody's behind « Who's watching? » (said there, they went by unseen and were
    /// never said again) nor at a friend's party.
    var newsAccount: String? { party.guest == nil && !family.shown ? session?.userId : nil }

    /// The account's choices compared with its Jellyfin: at the start, and back on the screen after a while.
    func syncChoices(lookAgain: Bool = false) {
        guard party.guest == nil else { return }
        if lookAgain { choices.lookAgain { [weak self] in self?.ownClient } } else if let client { choices.run(client) }
    }

    /// This iPhone's account on its Jellyfin; a friend's party's guest instead while this iPhone is one.
    var client: JellyfinClient? {
        if party.guest != nil { return party.client(device) }
        return session.map { JellyfinClient(server: $0.server, device: deviceFor($0), token: $0.token, userId: $0.userId) }
    }

    /// The kept copies' folders of the home's profiles, while this session is one of them: switching keeps them.
    func homeAccounts(_ session: Session?) -> Set<String> {
        guard let session, family.isHomeSession(session), let home = family.membership else { return [] }
        return Set(home.profiles.map { KeptStore.account(serverId: session.serverId, userId: $0.id) })
    }

    /// How this iPhone introduces itself for a session: a profile of the home under the home's device id.
    func deviceFor(_ session: Session) -> DeviceIdentity {
        guard let id = session.deviceId, !id.isEmpty else { return device }
        return DeviceIdentity(id: id, name: device.name, version: device.version)
    }

    /// This iPhone's own account, for what is kept on its Jellyfin (choices): none while a friend's party's guest.
    var ownClient: JellyfinClient? { party.guest == nil ? client : nil }

    /// Becoming a friend's party's guest: this iPhone's own account let go (its session stays on its Jellyfin, and
    /// comes back on leaving the party), its title and its group closed here.
    func becomingGuest() {
        player?.close()
        arriving.leave()
        together.signedOut()
        choices.stop()
        newEpisodes.dismiss()
        keeper.stop()
    }

    /// Out of a friend's party: this iPhone's own account again, every page read again.
    func leftGuest() {
        playback += 1
        keeper.resume()
    }

    var lastServer: String { UserDefaults.standard.string(forKey: Keys.lastServer) ?? "" }

    /// Said where it is seen: over the tabs, or on the sign-in page while no account is open (it waited unseen, then came out
    /// at the next sign-in).
    func say(_ text: String) {
        if session == nil { notice = text } else { together.notice = text }
    }

    /// A mira:// link: a QR code of « Mira on your iPhone » (mira://connect), a group (mira://ensemble), a home link
    /// (mira://home#…), or a party.
    func open(_ url: URL) async {
        // The short link (miracinema.app/join): a friend's invite, or a home's.
        if JoinLink.isJoinLink(url.absoluteString) || url.host()?.lowercased() == "join" {
            if let link = JoinLink.read(url.absoluteString), link.kind == .friend {
                friend.openLink(link)
            } else {
                family.openLink(url.absoluteString)
            }
            return
        }
        if HomeLink.isHomeLink(url.absoluteString) || url.host()?.lowercased() == "home" {
            family.openLink(url.absoluteString)
            return
        }
        // A site's sign-in opened outside the sheet of Settings → Anime lists: the server only takes one asked for here.
        if let back = AnimeReturn.read(url.absoluteString) {
            await lists.finish(back)
            return
        }
        if url.host()?.lowercased() == "ensemble" {
            await together.openGroup(url)
            return
        }
        guard url.host()?.lowercased() == "connect" else {
            await together.openParty(url)
            return
        }
        guard let link = ConnectLink.parse(url) else {
            say(String(localized: "Mira can’t open this link."))
            return
        }
        guard let session else {
            connectLink = link
            return
        }
        // Signed in: the same server's addresses are learnt; another server waits until this account signs out.
        if let found = await link.find(), found.id.lowercased().filter({ $0 != "-" }) == session.serverId.lowercased().filter({ $0 != "-" }) {
            await Way.shared.teach(link.addresses, id: session.serverId)
            together.notice = Elision.mend(String(localized: "Mira knows \(session.serverName)’s addresses now, at home and away."), session.serverName)
        } else {
            together.notice = String(localized: "You’re signed in to \(session.serverName). To use another server, sign out in Settings first.")
        }
    }

    /// The account's proof key, asked of Mira's extension once per launch while it is missing (the extension absent or
    /// older: asked again at the next launch).
    private var proofAsked = false
    private func learnProof() {
        guard !proofAsked, party.guest == nil, let session, session.proofKey == nil, let client = ownClient else { return }
        proofAsked = true
        Task { [weak self] in
            struct Answer: Decodable, Sendable { let key: String }
            guard let answer = try? await client.get("Mira/proof/key", as: Answer.self), Data(base64Encoded: answer.key)?.count == 32,
                  let self, var current = self.session, current.token == session.token else { return }
            current.proofKey = answer.key
            SessionStore.save(current)
            self.session = current
            Way.select(current.server, id: current.serverId, proof: current.wayProof)
        }
    }

    /// Renamed on Jellyfin since it signed in here: its new name in Settings, and kept with the session. « Watch together »
    /// looks for this account by its name among the group's, and took it for someone else under the old one. Asked once per
    /// session and launch; Settings, which reads the account, learns it too.
    @ObservationIgnored private var nameAsked: String?
    private func learnName() {
        guard party.guest == nil, let token = session?.token, nameAsked != token, let client = ownClient else { return }
        nameAsked = token
        Task { [weak self] in
            if let me = try? await client.me() { self?.learned(me, token: token) } else if self?.nameAsked == token { self?.nameAsked = nil }
        }
    }

    func learned(_ account: AccountInfo, token: String?) {
        guard let session, session.token == token, let renamed = session.renamed(account) else { return }
        SessionStore.save(renamed)
        self.session = renamed
    }

    func signedIn(_ session: Session, typed: String?) {
        proofAsked = false
        Way.select(session.server, id: session.serverId, proof: session.wayProof)
        SessionStore.save(session)
        if let typed { UserDefaults.standard.set(typed, forKey: Keys.lastServer) }
        notice = nil
        self.session = session
        openings += 1
        // Another profile of the same Jellyfin keeps the way taken: its proof key is asked for now, the way won't say it again.
        if way != nil { learnProof() }
        preferences.use(account: session.userId)
        // Another account's copies leave this iPhone (but those of the home's other profiles); this one's go on.
        keeper.use(session, alsoKeeping: homeAccounts(session))
        keeper.resume()
    }

    /// Another profile of the home opened here: what the account before had open closes (its title, its group, its
    /// choices), then the new session as a sign-in. Its Home kept for a quick start stays, for the next time.
    func switchSession(_ session: Session, typed: String?) {
        player?.close()
        arriving.leave()
        together.signedOut()
        choices.stop()
        newEpisodes.dismiss()
        collectionRights = nil
        collectionRightsAsked = nil
        VirtualEpisodes.forget()
        signedIn(session, typed: typed)
        playback += 1
    }

    // MARK: Playing

    /// Plays a film or an episode in Mira's player, where it was left unless `fromStart`; a title already playing
    /// (reduced, or in Picture in Picture) stops first.
    /// `at`: from exactly there (« Try again »).
    func play(_ item: Item, fromStart: Bool = false, at: Int64? = nil, audioIndex: Int? = nil, subtitleIndex: Int? = nil, groupStart: Int64? = nil) {
        guard let client else { return }
        player?.close()
        let session = PlayerSession(item: item, client: client, app: self, audioIndex: audioIndex, subtitleIndex: subtitleIndex)
        player = session
        session.start(fromStart: fromStart, at: at, groupStart: groupStart)
    }

    /// A title still downloading to the server PC, from what has arrived (ArrivingDownloads). Never in a group: the others
    /// have no such title.
    func play(_ live: LiveWatch) {
        player?.close()
        let session = PlayerSession(item: live.item, client: live.client, app: self, audioIndex: nil, subtitleIndex: nil, live: live)
        player = session
        session.start(fromStart: false)
    }

    /// Play, from any page: alone, or in the group this iPhone is in. The group's own title is joined where the group
    /// is; another one is asked first (replacing), unless it is the rest of the group's series (SyncRules.continues).
    func start(_ item: Item, fromStart: Bool = false, at: Int64? = nil, audioIndex: Int? = nil, subtitleIndex: Int? = nil) {
        if together.group != nil, let queue = together.queue, queue.itemId == item.id {
            joinGroupTitle()
            return
        }
        if together.replaces(item.id), let queue = together.queue {
            Task {
                let current = try? await client?.item(queue.itemId)
                // The next episode of the group's (Cancel at the end of one, then Play on the next): put on at once.
                if SyncRules.continues(current, item) {
                    play(item, fromStart: fromStart, at: at, audioIndex: audioIndex, subtitleIndex: subtitleIndex)
                    return
                }
                replacing = GroupReplace(item: item, fromStart: fromStart, at: at, audioIndex: audioIndex, subtitleIndex: subtitleIndex,
                                         current: current.map(SyncRules.titleName) ?? "")
            }
            return
        }
        play(item, fromStart: fromStart, at: at, audioIndex: audioIndex, subtitleIndex: subtitleIndex)
    }

    /// The group's title, where the group is: Jellyfin holds the others until this iPhone is ready.
    func joinGroupTitle() {
        guard let queue = together.queue, let client else { return }
        Task {
            guard let title = try? await client.item(queue.itemId) else { return }
            play(title, groupStart: queue.startTicks)
        }
    }

    /// The group put a title on while no player is open here: it opens, paused where the group starts it, until
    /// Jellyfin says when everyone plays.
    func playForGroup(_ itemId: String, startTicks: Int64) {
        guard let client else { return }
        Task {
            do {
                let item = try await PlayerSession.groupTitle(itemId, client)
                guard together.queue?.itemId == itemId else { return }
                play(item, groupStart: startTicks)
            } catch {
                guard !(error is CancellationError), together.queue?.itemId == itemId else { return }
                together.titleMissed(error)
            }
        }
    }

    /// Marks a title watched or not, or a favorite or not, then has every page read Jellyfin again; says why when
    /// Jellyfin refuses. True when Jellyfin took it.
    @discardableResult
    func set(_ item: Item, played: Bool? = nil, favorite: Bool? = nil) async -> Bool {
        guard let client else { return false }
        var done = true
        do {
            if let played { try await client.setPlayed(item.id, played) }
            if let favorite { try await client.setFavorite(item.id, favorite) }
        } catch JellyfinError.unauthorized {
            return false
        } catch {
            actionMessage = Messages.text(error)
            done = false
        }
        playback += 1
        return done
    }

    /// Takes a film or series out of Continue watching until it is played again; its resume point goes to 0 on
    /// Jellyfin too, so that no other device offers it (hideFromResume of Mira web). Its card leaving the row says it.
    func hideFromContinueWatching(_ item: Item) async {
        preferences.hide(item.seriesId ?? item.id, true)
        if (item.userData?.playbackPositionTicks ?? 0) > 0 { try? await client?.setPosition(item.id, ticks: 0) }
        playback += 1
    }

    /// True once, when the sleep timer's minutes are over. The player asks twice a second: the timer is written only then,
    /// since a write, even of the same value, draws again whatever shows it (SleepTimer.due did so at each question: the
    /// « … » menu of a title's page, open while a film played reduced, was made again under the finger and lost the touch).
    func sleepOver(_ now: Date) -> Bool { sleep.isOver(now) && sleep.due(now) }

    /// A player closing: gone at once from the screen and the bar over the tabs, before Jellyfin hears where it stopped
    /// (audit I2-7: with Jellyfin not answering, the reduced bar stayed 10 to 15 s, its buttons dead).
    func playerLeft(_ session: PlayerSession) {
        if player === session {
            player = nil
            sleep.clear()
            closing += 1
            endRefusedSession()
        }
        if minimizedPlayer === session { minimizedPlayer = nil }
    }

    /// Jellyfin told where the player stopped (or given up on): the pages read it again.
    func playerClosed(_ session: PlayerSession, left: Bool) {
        if left { closing -= 1 }
        // Closed from Picture in Picture with Mira off screen: Built-in Tailscale stops now that Jellyfin heard it.
        if left { nothingLeft() }
        playback += 1
        lists.followPlayback()
    }

    /// The player reduced to the bar over the tabs, or opened full again.
    func playerMinimized(_ session: PlayerSession, _ minimized: Bool) {
        guard player === session else { return }
        minimizedPlayer = minimized ? session : nil
        if minimized { endRefusedSession() }
    }

    /// The session refused while a title played (`refused`): ended now that the pages are back, once the
    /// player is done leaving.
    private func endRefusedSession() {
        guard let token = refusedWhilePlaying else { return }
        refusedWhilePlaying = nil
        Task { refused(token) }
    }

    func playbackChanged() { playback += 1 }

    /// The quality chosen in Settings: « auto », « max », or a bitrate in bits per second.
    var quality: String { preferences.quality }

    /// The bitrate to ask Jellyfin for (PlaybackInfo): the one chosen, full quality at home (Tailscale is not home),
    /// else what a measure of the connection allows for this file, kept an hour (knownBitrate of Mira web). Home is the
    /// way taken now: the server signed in at its Tailscale address is at home on the home's Wi-Fi. Under the cap of
    /// mobile data, whatever was chosen.
    func bitrate(for client: JellyfinClient, fileBitrate: Int) async -> Int {
        let taken = await Way.shared.current()?.kind
        let atHome = taken.map { $0 == .home } ?? ServerAddress.isHome(client.server)
        let known: (at: Date, speed: Double)? = measure.flatMap { $0.server == client.server && $0.way == taken ? (at: $0.at, speed: $0.speed) : nil }
        let cap = mobileCap
        if let bitrate = PlaybackPlan.knownBitrate(quality, atHome: atHome, measure: known, fileBitrate: fileBitrate) {
            return PlaybackPlan.capped(bitrate, by: cap)
        }
        if let cap, !PlaybackPlan.measures(under: cap) { return cap }
        guard let speed = await client.measureSpeed() else { return PlaybackPlan.capped(PlaybackPlan.unmeasuredBitrate, by: cap) }
        measure = (Date(), speed, client.server, taken)
        return PlaybackPlan.capped(PlaybackPlan.autoBitrate(speed: speed, fileBitrate: fileBitrate), by: cap)
    }

    /// The cap of the connection now (Settings → Playback & subtitles → Mobile data); nil on Wi-Fi or a cable.
    var mobileCap: Int? { PlaybackPlan.mobileCap(preferences.mobileData, expensive: cost.expensive, constrained: cost.constrained) }

    /// Another connection: the title playing follows its cap once it has held 4 s (leaving the home's Wi-Fi, the
    /// iPhone goes back and forth for a moment).
    private func costChanged(_ cost: NetworkWatch.Cost) {
        guard cost != self.cost else { return }
        self.cost = cost
        keeper.connectionChanged()
        mobileDataChanged(after: .seconds(4))
    }

    /// Mobile data chosen in Settings, or the connection changed: the title playing follows the new cap.
    func mobileDataChanged(after delay: Duration = .zero) {
        costSettling?.cancel()
        costSettling = Task { [weak self] in
            if delay > .zero { try? await Task.sleep(for: delay) }
            guard !Task.isCancelled, let self else { return }
            self.player?.capChanged(self.mobileCap)
        }
    }

    /// « Add to a collection… » for this account: an administrator, or an account allowed to manage collections; never a
    /// friend's party's guest.
    var managesCollections: Bool {
        party.guest == nil && collectionRights?.user == session?.userId && collectionRights?.rights.manage == true
    }

    /// Reads once what this account may do with collections (Users/Me); asked again after a failure.
    func collectionRightsNeeded() {
        guard party.guest == nil, let client, let user = session?.userId, collectionRightsAsked != user else { return }
        collectionRightsAsked = user
        Task {
            do {
                let me = try await client.me()
                if session?.userId == user { collectionRights = (user, TitleCollections.Rights.from(me.policy)) }
            } catch {
                if collectionRightsAsked == user { collectionRightsAsked = nil }
            }
        }
    }

    /// Signed out on this iPhone at once, then on Jellyfin; the account's Home kept for a quick start goes too. A profile of
    /// the home signed out: « Who's watching? » again, or the sign-in page (`hall` false).
    func signOut(hall: Bool = true) {
        let client = client
        player?.close()
        arriving.leave()
        together.signedOut()
        if let session {
            HomeCache.clear(userId: session.userId)
            RecentSearches.clear(session.userId)
            preferences.forget(account: session.userId)
            NewEpisodesWatch.forget(account: session.userId)
        }
        collectionRights = nil
        collectionRightsAsked = nil
        VirtualEpisodes.forget()
        Task { await ServerFacts.shared.forget() }
        newEpisodes.dismiss()
        choices.stop()
        // What was kept on this iPhone goes with the account; a profile of the home keeps it for its next time.
        if family.isHomeSession(session) { keeper.use(nil) } else { keeper.signedOut() }
        SessionStore.delete()
        let serverId = session?.serverId
        let homeSession = family.isHomeSession(session)
        // Told to Jellyfin on the way taken, then the way forgotten with the server's other addresses, and a friend's network
        // left: the node gone first, their Jellyfin kept this session open.
        let told = Task { () -> Void in await client?.signOut() }
        if friend.isFriendSession(session) { friend.signedOut(after: told) }
        session = nil
        if homeSession { family.sessionClosed(hall: hall) }
        Task {
            await told.value
            if let serverId, !homeSession { await Way.shared.forget(serverId) }
            // Another profile opened while Jellyfin was told: its way stays (audit I1-11).
            if self.session == nil { self.followServer() }
        }
    }

    /// Jellyfin refused this token (401) to any request: its session has ended, from whichever screen asked (before,
    /// a recap, Watching now, Downloads or joining a group said « Wrong username or password. » and kept the session).
    /// The guest's token of a friend's party: the party is over. A token of before (signed in again since) changes nothing:
    /// a page that catches the refusal itself (JellyfinError.unauthorized) only stops, since a late answer to the account
    /// left (a home profile opened after a sign-in of one's own) would otherwise end the new session (GPT-I02).
    ///
    /// A title playing goes on, as on Windows and the Mac: a kept copy needs nothing from Jellyfin, and a stream plays as
    /// long as Jellyfin gives it (asked for again, it closes). The sign-in screen comes once Mira's pages show again, its
    /// player closed, reduced or in Picture in Picture (they would stay empty without a word). In a group it ends at once:
    /// a group needs Jellyfin. `atOnce`: the home was turned off.
    func refused(_ token: String, atOnce: Bool = false) {
        if let guest = party.guest {
            if guest.token == token { sessionEnded() }
        } else if session?.token == token {
            if let player, together.group == nil, player.coversMira || inBackground, !atOnce {
                refusedWhilePlaying = token
            } else {
                sessionEnded()
            }
        }
    }

    /// Jellyfin no longer knows the token (401): back to the sign-in screen, which says why.
    private func sessionEnded() {
        // A friend's party's guest that Jellyfin no longer knows: the party is over, this iPhone's account stays.
        if party.guest != nil {
            party.ended()
            return
        }
        guard let session else { return }
        refusedWhilePlaying = nil
        player?.close()
        arriving.leave()
        together.signedOut()
        HomeCache.clear(userId: session.userId)
        RecentSearches.clear(session.userId)
        preferences.forget(account: session.userId)
        NewEpisodesWatch.forget(account: session.userId)
        collectionRights = nil
        collectionRightsAsked = nil
        VirtualEpisodes.forget()
        Task { await ServerFacts.shared.forget() }
        newEpisodes.dismiss()
        choices.stop()
        // The copies stay for the same account signed in again: nothing is fetched meanwhile.
        keeper.stop()
        SessionStore.delete()
        let homeSession = family.isHomeSession(session)
        // A friend's Jellyfin: its node stops carrying the way, as at a sign-out (audit I1-10).
        if friend.isFriendSession(session) { friend.sessionOver() }
        notice = String(localized: "Your session on Jellyfin has ended. Sign in again.")
        self.session = nil
        // A profile of the home: its session closed on the server (another device opened it, the administrator…): the hall.
        if homeSession {
            notice = nil
            family.sessionClosed(String(localized: "This profile’s session has ended. Pick a profile again."))
        }
        followServer()
    }

    private enum Keys {
        static let deviceId = "mira.deviceId"
        static let lastServer = "mira.lastServer"
    }
}

/// The session in the Keychain, readable after the first unlock (a refresh in the background), on this device only.
enum SessionStore {
    private static var query: [String: Any] {
        [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: "Mira", kSecAttrAccount as String: "session"]
    }

    static func load() -> Session? {
        var request = query
        request[kSecReturnData as String] = true
        request[kSecMatchLimit as String] = kSecMatchLimitOne
        var found: CFTypeRef?
        guard SecItemCopyMatching(request as CFDictionary, &found) == errSecSuccess, let data = found as? Data else { return nil }
        return try? JSONDecoder().decode(Session.self, from: data)
    }

    static func save(_ session: Session) {
        guard let data = try? JSONEncoder().encode(session) else { return }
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

/// A title that could not play (or not any more), and where it was (ticks).
struct PlaybackRetry {
    let item: Item
    let at: Int64
}

/// A title asked to play while the group watches another: what Play would do once answered.
struct GroupReplace {
    let item: Item
    let fromStart: Bool
    let at: Int64?
    let audioIndex: Int?
    let subtitleIndex: Int?
    /// The group's title, as the question names it (empty when unknown).
    let current: String
}
