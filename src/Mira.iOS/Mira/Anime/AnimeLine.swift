import SwiftUI

/// What the server says of a title's page on the lists, and what it was asked about.
struct AnimeFound: Equatable {
    let ask: AnimeAsk
    let on: AnimeOnTitle
}

/// Reads what « My list » says of a title's page into `found`: only once a list is connected, again when the page shows
/// something else (another season), when a list came or went, when an entry changed.
struct AnimeLineReader: ViewModifier {
    /// What the page shows now; nil while it does not know (its season not read yet), or for what no list has.
    let ask: AnimeAsk?
    @Binding var found: AnimeFound?
    @Environment(AppModel.self) private var app

    private struct Turn: Hashable {
        let ask: AnimeAsk?
        let sites: [String]
        let follows: String?
        let changes: Int
    }

    func body(content: Content) -> some View {
        let state = app.lists.state
        content.task(id: Turn(ask: ask, sites: state?.connected.map(\.site) ?? [], follows: state?.followed?.site, changes: app.lists.changes)) { await load() }
    }

    private func load() async {
        guard let ask else {
            // A season being read asks in a moment; one the library lacks, « Extras »: no line.
            try? await Task.sleep(for: .milliseconds(700))
            if !Task.isCancelled { found = nil }
            return
        }
        guard app.lists.connected, app.party.guest == nil, let client = app.client else {
            found = nil
            return
        }
        // A list out of reach says nothing here: its own state is in Settings and « My list ».
        guard let on = try? await client.animeOnTitle(ask), !Task.isCancelled else { return }
        withAnimation(.easeOut(duration: 0.2)) { found = on.shown ? AnimeFound(ask: ask, on: on) : nil }
    }
}

/// « My list » on a title's page: where it is on the lists, for the season shown; touched, the sheet that changes it. Only
/// on an anime: the server says so, the page has no line otherwise (AnimeLineReader).
struct AnimeLine: View {
    let found: AnimeFound
    @Environment(AppModel.self) private var app
    @State private var editing: Editing?
    @State private var adding = false

    private struct Editing: Identifiable {
        let found: AnimeFound
        var id: String { found.ask.id }
    }

    var body: some View {
        line(found.ask, found.on)
            .sheet(item: $editing) { AnimeEntrySheet(ask: $0.found.ask, on: $0.found.on) }
    }

    private func line(_ ask: AnimeAsk, _ on: AnimeOnTitle) -> some View {
        HStack(spacing: 10) {
            Button {
                if on.state == "linked" { editing = Editing(found: found) } else { app.lists.choosing = ask }
            } label: {
                HStack(spacing: 10) {
                    HStack(spacing: 4) { ForEach(app.lists.state?.connected ?? []) { SiteMark(site: $0.site, size: 22) } }.accessibilityHidden(true)
                    Text(verbatim: words(on)).font(MiraFont.callout).foregroundStyle(Palette.ink).lineLimit(2).multilineTextAlignment(.leading)
                    Spacer(minLength: 0)
                    if on.state == "linked" {
                        Image(systemName: "chevron.up.chevron.down").font(.caption.weight(.bold)).foregroundStyle(Palette.faint).accessibilityHidden(true)
                    } else {
                        Text(verbatim: AnimeText.choose).font(MiraFont.callout).foregroundStyle(Palette.muted)
                    }
                }
                .padding(.horizontal, 14)
                .padding(.vertical, 11)
                .frame(minHeight: 44)
                .background(Palette.surface, in: .rect(cornerRadius: Radius.card, style: .continuous))
                .overlay { RoundedRectangle(cornerRadius: Radius.card, style: .continuous).strokeBorder(Palette.line) }
                .contentShape(.rect)
            }
            .buttonStyle(.plain)
            .accessibilityLabel(Text(verbatim: AnimeText.tab))
            .accessibilityValue(Text(verbatim: words(on)))
            .accessibilityIdentifier("title.anime")
            if on.state == "linked", let main = on.main, main.entry == nil {
                Button {
                    adding = true
                    app.lists.change(main.title, key: on.key, .init(status: .planning))
                } label: {
                    Label { Text(verbatim: AnimeText.add) } icon: { Image(systemName: "plus") }.font(MiraFont.callout).frame(minHeight: 30)
                }
                .buttonStyle(.glass)
                .disabled(adding)
                .accessibilityIdentifier("title.anime.add")
            }
        }
        // Added, or not taken (said by a notice): the button follows the line again.
        .onChange(of: app.lists.changes) { adding = false }
    }

