import Foundation

// « Discover » (maquette A « La vitrine », chosen by ogsas on 2026-12-04; on the iPhone at the top of Movies, his choice
// the same day): films the library does not have, from its directors and actors, the rest of its sagas, its genre and
// what comes out. Jellyfin's server asks TMDB through Mira's extension (/Mira/discover), never this iPhone. The rules
// are those of Core's Discovery and DiscoverLoader, ported with their cases (tests/fixtures/discover.json).

/// A film the library does not have, as TMDB describes it. `poster` and `backdrop`: TMDB's file names (« /abc.jpg »);
/// `release`: « 2001-07-20 ».
struct DiscoverTitle: Sendable, Hashable, Identifiable {
    let id: Int
    let name: String
    let originalName: String?
    let release: String?
    let overview: String?
    let poster: String?
    let backdrop: String?
    let rating: Double
    let votes: Int
    let popularity: Double
    let genres: [Int]
    let language: String?

    var year: Int? { release.flatMap { Int($0.prefix(4)) } }
    /// Not out yet (or with no date): never « Get ».
    func coming(_ today: String) -> Bool { release.map { $0 > today } ?? true }
}

/// What a film's page adds: its length, its genres by name, its trailer on YouTube, its tagline and its rating.
struct DiscoverDetail: Sendable, Hashable {
    let title: DiscoverTitle
    let runtime: Int?
    let genreNames: [String]
    let trailer: String?
    let imdb: String?
    let tagline: String?
    let certification: String?
}

enum DiscoverReason: Sendable, Hashable { case person, collection, genre, coming }

/// A row of the page: its title (« More from Hayao Miyazaki »), the line that says why, its films.
struct DiscoverRow: Sendable, Hashable, Identifiable {
    let reason: DiscoverReason
    let id: String
    let title: String
    let why: String
    let titles: [DiscoverTitle]
}

/// A person the library has several films of, by name; how many; a director or an actor.
struct DiscoverPerson: Sendable, Hashable {
    let name: String
    let owned: Int
    let director: Bool
}

/// The page: the film at its top and the row it leads, its rows.
struct DiscoverPage: Sendable, Hashable {
    let hero: DiscoverTitle?
    let heroWhy: String?
    let rows: [DiscoverRow]
}

/// Why the page cannot show: the server's extension has no Discover, or TMDB (or the server) did not answer.
enum DiscoverProblem: Error, Sendable, Equatable { case oldExtension, unreachable }

/// A film opened from Discover, with the row it came from (shown under it).
struct DiscoverRoute: Hashable {
    let title: DiscoverTitle
    let row: DiscoverRow?
}

enum Discovery {
    static let rowSize = 20, maxPeople = 4, personFrom = 2, minVotes = 50, maxSagas = 3
    static let fields = "ProviderIds,People,Genres"

    static var french: Bool { RemoteLines.french }
    static func words(_ fr: String, _ en: String) -> String { french ? fr : en }
    /// TMDB's language for the iPhone's: texts and titles in French or English.
    static var language: String { french ? "fr-FR" : "en-US" }

    // TMDB's genres of films, by the names Jellyfin gives them (English and French).
    private static let genreIds: [String: Int] = [
        "action": 28, "adventure": 12, "aventure": 12, "animation": 16, "comedy": 35, "comedie": 35, "crime": 80,
        "documentary": 99, "documentaire": 99, "drama": 18, "drame": 18, "family": 10751, "familial": 10751,
        "fantasy": 14, "fantastique": 14, "history": 36, "histoire": 36, "horror": 27, "horreur": 27, "music": 10402,
        "musique": 10402, "mystery": 9648, "mystere": 9648, "romance": 10749, "science fiction": 878, "science-fiction": 878,
        "thriller": 53, "war": 10752, "guerre": 10752, "western": 37,
    ]

