import SwiftUI
import UIKit

/// A title's page, in the order it is used: the picture with the title on it, what it is in one line, Play beside
/// Favorite, Watched and « … », the languages on one quiet line, the summary in three lines, then a series' seasons and
/// episodes, its cast and crew (each opening their page), and the genres at the end. A series plays its next episode.
struct TitleView: View {
    let route: TitleRoute
    @Environment(AppModel.self) private var app
    @Environment(\.displayScale) private var displayScale
    @Environment(\.openURL) private var openURL
    @State private var item: Item
    @State private var width: CGFloat = 402
    /// Scrolled past the picture: the bar then shows the title's name and its own edge, which over the picture
    /// would only veil it.
    @State private var pastArtwork = false
    /// Jellyfin answered for this title (its files, its next episode): until then Play and the languages keep their
    /// place without changing the page's height.
    @State private var loaded = false
    /// Jellyfin did not answer for this title (no network, the server away): said with « Try again », and asked again
    /// once a way to Jellyfin is found (audit I4).
    @State private var failure: Error?
    /// What Play plays: the title, or a series' next episode.
    @State private var next: Item?
    /// Every episode watched: Play starts the series again from its first (« Watch again », as Windows and the Mac).
    @State private var again = false
    /// The room the title takes on the server (StorageSize), once Jellyfin answered.
    @State private var size: Int64?
    /// A series' seasons, counted once read (ItemText.seasons).
    @State private var seasons: Int?
    @State private var audioIndex: Int?
    @State private var subtitleIndex: Int?
    /// « Watch together » opened from « … ».
    @State private var showsTogether = false
    @State private var showsPlayOn = false
    /// « Add to a collection… » opened from « … ».
    @State private var showsCollections = false
    /// How far the title was watched when Favorite or Watched was touched, until Play: a progress line that goes then
    /// fades out keeping its room, so nothing under it moves (Watched takes it away).
    @State private var held: HeldProgress?
    /// The rows under the page (its collection, its studio, a film's bonus, more like it), once Jellyfin answered.
    @State private var rows = TitleRows()
    /// On screen (not under a page opened from it): a title stopped or marked reads it again at once; a page under
    /// another one is read again by `.task` when it shows again (every page open in every tab was read again in full at
    /// each playback).
    @State private var shown = false
    /// Readings started: only the latest one's answer is kept (one after the player closed and one after Favorite can
    /// cross).
    @State private var readings = 0
    /// Bumped by each reading after a playback: the season shown is read again with it (EpisodeList).
    @State private var round = 0
    /// A series' season shown with its episodes (or none to show): its size, all its episodes with their files, is
    /// asked only then, never in their way.
    @State private var episodesShown = false
    /// « My list » on an anime's page: what the lists are asked about (a film, or the season shown), and what they say.
    @State private var animeAsk: AnimeAsk?
    @State private var anime: AnimeFound?
    /// The round buttons beside Play, growing with the text.
    @ScaledMetric(relativeTo: .body) private var side: CGFloat = 48

