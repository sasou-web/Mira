import SwiftUI
import UIKit

/// A title opened from a card: the item, and the card it came from (its picture zooms into the title page).
struct TitleRoute: Hashable {
    let item: Item
    let source: String
}

/// Home, as on Mira web, Windows and Mac: the banner, then Continue watching, Recently added and Your favorites.
struct HomeView: View {
    @Environment(AppModel.self) private var app
    @Environment(\.scenePhase) private var scenePhase
    @Environment(\.displayScale) private var displayScale
    @State private var model = HomeModel()
    @State private var size = CGSize(width: 402, height: 874)
    /// On screen: Continue watching follows a title stopped at once; otherwise once Home shows again.
    @State private var shown = false
    @State private var stale = false
    /// Home first asked (its `.task`, which SwiftUI runs again at each appearance).
    @State private var started = false
    /// No way to Jellyfin found while Home was first asked for: asked again as soon as one is.
    @State private var lostAtStart = false
    /// Built-in Tailscale's sheet, offered when it is what Jellyfin can't be reached without.
    @State private var tailscale = false
    /// A title's page opened from the long press of a Continue watching card (whose touch plays it).
    @State private var opened: TitleRoute?
    @Namespace private var zoom

    var body: some View {
        let content = model.content
        let hidden = app.preferences.hidden
        let banner = content?.banner(hidden: hidden) ?? []
        // Home runs under the status bar (the banner's picture reaches the top edge); a header without a banner, and
        // everything scrolled up, keeps clear of it, and a shade under the clock keeps the clock readable.
        let top = statusBar
        ScrollView {
            VStack(alignment: .leading, spacing: 30) {
                if let content, let client = app.client {
                    if banner.isEmpty {
                        Text("Home")
                            .font(MiraFont.largeTitle)
                            .foregroundStyle(Palette.ink)
                            .padding(.horizontal, 16)
                            .padding(.top, top + 12)
                            .accessibilityAddTraits(.isHeader)
                    } else {
                        BannerView(entries: banner, client: client, size: size, zoom: zoom)
                    }
                    if let error = failure {
                        AwayLine(error: error, tailscale: offersTailscale ? { tailscale = true } : nil) { Task { await retry() } }
                        // What plays without Jellyfin, first.
                        KeptShelf()
                    }
                    HomeGroup()
                    rows(content, client)
                    if content.isEmpty(hidden: hidden) {
                        EmptyState(symbol: "film.stack", title: Text("Your library is empty"), text: Text("Movies and shows you add to Jellyfin will show up here."))
                    }
                } else if let error = failure {
                    Text("Home")
                        .font(MiraFont.largeTitle)
                        .foregroundStyle(Palette.ink)
                        .padding(.horizontal, 16)
                        .padding(.top, top + 12)
                    EmptyState(symbol: Messages.symbol(error), title: Text(verbatim: Messages.title(error)), text: Text(Messages.text(error))) {
                        VStack(spacing: 12) {
                            Button {
                                Task { await retry() }
                            } label: {
                                Text("Try again").font(MiraFont.headline).padding(.horizontal, 8)
                            }
                            .buttonStyle(.glass)
                            if offersTailscale {
                                Button {
                                    tailscale = true
                                } label: {
                                    Label("Built-in Tailscale", systemImage: "point.3.connected.trianglepath.dotted").font(MiraFont.callout).padding(.horizontal, 8)
                                }
                                .buttonStyle(.glass)
                                .accessibilityIdentifier("home.tailscale")
                            }
                        }
                    }
                    KeptShelf()
                } else {
                    LoadingHome(size: size)
                }
            }
            .padding(.bottom, 40)
        }
        .scrollIndicators(.hidden)
        .foldsTabBar()
        .ignoresSafeArea(edges: .top)
        .overlay(alignment: .top) {
            LinearGradient(colors: [Palette.bg.opacity(0.85), Palette.bg.opacity(0)], startPoint: .top, endPoint: .bottom)
                .frame(height: top + 12)
                .ignoresSafeArea(edges: .top)
                .allowsHitTesting(false)
                .accessibilityHidden(true)
        }
        .background(Palette.bg)
        .onGeometryChange(for: CGSize.self) { $0.size } action: { size = $0 }
        .refreshable { await load() }
        .toolbarVisibility(.hidden, for: .navigationBar)
        .navigationTitle("Home")
        .navigationDestination(for: TitleRoute.self) { route in
            TitleView(route: route)
                .navigationTransition(.zoom(sourceID: route.source, in: zoom))
        }
        .navigationDestination(for: ShelfRoute.self) { route in
            ShelfView(route: route).navigationTransition(.zoom(sourceID: route.source, in: zoom))
        }
        .navigationDestination(for: SeeAllRoute.self) { route in SeeAllView(route: route) }
        .navigationDestination(item: $opened) { route in
            TitleView(route: route)
                .navigationTransition(.zoom(sourceID: route.source, in: zoom))
        }
        // SwiftUI runs it again at each appearance (back from a page, the tab shown again): Home is read there the first
        // time only, then by onAppear when something changed (audit I1-2: every return asked Jellyfin for all of Home,
        // twice after a title played).
        .task {
            guard !started else { return }
            started = true
            if let userId = app.session?.userId { await model.start(userId: userId) }
            app.opening.report(model.content == nil ? .waiting : .kept)
            await load()
        }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active, model.isStale { Task { await load() } }
        }
        // A title stopped or the next episode started: Continue watching moves.
        .onChange(of: app.playback) {
            if shown { Task { await load() } } else { stale = true }
        }
        // Home's rows changed in Settings: a library's row shown is asked.
        .onChange(of: app.preferences.homeRows) { stale = true }
        .onAppear {
            shown = true
            // Back on Home: read again when a title played meanwhile, Home failed, it is a minute old, or its first reading
            // never ended (its task stops with the page: another tab opened meanwhile, Home stayed grey). The first time,
            // the task above reads it.
            if stale || failed || started && model.isStale {
                stale = false
                Task { await load() }
            }
        }
        .onDisappear { shown = false }
        // A way to Jellyfin found again (back home, Built-in Tailscale connected): what failed is asked again.
        .onChange(of: app.way) { _, way in
            guard way != nil else { return }
            let lost = lostAtStart
            lostAtStart = false
            switch model.state {
            case .failed: Task { await load() }
            case .loading where lost: Task { await load() }
            default: break
            }
        }
        .onChange(of: app.wayHint) { _, hint in
            if hint != nil, model.state == .loading, app.way == nil { lostAtStart = true }
        }
        .sheet(isPresented: $tailscale) { TailscaleSheet() }
        .accessibilityIdentifier("home")
    }

    /// Jellyfin can't be reached without Built-in Tailscale, or it waits for a sign-in or an approval.
    private var offersTailscale: Bool {
        switch app.wayHint {
        case .tailscaleOff, .signedOut, .expired, .approval: true
        default: false
        }
    }

    /// Home's last reading failed.
    private var failed: Bool {
        if case .failed = model.state { return true }
        return false
    }

    /// Why Home can't be asked for: Jellyfin's failure, or no way to it found (said at once: the first request may wait
    /// a while before it fails).
    private var failure: JellyfinError? {
        if case let .failed(error) = model.state { return error }
        if model.state == .loading, app.way == nil, app.wayHint != nil { return .unreachable }
        return nil
    }

    /// « Try again »: the way looked for again, then Home.
    private func retry() async {
        await Way.shared.retry()
        await load()
    }

    /// Home failed on the way to Jellyfin, and a way may still come (OpeningPlan.mayComeBack).
    private func mayComeBack(_ error: JellyfinError) -> Bool {
        OpeningPlan.mayComeBack(error, way: app.way?.kind, hint: app.wayHint, builtIn: app.tailnet.enabled)
    }

    /// The status bar's height (0 when hidden, in landscape), read again whenever Home's size changes.
    private var statusBar: CGFloat {
        _ = size
        let scene = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first
        return scene?.keyWindow?.safeAreaInsets.top ?? 0
    }

    private func load() async {
        guard let client = app.client else { return }
        // Replaced by a later load, or cancelled: that one says what came.
        guard await model.load(client, rows: app.preferences.homeRows, hidden: app.preferences.hidden) else { return }
        guard app.opening.waitsForHome else {
            await app.together.refresh()
            return
        }
        // Mira opening: Home is shown once drawn, the group open on Jellyfin and the pictures at the top of the screen
        // in memory (OpeningPlan), never a screen that fills in under the eyes.
        switch model.state {
        case .loaded:
            app.opening.report(.answered(.now))
            let together = app.together, pictures = topPictures(client)
            await withTaskGroup(of: Void.self) { group in
                group.addTask { await together.refresh() }
                for picture in pictures { group.addTask { _ = await ImagePipeline.shared.image(picture.url, pixels: picture.pixels) } }
            }
            app.opening.report(.ready)
        case let .failed(error):
            // Away from home with no way found yet, for a reason that may last a moment only (Tailscale's network still
            // coming in, its app's VPN starting): the opening goes on while the way looks again (Way), Home loads once
            // one is found (app.way) or says why at the opening's limit (OpeningPlan.unsure).
            if mayComeBack(error) {
                // Asked again shortly, until a way comes (app.way) or the opening's limit.
                Task { await loadAgainWhileOpening() }
            } else {
                app.opening.report(.failed)
            }
            await app.together.refresh()
        case .loading:
            // Ended without an answer: another load answers.
            break
        }
    }

    /// Home failed while Mira opens, and Jellyfin may still answer: asked again after a moment, the opening on meanwhile.
    private func loadAgainWhileOpening() async {
        try? await Task.sleep(for: .seconds(OpeningPlan.again))
        guard app.opening.waitsForHome, case .failed = model.state else { return }
        await load()
    }

    /// The pictures of Home's first screen, at the addresses and sizes its views ask for them: the banner's first slide
    /// and its logo, the first cards of the first row.
    private func topPictures(_ client: JellyfinClient) -> [(url: URL, pixels: CGFloat)] {
        guard let content = model.content else { return [] }
        var pictures: [(url: URL, pixels: CGFloat)] = []
        func add(_ art: Artwork?, width: CGFloat) {
            if let art { pictures.append((client.imageURL(art, width: width, scale: displayScale), width * displayScale)) }
        }
        if let first = content.banner(hidden: app.preferences.hidden).first {
            if let picture = BannerView.picture(first, client: client, size: size, scale: displayScale) {
                pictures.append((picture.url, picture.width * displayScale))
            }
            add(Artwork.of(first.item, .logo), width: LogoImage.width)
        }
        if let first = shownRows(content).first {
            if first.row.key == HomeLayout.continueKey {
                for item in first.items.prefix(2) { add(Artwork.of(item, .wide), width: wideWidth) }
            } else {
                for item in first.items.prefix(3) { add(Artwork.of(item, .poster), width: posterWidth) }
            }
        }
        return pictures
    }

    /// A row of Home and its titles.
    private struct ShownRow: Identifiable {
        let row: HomeLayout.Row
        let items: [Item]
        /// « See all » beside its title: the row does not show everything (HomeLayout.seeAll).
        let seeAll: SeeAllRoute?
        var id: String { row.id }
    }

    /// Home's rows in the order and choice of Settings (HomeLayout), with their titles; an empty row is left out.
    private func shownRows(_ content: HomeContent) -> [ShownRow] {
        let hidden = app.preferences.hidden
        return HomeLayout.rows(app.preferences.homeRows, libraries: content.libraries)
            .filter(\.shown)
            .compactMap { row -> ShownRow? in
                let items: [Item] = switch row.key {
                case HomeLayout.continueKey: content.continueWatching(hidden: hidden)
                case HomeLayout.latestKey: content.latest
                case HomeLayout.favoritesKey: content.favorites
                case HomeLayout.collectionsKey: content.collections ?? []
                default: row.library.flatMap { content.libraryRows[$0] } ?? []
                }
                guard !items.isEmpty else { return nil }
                // A row asks one title more than it shows: there, its title opens them all.
                let cut = row.key == HomeLayout.continueKey ? items : Array(items.prefix(HomeLayout.rowShown))
                let all = HomeLayout.seeAll(row.key, received: items.count, shown: HomeLayout.rowShown) ? SeeAllRoute(key: row.key, title: row.title, library: row.library) : nil
                return ShownRow(row: row, items: cut, seeAll: all)
            }
    }

    /// Home's rows in the order and choice of Settings (HomeLayout); an empty row is left out.
    @ViewBuilder private func rows(_ content: HomeContent, _ client: JellyfinClient) -> some View {
        ForEach(shownRows(content)) { shown in
            let row = shown.row
            if row.key == HomeLayout.continueKey {
                // A touch resumes it, as a click does on Windows and Mac; its page is in the long press.
                CardRow(title: row.title, items: shown.items) { item in
                    let page = Self.page(of: item)
                    Button {
                        app.start(item)
                    } label: {
                        WideCard(item: item, client: client, width: wideWidth)
                            .matchedTransitionSource(id: "continue-\(item.id)", in: zoom)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(Text("Resume \(WideCard.title(item))"))
                    .accessibilityValue(Text(verbatim: WideCard.detail(item)))
                    .accessibilityIdentifier("home.continue")
                    .accessibilityAction(named: Text(item.isEpisode ? "View show" : "View details")) { opened = page }
                    .accessibilityAction(named: Text("Play from the beginning")) { app.start(item, fromStart: true) }
                    .titleMenu(item, inContinueWatching: true) { opened = page }
                }
            } else {
                CardRow(title: row.title, items: shown.items, seeAll: shown.seeAll) { item in
                    if item.type == "BoxSet" {
                        // A collection made a favourite: its stacked card, opening its page.
                        NavigationLink(value: ShelfRoute(box: item, source: "\(row.key)-\(item.id)")) {
                            ShelfCard(item: item, client: client, width: posterWidth)
                                .matchedTransitionSource(id: "\(row.key)-\(item.id)", in: zoom)
                        }
                        .buttonStyle(.plain)
                    } else {
                        NavigationLink(value: TitleRoute(item: item, source: "\(row.key)-\(item.id)")) {
                            PosterCard(item: item, client: client, width: posterWidth)
                                .matchedTransitionSource(id: "\(row.key)-\(item.id)", in: zoom)
                        }
                        .buttonStyle(.plain)
                        .titleMenu(item)
                    }
                }
            }
        }
    }

    /// The page a Continue watching card leads to: a film's own, an episode's series (its card zooms into it).
    static func page(of item: Item) -> TitleRoute {
        let source = "continue-\(item.id)"
        if item.isEpisode, let id = item.seriesId, let name = item.seriesName {
            return TitleRoute(item: TitleView.series(of: item, id: id, name: name), source: source)
        }
        return TitleRoute(item: item, source: source)
    }

    /// Mira web's sizes: --wide-w (clamp(244px, 74vw, 360px)) and --poster-w (clamp(104px, 29vw, 156px)).
    private var wideWidth: CGFloat { min(360, max(244, size.width * 0.74)) }
    private var posterWidth: CGFloat { min(156, max(104, size.width * 0.29)) }
}

