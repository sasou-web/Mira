import SwiftUI

/// Discover's page, pushed from the line at the top of Movies (DiscoverEntry).
struct DiscoverPageRoute: Hashable {}

/// « Get » of a film Discover shows: Downloads with it searched.
struct DiscoverGetRoute: Hashable {
    let query: String
}

/// The page as last made, kept an hour for this server and account (as Windows keeps it): coming back shows it at once.
@MainActor
enum DiscoverMemory {
    static var page: (key: String, page: DiscoverPage, at: Date)?
    static var mayDownload: [String: Bool] = [:]
    static func key(_ client: JellyfinClient) -> String { "\(client.server.absoluteString)|\(client.userId ?? "")" }
}

/// The line at the top of Movies that opens Discover, shown once the server's extension says it has it.
struct DiscoverEntry: View {
    var body: some View {
        NavigationLink(value: DiscoverPageRoute()) {
            HStack(spacing: 12) {
                Image(systemName: "safari")
                    .font(.title3)
                    .foregroundStyle(Palette.ink)
                    .frame(width: 40, height: 40)
                    .background(Palette.raised, in: .rect(cornerRadius: Radius.control, style: .continuous))
                    .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 2) {
                    Text(verbatim: Discovery.name).font(MiraFont.headline).foregroundStyle(Palette.ink)
                    Text(verbatim: Discovery.entryLine).font(MiraFont.footnote).foregroundStyle(Palette.muted).lineLimit(2)
                }
                Spacer(minLength: 0)
                Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(Palette.faint).accessibilityHidden(true)
            }
            .padding(12)
            .background(Palette.surface, in: .rect(cornerRadius: Radius.card, style: .continuous))
            .overlay { RoundedRectangle(cornerRadius: Radius.card, style: .continuous).strokeBorder(Palette.line) }
            .contentShape(.rect)
        }
        .buttonStyle(.plain)
        .padding(.horizontal, 16)
        .accessibilityIdentifier("discover.entry")
    }
}

