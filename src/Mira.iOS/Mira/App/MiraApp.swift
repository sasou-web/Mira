import SwiftUI
import Synchronization
import UIKit

@main
struct MiraApp: App {
    @UIApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @State private var app = AppModel()

    init() { MiraFont.applyToNavigationBars() }

    var body: some Scene {
        WindowGroup {
            RootView()
                .environment(app)
                .preferredColorScheme(.dark)
                .tint(Palette.accent)
        }
    }
}

/// On iPhone, Mira's pages stay upright and only the player turns, sideways for a film unless turned back (its
/// button): coming back from a film watched sideways, the pages are never laid out sideways first, then upright
/// again. iPad turns everywhere.
final class AppDelegate: NSObject, UIApplicationDelegate {
    func application(_ application: UIApplication, supportedInterfaceOrientationsFor window: UIWindow?) -> UIInterfaceOrientationMask {
        guard UIDevice.current.userInterfaceIdiom == .phone else { return .all }
        // The player wherever it is: under a menu or AirPlay's list it still says how the screen turns.
        var player = PlayerController.current.flatMap { $0.presentingViewController != nil ? $0 : nil }
        var next = window?.rootViewController
        while let controller = next {
            if let found = controller as? PlayerController { player = found }
            next = controller.presentedViewController
        }
        guard let player, !player.isBeingDismissed else { return .portrait }
        return player.supportedInterfaceOrientations
    }
}

/// Signed in: the tabs; otherwise the sign-in screen. Built-in Tailscale follows Mira on and off the screen. Over them
/// at first, Mira's opening, until Home is drawn (OpeningView).
struct RootView: View {
    @Environment(AppModel.self) private var app
    @Environment(\.scenePhase) private var phase
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let opening = app.opening.phase == .on
        ZStack {
            Palette.bg.ignoresSafeArea()
            Group {
                if app.party.shown {
                    PartyView().transition(.opacity)
                } else if app.session != nil {
                    // Made anew for each session opened: another profile of the home never sees the Home, grids and pages of
                    // the one before, even while Jellyfin has not answered yet (audit I1-4), and the same one, picked again
                    // once its session ended, starts on Home, not on the page that found it ended.
                    MainView().id(app.openings).transition(.opacity)
                } else {
                    LoginView().transition(.opacity)
                }
            }
            // Revealed by the opening, the first screen settles from a little closer.
            .scaleEffect(opening && !reduceMotion ? 1.04 : 1)
            .animation(.easeOut(duration: 0.6), value: opening)
            // « Le foyer »: « Who's watching? », a PIN, joining; over the sign-in and the tabs, under the opening.
            if app.family.shown {
                FamilyView().transition(.opacity).zIndex(0.5)
            }
            // A friend's invite (mira://join#…): its page, then the wait for the friend's « Let in ».
            if app.friend.shown {
                FriendView().transition(.opacity).zIndex(0.6)
            }
            if app.opening.phase != .gone {
                OpeningView().zIndex(1)
            }
            #if DEBUG
            // For the UI tests: the main thread's longest wait since Mira started (FreezeWatch), in milliseconds.
            Text(verbatim: "\(StallMeter.shared.milliseconds)")
                .font(.system(size: 1))
                .foregroundStyle(.clear)
                .allowsHitTesting(false)
                .accessibilityIdentifier("debug.stall")
            #endif
        }
        .animation(.easeInOut(duration: 0.25), value: app.session?.userId)
        .animation(.easeInOut(duration: 0.25), value: app.party.shown)
        .animation(.easeInOut(duration: 0.25), value: app.family.shown)
        .animation(.easeInOut(duration: 0.25), value: app.friend.shown)
        // A party link (mira://party/…): into the host's group, or as its guest when it is another Jellyfin's. The QR
        // code of « Mira on your iPhone » (mira://connect): the sign-in screen filled in.
        .onOpenURL { url in
            Task { await app.open(url) }
        }
        // Mira froze for long last time: said once, the opening gone, with where the report is (nothing leaves by itself).
        .onChange(of: app.opening.phase) { _, now in
            guard now == .gone, app.frozeLastTime else { return }
            app.frozeLastTime = false
            if app.session != nil { app.together.notice = String(localized: "Last time, Mira froze. To tell what held it, share a report from Settings.") }
        }
        .onChange(of: phase) {
            switch phase {
            case .active:
                app.foreground()
                // A friend's party's guest: its group's socket opened again at once (MainView does it otherwise).
                if app.party.guest != nil { app.together.foreground() }
            case .background: app.background()
            default: break
            }
        }
    }
}

