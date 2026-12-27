import Foundation
import Testing
@testable import Mira

/// The name an administrator gave the account on Jellyfin since it signed in here (the cases of Core's RenamedAsync).
@Suite("Compte renommé sur Jellyfin")
struct AccountNameTests {
    @Test("Son nouveau nom, une fois ; un autre compte, sans nom ou le même n'y changent rien")
    func renamed() throws {
        let session = Session(server: try #require(URL(string: "http://192.168.1.42:8096")), serverId: "s", serverName: "Maison", userId: "user-1", userName: "Alice", token: "secret", proofKey: "k")
        func account(_ json: String) throws -> AccountInfo { try JSON.decoder.decode(AccountInfo.self, from: Data(json.utf8)) }
        let new = try #require(session.renamed(try account(#"{"Id": "user-1", "Name": "Alicia"}"#)))
        #expect(new.userName == "Alicia" && new.userId == "user-1" && new.token == "secret" && new.proofKey == "k")
        #expect(try new.renamed(account(#"{"Id": "user-1", "Name": "Alicia"}"#)) == nil)
        #expect(try session.renamed(account(#"{"Id": "user-2", "Name": "Sam"}"#)) == nil)
        #expect(try session.renamed(account(#"{"Id": "user-1"}"#)) == nil && session.renamed(account(#"{"Id": "user-1", "Name": ""}"#)) == nil)
    }
}
