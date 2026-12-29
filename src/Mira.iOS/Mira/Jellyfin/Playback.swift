import Foundation

/// One file of a title as Jellyfin describes it (MediaSourceInfo): in Items/{id} for its tracks, in PlaybackInfo's
/// answer with what Jellyfin decided for this iPhone (the file as it is, or its conversion).
struct MediaSource: Codable, Sendable, Hashable {
    var id: String?
    var container: String?
    var bitrate: Int?
    /// The file's size in bytes (what « Keep on this iPhone » needs room for).
    var size: Int64?
    var runTimeTicks: Int64?
    var eTag: String?
    var supportsDirectPlay: Bool?
    var supportsDirectStream: Bool?
    var transcodingUrl: String?
    var transcodingSubProtocol: String?
    var defaultAudioStreamIndex: Int?
    var defaultSubtitleStreamIndex: Int?
    var mediaStreams: [MediaStream]?
    /// The file on the server: two versions of a title are two files (StorageSize counts each once).
    var path: String?

    var audio: [MediaStream] { (mediaStreams ?? []).filter { $0.type == "Audio" } }
    var subtitles: [MediaStream] { (mediaStreams ?? []).filter { $0.type == "Subtitle" } }
    /// The text subtitles Jellyfin can send as text, in its order: the order of the HLS stream's subtitles.
    var textSubtitles: [MediaStream] { subtitles.filter { $0.isTextSubtitleStream == true } }

    /// The file of the title `itemId` among its versions (a film in several editions or qualities): the source with the
    /// title's id, else the first, else none. It is what Jellyfin keeps the title's length, progress, « watched »,
    /// chapters and segments of, and what Items/{id}/Download sends. Jellyfin 10.9 lists the versions widest first, the
    /// title's own anywhere among them, and 10.10 still answers PlaybackInfo so (12 lists it first everywhere): the first
    /// one played or kept another version than the one Jellyfin counts (MediaSource.Own of Windows and Mac).
    static func own(_ sources: [MediaSource]?, of itemId: String) -> MediaSource? {
        sources?.first { $0.id?.lowercased() == itemId.lowercased() } ?? sources?.first
    }
}

/// A track of a file: video, audio or subtitles.
struct MediaStream: Codable, Sendable, Hashable {
    var index: Int
    var type: String?
    var codec: String?
    var language: String?
    var title: String?
    var displayTitle: String?
    var isDefault: Bool?
    var isForced: Bool?
    var isExternal: Bool?
    var isTextSubtitleStream: Bool?
    var channels: Int?
    var width: Int?
    var height: Int?
    /// « SDR », « HDR10 », « HLG », « DOVI »… (the diagnostic report).
    var videoRangeType: String?
    /// A subtitle file beside the video: where it is on the server, which tells it from the others (NewSubtitles).
    var path: String?
}

/// Items/{id}/PlaybackInfo's answer.
struct PlaybackInfo: Codable, Sendable {
    var mediaSources: [MediaSource]?
    var playSessionId: String?
    var errorCode: String?
}

extension JellyfinClient {
    /// What Jellyfin sends this iPhone for a title, decided from the device profile (PlaybackProfile): the file as it
    /// is, or a conversion with what must be converted.
    func playbackInfo(_ itemId: String, request: PlaybackRequest) async throws -> PlaybackInfo {
        let body = try JSONSerialization.data(withJSONObject: request.body(userId: userId))
        let data = try await send("POST", "Items/\(itemId)/PlaybackInfo", ["userId": userId], body: body)
        do { return try JSON.decoder.decode(PlaybackInfo.self, from: data) } catch { throw JellyfinError.notJellyfin }
    }

    /// The files of a title and their tracks as Jellyfin has them now, asked while it plays (NewSubtitles).
    func sources(of itemId: String) async throws -> [MediaSource] {
        let data = try await send("GET", "Items/\(itemId)", ["userId": userId])
        do { return try JSON.decoder.decode(Item.self, from: data).mediaSources ?? [] } catch { throw JellyfinError.notJellyfin }
    }

    enum Report: String, Sendable {
        case start = "Sessions/Playing", progress = "Sessions/Playing/Progress", stop = "Sessions/Playing/Stopped"
    }

    /// Where this iPhone is in a title, for Jellyfin's resume points and its dashboard; never throws. True when
    /// Jellyfin heard it (a title kept on this iPhone tells it later otherwise).
    @discardableResult
    func report(_ kind: Report, _ state: PlaybackState) async -> Bool {
        guard let body = try? JSONSerialization.data(withJSONObject: state.body) else { return false }
        return (try? await send("POST", kind.rawValue, body: body, timeout: 10)) != nil
    }

