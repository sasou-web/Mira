import Foundation

/// Episodes numbered from the series' start in their season (« Season 02/Show - S02E26 », an anime pack numbered 1 to
/// 89 across four seasons), where TheTVDB numbers each season from 1: Jellyfin then keeps a virtual episode for each of
/// the season's numbers beside the held ones. A held season reads as numbered from the start when every one of its
/// episodes is past the season's last number at TheTVDB and past the episodes of the seasons before, and lands inside
/// the season once those are taken off. So do the ones that go on from episodes already under their season's number, a
/// week after the other (`follows`). Its virtual episodes held this way are not missing. As Windows and Mac read
/// them (AbsoluteNumbers of Core, cases in tests/fixtures/absolute.json); renaming the files is Mira for Windows' work
/// on the PC of Jellyfin.
enum AbsoluteNumbers {
    struct Place: Hashable { let season: Int; let episode: Int }

    /// The number in its season of each held episode numbered from the series' start: episode id → its place.
    static func read(_ held: [Item], virtuals: [Item], now: Date = Date()) -> [String: Place] {
        let own = held.filter { $0.locationType != "Virtual" && ($0.parentIndexNumber ?? 0) >= 1 && ($0.indexNumber ?? 0) >= 1 }
        let known = virtuals.filter { ($0.parentIndexNumber ?? 0) >= 1 && ($0.indexNumber ?? 0) >= 1 }
        var found: [String: Place] = [:]
        guard !known.isEmpty else { return found }
        let seasons = Set((own + known).compactMap(\.parentIndexNumber)).sorted()
        // The season's last number at TheTVDB: its virtual episodes, and the held ones it describes (« S02E13 » to « S02E24 »
        // held, S02E01–12 missing: the second half of a season of 24, never numbered from the start).
        func last(_ season: Int) -> Int {
            (known.filter { $0.parentIndexNumber == season }.compactMap(\.indexNumber)
                + own.filter { $0.parentIndexNumber == season && described($0) }.map { $0.indexNumberEnd ?? $0.indexNumber ?? 0 }).max() ?? 0
        }
        let formatter = DateFormatter()
        formatter.calendar = Calendar(identifier: .gregorian)
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = TimeZone(identifier: "UTC")
        formatter.dateFormat = "yyyy-MM-dd"
        let today = formatter.string(from: now)
        func aired(_ x: Item) -> Bool { x.premiereDate.map { String($0.prefix(10)) <= today } ?? false }
        spill(own, known: known, seasons: seasons, last: last, hasAired: aired, into: &found)
        var offset = 0
        for season in seasons {
            let mine = own.filter { $0.parentIndexNumber == season && found[$0.id.lowercased()] == nil }
            let last = last(season)
            func inside(_ x: Item) -> Bool {
                let number = x.indexNumber ?? 0
                return number > last && number > offset && (x.indexNumberEnd ?? number) - offset <= last
            }
            let numbered = mine.filter { ($0.indexNumber ?? 0) > last }
            func begun() -> Bool {
                let out = Set(known.filter { $0.parentIndexNumber == season && aired($0) }.compactMap(\.indexNumber))
                return follows(mine.filter { ($0.indexNumber ?? 0) <= last }.flatMap(numbers), landing: numbered.flatMap(numbers).map { $0 - offset })
                    && numbered.allSatisfy { out.contains(($0.indexNumber ?? 0) - offset) }
            }
            if offset > 0, last > 0, !numbered.isEmpty, numbered.allSatisfy(inside), numbered.count == mine.count || begun() {
                for x in numbered { found[x.id.lowercased()] = Place(season: season, episode: (x.indexNumber ?? 0) - offset) }
                offset += last
            } else {
                offset += max(last, mine.map { $0.indexNumberEnd ?? $0.indexNumber ?? 0 }.max() ?? 0)
            }
        }
        return found
    }

    /// The numbers a file holds: its own, and those up to its end when it holds several.
    private static func numbers(_ x: Item) -> [Int] {
        let first = x.indexNumber ?? 0
        return Array(first...(first + min(max((x.indexNumberEnd ?? 0) - first, 0), 50)))
    }

    /// An anime followed week after week by hand, « Show - 26 » a week after « Show - 25 »: the first one, alone in its
    /// season, got its number (S02E01), and the next ones go right after it. Only after every one `here` and with nothing
    /// missing before the last: an extra TheTVDB doesn't list, or a finale it doesn't describe yet, never fills a gap.
    private static func follows(_ here: [Int], landing: [Int]) -> Bool {
        guard let last = landing.max(), let first = landing.min(), let held = here.max(), first > held else { return false }
        var all = Set(here)
        for number in landing where !all.insert(number).inserted { return false }
        return (1...last).allSatisfy(all.contains)
    }

