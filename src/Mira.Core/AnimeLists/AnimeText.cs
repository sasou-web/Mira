namespace Mira.Core.AnimeLists;

/// <summary>
/// The words of « Anime lists » (Settings, Discover → « My list », a title's page, the notices), the same on Windows and
/// Mac; the iPhone's catalog has the same. A sentence that names a list says it by its site, never « the site ».
/// </summary>
public static class AnimeText
{
    // ——— Settings → Anime lists ———
    public static string Title => L("Listes d’anime", "Anime lists");
    public static string About => L("Ton AniList ou ton MyAnimeList, tenu à jour pendant que tu regardes.", "Your AniList or MyAnimeList, kept up to date while you watch.");
    public static string Connect => L("Se connecter", "Connect");
    public static string Disconnect => L("Se déconnecter", "Disconnect");
    public static string Open => L("Ouvrir", "Open");
    public static string Again => L("Réessayer", "Try again");
    public static string SignInAgain => L("Se reconnecter", "Sign in again");
    public static string Cancel => L("Annuler", "Cancel");
    /// <summary>« d’AniList », « de MyAnimeList ».</summary>
    private static string Of(string site) => site == AnimeSites.AniList ? "d’AniList" : "de " + AnimeSites.Name(site);
    public static string Password(string site) => L($"Tu acceptes sur le site {Of(site)}. Mira ne voit jamais ton mot de passe.", $"You approve on {AnimeSites.Name(site)}’s own site. Mira never sees your password.");
    public static string Waiting(string site) => L($"En attente {Of(site)} : accepte dans ton navigateur, il te ramène ici.", $"Waiting for {AnimeSites.Name(site)}: approve in your browser, it brings you back here.");
    public static string OneIsEnough => L("Une seule suffit. Si tu tiens les deux, Mira coche les deux.", "One is enough. If you keep both, Mira ticks both.");
    public static string ConnectToo => L("Pas connecté. Connecte-le aussi, et Mira coche les deux.", "Not connected. Connect it too, and Mira ticks both.");
    public static string NotOffered => L("Demande l’extension Mira publiée, ou un Client ID donné par un administrateur.", "Needs Mira’s released extension, or a Client ID given by an administrator.");
    public static string Gains => L("Ce que tu y gagnes", "What you get");
    public static IReadOnlyList<(string Icon, string Title, string Text)> GainLines =>
    [
        ("check", L("Les épisodes se cochent seuls", "Episodes tick themselves"), L("Quand tu en finis un, dans Mira ou toute app Jellyfin, sur n’importe quel appareil. Tu peux le couper.", "When you finish one, in Mira or any Jellyfin app, on any device. You can switch it off.")),
        ("compass", L("Ta liste dans Mira", "Your list in Mira"), L("Ce que tu veux voir : Regarder si c’est dans ta bibliothèque, Obtenir ou Regarder maintenant sinon.", "What you plan to watch: Play if it is in your library, Get or Watch now if it is not.")),
        ("star", L("Noter et ajouter depuis une fiche", "Rate and add from a title"), L("Statut, progression et note sur la page d’un anime, sans ouvrir de site.", "Status, progress and score on an anime’s page, without opening a site.")),
    ];
    public static string Learns => L("Ce qu’apprend le site que tu connectes", "What the site you connect learns");
    public static (string Lead, string Text) LearnsOnly => (L("Seulement les anime que tu regardes ou ajoutes :", "Only about anime you watch or add:"),
        L("lequel, l’épisode atteint, son statut et la note que tu lui donnes. C’est ton serveur Jellyfin qui l’envoie, jamais cet appareil : le site voit l’adresse internet de ton serveur.",
            "which one, the episode you reached, its status and the score you give. It is sent by your Jellyfin server, never by this device, so the site sees your server’s internet address."));
    public static (string Lead, string Text) LearnsNever => (L("Jamais :", "Never:"),
        L("les films et séries qui ne sont pas des anime, les noms de fichiers, l’adresse de ton Jellyfin ni ton compte. Les deux sites montrent ta liste sur ton profil public, sauf si tu l’y caches.",
            "films and shows that are not anime, file names, your Jellyfin address or account. Both sites show your list on your public profile unless you hide it there."));
    public static string ForWhom(string name) => L($"Pour {name} seulement. Chaque personne du foyer connecte la sienne.", $"For {name} only. Each person of your home connects their own.");
    public static string NotOfficial => L("Mira n’est pas une app officielle d’AniList ni de MyAnimeList.", "Mira is not an official AniList or MyAnimeList app.");
    public static string OldExtension => L("L’extension Mira de ton Jellyfin est trop ancienne pour les listes d’anime. Elle se met à jour toute seule ; un administrateur peut aussi redémarrer Jellyfin.",
        "Your Jellyfin’s Mira extension is too old for anime lists. It updates by itself; an administrator can also restart Jellyfin.");
    public static string NoServer => L("Connecte-toi d’abord à ton Jellyfin : c’est lui qui garde la connexion à tes listes.", "Sign in to your Jellyfin first: it keeps the connection to your lists.");

