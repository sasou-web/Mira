import Foundation
import Testing
@testable import Mira

/// « Le foyer » on the iPhone: the home link the extension makes read back (and nothing else taken for one), as
/// FamilyTests of Core; the refusals of /Mira/home as the app shows them.
@Suite("Foyer")
struct FamilyTests {
    private static let id = "0123456789abcdef0123456789abcdef"
    private static let until = Date().addingTimeInterval(48 * 3600)

    /// A link as HomeTailnet.Link of the extension writes it: its page, then base64url of its JSON.
    private func made(address: String = "http://100.88.12.34:8096", key: String = "tskey-auth-kAbC123CNTRL-0123456789abcdef", name: String = "Maison",
                      version: Int = 1, until: Date = FamilyTests.until) -> String {
        let json: [String: Any] = ["v": version, "name": name, "id": Self.id, "url": address, "key": key, "until": Int(until.timeIntervalSince1970)]
        let data = (try? JSONSerialization.data(withJSONObject: json)) ?? Data()
        return HomeLink.page + data.base64EncodedString().replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
    }

    @Test("Le lien que fait l’extension se relit, sur sa page comme dans Mira")
    func readBack() throws {
        let page = made()
        let data = String(page[page.index(after: try #require(page.firstIndex(of: "#")))...])
        for text in [page, HomeLink.app + data, "mira://home/#" + data] {
            let link = try #require(HomeLink.read(text), "\(text.prefix(20))")
            #expect(link.name == "Maison" && link.serverId == Self.id && link.key == "tskey-auth-kAbC123CNTRL-0123456789abcdef")
            #expect(link.address.absoluteString == "http://100.88.12.34:8096/")
            #expect(link.host == "100.88.12.34")
            #expect(!link.expired() && link.expired(Self.until.addingTimeInterval(1)))
            #expect(link.is("01234567-89ab-cdef-0123-456789ABCDEF") && !link.is("ffffffffffffffffffffffffffffffff") && !link.is(nil))
        }
        #expect(HomeLink.read(made(address: "http://100.88.12.34:8096/jellyfin"))?.address.absoluteString == "http://100.88.12.34:8096/jellyfin/")
        #expect(HomeLink.read(made(address: "http://[fd7a:115c:a1e0::1]:8096"))?.host == "fd7a:115c:a1e0::1")
    }

    private final class Bundled {}

    @Test("À l’ouverture, le dernier profil tout droit, le hall seulement quand il le faut (tests/fixtures/home-start.json)")
    func start() throws {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "home-start", withExtension: "json"))
        let fixture = try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
        let cases = try #require(fixture["cases"] as? [[String: Any]])
        for row in cases {
            let why = row["why"] as? String ?? ""
            let h = try #require(row["home"] as? [String: Any])
            let server = try #require(URL(string: "http://192.168.1.42:8096/"))
            var home = HomeMembership(server: server, serverId: nil, name: "Maison", token: "t",
                                      deviceId: "mira-home-0011", throughTailnet: false,
                                      profiles: (h["profiles"] as? [String] ?? []).map { HomeProfile(id: $0, name: $0, imageTag: nil, pin: false) },
                                      current: h["current"] as? String)
            home.askEveryOpening = h["ask"] as? Bool
            var session: Session?
            if let saved = row["saved"] as? [String: Any] {
                let address = try #require(URL(string: saved["server"] as? String ?? ""))
                session = Session(server: address, serverId: "", serverName: "Maison",
                                  userId: saved["user"] as? String ?? "", userName: "x", token: "token", deviceId: saved["device"] as? String)
            }
            #expect(HomeStart.at(home, session).rawValue == row["opens"] as? String, "\(why)")
        }
        // Kept with the home, off for a home saved before it existed.
        let old = #"{"server":"http://192.168.1.42:8096/","name":"Maison","token":"t","deviceId":"d","throughTailnet":false,"profiles":[],"current":"sam"}"#
        var read = try JSONDecoder().decode(HomeMembership.self, from: Data(old.utf8))
        #expect(!read.asksEveryOpening, "Off at first")
        read.askEveryOpening = true
        #expect(try JSONDecoder().decode(HomeMembership.self, from: JSONEncoder().encode(read)).asksEveryOpening, "Kept once on")
    }

    @Test("Rien d’autre n’est pris pour un lien du foyer")
    func nothingElse() {
        #expect(HomeLink.read(made(address: "http://192.168.1.42:8096")) == nil, "An address outside Tailscale's")
        #expect(HomeLink.read(made(address: "http://jellyfin.example.com")) == nil, "A name, which could be anywhere")
        #expect(HomeLink.read(made(address: "http://alex:secret@100.88.12.34:8096")) == nil, "Credentials in the address")
        #expect(HomeLink.read(made(key: "not-a-key")) == nil, "A key that is not Tailscale's")
        #expect(HomeLink.read(made(version: 2)) == nil, "Another version")
        let page = made()
        #expect(HomeLink.read(String(page.dropLast(6))) == nil, "Cut short")
        #expect(HomeLink.read(page + "<script>") == nil, "Something after it")
        #expect(HomeLink.read("mira://party/abc") == nil, "Another link")
        #expect(HomeLink.read("https://example.com/home#" + page.split(separator: "#")[1]) == nil, "Another site")
        let odd = HomeLink.read(made(name: "Chez\u{7} Alex " + String(repeating: "x", count: 120)))
        #expect(odd != nil && odd?.name.contains("\u{7}") == false && (odd?.name.count ?? 99) <= 80, "A name cleaned and kept short")
        #expect(HomeLink.read(made(until: Date(timeIntervalSince1970: 1000)))?.expired() == true, "Read, but expired")
    }

    @Test("Les refus du foyer, comme l’extension répond")
    func refusals() {
        func kind(_ path: String, _ status: Int, _ answer: HomeAnswer? = nil, pinSent: Bool = false) -> HomeRefusal {
            HomeAPI.refusal(path, status: status, answer: answer, pinSent: pinSent).kind
        }
        let pin = HomeAnswer(error: "That’s not the right PIN.", pin: true, left: 3)
        #expect(kind("Mira/home/join", 401) == .wrong)
        #expect(kind("Mira/home/join", 404) == .noHome)
        #expect(kind("Mira/home/join", 409) == .full)
        #expect(kind("Mira/home/join", 429) == .tooMany)
        #expect(kind("Mira/home/profiles", 401) == .outOfHome)
        #expect(kind("Mira/home/open", 404) == .notInHome)
        #expect(kind("Mira/home/open", 403, pin) == .pinAsked, "No PIN sent: asked")
        #expect(kind("Mira/home/open", 403, pin, pinSent: true) == .pinWrong, "A PIN sent: wrong")
        #expect(kind("Mira/home/open", 429, HomeAnswer(pin: true, wait: 300)) == .pinWait)
        #expect(kind("Mira/home/open", 502) == .notReady)
        let refused = HomeAPI.refusal("Mira/home/open", status: 403, answer: pin, pinSent: true)
        #expect(refused.message == "That’s not the right PIN." && refused.left == 3, "In the extension's words, with the tries left")
    }

    @Test("La box a changé l’adresse de Jellyfin : le foyer est demandé là où Jellyfin est maintenant, pas à l’adresse d’avant")
    func movedJellyfin() async {
        let suite = "mira.tests.family.\(UUID().uuidString)"
        defer { UserDefaults.standard.removePersistentDomain(forName: suite) }
        let id = "b6c2f1a0d4e94c0a9f3e2d1c0b9a8f7e", joined = URL(string: "http://192.168.1.42:8096")!, now = URL(string: "http://192.168.1.57:8096")!
        let way = Way(ask: { base, _ in base == now ? PublicInfo(id: id, productName: "Jellyfin Server") : nil }, suite: suite)
        await way.teach([now], id: id)
        await way.use(joined, id: id)
        let device = DeviceIdentity(id: "d", name: "iPhone", version: "1.0.0")
        #expect(await HomeAPI(base: joined, device: device, way: way).address("Mira/home/profiles").absoluteString == "http://192.168.1.57:8096/Mira/home/profiles")
        // Away from home, a home joined by its link goes through its own node: left as it is.
        let relay = URL(string: "http://127.0.0.1:48097/relay-secret-0123456789/http/100.88.12.34:8096")!
        #expect(await HomeAPI(base: relay, device: device, way: way).address("Mira/home").absoluteString == relay.absoluteString + "/Mira/home")
    }

    @Test("Les réponses du foyer se lisent")
    func answers() throws {
        let joined = #"{"token":"t0k3n","profiles":[{"id":"a1","name":"Sam","imageTag":null,"pin":false},{"id":"b2","name":"Lina","imageTag":"x9","pin":true}],"current":null,"deviceId":"mira-home-0011"}"#
        let answer = try HomeAPI.decoder.decode(HomeAnswer.self, from: Data(joined.utf8))
        #expect(answer.token == "t0k3n" && answer.deviceId == "mira-home-0011")
        #expect(answer.profiles?.map(\.name) == ["Sam", "Lina"] && answer.profiles?[1].pin == true && answer.profiles?[1].imageTag == "x9")
        let settings = #"{"home":true,"changed":"2026-11-19T13:26:08.1234567+00:00","minPassword":8,"stays":true,"profiles":[{"id":"a1","name":"Sam","imageTag":null,"admin":false,"disabled":false,"offered":true,"pin":false,"allLibraries":true,"maxRating":"PG-13"}],"devices":[{"id":"d1","name":"Mira on iPhone","joined":"2026-11-19T13:26:08Z","seen":"2026-11-19T14:00:00.5Z","profile":"a1","profileName":"Sam"}]}"#
        let home = try HomeAPI.decoder.decode(HomeSettings.self, from: Data(settings.utf8))
        #expect(home.home && home.profiles.first?.maxRating == "PG-13" && home.devices.first?.profileName == "Sam")
        #expect(home.changed != nil && home.devices.first?.seen != nil, "The extension's dates, with fractions of a second or not")
        #expect(home.stays == true)
        let older = try HomeAPI.decoder.decode(HomeSettings.self, from: Data(settings.replacingOccurrences(of: #""stays":true,"#, with: "").utf8))
        #expect(older.stays == nil, "An extension that signs every device out")
        let sam = try #require(home.devices.first)
        var out = try HomeAPI.decoder.decode(HomeDeviceInfo.self, from: Data(#"{"id":"d2","name":"iPhone","joined":"2026-11-19T13:26:08Z","seen":"2026-11-19T14:00:00Z","profile":null,"profileName":null,"waiting":true}"#.utf8))
        #expect(HomeText.has(out) != HomeText.has(sam) && HomeText.has(sam).contains("Sam"), "Put out by a new password, not only without a profile")
        let waiting = HomeText.has(out)
        out.waiting = nil
        #expect(HomeText.has(out) != waiting, "An older extension never says it")
    }

    // The short links (JoinLink of Core), as the extension makes them: kind, 100.88.12.34, port, the key without
    // « tskey-auth- », path; the same bytes as JoinLink.Make.
    private static let friendLink = "AmRYDCIfoB1rQWJDMTIzQ05UUkwtMDEyMzQ1Njc4OWFiY2RlZg"
    private static let homeLink = "AWRYDCIi2B1rQWJDMTIzQ05UUkwtMDEyMzQ1Njc4OWFiY2RlZi9qZWxseWZpbg"

    @Test("Le lien court d’un ami se relit, sur sa page comme dans Mira")
    func joinLinks() throws {
        for text in [JoinLink.page + Self.friendLink, JoinLink.app + Self.friendLink, "mira://join/#" + Self.friendLink] {
            let link = try #require(JoinLink.read(text), "\(text.prefix(20))")
            #expect(link.kind == .friend && link.key == "tskey-auth-kAbC123CNTRL-0123456789abcdef")
            #expect(link.address.absoluteString == "http://100.88.12.34:8096/" && link.host == "100.88.12.34")
        }
        let home = try #require(JoinLink.read(JoinLink.page + Self.homeLink))
        #expect(home.kind == .home && home.address.absoluteString == "http://100.88.12.34:8920/jellyfin/")
        // A home's short link opens the home's card: no name or id in it, read from the server once reached.
        let card = try #require(HomeLink.read(JoinLink.app + Self.homeLink))
        #expect(card.serverId.isEmpty && card.key == home.key && !card.expired() && !card.is("0123456789abcdef0123456789abcdef"))
        #expect(HomeLink.read(JoinLink.app + Self.friendLink) == nil, "A friend's invite is not a home link")
    }

    @Test("Rien d’autre n’est pris pour un lien court")
    func notJoinLinks() {
        #expect(JoinLink.read(JoinLink.page + "AsCoASofoB1rQWJDMTIzQ05UUkwtMDEyMzQ1Njc4OWFiY2RlZg") == nil, "An address outside Tailscale's")
        #expect(JoinLink.read(JoinLink.page + String(Self.friendLink.dropLast(8))) == nil, "Cut short")
        #expect(JoinLink.read(JoinLink.page + Self.friendLink + "<script>") == nil, "Something after it")
        #expect(JoinLink.read(JoinLink.page) == nil, "Nothing after the #")
        #expect(JoinLink.read("https://example.com/join#" + Self.friendLink) == nil, "Another site")
        #expect(JoinLink.read(HomeLink.page + Self.friendLink) == nil, "A home page's link")
    }
}