/// A row of cards that scrolls sideways, stopping on a card. `inset`: the page's margin; `link`: the page its title
/// opens (a collection's, from a title's page); `seeAll`: every title of a row of Home, its title with a chevron as the
/// section headers of iOS.
struct CardRow<Card: View>: View {
    let title: String
    let items: [Item]
    var inset: CGFloat = 16
    var link: ShelfRoute? = nil
    var seeAll: SeeAllRoute? = nil
    @ViewBuilder let card: (Item) -> Card

    private var heading: some View {
        HStack(spacing: 6) {
            Text(verbatim: title).lineLimit(1)
            Image(systemName: "chevron.right").font(.subheadline.weight(.bold)).foregroundStyle(Palette.muted).accessibilityHidden(true)
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Group {
                if let link {
                    NavigationLink(value: link) { heading }
                        .buttonStyle(.plain)
                        .accessibilityHint(Text("Opens the collection"))
                } else if let seeAll {
                    NavigationLink(value: seeAll) { heading }
                        .buttonStyle(.plain)
                        .accessibilityHint(Text("See all"))
                        .accessibilityIdentifier("home.seeAll.\(seeAll.key)")
                } else {
                    Text(verbatim: title)
                }
            }
            .font(MiraFont.section)
            .foregroundStyle(Palette.ink)
            .padding(.horizontal, inset)
            .accessibilityAddTraits(.isHeader)
            ScrollView(.horizontal) {
                LazyHStack(alignment: .top, spacing: 12) {
                    ForEach(items) { item in card(item) }
                }
                .scrollTargetLayout()
            }
            .scrollIndicators(.hidden)
            .contentMargins(.horizontal, inset, for: .scrollContent)
            .scrollTargetBehavior(.viewAligned)
        }
    }
}

