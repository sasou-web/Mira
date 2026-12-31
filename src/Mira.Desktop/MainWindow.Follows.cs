using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « Suivre une série »: an administrator follows a series from its page; on the PC of Jellyfin, Mira checks it when the
/// relay hands it over (every 6 h, or when asked): TorLink searches its name, <see cref="SeriesFollowing"/> chooses the
/// next episodes, the relay holds them 10 min for « Annuler », then they come back as downloads with where to place them
/// (<see cref="TorLinkImporter.Expect"/>), even with automatic placement off. The Downloads page lists the series followed.
/// </summary>
public partial class MainWindow
{
    private readonly List<AgentFollowOutcome> _remoteFollowOutcomes = [];
    private readonly HashSet<string> _remoteFollowing = [];
    /// <summary>The series shown on its page, as the relay follows it; null when it does not.</summary>
    private RelayFollow? _detailFollow;
    /// <summary>The series whose « Suivre… » the page shows, or asks about.</summary>
    private string? _followShownFor;

    // ---- On the PC of Jellyfin: checking a series ------------------------------------------------------------

    private async Task RunFollowCheckAsync(TorLinkInstallation? installation, WorkFollow follow)
    {
        if (!_remoteFollowing.Add(follow.Id)) return;
        try
        {
            _remoteFollowOutcomes.Add(await CheckFollowAsync(installation, follow));
            VisitRelaySoon();
        }
        catch (OperationCanceledException) { }
        finally { _remoteFollowing.Remove(follow.Id); }
    }

