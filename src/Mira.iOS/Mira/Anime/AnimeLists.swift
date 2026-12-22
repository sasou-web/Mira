import AuthenticationServices
import Observation
import SwiftUI
import UIKit

/// The account's anime lists as this iPhone shows them: what the server says of them (Settings → Anime lists), « My list »
/// in Discover, a title's line, the sign-in to a site, and the two notices after a playback. Everything goes through
/// Mira's extension: neither AniList nor MyAnimeList is ever asked from here.
@MainActor @Observable
final class AnimeLists {
    /// What the server said last; nil while nothing is known, or its extension has no lists (`old`).
    private(set) var state: AnimeState?
    private(set) var old = false
    /// Why nothing is known.
    private(set) var problem: String?
    /// The site whose approval page is open.
    private(set) var signingIn: String?
    /// « My list » as last read, with when; `.distantPast`: to read again, shown meanwhile.
    private(set) var page: (page: AnimePage, at: Date)?
    /// Bumped when an entry or a link changed: a title's line and « My list » ask again.
    private(set) var changes = 0
    /// A season to link, from a notice or Settings: MainView shows the chooser.
    var choosing: AnimeAsk?

    @ObservationIgnored weak var app: AppModel?
    /// The account all of this is of.
    @ObservationIgnored private var account: String?
    @ObservationIgnored private var asked = 0
    @ObservationIgnored private var approval: ApprovalPage?
    /// A sign-in that came back while no account was open here.
    @ObservationIgnored private var back: AnimeReturn?
    @ObservationIgnored private var following: Task<Void, Never>?
    /// The changes sent one at a time, in their order.
    @ObservationIgnored private var sending: Task<Void, Never>?

    var connected: Bool { state?.connected.isEmpty == false }
    /// « My list » in Discover: a list connected, and not turned off.
    var inDiscover: Bool { connected && state?.choices.discover == true }
    /// The lists are the account's own: never a friend's party's guest's.
    private var client: JellyfinClient? { app?.party.guest == nil ? app?.client : nil }

    /// The account changed or signed out: nothing of the one before stays.
    func use(_ userId: String?) {
        guard account != userId else { return }
        account = userId
        asked += 1
        following?.cancel()
        approval?.close()
        state = nil
        old = false
        problem = nil
        signingIn = nil
        page = nil
        choosing = nil
    }

    /// The lists of the account, asked again; what was known stays when the server does not answer.
    func read() async {
        guard let client else { return }
        if let back {
            self.back = nil
            await finish(back)
            return
        }
        asked += 1
        let turn = asked
        do {
            let found = try await client.animeLists()
            guard turn == asked else { return }
            take(found)
        } catch is CancellationError {
        } catch {
            if turn == asked, state == nil { problem = AnimeText.failed(error) }
        }
    }

    private func take(_ found: AnimeState?) {
        let followed = state?.followed?.site
        state = found
        old = found == nil
        problem = nil
        if found?.followed?.site != followed {
            page = nil
            changes += 1
        }
    }

    /// Something asked to the server, then what it says of the lists read again. What went wrong is said here: nil then.
    @discardableResult
    func ask<Answer: Sendable>(_ site: String? = nil, read again: Bool = true, act: @MainActor (JellyfinClient) async throws -> Answer) async -> Answer? {
        guard let client else { return nil }
        let account = account
        let answer: Answer
        do { answer = try await act(client) } catch is CancellationError {
            return nil
        } catch {
            if account == self.account { app?.together.notice = AnimeText.failed(error, site) }
            return nil
        }
        guard account == self.account else { return nil }
        if again { await read() }
        return answer
    }

    /// An entry or a link changed: « My list » and the titles' lines read again, what they show stays meanwhile.
    private func changed() {
        if let page { self.page = (page.page, .distantPast) }
        changes += 1
    }

    func disconnect(_ site: String) async {
        if await ask(site, act: { try await $0.animeSignOut(site) }) != nil { changed() }
    }

