import SwiftUI

// « Discover » as a magazine of the week on the iPhone (ogsas, maquette A « La une », 2026-12-10), the blocks of
// Windows and the Mac in a column: the week and the tabs, this week's pick, a saga to complete and the week's number one
// side by side, the Top 10 with its outlined ranks, the person in focus, the rows, what comes out, the moods. Each block
// comes from Magazine.issue for the tab chosen; a title opens its page (DiscoverFilmView) with the block's titles below.

/// What the page shows: one of the magazine's tabs, or « My list », the account's anime list (MyListView).
enum DiscoverTab: Hashable {
    case kind(DiscoverKind), list
}

/// Under « Discover »: the week, or whose list it is, and the tabs; « My list » is the fifth while a list is connected.
struct DiscoverHead: View {
    let line: String
    @Binding var tab: DiscoverTab
    let list: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            if !line.isEmpty {
                Text(verbatim: line)
                    .font(MiraFont.footnote)
                    .foregroundStyle(Palette.muted)
                    .accessibilityIdentifier("discover.week")
            }
            Picker(selection: $tab) {
                ForEach(DiscoverKind.allCases) { kind in Text(verbatim: Magazine.kind(kind)).tag(DiscoverTab.kind(kind)) }
                if list { Text(verbatim: AnimeText.tab).tag(DiscoverTab.list) }
            } label: {
                Text(verbatim: Discovery.words("Ce que montre la page", "What the page shows"))
            }
            .pickerStyle(.segmented)
            .accessibilityIdentifier("discover.kinds")
        }
        .padding(.horizontal, 20)
    }
}

/// The page for one tab, under its heading.
struct DiscoverMagazine: View {
    let page: DiscoverPage
    let kind: DiscoverKind
    let mayDownload: Bool
    let client: JellyfinClient
    let width: CGFloat

    var body: some View {
        let today = Discovery.today()
        let issue = Magazine.issue(page, kind: kind, today: today)
        VStack(alignment: .leading, spacing: 28) {
            if issue.empty {
                DiscoverState(words: Magazine.nothingHere, retry: nil)
            } else {
                if let pick = issue.pick {
                    DiscoverPickView(pick: pick, row: row(for: pick.title), mayDownload: mayDownload, client: client, width: width - 40)
                        .padding(.horizontal, 20)
                }
                if issue.saga != nil || issue.trending != nil { sides(issue) }
                if !issue.top.isEmpty { topTen(issue.top) }
                if let focus = issue.focus { DiscoverFocusView(focus: focus, client: client) }
                ForEach(issue.rows) { row in DiscoverRowView(row: row, titles: row.titles, client: client) }
                if !issue.coming.isEmpty { comingSoon(issue.coming) }
                if !issue.moods.isEmpty { moods(issue.moods) }
            }
        }
    }

    /// The row a title of the page belongs to, for its page's « more » below it.
    private func row(for title: DiscoverTitle) -> DiscoverRow? { page.rows.first { $0.titles.contains { $0.key == title.key } } }

    private func route(_ title: DiscoverTitle, _ name: String, _ why: String, _ titles: [DiscoverTitle]) -> DiscoverRoute {
        DiscoverRoute(title: title, row: DiscoverRow(reason: .person, id: name, title: name, why: why, titles: titles))
    }

