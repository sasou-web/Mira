using System.Net;

namespace Mira.Core.TorLink;

/// <summary>
/// « Télécharger sur le PC serveur » away from the PC of Jellyfin: what Mira for Windows or Mac writes of the PC, a
/// result, a request and a download, as Mira web writes it (js/torlink.js; cases shared in tests/fixtures/torlink-lines.json).
/// </summary>
public static partial class RemoteLines
{
    /// <summary>
    /// What Mira for Windows on the server PC says of a title it placed (TorLinkPlacement.StatusOf), in its own language:
    /// read back in this one when it is one of those fixed words, as it is else.
    /// </summary>
    public static string Placed(string status)
    {
        foreach (var (french, english) in PlacedWords)
            if (status.Equals(french, StringComparison.OrdinalIgnoreCase) || status.Equals(english, StringComparison.OrdinalIgnoreCase)) return L(french, english);
        foreach (var (french, english) in new[] { ("pas remplacé : ", "not replaced: ") })
        {
            if (status.StartsWith(french, StringComparison.OrdinalIgnoreCase)) return L(french, english) + status[french.Length..];
            if (status.StartsWith(english, StringComparison.OrdinalIgnoreCase)) return L(french, english) + status[english.Length..];
        }
        return status;
    }
    private static readonly (string French, string English)[] PlacedWords =
    [
        ("meilleure version en place, l’ancienne dans la Corbeille", "better version in place, the old one in the Recycle Bin"), ("en attente des fichiers", "waiting for the files"),
        ("dossier de bibliothèque à choisir", "library folder to choose"), ("rangement en cours…", "sorting…"), ("disponible dans Jellyfin", "available in Jellyfin"),
        ("Jellyfin l’ajoute", "Jellyfin is adding it"), ("rangé", "in place"), ("rangé en partie", "partly in place"), ("déjà dans la bibliothèque", "already in the library"),
        ("échec", "failed"), ("ignoré", "skipped"), ("dossier de bibliothèque introuvable", "library folder not found"), ("fichier parti de la bibliothèque", "file gone from the library")
    ];
    /// <summary>The title of what it placed, whose « 9 episodes » (MediaPlanner) is in its language too.</summary>
    public static string PlacedTitle(string title) =>
        SeveralEpisodes().Match(title) is { Success: true } found && int.TryParse(found.Groups[1].Value, out var count) ? title[..found.Index] + " · " + Count(count, "épisode", "épisodes", "episode", "episodes") : title;
    [System.Text.RegularExpressions.GeneratedRegex(@" · (\d{1,5}) (?:épisodes?|episodes?)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex SeveralEpisodes();
    /// <summary>The server PC in a sentence: its name, or what it is (the relay of a Jellyfin just restarted no longer knows it).</summary>
    private static string Named(RelayAgent agent) => agent.Name.Length > 0 ? agent.Name : L("le PC serveur", "the server PC");
    /// <summary>What a title found in a category is, on its card: « Film », « Série », « Anime »; empty when unknown.</summary>
    public static string KindLabel(string? key) => key switch { "movies" => L("Film", "Movie"), "tv" => L("Série", "Show"), "anime" => L("Anime", "Anime"), _ => "" };

    /// <summary>What a pause, a resume or a cancel shows until TorLink did it.</summary>
    public static string? ActionLine(string? action) => action switch
    {
        "pause" => L("Pause demandée au PC serveur…", "Pause sent to the server PC…"),
        "resume" => L("Reprise demandée au PC serveur…", "Resume sent to the server PC…"),
        "delete" => L("Annulation demandée au PC serveur…", "Cancel sent to the server PC…"),
        _ => null
    };

    /// <summary>What the relay refuses, in Mira's words: an account that is not an administrator, an extension without it.</summary>
    public static string? Refused(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Forbidden => L("Ton compte ne peut pas télécharger sur le PC serveur : demande à un administrateur de cocher « Can download » pour toi dans Réglages → Famille & amis → Famille.", "Your account can’t download on the server PC: ask an administrator to turn on Can download for you in Settings → Family & friends → Family."),
        HttpStatusCode.NotFound => L("L’extension Mira de ton serveur ne connaît pas encore cet écran : mets à jour Mira sur le PC serveur, puis redémarre Jellyfin.",
            "Your server’s Mira extension doesn’t know this screen yet: update Mira on the server PC, then restart Jellyfin."),
        _ => null
    };

    /// <summary>« 850 Mo », « 4,2 Go », « 12 Go ».</summary>
    public static string Size(long bytes) => OfflineCopies.SizeText(Math.Max(0, bytes));

    /// <summary>« 2,4 Mo/s », « 350 Ko/s »; empty when nothing comes.</summary>
    public static string Speed(long bytesPerSecond) =>
        bytesPerSecond <= 0 ? ""
        : bytesPerSecond >= 1L << 20 ? (bytesPerSecond / (double)(1L << 20)).ToString(bytesPerSecond >= 10L << 20 ? "0" : "0.0", Culture) + L(" Mo/s", " MB/s")
        : Math.Max(1, Round(bytesPerSecond / 1024.0)) + L(" Ko/s", " KB/s");

    private static string Ago(double seconds) =>
        seconds < 90 ? L("à l’instant", "just now") : seconds < 5400 ? L($"il y a {Round(seconds / 60)} min", $"{Round(seconds / 60)} min ago")
        : seconds < 129600 ? L($"il y a {Round(seconds / 3600)} h", $"{Round(seconds / 3600)} hr ago") : L($"il y a {Round(seconds / 86400)} jours", $"{Round(seconds / 86400)} days ago");

    /// <summary>
    /// Where the PC of Jellyfin stands, from the relay's agent, at <paramref name="now"/>: <c>Ready</c> when it takes searches
    /// (online), even while its downloads must wait.
    /// </summary>
    public static (string Text, bool Ready) Agent(RelayAgent? agent, DateTimeOffset now)
    {
        if (agent is null) return (L("Mira n’a pas encore été ouvert sur le PC serveur : c’est lui qui cherche et télécharge, avec TorLink. Ouvre-le là-bas, connecté avec un compte administrateur.",
            "Mira hasn’t been opened on the server PC yet: it’s the one that searches and downloads, with TorLink. Open it there, signed in with an administrator account."), false);
        if (!agent.Online)
        {
            var seen = agent.Seen == default ? "" : L($" (vu {Ago(Math.Max(0, (now - agent.Seen).TotalSeconds))})", $" (seen {Ago(Math.Max(0, (now - agent.Seen).TotalSeconds))})");
            return (L($"Mira est fermé ou déconnecté sur {Named(agent)}{seen} : tes demandes l’attendent, il les fera à son retour.", $"Mira is closed or signed out on {Named(agent)}{seen}: your requests wait for it and it’ll handle them when it’s back."), false);
        }
        if (!string.IsNullOrEmpty(agent.Problem)) return (agent.Problem, true);
        return (L($"{agent.Name} est prêt : TorLink y télécharge, puis Mira range le titre dans ta bibliothèque.", $"{agent.Name} is ready: TorLink downloads there, then Mira puts the title in your library."), true);
    }

    /// <summary>
    /// The one line that says where the PC of Jellyfin stands, at the right of « Downloads » (« En images », 2026-12-24), and
    /// what the search field says for it; <paramref name="read"/> false before the first answer. Its whole sentence stays
    /// <see cref="Agent"/>'s, under the title for a problem only.
    /// </summary>
    public static ServerHead Head(RelayAgent? agent, DateTimeOffset now, bool read = true)
    {
        var ask = L("Un film, une série, un anime…", "A movie, a show, an anime…");
        if (!read) return new(ServerTone.Unread, "", L("Lecture…", "Checking…"), ask, true, null);
        if (agent is null) return new(ServerTone.Away, L("PC serveur", "Server PC"), L("jamais ouvert", "never opened"),
            L("Ouvre d’abord Mira sur le PC serveur, avec un compte administrateur.", "Open Mira on the server PC first, with an administrator account."), false, null);
        if (!agent.Online)
        {
            // Closed, or open there with its session refused by Jellyfin (a password changed, 2026-12-24): from here, the same.
            var ago = agent.Seen == default ? "" : Ago(Math.Max(0, (now - agent.Seen).TotalSeconds));
            return new(ServerTone.Away, agent.Name.Length > 0 ? agent.Name : L("PC serveur", "Server PC"), L("Mira déconnecté", "Mira disconnected") + (ago.Length == 0 ? "" : L($", vu {ago}", $", seen {ago}")),
                L($"Ouvre ou reconnecte Mira sur {Named(agent)} pour chercher. Un lien magnet l’attend.", $"Open or reconnect Mira on {Named(agent)} to search. A magnet link waits for it."), false, null);
        }
        return !string.IsNullOrEmpty(agent.Problem) ? new(ServerTone.Problem, agent.Name, BusyWord, ask, true, agent.Problem)
            : new(ServerTone.Ready, agent.Name, agent.Free is { } free ? RemoteBoard.Free(free) : L("prêt", "ready"), ask, true, null);
    }
    /// <summary>The same on the PC of Jellyfin, with this PC's TorLink: <paramref name="problem"/> why it can't download now.</summary>
    public static ServerHead HeadHere(string name, long? free, string? problem) => string.IsNullOrEmpty(problem)
        ? Head(new RelayAgent(name, true, default, true, null, Free: free), default) : Head(new RelayAgent(name, true, default, false, problem), default);
    /// <summary>
    /// Under the title at TorLink's first download: Windows asks whether Node.js may communicate, a name nobody asked for.
    /// Refusing only keeps other computers from calling TorLink first (tried, 2026-12-27): no firewall rule is Mira's to add.
    /// </summary>
    public static string NodeAsks => L("Windows demande si « Node.js JavaScript Runtime » peut communiquer sur le réseau ? C’est TorLink. Choisis « Annuler » : les téléchargements marchent quand même.",
        "Windows asks whether “Node.js JavaScript Runtime” can use the network? That’s TorLink. Choose “Cancel”: downloads work all the same.");
    /// <summary>The page could not be read at all (Jellyfin does not answer, an account that may not, an extension too old).</summary>
    public static ServerHead HeadUnread => Head(null, default, read: false) with { Tone = ServerTone.Problem, Name = L("PC serveur", "Server PC"), Text = L("indisponible", "unavailable") };
    private static string BusyWord => L("Occupé", "Busy");

    /// <summary>A search result: « 1,4 Go · 120 sources · YTS »; nothing of sources for a site that does not count them (SubsPlease).</summary>
    public static string Hit(RelayHit hit)
    {
        var seeders = Math.Max(0, hit.Seeders);
        var sources = !ReleaseRanking.ReportsHealth(hit.Source) && seeders == 0 ? "" : seeders switch { 0 => L("aucune source", "no sources"), 1 => "1 source", _ => $"{seeders} sources" };
        return Join(Size(hit.Size), sources, hit.Source);
    }

    /// <summary>A request not yet in TorLink's list: waiting for the PC, on its way, or refused (and why).</summary>
    public static string Request(RelayRequest request) => request.State switch
    {
        "waiting" => L("En attente du PC serveur", "Waiting for the server PC"),
        "claimed" => L("Envoi à TorLink…", "Sending to TorLink…"),
        "sent" => string.IsNullOrEmpty(request.Error) ? L("Envoyé à TorLink", "Sent to TorLink") : L($"Envoyé à TorLink : {request.Error}", $"Sent to TorLink: {request.Error}"),
        _ => string.IsNullOrEmpty(request.Error) ? L("TorLink a refusé ce téléchargement.", "TorLink refused this download.") : request.Error
    };

    /// <summary>« moins d’une minute », « 12 min », « 1 h 05 », « 3 jours » ("1 hr 5 min", "3 days"): what is left, in seconds.</summary>
    public static string Remaining(double seconds)
    {
        var n = Math.Max(0, seconds);
        if (n < 60) return L("moins d’une minute", "less than a minute");
        var minutes = Round(n / 60);
        if (minutes < 60) return $"{minutes} min";
        if (minutes < 1440) return L($"{minutes / 60} h {minutes % 60:00}", minutes % 60 == 0 ? $"{minutes / 60} hr" : $"{minutes / 60} hr {minutes % 60} min");
        var days = Round(n / 86400);
        return Count(days, "jour", "jours", "day", "days");
    }

    /// <summary>
    /// Seconds a download still needs: TorLink's own guess, or what is left of its size at its speed (an agent of 0.7.9
    /// sends neither); null when nothing comes, the size is unknown or it would take over a month. While its pieces are checked, what the check needs,
    /// null when the agent does not say how far it is (its <c>Eta</c> is then a guess of the download's).
    /// </summary>
    public static double? TimeLeft(RelayDownload download)
    {
        if (download.Status != "downloading" || Checking(download) && download.Checked is null) return null;
        if (download.Eta is { } eta && eta > 0) return eta;
        if (download.Size <= 0 || download.Speed <= 0) return null;
        // Over a month at a trickle (« 102 days left » at 1 KB/s): the speed says it, the guess would not hold an hour.
        return Math.Max(0, download.Size - Math.Max(0, download.Downloaded)) / (double)download.Speed is var left && left <= RemoteDownloads.MaxEta ? left : null;
    }

    /// <summary>
    /// Everything came, but the downloader still checks its pieces before calling it done (qBittorrent counts the blocks
    /// received before it hashes them: on a slow USB disk, hours at 100 % with nothing coming, 2026-11-18): placed in the
    /// library once the check ends, not « waiting for data ».
    /// </summary>
    public static bool Checking(RelayDownload download) => download.Status == "downloading" && download.Progress >= 100 && download.Speed <= 0;

    /// <summary>« Vérification… », what <see cref="Checking"/> says.</summary>
    public static string CheckingText => L("Vérification…", "Checking…");

    /// <summary>
    /// The percent a download shows, on its bar and in words: what came of it, then, while its pieces are checked, the share
    /// checked (a still « 100 % » for an hour read as stuck: ogsas, 2026-12-24), never 100 before it is done.
    /// </summary>
    public static int Share(RelayDownload download) =>
        Checking(download) && download.Checked is { } share ? Math.Clamp(share, 0, 99) : Math.Clamp(download.Progress, 0, 100);

    /// <summary>« 1,2 Go sur 2,9 Go », or « 2,9 Go » before anything came; empty when TorLink does not know the size yet.</summary>
    public static string Amount(RelayDownload download)
    {
        if (download.Size <= 0) return "";
        var done = Math.Min(download.Size, Math.Max(0, download.Downloaded));
        return done > 0 && done < download.Size ? L($"{Size(done)} sur {Size(download.Size)}", $"{Size(done)} of {Size(download.Size)}") : Size(download.Size);
    }

    /// <summary>
    /// A download in TorLink: « 42 % · 1,2 Go sur 2,9 Go · 2,4 Mo/s · reste 12 min · 12 pairs », « En pause · 42 % »,
    /// « Arrêté · 42 % », « vérification à 30 % · 53 Go · reste 1 h 05 ». In a <paramref name="column"/>, the queue beside a
    /// search, a last minute is « reste 1 min » (<see cref="ShortLeft"/>).
    /// </summary>
    public static string Download(RelayDownload download, bool column = false)
    {
        var progress = RemoteBoard.Percent(download); var left = column ? ShortLeft(download) : Left(download);
        var peers = Math.Max(0, download.Peers);
        switch (download.Status)
        {
            case "downloading":
                var rate = Speed(download.Speed);
                if (Checking(download)) return download.Checked is null ? Join(progress, Amount(download), L("vérification des morceaux avant le rangement…", "checking the pieces before adding it to your library…"))
                    : Join(Checked(download), Amount(download), left);
                if (rate.Length == 0) return Join(progress, Amount(download), peers switch { 0 => L("recherche de pairs…", "looking for peers…"), 1 => L("1 pair, en attente de données", "1 peer, waiting for data"), _ => L($"{peers} pairs, en attente de données", $"{peers} peers, waiting for data") });
                return Join(progress, Amount(download), rate, left, peers switch { 0 => "", 1 => L("1 pair", "1 peer"), _ => L($"{peers} pairs", $"{peers} peers") });
            // Mira closed on the server PC: how far it was, not the speed nor the time left of then.
            case ArrivingShows.Away: return Join(progress, Amount(download));
            case "queued": return Join(L("En file d’attente · ", "Queued · ") + progress, Amount(download));
            case "paused": return Join(L("En pause · ", "Paused · ") + progress, Amount(download));
            case "stopped": return L($"Arrêté · {progress} · reprend quand TorLink rouvre sur le PC serveur", $"Stopped · {progress} · resumes when TorLink opens again on the server PC");
            case "failed": return Join(L("Échec · ", "Failed · ") + progress, Failure(download.Error));
            case "completed" or "seeding": return L("Terminé · rangement dans ta bibliothèque…", "Done · adding it to your library…");
            default: return progress;
        }
    }

    /// <summary>
    /// The same in a thin column (the queue beside a search in a small window): « 62 % · 11,4 Mo/s · reste 5 min »,
    /// « En pause · 42 % », « Arrêté · 42 % »: the size and the peers left out, the rest as <see cref="Download"/> says it.
    /// </summary>
    public static string Brief(RelayDownload download)
    {
        var progress = RemoteBoard.Percent(download);
        switch (download.Status)
        {
            case "downloading":
                var rate = Speed(download.Speed);
                if (Checking(download)) return download.Checked is null ? Join(progress, L("vérification…", "checking…")) : Join(Checked(download), ShortLeft(download));
                if (rate.Length == 0) return Join(progress, Math.Max(0, download.Peers) == 0 ? L("recherche de pairs…", "looking for peers…") : L("en attente de données", "waiting for data"));
                return Join(progress, rate, ShortLeft(download));
            case "queued": return L("En file d’attente · ", "Queued · ") + progress;
            case "paused": return L("En pause · ", "Paused · ") + progress;
            case "stopped": return L("Arrêté · ", "Stopped · ") + progress;
            case ArrivingShows.Away: return progress;
            default: return Download(download);
        }
    }

    /// <summary>« reste 12 min », « 12 min left »; empty when nobody can tell.</summary>
    public static string Left(RelayDownload download) => TimeLeft(download) is { } left ? L($"reste {Remaining(left)}", $"{Remaining(left)} left") : "";

    /// <summary>The same in a column: under a minute too, « reste 1 min », as what is left of a title says it; in words it was cut.</summary>
    internal static string ShortLeft(RelayDownload download) => TimeLeft(download) is { } left ? L($"reste {Remaining(Math.Max(60, left))}", $"{Remaining(Math.Max(60, left))} left") : "";

    /// <summary>« vérification à 30 % », « 30% checked »: how far the check of a download that came whole is.</summary>
    private static string Checked(RelayDownload download) => L($"vérification à {Share(download)} %", $"{Share(download)}% checked");

    /// <summary>
    /// Why TorLink gave up, as Mira web says it (torlink.js: failure): a full disk or a folder it cannot write to in words,
    /// anything else in TorLink's own; empty when it did not say.
    /// </summary>
    public static string Failure(string? error)
    {
        if (string.IsNullOrWhiteSpace(error)) return "";
        if (error.Contains("ENOSPC", StringComparison.OrdinalIgnoreCase) || error.Contains("no space", StringComparison.OrdinalIgnoreCase)) return L("plus de place sur le disque du PC serveur", "the server PC’s disk is full");
        if (error.Contains("EACCES", StringComparison.Ordinal) || error.Contains("EPERM", StringComparison.Ordinal)) return L("TorLink ne peut pas écrire dans son dossier", "TorLink can’t write to its folder");
        return error.Trim();
    }

    /// <summary>Downloads that can be paused, resumed or cancelled from here: under way, waiting, paused, stopped or failed; asked of a PC whose Mira is closed, it waits for it.</summary>
    public static bool Controllable(RelayDownload download) => download.Status is "downloading" or "queued" or "paused" or "stopped" or "failed" or ArrivingShows.Away;

    /// <summary>Paused or stopped: « Reprendre » is offered rather than « Mettre en pause ».</summary>
    public static bool Paused(RelayDownload download) => download.Status is "paused" or "stopped";

    /// <summary>
    /// Requests TorLink does not list yet, before its downloads: one TorLink has now shows as its download, one sent and
    /// not listed yet as sent.
    /// </summary>
    public static IReadOnlyList<RelayRequest> Pending(RelayStatus status)
    {
        var inTorLink = status.Downloads.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        return status.Requests.Where(x => !(x.State == "sent" && inTorLink.Contains(x.InfoHash))).ToList();
    }

    // « Suivre une série »: a series followed, its releases chosen and its episodes taken.

    /// <summary>What the last check of a series followed found (torlink.js: followNote); empty before any.</summary>
    public static string FollowNote(FollowNote? note) => note?.Kind switch
    {
        "found" => L($"Trouvé : {note.Episode}", $"Found: {note.Episode}"),
        "held" => note.Reason switch
        {
            "pack" => L($"Seulement en pack pour l’instant ({note.Episode}) : Mira attend l’épisode seul.", $"Only in a pack for now ({note.Episode}): Mira waits for the single episode."),
            "language" => L($"{note.Episode} trouvé, mais pas dans la langue des précédents.", $"{note.Episode} found, but not in the language of the previous ones."),
            "health" => L($"{note.Episode} trouvé, mais trop peu de sources pour l’instant.", $"{note.Episode} found, but too few sources for now."),
            "size" => L($"{note.Episode} trouvé, mais bien plus gros qu’un épisode.", $"{note.Episode} found, but much larger than an episode."),
            _ => L($"{note.Episode} trouvé, mais pas pris.", $"{note.Episode} found, but not taken.")
        },
        "nothing" => note.Episode is { Length: > 0 } latest ? L($"Rien de nouveau après {latest}.", $"Nothing new after {latest}.") : L("Rien de nouveau.", "Nothing new."),
        "unknown" => L("Aucun résultat sous ce nom : essaie un autre nom cherché.", "No results under this name: try another search name."),
        "missing" => L("Cette série n’est plus dans Jellyfin.", "This series is no longer in Jellyfin."),
        "failed" => note.Detail is { Length: > 0 } why ? L($"Recherche impossible : {why}", $"Couldn’t search: {why}") : L("Recherche impossible pour l’instant.", "Couldn’t search for now."),
        _ => ""
    };

    /// <summary>« Dernier épisode : S01E12 · S01E13 sort samedi · prochaine recherche dans 3 h », or « Recherche en cours sur le PC serveur… ».</summary>
    public static string Follow(RelayFollow follow, DateTimeOffset now)
    {
        if (follow.Checking) return L("Recherche en cours sur le PC serveur…", "Searching on the server PC…");
        var next = follow.Next is { } at && at > now ? L($"prochaine recherche dans {In((at - now).TotalSeconds)}", $"next search in {In((at - now).TotalSeconds)}") : L("prochaine recherche bientôt", "next search soon");
        return Join(follow.Latest is { } latest ? L($"Dernier épisode : {latest}", $"Latest episode: {latest}") : "", Airs(follow.Airs, now), next);
    }

    /// <summary>« S01E13 sort samedi », « S01E13 sorti hier »: the next episode TheTVDB dates; empty without one.</summary>
    public static string Airs(RelayAiring? airs, DateTimeOffset now)
    {
        if (airs is null) return "";
        var (day, today) = (DateOnly.FromDateTime(airs.Day.UtcDateTime), EpisodeCalendar.Today(now.LocalDateTime));
        var when = EpisodeCalendar.DayText(day, today);
        return day < today ? L($"{airs.Episode} sorti {when}", $"{airs.Episode} aired {when}") : L($"{airs.Episode} sort {when}", $"{airs.Episode} airs {when}");
    }

    /// <summary>A release chosen, not yet in TorLink: « S01E13 · 1,2 Go · part dans 8 min », on its way, or refused.</summary>
    public static string Pick(RelayPick pick, DateTimeOffset now) => pick.State switch
    {
        "waiting" => Join(pick.Episode, Size(pick.Size), pick.SendAt > now ? L($"part dans {In((pick.SendAt - now).TotalSeconds)}", $"goes in {In((pick.SendAt - now).TotalSeconds)}") : L("part maintenant", "going now")),
        "claimed" => Join(pick.Episode, L("envoi à TorLink…", "sending to TorLink…")),
        _ => Join(pick.Episode, string.IsNullOrEmpty(pick.Error) ? L("TorLink a refusé ce téléchargement.", "TorLink refused this download.") : pick.Error)
    };

    /// <summary>An episode taken: « S01E13 · pris il y a 2 h ».</summary>
    public static string Taken(RelayTaken taken, DateTimeOffset now) =>
        L($"{taken.Episode} · pris {Ago(Math.Max(0, (now - taken.At).TotalSeconds))}", $"{taken.Episode} · taken {Ago(Math.Max(0, (now - taken.At).TotalSeconds))}");

    /// <summary>« moins d’une minute », « 8 min », « 3 h »: how long until something, never cut between the number and its unit.</summary>
    private static string In(double seconds) =>
        seconds < 60 ? L("moins d’une minute", "less than a minute") : seconds < 3570 ? $"{Round(seconds / 60)}\u00a0min" : L($"{Round(seconds / 3600)}\u00a0h", $"{Round(seconds / 3600)}\u00a0hr");

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(x => !string.IsNullOrEmpty(x)));
}

/// <summary>The colour of the dot before the PC's name: not read yet, green, grey (Mira closed or never opened there), orange.</summary>
public enum ServerTone { Unread, Ready, Away, Problem }

/// <summary>
/// The Downloads page's head (<see cref="RemoteLines.Head"/>): the PC's name, a few words after it (« 4.4 TB free », « Mira
/// closed there, seen 1 hr ago »), what the empty search field says, whether that PC searches now, and the whole sentence of
/// a problem.
/// </summary>
public sealed record ServerHead(ServerTone Tone, string Name, string Text, string Placeholder, bool Searches, string? Problem)
{
    /// <summary>What a screen reader is told when it changes: where the PC stands, not the space left nor the time since (a problem's sentence is said under the title).</summary>
    public string Said => Tone switch
    {
        ServerTone.Ready => L($"{Name}, prêt", $"{Name}, ready"),
        ServerTone.Away => Placeholder,
        _ => Name.Length == 0 ? Text : $"{Name}, {Text}"
    };
}

/// <summary>What the relay of the extension refused, in Mira's words: not an administrator, an extension without it, a request it turned down.</summary>
public class RelayRefusedException(string message, HttpStatusCode status) : HttpRequestException(message, null, status);