/// A card of Continue watching: the 16:9 picture with how far it was watched, the title, the episode or time left.
struct WideCard: View {
    let item: Item
    let client: JellyfinClient
    let width: CGFloat
    @Environment(\.displayScale) private var displayScale

    /// The card's title: a film's name, an episode's series.
    static func title(_ item: Item) -> String { item.isEpisode ? (item.seriesName ?? item.name ?? "") : (item.name ?? "") }

    /// The line under it: an episode's number and name, a film's time left.
    static func detail(_ item: Item) -> String {
        item.isEpisode ? [ItemText.episodeCode(item), item.name ?? ""].filter { !$0.isEmpty }.joined(separator: " · ")
            : (ItemText.remaining(item) ?? ItemText.meta(item))
    }

    var body: some View {
        let art = Artwork.of(item, .wide)
        let title = Self.title(item)
        let detail = Self.detail(item)
        VStack(alignment: .leading, spacing: 8) {
            RemoteImage(url: art.map { client.imageURL($0, width: width, scale: displayScale) }, blurHash: art?.blurHash, label: title, width: width)
                .frame(width: width, height: width * 9 / 16)
                .overlay(alignment: .bottom) {
                    let progress = ItemText.progress(item)
                    if progress > 0 { ProgressLine(value: progress).padding(10) }
                }
                .clipShape(.rect(cornerRadius: Radius.card, style: .continuous))
                .overlay { RoundedRectangle(cornerRadius: Radius.card, style: .continuous).strokeBorder(.white.opacity(0.06)) }
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(MiraFont.headline).foregroundStyle(Palette.ink).lineLimit(1)
                Text(detail).font(MiraFont.footnote).foregroundStyle(Palette.muted).lineLimit(1)
            }
        }
        .frame(width: width, alignment: .leading)
        .contentShape(.rect)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(verbatim: [title, detail].filter { !$0.isEmpty }.joined(separator: ", ")))
        .accessibilityAddTraits(.isButton)
    }
}

