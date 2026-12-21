import SwiftUI

/// « Surprise me », pushed from Discover's bar.
struct DiscoverSurpriseRoute: Hashable {}

/// « Surprise me » on the iPhone, as on Windows and the Mac (ogsas, 2026-12-10, vues/S-surprise-*.jpg; the draw: mock-up C
/// « Le mur », 2026-12-21): the titles of the draw on a wall of posters (« Picking one for you… », among how many) that go
/// out in waves, then one by one; the last one's picture opens from its place while its poster goes to « Earlier draws ».
/// Then why, its name, facts and summary, « Get », « More info », the trailer; « Another one », « Not my kind » (kept on
/// Jellyfin for the account, « Undo » a few seconds) and the earlier draws. What to draw (All, Movies, Shows, Anime) at the
/// top, « Under 2 hr » in the bar. Drawn from the page Discover read (DiscoverMemory): only the drawn title's page is asked.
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
    @State private var nothing = false
    @State private var among = ""
    @State private var draws = 0
    /// The draw already played: back from a title's page, it is not played again.
    @State private var played = -1
    @State private var chosen: SurpriseDraw?
    @State private var undo: (name: String, key: Int)?
    /// The draws that were really shown (`earlier` holds the next one's place while it is still being drawn).
    @State private var seen: [SurpriseDraw] = []
    @State private var details: [Int: DiscoverDetail] = [:]

    // The draw's movement: each value moves the views that read it, with their own curve.
    @State private var wall: WallSeating?
    @State private var wallTurn = 0
    @State private var again = false
    @State private var stage = Stage.dark
    /// The title whose picture is open, or opens from `from`; under it, the one it covers.
    @State private var hero: SurpriseDraw?
    @State private var under: SurpriseDraw?
    @State private var opened = false
    @State private var from = Origin.seat(0)
    /// Its poster is on its way between the wall and « Earlier draws »; closing: back to the wall.
    @State private var flying = false
    @State private var closing = false
    @State private var words = false
    @State private var heading = true
    /// The whole screen and the part of it between the bars, in the screen's own coordinates; the earlier draws' posters there.
    @State private var screen = CGRect(x: 0, y: 0, width: 402, height: 874)
    @State private var room = CGRect(x: 0, y: 160, width: 402, height: 560)
    @State private var places: [Int: CGRect] = [:]

    private enum Stage { case dark, lit, out, gone }
    private enum Origin { case seat(Int), grown(Int), place(CGRect) }

    private var page: DiscoverPage? {
        guard let client = app.client, let kept = DiscoverMemory.page, kept.key == DiscoverMemory.key(client) else { return nil }
        return kept.page
    }
    private var mayDownload: Bool { app.client.map { DiscoverMemory.mayDownload[DiscoverMemory.key($0)] ?? false } ?? false }

    var body: some View {
        ZStack(alignment: .bottom) {
            Palette.bg.ignoresSafeArea()
            if let client = app.client {
                scene(client)
                if let shown {
                    result(shown, client)
                        .allowsHitTesting(words)
                        .accessibilityHidden(!words)
                }
            }
            if let undo { undoBar(undo) }
        }
        // Its buttons and the undo bar stop above Mira's tab bar, which floats over the pages.
        .foldsTabBar()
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

    /// The wall, the picture that opens and the poster that flies, in the whole screen's own coordinates.
    private func scene(_ client: JellyfinClient) -> some View {
        GeometryReader { geometry in
            let insets = geometry.safeAreaInsets
            ZStack(alignment: .topLeading) {
                ZStack {
                    if let wall { posters(wall, client).id(wallTurn).transition(.opacity) }
                }
                .motion(.surpriseSoft(0.17), value: wallTurn)
                if let under { backdrop(under.title, client, screenPart: heroRect(true)).id(under.title.key) }
                if let hero { opening(hero, client).id(hero.title.key) }
                stageWords
                // Always there with its picture, seen only on its way: it starts from where it was.
                if let hero { flight(hero, client).id(hero.title.key).opacity(flying ? 1 : 0) }
            }
            .frame(width: screen.width, height: screen.height, alignment: .topLeading)
            .offset(x: -insets.leading, y: -insets.top)
            .onChange(of: geometry.size, initial: true) { measure(geometry) }
            .onChange(of: insets) { measure(geometry) }
        }
    }

    private func measure(_ geometry: GeometryProxy) {
        let insets = geometry.safeAreaInsets, size = geometry.size
        screen = CGRect(x: 0, y: 0, width: size.width + insets.leading + insets.trailing, height: size.height + insets.top + insets.bottom)
        room = CGRect(x: insets.leading, y: insets.top, width: size.width, height: size.height)
    }

    private func placed(_ count: Int) -> (grid: WallGrid, top: Double) {
        SurpriseWall.place(count, across: max(120, room.width - 40), down: max(120, room.height - 124))
    }

    private func grid(_ count: Int) -> WallGrid { placed(count).grid }

    /// Where the wall's middle is: a little above the middle of the room, its words under it.
    private func middle(_ grid: WallGrid) -> CGPoint {
        CGPoint(x: room.midX, y: room.minY + CGFloat(placed(grid.count).top + grid.down / 2))
    }

    private func seatRect(_ seat: Int, grown: Bool = false) -> CGRect {
        let grid = self.grid(wall?.seats.count ?? 1), at = grid.seat(seat), middle = self.middle(grid)
        let scale = grown ? 1 + SurpriseWall.grown : 1
        let size = CGSize(width: grid.width * scale, height: grid.height * scale)
        return CGRect(x: middle.x + at.x - size.width / 2, y: middle.y + at.y - size.height / 2, width: size.width, height: size.height)
    }

    private func originRect() -> CGRect {
        switch from {
        case let .seat(seat): seatRect(seat)
        case let .grown(seat): seatRect(seat, grown: true)
        case let .place(rect): rect
        }
    }

    /// The open picture: the top of the screen, as wide as it.
    private func heroRect(_ open: Bool) -> CGRect {
        open ? CGRect(x: 0, y: 0, width: screen.width, height: screen.height * 0.62) : originRect()
    }

    private var posterRadius: CGFloat {
        let width = CGFloat(grid(wall?.seats.count ?? SurpriseWall.most).width)
        return min(Radius.popover, max(4, width * 9 / 110))
    }

    private func posterURL(_ title: DiscoverTitle, _ client: JellyfinClient, width: CGFloat) -> URL? {
        client.tmdbImage(title.poster, width: Discovery.size(width * displayScale))
    }

    private func posters(_ wall: WallSeating, _ client: JellyfinClient) -> some View {
        let grid = self.grid(wall.seats.count), out = SurpriseWall.outAt(wall, span: SurpriseWall.span(wall.seats.count, again: again))
        return ZStack {
            ForEach(wall.seats.indices, id: \.self) { seat in
                poster(seat, wall, grid, out: out[seat], client)
            }
        }
        .frame(width: screen.width, height: screen.height)
        .accessibilityHidden(true)
    }

    private func poster(_ seat: Int, _ wall: WallSeating, _ grid: WallGrid, out: Double?, _ client: JellyfinClient) -> some View {
        let drawn = seat == wall.drawn, rect = seatRect(seat), span = SurpriseWall.span(wall.seats.count, again: again)
        // The poster that flies is not on the wall too.
        let away = flying && (closing ? seat == wall.before : drawn)
        let lit: Double = switch stage {
        case .dark: 0
        case .lit: 1
        case .out: drawn ? 1 : SurpriseWall.dimmed
        case .gone: drawn ? 1 : 0
        }
        let fade: Animation = switch stage {
        case .dark, .lit: .surpriseSoft(SurpriseWall.come).delay(grid.far(seat) * SurpriseWall.spread)
        case .out: .surpriseSoft(SurpriseWall.dim).delay(out ?? 0)
        case .gone: .linear(duration: SurpriseWall.dim)
        }
        let alone = drawn && (stage == .out || stage == .gone)
        let grown = CGFloat(1 + SurpriseWall.grown), width = CGFloat(grid.width)
        let grow = Animation.surpriseOut(SurpriseWall.growth).delay(max(0, span + 0.1 - SurpriseWall.growth))
        let circle = Animation.surpriseSoft(SurpriseWall.ringed).delay(span + 0.06)
        let url = wall.seats[seat].flatMap { posterURL($0.title, client, width: width) }
        return RemoteImage(url: url, label: "", width: width, authorization: client.authorization)
            .frame(width: rect.width, height: rect.height)
            .clipShape(.rect(cornerRadius: posterRadius, style: .continuous))
            .scaleEffect(alone ? grown : 1)
            .motion(grow, value: alone)
            .overlay { ring(posterRadius).scaleEffect(grown).opacity(alone ? 1 : 0).motion(circle, value: alone) }
            .opacity(lit)
            .motion(fade, value: stage)
            .opacity(away ? 0 : 1)
            .position(x: rect.midX, y: rect.midY)
            .zIndex(drawn ? 1 : 0)
    }

    private func ring(_ radius: CGFloat) -> some View {
        RoundedRectangle(cornerRadius: radius + 2, style: .continuous).strokeBorder(Palette.ink, lineWidth: 2).padding(-2)
    }

    /// « Picking one for you… » and among how many, under the wall; or nothing left to draw.
    private var stageWords: some View {
        let grid = self.grid(wall?.seats.count ?? SurpriseWall.most)
        let under = middle(grid).y + CGFloat(grid.down) / 2 + 24
        let bare = nothing || reduceMotion
        let said = Surprise.nothing(kind, length)
        return VStack(spacing: 10) {
            Text(verbatim: nothing ? said.title : Surprise.picking)
                .font(MiraFont.title)
                .foregroundStyle(Palette.ink)
            Text(verbatim: nothing ? said.text : among)
                .font(MiraFont.callout)
                .foregroundStyle(Palette.muted)
        }
        .multilineTextAlignment(.center)
        .padding(.horizontal, 32)
        .frame(width: screen.width)
        .padding(.top, bare ? room.midY - 60 : under)
        .opacity(heading ? 1 : 0)
        .motion(closing ? .surpriseSoft(0.18).delay(0.14) : .easeOut(duration: Motion.quick), value: heading)
        .accessibilityElement(children: .combine)
        .accessibilityHidden(!heading)
        .accessibilityIdentifier("surprise.drawing")
    }

    /// The picture between its poster's place and the top of the screen, always covering its rectangle.
    private func opening(_ draw: SurpriseDraw, _ client: JellyfinClient) -> some View {
        backdrop(draw.title, client, screenPart: heroRect(opened), radius: opened ? 0 : posterRadius, shade: opened)
            .motion(.surpriseOut(opened ? SurpriseWall.open : SurpriseWall.close), value: opened)
    }

    private func backdropURL(_ title: DiscoverTitle, _ client: JellyfinClient) -> (url: URL?, width: CGFloat) {
        let width = screen.height * 1.2
        return (client.tmdbImage(title.backdrop ?? title.poster, width: Discovery.size(width * displayScale)), width)
    }

    private func backdrop(_ title: DiscoverTitle, _ client: JellyfinClient, screenPart rect: CGRect, radius: CGFloat = 0, shade: Bool = true) -> some View {
        let picture = backdropURL(title, client)
        return RemoteImage(url: picture.url, label: "", width: picture.width, authorization: client.authorization)
            .frame(width: rect.width, height: rect.height)
            .overlay {
                LinearGradient(stops: [.init(color: Palette.bg.opacity(0.5), location: 0), .init(color: .clear, location: 0.25), .init(color: .clear, location: 0.5), .init(color: Palette.bg, location: 1)], startPoint: .top, endPoint: .bottom)
                    .opacity(shade ? 1 : 0)
            }
            .clipShape(.rect(cornerRadius: radius, style: .continuous))
            .position(x: rect.midX, y: rect.midY)
            .accessibilityHidden(true)
    }

    /// The drawn poster, opaque and ringed, between the wall and « Earlier draws ».
    private func flight(_ draw: SurpriseDraw, _ client: JellyfinClient) -> some View {
        let rect = opened ? places[draw.title.key] ?? originRect() : originRect()
        let width = CGFloat(grid(wall?.seats.count ?? SurpriseWall.most).width)
        let radius = opened ? Radius.small : posterRadius
        return RemoteImage(url: posterURL(draw.title, client, width: width), label: "", width: width, authorization: client.authorization)
            .frame(width: rect.width, height: rect.height)
            .clipShape(.rect(cornerRadius: radius, style: .continuous))
            .overlay {
                // Its opacity alone on this curve: the ring moves with its poster.
                ring(radius).animation(.linear(duration: 0.15).delay(0.12)) { $0.opacity(closing ? 0 : 1) }
            }
            .position(x: rect.midX, y: rect.midY)
            .motion(.surpriseOut(opened ? SurpriseWall.open : SurpriseWall.close), value: opened)
            .accessibilityHidden(true)
    }

    private func pause(_ seconds: Double) async -> Bool {
        try? await Task.sleep(for: .seconds(seconds))
        return !Task.isCancelled
    }

    /// Until `done`, `seconds` at most since `start`.
    private func wait(_ seconds: Double, since start: Date, until done: () -> Bool) async -> Bool {
        while !done(), Date().timeIntervalSince(start) < seconds { guard await pause(0.02) else { return false } }
        return !Task.isCancelled
    }

    private func read(_ title: DiscoverTitle, _ client: JellyfinClient) async -> DiscoverDetail? {
        if let known = details[title.key] { return known }
        let read = try? await Discovery.detail(client, id: title.id, show: title.show)
        if let read { details[title.key] = read }
        return read
    }

    private func draw() async {
        guard let page, let client = app.client else { return }
        // Back from a title's page: the title drawn is still there. One left while its picture opened is in place at once.
        if opened { settle() }
        guard played != draws else { return }
        if refused == nil { refused = (try? await client.notMyKind()) ?? [] }
        if Task.isCancelled { return }
        // A draw cut short was not one: its title was never seen.
        let before = opened ? hero : nil
        if before == nil { earlier = seen }
        if let title = chosen, before != nil { chosen = nil; await reopen(title, client); return }
        chosen = nil
        let pool = Surprise.pool(page, kind: kind, refused: Set(refused ?? []), today: Discovery.today(), length: length)
        var random = SystemRandomNumberGenerator()
        let candidates = SurpriseWall.candidates(pool, page, length, recent: seen.map(\.title.key), using: &random)
        // Under 2 hr, films only: « Among 40 films ».
        among = Surprise.among(pool.count, length == .short && kind == .all ? .movies : kind)
        if candidates.isEmpty { showNothing(); return }
        nothing = false
        let seating = SurpriseWall.seating(Surprise.reel(pool, page, length), candidates: candidates, before: before, using: &random)
        let started = Date()
        let loads = SurpriseLoads()
        if reduceMotion {
            loads.posters = true
            loads.drawn = true
            if before == nil { heading = true }
        } else {
            hang(seating, before: before)
            load(seating.seats.compactMap { $0?.title }, count: seating.seats.count, client, loads)
        }

        var fitting: SurpriseDraw?, read: DiscoverDetail?
        for candidate in candidates {
            read = await self.read(candidate.title, client)
            if Task.isCancelled { return }
            if Surprise.fits(read, length) { fitting = candidate; break }
        }
        guard let drawn = fitting else { showNothing(); return }
        // Its own poster too, in the seat kept for it.
        if wall != nil { wall?.seats[seating.drawn] = drawn }
        if wall != nil { load([drawn.title], count: seating.seats.count, client, loads, drawn: true) }
        loadBackdrop(drawn.title, client, loads)
        let lit = SurpriseWall.lit(again: again)
        guard await wait(SurpriseWall.close, since: started, until: { before == nil || reduceMotion }) else { return }
        if closing { closing = false; flying = false; hero = nil }
        guard await wait(SurpriseWall.postersWait, since: started, until: { loads.posters && loads.drawn }) else { return }
        guard await wait(SurpriseWall.pictureWait, since: started, until: { loads.backdrop }) else { return }
        guard await wait(lit, since: started, until: { reduceMotion }) else { return }

        // The page filled out of sight; the wall goes out down to its poster, whose picture opens.
        words = false
        shown = drawn
        detail = read
        earlier = Surprise.remember(seen, drawn)
        if reduceMotion {
            hero = drawn
            opened = true
            seen = earlier
            played = draws
            settle()
            return
        }
        stage = .out
        guard await pause(SurpriseWall.span(seating.seats.count, again: again) + 0.1) else { return }
        from = .grown(seating.drawn)
        hero = drawn
        flying = true
        heading = false
        guard await pause(SurpriseWall.hold) else { return }
        stage = .gone
        opened = true
        await arrive()
    }

    /// The picture is opening: the title counts as shown, its words come, then the wall goes.
    private func arrive() async {
        seen = earlier
        played = draws
        guard await pause(SurpriseWall.wordsAfter) else { return }
        words = true
        guard await pause(SurpriseWall.wordsApart * 5 + SurpriseWall.wordRise) else { return }
        settle()
    }

    /// An earlier draw shown again: no wall (nothing to guess), its picture opens from its small poster over the one shown.
    private func reopen(_ draw: SurpriseDraw, _ client: JellyfinClient) async {
        let loads = SurpriseLoads(), started = Date()
        let place = places[draw.title.key]
        loadBackdrop(draw.title, client, loads)
        let read = await self.read(draw.title, client)
        guard await wait(SurpriseWall.pictureWait, since: started, until: { loads.backdrop }) else { return }
        words = false
        if !reduceMotion { guard await pause(SurpriseWall.wordsOut) else { return } }
        under = hero
        if let place { from = .place(place) }
        opened = reduceMotion
        hero = draw
        shown = draw
        detail = read
        earlier = Surprise.remember(seen, draw)
        if !reduceMotion {
            guard await pause(0.03) else { return }
            opened = true
        }
        await arrive()
    }

    /// The wall lights up; the title before, its words gone first, closes back into it.
    private func hang(_ seating: WallSeating, before: SurpriseDraw?) {
        let cut = wall != nil
        again = before != nil || cut
        words = false
        flying = false
        under = nil
        wall = seating
        wallTurn += 1
        if let seat = seating.before, before != nil {
            stage = .lit
            from = .seat(seat)
            closing = true
            flying = true
            opened = false
            heading = true
        } else {
            hero = nil
            opened = false
            closing = false
            heading = true
            stage = cut ? .lit : .dark
            if !cut { Task { if await pause(0.02), stage == .dark { stage = .lit } } }
        }
    }

    /// The title in place, the wall let go.
    private func settle() {
        flying = false
        closing = false
        wall = nil
        under = nil
        stage = .dark
        words = true
        heading = false
    }

    private func showNothing() {
        settle()
        hero = nil
        opened = false
        shown = nil
        words = false
        nothing = true
        heading = true
        played = draws
    }

    /// The wall's posters, fetched and decoded before any goes out.
    private func load(_ titles: [DiscoverTitle], count: Int, _ client: JellyfinClient, _ loads: SurpriseLoads, drawn: Bool = false) {
        let width = CGFloat(grid(count).width), authorization = client.authorization
        let urls = titles.compactMap { posterURL($0, client, width: width) }, pixels = width * displayScale
        Task {
            await withTaskGroup(of: Void.self) { group in
                for url in urls { group.addTask { _ = await ImagePipeline.shared.image(url, pixels: pixels, authorization: authorization) } }
            }
            if drawn { loads.drawn = true } else { loads.posters = true }
        }
    }

    private func loadBackdrop(_ title: DiscoverTitle, _ client: JellyfinClient, _ loads: SurpriseLoads) {
        let picture = backdropURL(title, client), pixels = picture.width * displayScale, authorization = client.authorization
        guard let url = picture.url else { loads.backdrop = true; return }
        Task {
            _ = await ImagePipeline.shared.image(url, pixels: pixels, authorization: authorization)
            loads.backdrop = true
        }
    }

    // MARK: The title drawn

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
            .modifier(line(0))
            Text(verbatim: title.name)
                .font(MiraFont.largeTitle)
                .foregroundStyle(Palette.ink)
                .lineLimit(3)
                .minimumScaleFactor(0.7)
                .accessibilityAddTraits(.isHeader)
                .accessibilityIdentifier("surprise.name")
                .modifier(line(1))
            Text(verbatim: Discovery.facts(title, detail, today: today))
                .font(MiraFont.footnote)
                .foregroundStyle(Palette.muted)
                .modifier(line(2))
            if let overview = title.overview {
                Text(verbatim: overview)
                    .font(MiraFont.body)
                    .foregroundStyle(Palette.ink.opacity(0.9))
                    .lineLimit(3)
                    .modifier(line(3))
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
            .modifier(line(4))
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
            .modifier(line(5))
            // It does not rise: the poster flies to its place there.
            earlierDraws(client)
                .modifier(line(5, rises: false))
        }
        .padding(.horizontal, 20)
        .padding(.bottom, 20)
    }

    /// The result's lines come one after another, and go together.
    private func line(_ index: Int, rises: Bool = true) -> SurpriseLine {
        SurpriseLine(shown: words, delay: Double(index) * SurpriseWall.wordsApart, rises: rises)
    }

    /// The last draws, the newest last and ringed while it is the one shown; a tap shows one again. From the first draw on
    /// (its poster lands there), named once there are two.
    private func earlierDraws(_ client: JellyfinClient) -> some View {
        HStack(spacing: 8) {
            if earlier.count >= 2 {
                Text(verbatim: Surprise.earlierDraws)
                    .font(MiraFont.footnote)
                    .foregroundStyle(Palette.muted)
            }
            Spacer(minLength: 0)
            ForEach(earlier, id: \.title.key) { draw in
                let current = draw.title.key == shown?.title.key
                Button {
                    if !current { chosen = draw; draws += 1 }
                } label: {
                    RemoteImage(url: client.tmdbImage(draw.title.poster, width: Discovery.size(44 * displayScale)), label: "", width: 44, authorization: client.authorization)
                        .frame(width: 44, height: 64)
                        .background(Palette.raised)
                        .clipShape(.rect(cornerRadius: Radius.small, style: .continuous))
                        .onGeometryChange(for: CGRect.self) { $0.frame(in: .global) } action: { places[draw.title.key] = $0 }
                        .padding(2)
                        .overlay { RoundedRectangle(cornerRadius: Radius.small + 2, style: .continuous).strokeBorder(current ? Palette.ink : .clear, lineWidth: 2) }
                        // At once: its poster is the one on its way.
                        .animation(nil) { $0.opacity(current && flying ? 0 : 1) }
                }
                .buttonStyle(.plain)
                .accessibilityLabel(Text(verbatim: draw.title.name))
                .accessibilityAddTraits(current ? .isSelected : [])
            }
        }
        .padding(.top, 8)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier(earlier.count >= 2 ? "surprise.earlier" : "surprise.first")
    }

    // MARK: « Not my kind »

    private func refuse(_ draw: SurpriseDraw, _ client: JellyfinClient) async {
        let key = draw.title.key
        refused = (refused ?? []).filter { $0 != key } + [key]
        seen.removeAll { $0.title.key == key }
        draws += 1
        if let kept = try? await client.setNotMyKind(key, refused: true) {
            refused = kept
            // Said once the next title is there: during the draw it would cover its words.
            _ = await wait(8, since: Date(), until: { played == draws })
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

/// What a draw waits for before its wall goes out.
@MainActor private final class SurpriseLoads {
    var posters = false, drawn = false, backdrop = false
}

/// A line of the drawn title: it fades in and rises a little, after the ones above it; it goes with them, at once.
private struct SurpriseLine: ViewModifier {
    let shown: Bool
    let delay: Double
    let rises: Bool

    func body(content: Content) -> some View {
        content
            .opacity(shown ? 1 : 0)
            .motion(shown ? .surpriseSoft(SurpriseWall.wordFade).delay(delay) : .linear(duration: SurpriseWall.wordsOut), value: shown)
            .offset(y: shown || !rises ? 0 : Motion.rise)
            .motion(!shown ? nil : .surpriseOut(SurpriseWall.wordRise).delay(delay), value: shown)
    }
}

private extension Animation {
    /// Windows' QuadraticEase out (`Motion.Soft`) and CubicEase out (`Motion.EaseOut`).
    static func surpriseSoft(_ duration: Double) -> Animation { .timingCurve(0.5, 1, 0.89, 1, duration: duration) }
    static func surpriseOut(_ duration: Double) -> Animation { .timingCurve(0.33, 1, 0.68, 1, duration: duration) }
}
