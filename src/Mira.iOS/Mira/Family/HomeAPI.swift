import Foundation

/// A profile of the home: a Jellyfin account its administrator offered (never an administrator's), with a PIN or not.
struct HomeProfile: Codable, Sendable, Hashable, Identifiable {
    var id: String
    var name: String
    var imageTag: String?
    var pin: Bool
}

/// This iPhone in a home, kept in the Keychain (this device only): where the home's Jellyfin is, its own id, its name, the
/// home token, the device id of its profiles' sessions, whether it is reached through the home's own node (a home link),
/// and the profiles last read, for the hall to show at once (HomeMembership of Core).
struct HomeMembership: Codable, Sendable, Hashable {
    var server: URL
    var serverId: String?
    var name: String
    var token: String
    var deviceId: String
    /// Joined from a home link: `server` is on the home's tailnet, reached through the home's node.
    var throughTailnet: Bool
    var profiles: [HomeProfile] = []
    /// The profile open on this iPhone, as the home last said.
    var current: String?
    /// « Ask every time Mira opens », of this iPhone (off at first, nil in a home saved before it): « Who's watching? » at
    /// each start, not the last profile (HomeStart).
    var askEveryOpening: Bool? = nil

    var asksEveryOpening: Bool { askEveryOpening == true }

    /// This home joined again (new password, new link) keeps this iPhone's choices: the same Jellyfin by its id, by its
    /// address when one of the two has no id. Another home starts afresh (HomeMembership.WithChoicesOf of Core).
    func withChoices(of before: HomeMembership?) -> HomeMembership {
        guard let before else { return self }
        guard isAt(before.server, id: before.serverId) else { return self }
        var home = self
        home.askEveryOpening = before.askEveryOpening
        return home
    }

    /// Whether this home is that Jellyfin's: the same id, the same address when one of the two has no id.
    func isAt(_ address: URL, id: String?) -> Bool {
        if let id, let known = serverId { HomeLink.plain(id) == HomeLink.plain(known) } else { WayPlan.same(address, server) }
    }
}

/// Why the home said no (HomeRefusal of Core).
enum HomeRefusal: Sendable, Equatable {
    /// This Jellyfin has no home (turned off, never on, or its extension older than the home).
    case noHome
    /// Not the home's password.
    case wrong
    /// Too many tries: a few minutes to wait.
    case tooMany
    /// The home has its most devices.
    case full
    /// This iPhone is no longer in the home (removed, the password changed): its password again.
    case outOfHome
    /// The profile is no longer in the home.
    case notInHome
    /// The profile has a PIN: asked.
    case pinAsked
    case pinWrong
    /// Too many wrong PINs: `wait` seconds to wait.
    case pinWait
    /// Jellyfin did not answer the extension, or an administrator must first open the home's settings.
    case notReady
    case other
}

/// The home's refusal, in the extension's words (in Mira's language), and what it means.
struct HomeRefused: Error, Sendable, Equatable {
    var message: String
    var status: Int
    var kind: HomeRefusal
    var left: Int?
    var wait: Int?
}

/// A profile opened on this iPhone: a real session of its Jellyfin account, under the home's device id.
struct HomeOpened: Sendable, Equatable {
    var token: String
    var userId: String
    var userName: String
    var serverId: String?
    var deviceId: String
}

/// The answers of /Mira/home, every field optional (HomeAnswer of Core).
struct HomeAnswer: Decodable, Sendable {
    var home: Bool?
    var token: String?
    var profiles: [HomeProfile]?
    var current: String?
    var deviceId: String?
    var accessToken: String?
    var userId: String?
    var userName: String?
    var serverId: String?
    var error: String?
    var pin: Bool?
    var left: Int?
    var wait: Int?
    var policy: String?
    var link: String?
    var expires: Date?
    var missing: [String]?
    var needsId: Bool?
}