    public static string WhileYouWatch => L("Pendant que tu regardes", "While you watch");
    public static string TickTitle => L("Cocher les épisodes quand je les finis", "Tick episodes when I finish them");
    public static string TickAbout(bool both) => both
        ? L("Dans Mira ou toute app Jellyfin, sur les deux listes. La progression ne fait que monter, et une saison finie devient Terminée.", "In Mira or any Jellyfin app, on both lists. Progress only goes up, and a finished season becomes Completed.")
        : L("Dans Mira ou toute app Jellyfin. La progression ne fait que monter, et une saison finie devient Terminée.", "In Mira or any Jellyfin app. Progress only goes up, and a finished season becomes Completed.");
    public static string PrivateTitle => L("Garder privé sur AniList ce que Mira ajoute", "Keep what Mira adds private on AniList");
    public static string PrivateAbout => L("Les anime ajoutés par Mira restent hors de ton profil et de ton activité publics sur AniList.", "Anime added by Mira stay out of your public AniList profile and activity.");
    public static string DiscoverTitle => L("Montrer ma liste dans Découvrir", "Show my list in Discover");
    public static string DiscoverAbout => L("Prêts à voir, à récupérer, et les nouvelles saisons de ce que tu as fini.", "Ready to watch, to get, and new seasons of what you finished.");
    public static string FollowsTitle => L("Ma liste suit", "My list follows");
    public static string FollowsAbout => L("Découvrir et les fiches lisent celle-ci. Mira ne recopie jamais une liste dans l’autre.", "Discover and title pages read this one. Mira never copies one list into the other.");
    public static string SentTitle => L("Envoyé dernièrement", "Sent lately");
    public static string SentKept => L("gardé 30 jours sur ton serveur", "kept 30 days on your server");
    public static string SentNone => L("Rien encore. Finis un épisode d’anime : il apparaît ici, avec de quoi l’annuler.", "Nothing yet. Finish an episode of an anime: it shows here, with a way to undo it.");
    public static string Undo => L("Annuler", "Undo");
    public static string UndoneNotWhole => L("Cette liste a changé depuis : Mira l’a laissée comme elle est.", "That list changed since: Mira left it as it is.");
    public static string UnsureTitle => L("Saisons à relier", "Seasons to link");
    public static string UnsureLine(AnimeUnsure season) => season.Season is { } n ? L($"{season.Name} · saison {n}", $"{season.Name} · Season {n}") : season.Name;
    public static string Choose => L("Choisir…", "Choose…");

    public static string ClientTitle => L("Utiliser un autre Client ID", "Use another Client ID");
    public static string ClientWho => L("administrateurs seulement", "administrators only");
    public static string ClientAbout => L("Crées-en un sur MyAnimeList (Settings, API) et colle-le ici. Il sert à tout ce serveur ; chacun s’y reconnecte ensuite.", "Make one on MyAnimeList (Settings, API) and paste it here. It serves everyone on this server, who then sign in to it again.");
    public static string ClientOwn => L("Ce serveur utilise le Client ID d’un administrateur. Vide, celui de Mira revient.", "This server uses an administrator’s Client ID. Left empty, Mira’s own comes back.");
    public static string Save => L("Enregistrer", "Save");

    /// <summary>« MyAnimeList is connected »: once, when the second list comes in.</summary>
    public static string SecondTitle(string site) => L($"{AnimeSites.Name(site)} est connecté", $"{AnimeSites.Name(site)} is connected");
    public static string SecondText(int differ) => differ == 0 ? L("Tes deux listes sont pareilles. Mira coche les deux à partir de maintenant.", "Your two lists are the same. Mira ticks both from now on.")
        : L($"Tes deux listes diffèrent sur {differ} anime. Mira les laisse comme elles sont, et coche les deux à partir de maintenant.", $"Your two lists differ on {differ} anime. Mira leaves them as they are, and ticks both from now on.");
    public static string Done => L("Terminé", "Done");