    /// A saga to complete and the week's number one, side by side across.
    private func sides(_ issue: DiscoverIssue) -> some View {
        let tile = min(320, width - 60)
        return ScrollView(.horizontal) {
            HStack(spacing: 12) {
                if let saga = issue.saga {
                    let row = page.rows.first { $0.id == "sagas" }
                    let titles = row?.titles.contains { $0.key == saga.next.key } == true ? row!.titles : [saga.next]
                    NavigationLink(value: route(saga.next, Magazine.nextIn(saga.name), Magazine.sagaLine(saga), titles)) {
                        DiscoverTile(backdrop: saga.backdrop, kicker: Magazine.sagaKicker, name: saga.name, line: Magazine.sagaLine(saga), client: client, width: tile) {
                            DiscoverProgress(owned: saga.owned, total: saga.out)
                        }
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("discover.saga")
                }
                if let trending = issue.trending {
                    NavigationLink(value: route(trending.title, Magazine.topRow, Magazine.topWhy, issue.top.isEmpty ? [trending.title] : issue.top)) {
                        DiscoverTile(backdrop: trending.title.backdrop, kicker: Magazine.trendingKicker, name: trending.title.name, line: trending.why, client: client, width: tile) { EmptyView() }
                    }
                    .buttonStyle(.plain)
                    .accessibilityIdentifier("discover.trending")
                }
            }
            .scrollTargetLayout()
        }
        .scrollIndicators(.hidden)
        .contentMargins(.horizontal, 20, for: .scrollContent)
        .scrollTargetBehavior(.viewAligned)
    }

    /// « Top 10 you don’t have »: each poster after its rank, tall and outlined, which it covers a little.
    private func topTen(_ top: [DiscoverTitle]) -> some View {
        let today = Discovery.today()
        return VStack(alignment: .leading, spacing: 12) {
            DiscoverHeading(title: Magazine.topRow, why: Magazine.topWhy)
            ScrollView(.horizontal) {
                LazyHStack(alignment: .top, spacing: 4) {
                    ForEach(Array(top.enumerated()), id: \.element.key) { index, title in
                        NavigationLink(value: route(title, Magazine.topRow, Magazine.topWhy, top)) {
                            HStack(alignment: .bottom, spacing: -14) {
                                OutlinedRank(rank: index + 1).frame(height: 110 * 3 / 2, alignment: .bottom)
                                DiscoverCard(title: title, client: client, width: 110, line: Magazine.cardLine(title, today: today))
                            }
                        }
                        .buttonStyle(.plain)
                        .accessibilityIdentifier("discover.top.\(index + 1)")
                    }
                }
                .scrollTargetLayout()
            }
            .scrollIndicators(.hidden)
            .contentMargins(.horizontal, 20, for: .scrollContent)
            .scrollTargetBehavior(.viewAligned)
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("discover.top")
    }

    /// « Coming soon »: pictures across with their date in a badge, why under each.
    private func comingSoon(_ coming: [DiscoverPick]) -> some View {
        let titles = coming.map(\.title), tile: CGFloat = 260
        return VStack(alignment: .leading, spacing: 12) {
            DiscoverHeading(title: Magazine.comingRow, why: Magazine.comingWhy)
            ScrollView(.horizontal) {
                LazyHStack(alignment: .top, spacing: 12) {
                    ForEach(coming, id: \.title.key) { pick in
                        NavigationLink(value: route(pick.title, Magazine.comingRow, Magazine.comingWhy, titles)) {
                            VStack(alignment: .leading, spacing: 4) {
                                DiscoverTile(backdrop: pick.title.backdrop, kicker: "", name: "", line: nil, client: client, width: tile) { EmptyView() }
                                    .overlay(alignment: .topLeading) {
                                        Text(verbatim: Magazine.badge(pick.title))
                                            .font(MiraFont.extraBold(12, .caption))
                                            .foregroundStyle(Palette.onAccent)
                                            .padding(.horizontal, 8)
                                            .padding(.vertical, 4)
                                            .background(Palette.ink, in: .rect(cornerRadius: 7, style: .continuous))
                                            .padding(12)
                                    }
                                Text(verbatim: pick.title.name).font(MiraFont.subheadline).foregroundStyle(Palette.ink).lineLimit(1).padding(.top, 8)
                                Text(verbatim: pick.why).font(MiraFont.footnote).foregroundStyle(Palette.muted).lineLimit(1)
                            }
                            .frame(width: tile, alignment: .leading)
                            .accessibilityElement(children: .ignore)
                            .accessibilityLabel(Text(verbatim: "\(pick.title.name), \(Discovery.coming(pick.title)), \(pick.why)"))
                            .accessibilityAddTraits(.isButton)
                        }
                        .buttonStyle(.plain)
                    }
                }
                .scrollTargetLayout()
            }
            .scrollIndicators(.hidden)
            .contentMargins(.horizontal, 20, for: .scrollContent)
            .scrollTargetBehavior(.viewAligned)
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("discover.coming")
    }

    /// « Pick a mood »: a picture of each mood's first film, its name and how many titles; a tap opens its films.
    private func moods(_ moods: [DiscoverMood]) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            DiscoverHeading(title: Magazine.moodRow, why: nil)
            ScrollView(.horizontal) {
                LazyHStack(spacing: 12) {
                    ForEach(moods) { mood in
                        let first = mood.cover ?? mood.titles.first { $0.backdrop != nil } ?? mood.titles[0]
                        NavigationLink(value: route(first, mood.name, Magazine.moodCount(mood), mood.titles)) {
                            DiscoverTile(backdrop: first.backdrop, kicker: "", name: mood.name, line: Magazine.moodCount(mood), client: client, width: 200, nameFont: MiraFont.headline) { EmptyView() }
                        }
                        .buttonStyle(.plain)
                    }
                }
                .scrollTargetLayout()
            }
            .scrollIndicators(.hidden)
            .contentMargins(.horizontal, 20, for: .scrollContent)
            .scrollTargetBehavior(.viewAligned)
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("discover.moods")
    }
}

/// A block's name, and why it is there in a softer ink.
struct DiscoverHeading: View {
    let title: String
    let why: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(verbatim: title).font(MiraFont.section).foregroundStyle(Palette.ink).lineLimit(2).accessibilityAddTraits(.isHeader)
            if let why, !why.isEmpty { Text(verbatim: why).font(MiraFont.footnote).foregroundStyle(Palette.muted) }
        }
        .padding(.horizontal, 20)
    }
}

