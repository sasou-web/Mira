import SwiftUI

/// AniList's or MyAnimeList's sign, drawn as its letters on its own colour (no logo file, no picture asked to the site):
/// the brand's colours, the only ones here that are not Mira's palette.
struct SiteMark: View {
    let site: String
    let size: CGFloat

    var body: some View {
        let mal = site == AnimeSites.mal
        HStack(spacing: 0) {
            Text(verbatim: mal ? "MAL" : "A").foregroundStyle(.white)
            if !mal { Text(verbatim: "L").foregroundStyle(Color(hex: 0x3DB4F2)) }
        }
        .font(.custom("Nunito-ExtraBold", fixedSize: size * (mal ? 0.35 : 0.5)))
        .frame(width: size, height: size)
        .background(mal ? Color(hex: 0x2E51A2) : Color(hex: 0x0B1622), in: .rect(cornerRadius: size * 0.24, style: .continuous))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(verbatim: AnimeSites.name(site)))
    }
}

/// What a list asks: its lead in bold, the rest, its button.
struct AnimeBanner: View {
    let words: (lead: String, text: String)
    var action: Action?

    /// Its button. Not a tuple: swiftc 6.2 and 6.3 crash on an optional one that holds a closure.
    struct Action {
        let title: String
        let act: @MainActor () -> Void
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .firstTextBaseline, spacing: 10) {
                Image(systemName: "exclamationmark.triangle.fill").font(.footnote).foregroundStyle(Palette.warning).accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 4) {
                    Text(verbatim: words.lead).font(MiraFont.headline).foregroundStyle(Palette.ink)
                    if !words.text.isEmpty { Text(verbatim: words.text).font(MiraFont.footnote).foregroundStyle(Palette.muted) }
                }
                .fixedSize(horizontal: false, vertical: true)
                .accessibilityElement(children: .combine)
            }
            if let action {
                Button(action: action.act) { Text(verbatim: action.title).font(MiraFont.callout) }
                    .buttonStyle(.glass)
                    .accessibilityIdentifier("anime.banner.act")
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("anime.banner")
    }
}

/// « Anime lists » in Settings, with what it says of the lists: connected, or asking something.
struct AnimeListsRow: View {
    @Environment(AppModel.self) private var app

    var body: some View {
        let state = app.lists.state
        HStack(spacing: 14) {
            Image(systemName: "checklist").font(.body).foregroundStyle(Palette.ink).frame(width: 26).accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 3) {
                Text(verbatim: AnimeText.title).font(MiraFont.body).foregroundStyle(Palette.ink)
                Text(verbatim: line(state)).font(MiraFont.footnote).foregroundStyle(Palette.muted).fixedSize(horizontal: false, vertical: true)
            }
            if let state, !state.connected.isEmpty {
                Spacer(minLength: 0)
                Circle().fill(state.asks ? Palette.warning : Palette.success).frame(width: 7, height: 7).accessibilityHidden(true)
            }
        }
        .padding(.vertical, 2)
        .accessibilityElement(children: .combine)
    }

    private func line(_ state: AnimeState?) -> String {
        guard let state, !state.connected.isEmpty else { return AnimeText.about }
        if let asking = state.connected.lazy.compactMap({ AnimeText.banner($0, state.sites) }).first { return asking.lead }
        return state.connected.map { AnimeSites.name($0.site) }.joined(separator: " · ")
    }
}

/// Settings → Anime lists: AniList and MyAnimeList connected (on the server, for this account), what is ticked while one
/// watches, what was sent lately with its « Undo ».
struct AnimeListsView: View {
    @Environment(AppModel.self) private var app
    @Environment(\.openURL) private var openURL
    @State private var allSent = false
    @State private var client = ""
    @State private var leaving: String?
    @State private var busy = false

    var body: some View {
        let lists = app.lists
        List {
            if lists.old {
                words(AnimeText.oldExtension, symbol: "arrow.triangle.2.circlepath")
            } else if let state = lists.state {
                content(state)
            } else if let problem = lists.problem {
                Section {
                    words(problem, symbol: "wifi.exclamationmark")
                    Button { Task { await lists.read() } } label: { Text(verbatim: AnimeText.again) }.accessibilityIdentifier("anime.retry")
                }
                .listRowBackground(Palette.surface)
            } else {
                HStack(spacing: 10) {
                    ProgressView()
                    Text(verbatim: AnimeText.reading).foregroundStyle(Palette.muted)
                }
                .listRowBackground(Palette.surface)
            }
        }
        .font(MiraFont.body)
        .scrollContentBackground(.hidden)
        .foldsTabBar()
        .background(Palette.bg)
        .navigationTitle(Text(verbatim: AnimeText.title))
        .navigationBarTitleDisplayMode(.inline)
        .animation(.easeOut(duration: 0.2), value: lists.state?.connected.map(\.site))
        .task { await lists.read() }
        .refreshable { await lists.read() }
        .confirmationDialog(Text(verbatim: leaving.map { AnimeSites.name($0) } ?? ""), isPresented: Binding(get: { leaving != nil }, set: { if !$0 { leaving = nil } }), titleVisibility: .visible, presenting: leaving) { site in
            Button(role: .destructive) { Task { await lists.disconnect(site) } } label: { Text(verbatim: AnimeText.disconnect) }
            Button(role: .cancel) {} label: { Text(verbatim: AnimeText.cancel) }
        }
    }