/// « Le foyer », the family's side of /Mira/home: no Jellyfin session, the home token in X-Mira-Home. `base` is where the
/// home's Jellyfin is reached: its address as this iPhone joined, or that address through the home node's relay away
/// from home. The extension says its refusals in Mira's language (Accept-Language).
struct HomeAPI: Sendable {
    let base: URL
    let device: DeviceIdentity
    /// The way to the Jellyfin signed in to, the home's: its requests take it as everything else does.
    var way = Way.shared
    /// How a request goes out (a stand-in in the tests).
    var load: Load = { try await HomeAPI.session.data(for: $0) }

    typealias Load = @Sendable (URLRequest) async throws -> (Data, URLResponse)

    static let header = "X-Mira-Home"

    static let session: URLSession = {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 15
        configuration.waitsForConnectivity = false
        configuration.urlCache = nil
        return URLSession(configuration: configuration)
    }()

    /// Whether this Jellyfin has a home: true or false; nil when its extension has none or it doesn't answer as one.
    func on() async -> Bool? {
        guard let (status, data, json) = try? await send("GET", "Mira/home", token: nil, body: nil, timeout: 6), status == 200, json else { return nil }
        return (try? Self.decoder.decode(HomeAnswer.self, from: data))?.home
    }

    /// The server's own id and name (System/Info/Public): the Jellyfin the link names, and what to call it.
    func serverInfo() async -> PublicInfo? {
        await Way.askJellyfin(base, 10)
    }

    /// This iPhone joins the home with its password: its home token, the profiles, the device id of its sessions.
    func join(password: String, name: String) async throws -> (token: String, profiles: [HomeProfile], deviceId: String) {
        let answer = try await family("POST", "Mira/home/join", token: nil, body: ["password": password, "device": device.id, "name": name])
        guard let token = answer?.token, !token.isEmpty, let deviceId = answer?.deviceId, !deviceId.isEmpty else { throw JellyfinError.notJellyfin }
        return (token, answer?.profiles ?? [], deviceId)
    }

    /// The profiles this iPhone may open now, and the one it has open.
    func profiles(token: String) async throws -> (profiles: [HomeProfile], current: String?, deviceId: String) {
        let answer = try await family("GET", "Mira/home/profiles", token: token, body: nil)
        guard let deviceId = answer?.deviceId, !deviceId.isEmpty else { throw JellyfinError.notJellyfin }
        return (answer?.profiles ?? [], answer?.current, deviceId)
    }

    /// A profile opened on this iPhone (its PIN when it has one); the session this iPhone had open there ends.
    func open(token: String, profile: String, pin: String?) async throws -> HomeOpened {
        var body: [String: Any] = ["profile": profile, "client": "Mira", "version": device.version]
        if let pin { body["pin"] = pin }
        let answer = try await family("POST", "Mira/home/open", token: token, body: body, pinSent: pin != nil)
        guard let access = answer?.accessToken, !access.isEmpty, let user = answer?.userId, !user.isEmpty, let deviceId = answer?.deviceId, !deviceId.isEmpty else {
            throw JellyfinError.notJellyfin
        }
        return HomeOpened(token: access, userId: user, userName: answer?.userName.flatMap { $0.isEmpty ? nil : $0 } ?? user, serverId: answer?.serverId, deviceId: deviceId)
    }

    /// This iPhone leaves the home: its token stops working, its profile's session ends. True once the home knows.
    func leave(token: String) async -> Bool {
        do {
            _ = try await family("POST", "Mira/home/leave", token: token, body: nil, timeout: 8)
            return true
        } catch let refused as HomeRefused where refused.kind == .outOfHome {
            return true
        } catch {
            return false
        }
    }