    /// Ends Jellyfin's conversion for a session that no longer plays it (the PC stops converting at once).
    func stopEncoding(_ playSessionId: String) async {
        _ = try? await send("DELETE", "Videos/ActiveEncodings", ["deviceId": device.id, "playSessionId": playSessionId], timeout: 5)
    }

    /// The episode after this one in its series, in Jellyfin's order (specials where Jellyfin puts them); nil after the
    /// last one. Only those in the library: an account that shows missing episodes in Jellyfin (« Display missing
    /// episodes within seasons », with TheTVDB's extension) has them in this list too, which play nothing
    /// (`NoCompatibleStream`; checked on Jellyfin 12.1).
    func episode(after episode: Item) async throws -> Item? {
        guard let series = episode.seriesId else { return nil }
        let list: ItemList = try await get("Shows/\(series)/Episodes", [
            "userId": userId, "startItemId": episode.id, "limit": "2", "isMissing": "false", "fields": "MediaSources", "enableUserData": "true",
        ])
        guard let items = list.items, items.first?.id == episode.id, items.count > 1 else { return nil }
        return items[1]
    }

    /// A series' seasons, in order (specials first when Jellyfin has them). Not a season of missing episodes only (TheTVDB's
    /// extension, for an account that shows them): isMissing=false still keeps the season Jellyfin makes for episodes
    /// with no season folder, also « Virtual » (checked on Jellyfin 12.1).
    func seasons(_ series: String) async throws -> [Item] {
        try await get("Shows/\(series)/Seasons", ["userId": userId, "isMissing": "false", "enableUserData": "true", "enableImages": "false"], as: ItemList.self).items ?? []
    }

    /// A series' episodes with their files only (StorageSize: their sizes), no pictures, no progress. Jellyfin sends each
    /// file's tracks too (no way to leave them out): about 2 KB an episode.
    func episodeFiles(_ series: String) async throws -> [Item] {
        try await get("Shows/\(series)/Episodes", [
            "userId": userId, "isMissing": "false", "fields": "MediaSources", "enableImages": "false", "enableUserData": "false",
        ], as: ItemList.self).items ?? []
    }

    /// A series' episodes, their numbers only: no pictures, no progress, no files (AbsoluteNumbers).
    func episodeNumbers(_ series: String) async throws -> [Item] {
        try await get("Shows/\(series)/Episodes", ["userId": userId, "isMissing": "false", "enableImages": "false", "enableUserData": "false"], as: ItemList.self).items ?? []
    }

    /// A season's episodes, in order, with their pictures, progress and files (for their languages). Only those in the
    /// library, as on Windows and Mac: the missing ones are said by the line above them (EpisodeCalendar).
    func episodes(_ series: String, season: String) async throws -> [Item] {
        try await get("Shows/\(series)/Episodes", [
            "userId": userId, "seasonId": season, "isMissing": "false", "fields": "Overview,MediaSources", "enableUserData": "true",
            "enableImageTypes": "Primary,Thumb,Backdrop", "imageTypeLimit": "1",
        ], as: ItemList.self).items ?? []
    }

    /// The episode Jellyfin would play next in a series: the one started, else the first not watched. When Jellyfin has
    /// none (a series watched to its end, watched out of order, only specials left), SeriesStart: one left halfway, the
    /// first not watched, else the first to watch it again, the numbered seasons before the specials. One without a number
    /// (an OVA, a creditless opening) only once the numbered ones are watched, the series' episodes asked for then.
    func nextUp(series: String) async throws -> Item? { try await seriesStart(series: series).item }

    /// nextUp, and whether it starts the series again from its first episode, every one watched (« Watch again », as
    /// Windows and the Mac say then).
    func seriesStart(series: String) async throws -> (item: Item?, again: Bool) {
        let list: ItemList = try await get("Shows/NextUp", [
            "userId": userId, "seriesId": series, "limit": "1", "enableResumable": "true", "enableRewatching": "false", "fields": "MediaSources",
            "enableTotalRecordCount": "false",
        ])
        let next = list.items?.first
        if let next, !SeriesStart.unnumbered(next) { return (next, false) }
        let all: ItemList = try await get("Shows/\(series)/Episodes", [
            "userId": userId, "isMissing": "false", "enableUserData": "true", "enableImages": "false",
        ])
        let episodes = all.items ?? []
        if let next {
            let first = SeriesStart.next(next, episodes)
            return (first.id == next.id ? next : try await item(first.id), false)
        }
        guard let start = SeriesStart.start(episodes) else { return (nil, false) }
        let again = SeriesStart.unfinished(episodes) == nil && SeriesStart.again(episodes) == nil
        // With its files (the languages under Play): asked for this one alone, not for each of a long anime's episodes.
        return (try await item(start.id), again)
    }