/// This week's pick: its backdrop in Mira's rounded frame, why it was chosen, its name, its facts and summary, « Get »,
/// « More info » and the trailer once TMDB answered.
struct DiscoverPickView: View {
    let pick: DiscoverPick
    let row: DiscoverRow?
    let mayDownload: Bool
    let client: JellyfinClient
    let width: CGFloat
    @State private var detail: DiscoverDetail?
    @Environment(\.displayScale) private var displayScale
    @Environment(\.openURL) private var openURL

    var body: some View {
        let title = pick.title, today = Discovery.today()
        VStack(alignment: .leading, spacing: 10) {
            RemoteImage(url: client.tmdbImage(title.backdrop, width: Discovery.size(width * displayScale)), label: title.backdrop == nil ? title.name : "",
                        width: width, authorization: client.authorization)
                .frame(width: width, height: width * 9 / 16)
                .clipShape(.rect(cornerRadius: Radius.card + 6, style: .continuous))
                .overlay { RoundedRectangle(cornerRadius: Radius.card + 6, style: .continuous).strokeBorder(.white.opacity(0.06)) }
                .accessibilityHidden(true)
                .padding(.bottom, 4)
            Label {
                Text(verbatim: (Magazine.pickKicker + "  ·  " + pick.why).uppercased()).lineLimit(2)
            } icon: {
                Image(systemName: "safari")
            }
            .font(MiraFont.footnote)
            .foregroundStyle(Palette.muted)
            .accessibilityElement(children: .combine)
            .accessibilityIdentifier("discover.kicker")
            Text(verbatim: title.name)
                .font(MiraFont.title)
                .foregroundStyle(Palette.ink)
                .lineLimit(3)
                .accessibilityAddTraits(.isHeader)
                .accessibilityIdentifier("discover.name")
            Text(verbatim: Discovery.facts(title, detail, today: today))
                .font(MiraFont.footnote)
                .foregroundStyle(Palette.muted)
            if let overview = title.overview {
                Text(verbatim: overview)
                    .font(MiraFont.body)
                    .foregroundStyle(Palette.ink.opacity(0.9))
                    .lineLimit(3)
                    .fixedSize(horizontal: false, vertical: true)
            }
            HStack(spacing: 10) {
                if !title.coming(today), mayDownload {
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
                NavigationLink(value: DiscoverRoute(title: title, row: row)) {
                    Label { Text(verbatim: Discovery.words("Plus d’infos", "More info")) } icon: { Image(systemName: "info.circle") }
                        .font(MiraFont.headline)
                        .foregroundStyle(Palette.ink)
                        .frame(minHeight: 36)
                }
                .buttonStyle(.glass)
                .accessibilityIdentifier("discover.more")
                if let link = Discovery.trailerLink(detail?.trailer) {
                    let beside = !title.coming(today) && mayDownload
                    Button { openURL(link) } label: {
                        // Beside « Get », its sign alone, as « Surprise me »: with three names, the French ones broke in
                        // two in their capsules (C4-6).
                        Group {
                            if beside {
                                Image(systemName: "play.fill")
                            } else {
                                Label { Text(verbatim: Discovery.words("Bande-annonce", "Trailer")) } icon: { Image(systemName: "play.fill") }
                            }
                        }
                        .font(MiraFont.headline)
                        .foregroundStyle(Palette.ink)
                        .frame(minWidth: 24, minHeight: 36)
                    }
                    .buttonStyle(.glass)
                    .accessibilityLabel(Text(verbatim: Discovery.words("Bande-annonce", "Trailer")))
                    .accessibilityHint(Text(verbatim: Discovery.words("S’ouvre sur YouTube, dans Safari", "Opens YouTube in Safari")))
                    .accessibilityIdentifier("discover.trailer")
                }
            }
            .padding(.top, 6)
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("discover.hero")
        .task(id: title.key) { detail = try? await Discovery.detail(client, id: title.id, show: title.show) }
    }
}

/// A picture across (a saga, the week's number one, what comes out, a mood): its backdrop through the server in Mira's
/// rounded frame, darkened where its words sit, anything under them.
struct DiscoverTile<Under: View>: View {
    let backdrop: String?
    let kicker: String
    let name: String
    let line: String?
    let client: JellyfinClient
    let width: CGFloat
    var nameFont: Font = MiraFont.section
    @ViewBuilder var under: () -> Under
    @Environment(\.displayScale) private var displayScale

    var body: some View {
        let height = width * 9 / 16
        ZStack(alignment: .bottomLeading) {
            RemoteImage(url: client.tmdbImage(backdrop, width: Discovery.size(width * displayScale)), label: "", width: width, authorization: client.authorization)
                .frame(width: width, height: height)
                .overlay {
                    LinearGradient(stops: [.init(color: .black.opacity(0), location: 0.35), .init(color: .black.opacity(0.75), location: 1)], startPoint: .top, endPoint: .bottom)
                }
                .accessibilityHidden(true)
            if !kicker.isEmpty || !name.isEmpty {
                VStack(alignment: .leading, spacing: 4) {
                    if !kicker.isEmpty { Text(verbatim: kicker.uppercased()).font(MiraFont.footnote).foregroundStyle(Palette.ink.opacity(0.85)).lineLimit(1) }
                    if !name.isEmpty { Text(verbatim: name).font(nameFont).foregroundStyle(Palette.ink).lineLimit(1) }
                    if let line, !line.isEmpty { Text(verbatim: line).font(MiraFont.footnote).foregroundStyle(Palette.ink.opacity(0.85)).lineLimit(1) }
                    under()
                }
                .padding(16)
            }
        }
        .frame(width: width, height: height)
        .background(Palette.raised)
        .clipShape(.rect(cornerRadius: Radius.card + 6, style: .continuous))
        .overlay { RoundedRectangle(cornerRadius: Radius.card + 6, style: .continuous).strokeBorder(.white.opacity(0.06)) }
        .contentShape(.rect)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(verbatim: [name, line ?? ""].filter { !$0.isEmpty }.joined(separator: ", ")))
        .accessibilityAddTraits(.isButton)
    }
}

/// The pieces of a saga: those the library has lit, the others dim.
struct DiscoverProgress: View {
    let owned: Int
    let total: Int