/// « Discover » as the magazine of the week (maquette A « La une », 2026-12-10; DiscoverMagazine.swift): the week and
/// its tabs, this week's pick, the blocks of the tab chosen; a title opens its page. What TMDB says comes through the
/// server (Discover.swift).
struct DiscoverView: View {
    @Environment(AppModel.self) private var app
    @State private var page: DiscoverPage?
    @State private var chosen = DiscoverTab.kind(.all)
    @State private var problem: DiscoverProblem?
    @State private var loading = false
    @State private var mayDownload = false
    @State private var width: CGFloat = 402

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 28) {
                if tabs { DiscoverHead(line: line, tab: Binding(get: { tab }, set: { chosen = $0 }), list: app.lists.inDiscover) }
                if tab == .list, let client = app.client {
                    MyListView(client: client, width: width) { chosen = .kind(.anime) }
                } else if let page, let client = app.client {
                    if nothing(page) {
                        DiscoverState(words: Discovery.empty, retry: nil)
                    } else {
                        DiscoverMagazine(page: page, kind: kind, mayDownload: mayDownload, client: client, width: width)
                        DiscoverAttribution()
                    }
                } else if let problem {
                    DiscoverState(words: Discovery.words(problem), retry: { Task { await load(again: true) } })
                } else {
                    HStack(spacing: 10) {
                        ProgressView()
                        Text(verbatim: Discovery.words("Recherche de titres pour toi…", "Finding titles for you…")).foregroundStyle(Palette.muted)
                    }
                    .font(MiraFont.body)
                    .frame(maxWidth: .infinity)
                    .padding(.top, 120)
                    .accessibilityIdentifier("discover.loading")
                }
            }
            .padding(.top, 4)
            .padding(.bottom, 40)
        }
        .scrollIndicators(.hidden)
        .foldsTabBar()
        .background(Palette.bg)
        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = $0 }
        .navigationTitle(Text(verbatim: Discovery.name))
        .navigationBarTitleDisplayMode(.large)
        .toolbar {
            if let page, !nothing(page) {
                ToolbarItem(placement: .topBarTrailing) {
                    NavigationLink(value: DiscoverSurpriseRoute()) {
                        Label { Text(verbatim: Surprise.button) } icon: { Image(systemName: "dice") }
                            .labelStyle(.titleAndIcon)
                    }
                    .accessibilityIdentifier("discover.surprise")
                }
            }
        }
        .refreshable { if tab == .list { try? await app.lists.readPage(again: true) } else { await load(again: true) } }
        .task { await load(again: false) }
        // A way to Jellyfin found again: what failed is asked again.
        .onChange(of: app.way) { _, way in
            if way != nil, problem == .unreachable { Task { await load(again: true) } }
        }
    }

    /// The tab shown: « My list » only while a list is connected and shown here.
    private var tab: DiscoverTab { chosen == .list && !app.lists.inDiscover ? .kind(.all) : chosen }
    private var kind: DiscoverKind { if case let .kind(kind) = tab { kind } else { .all } }
    private func nothing(_ page: DiscoverPage) -> Bool { Magazine.issue(page, kind: .all, today: Discovery.today()).empty }
    /// The tabs come with the page; with a list connected, at once: it needs nothing from TMDB.
    private var tabs: Bool { app.lists.inDiscover || page.map { !nothing($0) } ?? false }
    private var line: String {
        if tab == .list { return app.lists.page.map { AnimeText.pageLine($0.page, now: Date()) } ?? "" }
        return page.map { Magazine.weekOf(Discovery.today()) + "  ·  " + Magazine.pickedFrom(films: $0.films, shows: $0.shows) } ?? ""
    }

    private func load(again: Bool) async {
        guard let client = app.client, !loading else { return }
        let key = DiscoverMemory.key(client)
        if !again, let kept = DiscoverMemory.page, kept.key == key, Date().timeIntervalSince(kept.at) < 3600 {
            page = kept.page
            await readRight(client, key: key, again: false)
            return
        }
        loading = true
        defer { loading = false }
        // « Try again » touched: the wheel, not the same words without a sign of anything (C4-13).
        let before = problem
        if page == nil { problem = nil }
        async let right: Void = readRight(client, key: key, again: true)
        do {
            let made = try await Discovery.load(client, today: Discovery.today())
            DiscoverMemory.page = (key, made, Date())
            page = made
            problem = nil
        } catch let failure as DiscoverProblem {
            if page == nil { problem = failure }
        } catch is CancellationError {
            if page == nil { problem = before }
        } catch {
            if page == nil { problem = .unreachable }
        }
        await right
    }

    /// Whether « Get » shows: as Jellyfin last said for this account. A reading that says nothing (the page left, the
    /// network) is not a no: what was known stays, and the next opening asks again.
    private func readRight(_ client: JellyfinClient, key: String, again: Bool) async {
        if let known = DiscoverMemory.mayDownload[key] {
            mayDownload = known
            if !again { return }
        }
        guard let allowed = await client.torLinkAllowed() else { return }
        DiscoverMemory.mayDownload[key] = allowed
        mayDownload = allowed
    }
}

/// A film opened from Discover: at the top with its length, genres, tagline and trailer, the rest of its row below.
struct DiscoverFilmView: View {
    let route: DiscoverRoute
    @Environment(AppModel.self) private var app
    @State private var detail: DiscoverDetail?
    @State private var width: CGFloat = 402

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 28) {
                if let client = app.client {
                    DiscoverHero(title: route.title, eyebrow: route.row?.title ?? Discovery.notOwned, detail: detail, film: true, row: route.row,
                                 mayDownload: DiscoverMemory.mayDownload[DiscoverMemory.key(client)] ?? false, client: client, width: width)
                    if let row = route.row {
                        let others = row.titles.filter { $0.key != route.title.key }
                        if !others.isEmpty { DiscoverRowView(row: row, titles: others, client: client) }
                    }
                    DiscoverAttribution()
                }
            }
            .padding(.bottom, 40)
        }
        .scrollIndicators(.hidden)
        .foldsTabBar()
        .ignoresSafeArea(edges: .top)
        .background(Palette.bg)
        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = $0 }
        .navigationTitle(Text(verbatim: route.title.name))
        .navigationBarTitleDisplayMode(.inline)
        .toolbarBackgroundVisibility(.hidden, for: .navigationBar)
        // The name stays the page's for the back button's menu, never shown over the picture.
        .toolbar { ToolbarItem(placement: .principal) { Color.clear.frame(width: 1, height: 1).accessibilityHidden(true) } }
        .task(id: route.title.key) {
            guard let client = app.client else { return }
            detail = try? await Discovery.detail(client, id: route.title.id, show: route.title.show)
        }
    }
}