    @ViewBuilder private func content(_ state: AnimeState) -> some View {
        let lists = app.lists, now = Date(), connected = state.connected
        if connected.isEmpty {
            VStack(spacing: 8) {
                Text(verbatim: AnimeText.headline).font(MiraFont.section).foregroundStyle(Palette.ink).accessibilityAddTraits(.isHeader)
                Text(verbatim: AnimeText.approve).font(MiraFont.footnote).foregroundStyle(Palette.muted)
            }
            .multilineTextAlignment(.center)
            .frame(maxWidth: .infinity)
            .listRowBackground(Color.clear)
            .listRowSeparator(.hidden)
        }
        ForEach(connected) { site in
            if let banner = AnimeText.banner(site, state.sites) {
                AnimeBanner(words: banner, action: site.problem == .signIn ? .init(title: AnimeText.signInAgain) { Task { await lists.connect(site.site) } } : nil)
                    .listRowBackground(Palette.surface)
            }
        }
        if let differ = state.differ, connected.count > 1 {
            Section {
                VStack(alignment: .leading, spacing: 6) {
                    Text(verbatim: AnimeText.secondTitle(connected.first { $0.site != state.followed?.site }?.site ?? AnimeSites.mal)).font(MiraFont.headline).foregroundStyle(Palette.ink)
                    Text(verbatim: AnimeText.secondText(differ)).font(MiraFont.footnote).foregroundStyle(Palette.muted)
                }
                Button { Task { await lists.ask { try await $0.animeSaid("differ") } } } label: { Text(verbatim: AnimeText.done) }
                    .accessibilityIdentifier("anime.second")
            }
            .listRowBackground(Palette.surface)
        }
        Section {
            ForEach(state.sites) { site in siteRow(site, state, now) }
        } footer: {
            if connected.isEmpty { Text(verbatim: AnimeText.oneIsEnough) }
        }
        .listRowBackground(Palette.surface)
        if connected.isEmpty { offer } else { choices(state) }
        clientId(state)
    }

