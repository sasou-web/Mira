import SwiftUI

/// Settings → Privacy, as Windows and Mac draw it (Privacy of Core): every connection that leaves this iPhone, then
/// those Jellyfin opens for Mira's features, each with where it goes, when, what it sends and how it stops. Built-in
/// Tailscale has its switch here, the same as in Settings. No analytics, no crash report: nothing else goes anywhere.
struct PrivacyView: View {
    @Environment(AppModel.self) private var app

    var body: some View {
        let tailnet = app.tailnet
        List {
            Section {
                Text("Mira has no account, no ads, no analytics and no crash report sent on its own. Here is everything that goes out on the network, and how to stop it.")
                    .font(MiraFont.footnote).foregroundStyle(Palette.muted)
            }
            .listRowBackground(Palette.surface)

            Section {
                PrivacyRow(title: "Your Jellyfin server",
                           to: "The address you signed in to, at home or through Tailscale. On Wi-Fi, when it no longer answers: each address of that network, asked whether it is your server (your router may have given it another one).",
                           when: "While you’re signed in: library, pictures, playback, Watch together, titles kept on this iPhone.",
                           sends: "Your session token in a header, and in the address of the video the player reads (Apple’s player can’t send a header). What you watch and where you stopped.",
                           stop: "Sign out, in Settings.")
                Toggle(isOn: Binding(get: { tailnet.enabled }, set: { on in Task { await tailnet.turn(on) } })) {
                    PrivacyRow(title: "Built-in Tailscale",
                               to: "Tailscale’s coordination server and its relays, your router (UPnP, NAT-PMP, PCP: a port opened for a direct connection rather than through a relay), then your Tailscale devices (16 at most are asked whether they run Jellyfin).",
                               when: "Only once turned on, while Mira is on screen or a title still plays.",
                               sends: "Like the Tailscale app: your account, the device’s name, its system, its IP addresses and its public key. Videos stay end-to-end encrypted, no log is sent.",
                               stop: "The switch here.")
                }
                .accessibilityIdentifier("privacy.tailscale")
                PrivacyRow(title: "The home away from home, a friend’s server",
                           to: "Tailscale’s coordination server and its relays, your router (as Built-in Tailscale), then the home’s or the friend’s Jellyfin alone, on its administrator’s Tailscale network.",
                           when: "Only after a home link or a friend’s invite opened in Mira, each time Mira opens, until you leave the home or your friend removes this iPhone.",
                           sends: "As Built-in Tailscale, without your Tailscale account: the device’s name, its system, its IP addresses and its public key; the link’s single-use key, once. The host so sees this iPhone’s name, its system, its public IP address and when it last connected. Videos stay end-to-end encrypted, no log is sent.",
                           stop: "“Leave this home”, in Settings → Switch profile. At a friend’s: they remove this iPhone, or another invite takes it elsewhere.")
                PrivacyRow(title: "Trailers from the web",
                           to: "The trailer’s site (often YouTube), in Safari, never in Mira.",
                           when: "Only when you touch “Trailer on …” on a title that has none on your server.",
                           sends: "What Safari sends that site (your IP address, its cookies). Mira sends it nothing and loads nothing from it before your touch. A trailer kept on your server goes through it alone.",
                           stop: "Nothing to turn off: nothing goes without your touch.")
                PrivacyRow(title: "AltStore, installed by you",
                           to: "miracinema.app (Mira’s list), GitHub (the app) and Apple.",
                           when: "When you install Mira and at its weekly refresh.",
                           sends: "Your Apple ID, to Apple only, for the free certificate that signs the app. Mira itself never looks for updates.",
                           stop: "Nothing in Mira: it’s AltStore.")
            } header: {
                Text("From this device")
            }
            .listRowBackground(Palette.surface)

            Section {
                PrivacyRow(title: "Posters and descriptions",
                           to: "TMDb and Jellyfin’s other metadata sources.",
                           when: "When Jellyfin scans your library, and when you fix a title.",
                           sends: "Your titles’ names and years, from your server.",
                           stop: "In Jellyfin’s dashboard, Libraries.")
                PrivacyRow(title: "Automatic subtitles",
                           to: "OpenSubtitles and SubDL, through Jellyfin’s Mira extension.",
                           when: "Only once turned on, when a title arrives or when you search.",
                           sends: "The file’s fingerprint and size (OpenSubtitles), its IMDb and TMDb ids (its title and year when it has none), season, episode and language. Never the file name.",
                           stop: "Turn them off in Mira for Windows or Mac, Maintenance.")
                PrivacyRow(title: "Missing episodes (TheTVDB)",
                           to: "TheTVDB, through its official Jellyfin extension.",
                           when: "Only if you installed it, at each library scan.",
                           sends: "Each series’ TheTVDB id, for its episodes in each order and the names and summaries of series, seasons and episodes. No picture from TheTVDB is kept.",
                           stop: "Uninstall it from Mira for Windows or Jellyfin’s dashboard.")
                PrivacyRow(title: "Discover",
                           to: "TMDB (api.themoviedb.org, image.tmdb.org), through Jellyfin’s Mira extension, with Mira’s key.",
                           when: "When you open Discover or the page of a title you don’t have, and when Movies or Shows shows a title still downloading (its poster); the server keeps each answer 12 hours.",
                           sends: "The TMDB ids of your films’ directors, actors and sagas, of two films and one show you watched or liked lately (“Because you watched”), the genres you watch most, the name and year of a title downloading to your server, your language, and the Jellyfin PC’s IP address. Neither your account nor your files; this device never contacts TMDB.",
                           stop: "Don’t open Discover.")
                PrivacyRow(title: "AniList and MyAnimeList (anime lists)",
                           to: "AniList (graphql.anilist.co, s4.anilist.co) and MyAnimeList (api.myanimelist.net, myanimelist.net, cdn.myanimelist.net), whichever you connect, through Jellyfin’s Mira extension; iOS also opens its site, once, to sign you in.",
                           when: "Only after “Connect” in Anime lists: when you finish an episode, open “My list” or an anime’s page, or change an entry.",
                           sends: "Which anime you watch, the episode finished, the status, the score and the day you finish a series, those you search for, under your account on that site, and the Jellyfin PC’s IP address. Neither your files nor your Jellyfin account; its key stays on the server.",
                           stop: "Disconnect, or turn “Tick episodes” off, in Anime lists.")
                PrivacyRow(title: "Anime seasons",
                           to: "GitHub, through Jellyfin’s Mira extension: the table that says which anime each season is (anibridge-mappings).",
                           when: "Once a week, only if someone on your server connected an anime list.",
                           sends: "Nothing about you or your library: a public file is read, with the Jellyfin PC’s IP address.",
                           stop: "Disconnect, in Anime lists.")
                PrivacyRow(title: "Download searches",
                           to: "TorLink’s sites (The Pirate Bay through apibay.org, YTS, Nyaa, SubsPlease, EZTV, 1337x…), plus Knaben, AnimeTosho, Torrents-CSV and AniList (an anime’s other names) unless they’re turned off.",
                           when: "When an administrator searches in Downloads, when Mira checks a followed series and when you get missing episodes.",
                           sends: "What you search for, as typed and without accents or apostrophes (to AniList, the anime’s name alone), and the Jellyfin PC’s IP address. Neither your account nor your library.",
                           stop: "In Mira for Windows on the Jellyfin PC: TorLink’s settings.")
                PrivacyRow(title: "Mira extension updates",
                           to: "GitHub, where Mira is published.",
                           when: "When Jellyfin looks for updates to its extensions.",
                           sends: "What Jellyfin sends: its IP address and its program name.",
                           stop: "In Jellyfin’s dashboard, Plugins, Repositories.")
            } header: {
                Text("From your Jellyfin server")
            } footer: {
                Text("These connections leave from Jellyfin’s PC, never from this device.")
            }
            .listRowBackground(Palette.surface)

            Section {
                Link(destination: URL(string: "https://github.com/sasou-web/Mira/blob/main/SECURITY.md#what-goes-out-on-the-network")!) {
                    Label("Every detail (SECURITY.md)", systemImage: "doc.text")
                }
            }
            .listRowBackground(Palette.surface)
        }
        .font(MiraFont.body)
        .scrollContentBackground(.hidden)
        .foldsTabBar()
        .background(Palette.bg)
        .navigationTitle("Privacy")
        .navigationBarTitleDisplayMode(.inline)
    }
}

/// One connection: its name, then where it goes, when, what it sends and how it stops, each on its line.
struct PrivacyRow: View {
    let title: LocalizedStringResource
    let to: LocalizedStringResource
    let when: LocalizedStringResource
    let sends: LocalizedStringResource
    let stop: LocalizedStringResource

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(title).font(MiraFont.headline).foregroundStyle(Palette.ink)
            Group {
                Text("**To** · \(String(localized: to))")
                Text("**When** · \(String(localized: when))")
                Text("**Sends** · \(String(localized: sends))")
                Text("**To stop it** · \(String(localized: stop))")
            }
            .font(MiraFont.footnote).foregroundStyle(Palette.muted)
            .fixedSize(horizontal: false, vertical: true)
        }
        .padding(.vertical, 4)
        .accessibilityElement(children: .combine)
    }
}
