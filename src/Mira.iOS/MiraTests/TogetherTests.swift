import Foundation
import Testing
@testable import Mira

private final class SyncFixture {
    /// tests/fixtures/syncplay.json, shared with Mira web and Mira for Windows and Mac.
    static func load() throws -> [String: Any] {
        let url = try #require(Bundle(for: SyncFixture.self).url(forResource: "syncplay", withExtension: "json"))
        return try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
    }
}

@Suite("Regarder ensemble")
struct TogetherTests {
    private func groups(_ value: Any?) throws -> [SyncGroup] {
        let data = try JSONSerialization.data(withJSONObject: value ?? [])
        return try JSON.decoder.decode([SyncGroup].self, from: data)
    }

    @Test("L'heure de Jellyfin et l'écart d'horloge (syncplay.json)")
    func clock() throws {
        let fixture = try SyncFixture.load()
        for case let entry as [Any] in try #require(fixture["times"] as? [Any]) {
            #expect(SyncRules.serverTime(entry[0] as? String) == (entry[1] as? NSNumber)?.doubleValue, "\(entry)")
        }
        for case let entry as [Any] in try #require(fixture["clock"] as? [Any]) {
            let samples = (entry[0] as? [[String: Double]] ?? []).map {
                SyncRules.ClockSample(sent: $0["sent"]!, received: $0["received"]!, serverIn: $0["serverIn"]!, serverOut: $0["serverOut"]!)
            }
            let best = SyncRules.clockOffset(samples)
            #expect(best?.offset == (entry[1] as? NSNumber)?.doubleValue, "\(entry)")
            #expect(best?.trip == (entry[2] as? NSNumber)?.doubleValue, "\(entry)")
        }
    }

    @Test("Ce qu'une commande du groupe demande au lecteur")
    func commands() throws {
        let fixture = try SyncFixture.load()
        for case let entry as [Any] in try #require(fixture["commands"] as? [Any]) {
            let offset = try #require(entry[0] as? NSNumber).doubleValue, now = try #require(entry[1] as? NSNumber).doubleValue
            let data = try #require(entry[2] as? [String: Any])
            let plan = SyncRules.commandPlan(command: data["Command"] as? String, when: data["When"] as? String,
                                             positionTicks: (data["PositionTicks"] as? NSNumber)?.int64Value, offset: offset, now: now)
            if let expected = entry[3] as? [String: Any] {
                #expect(plan?.action.rawValue == expected["action"] as? String, "\(entry)")
                #expect(plan.map { $0.wait * 1000 } == (expected["wait"] as? NSNumber)?.doubleValue, "\(entry)")
                #expect(abs((plan?.position ?? -1) - ((expected["position"] as? NSNumber)?.doubleValue ?? 0)) < 0.000001, "\(entry)")
            } else {
                #expect(plan == nil, "\(entry)")
            }
        }
        #expect(SyncRules.needsSeek(10, 10.6) && !SyncRules.needsSeek(10, 10.4))
        #expect(SyncRules.needsSeek(10, 10.4, paused: true) && !SyncRules.needsSeek(10, 10.03, paused: true))
    }

    @Test("Rattraper le groupe pendant la lecture (syncplay.json)")
    func catchup() throws {
        let fixture = try SyncFixture.load()
        for case let entry as [Any] in try #require(fixture["catchups"] as? [Any]) {
            let expected = try #require(entry[4] as? [String: Any])
            let found = SyncRules.catchup(drift: try #require(entry[0] as? NSNumber).doubleValue, speed: try #require(entry[1] as? NSNumber).doubleValue,
                                          strikes: try #require(entry[2] as? NSNumber).intValue, canJump: try #require(entry[3] as? Bool))
            #expect(found == SyncRules.Catchup(speed: try #require(expected["speed"] as? NSNumber).doubleValue, jump: try #require(expected["jump"] as? Bool),
                                               strikes: try #require(expected["strikes"] as? NSNumber).intValue), "\(entry)")
        }
        for case let entry as [Any] in try #require(fixture["groupPositions"] as? [Any]) {
            let numbers = entry.compactMap { ($0 as? NSNumber)?.doubleValue }
            #expect(numbers.count == 4 && abs(SyncRules.groupPosition(numbers[0], since: numbers[1], now: numbers[2]) - numbers[3]) < 0.000001, "\(entry)")
        }
    }

    @Test("Le titre d'une file, l'hôte d'un groupe, le groupe d'une invitation, le retour dans le groupe")
    func groupsAndQueue() throws {
        let fixture = try SyncFixture.load()
        for case let entry as [Any] in try #require(fixture["queue"] as? [Any]) {
            let found = SyncRules.queueItem(entry[0] as? [String: Any] ?? [:])
            if let expected = entry[1] as? [String: Any] {
                #expect(found == SyncQueue(itemId: expected["itemId"] as! String, playlistItemId: expected["playlistItemId"] as! String,
                                           startTicks: (expected["startTicks"] as! NSNumber).int64Value))
            } else {
                #expect(found == nil)
            }
        }
        // A member's Cancel on the countdown: the group stays on its episode.
        for case let entry as [Any] in try #require(fixture["stays"] as? [Any]) {
            #expect(SyncRules.staysOn(entry[0] as? [String: Any] ?? [:]) == entry[1] as? String)
        }
        for case let entry as [Any] in try #require(fixture["hosts"] as? [Any]) {
            #expect(SyncRules.groupHost(entry[0] as? String) == entry[1] as? String, "\(entry)")
        }
        #expect(SyncRules.groupHost("mira’s group") == "mira")
        for case let entry as [Any] in try #require(fixture["finds"] as? [Any]) {
            let found = SyncRules.findGroup(try groups(entry[0]), id: entry[1] as? String, host: entry[2] as? String)
            #expect(found?.groupId == entry[3] as? String, "\(entry)")
        }
        for case let entry as [Any] in try #require(fixture["rejoins"] as? [Any]) {
            let lost = try #require(try groups([entry[1]]).first)
            let plan = SyncRules.rejoinPlan(try groups(entry[0]), lost: lost, made: entry[2] as? Bool ?? false)
            let expected: SyncRules.Rejoin? = (entry[3] as? [String: String]).flatMap { $0["join"].map { .join($0) } ?? $0["create"].map { .create($0) } }
            #expect(plan == expected, "\(entry)")
        }
    }

    @Test("Le lien d'invitation sans lien de party : mira://ensemble, relu comme Windows et Mac le relisent")
    func invites() throws {
        let fixture = try SyncFixture.load()
        let invites = try #require(fixture["invites"] as? [Any])
        let appLinks = try #require(fixture["appLinks"] as? [Any])
        for case let entry as [Any] in invites + appLinks {
            let address = try #require(entry[0] as? String)
            let server = try #require(URL(string: address))
            let link = SyncRules.appLink(server: server, groupId: entry[1] as! String, host: entry[2] as? String)
            #expect(link == entry[3] as? String, "\(entry)")
            let read = SyncRules.groupLink(try #require(URL(string: link)))
            var trimmed = address
            while trimmed.hasSuffix("/") { trimmed.removeLast() }
            #expect(read?.groupId == entry[1] as? String && read?.host == entry[2] as? String && read?.server.absoluteString == trimmed, "\(entry)")
        }
        for case let bad as String in try #require(fixture["badAppLinks"] as? [Any]) {
            if let url = URL(string: bad) { #expect(SyncRules.groupLink(url) == nil, "\(bad)") }
        }
    }

    @Test("Remplacer le titre du groupe : seulement un autre titre, groupe en cours")
    func replaces() throws {
        let fixture = try SyncFixture.load()
        for case let entry as [Any] in try #require(fixture["replaces"] as? [Any]) {
            let group = try groups(entry[0] is NSNull ? [] : [entry[0]]).first
            let queue = (entry[1] as? [String: Any]).flatMap { fields -> SyncQueue? in
                guard let item = fields["itemId"] as? String else { return nil }
                return SyncQueue(itemId: item, playlistItemId: fields["playlistItemId"] as? String ?? "", startTicks: 0)
            }
            #expect(SyncRules.asksToReplace(group, queue, itemId: entry[2] as! String) == entry[3] as? Bool, "\(entry)")
        }
    }

    @Test("La suite de la série du groupe se lance sans la question (après Annuler à la fin d'un épisode)")
    func continues() throws {
        let fixture = try SyncFixture.load()
        for case let entry as [Any] in try #require(fixture["continues"] as? [Any]) {
            let items = try [entry[0], entry[1]].map { try JSON.decoder.decode(Item.self, from: JSONSerialization.data(withJSONObject: $0)) }
            #expect(SyncRules.continues(items[0], items[1]) == entry[2] as? Bool, "\(entry)")
        }
    }

    @Test("Le bouton du groupe au-dessus des onglets : le compte, et ce que le groupe fait quand il retient l'image")
    func indicators() throws {
        let fixture = try SyncFixture.load()
        for case let entry as [Any] in try #require(fixture["indicators"] as? [Any]) {
            let group = try #require(try groups([entry[0]]).first)
            let me = entry[1] as? String
            #expect(SyncRules.countText(group) == entry[2] as? String, "\(entry)")
            let status = SyncRules.groupStatus(group, me: me)
            let text = SyncRules.indicatorText(group, me: me)
            #expect(text.hasSuffix(" · \(status.text)") == status.alert, "\(entry)")
        }
        let crowd = SyncGroup(groupId: "g", groupName: nil, state: "Playing", participants: (1...120).map { "p\($0)" })
        #expect(SyncRules.countText(crowd) == "99+")
    }

    @Test("La version de Mira de chacun, dans la feuille du groupe (syncplay.json)")
    func versions() throws {
        let fixture = try SyncFixture.load()
        for case let entry as [Any] in try #require(fixture["versions"] as? [Any]) {
            let seen = try #require(entry[0] as? [String: Any])
            let apps = try #require(seen["apps"] as? [[String]]).map { GroupApp(name: $0[0], client: $0[1], version: $0[2]) }
            let me = seen["me"] as? String
            let lines = GroupVersions.lines(try #require(seen["people"] as? [String]), me: me, mine: try #require(seen["mine"] as? String), apps: apps)
            let expected = try #require(entry[1] as? [[Any]])
            #expect(lines.map(\.name) == expected.map { $0[0] as? String }, "\(entry)")
            #expect(lines.map(\.says) == expected.map { $0[1] as? String }, "\(entry)")
            #expect(lines.map(\.older) == expected.map { $0[2] as? Bool }, "\(entry)")
            #expect(lines.filter(\.me).count == (me == nil ? 0 : 1) && (me == nil || lines[0].me), "\(entry)")
            #expect(GroupVersions.behind(lines) == entry[2] as? Bool, "\(entry)")
        }
        #expect(GroupVersions.spoken(.init(name: "Sam", me: false, says: "0.9.30", older: false)) == "Sam, Mira 0.9.30")
        #expect(GroupVersions.spoken(.init(name: "Léa", me: false, says: "Jellyfin Web", older: false)) == "Léa, Jellyfin Web")
        #expect(GroupVersions.spoken(.init(name: "Noa", me: false, says: nil, older: false)) == "Noa")
        let answer = Data(#"{"apps":[{"name":"Sam","client":"Mira","version":"0.9.30"},{"name":"Léa","client":"Jellyfin Web"},{"client":"Mira"},3]}"#.utf8)
        #expect(GroupVersions.parse(answer) == [GroupApp(name: "Sam", client: "Mira", version: "0.9.30"), GroupApp(name: "Léa", client: "Jellyfin Web", version: "")])
        // An older extension answers with its page.
        #expect(GroupVersions.parse(Data("<html></html>".utf8)).isEmpty)
    }

    @Test("Invité d'une party : appareil tiré de celui de l'iPhone, prénom nettoyé, comme Core")
    func partyGuest() {
        // The same as Together.GuestDevice of Core for this id.
        #expect(SyncRules.guestDevice("0123456789abcdef0123456789abcdef") == "a851d4911245d041b23feb6f495d6c13")
        #expect(SyncRules.guestDevice("autre-appareil") != SyncRules.guestDevice("0123456789abcdef0123456789abcdef"))
        #expect(SyncRules.partyName("  Léa\u{7}  ") == "Léa")
        #expect(SyncRules.partyName(String(repeating: "a", count: 40)).count == 30)
        #expect(SyncRules.partyName(" \n ").isEmpty)
    }

    @Test("Un lien de party : son code et son Jellyfin, rien d'autre")
    func partyLinks() throws {
        let link = try #require(URL(string: "mira://party/AbCdEfGhIjKlMnOpQr_-12?server=https%3A%2F%2Fjellyfin-pc.tail1234.ts.net&id=0123456789abcdef0123456789abcdef"))
        let party = try #require(SyncRules.partyLink(link))
        #expect(party.code == "AbCdEfGhIjKlMnOpQr_-12")
        #expect(party.server.absoluteString == "https://jellyfin-pc.tail1234.ts.net")
        #expect(SyncRules.guestServer(party.server).absoluteString == "https://jellyfin-pc.tail1234.ts.net/Mira/guest/")
        for bad in ["mira://party/short?server=http%3A%2F%2F192.168.1.2%3A8096",
                    "mira://party/AbCdEfGhIjKlMnOpQr_-12?server=file%3A%2F%2F%2Fetc",
                    "mira://party/AbCdEfGhIjKlMnOpQr_-12",
                    "https://party/AbCdEfGhIjKlMnOpQr_-12?server=http%3A%2F%2F192.168.1.2%3A8096"] {
            let url = try #require(URL(string: bad))
            #expect(SyncRules.partyLink(url) == nil, "\(bad)")
        }
    }

    @Test("Un groupe fait ici reçoit le film en cours, le second comme le premier ; celui d'un ami garde le sien (C5-7)")
    func putsOn() {
        let on = SyncQueue(itemId: "autre", playlistItemId: "p1", startTicks: 0)
        #expect(SyncRules.putsOn(made: true, queue: nil, playing: "film") == "film")
        #expect(SyncRules.putsOn(made: true, queue: on, playing: "film") == nil)
        #expect(SyncRules.putsOn(made: false, queue: nil, playing: "film") == nil)
        #expect(SyncRules.putsOn(made: true, queue: nil, playing: nil) == nil)
    }

    @Test("Invité d'une party : l'extension est là sans la chercher, sa passerelle répond 404 à Mira/")
    func partyGuestExtension() async throws {
        let home = try #require(URL(string: "https://jellyfin-pc.tail1234.ts.net"))
        let based = try #require(URL(string: "http://192.168.1.42:8096/jellyfin/"))
        let page = try #require(URL(string: "http://192.168.1.42:8096/Mira/"))
        #expect(SyncRules.isGuestServer(SyncRules.guestServer(home)))
        #expect(SyncRules.isGuestServer(SyncRules.guestServer(based)))
        #expect(!SyncRules.isGuestServer(home))
        #expect(!SyncRules.isGuestServer(based))
        #expect(!SyncRules.isGuestServer(page))
        // Its player takes the extension's HLS playlists (Mira/hls, which the gateway lets through): subtitles in time.
        let guest = JellyfinClient(server: SyncRules.guestServer(home), device: DeviceIdentity(id: "d1", name: "iPhone", version: "0.9.6"), token: "t0k", userId: "u1")
        let found = await guest.hasMiraExtension()
        #expect(found)
    }
}