    /// <summary>What Jellyfin has of the series, TorLink's results under its names, and the episodes chosen among them.</summary>
    private async Task<AgentFollowOutcome> CheckFollowAsync(TorLinkInstallation? installation, WorkFollow follow)
    {
        AgentFollowOutcome Outcome(string state, FollowNote note) => new(follow.Id, state, note, null, null, null, null, null);
        if (_client is not { } client || _torlink is not { } torlink) return Outcome("failed", new("failed", Detail: L("Mira n’est pas connecté à Jellyfin.", "Mira isn’t signed in to Jellyfin.")));
        if (installation is not { Headless: true })
            return Outcome("failed", new("failed", Detail: TorLinkRemote.Problem(installation is { HasRuntime: true }, installation is { Detected: false }, false, false, installation is { Outdated: false }) ?? L("TorLink n’est pas prêt sur le PC serveur.", "TorLink isn’t ready on the server PC.")));
        var ct = _torlinkLifetime.Token;
        try
        {
            MediaItem series;
            try { series = await client.ItemAsync(follow.SeriesId, ct); }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) { return Outcome("done", new("missing")); }
            if (series.Type != "Series") return Outcome("done", new("missing"));
            var held = (await client.EpisodePathsAsync(follow.SeriesId, ct)).Items;
            var libraries = await client.VirtualFoldersAsync(ct) ?? [];
            var library = series.Path is { } path ? libraries.FirstOrDefault(x => x.Locations.Any(location => Inside(path, location))) : null;
            var category = library is not null && MediaLibraries.IsAnime(library) ? "anime" : "tv";
            var (names, others, title, prefer) = SeriesFollowing.FromJournal(torlink.Importer.Entries, series.Path);
            // The episodes TheTVDB gives Jellyfin (its plugin's virtual ones): when to look next, how long each season is and
            // which number a release should have. Null without them (no plugin, or a Jellyfin that refused): checked every 6 h.
            List<MediaItem>? virtuals = null;
            try { virtuals = [.. (await client.VirtualEpisodesAsync(ct)).Where(x => x.SeriesId == follow.SeriesId)]; }
            catch (Exception ex) when (IsExpected(ex) && !ct.IsCancellationRequested) { }
            var numbers = SeriesFollowing.Numbers(held, virtuals, DateTimeOffset.UtcNow);
            var parts = new List<(string Category, IReadOnlyList<AgentHit> Hits, string? Error)>();
            foreach (var query in SeriesFollowing.Queries(follow.Query, series.Name, title ?? follow.Names?.FirstOrDefault()))
                foreach (var kind in SeriesFollowing.Categories(category))
                {
                    var (hits, error, also) = await SearchTorrentsAsync(installation, query, kind, ct);
                    parts.Add((kind, hits, error));
                    // An anime's releases under its other names (AniList's): its own as much as those found before.
                    names = [.. names, .. also];
                }
            var (found, failure) = RemoteDownloads.Combine(parts, x => x.Id);
            if (failure is not null) return Outcome("failed", new("failed", Detail: failure));
            var check = SeriesFollowing.Choose(follow, new FollowedSeries(series.Name, series.OriginalTitle, series.ProductionYear, numbers.Owned), names, found, follow.Prefer ?? prefer, _settings.PrefersFrench,
                numbers.Out, _settings.SpokenLanguages, numbers.Listed, SeriesFollowing.Restarts(torlink.Importer.Entries, series.Path), others);
            return new(follow.Id, "done", check.Note, series.Path, category, check.Names, check.Latest, check.Picks, numbers.Airing, check.Kept);
        }
        catch (Exception ex) when (IsExpected(ex) && !ct.IsCancellationRequested) { return Outcome("failed", new("failed", Detail: Friendly(ex))); }
    }

    /// <summary>
    /// Where an episode of a series followed goes: its series' folder, as long as it is inside a library of shows of
    /// Jellyfin (or a folder chosen in Réglages → TorLink) on this PC; null otherwise, and nothing is downloaded.
    /// </summary>
    private async Task<ImportTarget?> FollowTargetAsync(FollowPlace place, CancellationToken ct)
    {
        if (_client is not { } client || place is not { Season: >= 1 and <= 100, Episode: >= 0 and <= 5000 }) return null;
        // Asked from a series' page: the folder of that series in Jellyfin (episode 0, a whole season, only so).
        var path = place.Folder;
        if (place.SeriesId is { } seriesId)
        {
            if (!RemoteDownloads.IsItemId(seriesId)) return null;
            try { path = (await client.ItemAsync(seriesId, ct)) is { Type: "Series", Path: { Length: > 0 } seriesPath } ? seriesPath : ""; }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) { return null; }
        }
        else if (place.Episode == 0) return null;
        if (path.Length == 0) return null;
        string folder;
        try { folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        var roots = new List<(string Root, MediaKind Kind)>();
        try
        {
            foreach (var library in await client.VirtualFoldersAsync(ct) ?? [])
                if (string.Equals(library.CollectionType, "tvshows", StringComparison.OrdinalIgnoreCase))
                    roots.AddRange(library.Locations.Select(x => (x, MediaLibraries.IsAnime(library) ? MediaKind.Anime : MediaKind.Series)));
        }
        catch (Exception ex) when (IsExpected(ex) && !ct.IsCancellationRequested) { }
        if (_torlink?.Libraries is { } chosen)
        {
            if (chosen.Anime is { } anime) roots.Add((anime, MediaKind.Anime));
            if (chosen.Series is { } shows) roots.Add((shows, MediaKind.Series));
        }
        foreach (var (root, kind) in roots)
        {
            if (!Inside(folder, root) || !Directory.Exists(folder)) continue;
            return new ImportTarget(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), Path.GetRelativePath(root, folder), kind, place.Season, place.Episode);
        }
        return null;
    }

    /// <summary><paramref name="path"/> is inside <paramref name="root"/>, never the root itself.</summary>
    private static bool Inside(string path, string root)
    {
        try
        {
            var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    // ---- The page of a series ------------------------------------------------------------------------------

    /// <summary>
    /// « Suivre… » in a series' « ⋮ », for an administrator or « Can download », when the extension knows how to follow it
    /// (it had a button of its own until « Droit aux épisodes », 2026-12-24).
    /// </summary>
    private bool _mayFollow;
    private async Task ShowFollowAsync(MediaItem item)
    {
        // Drawn again for the same series (after « Vu »), it stays while Mira asks again.
        if (_followShownFor != item.Id) { _mayFollow = false; _detailFollow = null; _followShownFor = item.Id; }
        void Say(bool may, RelayFollow? follow) { if (_detail?.Id == item.Id) { _mayFollow = may; _detailFollow = follow; ShowTitleMore(item); } }
        if (_demo || item.Type != "Series" || Unseen(item) || _client is not { } client) { Say(false, null); return; }
        var ct = _connectionLifetime.Token;
        List<RelayFollow> follows;
        try
        {
            if (!await MayDownloadAsync(client)) { Say(false, null); return; }
            follows = await client.TorLinkFollowsAsync(ct);
        }
        catch (Exception ex) when (IsExpected(ex)) { Say(false, null); return; }
        if (!ReferenceEquals(client, _client)) return;
        Say(true, follows.FirstOrDefault(x => string.Equals(x.SeriesId, item.Id, StringComparison.OrdinalIgnoreCase)));
    }
    /// <summary>What following does, or how it goes for a series followed.</summary>
    private string FollowTip() => _detailFollow is not { } follow
        ? JellyfinHere ? L("Suivre les nouveaux épisodes : ce PC les cherche et les télécharge tout seul, avec TorLink", "Follow new episodes: this PC looks for them and downloads them on its own, with TorLink") : L("Suivre les nouveaux épisodes : le PC serveur les cherche et les télécharge tout seul, avec TorLink", "Follow new episodes: the server PC looks for them and downloads them on its own, with TorLink")
        : string.Join(" · ", new[] { L("Suivie", "Following"), RemoteLines.FollowNote(follow.Note), RemoteLines.Follow(follow, DateTimeOffset.UtcNow) }.Where(x => x.Length > 0));

    /// <summary>
    /// Following downloads on its own from then on: asked first on Mira's card, saying what happens; once followed, its
    /// menu (search now, Downloads, stop, asked again).
    /// </summary>
    private async Task FollowAsync()
    {
        if (_detail is not { } item) return;
        if (_detailFollow is not { } follow)
        {
            if (await ConfirmAsync(L($"Suivre « {item.Name} » ?", $"Follow “{item.Name}”?"),
                JellyfinHere ? L("Ce PC cherchera ses nouveaux épisodes toutes les 6 h et les téléchargera avec TorLink. Chacun attend 10 min dans Téléchargements, le temps de l’annuler.",
                    "This PC will look for its new episodes every 6 hours and download them with TorLink. Each one waits 10 min in Downloads, time to cancel it.")
                : L("Le PC serveur cherchera ses nouveaux épisodes toutes les 6 h et les téléchargera avec TorLink. Chacun attend 10 min dans Téléchargements, le temps de l’annuler.",
                    "The server PC will look for its new episodes every 6 hours and download them with TorLink. Each one waits 10 min in Downloads, time to cancel it."),
                L("Suivre la série", "Follow the series"), L("Annuler", "Cancel")) && _detail?.Id == item.Id)
                await FollowSeriesAsync(item);
            return;
        }
        var menu = new ContextMenu { PlacementTarget = FilesButton, Placement = PlacementMode.Bottom };
        menu.Items.Add(MenuAction(L("Chercher maintenant", "Search now"), "refresh", () => CheckFollowNowAsync(follow)));
        menu.Items.Add(MenuAction(L("Voir dans Téléchargements", "See in Downloads"), "download", ShowTorLinkAsync));
        menu.Items.Add(MenuAction(L("Ne plus suivre…", "Stop following…"), "close", () => UnfollowAskedAsync(item, follow)));
        menu.IsOpen = true;
    }
    /// <summary>« Ne plus suivre » asked once more: the episodes already there stay.</summary>
    private async Task UnfollowAskedAsync(MediaItem item, RelayFollow follow)
    {
        if (!await ConfirmAsync(L($"Ne plus suivre « {item.Name} » ?", $"Stop following “{item.Name}”?"),
            StopFollowingLine,
            L("Ne plus suivre", "Stop following"), L("Continuer à suivre", "Keep following"))) return;
        var stopped = await UnfollowAsync(follow);
        if (_detail?.Id != item.Id) return;
        await ShowFollowAsync(item);
        // The page shows none of it: it is in the « ⋮ ».
        if (stopped) SetNotice(L($"« {item.Name} » n’est plus suivie.", $"“{item.Name}” is no longer followed."));
    }

    private string StopFollowingLine => JellyfinHere
        ? L("Ce PC ne cherchera plus ses nouveaux épisodes. Ceux déjà dans ta bibliothèque restent.", "This PC will stop looking for its new episodes. Those already in your library stay.")
        : L("Le PC serveur ne cherchera plus ses nouveaux épisodes. Ceux déjà dans ta bibliothèque restent.", "The server PC will stop looking for its new episodes. Those already in your library stay.");

    /// <summary>The PC that searches and downloads, as a sentence starts with it: this one on the PC of Jellyfin.</summary>
    private string ServerPcStart => JellyfinHere ? L("Ce PC", "This PC") : L("Le PC serveur", "The server PC");

    private async Task FollowSeriesAsync(MediaItem item)
    {
        if (_client is not { } client) return;
        try
        {
            await client.TorLinkFollowAsync(item.Id, item.Name, null, _connectionLifetime.Token);
        }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(ServerError(ex)); return; }
        // The page shows none of it: it is in the « ⋮ », and its episodes come in Downloads.
        SetNotice(L($"« {item.Name} » est suivie.", $"“{item.Name}” is followed."));
        if (_detail?.Id == item.Id) await ShowFollowAsync(item);
    }

    private async Task CheckFollowNowAsync(RelayFollow follow)
    {
        if (_client is not { } client) return;
        try { await client.TorLinkCheckFollowAsync(follow.Id, _connectionLifetime.Token); SetNotice(L($"{ServerPcStart} cherche les nouveaux épisodes de « {follow.Name} ».", $"{ServerPcStart} is looking for new episodes of “{follow.Name}”.")); }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(ServerError(ex)); }
        if (_serverScreen) await LoadServerDownloadsAsync();
    }

    /// <returns>False when it could not be, said by the notice.</returns>
    private async Task<bool> UnfollowAsync(RelayFollow follow)
    {
        if (_client is not { } client) return false;
        var done = true;
        try { await client.TorLinkUnfollowAsync(follow.Id, _connectionLifetime.Token); }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(ServerError(ex)); done = false; }
        if (_serverScreen) await LoadServerDownloadsAsync();
        return done;
    }

    private async Task RenameFollowAsync(RelayFollow follow, string? query)
    {
        if (_client is not { } client) return;
        try { await client.TorLinkFollowAsync(follow.SeriesId, follow.Name, query, _connectionLifetime.Token); SetNotice(JellyfinHere ? L("Nom cherché changé : ce PC cherche de nouveau.", "Search name changed: this PC is searching again.") : L("Nom cherché changé : le PC serveur cherche de nouveau.", "Search name changed: the server PC is searching again.")); }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(ServerError(ex)); }
        await LoadServerDownloadsAsync();
    }

    private async Task CancelPickAsync(RelayPick pick)
    {
        if (_client is not { } client) return;
        try
        {
            // Gone from the list, it needs no notice; what the list cannot show is said.
            var said = await client.TorLinkCancelAsync(pick.Id, _connectionLifetime.Token) switch
            {
                true => pick.State == "waiting" ? L($"{pick.Episode} annulé : ce fichier ne sera plus pris, un autre de l’épisode pourra l’être.", $"{pick.Episode} canceled: this file won’t be taken again, another one of the episode may be.") : null,
                false => L($"{ServerPcStart} l’a déjà pris : annule-le dans sa liste dès qu’il y apparaît.", $"{ServerPcStart} has already taken it: cancel it in its list as soon as it shows up there."),
                null => L("Cet épisode n’est plus en attente.", "This episode is no longer waiting.")
            };
            if (said is not null) SetNotice(said);
        }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(ServerError(ex)); }
        await LoadServerDownloadsAsync();
    }
}