/// A 2:3 poster, its title and its year under it; a mark when it was watched.
struct PosterCard: View {
    let item: Item
    let client: JellyfinClient
    let width: CGFloat
    @Environment(\.displayScale) private var displayScale

    var body: some View {
        let art = Artwork.of(item, .poster)
        let name = item.name ?? ""
        VStack(alignment: .leading, spacing: 8) {
            RemoteImage(url: art.map { client.imageURL($0, width: width, scale: displayScale) }, blurHash: art?.blurHash, label: name, width: width)
                .frame(width: width, height: width * 3 / 2)
                .overlay(alignment: .topTrailing) {
                    if item.userData?.played == true {
                        BoxedSymbol(name: "checkmark", side: 24, square: true)
                            .font(.caption.weight(.bold))
                            .foregroundStyle(Palette.onAccent)
                            .background(Palette.accent, in: .circle)
                            .padding(7)
                            .accessibilityHidden(true)
                    } else if let count = item.episodesToWatchBadge {
                        // A series under way: how many episodes are left, so that new ones show from the library (Windows).
                        Text(verbatim: count)
                            .font(MiraFont.extraBold(12.5, .caption))
                            .foregroundStyle(Palette.onAccent)
                            .padding(.horizontal, 7)
                            .frame(minWidth: 24, minHeight: 24)
                            .background(Palette.accent, in: .capsule)
                            .padding(7)
                            .accessibilityHidden(true)
                    }
                }
                .overlay(alignment: .bottom) {
                    let progress = ItemText.progress(item)
                    if progress > 0 { ProgressLine(value: progress).padding(8) }
                }
                .clipShape(.rect(cornerRadius: Radius.card, style: .continuous))
                .overlay { RoundedRectangle(cornerRadius: Radius.card, style: .continuous).strokeBorder(.white.opacity(0.06)) }
            VStack(alignment: .leading, spacing: 2) {
                Text(name).font(MiraFont.subheadline).foregroundStyle(Palette.ink).lineLimit(2)
                if let year = item.productionYear {
                    Text(verbatim: String(year)).font(MiraFont.footnote).foregroundStyle(Palette.muted)
                }
            }
        }
        .frame(width: width, alignment: .leading)
        .contentShape(.rect)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(verbatim: [name, item.productionYear.map(String.init) ?? ""].filter { !$0.isEmpty }.joined(separator: ", ")))
        .accessibilityValue(item.userData?.played == true ? Text("Watched")
            : item.episodesToWatch.map { Text("\($0) episodes to watch") } ?? Text(verbatim: ""))
        .accessibilityAddTraits(.isButton)
    }
}

/// How far a title was watched: a thin light bar on a dark track.
struct ProgressLine: View {
    let value: Double
    /// Over a picture; on the page itself, the lighter one.
    var track = Palette.progressTrack
    var body: some View {
        Capsule()
            .fill(track)
            .frame(height: 4)
            .overlay(alignment: .leading) {
                GeometryReader { geometry in
                    Capsule().fill(Palette.accent).frame(width: max(4, geometry.size.width * value))
                }
            }
            .accessibilityHidden(true)
    }
}