    private func words(_ on: AnimeOnTitle) -> String {
        if on.state == "linked", let main = on.main { return AnimeText.line(main) }
        return on.state == "unsure" ? AnimeText.unsure : AnimeText.notLinked
    }
}

/// An entry changed: its status, its episodes, its score. Each press shows at once and goes to the lists a moment after the
/// last one, or as the sheet closes. From a title's page (`on`, `ask`), what the season is linked to, and its correction.
struct AnimeEntrySheet: View {
    let ask: AnimeAsk?
    let on: AnimeOnTitle?
    /// « Open its page », from « My list ».
    let openPage: (() -> Void)?
    @Environment(AppModel.self) private var app
    @Environment(\.dismiss) private var dismiss
    @Environment(\.openURL) private var openURL
    @State private var edit: AnimeEditing
    @State private var waiting: Task<Void, Never>?

    init(ask: AnimeAsk, on: AnimeOnTitle) {
        self.ask = ask
        self.on = on
        openPage = nil
        // Shown only for a title linked to an anime (AnimeLine).
        let main = on.main ?? AnimeOnSite(site: AnimeSites.aniList, title: AnimeTitle(site: AnimeSites.aniList, id: 0, name: ask.name), entry: nil, format: nil, problem: .down)
        _edit = State(initialValue: AnimeEditing(title: main.title, entry: main.entry, format: main.format))
    }

    init(card: AnimeCard, format: String?, openPage: (() -> Void)?) {
        ask = nil
        on = nil
        self.openPage = openPage
        _edit = State(initialValue: AnimeEditing(title: card.title, entry: card.entry, format: format))
    }

    var body: some View {
        let title = edit.title, now = edit.now
        NavigationStack {
            List {
                Section {
                    Picker(selection: Binding(get: { now?.status }, set: { chosen in
                        guard let chosen else { return }
                        edit.choose(chosen)
                        changed()
                    })) {
                        if now == nil { Text(verbatim: AnimeText.noStatus).tag(AnimeStatus?.none) }
                        ForEach(AnimeStatus.allCases) { status in Text(verbatim: AnimeText.name(status)).tag(AnimeStatus?.some(status)) }
                    } label: {
                        Text(verbatim: AnimeText.status)
                    }
                    .accessibilityIdentifier("anime.status")
                    if title.episodes != 1 {
                        stepper(AnimeText.watched, AnimeText.progress(now?.progress ?? 0, title.episodes), "anime.episodes") { edit.step(up: $0) }
                    }
                    let score = AnimeRules.score(now?.score ?? 0, edit.format)
                    stepper(AnimeText.yourScore, score.isEmpty ? "–" : "★ " + score, "anime.score") { edit.rate(up: $0) }
                } footer: {
                    if (app.lists.state?.connected.count ?? 0) > 1 { Text(verbatim: AnimeText.both(on)) }
                }
                .listRowBackground(Palette.surface)
                Section {
                    HStack(spacing: 12) {
                        AnimeCover(cover: title.cover, width: 44)
                        VStack(alignment: .leading, spacing: 3) {
                            Text(verbatim: title.name).font(MiraFont.headline).foregroundStyle(Palette.ink).lineLimit(2)
                            Text(verbatim: AnimeText.facts(title)).font(MiraFont.footnote).foregroundStyle(Palette.muted)
                        }
                    }
                    .accessibilityElement(children: .combine)
                    if let openPage {
                        Button {
                            dismiss()
                            openPage()
                        } label: { Label { Text(verbatim: AnimeText.openPage) } icon: { Image(systemName: "info.circle") } }
                            .accessibilityIdentifier("anime.openPage")
                    }
                    Button { openURL(AnimeSites.page(title.site, title.id)) } label: { Label { Text(verbatim: AnimeText.openOn(title.site)) } icon: { Image(systemName: "safari") } }
                    if let ask {
                        NavigationLink {
                            AnimeChooser(ask: ask, on: on) { dismiss() }
                        } label: { Label { Text(verbatim: AnimeText.notThisOne) } icon: { Image(systemName: "questionmark.circle") } }
                            .accessibilityIdentifier("anime.wrong")
                    }
                } header: {
                    if ask != nil { Text(verbatim: AnimeText.linkedTo) }
                }
                .listRowBackground(Palette.surface)
            }
            .font(MiraFont.body)
            .tint(Palette.ink)
            .scrollContentBackground(.hidden)
            .navigationTitle(Text(verbatim: AnimeText.tab))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button { dismiss() } label: { Text(verbatim: AnimeText.done) }.accessibilityIdentifier("anime.done")
                }
            }
        }
        .presentationDetents([.medium, .large])
        .presentationBackground(Palette.bg)
        .onDisappear { send() }
    }

    private func stepper(_ name: String, _ value: String, _ id: String, _ step: @escaping (Bool) -> Void) -> some View {
        Stepper {
            HStack {
                Text(verbatim: name)
                Spacer(minLength: 8)
                Text(verbatim: value).font(MiraFont.headline).monospacedDigit().contentTransition(.numericText())
            }
        } onIncrement: {
            step(true)
            changed()
        } onDecrement: {
            step(false)
            changed()
        }
        .accessibilityValue(Text(verbatim: value))
        .accessibilityIdentifier(id)
    }

    private func changed() {
        waiting?.cancel()
        waiting = Task {
            try? await Task.sleep(for: .milliseconds(700))
            if !Task.isCancelled { send() }
        }
    }

    private func send() {
        waiting?.cancel()
        waiting = nil
        guard edit.changed else { return }
        app.lists.change(edit.title, key: on?.key, edit.take())
    }
}

