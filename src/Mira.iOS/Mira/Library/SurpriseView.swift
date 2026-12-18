import SwiftUI

/// « Surprise me », pushed from Discover's bar.
struct DiscoverSurpriseRoute: Hashable {}

/// « Surprise me » on the iPhone, as on Windows and the Mac (ogsas, 2026-12-10, vues/S-surprise-*.jpg): about a second of
/// posters going by (« Picking one for you… », among how many), then the title drawn across the screen: why, its name,
/// facts and summary, « Get », « More info », the trailer; « Another one », « Not my kind » (kept on Jellyfin for the
/// account, « Undo » a few seconds) and the earlier draws. What to draw (All, Movies, Shows, Anime) at the top, « Under
/// 2 hr » in the bar. Drawn from the page Discover read (DiscoverMemory): only the drawn title's page is asked.
struct SurpriseView: View {
    @Environment(AppModel.self) private var app
    @Environment(\.displayScale) private var displayScale
    @Environment(\.openURL) private var openURL
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var kind: DiscoverKind = .all
    @State private var length: SurpriseLength = .any
    @State private var shown: SurpriseDraw?
    @State private var detail: DiscoverDetail?
    @State private var earlier: [SurpriseDraw] = []
    @State private var refused: [Int]?
    @State private var drawing = true
    @State private var nothing = false
    @State private var among = ""
    @State private var reel: [String] = []
    @State private var turn = 0
    @State private var draws = 0
    @State private var again: SurpriseDraw?
    @State private var undo: (name: String, key: Int)?
    @State private var width: CGFloat = 402

    private var page: DiscoverPage? {
        guard let client = app.client, let kept = DiscoverMemory.page, kept.key == DiscoverMemory.key(client) else { return nil }
        return kept.page
    }
    private var mayDownload: Bool { app.client.map { DiscoverMemory.mayDownload[DiscoverMemory.key($0)] ?? false } ?? false }

