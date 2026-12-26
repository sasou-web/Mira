import SwiftUI

/// A collection and titles of it (Saga of Core): all of them as Jellyfin lists them, or those a title's page shows beside
/// it (CollectionShelf.rowOf).
struct Saga: Sendable, Hashable {
    let box: Item
    let items: [Item]
}

extension CollectionShelf {
    /// The collection row of a title's page, a film's or a series' (RowOf of Core, its cases in ShelfTests): the
    /// collection the library groups it under when known (`grouped`: no request), else the one Jellyfin names (`asked`),
    /// its other titles in the watch order this account chose on the collection's page (inOrder), the title itself left
    /// out. Nil without a collection, or when the title is its only one.
    static func rowOf(_ titleId: String, grouped: Shelf?, asked: Saga?, choices: [String: Choice]?) -> Saga? {
        guard let source = grouped.map({ (box: $0.box, titles: $0.titles) }) ?? asked.map({ (box: $0.box, titles: $0.items) }) else { return nil }
        let others = inOrder(source.titles, choices?[source.box.id]?.order).filter { $0.id.caseInsensitiveCompare(titleId) != .orderedSame }
        return others.isEmpty ? nil : Saga(box: source.box, items: others)
    }
}

/// A studio as Jellyfin names it on a title (Studios).
struct Studio: Codable, Sendable, Hashable {
    var name: String?
    var id: String?

    /// A studio's name as Jellyfin's Items takes it (« studios »), as Core's CatalogQuery.StudioName: it finds nothing by
    /// the number of a studio it has no page for yet, and makes that page when asked by name. « | » parts two names for it.
    static func asked(_ name: String?) -> String? {
        guard let name, !name.trimmingCharacters(in: .whitespaces).isEmpty, !name.contains("|") else { return nil }
        return name
    }
}

/// The rows under a title's page, in the order of Windows (MainWindow.Details.cs): its collection, more from its studio,
/// a film's bonus videos, more like it. Each one only with titles.
struct TitleRows: Equatable {
    var saga: Saga?
    var studio: (studio: Studio, items: [Item])?
    var extras: [Item] = []
    var similar: [Item] = []

    static func == (a: TitleRows, b: TitleRows) -> Bool {
        a.saga == b.saga && a.studio?.studio == b.studio?.studio && a.studio?.items == b.studio?.items && a.extras == b.extras && a.similar == b.similar
    }

    /// What the page shows of what Jellyfin answered, as Windows draws it: the studio's titles and the similar ones
    /// without the collection's, the similar ones without the title.
    static func shown(titleId: String, saga: Saga?, studio: (studio: Studio, items: [Item])?, extras: [Item], similar: [Item]) -> TitleRows {
        let inSaga = Set((saga?.items ?? []).map { $0.id.lowercased() })
        var shown = TitleRows(saga: saga, extras: extras)
        if let studio {
            let items = studio.items.filter { !inSaga.contains($0.id.lowercased()) }
            if !items.isEmpty { shown.studio = (studio: studio.studio, items: items) }
        }
        shown.similar = similar.filter { $0.id.caseInsensitiveCompare(titleId) != .orderedSame && !inSaga.contains($0.id.lowercased()) }
        return shown
    }
}

extension JellyfinClient {
    /// The collection a film or a series belongs to (its first Jellyfin collection, a saga or one made by hand), with all
    /// its titles, in no order (SagaAsync of Core); nil when it belongs to none, or when Jellyfin cannot say (404: older
    /// than 12.1).
    func saga(of id: String) async throws -> Saga? {
        let list: ItemList
        do {
            list = try await get("Items/\(id)/Collections", ["userId": userId, "limit": "1"])
        } catch JellyfinError.http(404) {
            return nil
        }
        guard let box = (list.items ?? []).first(where: { $0.type == "BoxSet" }) else { return nil }
        return Saga(box: box, items: try await collectionTitles(box.id))
    }

    /// « More like this »: 12 titles Jellyfin finds close to this one.
    func similar(_ id: String) async throws -> [Item] {
        try await get("Items/\(id)/Similar", [
            "userId": userId, "limit": "12", "fields": "ChildCount,RecursiveItemCount",
            "enableImageTypes": "Primary,Backdrop,Thumb,Logo", "imageTypeLimit": "1", "enableTotalRecordCount": "false",
        ], as: ItemList.self).items ?? []
    }

