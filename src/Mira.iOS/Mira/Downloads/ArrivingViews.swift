import SwiftUI

/// A title still downloading to the server PC, first in Movies or Shows (maquette B « La feuille »): its poster, how far it
/// is, and its sheet when it is touched.
struct ArrivingCard: View {
    let download: RemoteLines.Download
    let play: DownloadPlay
    let client: JellyfinClient
    let width: CGFloat
    @Environment(AppModel.self) private var app

    var body: some View {
        let pill = DownloadPlays.pill(download), under = DownloadPlays.under(download, play)
        Button {
            app.arriving.shown = download
        } label: {
            VStack(alignment: .leading, spacing: 8) {
                ArrivingPoster(play: play, client: client, width: width)
                    .overlay(alignment: .topTrailing) {
                        Text(verbatim: pill)
                            .font(MiraFont.extraBold(12.5, .caption))
                            .monospacedDigit()
                            .foregroundStyle(Palette.ink)
                            .padding(.horizontal, 8)
                            .frame(minHeight: 24)
                            .background(.black.opacity(0.62), in: .capsule)
                            .padding(7)
                    }
                    .overlay(alignment: .bottom) { ProgressLine(value: Double(DownloadPlays.share(download)) / 100).padding(8) }
                    .clipShape(.rect(cornerRadius: Radius.card, style: .continuous))
                    .overlay { RoundedRectangle(cornerRadius: Radius.card, style: .continuous).strokeBorder(.white.opacity(0.06)) }
                VStack(alignment: .leading, spacing: 2) {
                    Text(verbatim: play.title).font(MiraFont.subheadline).foregroundStyle(Palette.ink).lineLimit(2)
                    Text(verbatim: under).font(MiraFont.footnote).foregroundStyle(Palette.muted).lineLimit(2)
                }
            }
            .frame(width: width, alignment: .leading)
            .contentShape(.rect)
        }
        .buttonStyle(.plain)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(verbatim: "\(play.title), \(under)"))
        .accessibilityValue(Text(verbatim: pill))
        .accessibilityAddTraits(.isButton)
        .accessibilityIdentifier("arriving.\(download.id)")
        .task(id: play) { await app.arriving.find(play) }
    }
}

/// Its poster on TMDB through Mira's extension; its title in its place when there is none.
private struct ArrivingPoster: View {
    let play: DownloadPlay
    let client: JellyfinClient
    let width: CGFloat
    @Environment(AppModel.self) private var app
    @Environment(\.displayScale) private var displayScale

    var body: some View {
        RemoteImage(url: client.tmdbImage(app.arriving.picture(play)?.poster, width: Discovery.size(width * displayScale)), label: width > 80 ? play.title : "", width: width, authorization: client.authorization)
            .frame(width: width, height: width * 3 / 2)
    }
}

/// The sheet of a title still coming: how far it is, Play and Pause; a season's episodes; the wait for its start, which
/// closing the sheet gives up; why it did not start.
struct ArrivingSheet: View {
    /// As it was when the sheet opened.
    let opened: RemoteLines.Download
    @Environment(AppModel.self) private var app
    @State private var height: CGFloat = 300
    @State private var choosing = false
    @State private var working = false
    @State private var problem: String?

    private var download: RemoteLines.Download { app.arriving.downloads.first { $0.id == opened.id } ?? opened }