/// The tabs, each keeping its pages, under Mira's own tab bar (MiraTabBar): iOS's bar stays hidden.
struct MainView: View {
    enum Section: Hashable { case home, movies, shows, search, settings }
    @Environment(AppModel.self) private var app
    @Environment(\.scenePhase) private var phase
    @State private var section = Section.home
    @State private var bar = TabBarModel()
    /// A tab touched again while open: its pages start over from the first.
    @State private var restarts: [Section: Int] = [:]
    @State private var keyboard = false
    /// The tab whose page has come in: a new tab's page fades in, quickly, instead of replacing the other at once.
    @State private var entered = Section.home
    /// A collection's page opened over a tab's pages (AppModel.shownCollection), until it is left.
    @State private var shelves: [Section: ShelfRoute] = [:]

    var body: some View {
        TabView(selection: $section) {
            Tab("Home", systemImage: "house.fill", value: Section.home) { stack(.home) { HomeView() } }
            Tab("Movies", systemImage: "film.fill", value: Section.movies) { stack(.movies) { LibraryView(kind: .movies) } }
            Tab("Shows", systemImage: "tv.fill", value: Section.shows) { stack(.shows) { LibraryView(kind: .shows) } }
            Tab("Settings", systemImage: "gearshape.fill", value: Section.settings) { stack(.settings) { SettingsView() } }
            Tab("Search", systemImage: "magnifyingglass", value: Section.search) { stack(.search) { SearchView() } }
        }
        // Over the tabs, not a safe-area inset: TabView doesn't pass an inset on to the tabs' pages, which make room
        // for the bar themselves (foldsTabBar).
        .overlay(alignment: .bottom) {
            if !keyboard {
                MiraTabBar(section: $section, player: app.minimizedPlayer) { restarts[$0, default: 0] += 1 }
                    // Like iOS's own bar, it stops growing with the text, past which a long press shows it larger.
                    .dynamicTypeSize(...DynamicTypeSize.xLarge)
                    .transition(.arrive(from: .bottom))
            }
        }
        .animation(.easeOut(duration: 0.2), value: keyboard)
        .modifier(KeyboardWatch(shown: $keyboard))
        .environment(bar)
        .modifier(MainSheets(bar: bar))
        .onChange(of: section) { _, now in
            bar.folded = false
            withAnimation(.easeOut(duration: 0.2)) { entered = now }
        }
        .overlay(alignment: .top) { NoticeToast() }
        // « View collection » from a sheet: its page in the tab where the sheet was.
        .onChange(of: app.shownCollection) { _, route in
            guard let route else { return }
            shelves[section] = route
            app.shownCollection = nil
        }
        .overlay(alignment: .top) { NewEpisodesBanner() }
        .onChange(of: phase) {
            if phase == .active {
                app.together.foreground()
                app.syncChoices(lookAgain: true)
                Task { await app.lookForNewEpisodes(comingBack: true) }
                Task { await app.lists.read() }
            }
        }
        .task(id: app.session?.userId) {
            app.lists.use(app.session?.userId)
            await app.lists.read()
        }
        // Signed in or opened: what changed on the other devices comes, what changed here goes.
        .task(id: app.session?.userId) { app.syncChoices() }
        // Once this account's pages are on screen: « Who's watching? » answered, too.
        .task(id: app.newsAccount) { await app.lookForNewEpisodes() }
        .alert("Can’t play this title", isPresented: Binding(get: { app.playerMessage != nil }, set: { if !$0 { app.playerMessage = nil } })) {
            if let retry = app.retry {
                Button("Try again") {
                    app.retry = nil
                    app.start(retry.item, at: retry.at)
                }
            }
            Button("OK", role: .cancel) { app.retry = nil }
        } message: {
            Text(verbatim: app.playerMessage ?? "")
        }
        // Play on any page while the group watches another title (AppModel.start): asked first.
        .confirmationDialog(Text("Watch together"), isPresented: Binding(get: { app.replacing != nil }, set: { if !$0 { app.replacing = nil } }),
                            titleVisibility: .visible, presenting: app.replacing) { asked in
            Button("Replace for the group") {
                app.play(asked.item, fromStart: asked.fromStart, at: asked.at, audioIndex: asked.audioIndex, subtitleIndex: asked.subtitleIndex)
            }
            Button("Watch with the group") { app.joinGroupTitle() }
            Button("Cancel", role: .cancel) {}
        } message: { asked in
            Text(verbatim: SyncRules.replaceQuestion(asked.current) + "\n" + String(localized: "The group is watching it now. Play replaces it for everyone, at the same moment."))
        }
        .alert("Jellyfin refused", isPresented: Binding(get: { app.actionMessage != nil }, set: { if !$0 { app.actionMessage = nil } })) {
            Button("OK", role: .cancel) {}
        } message: {
            Text(verbatim: app.actionMessage ?? "")
        }
    }