/// The banner, as Windows draws it (MainWindow.Carousel.cs), on a phone: the title's logo, its facts in pills, two
/// lines of its summary, Watch or Resume in white (its facts, heart and bars tinted by the picture), More info and Favorite; under it a bar per title that
/// fills while one is shown, every 6.5 s the next. Swiped sideways too, the text fading in with its slide.
struct BannerView: View {
    let entries: [BannerEntry]
    let client: JellyfinClient
    let size: CGSize
    let zoom: Namespace.ID
    @Environment(AppModel.self) private var app
    @Environment(\.displayScale) private var displayScale
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.accessibilityVoiceOverEnabled) private var voiceOver
    @Environment(\.scenePhase) private var scenePhase
    @State private var current: String?
    /// On screen (not under a title's page): only then does the banner turn by itself.
    @State private var shown = false
    /// Not scrolled past: two thirds of it gone up, it holds still (HeroPaused of Windows).
    @State private var visible = true
    /// A finger on it: it waits for the swipe to end.
    @State private var touching = false
    @State private var clock = BannerClock()
    /// The tint of each slide, from its picture (ArtworkAccent).
    @State private var tints: [String: ArtworkAccent.Tint] = [:]
    /// Favorites changed here, shown at once while Jellyfin is told, until Home is read again.
    @State private var favorites: [String: Bool] = [:]
    @State private var touched = 0

    /// How long a title stays before the next (Windows: 6.5 s).
    nonisolated static let period: TimeInterval = 6.5

    /// The banner's height on a screen of `size`.
    nonisolated static func height(_ size: CGSize) -> CGFloat { min(size.width * 1.3, max(440, size.height * 0.64)) }

    /// A slide's picture: the address asked, the width (points) it is made at, its blurred placeholder.
    struct Picture: Equatable {
        let url: URL
        let width: CGFloat
        let blurHash: String?
    }

    /// The picture of `entry` on a screen of `size` (BannerPicture), as the slide, the preloading and Mira's opening ask it.
    static func picture(_ entry: BannerEntry, client: JellyfinClient, size: CGSize, scale: CGFloat) -> Picture? {
        let slide = CGSize(width: size.width, height: height(size))
        guard let choice = BannerPicture.choose(entry, slide: slide, scale: scale) else { return nil }
        let width = BannerPicture.askedWidth(choice, slide: slide, scale: scale)
        return Picture(url: client.imageURL(choice.art, width: width, scale: scale), width: width, blurHash: choice.art.blurHash)
    }

    private var currentId: String { current ?? entries.first?.id ?? "" }
    /// Turns by itself: never with Reduce Motion or VoiceOver (a bar per title is then only where you are).
    private var animated: Bool { !reduceMotion && !voiceOver && !Self.still && entries.count > 1 }
    /// Never turns by itself in the UI tests that audit Home (`-mira-banner-still`): a banner that turns during Apple's
    /// audit takes away the element an issue is about, and a text clipped on purpose can no longer be told from a fault.
    private static let still = ProcessInfo.processInfo.arguments.contains("-mira-banner-still")
    private var turns: Bool { animated && shown && visible && !touching && scenePhase == .active }

    var body: some View {
        let height = Self.height(size)
        ScrollView(.horizontal) {
            LazyHStack(spacing: 0) {
                ForEach(entries) { entry in
                    slide(entry, height: height)
                        .containerRelativeFrame(.horizontal)
                        .id(entry.id)
                }
            }
            .scrollTargetLayout()
        }
        .scrollIndicators(.hidden)
        .scrollTargetBehavior(.paging)
        .scrollPosition(id: $current)
        .scrollClipDisabled()
        .onScrollPhaseChange { _, phase in touching = phase == .tracking || phase == .interacting || phase == .decelerating }
        .frame(height: height)
        .overlay(alignment: .bottom) {
            if entries.count > 1 { bars }
        }
        .onScrollVisibilityChange(threshold: 0.35) { visible = $0 }
        .accessibilityElement(children: .contain)
        .accessibilityLabel(Text("Featured"))
        .onAppear { shown = true }
        .onDisappear { shown = false }
        // Home read again: each heart says what Jellyfin keeps (changed on a title's page, or elsewhere).
        .onChange(of: entries) { favorites = [:] }
        .sensoryFeedback(.selection, trigger: touched)
        // The next one when the bar is full, its pictures fetched meanwhile: turned to, a slide never shows its blurred
        // placeholder (a slow way to Jellyfin only makes the banner turn later). Paused, the bar keeps where it was.
        .task(id: "\(currentId)|\(turns)") {
            let id = currentId
            guard turns, let index = entries.firstIndex(where: { $0.id == id }) else {
                clock.pause(at: .now)
                return
            }
            clock.run(id, at: .now)
            let next = entries[(index + 1) % entries.count]
            let turn = Date.now.addingTimeInterval(max(0, Self.period - clock.elapsed(at: .now)))
            await preload(next)
            let wait = turn.timeIntervalSinceNow
            if wait > 0 { try? await Task.sleep(for: .seconds(wait)) }
            guard !Task.isCancelled else { return }
            withAnimation(.smooth(duration: 0.7)) { current = next.id }
        }
    }

    /// A bar per title, as on Windows: the ones before full, the one shown filling, the ones after empty; a touch on
    /// one shows its title.
    private var bars: some View {
        let active = entries.firstIndex { $0.id == currentId } ?? 0
        let tint = (tints[currentId] ?? ArtworkAccent.neutral).color
        return TimelineView(.animation(minimumInterval: 1.0 / 30, paused: !turns)) { context in
            HStack(spacing: 0) {
                ForEach(Array(entries.enumerated()), id: \.element.id) { index, entry in
                    let fill = !animated ? (index == active ? 1 : 0)
                        : index < active ? 1 : index == active ? clock.progress(of: entry.id, at: context.date, period: Self.period) : 0
                    Button {
                        withMotion(reduceMotion, .smooth(duration: 0.5)) { current = entry.id }
                    } label: {
                        ZStack(alignment: .leading) {
                            Capsule().fill(.white.opacity(0.26))
                            Capsule().fill(tint).frame(width: 28 * fill)
                        }
                        .frame(width: 28, height: 4)
                        // 44 pt for the finger, laid out at 30 so the bars keep their place under the banner.
                        .frame(width: 44, height: 44)
                        .contentShape(.rect)
                        .padding(.vertical, -7)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(Text("Featured: \(entry.item.name ?? "")"))
                    .accessibilityAddTraits(index == active ? .isSelected : [])
                }
            }
        }
        .animation(.easeOut(duration: 0.65), value: tints[currentId])
        .padding(.bottom, 2)
    }

    /// A slide's picture, its logo and its tint in memory, at the addresses and sizes its views ask for them.
    private func preload(_ entry: BannerEntry) async {
        if let picture = Self.picture(entry, client: client, size: size, scale: displayScale),
           let tint = await ImagePipeline.shared.tint(picture.url, pixels: picture.width * displayScale) {
            tints[entry.id] = tint
        }
        if let logo = Artwork.of(entry.item, .logo) {
            _ = await ImagePipeline.shared.image(client.imageURL(logo, width: LogoImage.width, scale: displayScale), pixels: LogoImage.width * displayScale)
        }
    }

    private func slide(_ entry: BannerEntry, height: CGFloat) -> some View {
        let item = entry.item
        let logo = Artwork.of(item, .logo)
        let width = size.width
        let picture = Self.picture(entry, client: client, size: size, scale: displayScale)
        let tint = (tints[entry.id] ?? ArtworkAccent.neutral).color
        let rise: CGFloat = reduceMotion ? 0 : 10
        let facts = BannerText.facts(entry)
        let overview = BannerText.overview(entry)
        return ZStack(alignment: .bottomLeading) {
            RemoteImage(url: picture?.url, blurHash: picture?.blurHash, width: picture?.width ?? width)
                .frame(width: width * BannerPicture.parallax, height: height)
                // Swiped sideways, the picture moves a little slower than its slide (it is wider than the slide, so
                // no edge ever shows).
                .scrollTransition(axis: .horizontal) { content, phase in
                    content.offset(x: phase.value * -width * 0.2)
                }
                .frame(width: width, height: height)
                .overlay {
                    LinearGradient(stops: [
                        .init(color: .black.opacity(0.3), location: 0),
                        .init(color: .clear, location: 0.14),
                        .init(color: .clear, location: 0.34),
                        .init(color: Palette.bg.opacity(0.72), location: 0.62),
                        .init(color: Palette.bg.opacity(0.94), location: 0.86),
                        .init(color: Palette.bg, location: 1),
                    ], startPoint: .top, endPoint: .bottom)
                    .allowsHitTesting(false)
                }
                // Home pulled down to refresh: the picture fills what opens above it.
                .stretchesWhenPulled(height: height)
                .matchedTransitionSource(id: "banner-\(item.id)", in: zoom)
                .task(id: picture?.url) {
                    guard let picture, let found = await ImagePipeline.shared.tint(picture.url, pixels: picture.width * displayScale) else { return }
                    tints[entry.id] = found
                }
            VStack(alignment: .leading, spacing: 12) {
                if let logo {
                    LogoImage(url: client.imageURL(logo, width: LogoImage.width, scale: displayScale), name: item.name ?? "")
                        .frame(maxWidth: min(280, width * 0.68), maxHeight: 84, alignment: .bottomLeading)
                } else {
                    Text(item.name ?? "").font(MiraFont.extraBold(34, .largeTitle)).foregroundStyle(Palette.ink).lineLimit(2)
                        .shadow(color: .black.opacity(0.5), radius: 8)
                }
                if !facts.isEmpty {
                    FactPills(spacing: 6) {
                        ForEach(facts, id: \.self) { fact in
                            Text(fact)
                                .font(MiraFont.semibold(12, .caption))
                                .foregroundStyle(tint)
                                .lineLimit(1)
                                .padding(.horizontal, 9)
                                .padding(.vertical, 5)
                                .background(Color(hex: 0x555555).opacity(0.24), in: .rect(cornerRadius: 8, style: .continuous))
                        }
                    }
                    .accessibilityElement(children: .combine)
                }
                if !overview.isEmpty {
                    Text(overview)
                        .font(MiraFont.footnote)
                        .foregroundStyle(Palette.muted)
                        .lineLimit(2)
                        .shadow(color: .black.opacity(0.6), radius: 6)
                        // Two lines at any size, on purpose: the banner keeps its height, the title's page has it whole.
                        .accessibilityIdentifier("banner.overview")
                }
                ChipRow {
                    if let play = entry.play {
                        Button {
                            app.start(play)
                        } label: {
                            Label {
                                Text(BannerText.playLabel(play)).font(MiraFont.headline).lineLimit(1)
                            } icon: {
                                Image(systemName: "play.fill")
                            }
                            .foregroundStyle(Palette.onAccent)
                            .padding(.horizontal, 8)
                        }
                        .buttonStyle(.glassProminent)
                        .tint(Palette.accent)
                        .accessibilityIdentifier("banner.play")
                    }
                    HStack(spacing: 10) {
                        NavigationLink(value: TitleRoute(item: item, source: "banner-\(item.id)")) {
                            if entry.play == nil {
                                Label("More info", systemImage: "info.circle").font(MiraFont.headline).padding(.horizontal, 6)
                            } else {
                                BoxedSymbol(name: "info", side: 22, square: true).font(.headline)
                                    .accessibilityLabel(Text("More info about \(item.name ?? "")"))
                            }
                        }
                        .buttonStyle(.glass)
                        .accessibilityIdentifier("banner.info")
                        favorite(item)
                    }
                }
                .padding(.top, 2)
            }
            .animation(.easeOut(duration: 0.65), value: tints[entry.id])
            .padding(.horizontal, 20)
            .padding(.bottom, entries.count > 1 ? 36 : 18)
            // The text comes in with its slide, as on Windows where it rises in after the picture.
            .scrollTransition(axis: .horizontal) { content, phase in
                content
                    .opacity(phase.isIdentity ? 1 : max(0, 1 - abs(phase.value) * 1.6))
                    .offset(y: abs(phase.value) * rise)
            }
        }
        .frame(width: width, height: height)
        // Cut at the sides and the bottom only: pulled down, the picture grows above the slide.
        .mask(alignment: .bottom) { Rectangle().frame(width: width, height: height + 2000) }
    }

    /// Favorite, as Windows has it beside More info: the film's or the series', changed at once.
    private func favorite(_ item: Item) -> some View {
        let on = favorites[item.id] ?? (item.userData?.isFavorite == true)
        return Button {
            favorites[item.id] = !on
            touched += 1
            Task {
                // Refused: back to what Jellyfin keeps (the heart stayed full under the alert before, audit I1-7).
                let done = await app.set(item, favorite: !on)
                if !done { favorites[item.id] = nil }
            }
        } label: {
            BoxedSymbol(name: on ? "heart.fill" : "heart", side: 22, square: true)
                .font(.headline)
                .contentTransition(.symbolEffect(.replace))
        }
        .buttonStyle(.glass)
        .accessibilityLabel(Text(on ? "Remove from favorites" : "Add to favorites"))
        .accessibilityIdentifier("banner.favorite")
    }
}

