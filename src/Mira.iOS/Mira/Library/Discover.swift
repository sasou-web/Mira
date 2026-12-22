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
    /// A series (« La une », 2026-12-10): its TMDB id is a series' (tv/{id}), never a film's of the same number.
    var show = false

    var year: Int? { release.flatMap { Int($0.prefix(4)) } }
    /// Its identity on the page: a series negative, so film 129 and series 129 are two titles (Core's Key).
    var key: Int { show ? -id : id }
    /// Japanese animation, film or series: the « Anime » tab.
    var anime: Bool { language == "ja" && genres.contains(16) }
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
    /// A series': how many seasons, and who made it.
    var seasons: Int? = nil
    var makers: [String] = []
}

enum DiscoverReason: Sendable, Hashable { case person, collection, genre, coming, because, trending, mood }

/// A row of the page: its title (« More from Hayao Miyazaki »), the line that says why, its films.
struct DiscoverRow: Sendable, Hashable, Identifiable {
    let reason: DiscoverReason
    let id: String
    let title: String
    let why: String
    var titles: [DiscoverTitle]
    /// The person a row is of (« More from … »): the page's « in focus » is one of them.
    var person: DiscoverPerson? = nil
    /// What comes out: why each title is there (« By … », « Next in … », « In cinemas »), by its key.
    var notes: [Int: String] = [:]
}

/// A person the library has several films of, by name; how many; a director or an actor; Jellyfin's record of them
/// (their id and picture) once asked.
struct DiscoverPerson: Sendable, Hashable {
    var name: String
    let owned: Int
    let director: Bool
    var jellyfinId: String? = nil
    var photo: String? = nil
}

/// The page: the film at its top and the row it leads, its rows; what « La une » adds (Magazine).
struct DiscoverPage: Sendable, Hashable {
    let hero: DiscoverTitle?
    let heroWhy: String?
    let rows: [DiscoverRow]
    var picks: [DiscoverPick] = []
    var sagas: [DiscoverSagaCard] = []
    var trending: [DiscoverTitle] = []
    var coming: [DiscoverPick] = []
    var moods: [DiscoverMood] = []
    var films = 0
    var shows = 0
    /// The TMDB keys the library has (never drawn by « Surprise me »), and the genre of most of its films (said when one is drawn).
    var owned: Set<Int> = []
    var genreName: String? = nil
    var genreId: Int? = nil
}

/// Why the page cannot show: the server's extension has no Discover, or TMDB (or the server) did not answer.
enum DiscoverProblem: Error, Sendable, Equatable { case oldExtension, unreachable }

/// A film opened from Discover, with the row it came from (shown under it).
struct DiscoverRoute: Hashable {
    let title: DiscoverTitle
    let row: DiscoverRow?
}

enum Discovery {
    static let rowSize = 20, maxPeople = 4, personFrom = 2, minVotes = 50, maxSagas = 6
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

    /// The TMDB ids the library has, a series' negative (as `DiscoverTitle.key`).
    static func owned(_ items: [Item]) -> Set<Int> { Set(items.compactMap { item in tmdbId(item).map { item.type == "Series" ? -$0 : $0 } }) }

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

    /// The genre of most of the library's films, as TMDB numbers it, named in Mira's language (`genreName`: never
    /// Jellyfin's « Drame » in Mira in English); nil when none is known.
    static func topGenre(_ films: [Item]) -> (name: String, id: Int)? {
        var count: [Int: (name: String, count: Int)] = [:]
        for film in films {
            var seen = Set<String>()
            for genre in film.genres ?? [] where seen.insert(genre.lowercased()).inserted {
                guard let id = genreId(genre) else { continue }
                count[id] = (count[id]?.name ?? genre, (count[id]?.count ?? 0) + 1)
            }
        }
        return count.sorted { $0.value.count != $1.value.count ? $0.value.count > $1.value.count : $0.key < $1.key }.first.map { (genreName($0.key, $0.value.name), $0.key) }
    }

