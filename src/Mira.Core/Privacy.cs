using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>The app whose Réglages → Confidentialité is drawn (the iPhone keeps its own copy, Settings/Privacy.swift).</summary>
public enum PrivacyApp { Windows, Mac }

/// <summary>
/// What a connection of Réglages → Confidentialité can be stopped by: a switch on the page (<see cref="Updates"/>,
/// <see cref="JellyfinReleases"/>), the section of Réglages where it is turned on and off, or nothing in Mira.
/// </summary>
public enum PrivacyControl
{
    /// <summary>Nothing to switch: what Mira is for, or only at the person's own click.</summary>
    None,
    /// <summary>PlayerSettings.AutoUpdate: a switch on the page.</summary>
    Updates,
    /// <summary>PlayerSettings.JellyfinReleaseCheck: a switch on the page (Windows, on the PC of Jellyfin).</summary>
    JellyfinReleases,
    /// <summary>« Tailscale intégré », in Loin de chez toi: signing out is its own step.</summary>
    Tailscale,
    /// <summary>TorLink and qBittorrent, in Téléchargements.</summary>
    Downloads,
    /// <summary>Guest links and Tailscale Funnel, in Amis & invités.</summary>
    GuestLinks,
    /// <summary>Automatic subtitles and missing episodes, in Soin de la bibliothèque (Library care).</summary>
    Maintenance,
    /// <summary>The Discord card, in Réglages → Discord.</summary>
    Discord,
    /// <summary>AniList and MyAnimeList, in Réglages → Anime lists.</summary>
    AnimeLists,
}

/// <summary>One connection Mira, or the Jellyfin it drives, opens: to whom, when, what goes, and how it stops.</summary>
/// <param name="Hosts">The names SECURITY.md gives this connection (a test keeps the page and the document together).</param>
public sealed record PrivacyConnection(string Key, string Title, string To, string When, string Sends, string Stop, PrivacyControl Control, bool FromServer, string[] Hosts);

/// <summary>
/// Réglages → Confidentialité (Windows and Mac): every connection that leaves this device, and those the Jellyfin
/// server opens for Mira's features, each with what it sends and its switch where there is one. No telemetry, no
/// analytics, no crash report: nothing else goes anywhere. The details are SECURITY.md's « What goes out on the network » (docs/SECURITY.fr.md in French).
/// </summary>
public static class Privacy
{
    public static string Document => L("https://github.com/sasou-web/Mira/blob/main/docs/SECURITY.fr.md#ce-qui-part-sur-le-réseau",
        "https://github.com/sasou-web/Mira/blob/main/SECURITY.md#what-goes-out-on-the-network");

    public static string Summary => L("Ni compte, ni publicité, ni mesure d’audience, ni rapport de plantage envoyé tout seul. Voici tout ce qui part.",
        "No account, no ads, no analytics, no crash report sent on its own. This is everything that goes out.");
    public static string FromDevice(PrivacyApp app) => app == PrivacyApp.Mac ? L("Depuis ce Mac", "From this Mac") : L("Depuis ce PC", "From this PC");
    public static string FromServer => L("Depuis ton serveur Jellyfin", "From your Jellyfin server");
    public static string ServerNote => L("Ces connexions partent du PC de Jellyfin, jamais de cet appareil.", "These connections leave from Jellyfin’s PC, never from this device.");
    public static string DocumentLabel => L("Tous les détails (SECURITY.md)", "Every detail (SECURITY.md)");

