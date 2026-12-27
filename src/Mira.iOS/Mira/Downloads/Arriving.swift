import Foundation

// A title still downloading to the server PC, played while it comes (maquette B « La feuille », chosen by ogsas on
// 2026-12-24): what a download plays, where the PC of Jellyfin is with it and what to say of it. The rules of Mira for
// Windows and Mac (Mira.Core DownloadPlays and WatchNow), with their shared cases in tests/fixtures/arriving.json.
// Apple's player reads neither an MKV nor half a file: Mira's extension makes a stream of what has arrived (LivePlay).

/// What « Play » on a download still coming plays: a film, the episode it is or, for a pack, the one chosen among `episodes`.
struct DownloadPlay: Equatable, Hashable, Sendable {
    var title: String
    var year: Int?
    var series: Bool
    var season: Int?
    var episode: Int?
    var episodes: [Int] = []
    var anime = false
    /// More than one season (« S01-S05 »), the last one nil when nothing says how many (« Complete Series »); « Play »
    /// starts with `season`, the first there is.
    var several: Releases.Seasons?
    /// Its name says which episodes of its season it has: « S02E01-E12 », « S02E09-E10 ».
    var ranged = false
    /// A pack: one of its episodes is chosen first.
    var pack: Bool { !episodes.isEmpty }

    /// What it brings of the series: « Season 2 », « Seasons 1 to 5 », « Complete series »; nil when only its episodes say it.
    func seasonWords(french: Bool) -> String? {
        if let several {
            guard let last = several.last else { return french ? "Série complète" : "Complete series" }
            return french ? "Saisons \(several.first) à \(last)" : "Seasons \(several.first) to \(last)"
        }
        return season.map { $0 == 0 ? (french ? "Épisodes spéciaux" : "Specials") : french ? "Saison \($0)" : "Season \($0)" }
    }
}

enum DownloadPlays {
    /// The most episodes a pack offers when neither its files nor its name say how many (a long season, a cour of anime).
    static let guessed = 24

    /// Whether a download can be played while it comes: under way, waiting or paused (never failed, never finished,
    /// which is in the library or about to be), and a video by its name. One that came whole and whose pieces are still
    /// checked (an hour for a big film on a slow disk) is neither: what is checked of it plays.
    static func playable(_ download: RemoteLines.Download) -> Bool {
        ["downloading", "queued", "paused", "stopped", "checking", "metadata", RemoteLines.away].contains(download.status)
            && ((download.progress ?? 0) < 100 || RemoteLines.checking(download)) && of(download) != nil
    }

    /// What « Play » plays for this download; nil when its name says nothing of a title.
    static func of(_ download: RemoteLines.Download) -> DownloadPlay? {
        let release = Releases.parse(download.name)
        guard !release.title.isEmpty else { return nil }
        let anime = release.fansub || release.absolute
        guard release.pack || release.episode != nil || release.season != nil || release.absolute else {
            // A name that says nothing of a series (« pioneer-one »): its files do, once the server PC lists them.
            let seasons = Dictionary(grouping: download.files) { $0.season ?? 1 }.filter { $0.key > 0 }
            guard let first = seasons.keys.min(), let last = seasons.keys.max() else { return DownloadPlay(title: release.title, year: release.year, series: false) }
            return DownloadPlay(title: release.title, year: release.year, series: true, season: first, episodes: Set(seasons[first, default: []].map(\.episode)).sorted(),
                                several: last > first ? Releases.Seasons(first: first, last: last) : nil)
        }
        // « S02E09-E10 » has two: one is chosen, as in a whole season.
        let ranged = (release.lastEpisode ?? 0) > (release.episode ?? .max)
        guard release.pack || ranged else {
            return DownloadPlay(title: release.title, year: release.year, series: true, season: release.season ?? (release.absolute ? nil : 1), episode: release.episode, anime: anime)
        }
        var season = release.season ?? (release.absolute ? nil : release.seasons?.first ?? 1)
        var several = release.season == nil && !release.absolute ? release.seasons ?? Releases.Seasons(first: 1, last: nil) : nil
        let listed = download.files
        if several != nil {
            let there = Set(listed.compactMap { $0.season ?? season }.filter { $0 > 0 }).sorted()
            if let first = there.first { (season, several) = (first, there.count > 1 ? Releases.Seasons(first: first, last: there.last) : nil) }
        }
        // Its files, when the server PC lists them, say better than its name which episodes are in it.
        var episodes = Set(listed.filter { ($0.season ?? season) == season }.map(\.episode)).sorted()
        if episodes.isEmpty {
            let first = release.episode.flatMap { $0 > 0 ? $0 : nil } ?? 1
            let last = release.lastEpisode.flatMap { $0 >= first && $0 - first < 500 ? $0 : nil } ?? first + guessed - 1
            episodes = Array(first...last)
        }
        return DownloadPlay(title: release.title, year: release.year, series: true, season: season, episodes: episodes, anime: anime, several: several, ranged: ranged && season != nil)
    }

