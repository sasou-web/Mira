import Foundation
import Testing
@testable import Mira

/// The extension no longer knows this iPhone's token (401): its home turned off, or only its password changed
/// (Family.outOfHome). A home turned off has no password left to type.
@Suite("Le foyer désactivé par son administrateur", .serialized)
@MainActor
struct HomeTurnedOffTests {
    /// Mira in that home, whose extension refuses its token and says this of the home (nil: it doesn't answer).
    private func app(_ home: String?) throws -> AppModel {
        let server = try #require(URL(string: "http://192.168.1.42:8096"))
        HomeStore.save(HomeMembership(server: server, serverId: nil, name: "Maison", token: "t", deviceId: "mira-home-0011", throughTailnet: false,
                                      profiles: [HomeProfile(id: "sam", name: "Sam", imageTag: nil, pin: false)], current: nil))
        let app = AppModel()
        #expect(app.family.membership != nil, "The Keychain keeps no home")
        app.family.load = { request in
            guard let url = request.url else { throw URLError(.badURL) }
            let state = url.path == "/Mira/home"
            guard let body = state ? home : #"{"error":"This device is no longer in the home."}"# else { throw URLError(.timedOut) }
            guard let answer = HTTPURLResponse(url: url, statusCode: state ? 200 : 401, httpVersion: nil, headerFields: ["Content-Type": "application/json"]) else { throw URLError(.badURL) }
            return (Data(body.utf8), answer)
        }
        app.family.showHall()
        return app
    }

    private func card(_ app: AppModel) -> Family.JoinCard? {
        if case let .join(card) = app.family.stage { card } else { nil }
    }

    @Test("Foyer désactivé : l’iPhone l’oublie et revient à la connexion, qui dit pourquoi")
    func turnedOff() async throws {
        let app = try app(#"{"home":false}"#)
        defer { HomeStore.delete() }
        await app.family.refresh()
        #expect(app.family.stage == .none && app.family.membership == nil, "A password asked for a home that is off")
        #expect(app.notice == HomeText.turnedOffSignIn("Maison"))
    }

    @Test("Un profil touché dans « Who's watching? » d’un foyer désactivé : pareil")
    func turnedOffAtAProfile() async throws {
        let app = try app(#"{"home":false}"#)
        defer { HomeStore.delete() }
        let sam = try #require(app.family.membership?.profiles.first)
        await app.family.open(sam, pin: nil)
        #expect(app.family.stage == .none && app.family.membership == nil && app.family.busy == nil)
        #expect(app.notice == HomeText.turnedOffSignIn("Maison"))
    }

    @Test("Mot de passe changé, ou état du foyer inconnu : le mot de passe est redemandé et le foyer gardé", arguments: [#"{"home":true}"#, "{}", nil])
    func passwordChanged(_ home: String?) async throws {
        let app = try app(home)
        defer { HomeStore.delete() }
        await app.family.refresh()
        #expect(card(app)?.canJoin == true && app.family.membership != nil)
        #expect(app.family.said == "This device is no longer in the home.")
    }
}