    /// A tab's pages, iOS's tab bar hidden on each.
    private func stack(_ tab: Section, @ViewBuilder _ root: () -> some View) -> some View {
        NavigationStack {
            root().navigationDestination(item: Binding(get: { shelves[tab] }, set: { shelves[tab] = $0 })) { route in ShelfView(route: route) }
        }
            .toolbar(.hidden, for: .tabBar)
            .opacity(entered == tab || section != tab ? 1 : 0)
            .id(restarts[tab, default: 0])
    }
}

/// The sheets any page opens. Apart from MainView's body: one more there, and the compiler gave up on it.
private struct MainSheets: ViewModifier {
    @Bindable var bar: TabBarModel
    @Environment(AppModel.self) private var app

    func body(content: Content) -> some View {
        content
            .sheet(isPresented: $bar.groupShown) { GroupSheet() }
            // A season Mira could not tell the anime of, from a notice or Settings.
            .sheet(item: Binding(get: { app.lists.choosing }, set: { app.lists.choosing = $0 })) { ask in AnimeChooserSheet(ask: ask) }
            // A title still downloading: its player opens once the sheet is gone (one is never presented over the other).
            .sheet(item: Binding(get: { app.arriving.shown }, set: { app.arriving.shown = $0 }), onDismiss: { app.arriving.sheetGone() }) { download in ArrivingSheet(opened: download) }
            .sheet(isPresented: Binding(get: { app.family.switching }, set: { app.family.switching = $0 })) { SwitchProfileSheet() }
    }
}

/// What to tell someone when Jellyfin cannot be reached or refuses, in Mira's words (as ServerAddress.cs).
enum Messages {
    /// What a page that could not be read says first, above `text`: Jellyfin silent, or an answer that is not the page.
    static func title(_ error: Error) -> String {
        answered(error) ? String(localized: "This page couldn’t be loaded") : String(localized: "Jellyfin isn’t answering")
    }

    static func symbol(_ error: Error) -> String { answered(error) ? "exclamationmark.triangle" : "wifi.exclamationmark" }

    /// Jellyfin (or something at its address) answered, with an error.
    private static func answered(_ error: Error) -> Bool { error is JellyfinError && !Hiccup.isSilence(error) }