    /// Under the title on the library's card: « 2017 · arriving », « Season 1 · paused ». Its time left is in its sheet,
    /// a card on the iPhone being too narrow for it (Windows and the Mac write it here).
    static func under(_ download: RemoteLines.Download, _ play: DownloadPlay, french: Bool = RemoteLines.french) -> String {
        var parts: [String] = []
        if play.ranged, let season = play.season, let first = play.episodes.first, let last = play.episodes.last {
            parts.append("S\(season) · E\(first)" + (last > first ? "–\(last)" : ""))
        } else if play.pack {
            parts.append(play.seasonWords(french: french) ?? (french ? "\(play.episodes.count) épisodes" : "\(play.episodes.count) episodes"))
        } else if play.series, let episode = play.episode {
            parts.append(play.season.map { "S\($0) · E\(episode)" } ?? (french ? "Épisode \(episode)" : "Episode \(episode)"))
        } else if let year = play.year {
            parts.append(String(year))
        }
        switch download.status {
        case "paused", "stopped": parts.append(french ? "en pause" : "paused")
        case "queued": parts.append(french ? "en attente" : "waiting")
        default: parts.append(RemoteLines.checking(download) ? (french ? "vérification" : "checking") : french ? "arrive" : "arriving")
        }
        return parts.joined(separator: " · ")
    }

    /// The pill on the card: its percent (never 100 on a card still coming), or « Paused ».
    static func pill(_ download: RemoteLines.Download, french: Bool = RemoteLines.french) -> String {
        if paused(download) { return french ? "En pause" : "Paused" }
        return percent(share(download), french: french)
    }

    /// How far it is: what came of it, then the share checked while its pieces are, never 100 before the end.
    static func share(_ download: RemoteLines.Download) -> Int { min(99, RemoteLines.share(download)) }

    static func paused(_ download: RemoteLines.Download) -> Bool { download.status == "paused" || download.status == "stopped" }

    /// « 42% », « 42 % » in French.
    static func percent(_ value: Int, french: Bool = RemoteLines.french) -> String { french ? "\(value)\u{202f}%" : "\(value)%" }

    /// What the whole download is: « Frieren · Season 1 » for a pack, whatever episode of it is played.
    static func whole(_ play: DownloadPlay, french: Bool = RemoteLines.french) -> String {
        play.title + (play.seasonWords(french: french).map { " · \($0)" } ?? "")
    }

    /// Under the title in its sheet: « 2017 · 1080p · Remux », « S2 · E4 · 1080p ».
    static func facts(_ download: RemoteLines.Download, _ play: DownloadPlay, episode: Int? = nil, french: Bool = RemoteLines.french) -> String {
        var parts: [String] = []
        if let episode = episode ?? play.episode, play.series {
            parts.append(play.season.map { "S\($0) · E\(episode)" } ?? (french ? "Épisode \(episode)" : "Episode \(episode)"))
        } else if play.series, let words = play.seasonWords(french: french) {
            parts.append(words)
        } else if let year = play.year {
            parts.append(String(year))
        }
        let quality = Releases.qualityLine(Releases.parse(download.name))
        if !quality.isEmpty { parts.append(quality) }
        return parts.joined(separator: " · ")
    }