/// The clock of the banner's slide on screen: what it counted for which slide, and since when it counts (nil: held
/// still). Another slide starts again from 0; held still and let go, the same one goes on where it was.
struct BannerClock: Equatable {
    var slide: String?
    var counted: TimeInterval = 0
    var since: Date?

    mutating func run(_ slide: String, at now: Date) {
        if self.slide != slide { self = BannerClock(slide: slide, counted: 0, since: now) } else if since == nil { since = now }
    }

    mutating func pause(at now: Date) {
        guard let since else { return }
        counted += now.timeIntervalSince(since)
        self.since = nil
    }

    func elapsed(at now: Date) -> TimeInterval { counted + (since.map { now.timeIntervalSince($0) } ?? 0) }

    /// How full the bar of `slide` is, 0 to 1.
    func progress(of slide: String, at now: Date, period: TimeInterval) -> Double {
        slide == self.slide ? min(1, max(0, elapsed(at: now) / period)) : 0
    }
}

/// Pills side by side, on as many lines as they need (the largest text sizes).
struct FactPills: Layout {
    var spacing: CGFloat = 6

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let rows = arrange(proposal.width ?? .infinity, subviews)
        let width = rows.map(\.width).max() ?? 0
        let height = rows.map(\.height).reduce(0, +) + spacing * CGFloat(max(0, rows.count - 1))
        return CGSize(width: width, height: height)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var y = bounds.minY
        for row in arrange(bounds.width, subviews) {
            var x = bounds.minX
            for index in row.items {
                let size = subviews[index].sizeThatFits(.unspecified)
                subviews[index].place(at: CGPoint(x: x, y: y), proposal: ProposedViewSize(size))
                x += size.width + spacing
            }
            y += row.height + spacing
        }
    }

    private struct Row { var items: [Int] = []; var width: CGFloat = 0; var height: CGFloat = 0 }

    private func arrange(_ limit: CGFloat, _ subviews: Subviews) -> [Row] {
        var rows: [Row] = [Row()]
        for index in subviews.indices {
            let size = subviews[index].sizeThatFits(.unspecified)
            let added = rows[rows.count - 1].items.isEmpty ? size.width : rows[rows.count - 1].width + spacing + size.width
            if added > limit, !rows[rows.count - 1].items.isEmpty {
                rows.append(Row(items: [index], width: size.width, height: size.height))
            } else {
                rows[rows.count - 1].items.append(index)
                rows[rows.count - 1].width = added
                rows[rows.count - 1].height = max(rows[rows.count - 1].height, size.height)
            }
        }
        return rows.filter { !$0.items.isEmpty }
    }
}