    static func text(_ error: Error) -> String {
        switch error {
        case let problem as ServerAddress.Problem:
            return problem == .empty ? String(localized: "Enter your Jellyfin server’s address, for example 192.168.1.20.")
                : String(localized: "Enter an http:// or https:// address, without credentials in it.")
        case let error as TogetherError:
            return error.errorDescription ?? ""
        case let error as JellyfinError:
            switch error {
            case .unauthorized: return String(localized: "Wrong username or password.")
            case .forbidden: return String(localized: "Jellyfin doesn’t allow this account to do that.")
            case .timeout:
                if let hint = Way.hint.withLock({ $0 }) { return text(hint) }
                return String(localized: "The server isn’t answering. Check the address and that Jellyfin is running.")
            case .notJellyfin: return String(localized: "This address answers, but it isn’t a Jellyfin server. Check the port (8096 by default).")
            case .certificate:
                return String(localized: "This server’s HTTPS certificate isn’t recognized. If this server is at your home, type its full address with http://, for example http://192.168.1.20:8096.")
            case let .tooOld(version):
                return String(localized: "Mira needs Jellyfin 10.9 or later; this server runs \(version). Update Jellyfin to continue.")
            case let .http(status):
                return String(localized: "Jellyfin answered with an error (\(status)). Try again in a moment.")
            case .unreachable:
                if let hint = Way.hint.withLock({ $0 }) { return text(hint) }
                return String(localized: "Can’t reach Jellyfin. At home, check the Wi-Fi; away from home, turn on Tailscale.")
            case let .tailscale(code):
                return tailscale(code)
            case let .refused(words):
                return words
            case .list:
                return AnimeText.failed(error)
            }
        default:
            if let hint = Way.hint.withLock({ $0 }) { return text(hint) }
            return String(localized: "Can’t reach Jellyfin. At home, check the Wi-Fi; away from home, turn on Tailscale.")
        }
    }

    /// Why no way reaches Jellyfin, from what Mira knows of the network and of Built-in Tailscale (Way).
    /// The login screen, when the address typed stays silent and Mira knows nothing better: what kind of address it is
    /// and what to do (FriendReach.NoAnswer of Mira for Windows and Mac), the case of a friend given the address of someone
    /// else's home (ogsas, 2026-11-18). Nil for any other error or address.
    static func noAnswer(_ error: Error, typed: String) -> String? {
        guard let error = error as? JellyfinError, error == .timeout || error == .unreachable, Way.hint.withLock({ $0 }) == nil else { return nil }
        let text = typed.trimmingCharacters(in: .whitespacesAndNewlines)
        guard let url = URL(string: text.contains("://") ? text : "http://" + text), var host = url.host(percentEncoded: false)?.lowercased() else { return nil }
        host = host.trimmingCharacters(in: CharacterSet(charactersIn: "[]."))
        if WayPlan.isTailnet(url) {
            return String(localized: "No answer. This is a Tailscale address: it only answers once you’re on its Tailscale network. Accept the share link your friend sent you, turn on Built-in Tailscale below (or the Tailscale app), and check that their PC is on.")
        }
        let home = ServerAddress.IPv4(host).map { $0.isPrivate && $0.bytes[0] != 127 } ?? host.hasSuffix(".local")
        guard home else { return nil }
        return String(localized: "No answer. \(host) is a home address: it only answers on the network it lives on. At that home, check that Jellyfin is running; if this server is at a friend’s home, ask them for its Tailscale address (it starts with 100.) and to share their PC with you.")
    }
    static func text(_ hint: WayPlan.Hint) -> String {
        // A profile of the home reached through the home's node: the home, never Tailscale, is spoken of.
        if let home = HomeNode.routing.withLock({ $0 }) {
            switch hint {
            case .noNetwork, .offline: return HomeText.offline
            case .signedOut, .expired: return HomeText.removed(home)
            default: return HomeText.unreachable(home)
            }
        }
        return switch hint {
        case .noNetwork:
            String(localized: "This iPhone isn’t connected to the Internet.")
        case .tailscaleOff:
            String(localized: "Can’t reach Jellyfin. Away from home, turn on Built-in Tailscale in Settings, or the Tailscale app.")
        case .signedOut:
            String(localized: "Built-in Tailscale is signed out: sign in again in Settings.")
        case .expired:
            String(localized: "This iPhone’s sign-in to Tailscale has expired: sign in again in Settings.")
        case .approval:
            String(localized: "Built-in Tailscale is waiting for this iPhone to be approved in Tailscale’s admin console.")
        case .starting:
            String(localized: "Built-in Tailscale is connecting. Try again in a moment; if it lasts, Tailscale’s servers may be down (status.tailscale.com).")
        case .offline:
            String(localized: "Built-in Tailscale can’t reach Tailscale. Check this iPhone’s connection.")
        case let .serverOffline(name):
            String(localized: "The PC with Jellyfin (\(name)) is offline on Tailscale: check that it’s on and connected to Tailscale.")
        case .serverNotFound:
            String(localized: "No device of your Tailscale network answers as this Jellyfin. Check that the PC with Jellyfin is on and connected to Tailscale.")
        }
    }

