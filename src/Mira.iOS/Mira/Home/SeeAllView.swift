import SwiftUI

/// « See all » of a row of Home (point 16 of the analysis of 2026-12-02), as on Windows and Mac: the row's title opens it.
struct SeeAllRoute: Hashable {
    /// The row's key (HomeLayout): favorites, collections or library:id.
    let key: String
    /// The row's title, the page's.
    let title: String
    /// The library of « New in … ».
    let library: String?
}

/// Every title of a row of Home, a page of 60 at a time as it scrolls, the grid of a studio's page: Your favorites (by
/// title, the collections made favourites among them), a library's titles (newest first), or every collection (by
/// name, their stacked cards).
struct SeeAllView: View {
    let route: SeeAllRoute
    @Environment(AppModel.self) private var app
    @State private var items: [Item] = []
    @State private var total: Int?
    @State private var loading = false
    /// On screen: a playback reads the grid again at once; under another page, when it shows again (`stale`).
    @State private var shown = false
    @State private var stale = false
    @State private var failure: Error?
    /// The next page failed: said under the grid with Try again (never asked again by itself).
    @State private var moreFailed = false
    @State private var width: CGFloat = 402
    @Namespace private var zoom

    private var collections: Bool { route.key == HomeLayout.collectionsKey }

    /// What the row asks, every title of it: the favourites by title as their row, a library's newest first, the
    /// collections by name.
    private var query: BrowseQuery {
        var query = BrowseQuery(types: collections ? "BoxSet" : route.key == HomeLayout.favoritesKey ? "Movie,Series,BoxSet" : "Movie,Series")
        query.sort = route.library == nil ? .title : .recent
        query.favorite = route.key == HomeLayout.favoritesKey
        query.library = route.library
        return query
    }

    var body: some View {
        ScrollView {
            titles
                .padding(.top, 8)
                .padding(.bottom, 40)
                .frame(maxWidth: 900)
                .frame(maxWidth: .infinity)
        }
        .scrollIndicators(.hidden)
        .foldsTabBar()
        .background(Palette.bg)
        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = min(900, $0) }
        .navigationTitle(Text(verbatim: route.title))
        .navigationBarTitleDisplayMode(.large)
        .refreshable { await load() }
        // SwiftUI runs it again at each appearance: the grid is read there the first time only, never cut back to its
        // first page when it shows again (audit I1-1).
        .task(id: route) { if items.isEmpty { await load() } }
        .onChange(of: app.way) { _, way in
            if way != nil, failure != nil { Task { await load() } }
        }
        // A title watched or marked from here: its poster says so at once on screen; under another page, in place when
        // it shows again, as far as it was scrolled.
        .onChange(of: app.playback) {
            if shown { Task { await refresh() } } else { stale = true }
        }
        .onAppear {
            shown = true
            if stale { stale = false; Task { await refresh() } }
        }
        .onDisappear { shown = false }
    }

    /// Posters three across at least, as in the libraries.
    private var columns: (count: Int, width: CGFloat) {
        let inner = width - 32
        let count = max(3, Int((inner + 12) / (140 + 12)))
        return (count, (inner - CGFloat(count - 1) * 12) / CGFloat(count))
    }

    @ViewBuilder private var titles: some View {
        let layout = columns
        if let client = app.client, !items.isEmpty {
            VStack(alignment: .leading, spacing: 12) {
                if let total {
                    (collections ? Text("\(total) collections") : Text("\(total) titles")).font(MiraFont.footnote).foregroundStyle(Palette.muted).padding(.horizontal, 16)
                }
                LazyVGrid(columns: Array(repeating: GridItem(.fixed(layout.width), spacing: 12, alignment: .top), count: layout.count), alignment: .leading, spacing: 18) {
                    ForEach(items) { item in
                        card(item, client: client, width: layout.width)
                            .onAppear { if GridPaging.asks(item.id, in: items) { Task { await more() } } }
                    }
                }
                .padding(.horizontal, 16)
                .accessibilityElement(children: .contain)
                .accessibilityIdentifier("seeAll.titles")
                if loading {
                    ProgressView().frame(maxWidth: .infinity).padding(.vertical, 20)
                } else if moreFailed {
                    // As Movies and Shows say it (LibraryView).
                    VStack(spacing: 10) {
                        Label("The next titles couldn’t be loaded", systemImage: "wifi.exclamationmark")
                            .font(MiraFont.callout)
                            .foregroundStyle(Palette.muted)
                            .multilineTextAlignment(.center)
                        Button {
                            Task {
                                await Way.shared.retry()
                                await more(again: true)
                            }
                        } label: { Text("Try again").font(MiraFont.headline).padding(.horizontal, 8) }
                            .buttonStyle(.glass)
                    }
                    .frame(maxWidth: .infinity)
                    .padding(.vertical, 20)
                    .accessibilityElement(children: .contain)
                }
            }
        } else if loading || (total == nil && failure == nil) {
            LoadingGrid(count: layout.count, width: layout.width, rows: 2).padding(.top, 8)
        } else if let failure {
            EmptyState(symbol: "wifi.exclamationmark", title: Text("Jellyfin isn’t answering"), text: Text(Messages.text(failure))) {
                Button {
                    Task {
                        await Way.shared.retry()
                        await load()
                    }
                } label: { Text("Try again").font(MiraFont.headline).padding(.horizontal, 8) }
                    .buttonStyle(.glass)
            }
            .frame(maxWidth: .infinity)
        } else {
            EmptyState(symbol: "film.stack", title: Text("No titles here"), text: Text("This row is empty now."))
                .frame(maxWidth: .infinity)
        }
    }

    /// A collection's stacked card opens its page; a film or a show its own.
    @ViewBuilder private func card(_ item: Item, client: JellyfinClient, width: CGFloat) -> some View {
        let source = "all-\(route.key)-\(item.id)"
        if item.type == "BoxSet" {
            NavigationLink(value: ShelfRoute(box: item, source: source)) {
                ShelfCard(item: item, client: client, width: width).matchedTransitionSource(id: source, in: zoom)
            }
            .buttonStyle(.plain)
        } else {
            NavigationLink(value: TitleRoute(item: item, source: source)) {
                PosterCard(item: item, client: client, width: width).matchedTransitionSource(id: source, in: zoom)
            }
            .buttonStyle(.plain)
            .titleMenu(item)
        }
    }

    // MARK: Loading

    private func load() async {
        guard let client = app.client else { return }
        loading = true
        defer { loading = false }
        do {
            let page = try await client.browse(query, start: 0)
            items = page.items ?? []
            total = page.totalRecordCount ?? items.count
            failure = nil
            moreFailed = false
        } catch JellyfinError.unauthorized {
        } catch is CancellationError {
        } catch {
            if items.isEmpty { failure = error }
        }
    }

    private func refresh() async {
        guard let client = app.client, !loading, !items.isEmpty else { return }
        guard let page = try? await client.browse(query, start: 0, limit: max(60, items.count)) else { return }
        items = page.items ?? []
        total = page.totalRecordCount ?? items.count
    }

    private func more(again: Bool = false) async {
        guard let client = app.client, !loading, moreFailed == again, let total, items.count < total else { return }
        loading = true
        defer { loading = false }
        do {
            let page = try await client.browse(query, start: items.count)
            let known = Set(items.map(\.id))
            items += (page.items ?? []).filter { !known.contains($0.id) }
            moreFailed = false
        } catch is CancellationError {
        } catch {
            moreFailed = true
        }
    }
}