/// The film at the top: its backdrop, why it is there, its name and facts, its summary, Get, More info or the trailer.
struct DiscoverHero: View {
    let title: DiscoverTitle
    let eyebrow: String
    let detail: DiscoverDetail?
    /// The film's own page (its tagline and trailer, no « More info »), or the top of Discover.
    let film: Bool
    let row: DiscoverRow?
    let mayDownload: Bool
    let client: JellyfinClient
    let width: CGFloat
    @Environment(\.displayScale) private var displayScale
    @Environment(\.openURL) private var openURL

    var body: some View {
        let today = Discovery.today()
        let coming = title.coming(today)
        VStack(alignment: .leading, spacing: 0) {
            RemoteImage(url: client.tmdbImage(title.backdrop, width: Discovery.size(width * displayScale)), label: title.backdrop == nil ? title.name : "",
                        width: width, authorization: client.authorization)
                .frame(width: width, height: width * 9 / 16)
                .overlay {
                    LinearGradient(stops: [.init(color: Palette.bg.opacity(0), location: 0.45), .init(color: Palette.bg, location: 1)], startPoint: .top, endPoint: .bottom)
                }
                .clipped()
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 10) {
                Text(verbatim: eyebrow.uppercased())
                    .font(MiraFont.footnote)
                    .foregroundStyle(Palette.muted)
                    .lineLimit(1)
                Text(verbatim: title.name)
                    .font(MiraFont.title)
                    .foregroundStyle(Palette.ink)
                    .lineLimit(3)
                    .accessibilityAddTraits(.isHeader)
                    .accessibilityIdentifier("discover.name")
                if film, let tagline = detail?.tagline {
                    Text(verbatim: tagline).font(MiraFont.callout).foregroundStyle(Palette.ink)
                }
                Text(verbatim: Discovery.facts(title, detail, today: today))
                    .font(MiraFont.footnote)
                    .foregroundStyle(Palette.muted)
                if let overview = detail?.title.overview ?? title.overview {
                    Text(verbatim: overview)
                        .font(MiraFont.body)
                        .foregroundStyle(Palette.ink.opacity(0.9))
                        .lineLimit(film ? nil : 3)
                        .fixedSize(horizontal: false, vertical: true)
                }
                actions(coming: coming).padding(.top, 6)
                if let note = note(coming: coming) {
                    Text(verbatim: note)
                        .font(MiraFont.footnote)
                        .foregroundStyle(Palette.muted)
                        .fixedSize(horizontal: false, vertical: true)
                        .accessibilityIdentifier("discover.note")
                }
            }
            .padding(.horizontal, 20)
            .padding(.top, -36)
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("discover.hero")
    }

    private func actions(coming: Bool) -> some View {
        HStack(spacing: 10) {
            if !coming, mayDownload {
                NavigationLink(value: DiscoverGetRoute(query: Discovery.query(title))) {
                    Label { Text(verbatim: Discovery.words("Obtenir", "Get")) } icon: { Image(systemName: "arrow.down") }
                        .font(MiraFont.headline)
                        .foregroundStyle(Palette.onAccent)
                        .frame(minHeight: 36)
                        .padding(.horizontal, 6)
                }
                .buttonStyle(.glassProminent)
                .accessibilityIdentifier("discover.get")
            }
            if !film {
                NavigationLink(value: DiscoverRoute(title: title, row: row)) {
                    Label { Text(verbatim: Discovery.words("Plus d’infos", "More info")) } icon: { Image(systemName: "info.circle") }
                        .font(MiraFont.headline)
                        .foregroundStyle(Palette.ink)
                        .frame(minHeight: 36)
                }
                .buttonStyle(.glass)
                .accessibilityIdentifier("discover.more")
            }
            if let link = Discovery.trailerLink(detail?.trailer) {
                Button { openURL(link) } label: {
                    Label { Text(verbatim: Discovery.words("Bande-annonce", "Trailer")) } icon: { Image(systemName: "play.fill") }
                        .font(MiraFont.headline)
                        .foregroundStyle(Palette.ink)
                        .frame(minHeight: 36)
                }
                .buttonStyle(.glass)
                .accessibilityHint(Text(verbatim: Discovery.words("S’ouvre sur YouTube, dans Safari", "Opens YouTube in Safari")))
                .accessibilityIdentifier("discover.trailer")
            }
        }
    }

