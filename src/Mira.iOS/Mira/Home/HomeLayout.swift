import SwiftUI

/// A library as Home offers it a row of its own (UserViews).
struct HomeLibrary: Codable, Sendable, Hashable {
    let id: String
    let name: String
    let collectionType: String?
}

/// « Accueil à ta main »: which rows Home shows, in which order, as Mira web (home-rows.js) and Windows and Mac
/// (HomeLayout in Core), with the cases of tests/fixtures/home.json. Kept as one line on this iPhone,
/// « continue,favorites,-latest,library:id »: the order, a « - » before a row put away. Rows not in it yet (a new
/// library) come after: the built-in rows shown, a library's own row put away.
enum HomeLayout {
    static let continueKey = "continue", latestKey = "latest", favoritesKey = "favorites", collectionsKey = "collections", libraryPrefix = "library:"
    /// The titles a row of Home shows (Your favorites, New in …): one more is asked, for « See all ».
    static let rowShown = 24

    struct Row: Sendable, Hashable, Identifiable {
        let key: String
        let title: String
        var shown: Bool
        /// The library of « New in … ».
        let library: String?
        var id: String { key }
    }

    /// The libraries that get a row of their own: films, series and mixed ones, not Jellyfin's collections.
    static func offered(_ library: HomeLibrary) -> Bool {
        [nil, "movies", "tvshows", "mixed"].contains(library.collectionType)
    }

    static func rows(_ saved: String, libraries: [HomeLibrary]) -> [Row] {
        let all = [
            Row(key: continueKey, title: String(localized: "Continue watching"), shown: true, library: nil),
            Row(key: latestKey, title: String(localized: "Recently added"), shown: true, library: nil),
            Row(key: favoritesKey, title: String(localized: "Your favorites"), shown: true, library: nil),
            Row(key: collectionsKey, title: "Collections", shown: true, library: nil),
        ] + libraries.filter(offered).map { Row(key: libraryPrefix + $0.id, title: String(localized: "New in \($0.name)"), shown: false, library: $0.id) }
        var rows: [Row] = []
        for part in saved.split(separator: ",").map({ $0.trimmingCharacters(in: .whitespaces) }) where !part.isEmpty {
            let hidden = part.hasPrefix("-"), key = hidden ? String(part.dropFirst()) : part
            // A library gone from Jellyfin, a row of a later version: left out, not kept as an empty place.
            guard var row = all.first(where: { $0.key == key }), !rows.contains(where: { $0.key == key }) else { continue }
            row.shown = !hidden
            rows.append(row)
        }
        rows += all.filter { row in !rows.contains { $0.key == row.key } }
        return rows
    }

    static func save(_ rows: [Row]) -> String { rows.map { ($0.shown ? "" : "-") + $0.key }.joined(separator: ",") }

    /// The row moved up (-1) or down (+1); as it was at either end.
    static func move(_ saved: String, libraries: [HomeLibrary], key: String, step: Int) -> String {
        var rows = rows(saved, libraries: libraries)
        guard let index = rows.firstIndex(where: { $0.key == key }) else { return save(rows) }
        let target = index + step.signum()
        guard rows.indices.contains(target) else { return save(rows) }
        rows.swapAt(index, target)
        return save(rows)
    }

    /// « See all » beside a row's title (point 16), as Core's HomeLayout.SeeAll: a row of `shown` titles asks one more,
    /// so that Jellyfin counts nothing; the link shows when that one came. Collections always has it, Continue watching
    /// and Recently added never. Cases: « seeAll » of tests/fixtures/home.json.
    static func seeAll(_ key: String, received: Int, shown: Int) -> Bool {
        switch key {
        case collectionsKey: true
        case continueKey, latestKey: false
        default: received > shown
        }
    }

    static func show(_ saved: String, libraries: [HomeLibrary], key: String, shown: Bool) -> String {
        save(rows(saved, libraries: libraries).map { row in
            var row = row
            if row.key == key { row.shown = shown }
            return row
        })
    }

    /// What a gesture made of the rows, `value`, with the saved libraries' rows it could not show: Jellyfin has given no
    /// library (it does not answer, or not yet), so theirs are kept as they were, after the others. Core's KeepUnread.
    static func keepUnread(_ value: String, saved: String, libraries: [HomeLibrary]) -> String {
        guard !libraries.contains(where: offered) else { return value }
        let kept = saved.split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { ($0.hasPrefix("-") ? String($0.dropFirst()) : $0).hasPrefix(libraryPrefix) }
        return ([value] + kept).filter { !$0.isEmpty }.joined(separator: ",")
    }
}

extension JellyfinClient {
    /// The account's libraries, every kind (Home keeps those HomeLayout offers).
    func homeLibraries() async throws -> [HomeLibrary] {
        let views: ItemList = try await get("UserViews", ["userId": userId])
        return (views.items ?? []).map { HomeLibrary(id: $0.id, name: $0.name ?? "", collectionType: $0.collectionType) }
    }
}

/// Settings → Home rows: their order, and which show, on this iPhone.
struct HomeRowsView: View {
    @Environment(AppModel.self) private var app
    @State private var libraries: [HomeLibrary] = []
    @State private var loaded = false

    var body: some View {
        let rows = HomeLayout.rows(app.preferences.homeRows, libraries: libraries)
        List {
            Section {
                ForEach(rows) { row in
                    Toggle(isOn: Binding(get: { row.shown }, set: { shown in
                        keep(HomeLayout.show(app.preferences.homeRows, libraries: libraries, key: row.key, shown: shown))
                    })) {
                        Text(verbatim: row.title).font(MiraFont.body).foregroundStyle(Palette.ink)
                    }
                    .accessibilityIdentifier("homeRows.\(row.key)")
                    .accessibilityActions {
                        Button("Move up") { keep(HomeLayout.move(app.preferences.homeRows, libraries: libraries, key: row.key, step: -1)) }
                        Button("Move down") { keep(HomeLayout.move(app.preferences.homeRows, libraries: libraries, key: row.key, step: 1)) }
                    }
                }
                .onMove { from, to in
                    var moved = rows
                    moved.move(fromOffsets: from, toOffset: to)
                    keep(HomeLayout.save(moved))
                }
            } footer: {
                if loaded {
                    Text("Drag a row to move it. A library’s row shows what was added to it lately.")
                } else {
                    Text("Reading your libraries…")
                }
            }
            .listRowBackground(Palette.surface)
        }
        .environment(\.editMode, .constant(.active))
        .font(MiraFont.body)
        .scrollContentBackground(.hidden)
        .foldsTabBar()
        .background(Palette.bg)
        .navigationTitle("Home rows")
        .navigationBarTitleDisplayMode(.inline)
        .task {
            if let client = app.client, let found = try? await client.homeLibraries() { libraries = found }
            loaded = true
        }
    }

    /// Until Jellyfin gives the libraries, their rows are not in the list: a row touched meanwhile keeps them.
    private func keep(_ rows: String) {
        app.preferences.homeRows = HomeLayout.keepUnread(rows, saved: app.preferences.homeRows, libraries: libraries)
    }
}