    /// A choice of the page: shown and followed at once, then told to the server; put back when it did not take it.
    func choose(_ change: (inout AnimeChoices) -> Void) async {
        guard let before = state else { return }
        var now = before
        change(&now.choices)
        guard now != before else { return }
        state = now
        if now.followed?.site != before.followed?.site { page = nil }
        let choices = now.choices
        if await ask(read: false, act: { try await $0.animeChoose(choices) }) != nil {
            if now.followed?.site != before.followed?.site { changes += 1 }
        } else if state == now {
            state = before
        }
    }

    func undo(_ id: String) async {
        guard let whole = await ask(act: { try await $0.animeUndo(id) }) else { return }
        changed()
        if !whole { app?.together.notice = AnimeText.undoneNotWhole }
    }

    /// An entry changed, or added: told to each list, after the changes before it; a list that did not take it is said.
    func change(_ title: AnimeTitle, key: String?, _ change: AnimeEditing.Change) {
        let before = sending
        sending = Task { [weak self] in
            await before?.value
            guard let self, let failed = await ask(title.site, act: { try await $0.animeChange(title.ids, key: key, change) }) else {
                self?.changes += 1
                return
            }
            if !failed.isEmpty { app?.together.notice = AnimeText.notTaken(failed) }
            changed()
        }
    }

    /// Which anime a season is, chosen: nil, « It’s not in this list »; `auto`, Mira's own answer again.
    func link(_ ask: AnimeAsk, to anime: AnimeTitle?, move: Bool, auto: Bool) async -> Bool {
        guard await self.ask(act: { try await $0.animeLink(ask, to: anime, move: move, auto: auto) }) != nil else { return false }
        changed()
        return true
    }

    /// « Not interested » in what follows an anime of the list.
    func setAside(_ anime: AnimeTitle) async {
        if await ask(read: false, act: { try await $0.animeAside(anime) }) != nil { changed() }
    }

    // MARK: « My list »

    /// What the server has already at once (when nothing shows yet), then the site's answer. Throws only with nothing to show.
    func readPage(again: Bool = false) async throws {
        guard let client else { return }
        if !again, let page, Date().timeIntervalSince(page.at) < 120 { return }
        let account = account, site = state?.followed?.site
        func current() -> Bool { account == self.account && site == state?.followed?.site }
        if page == nil, let kept = try? await client.animePage(kept: true), current(), page == nil { page = (kept, .distantPast) }
        do {
            let found = try await client.animePage(again: again)
            guard current() else { return }
            // Disconnected on another device meanwhile: what is connected, read again.
            if let found { page = (found, Date()) } else { await read() }
        } catch {
            if page == nil { throw error }
        }
    }

    // MARK: Signing in

    /// The site's own approval page over Mira (its cookies are never shared with Safari: each person of the home signs in
    /// to their own account), and what it sends back given to the server.
    func connect(_ site: String) async {
        guard signingIn == nil else { return }
        signingIn = site
        defer { signingIn = nil }
        guard let told = await ask(site, read: false, act: { try await $0.animeStart(site) }) else { return }
        guard let address = AnimeSites.approval(site, told) else {
            app?.together.notice = AnimeText.failed(JellyfinError.list(.refused), site)
            return
        }
        let page = ApprovalPage()
        approval = page
        let link = await page.open(address)
        approval = nil
        // Closed without an answer: nothing to say, nothing is connected.
        guard let link, let found = AnimeReturn.read(link.absoluteString), found.site == site else { return }
        await finish(found)
    }

    /// The site came back: handed to the server, which only takes a sign-in this account asked for lately.
    func finish(_ found: AnimeReturn) async {
        guard let client else {
            back = found
            return
        }
        guard !found.refused else {
            app?.together.notice = AnimeText.refused(found.site)
            return
        }
        asked += 1
        let turn = asked
        do {
            let state = try await client.animeFinish(found)
            guard turn == asked else { return }
            take(state)
            changed()
        } catch is CancellationError {
        } catch {
            guard turn == asked else { return }
            app?.together.notice = AnimeText.failed(error, found.site)
            await read()
        }
    }

    // MARK: After a playback