    private func note(coming: Bool) -> String? {
        if coming { return Discovery.words("Pas encore sorti : « Obtenir » viendra avec sa sortie.", "Not out yet: “Get” comes once it’s released.") }
        if !mayDownload, film {
            return Discovery.words("Pour l’obtenir, demande à l’administrateur de Jellyfin de cocher « Peut télécharger » pour ton compte.",
                                   "To get it, ask your Jellyfin administrator to turn on “Can download” for your account.")
        }
        return nil
    }
}

/// A row: its title, why it is there, its posters.
struct DiscoverRowView: View {
    let row: DiscoverRow
    let titles: [DiscoverTitle]
    let client: JellyfinClient
    private let posterWidth: CGFloat = 124

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text(verbatim: row.title).font(MiraFont.section).foregroundStyle(Palette.ink).lineLimit(2).accessibilityAddTraits(.isHeader)
                if !row.why.isEmpty { Text(verbatim: row.why).font(MiraFont.footnote).foregroundStyle(Palette.muted) }
            }
            .padding(.horizontal, 20)
            ScrollView(.horizontal) {
                LazyHStack(alignment: .top, spacing: 12) {
                    ForEach(titles, id: \.key) { title in
                        NavigationLink(value: DiscoverRoute(title: title, row: row)) {
                            DiscoverCard(title: title, client: client, width: posterWidth)
                        }
                        .buttonStyle(.plain)
                        .accessibilityIdentifier("discover.card.\(title.id)")
                    }
                }
                .scrollTargetLayout()
            }
            .scrollIndicators(.hidden)
            .contentMargins(.horizontal, 20, for: .scrollContent)
            .scrollTargetBehavior(.viewAligned)
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("discover.row")
    }
}

/// A film of a row: its poster, its name, its year or when it comes out.
struct DiscoverCard: View {
    let title: DiscoverTitle
    let client: JellyfinClient
    let width: CGFloat
    /// The line under its name: its year (or when it comes out) unless said (« 2024 · ★ 8.3 » on « La une »).
    var line: String? = nil
    @Environment(\.displayScale) private var displayScale

    var body: some View {
        let line = self.line ?? Magazine.cardLine(title, today: Discovery.today())
        VStack(alignment: .leading, spacing: 8) {
            RemoteImage(url: client.tmdbImage(title.poster, width: Discovery.size(width * displayScale)), label: title.name, width: width, authorization: client.authorization)
                .frame(width: width, height: width * 3 / 2)
                .clipShape(.rect(cornerRadius: Radius.card, style: .continuous))
                .overlay { RoundedRectangle(cornerRadius: Radius.card, style: .continuous).strokeBorder(.white.opacity(0.06)) }
            VStack(alignment: .leading, spacing: 2) {
                Text(verbatim: title.name).font(MiraFont.subheadline).foregroundStyle(Palette.ink).lineLimit(2)
                if !line.isEmpty { Text(verbatim: line).font(MiraFont.footnote).foregroundStyle(Palette.muted).lineLimit(1) }
            }
        }
        .frame(width: width, alignment: .leading)
        .contentShape(.rect)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(verbatim: [title.name, line].filter { !$0.isEmpty }.joined(separator: ", ")))
        .accessibilityAddTraits(.isButton)
    }
}

/// Why the page shows nothing, and Try again when it may help.
struct DiscoverState: View {
    let words: (title: String, text: String)
    let retry: (() -> Void)?

    var body: some View {
        VStack(spacing: 10) {
            Image(systemName: "safari").font(.title).foregroundStyle(Palette.muted).accessibilityHidden(true)
            Text(verbatim: words.title).font(MiraFont.headline).foregroundStyle(Palette.ink).multilineTextAlignment(.center)
            Text(verbatim: words.text).font(MiraFont.footnote).foregroundStyle(Palette.muted).multilineTextAlignment(.center)
            if let retry {
                Button(action: retry) { Text(verbatim: Discovery.words("Réessayer", "Try again")).font(MiraFont.headline) }
                    .buttonStyle(.glass)
                    .padding(.top, 6)
                    .accessibilityIdentifier("discover.retry")
            }
        }
        .padding(.horizontal, 32)
        .padding(.top, 100)
        .frame(maxWidth: .infinity)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("discover.state")
    }
}

/// TMDB named, as its terms ask.
struct DiscoverAttribution: View {
    var body: some View {
        Text(verbatim: Discovery.attribution)
            .font(MiraFont.footnote)
            .foregroundStyle(Palette.faint)
            .padding(.horizontal, 20)
            .fixedSize(horizontal: false, vertical: true)
    }
}
