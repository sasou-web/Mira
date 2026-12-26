import SwiftUI

/// Discover → « My list » (design C, ogsas, 2026-12-22): the anime of the account's AniList or MyAnimeList, by what to do
/// with each: play the next episode, what is ready in the library, what to get, what follows, what was finished lately.
/// Its covers come from the list's site through the server; TMDB out of reach takes nothing from it.
struct MyListView: View {
    let client: JellyfinClient
    let width: CGFloat
    /// « Browse anime in Discover », from an empty list.
    let browse: () -> Void
    @Environment(AppModel.self) private var app
    @Environment(\.openURL) private var openURL
    @State private var problem: String?
    @State private var mayDownload = false
    @State private var editing: AnimeCard?
    @State private var opened: Opened?

    /// A title opened: its page in the library, its page in Discover, or its search in Downloads.
    private enum Opened: Hashable {
        case library(TitleRoute), discover(DiscoverRoute), get(String)
    }

    var body: some View {
        let page = app.lists.page?.page
        VStack(alignment: .leading, spacing: 28) {
            if let page {
                if let banner = AnimeText.pageBanner(page, now: Date()) {
                    AnimeBanner(words: banner, action: act(page))
                        .padding(16)
                        .background(Palette.surface, in: .rect(cornerRadius: Radius.card, style: .continuous))
                        .overlay { RoundedRectangle(cornerRadius: Radius.card, style: .continuous).strokeBorder(Palette.line) }
                        .padding(.horizontal, 20)
                }
                if page.empty {
                    MyListState(title: AnimeText.emptyTitle, text: AnimeText.emptyText, action: AnimeText.browseAnime, act: browse)
                } else {
                    if let first = page.ready.first { MyListLead(card: first, page: page, client: client, width: width - 40, edit: { editing = first }).padding(.horizontal, 20) }
                    row(AnimeText.readyTitle, page.ready, "ready") { AnimeText.readyLine($0) }
                    row(AnimeText.toGetTitle, page.toGet, "toGet") { AnimeText.cardLine($0.title) }
                    row(AnimeText.nextTitle, page.next, "next") { AnimeText.cardLine($0.title) }
                    row(AnimeText.finishedTitle, page.finished, "finished") { AnimeText.finishedLine($0, page.format) }
                }
                VStack(alignment: .leading, spacing: 12) {
                    if let mine = AnimeSites.list(page.site, page.name) {
                        Button { openURL(mine) } label: {
                            Label { Text(verbatim: AnimeText.openMine(page.site)) } icon: { Image(systemName: "safari") }.font(MiraFont.callout)
                        }
                        .buttonStyle(.glass)
                    }
                    Text(verbatim: AnimeText.attribution(page.site)).font(MiraFont.footnote).foregroundStyle(Palette.faint).fixedSize(horizontal: false, vertical: true)
                }
                .padding(.horizontal, 20)
            } else if let problem {
                MyListState(title: AnimeText.notRead, text: problem, action: AnimeText.again) { Task { await load(again: true) } }
            } else {
                HStack(spacing: 10) {
                    ProgressView()
                    Text(verbatim: AnimeText.loading(app.lists.state?.followed?.site ?? "")).foregroundStyle(Palette.muted)
                }
                .font(MiraFont.body)
                .frame(maxWidth: .infinity)
                .padding(.top, 100)
                .accessibilityIdentifier("list.loading")
            }
        }
        // Shown again, or an entry changed: read again, what shows stays meanwhile.
        .task(id: app.lists.changes) { await load(again: false) }
        .task {
            let key = DiscoverMemory.key(client)
            mayDownload = DiscoverMemory.mayDownload[key] ?? false
            if let allowed = await client.torLinkAllowed() {
                mayDownload = allowed
                DiscoverMemory.mayDownload[key] = allowed
            }
        }
        .onChange(of: app.way) { _, way in
            if way != nil, problem != nil { Task { await load(again: true) } }
        }
        .sheet(item: $editing) { card in AnimeEntrySheet(card: card, format: page?.format, openPage: { open(card) }) }
        .navigationDestination(item: $opened) { opened in
            switch opened {
            case let .library(route): TitleView(route: route)
            case let .discover(route): DiscoverFilmView(route: route)
            case let .get(query): DownloadsView(search: query)
            }
        }
    }

    private func act(_ page: AnimePage) -> AnimeBanner.Action? {
        switch page.problem {
        case .signIn: .init(title: AnimeText.signInAgain) { Task { await app.lists.connect(page.site) } }
        case .down: .init(title: AnimeText.again) { Task { await load(again: true) } }
        case .works, .refused: nil
        }
    }