    /// A profile's picture for the hall: Jellyfin serves an account's picture without a session, by its tag.
    func picture(_ profile: HomeProfile, width: Int = 320) -> URL? {
        guard let tag = profile.imageTag, !tag.isEmpty else { return nil }
        var parts = URLComponents(url: base.appending(path: "Users/\(profile.id)/Images/Primary"), resolvingAgainstBaseURL: false)
        parts?.queryItems = [URLQueryItem(name: "maxWidth", value: String(width)), URLQueryItem(name: "tag", value: tag), URLQueryItem(name: "quality", value: "90")]
        return parts?.url
    }

    // MARK: Requests

    /// Where a request leaves for: the home's Jellyfin where the way finds it now, not only where this iPhone joined
    /// (the box gave its PC another address: the profile open went on there, and no other one opened any more).
    func address(_ path: String) async -> URL { await way.map(base.appending(path: path)) }

    /// A request of the family's side: its answer, or its refusal as a HomeRefused.
    private func family(_ method: String, _ path: String, token: String?, body: [String: Any]?, pinSent: Bool = false, timeout: TimeInterval = 15) async throws -> HomeAnswer? {
        let (status, data, json) = try await send(method, path, token: token, body: body, timeout: timeout)
        let answer = json && status != 204 ? try? Self.decoder.decode(HomeAnswer.self, from: data) : nil
        if (200..<300).contains(status) { return answer }
        // No extension, or one older than the home: Jellyfin's own 404, not a JSON one.
        if !json && status == 404 { throw HomeRefused(message: HomeText.noExtension, status: status, kind: .noHome) }
        if !json { throw JellyfinError.http(status) }
        throw Self.refusal(path, status: status, answer: answer, pinSent: pinSent)
    }

    /// What a refusal of the family's side means, by its route and status (HomeController of the extension).
    static func refusal(_ path: String, status: Int, answer: HomeAnswer?, pinSent: Bool) -> HomeRefused {
        let join = path.hasSuffix("/join")
        let kind: HomeRefusal = switch status {
        case 404: join ? .noHome : .notInHome
        case 401: join ? .wrong : .outOfHome
        case 409 where join: .full
        // The same 403 for a PIN asked and a wrong one: the app knows whether it sent one.
        case 403 where answer?.pin == true: pinSent ? .pinWrong : .pinAsked
        case 429 where answer?.pin == true: .pinWait
        case 429: .tooMany
        case 502: .notReady
        default: .other
        }
        let words = answer?.error?.trimmingCharacters(in: .whitespacesAndNewlines)
        let message = words.flatMap { $0.isEmpty ? nil : $0 } ?? String(localized: "Jellyfin answered with an error (\(status)). Try again in a moment.")
        return HomeRefused(message: message, status: status, kind: kind, left: answer?.left, wait: answer?.wait)
    }

    /// Found cut on its way, another one is looked for, and a reading asked once more there (JellyfinClient.send).
    func send(_ method: String, _ path: String, token: String?, body: [String: Any]?, timeout: TimeInterval) async throws -> (Int, Data, Bool) {
        var again = method == "GET"
        while true {
            let sent = await address(path)
            var request = URLRequest(url: sent, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: timeout)
            request.httpMethod = method
            request.setValue("application/json", forHTTPHeaderField: "Accept")
            request.setValue(Bundle.main.preferredLocalizations.first ?? "en", forHTTPHeaderField: "Accept-Language")
            request.setValue(JellyfinClient(server: base, device: device).authorization, forHTTPHeaderField: "Authorization")
            if let token { request.setValue(token, forHTTPHeaderField: Self.header) }
            if let body {
                request.httpBody = try JSONSerialization.data(withJSONObject: body)
                request.setValue("application/json", forHTTPHeaderField: "Content-Type")
            }
            let (data, response): (Data, URLResponse)
            do { (data, response) = try await load(request) } catch {
                let failure = JellyfinClient.failure(error)
                if JellyfinClient.cut(failure), await way.lost(sent), again {
                    again = false
                    continue
                }
                throw failure
            }
            guard let http = response as? HTTPURLResponse else { throw JellyfinError.notJellyfin }
            if let code = JellyfinClient.relayFailure(http) {
                if await way.lost(sent), again {
                    again = false
                    continue
                }
                throw JellyfinError.tailscale(code)
            }
            let json = (http.value(forHTTPHeaderField: "Content-Type") ?? "").lowercased().hasPrefix("application/json")
            return (http.statusCode, data, json)
        }
    }