    /// Today as TMDB writes dates, in the iPhone's calendar.
    static func today(_ now: Date = Date()) -> String {
        let parts = Calendar(identifier: .gregorian).dateComponents(in: .current, from: now)
        return String(format: "%04d-%02d-%02d", parts.year ?? 2000, parts.month ?? 1, parts.day ?? 1)
    }

    // MARK: The library

    /// An id Jellyfin keeps for a title (« Tmdb », « TmdbCollection »), whatever its case.
    static func tmdbId(_ item: Item, _ key: String = "Tmdb") -> Int? {
        guard let value = item.providerIds?.first(where: { $0.key.caseInsensitiveCompare(key) == .orderedSame })?.value,
              value.allSatisfy(\.isASCII), let id = Int(value), id > 0 else { return nil }
        return id
    }

    static func owned(_ films: [Item]) -> Set<Int> { Set(films.compactMap { tmdbId($0) }) }

    /// The people the library has at least two films of, the most first (four at most): directors, then actors billed
    /// among a film's first three. A person on a film twice counts once.
    static func people(_ films: [Item]) -> [DiscoverPerson] {
        struct Seen { var name: String; var films: Set<String>; var director: Bool }
        var count: [String: Seen] = [:]
        for film in films {
            let people = film.people ?? []
            let directors = people.filter { $0.type?.caseInsensitiveCompare("Director") == .orderedSame }.map { ($0, true) }
            let actors = people.filter { $0.type?.caseInsensitiveCompare("Actor") == .orderedSame }.prefix(3).map { ($0, false) }
            for (person, director) in directors + actors {
                guard let name = person.name, !name.trimmingCharacters(in: .whitespaces).isEmpty else { continue }
                let key = (person.id?.isEmpty == false ? person.id! : name).lowercased()
                var seen = count[key] ?? Seen(name: name, films: [], director: director)
                seen.films.insert(film.id)
                if director { seen.director = true }
                count[key] = seen
            }
        }
        return count.values.filter { $0.films.count >= personFrom }
            .sorted {
                if $0.films.count != $1.films.count { return $0.films.count > $1.films.count }
                if $0.director != $1.director { return $0.director }
                return $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending
            }
            .prefix(maxPeople).map { DiscoverPerson(name: $0.name, owned: $0.films.count, director: $0.director) }
    }

    /// The sagas the library has films of (Jellyfin's « TmdbCollection »), the most first.
    static func sagas(_ films: [Item]) -> [(id: Int, owned: Int)] {
        var count: [Int: Int] = [:]
        for id in films.compactMap({ tmdbId($0, "TmdbCollection") }) { count[id, default: 0] += 1 }
        return count.map { (id: $0.key, owned: $0.value) }.sorted { $0.owned != $1.owned ? $0.owned > $1.owned : $0.id < $1.id }
    }

    /// The genre of most of the library's films, as TMDB numbers it; nil when none is known.
    static func topGenre(_ films: [Item]) -> (name: String, id: Int)? {
        var count: [Int: (name: String, count: Int)] = [:]
        for film in films {
            var seen = Set<String>()
            for genre in film.genres ?? [] where seen.insert(genre.lowercased()).inserted {
                guard let id = genreId(genre) else { continue }
                count[id] = (count[id]?.name ?? genre, (count[id]?.count ?? 0) + 1)
            }
        }
        return count.sorted { $0.value.count != $1.value.count ? $0.value.count > $1.value.count : $0.key < $1.key }.first.map { ($0.value.name, $0.key) }
    }

    /// TMDB's number of a genre named by Jellyfin (« Science Fiction », « Comédie »); nil when unknown.
    static func genreId(_ name: String) -> Int? {
        genreIds[name.trimmingCharacters(in: .whitespaces).folding(options: [.diacriticInsensitive, .caseInsensitive], locale: Locale(identifier: "en_US_POSIX"))]
    }

    // MARK: Reading TMDB's answers

