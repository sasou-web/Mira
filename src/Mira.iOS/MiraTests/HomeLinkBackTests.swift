import Foundation
import Testing
@testable import Mira

/// An iPhone no longer in its home comes back with a new link (Family.openLink, HomeNode.start; B8-O1 of the hunt of
/// 2026-12-24), on a stand-in library that answers as Tailscale 1.106.7 does: a device taken off the network says
/// « needs-login »; a key it refuses to a device it had known leaves the node « starting » for good, without a word.
@Suite("Revenir dans son foyer avec un nouveau lien", .serialized)
@MainActor
struct HomeLinkBackTests {
    private static let home = "0123456789abcdef0123456789abcdef"
    private static let address = "http://100.88.12.34:8096"

    /// The node's states one after the other once started with this key (nil: its saved state alone), the last one for good.
    @MainActor
    private final class Node {
        private let says: (String?) -> [String]
        private var left: [String] = []
        private(set) var keys: [String?] = []

        init(_ says: @escaping (String?) -> [String]) { self.says = says }

        private func next() -> TailnetStatus {
            let state = left.count > 1 ? left.removeFirst() : left.first ?? "off"
            return TailnetStatus(state: state, relay: state == "running" ? "http://127.0.0.1:9/relay-secret-0123456789" : nil)
        }

        var library: HomeNode.Library {
            HomeNode.Library(start: { config in
                self.keys.append(config.authKey)
                self.left = self.says(config.authKey)
                return self.next()
            }, status: { self.next() }, check: { self.next() }, logout: {}, stop: { self.left = [] })
        }

        /// The app's node on this library, in a hurry.
        func home() -> HomeNode {
            let node = HomeNode()
            node.library = library
            node.joinWait = .milliseconds(600)
            node.refusedWait = .milliseconds(300)
            return node
        }
    }

    // MARK: This iPhone's choices

    @Test("De retour dans le même foyer, « Ask every time Mira opens » reste ; un autre foyer part de zéro")
    func choicesKept() {
        func home(_ server: String, _ id: String?, asks: Bool? = nil) -> HomeMembership {
            HomeMembership(server: URL(string: server)!, serverId: id, name: "Maison", token: "t", deviceId: "d", throughTailnet: false, askEveryOpening: asks)
        }
        let before = home(Self.address, Self.home, asks: true)
        let dashed = "01234567-89AB-CDEF-0123-456789ABCDEF", other = "ffffffffffffffffffffffffffffffff"
        #expect(home("http://192.168.1.42:8096", dashed).withChoices(of: before).asksEveryOpening, "The same Jellyfin by its id, at another address")
        #expect(!home(Self.address, other).withChoices(of: before).asksEveryOpening, "Another Jellyfin at the same address")
        #expect(home(Self.address + "/", nil).withChoices(of: before).asksEveryOpening, "No id on one side: the same address")
        #expect(!home("http://192.168.1.42:8096", nil).withChoices(of: before).asksEveryOpening)
        #expect(!home(Self.address, Self.home).withChoices(of: nil).asksEveryOpening && !home(Self.address, Self.home).withChoices(of: home(Self.address, Self.home)).asksEveryOpening)
    }

    // MARK: The node

    @Test("Un lien déjà utilisé, sur un iPhone retiré du foyer : l’état gardé dit qu’il faut un autre lien")
    func usedKey() async {
        let node = Node { $0 == nil ? ["needs-login"] : ["starting"] }
        #expect(await node.home().start(key: "tskey-auth-used") == "needs-login", "« Isn't answering » would have the person try again for nothing")
        #expect(node.keys == ["tskey-auth-used", nil])
    }

    @Test("Sans réseau, un lien ne passe pas pour déjà utilisé")
    func noNetwork() async {
        let node = Node { _ in ["starting"] }
        #expect(await node.home().start(key: "tskey-auth-new") == "unreachable")
        // The saved state alone is asked once.
        let saved = Node { _ in ["starting"] }
        #expect(await saved.home().start(key: nil) == "unreachable")
        #expect(saved.keys == [nil])
    }

