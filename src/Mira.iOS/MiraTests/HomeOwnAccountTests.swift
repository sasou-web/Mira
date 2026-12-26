import Foundation
import Testing
@testable import Mira

/// « I have my own account » while the library of the home's last profile is under « Who's watching? » (« Ask every time
/// Mira opens », or the home's own link opened again): the usual sign-in, as on Windows and Mac, not that library
/// (Family.ownAccount; C4-4 of the hunt of 2026-12-24).
@Suite("« J'ai mon propre compte » dans un foyer", .serialized)
@MainActor
struct HomeOwnAccountTests {
    private static let address = "http://192.168.1.42:8096", id = "0123456789abcdef0123456789abcdef"

    /// Mira in the home, signed in to its Jellyfin as Sam, with the home's device id or with this iPhone's own (nil).
    private func app(device: String?) throws -> AppModel {
        let server = try #require(URL(string: Self.address))
        HomeStore.save(HomeMembership(server: server, serverId: Self.id, name: "Maison", token: "t", deviceId: "mira-home-0011", throughTailnet: false,
                                      profiles: [HomeProfile(id: "sam", name: "Sam", imageTag: nil, pin: false)], current: device == nil ? nil : "sam"))
        let app = AppModel()
        app.family.load = { _ in throw URLError(.timedOut) }
        app.switchSession(Session(server: server, serverId: Self.id, serverName: "Maison", userId: "sam", userName: "Sam", token: "own-account-test", deviceId: device), typed: nil)
        return app
    }

    /// Nothing of the test left on this iPhone.
    private func end(_ app: AppModel) {
        if app.session != nil { app.signOut() }
        HomeStore.delete()
    }

    @Test("Un profil ouvert sous « Who's watching? » : déconnecté, la page de connexion, le foyer gardé")
    func overAProfile() throws {
        let app = try app(device: "mira-home-0011")
        defer { end(app) }
        app.family.showHall()
        app.family.ownAccount()
        #expect(app.session == nil, "The last profile's library opens in place of the sign-in")
        #expect(app.family.stage == .none, "« Who's watching? » comes back over the sign-in")
        #expect(app.family.membership != nil && app.family.membership?.current == nil)
    }

    @Test("Son propre compte ouvert sous « Who's watching? » : il reste ouvert")
    func overOnesOwn() throws {
        let app = try app(device: nil)
        defer { end(app) }
        app.family.showHall()
        app.family.ownAccount()
        #expect(app.session?.token == "own-account-test" && app.family.stage == .none && app.family.membership != nil)
    }

    @Test("Le lien d'un autre foyer mis de côté : le profil ouvert reste ouvert")
    func anotherHomesLink() throws {
        let app = try app(device: "mira-home-0011")
        defer { end(app) }
        let link = #"{"v":1,"name":"Alex","id":"ffffffffffffffffffffffffffffffff","url":"http://100.88.12.34:8096","key":"tskey-auth-test0123456789","until":1000}"#
        let data = Data(link.utf8).base64EncodedString().replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
        app.family.openLink("mira://home#" + data)
        guard case .join = app.family.stage else {
            Issue.record("The link opened no card: \(app.family.stage)")
            return
        }
        app.family.ownAccount()
        #expect(app.session?.token == "own-account-test" && app.family.stage == .none && app.family.membership?.current == "sam")
    }

    @Test("« Sign out » dans les réglages d'un profil : « Who's watching? », comme avant")
    func signOut() throws {
        let app = try app(device: "mira-home-0011")
        defer { end(app) }
        app.signOut()
        #expect(app.session == nil && app.family.stage == .hall)
    }
}
