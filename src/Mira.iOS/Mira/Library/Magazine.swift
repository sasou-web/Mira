import Foundation

// « Discover » as a magazine of the week (ogsas, maquette A « La une », 2026-12-10, /mnt/project-files/decouvrir-v2/):
// the rules of Core's Magazine, ported with their cases (tests/fixtures/discover.json, MiraTests/DiscoverTests.swift).
// Which title leads the week, what each tab (All, Movies, Shows, Anime) keeps, what a library starts from.

/// The page's tabs: anime apart from films and series.
enum DiscoverKind: String, Sendable, Hashable, CaseIterable, Identifiable {
    case all, movies, shows, anime
    var id: String { rawValue }
}

/// A title the page may lead with, and why (« By Denis Villeneuve », « Because you watched Dune »).
struct DiscoverPick: Sendable, Hashable {
    let title: DiscoverTitle
    let why: String
}

/// A saga the library has part of: how many it has, how many are out, the first part it lacks (the card opens it) and the
/// saga's own backdrop.
struct DiscoverSagaCard: Sendable, Hashable {
    let tmdbId: Int
    let name: String
    let owned: Int
    let out: Int
    let next: DiscoverTitle
    let backdrop: String?
}

/// The person « in focus »: the one the library has most films of, those it lacks, and how many of them are out.
struct DiscoverFocus: Sendable, Hashable {
    let person: DiscoverPerson
    let titles: [DiscoverTitle]
    let left: Int
}

/// A mood (« Hidden gems », « Under 100 minutes »): TMDB's films for it, those the library has left out.
struct DiscoverMood: Sendable, Hashable, Identifiable {
    let id: String
    let name: String
    let titles: [DiscoverTitle]
    /// The title whose picture the mood's tile shows (`Magazine.issue`): never a picture already higher on the page.
    var cover: DiscoverTitle? = nil
}

/// The page as one tab shows it: this week's pick, a saga to complete and the week's number one, the Top 10, the person
/// in focus, the rows, what comes out, the moods; each block only when it has enough to stand.
struct DiscoverIssue: Sendable, Hashable {
    let kind: DiscoverKind
    let pick: DiscoverPick?
    let saga: DiscoverSagaCard?
    let trending: DiscoverPick?
    let top: [DiscoverTitle]
    let focus: DiscoverFocus?
    let rows: [DiscoverRow]
    let coming: [DiscoverPick]
    let moods: [DiscoverMood]

    var empty: Bool { pick == nil && top.isEmpty && focus == nil && rows.isEmpty && coming.isEmpty && moods.isEmpty }
}

enum Magazine {
    /// A row holds at least this many (never one poster alone); what comes out, two; a mood, six; the Top 10, five.
    static let minRow = 3, minComing = 2, minMood = 6, minTop = 5
    /// The pick of the week: rated by this many people at least (a known film, never an obscure one by chance).
    static let pickVotes = 200
    /// Titles of what comes out, at most; of the Top 10; of the person in focus.
    static let maxComing = 8, topSize = 10, focusSize = 8

    private static func words(_ fr: String, _ en: String) -> String { Discovery.words(fr, en) }
    private static var french: Bool { Discovery.french }
    /// « 3 films », « 1 série »: French takes the singular for 0 and 1.
    static func count(_ n: Int, _ frOne: String, _ frMany: String, _ enOne: String, _ enMany: String) -> String {
        "\(n) " + (french ? (n <= 1 ? frOne : frMany) : (n == 1 ? enOne : enMany))
    }

    /// Whether a title belongs to a tab: anime apart from films and series.
    static func matches(_ title: DiscoverTitle, _ kind: DiscoverKind) -> Bool {
        switch kind {
        case .movies: !title.show && !title.anime
        case .shows: title.show && !title.anime
        case .anime: title.anime
        case .all: true
        }
    }