    /// « More from <studio> », as StudioTitlesAsync of Core: three of its studios at most, asked together, the first
    /// that has other titles (20 at most, newest first); nil when none has.
    func studioTitles(_ title: Item) async throws -> (studio: Studio, items: [Item])? {
        let studios = Array((title.studios ?? []).filter { !($0.id ?? "").isEmpty }.prefix(3))
        guard !studios.isEmpty else { return nil }
        var pages: [Int: [Item]] = [:]
        try await withThrowingTaskGroup(of: (Int, [Item]).self) { group in
            for (index, studio) in studios.enumerated() {
                group.addTask { (index, try await self.studioPage(studio)) }
            }
            for try await (index, items) in group { pages[index] = items }
        }
        for (index, studio) in studios.enumerated() {
            let items = (pages[index] ?? []).filter { $0.id.caseInsensitiveCompare(title.id) != .orderedSame }.prefix(20)
            if !items.isEmpty { return (studio, Array(items)) }
        }
        return nil
    }

    /// A studio's films and series, newest first (Core's CatalogQuery with the year sort), 21 at most.
    private func studioPage(_ studio: Studio) async throws -> [Item] {
        try await get("Items", [
            "userId": userId, "recursive": "true", "includeItemTypes": "Movie,Series", "studioIds": studio.id, "studios": Studio.asked(studio.name),
            "sortBy": "ProductionYear,SortName", "sortOrder": "Descending,Ascending", "collapseBoxSetItems": "false",
            "startIndex": "0", "limit": "21", "fields": "ChildCount,RecursiveItemCount",
            "enableImageTypes": "Primary,Backdrop,Thumb,Logo", "imageTypeLimit": "1", "enableTotalRecordCount": "false",
        ], as: ItemList.self).items ?? []
    }
}

/// The rows under a title's page: posters that scroll sideways (CardRow), a film's bonus videos as tiles; the
/// collection's name opens its page.
struct TitleRowsView: View {
    let rows: TitleRows
    let title: Item
    let width: CGFloat
    @Environment(AppModel.self) private var app

    var body: some View {
        if let client = app.client {
            VStack(alignment: .leading, spacing: 30) {
                if let saga = rows.saga {
                    CardRow(title: saga.box.name ?? "", items: saga.items, inset: 20,
                            link: ShelfRoute(box: saga.box, source: "row-saga-\(saga.box.id)")) { poster($0, client) }
                        .accessibilityElement(children: .contain)
                        .accessibilityIdentifier("title.row.collection")
                }
                if let studio = rows.studio {
                    CardRow(title: String(localized: "More from \(studio.studio.name ?? "")"), items: studio.items, inset: 20) { poster($0, client) }
                        .accessibilityElement(children: .contain)
                        .accessibilityIdentifier("title.row.studio")
                }
                if !rows.extras.isEmpty {
                    VStack(alignment: .leading, spacing: 12) {
                        Text(verbatim: SeriesExtras.name())
                            .font(MiraFont.section)
                            .foregroundStyle(Palette.ink)
                            .padding(.horizontal, 20)
                            .accessibilityAddTraits(.isHeader)
                        ScrollView(.horizontal) {
                            LazyHStack(alignment: .top, spacing: 12) {
                                ForEach(rows.extras) { extra in ExtraTile(extra: extra, show: title.name).frame(width: 200) }
                            }
                            .scrollTargetLayout()
                        }
                        .scrollIndicators(.hidden)
                        .contentMargins(.horizontal, 20, for: .scrollContent)
                        .scrollTargetBehavior(.viewAligned)
                    }
                    .accessibilityElement(children: .contain)
                    .accessibilityIdentifier("title.row.extras")
                }
                if !rows.similar.isEmpty {
                    CardRow(title: String(localized: "More like this"), items: rows.similar, inset: 20) { poster($0, client) }
                        .accessibilityElement(children: .contain)
                        .accessibilityIdentifier("title.row.similar")
                }
            }
        }
    }

    /// Mira web's --poster-w, as Home's rows.
    private var posterWidth: CGFloat { min(156, max(104, width * 0.29)) }

    private func poster(_ item: Item, _ client: JellyfinClient) -> some View {
        NavigationLink(value: TitleRoute(item: item, source: "row-\(item.id)")) {
            PosterCard(item: item, client: client, width: posterWidth)
        }
        .buttonStyle(.plain)
        .titleMenu(item)
    }
}
