using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>What a setting's line says: its name, a few words when the name is not enough, and the words its search also knows.</summary>
public sealed record SettingText(string Name, string About, string Words);

/// <summary>
/// The lines of the Settings window, the same on Windows and on Mac: one line per setting, its name, and at most
/// <see cref="Longest"/> characters under it when the name is not enough (« Lighter settings », docs/DECISIONS.md). The
/// long explanations these lines had are in the dialog of their button, or in Help (<see cref="Explained"/>); the search
/// used to read them, so each line keeps the words people type for it, never shown.
/// </summary>
public static class SettingTexts
{
    /// <summary>An explanation longer than this is no longer read: it goes to Help or to its button's dialog.</summary>
    public const int Longest = 60;
    /// <summary>Lines allowed past <see cref="Longest"/>: a consent, said whole where it is given.</summary>
    public static readonly string[] Whole = ["torlink-sources"];

    private sealed record Entry(string Key, string French, string English, string FrenchAbout, string EnglishAbout, string Words);

    // {pc}: « ce PC » and « this PC » on Windows, « ce Mac » and « this Mac » there. A key ending in /mac is the Mac's own text.
    private static readonly Entry[] All =
    [
        // Account
        new("photo", "Ta photo", "Your photo", "Gardée sur ton Jellyfin, sur tous tes appareils", "Kept on your Jellyfin, on all your devices", "picture avatar image profil profile"),
        new("switch-profile", "Changer de profil", "Switch profile", "", "", "who’s watching qui regarde"),
        new("libraries", "Tes bibliothèques", "Your libraries", "", "", "folders sync synchronisation médiathèques"),
        new("recap", "Ton bilan", "Your recap", "", "", "stats statistics statistiques report temps time watched regardé"),
        new("browser", "Jellyfin dans le navigateur", "Jellyfin in the browser", "", "", "dashboard tableau de bord web"),
        new("erase", "Effacer aussi ses données sur {ce pc}", "Also erase its data on {this pc}", "En te déconnectant ; tes réglages restent", "When you sign out; your settings stay", "cache posters affiches sign out se déconnecter"),
        new("phone", "Mira sur ton iPhone", "Mira on your iPhone", "", "", "qr code scan scanner phone téléphone address adresse"),
        // General, updates
        new("auto-update", "Mettre à jour automatiquement", "Update automatically", "Quand tu fermes Mira", "When you close Mira", "upgrade version install installer"),
        new("auto-update/mac", "Mettre à jour automatiquement", "Update automatically", "Quand tu quittes Mira", "When you quit Mira", "upgrade version install installer"),
        new("project", "Projet", "Project", "Le code et toutes les versions", "The code and every version", "github source open source"),
        new("language", "Langue", "Language", "Change à la prochaine ouverture de Mira", "Changes the next time Mira opens", "english french français anglais translation traduction"),
        new("episode-notices", "Notifications de nouveaux épisodes", "New episode notifications", "", "", "notify prévenir alert alerte"),
        new("sign-in-start", "Ouvrir Mira au démarrage du PC", "Open Mira when you sign in", "Près de l’horloge, sans fenêtre", "Near the clock, without a window", "startup autostart windows démarrer lancer session restart redémarrage"),
        new("couch", "Mode canapé", "Couch mode", "Plus grand, pour une télé et une manette", "Bigger, for a TV and a gamepad", "tv television télévision controller manette fullscreen plein écran f11"),
        new("reduce-motion", "Réduire les animations", "Reduce animations", "", "", "motion transitions mouvement smooth scrolling défilement"),
        // Playback
        new("quality", "Qualité", "Quality", "", "", "blurry flou resolution bitrate débit pixel automatic automatique 1080p 720p"),
        new("resume", "Reprendre", "Resume", "", "", "where you left off là où tu t’es arrêté continue position"),
        new("auto-next", "Enchaîner les épisodes", "Play episodes back to back", "", "", "autoplay binge next suivant automatic automatique"),
        new("still-watching", "Demander si tu regardes toujours", "Ask if you’re still watching", "Après 3 épisodes", "After 3 episodes", "sleep asleep dormir stop"),
        new("auto-skip", "Passer les intros et les récaps", "Skip intros and recaps", "", "", "opening générique credits recap automatic"),
        new("trailer-first", "Bande-annonce avant le film", "Trailer before the film", "Seulement celles de ton serveur", "Only the ones on your server", "cinema cinéma movie"),
        new("audio-language", "Audio", "Audio", "", "", "language langue voice voix dub vf vo doublage"),
        new("subtitle-language", "Sous-titres", "Subtitles", "", "", "language langue captions"),
        new("japanese-first", "Le japonais d’abord", "Japanese first", "Quand un titre a une piste japonaise", "When a title has a Japanese track", "anime vo vostfr language langue"),
        new("custom-languages", "Codes de langues, par ordre de préférence", "Language codes, in order of preference", "", "", "custom personnalisé order"),
        new("subtitle-look", "Aspect des sous-titres", "Subtitle look", "", "", "size style captions keep loaded taille couleur color colour gras bold garder police font contour outline border bordure netflix fond background shadow ombre"),
        new("subtitle-size", "Taille", "Size", "", "", "subtitles sous-titres bigger smaller plus gros"),
        new("subtitle-height", "Hauteur à l’écran", "Height on screen", "", "", "subtitles sous-titres position"),
        new("subtitle-customize", "Personnaliser", "Customize", "", "", "subtitles sous-titres font police color colour couleur outline contour background fond bold gras"),
        new("subtitle-font", "Police", "Font", "", "", "subtitles sous-titres typeface caractères serif comic courier"),
        new("subtitle-color", "Couleur", "Color", "", "", "subtitles sous-titres colour white yellow blanc jaune gris gray cyan vert green"),
        new("subtitle-outline", "Contour", "Outline", "", "", "subtitles sous-titres border bordure netflix shadow ombre stroke"),
        new("subtitle-background", "Fond", "Background", "", "", "subtitles sous-titres band bandeau box black noir dark sombre"),
        new("subtitle-bold", "Gras", "Bold", "", "", "subtitles sous-titres weight"),
        new("subtitle-keep", "Garder sur Jellyfin les sous-titres chargés", "Keep loaded subtitles on Jellyfin", "Tes autres appareils les proposent aussi", "Your other devices offer them too", "upload srt fichier file"),
        new("picture-sound", "Image et son", "Picture and sound", "", "", "gpu mpv audio video vidéo amplifier dolby dts ampli bluetooth"),
        new("picture", "Image", "Picture", "", "", "quality qualité cinema cinéma maximum smooth fluide upscaling gpu graphics card carte graphique"),
        new("hardware", "Décodage matériel", "Hardware decoding", "À couper seulement si l’image saute ou reste noire", "Turn off only if the picture stutters or stays black", "gpu graphics card carte graphique hwdec black screen écran noir"),
        new("audio-device", "Sortie audio", "Audio output", "", "", "device speakers headphones headset hdmi bluetooth casque enceinte haut-parleurs test"),
        new("audio-channels", "Canaux", "Channels", "", "", "stereo stéréo surround 5.1 7.1 audio"),
        new("audio-delay", "Décalage du son", "Sound delay", "Bluetooth en retard ? Passe sous zéro", "Bluetooth late? Go below zero", "sync synchro lag headphones casque audio"),
        new("passthrough", "Envoyer Dolby et DTS à l’ampli", "Send Dolby and DTS to the amplifier", "", "", "passthrough bitstream atmos sound bar barre de son receiver hdmi tel quel as is"),
        new("engine", "Moteur vidéo", "Video engine", "", "", "mpv libmpv player lecteur dll location emplacement"),
        // Home & library
        new("home-rows", "Rangées de l’accueil", "Home rows", "", "", "order hide ordre masquer continue watching"),
        new("hero", "Faire défiler les titres en vedette", "Rotate the featured titles", "", "", "animate home animer accueil banner bannière carousel carrousel"),
        new("poster-size", "Taille des affiches", "Poster size", "", "", "density densité bigger compact grandes"),
        new("spoilers", "Cacher les spoilers", "Hide spoilers", "Floute les épisodes pas encore commencés", "Blurs the episodes you haven’t started", "blur summary résumé picture image"),
        new("missing", "Montrer les épisodes manquants", "Show missing episodes", "", "", "tvdb aired sortis"),
        new("offline", "Titres gardés sur {ce pc}", "Titles kept on {this pc}", "", "", "offline folder storage hors connexion hors ligne dossier download télécharger"),
        new("offline-folder", "Dossier des nouveaux", "Folder for new ones", "", "", "offline location emplacement"),
        new("offline-clear", "Tout retirer de {ce pc}", "Remove all from {this pc}", "", "", "offline delete supprimer space place"),
        // Away from home
        new("away-you", "Toi, sur ce PC", "You, on this PC", "Tailscale intégré, rien à installer", "Built-in Tailscale, nothing to install", "tailscale vpn remote distance ailleurs sign in connecter"),
        new("away-you/mac", "Toi, sur ce Mac", "You, on this Mac", "Tailscale intégré, rien à installer", "Built-in Tailscale, nothing to install", "tailscale vpn remote distance ailleurs sign in connecter"),
        new("away-family", "Famille et amis", "Family and friends", "Par les liens que tu envoies", "Through the links you send", "tailscale home foyer remote distance ailleurs invite"),
        new("away-party", "Invités d’une party", "Party guests", "N’ouvre que la page de la party à Internet", "Opens only the party page to the Internet", "funnel tailscale guest guests link lien address adresse powershell"),
        // Friends, devices
        new("add-friend", "Inviter un ami", "Invite a friend", "Son propre compte, qui ne voit que ce que tu choisis", "Their own account, which sees only what you choose", "add ajouter account compte friends amis libraries"),
        new("allow-device", "Autoriser un appareil avec un code", "Allow a device with a code", "", "", "quick connect 6 digits chiffres sign in phone téléphone connecter tv"),
        new("party", "Ton lien de party", "Your party link", "Pour une soirée ensemble", "For one evening together", "guest guests invité invités watch together regarder ensemble"),
        // Library care
        new("fix", "Titres à corriger", "Titles to fix", "", "", "identify wrong poster identifier affiche unknown inconnu"),
        new("failures", "Lectures ratées signalées", "Reported playback failures", "", "", "can’t play this lecture impossible error report iphone erreur logs"),
        new("auto-subtitles", "Sous-titres automatiques", "Automatic subtitles", "", "", "opensubtitles subdl sdh sync download captions"),
        new("tvdb", "Épisodes manquants et sorties", "Missing episodes and air dates", "", "", "thetvdb calendar calendrier upcoming"),
        new("intro", "Repérer intros et génériques", "Find intros and credits", "", "", "intro skipper skip passer opening ending"),
        new("file-checks", "Vérifier l’état des fichiers", "Check files for damage", "La nuit, tous les trois mois", "At night, every three months", "corrupt corrompu fingerprint empreinte abîmé hash broken"),
        new("collections", "Sagas de films", "Movie collections", "", "", "saga group ranger tmdb"),
        new("previews", "Aperçus de la barre de lecture", "Seek bar previews", "", "", "trickplay thumbnails images vignettes"),
        // Jellyfin server
        new("viewers", "En ce moment", "Watching now", "", "", "who stop playback viewers qui regarde arrêter jellyfin"),
        new("backup", "Sauvegarde", "Backup", "", "", "restore copy restaurer copier save"),
        new("backup-copy", "Copier aussi vers", "Copy also to", "", "", "backup sauvegarde folder dossier drive disque"),
        new("backup-folder", "Dossier sur ce PC", "Folder on this PC", "", "", "backup sauvegarde open ouvrir"),
        new("disks", "Santé des disques", "Disk health", "", "", "smart drive hdd ssd smartmontools température"),
        new("gpu", "Convertir avec la carte graphique", "Convert with the graphics card", "Démarre plus vite sur téléphone", "Faster start on phones", "gpu transcoding transcodage nvidia intel amd nvenc qsv processor processeur"),
        new("move", "Déménager vers un autre serveur", "Move to another server", "", "", "nas new pc nouveau migrate migrer transfer transférer"),
        new("extension", "Extension Mira sur Jellyfin", "Mira’s extension on Jellyfin", "", "", "plugin install installer update"),
        // Downloads
        new("torlink-import", "Ranger automatiquement dans Jellyfin", "Sort into Jellyfin automatically", "", "", "import rename renommer move déplacer torlink"),
        new("torlink-remote", "Télécharger depuis tes autres appareils", "Download from your other devices", "Mira doit rester ouvert sur ce PC", "Mira must stay open on this PC", "remote iphone mac distance torlink"),
        new("torlink-sources", "Plus de sources de recherche", "More search sources", "Knaben, AnimeTosho, Torrents-CSV et AniList reçoivent ta recherche et l’adresse IP de ce PC", "Knaben, AnimeTosho, Torrents-CSV and AniList get your search and this PC’s IP address", "torrent sites indexers torlink"),
        new("torlink-folders", "Dossiers de la bibliothèque", "Library folders", "", "", "movies shows anime films séries path chemin torlink"),
        new("torlink-movies", "Films", "Movies", "", "", "folder dossier path"),
        new("torlink-series", "Séries", "Shows", "", "", "folder dossier path"),
        new("torlink-anime", "Animes", "Anime", "", "", "folder dossier path"),
        new("torlink-advanced", "Avancé", "Advanced", "", "", "torlink"),
        new("torlink-share", "Continuer à partager dans TorLink", "Keep sharing in TorLink", "Sans prendre plus de place sur le même disque", "Takes no more room on the same drive", "seed seeding torrent"),
        new("torlink-path", "Emplacement de TorLink", "TorLink’s location", "", "", "folder dossier path install"),
        // Security
        new("accounts", "Comptes", "Accounts", "", "", "password passwords mot de passe pin code admin administrator users utilisateurs"),
        new("connected-devices", "Appareils connectés", "Connected devices", "", "", "sign out déconnecter session pc phone téléphone"),
        new("reach", "Accessible depuis", "Reachable from", "", "", "internet wi-fi firewall pare-feu network réseau"),
        // Family
        new("home-devices", "Appareils du foyer", "Devices in the home", "", "", "remove retirer phone tv téléphone"),
        new("home-link", "Lien du foyer", "Home link", "Pour un appareil loin de chez toi", "For a device away from home", "send envoyer qr family famille tailscale"),
        new("home-password", "Mot de passe du foyer", "Home password", "Le changer déconnecte les autres appareils", "Changing it signs the other devices out", "change changer family famille pin home link lien du foyer qr send envoyer"),
        // Discord
        new("discord", "Montrer ce que je regarde sur Discord", "Show what I watch on Discord", "", "", "rich presence status statut activity activité"),
        new("discord-card", "Ce que tes amis voient", "What friends see", "", "", "discord style card carte buttons boutons poster"),
        new("discord-hidden", "Ce qui reste caché", "What stays hidden", "", "", "discord hide private privé adult mature libraries"),
        new("discord-pause", "Mettre en pause", "Pause it for now", "Jusqu’à ce que tu le remettes, ou que Mira se ferme", "Until you turn it back on, or Mira closes", "discord invisible incognito"),
        // Anime lists
        new("anime-tick", "Cocher les épisodes que je termine", "Tick episodes when I finish them", "", "", "anilist myanimelist mal scrobble progress progression cochage"),
        new("anime-private", "Garder privé sur AniList ce que Mira ajoute", "Keep what Mira adds private on AniList", "", "", "hide cacher profil profile public activity activité"),
        new("anime-discover", "Montrer ma liste dans Découvrir", "Show my list in Discover", "", "", "anilist myanimelist mal planning à voir"),
        new("anime-follows", "Ma liste suit", "My list follows", "Découvrir et les fiches lisent celle-ci", "Discover and title pages read this one", "anilist myanimelist mal main principale"),
        new("anime-sent", "Envoyé récemment", "Sent lately", "", "", "anilist myanimelist mal undo annuler log history historique"),
        new("anime-client", "Utiliser un autre Client ID", "Use another Client ID", "Administrateurs seulement", "Administrators only", "myanimelist mal api key clé"),
    ];