    var body: some View {
        ZStack(alignment: .bottom) {
            Palette.bg.ignoresSafeArea()
            if let client = app.client {
                if !drawing, let shown {
                    backdrop(shown.title, client)
                    result(shown, client)
                } else {
                    stage(client)
                }
            }
            if let undo { undoBar(undo) }
        }
        // Its buttons and the undo bar stop above Mira's tab bar, which floats over the pages.
        .foldsTabBar()
        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = $0 }
        .safeAreaInset(edge: .top) {
            Picker(selection: $kind) {
                ForEach(DiscoverKind.allCases) { kind in Text(verbatim: Surprise.kind(kind)).tag(kind) }
            } label: { Text(verbatim: Discovery.words("Quoi tirer", "What to draw")) }
            .pickerStyle(.segmented)
            .padding(.horizontal, 20)
            .padding(.bottom, 8)
            .accessibilityIdentifier("surprise.kinds")
        }
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Button {
                    length = length == .any ? .short : .any
                } label: {
                    Label { Text(verbatim: Surprise.length(.short)) } icon: { Image(systemName: length == .short ? "clock.fill" : "clock") }
                        .labelStyle(.titleAndIcon)
                }
                .accessibilityValue(Text(verbatim: length == .short ? Discovery.words("Oui", "On") : Discovery.words("Non", "Off")))
                .accessibilityIdentifier("surprise.short")
            }
        }
        .navigationTitle(Text(verbatim: Surprise.button))
        .navigationBarTitleDisplayMode(.inline)
        .toolbarBackground(.hidden, for: .navigationBar)
        .task(id: draws) { await draw() }
        .onChange(of: kind) { draws += 1 }
        .onChange(of: length) { draws += 1 }
    }

    // MARK: The draw

    private func stage(_ client: JellyfinClient) -> some View {
        let middle = min(200, width * 0.5)
        return VStack(spacing: 14) {
            Spacer(minLength: 0)
            if !nothing {
                HStack(spacing: 12) {
                    ForEach(0..<3, id: \.self) { index in
                        let file = reel.isEmpty ? nil : reel[(turn + index) % reel.count]
                        let side = index != 1
                        RemoteImage(url: client.tmdbImage(file, width: Discovery.size((side ? middle * 0.7 : middle) * displayScale)), label: "", width: side ? middle * 0.7 : middle, authorization: client.authorization)
                            .frame(width: side ? middle * 0.7 : middle, height: (side ? middle * 0.7 : middle) * 1.48)
                            .background(Palette.raised)
                            .clipShape(.rect(cornerRadius: Radius.popover, style: .continuous))
                            .overlay { if !side { RoundedRectangle(cornerRadius: Radius.popover, style: .continuous).strokeBorder(Palette.ink, lineWidth: 3) } }
                            .blur(radius: side ? 5 : 0)
                            .opacity(side ? 0.6 : 1)
                    }
                }
                .accessibilityHidden(true)
                Text(verbatim: Surprise.picking)
                    .font(MiraFont.title)
                    .foregroundStyle(Palette.ink)
                    .padding(.top, 24)
            } else {
                Text(verbatim: Surprise.nothing(kind, length).title)
                    .font(MiraFont.title)
                    .foregroundStyle(Palette.ink)
            }
            Text(verbatim: nothing ? Surprise.nothing(kind, length).text : among)
                .font(MiraFont.callout)
                .foregroundStyle(Palette.muted)
                .multilineTextAlignment(.center)
                .padding(.horizontal, 32)
            Spacer(minLength: 0)
        }
        .frame(maxWidth: .infinity)
        .accessibilityElement(children: .combine)
        .accessibilityIdentifier("surprise.drawing")
    }

    private func draw() async {
        guard let page, let client = app.client else { return }
        if refused == nil { refused = (try? await client.notMyKind()) ?? [] }
        let today = Discovery.today()
        let pool = Surprise.pool(page, kind: kind, refused: Set(refused ?? []), today: today, length: length)
        let chosen = again
        again = nil
        // Under 2 hr, films only: « Among 40 films ».
        among = Surprise.among(pool.count, length == .short && kind == .all ? .movies : kind)
        withAnimation(.easeOut(duration: 0.2)) { drawing = true; nothing = false }
        if pool.isEmpty, chosen == nil { nothing = true; return }
        reel = Surprise.reel(pool, page, length).compactMap(\.title.poster).shuffled().prefix(12).map { $0 }
        let started = Date()
        let spin = Task { @MainActor in
            while !Task.isCancelled {
                try? await Task.sleep(for: .milliseconds(reduceMotion ? 400 : 110))
                turn += 1
            }
        }
        defer { spin.cancel() }
        var drawn = chosen, read: DiscoverDetail?
        let recent = earlier.map(\.title.key)
        var aside = Set<Int>()
        for _ in 0..<Surprise.tries where drawn == nil {
            guard let candidate = Surprise.draw(pool.filter { !aside.contains($0.title.key) }, recent: recent) else { break }
            read = try? await Discovery.detail(client, id: candidate.title.id, show: candidate.title.show)
            if Task.isCancelled { return }
            if Surprise.fits(read, length) { drawn = candidate } else { aside.insert(candidate.title.key) }
        }
        if let chosen { read = try? await Discovery.detail(client, id: chosen.title.id, show: chosen.title.show) }
        let rest = (reduceMotion ? 0.25 : 1.0) - Date().timeIntervalSince(started)
        if rest > 0 { try? await Task.sleep(for: .seconds(rest)) }
        if Task.isCancelled { return }
        guard let drawn else { nothing = true; return }
        shown = drawn
        detail = read
        earlier = Surprise.remember(earlier, drawn)
        withAnimation(reduceMotion ? nil : .easeOut(duration: 0.35)) { drawing = false }
    }

    // MARK: The title drawn

    private func backdrop(_ title: DiscoverTitle, _ client: JellyfinClient) -> some View {
        GeometryReader { geometry in
            RemoteImage(url: client.tmdbImage(title.backdrop ?? title.poster, width: Discovery.size(geometry.size.height * 1.2 * displayScale)), label: "", width: geometry.size.height * 1.2, authorization: client.authorization)
                .frame(width: geometry.size.width, height: geometry.size.height * 0.62)
                .clipped()
                .overlay {
                    LinearGradient(stops: [.init(color: Palette.bg.opacity(0.5), location: 0), .init(color: .clear, location: 0.25), .init(color: .clear, location: 0.5), .init(color: Palette.bg, location: 1)], startPoint: .top, endPoint: .bottom)
                }
        }
        .ignoresSafeArea()
        .accessibilityHidden(true)
    }

    private func result(_ draw: SurpriseDraw, _ client: JellyfinClient) -> some View {
        let title = draw.title, today = Discovery.today()
        return VStack(alignment: .leading, spacing: 10) {
            Spacer(minLength: 0)
            Label {
                Text(verbatim: (Surprise.kicker + "  ·  " + draw.why).uppercased()).lineLimit(2)
            } icon: { Image(systemName: "dice") }
            .font(MiraFont.footnote)
            .foregroundStyle(Palette.muted)
            .accessibilityElement(children: .combine)
            Text(verbatim: title.name)
                .font(MiraFont.largeTitle)
                .foregroundStyle(Palette.ink)
                .lineLimit(3)
                .minimumScaleFactor(0.7)
                .accessibilityAddTraits(.isHeader)
                .accessibilityIdentifier("surprise.name")
            Text(verbatim: Discovery.facts(title, detail, today: today))
                .font(MiraFont.footnote)
                .foregroundStyle(Palette.muted)
            if let overview = title.overview {
                Text(verbatim: overview)
                    .font(MiraFont.body)
                    .foregroundStyle(Palette.ink.opacity(0.9))
                    .lineLimit(3)
            }
            HStack(spacing: 10) {
                if mayDownload {
                    NavigationLink(value: DiscoverGetRoute(query: Discovery.query(title))) {
                        Label { Text(verbatim: Discovery.words("Obtenir", "Get")) } icon: { Image(systemName: "arrow.down") }
                            .font(MiraFont.headline)
                            .foregroundStyle(Palette.onAccent)
                            .frame(minHeight: 36)
                            .padding(.horizontal, 6)
                    }
                    .buttonStyle(.glassProminent)
                    .accessibilityIdentifier("surprise.get")
                }
                NavigationLink(value: DiscoverRoute(title: title, row: page?.rows.first { $0.titles.contains { $0.key == title.key } })) {
                    Label { Text(verbatim: Discovery.words("Plus d’infos", "More info")) } icon: { Image(systemName: "info.circle") }
                        .font(MiraFont.headline)
                        .foregroundStyle(Palette.ink)
                        .frame(minHeight: 36)
                }
                .buttonStyle(.glass)
                .accessibilityIdentifier("surprise.more")
                if let link = Discovery.trailerLink(detail?.trailer) {
                    Button { openURL(link) } label: {
                        Image(systemName: "play.fill")
                            .font(MiraFont.headline)
                            .foregroundStyle(Palette.ink)
                            .frame(minWidth: 24, minHeight: 36)
                    }
                    .buttonStyle(.glass)
                    .accessibilityLabel(Text(verbatim: Discovery.words("Bande-annonce", "Trailer")))
                    .accessibilityHint(Text(verbatim: Discovery.words("S’ouvre sur YouTube, dans Safari", "Opens YouTube in Safari")))
                }
            }
            .padding(.top, 6)
            HStack(spacing: 10) {
                Button { draws += 1 } label: {
                    Label { Text(verbatim: Surprise.another) } icon: { Image(systemName: "dice") }
                        .font(MiraFont.headline)
                        .foregroundStyle(Palette.ink)
                        .frame(maxWidth: .infinity, minHeight: 40)
                }
                .buttonStyle(.glass)
                .accessibilityIdentifier("surprise.another")
                Button { Task { await refuse(draw, client) } } label: {
                    Text(verbatim: Surprise.notMyKind)
                        .font(MiraFont.headline)
                        .foregroundStyle(Palette.muted)
                        .frame(minHeight: 40)
                }
                .buttonStyle(.plain)
                .padding(.horizontal, 8)
                .accessibilityIdentifier("surprise.refuse")
            }
            .padding(.top, 14)
            if earlier.count >= 2 { earlierDraws(client) }
        }
        .padding(.horizontal, 20)
        .padding(.bottom, 20)
        .transition(.opacity)
    }

    /// The last draws, the newest last and ringed while it is the one shown; a tap shows one again.
    private func earlierDraws(_ client: JellyfinClient) -> some View {
        HStack(spacing: 8) {
            Text(verbatim: Surprise.earlierDraws)
                .font(MiraFont.footnote)
                .foregroundStyle(Palette.muted)
            Spacer(minLength: 0)
            ForEach(earlier, id: \.title.key) { draw in
                let current = draw.title.key == shown?.title.key
                Button {
                    if !current { again = draw; draws += 1 }
                } label: {
                    RemoteImage(url: client.tmdbImage(draw.title.poster, width: Discovery.size(44 * displayScale)), label: "", width: 44, authorization: client.authorization)
                        .frame(width: 44, height: 64)
                        .background(Palette.raised)
                        .clipShape(.rect(cornerRadius: Radius.small, style: .continuous))
                        .padding(2)
                        .overlay { RoundedRectangle(cornerRadius: Radius.small + 2, style: .continuous).strokeBorder(current ? Palette.ink : .clear, lineWidth: 2) }
                }
                .buttonStyle(.plain)
                .accessibilityLabel(Text(verbatim: draw.title.name))
                .accessibilityAddTraits(current ? .isSelected : [])
            }
        }
        .padding(.top, 8)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("surprise.earlier")
    }

    // MARK: « Not my kind »

    private func refuse(_ draw: SurpriseDraw, _ client: JellyfinClient) async {
        let key = draw.title.key
        refused = (refused ?? []).filter { $0 != key } + [key]
        earlier.removeAll { $0.title.key == key }
        draws += 1
        if let kept = try? await client.setNotMyKind(key, refused: true) {
            refused = kept
            undo = (draw.title.name, key)
            try? await Task.sleep(for: .seconds(6))
            if undo?.key == key { undo = nil }
        }
    }

    private func undoBar(_ undo: (name: String, key: Int)) -> some View {
        HStack(spacing: 12) {
            Text(verbatim: Surprise.refused(undo.name))
                .font(MiraFont.footnote)
                .foregroundStyle(Palette.ink)
                .lineLimit(2)
            Spacer(minLength: 0)
            Button(Surprise.undo) {
                self.undo = nil
                Task { if let client = app.client, let kept = try? await client.setNotMyKind(undo.key, refused: false) { refused = kept } }
            }
            .font(MiraFont.headline)
            .accessibilityIdentifier("surprise.undo")
        }
        .padding(14)
        .background(Palette.raised2, in: .rect(cornerRadius: Radius.menu, style: .continuous))
        .padding(.horizontal, 16)
        .padding(.bottom, 8)
        .transition(.move(edge: .bottom).combined(with: .opacity))
    }
}