    /// <summary>« 4 watching · 23 planning · 112 completed · synced 2 min ago », or what stops this list.</summary>
    public static string SiteLine(AnimeSiteState site, DateTimeOffset now) => site.Problem switch
    {
        AnimeProblem.SignIn => site.Ends is { } ends && ends <= now ? L($"Connexion terminée le {Date(ends.ToLocalTime())}", $"Connection ended on {Date(ends.ToLocalTime())}") : L("Connexion terminée", "Connection ended"),
        AnimeProblem.Down => (site.Since is { } since ? L($"Ne répond pas depuis {Moment(since, now)}.", $"Not answering since {Moment(since, now)}.") : L("Ne répond pas.", "Not answering."))
            + (site.Waiting > 0 ? " " + WaitingLine(site.Waiting) : ""),
        AnimeProblem.Refused => L("N’accepte plus Mira", "No longer accepts Mira") + (site.Waiting > 0 ? ". " + WaitingLine(site.Waiting) : ""),
        _ => string.Join(" · ", new[]
        {
            L($"{site.Watching} en cours", $"{site.Watching} watching"), L($"{site.Planning} à voir", $"{site.Planning} planning"),
            Count(site.Completed, "terminé", "terminés", "completed", "completed"), Synced(site.Synced, now),
        }.Where(x => x.Length > 0)),
    };
    private static string WaitingLine(int waiting) => waiting == 1
        ? L("1 épisode attend sur ton serveur et sera coché à son retour.", "1 episode is waiting on your server and will be ticked when it is back.")
        : L($"{waiting} épisodes attendent sur ton serveur et seront cochés à son retour.", $"{waiting} episodes are waiting on your server and will be ticked when it is back.");

    /// <summary>What a list that no longer works asks: its lead in bold, then the rest; null when it works, or is only out of reach for now.</summary>
    public static (string Lead, string Text)? Banner(AnimeSiteState site, IReadOnlyList<AnimeSiteState> all)
    {
        var name = AnimeSites.Name(site.Site);
        var kept = site.Waiting switch
        {
            0 => L("Rien n’est perdu.", "Nothing was lost."),
            1 => L("Rien n’est perdu : 1 épisode attend d’y être coché.", "Nothing was lost: 1 episode is waiting to be ticked there."),
            var n => L($"Rien n’est perdu : {n} épisodes attendent d’y être cochés.", $"Nothing was lost: {n} episodes are waiting to be ticked there."),
        };
        return site.Problem switch
        {
            AnimeProblem.SignIn => (L($"{name} demande de te reconnecter.", $"{name} asks you to sign in again."), (site.Site == AnimeSites.AniList
                ? L("Sa connexion dure un an.", "Its connection lasts one year.") : L("Sa connexion se renouvelle seule, sauf si ton serveur reste éteint plus d’un mois.", "Its connection renews itself, unless your server stays off for over a month.")) + " " + kept),
            AnimeProblem.Refused => (L($"{name} n’accepte plus Mira.", $"{name} no longer accepts Mira."), L("Les épisodes finis sont gardés sur ton serveur.", "Finished episodes are kept on your server.")
                + (all.FirstOrDefault(x => x.Connected && x.Site != site.Site && x.Problem == AnimeProblem.None) is { } other ? L($" {AnimeSites.Name(other.Site)} marche toujours.", $" {AnimeSites.Name(other.Site)} still works.") : "")),
            _ => null,
        };
    }

    /// <summary>« synced just now », « synced 2 min ago », « synced at 21:40 », « synced Dec 19 ».</summary>
    public static string Synced(DateTimeOffset? at, DateTimeOffset now)
    {
        if (at is not { } when) return "";
        var minutes = (int)(now - when).TotalMinutes;
        if (minutes < 1) return L("synchronisé à l’instant", "synced just now");
        if (minutes < 60) return L($"synchronisé il y a {minutes} min", $"synced {minutes} min ago");
        return L($"synchronisé {(when.ToLocalTime().Date == now.ToLocalTime().Date ? "à" : "le")} {Moment(when, now)}", $"synced {(when.ToLocalTime().Date == now.ToLocalTime().Date ? "at " : "")}{Moment(when, now)}");
    }
    /// <summary>« 21:40 » the same day, « December 19 » otherwise.</summary>
    public static string Moment(DateTimeOffset at, DateTimeOffset now) => at.ToLocalTime().Date == now.ToLocalTime().Date ? Time(at.ToLocalTime()) : Day(at.ToLocalTime());
    /// <summary>The first column of « Sent lately »: « Today, 21:40 », « Yesterday », « December 19 ».</summary>
    public static string When(DateTimeOffset at, DateTimeOffset now) => (now.ToLocalTime().Date - at.ToLocalTime().Date).Days switch
    {
        <= 0 => L("Aujourd’hui, ", "Today, ") + Time(at.ToLocalTime()),
        1 => L("Hier", "Yesterday"),
        _ => Day(at.ToLocalTime()),
    };

