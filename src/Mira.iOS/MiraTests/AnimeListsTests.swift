import Foundation
import Testing
@testable import Mira

/// « Anime lists »: tests/fixtures/anime-lists.json, shared with Mira for Windows and Mac (AnimeLists of Core): an entry
/// changed by hand, the score in the account's format, a sign-in that comes back, and the words of each state, in the
/// language the tests run in.
@Suite("Listes d’anime")
struct AnimeListsTests {
    private final class Bundled {}
    private let language = AnimeText.french ? "fr" : "en"
    private let now = Date()

    private func cases(_ name: String) throws -> [[String: Any]] {
        let url = try #require(Bundle(for: Bundled.self).url(forResource: "anime-lists", withExtension: "json"))
        let all = try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
        let found = try #require(all[name] as? [[String: Any]])
        #expect(!found.isEmpty)
        return found
    }

    /// A value of the fixture as the extension's answers are read; nil for a null.
    private func read<T: Decodable>(_ type: T.Type, _ value: Any?) throws -> T? {
        guard let value, !(value is NSNull) else { return nil }
        return try JSON.decoder.decode(type, from: JSONSerialization.data(withJSONObject: value))
    }

    private func words(_ value: Any?) -> String? { (value as? [String: Any])?[language] as? String }

    @Test("Statut, épisodes et note changés à la main restent cohérents")
    func edits() throws {
        for x in try cases("edit") {
            let want = try #require(try read(AnimeEntry.self, x["want"]))
            let found = AnimeRules.edit(try read(AnimeEntry.self, x["now"]), status: (x["status"] as? String).flatMap { AnimeStatus(rawValue: $0) }, progress: x["progress"] as? Int,
                                        score: x["score"] as? Int, episodes: x["episodes"] as? Int)
            #expect(found == want, "\(x)")
        }
    }

    @Test("La note dans le format du compte, et ce que − et + en font")
    func scores() throws {
        for x in try cases("scores") {
            let score = try #require(x["score"] as? Int)
            #expect(AnimeRules.score(score, x["format"] as? String) == words(x), "\(x)")
        }
        for x in try cases("steps") {
            let score = try #require(x["score"] as? Int), up = try #require(x["up"] as? Bool)
            #expect(AnimeRules.step(score, up: up, x["format"] as? String) == x["want"] as? Int, "\(x)")
        }
    }