    /// A site: connected (its name there, its counts), its approval page open, or « Connect ».
    private func siteRow(_ site: AnimeSiteState, _ state: AnimeState, _ now: Date) -> some View {
        let name = AnimeSites.name(site.site), waiting = app.lists.signingIn == site.site
        return HStack(spacing: 14) {
            SiteMark(site: site.site, size: 36).accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 7) {
                    Text(verbatim: site.connected ? site.name ?? name : name).font(MiraFont.headline).foregroundStyle(Palette.ink).lineLimit(1)
                    if site.connected { Circle().fill(site.problem == .works ? Palette.success : Palette.warning).frame(width: 7, height: 7) }
                }
                Text(verbatim: site.connected ? AnimeText.siteLine(site, now: now) : !site.offered ? AnimeText.notOffered : state.connected.isEmpty ? AnimeText.notConnected : AnimeText.connectToo)
                    .font(MiraFont.footnote).foregroundStyle(Palette.muted).fixedSize(horizontal: false, vertical: true)
            }
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(Text(verbatim: name))
            .accessibilityValue(Text(verbatim: site.connected ? [site.name ?? "", AnimeText.siteLine(site, now: now)].joined(separator: ", ") : AnimeText.notConnected))
            Spacer(minLength: 0)
            if waiting {
                ProgressView()
            } else if site.connected {
                Menu {
                    if site.problem == .down {
                        Button { Task { await app.lists.ask(site.site) { _ = try await $0.animePage(again: true) } } } label: { Label { Text(verbatim: AnimeText.again) } icon: { Image(systemName: "arrow.clockwise") } }
                    }
                    if let there = site.name, let link = AnimeSites.list(site.site, there) {
                        Button { openURL(link) } label: { Label { Text(verbatim: AnimeText.openList(site.site)) } icon: { Image(systemName: "safari") } }
                    }
                    Button(role: .destructive) { leaving = site.site } label: { Label { Text(verbatim: AnimeText.disconnect) } icon: { Image(systemName: "rectangle.portrait.and.arrow.right") } }
                        .accessibilityIdentifier("anime.out.\(site.site)")
                } label: {
                    Image(systemName: "ellipsis").font(.body.weight(.bold)).foregroundStyle(Palette.ink).frame(width: 44, height: 44).contentShape(.rect)
                }
                .accessibilityLabel(Text(verbatim: name))
                .accessibilityIdentifier("anime.site.\(site.site)")
            } else if site.offered {
                Button { Task { await app.lists.connect(site.site) } } label: { Text(verbatim: AnimeText.connect).font(MiraFont.callout) }
                    .buttonStyle(.glass)
                    .disabled(app.lists.signingIn != nil)
                    .accessibilityLabel(Text(verbatim: AnimeText.connect + " " + name))
                    .accessibilityIdentifier("anime.connect.\(site.site)")
            }
        }
        .padding(.vertical, 4)
    }

    /// No list yet: what one brings, what the site learns, for whom.
    @ViewBuilder private var offer: some View {
        Section {
            ForEach(AnimeText.gainLines, id: \.title) { line in row(line.title, line.text, symbol: line.symbol) }
            NavigationLink { AnimeLearnsView() } label: { row(AnimeText.learns, AnimeText.learnsShort, symbol: "hand.raised") }
                .accessibilityIdentifier("anime.learns")
        } header: {
            Text(verbatim: AnimeText.gains)
        } footer: {
            Text(verbatim: AnimeText.forWhom(app.session?.userName ?? "") + " " + AnimeText.notOfficial)
        }
        .listRowBackground(Palette.surface)
    }

    @ViewBuilder private func choices(_ state: AnimeState) -> some View {
        let lists = app.lists
        Section {
            toggle(AnimeText.tickTitle, AnimeText.tickAbout(both: state.connected.count > 1), state.choices.tick, "tick") { $0.tick = $1 }
            if state.connected.contains(where: { $0.site == AnimeSites.aniList }) {
                toggle(AnimeText.privateTitle, AnimeText.privateAbout, state.choices.private, "private") { $0.private = $1 }
            }
            toggle(AnimeText.discoverTitle, AnimeText.discoverAbout, state.choices.discover, "discover") { $0.discover = $1 }
            if state.connected.count > 1 {
                Picker(selection: Binding(get: { state.followed?.site ?? "" }, set: { site in Task { await lists.choose { $0.follows = site } } })) {
                    ForEach(state.connected) { site in Text(verbatim: AnimeSites.name(site.site)).tag(site.site) }
                } label: {
                    row(AnimeText.followsTitle, AnimeText.followsAbout)
                }
                .accessibilityIdentifier("anime.follows")
            }
        } header: {
            Text(verbatim: AnimeText.whileYouWatch)
        }
        .listRowBackground(Palette.surface)
        if !state.unsure.isEmpty {
            Section {
                ForEach(state.unsure) { season in
                    Button { lists.choose(season) } label: {
                        HStack {
                            Text(verbatim: AnimeText.unsureLine(season)).foregroundStyle(Palette.ink)
                            Spacer(minLength: 12)
                            Text(verbatim: AnimeText.choose).foregroundStyle(Palette.muted)
                        }
                    }
                    .accessibilityIdentifier("anime.unsure")
                }
            } header: {
                Text(verbatim: AnimeText.unsureTitle)
            }
            .listRowBackground(Palette.surface)
        }
        sent(state)
    }

    /// « Sent lately »: what Mira wrote to the lists, each with its « Undo ».
    private func sent(_ state: AnimeState) -> some View {
        let now = Date()
        return Section {
            if state.sent.isEmpty { Text(verbatim: AnimeText.sentNone).font(MiraFont.footnote).foregroundStyle(Palette.muted) }
            ForEach(state.sent.prefix(allSent ? .max : 8)) { line in
                HStack(spacing: 12) {
                    VStack(alignment: .leading, spacing: 3) {
                        Text(verbatim: line.name).font(MiraFont.body).foregroundStyle(line.undone ? Palette.muted : Palette.ink).lineLimit(2)
                        Text(verbatim: AnimeText.said(line) + " · " + AnimeText.when(AnimeText.date(line.at), now)).font(MiraFont.footnote).foregroundStyle(Palette.muted)
                    }
                    .accessibilityElement(children: .combine)
                    Spacer(minLength: 0)
                    HStack(spacing: 4) { ForEach(line.sites, id: \.self) { SiteMark(site: $0, size: 20) } }
                    if !line.undone {
                        Button {
                            busy = true
                            Task {
                                await app.lists.undo(line.id)
                                busy = false
                            }
                        } label: { Text(verbatim: AnimeText.undo).font(MiraFont.callout) }
                            .buttonStyle(.glass)
                            .disabled(busy)
                            .accessibilityLabel(Text(verbatim: AnimeText.undo + " · " + line.name + " · " + AnimeText.said(line)))
                            .accessibilityIdentifier("anime.undo")
                    }
                }
            }
            if !allSent, state.sent.count > 8 { Button { allSent = true } label: { Text(verbatim: AnimeText.seeAll) }.accessibilityIdentifier("anime.sentAll") }
        } header: {
            Text(verbatim: AnimeText.sentTitle)
        } footer: {
            if !state.sent.isEmpty { Text(verbatim: AnimeText.sentKept) }
        }
        .listRowBackground(Palette.surface)
    }

    /// « Use another Client ID » for MyAnimeList: an administrator's, when Mira's is refused, missing or already replaced.
    @ViewBuilder private func clientId(_ state: AnimeState) -> some View {
        let mal = state.sites.first { $0.site == AnimeSites.mal }
        let typed = client.trimmingCharacters(in: .whitespacesAndNewlines)
        if state.admin, let mal, state.ownClient || !mal.offered || mal.problem == .refused {
            Section {
                TextField(text: $client) { Text(verbatim: "Client ID") }
                    .autocorrectionDisabled()
                    .textInputAutocapitalization(.never)
                    .accessibilityIdentifier("anime.client")
                Button { Task { if await app.lists.ask(AnimeSites.mal, act: { try await $0.animeMalClient(typed) }) != nil { client = "" } } } label: { Text(verbatim: AnimeText.save) }
                    .disabled(typed.isEmpty && !state.ownClient || typed.count > 64)
            } header: {
                Text(verbatim: AnimeText.clientTitle + " · " + AnimeText.clientWho)
            } footer: {
                Text(verbatim: state.ownClient ? AnimeText.clientOwn : AnimeText.clientAbout)
            }
            .listRowBackground(Palette.surface)
        }
    }

    private func toggle(_ title: String, _ about: String, _ on: Bool, _ id: String, _ change: @escaping @MainActor @Sendable (inout AnimeChoices, Bool) -> Void) -> some View {
        Toggle(isOn: Binding(get: { on }, set: { now in Task { await app.lists.choose { change(&$0, now) } } })) { row(title, about) }
            .accessibilityIdentifier("anime.\(id)")
    }

    private func row(_ title: String, _ detail: String, symbol: String? = nil) -> some View {
        HStack(spacing: 14) {
            if let symbol { Image(systemName: symbol).font(.body).foregroundStyle(Palette.ink).frame(width: 26).accessibilityHidden(true) }
            VStack(alignment: .leading, spacing: 3) {
                Text(verbatim: title).font(MiraFont.body).foregroundStyle(Palette.ink)
                Text(verbatim: detail).font(MiraFont.footnote).foregroundStyle(Palette.muted).fixedSize(horizontal: false, vertical: true)
            }
        }
        .padding(.vertical, 2)
        .accessibilityElement(children: .combine)
    }

    private func words(_ text: String, symbol: String) -> some View {
        HStack(spacing: 14) {
            Image(systemName: symbol).foregroundStyle(Palette.muted).frame(width: 26).accessibilityHidden(true)
            Text(verbatim: text).font(MiraFont.footnote).foregroundStyle(Palette.muted)
        }
        .listRowBackground(Palette.surface)
    }
}

/// « What the site you connect learns », in full.
struct AnimeLearnsView: View {
    var body: some View {
        List {
            Section {
                ForEach([AnimeText.learnsOnly, AnimeText.learnsNever], id: \.lead) { part in
                    VStack(alignment: .leading, spacing: 4) {
                        Text(verbatim: part.lead).font(MiraFont.headline).foregroundStyle(Palette.ink)
                        Text(verbatim: part.text).font(MiraFont.subheadline).foregroundStyle(Palette.muted)
                    }
                    .padding(.vertical, 4)
                    .accessibilityElement(children: .combine)
                }
            } footer: {
                Text(verbatim: AnimeText.notOfficial)
            }
            .listRowBackground(Palette.surface)
        }
        .scrollContentBackground(.hidden)
        .foldsTabBar()
        .background(Palette.bg)
        .navigationTitle(Text(verbatim: AnimeText.learns))
        .navigationBarTitleDisplayMode(.inline)
    }
}