/// A title's logo, drawn whole; its name while it loads or when it does not.
struct LogoImage: View {
    /// The width logos are asked at (points).
    static let width: CGFloat = 300

    let url: URL
    let name: String
    @State private var image: UIImage?
    @State private var missed = MissedPicture()
    @Environment(AppModel.self) private var app: AppModel?
    @Environment(\.displayScale) private var displayScale

    var body: some View {
        // A logo already in memory (the banner fetches the next slide's) is drawn at once, never its name first.
        let image = ImagePipeline.memory.image(url) ?? self.image
        Group {
            if let image {
                Image(uiImage: image).resizable().scaledToFit().accessibilityLabel(Text(verbatim: name))
            } else {
                Text(verbatim: name).font(MiraFont.extraBold(34, .largeTitle)).foregroundStyle(Palette.ink).lineLimit(2)
            }
        }
        .onChange(of: app?.way) { _, way in
            if way != nil, missed.url != nil { missed.again() }
        }
        .task(id: missed.asked(url)) {
            if let cached = ImagePipeline.memory.image(url) { self.image = cached; return }
            let loaded = await ImagePipeline.shared.image(url, pixels: Self.width * displayScale)
            guard !Task.isCancelled else { return }
            if loaded == nil { missed.url = url }
            self.image = loaded
        }
    }
}