    /// The server ticks when Jellyfin marks the episode as watched, a moment later. Said twice only: the first episode ever
    /// ticked (« Undo »), and a season Mira cannot tell (« Choose… »), once each season.
    func followPlayback() {
        following?.cancel()
        guard connected, state?.choices.tick == true, client != nil else { return }
        following = Task { [weak self] in
            for wait in [6, 20] {
                try? await Task.sleep(for: .seconds(wait))
                guard !Task.isCancelled, let self else { return }
                let before = state?.sent.first?.id
                await read()
                guard !Task.isCancelled, let state = self.state else { return }
                if state.sent.first?.id != before { changed() }
                // Another title plays: said after it, not on it.
                guard let app = self.app, app.player == nil else { return }
                if let first = state.first {
                    app.together.say(AnimeText.firstTicked(first), label: AnimeText.undo) { [weak self] in Task { await self?.undo(first.id) } }
                    await said("first")
                    return
                }
                if let season = state.unsure.first(where: { !$0.said }) {
                    app.together.say(AnimeText.notTicked(season), label: AnimeText.choose) { [weak self] in self?.choose(season) }
                    await said(season.key)
                    return
                }
            }
        }
    }

    func choose(_ season: AnimeUnsure) { choosing = AnimeAsk(itemId: season.itemId, name: season.name, season: season.season, episode: season.episode) }

    /// A notice shown: never again, on any device. Not told (the server out of reach): it may show once more.
    private func said(_ what: String) async { try? await client?.animeSaid(what) }
}

extension JellyfinClient {
    /// The lists of this account; nil when the server's extension is older than « Anime lists », or missing.
    func animeLists() async throws -> AnimeState? {
        do {
            let data = try await send("GET", "Mira/lists")
            // An extension without this route answers /Mira/… with its page.
            return try? JSON.decoder.decode(AnimeState.self, from: data)
        } catch JellyfinError.http(404) {
            return nil
        } catch JellyfinError.http(405) {
            return nil
        }
    }

    func animeStart(_ site: String) async throws -> String {
        struct Answer: Decodable, Sendable { let address: String }
        return try Self.read(Answer.self, try await send("POST", "Mira/lists/\(site)/start")).address
    }

    /// What the site sent back, given to the server; a refusal of the extension (409) is not the end of the session.
    func animeFinish(_ back: AnimeReturn) async throws -> AnimeState {
        struct Body: Encodable { let token: String?, seconds: Int?, code: String?, state: String? }
        return try Self.read(AnimeState.self, try await send("POST", "Mira/lists/\(back.site)/finish", body: Self.body(Body(token: back.token, seconds: back.seconds, code: back.code, state: back.state))))
    }

    func animeSignOut(_ site: String) async throws { try await send("DELETE", "Mira/lists/\(site)") }
    func animeChoose(_ choices: AnimeChoices) async throws { try await send("PUT", "Mira/lists/choices", body: Self.body(choices)) }

    /// « My list »; `kept`: what the server has already, at once. Nil when it has nothing.
    func animePage(kept: Bool = false, again: Bool = false) async throws -> AnimePage? {
        let data = try await send("GET", "Mira/lists/page", ["kept": kept ? "true" : "false", "again": again ? "true" : "false"], timeout: 60)
        return data.isEmpty ? nil : try Self.read(AnimePage.self, data)
    }

    /// What « My list » says of a title: a film, or a series at the season and episode its page shows.
    func animeOnTitle(_ ask: AnimeAsk) async throws -> AnimeOnTitle? {
        let data = try await send("GET", "Mira/lists/title/\(ask.itemId)", ["season": ask.season.map { String($0) }, "episode": ask.season == nil ? nil : String(max(1, ask.episode))])
        return data.isEmpty ? nil : try Self.read(AnimeOnTitle.self, data)
    }

