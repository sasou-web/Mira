import SwiftUI

/// Search, as on Mira web, Windows and Mac: the actors and directors of that name, movies and shows by their name as you
/// type, then episodes by theirs; the last searches of this account stay on this iPhone to search again with a touch.
struct SearchView: View {
    @Environment(AppModel.self) private var app
    @State private var text = ""
    @State private var titles: [Item] = []
    /// How many movies and shows Jellyfin found: more than shown, « Show more » asks for the next ones.
    @State private var titlesTotal = 0
    @State private var episodes: [Item] = []
    @State private var people: [Item] = []
    /// Collections of that name, sagas and those made by hand, each opening its page.
    @State private var collections: [Item] = []
    @State private var studios: [Item] = []
    @State private var searched: String?
    @State private var searching = false
    @State private var failure: Error?
    /// « Show more » failed: said under the titles with Try again.
    @State private var moreFailed = false
    @State private var recent: [String] = []
    @State private var width: CGFloat = 402
    /// On screen: a mark or a progress that changes is read again at once; otherwise the page searches again as it shows.
    @State private var shown = false
    /// The field, ready to type in as Search opens (as iOS's own Search tab).
    @FocusState private var typing: Bool
    @Namespace private var zoom

    private var term: String { text.trimmingCharacters(in: .whitespacesAndNewlines) }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 24) {
                if term.isEmpty {
                    recentSearches
                } else if let client = app.client {
                    results(client)
                }
            }
            .padding(.top, 8)
            .padding(.bottom, 40)
        }
        .scrollIndicators(.hidden)
        .foldsTabBar()
        .scrollDismissesKeyboard(.immediately)
        .background(Palette.bg)
        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = $0 }
        .navigationTitle("Search")
        .searchable(text: $text, placement: .navigationBarDrawer(displayMode: .always), prompt: Text("Movies, shows, episodes, people"))
        .searchFocused($typing)
        .onSubmit(of: .search) { remember(term) }
        .task(id: term) {
            guard !term.isEmpty else {
                titles = []
                episodes = []
                people = []
                collections = []
                studios = []
                searched = nil
                failure = nil
                return
            }
            try? await Task.sleep(for: .milliseconds(300))
            guard !Task.isCancelled else { return }
            await search(term)
        }
        // A way to Jellyfin found again: a search that failed is asked again.
        .onChange(of: app.way) { _, way in
            if way != nil, failure != nil, !term.isEmpty { Task { await search(term) } }
        }
        // « Mark as watched », a favorite, a title played: the results say it at once, as Movies and Shows do.
        .onChange(of: app.playback) {
            if shown { Task { await refresh() } }
        }
        .onDisappear { shown = false }
        .onAppear {
            shown = true
            recent = RecentSearches.load(app.session?.userId)
            // A moment after the page is in place: the field takes no focus before.
            if term.isEmpty { Task { try? await Task.sleep(for: .milliseconds(350)); typing = true } }
        }
        .navigationDestination(for: TitleRoute.self) { route in
            TitleView(route: route).navigationTransition(.zoom(sourceID: route.source, in: zoom))
        }
        .navigationDestination(for: PersonRoute.self) { route in PersonView(route: route) }
        .navigationDestination(for: StudioRoute.self) { route in StudioView(route: route) }
        .navigationDestination(for: ShelfRoute.self) { route in
            ShelfView(route: route).navigationTransition(.zoom(sourceID: route.source, in: zoom))
        }
    }

    // MARK: Before typing

    @ViewBuilder private var recentSearches: some View {
        if recent.isEmpty {
            EmptyState(symbol: "magnifyingglass", title: Text("Search your library"), text: Text("Find a movie, a show or an episode by its name, or an actor."))
        } else {
            VStack(alignment: .leading, spacing: 4) {
                HStack {
                    Text("Recent searches").font(MiraFont.section).foregroundStyle(Palette.ink).accessibilityAddTraits(.isHeader)
                    Spacer()
                    Button("Clear") {
                        RecentSearches.clear(app.session?.userId)
                        recent = []
                    }
                    .font(MiraFont.callout)
                    .foregroundStyle(Palette.muted)
                }
                .padding(.bottom, 6)
                ForEach(recent, id: \.self) { entry in
                    Button {
                        text = entry
                    } label: {
                        HStack(spacing: 12) {
                            Image(systemName: "clock.arrow.circlepath").foregroundStyle(Palette.muted).accessibilityHidden(true)
                            Text(verbatim: entry).font(MiraFont.body).foregroundStyle(Palette.ink).lineLimit(1)
                            Spacer()
                        }
                        .padding(.vertical, 10)
                        .contentShape(.rect)
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, 16)
        }
    }

    // MARK: Results

    /// Posters three across at least, as in the libraries.
    private var poster: (count: Int, width: CGFloat) {
        let inner = width - 32
        let count = max(3, Int((inner + 12) / (140 + 12)))
        return (count, (inner - CGFloat(count - 1) * 12) / CGFloat(count))
    }

    /// No result on screen.
    private var nothing: Bool { titles.isEmpty && episodes.isEmpty && people.isEmpty && collections.isEmpty && studios.isEmpty }

    @ViewBuilder private func results(_ client: JellyfinClient) -> some View {
        if nothing {
            if searching || searched != term {
                LoadingGrid(count: poster.count, width: poster.width, rows: 2).padding(.top, 8)
            } else if let failure {
                PageFailure(error: failure) { await search(term) }
            } else {
                EmptyState(symbol: "magnifyingglass", title: Text("Nothing found for “\(term)”"), text: Text("Check the spelling, or try another word of the title."))
            }
        } else {
            // While the next letters are asked, the last results stay, dimmed, rather than a wheel at every letter.
            VStack(alignment: .leading, spacing: 24) { found(client) }
                .opacity(searched == term ? 1 : 0.45)
                .animation(.easeOut(duration: 0.15), value: searched == term)
        }
    }

    @ViewBuilder private func found(_ client: JellyfinClient) -> some View {
        Group {
            if !people.isEmpty {
                VStack(alignment: .leading, spacing: 12) {
                    Text("People").font(MiraFont.section).foregroundStyle(Palette.ink).accessibilityAddTraits(.isHeader)
                        .padding(.horizontal, 16)
                    ScrollView(.horizontal) {
                        LazyHStack(alignment: .top, spacing: 8) {
                            ForEach(people) { person in
                                let credit = Credits.Credit(id: person.id, name: person.name ?? "", imageTag: person.imageTags?["Primary"], role: nil)
                                NavigationLink(value: PersonRoute(id: credit.id, name: credit.name, imageTag: credit.imageTag)) {
                                    PersonCard(credit: credit)
                                }
                                .buttonStyle(.plain)
                                .simultaneousGesture(TapGesture().onEnded { remember(term) })
                            }
                        }
                        .scrollTargetLayout()
                    }
                    .scrollIndicators(.hidden)
                    .contentMargins(.horizontal, 16, for: .scrollContent)
                    .scrollTargetBehavior(.viewAligned)
                    .accessibilityElement(children: .contain)
                    .accessibilityIdentifier("search.people")
                }
            }
            if !titles.isEmpty {
                let layout = poster
                VStack(alignment: .leading, spacing: 12) {
                    HStack(alignment: .firstTextBaseline) {
                        Text("Movies and shows").font(MiraFont.section).foregroundStyle(Palette.ink).accessibilityAddTraits(.isHeader)
                        Spacer()
                        Text(verbatim: titlesTotal.formatted()).font(MiraFont.footnote).foregroundStyle(Palette.muted)
                            .accessibilityLabel(Text("\(titlesTotal) results"))
                    }
                    .padding(.horizontal, 16)
                    LazyVGrid(columns: Array(repeating: GridItem(.fixed(layout.width), spacing: 12, alignment: .top), count: layout.count), alignment: .leading, spacing: 18) {
                        ForEach(titles) { item in
                            NavigationLink(value: TitleRoute(item: item, source: "search-\(item.id)")) {
                                PosterCard(item: item, client: client, width: layout.width)
                                    .matchedTransitionSource(id: "search-\(item.id)", in: zoom)
                            }
                            .buttonStyle(.plain)
                            .titleMenu(item)
                            .simultaneousGesture(TapGesture().onEnded { remember(term) })
                        }
                    }
                    .padding(.horizontal, 16)
                    .accessibilityIdentifier("search.titles")
                    if titles.count < titlesTotal, moreFailed {
                        MoreFailure(id: "search") { await more() }
                    } else if titles.count < titlesTotal {
                        Button {
                            Task { await more() }
                        } label: {
                            Text("Show more").font(MiraFont.callout).padding(.horizontal, 8)
                        }
                        .buttonStyle(.glass)
                        .disabled(searching)
                        .frame(maxWidth: .infinity)
                    }
                }
            }
            if !collections.isEmpty {
                VStack(alignment: .leading, spacing: 12) {
                    Text("Collections").font(MiraFont.section).foregroundStyle(Palette.ink).accessibilityAddTraits(.isHeader)
                        .padding(.horizontal, 16)
                    ScrollView(.horizontal) {
                        LazyHStack(alignment: .top, spacing: 12) {
                            ForEach(collections) { box in
                                NavigationLink(value: ShelfRoute(box: box, source: "search-\(box.id)")) {
                                    ShelfCard(item: box, client: client, width: poster.width)
                                        .matchedTransitionSource(id: "search-\(box.id)", in: zoom)
                                }
                                .buttonStyle(.plain)
                                .simultaneousGesture(TapGesture().onEnded { remember(term) })
                            }
                        }
                        .scrollTargetLayout()
                    }
                    .scrollIndicators(.hidden)
                    .contentMargins(.horizontal, 16, for: .scrollContent)
                    .scrollTargetBehavior(.viewAligned)
                    .accessibilityElement(children: .contain)
                    .accessibilityIdentifier("search.collections")
                }
            }
            if !studios.isEmpty {
                VStack(alignment: .leading, spacing: 12) {
                    Text("Studios").font(MiraFont.section).foregroundStyle(Palette.ink).accessibilityAddTraits(.isHeader)
                        .padding(.horizontal, 16)
                    ScrollView(.horizontal) {
                        LazyHStack(spacing: 8) {
                            ForEach(studios) { studio in
                                NavigationLink(value: StudioRoute(id: studio.id, name: studio.name ?? "")) {
                                    Label(studio.name ?? "", systemImage: "building.2")
                                        .font(MiraFont.callout)
                                        .foregroundStyle(Palette.ink)
                                        .lineLimit(1)
                                        .padding(.horizontal, 14)
                                        .frame(minHeight: 44)
                                        .glassEffect(.regular.interactive(), in: .capsule)
                                }
                                .buttonStyle(.plain)
                                .simultaneousGesture(TapGesture().onEnded { remember(term) })
                            }
                        }
                        .scrollTargetLayout()
                    }
                    .scrollIndicators(.hidden)
                    .contentMargins(.horizontal, 16, for: .scrollContent)
                    .accessibilityElement(children: .contain)
                    .accessibilityIdentifier("search.studios")
                }
            }
            if !episodes.isEmpty {
                VStack(alignment: .leading, spacing: 12) {
                    Text("Episodes").font(MiraFont.section).foregroundStyle(Palette.ink).accessibilityAddTraits(.isHeader)
                        .padding(.horizontal, 16)
                    ScrollView(.horizontal) {
                        LazyHStack(alignment: .top, spacing: 12) {
                            ForEach(episodes) { item in
                                NavigationLink(value: TitleRoute(item: item, source: "search-\(item.id)")) {
                                    WideCard(item: item, client: client, width: 240)
                                        .matchedTransitionSource(id: "search-\(item.id)", in: zoom)
                                }
                                .buttonStyle(.plain)
                                .simultaneousGesture(TapGesture().onEnded { remember(term) })
                            }
                        }
                        .scrollTargetLayout()
                    }
                    .scrollIndicators(.hidden)
                    .contentMargins(.horizontal, 16, for: .scrollContent)
                    .scrollTargetBehavior(.viewAligned)
                }
            }
        }
    }

    // MARK: Asking Jellyfin

    private func search(_ asked: String) async {
        guard let client = app.client else { return }
        searching = true
        defer { searching = false }
        var query = BrowseQuery(types: "Movie,Series")
        query.sort = .title
        query.search = asked
        // The same words again (back from a title): as many titles as « Show more » brought.
        let limit = searched == asked ? max(48, titles.count) : 48
        do {
            async let found = client.browse(query, start: 0, limit: limit)
            async let parts = client.searchEpisodes(asked)
            // People are a bonus: a Jellyfin that refuses them still finds the titles. Two letters at least, as on
            // Windows and Mac.
            async let named = Self.people(asked, client)
            // Collections too, a bonus as people are.
            async let boxes = Self.collections(asked, client)
            // And studios, as on Windows and Mac (StudiosAsync): two letters at least, a bonus too.
            async let makers = Self.studios(asked, client)
            let (page, list) = try await (found, parts)
            let persons = await named
            let sets = await boxes
            let houses = await makers
            guard asked == term else { return }
            titles = page.items ?? []
            titlesTotal = page.totalRecordCount ?? titles.count
            episodes = list
            people = persons.filter { !($0.name ?? "").isEmpty }
            collections = sets
            studios = houses.filter { !($0.name ?? "").isEmpty }
            failure = nil
            moreFailed = false
            searched = asked
        } catch JellyfinError.unauthorized {
        } catch is CancellationError {
        } catch {
            guard asked == term else { return }
            // What the same words found stays, as Movies and Shows keep their grid.
            if searched == asked, !nothing { return }
            titles = []
            episodes = []
            people = []
            collections = []
            studios = []
            failure = error
            searched = asked
        }
    }

    /// The results read again in place, as many as shown: their marks and progress change, none moves or leaves. Jellyfin
    /// silent, or other letters typed meanwhile: they stay as they are.
    private func refresh() async {
        let asked = term
        guard let client = app.client, !asked.isEmpty, searched == asked, failure == nil else { return }
        var query = BrowseQuery(types: "Movie,Series")
        query.sort = .title
        query.search = asked
        let shown = max(48, titles.count)
        async let found = try? client.browse(query, start: 0, limit: shown)
        async let parts = try? client.searchEpisodes(asked)
        async let boxes = Self.collections(asked, client)
        let (page, list, sets) = await (found, parts, boxes)
        guard asked == term, searched == asked else { return }
        titles = titles.renewed(by: page?.items ?? [])
        episodes = episodes.renewed(by: list ?? [])
        collections = collections.renewed(by: sets)
    }

    /// The actors and directors of that name; none rather than an error.
    private static func people(_ asked: String, _ client: JellyfinClient) async -> [Item] {
        guard asked.count >= 2 else { return [] }
        return (try? await client.persons(asked)) ?? []
    }

    /// The collections of that name; none rather than an error.
    private static func collections(_ asked: String, _ client: JellyfinClient) async -> [Item] {
        (try? await client.searchCollections(asked)) ?? []
    }

    /// The studios of that name; none rather than an error.
    private static func studios(_ asked: String, _ client: JellyfinClient) async -> [Item] {
        guard asked.count >= 2 else { return [] }
        return (try? await client.studios(asked)) ?? []
    }

    private func more() async {
        guard let client = app.client, !searching else { return }
        let asked = term
        var query = BrowseQuery(types: "Movie,Series")
        query.sort = .title
        query.search = asked
        searching = true
        defer { searching = false }
        do {
            let page = try await client.browse(query, start: titles.count, limit: 48)
            guard asked == term else { return }
            let known = Set(titles.map(\.id))
            titles += (page.items ?? []).filter { !known.contains($0.id) }
            moreFailed = false
        } catch is CancellationError {
        } catch {
            if asked == term { moreFailed = true }
        }
    }

    private func remember(_ entry: String) {
        guard !entry.isEmpty else { return }
        recent = RecentSearches.add(entry, for: app.session?.userId)
    }
}

/// The last eight searches of an account, on this iPhone only, newest first.
enum RecentSearches {
    private static func key(_ userId: String?) -> String { "mira.search.recent.\(userId ?? "")" }

    static func load(_ userId: String?) -> [String] { UserDefaults.standard.stringArray(forKey: key(userId)) ?? [] }

    static func add(_ entry: String, for userId: String?) -> [String] {
        var list = load(userId).filter { $0.caseInsensitiveCompare(entry) != .orderedSame }
        list.insert(entry, at: 0)
        list = Array(list.prefix(8))
        UserDefaults.standard.set(list, forKey: key(userId))
        return list
    }

    static func clear(_ userId: String?) { UserDefaults.standard.removeObject(forKey: key(userId)) }
}