    private func load(again: Bool) async {
        // « Try again » touched: the wheel, not the same words without a sign of anything (C4-13).
        let before = problem
        if app.lists.page == nil { problem = nil }
        do {
            try await app.lists.readPage(again: again)
            problem = nil
        } catch is CancellationError {
            if app.lists.page == nil { problem = before }
        } catch {
            problem = AnimeText.failed(error, app.lists.state?.followed?.site)
        }
    }

    @ViewBuilder private func row(_ title: String, _ cards: [AnimeCard], _ id: String, line: @escaping (AnimeCard) -> String) -> some View {
        if !cards.isEmpty {
            VStack(alignment: .leading, spacing: 12) {
                HStack(alignment: .firstTextBaseline) {
                    Text(verbatim: title).font(MiraFont.section).foregroundStyle(Palette.ink).accessibilityAddTraits(.isHeader)
                    Spacer(minLength: 12)
                    Text(verbatim: String(cards.count)).font(MiraFont.subheadline).foregroundStyle(Palette.muted)
                }
                .padding(.horizontal, 20)
                ScrollView(.horizontal) {
                    LazyHStack(alignment: .top, spacing: 12) {
                        ForEach(cards) { card in poster(card, id, line(card)) }
                    }
                    .scrollTargetLayout()
                }
                .scrollIndicators(.hidden)
                .contentMargins(.horizontal, 20, for: .scrollContent)
                .scrollTargetBehavior(.viewAligned)
            }
            .accessibilityElement(children: .contain)
            .accessibilityIdentifier("list.row.\(id)")
        }
    }

    private func poster(_ card: AnimeCard, _ row: String, _ line: String) -> some View {
        Button {
            // Finished: its score is what is left to say.
            if row == "finished" { editing = card } else { open(card) }
        } label: {
            VStack(alignment: .leading, spacing: 8) {
                AnimeCover(cover: card.title.cover, width: 124, label: card.title.name)
                    .overlay(alignment: .bottom) {
                        if card.share > 0, card.share < 1 { ProgressLine(value: card.share).padding(8) }
                    }
                VStack(alignment: .leading, spacing: 2) {
                    Text(verbatim: card.title.name).font(MiraFont.subheadline).foregroundStyle(Palette.ink).lineLimit(1)
                    Text(verbatim: line).font(MiraFont.footnote).foregroundStyle(Palette.muted).lineLimit(1)
                }
            }
            .frame(width: 124, alignment: .leading)
            .contentShape(.rect)
        }
        .buttonStyle(.plain)
        .contextMenu { menu(card, row) }
        .accessibilityLabel(Text(verbatim: [card.title.name, line].filter { !$0.isEmpty }.joined(separator: ", ")))
        .accessibilityIdentifier("list.card.\(card.title.id)")
    }

    @ViewBuilder private func menu(_ card: AnimeCard, _ row: String) -> some View {
        if card.itemId == nil, mayDownload {
            Button { opened = .get(Discovery.query(card.discovered)) } label: { Label { Text(verbatim: AnimeText.get) } icon: { Image(systemName: "arrow.down") } }
        }
        Button { open(card) } label: { Label { Text(verbatim: AnimeText.openPage) } icon: { Image(systemName: "info.circle") } }
        if row == "next" {
            Button { app.lists.change(card.title, key: nil, .init(status: .planning)) } label: { Label { Text(verbatim: AnimeText.addToPlanning) } icon: { Image(systemName: "plus") } }
            Button { Task { await app.lists.setAside(card.title) } } label: { Label { Text(verbatim: AnimeText.notInterested) } icon: { Image(systemName: "hand.thumbsdown") } }
        } else {
            Button { editing = card } label: { Label { Text(verbatim: AnimeText.tab) } icon: { Image(systemName: "checklist") } }
        }
    }

    /// A title of the list opened: its page in the library, its page in Discover, else its page on the list's site.
    private func open(_ card: AnimeCard) {
        Task {
            if let id = card.itemId {
                do { opened = .library(TitleRoute(item: try await client.item(id), source: "list-\(id)")) } catch is CancellationError {
                } catch { app.together.notice = Messages.text(error) }
                return
            }
            if let id = card.tmdb, let detail = try? await Discovery.detail(client, id: id, show: card.tmdbShow) {
                opened = .discover(DiscoverRoute(title: detail.title, row: nil))
            } else {
                openURL(AnimeSites.page(card.title.site, card.title.id))
            }
        }
    }
}

