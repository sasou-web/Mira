import Foundation

/// The words of « Anime lists », those of AnimeText, MyList and AnimeRules in Core, in the language Mira shows. A sentence
/// that names a list says it by its site, never « the site ».
enum AnimeText {
    static var french: Bool { Discovery.french }
    private static func words(_ fr: String, _ en: String) -> String { Discovery.words(fr, en) }
    private static func count(_ n: Int, _ frOne: String, _ frMany: String, _ enOne: String, _ enMany: String) -> String {
        "\(n) " + (french ? (n <= 1 ? frOne : frMany) : (n == 1 ? enOne : enMany))
    }
    private static func episodes(_ n: Int) -> String { count(n, "épisode", "épisodes", "episode", "episodes") }

    // MARK: Dates (.NET writes up to seven digits of a second, which ISO8601DateFormatter refuses)

    static func date(_ text: String?) -> Date? {
        guard let text else { return nil }
        return ISO8601DateFormatter().date(from: text.replacingOccurrences(of: #"\.\d+"#, with: "", options: .regularExpression))
    }
    private static var locale: Locale {
        // The hours as the iPhone writes them, the words in Mira's language.
        Locale(identifier: french ? "fr_FR" : Locale.current.identifier.hasPrefix("en") ? Locale.current.identifier : "en_US")
    }
    private static func time(_ at: Date) -> String { at.formatted(Date.FormatStyle(date: .omitted, time: .shortened, locale: locale)) }
    private static func day(_ at: Date) -> String { at.formatted(Date.FormatStyle(locale: locale).month(.wide).day()) }
    private static func fullDate(_ at: Date) -> String { at.formatted(Date.FormatStyle(locale: locale).day().month(.wide).year()) }
    private static func days(from at: Date, to now: Date) -> Int {
        let calendar = Calendar.current
        return calendar.dateComponents([.day], from: calendar.startOfDay(for: at), to: calendar.startOfDay(for: now)).day ?? 0
    }
    /// « 21:40 » the same day, « December 19 » otherwise.
    static func moment(_ at: Date, _ now: Date) -> String { Calendar.current.isDate(at, inSameDayAs: now) ? time(at) : day(at) }
    /// « synced just now », « synced 2 min ago », « synced at 21:40 », « synced December 19 ».
    static func synced(_ at: Date?, _ now: Date) -> String {
        guard let at else { return "" }
        let minutes = Int(now.timeIntervalSince(at) / 60)
        if minutes < 1 { return words("synchronisé à l’instant", "synced just now") }
        if minutes < 60 { return words("synchronisé il y a \(minutes) min", "synced \(minutes) min ago") }
        let today = Calendar.current.isDate(at, inSameDayAs: now)
        return words("synchronisé \(today ? "à" : "le") \(moment(at, now))", "synced \(today ? "at " : "")\(moment(at, now))")
    }
    /// « Today, 21:40 », « Yesterday », « December 19 ».
    static func when(_ at: Date?, _ now: Date) -> String {
        guard let at else { return "" }
        return switch days(from: at, to: now) {
        case ...0: words("Aujourd’hui, ", "Today, ") + time(at)
        case 1: words("Hier", "Yesterday")
        default: day(at)
        }
    }

    // MARK: Names

    static func name(_ status: AnimeStatus) -> String {
        switch status {
        case .planning: words("À voir", "Planning")
        case .watching: words("En cours", "Watching")
        case .completed: words("Terminé", "Completed")
        case .paused: words("En pause", "Paused")
        case .dropped: words("Abandonné", "Dropped")
        }
    }
    /// « TV », « Movie »… in Mira's words; the site's own for one it does not list.
    static func format(_ format: String?) -> String {
        switch format?.uppercased() {
        case nil, "": ""
        case "TV_SHORT": words("TV, court", "TV short")
        case "MOVIE": words("Film", "Movie")
        case "SPECIAL", "TV_SPECIAL": words("Spécial", "Special")
        case "MUSIC", "CM", "PV": words("Clip", "Music")
        case let other?: other
        }
    }
    static func length(_ minutes: Int) -> String {
        if minutes < 60 { return "\(minutes) min" }
        let hours = minutes / 60, rest = minutes % 60
        if rest == 0 { return words("\(hours) h 00", "\(hours) hr") }
        return words("\(hours) h \(String(format: "%02d", rest))", "\(hours) hr \(rest) min")
    }
    private static func length(_ title: AnimeTitle) -> String {
        if let n = title.episodes, n > 1 { return episodes(n) }
        return title.minutes.flatMap { $0 > 0 ? length($0) : nil } ?? ""
    }
    /// « TV · 2023 · 28 episodes »: what tells two anime of the same name apart.
    static func facts(_ title: AnimeTitle) -> String {
        [format(title.format), title.year.map { String($0) } ?? "", length(title)].filter { !$0.isEmpty }.joined(separator: " · ")
    }
    private static func rating(_ title: AnimeTitle) -> String {
        guard let rating = title.rating, rating > 0 else { return "" }
        let text = String(format: "%.1f", rating)
        return "★ " + (french ? text.replacingOccurrences(of: ".", with: ",") : text)
    }

    // MARK: Settings → Anime lists

    static var title: String { words("Listes d’anime", "Anime lists") }
    static var about: String { words("Ton AniList ou ton MyAnimeList, tenu à jour pendant que tu regardes.", "Your AniList or MyAnimeList, kept up to date while you watch.") }
    static var connect: String { words("Se connecter", "Connect") }
    static var disconnect: String { words("Se déconnecter", "Disconnect") }
    static var again: String { words("Réessayer", "Try again") }
    static var signInAgain: String { words("Se reconnecter", "Sign in again") }
    static var cancel: String { words("Annuler", "Cancel") }
    static var headline: String { words("Ta liste, tenue à jour pendant que tu regardes", "Your list, kept up to date while you watch") }
    static var notConnected: String { words("Pas connecté", "Not connected") }
    static var approve: String { words("Tu acceptes sur le site lui-même. Mira ne voit jamais ton mot de passe.", "You approve on the site itself. Mira never sees your password.") }
    static var learnsShort: String { words("Les anime que tu finis et tes notes, envoyés par ton serveur Jellyfin.", "The anime you finish and your scores, sent by your Jellyfin server.") }
    static func openList(_ site: String) -> String { words("Ouvrir \(AnimeSites.name(site))", "Open \(AnimeSites.name(site))") }
    static var reading: String { words("Lecture de tes listes…", "Reading your lists…") }
    static var oneIsEnough: String { words("Une seule suffit. Si tu tiens les deux, Mira coche les deux.", "One is enough. If you keep both, Mira ticks both.") }
    static var connectToo: String { words("Pas connecté. Connecte-le aussi, et Mira coche les deux.", "Not connected. Connect it too, and Mira ticks both.") }
    static var notOffered: String { words("Demande l’extension Mira publiée, ou un Client ID donné par un administrateur.", "Needs Mira’s released extension, or a Client ID given by an administrator.") }
    static var gains: String { words("Ce que tu y gagnes", "What you get") }
    static var gainLines: [(symbol: String, title: String, text: String)] {
        [("checkmark", words("Les épisodes se cochent seuls", "Episodes tick themselves"),
          words("Quand tu en finis un, dans Mira ou toute app Jellyfin, sur n’importe quel appareil. Tu peux le couper.", "When you finish one, in Mira or any Jellyfin app, on any device. You can switch it off.")),
         ("safari", words("Ta liste dans Mira", "Your list in Mira"),
          words("Ce que tu veux voir : Regarder si c’est dans ta bibliothèque, Obtenir sinon.", "What you plan to watch: Play if it is in your library, Get if it is not.")),
         ("star", words("Noter et ajouter depuis une fiche", "Rate and add from a title"),
          words("Statut, progression et note sur la page d’un anime, sans ouvrir de site.", "Status, progress and score on an anime’s page, without opening a site."))]
    }
    static var learns: String { words("Ce qu’apprend le site que tu connectes", "What the site you connect learns") }
    static var learnsOnly: (lead: String, text: String) {
        (words("Seulement les anime que tu regardes ou ajoutes :", "Only about anime you watch or add:"),
         words("lequel, l’épisode atteint, son statut et la note que tu lui donnes. C’est ton serveur Jellyfin qui l’envoie, jamais cet appareil : le site voit l’adresse internet de ton serveur.",
               "which one, the episode you reached, its status and the score you give. It is sent by your Jellyfin server, never by this device, so the site sees your server’s internet address."))
    }
    static var learnsNever: (lead: String, text: String) {
        (words("Jamais :", "Never:"),
         words("les films et séries qui ne sont pas des anime, les noms de fichiers, l’adresse de ton Jellyfin ni ton compte. Les deux sites montrent ta liste sur ton profil public, sauf si tu l’y caches.",
               "films and shows that are not anime, file names, your Jellyfin address or account. Both sites show your list on your public profile unless you hide it there."))
    }
    static func forWhom(_ name: String) -> String {
        words("Pour \(name) seulement. Chaque personne du foyer connecte la sienne.", "For \(name) only. Each person of your home connects their own.")
    }
    static var notOfficial: String { words("Mira n’est pas une app officielle d’AniList ni de MyAnimeList.", "Mira is not an official AniList or MyAnimeList app.") }
    static var oldExtension: String {
        words("L’extension Mira de ton Jellyfin est trop ancienne pour les listes d’anime. Elle se met à jour quand un administrateur ouvre la dernière version de Mira sur un PC ou un Mac, dès que personne ne regarde.",
              "Your Jellyfin’s Mira extension is too old for anime lists. It updates when an administrator opens the latest Mira on a PC or a Mac, as soon as nobody is watching.")
    }
    static var whileYouWatch: String { words("Pendant que tu regardes", "While you watch") }
    static var tickTitle: String { words("Cocher les épisodes que je termine", "Tick episodes when I finish them") }
    static func tickAbout(both: Bool) -> String {
        both ? words("Dans Mira ou toute app Jellyfin, sur les deux listes. La progression ne fait que monter, et une saison finie devient Terminée.", "In Mira or any Jellyfin app, on both lists. Progress only goes up, and a finished season becomes Completed.")
            : words("Dans Mira ou toute app Jellyfin. La progression ne fait que monter, et une saison finie devient Terminée.", "In Mira or any Jellyfin app. Progress only goes up, and a finished season becomes Completed.")
    }
    static var privateTitle: String { words("Garder privé sur AniList ce que Mira ajoute", "Keep what Mira adds private on AniList") }
    static var privateAbout: String { words("Les anime ajoutés par Mira restent hors de ton profil et de ton activité publics sur AniList.", "Anime added by Mira stay out of your public AniList profile and activity.") }
    static var discoverTitle: String { words("Montrer ma liste dans Découvrir", "Show my list in Discover") }
    static var discoverAbout: String { words("Prêts à voir, à récupérer, et les nouvelles saisons de ce que tu as fini.", "Ready to watch, to get, and new seasons of what you finished.") }
    static var followsTitle: String { words("Ma liste suit", "My list follows") }
    static var followsAbout: String { words("Découvrir et les fiches lisent celle-ci. Mira ne recopie jamais une liste dans l’autre.", "Discover and title pages read this one. Mira never copies one list into the other.") }
    static var sentTitle: String { words("Envoyé récemment", "Sent lately") }
    static var sentKept: String { words("Gardé 30 jours sur ton serveur.", "Kept 30 days on your server.") }
    static var sentNone: String { words("Rien encore. Finis un épisode d’anime : il apparaît ici, avec de quoi l’annuler.", "Nothing yet. Finish an episode of an anime: it shows here, with a way to undo it.") }
    static var seeAll: String { words("Tout voir", "See all") }
    static var undo: String { words("Annuler", "Undo") }
    static var undoneNotWhole: String { words("Cette liste a changé depuis : Mira l’a laissée comme elle est.", "That list changed since: Mira left it as it is.") }
    static var unsureTitle: String { words("Saisons à relier", "Seasons to link") }
    static func unsureLine(_ x: AnimeUnsure) -> String { x.season.map { words("\(x.name) · saison \($0)", "\(x.name) · Season \($0)") } ?? x.name }
    static var choose: String { words("Choisir…", "Choose…") }
    static var clientTitle: String { words("Utiliser un autre Client ID", "Use another Client ID") }
    static var clientWho: String { words("administrateurs seulement", "administrators only") }
    static var clientAbout: String { words("Crées-en un sur MyAnimeList (Settings, API) et colle-le ici. Il sert à tout ce serveur ; chacun s’y reconnecte ensuite.", "Make one on MyAnimeList (Settings, API) and paste it here. It serves everyone on this server, who then sign in to it again.") }
    static var clientOwn: String { words("Ce serveur utilise le Client ID d’un administrateur. Vide, celui de Mira revient.", "This server uses an administrator’s Client ID. Left empty, Mira’s own comes back.") }
    static var save: String { words("Enregistrer", "Save") }
    static func secondTitle(_ site: String) -> String { words("\(AnimeSites.name(site)) est connecté", "\(AnimeSites.name(site)) is connected") }
    static func secondText(_ differ: Int) -> String {
        differ == 0 ? words("Tes deux listes sont pareilles. Mira coche les deux à partir de maintenant.", "Your two lists are the same. Mira ticks both from now on.")
            : words("Tes deux listes diffèrent sur \(differ) anime. Mira les laisse comme elles sont, et coche les deux à partir de maintenant.", "Your two lists differ on \(differ) anime. Mira leaves them as they are, and ticks both from now on.")
    }
    static var done: String { words("Terminé", "Done") }

    /// « 4 watching · 23 planning · 112 completed · synced 2 min ago », or what stops this list.
    static func siteLine(_ site: AnimeSiteState, now: Date) -> String {
        switch site.problem {
        case .signIn:
            if let ends = date(site.ends), ends <= now { return words("Connexion terminée le \(fullDate(ends))", "Connection ended on \(fullDate(ends))") }
            return words("Connexion terminée", "Connection ended")
        case .down:
            return (date(site.since).map { words("Ne répond pas depuis \(moment($0, now)).", "Not answering since \(moment($0, now)).") } ?? words("Ne répond pas.", "Not answering."))
                + (site.waiting > 0 ? " " + waitingLine(site.waiting) : "")
        case .refused:
            return words("N’accepte plus Mira", "No longer accepts Mira") + (site.waiting > 0 ? ". " + waitingLine(site.waiting) : "")
        case .works:
            return [words("\(site.watching) en cours", "\(site.watching) watching"), words("\(site.planning) à voir", "\(site.planning) planning"),
                    count(site.completed, "terminé", "terminés", "completed", "completed"), synced(date(site.synced), now)].filter { !$0.isEmpty }.joined(separator: " · ")
        }
    }
    private static func waitingLine(_ n: Int) -> String {
        n == 1 ? words("1 épisode attend sur ton serveur et sera coché à son retour.", "1 episode is waiting on your server and will be ticked when it is back.")
            : words("\(n) épisodes attendent sur ton serveur et seront cochés à son retour.", "\(n) episodes are waiting on your server and will be ticked when it is back.")
    }

    /// What a list that no longer works asks: its lead, then the rest; nil when it works, or is only out of reach for now.
    static func banner(_ site: AnimeSiteState, _ all: [AnimeSiteState]) -> (lead: String, text: String)? {
        let name = AnimeSites.name(site.site)
        switch site.problem {
        case .signIn:
            let kept = site.waiting == 0 ? words("Rien n’est perdu.", "Nothing was lost.")
                : site.waiting == 1 ? words("Rien n’est perdu : 1 épisode attend d’y être coché.", "Nothing was lost: 1 episode is waiting to be ticked there.")
                : words("Rien n’est perdu : \(site.waiting) épisodes attendent d’y être cochés.", "Nothing was lost: \(site.waiting) episodes are waiting to be ticked there.")
            return (words("\(name) demande de te reconnecter.", "\(name) asks you to sign in again."),
                    (site.site == AnimeSites.aniList ? words("Sa connexion dure un an.", "Its connection lasts one year.")
                        : words("Sa connexion se renouvelle seule, sauf si ton serveur reste éteint plus d’un mois.", "Its connection renews itself, unless your server stays off for over a month.")) + " " + kept)
        case .refused:
            let other = all.first { $0.connected && $0.site != site.site && $0.problem == .works }.map { AnimeSites.name($0.site) }
            return (words("\(name) n’accepte plus Mira.", "\(name) no longer accepts Mira."),
                    words("Les épisodes finis sont gardés sur ton serveur.", "Finished episodes are kept on your server.") + (other.map { words(" \($0) marche toujours.", " \($0) still works.") } ?? ""))
        case .works, .down: return nil
        }
    }

    /// A line of « Sent lately »: « episode 17 ticked », « episodes 8 to 11 ticked ».
    static func said(_ sent: AnimeSent) -> String {
        if sent.undone { return words("annulé", "undone") }
        if sent.kind == "tick" {
            if sent.from >= sent.to { return words("épisode \(sent.to) coché", "episode \(sent.to) ticked") }
            return sent.to == sent.from + 1 ? words("épisodes \(sent.from) et \(sent.to) cochés", "episodes \(sent.from) and \(sent.to) ticked")
                : words("épisodes \(sent.from) à \(sent.to) cochés", "episodes \(sent.from) to \(sent.to) ticked")
        }
        return sent.kind == "add" ? words("ajouté à « \(name(sent.status)) »", "added to \(name(sent.status))") : words("modifié dans Mira", "changed in Mira")
    }

    // MARK: What went wrong, and the notices

    static func failed(_ error: Error, _ site: String? = nil) -> String {
        let name = site.map(AnimeSites.name) ?? words("Ta liste", "Your list")
        return switch error as? JellyfinError {
        case .http(409): words("Cette connexion n’a pas été demandée ici, ou il y a plus de dix minutes. Touche de nouveau « Se connecter ».", "This sign-in wasn’t asked for here, or more than ten minutes ago. Touch “Connect” again.")
        case .list(.signIn): words("\(name) demande de te reconnecter, dans Réglages → Listes d’anime.", "\(name) asks you to sign in again, in Settings → Anime lists.")
        case .list(.refused): words("\(name) refuse Mira pour l’instant.", "\(name) turns Mira away for now.")
        case .list: words("\(name) ne répond pas. Réessaie dans un moment.", "\(name) isn’t answering. Try again in a moment.")
        default: Messages.text(error)
        }
    }
    static func refused(_ site: String) -> String { words("Tu as refusé sur \(AnimeSites.name(site)) : rien n’est connecté.", "You declined on \(AnimeSites.name(site)): nothing is connected.") }
    static func notTaken(_ sites: [String]) -> String {
        let names = sites.map(AnimeSites.name).joined(separator: words(" et ", " and "))
        return words("\(names) n’a pas pris le changement.", "\(names) didn’t take the change.")
    }
    static func firstTicked(_ sent: AnimeSent) -> String {
        let place = sent.sites.count > 1 ? words("sur les deux listes", "on both lists") : words("sur ", "on ") + AnimeSites.name(sent.sites.first ?? "")
        return sent.from >= sent.to ? words("Épisode \(sent.to) coché \(place)", "Episode \(sent.to) ticked \(place)") : words("Épisodes \(sent.from) à \(sent.to) cochés \(place)", "Episodes \(sent.from) to \(sent.to) ticked \(place)")
    }
    static func notTicked(_ x: AnimeUnsure) -> String {
        x.season.map { words("Pas coché : quel anime est la saison \($0) de \(x.name) ?", "Not ticked: which anime is Season \($0) of \(x.name)?") } ?? words("Pas coché : quel anime est \(x.name) ?", "Not ticked: which anime is \(x.name)?")
    }

    // MARK: A title's page

    static var tab: String { words("Ma liste", "My list") }
    static var unsure: String { words("Mira ne sait pas quel anime c’est", "Mira isn’t sure which anime this is") }
    static var notLinked: String { words("Relié à aucun anime", "Not linked to an anime") }
    static var add: String { words("Ajouter", "Add") }
    static var status: String { words("Statut", "Status") }
    static var noStatus: String { words("Pas sur ta liste", "Not on your list") }
    static var watched: String { words("Épisodes vus", "Episodes watched") }
    static var yourScore: String { words("Ta note", "Your score") }
    static var linkedTo: String { words("Relié à", "Linked to") }
    static var notThisOne: String { words("Pas le bon ?", "Not this one?") }
    static func openOn(_ site: String) -> String { words("Ouvrir sur \(AnimeSites.name(site))", "Open on \(AnimeSites.name(site))") }
    static var changesGoToBoth: String { words("Les changements vont aux deux.", "Changes go to both.") }
    /// « Changes go to both. MyAnimeList is at episode 12. »
    static func both(_ title: AnimeOnTitle?) -> String {
        guard let title, let other = title.different else { return changesGoToBoth }
        let name = AnimeSites.name(other.site)
        guard let entry = other.entry else { return changesGoToBoth + " " + words("L’anime n’est pas encore sur \(name).", "It is not on \(name) yet.") }
        return changesGoToBoth + " " + (entry.progress != title.main?.entry?.progress ? words("\(name) en est à l’épisode \(entry.progress).", "\(name) is at episode \(entry.progress).")
            : words("\(name) dit « \(self.name(entry.status)) ».", "\(name) says \(self.name(entry.status))."))
    }
    /// « 17 of 28 », « 17 » when the length is not known yet.
    static func progress(_ progress: Int, _ episodes: Int?) -> String {
        guard let episodes, episodes > 0 else { return String(progress) }
        return words("\(progress) sur \(episodes)", "\(progress) of \(episodes)")
    }
    /// « Watching · 17 of 28 · ★ 9 ».
    static func line(_ site: AnimeOnSite) -> String {
        guard let entry = site.entry else { return noStatus }
        var parts = [name(entry.status)]
        if site.title.episodes != 1, entry.progress > 0 || entry.status == .watching { parts.append(progress(entry.progress, site.title.episodes)) }
        let score = AnimeRules.score(entry.score, site.format)
        if !score.isEmpty { parts.append("★ " + score) }
        return parts.joined(separator: " · ")
    }

    static func which(_ season: Int?) -> String { season.map { words("Quel anime est la saison \($0) ?", "Which anime is Season \($0)?") } ?? words("Quel anime est ce film ?", "Which anime is this film?") }
    static var whichAbout: String {
        words("Cherche-le par son nom. Rien n’est coché tant que tu n’as pas choisi, et ton choix vaut pour tout ce serveur.", "Look it up by its name. Nothing is ticked until you choose, and your choice holds for this whole server.")
    }
    static var searchHint: String { words("Chercher un anime", "Search for an anime") }
    static var searching: String { words("Recherche…", "Searching…") }
    static var noneFound: String { words("Aucun anime de ce nom.", "No anime by that name.") }
    static var notInThisList: String { words("Il n’est pas dans cette liste", "It’s not in this list") }
    static var letMiraChoose: String { words("Laisser Mira choisir", "Let Mira choose") }
    static var link: String { words("Relier", "Link") }
    static var moveTitle: String { words("Déplacer ce que Mira a coché ?", "Move what Mira ticked?") }
    static func moveText(_ ticked: Int, both: Bool) -> String {
        words("Mira a coché \(episodes(ticked)) sur le mauvais anime\(both ? ", sur les deux listes" : ""). Mira peut \(ticked == 1 ? "l’y décocher et le" : "les y décocher et les") cocher sur le bon.",
              "Mira ticked \(episodes(ticked)) on the wrong anime\(both ? ", on both lists" : ""). It can take \(ticked == 1 ? "it" : "them") back there and tick \(ticked == 1 ? "it" : "them") on the right one.")
    }
    static var leave: String { words("Ne rien déplacer", "Leave my lists as they are") }
    static func move(_ ticked: Int) -> String { ticked == 1 ? words("Déplacer l’épisode", "Move the episode") : words("Déplacer les \(ticked) épisodes", "Move the \(ticked) episodes") }

    // MARK: Discover → « My list »

    /// Under « Discover »: « alex_watches on AniList · synced 2 min ago ».
    static func pageLine(_ page: AnimePage, now: Date) -> String {
        [words("\(page.name) sur \(AnimeSites.name(page.site))", "\(page.name) on \(AnimeSites.name(page.site))"), page.problem == .works ? synced(date(page.synced), now) : ""].filter { !$0.isEmpty }.joined(separator: "  ·  ")
    }
    static func upNext(_ card: AnimeCard) -> String {
        let n = (card.entry?.progress ?? 0) + 1
        let place = card.title.episodes == 1 ? "" : card.title.episodes.map { words("Épisode \(n) sur \($0)", "Episode \(n) of \($0)") } ?? words("Épisode \(n)", "Episode \(n)")
        return [words("La suite", "Up next"), place].filter { !$0.isEmpty }.joined(separator: "  ·  ")
    }
    static var play: String { words("Regarder", "Play") }
    static var openPage: String { words("Ouvrir sa page", "Open its page") }
    static var readyTitle: String { words("Prêts à voir", "Ready to watch") }
    static var toGetTitle: String { words("À récupérer", "To get") }
    static var nextTitle: String { words("La suite de ce que tu as vu", "What comes next") }
    static var finishedTitle: String { words("Terminés dernièrement", "Finished lately") }
    /// Under a poster of « Ready to watch »: « Episode 18 next », « Not started · 10 episodes ».
    static func readyLine(_ card: AnimeCard) -> String {
        if let entry = card.entry, entry.progress > 0 { return card.title.episodes == 1 ? facts(card.title) : words("Épisode \(entry.progress + 1) à suivre", "Episode \(entry.progress + 1) next") }
        return [words("Pas commencé", "Not started"), length(card.title)].filter { !$0.isEmpty }.joined(separator: " · ")
    }
    /// « 2022 · ★ 7.6 ».
    static func cardLine(_ title: AnimeTitle) -> String { [title.year.map { String($0) } ?? "", rating(title)].filter { !$0.isEmpty }.joined(separator: " · ") }
    static func finishedLine(_ card: AnimeCard, _ format: String?) -> String {
        let score = AnimeRules.score(card.entry?.score ?? 0, format)
        return score.isEmpty ? words("À noter", "Rate it") : "★ " + score
    }
    static var get: String { words("Obtenir", "Get") }
    static var addToPlanning: String { words("Ajouter à « À voir »", "Add to Planning") }
    static var notInterested: String { words("Pas intéressé", "Not interested") }
    static func loading(_ site: String) -> String { words("Lecture de ta liste \(AnimeSites.name(site))…", "Reading your \(AnimeSites.name(site)) list…") }
    static var notRead: String { words("Ta liste n’a pas pu être lue", "Your list couldn’t be read") }
    static var emptyTitle: String { words("Ta liste est vide", "Your list is empty") }
    static var emptyText: String { words("Finis un épisode d’anime, ou ajoutes-en un depuis sa page : il apparaît ici.", "Finish an episode of an anime, or add one from its page: it shows up here.") }
    static var browseAnime: String { words("Parcourir les anime de Découvrir", "Browse anime in Discover") }
    /// « AniList isn’t answering. This is your list from 21:40. », or that it asks to sign in again.
    static func pageBanner(_ page: AnimePage, now: Date) -> (lead: String, text: String)? {
        let name = AnimeSites.name(page.site)
        let lead: String
        switch page.problem {
        case .works: return nil
        case .signIn: lead = words("\(name) demande de te reconnecter.", "\(name) asks you to sign in again.")
        case .refused: lead = words("\(name) n’accepte plus Mira.", "\(name) no longer accepts Mira.")
        case .down: lead = words("\(name) ne répond pas.", "\(name) isn’t answering.")
        }
        guard let at = date(page.synced) else { return (lead, "") }
        let today = Calendar.current.isDate(at, inSameDayAs: now)
        return (lead, words("Voici ta liste \(today ? "de" : "du") \(moment(at, now)).", "This is your list from \(moment(at, now))."))
    }
    /// « d’AniList », « de MyAnimeList ».
    private static func of(_ site: String) -> String { site == AnimeSites.aniList ? "d’AniList" : "de " + AnimeSites.name(site) }
    static func attribution(_ site: String) -> String {
        words("Ta liste vient \(of(site)), lue par ton serveur Jellyfin. Mira n’est pas une app officielle \(of(site)).",
              "Your list comes from \(AnimeSites.name(site)), fetched by your Jellyfin server. Mira is not an official \(AnimeSites.name(site)) app.")
    }
    static func openMine(_ site: String) -> String { words("Ouvrir mon \(AnimeSites.name(site))", "Open my \(AnimeSites.name(site))") }
}