    /// A TMDB genre's name in Mira's language, as TMDB names it in English and in French (Core's `Discovery.GenreName`).
    static func genreName(_ id: Int, _ fallback: String) -> String {
        let names: [Int: (String, String)] = [
            28: ("Action", "Action"), 12: ("Aventure", "Adventure"), 16: ("Animation", "Animation"), 35: ("Comédie", "Comedy"), 80: ("Crime", "Crime"),
            99: ("Documentaire", "Documentary"), 18: ("Drame", "Drama"), 10751: ("Familial", "Family"), 14: ("Fantastique", "Fantasy"),
            36: ("Histoire", "History"), 27: ("Horreur", "Horror"), 10402: ("Musique", "Music"), 9648: ("Mystère", "Mystery"), 10749: ("Romance", "Romance"),
            878: ("Science-Fiction", "Science Fiction"), 10770: ("Téléfilm", "TV Movie"), 53: ("Thriller", "Thriller"), 10752: ("Guerre", "War"), 37: ("Western", "Western"),
            10759: ("Action & Aventure", "Action & Adventure"), 10765: ("Science-Fiction & Fantastique", "Sci-Fi & Fantasy"), 10768: ("Guerre & Politique", "War & Politics"),
        ]
        guard let name = names[id] else { return fallback }
        return words(name.0, name.1)
    }

