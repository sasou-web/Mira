import Foundation
import Synchronization

/// The way to Jellyfin from this iPhone: at home its address on the home network, away the address as it is (the
/// Internet, or Tailscale with its app on), else Built-in Tailscale through its relay in Mira. Every request is written
/// with the server's address as signed in (pictures and pages keep their addresses), and takes the way chosen as it
/// leaves (`map`). Chosen again when the network changes, Mira comes back, Built-in Tailscale connects, or a request
/// finds the way cut; a way is taken only once the server there answered with its id, before any token goes.
actor Way {
    static let shared = Way(followsApp: true, own: OwnAddress.current)

    /// What no way reaching Jellyfin comes from, read by Messages on any thread.
    static let hint = Mutex<WayPlan.Hint?>(nil)
    /// The kind of the way taken, read on any thread (the quality asked at home).
    static let taken = Mutex<WayPlan.Kind?>(nil)
    /// The server chosen by the app, taken by the way before anything else it does: a request sent before the way heard
    /// of the server already goes its way.
    private static let chosen = Mutex<(server: URL, id: String, proof: Proof?)?>(nil)

    /// The account's id and its proof key from Mira's extension (ServerProof): what Jellyfin found at another address of
    /// the home network must sign with before any token goes there. Without it, the network is never asked.
    struct Proof: Sendable, Equatable {
        var user: String
        var key: String
    }

    /// How long the way waits, in seconds: for a better way once one further down answered, before looking again after
    /// a way was found cut or none at all, and for Built-in Tailscale to connect.
    struct Timing: Sendable {
        var grace = 1.0
        var afterLost = 3.0
        var afterNone = 5.0
        var tailnet = 10.0
        /// None found, for a reason that may last a moment only (WayPlan.Hint.sure): looked for again after this, then
        /// twice as long each time, a minute at most.
        var retry = 2.0
        /// At home and nothing answers: the home network is asked address by address at most this often (the box may
        /// have given Jellyfin's PC another address).
        var neighbours = 120.0
    }

    /// This device's IPv4 address on Wi-Fi or a cable and its prefix length (nil: none); the home network is never asked
    /// address by address without it.
    typealias Own = @Sendable () -> (address: String, prefix: Int)?

    /// Jellyfin's public information at a base (System/Info/Public), within a time; nil when nothing answers.
    typealias Ask = @Sendable (_ base: URL, _ timeout: TimeInterval) async -> PublicInfo?
    /// Whether Jellyfin at a base signs a new nonce with the account's proof key (ServerProof).
    typealias Prove = @Sendable (_ base: URL, _ proof: Proof) async -> Bool

    /// The app's own way follows the server it chose (`select`) and says what it finds to Messages.
    private let followsApp: Bool
    private let ask: Ask
    private let prove: Prove
    private let timing: Timing
    /// Where the addresses learned are kept (UserDefaults; a suite of their own in the tests).
    private let suite: String?
    private let own: Own?
    /// When the home network was last asked address by address.
    private var neighboursAsked = Date.distantPast

    private var server: URL?
    private var serverId: String?
    private var proof: Proof?
    private var known: [URL] = []
    private var route: WayPlan.Route?
    /// The bases of the ways taken to this server since it was chosen: a request found cut left on one of them.
    private var taken: [URL] = []
    private var resolving: Task<WayPlan.Route?, Never>?
    /// Bumped by each search: what an older one finds afterwards is dropped.
    private var generation = 0
    private var searchedAt = Date.distantPast
    private var network = WayPlan.Network.local
    private var tailnet = WayPlan.Tailnet.off
    private var readTailnet: (@Sendable () async -> WayPlan.Tailnet)?
    private var onChange: (@Sendable (WayPlan.Route?, WayPlan.Hint?) -> Void)?
    /// The kinds of way the UI tests allow (a way through Built-in Tailscale only, though the stand-in Jellyfin is here).
    private var only: Set<WayPlan.Kind>?
    private var said: WayPlan.Hint?
    /// The next search when none was found (Timing.retry), and how many came before it.
    private var later: Task<Void, Never>?
    private var retries = 0

    private static let session: URLSession = {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.waitsForConnectivity = false
        // Every way through the relay has the same host (127.0.0.1): all of them asked at once.
        configuration.httpMaximumConnectionsPerHost = 32
        configuration.urlCache = nil
        return URLSession(configuration: configuration)
    }()

    init(followsApp: Bool = false, ask: @escaping Ask = Way.askJellyfin, prove: @escaping Prove = Way.proveJellyfin, timing: Timing = Timing(), suite: String? = nil, own: Own? = nil) {
        self.followsApp = followsApp
        self.ask = ask
        self.prove = prove
        self.timing = timing
        self.suite = suite
        self.own = own
    }

    /// `readTailnet` gives Built-in Tailscale's state as it is now (its devices online); `onChange` hears of each way
    /// taken (nil: none reaches the server, and why).
    func setup(readTailnet: @escaping @Sendable () async -> WayPlan.Tailnet, onChange: @escaping @Sendable (WayPlan.Route?, WayPlan.Hint?) -> Void,
               only: Set<WayPlan.Kind>? = nil) {
        self.readTailnet = readTailnet
        self.onChange = onChange
        self.only = only
    }

    /// The server signed in to, or about to be (nil: signed out): its other addresses known from before, and a way
    /// chosen at once. Taken at once by the next request, whatever the order the tasks run in.
    static func select(_ server: URL?, id: String?, proof: Proof? = nil) {
        let value: (server: URL, id: String, proof: Proof?)? = if let server, let id { (server, id, proof) } else { nil }
        chosen.withLock { $0 = value }
        Task { await shared.adopt() }
    }

    /// The server chosen by the app, if the way does not have it yet.
    private func adopt() {
        guard followsApp else { return }
        let chosen = Self.chosen.withLock { $0 }
        guard chosen?.server != server || chosen?.id != serverId else {
            // The proof key learned for the same server: kept, the way taken stays.
            if chosen?.proof != proof { proof = chosen?.proof }
            return
        }
        use(chosen?.server, id: chosen?.id, proof: chosen?.proof)
    }

    /// The server to find a way to (nil: none), its other addresses known from before; `proof`: the account's, without
    /// which Jellyfin is never looked for at another address of the home network.
    func use(_ server: URL?, id: String?, proof: Proof? = nil) {
        self.server = server
        serverId = id
        self.proof = proof
        known = id.map(knownAddresses) ?? []
        generation += 1
        resolving?.cancel()
        resolving = nil
        route = nil
        taken = []
        searchedAt = .distantPast
        later?.cancel()
        later = nil
        retries = 0
        neighboursAsked = .distantPast
        publish(nil, hint: nil)
        if server != nil, id != nil { resolve() }
    }

    func network(_ network: WayPlan.Network) {
        adopt()
        guard network != self.network else { return }
        self.network = network
        neighboursAsked = .distantPast
        // A home way on another network, or none taken: chosen again. Any other way works on as it is while the next
        // one is looked for (the home network may be back).
        again(keep: route.map { $0.kind != .home || network == .local } ?? false)
    }

    func tailnet(_ tailnet: WayPlan.Tailnet) {
        adopt()
        let before = self.tailnet
        self.tailnet = tailnet
        if route?.kind == .builtIn, !tailnet.running || tailnet.relay != before.relay {
            again(keep: false)
        } else if route == nil, tailnet.running, !before.running {
            again(keep: false)
        } else if route == nil, resolving == nil, tailnet.running, Self.online(tailnet) != Self.online(before) {
            // Nothing taken, and a device of the network came online or went (its netmap still coming in as Mira
            // opens): looked for again now, not at the next request.
            again(keep: false)
        } else if route == nil, resolving == nil, let server {
            // Nothing taken: what to say follows Built-in Tailscale (signed out, then connecting…).
            publish(nil, hint: WayPlan.hint(network: network, tailnet: tailnet, server: server, known: known))
        }
    }

    /// Mira is back on screen: the way is looked for again, the one taken kept meanwhile.
    func wake() {
        adopt()
        again(keep: route != nil)
    }

    /// Asked again by the person (« Try again »): a way is looked for now.
    func retry() {
        adopt()
        again(keep: route != nil)
    }

    /// The way taken (nil while none).
    func current() -> WayPlan.Route? { route }

    /// Why no way is taken, once a search found none.
    func hint() -> WayPlan.Hint? { said }

    /// The other addresses of the server known so far, the latest first.
    func addresses() -> [URL] { known }

    /// An address of the server on the way taken; an address of anything else as it is. While no way is known, the
    /// search going on is waited for; one that just failed is not run again for 5 s (each request would wait for it).
    func map(_ url: URL) async -> URL {
        adopt()
        guard let server, WayPlan.map(url, from: server, to: server) != nil else { return url }
        var current = route
        // A search may end without a word when a newer one replaced it (the network changed meanwhile): that one is
        // waited for too, three at most.
        for _ in 0..<3 where current == nil {
            guard let search = resolving ?? (Date().timeIntervalSince(searchedAt) < timing.afterNone ? nil : resolve()) else { break }
            current = await search.value ?? route
            guard self.server == server else { return url }
        }
        guard let current, !WayPlan.same(current.base, server) else { return url }
        return WayPlan.map(url, from: server, to: current.base) ?? url
    }

    /// A request on `url` (as it left, on its way) found it cut: another way is looked for, once every 3 s at most
    /// (`Timing.afterLost`).
    /// True when another way is taken, to send the request again there: also when another request of the same page found
    /// the cut first, whether the search is still going on (waited for) or already over.
    @discardableResult
    func lost(_ url: URL) async -> Bool {
        adopt()
        guard let server, let left = taken.first(where: { WayPlan.map(url, from: $0, to: $0) != nil }) else { return false }
        if let route, WayPlan.same(route.base, left) {
            // Just looked for: the way found then stands.
            if Date().timeIntervalSince(searchedAt) < timing.afterLost { return false }
            again(keep: false)
        }
        var current = route
        // A newer search may have replaced the one waited for (see `map`).
        for _ in 0..<3 where current == nil {
            guard let search = resolving else { break }
            current = await search.value ?? route
            guard self.server == server else { return false }
        }
        guard let current else { return false }
        return !WayPlan.same(current.base, left)
    }

    /// The base of a Tailscale address through Built-in Tailscale's relay, when it is connected (the sign-in screen
    /// finds a server there).
    func builtIn(_ address: URL) async -> URL? {
        let tailnet = await fresh()
        guard tailnet.running, WayPlan.isTailnet(address), let relay = tailnet.relay else { return nil }
        return WayPlan.relayed(address, relay: relay)
    }

    /// The Jellyfin servers of the Tailscale network, through Built-in Tailscale: each device online asked on 8096.
    func servers() async -> [(info: ServerInfo, device: String)] {
        let tailnet = await fresh()
        guard tailnet.running, let relay = tailnet.relay else { return [] }
        let ask = self.ask
        var asked: [(URL, URL, String)] = []
        for peer in WayPlan.peers(tailnet.peers) {
            guard let ip = peer.ips.first(where: { ServerAddress.IPv4($0) != nil }) ?? peer.ips.first,
                  let address = URL(string: "http://\(ip.contains(":") ? "[\(ip)]" : ip):8096"),
                  let base = WayPlan.relayed(address, relay: relay) else { continue }
            asked.append((address, base, peer.label))
        }
        return await withTaskGroup(of: (Int, ServerInfo?, String).self) { group in
            for (index, (address, base, name)) in asked.enumerated() {
                group.addTask {
                    let info = await ask(base, 8)
                    guard let info, let id = info.id, info.productName.map({ $0.localizedCaseInsensitiveContains("Jellyfin") }) ?? true else { return (index, nil, name) }
                    return (index, ServerInfo(address: address, id: id, name: info.serverName ?? name, version: info.version ?? ""), name)
                }
            }
            var found: [(Int, ServerInfo, String)] = []
            for await (index, info, name) in group {
                if let info, !found.contains(where: { $0.1.id == info.id }) { found.append((index, info, name)) }
            }
            return found.sorted { $0.0 < $1.0 }.map { (info: $0.1, device: $0.2) }
        }
    }

    // MARK: Looking for a way

    /// The devices of Built-in Tailscale's network that may run Jellyfin, online now.
    private static func online(_ tailnet: WayPlan.Tailnet) -> [String] { WayPlan.peers(tailnet.peers).map(\.id) }

    private func again(keep: Bool) {
        guard server != nil, serverId != nil else { return }
        generation += 1
        resolving?.cancel()
        resolving = nil
        if !keep, route != nil {
            route = nil
            publish(nil, hint: nil)
        }
        resolve()
    }

    @discardableResult
    private func resolve() -> Task<WayPlan.Route?, Never> {
        if let resolving { return resolving }
        let mine = generation
        let task = Task { await self.search(mine) }
        resolving = task
        return task
    }

    private func search(_ mine: Int) async -> WayPlan.Route? {
        guard let server, let serverId else { return nil }
        var tailnet = await fresh()
        var found = await probe(WayPlan.candidates(server: server, known: known, network: network, tailnet: tailnet, only: only), id: serverId)
        // Built-in Tailscale still connecting (Mira just opened): 10 s more for it before giving up.
        if found == nil, tailnet.starting {
            for _ in 0..<Int(timing.tailnet * 2) where !Task.isCancelled && generation == mine {
                try? await Task.sleep(for: .milliseconds(500))
                tailnet = await fresh()
                if !tailnet.starting { break }
            }
            if tailnet.running, generation == mine {
                let routes = WayPlan.candidates(server: server, known: known, network: network, tailnet: tailnet, only: only).filter { $0.kind == .builtIn }
                found = await probe(routes, id: serverId)
            }
        }
        // At home and nothing answers: the box may have given Jellyfin's PC another address. Each address of the Wi-Fi's
        // network is asked for this server's id (its public information, no token), as Mira for Windows and Mac do, then
        // the one that answered with it for its proof (ServerProof): the id is public, and a device of a hotel's or a
        // friend's network answering with it would otherwise get the token. Without the account's key, never asked.
        if found == nil, !Task.isCancelled, generation == mine, network == .local, let own, let proof,
           Date().timeIntervalSince(neighboursAsked) >= timing.neighbours, let here = own() {
            neighboursAsked = Date()
            let routes = WayPlan.neighbourRoutes(server: server, known: known, own: here.address, prefix: here.prefix).filter { only?.contains($0.kind) ?? true }
            if !routes.isEmpty, generation == mine { found = await probe(routes, id: serverId) }
            if let neighbour = found, !(await prove(neighbour.route.base, proof)) { found = nil }
        }
        guard generation == mine, self.server == server else { return nil }
        resolving = nil
        searchedAt = Date()
        later?.cancel()
        later = nil
        if let found {
            retries = 0
            learn(found.route.address, found.local)
            if found.route != route { route = found.route }
            if !taken.contains(where: { WayPlan.same($0, found.route.base) }) { taken.append(found.route.base) }
            publish(found.route, hint: nil)
        } else {
            route = nil
            let hint = WayPlan.hint(network: network, tailnet: tailnet, server: server, known: known)
            publish(nil, hint: hint)
            if !(hint?.sure ?? false) { lookAgainLater(mine) }
        }
        return route
    }

    /// None found, maybe for a moment only: looked for again later, unless something else looked meanwhile.
    private func lookAgainLater(_ mine: Int) {
        let delay = min(timing.retry * pow(2, Double(min(retries, 5))), 60)
        retries += 1
        later = Task { [weak self] in
            try? await Task.sleep(for: .seconds(delay))
            guard !Task.isCancelled else { return }
            await self?.lookAgain(mine)
        }
    }

    private func lookAgain(_ mine: Int) {
        guard generation == mine, route == nil, resolving == nil, server != nil, serverId != nil else { return }
        resolve()
    }

    /// Built-in Tailscale as it is now, from the library when the app gave a way to read it.
    private func fresh() async -> WayPlan.Tailnet {
        if let readTailnet { tailnet = await readTailnet() }
        return tailnet
    }

    /// Asks every way at once; the first in order that answers with this server is taken once those before it gave up,
    /// one further down after a second of grace.
    private func probe(_ routes: [WayPlan.Route], id: String) async -> (route: WayPlan.Route, local: URL?)? {
        guard !routes.isEmpty else { return nil }
        enum Event: Sendable { case answer(Int, PublicInfo?), grace }
        let wanted = Self.plain(id)
        let (ask, grace) = (self.ask, timing.grace)
        return await withTaskGroup(of: Event.self) { group in
            for (index, route) in routes.enumerated() {
                let timeout: TimeInterval = route.kind == .builtIn ? 8 : route.kind == .home ? 3 : 4
                group.addTask { .answer(index, await ask(route.base, timeout)) }
            }
            var answers = [Bool?](repeating: nil, count: routes.count)
            var locals = [URL?](repeating: nil, count: routes.count)
            var graceStarted = false, graceOver = false
            while let event = await group.next() {
                switch event {
                case let .answer(index, info):
                    answers[index] = info?.id.map(Self.plain) == wanted
                    locals[index] = info?.localAddress.flatMap { try? ServerAddress.normalize($0) }
                case .grace:
                    graceOver = true
                }
                if let chosen = WayPlan.choose(answers, graceOver: graceOver) {
                    group.cancelAll()
                    return (routes[chosen], locals[chosen])
                }
                if !answers.contains(nil) {
                    group.cancelAll()
                    return nil
                }
                if !graceStarted, answers.contains(true) {
                    graceStarted = true
                    group.addTask {
                        try? await Task.sleep(for: .seconds(grace))
                        return .grace
                    }
                }
            }
            return nil
        }
    }

    /// Jellyfin's public information at a base, within `timeout`. Never throws.
    static let askJellyfin: Ask = { base, timeout in
        var request = URLRequest(url: base.appending(path: "System/Info/Public"), cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: timeout)
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        guard let (data, response) = try? await Way.session.data(for: request), (response as? HTTPURLResponse)?.statusCode == 200, data.count < 1_000_000,
              let info = try? JSON.decoder.decode(PublicInfo.self, from: data), info.id?.isEmpty == false else { return nil }
        return info
    }

    /// Jellyfin's proof at a base (GET Mira/proof, no token), checked against the account's key. Never throws.
    static let proveJellyfin: Prove = { base, proof in
        guard let user = ServerProof.plainId(proof.user) else { return false }
        let nonce = ServerProof.newNonce()
        var parts = URLComponents(url: base.appending(path: "Mira/proof"), resolvingAgainstBaseURL: false)
        parts?.queryItems = [URLQueryItem(name: "user", value: user), URLQueryItem(name: "nonce", value: nonce)]
        guard let url = parts?.url else { return false }
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 3)
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        guard let (data, response) = try? await Way.session.data(for: request), (response as? HTTPURLResponse)?.statusCode == 200, data.count < 4096,
              let answer = try? JSONSerialization.jsonObject(with: data) as? [String: Any], let signed = answer["proof"] as? String else { return false }
        return ServerProof.holds(key: proof.key, nonce: nonce, host: ServerProof.host(of: base), proof: signed)
    }

    private static func plain(_ id: String) -> String { id.lowercased().filter { $0 != "-" } }

    // MARK: What the way says

    private func publish(_ route: WayPlan.Route?, hint: WayPlan.Hint?) {
        said = hint
        if followsApp {
            Self.taken.withLock { $0 = route?.kind }
            Self.hint.withLock { $0 = hint }
        }
        onChange?(route, hint)
    }

    // MARK: Addresses known

    /// Another address of the server that answered: kept for the next times (its Tailscale address, found by Built-in
    /// Tailscale, and the one Jellyfin gives for the home network).
    private func learn(_ address: URL, _ local: URL?) {
        guard let server, let serverId else { return }
        var list = known
        for address in [address, local].compactMap({ $0 }) where !WayPlan.same(address, server) && !list.contains(where: { WayPlan.same($0, address) }) {
            list.insert(address, at: 0)
        }
        list = Array(list.prefix(6))
        guard list != known else { return }
        known = list
        defaults.set(list.map(\.absoluteString), forKey: Self.key(serverId))
    }

    /// A server's addresses given by the QR code of Windows or Mac (ConnectLink), its own first: kept with those known,
    /// so that the way finds it at home and away from the first time.
    func teach(_ addresses: [URL], id: String) {
        var list = knownAddresses(id)
        for address in addresses.reversed() where !list.contains(where: { WayPlan.same($0, address) }) {
            list.insert(address, at: 0)
        }
        list = Array(list.prefix(6))
        defaults.set(list.map(\.absoluteString), forKey: Self.key(id))
        if Self.plain(id) == serverId.map(Self.plain) {
            known = list.filter { address in server.map { !WayPlan.same(address, $0) } ?? true }
        }
    }

    private func knownAddresses(_ serverId: String) -> [URL] {
        (defaults.stringArray(forKey: Self.key(serverId)) ?? []).compactMap { try? ServerAddress.normalize($0) }
    }

    private var defaults: UserDefaults { suite.flatMap(UserDefaults.init(suiteName:)) ?? .standard }

    /// The addresses known of a server, forgotten when its account signs out.
    func forget(_ serverId: String) {
        defaults.removeObject(forKey: Self.key(serverId))
        if Self.plain(serverId) == self.serverId.map(Self.plain) { known = [] }
    }

    /// The UI tests start from nothing: no address known of any server.
    static func forgetAll() {
        let defaults = UserDefaults.standard
        for key in defaults.dictionaryRepresentation().keys where key.hasPrefix("mira.way.") { defaults.removeObject(forKey: key) }
    }

    private static func key(_ serverId: String) -> String { "mira.way.\(plain(serverId))" }
}