    /// An address the player reads without an Authorization header, carrying the session as Mira web's do (ApiKey):
    /// the only way through AirPlay, where the television fetches the stream itself.
    func signed(_ path: String) -> URL? {
        var text = String(server.absoluteString.reversed().drop { $0 == "/" }.reversed()) + "/" + path.drop { $0 == "/" }
        if let token, !text.localizedCaseInsensitiveContains("ApiKey="), !text.localizedCaseInsensitiveContains("api_key=") {
            let allowed = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "-._~"))
            text += (text.contains("?") ? "&" : "?") + "ApiKey=" + (token.addingPercentEncoding(withAllowedCharacters: allowed) ?? token)
        }
        return URL(string: text)
    }

    /// Jellyfin's version (« 12.2.0 »), from its public information; nil when it does not answer. Read once per server
    /// while Mira runs (ServerFacts).
    func serverVersion() async -> String? { await ServerFacts.shared.version(self) }

    /// Jellyfin's version asked now.
    func askVersion() async -> String? {
        var request = URLRequest(url: await Way.shared.map(server.appending(path: "System/Info/Public")), timeoutInterval: 6)
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        guard let answer = try? await Self.session.data(for: request), (answer.1 as? HTTPURLResponse)?.statusCode == 200 else { return nil }
        return (try? JSON.decoder.decode(PublicInfo.self, from: answer.0))?.version
    }

    /// Jellyfin's Mira extension answers here (it serves Mira web): its HLS playlists then time the subtitles of a
    /// conversion right for Apple's player.
    func hasMiraExtension() async -> Bool {
        // A party's guest reaches Jellyfin through the extension's gateway, which lets its player through to Mira/hls
        // but answers 404 at Mira/ (checked on 12.1): asked there, a guest's subtitles of a conversion came 10 s late.
        if SyncRules.isGuestServer(server) { return true }
        return await ServerFacts.shared.miraExtension(self) == true
    }

    /// Jellyfin's Mira extension, asked at its page (Mira/, served to anyone): true when it answers, false when Jellyfin
    /// has no such page (404: the extension is not installed, as on most servers), nil when nothing said (Jellyfin out
    /// of reach, Built-in Tailscale's relay failing).
    func miraExtension() async -> Bool? {
        // A GET: Jellyfin answers 405 to a HEAD on its controllers, the extension's page among them (12.1), and the
        // subtitles of every conversion came 10 s late.
        let request = URLRequest(url: await Way.shared.map(server.appending(path: "Mira/")), timeoutInterval: 6)
        guard let answer = try? await Self.session.data(for: request), let status = (answer.1 as? HTTPURLResponse)?.statusCode else { return nil }
        return status == 200 ? true : status == 404 ? false : nil
    }

    /// Jellyfin is there and ready (System/Ping; while it starts, it answers 503): 5 s at most. Silent, or out of
    /// Built-in Tailscale's reach, another way to it is looked for (the next ping takes it).
    func ping() async -> Bool {
        let address = await Way.shared.map(server.appending(path: "System/Ping"))
        var request = URLRequest(url: address, timeoutInterval: 5)
        request.cachePolicy = .reloadIgnoringLocalCacheData
        let answer = try? await Self.session.data(for: request)
        if let answer, ((answer.1 as? HTTPURLResponse)?.statusCode ?? 0) / 100 == 2 { return true }
        if answer == nil || answer.flatMap({ Self.relayFailure($0.1) }) != nil { await Way.shared.lost(address) }
        return false
    }

    /// How fast Jellyfin reaches this iPhone, in bits per second: 2 MB of Playback/BitrateTest, 5 s at most.
    func measureSpeed() async -> Double? {
        let size = 2_000_000
        var request = URLRequest(url: await Way.shared.map(url("Playback/BitrateTest", ["size": String(size)])), cachePolicy: .reloadIgnoringLocalAndRemoteCacheData,
                                 timeoutInterval: 5)
        request.setValue(authorization, forHTTPHeaderField: "Authorization")
        let started = Date()
        guard let answer = try? await Self.session.data(for: request), (answer.1 as? HTTPURLResponse)?.statusCode == 200, answer.0.count > 100_000 else { return nil }
        return Double(answer.0.count * 8) / max(0.05, Date().timeIntervalSince(started))
    }
}