    /// <summary>Every line's key, for the tests.</summary>
    public static IEnumerable<string> Keys => All.Select(x => x.Key);

    /// <summary>
    /// The line <paramref name="key"/> in Mira's language; its hidden words hold its name in the other language too, so
    /// « sous-titres » finds it in an English Mira.
    /// </summary>
    public static SettingText Of(string key, bool mac = false)
    {
        var entry = mac && All.FirstOrDefault(x => x.Key == key + "/mac") is { } own ? own
            : All.FirstOrDefault(x => x.Key == key) ?? throw new ArgumentException($"No setting « {key} ».", nameof(key));
        string Here(string text) => text.Replace("{ce pc}", mac ? "ce Mac" : "ce PC", StringComparison.Ordinal).Replace("{this pc}", mac ? "this Mac" : "this PC", StringComparison.Ordinal);
        return new(Here(L(entry.French, entry.English)), Here(L(entry.FrenchAbout, entry.EnglishAbout)), entry.Words + " " + Here(L(entry.English, entry.French)));
    }
    /// <summary>Whether <paramref name="query"/> finds the line <paramref name="key"/> (<see cref="SheetWindow.Matches(string, string, string)"/>).</summary>
    public static bool Finds(string key, string query, bool mac = false)
    {
        var text = Of(key, mac);
        return SheetWindow.Matches(text.Name + " " + text.Words, text.About, query);
    }