    // ——— Why something did not work ———
    public static string Failed(Exception error, string? site = null)
    {
        var name = site is null ? L("Ta liste", "Your list") : AnimeSites.Name(site);
        return error switch
        {
            AnimeListsException { NotAsked: true } => L("Cette connexion n’a pas été demandée ici, ou il y a plus de dix minutes. Appuie de nouveau sur « Se connecter ».", "This sign-in wasn’t asked for here, or more than ten minutes ago. Press “Connect” again."),
            AnimeListsException { Problem: AnimeProblem.SignIn } => L($"{name} demande de te reconnecter, dans Réglages → Listes d’anime.", $"{name} asks you to sign in again, in Settings → Anime lists."),
            AnimeListsException { Problem: AnimeProblem.Refused } => L($"{name} refuse Mira pour l’instant.", $"{name} turns Mira away for now."),
            AnimeListsException => L($"{name} ne répond pas. Réessaie dans un moment.", $"{name} isn’t answering. Try again in a moment."),
            _ => L("Jellyfin ne répond pas. Réessaie dans un moment.", "Jellyfin isn’t answering. Try again in a moment."),
        };
    }
    public static string Refused(string site) => L($"Tu as refusé sur {AnimeSites.Name(site)} : rien n’est connecté.", $"You declined on {AnimeSites.Name(site)}: nothing is connected.");
    /// <summary>A change one of the two lists did not take.</summary>
    public static string NotTaken(IEnumerable<string> sites) => string.Join(L(" et ", " and "), sites.Select(AnimeSites.Name)) is var names ? L($"{names} n’a pas pris le changement.", $"{names} didn’t take the change.") : "";

    // ——— Notices ———
    public static string FirstTicked(AnimeSent sent) => sent.Sites.Count > 1
        ? (sent.From >= sent.To ? L($"Épisode {sent.To} coché sur les deux listes", $"Episode {sent.To} ticked on both lists") : L($"Épisodes {sent.From} à {sent.To} cochés sur les deux listes", $"Episodes {sent.From} to {sent.To} ticked on both lists"))
        : (sent.From >= sent.To ? L($"Épisode {sent.To} coché sur {AnimeSites.Name(sent.Sites[0])}", $"Episode {sent.To} ticked on {AnimeSites.Name(sent.Sites[0])}") : L($"Épisodes {sent.From} à {sent.To} cochés sur {AnimeSites.Name(sent.Sites[0])}", $"Episodes {sent.From} to {sent.To} ticked on {AnimeSites.Name(sent.Sites[0])}"));
    public static string NotTicked(AnimeUnsure season) => season.Season is { } n ? L($"Pas coché : quel anime est la saison {n} de {season.Name} ?", $"Not ticked: which anime is Season {n} of {season.Name}?") : L($"Pas coché : quel anime est {season.Name} ?", $"Not ticked: which anime is {season.Name}?");

    // ——— A title's page ———
    public static string LineHeading => L("MA LISTE", "MY LIST");
    public static string Unsure => L("Mira ne sait pas quel anime c’est", "Mira isn’t sure which anime this is");
    public static string NotLinked => L("Relié à aucun anime", "Not linked to an anime");
    public static string Add => L("Ajouter", "Add");
    public static string Status => L("Statut", "Status");
    public static string Watched => L("Épisodes vus", "Episodes watched");
    public static string YourScore => L("Ta note", "Your score");
    public static string LinkedTo => L("Relié à ", "Linked to ");
    public static string NotThisOne => L("Pas le bon ?", "Not this one?");
    public static string ChangesGoToBoth => L("Les changements vont aux deux.", "Changes go to both.");
    /// <summary>« Changes go to both. MyAnimeList is at episode 12. »</summary>
    public static string Both(AnimeOnTitle title) => title.Different is not { } other ? ChangesGoToBoth : ChangesGoToBoth + " " + (other.Entry is not { } entry
        ? L($"L’anime n’est pas encore sur {AnimeSites.Name(other.Site)}.", $"It is not on {AnimeSites.Name(other.Site)} yet.")
        : entry.Progress != title.Main?.Entry?.Progress ? L($"{AnimeSites.Name(other.Site)} en est à l’épisode {entry.Progress}.", $"{AnimeSites.Name(other.Site)} is at episode {entry.Progress}.")
        : L($"{AnimeSites.Name(other.Site)} dit « {AnimeRules.Name(entry.Status)} ».", $"{AnimeSites.Name(other.Site)} says {AnimeRules.Name(entry.Status)}."));