/// The next episode of what was watched last: Play, and its place on the list, which opens the same sheet as a title's page.
private struct MyListLead: View {
    let card: AnimeCard
    let page: AnimePage
    let client: JellyfinClient
    let width: CGFloat
    let edit: () -> Void
    @Environment(AppModel.self) private var app
    @Environment(\.displayScale) private var displayScale
    @State private var item: Item?
    @State private var starting = false

    var body: some View {
        let picture = item.flatMap { Artwork.of($0, .backdrop) }
        VStack(alignment: .leading, spacing: 8) {
            Spacer(minLength: 0)
            Text(verbatim: AnimeText.upNext(card).uppercased())
                .font(MiraFont.footnote)
                .foregroundStyle(Palette.ink.opacity(0.85))
                .accessibilityIdentifier("list.kicker")
            Text(verbatim: card.title.name)
                .font(MiraFont.extraBold(24, .title2))
                .foregroundStyle(Palette.ink)
                .lineLimit(2)
                .fixedSize(horizontal: false, vertical: true)
                .accessibilityAddTraits(.isHeader)
                .accessibilityIdentifier("list.name")
            ChipRow {
                Button { play() } label: {
                    Label { Text(verbatim: AnimeText.play) } icon: { Image(systemName: "play.fill") }
                        .font(MiraFont.headline).foregroundStyle(Palette.onAccent).frame(minHeight: 32).padding(.horizontal, 4)
                }
                .buttonStyle(.glassProminent)
                .disabled(starting)
                .accessibilityIdentifier("list.play")
                Button(action: edit) {
                    HStack(spacing: 8) {
                        SiteMark(site: page.site, size: 20).accessibilityHidden(true)
                        Text(verbatim: place).font(MiraFont.headline).foregroundStyle(Palette.ink)
                    }
                    .frame(minHeight: 32)
                }
                .buttonStyle(.glass)
                .accessibilityLabel(Text(verbatim: AnimeText.tab + ", " + place))
                .accessibilityIdentifier("list.place")
            }
            .padding(.top, 6)
        }
        .padding(20)
        .frame(width: width, alignment: .leading)
        .frame(minHeight: max(220, width * 0.56), alignment: .bottomLeading)
        .background {
            GeometryReader { geometry in
                RemoteImage(url: picture.map { client.imageURL($0, width: width, scale: displayScale) }, blurHash: picture?.blurHash, label: "", width: width)
                    .frame(width: geometry.size.width, height: geometry.size.height)
                    .overlay { LinearGradient(stops: [.init(color: .black.opacity(0.1), location: 0.1), .init(color: .black.opacity(0.8), location: 1)], startPoint: .top, endPoint: .bottom) }
            }
            .accessibilityHidden(true)
        }
        .clipShape(.rect(cornerRadius: Radius.card + 6, style: .continuous))
        .overlay { RoundedRectangle(cornerRadius: Radius.card + 6, style: .continuous).strokeBorder(.white.opacity(0.06)) }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("list.lead")
        .task(id: card.itemId) {
            guard let id = card.itemId else { return }
            item = try? await client.item(id)
        }
    }

    /// « 17 of 28 », or its status before its first episode.
    private var place: String {
        guard let entry = card.entry else { return AnimeText.noStatus }
        return card.title.episodes == 1 || entry.progress == 0 ? AnimeText.name(entry.status) : AnimeText.progress(entry.progress, card.title.episodes)
    }

    private func play() {
        guard let id = card.playId else { return }
        starting = true
        Task {
            defer { starting = false }
            do { app.start(try await client.item(id), fromStart: false) } catch is CancellationError {
            } catch { app.together.notice = Messages.text(error) }
        }
    }
}

/// An empty list, or one that could not be read.
private struct MyListState: View {
    let title: String
    let text: String
    let action: String
    let act: () -> Void
    @Environment(AppModel.self) private var app

    var body: some View {
        VStack(spacing: 10) {
            HStack(spacing: 8) { ForEach(app.lists.state?.connected ?? []) { SiteMark(site: $0.site, size: 40) } }.accessibilityHidden(true)
            Text(verbatim: title).font(MiraFont.headline).foregroundStyle(Palette.ink).multilineTextAlignment(.center).padding(.top, 6)
            Text(verbatim: text).font(MiraFont.footnote).foregroundStyle(Palette.muted).multilineTextAlignment(.center)
            Button(action: act) { Text(verbatim: action).font(MiraFont.headline) }
                .buttonStyle(.glass)
                .padding(.top, 6)
                .accessibilityIdentifier("list.act")
        }
        .padding(.horizontal, 32)
        .padding(.top, 80)
        .frame(maxWidth: .infinity)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("list.state")
    }
}