    /// <summary>To whom a connection of <see cref="Privacy"/> goes, in a few words on its line; everything about it is under the line, whole.</summary>
    /// <param name="server">The name or the address of the Jellyfin server, when there is one.</param>
    public static string Destination(string connection, string? server = null) => connection switch
    {
        "jellyfin" => server is { Length: > 0 } ? server : "Jellyfin",
        "discovery" => L("Ton réseau local", "Your home network"),
        "updates" or "jellyfin-releases" or "extension" => "GitHub",
        "tailscale" or "home-node" or "funnel" or "home-tailnet" => "Tailscale",
        "trailers" => L("YouTube, dans ton navigateur", "YouTube, in your browser"),
        "discord" => L("Discord, sur cet ordinateur", "Discord, on this computer"),
        "installs" => L("Leurs sites officiels", "Their official sites"),
        "torrents" => "BitTorrent",
        "metadata" or "discover" => "TMDB",
        "subtitles" => "OpenSubtitles, SubDL",
        "tvdb" => "TheTVDB",
        "intro-skipper" => "GitHub, jsDelivr",
        "anilist" => "AniList",
        "mal" => "MyAnimeList",
        "anime-seasons" => "GitHub",
        "torrent-search" => L("Sites de torrents", "Torrent sites"),
        _ => throw new ArgumentException($"No short destination for « {connection} ».", nameof(connection)),
    };