    static var decoder: JSONDecoder {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { decoder in
            let text = try decoder.singleValueContainer().decode(String.self)
            if let date = HomeDates.read(text) { return date }
            throw DecodingError.dataCorrupted(.init(codingPath: decoder.codingPath, debugDescription: "Not a date: \(text)"))
        }
        return decoder
    }
}

/// The dates of the extension (System.Text.Json's ISO 8601, with or without fractions of a second).
enum HomeDates {
    static func read(_ raw: String) -> Date? {
        // .NET writes up to 7 digits after the second: 3 are kept, which ISO8601DateFormatter reads.
        var text = raw
        if let dot = text.firstIndex(of: "."), let end = text[dot...].dropFirst().firstIndex(where: { !$0.isNumber }) ?? Optional(text.endIndex) {
            let digits = text[text.index(after: dot)..<end]
            text.replaceSubrange(text.index(after: dot)..<end, with: String((digits + "000").prefix(3)))
        }
        let full = ISO8601DateFormatter()
        full.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let date = full.date(from: text) { return date }
        let plain = ISO8601DateFormatter()
        plain.formatOptions = [.withInternetDateTime]
        return plain.date(from: text)
    }
}

// MARK: The administrator's side

/// An account of the server as the home's settings show it.
struct HomeAccount: Decodable, Sendable, Hashable, Identifiable {
    var id: String
    var name: String
    var imageTag: String?
    var admin: Bool
    var disabled: Bool
    var offered: Bool
    var pin: Bool
    var allLibraries: Bool
    var maxRating: String?
    /// « Can download »: it may use TorLink (an administrator always); missing from an older extension.
    var download: Bool?
}

/// A device in the home: its name, when it joined and was last seen, the profile it has open.
struct HomeDeviceInfo: Decodable, Sendable, Hashable, Identifiable {
    var id: String
    var name: String
    var joined: Date?
    var seen: Date?
    var profile: String?
    var profileName: String?
    /// Put out by the home's new password, still on its Tailscale network: typing it brings it back (nil: an older extension).
    var waiting: Bool?
}

/// The home as its administrator sees it (GET Mira/home/settings).
struct HomeSettings: Decodable, Sendable, Hashable {
    var home: Bool
    var changed: Date?
    var minPassword: Int?
    /// This device, a profile of the home open on it, stays in when the password changes (nil: an extension before it).
    var stays: Bool?
    var profiles: [HomeAccount]
    var devices: [HomeDeviceInfo]
}

/// The home on the administrator's tailnet (GET Mira/home/tailnet).
struct HomeTailnetState: Decodable, Sendable, Hashable {
    struct Setup: Decodable, Sendable, Hashable {
        var tag: String
        var tagOwners: String
        var grant: String
        var scopes: [String]
    }
    struct OpenRule: Decodable, Sendable, Hashable {
        var section: String
        var number: Int
        var sources: [String]
    }
    var connected: Bool
    var clientId: String?
    var server: String?
    var port: Int?
    var setup: Setup?
    /// What Mira would change in the policy itself (POST Mira/home/tailnet/fix): « tag », « grant », « narrow ».
    struct Change: Decodable, Sendable, Hashable {
        var kind: String
        var section: String?
        var number: Int?
        var sources: [String]?
    }
    var policy: String?
    var open: [OpenRule]?
    var fix: [Change]?
    /// The OAuth client can do more than the home needs (« All »).
    var broad: Bool?
    /// The scopes the home needs that the client lacks.
    var missing: [String]?
    /// Whether the policy has the home's tag (unknown, so true, when it couldn't be read).
    var tag: Bool?
    /// The policy's lines Mira's fix adds or changes (« See the exact lines »).
    var lines: [String]?
    /// Until when Mira's fix of the policy can be undone.
    var undoUntil: Date?
    struct Node: Decodable, Sendable, Hashable { var id: String? }
    var devices: [Node]?
}

