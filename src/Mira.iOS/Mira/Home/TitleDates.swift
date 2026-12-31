import Foundation

/// Two dates of a title's page, as Core's TitleDates (cases: tests/fixtures/title-dates.json). A series' years and
/// whether it goes on, in its line of facts: « 2013 – 2023 · Ended », « Since 2019 · Continuing », from Jellyfin's
/// Status and EndDate (a metadata provider or a tvshow.nfo; without them, the year alone as before). And the day a film
/// or an episode was watched, a quiet line under the page's header: « Watched on November 3 ».
enum TitleDates {
    /// The years and the state, each its own piece of the line of facts; any other title, or a series Jellyfin knows no
    /// state of, its year alone; nothing when it has neither.
    static func years(type: String?, year: Int?, status: String?, end: String?) -> [String] {
        let start = year.map { String($0) }
        guard type == "Series" else { return start.map { [$0] } ?? [] }
        switch status {
        case "Ended":
            let ended = String(localized: "Ended")
            guard let start, let year else { return [ended] }
            // At any minute: many ends a real Jellyfin holds have their month in the minutes (1 October 2023 as 1 January
            // at 00:10 on its clock, 23:10 UTC the year before in Paris).
            if let last = EpisodeCalendar.Day(moment: end, anyMinute: true)?.year, last > 1, last > year { return ["\(start) – \(last)", ended] }
            return [start, ended]
        case "Continuing":
            let going = String(localized: "Continuing")
            guard let start else { return [going] }
            return [String(localized: "Since \(start)"), going]
        default:
            return start.map { [$0] } ?? []
        }
    }

    static func years(_ item: Item) -> [String] {
        years(type: item.type, year: item.productionYear, status: item.status, end: item.endDate)
    }

    /// « Watched on November 3 », the year added when it is not this one: a film or an episode watched, with the day
    /// Jellyfin kept. Nil otherwise: a series has no day of its own (Jellyfin 10.9 to 12.4).
    static func watchedOn(type: String?, played: Bool, last: String?, now: Date = .now, locale: Locale = .current, timeZone: TimeZone = .current) -> String? {
        guard played, ["Movie", "Episode", "Video"].contains(type ?? ""), let last, Int(last.prefix(4)) ?? 0 > 1,
              let date = HomeContent.parseDate(last) else { return nil }
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = timeZone
        var style = Date.FormatStyle(locale: locale, calendar: calendar, timeZone: timeZone).month(.wide).day()
        if calendar.component(.year, from: date) != calendar.component(.year, from: now) { style = style.year() }
        let day = date.formatted(style)
        return String(localized: "Watched on \(day)")
    }

    static func watchedOn(_ item: Item) -> String? {
        watchedOn(type: item.type, played: item.userData?.played ?? false, last: item.userData?.lastPlayedDate)
    }
}
