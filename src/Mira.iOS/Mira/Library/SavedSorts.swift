import Foundation

/// The sort chosen on Movies and on Shows, kept from one launch to the next (point 17), as Core's SavedSorts on Windows
/// and Mac: one line on this iPhone (« Movie=title,Series=year », Preferences.sorts); the default sort never written,
/// a sort unknown or no longer offered read as the default. Only the sort: a filter kept would hide titles without
/// saying why. Cases: tests/fixtures/sorts.json.
enum SavedSorts {
    static let defaultSort = "recent"
    static let known = ["recent", "title", "year", "rating", "played", "runtime"]

    /// The page a sort is kept for: « Movie », « Series », « library » or « library:id »; nil for a page that keeps none.
    /// A library chosen on Movies or Shows is a filter of that page: its sort stays the page's.
    static func page(_ view: String, library: String?) -> String? {
        switch view {
        case "Movie", "Series": view
        case "library": library.flatMap { $0.isEmpty ? nil : "library:\($0)" } ?? "library"
        default: nil
        }
    }

    /// The sort kept for `page`, for a list of `types`; the default when none, or one unknown or not offered there.
    static func of(_ saved: String, page: String?, types: String) -> String {
        guard let page, let sort = read(saved).first(where: { $0.key == page })?.value, known.contains(sort),
              BrowseQuery.offered(BrowseQuery.Sort(rawValue: sort) ?? .recent, types: types) else { return defaultSort }
        return sort
    }

    /// The line with `sort` kept for `page`: the default (or a sort unknown) takes the page out.
    static func with(_ saved: String, page: String?, sort: String) -> String {
        var sorts = read(saved)
        guard let page, !page.contains(","), !page.contains("=") else { return write(sorts) }
        if sort == defaultSort || !known.contains(sort) {
            sorts.removeAll { $0.key == page }
        } else if let at = sorts.firstIndex(where: { $0.key == page }) {
            sorts[at].value = sort
        } else {
            sorts.append((page, sort))
        }
        return write(sorts)
    }

    private static func read(_ saved: String) -> [(key: String, value: String)] {
        var sorts: [(key: String, value: String)] = []
        for part in saved.split(separator: ",") {
            let text = part.trimmingCharacters(in: .whitespaces)
            guard let at = text.firstIndex(of: "="), at != text.startIndex, text.index(after: at) != text.endIndex else { continue }
            let key = text[..<at].trimmingCharacters(in: .whitespaces), value = text[text.index(after: at)...].trimmingCharacters(in: .whitespaces)
            if let known = sorts.firstIndex(where: { $0.key == key }) { sorts[known].value = value } else { sorts.append((key, value)) }
        }
        return sorts
    }

    private static func write(_ sorts: [(key: String, value: String)]) -> String { sorts.map { "\($0.key)=\($0.value)" }.joined(separator: ",") }
}

extension SavedSorts {
    /// The page's key: Movies and Shows.
    static func page(_ kind: LibraryView.Kind) -> String { kind == .movies ? "Movie" : "Series" }
}