/// What the page knows of Tailscale for the home links (GET Mira/home/tailnet).
enum HomeAway: Equatable {
    /// Not asked yet, or the home is off.
    case unread
    /// As last read; `missed`, why the reading since then failed.
    case read(HomeTailnetState, missed: String?)
    /// The extension is older than the home links.
    case old
    /// No answer yet, and why: neither « not set up » nor an old extension.
    case silent(String)

    var state: HomeTailnetState? { if case let .read(state, _) = self { state } else { nil } }

    /// After a reading: what was read, or what was known when it only failed (Tailscale slow, Jellyfin restarting),
    /// with `words` for why.
    func after(_ answer: Result<HomeTailnetState, Error>, words: String) -> HomeAway {
        switch answer {
        case let .success(state): return .read(state, missed: nil)
        case let .failure(error):
            if error is CancellationError { return self }
            if let error = error as? JellyfinError, error == .http(404) || error == .notJellyfin { return .old }
            if let state { return .read(state, missed: words) }
            return .silent(words)
        }
    }
}

/// What the administrator's side says when it refuses: the extension's words, the policy's verdict for a link.
struct HomeAdminRefused: Error, Sendable {
    var message: String
    var policy: String?
    /// The scopes the OAuth client lacks (policy « missing »).
    var missing: [String] = []
    /// Tailscale didn't take the ID read from the secret: the client's ID is asked too.
    var needsId = false
}

extension JellyfinClient {
    /// The home as its administrator sees it; nil when the extension has no home (older than it, or none).
    func homeSettings() async throws -> HomeSettings? {
        let (status, data, json) = try await homeAdmin("GET", "Mira/home/settings", body: nil)
        if status == 404 && !json { return nil }
        try Self.homeCheck(status, data)
        do { return try HomeAPI.decoder.decode(HomeSettings.self, from: data) } catch { throw JellyfinError.notJellyfin }
    }

    /// The home's password set or changed (every device out), or nil to turn the home off.
    func homeSetPassword(_ password: String?) async throws {
        let (status, data, _) = try await homeAdmin("PUT", "Mira/home/password", body: ["password": password ?? NSNull()])
        try Self.homeCheck(status, data)
    }

    /// An account offered as a profile of the home, or no longer; an administrator's with its PIN.
    func homeOffer(_ userId: String, _ offered: Bool, pin: String? = nil) async throws {
        var body: [String: Any] = ["offered": offered]
        if let pin { body["pin"] = pin }
        let (status, data, _) = try await homeAdmin("PUT", "Mira/home/profiles/\(userId)", body: body)
        try Self.homeCheck(status, data)
    }

    /// « Can download »: an account let use TorLink without administering Jellyfin, or no longer.
    func homeSetDownload(_ userId: String, _ download: Bool) async throws {
        let (status, data, _) = try await homeAdmin("PUT", "Mira/home/profiles/\(userId)/download", body: ["download": download])
        try Self.homeCheck(status, data)
    }

    /// A profile's PIN (four digits) set, or taken off (nil).
    func homeSetPin(_ userId: String, _ pin: String?) async throws {
        let (status, data, _) = try await homeAdmin("PUT", "Mira/home/profiles/\(userId)/pin", body: ["pin": pin ?? NSNull()])
        try Self.homeCheck(status, data)
    }

    /// A device out of the home.
    func homeRemoveDevice(_ id: String) async throws {
        let (status, data, _) = try await homeAdmin("DELETE", "Mira/home/devices/\(id)", body: nil)
        // Gone since the list was read (back with the new password, under another id): the list read again says so.
        if status == 404 { return }
        try Self.homeCheck(status, data)
    }

