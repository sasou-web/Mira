import Foundation
import Testing
@testable import Mira

/// One reading that fails is not Jellyfin's no (audit of 2026-12-22, I-1 to I-5): what follows something goes on, what
/// was read is kept, and a page made of half its answers is not.
@Suite("Un accroc du réseau n’est pas un refus")
@MainActor
struct HiccupTests {
    /// What each reading answers, one after the other, and the waits between them.
    @MainActor
    private final class Script<Answer> {
        private var answers: [Result<Answer, Error>]
        private(set) var asked = 0
        private(set) var waits: [TimeInterval] = []

        init(_ answers: [Result<Answer, Error>]) { self.answers = answers }

        func next() throws -> Answer {
            asked += 1
            guard !answers.isEmpty else { throw JellyfinError.forbidden }
            return try answers.removeFirst().get()
        }

        func wait(_ seconds: TimeInterval) { waits.append(seconds) }
    }

    private func state(_ json: String) throws -> RemoteLines.State { try JSON.decoder.decode(RemoteLines.State.self, from: Data(json.utf8)) }

    private func answer(_ json: String) throws -> RemoteLines.Search { try JSON.decoder.decode(RemoteLines.Search.self, from: Data(json.utf8)) }

    @Test("Seuls un refus et une page absente sont définitifs ; l’attente s’allonge à chaque accroc")
    func rule() {
        for error in [JellyfinError.unauthorized, .forbidden, .http(404)] { #expect(Hiccup.isRefusal(error), "\(error)") }
        for error in [JellyfinError.unreachable, .timeout, .http(500), .http(503), .tailscale("offline"), .notJellyfin] { #expect(!Hiccup.isRefusal(error), "\(error)") }
        #expect([1, 2, 3, 9].map(Hiccup.wait(after:)) == [3, 10, 30, 30])
    }

    @Test("Jellyfin muet ou qui redémarre : on l’attend ; une réponse, même mauvaise, n’est pas un silence (C5-2)")
    func silence() {
        for error in [JellyfinError.unreachable, .timeout, .tailscale("offline"), .http(502), .http(503), .http(504)] { #expect(Hiccup.isSilence(error), "\(error)") }
        for error in [JellyfinError.unauthorized, .forbidden, .http(404), .http(500), .notJellyfin, .certificate] { #expect(!Hiccup.isSilence(error), "\(error)") }
        #expect(!Hiccup.isSilence(PlayerErrorOfTests()))
    }

    private struct PlayerErrorOfTests: Error {}

    @Test("Une page qui rate : « ne répond pas » pour un silence seulement ; un titre retiré se dit (B3-16)")
    func pageFailure() {
        let silent = Messages.title(JellyfinError.timeout)
        for error in [JellyfinError.unreachable, .tailscale("offline"), .http(503)] as [any Error] + [URLError(.badURL)] { #expect(Messages.title(error) == silent, "\(error)") }
        for error in [JellyfinError.http(500), .http(404), .forbidden, .notJellyfin] {
            #expect(Messages.title(error) != silent, "\(error)")
            #expect(Messages.symbol(error) != Messages.symbol(JellyfinError.timeout), "\(error)")
        }
        #expect(Hiccup.isGone(JellyfinError.http(404)))
        for error in [JellyfinError.http(500), .forbidden, .unreachable] { #expect(!Hiccup.isGone(error), "\(error)") }
    }

    @Test("Un épisode en route : une lecture ratée ne fige plus la tuile, un refus arrête le suivi (I-2)")
    func missingWatch() async throws {
        func underWay(_ percent: Int) throws -> RemoteLines.State {
            try state(#"{"agent":{"name":"MAISON-PC","online":true,"accepting":true,"seasons":true},"downloads":[{"id":"abc","name":"x","status":"downloading","progress":\#(percent),"size":100}],"missing":[{"id":"m1","seriesId":"s1","season":1,"episodes":[2],"state":"sent","infoHash":"abc","size":100}]}"#)
        }
        let script = Script<RemoteLines.State>([.failure(JellyfinError.unreachable), .success(try underWay(20)), .failure(JellyfinError.timeout),
                                                .failure(JellyfinError.http(502)), .success(try underWay(38))])
        let watch = MissingWatch()
        var seen: [Bool] = []
        await watch.follow("s1", read: { try script.next() }, pause: { seconds in
            script.wait(seconds)
            seen.append(watch.progress(season: 1, episodes: [2]) != nil)
        })
        #expect(script.asked == 6, "It stopped before Jellyfin said no")
        #expect(script.waits == [3, 3, 3, 10, 3])
        #expect(seen == [false, true, true, true, true], "What was read stays shown meanwhile")
        #expect(!watch.offered && watch.progress(season: 1, episodes: [2]) == nil, "No longer allowed: nothing left frozen")
    }

    @Test("« Get season » : une lecture ratée n’arrête plus la recherche, une recherche perdue laisse l’autre finir (I-3)")
    func search() async throws {
        let done = try answer(#"{"id":"b","state":"done","results":[{"id":"r1","name":"Arcane S02 1080p","source":"x","seeders":3}]}"#)
        let running = try answer(#"{"id":"b","state":"running"}"#)
        let later = Date.now.addingTimeInterval(60)
        var script = Script<RemoteLines.Search>([.failure(JellyfinError.unreachable), .success(running), .failure(JellyfinError.timeout), .success(done)])
        var found = try await MissingDownloads.collect(["b"], until: later, read: { _ in try script.next() }, pause: {})
        #expect(found.hits.map(\.hit.id) == ["r1"] && found.error == nil)
        // Jellyfin restarted: the first search is lost, the second one made since goes on.
        script = Script([.failure(JellyfinError.http(404)), .success(running), .success(done)])
        found = try await MissingDownloads.collect(["a", "b"], until: later, read: { _ in try script.next() }, pause: {})
        #expect(found.hits.map(\.search) == ["b"] && found.error == nil)
        script = Script([.failure(JellyfinError.http(404))])
        found = try await MissingDownloads.collect(["a"], until: later, read: { _ in try script.next() }, pause: {})
        #expect(found.hits.isEmpty && found.error?.isEmpty == false && script.asked == 1)
    }

    @Test("« Get season » : un refus, ou Jellyfin qui ne répond plus du tout, arrête la recherche (I-3)")
    func searchEnds() async throws {
        let later = Date.now.addingTimeInterval(60)
        let refused = Script<RemoteLines.Search>([.failure(JellyfinError.forbidden)])
        await #expect(throws: JellyfinError.forbidden) { try await MissingDownloads.collect(["a", "b"], until: later, read: { _ in try refused.next() }, pause: {}) }
        #expect(refused.asked == 1)
        let silent = Script<RemoteLines.Search>(Array(repeating: .failure(JellyfinError.unreachable), count: 100))
        await #expect(throws: JellyfinError.unreachable) { try await MissingDownloads.collect(["a", "b"], until: later, read: { _ in try silent.next() }, pause: {}) }
        #expect(silent.asked == 2 * MissingDownloads.maxSilence)
        let left = Script<RemoteLines.Search>([.failure(CancellationError())])
        await #expect(throws: CancellationError.self) { try await MissingDownloads.collect(["a"], until: later, read: { _ in try left.next() }, pause: {}) }
    }

    @Test("Le message d’un accroc part à la lecture suivante, celui d’un refus reste jusqu’à la commande suivante (I-4)")
    func trouble() {
        var trouble = PageTrouble()
        trouble.missed("Can’t reach Jellyfin")
        #expect(trouble.text == "Can’t reach Jellyfin")
        trouble.read()
        #expect(trouble.text == nil)
        trouble.failed(JellyfinError.forbidden, "Jellyfin refused")
        trouble.read()
        #expect(trouble.text == "Jellyfin refused", "Read again every 2 s: a refusal would never be seen")
        trouble.missed("Can’t reach Jellyfin")
        #expect(trouble.text == "Jellyfin refused")
        trouble.sent()
        #expect(trouble.text == nil)
        trouble.failed(JellyfinError.timeout, "No answer")
        #expect(trouble.text == "No answer")
        trouble.read()
        #expect(trouble.text == nil)
    }

    @Test("« Away from home » : Tailscale lent n’est ni « pas réglé » ni une extension trop ancienne (I-5)")
    func away() throws {
        let ready = try HomeAPI.decoder.decode(HomeTailnetState.self, from: Data(#"{"connected":true,"policy":"ok"}"#.utf8))
        #expect(HomeAway.unread.after(.success(ready), words: "") == .read(ready, missed: nil))
        for old in [JellyfinError.http(404), .notJellyfin] {
            #expect(HomeAway.unread.after(.failure(old), words: "x") == .old)
            #expect(HomeAway.read(ready, missed: nil).after(.failure(old), words: "x") == .old)
        }
        #expect(HomeAway.unread.after(.failure(JellyfinError.timeout), words: "No answer") == .silent("No answer"))
        let kept = HomeAway.read(ready, missed: nil).after(.failure(JellyfinError.timeout), words: "No answer")
        #expect(kept == .read(ready, missed: "No answer") && kept.state?.connected == true, "Links can still be made")
        #expect(kept.after(.success(ready), words: "") == .read(ready, missed: nil))
        #expect(HomeAway.unread.after(.failure(CancellationError()), words: "x") == .unread)
    }

    @Test("Découvrir quitté pendant qu’il se charge : aucune page à moitié faite (I-1)")
    func discoverLeft() async throws {
        let film = try JSON.decoder.decode(Item.self, from: Data(#"{"Id":"f1","Name":"Film","Type":"Movie","Genres":["Drama"],"ProviderIds":{"Tmdb":"1"}}"#.utf8))
        let gate = AsyncStream<Void>.makeStream()
        // As URLSession does: what is asked when the page goes fails, what had come stays.
        let source = Discovery.Source(available: { true }, films: { [film] }, person: { _ in nil }, tmdb: { path, _ in
            if path == "/3/movie/upcoming" { return Data(#"{"results":[]}"#.utf8) }
            gate.continuation.yield()
            try await Task.sleep(for: .seconds(30))
            return Data()
        })
        let loading = Task { try await Discovery.load(source, today: "2026-12-22") }
        for await _ in gate.stream { break }
        loading.cancel()
        await #expect(throws: CancellationError.self) { _ = try await loading.value }
    }
}