    private static func text(_ x: [String: Any], _ name: String) -> String? {
        guard let value = (x[name] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines), !value.isEmpty else { return nil }
        return value
    }
    private static func int(_ x: [String: Any], _ name: String) -> Int? {
        guard let number = x[name] as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID() else { return nil }
        let value = number.doubleValue
        return value.rounded() == value && abs(value) < Double(Int32.max) ? Int(value) : nil
    }
    private static func number(_ x: [String: Any], _ name: String) -> Double? {
        guard let number = x[name] as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID(), number.doubleValue.isFinite else { return nil }
        return number.doubleValue
    }
    private static func date(_ x: [String: Any], _ name: String) -> String? {
        guard let value = text(x, name), Regex.test(#"^\d{4}-\d{2}-\d{2}$"#, value) else { return nil }
        return value
    }

    /// A film of a list, of a saga's parts or of a person's credits; nil when Mira cannot show it (no title, adult, a series).
    static func title(_ any: Any?) -> DiscoverTitle? {
        guard let x = any as? [String: Any], let id = int(x, "id"), id > 0 else { return nil }
        if x["adult"] as? Bool == true { return nil }
        if let kind = x["media_type"] as? String, kind != "movie" { return nil }
        guard let name = text(x, "title") else { return nil }
        let genres: [Int]
        if let ids = x["genre_ids"] as? [Any] {
            genres = ids.compactMap { ($0 as? NSNumber).flatMap { CFGetTypeID($0) == CFBooleanGetTypeID() ? nil : $0.intValue } }
        } else if let named = x["genres"] as? [Any] {
            genres = named.compactMap { ($0 as? [String: Any]).flatMap { int($0, "id") } }
        } else { genres = [] }
        let original = text(x, "original_title")
        return DiscoverTitle(id: id, name: name, originalName: original != name ? original : nil, release: date(x, "release_date"), overview: text(x, "overview"),
                             poster: text(x, "poster_path"), backdrop: text(x, "backdrop_path"), rating: number(x, "vote_average") ?? 0, votes: int(x, "vote_count") ?? 0,
                             popularity: number(x, "popularity") ?? 0, genres: genres, language: text(x, "original_language"))
    }

    private static func unique(_ titles: [DiscoverTitle]) -> [DiscoverTitle] {
        var seen = Set<Int>()
        return titles.filter { seen.insert($0.id).inserted }
    }

    /// The films of a list (« results ») or of a saga (« parts »).
    static func titles(_ answer: Any?, list: String = "results") -> [DiscoverTitle] {
        guard let x = answer as? [String: Any], let items = x[list] as? [Any] else { return [] }
        return unique(items.compactMap { title($0) })
    }

    /// A person's films (TMDB's movie_credits): those they directed, or those they played in among the first billed.
    static func credits(_ answer: Any?, director: Bool) -> [DiscoverTitle] {
        guard let x = answer as? [String: Any] else { return [] }
        var films: [DiscoverTitle] = []
        if director, let crew = x["crew"] as? [Any] {
            films += crew.compactMap { ($0 as? [String: Any]).flatMap { text($0, "job") == "Director" ? title($0) : nil } }
        }
        if !director, let cast = x["cast"] as? [Any] {
            films += cast.compactMap { ($0 as? [String: Any]).flatMap { (int($0, "order") ?? 99) < 6 ? title($0) : nil } }
        }
        return unique(films)
    }

    private static func youTubeKey(_ key: String?) -> Bool {
        guard let key, (6...20).contains(key.count) else { return false }
        return key.unicodeScalars.allSatisfy { ($0.isASCII && CharacterSet.alphanumerics.contains($0)) || $0 == "-" || $0 == "_" }
    }

    /// A film's page (movie/{id} with « videos,release_dates »): its official trailer on YouTube first, its rating in the region.
    static func detail(_ answer: Any?, region: String) -> DiscoverDetail? {
        guard let x = answer as? [String: Any], let title = title(x) else { return nil }
        let genres = (x["genres"] as? [Any] ?? []).compactMap { ($0 as? [String: Any]).flatMap { text($0, "name") } }
        let videos = ((x["videos"] as? [String: Any])?["results"] as? [Any] ?? []).compactMap { $0 as? [String: Any] }
            .filter { text($0, "site") == "YouTube" && text($0, "type") == "Trailer" && youTubeKey(text($0, "key")) }
        let trailer = (videos.first { ($0["official"] as? NSNumber)?.boolValue == true } ?? videos.first).flatMap { text($0, "key") }
        let countries = ((x["release_dates"] as? [String: Any])?["results"] as? [Any] ?? []).compactMap { $0 as? [String: Any] }
        let rating = countries.filter { text($0, "iso_3166_1") == region }.flatMap { ($0["release_dates"] as? [Any] ?? []).compactMap { $0 as? [String: Any] } }
            .compactMap { text($0, "certification") }.first { $0.count <= 8 }
        let imdb = text(x, "imdb_id").flatMap { Regex.test(#"^tt\d{1,10}$"#, $0, options: []) ? $0 : nil }
        return DiscoverDetail(title: title, runtime: int(x, "runtime").flatMap { $0 > 0 ? $0 : nil }, genreNames: genres, trailer: trailer, imdb: imdb,
                              tagline: text(x, "tagline"), certification: rating)
    }

    static func sagaName(_ answer: Any?) -> String? { (answer as? [String: Any]).flatMap { text($0, "name") } }

    // MARK: The rows

    /// A row's films: those the library does not have, each once on the page (`shown`, filled as rows are made), with a
    /// poster; a saga by date; a person's rated by enough people (or to come), the most known first, those to come
    /// after; a genre's out, the most popular first; at most `rowSize`.
    static func keep(_ titles: [DiscoverTitle], owned: Set<Int>, shown: inout Set<Int>, reason: DiscoverReason, today: String) -> [DiscoverTitle] {
        var left = titles.filter { !owned.contains($0.id) && !shown.contains($0.id) && $0.poster != nil }
        let late = "9999-99-99"
        switch reason {
        case .collection:
            left.sort { ($0.release ?? late, $0.id) < ($1.release ?? late, $1.id) }
        case .person:
            left = left.filter { $0.votes >= minVotes || $0.coming(today) }
            left.sort {
                let a = $0.coming(today), b = $1.coming(today)
                if a != b { return !a }
                return $0.votes != $1.votes ? $0.votes > $1.votes : $0.id < $1.id
            }
        case .coming:
            left = left.filter { $0.coming(today) }
            left.sort { ($0.release ?? late, $0.id) < ($1.release ?? late, $1.id) }
        case .genre:
            left = left.filter { !$0.coming(today) }
            left.sort { $0.popularity != $1.popularity ? $0.popularity > $1.popularity : $0.id < $1.id }
        }
        let kept = Array(left.prefix(rowSize))
        for title in kept { shown.insert(title.id) }
        return kept
    }

    /// The film at the top: the first of the rows that is out and has a backdrop.
    static func hero(_ rows: [DiscoverRow], today: String) -> DiscoverTitle? {
        rows.flatMap(\.titles).first { $0.backdrop != nil && !$0.coming(today) }
    }

    // MARK: Texts (Core's, word for word)

    static func personRow(_ name: String) -> String { words("Plus de \(name)", "More from \(name)") }
    static func personWhy(_ owned: Int, director: Bool) -> String {
        director ? words("Tu as \(owned) de ses films", "You have \(owned) of their films") : words("Dans \(owned) de tes films", "In \(owned) of your films")
    }
    static func sagaRow(_ name: String) -> String { words("Pour compléter : \(name)", "Complete: \(name)") }
    static func sagaWhy(_ owned: Int) -> String { words("Tu en as \(owned)", "You have \(owned)") }
    static func genreRow(_ genre: String) -> String { words("Populaire en \(genre)", "Popular in \(genre)") }
    static var genreWhy: String { words("Le genre que tu regardes le plus", "Your most watched genre") }
    static var comingRow: String { words("Bientôt au cinéma", "Coming soon") }
    static var comingWhy: String { words("Les prochains mois", "The next few months") }
    static var name: String { words("Découvrir", "Discover") }
    static var entryLine: String { words("Des films que tu n’as pas, choisis d’après ta bibliothèque", "Films you don’t have, picked from your library") }
    static var notOwned: String { words("PAS DANS TA BIBLIOTHÈQUE", "NOT IN YOUR LIBRARY") }
    static var attribution: String {
        words("Titres et affiches de TMDB, demandés par ton serveur Jellyfin. Ce produit utilise l’API de TMDB sans être approuvé ni certifié par TMDB.",
              "Titles and posters from TMDB, fetched by your Jellyfin server. This product uses the TMDB API but is not endorsed or certified by TMDB.")
    }

    static func dayText(_ release: String) -> String {
        let parts = release.split(separator: "-").compactMap { Int($0) }
        guard parts.count == 3, let date = Calendar(identifier: .gregorian).date(from: DateComponents(year: parts[0], month: parts[1], day: parts[2])) else { return release }
        let format = DateFormatter()
        format.locale = Locale(identifier: french ? "fr_FR" : "en_US")
        format.setLocalizedDateFormatFromTemplate("dMMMMy")
        return format.string(from: date)
    }
    static func coming(_ title: DiscoverTitle) -> String {
        guard let release = title.release else { return words("Date à venir", "Date to come") }
        return words("Sortie le \(dayText(release))", "Out \(dayText(release))")
    }
    static func line(_ title: DiscoverTitle, today: String) -> String {
        title.coming(today) ? coming(title) : title.year.map(String.init) ?? ""
    }

    /// The line under a film's name: its year (or when it comes out), its length, two genres, its rating, TMDB's score.
    static func facts(_ title: DiscoverTitle, _ detail: DiscoverDetail?, today: String) -> String {
        var parts = [line(title, today: today)]
        if let minutes = detail?.runtime, minutes > 0 { parts.append(minutes >= 60 ? "\(minutes / 60) h \(String(format: "%02d", minutes % 60))" : "\(minutes) min") }
        if let names = detail?.genreNames, !names.isEmpty { parts.append(names.prefix(2).joined(separator: ", ")) }
        if let rating = detail?.certification, !rating.isEmpty { parts.append(rating) }
        if title.votes >= minVotes, title.rating > 0 { parts.append("★ " + RemoteLines.decimal(title.rating, 1)) }
        return parts.filter { !$0.isEmpty }.joined(separator: "  ·  ")
    }

    /// The search « Get » runs in Downloads: the original title when it is in Latin letters (as releases are named),
    /// else the name, then the year, without punctuation that separates (as Core's TitleUpgrade.Query).
    static func query(_ title: DiscoverTitle) -> String {
        func clean(_ text: String) -> String {
            let withoutYear = Regex.replace(#"\s*\((?:19|20)\d\d\)\s*$"#, in: text, with: "", options: [])
            let spaced = Regex.replace(#"[:;/\\|·–—]+"#, in: withoutYear, with: " ", options: [])
            return Regex.replace(#"\s+"#, in: spaced, with: " ", options: []).trimmingCharacters(in: .whitespaces)
        }
        let name = title.originalName.flatMap { latin($0) ? $0 : nil } ?? title.name
        return clean(title.year.map { "\(clean(name)) \($0)" } ?? name)
    }

    /// Every letter Latin (as Core's TitleUpgrade.Latin).
    static func latin(_ text: String) -> Bool {
        text.unicodeScalars.allSatisfy { !CharacterSet.letters.contains($0) || $0.value <= 0x24F || (0x1E00...0x1EFF).contains($0.value) }
    }

    /// The trailer's page on YouTube, opened in Safari: never played in Mira.
    static func trailerLink(_ key: String?) -> URL? { youTubeKey(key) ? URL(string: "https://www.youtube.com/watch?v=" + key!) : nil }

    /// TMDB's width of a picture at least `points` × the screen's scale wide (w92 to w1280).
    static func size(_ pixels: CGFloat) -> String {
        for width in [92, 185, 342, 500, 780] where CGFloat(width) >= pixels { return "w\(width)" }
        return "w1280"
    }

    // MARK: The page

    /// The rows from the library's films and TMDB's answers, through the server (as Core's DiscoverLoader).
    static func load(_ client: JellyfinClient, today: String) async throws -> DiscoverPage {
        guard try await client.discoverAvailable() else { throw DiscoverProblem.oldExtension }
        let films = try await client.discoverFilms()
        let owned = Self.owned(films)
        let language = Self.language, region = String(language.suffix(2))
        let people = Self.people(films), sagas = Array(Self.sagas(films).prefix(maxSagas)), genre = topGenre(films)

        // Every ask at once; each answer kept as it came (Data), read once all are here.
        enum Ask: Sendable, Hashable { case person(Int), saga(Int), genre, coming }
        var asks: [(Ask, String, [String: String])] = []
        for (index, _) in people.enumerated() { asks.append((.person(index), "", [:])) }
        for (index, saga) in sagas.enumerated() { asks.append((.saga(index), "/3/collection/\(saga.id)", [:])) }
        if let genre { asks.append((.genre, "/3/discover/movie", ["with_genres": String(genre.id), "sort_by": "popularity.desc", "vote_count.gte": "200"])) }
        asks.append((.coming, "/3/movie/upcoming", ["region": region]))
        let names = people.map(\.name)
        let answers: [Ask: Data] = await withTaskGroup(of: (Ask, Data?).self) { group in
            for (ask, path, query) in asks {
                group.addTask {
                    var path = path
                    if case let .person(index) = ask {
                        guard let person = try? await client.discoverPerson(names[index]), let id = Discovery.tmdbId(person) else { return (ask, nil) }
                        path = "/3/person/\(id)/movie_credits"
                    }
                    return (ask, try? await client.tmdb(path, query.merging(["language": language]) { $1 }))
                }
            }
            var found: [Ask: Data] = [:]
            for await (ask, data) in group { if let data { found[ask] = data } }
            return found
        }
        func read(_ ask: Ask) -> Any? { answers[ask].flatMap { try? JSONSerialization.jsonObject(with: $0) } }

        var shown = Set<Int>(), rows: [DiscoverRow] = []
        func add(_ reason: DiscoverReason, _ key: String, _ title: String, _ why: String, _ titles: [DiscoverTitle]) {
            let kept = keep(titles, owned: owned, shown: &shown, reason: reason, today: today)
            if !kept.isEmpty { rows.append(DiscoverRow(reason: reason, id: key, title: title, why: why, titles: kept)) }
        }
        let built = people.enumerated().compactMap { index, person in read(.person(index)).map { (person, credits($0, director: person.director)) } }
        // A person first, then the sagas (a missing part is the surest wish), the other people, the genre, what comes.
        for (person, titles) in built.prefix(1) { add(.person, "person:" + person.name, personRow(person.name), personWhy(person.owned, director: person.director), titles) }
        for (index, saga) in sagas.enumerated() {
            guard let answer = read(.saga(index)) else { continue }
            add(.collection, "saga:\(saga.id)", sagaRow(sagaName(answer) ?? ""), sagaWhy(saga.owned), titles(answer, list: "parts"))
        }
        for (person, titles) in built.dropFirst() { add(.person, "person:" + person.name, personRow(person.name), personWhy(person.owned, director: person.director), titles) }
        if let genre, let answer = read(.genre) { add(.genre, "genre:\(genre.id)", genreRow(genre.name), genreWhy, titles(answer)) }
        if let answer = read(.coming) { add(.coming, "coming", comingRow, comingWhy, titles(answer)) }

        if rows.isEmpty, answers.count < asks.count { throw DiscoverProblem.unreachable }
        let hero = Self.hero(rows, today: today)
        return DiscoverPage(hero: hero, heroWhy: hero.flatMap { hero in rows.first { $0.titles.contains(hero) }?.title }, rows: rows)
    }

    /// A film's page; nil when TMDB does not know it.
    static func detail(_ client: JellyfinClient, id: Int) async throws -> DiscoverDetail? {
        let data = try await client.tmdb("/3/movie/\(id)", ["language": language, "append_to_response": "videos,release_dates"])
        return detail(try? JSONSerialization.jsonObject(with: data), region: String(language.suffix(2)))
    }

    /// The page's words for a problem.
    static func words(_ problem: DiscoverProblem) -> (title: String, text: String) {
        switch problem {
        case .oldExtension:
            (words("Découvrir demande l’extension Mira 0.9.20", "Discover needs Mira’s extension 0.9.20"),
             words("Ton serveur Jellyfin a une version plus ancienne. Mets-la à jour puis redémarre Jellyfin, et Découvrir se remplit.",
                   "Your Jellyfin server has an older one. Update it and restart Jellyfin, and Discover fills itself."))
        case .unreachable:
            (words("Découvrir ne joint pas TMDB pour l’instant", "Discover can’t reach TMDB right now"),
             words("Ton serveur Jellyfin demande ces titres à TMDB, qui n’a pas répondu. Ta bibliothèque n’est pas touchée.",
                   "Your Jellyfin server asks TMDB for these titles, and TMDB didn’t answer. Your library isn’t affected."))
        }
    }

    static var empty: (title: String, text: String) {
        (words("Rien à proposer pour l’instant", "Nothing to suggest yet"),
         words("Découvrir part des films de ta bibliothèque : réalisateurs, acteurs, sagas. Ajoute quelques films et reviens.",
               "Discover starts from your library’s films: directors, actors, sagas. Add a few films and come back."))
    }
}

extension JellyfinClient {
    /// Whether this server's extension has Discover (0.9.20 or later): false for an older one or none.
    func discoverAvailable() async throws -> Bool {
        do {
            _ = try await send("GET", "Mira/discover", timeout: 10)
            return true
        } catch JellyfinError.http(404) {
            return false
        }
    }

    /// One of TMDB's answers through the extension (a path and parameters it lets through).
    func tmdb(_ path: String, _ query: [String: String]) async throws -> Data {
        var asked: [String: String?] = ["path": path]
        for (key, value) in query { asked[key] = value }
        return try await send("GET", "Mira/discover/api", asked)
    }

    /// A poster or a backdrop of TMDB through the extension, at a width; nil without a picture.
    func tmdbImage(_ file: String?, width: String) -> URL? {
        guard let file, Regex.test(#"^/[A-Za-z0-9_-]{1,64}\.(?:jpg|png)$"#, file, options: []) else { return nil }
        return url("Mira/discover/image", ["path": "/t/p/\(width)\(file)"])
    }

    /// Every film this account sees, with what Discover reads, without pictures.
    func discoverFilms() async throws -> [Item] {
        let list: ItemList = try await get("Items", [
            "userId": userId, "recursive": "true", "includeItemTypes": "Movie", "fields": Discovery.fields, "enableImages": "false",
            "enableUserData": "false", "enableTotalRecordCount": "false", "collapseBoxSetItems": "false",
        ])
        return list.items ?? []
    }

    /// A person as Jellyfin keeps them (their TMDB id among their ids); nil when Jellyfin does not know them.
    func discoverPerson(_ name: String) async throws -> Item? {
        do { return try await get("Persons/\(name)", ["userId": userId]) } catch JellyfinError.http(404) { return nil }
    }
}
