import Foundation
import Testing
@testable import Mira

/// The home's node as Mira leaves the screen and comes back (HomeNode, FriendInvite, AppModel), on a stand-in library:
/// no node, no network. iOS takes the listening socket of a suspended app: whoever comes back finds the node started
/// again, or its relay checked, never the relay of before.
@Suite("Nœud du foyer, Mira quittée puis rouverte", .serialized)
@MainActor
struct HomeNodeTests {
    /// What Mira asks of the library, and a node that runs as soon as it is started.
    @MainActor
    private final class Node {
        var starts = 0, checks = 0, logouts = 0, stops = 0
        var running = false
        /// How long its stop takes.
        var stopTakes: Duration = .zero

        var status: TailnetStatus { running ? TailnetStatus(state: "running", relay: "http://127.0.0.1:9/relay-secret-0123456789") : .off }

        var library: HomeNode.Library {
            HomeNode.Library(start: { _ in
                self.starts += 1
                self.running = true
                return self.status
            }, status: { self.status }, check: {
                self.checks += 1
                return self.status
            }, logout: {
                self.logouts += 1
            }, stop: {
                self.stops += 1
                if self.stopTakes > .zero { try? await Task.sleep(for: self.stopTakes) }
                self.running = false
            })
        }
    }

    /// Mira on that library, an invite used before and its friend not having let this iPhone in yet.
    private func waiting(_ node: Node) throws -> AppModel {
        FriendStore.delete()
        let app = AppModel()
        app.family.node.library = node.library
        FriendStore.save(FriendWait(server: try #require(URL(string: "http://100.88.12.34:8096/")), wait: "wait-token"))
        #expect(FriendStore.load() != nil, "The Keychain keeps no wait")
        return app
    }

    /// Waits, 5 s at most, until it is so.
    private func until(within seconds: Int = 5, _ so: () -> Bool) async -> Bool {
        for _ in 0..<(seconds * 20) {
            if so() { return true }
            try? await Task.sleep(for: .milliseconds(50))
        }
        return so()
    }

    private func over(_ app: AppModel) {
        app.friend.close()
        FriendStore.delete()
    }

    @Test("L’attente d’un ami : Mira quittée arrête le nœud, Mira rouverte le relance (I-2)")
    func waitGoesOn() async throws {
        let node = Node()
        let app = try waiting(node)
        defer { over(app) }
        app.friend.start()
        #expect(await until { app.family.node.relay != nil })
        #expect(app.friend.stage == .waiting && node.starts == 1)
        app.background()
        #expect(await until { app.family.node.state == "off" }, "The node went on off screen")
        #expect(node.stops == 1)
        app.foreground()
        #expect(await until { app.family.node.relay != nil }, "The node never came back")
        #expect(node.starts == 2 && app.friend.stage == .waiting)
        // The page closed: nothing to come back for.
        app.friend.close()
        app.background()
        #expect(await until { app.family.node.state == "off" })
        app.foreground()
        try? await Task.sleep(for: .milliseconds(300))
        #expect(node.starts == 2)
    }

    @Test("Une attente commencée hors de l’écran : son relais est vérifié au retour (I-2)")
    func waitBegunAway() async throws {
        let node = Node()
        let app = try waiting(node)
        defer { over(app) }
        app.background()
        app.friend.start()
        #expect(await until { app.family.node.relay != nil })
        app.foreground()
        #expect(await until { node.checks > 0 }, "The relay iOS took was never checked")
        #expect(node.starts == 1)
    }

    @Test("La dernière chose finie hors de l’écran arrête aussi le nœud du foyer ou d’un ami (I-1)")
    func stopsOnceNothingIsLeft() async throws {
        let node = Node()
        let app = try waiting(node)
        defer { over(app) }
        app.background()
        app.friend.start()
        #expect(await until { app.family.node.relay != nil })
        app.keepingEnded()
        #expect(await until { app.family.node.state == "off" }, "The node went on with nothing left to do")
        #expect(node.stops == 1)
    }

    @Test("L’invitation d’un second ami : quitter le serveur du premier se demande d’abord (audit du 22/12, I-6)")
    func secondFriend() async throws {
        let node = Node()
        FriendStore.delete()
        let first = try #require(URL(string: "http://100.88.12.34:8096/")), second = try #require(URL(string: "http://100.88.56.78:8096/"))
        SessionStore.save(Session(server: first, serverId: "", serverName: "Alex", userId: "sam", userName: "Sam", token: "token", deviceId: "mira-friend-0011"))
        let app = AppModel()
        app.family.node.library = node.library
        defer {
            SessionStore.delete()
            over(app)
        }
        try #require(app.session != nil, "The Keychain keeps no session")
        #expect(await until { app.family.node.relay != nil })
        let starts = node.starts
        app.friend.openLink(JoinLink(kind: .friend, address: second, key: "tskey-auth-second"))
        await app.friend.begin()
        #expect(app.friend.asksSwitch && app.session?.server == first, "It left the first friend without a word")
        #expect(node.logouts == 0 && node.starts == starts)
        app.friend.asksSwitch = false
        // The first friend's stop is not over when the second one's start is asked: it must not undo it.
        node.stopTakes = .milliseconds(100)
        await app.friend.begin(switching: true)
        #expect(app.session == nil && node.logouts == 1 && node.starts == starts + 1)
        try await Task.sleep(for: .milliseconds(300))
        #expect(node.running && app.family.node.relay != nil, "The first friend's stop took the second one's node down")
    }

    @Test("D’un ami à l’autre : l’iPhone quitte le réseau du premier avant d’entrer dans celui du second (C4-2)")
    func anotherFriend() async throws {
        let node = Node()
        FriendStore.delete()
        HomeNode.forget()
        let first = try #require(URL(string: "http://100.88.12.34:8096/")), second = try #require(URL(string: "http://100.88.56.78:8096/"))
        func session() -> Session { Session(server: first, serverId: "", serverName: "Alex", userId: "sam", userName: "Sam", token: "token", deviceId: "mira-friend-0011") }
        SessionStore.save(session())
        let app = AppModel()
        app.family.node.library = node.library
        defer {
            SessionStore.delete()
            over(app)
        }
        try #require(app.session != nil, "The Keychain keeps no session")
        #expect(await until { app.family.node.relay != nil })
        // Signed out here: off Alex's network by itself, so that the next key is read.
        app.signOut()
        // Their Jellyfin is told first, and nothing answers there: its request takes its time.
        #expect(await until(within: 30) { node.logouts == 1 && !node.running }, "Signed out, it stayed on the first friend's network")
        app.friend.openLink(JoinLink(kind: .friend, address: second, key: "tskey-auth-second"))
        await app.friend.begin()
        #expect(node.logouts == 1 && node.running, "Nothing left to leave")
        // The same invite pressed again: nothing to leave either, its key may be spent already.
        await app.friend.begin()
        #expect(node.logouts == 1)
        // An invite used and never answered, its page closed, then another friend's.
        FriendStore.save(FriendWait(server: second, wait: "wait-token"))
        app.friend.start()
        #expect(app.friend.stage == .waiting)
        app.friend.close()
        app.friend.openLink(JoinLink(kind: .friend, address: first, key: "tskey-auth-first"))
        await app.friend.begin()
        #expect(node.logouts == 2 && node.running && FriendStore.load() == nil, "Still on the network of the friend who never answered")
    }

    @Test("Le lien d’un autre foyer sur un iPhone déjà dans un foyer rejoint par un lien : il dit de quitter d’abord le premier (H-1)")
    func secondHome() async throws {
        let node = Node()
        let address = try #require(URL(string: "http://100.88.12.34:8096/"))
        let home = "0123456789abcdef0123456789abcdef"
        HomeStore.save(HomeMembership(server: address, serverId: home, name: "Maison", token: "t", deviceId: "mira-home-0011", throughTailnet: true,
                                      profiles: [HomeProfile(id: "sam", name: "Sam", imageTag: nil, pin: false)], current: nil))
        let app = AppModel()
        app.family.node.library = node.library
        defer {
            HomeStore.delete()
            app.friend.close()
            app.family.node.route(nil)
        }
        try #require(app.family.membership != nil, "The Keychain keeps no home")
        func link(_ id: String, _ address: String, ends: TimeInterval = 3600) throws -> String {
            let json: [String: Any] = ["v": 1, "name": "Alex", "id": id, "url": address, "key": "tskey-auth-kAbC123CNTRL-0123456789abcdef", "until": Int(Date().timeIntervalSince1970 + ends)]
            return HomeLink.page + (try JSONSerialization.data(withJSONObject: json)).base64EncodedString()
                .replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
        }
        let other = "ffffffffffffffffffffffffffffffff"
        app.family.openLink(try link(other, "http://100.88.56.78:8096"))
        #expect(app.friend.stage == .ended(HomeText.join("Alex"), HomeText.inHomeAlready))
        #expect(app.family.stage == .hall, "Its own home stays as it was")
        app.friend.close()
        // This home's own link: its hall, as before.
        app.family.openLink(try link(home, "http://100.88.12.34:8096"))
        #expect(app.friend.stage == .none && app.family.stage == .hall)
        // An expired one says so: leaving the home would bring nothing.
        app.family.openLink(try link(other, "http://100.88.56.78:8096", ends: -3600))
        #expect(app.friend.stage == .none && app.family.said == HomeText.linkExpired("Alex"))
    }
}