    /// A pack of several seasons numbered from 1 to its end in one season (« Season 1-2 », « - 01 » to « - 37 », all in
    /// season 1): the held episodes past the season's last number at TheTVDB belong to the seasons after it, when those
    /// hold nothing or only the ones right before (`follows`), are known to TheTVDB and have aired (never without a date: a
    /// season only announced). All of them land, or none (as Core's AbsoluteNumbers.Spill).
    private static func spill(_ own: [Item], known: [Item], seasons: [Int], last lastOf: (Int) -> Int, hasAired: (Item) -> Bool, into found: inout [String: Place]) {
        var filled = Set<Int>()
        for season in seasons where !filled.contains(season) {
            let last = lastOf(season)
            guard last > 0 else { continue }
            let past = own.filter { $0.parentIndexNumber == season && ($0.indexNumber ?? 0) > last }
            // Numbered on from the season's own episodes: never a season numbered from the series' start (« S02E26 », read).
            guard !past.isEmpty, own.contains(where: { $0.parentIndexNumber == season && ($0.indexNumber ?? 0) <= last }) else { continue }
            // The seasons right after it: as many of their numbers as have aired, held ones included. One numbered from the
            // series' start (« S02E26 ») is read as such, never filled.
            var after: [(season: Int, size: Int)] = []
            var next = season + 1
            while true {
                let listed = known.filter { $0.parentIndexNumber == next }
                let here = own.filter { $0.parentIndexNumber == next }
                let end = lastOf(next)
                if here.contains(where: { ($0.indexNumberEnd ?? $0.indexNumber ?? 0) > end }) { break }
                let aired = (listed.filter(hasAired).compactMap(\.indexNumber) + here.flatMap(numbers)).max() ?? 0
                if aired == 0 { break }
                after.append((next, aired))
                if !listed.allSatisfy(hasAired) { break }
                next += 1
            }
            guard !after.isEmpty else { continue }
            func at(_ number: Int) -> Place? {
                var rest = number - last
                for (next, size) in after {
                    if rest <= size { return Place(season: next, episode: rest) }
                    rest -= size
                }
                return nil
            }
            var places: [String: Place] = [:]
            for x in past {
                let number = x.indexNumber ?? 0
                // A file of two episodes stays in one season.
                guard let start = at(number), let end = at(x.indexNumberEnd ?? number), end.season == start.season else { places = [:]; break }
                places[x.id.lowercased()] = start
            }
            // In a season held in part, right after what it holds.
            var landed: [Int: [Int]] = [:]
            for x in past {
                guard let place = places[x.id.lowercased()] else { continue }
                landed[place.season, default: []] += numbers(x).map { $0 - (x.indexNumber ?? 0) + place.episode }
            }
            let misses = landed.contains { season, landing in
                let here = own.filter { $0.parentIndexNumber == season }.flatMap(numbers)
                return !here.isEmpty && !follows(here, landing: landing)
            }
            if misses { continue }
            for (id, place) in places { found[id] = place; filled.insert(place.season) }
        }
    }

    /// A held episode TheTVDB knows under its number: Jellyfin gave it an overview, or a name that is not its number
    /// (a file's: « Shingeki no Kyojin - S02E26 », « [SubsPlease] Show - 26 », « Episode 26 »).
    static func described(_ episode: Item) -> Bool {
        if let overview = episode.overview, !overview.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { return true }
        guard let name = episode.name?.trimmingCharacters(in: .whitespaces), !name.isEmpty, let number = episode.indexNumber else { return false }
        let digits = String(number)
        for run in name.split(whereSeparator: { !$0.isASCII || !$0.isNumber }) {
            let trimmed = run.drop { $0 == "0" }
            if String(trimmed) == digits { return false }
        }
        return true
    }

    /// The held episodes, those numbered from the start under their season's number (« S02E26 » as S02E01).
    static func seasonal(_ held: [Item], virtuals: [Item]) -> [Item] {
        let read = read(held, virtuals: virtuals)
        guard !read.isEmpty else { return held }
        return held.map { x in
            guard let place = read[x.id.lowercased()], let number = x.indexNumber else { return x }
            var moved = x
            moved.parentIndexNumber = place.season
            moved.indexNumber = place.episode
            moved.indexNumberEnd = x.indexNumberEnd.map { $0 - number + place.episode }
            return moved
        }
    }

    /// An episode TheTVDB also lists in parts, held as those parts (AbsoluteNumbers.InParts of Core): two held episodes or
    /// more of its season aired the same day (UTC), none of them the next one. Monogatari's « Ougi Formula », whole as
    /// S13E1, its halves as S13E20–21.
    static func inParts(_ episode: Item, held: [Item]) -> Bool {
        guard let aired = episode.premiereDate?.prefix(10), aired.count == 10, let season = episode.parentIndexNumber, let number = episode.indexNumber else { return false }
        let same = held.filter { $0.parentIndexNumber == season && $0.indexNumber != nil && $0.premiereDate?.prefix(10) == aired }
        return same.count >= 2 && same.allSatisfy { ($0.indexNumber ?? 0) > number + 1 }
    }

    /// The virtual episodes the library doesn't hold under another number: those still missing or to come.
    static func unheld(_ virtuals: [Item], held: [Item]) -> [Item] {
        // A double episode held (« S01E03-E04 ») holds both: never the second « missing ».
        let doubles = held.filter { x in x.parentIndexNumber != nil && (x.indexNumberEnd ?? 0) > (x.indexNumber ?? Int.max) }
        let virtuals = virtuals.filter { v in
            !doubles.contains { x in x.parentIndexNumber == v.parentIndexNumber && (x.indexNumber ?? 0) <= (v.indexNumber ?? -1) && (v.indexNumber ?? -1) <= (x.indexNumberEnd ?? 0) }
                && !inParts(v, held: held)
        }
        let read = read(held, virtuals: virtuals)
        guard !read.isEmpty else { return virtuals }
        var taken = Set<Place>()
        for x in held {
            guard let place = read[x.id.lowercased()], let number = x.indexNumber else { continue }
            for n in place.episode...(place.episode + (x.indexNumberEnd ?? number) - number) { taken.insert(Place(season: place.season, episode: n)) }
        }
        return virtuals.filter { x in
            guard let season = x.parentIndexNumber, let number = x.indexNumber else { return true }
            return !taken.contains(Place(season: season, episode: number))
        }
    }
}