    /// The poster (and the wide picture) TMDB's answer to the search of a download's name gives: of its year first, else
    /// the first one with a poster.
    static func picture(_ answer: Any?, _ play: DownloadPlay) -> DiscoverTitle? {
        let found = Discovery.titles(answer, show: play.series).filter { $0.poster != nil }
        guard let year = play.year else { return found.first }
        return found.first { $0.year == year } ?? found.first
    }

    /// The search asked of TMDB, by the server (Mira's extension), never by this iPhone.
    static func search(_ play: DownloadPlay) -> (path: String, query: [String: String]) {
        var query = ["query": String(play.title.trimmingCharacters(in: .whitespaces).prefix(100)), "language": Discovery.language]
        if let year = play.year, (1870...2100).contains(year) { query[play.series ? "first_air_date_year" : "year"] = String(year) }
        return (play.series ? "/3/search/tv" : "/3/search/movie", query)
    }
}

/// Where the PC of Jellyfin is with a title asked to play while it comes (Core's LivePhase, sent as its number).
enum LivePhase: Int, Decodable, Sendable { case waiting, connecting, loading, slow, ready, stalled, done, failed }
/// Why it was given up (Core's LiveFailure).
enum LiveFailure: Int, Decodable, Sendable { case nobody, noRoom, noVideo, refused, agent, cancelled }

/// GET /Mira/live/{id}.
struct LiveState: Decodable, Sendable, Equatable {
    var id: String
    var phase: LivePhase
    var percent: Int?
    /// Seconds before it can start.
    var eta: Double?
    /// Bytes per second.
    var speed: Double?
    var peers: Int?
    var size: Int64?
    var source: Int?
    var sources: Int?
    var error: String?
    var failure: LiveFailure?
    /// The bytes that have arrived in one run from the start of the file.
    var edge: Int64?
    /// How far the film plays from its start, in seconds: said by the extension once this iPhone opened its stream.
    var seconds: Double?
}

/// A title played while it comes: how far it can go, and what the sheet and the player say.
enum LivePlay {
    /// A jump lands this far before what has arrived: a segment of the stream is 6 s or more, and none waits then.
    static let margin: Double = 10
    /// Closer than this to what has arrived, a player that waits waits for the download, not for the server.
    static let near: Double = 20
    /// A stream that stopped at what had arrived opens again once this much more is there.
    static let again: Double = 15
    /// Seconds left to Apple's player to go on by itself once that much is there.
    static let patience: TimeInterval = 10

    /// The stream's address for Apple's player: Mira's names for its subtitles, by which they are chosen in it.
    static func address(_ path: String, _ source: MediaSource) -> String {
        guard !source.textSubtitles.isEmpty else { return path }
        let names = TrackNames.menuNames(source).sorted { $0.key < $1.key }.map { "\($0.key):\($0.value.replacingOccurrences(of: "|", with: "/"))" }.joined(separator: "|")
        return path + "?MiraNames=" + PlaybackPlan.encode(names)
    }

    /// How far the film plays now, in seconds; nil when all of it is there.
    static func edge(_ state: LiveState?, duration: Double) -> Double? {
        guard let state, state.phase != .done, duration > 0 else { return nil }
        if let seconds = state.seconds { return seconds >= duration - 1 ? nil : max(0, seconds) }
        guard let size = state.size, size > 0, let edge = state.edge else { return nil }
        return edge >= size ? nil : duration * min(1, max(0, Double(edge) / Double(size)))
    }

    /// Where a jump to `target` lands: there, or a little before what has arrived, and how long until `target` comes (nil
    /// when nothing comes).
    static func jump(_ target: Double, _ state: LiveState?, duration: Double) -> (to: Double, short: Bool, wait: Double?) {
        guard let edge = edge(state, duration: duration), target > max(0, edge - margin) else { return (target, false, nil) }
        return (max(0, edge - margin), true, wait(until: target + margin, state, duration: duration))
    }

