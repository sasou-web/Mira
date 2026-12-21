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
        var starts = 0, checks = 0, stops = 0
        var running = false

        var status: TailnetStatus { running ? TailnetStatus(state: "running", relay: "http://127.0.0.1:9/relay-secret-0123456789") : .off }

        var library: HomeNode.Library {
            HomeNode.Library(start: { _ in
                self.starts += 1
                self.running = true
                return self.status
            }, status: { self.status }, check: {
                self.checks += 1
                return self.status
            }, stop: {
                self.stops += 1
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
    private func until(_ so: () -> Bool) async -> Bool {
        for _ in 0..<100 {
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
}