    private static func date(_ day: String) -> Date? {
        let parts = day.split(separator: "-").compactMap { Int($0) }
        guard parts.count == 3 else { return nil }
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: "UTC")!
        return calendar.date(from: DateComponents(year: parts[0], month: parts[1], day: parts[2]))
    }

    /// The Monday of `today`'s week: the page is « the week of » it, its pick changes with it.
    static func week(_ today: String) -> Date? {
        guard let day = date(today) else { return nil }
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: "UTC")!
        let weekday = calendar.component(.weekday, from: day) // 1 = Sunday
        return calendar.date(byAdding: .day, value: -((weekday + 5) % 7), to: day)
    }

    /// This week's pick among `picks`: out, with a backdrop and a summary, known (`pickVotes`); scored by TMDB's rating
    /// weighed by how many rated it, a title several reasons point to counting more. Among the best (within 85 % of the
    /// first, five at most), one per ISO week: the page changes on Monday, never between two visits of the same week.
    static func pick(_ picks: [DiscoverPick], kind: DiscoverKind, today: String) -> DiscoverPick? {
        var groups: [Int: (pick: DiscoverPick, count: Int)] = [:], order: [Int] = []
        for pick in picks {
            let title = pick.title
            guard matches(title, kind), !title.coming(today), title.backdrop != nil, !(title.overview ?? "").isEmpty, title.votes >= pickVotes else { continue }
            if let seen = groups[title.key] { groups[title.key] = (seen.pick, seen.count + 1) } else { groups[title.key] = (pick, 1); order.append(title.key) }
        }
        let scored = order.compactMap { groups[$0] }
            .map { (pick: $0.pick, score: $0.pick.title.rating * log10(Double($0.pick.title.votes)) * (1 + 0.1 * Double($0.count - 1))) }
            .sorted { $0.score != $1.score ? $0.score > $1.score : $0.pick.title.key < $1.pick.title.key }
        guard let best = scored.first else { return nil }
        let pool = Array(scored.prefix { $0.score >= best.score * 0.85 }.prefix(5))
        var iso = Calendar(identifier: .iso8601)
        iso.timeZone = TimeZone(identifier: "UTC")!
        let day = date(today) ?? Date()
        let week = iso.component(.weekOfYear, from: day) + iso.component(.yearForWeekOfYear, from: day) * 53
        return pool[week % pool.count].pick
    }

    /// The page for one tab: each block keeps what belongs to it, a block too thin to stand is left out. A title shows once:
    /// the rows skip what the page has above them, and leave to « Coming soon » what it shows. The Top 10 stays whole (a
    /// ranking), the sagas' row too (it says what is missing), and a row that would be too thin without them keeps its own.
    static func issue(_ page: DiscoverPage, kind: DiscoverKind, today: String) -> DiscoverIssue {
        var pick = pick(page.picks, kind: kind, today: today)
        if pick == nil, kind == .all, let first = page.trending.first(where: { $0.backdrop != nil && !($0.overview ?? "").isEmpty && !$0.coming(today) }) {
            pick = DiscoverPick(title: first, why: trendingWhy)
        }
        let saga = page.sagas.first { matches($0.next, kind) }
        var top = Array(page.trending.filter { matches($0, kind) && !$0.coming(today) }.prefix(topSize))
        if top.count < minTop { top = [] }
        let number1 = page.trending.first { matches($0, kind) && $0.key != pick?.title.key && $0.backdrop != nil && !$0.coming(today) }
        let trending = number1.map { DiscoverPick(title: $0, why: trendingSide) }
        var coming = Array(page.coming.filter { matches($0.title, kind) }.prefix(maxComing))
        if coming.count < minComing { coming = [] }
        var placed = Set(top.map(\.key))
        placed.formUnion(coming.map(\.title.key))
        placed.formUnion([pick?.title.key, saga?.next.key, trending?.title.key].compactMap { $0 })
        var focus: DiscoverFocus?
        var rows: [DiscoverRow] = []
        for row in page.rows where row.reason != .coming {
            let titles = row.titles.filter { matches($0, kind) }
            guard titles.count >= minRow else { continue }
            var left = row.reason == .collection ? titles : titles.filter { !placed.contains($0.key) }
            if left.count < minRow { left = titles }
            // The first person with enough films left becomes the page's « in focus », the others stay rows.
            if focus == nil, row.reason == .person, let person = row.person {
                focus = DiscoverFocus(person: person, titles: Array(left.prefix(focusSize)), left: titles.filter { !$0.coming(today) }.count)
            } else {
                var kept = row
                kept.titles = left
                rows.append(kept)
            }
        }
        var moods = kind == .all || kind == .movies ? page.moods.filter { $0.titles.count >= minMood } : []
        // Each mood's picture: one the page above does not already show (the pick, the saga, the week's number one, what
        // comes out) nor another mood (Dell, 2026-12-11: « Mind-bending » showed the pick's picture again).
        var used = Set([pick?.title.backdrop, saga?.backdrop, saga?.next.backdrop, trending?.title.backdrop].compactMap { $0 } + coming.compactMap(\.title.backdrop))
        for index in moods.indices {
            let titles = moods[index].titles
            let cover = titles.first { title in title.backdrop.map { !used.contains($0) } ?? false } ?? titles.first { $0.backdrop != nil } ?? titles[0]
            if let taken = cover.backdrop { used.insert(taken) }
            moods[index].cover = cover
        }
        return DiscoverIssue(kind: kind, pick: pick, saga: saga, trending: trending, top: top, focus: focus, rows: rows, coming: coming, moods: moods)
    }

    // MARK: What a library starts from

    /// The titles « Because you watched » starts from: films watched or liked, the last watched first (`films` of them),
    /// and series begun or liked (`shows`); only their TMDB id ever leaves the server.
    static func seeds(_ items: [Item], films: Int = 2, shows: Int = 1) -> [(item: Item, tmdbId: Int)] {
        func of(_ list: [Item], _ count: Int) -> [(item: Item, tmdbId: Int)] {
            Array(list.filter { $0.userData?.played == true || $0.userData?.isFavorite == true || ($0.userData?.playedPercentage ?? 0) > 0 }
                .compactMap { item in Discovery.tmdbId(item).map { (item: item, tmdbId: $0) } }
                .sorted {
                    let a = $0.item.userData?.lastPlayedDate ?? "", b = $1.item.userData?.lastPlayedDate ?? ""
                    if a != b { return a > b }
                    let fa = $0.item.userData?.isFavorite == true, fb = $1.item.userData?.isFavorite == true
                    if fa != fb { return fa }
                    return ($0.item.name ?? "").localizedCaseInsensitiveCompare($1.item.name ?? "") == .orderedAscending
                }
                .prefix(count))
        }
        return of(items.filter { $0.type == "Movie" }, films) + of(items.filter { $0.type == "Series" }, shows)
    }

    // TMDB numbers series' genres apart where they differ from films' (« Action & Adventure », « Sci-Fi & Fantasy »).
    private static let showGenres: [Int: Int] = [28: 10759, 12: 10759, 878: 10765, 14: 10765, 10752: 10768]
    // The genres only series have, by the names TMDB and TheTVDB give them, without case nor accents (GenreGroups.key).
    private static let showNames: [String: Int] = [
        "actionadventure": 10759, "actionaventure": 10759, "scififantasy": 10765, "sciencefictionfantasy": 10765, "sciencefictionfantastique": 10765, "sciencefiction": 10765,
        "warpolitics": 10768, "guerrepolitique": 10768, "kids": 10762, "enfants": 10762, "news": 10763, "actualites": 10763,
        "reality": 10764, "telerealite": 10764, "soap": 10766, "feuilleton": 10766, "talk": 10767, "talkshow": 10767,
    ]
    /// TMDB's number, among series' genres, of one named by Jellyfin (« Sci-Fi & Fantasy », « Science Fiction », « Fantasy »:
    /// the same one); nil when unknown.
    static func showGenreId(_ name: String) -> Int? {
        showNames[GenreGroups.key(name)] ?? Discovery.genreId(name).map { showGenres[$0] ?? $0 }
    }
    /// The genre of most of the library's series, as TMDB numbers series' genres; nil when none is known. Each genre brought
    /// to that number first, then counted once per series: eight « Sci-Fi & Fantasy » lost to three comedies.
    static func topShowGenre(_ series: [Item]) -> (name: String, id: Int)? { Discovery.topGenre(series, id: showGenreId) }

    /// Whether the library has anime: a series or a film Jellyfin files under « Anime », or animated series.
    static func hasAnime(_ items: [Item]) -> Bool {
        items.contains { item in
            (item.genres ?? []).contains { $0.trimmingCharacters(in: .whitespaces).caseInsensitiveCompare("Anime") == .orderedSame }
                || (item.type == "Series" && (item.genres ?? []).contains { Discovery.genreId($0) == 16 })
        }
    }

    /// The moods (films only): TMDB's discover with fixed parameters, the most popular first. None says anything of the
    /// library: the same for everyone, only what it has is left out.
    static var moods: [(key: String, name: String, query: [String: String])] {
        [
            ("tense", words("À couper le souffle", "Edge of your seat"), ["with_genres": "53", "vote_count.gte": "800"]),
            ("smile", words("Pour sourire", "Feel-good"), ["with_genres": "35", "without_genres": "27,18,53", "vote_count.gte": "800"]),
            ("twist", words("Qui retournent la tête", "Mind-bending"), ["with_genres": "878|9648", "vote_count.gte": "800"]),
            ("short", words("Moins de 100 minutes", "Under 100 minutes"), ["with_runtime.gte": "60", "with_runtime.lte": "100", "vote_count.gte": "1500"]),
            ("gems", words("Pépites méconnues", "Hidden gems"), ["vote_average.gte": "7.5", "vote_count.gte": "300", "vote_count.lte": "3000"]),
        ]
    }

    // MARK: Texts (Core's, word for word)

    static func weekOf(_ today: String) -> String {
        guard let monday = week(today) else { return "" }
        let format = DateFormatter()
        format.locale = Locale(identifier: french ? "fr_FR" : "en_US")
        format.timeZone = TimeZone(identifier: "UTC")
        format.setLocalizedDateFormatFromTemplate("dMMMM")
        let day = format.string(from: monday)
        return words("Semaine du \(day)", "Week of \(day)")
    }
    static func pickedFrom(films: Int, shows: Int) -> String {
        let f = count(films, "film", "films", "film", "films"), s = count(shows, "série", "séries", "show", "shows")
        return shows > 0 ? words("choisis parmi tes \(f) et \(s)", "picked from your \(f) and \(s)") : words("choisis parmi tes \(f)", "picked from your \(f)")
    }
    static func kind(_ kind: DiscoverKind) -> String {
        switch kind {
        case .movies: words("Films", "Movies")
        case .shows: words("Séries", "Shows")
        case .anime: words("Anime", "Anime")
        case .all: words("Tout", "All")
        }
    }
    static var pickKicker: String { words("LE CHOIX DE LA SEMAINE", "THIS WEEK’S PICK") }
    static func by(_ person: DiscoverPerson) -> String { person.director ? words(Elision.de(person.name, start: true), "By \(person.name)") : words("Avec \(person.name)", "With \(person.name)") }
    static func because(_ name: String) -> String { words("Parce que tu as regardé \(name)", "Because you watched \(name)") }
    static func partOf(_ saga: String) -> String { words("Dans la saga \(saga)", "Part of \(saga)") }
    static func nextIn(_ saga: String) -> String { words("La suite \(Elision.de(saga))", "Next in \(saga)") }
    static var inCinemas: String { words("Au cinéma", "In cinemas") }
    static var trendingWhy: String { words("Le plus regardé cette semaine", "Most watched this week") }
    static var sagaKicker: String { words("UNE SAGA À COMPLÉTER", "A SAGA TO COMPLETE") }
    static func sagaLine(_ saga: DiscoverSagaCard) -> String {
        words("Tu en as \(saga.owned) sur \(saga.out). ", "You have \(saga.owned) of \(saga.out). ") + words("\(saga.next.name) t’attend.", "\(saga.next.name) is waiting.")
    }
    static var trendingKicker: String { words("TOUT LE MONDE LE REGARDE", "EVERYONE IS WATCHING") }
    static var trendingSide: String { words("N° 1 cette semaine parmi ce que tu n’as pas", "No. 1 this week among titles you don’t have") }
    static var topRow: String { words("Le Top 10 que tu n’as pas", "Top 10 you don’t have") }
    static var topWhy: String { words("Cette semaine, partout", "This week, everywhere") }
    static func focusKicker(_ person: DiscoverPerson) -> String { person.director ? words("RÉALISATEUR À L’HONNEUR", "DIRECTOR IN FOCUS") : words("À L’HONNEUR", "IN FOCUS") }
    static func focusLine(_ focus: DiscoverFocus) -> String {
        words("Tu as \(focus.person.owned) de ses films.", "You have \(focus.person.owned) of their films.")
            + (focus.left > 0 ? " " + words("\(count(focus.left, "autre à voir", "autres à voir", "more to see", "more to see")).", "\(focus.left) more to see.") : "")
    }
    static var sagasRow: String { words("Tes sagas à compléter", "Complete your sagas") }
    static func sagasWhy(_ n: Int) -> String {
        let sagas = count(n, "saga", "sagas", "saga", "sagas")
        return words("Ce qui manque à \(sagas)", "Missing from \(sagas)")
    }
    static var comingRow: String { words("Bientôt", "Coming soon") }
    static var comingWhy: String { words("Des personnes et des sagas de ta bibliothèque", "From people and sagas of your library") }
    static var moodRow: String { words("Une envie ?", "Pick a mood") }
    static func moodCount(_ mood: DiscoverMood) -> String { count(mood.titles.count, "titre", "titres", "title", "titles") }
    static func showsRow(_ genre: String) -> String { words("Séries populaires : \(genre)", "Popular \(genre) shows") }
    static var showsWhy: String { words("Le genre de la plupart de tes séries", "The genre of most of your shows") }
    static var animeRow: String { words("Anime populaires", "Popular anime") }
    static var animeWhy: String { words("Séries du Japon que tu n’as pas", "Series from Japan you don’t have") }
    static var nothingHere: (title: String, text: String) {
        (words("Rien ici pour l’instant", "Nothing here yet"),
         words("Les autres onglets ont des titres pour toi. Celui-ci se remplit avec ce que tu regardes.", "The other tabs have titles for you. This one fills up with what you watch."))
    }
    /// The date on a card of what comes out (« DEC 18 », « 18 DÉC. »), « SOON » without one.
    static func badge(_ title: DiscoverTitle) -> String {
        guard let release = title.release, let day = date(release) else { return words("BIENTÔT", "SOON") }
        let format = DateFormatter()
        format.locale = Locale(identifier: french ? "fr_FR" : "en_US")
        format.timeZone = TimeZone(identifier: "UTC")
        format.dateFormat = french ? "d MMM" : "MMM d"
        return format.string(from: day).uppercased(with: format.locale)
    }
    /// The line under a poster: the year and TMDB's score (« 2024 · ★ 8.3 »), when it comes out for one to come.
    static func cardLine(_ title: DiscoverTitle, today: String) -> String {
        let line = Discovery.line(title, today: today)
        if title.coming(today) || title.votes < Discovery.minVotes || title.rating <= 0 { return line }
        let star = "★ " + RemoteLines.decimal(title.rating, 1)
        return line.isEmpty ? star : "\(line)  ·  \(star)"
    }
}