    /// How long until the film plays up to `seconds`, at the speed it comes.
    static func wait(until seconds: Double, _ state: LiveState?, duration: Double) -> Double? {
        guard let edge = edge(state, duration: duration), let state, let speed = state.speed, speed > 0, let size = state.size, size > 0 else { return nil }
        return max(0, min(duration, seconds) - edge) * (Double(size) / duration) / speed
    }

    /// The file's bitrate before anything was read of it: its size over what a film or an episode usually lasts
    /// (WatchNow.Runtime), for the quality to ask away from home.
    static func bitrate(_ size: Int64?, _ play: DownloadPlay) -> Int {
        guard let size, size > 0, !play.pack else { return 0 }
        let minutes: Double = !play.series ? 110 : play.anime ? 24 : 45
        return Int(Double(size) * 8 / (minutes * 60))
    }

    /// A download no longer under way because all of it came: put in its place in the library, or about to be. Not one
    /// cancelled, or that Mira could not put away.
    static func landed(_ download: String, in state: RemoteLines.State) -> Bool {
        guard state.downloads?.contains(where: { $0.id == download }) != true else { return false }
        return state.placed?.contains { $0.id == download && $0.ok != false } == true || state.sorting?.contains(download) == true
    }

    /// The episode a download played, in its series. No season in the download's name: only one that no other season has.
    static func episode(_ play: DownloadPlay, _ number: Int?, in episodes: [Item]) -> Item? {
        guard let number else { return nil }
        let found = episodes.filter { $0.indexNumber == number && (play.season == nil || $0.parentIndexNumber == play.season) }
        return play.season != nil || found.count == 1 ? found.first : nil
    }

    // MARK: Words (English first, French beside, as in every Mira)

    typealias Words = (title: String, detail: String)

    private static func pick(_ fr: String, _ en: String, _ french: Bool) -> String { french ? fr : en }

    /// The main line and the one under it, for a state.
    static func words(_ state: LiveState, french f: Bool = RemoteLines.french) -> Words {
        let eta = state.eta.map { about($0, french: f) }
        let speed = (state.speed ?? 0) > 0 ? RemoteLines.speed(state.speed) : ""
        func join(_ parts: String...) -> String { parts.filter { !$0.isEmpty }.joined(separator: " · ") }
        switch state.phase {
        case .waiting: return (pick("En attente du PC de Jellyfin…", "Waiting for your Jellyfin PC…", f), "")
        case .connecting:
            return (pick("Connexion aux gens qui le partagent…", "Connecting to the people sharing it…", f), "")
        case .loading: return (pick("Le début arrive", "Loading the start", f), eta ?? "")
        case .slow:
            return (pick("Plus lent que le film", "Slower than the film", f), join(eta.map { pick("prêt à regarder dans \($0)", "ready to watch in \($0)", f) } ?? "", speed))
        case .ready: return (pick("Prêt", "Ready", f), "")
        case .stalled:
            return (pick("La source n’envoie plus rien", "The source has stopped sending", f), pick("Personne n’a partagé la suite depuis une minute.", "Nobody has shared the rest for a minute.", f))
        case .done: return (pick("Arrivé en entier", "All here", f), "")
        case .failed: return failure(state, french: f)
        }
    }

    private static func failure(_ state: LiveState, french f: Bool) -> Words {
        switch state.failure {
        case .nobody: return (pick("Personne ne le partage en ce moment", "Nobody is sharing it right now", f), pick("Il continue de se télécharger.", "It goes on downloading.", f))
        case .noRoom: return (pick("Pas assez de place sur le PC de Jellyfin", "Not enough room on your Jellyfin PC", f), state.error ?? "")
        case .noVideo: return (pick("Pas de vidéo à lire dans ce téléchargement", "No video to play in this download", f), state.error ?? "")
        case .agent:
            return (pick("Le PC de Jellyfin ne répond pas", "Your Jellyfin PC isn’t answering", f), pick("Mira doit être ouvert sur le PC de Jellyfin.", "Mira has to be open on the PC that runs Jellyfin.", f))
        case .cancelled: return (pick("Annulé", "Cancelled", f), "")
        case .refused, nil: return (couldNot(french: f), state.error ?? "")
        }
    }