/// A cover of one of the two sites, through the Jellyfin server.
struct AnimeCover: View {
    let cover: String?
    let width: CGFloat
    var label = ""
    @Environment(AppModel.self) private var app

    var body: some View {
        RemoteImage(url: app.client?.animeImage(cover), label: label, width: width, authorization: app.client?.authorization)
            .frame(width: width, height: width * 3 / 2)
            .clipShape(.rect(cornerRadius: width < 80 ? Radius.small : Radius.card, style: .continuous))
            .overlay { RoundedRectangle(cornerRadius: width < 80 ? Radius.small : Radius.card, style: .continuous).strokeBorder(.white.opacity(0.06)) }
    }
}

/// The chooser on its own (a season Mira could not tell, from a notice, Settings or its line).
struct AnimeChooserSheet: View {
    let ask: AnimeAsk
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            AnimeChooser(ask: ask, on: nil) { dismiss() }
                .toolbar {
                    ToolbarItem(placement: .cancellationAction) {
                        Button { dismiss() } label: { Text(verbatim: AnimeText.cancel) }.accessibilityIdentifier("anime.cancel")
                    }
                }
        }
        .presentationBackground(Palette.bg)
    }
}

/// « Which anime is Season 2? »: looked up on the list followed, chosen, linked for everyone on this server.
struct AnimeChooser: View {
    let ask: AnimeAsk
    let on: AnimeOnTitle?
    let done: () -> Void
    @Environment(AppModel.self) private var app
    @State private var text: String
    @State private var found: [AnimeTitle]?
    @State private var problem: String?
    @State private var chosen: AnimeTitle?
    @State private var linking = false
    /// What Mira ticked on the anime linked before: moved with it, or left there. The anime chosen instead, nil for none.
    @State private var movingTo: AnimeTitle?
    @State private var asksMove = false
    @State private var round = 0

    init(ask: AnimeAsk, on: AnimeOnTitle?, done: @escaping () -> Void) {
        self.ask = ask
        self.on = on
        self.done = done
        _text = State(initialValue: ask.name)
    }

    private var typed: String { String(text.trimmingCharacters(in: .whitespacesAndNewlines).prefix(100)) }