/// What a server says of itself that does not change while Mira runs: whether Mira's extension answers there, and
/// Jellyfin's version. Each Play asked both again, one after the other, before PlaybackInfo; they are now asked once per
/// server for the app's life, and forgotten at sign-out. Only an answer is kept: when nothing was said (no way to
/// Jellyfin), the next look asks again. An extension installed or removed while Mira runs is seen at its next start.
actor ServerFacts {
    static let shared = ServerFacts()
    private var extensions: [String: Bool] = [:]
    private var versions: [String: String] = [:]
    private var askingExtension: [String: Task<Bool?, Never>] = [:]
    private var askingVersion: [String: Task<String?, Never>] = [:]
    /// Bumped by `forget`: an answer that comes after it is not kept.
    private var round = 0

    /// Mira's extension on `client`'s server (JellyfinClient.miraExtension): true, false, or nil when nothing said.
    func miraExtension(_ client: JellyfinClient) async -> Bool? {
        let key = client.server.absoluteString
        if let known = extensions[key] { return known }
        let task = askingExtension[key] ?? Task { await client.miraExtension() }
        askingExtension[key] = task
        let asked = round
        let found = await task.value
        guard asked == round else { return found }
        askingExtension[key] = nil
        if let found { extensions[key] = found }
        return found
    }

    /// Jellyfin's version on `client`'s server; nil when it did not answer.
    func version(_ client: JellyfinClient) async -> String? {
        let key = client.server.absoluteString
        if let known = versions[key] { return known }
        let task = askingVersion[key] ?? Task { await client.askVersion() }
        askingVersion[key] = task
        let asked = round
        let found = await task.value
        guard asked == round else { return found }
        askingVersion[key] = nil
        if let found { versions[key] = found }
        return found
    }

    /// Signed out, or the session ended: asked again for the next account.
    func forget() {
        round += 1
        extensions = [:]
        versions = [:]
        askingExtension = [:]
        askingVersion = [:]
    }
}

/// What PlaybackInfo is asked: the device profile, where to start, which tracks, and how much may be sent as it is.
struct PlaybackRequest: Sendable {
    var bitrate: Int
    var stage: Int
    var startTicks: Int64
    var audioIndex: Int?
    var subtitleIndex: Int?
    var mediaSourceId: String?
    var device: PlaybackProfile.Device

    func body(userId: String?) -> [String: Any] {
        let stage = PlaybackPlan.stageRequest(stage)
        var body: [String: Any] = [
            "DeviceProfile": stage.lastResort ? PlaybackProfile.lastResort(bitrate: bitrate) : PlaybackProfile.make(bitrate: bitrate, device: device),
            "MaxStreamingBitrate": bitrate, "StartTimeTicks": startTicks,
            "EnableDirectPlay": stage.directPlay, "EnableDirectStream": stage.directStream, "EnableTranscoding": true,
            "AllowVideoStreamCopy": stage.videoCopy, "AllowAudioStreamCopy": stage.audioCopy, "AutoOpenLiveStream": true,
        ]
        if let userId { body["UserId"] = userId }
        if let audioIndex { body["AudioStreamIndex"] = audioIndex }
        if let subtitleIndex { body["SubtitleStreamIndex"] = subtitleIndex }
        if let mediaSourceId { body["MediaSourceId"] = mediaSourceId }
        return body
    }
}

/// Where the player is, as Jellyfin's PlaybackProgressInfo.
struct PlaybackState: Sendable {
    var itemId: String
    var mediaSourceId: String?
    var playSessionId: String?
    var positionTicks: Int64
    var isPaused: Bool
    var playMethod: String
    var audioIndex: Int?
    var subtitleIndex: Int?

    var body: [String: Any] {
        var body: [String: Any] = [
            "ItemId": itemId, "PositionTicks": positionTicks, "IsPaused": isPaused, "PlayMethod": playMethod, "CanSeek": true,
            "SubtitleStreamIndex": subtitleIndex ?? -1,
        ]
        if let mediaSourceId { body["MediaSourceId"] = mediaSourceId }
        if let playSessionId { body["PlaySessionId"] = playSessionId }
        if let audioIndex { body["AudioStreamIndex"] = audioIndex }
        return body
    }
}