    /// An entry changed, or added, on each list connected. The sites that did not take it.
    func animeChange(_ ids: (aniList: Int?, mal: Int?), key: String?, _ change: AnimeEditing.Change) async throws -> [String] {
        struct Body: Encodable { let anilist: Int?, mal: Int?, key: String?, status: AnimeStatus?, progress: Int?, score: Int? }
        struct Answer: Decodable, Sendable { let failed: [String] }
        let body = Body(anilist: ids.aniList, mal: ids.mal, key: key, status: change.status, progress: change.progress, score: change.score)
        return try Self.read(Answer.self, try await send("PUT", "Mira/lists/entry", body: Self.body(body))).failed
    }

    /// « Undo »; false when a list was changed since, and left as it is.
    func animeUndo(_ id: String) async throws -> Bool {
        struct Answer: Decodable, Sendable { let whole: Bool }
        return try Self.read(Answer.self, try await send("POST", "Mira/lists/journal/\(id)/undo")).whole
    }

    func animeSearch(_ text: String) async throws -> [AnimeTitle] {
        struct Answer: Decodable, Sendable { let found: [AnimeTitle] }
        return try Self.read(Answer.self, try await send("GET", "Mira/lists/search", ["q": text])).found
    }

    func animeLink(_ ask: AnimeAsk, to anime: AnimeTitle?, move: Bool, auto: Bool) async throws {
        struct Body: Encodable { let itemId: String, season: Int?, episode: Int, move: Bool, auto: Bool, none: Bool, anilist: Int?, mal: Int? }
        let body = Body(itemId: ask.itemId, season: ask.season, episode: ask.episode, move: move, auto: auto, none: anime == nil && !auto, anilist: anime?.ids.aniList, mal: anime?.ids.mal)
        try await send("PUT", "Mira/lists/link", body: Self.body(body))
    }

    /// A notice shown, never to show again (« first », « differ », or a season's key).
    func animeSaid(_ what: String) async throws { try await send("POST", "Mira/lists/said", body: Self.body(["value": what])) }
    func animeAside(_ anime: AnimeTitle) async throws {
        struct Body: Encodable { let site: String, anime: Int }
        try await send("POST", "Mira/lists/aside", body: Self.body(Body(site: anime.site, anime: anime.id)))
    }
    func animeMalClient(_ id: String) async throws { try await send("PUT", "Mira/lists/mal/client", body: Self.body(["value": id])) }

    /// A cover of one of the two sites, through the server.
    func animeImage(_ cover: String?) -> URL? { cover.map { url("Mira/lists/image", ["url": $0]) } }

    private static func body(_ value: some Encodable) throws -> Data { try JSON.encoder.encode(value) }
    private static func read<T: Decodable>(_ type: T.Type, _ data: Data) throws -> T {
        do { return try JSON.decoder.decode(type, from: data) } catch { throw JellyfinError.notJellyfin }
    }
}

/// A site's own approval page in a browser sheet of iOS, with no cookie shared with Safari; it closes by itself when the
/// site goes to mira://.
@MainActor
private final class ApprovalPage: NSObject {
    private var session: ASWebAuthenticationSession?
    private var answer: CheckedContinuation<URL?, Never>?

    /// The address the site went to, nil when the sheet was closed.
    func open(_ url: URL) async -> URL? {
        await withCheckedContinuation { continuation in
            answer = continuation
            let session = ASWebAuthenticationSession(url: url, callback: .customScheme("mira")) { @Sendable link, _ in
                Task { @MainActor in self.closed(link) }
            }
            session.prefersEphemeralWebBrowserSession = true
            session.presentationContextProvider = self
            self.session = session
            // Not started (no window to show it over): its answer may never come.
            if !session.start() { closed(nil) }
        }
    }

    private func closed(_ link: URL?) {
        answer?.resume(returning: link)
        answer = nil
        session = nil
    }

    func close() {
        session?.cancel()
        closed(nil)
    }
}

extension ApprovalPage: @preconcurrency ASWebAuthenticationPresentationContextProviding {
    func presentationAnchor(for session: ASWebAuthenticationSession) -> ASPresentationAnchor {
        let scenes = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }
        let scene = scenes.first { $0.activationState == .foregroundActive } ?? scenes.first
        return scene?.keyWindow ?? ASPresentationAnchor()
    }
}