    static func couldNot(french f: Bool = RemoteLines.french) -> String { pick("Impossible de le lancer", "Couldn’t start it", f) }
    static func lost(french f: Bool = RemoteLines.french) -> Words {
        (pick("Le PC de Jellyfin a oublié cette séance", "Your Jellyfin PC forgot this one", f), pick("Jellyfin a sans doute redémarré. Relance la lecture.", "Jellyfin probably restarted. Press Play again.", f))
    }

    /// Ended while its player was paused for long, and Jellyfin doesn't show it yet.
    static func downloaded(french f: Bool = RemoteLines.french) -> Words {
        (pick("Il est téléchargé", "It’s downloaded", f), pick("Il sera dans ta bibliothèque dans un instant.", "It will be in your library in a moment.", f))
    }

    /// Why the extension made no stream of it, by the status it answered.
    static func refused(_ status: Int, french f: Bool = RemoteLines.french) -> String {
        switch status {
        case 422: pick("Ce fichier ne se lit pas sur l’iPhone pendant qu’il arrive. Il sera dans ta bibliothèque une fois téléchargé.", "This file can’t play on the iPhone while it arrives. It will be in your library once it’s downloaded.", f)
        case 507: pick("Le PC de Jellyfin n’a presque plus de place pour préparer la vidéo.", "Your Jellyfin PC is almost out of room to prepare the video.", f)
        default: pick("Le PC de Jellyfin n’a pas pu préparer la vidéo. Elle sera dans ta bibliothèque une fois téléchargée.", "Your Jellyfin PC couldn’t prepare the video. It will be in your library once it’s downloaded.", f)
        }
    }

    /// « about 20 s », « about 4 min », « about 1 hr 10 min ».
    static func about(_ seconds: Double, french f: Bool = RemoteLines.french) -> String {
        let seconds = max(0, seconds)
        if seconds < 60 {
            let n = max(5, Int((seconds / 5).rounded(.up)) * 5)
            return pick("environ \(n) s", "about \(n) s", f)
        }
        if seconds < 3600 {
            let n = Int((seconds / 60).rounded(.up))
            return pick("environ \(n) min", "about \(n) min", f)
        }
        let hours = Int(seconds / 3600), minutes = Int(seconds / 60) % 60
        return pick("environ \(hours) h\(minutes > 0 ? " \(minutes) min" : "")", "about \(hours) hr\(minutes > 0 ? " \(minutes) min" : "")", f)
    }

    /// Over the picture, at the end of what has arrived: « Not here yet · about 2 min ».
    static func notHere(_ wait: Double?, french f: Bool = RemoteLines.french) -> String {
        pick("Pas encore arrivé", "Not here yet", f) + (wait.map { " · " + about($0, french: f) } ?? "")
    }

    /// The player at the end of what has arrived: « Not here yet », or why nothing comes.
    static func holding(_ state: LiveState?, _ wait: Double?, french f: Bool = RemoteLines.french) -> String {
        state?.phase == .stalled ? words(state!, french: f).title : notHere(wait, french: f)
    }

    /// A failure in one text, for the message over the page.
    static func said(_ words: Words) -> String { [words.title, words.detail].filter { !$0.isEmpty }.joined(separator: "\n") }