    var body: some View {
        HStack(spacing: 4) {
            ForEach(0..<min(10, total), id: \.self) { index in
                Capsule().fill(index < owned ? Palette.ink : Palette.ink.opacity(0.3)).frame(width: 36, height: 4)
            }
        }
        .padding(.top, 6)
        .accessibilityHidden(true)
    }
}

/// A rank of the Top 10: a tall figure drawn as its outer outline only (ogsas: never the font's own contours, which cross
/// inside « 4 » and showed through): the figure in a light line around, under the same figure in the page's black.
struct OutlinedRank: View {
    let rank: Int
    private static let around: [CGSize] = (0..<16).map { step in
        let angle = Double(step) * .pi / 8
        return CGSize(width: cos(angle) * 2.5, height: sin(angle) * 2.5)
    }

    var body: some View {
        let figure = Text(verbatim: String(rank)).font(MiraFont.extraBold(96, .largeTitle)).fixedSize()
        ZStack {
            ForEach(Self.around.indices, id: \.self) { index in figure.foregroundStyle(Palette.lineStrong).offset(Self.around[index]) }
            figure.foregroundStyle(Palette.bg)
        }
        .padding(.horizontal, 3)
        .accessibilityHidden(true)
    }
}

/// The person the library has most films of: their face (Jellyfin's picture, else their initials), their films it lacks.
struct DiscoverFocusView: View {
    let focus: DiscoverFocus
    let client: JellyfinClient
    @Environment(\.displayScale) private var displayScale