    /// A request Built-in Tailscale's relay could not take to Jellyfin, by its reason (X-Mira-Tailscale).
    static func tailscale(_ code: String) -> String {
        if let home = HomeNode.routing.withLock({ $0 }) { return HomeText.node(code, name: home, withKey: false) }
        return switch code {
        case "needs-login": text(.signedOut)
        case "expired": text(.expired)
        case "machine-auth": text(.approval)
        case "starting", "stopped": text(.starting)
        case "offline": text(.offline)
        case "peer-offline":
            String(localized: "The PC with Jellyfin is offline on Tailscale: check that it’s on and connected to Tailscale.")
        case "closed":
            String(localized: "The PC with Jellyfin answers on Tailscale, but Jellyfin doesn’t: check that Jellyfin is running.")
        case "refused":
            String(localized: "Built-in Tailscale only reaches the devices of your Tailscale network.")
        case "certificate":
            String(localized: "This server’s HTTPS certificate isn’t recognized. If this server is at your home, type its full address with http://, for example http://192.168.1.20:8096.")
        default:
            String(localized: "The PC with Jellyfin doesn’t answer on Tailscale. Check that it’s on, then try again.")
        }
    }
}

/// A notice (« Watch together », a device authorized…) said for a few seconds over the top of the app: someone came or went, the group ended.
struct NoticeToast: View {
    @Environment(AppModel.self) private var app

    var body: some View {
        let notice = app.together.notice
        ZStack {
            if let notice {
                // A card as on Mira web and the computers: its icon in a tile, the text beside it.
                HStack(spacing: 12) {
                    Image(systemName: "info")
                        .font(.system(size: 17, weight: .bold))
                        .foregroundStyle(Palette.ink)
                        .frame(width: 40, height: 40)
                        .background(.white.opacity(0.1), in: .rect(cornerRadius: Radius.card, style: .continuous))
                        .accessibilityHidden(true)
                    Text(verbatim: notice)
                        .font(MiraFont.headline)
                        .foregroundStyle(Palette.ink)
                        .frame(maxWidth: .infinity, alignment: .leading)
                    if let undo = app.together.undo {
                        Button {
                            app.together.notice = nil
                            undo()
                        } label: {
                            Text(verbatim: app.together.undoLabel ?? CollectionShelf.words("Annuler", "Undo")).font(MiraFont.headline).padding(.horizontal, 4)
                        }
                        .buttonStyle(.glass)
                        .accessibilityIdentifier("notice.undo")
                    }
                }
                .padding(12)
                .frame(minHeight: 64)
                .accessibilityElement(children: .contain)
                .glassEffect(.regular, in: .rect(cornerRadius: Radius.sheet, style: .continuous))
                .padding(.horizontal, 16)
                .padding(.top, 6)
                .transition(.arrive(from: .top))
                .accessibilityIdentifier("notice")
                .onTapGesture { app.together.notice = nil }
                .task(id: notice) {
                    AccessibilityNotification.Announcement(notice).post()
                    // With « Undo », long enough to reach it; a long one, to read it.
                    try? await Task.sleep(for: .seconds(app.together.undo == nil && notice.count < 80 ? 4 : 7))
                    if app.together.notice == notice { app.together.notice = nil }
                }
            }
        }
        .motion(.spring(duration: 0.35), value: notice)
    }
}