    var body: some View {
        let arriving = app.arriving
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                if let play = DownloadPlays.of(download), let client = app.client {
                    let live = arriving.watching(opened)
                    if choosing, live == nil {
                        episodes(play)
                    } else {
                        header(play, client, episode: live?.episode)
                        if let live { wait(live, play) } else { overview(play) }
                    }
                }
            }
            .padding(.horizontal, 24)
            .padding(.top, 30)
            .padding(.bottom, 14)
            .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { height = $0 }
        }
        .scrollBounceBehavior(.basedOnSize)
        .presentationDetents([.height(height)])
        .presentationDragIndicator(.visible)
        .task {
            while !Task.isCancelled {
                await arriving.look()
                try? await Task.sleep(for: ArrivingDownloads.closely)
            }
        }
    }

    private func header(_ play: DownloadPlay, _ client: JellyfinClient, episode: Int?) -> some View {
        HStack(spacing: 14) {
            ArrivingPoster(play: play, client: client, width: 56)
                .clipShape(.rect(cornerRadius: Radius.control, style: .continuous))
                .overlay { RoundedRectangle(cornerRadius: Radius.control, style: .continuous).strokeBorder(.white.opacity(0.06)) }
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 3) {
                Text(verbatim: play.title).font(MiraFont.section).foregroundStyle(Palette.ink).lineLimit(3)
                    .accessibilityAddTraits(.isHeader)
                    .accessibilityIdentifier("arriving.title")
                Text(verbatim: DownloadPlays.facts(download, play, episode: episode)).font(MiraFont.footnote).foregroundStyle(Palette.muted)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .task(id: play) { await app.arriving.find(play) }
    }

    // MARK: Before « Play »

    @ViewBuilder private func overview(_ play: DownloadPlay) -> some View {
        let download = download, paused = DownloadPlays.paused(download)
        let blocked = app.together.group != nil ? LivePlay.leaveGroupFirst() : app.arriving.plays ? nil : LivePlay.pcAway()
        let percent = DownloadPlays.share(download)
        meter(Double(percent) / 100, lead: DownloadPlays.percent(percent), rest: RemoteLines.amountLine(download), trailing: trailing(download))
            .accessibilityIdentifier("arriving.progress")
        if let line = problem ?? blocked {
            Text(verbatim: line).font(MiraFont.footnote).foregroundStyle(problem == nil ? Palette.muted : Palette.danger).fixedSize(horizontal: false, vertical: true)
        }
        HStack(spacing: 10) {
            Button {
                if play.pack { withAnimation(.easeOut(duration: 0.2)) { choosing = true } } else { app.arriving.play(download, play, episode: play.episode) }
            } label: {
                label("Play", "play.fill").foregroundStyle(Palette.onAccent)
            }
            .buttonStyle(.glassProminent)
            .disabled(blocked != nil)
            .accessibilityIdentifier("arriving.play")
            Button {
                Task { await control(paused ? "resume" : "pause") }
            } label: {
                label(paused ? "Resume" : "Pause", paused ? "arrow.down" : "pause.fill")
            }
            .buttonStyle(.glass)
            .disabled(working || app.arriving.asked[download.id] != nil)
            .accessibilityIdentifier("arriving.pause")
        }
    }

    /// How long is left, or what it waits for.
    private func trailing(_ download: RemoteLines.Download) -> String {
        if let asked = app.arriving.asked[download.id] { return asked }
        if DownloadPlays.paused(download) { return DownloadPlays.pill(download) }
        // Mira closed on the server PC: the time left of then says nothing any more.
        if download.status == RemoteLines.away { return "" }
        if let left = RemoteLines.timeLeft(download) { return Discovery.words("reste \(LivePlay.about(left, french: true))", "\(LivePlay.about(left, french: false)) left") }
        if RemoteLines.checking(download) { return Discovery.words("vérification…", "checking…") }
        return download.status == "queued" ? Discovery.words("en attente", "waiting") : Discovery.words("cherche des sources…", "looking for peers…")
    }

    private func control(_ action: String) async {
        working = true
        problem = nil
        defer { working = false }
        do { try await app.arriving.control(download, action) } catch JellyfinError.unauthorized {} catch { problem = Messages.text(error) }
    }

    // MARK: A season

    private func episodes(_ play: DownloadPlay) -> some View {
        VStack(alignment: .leading, spacing: 16) {
            VStack(alignment: .leading, spacing: 3) {
                Text(verbatim: LivePlay.whichEpisode()).font(MiraFont.section).foregroundStyle(Palette.ink)
                    .accessibilityAddTraits(.isHeader)
                    .accessibilityIdentifier("arriving.episodes")
                Text(verbatim: DownloadPlays.whole(play)).font(MiraFont.footnote).foregroundStyle(Palette.muted)
            }
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 46), spacing: 8)], spacing: 8) {
                ForEach(play.episodes, id: \.self) { episode in
                    Button {
                        app.arriving.play(download, play, episode: episode)
                    } label: {
                        Text(verbatim: String(episode))
                            .font(MiraFont.headline)
                            .monospacedDigit()
                            .foregroundStyle(Palette.ink)
                            .frame(maxWidth: .infinity, minHeight: 46)
                            .background(Palette.raised, in: .rect(cornerRadius: Radius.control, style: .continuous))
                            .overlay { RoundedRectangle(cornerRadius: Radius.control, style: .continuous).strokeBorder(Palette.line) }
                            .contentShape(.rect)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(Text(verbatim: LivePlay.playEpisode(episode)))
                    .accessibilityIdentifier("arriving.episode.\(episode)")
                }
            }
        }
    }

    // MARK: The wait

    @ViewBuilder private func wait(_ live: LiveWatch, _ play: DownloadPlay) -> some View {
        if let failure = live.failure {
            VStack(alignment: .leading, spacing: 4) {
                Text(verbatim: failure.title).font(MiraFont.headline).foregroundStyle(Palette.ink)
                if !failure.detail.isEmpty { Text(verbatim: failure.detail).font(MiraFont.footnote).foregroundStyle(Palette.muted) }
            }
            .fixedSize(horizontal: false, vertical: true)
            .accessibilityElement(children: .combine)
            .accessibilityIdentifier("arriving.failure")
            HStack(spacing: 10) {
                Button {
                    app.arriving.cancel(live)
                    app.arriving.play(download, play, episode: live.episode)
                } label: {
                    label("Try again", "arrow.clockwise").foregroundStyle(Palette.onAccent)
                }
                .buttonStyle(.glassProminent)
                Button { app.arriving.shown = nil } label: { label("Close", nil) }.buttonStyle(.glass)
            }
        } else {
            let state = live.state
            let words = state.map { LivePlay.words($0) } ?? LivePlay.words(LiveState(id: "", phase: .waiting))
            let measured = state?.phase == .loading || state?.phase == .slow
            let percent = live.ready ? 100 : measured ? state?.percent ?? 0 : 0
            meter(Double(percent) / 100, lead: words.title, rest: measured ? DownloadPlays.percent(percent) : "", trailing: words.detail)
                .accessibilityIdentifier("arriving.wait")
            Button { app.arriving.shown = nil } label: { label("Cancel", nil) }
                .buttonStyle(.glass)
                .accessibilityIdentifier("arriving.cancel")
        }
    }

    // MARK: Pieces

    private func label(_ text: LocalizedStringKey, _ symbol: String?) -> some View {
        HStack(spacing: 8) {
            if let symbol { Image(systemName: symbol) }
            Text(text).font(MiraFont.headline).lineLimit(1).minimumScaleFactor(0.8)
        }
        .frame(maxWidth: .infinity, minHeight: 36)
    }

    /// A bar, what it measures under it at the left, what is left at the right.
    private func meter(_ value: Double, lead: String, rest: String, trailing: String) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            Capsule()
                .fill(Palette.raised2)
                .frame(height: 6)
                .overlay(alignment: .leading) {
                    GeometryReader { box in
                        Capsule().fill(Palette.accent).frame(width: value > 0 ? max(6, box.size.width * min(1, value)) : 0)
                    }
                }
                .motion(.easeOut(duration: 0.4), value: value)
            HStack(alignment: .firstTextBaseline, spacing: 12) {
                (Text(verbatim: lead).foregroundStyle(Palette.ink) + Text(verbatim: rest.isEmpty ? "" : " · \(rest)").foregroundStyle(Palette.muted))
                    .frame(maxWidth: .infinity, alignment: .leading)
                Text(verbatim: trailing).foregroundStyle(Palette.muted).multilineTextAlignment(.trailing)
            }
            .font(MiraFont.footnote)
            .monospacedDigit()
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text(verbatim: [lead, rest, trailing].filter { !$0.isEmpty }.joined(separator: ", ")))
    }
}