    var body: some View {
        let person = focus.person, today = Discovery.today()
        let row = DiscoverRow(reason: .person, id: "person:" + person.name, title: Discovery.personRow(person.name), why: Discovery.personWhy(person.owned, director: person.director),
                              titles: focus.titles)
        VStack(alignment: .leading, spacing: 16) {
            HStack(spacing: 16) {
                ZStack {
                    Circle().fill(Palette.raised)
                    Text(verbatim: initials(person.name)).font(MiraFont.extraBold(24, .title2)).foregroundStyle(Palette.muted)
                    if let id = person.jellyfinId, let tag = person.photo {
                        RemoteImage(url: client.imageURL(Artwork(itemId: id, type: "Primary", tag: tag), width: 72, scale: displayScale), width: 72)
                            .frame(width: 72, height: 72)
                            .clipShape(.circle)
                    }
                }
                .frame(width: 72, height: 72)
                .overlay { Circle().strokeBorder(Palette.line) }
                .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 4) {
                    Text(verbatim: Magazine.focusKicker(person)).font(MiraFont.footnote).foregroundStyle(Palette.muted)
                    Text(verbatim: person.name).font(MiraFont.title).foregroundStyle(Palette.ink).lineLimit(2).accessibilityAddTraits(.isHeader)
                    Text(verbatim: Magazine.focusLine(focus)).font(MiraFont.footnote).foregroundStyle(Palette.muted).fixedSize(horizontal: false, vertical: true)
                }
            }
            .padding(.horizontal, 20)
            ScrollView(.horizontal) {
                LazyHStack(alignment: .top, spacing: 12) {
                    ForEach(focus.titles, id: \.key) { title in
                        NavigationLink(value: DiscoverRoute(title: title, row: row)) {
                            DiscoverCard(title: title, client: client, width: 110, line: Magazine.cardLine(title, today: today))
                        }
                        .buttonStyle(.plain)
                    }
                }
                .scrollTargetLayout()
            }
            .scrollIndicators(.hidden)
            .contentMargins(.horizontal, 20, for: .scrollContent)
            .scrollTargetBehavior(.viewAligned)
        }
        .padding(.vertical, 20)
        .background(Palette.surface, in: .rect(cornerRadius: 22, style: .continuous))
        .overlay { RoundedRectangle(cornerRadius: 22, style: .continuous).strokeBorder(Palette.line) }
        .padding(.horizontal, 12)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("discover.focus")
    }

    private func initials(_ name: String) -> String {
        name.split(separator: " ").prefix(2).compactMap(\.first).map(String.init).joined().uppercased()
    }
}