    public static string Which(int? season) => season is { } n ? L($"Quel anime est la saison {n} ?", $"Which anime is Season {n}?") : L("Quel anime est ce film ?", "Which anime is this film?");
    public static string WhichAbout => L("Cherche-le par son nom. Rien n’est coché tant que tu n’as pas choisi, et ton choix vaut pour tout ce serveur.", "Look it up by its name. Nothing is ticked until you choose, and your choice holds for this whole server.");
    public static string SearchHint => L("Chercher un anime", "Search for an anime");
    public static string NoneFound => L("Aucun anime de ce nom.", "No anime by that name.");
    public static string NotInThisList => L("Il n’est pas dans cette liste", "It’s not in this list");
    public static string LetMiraChoose => L("Laisser Mira choisir", "Let Mira choose");
    public static string LinkIt(int? season) => season is { } n ? L($"Relier la saison {n}", $"Link Season {n}") : L("Relier le film", "Link the film");
    public static string MoveTitle => L("Déplacer ce que Mira a coché ?", "Move what Mira ticked?");
    public static string MoveText(int ticked, bool both) => L($"Mira a coché {Count(ticked, "épisode", "épisodes", "episode", "episodes")} sur le mauvais anime{(both ? ", sur les deux listes" : "")}. Mira peut {(ticked == 1 ? "l’y décocher et le" : "les y décocher et les")} cocher sur le bon.",
        $"Mira ticked {Count(ticked, "épisode", "épisodes", "episode", "episodes")} on the wrong anime{(both ? ", on both lists" : "")}. It can take {(ticked == 1 ? "it" : "them")} back there and tick {(ticked == 1 ? "it" : "them")} on the right one.");
    public static string Leave => L("Ne rien déplacer", "Leave my lists as they are");
    public static string Move(int ticked) => ticked == 1 ? L("Déplacer l’épisode", "Move the episode") : L($"Déplacer les {ticked} épisodes", $"Move the {ticked} episodes");