    /// A person's name in Latin letters (Core's `Discovery.PersonName`): Jellyfin's when it has them, else TMDB's (its name
    /// or one of « also_known_as »), else Jellyfin's after all (« Director in focus » read « 梅津泰臣 » on the Dell, 2026-12-11).
    static func personName(_ name: String, _ answer: Any?) -> String {
        guard !latin(name), let found = answer as? [String: Any] else { return name }
        if let tmdb = text(found, "name"), latin(tmdb) { return tmdb }
        for other in found["also_known_as"] as? [Any] ?? [] {
            if let other = (other as? String)?.trimmingCharacters(in: .whitespacesAndNewlines), !other.isEmpty, latin(other) { return other }
        }
        return name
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

    /// A film or a series of a list, of a saga's parts or of a person's credits; nil when Mira cannot show it (no title,
    /// adult, a person). `show`: what an answer without « media_type » holds (a series' recommendations).
    static func title(_ any: Any?, show: Bool? = false) -> DiscoverTitle? {
        guard let x = any as? [String: Any], let id = int(x, "id"), id > 0 else { return nil }
        if x["adult"] as? Bool == true { return nil }
        var show = show
        if let kind = x["media_type"] as? String { show = kind == "movie" ? false : kind == "tv" ? true : nil }
        guard let series = show, let name = text(x, series ? "name" : "title") else { return nil }
        let genres: [Int]
        if let ids = x["genre_ids"] as? [Any] {
            genres = ids.compactMap { ($0 as? NSNumber).flatMap { CFGetTypeID($0) == CFBooleanGetTypeID() ? nil : $0.intValue } }
        } else if let named = x["genres"] as? [Any] {
            genres = named.compactMap { ($0 as? [String: Any]).flatMap { int($0, "id") } }
        } else { genres = [] }
        let original = text(x, series ? "original_name" : "original_title")
        return DiscoverTitle(id: id, name: name, originalName: original != name ? original : nil, release: date(x, series ? "first_air_date" : "release_date"), overview: text(x, "overview"),
                             poster: text(x, "poster_path"), backdrop: text(x, "backdrop_path"), rating: number(x, "vote_average") ?? 0, votes: int(x, "vote_count") ?? 0,
                             popularity: number(x, "popularity") ?? 0, genres: genres, language: text(x, "original_language"), show: series)
    }

    private static func unique(_ titles: [DiscoverTitle]) -> [DiscoverTitle] {
        var seen = Set<Int>()
        return titles.filter { seen.insert($0.key).inserted }
    }

    /// The titles of a list (« results ») or of a saga (« parts »); `show`: a list of series without « media_type ».
    static func titles(_ answer: Any?, list: String = "results", show: Bool = false) -> [DiscoverTitle] {
        guard let x = answer as? [String: Any], let items = x[list] as? [Any] else { return [] }
        return unique(items.compactMap { title($0, show: show) })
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

    /// A film's page (movie/{id} with « videos,release_dates »), or a series' (tv/{id} with « videos,content_ratings »): its
    /// official trailer on YouTube first, its rating in the region; a series' episode length, seasons and makers.
    static func detail(_ answer: Any?, region: String, show: Bool = false) -> DiscoverDetail? {
        guard let x = answer as? [String: Any], let title = title(x, show: show) else { return nil }
        let genres = (x["genres"] as? [Any] ?? []).compactMap { ($0 as? [String: Any]).flatMap { text($0, "name") } }
        let videos = ((x["videos"] as? [String: Any])?["results"] as? [Any] ?? []).compactMap { $0 as? [String: Any] }
            .filter { text($0, "site") == "YouTube" && text($0, "type") == "Trailer" && youTubeKey(text($0, "key")) }
        let trailer = (videos.first { ($0["official"] as? NSNumber)?.boolValue == true } ?? videos.first).flatMap { text($0, "key") }
        let countries = ((x["release_dates"] as? [String: Any])?["results"] as? [Any] ?? []).compactMap { $0 as? [String: Any] }
        var rating = countries.filter { text($0, "iso_3166_1") == region }.flatMap { ($0["release_dates"] as? [Any] ?? []).compactMap { $0 as? [String: Any] } }
            .compactMap { text($0, "certification") }.first { $0.count <= 8 }
        // A series: its rating among « content_ratings », its length that of an episode, who made it in place of who directed it.
        if show {
            rating = ((x["content_ratings"] as? [String: Any])?["results"] as? [Any] ?? []).compactMap { $0 as? [String: Any] }
                .filter { text($0, "iso_3166_1") == region }.compactMap { text($0, "rating") }.first { $0.count <= 8 }
        }
        let runtime = int(x, "runtime").flatMap { $0 > 0 ? $0 : nil }
            ?? (x["episode_run_time"] as? [Any] ?? []).compactMap { ($0 as? NSNumber).flatMap { CFGetTypeID($0) == CFBooleanGetTypeID() ? nil : $0.intValue } }.first { $0 > 0 }
        let makers = show ? Array((x["created_by"] as? [Any] ?? []).compactMap { ($0 as? [String: Any]).flatMap { text($0, "name") } }.prefix(2)) : []
        let seasons = show ? int(x, "number_of_seasons").flatMap { $0 > 0 ? $0 : nil } : nil
        let imdb = text(x, "imdb_id").flatMap { Regex.test(#"^tt\d{1,10}$"#, $0, options: []) ? $0 : nil }
        return DiscoverDetail(title: title, runtime: runtime, genreNames: genres, trailer: trailer, imdb: imdb,
                              tagline: text(x, "tagline"), certification: rating, seasons: seasons, makers: makers)
    }

    static func sagaName(_ answer: Any?) -> String? { (answer as? [String: Any]).flatMap { text($0, "name") } }

    // MARK: The rows

    /// A row's films: those the library does not have, each once on the page (`shown`, filled as rows are made), with a
    /// poster; a saga by date; a person's rated by enough people (or to come), the most known first, those to come
    /// after; a genre's out, the most popular first; at most `rowSize`.
    static func keep(_ titles: [DiscoverTitle], owned: Set<Int>, shown: inout Set<Int>, reason: DiscoverReason, today: String) -> [DiscoverTitle] {
        var left = titles.filter { !owned.contains($0.key) && !shown.contains($0.key) && $0.poster != nil }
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
        case .because, .trending:
            // TMDB's own order: its recommendations and its trends, best first.
            left = left.filter { !$0.coming(today) }
        case .genre, .mood:
            left = left.filter { !$0.coming(today) }
            left.sort { $0.popularity != $1.popularity ? $0.popularity > $1.popularity : $0.id < $1.id }
        }
        let kept = Array(left.prefix(rowSize))
        for title in kept { shown.insert(title.key) }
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

    /// A length as Core's `FormatDuration`: « 1 h 05 », « 2 hr », « 2 hr 5 min » (never « 2 hr 0 min »), « 45 min ».
    static func duration(_ minutes: Int) -> String {
        guard minutes >= 60 else { return "\(minutes) min" }
        return words("\(minutes / 60) h \(String(format: "%02d", minutes % 60))", minutes % 60 == 0 ? "\(minutes / 60) hr" : "\(minutes / 60) hr \(minutes % 60) min")
    }

    /// The line under a film's name: its year (or when it comes out), its length, two genres, its rating, TMDB's score.
    static func facts(_ title: DiscoverTitle, _ detail: DiscoverDetail?, today: String) -> String {
        var parts = [line(title, today: today)]
        if let seasons = detail?.seasons, seasons > 0 { parts.append(seasons == 1 ? words("1 saison", "1 season") : words("\(seasons) saisons", "\(seasons) seasons")) }
        else if let minutes = detail?.runtime, minutes > 0 { parts.append(duration(minutes)) }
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
        // A series by its name only: its releases are named by season, never by the year it began.
        if title.show { return clean(name) }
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

    /// The page from the library's films and series and TMDB's answers, through the server (as Core's DiscoverLoader):
    /// its rows, what « La une » picks from (Magazine).
    static func load(_ client: JellyfinClient, today: String) async throws -> DiscoverPage { try await load(Source(client), today: today) }

    /// What the page asks of the server; the tests put their own.
    struct Source: Sendable {
        var available: @Sendable () async throws -> Bool
        var films: @Sendable () async throws -> [Item]
        var person: @Sendable (String) async throws -> Item?
        var tmdb: @Sendable (String, [String: String]) async throws -> Data
    }

    static func load(_ source: Source, today: String) async throws -> DiscoverPage {
        guard try await source.available() else { throw DiscoverProblem.oldExtension }
        let items = try await source.films()
        let films = items.filter { $0.type == "Movie" }, series = items.filter { $0.type == "Series" }
        let owned = Self.owned(items)
        let language = Self.language, region = String(language.suffix(2))
        let people = Self.people(films), sagas = Array(Self.sagas(films).prefix(maxSagas)), genre = topGenre(films)
        let seeds = Magazine.seeds(items)
        let hasAnime = Magazine.hasAnime(items)
        // Animation among the series of a library with anime: the anime row says it better.
        let showGenre = Magazine.topShowGenre(series).flatMap { hasAnime && $0.id == 16 ? nil : $0 }

        // Every ask at once; each answer kept as it came (Data), read once all are here.
        enum Ask: Sendable, Hashable { case person(Int), saga(Int), seed(Int), genre, shows, anime, coming, trending(Int), mood(Int) }
        var asks: [(Ask, String, [String: String])] = []
        for (index, _) in people.enumerated() { asks.append((.person(index), "", [:])) }
        for (index, saga) in sagas.enumerated() { asks.append((.saga(index), "/3/collection/\(saga.id)", [:])) }
        for (index, seed) in seeds.enumerated() { asks.append((.seed(index), "/3/\(seed.item.type == "Series" ? "tv" : "movie")/\(seed.tmdbId)/recommendations", [:])) }
        if let genre { asks.append((.genre, "/3/discover/movie", ["with_genres": String(genre.id), "sort_by": "popularity.desc", "vote_count.gte": "200"])) }
        if let showGenre { asks.append((.shows, "/3/discover/tv", ["with_genres": String(showGenre.id), "sort_by": "popularity.desc", "vote_count.gte": "200"])) }
        if hasAnime { asks.append((.anime, "/3/discover/tv", ["with_genres": "16", "with_original_language": "ja", "sort_by": "popularity.desc", "vote_count.gte": "200"])) }
        asks.append((.coming, "/3/movie/upcoming", ["region": region]))
        // This week's trends, films and series, two pages: enough left once the library's are out.
        asks.append((.trending(1), "/3/trending/all/week", [:]))
        asks.append((.trending(2), "/3/trending/all/week", ["page": "2"]))
        for (index, mood) in Magazine.moods.enumerated() { asks.append((.mood(index), "/3/discover/movie", mood.query.merging(["sort_by": "popularity.desc"]) { $1 })) }
        let names = people.map(\.name)
        let (answers, found, latinNames): ([Ask: Data], [Int: Item], [Int: String]) = await withTaskGroup(of: (Ask, Data?, Item?, String?).self) { group in
            for (ask, path, query) in asks {
                group.addTask {
                    var path = path
                    var person: Item?
                    var latinName: String?
                    if case let .person(index) = ask {
                        guard let known = try? await source.person(names[index]), let id = Discovery.tmdbId(known) else { return (ask, nil, nil, nil) }
                        person = known
                        path = "/3/person/\(id)/movie_credits"
                        // A name Jellyfin keeps in Japanese (« 梅津泰臣 »): TMDB's, in Latin letters, for « Director in focus ».
                        if !Discovery.latin(names[index]) {
                            let info = try? await source.tmdb("/3/person/\(id)", ["language": language])
                            latinName = Discovery.personName(names[index], info.flatMap { try? JSONSerialization.jsonObject(with: $0) })
                        }
                    }
                    return (ask, try? await source.tmdb(path, query.merging(["language": language]) { $1 }), person, latinName)
                }
            }
            var answers: [Ask: Data] = [:], found: [Int: Item] = [:], latinNames: [Int: String] = [:]
            for await (ask, data, person, latinName) in group {
                if let data { answers[ask] = data }
                if case let .person(index) = ask, let person { found[index] = person }
                if case let .person(index) = ask, let latinName { latinNames[index] = latinName }
            }
            return (answers, found, latinNames)
        }
        // Left meanwhile: what was cut counted as no answer. A page made of the rest would be kept an hour.
        try Task.checkCancellation()
        func read(_ ask: Ask) -> Any? { answers[ask].flatMap { try? JSONSerialization.jsonObject(with: $0) } }

        var shown = Set<Int>(), rows: [DiscoverRow] = [], picks: [DiscoverPick] = [], comingPicks: [DiscoverPick] = []
        @discardableResult
        func add(_ reason: DiscoverReason, _ key: String, _ title: String, _ why: String, _ titles: [DiscoverTitle], person: DiscoverPerson? = nil) -> DiscoverRow? {
            // A title kept by a row too thin to show stays free for the next one.
            var free = shown
            let kept = keep(titles, owned: owned, shown: &free, reason: reason, today: today)
            guard kept.count >= Magazine.minRow else { return nil }
            shown = free
            let row = DiscoverRow(reason: reason, id: key, title: title, why: why, titles: kept, person: person)
            rows.append(row)
            return row
        }
        let built: [(person: DiscoverPerson, titles: [DiscoverTitle])] = people.enumerated().compactMap { index, person in
            guard let answer = read(.person(index)) else { return nil }
            var person = person
            if let known = found[index] { person.jellyfinId = known.id.isEmpty ? nil : known.id; person.photo = known.imageTags?["Primary"] }
            if let latinName = latinNames[index] { person.name = latinName }
            return (person, credits(answer, director: person.director))
        }
        // The person in focus first (a director when one has films left), what was watched, the sagas, the other people, the genres.
        let directorFirst = built.firstIndex { $0.person.director && $0.titles.filter { !owned.contains($0.key) }.count >= Magazine.minRow }
        let focusFirst = directorFirst.map { [built[$0]] + built.enumerated().filter { $0.offset != directorFirst }.map(\.element) } ?? built
        for (person, titles) in focusFirst.prefix(1) {
            if let row = add(.person, "person:" + person.name, personRow(person.name), personWhy(person.owned, director: person.director), titles, person: person) {
                picks += row.titles.map { DiscoverPick(title: $0, why: Magazine.by(person)) }
            }
        }
        for (index, seed) in seeds.enumerated() {
            guard let answer = read(.seed(index)) else { continue }
            let show = seed.item.type == "Series", name = seed.item.name ?? ""
            if let row = add(.because, (show ? "because-tv:" : "because:") + String(seed.tmdbId), Magazine.because(name), "", titles(answer, show: show)) {
                picks += row.titles.prefix(6).map { DiscoverPick(title: $0, why: Magazine.because(name)) }
            }
        }
        // The sagas: one card for the first with a part out to get, every missing part in one row (never a row of one poster).
        var sagaCards: [DiscoverSagaCard] = [], missing: [DiscoverTitle] = [], sagaCount = 0
        for (index, saga) in sagas.enumerated() {
            guard let answer = read(.saga(index)) else { continue }
            let name = sagaName(answer) ?? ""
            let parts = titles(answer, list: "parts")
            let lacking = parts.filter { !owned.contains($0.key) && $0.poster != nil }.sorted { ($0.release ?? "9999-99-99") < ($1.release ?? "9999-99-99") }
            let outParts = parts.filter { owned.contains($0.key) || !$0.coming(today) }.count
            let out = lacking.filter { !$0.coming(today) }
            if let next = out.first {
                let backdrop = (answer as? [String: Any]).flatMap { text($0, "backdrop_path") } ?? next.backdrop
                sagaCards.append(DiscoverSagaCard(tmdbId: saga.id, name: name, owned: saga.owned, out: max(outParts, saga.owned + 1), next: next, backdrop: backdrop))
            }
            if parts.contains(where: { !owned.contains($0.key) && !$0.coming(today) }) { sagaCount += 1 }
            missing += out
            picks += out.map { DiscoverPick(title: $0, why: Magazine.partOf(name)) }
            comingPicks += lacking.filter { $0.coming(today) }.map { DiscoverPick(title: $0, why: Magazine.nextIn(name)) }
        }
        add(.collection, "sagas", Magazine.sagasRow, Magazine.sagasWhy(sagaCount), missing)
        for (person, titles) in focusFirst.dropFirst() {
            if let row = add(.person, "person:" + person.name, personRow(person.name), personWhy(person.owned, director: person.director), titles, person: person) {
                picks += row.titles.prefix(4).map { DiscoverPick(title: $0, why: Magazine.by(person)) }
            }
        }
        for (person, titles) in built {
            comingPicks += titles.filter { $0.coming(today) && !owned.contains($0.key) }.map { DiscoverPick(title: $0, why: Magazine.by(person)) }
        }
        if let genre, let answer = read(.genre) { add(.genre, "genre:\(genre.id)", genreRow(genre.name), genreWhy, titles(answer)) }
        if let showGenre, let answer = read(.shows) { add(.genre, "genre-tv:\(showGenre.id)", Magazine.showsRow(showGenre.name), Magazine.showsWhy, titles(answer, show: true)) }
        if let answer = read(.anime) { add(.genre, "anime", Magazine.animeRow, Magazine.animeWhy, titles(answer, show: true)) }

        // What comes out: the library's people and sagas first, then the country's cinemas; a picture across, so a backdrop.
        if let answer = read(.coming) { comingPicks += titles(answer).map { DiscoverPick(title: $0, why: Magazine.inCinemas) } }
        var seenComing = Set<Int>()
        let comingKept = Array(comingPicks.enumerated()
            .filter { $0.element.title.coming(today) && !owned.contains($0.element.title.key) && $0.element.title.backdrop != nil && $0.element.title.release != nil && seenComing.insert($0.element.title.key).inserted }
            .sorted {
                let a = $0.element.why != Magazine.inCinemas, b = $1.element.why != Magazine.inCinemas
                if a != b { return a }
                if $0.element.title.release != $1.element.title.release { return ($0.element.title.release ?? "") < ($1.element.title.release ?? "") }
                return $0.offset < $1.offset
            }
            .prefix(Magazine.maxComing).map(\.element))
        if comingKept.count >= Magazine.minComing {
            rows.append(DiscoverRow(reason: .coming, id: "coming", title: Magazine.comingRow, why: Magazine.comingWhy, titles: comingKept.map(\.title),
                                    notes: Dictionary(comingKept.map { ($0.title.key, $0.why) }) { first, _ in first }))
        }

        var seenTrend = Set<Int>()
        let trends = ((read(.trending(1)).map { titles($0) } ?? []) + (read(.trending(2)).map { titles($0) } ?? []))
            .filter { !owned.contains($0.key) && $0.poster != nil && !$0.coming(today) && seenTrend.insert($0.key).inserted }
        let moods: [DiscoverMood] = Magazine.moods.enumerated().compactMap { index, mood in
            guard let answer = read(.mood(index)) else { return nil }
            let kept = Array(titles(answer).filter { !owned.contains($0.key) && $0.poster != nil && !$0.coming(today) }.prefix(rowSize))
            return kept.isEmpty ? nil : DiscoverMood(id: mood.key, name: mood.name, titles: kept)
        }

        if rows.isEmpty, trends.isEmpty, answers.count < asks.count { throw DiscoverProblem.unreachable }
        var page = DiscoverPage(hero: nil, heroWhy: nil, rows: rows, picks: picks, sagas: sagaCards, trending: trends, coming: comingKept, moods: moods,
                                films: films.count, shows: series.count, owned: owned, genreName: genre?.name, genreId: genre?.id)
        let pick = Magazine.issue(page, kind: .all, today: today).pick
        page = DiscoverPage(hero: pick?.title ?? Self.hero(rows, today: today), heroWhy: pick?.why, rows: rows, picks: picks, sagas: sagaCards, trending: trends,
                            coming: comingKept, moods: moods, films: films.count, shows: series.count, owned: owned, genreName: genre?.name, genreId: genre?.id)
        return page
    }

    /// A film's page; nil when TMDB does not know it.
    static func detail(_ client: JellyfinClient, id: Int, show: Bool = false) async throws -> DiscoverDetail? {
        let data = try await client.tmdb(show ? "/3/tv/\(id)" : "/3/movie/\(id)", ["language": language, "append_to_response": show ? "videos,content_ratings" : "videos,release_dates"])
        return detail(try? JSONSerialization.jsonObject(with: data), region: String(language.suffix(2)), show: show)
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

    /// Every film and series this account sees, with what Discover reads (what was watched or liked lately included), without pictures.
    /// By pages of 50, as Windows and Mac: with « People », Jellyfin builds each title's whole cast (about 0.1 s a series),
    /// and thousands of titles in one answer could pass the request's limit; in a fixed order, so no title falls between
    /// two pages; a page with nothing new ends it (a server that ignored startIndex).
    func discoverFilms() async throws -> [Item] {
        let size = 50
        var all: [Item] = []
        var seen = Set<String>()
        var start = 0
        while true {
            let list: ItemList = try await get("Items", [
                "userId": userId, "recursive": "true", "includeItemTypes": "Movie,Series", "fields": Discovery.fields, "enableImages": "false",
                "enableUserData": "true", "enableTotalRecordCount": "false", "collapseBoxSetItems": "false",
                "sortBy": "SortName,ProductionYear,DateCreated", "sortOrder": "Ascending", "startIndex": String(start), "limit": String(size),
            ])
            let page = list.items ?? []
            let fresh = page.filter { seen.insert($0.id).inserted }
            all += fresh
            if page.count < size || fresh.isEmpty { break }
            start += size
        }
        return all
    }

    /// A person as Jellyfin keeps them (their TMDB id among their ids); nil when Jellyfin does not know them.
    func discoverPerson(_ name: String) async throws -> Item? {
        do { return try await get("Persons/\(name)", ["userId": userId]) } catch JellyfinError.http(404) { return nil }
    }
}

extension Discovery.Source {
    init(_ client: JellyfinClient) {
        self.init(available: { try await client.discoverAvailable() }, films: { try await client.discoverFilms() },
                  person: { try await client.discoverPerson($0) }, tmdb: { try await client.tmdb($0, $1) })
    }
}