/// « Can't reach Jellyfin »: over a Home kept from before, with a way to ask again (and to Built-in Tailscale, when
/// it is what's missing).
struct AwayLine: View {
    let error: JellyfinError
    var tailscale: (() -> Void)?
    let retry: () -> Void
    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: "wifi.exclamationmark").foregroundStyle(Palette.warning).accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 8) {
                Text(Messages.text(error)).font(MiraFont.footnote).foregroundStyle(Palette.ink).fixedSize(horizontal: false, vertical: true)
                if let tailscale {
                    Button("Built-in Tailscale", action: tailscale).font(MiraFont.footnote).buttonStyle(.glass)
                        .accessibilityIdentifier("home.tailscale")
                }
            }
            Spacer(minLength: 0)
            Button("Retry", action: retry).font(MiraFont.footnote).buttonStyle(.glass)
        }
        .padding(14)
        .background(Palette.surface, in: .rect(cornerRadius: Radius.menu, style: .continuous))
        .padding(.horizontal, 16)
    }
}

/// An empty or failed screen: a symbol, what happened, what to do.
struct EmptyState<Actions: View>: View {
    let symbol: String
    let title: Text
    let text: Text
    @ViewBuilder var actions: () -> Actions

    var body: some View {
        VStack(spacing: 12) {
            Image(systemName: symbol).font(.system(size: 40, weight: .regular)).foregroundStyle(Palette.muted).padding(.bottom, 4)
                .accessibilityHidden(true)
            title.font(MiraFont.headline).foregroundStyle(Palette.ink).multilineTextAlignment(.center)
            text.font(MiraFont.subheadline).foregroundStyle(Palette.muted).multilineTextAlignment(.center)
            actions().padding(.top, 8)
        }
        .frame(maxWidth: 360)
        .padding(.vertical, 48)
        .padding(.horizontal, 24)
        .frame(maxWidth: .infinity)
    }
}

extension EmptyState where Actions == EmptyView {
    init(symbol: String, title: Text, text: Text) {
        self.init(symbol: symbol, title: title, text: text) { EmptyView() }
    }
}

/// Home's shape while it loads for the first time: the banner and two rows, in grey.
struct LoadingHome: View {
    let size: CGSize
    var body: some View {
        VStack(alignment: .leading, spacing: 30) {
            Rectangle().fill(Palette.surface).frame(height: BannerView.height(size) * 0.6)
            ForEach(0..<2, id: \.self) { row in
                VStack(alignment: .leading, spacing: 12) {
                    RoundedRectangle(cornerRadius: Radius.small, style: .continuous).fill(Palette.raised).frame(width: 180, height: 20).padding(.horizontal, 16)
                    HStack(spacing: 12) {
                        ForEach(0..<4, id: \.self) { _ in
                            RoundedRectangle(cornerRadius: Radius.card, style: .continuous).fill(Palette.raised)
                                .frame(width: row == 0 ? 260 : 120, height: row == 0 ? 146 : 180)
                        }
                    }
                    .padding(.horizontal, 16)
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .clipped()
        .pulsing()
        .accessibilityElement()
        .accessibilityLabel(Text("Loading"))
    }
}

/// A group of « Watch together » open on Jellyfin, under the banner while this iPhone is in none (Together.HomeGroup of
/// Windows and Mac): joined with a touch, its title then opens when the group puts one on.
struct HomeGroup: View {
    @Environment(AppModel.self) private var app
    @State private var working = false
    @State private var failure: String?

    var body: some View {
        let together = app.together
        if together.group == nil, let group = together.open.first {
            HStack(spacing: 12) {
                Image(systemName: "person.2.fill").font(.title3).foregroundStyle(Palette.ink).accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 2) {
                    Text("Watch together").font(MiraFont.footnote).foregroundStyle(Palette.muted)
                    Text(verbatim: SyncRules.groupText(group)).font(MiraFont.headline).foregroundStyle(Palette.ink).lineLimit(2)
                    if let failure { Text(verbatim: failure).font(MiraFont.footnote).foregroundStyle(Palette.danger) }
                }
                Spacer(minLength: 8)
                Button {
                    working = true
                    failure = nil
                    Task {
                        defer { working = false }
                        // Ended meanwhile: said, rather than a group made again by mistake.
                        await together.refresh()
                        guard together.open.contains(where: { $0.groupId == group.groupId }) else {
                            failure = String(localized: "This group no longer exists.")
                            return
                        }
                        do { try await together.join(group.groupId) } catch { failure = Messages.text(error) }
                    }
                } label: {
                    Text("Join").font(MiraFont.callout).foregroundStyle(Palette.onAccent).padding(.horizontal, 4)
                }
                .buttonStyle(.glassProminent)
                .disabled(working)
                .accessibilityIdentifier("home.joinGroup")
            }
            .padding(14)
            .background(Palette.raised, in: .rect(cornerRadius: 18, style: .continuous))
            .padding(.horizontal, 16)
            .accessibilityElement(children: .contain)
        }
    }
}