    /// The home on the administrator's tailnet: the setup to write once, the OAuth client, the policy's verdict.
    func homeTailnet() async throws -> HomeTailnetState {
        let (status, data, _) = try await homeAdmin("GET", "Mira/home/tailnet", body: nil)
        try Self.homeCheck(status, data)
        do { return try HomeAPI.decoder.decode(HomeTailnetState.self, from: data) } catch { throw JellyfinError.notJellyfin }
    }

    /// The home connected to the tailnet with an OAuth client (Tailscale checks it first), or disconnected (both nil).
    func homeConnectTailnet(id: String?, secret: String?) async throws {
        let (status, data, _) = try await homeAdmin("PUT", "Mira/home/tailnet", body: ["clientId": id ?? NSNull(), "clientSecret": secret ?? NSNull()])
        try Self.homeCheck(status, data)
    }

    /// The tailnet's policy put right by the extension, as `HomeTailnetState.fix` said (the client's policy_file scope).
    func homeFixPolicy() async throws {
        let (status, data, _) = try await homeAdmin("POST", "Mira/home/tailnet/fix", body: nil)
        try Self.homeCheck(status, data)
    }

    /// Mira's fix of the policy taken back, within 10 minutes and while nobody changed the policy since.
    func homeUndoPolicy() async throws {
        let (status, data, _) = try await homeAdmin("POST", "Mira/home/tailnet/undo", body: nil)
        try Self.homeCheck(status, data)
    }

    /// A home link: a key of the home's tag for one device, for 48 hours; refused with the policy's verdict otherwise.
    func homeLink() async throws -> (link: String, expires: Date) {
        let (status, data, _) = try await homeAdmin("POST", "Mira/home/link", body: nil)
        try Self.homeCheck(status, data)
        guard let answer = try? HomeAPI.decoder.decode(HomeAnswer.self, from: data), let link = answer.link, let expires = answer.expires else { throw JellyfinError.notJellyfin }
        return (link, expires)
    }

    /// A refusal of the administrator's side: the extension's words when it gave some, else Jellyfin's status.
    private static func homeCheck(_ status: Int, _ data: Data) throws {
        guard !(200..<300).contains(status) else { return }
        let answer = try? HomeAPI.decoder.decode(HomeAnswer.self, from: data)
        if let words = answer?.error?.trimmingCharacters(in: .whitespacesAndNewlines), !words.isEmpty {
            throw HomeAdminRefused(message: words, policy: answer?.policy, missing: answer?.missing ?? [], needsId: answer?.needsId ?? false)
        }
        switch status {
        case 401: throw JellyfinError.unauthorized
        case 403: throw JellyfinError.forbidden
        default: throw JellyfinError.http(status)
        }
    }

    /// A request of the administrator's side, on the way to Jellyfin taken now: its status and body, whatever it says.
    private func homeAdmin(_ method: String, _ path: String, body: [String: Any]?) async throws -> (Int, Data, Bool) {
        var request = URLRequest(url: await Way.shared.map(url(path)))
        request.httpMethod = method
        request.setValue(authorization, forHTTPHeaderField: "Authorization")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue(Bundle.main.preferredLocalizations.first ?? "en", forHTTPHeaderField: "Accept-Language")
        if let body {
            request.httpBody = try JSONSerialization.data(withJSONObject: body)
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        let (data, response): (Data, URLResponse)
        do { (data, response) = try await Self.session.data(for: request) } catch { throw Self.failure(error) }
        guard let http = response as? HTTPURLResponse else { throw JellyfinError.notJellyfin }
        if let code = Self.relayFailure(http) { throw JellyfinError.tailscale(code) }
        if http.statusCode == 401, let token { await MainActor.run { Self.refused?(token) } }
        return (http.statusCode, data, (http.value(forHTTPHeaderField: "Content-Type") ?? "").lowercased().hasPrefix("application/json"))
    }
}