    /// <summary>
    /// « Settings explained », a topic of Help: what the lines no longer say, each under its setting's name. Privacy and
    /// security are not here: their texts stay whole in their own pages.
    /// </summary>
    public static string HelpTitle => L("Les réglages expliqués", "Settings explained");
    public static string HelpAbout => L("Ce que font les réglages dont le nom ne dit pas tout.", "What the settings do when their name doesn’t say it all.");
    public static IReadOnlyList<(string Name, string Text)> Explained(bool mac = false)
    {
        (string, string) Line(string key, string french, string english) => (Of(key, mac).Name, L(french, english));
        List<(string, string)> lines =
        [
            Line("quality", "« Automatique » s’adapte à ta connexion, chez toi comme ailleurs. Elle se change aussi dans le lecteur, sous ⋮.", "“Automatic” adapts to your connection, at home or away. You can also change it in the player, under ⋮."),
            Line("resume", "Quelques secondes avant l’endroit où tu t’es arrêté, pour retrouver le fil.", "A few seconds before the spot where you stopped, to pick up the thread."),
            Line("still-watching", "Après 3 épisodes de suite sans rien toucher, Mira s’arrête et demande avant le suivant.", "After 3 episodes in a row without touching anything, Mira stops and asks before the next one."),
            Line("auto-skip", "Tout seul, quand Jellyfin les a repérés. Sinon, la touche S les passe.", "On its own, when Jellyfin has found them. Otherwise, S skips them."),
            Line("trailer-first", "Quand un film part du début, sa bande-annonce gardée sur ton serveur passe d’abord, comme au cinéma. Jamais celles du web, jamais en reprise ni dans un groupe.", "When a film starts from the beginning, its trailer kept on your server plays first, as at the cinema. Never those from the web, never when resuming or in a group."),
            Line("subtitle-language", "Si le fichier n’en a pas dans ta langue, Mira prend l’anglais. Ils sont choisis parmi les pistes du fichier ; tu peux en changer pendant la lecture. Pour l’audio : l’anglais quand le fichier n’a pas ta langue (après l’anglais, le français).", "If the file has none in your language, Mira takes English. They are picked from the file’s tracks; you can change them during playback. For the audio: English when the file doesn’t have your language (after English, French)."),
            Line("subtitle-look", "L’aperçu est indicatif. Tous les sous-titres suivent ces réglages, ceux des animes compris (leurs panneaux gardent leur look). Ceux en images (Blu-ray, DVD) ne suivent que la taille et la hauteur.", "The preview is approximate. Every subtitle follows these settings, anime’s included (their on-screen signs keep their own look). Picture subtitles (Blu-ray, DVD) only follow the size and height."),
            Line("subtitle-keep", "Un fichier chargé dans le lecteur part aussi sur Jellyfin, si ton compte a le droit d’ajouter des sous-titres. Sinon, il ne vaut que pour cette lecture.", "A file you load in the player goes to Jellyfin too, if your account may add subtitles. Otherwise it’s only for that playback."),
            (Of("picture", mac).Name, mac
                ? L("« Maximale » ajoute la mise à l’échelle la plus fine. Si ce Mac ne suit pas, Mira baisse d’un cran jusqu’à ce que tu le quittes.", "“Maximum” adds the finest scaling. If this Mac can’t keep up, Mira steps down a level until you quit it.")
                : L("« Cinéma » rend les mouvements fluides, « Maximale » demande une vraie carte graphique. Si ce PC ne suit pas, Mira baisse d’un cran et te le dit.", "“Cinema” makes motion smooth, “Maximum” needs a dedicated graphics card. If this PC can’t keep up, Mira steps down a level and tells you.")),
            Line("audio-delay", "Si le son arrive après l’image (casque Bluetooth), choisis une valeur sous zéro : il part plus tôt. Gardé d’un film à l’autre.", "If the sound comes after the picture (Bluetooth headphones), pick a value below zero: it plays earlier. Kept from film to film."),
            Line("passthrough", "Pour un ampli ou une barre de son qui décode le Dolby et le DTS, Atmos compris. Le volume se règle alors sur l’ampli. À la prochaine lecture.", "For an amplifier or sound bar that decodes Dolby and DTS, Atmos included. The volume is then set on the amplifier. From the next playback."),
            Line("missing", "Sur la page d’une série, les épisodes sortis qui ne sont pas dans ta bibliothèque, d’après TheTVDB. Ceux à venir restent.", "On a series’ page, aired episodes that aren’t in your library, from TheTVDB. Coming ones stay."),
            Line("offline", "Sur la page d’un film ou d’une série, « Garder » copie son fichier ici, pour le regarder sans connexion.", "On a movie’s or a show’s page, “Keep” copies its file here, to watch it offline."),
            Line("couch", Couch.Description + " " + Couch.Keys + (mac ? "" : " " + Couch.MenuKeys), Couch.Description + " " + Couch.Keys + (mac ? "" : " " + Couch.MenuKeys)),
            Line("discord-pause", "Se met aussi en pause dans le menu ⋮ du lecteur" + (mac ? "." : " et dans le menu de l’icône près de l’horloge."), "You can also pause it in the player’s ⋮ menu" + (mac ? "." : " and in the menu of the icon by the clock.")),
            Line("anime-tick", "Dans Mira ou toute app Jellyfin, sur chaque liste connectée. La progression ne fait que monter, et une saison finie devient Terminée.", "In Mira or any Jellyfin app, on each list connected. Progress only goes up, and a finished season becomes Completed."),
            Line("anime-private", "Les anime ajoutés par Mira restent hors de ton profil et de ton activité publics sur AniList. MyAnimeList n’a pas d’entrée privée.", "Anime added by Mira stay out of your public AniList profile and activity. MyAnimeList has no private entries."),
            Line("anime-discover", "« Ma liste » : prêts à voir, à récupérer, et les nouvelles saisons de ce que tu as fini.", "“My list”: ready to watch, to get, and new seasons of what you finished."),
            Line("anime-follows", "Avec deux listes, celle que montrent Découvrir et les fiches. Mira ne recopie jamais une liste dans l’autre.", "With two lists, the one Discover and title pages show. Mira never copies one list into the other."),
            (Of("auto-subtitles", mac).Name, L("La recherche part à l’arrivée d’un titre, puis pendant un mois, jamais pendant une lecture. Un titre qui a déjà ses sous-titres n’est pas touché. Le recalage se fait sur une piste du fichier, sinon sur les voix, en une minute ou deux.", "The search starts when a title arrives, then goes on for a month, never while something plays. A title that has its subtitles is left alone. They are matched to a track of the file, or else to the voices, in a minute or two.")),
            (Mira.Core.Family.HomeText.CanDownload, L("Dans « Famille » : ouvre Téléchargements à ce profil sans en faire un administrateur.", "In “Family”: opens Downloads to this profile without making it an administrator.")),
            Line("episode-notices", "Quand un épisode d’une série que tu suis arrive. Tant que Mira est ouvert, même réduit.", "When an episode of a show you follow arrives. While Mira is open, even minimized."),
            Line("recap", "D’après Jellyfin : chaque film ou épisode vu jusqu’au bout compte une fois, à sa dernière lecture, sur tous tes appareils.", "From Jellyfin: each movie or episode watched to the end counts once, at its last playback, on all your devices."),
        ];
        if (!mac) lines.AddRange(
        [
            Line("sign-in-start", "Après un redémarrage, une mise à jour de Windows par exemple, Mira revient tout seul près de l’horloge : séries suivies, téléchargements de tes autres appareils et qBittorrent repartent.", "After a restart, a Windows update for instance, Mira comes back by itself by the clock: followed shows, your other devices’ downloads and qBittorrent pick up again."),
            Line("file-checks", "La nuit, quand personne ne regarde, Mira lit chaque fichier de ta bibliothèque et garde son empreinte, puis le relit tous les trois mois. Un fichier abîmé, tronqué ou disparu apparaît dans Téléchargements, « À remplacer », avant que tu tombes dessus.", "At night, when nobody watches, Mira reads every file of your library and keeps its fingerprint, then reads it again every three months. A damaged, cut short or gone file shows up in Downloads, “To replace”, before you run into it."),
            Line("collections", "La page d’un film montre les autres films de sa saga quand Jellyfin les range ensemble, d’après TMDb, à chaque analyse de la bibliothèque. Pour l’arrêter : Tableau de bord de Jellyfin → Médiathèques → Films → « Ajouter automatiquement à la collection ».", "A movie’s page shows the other movies of its collection when Jellyfin groups them, from TMDb, at each library scan. To stop it: Jellyfin’s Dashboard → Libraries → Movies → “Automatically add to collection”."),
            Line("previews", "En survolant la barre du lecteur, l’image du moment visé. Jellyfin prépare ceux des nouveaux titres chaque nuit, à côté de ses fichiers. Pour l’arrêter : Tableau de bord de Jellyfin → Médiathèques → la bibliothèque → images trickplay.", "Hovering over the player’s bar shows the picture at that moment. Jellyfin makes those of new titles every night, next to its files. To stop it: Jellyfin’s Dashboard → Libraries → the library → trickplay image extraction."),
            Line("gpu", "Quand un fichier ne se lit pas tel quel sur ton téléphone, Jellyfin le convertit pendant que tu regardes. Avec la carte graphique, la lecture démarre plus vite et le PC chauffe moins. Mira l’essaie d’abord sur un de tes titres : si la carte n’y arrive pas, rien ne change.", "When a file doesn’t play as it is on your phone, Jellyfin converts it while you watch. With the graphics card, playback starts faster and the PC runs cooler. Mira first tries it on one of your titles: if the card can’t do it, nothing changes."),
            Line("disks", "Mira demande à chaque disque comment il va (SMART) et te prévient ici et à l’accueil avant qu’il lâche.", "Mira asks each disk how it is doing (SMART) and warns you here and at Home before one gives up."),
            Line("failures", "Quand un titre refuse de se lire sur un téléphone, « Envoyer le détail à Jellyfin » le range ici : ce que contient le fichier et ce que Mira a essayé. Jellyfin les garde quelques jours, avec ses journaux.", "When a title won’t play on a phone, “Send the details to Jellyfin” puts it here: what the file contains and what Mira tried. Jellyfin keeps them a few days, with its logs."),
        ]);
        return lines;
    }
}