    // ——— Discover → « My list » ———
    /// <summary>Under « Discover »: « alex_watches on AniList · 4 watching · 23 planning · MyAnimeList ticked too ».</summary>
    public static string PageLine(AnimePage page, AnimeListsState? state) => string.Join("  ·  ", new[]
    {
        L($"{page.Name} sur {AnimeSites.Name(page.Site)}", $"{page.Name} on {AnimeSites.Name(page.Site)}"),
        L($"{page.Watching} en cours", $"{page.Watching} watching"), L($"{page.Planning} à voir", $"{page.Planning} planning"),
        state is { Choices.Tick: true } && state.Connected.FirstOrDefault(x => x.Site != page.Site) is { } other ? L($"{AnimeSites.Name(other.Site)} coché aussi", $"{AnimeSites.Name(other.Site)} ticked too") : "",
    }.Where(x => x.Length > 0));
    public static string UpNext(AnimeCard card) => L("La suite sur ta liste", "Up next on your list")
        + (card.Title.Episodes is not 1 && (card.Entry?.Progress ?? 0) + 1 is var n ? "  ·  " + (card.Title.Episodes is > 1 and var all ? L($"Épisode {n} sur {all}", $"Episode {n} of {all}") : L($"Épisode {n}", $"Episode {n}")) : "");
    public static string PlayNext(AnimeCard card) => card.Title.Episodes is 1 || card.Season is null ? L("Regarder", "Play") : L($"Lire l’épisode {(card.Entry?.Progress ?? 0) + 1}", $"Play episode {(card.Entry?.Progress ?? 0) + 1}");
    /// <summary>« 17 seen · you gave it ★ 9 · watched yesterday ».</summary>
    public static string LeadFacts(AnimeCard card, string? format, DateTimeOffset now)
    {
        var parts = new List<string>();
        if (card.Entry is { Progress: > 0 } entry)
        {
            parts.Add(Count(entry.Progress, "vu", "vus", "seen", "seen"));
            if (AnimeRules.Score(entry.Score, format) is { Length: > 0 } score) parts.Add(L($"ta note ★ {score}", $"you gave it ★ {score}"));
            if (entry.Updated is { } at) parts.Add((now.ToLocalTime().Date - at.ToLocalTime().Date).Days switch
            {
                <= 0 => L("mis à jour aujourd’hui", "updated today"),
                1 => L("mis à jour hier", "updated yesterday"),
                _ => L($"mis à jour le {Day(at.ToLocalTime())}", $"updated {Day(at.ToLocalTime())}"),
            });
        }
        else { if (card.Title.Facts is { Length: > 0 } facts) parts.Add(facts); if (card.Title.Rating is > 0 and var rating) parts.Add("★ " + rating.ToString("0.0", Culture)); }
        return string.Join("  ·  ", parts);
    }
    public static string OpenPage => L("Ouvrir sa page", "Open its page");
    public static string FromPlanning => L("Dans ce que tu veux voir", "From your Planning list");
    public static string NextOf => L("La suite d’un anime de ta liste", "What follows one on your list");
    public static string NotHere(AnimeTitle title) => L("Pas dans ta bibliothèque", "Not in your library") + (Length(title) is { Length: > 0 } length ? " · " + length : "");
    public static string NotOnList(AnimeTitle title) => L("Pas encore sur ta liste", "Not on your list yet") + (Length(title) is { Length: > 0 } length ? " · " + length : "");
    private static string Length(AnimeTitle title) => title.Episodes is > 1 and var n ? Count(n, "épisode", "épisodes", "episode", "episodes") : title.Minutes is > 0 and var minutes ? AnimeTitle.Length(minutes) : "";
    /// <summary>Under a poster of « To get » and « What comes next »: « 2022 · ★ 7.6 ».</summary>
    public static string CardLine(AnimeTitle title) => string.Join(" · ", new[] { title.Year?.ToString(Culture) ?? "", title.Rating is > 0 and var rating ? "★ " + rating.ToString("0.0", Culture) : "" }.Where(x => x.Length > 0));
    public static string FinishedLine(AnimeCard card, string? format) => AnimeRules.Score(card.Entry?.Score ?? 0, format) is { Length: > 0 } score ? "★ " + score : L("À noter", "Rate it");
    public static string AddToPlanning => L("Ajouter à « À voir »", "Add to Planning");
    public static string NotInterested => L("Pas intéressé", "Not interested");
    public static string Loading(string site) => L($"Lecture de ta liste {AnimeSites.Name(site)}…", $"Reading your {AnimeSites.Name(site)} list…");
    public static string EmptyTitle => L("Ta liste est vide", "Your list is empty");
    public static string EmptyText => L("Finis un épisode d’anime, ou ajoutes-en un depuis sa page : il apparaît ici.", "Finish an episode of an anime, or add one from its page: it shows up here.");
    public static string BrowseAnime => L("Parcourir les anime de Découvrir", "Browse anime in Discover");
    /// <summary>« AniList isn’t answering. This is your list from 21:40. », or that it asks to sign in again.</summary>
    public static (string Lead, string Text)? PageBanner(AnimePage page, DateTimeOffset now) => page.Problem == AnimeProblem.None ? null
        : (page.Problem switch
        {
            AnimeProblem.SignIn => L($"{AnimeSites.Name(page.Site)} demande de te reconnecter.", $"{AnimeSites.Name(page.Site)} asks you to sign in again."),
            AnimeProblem.Refused => L($"{AnimeSites.Name(page.Site)} n’accepte plus Mira.", $"{AnimeSites.Name(page.Site)} no longer accepts Mira."),
            _ => L($"{AnimeSites.Name(page.Site)} ne répond pas.", $"{AnimeSites.Name(page.Site)} isn’t answering."),
        }, page.Synced is { } at ? (at.ToLocalTime().Date == now.ToLocalTime().Date ? L($"Voici ta liste de {Moment(at, now)}.", $"This is your list from {Moment(at, now)}.") : L($"Voici ta liste du {Moment(at, now)}.", $"This is your list from {Moment(at, now)}.")) : "");
    public static string Attribution(string site) => L($"Ta liste vient {Of(site)}, lue par ton serveur Jellyfin. Mira n’est pas une app officielle {Of(site)}.",
        $"Your list comes from {AnimeSites.Name(site)}, fetched by your Jellyfin server. Mira is not an official {AnimeSites.Name(site)} app.");
    public static string OpenMine(string site) => L($"Ouvrir mon {AnimeSites.Name(site)}", $"Open my {AnimeSites.Name(site)}");
}