    @Test("La clé du nœud expirée : celle d’un lien a le temps de servir")
    func expiredNode() async {
        let node = Node { $0 == nil ? ["expired"] : ["expired", "running"] }
        #expect(await node.home().start(key: "tskey-auth-new") == nil)
        #expect(await node.home().start(key: nil) == "expired")
    }

    // MARK: The link opened

    /// Mira in that home, its node on this library.
    private func app(_ node: Node) throws -> AppModel {
        let server = try #require(URL(string: Self.address + "/"))
        HomeStore.save(HomeMembership(server: server, serverId: Self.home, name: "Maison", token: "t", deviceId: "mira-home-0011", throughTailnet: true,
                                      profiles: [HomeProfile(id: "sam", name: "Sam", imageTag: nil, pin: false)], current: nil))
        let app = AppModel()
        app.family.node.library = node.library
        #expect(app.family.membership != nil, "The Keychain keeps no home")
        return app
    }

    private func over(_ app: AppModel) {
        HomeStore.delete()
        app.family.node.route(nil)
    }

    private func base64url(_ data: Data) -> String {
        data.base64EncodedString().replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
    }

    /// The long link, which names its home.
    private func long(ends: TimeInterval = 3600) throws -> String {
        let json: [String: Any] = ["v": 1, "name": "Alex", "id": Self.home, "url": Self.address, "key": "tskey-auth-new", "until": Int(Date().timeIntervalSince1970 + ends)]
        return HomeLink.page + base64url(try JSONSerialization.data(withJSONObject: json))
    }

    /// The short one: an address and a key.
    private func short() -> String { JoinLink.page + base64url(Data([1, 100, 88, 12, 34, 0x1f, 0xa0, 3] + Array("new".utf8))) }

    private func card(_ app: AppModel) -> Family.JoinCard? {
        if case let .join(card) = app.family.stage { card } else { nil }
    }

    /// Waits, 5 s at most, until it is so.
    private func until(_ so: () -> Bool) async -> Bool {
        for _ in 0..<100 {
            if so() { return true }
            try? await Task.sleep(for: .milliseconds(50))
        }
        return so()
    }

    @Test("Le nouveau lien d’un foyer dont l’iPhone a été retiré : sa carte, pas la page qui demande un nouveau lien (B8-O1)")
    func newLink() async throws {
        let node = Node { _ in ["needs-login"] }
        let app = try app(node)
        defer { over(app) }
        app.family.openLink(try long())
        #expect(await until { self.card(app) != nil }, "It says « \(app.family.said ?? "") » and drops the link")
        #expect(card(app)?.link?.key == "tskey-auth-new" && card(app)?.canJoin == true)
        #expect(card(app)?.name == "Maison", "The name this iPhone knows the home by")
        #expect(app.family.said == nil)
    }

    @Test("Un lien fini ne ramène personne : la page dit toujours d’en demander un autre")
    func endedLink() async throws {
        let node = Node { _ in ["needs-login"] }
        let app = try app(node)
        defer { over(app) }
        app.family.openLink(try long(ends: -60))
        #expect(await until { app.family.said == HomeText.removed("Maison") })
        #expect(app.family.stage == .hall)
    }

    @Test("Mira ouverte par le lien : l’échec de son démarrage ne s’écrit pas sur la carte du lien")
    func cardOpenedMeanwhile() async throws {
        let node = Node { _ in ["starting", "needs-login"] }
        let app = try app(node)
        defer { over(app) }
        #expect(await until { app.family.busy != nil }, "Its start asks nothing of the node")
        app.family.openLink(short())
        #expect(card(app)?.link?.key == "tskey-auth-new")
        #expect(await until { app.family.busy == nil })
        #expect(card(app) != nil && app.family.said == nil, "« \(app.family.said ?? "") » on a card that is the way back")
    }
}