    /// <summary>The page's rows for <paramref name="app"/>, those of this device first, then those of the server.</summary>
    public static IReadOnlyList<PrivacyConnection> Connections(PrivacyApp app)
    {
        var windows = app == PrivacyApp.Windows;
        List<PrivacyConnection> list =
        [
            new("jellyfin", L("Ton serveur Jellyfin", "Your Jellyfin server"),
                L("L’adresse où tu t’es connecté, chez toi ou par Tailscale.", "The address you signed in to, at home or through Tailscale."),
                L("Tant que tu es connecté : bibliothèque, images, lecture.", "While you’re signed in: library, pictures, playback."),
                L("Ton jeton de session dans un en-tête (jamais dans une adresse), ce que tu regardes et où tu t’es arrêté. Les affiches viennent aussi de lui.",
                    "Your session token in a header (never in an address), what you watch and where you stopped. Posters come from it too."),
                L("Se déconnecter, dans Compte.", "Sign out, in Account."), PrivacyControl.None, false, ["Jellyfin"]),
            new("discovery", L("Trouver Jellyfin", "Finding Jellyfin"),
                L("Cet ordinateur, ton réseau local (UDP 7359) et tes appareils Tailscale en ligne (port 8096).", "This computer, your home network (UDP 7359) and your online Tailscale devices (port 8096)."),
                L("À l’écran de connexion, tant qu’aucune adresse n’est connue ; et quand ton serveur ne répond plus à son adresse de la maison, toutes les 2 min au plus, puis de moins en moins souvent (30 min au plus), ou quand « Qui regarde ? » n’a pas de réponse : ce PC, la découverte, puis chaque adresse de ce réseau sur son port (ta box a pu lui en donner une autre), puis tes appareils Tailscale sur 8096 (loin de chez toi, Mira passe par Tailscale, et cherche de nouveau à la maison à chaque changement de réseau).",
                    "On the sign-in screen, while no address is known; and when your server stops answering at its home address, every 2 min at most, then less and less often (30 min at most), or when “Who’s watching?” gets no answer: this computer, discovery, then each address of that network on its port (your router may have given it another one), then your Tailscale devices on 8096 (away from home, Mira goes through Tailscale, and looks at home again on each change of network)."),
                L("La question de découverte de Jellyfin et ses informations publiques, rien qui t’identifie : ton jeton ne part qu’à l’adresse qui prouve être ton serveur (elle signe un défi avec une clé que l’extension Mira n’a donnée qu’à ton compte). Rien ne sort de chez toi ni de Tailscale.",
                    "Jellyfin’s discovery question and its public information, nothing that identifies you: your token only goes to the address that proves it is your server (it signs a challenge with a key the Mira extension gave your account only). Nothing leaves your home or Tailscale."),
                L("Taper l’adresse de ton serveur.", "Type your server’s address."), PrivacyControl.None, false, ["7359"]),
            new("updates", L("Mises à jour de Mira", "Mira updates"),
                L("GitHub (api.github.com, github.com), où Mira est publiée.", "GitHub (api.github.com, github.com), where Mira is published."),
                windows ? L("20 s après l’ouverture, puis toutes les 6 h ; et pour vérifier l’extension Mira avant de l’installer ou de la mettre à jour.", "20 s after opening, then every 6 hours; and to check Mira’s extension before installing or updating it.")
                    : L("À l’ouverture, puis toutes les 6 h ; et pour vérifier l’extension Mira avant de l’installer ou de la mettre à jour.", "At opening, then every 6 hours; and to check Mira’s extension before installing or updating it."),
                L("La version de Mira et ton adresse IP, comme toute requête. Chaque version est vérifiée par sa signature avant d’être installée.",
                    "Mira’s version and your IP address, like any request. Each version is checked by its signature before it’s installed."),
                L("L’interrupteur ci-contre : Mira ne cherche plus, tu mets à jour à la main.", "The switch here: Mira stops looking, you update by hand."), PrivacyControl.Updates, false, ["api.github.com"]),
        ];
        if (windows)
            list.Add(new("jellyfin-releases", L("Nouvelles versions de Jellyfin", "New Jellyfin versions"),
                L("GitHub (catalogue winget de Microsoft).", "GitHub (Microsoft’s winget catalogue)."),
                L("Une fois par jour au plus, sur le PC de Jellyfin, avec un compte administrateur.", "Once a day at most, on Jellyfin’s PC, with an administrator account."),
                L("Rien d’autre que la requête : ni la version de ton Jellyfin, ni rien qui t’identifie.", "Nothing but the request: neither your Jellyfin’s version nor anything that identifies you."),
                L("L’interrupteur ci-contre : Mira ne te dira plus qu’une version est sortie.", "The switch here: Mira won’t tell you a version is out any more."), PrivacyControl.JellyfinReleases, false, ["winget-pkgs"]));
        list.Add(new("tailscale", L("Tailscale intégré", "Built-in Tailscale"),
            L("Le serveur de coordination de Tailscale et ses relais, ton routeur (UPnP, NAT-PMP, PCP : un port ouvert pour une connexion directe plutôt que par un relais), puis tes appareils Tailscale.",
                "Tailscale’s coordination server and its relays, your router (UPnP, NAT-PMP, PCP: a port opened for a direct connection rather than through a relay), then your Tailscale devices."),
            L("Seulement après « Se connecter à Tailscale », à chaque ouverture de Mira.", "Only after “Sign in to Tailscale”, each time Mira opens."),
            L("Comme l’app Tailscale : ton compte, le nom de l’appareil, son système, ses adresses IP et sa clé publique. Les vidéos restent chiffrées de bout en bout, aucun journal n’est envoyé.",
                "Like the Tailscale app: your account, the device’s name, its system, its IP addresses and its public key. Videos stay end-to-end encrypted, no log is sent."),
            L("Se déconnecter de Tailscale, dans Loin de chez toi.", "Sign out of Tailscale, in Away from home."), PrivacyControl.Tailscale, false, ["DERP"]));
        if (app is PrivacyApp.Windows or PrivacyApp.Mac)
            list.Add(new("home-node", L("Le foyer loin de la maison, le serveur d’un ami", "The home away from home, a friend’s server"),
                L("Le serveur de coordination de Tailscale et ses relais, puis le seul Jellyfin du foyer ou de l’ami, sur le réseau Tailscale de son administrateur.",
                    "Tailscale’s coordination server and its relays, then the home’s or the friend’s Jellyfin alone, on its administrator’s Tailscale network."),
                L("Seulement pour un foyer rejoint par un lien du foyer, ou le serveur d’un ami rejoint par son invitation, à chaque ouverture de Mira.",
                    "Only for a home joined from a home link, or a friend’s server joined from their invite, each time Mira opens."),
                L("Comme Tailscale intégré : le nom de l’appareil, son système, ses adresses IP et sa clé publique, sous l’étiquette du foyer ou des amis, sans ton compte Tailscale ; l’hôte voit donc le nom de l’appareil, son système, son adresse IP publique et sa dernière connexion. Les vidéos restent chiffrées de bout en bout, aucun journal n’est envoyé.",
                    "Like Built-in Tailscale: the device’s name, its system, its IP addresses and its public key, under the home’s or friends’ tag, without your Tailscale account; the host so sees the device’s name, its system, its public IP address and when it last connected. Videos stay end-to-end encrypted, no log is sent."),
                L("Quitter ce foyer (la photo du profil, en bas à gauche) : l’appareil quitte aussi le réseau Tailscale. Chez un ami : il retire l’appareil, ou une autre invitation l’emmène ailleurs.",
                    "Leave this home (the profile’s picture, bottom left): the device leaves the Tailscale network too. At a friend’s: they remove the device, or another invite takes it elsewhere."), PrivacyControl.None, false, ["tag:mira-home", "tag:mira-friend"]));
        list.Add(new("trailers", L("Bandes-annonces du web", "Trailers from the web"),
            L("Le site de la bande-annonce (souvent YouTube), dans ton navigateur, jamais dans Mira.", "The trailer’s site (often YouTube), in your browser, never in Mira."),
            L("Seulement quand tu cliques sur « Bande-annonce » d’un titre qui n’en a pas sur ton serveur.", "Only when you click “Trailer” on a title that has none on your server."),
            L("Ce que ton navigateur envoie à ce site (ton adresse IP, ses cookies). Mira ne lui envoie rien et n’en charge rien avant ton clic. Une bande-annonce gardée sur ton serveur ne passe que par lui.",
                "What your browser sends that site (your IP address, its cookies). Mira sends it nothing and loads nothing from it before your click. A trailer kept on your server goes through it alone."),
            L("Rien à couper : rien ne part sans ton clic.", "Nothing to turn off: nothing goes without your click."), PrivacyControl.None, false, ["YouTube"]));
        list.Add(new("discord", L("Statut Discord", "Discord status"),
            L("L’app Discord de cet appareil, par son canal local (jamais un serveur de Discord par Mira) ; Discord montre ensuite la carte sur ton profil et y charge l’affiche (TMDB) et le petit logo (miracinema.app).",
                "The Discord app on this device, through its local channel (never a Discord server by Mira); Discord then shows the card on your profile and fetches its poster (TMDB) and small logo (miracinema.app)."),
            L("Pendant une lecture, tant que Discord est ouvert sur cet appareil. Allumé par défaut, dit une fois après la première lecture.", "While something plays and Discord is open on this device. On by default, said once after the first playback."),
            L($"Ce que tu choisis dans {SettingsList.In("discord")} : titre, épisode, temps, adresse publique de l’affiche sur TMDB, boutons (Mira, TMDB, IMDb, bande-annonce, ton lien de party s’il passe par Internet et si tu l’as permis). Jamais l’adresse de ton Jellyfin, ton adresse Tailscale ni ton compte.",
                $"What you choose in {SettingsList.In("discord")}: title, episode, time, the poster’s public TMDB address, buttons (Mira, TMDB, IMDb, trailer, your party link if it goes through the internet and you allowed it). Never your Jellyfin address, your Tailscale address or your account."),
            L($"L’interrupteur de {SettingsList.In("discord")}, ou « Mettre en pause ».", $"The switch in {SettingsList.In("discord")}, or “Pause it for now”."), PrivacyControl.Discord, false, ["discord-ipc", "image.tmdb.org"]));
        if (windows)
        {
            list.Add(new("installs", L("Ce que tu installes", "What you install"),
                L("SourceForge (moteur mpv, qBittorrent), nodejs.org et registry.npmjs.org (TorLink), repo.jellyfin.org (Jellyfin), GitHub (smartmontools, pour la santé des disques).",
                    "SourceForge (mpv engine, qBittorrent), nodejs.org and registry.npmjs.org (TorLink), repo.jellyfin.org (Jellyfin), GitHub (smartmontools, for disk health)."),
                L("Seulement quand tu installes ou mets à jour l’un d’eux.", "Only when you install or update one of them."),
                L("Ton adresse IP. Chaque fichier est vérifié par son empreinte.", "Your IP address. Each file is checked by its fingerprint."),
                L("Rien à couper : rien ne part sans ton clic.", "Nothing to turn off: nothing goes without your click."), PrivacyControl.None, false, ["downloads.sourceforge.net", "registry.npmjs.org", "repo.jellyfin.org", "github.com/smartmontools"]));
            list.Add(new("torrents", L("TorLink et qBittorrent", "TorLink and qBittorrent"),
                L("Les pairs BitTorrent, les trackers, la DHT et ton routeur (UPnP).", "BitTorrent peers, trackers, the DHT and your router (UPnP)."),
                L("Tant qu’ils tournent, une fois activés ; qBittorrent aussi dès qu’il lit un lien magnet collé, avant « Télécharger », et dès le clic sur « Regarder maintenant ».", "While they run, once turned on; qBittorrent also as soon as it reads a pasted magnet link, before “Download”, and as soon as you click “Watch now”."),
                L("Ce qu’envoie tout client BitTorrent : ton adresse IP et ce que tu télécharges ou partages (un lien collé : de quoi lire sa liste de fichiers, rien de ses fichiers).", "What any BitTorrent client sends: your IP address and what you download or share (a pasted link: enough to read its list of files, none of its files)."),
                L("Couper TorLink dans Téléchargements.", "Turn TorLink off in Downloads."), PrivacyControl.Downloads, false, ["BitTorrent"]));
            list.Add(new("funnel", L("Liens d’invités (Tailscale Funnel)", "Guest links (Tailscale Funnel)"),
                L("Les relais de Tailscale, puis Internet.", "Tailscale’s relays, then the internet."),
                L("Tant que Funnel est ouvert sur le PC de Jellyfin.", "While Funnel is open on Jellyfin’s PC."),
                L("Le trafic de tes invités vers /Mira, chiffré jusqu’à ton PC. Le nom de ce PC dans Tailscale devient public.", "Your guests’ traffic to /Mira, encrypted up to your PC. This PC’s name in Tailscale becomes public."),
                L("Retirer les liens, dans Amis.", "Remove the links, in Friends."), PrivacyControl.GuestLinks, false, ["Funnel"]));
        }

        // —— From the Jellyfin server: Mira's features that make it ask a service ——
        list.Add(new("metadata", L("Affiches et résumés", "Posters and descriptions"),
            L("TMDb et les autres sources de métadonnées de Jellyfin.", "TMDb and Jellyfin’s other metadata sources."),
            L("Quand Jellyfin analyse ta bibliothèque, et quand tu corriges un titre.", "When Jellyfin scans your library, and when you fix a title."),
            L("Les noms et les années de tes titres, depuis ton serveur.", "Your titles’ names and years, from your server."),
            L("Dans le tableau de bord de Jellyfin, Bibliothèques.", "In Jellyfin’s dashboard, Libraries."), PrivacyControl.None, true, ["TMDb"]));
        list.Add(new("discover", L("Découvrir", "Discover"),
            L("TMDB (api.themoviedb.org, image.tmdb.org), par l’extension Mira de Jellyfin, avec la clé de Mira.", "TMDB (api.themoviedb.org, image.tmdb.org), through Jellyfin’s Mira extension, with Mira’s key."),
            L("Quand tu ouvres Découvrir ou la page d’un titre que tu n’as pas, et quand Films, Séries ou la page d’une série montre un titre en cours de téléchargement que Jellyfin n’a pas encore (son affiche, son image, son résumé) ; chaque réponse est gardée 12 heures par le serveur.", "When you open Discover or the page of a title you don’t have, and when Movies, Shows or a show’s page shows a title still downloading that Jellyfin doesn’t have yet (its poster, picture and summary); the server keeps each answer 12 hours."),
            L("Les identifiants TMDB des réalisateurs, acteurs et sagas de tes films, de deux films et d’une série que tu as vus ou aimés dernièrement (« Parce que tu as regardé »), les genres que tu regardes le plus, le nom et l’année d’un titre en cours de téléchargement sur ton serveur, ta langue, et l’adresse IP du PC de Jellyfin. Ni ton compte, ni tes fichiers ; cet appareil ne contacte jamais TMDB.",
                "The TMDB ids of your films’ directors, actors and sagas, of two films and one show you watched or liked lately (“Because you watched”), the genres you watch most, the name and year of a title downloading to your server, your language, and the Jellyfin PC’s IP address. Neither your account nor your files; this device never contacts TMDB."),
            L("Ne pas ouvrir Découvrir.", "Don’t open Discover."), PrivacyControl.None, true, ["api.themoviedb.org"]));
        foreach (var (key, site, hosts) in new[] { ("anilist", "AniList", "graphql.anilist.co, s4.anilist.co"), ("mal", "MyAnimeList", "api.myanimelist.net, myanimelist.net, cdn.myanimelist.net") })
            list.Add(new(key, L($"{site} (listes d’anime)", $"{site} (anime lists)"),
                L($"{site} ({hosts}), par l’extension Mira de Jellyfin ; ton navigateur ouvre aussi son site, une fois, pour te connecter.", $"{site} ({hosts}), through Jellyfin’s Mira extension; your browser also opens its site, once, to sign you in."),
                L("Seulement après « Se connecter » dans Listes d’anime : quand tu finis un épisode, ouvres « Ma liste » ou la page d’un anime, ou changes une entrée.", "Only after “Connect” in Anime lists: when you finish an episode, open “My list” or an anime’s page, or change an entry."),
                L($"Quels anime tu regardes, l’épisode fini, le statut, la note et le jour où tu finis une série, ceux que tu cherches, sous ton compte {site}, et l’adresse IP du PC de Jellyfin. Ni tes fichiers, ni ton compte Jellyfin ; sa clé reste sur le serveur.",
                    $"Which anime you watch, the episode finished, the status, the score and the day you finish a series, those you search for, under your {site} account, and the Jellyfin PC’s IP address. Neither your files nor your Jellyfin account; its key stays on the server."),
                L("Se déconnecter, ou couper « Cocher les épisodes », dans Listes d’anime.", "Disconnect, or turn “Tick episodes” off, in Anime lists."), PrivacyControl.AnimeLists, true, [.. hosts.Split(", ")]));
        list.Add(new("anime-seasons", L("Saisons des anime", "Anime seasons"),
            L("GitHub, par l’extension Mira de Jellyfin : la table qui dit quel anime est chaque saison (anibridge-mappings).", "GitHub, through Jellyfin’s Mira extension: the table that says which anime each season is (anibridge-mappings)."),
            L("Une fois par semaine, seulement si quelqu’un de ton serveur a connecté une liste d’anime.", "Once a week, only if someone on your server connected an anime list."),
            L("Rien de toi ni de ta bibliothèque : la lecture d’un fichier public, avec l’adresse IP du PC de Jellyfin.", "Nothing about you or your library: a public file is read, with the Jellyfin PC’s IP address."),
            L("Se déconnecter, dans Listes d’anime.", "Disconnect, in Anime lists."), PrivacyControl.AnimeLists, true, ["anibridge-mappings"]));
        list.Add(new("subtitles", L("Sous-titres automatiques", "Automatic subtitles"),
            L("OpenSubtitles et SubDL, par l’extension Mira de Jellyfin.", "OpenSubtitles and SubDL, through Jellyfin’s Mira extension."),
            L("Seulement une fois activés, quand un titre arrive ou quand tu cherches.", "Only once turned on, when a title arrives or when you search."),
            L("L’empreinte et la taille du fichier (OpenSubtitles), ses identifiants IMDb et TMDb (son titre et son année s’il n’en a pas), la saison, l’épisode et la langue. Jamais le nom du fichier.",
                "The file’s fingerprint and size (OpenSubtitles), its IMDb and TMDb ids (its title and year when it has none), season, episode and language. Never the file name."),
            L("Les couper, dans Soin de la bibliothèque.", "Turn them off, in Library care."), PrivacyControl.Maintenance, true, ["OpenSubtitles", "SubDL"]));
        list.Add(new("tvdb", L("Épisodes manquants (TheTVDB)", "Missing episodes (TheTVDB)"),
            L("TheTVDB, par son extension officielle de Jellyfin.", "TheTVDB, through its official Jellyfin extension."),
            L("Seulement si tu l’as installée, à chaque analyse de la bibliothèque.", "Only if you installed it, at each library scan."),
            L("L’identifiant TheTVDB de chaque série, pour ses épisodes dans chaque ordre et les noms et résumés des séries, saisons et épisodes. Aucune image de TheTVDB n’est gardée.", "Each series’ TheTVDB id, for its episodes in each order and the names and summaries of series, seasons and episodes. No picture from TheTVDB is kept."),
            windows ? L("La désinstaller, dans Soin de la bibliothèque.", "Uninstall it, in Library care.") : L("La désinstaller depuis Mira pour Windows ou le tableau de bord de Jellyfin.", "Uninstall it from Mira for Windows or Jellyfin’s dashboard."),
            windows ? PrivacyControl.Maintenance : PrivacyControl.None, true, ["TheTVDB"]));
        list.Add(new("intro-skipper", L("Passer l’intro (Intro Skipper)", "Skip intro (Intro Skipper)"),
            L("GitHub (raw.githubusercontent.com et ses téléchargements) et jsDelivr pour son logo, par ton serveur Jellyfin.", "GitHub (raw.githubusercontent.com and its downloads) and jsDelivr for its logo, through your Jellyfin server."),
            L("Seulement si tu l’as installée : à l’installation, puis quand Jellyfin cherche les mises à jour de ses extensions (chaque jour).", "Only if you installed it: when installing, then when Jellyfin checks its plugins for updates (each day)."),
            L("Rien de tes titres : la lecture du catalogue d’Intro Skipper et le téléchargement de l’extension. L’analyse des épisodes reste sur le serveur.", "Nothing of your titles: reading Intro Skipper’s catalog and downloading the plugin. The episodes are analyzed on the server."),
            L("La désinstaller depuis le tableau de bord de Jellyfin (Extensions).", "Uninstall it from Jellyfin’s dashboard (Plugins)."),
            PrivacyControl.None, true, ["raw.githubusercontent.com/intro-skipper", "cdn.jsdelivr.net"]));
        list.Add(new("torrent-search", L("Recherche de téléchargements", "Download searches"),
            L("Les sites de TorLink (The Pirate Bay par apibay.org, YTS, Nyaa, SubsPlease, EZTV, 1337x…), plus Knaben, AnimeTosho, Torrents-CSV et AniList (les autres noms d’un anime) sauf si tu les coupes.",
                "TorLink’s sites (The Pirate Bay through apibay.org, YTS, Nyaa, SubsPlease, EZTV, 1337x…), plus Knaben, AnimeTosho, Torrents-CSV and AniList (an anime’s other names) unless you turn them off."),
            L("Quand un administrateur cherche dans Téléchargements, quand Mira regarde une série suivie et quand tu demandes des épisodes manquants.",
                "When an administrator searches in Downloads, when Mira checks a followed series and when you get missing episodes."),
            L("Ce que tu cherches, tel quel et sans accents ni apostrophe (à AniList, le nom de l’anime seul), et l’adresse IP du PC de Jellyfin. Ni ton compte, ni ta bibliothèque.",
                "What you search for, as typed and without accents or apostrophes (to AniList, the anime’s name alone), and the Jellyfin PC’s IP address. Neither your account nor your library."),
            windows ? L("Couper « Plus de sources de recherche » dans les réglages de TorLink, ou TorLink lui-même.", "Turn off “More search sources” in TorLink’s settings, or TorLink itself.")
                : L("Dans Mira pour Windows sur le PC de Jellyfin : réglages de TorLink.", "In Mira for Windows on the Jellyfin PC: TorLink’s settings."),
            windows ? PrivacyControl.Downloads : PrivacyControl.None, true, ["apibay.org", "api.knaben.org", "feed.animetosho.net", "torrents-csv.com", "graphql.anilist.co"]));
        list.Add(new("home-tailnet", L("Le foyer loin de la maison (Tailscale)", "The home away from home (Tailscale)"),
            L("L’API de Tailscale, par l’extension Mira de Jellyfin.", "Tailscale’s API, through Jellyfin’s Mira extension."),
            L("Seulement si tu as relié le foyer à ton réseau Tailscale : quand tu fais un lien du foyer ou d’ami, retires un appareil ou ouvres les réglages du foyer ou des amis.",
                "Only if you connected the home to your Tailscale network: when you make a home or friend link, remove a device or open the home’s or friends’ settings."),
            L("Le client OAuth que tu as créé, pour lire ta politique Tailscale (et la corriger, ou l’annuler pendant 10 minutes, quand tu cliques sur « Faire ces changements » : appareils du foyer et amis avec qui tu partages ce PC limités à Jellyfin, Funnel autorisé sur ce PC seulement, ou y ajouter l’étiquette des amis à leur premier lien), faire que la clé Tailscale du PC de Jellyfin n’expire plus (même clic), créer une clé à usage unique pour un appareil, en annuler une et supprimer un appareil du foyer ou d’un ami. Rien de ta bibliothèque ni de tes comptes. Un ami invité par lien inscrit son appareil dans ton réseau Tailscale : toi et Tailscale voyez son nom d’appareil, son système, son adresse IP publique et sa dernière connexion. À l’étape 3 du réglage, Mira regarde une fois le presse-papiers de cet appareil pour y trouver le secret que tu viens de copier ; il n’est envoyé qu’à ton Jellyfin, sur ton clic.",
                "The OAuth client you created, to read your Tailscale policy (and fix it, or undo that for 10 minutes, when you click “Make these changes”: home devices and the friends you share this PC with limited to Jellyfin, Funnel allowed on this PC only, or add friends’ tag to it at their first link), stop the Jellyfin PC’s Tailscale key from expiring (same click), make a single-use key for one device, cancel one and delete a device of the home or of a friend. Nothing of your library or your accounts. A friend invited by link puts their device on your Tailscale network: you and Tailscale see its device name, its system, its public IP address and when it last connected. At step 3 of the setup, Mira looks once at this device’s clipboard for the secret you just copied; it goes only to your Jellyfin, on your click."),
            L("Délier le foyer de Tailscale, dans les réglages du foyer.", "Disconnect the home from Tailscale, in the home’s settings."), PrivacyControl.None, true, ["api.tailscale.com"]));
        list.Add(new("extension", L("Mises à jour de l’extension Mira", "Mira extension updates"),
            L("GitHub, où Mira est publiée.", "GitHub, where Mira is published."),
            L("Quand Jellyfin cherche les mises à jour de ses extensions.", "When Jellyfin looks for updates to its extensions."),
            L("Ce qu’envoie Jellyfin : son adresse IP et son nom de programme.", "What Jellyfin sends: its IP address and its program name."),
            L("Dans le tableau de bord de Jellyfin, Extensions, Dépôts.", "In Jellyfin’s dashboard, Plugins, Repositories."), PrivacyControl.None, true, ["jellyfin-manifest.json"]));
        return list;
    }
}