    /// Closed on the way: what is said, and the button that is the only thing that deletes.
    static func keepsDownloading(_ title: String, french f: Bool = RemoteLines.french) -> String {
        pick("\(title) continue de se télécharger. Il va dans ta bibliothèque.", "\(title) keeps downloading. It goes into your library.", f)
    }
    static func stopAndDelete(french f: Bool = RemoteLines.french) -> String { pick("Arrêter et supprimer", "Stop and delete", f) }
    static func whichEpisode(french f: Bool = RemoteLines.french) -> String { pick("Quel épisode ?", "Which episode?", f) }
    static func playEpisode(_ episode: Int, french f: Bool = RemoteLines.french) -> String { pick("Lire É\(episode)", "Play E\(episode)", f) }
    static func arrivingCount(_ count: Int, french f: Bool = RemoteLines.french) -> String { pick("\(count) en route", "\(count) arriving", f) }
    static func leaveGroupFirst(french f: Bool = RemoteLines.french) -> String {
        pick("Quitte le groupe pour le regarder : un titre qui arrive encore se regarde seul.", "Leave the group to watch it: a title still arriving plays on its own.", f)
    }
    static func pcAway(french f: Bool = RemoteLines.french) -> String {
        pick("Mira doit être ouvert et à jour sur le PC serveur pour le lire maintenant.", "Mira has to be open and up to date on the server PC to play it now.", f)
    }
}

/// The stream Mira's extension makes of a title still arriving: described as a file of Jellyfin's, with its chapters.
struct LiveSource: Decodable, Sendable {
    var source: MediaSource
    var chapters: [Chapter]?

    private enum Keys: String, CodingKey { case chapters }
    init(from decoder: Decoder) throws {
        source = try MediaSource(from: decoder)
        chapters = try decoder.container(keyedBy: Keys.self).decodeIfPresent([Chapter].self, forKey: .chapters)
    }
}

/// What a stream is asked for: what this iPhone decodes, how much may be sent, the tracks, from where.
struct LiveRequest: Sendable {
    var device: PlaybackProfile.Device
    var bitrate: Int
    var stage: Int
    var audioIndex: Int?
    var subtitleIndex: Int?
    var from: Double

    var body: [String: Any] {
        var body: [String: Any] = [
            "device": ["hevc": device.hevc, "av1": device.av1, "hdr": device.hdr, "hevcLevel": device.hevcLevel] as [String: Any],
            "bitrate": bitrate, "stage": stage, "from": from,
        ]
        if let audioIndex { body["audio"] = audioIndex }
        if let subtitleIndex, subtitleIndex >= 0 { body["subtitle"] = subtitleIndex }
        return body
    }
}

extension JellyfinClient {
    /// « Play » on a download still coming: the PC of Jellyfin puts it in order (WatchNow, LiveWork.Download); its id.
    func livePlay(_ download: String, season: Int?, episode: Int?) async throws -> String {
        var fields: [String: Any] = ["download": download]
        if let season { fields["season"] = season }
        if let episode { fields["episode"] = episode }
        return try JSON.decoder.decode(RemoteLines.Made.self, from: try await send("POST", "Mira/live", body: try JSONSerialization.data(withJSONObject: fields))).id
    }

    func liveState(_ id: String) async throws -> LiveState { try await get("Mira/live/\(id)") }

    /// stop (given up before it played: given back to TorLink, or deleted when Mira had added it), keep (it goes on into the
    /// library).
    func liveOrder(_ id: String, _ order: String) async throws { try await send("POST", "Mira/live/\(id)/\(order)") }

    /// « Stop and delete »: deleted whatever Mira had added, unless someone else watches it. An extension of 0.9.34 or before
    /// doesn't know that order (404): its « stop », which deletes only what Mira added.
    func liveDelete(_ id: String) async throws {
        do { try await liveOrder(id, "delete") } catch JellyfinError.http(404) { try await liveOrder(id, "stop") }
    }

    /// A stream of what has arrived, for Apple's player.
    func liveStream(_ id: String, _ request: LiveRequest) async throws -> LiveSource {
        let data = try await send("POST", "Mira/live/\(id)/stream", body: try JSONSerialization.data(withJSONObject: request.body), timeout: 60)
        do { return try JSON.decoder.decode(LiveSource.self, from: data) } catch { throw JellyfinError.notJellyfin }
    }

    func liveStreamEnd(_ id: String, _ stream: String) async { _ = try? await send("DELETE", "Mira/live/\(id)/hls/\(stream)", timeout: 5) }
}