    @Test("Le retour d’un site lu, rien d’autre accepté ; la page d’accord seulement chez lui")
    func returns() throws {
        for x in try cases("returns") {
            let found = AnimeReturn.read(try #require(x["link"] as? String))
            guard let want = x["want"] as? [String: Any] else {
                #expect(found == nil, "\(x)")
                continue
            }
            let read = try #require(found, "\(x)")
            #expect(read.site == want["site"] as? String && read.token == want["token"] as? String && read.seconds == want["seconds"] as? Int, "\(x)")
            #expect(read.code == want["code"] as? String && read.state == want["state"] as? String && read.refused == (want["refused"] as? Bool ?? false), "\(x)")
        }
        #expect(AnimeSites.approval("anilist", "https://anilist.co/api/v2/oauth/authorize?client_id=1") != nil)
        #expect(AnimeSites.approval("mal", "https://myanimelist.net/v1/oauth2/authorize?client_id=x") != nil)
        for wrong in ["http://anilist.co/x", "https://anilist.co.example.org/x", "https://myanimelist.net/x", "file:///x", ""] { #expect(AnimeSites.approval("anilist", wrong) == nil, "\(wrong)") }
        #expect(AnimeSites.list("anilist", "a b/c")?.absoluteString == "https://anilist.co/user/a%20b%2Fc/animelist")
    }

    @Test("Un site dans chaque état : sa ligne, et ce qu’il demande")
    func states() throws {
        for x in try cases("sites") {
            let site = try #require(try read(AnimeSiteState.self, x["site"]))
            #expect(AnimeText.siteLine(site, now: now) == words(x))
            let banner = AnimeText.banner(site, [site]), want = (x["banner"] as? [String: Any])?[language] as? [String]
            #expect(banner.map { [$0.lead, $0.text] } == want)
        }
        var ended = try #require(try read(AnimeSiteState.self, try cases("sites")[0]["site"]))
        ended.synced = "2026-12-22T21:40:12.1234567+01:00"
        let later = try #require(AnimeText.date("2026-12-22T21:42:20+01:00"))
        #expect(AnimeText.siteLine(ended, now: later).hasSuffix(Discovery.words("synchronisé il y a 2 min", "synced 2 min ago")))
        #expect(AnimeText.date("nothing") == nil && AnimeText.date(nil) == nil)
    }

    @Test("Les lignes : envoyé dernièrement, la fiche, l’autre liste, les affiches, les messages")
    func lines() throws {
        func sent(_ x: [String: Any], _ kind: String, _ status: AnimeStatus = .watching, undone: Bool = false) throws -> AnimeSent {
            let from = try #require(x["from"] as? Int), to = try #require(x["to"] as? Int)
            return AnimeSent(id: "1", at: "", kind: kind, name: "Frieren", from: from, to: to, sites: x["sites"] as? [String] ?? ["anilist"], status: status, undone: undone)
        }
        for x in try cases("sent") {
            let status = try #require((x["status"] as? String).flatMap { AnimeStatus(rawValue: $0) })
            let line = try sent(x, x["kind"] as? String ?? "", status, undone: x["undone"] as? Bool ?? false)
            #expect(AnimeText.said(line) == words(x))
        }
        for x in try cases("lines") {
            let title = try #require(try read(AnimeTitle.self, x["title"]))
            let entry = try read(AnimeEntry.self, x["entry"])
            #expect(AnimeText.line(AnimeOnSite(site: "anilist", title: title, entry: entry, format: "POINT_10", problem: .works)) == words(x))
        }
        for x in try cases("both") {
            func on(_ site: String, _ entry: AnimeEntry?) -> AnimeOnSite { AnimeOnSite(site: site, title: AnimeTitle(site: site, id: 1, name: "Frieren"), entry: entry, format: nil, problem: .works) }
            let other = (x["status"] as? String).flatMap { AnimeStatus(rawValue: $0) }.map { AnimeEntry(status: $0, progress: x["progress"] as? Int ?? 0) }
            let title = AnimeOnTitle(state: "linked", key: "k", season: 1, sites: [on("anilist", AnimeEntry(status: .watching, progress: 17)), on("mal", other)], follows: "anilist", chosen: false, ticked: 0)
            #expect(AnimeText.both(title) == words(x))
        }
        for x in try cases("cards") {
            let title = try #require(try read(AnimeTitle.self, x["title"])), entry = try read(AnimeEntry.self, x["entry"])
            let card = AnimeCard(title: title, entry: entry, tmdbShow: false)
            #expect(abs(card.share - (x["share"] as? Double ?? -1)) < 0.001)
            #expect(AnimeText.readyLine(card) == words(x["ready"]) && AnimeText.cardLine(card.title) == words(x["card"]))
            #expect(AnimeText.finishedLine(card, "POINT_10") == words(x["finished"]) && AnimeText.facts(card.title) == words(x["facts"]))
        }
        for x in try cases("notices") {
            let said = switch x["what"] as? String {
            case "first": AnimeText.firstTicked(try sent(x, "tick"))
            case "season": AnimeText.notTicked(AnimeUnsure(key: "k", itemId: "i", name: x["name"] as? String ?? "", season: x["season"] as? Int, episode: 1, said: false))
            default: AnimeText.notTaken(x["sites"] as? [String] ?? [])
            }
            #expect(said == words(x))
        }
    }

    @Test("L’entrée changée dans la fiche : montrée tout de suite, envoyée une fois, ensemble")
    func editing() {
        var title = AnimeTitle(site: "anilist", id: 5, name: "Frieren")
        title.episodes = 12
        var edit = AnimeEditing(title: title, entry: AnimeEntry(status: .watching, progress: 10, score: 80), format: "POINT_10")
        #expect(!edit.changed)
        edit.step(up: true)
        edit.rate(up: true)
        #expect(edit.now == AnimeEntry(status: .watching, progress: 11, score: 90))
        let first = edit.take()
        #expect(first == AnimeEditing.Change(progress: 11, score: 90) && !edit.changed)
        edit.step(up: true)
        edit.step(up: true)
        let last = edit.take()
        #expect(edit.now?.status == .completed && last == AnimeEditing.Change(progress: 12), "The last episode completes it, one press more does nothing")
        edit.choose(.completed)
        #expect(!edit.changed, "The same status")
        edit.choose(.paused)
        edit.step(up: false)
        let sent = edit.take()
        #expect(edit.now?.progress == 11 && sent.status == edit.now?.status, "What is sent makes what is shown")
        var none = AnimeEditing(title: title, entry: nil, format: nil)
        none.step(up: false)
        none.rate(up: false)
        #expect(none.now == nil && !none.changed, "Under zero")
        none.step(up: true)
        #expect(none.now == AnimeEntry(status: .watching, progress: 1), "On no list yet")
        title.other = 9
        #expect(title.ids.aniList == 5 && title.ids.mal == 9)
        let there = AnimeTitle(site: "mal", id: 9, name: "Frieren", other: 5)
        #expect(there.ids.aniList == 5 && there.ids.mal == 9)
    }

    @Test("Ce que répond l’extension : la liste suivie, ce qu’elle demande, la ligne d’une fiche ; un titre absent s’obtient comme dans Découvrir")
    func answers() throws {
        let site = { (name: String, connected: Bool, problem: String) in
            ["site": name, "offered": true, "connected": connected, "problem": problem, "waiting": 0, "watching": 1, "planning": 0, "completed": 0] as [String: Any]
        }
        func state(_ sites: [[String: Any]], _ follows: String?) throws -> AnimeState {
            var choices: [String: Any] = ["tick": true, "private": false, "discover": true]
            choices["follows"] = follows
            return try #require(try read(AnimeState.self, ["sites": sites, "choices": choices, "sent": [], "unsure": [], "admin": false, "ownClient": false] as [String: Any]))
        }
        let both = try state([site("anilist", true, "None"), site("mal", true, "None")], "mal"), gone = try state([site("anilist", true, "None"), site("mal", false, "None")], "mal")
        #expect(both.followed?.site == "mal" && gone.followed?.site == "anilist", "The one followed is gone")
        let ended = try state([site("anilist", true, "SignIn")], nil), down = try state([site("anilist", true, "Down")], nil), out = try state([site("anilist", false, "SignIn")], nil)
        #expect(ended.asks && !down.asks && !out.asks)
        #expect(JellyfinClient.listProblem(Data(#"{"problem":"SignIn"}"#.utf8)) == .signIn)
        let nothing = AnimeOnTitle(state: "none", chosen: false, ticked: 0), byHand = AnimeOnTitle(state: "none", chosen: true, ticked: 0)
        #expect(!nothing.shown && byHand.shown && AnimeOnTitle(state: "unsure", chosen: false, ticked: 0).shown && !AnimeOnTitle(state: "linked", chosen: false, ticked: 0).shown)
        let film = AnimeCard(title: AnimeTitle(site: "anilist", id: 1, name: "Your Name.", romaji: "Kimi no Na wa.", year: 2016, episodes: 1), tmdb: 372058, tmdbShow: false)
        #expect(film.discovered.id == 372058 && !film.discovered.show && film.discovered.year == 2016)
        #expect(AnimeCard(title: AnimeTitle(site: "anilist", id: 2, name: "Frieren", episodes: 28), tmdbShow: false).discovered.show, "Unknown to TMDB: a series by its episodes")
    }
}