    init(route: TitleRoute) {
        self.route = route
        _item = State(initialValue: route.item)
        _animeAsk = State(initialValue: route.item.type == "Movie" ? AnimeAsk(itemId: route.item.id, name: route.item.name ?? "", season: nil, episode: 1) : nil)
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 0) {
                artwork
                VStack(alignment: .leading, spacing: 18) {
                    header
                    actions
                    if let failure, !loaded {
                        Group {
                            if Hiccup.isGone(failure) {
                                // Deleted since the card was drawn: asking again finds nothing.
                                EmptyState(symbol: "film.stack", title: Text("This title is no longer on Jellyfin"), text: Text("It was removed from your library."))
                            } else {
                                PageFailure(error: failure) { await load() }
                            }
                        }
                        .frame(maxWidth: .infinity)
                        .accessibilityElement(children: .contain)
                        .accessibilityIdentifier("title.failure")
                    }
                    if let playable { TrackLine(playable: playable, loaded: loaded, audioIndex: $audioIndex, subtitleIndex: $subtitleIndex) }
                    if let anime { AnimeLine(found: anime) }
                    if app.together.group != nil, let playable { TogetherSection(item: playable) }
                    else if !app.together.open.isEmpty { TogetherOpen() }
                    let overview = OverviewText.plain(item.overview)
                    if !overview.isEmpty {
                        // Three lines, then « More »: a series' episodes come right under it.
                        ClampedText(text: overview, lines: 3)
                            .font(MiraFont.body)
                            .foregroundStyle(Palette.ink.opacity(0.92))
                            .lineSpacing(2)
                    }
                    if item.isSeries {
                        EpisodeList(series: item, next: next, ready: loaded, round: round, episodesShown: { episodesShown = true }, seasonsRead: { seasons = ItemText.seasons($0) }, seasonShown: { animeAsk = $0 }).padding(.top, 6)
                    }
                    let credits = Credits.of(item)
                    if !credits.isEmpty { CreditsRow(credits: credits) }
                    genres
                }
                .padding(.horizontal, 20)
                // Over the picture's fading bottom: the name sits on the film, not under it.
                .padding(.top, hasBackdrop ? -64 : 4)
                .padding(.bottom, 40)
                .frame(maxWidth: 720, alignment: .leading)
                // Across the whole width, each row scrolling sideways: they come once asked, after the page.
                TitleRowsView(rows: rows, title: item, width: width)
                    .padding(.bottom, rows == TitleRows() ? 0 : 40)
            }
        }
        .scrollIndicators(.hidden)
        .foldsTabBar()
        .ignoresSafeArea(edges: .top)
        .onScrollGeometryChange(for: Bool.self) { geometry in
            // The title reaching the bars: from there the bar has its edge and the title's name.
            geometry.contentOffset.y + geometry.contentInsets.top > artworkHeight - (hasBackdrop ? 64 : -4) - bars
        } action: { _, past in
            withAnimation(.easeOut(duration: 0.2)) { pastArtwork = past }
        }
        .scrollEdgeEffectHidden(!pastArtwork, for: .top)
        .background(Palette.bg)
        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = $0 }
        .navigationTitle(item.name ?? "")
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .principal) {
                Text(verbatim: item.name ?? "")
                    .font(MiraFont.headline)
                    .foregroundStyle(Palette.ink)
                    .lineLimit(1)
                    .opacity(pastArtwork ? 1 : 0)
                    .accessibilityHidden(!pastArtwork)
            }
        }
        .navigationDestination(for: GenreRoute.self) { route in LibraryView(kind: route.kind, genre: route.genre) }
        .navigationDestination(for: PersonRoute.self) { route in PersonView(route: route) }
        .sheet(isPresented: $showsTogether) { TogetherSheet() }
        .sheet(isPresented: $showsPlayOn) {
            if let playable { PlayOnSheet(item: playable) }
        }
        .sheet(isPresented: $showsCollections) { CollectionSheet(item: item) }
        .task { app.collectionRightsNeeded() }
        .modifier(AnimeLineReader(ask: animeAsk, found: $anime))
        .task(id: route.item.id) { await load() }
        // A title stopped or marked: read again in place, what is shown stays until the new answer; under another page,
        // the `.task` above reads it again when it shows (as it runs at each appearance), its season with it.
        .onChange(of: app.playback) {
            if shown { Task { await refresh() } }
        }
        .onAppear { shown = true }
        .onDisappear { shown = false }
        // The season's episodes on screen: a series' size now.
        .onChange(of: episodesShown) { _, on in
            guard on, loaded, item.isSeries, let client = app.client else { return }
            let title = item
            Task { await loadSize(title, client) }
        }
        // A way to Jellyfin found again: a page that could not be read is asked again.
        .onChange(of: app.way) { _, way in
            if way != nil, failure != nil { Task { await load() } }
        }
    }

    /// The series of an episode, the title (its logo when Jellyfin has one), what it is in one line, how far it was
    /// watched.
    @ViewBuilder private var header: some View {
        VStack(alignment: .leading, spacing: 10) {
            if !hasBackdrop, let client = app.client, let poster = Artwork.of(item, .poster) {
                // No wide picture in Jellyfin (a home video, a film without metadata): its poster, as on the wide page
                // of Mira web.
                RemoteImage(url: client.imageURL(poster, width: 140, scale: displayScale), blurHash: poster.blurHash, label: item.name ?? "", width: 140)
                    .frame(width: 140, height: 210)
                    .clipShape(.rect(cornerRadius: Radius.card, style: .continuous))
                    .overlay { RoundedRectangle(cornerRadius: Radius.card, style: .continuous).strokeBorder(.white.opacity(0.06)) }
                    .accessibilityHidden(true)
                    .padding(.bottom, 4)
            }
            if item.isEpisode, let series = item.seriesName, let seriesId = item.seriesId {
                // The series' page, from one of its episodes.
                NavigationLink(value: TitleRoute(item: Self.series(of: item, id: seriesId, name: series), source: "series-\(seriesId)")) {
                    HStack(spacing: 4) {
                        Text(verbatim: series)
                        Image(systemName: "chevron.right").font(.caption.weight(.bold)).accessibilityHidden(true)
                    }
                    .font(MiraFont.headline)
                    .foregroundStyle(Palette.muted)
                }
                .buttonStyle(.plain)
                .accessibilityHint(Text("Opens the show"))
            }
            if !item.isEpisode, let client = app.client, let logo = Artwork.of(item, .logo) {
                LogoImage(url: client.imageURL(logo, width: 280, scale: displayScale), name: heading)
                    .frame(maxWidth: min(280, width * 0.72), maxHeight: 88, alignment: .bottomLeading)
                    .accessibilityAddTraits(.isHeader)
                    .accessibilityIdentifier("title.name")
            } else {
                Text(heading)
                    .font(MiraFont.title)
                    .foregroundStyle(Palette.ink)
                    .fixedSize(horizontal: false, vertical: true)
                    .shadow(color: .black.opacity(hasBackdrop ? 0.5 : 0), radius: 8)
                    .accessibilityAddTraits(.isHeader)
                    .accessibilityIdentifier("title.name")
            }
            let meta = ItemText.facts(item, size: size, seasons: seasons)
            if !meta.isEmpty {
                Text(meta).font(MiraFont.subheadline).foregroundStyle(Palette.muted)
            }
            if let watched = TitleDates.watchedOn(item) {
                Text(watched).font(MiraFont.footnote).foregroundStyle(Palette.muted).accessibilityIdentifier("title.watchedOn")
            }
            let progress = ItemText.progress(item)
            if progress > 0 || held != nil {
                let shown = progress > 0 ? HeldProgress(value: progress, left: ItemText.remaining(item)) : held
                HStack(spacing: 12) {
                    ProgressLine(value: shown?.value ?? 0).frame(maxWidth: 160)
                    if let left = shown?.left {
                        Text(left).font(MiraFont.footnote).foregroundStyle(Palette.muted)
                    }
                }
                .opacity(progress > 0 ? 1 : 0)
                .animation(.easeOut(duration: 0.2), value: progress > 0)
                .accessibilityHidden(progress == 0)
            }
        }
    }

    /// Play, wide; beside it Favorite, Watched and « … » (From the beginning, the sleep timer, Watch together), round:
    /// one row of what a title does. At the largest text sizes, Play alone on its line.
    @ViewBuilder private var actions: some View {
        ViewThatFits(in: .horizontal) {
            HStack(spacing: 8) { playButton.layoutPriority(1); TitleActions(item: $item, touching: hold); keepButton; moreMenu }
            // The round buttons grow with the text up to the largest size outside Accessibility: beyond, four of them were
            // wider than the screen and pushed the whole page off both edges (recette I14).
            VStack(alignment: .leading, spacing: 12) {
                playButton
                HStack(spacing: 8) { TitleActions(item: $item, touching: hold); keepButton; moreMenu }
                    .dynamicTypeSize(...DynamicTypeSize.xxxLarge)
            }
        }
        .onChange(of: playable?.id) {
            audioIndex = nil
            subtitleIndex = nil
        }
    }

    /// Play (Resume, « Play S1 · E3 » for a series); held in place, without its words, until Jellyfin answered.
    @ViewBuilder private var playButton: some View {
        if let playable {
            Button {
                start(playable, fromStart: false)
            } label: {
                HStack(spacing: 8) {
                    Image(systemName: "play.fill")
                    Text(playLabel(playable, resume: ItemText.resumable(playable))).font(MiraFont.headline).lineLimit(1).minimumScaleFactor(0.8)
                }
                .foregroundStyle(Palette.onAccent)
                .frame(maxWidth: .infinity, minHeight: 36)
            }
            .buttonStyle(.glassProminent)
            .accessibilityIdentifier("title.play")
        } else {
            Button {} label: {
                HStack(spacing: 8) {
                    Image(systemName: "play.fill")
                    Text("Play").font(MiraFont.headline)
                }
                .foregroundStyle(Palette.onAccent)
                .frame(maxWidth: .infinity, minHeight: 36)
            }
            .buttonStyle(.glassProminent)
            .disabled(true)
        }
    }

    /// « Keep on this iPhone », for a film or an episode (a series keeps its episodes, season by season).
    @ViewBuilder private var keepButton: some View {
        if !item.isSeries, item.isEpisode || item.type == "Movie", app.party.guest == nil { KeepButton(item: item) }
    }

    /// « … »: what a title does less often, in one menu.
    private var moreMenu: some View {
        Menu {
            if let playable, ItemText.resumable(playable) {
                Button {
                    start(playable, fromStart: true)
                } label: {
                    Label("From the beginning", systemImage: "backward.end.fill")
                }
                .accessibilityIdentifier("title.fromStart")
            }
            trailerButton
            SleepPicker(episode: playable?.isEpisode == true)
            Button {
                showsTogether = true
            } label: {
                Label("Watch together", systemImage: "person.2.fill")
            }
            .accessibilityIdentifier("title.together")
            // Jellyfin's remote control: on Mira for Windows or Mac, or a Jellyfin app on a TV (RemoteViews).
            if playable != nil, app.party.guest == nil {
                Button {
                    showsPlayOn = true
                } label: {
                    Label("Play on…", systemImage: "tv.and.mediabox")
                }
                .accessibilityIdentifier("title.playOn")
            }
            if TitleCollections.holds(item), app.managesCollections {
                Button {
                    showsCollections = true
                } label: {
                    Label("Add to a collection…", systemImage: "rectangle.stack.badge.plus")
                }
                .accessibilityIdentifier("title.collection")
            }
        } label: {
            Image(systemName: "ellipsis").font(.body.weight(.bold)).foregroundStyle(Palette.ink).frame(width: side, height: side).contentShape(.circle)
        }
        .buttonStyle(.plain)
        .glassEffect(.regular.interactive(), in: .circle)
        .accessibilityLabel(Text("More"))
        .accessibilityIdentifier("title.more")
    }

    /// « Trailer » (Trailers): the one kept on the server in Mira's player; one on the web in Safari, its label saying so
    /// before the touch.
    @ViewBuilder private var trailerButton: some View {
        switch Trailers.source(item) {
        case .jellyfin:
            Button {
                Task { await playTrailer() }
            } label: {
                Label("Trailer", systemImage: "play.rectangle")
            }
            .accessibilityIdentifier("title.trailer")
        case .web:
            if let link = Trailers.webLink(item) {
                Button {
                    openURL(link)
                } label: {
                    Label("Trailer on \(Trailers.site(link))", systemImage: "safari")
                }
                .accessibilityHint(Text("Opens in Safari"))
                .accessibilityIdentifier("title.trailer")
            }
        case .none:
            EmptyView()
        }
    }

    private func playTrailer() async {
        guard let client = app.client else { return }
        do {
            if let trailer = try await client.localTrailers(item.id).first { app.start(trailer, fromStart: true) }
        } catch JellyfinError.unauthorized {} catch {
            app.actionMessage = Messages.text(error)
        }
    }

    /// The genres, each opening Movies or Shows with only that genre, as on Mira web: at the end, after what to watch.
    @ViewBuilder private var genres: some View {
        if let genres = item.genres, !genres.isEmpty, !item.isEpisode {
            ScrollView(.horizontal) {
                HStack(spacing: 8) {
                    ForEach(genres, id: \.self) { genre in
                        NavigationLink(value: GenreRoute(kind: item.isSeries ? .shows : .movies, genre: genre)) {
                            Text(verbatim: genre)
                                .font(MiraFont.footnote)
                                .foregroundStyle(Palette.ink)
                                .padding(.horizontal, 12)
                                .padding(.vertical, 7)
                                .background(Palette.raised, in: .capsule)
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
            .scrollIndicators(.hidden)
            .padding(.top, 6)
            .accessibilityLabel(Text("Genres"))
        }
    }

    private func load(sizing: Bool = true) async {
        guard let client = app.client else { return }
        readings += 1
        let reading = readings
        do {
            let fresh: Item
            var start: (item: Item?, again: Bool)?
            if route.item.isSeries {
                // A series' page: where to start only needs its id, so both are asked together.
                async let asked = client.item(route.item.id)
                async let begun = client.seriesStart(series: route.item.id)
                fresh = try await asked
                start = try await begun
            } else {
                fresh = try await client.item(route.item.id)
                if fresh.isSeries { start = try await client.seriesStart(series: fresh.id) }
            }
            // A later reading started meanwhile (Favorite touched as the player closed): its answer, not this older one.
            guard reading == readings else { return }
            if let start {
                next = start.item
                again = start.again
            }
            item = fresh
            loaded = true
            failure = nil
        } catch JellyfinError.unauthorized {} catch is CancellationError {} catch {
            guard reading == readings else { return }
            failure = error
        }
        // The groups open on Jellyfin (one to join shows under Play), beside the rows; the rows, then the room it takes on
        // the server: never waited for (a long anime's list), each one optional. A series' size waits for its season's
        // episodes on screen (`episodesShown`), and a reading after a playback leaves the size as it is.
        guard loaded, let client = app.client else {
            await refreshGroups()
            return
        }
        let title = item
        async let groups: Void = refreshGroups()
        async let found: Void = loadRows(title, client)
        if sizing, !title.isSeries || episodesShown { await loadSize(title, client) }
        await found
        await groups
    }

    /// Read again after a playback (a title stopped or marked, the next episode): the title and where a series starts,
    /// the season shown, the rows (their posters' marks); not its size, which a playback leaves as it is.
    private func refresh() async {
        round += 1
        await load(sizing: false)
    }

    private func refreshGroups() async {
        if app.together.group == nil { await app.together.refresh() }
    }

    /// The room the title takes on the server (StorageSize, kept 30 min).
    private func loadSize(_ title: Item, _ client: JellyfinClient) async {
        let found = await StorageSize.size(of: title, client: client)
        guard title.id == item.id else { return }
        size = found
    }

    /// Its collection, more from its studio, a film's bonus videos and more like it, asked together; one that fails
    /// is not shown, the page stays as it is. Films and series only (Windows asks them for these too).
    private func loadRows(_ title: Item, _ client: JellyfinClient) async {
        guard title.type == "Movie" || title.isSeries else { return }
        let grouped = ShelfGrouping.shared.shelf(client, holding: title.id)
        let known = ShelfGrouping.shared.knownChoices(client)
        async let saga = Self.collectionRow(title.id, grouped: grouped, known: known, client)
        async let studio = try? client.studioTitles(title)
        async let extras = Self.filmExtras(title, client)
        async let similar = try? client.similar(title.id)
        let shown = TitleRows.shown(titleId: title.id, saga: await saga, studio: (await studio) ?? nil, extras: await extras, similar: (await similar) ?? [])
        guard !Task.isCancelled, title.id == item.id else { return }
        if shown != rows { rows = shown }
    }

    /// The collection's row (CollectionShelf.rowOf): the one the library groups it under, with its titles, without
    /// asking; else the one Jellyfin names (none before 12.1). Its other titles in the order chosen on its page.
    private static func collectionRow(_ id: String, grouped: CollectionShelf.Shelf?, known: [String: CollectionShelf.Choice]?, _ client: JellyfinClient) async -> Saga? {
        var asked: Saga?
        if grouped == nil {
            asked = (try? await client.saga(of: id)) ?? nil
            if asked == nil { return nil }
        }
        // The order alone: without it, the order they came out.
        var choices = known
        if choices == nil { choices = try? await client.shelfChoices() }
        let row = CollectionShelf.rowOf(id, grouped: grouped, asked: asked, choices: choices)
        // The collection's page then opens with its titles at once when the library knows them.
        if let grouped, let row { return Saga(box: CollectionShelf.card(grouped), items: row.items) }
        return row
    }

    /// A film's bonus videos (a series' are behind the chip « Extras » of its episodes): asked only when it has some.
    private static func filmExtras(_ title: Item, _ client: JellyfinClient) async -> [Item] {
        guard title.type == "Movie", (title.specialFeatureCount ?? 0) > 0 else { return [] }
        return (try? await client.extras(title.id)) ?? []
    }

    private var heading: String {
        guard item.isEpisode else { return item.name ?? "" }
        return [ItemText.episodeCode(item), item.name ?? ""].filter { !$0.isEmpty }.joined(separator: " · ")
    }

    /// The bars' height over the page: the status bar and the navigation bar's back button.
    private var bars: CGFloat {
        _ = width
        let scene = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first
        return max(20, scene?.keyWindow?.safeAreaInsets.top ?? 0) + 44
    }

    /// A wide picture of the title (an episode's own, when its series has no backdrop); never a poster cut to 16:9.
    private var heroArt: Artwork? { Artwork.of(item, .backdrop) ?? (item.isEpisode ? Artwork.of(item, .wide) : nil) }

    /// A page opened from a bare title (a series from one of its episodes, before Jellyfin answered): the picture's room
    /// kept, so that nothing is pushed down when it comes (audit I3).
    private var hasBackdrop: Bool { heroArt != nil || (!loaded && route.item.imageTags == nil && route.item.backdropImageTags == nil) }

    /// A series opened from one of its episodes: with the pictures the episode already names (its series' backdrop, logo
    /// and poster), so that its page opens with them, as it will stay.
    static func series(of episode: Item, id: String, name: String) -> Item {
        var series = Item(id: id, name: name, type: "Series")
        var tags: [String: String] = [:]
        if episode.parentBackdropItemId == id { series.backdropImageTags = episode.parentBackdropImageTags }
        if episode.parentLogoItemId == id, let logo = episode.parentLogoImageTag { tags["Logo"] = logo }
        if let poster = episode.seriesPrimaryImageTag { tags["Primary"] = poster }
        if !tags.isEmpty { series.imageTags = tags }
        series.imageBlurHashes = episode.imageBlurHashes
        return series
    }

    /// The picture from the top of the screen: the bars over it, then 16:9 across the page (560 points at most).
    private var artworkHeight: CGFloat { hasBackdrop ? bars + min(width * 9 / 16, 560 - bars) : bars + 8 }

    /// The backdrop from the top of the screen, filling its height (its sides cut a little rather than a band of
    /// blur above it): darkened under the bars so that the back button reads, faded into the page at its bottom, where
    /// the title sits. Pulled down, it grows.
    @ViewBuilder private var artwork: some View {
        let height = artworkHeight
        if let client = app.client, let art = heroArt {
            let drawn = min(max(width, height * 16 / 9), 1920 / max(1, displayScale))
            RemoteImage(url: client.imageURL(art, width: drawn, scale: displayScale), blurHash: art.blurHash, width: drawn)
                .frame(width: max(width, height * 16 / 9), height: height)
                .frame(width: width, height: height)
                .overlay {
                    // Eased: no edge where the fade starts or ends.
                    LinearGradient(stops: [
                        .init(color: .black.opacity(0.45), location: 0),
                        .init(color: .black.opacity(0.18), location: 0.16),
                        .init(color: .clear, location: 0.32),
                        .init(color: .clear, location: 0.46),
                        .init(color: Palette.bg.opacity(0.22), location: 0.58),
                        .init(color: Palette.bg.opacity(0.55), location: 0.7),
                        .init(color: Palette.bg.opacity(0.82), location: 0.82),
                        .init(color: Palette.bg.opacity(0.96), location: 0.93),
                        .init(color: Palette.bg, location: 1),
                    ], startPoint: .top, endPoint: .bottom)
                }
                .clipped()
                .stretchesWhenPulled(height: height)
                .accessibilityHidden(true)
        } else {
            Color.clear.frame(height: height)
        }
    }

    /// The film or episode Play plays.
    private var playable: Item? { item.isSeries ? next : item }

    /// Favorite or Watched touched: the progress line, if one is shown, keeps its room until Play.
    private func hold() {
        let progress = ItemText.progress(item)
        if held == nil, progress > 0 { held = HeldProgress(value: progress, left: ItemText.remaining(item)) }
    }

    /// Play: alone, or for the group this iPhone is in (AppModel.start: its own title joined where it is; another one
    /// asked first).
    private func start(_ playable: Item, fromStart: Bool) {
        held = nil
        app.start(playable, fromStart: fromStart, audioIndex: audioIndex, subtitleIndex: subtitleIndex)
    }

    private func playLabel(_ playable: Item, resume: Bool) -> String {
        if app.together.group != nil {
            let code = item.isSeries ? ItemText.episodeCode(playable) : ""
            let resumeAt = resume ? Double(playable.userData?.playbackPositionTicks ?? 0) / Double(ItemText.ticksPerSecond) : 0
            return SyncRules.groupPlayLabel(code: code, resumeAt: resumeAt, groupTitle: app.together.queue?.itemId == playable.id)
        }
        if item.isSeries {
            let code = ItemText.episodeCode(playable)
            if !resume, again { return String(localized: "Watch again") }
            return resume ? String(localized: "Resume \(code)") : String(localized: "Watch \(code)")
        }
        return resume ? String(localized: "Resume") : String(localized: "Play")
    }
}

/// Movies or Shows with one genre only, opened from a title's page.
struct GenreRoute: Hashable {
    let kind: LibraryView.Kind
    let genre: String
}

/// The languages a title starts in, on one quiet line under Play (Apple's player cannot change a conversion's audio):
/// Audio and Subtitles, a menu each, the file's tracks by Mira's names; what Settings and the series' last episodes chose
/// until another is picked here, kept then for the next episodes. The sleep timer joins the line once set. The line
/// keeps its height while Jellyfin has not said the file's tracks.
struct TrackLine: View {
    let playable: Item
    let loaded: Bool
    @Binding var audioIndex: Int?
    @Binding var subtitleIndex: Int?
    @Environment(AppModel.self) private var app

    var body: some View {
        ViewThatFits(in: .horizontal) {
            HStack(spacing: 20) { menus; Spacer(minLength: 0); SleepStatus() }
            VStack(alignment: .leading, spacing: 10) { menus; SleepStatus() }
        }
        .frame(minHeight: 30)
    }

    @ViewBuilder private var menus: some View {
        if let source = playable.ownSource {
            // What will play: chosen here, else the series' last tracks or the languages of Settings.
            let preferences = app.preferences
            let auto = TrackChoice.choose(source, memory: preferences.tracks(for: playable.seriesId),
                                          audioOrder: preferences.audioOrder, subtitleOrder: preferences.subtitleOrder)
            TrackMenus(source: source, audioIndex: Binding(get: { audioIndex ?? auto.audio }, set: { index in
                audioIndex = index
                remember(source, audio: index, subtitle: subtitleIndex ?? auto.subtitle)
            }), subtitleIndex: Binding(get: { subtitleIndex ?? auto.subtitle }, set: { index in
                subtitleIndex = index
                remember(source, audio: audioIndex ?? auto.audio, subtitle: index)
            }))
        } else if !loaded {
            HStack(spacing: 20) {
                Capsule().fill(Palette.raised).frame(width: 96, height: 14)
                Capsule().fill(Palette.raised).frame(width: 120, height: 14)
            }
            .accessibilityHidden(true)
        }
    }

    /// Tracks chosen for an episode: the series' next episodes start with the same languages, on every device.
    private func remember(_ source: MediaSource, audio: Int?, subtitle: Int?) {
        guard let series = playable.seriesId else { return }
        app.preferences.remember(TrackChoice.memory(source, audio: audio, subtitle: subtitle), for: series)
    }
}

/// Audio and Subtitles: a menu each, read as a line of text with its symbol and a chevron, not two more buttons.
struct TrackMenus: View {
    let source: MediaSource
    @Binding var audioIndex: Int?
    @Binding var subtitleIndex: Int?

    var body: some View {
        let audio = source.audio, subtitles = source.subtitles
        let audioNames = TrackNames.names(audio), subtitleNames = TrackNames.names(subtitles)
        if audio.count > 1 {
            let current = audioIndex ?? source.defaultAudioStreamIndex ?? audio.first?.index
            Menu {
                Picker("Audio", selection: Binding(get: { current ?? -1 }, set: { audioIndex = $0 })) {
                    ForEach(audio, id: \.index) { stream in
                        Text(verbatim: audioNames[stream.index] ?? "").tag(stream.index)
                    }
                }
            } label: {
                TrackLabel(symbol: "speaker.wave.2.fill", text: current.flatMap { audioNames[$0] } ?? String(localized: "Audio"))
            }
            .buttonStyle(.plain)
            .accessibilityLabel(Text("Audio"))
            .accessibilityValue(Text(verbatim: current.flatMap { audioNames[$0] } ?? ""))
            .accessibilityIdentifier("title.audio")
        }
        if !subtitles.isEmpty {
            let current = subtitleIndex ?? source.defaultSubtitleStreamIndex ?? -1
            let name = current >= 0 ? subtitleNames[current] : nil
            Menu {
                Picker("Subtitles", selection: Binding(get: { current }, set: { subtitleIndex = $0 })) {
                    Text("Off").tag(-1)
                    ForEach(subtitles, id: \.index) { stream in
                        Text(verbatim: subtitleNames[stream.index] ?? "").tag(stream.index)
                    }
                }
            } label: {
                TrackLabel(symbol: "captions.bubble.fill", text: name ?? String(localized: "Subtitles off"))
            }
            .buttonStyle(.plain)
            .accessibilityLabel(Text("Subtitles"))
            .accessibilityValue(Text(verbatim: name ?? String(localized: "Off")))
            .accessibilityIdentifier("title.subtitles")
        }
    }
}

private struct TrackLabel: View {
    let symbol: String
    let text: String

    var body: some View {
        HStack(spacing: 6) {
            Image(systemName: symbol).font(.footnote).foregroundStyle(Palette.muted)
            Text(verbatim: text).font(MiraFont.subheadline).foregroundStyle(Palette.ink).lineLimit(1)
            Image(systemName: "chevron.down").font(.caption2.weight(.bold)).foregroundStyle(Palette.muted)
        }
        .padding(.vertical, 6)
        .contentShape(.rect)
    }
}

/// The progress line of a title as it was when Favorite or Watched was touched.
private struct HeldProgress {
    let value: Double
    let left: String?
}