    var body: some View {
        List {
            Section {
                HStack(spacing: 10) {
                    Image(systemName: "magnifyingglass").foregroundStyle(Palette.muted).accessibilityHidden(true)
                    TextField(text: $text) { Text(verbatim: AnimeText.searchHint) }
                        .autocorrectionDisabled()
                        .submitLabel(.search)
                        .onSubmit { round += 1 }
                        .accessibilityIdentifier("anime.search")
                }
            } footer: {
                Text(verbatim: AnimeText.whichAbout)
            }
            .listRowBackground(Palette.surface)
            Section {
                if let problem {
                    Text(verbatim: problem).font(MiraFont.footnote).foregroundStyle(Palette.muted)
                    Button { round += 1 } label: { Text(verbatim: AnimeText.again) }
                } else if let found {
                    if found.isEmpty, typed.count > 1 { Text(verbatim: AnimeText.noneFound).font(MiraFont.footnote).foregroundStyle(Palette.muted) }
                    ForEach(found) { title in choice(title) }
                } else {
                    HStack(spacing: 10) {
                        ProgressView()
                        Text(verbatim: AnimeText.searching).foregroundStyle(Palette.muted)
                    }
                }
            }
            .listRowBackground(Palette.surface)
            Section {
                Button { pick(nil) } label: { Text(verbatim: AnimeText.notInThisList) }.accessibilityIdentifier("anime.none")
                // Chosen by hand before: Mira's own answer can come back.
                if on?.chosen == true { Button { link(nil, move: false, auto: true) } label: { Text(verbatim: AnimeText.letMiraChoose) }.accessibilityIdentifier("anime.auto") }
            }
            .disabled(linking)
            .listRowBackground(Palette.surface)
        }
        .font(MiraFont.body)
        .tint(Palette.ink)
        .scrollContentBackground(.hidden)
        .background(Palette.bg)
        .navigationTitle(Text(verbatim: AnimeText.which(ask.season)))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .confirmationAction) {
                Button { pick(chosen) } label: { Text(verbatim: AnimeText.link) }
                    .disabled(chosen == nil || linking)
                    .accessibilityIdentifier("anime.link")
            }
        }
        .task(id: "\(round)|\(typed)") { await search() }
        .confirmationDialog(Text(verbatim: AnimeText.moveTitle), isPresented: $asksMove, titleVisibility: .visible) {
            Button { link(movingTo, move: true, auto: false) } label: { Text(verbatim: AnimeText.move(on?.ticked ?? 0)) }
            Button { link(movingTo, move: false, auto: false) } label: { Text(verbatim: AnimeText.leave) }
            Button(role: .cancel) {} label: { Text(verbatim: AnimeText.cancel) }
        } message: {
            Text(verbatim: AnimeText.moveText(on?.ticked ?? 0, both: (app.lists.state?.connected.count ?? 0) > 1))
        }
    }

    private func choice(_ title: AnimeTitle) -> some View {
        let on = chosen?.id == title.id
        return Button { chosen = title } label: {
            HStack(spacing: 12) {
                AnimeCover(cover: title.cover, width: 40)
                VStack(alignment: .leading, spacing: 3) {
                    Text(verbatim: title.name).font(MiraFont.callout).foregroundStyle(Palette.ink).lineLimit(2).multilineTextAlignment(.leading)
                    Text(verbatim: AnimeText.facts(title)).font(MiraFont.footnote).foregroundStyle(Palette.muted)
                }
                Spacer(minLength: 0)
                Image(systemName: on ? "checkmark.circle.fill" : "circle").foregroundStyle(on ? Palette.ink : Palette.dim).accessibilityHidden(true)
            }
            .contentShape(.rect)
        }
        .buttonStyle(.plain)
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(on ? .isSelected : [])
        .accessibilityIdentifier("anime.choice.\(title.id)")
    }

    private func search() async {
        guard typed.count > 1, let client = app.client else {
            found = []
            chosen = nil
            return
        }
        // The name the page opens with is asked at once; what is typed, once it stops.
        if found != nil || problem != nil { try? await Task.sleep(for: .milliseconds(400)) }
        guard !Task.isCancelled else { return }
        problem = nil
        do {
            let titles = try await client.animeSearch(typed)
            guard !Task.isCancelled else { return }
            found = titles
            chosen = nil
        } catch {
            if !Task.isCancelled { problem = AnimeText.failed(error, app.lists.state?.followed?.site) }
        }
    }

    private func pick(_ anime: AnimeTitle?) {
        // Mira ticked episodes on the anime it was linked to: moved with it, or left there.
        if let on, on.ticked > 0, anime?.id != on.main?.title.id || anime?.site != on.main?.title.site {
            movingTo = anime
            asksMove = true
        } else {
            link(anime, move: false, auto: false)
        }
    }

    private func link(_ anime: AnimeTitle?, move: Bool, auto: Bool) {
        linking = true
        Task {
            if await app.lists.link(ask, to: anime, move: move, auto: auto) { done() }
            linking = false
        }
    }
}
