using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// « Garder sur ce PC »: films and episodes kept on this PC, Jellyfin's own file, to watch without a connection (on the
/// train), and the « Sur ce PC » page that lists them (<see cref="OfflineCopies"/>). One file at a time, resumed where it
/// stopped, also after Mira was closed.
/// </summary>
public partial class MainWindow
{
    private List<OfflineCopy> _offline = [];
    private readonly Queue<string> _offlinePending = new();
    private (string Id, long Done, long Total)? _offlineProgress;
    private CancellationTokenSource? _offlineCancel;
    private bool _offlineRunning;
    /// <summary>Titles being kept (asked, not yet planned): a second click meanwhile adds nothing (GPT-G07).</summary>
    private readonly HashSet<string> _offlineKeeping = [];
    /// <summary>The copy the player opened, for its subtitle files (FileLoaded).</summary>
    private OfflineCopy? _playingCopy;
    /// <summary>The episode rows' « Sur ce PC » line, updated as a copy progresses without drawing the list again.</summary>
    private readonly Dictionary<string, TextBlock> _episodeCopyLabels = [];
    private string DefaultOfflineFolder => Path.Combine(_profile.DirectoryPath, "offline");
    private string OfflineFolder => _settings.OfflineFolder is { Length: > 0 } chosen ? chosen : DefaultOfflineFolder;
    /// <summary>Every folder copies were put in: changing it leaves the earlier copies where they are, still listed.</summary>
    private List<string> OfflineRoots => [DefaultOfflineFolder, .. _settings.OfflineFolders, OfflineFolder];
    private OfflineCopy? CopyOf(string id) => _offline.FirstOrDefault(x => x.Item.Id == id);
    /// <summary>A complete copy whose file is there (a USB drive unplugged: Jellyfin streams it again); a title's other part too.</summary>
    private OfflineCopy? KeptCopy(string id) => OfflineCopies.Find(_offline, id) is { Complete: true } copy && File.Exists(copy.VideoPath) ? copy : null;
    private static bool CanKeep(MediaItem item) => item.Type is "Movie" or "Episode" && item.ExtraType is null;

    /// <summary>The copies of the account just opened; those not finished go on.</summary>
    private async Task LoadOfflineAsync(JellyfinClient client)
    {
        var connection = client.Connection; var roots = OfflineRoots;
        var copies = await Task.Run(() => OfflineCopies.List(roots, connection));
        if (!ReferenceEquals(client, _client)) return;
        _offline = copies; _offlinePending.Clear();
        foreach (var copy in copies.Where(x => !x.Complete).OrderBy(x => x.Added)) _offlinePending.Enqueue(copy.Item.Id);
        OfflineChanged(); PumpOffline();
    }
    /// <summary>Another account, the demo or none: this one's copies stay on the disk, out of sight.</summary>
    private void ForgetOfflineState()
    {
        _offlineCancel?.Cancel(); _offlinePending.Clear(); _offline = []; _offlineProgress = null; _playingCopy = null;
        OfflineChanged();
    }

    /// <summary>Keeps these films or episodes on this PC, after a look at the room they need.</summary>
    private async Task KeepOfflineAsync(IReadOnlyList<MediaItem> items)
    {
        if (_demo || _client is not { } client) return;
        var wanted = items.Where(x => CanKeep(x) && CopyOf(x.Id) is null && !_offlineKeeping.Contains(x.Id)).DistinctBy(x => x.Id).ToList();
        if (wanted.Count == 0) return;
        var folder = OfflineFolder; var sources = new List<(MediaItem Item, MediaSource Source, List<(MediaItem Item, MediaSource Source)> Parts)>();
        foreach (var item in wanted) _offlineKeeping.Add(item.Id);
        try
        {
            foreach (var item in wanted)
            {
                MediaSource FileOf(MediaItem x) => x.OwnSource ?? throw new IOException(L("Jellyfin ne donne aucun fichier pour « " + item.DisplayTitle + " ».", "Jellyfin has no file for “" + item.DisplayTitle + "”."));
                var full = item.MediaSources is { Count: > 0 } ? item : await client.ItemAsync(item.Id);
                if (!ReferenceEquals(client, _client)) return;
                // A title in several files (« cd1 », « cd2 »): its other files too, or only its first would play without Jellyfin.
                var parts = MovieParts.Has(full) ? (await client.AdditionalPartsAsync(full.Id)).Select(x => (Item: x, Source: FileOf(x))).ToList() : [];
                if (!ReferenceEquals(client, _client)) return;
                sources.Add((full, FileOf(full), parts));
            }
            var needed = sources.Sum(x => (x.Source.Size ?? 0) + x.Parts.Sum(p => p.Source.Size ?? 0));
            var free = await Task.Run(() => { Directory.CreateDirectory(folder); return OfflineCopies.FreeSpace(folder); });
            if (free is { } room && needed > room - OfflineCopies.Reserve)
            {
                SetNotice(L($"Pas assez de place pour garder {(wanted.Count == 1 ? "ce titre" : $"ces {wanted.Count} épisodes")} sur ce PC : il faut {OfflineCopies.SizeText(needed)}, il reste {OfflineCopies.SizeText(Math.Max(0, room))}. Libère de la place, ou choisis un autre dossier dans Réglages → Accueil & bibliothèque.", $"Not enough room to keep {(wanted.Count == 1 ? "this title" : $"these {wanted.Count} episodes")} on this PC: it needs {OfflineCopies.SizeText(needed)}, {OfflineCopies.SizeText(Math.Max(0, room))} is left. Free up some space, or choose another folder in Settings → Home & library."), L("Réglages", "Settings"), () => Settings_Click(this, new()));
                return;
            }
            var now = DateTimeOffset.Now; var connection = client.Connection;
            var planned = await Task.Run(() => sources.Select((x, i) => OfflineCopies.Plan(folder, connection, x.Item, x.Source, now.AddTicks(i), x.Parts)).ToList());
            if (!ReferenceEquals(client, _client)) return;
            RememberOfflineFolder(folder);
            foreach (var copy in planned) { _offline.Insert(0, copy); _offlinePending.Enqueue(copy.Item.Id); }
            SetNotice(planned.Count == 1 ? L($"« {planned[0].Item.DisplayTitle} » arrive sur ce PC. Tu le retrouveras dans « Sur ce PC », dans la barre de gauche.", $"“{planned[0].Item.DisplayTitle}” is coming to this PC. You’ll find it under “On this PC” in the sidebar.") : L($"{planned.Count} épisodes arrivent sur ce PC, l’un après l’autre. Tu les retrouveras dans « Sur ce PC », dans la barre de gauche.", $"{planned.Count} episodes are coming to this PC, one after the other. You’ll find them under “On this PC” in the sidebar."), null, null, sticky: false);
        }
        catch (Exception ex) when (IsExpected(ex)) { SetNotice(OfflineFailure(ex)); }
        finally { foreach (var item in wanted) _offlineKeeping.Remove(item.Id); }
        OfflineChanged(); PumpOffline();
    }
    private void RememberOfflineFolder(string folder)
    {
        if (folder == DefaultOfflineFolder || _settings.OfflineFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) return;
        _settings.OfflineFolders.Add(folder); TrySaveSettings();
    }
    /// <summary>Fetches the copies waiting, one at a time, while this account stays and Jellyfin answers.</summary>
    private async void PumpOffline()
    {
        // Nothing waiting: no « changed » either (each refresh Jellyfin answers calls this).
        if (_offlineRunning || _offlinePending.Count == 0 || _demo || _client is not { } client) return;
        _offlineRunning = true;
        try
        {
            while (_offlinePending.Count > 0 && ReferenceEquals(client, _client))
            {
                var id = _offlinePending.Peek();
                if (CopyOf(id) is not { Complete: false } copy) { _offlinePending.Dequeue(); continue; }
                using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_connectionLifetime.Token);
                _offlineCancel = cancel; _offlineProgress = (id, 0, copy.TotalSize); OfflineChanged();
                var progress = new Progress<(long Done, long Total)>(x => { if (_offlineProgress?.Id == id) { _offlineProgress = (id, x.Done, x.Total); OfflineProgressed(); } });
                try
                {
                    var done = await Task.Run(() => OfflineCopies.FetchTitleAsync(client, copy, progress, cancel.Token));
                    if (ReferenceEquals(client, _client) && _offline.IndexOf(copy) is var index and >= 0) _offline[index] = done;
                    if (_offlinePending.TryPeek(out var head) && head == id) _offlinePending.Dequeue();
                }
                // « Retirer » while it came, or the account left: nothing to say.
                catch (OperationCanceledException) when (cancel.IsCancellationRequested)
                {
                    if (_offlinePending.TryPeek(out var head) && head == id && CopyOf(id) is null) _offlinePending.Dequeue();
                    if (!ReferenceEquals(client, _client) || _connectionLifetime.IsCancellationRequested) return;
                }
                catch (OfflineRefusedException ex)
                {
                    // The account may not download at all: the others would be refused the same way.
                    SetNotice(ex.Message, null, null, sticky: true);
                    var refused = _offline.Where(x => !x.Complete).ToList();
                    _offlinePending.Clear(); _offline.RemoveAll(x => !x.Complete);
                    await Task.Run(() => { foreach (var copy2 in refused) OfflineCopies.Delete(copy2); });
                    return;
                }
                // Jellyfin out of reach, the connection cut, or Jellyfin still starting: it goes on once Jellyfin answers again (RefreshAsync).
                catch (Exception ex) when (ex is HttpIOException or OperationCanceledException or HttpRequestException { StatusCode: null or System.Net.HttpStatusCode.ServiceUnavailable }) { return; }
                // The account's session over, or refused for now (its hours): the copies wait for it; a home's profile is told so,
                // once the film is over when one plays (from this PC, perhaps): the page's refresh finds it then.
                catch (JellyfinRefusedException) { if (!_playing) _ = ProfileSessionEndedAsync(client); return; }
                // An answer that will not change by itself (an error of Jellyfin, a full disk): said, and this copy waits for a click.
                catch (Exception ex) when (IsExpected(ex))
                {
                    if (_offlinePending.TryPeek(out var head) && head == id) _offlinePending.Dequeue();
                    SetNotice(OfflineFailure(ex, copy));
                }
                finally { _offlineCancel = null; _offlineProgress = null; }
            }
        }
        finally { _offlineRunning = false; OfflineChanged(); }
    }
    private static string OfflineFailure(Exception ex, OfflineCopy? copy = null) => ex switch
    {
        OfflineRefusedException => ex.Message,
        IOException when FromMira(ex) => ex.Message,
        JellyfinRefusedException => ex.Message,
        IOException or UnauthorizedAccessException => L($"Mira n’a pas pu écrire {(copy is null ? "le fichier" : $"« {copy.Item.DisplayTitle} »")} sur ce PC : disque plein, débranché ou dossier en lecture seule. Vérifie le dossier dans Réglages → Accueil & bibliothèque.", $"Mira couldn’t write {(copy is null ? "the file" : $"“{copy.Item.DisplayTitle}”")} to this PC: the disk is full or unplugged, or the folder is read-only. Check the folder in Settings → Home & library."),
        HttpRequestException { StatusCode: { } } http => L($"{(copy is null ? "" : $"« {copy.Item.DisplayTitle} » n’a pas pu venir sur ce PC. ")}{Friendly(http)}", $"{(copy is null ? "" : $"“{copy.Item.DisplayTitle}” couldn’t be copied to this PC. ")}{Friendly(http)}"),
        _ => Friendly(ex)
    };
    /// <summary>Removes copies from this PC; one still arriving stops first. Not the one playing.</summary>
    private async Task ForgetOfflineAsync(IReadOnlyList<OfflineCopy> copies)
    {
        if (_playing && copies.Any(x => x.VideoPaths.Contains(_playLocation))) { SetNotice(L("Ferme le lecteur avant de retirer de ce PC le titre qu’il lit.", "Close the player before removing the title it’s playing from this PC.")); return; }
        var client = _client;
        foreach (var copy in copies) _offline.Remove(copy);
        if (_offlineProgress is { } running && copies.Any(x => x.Item.Id == running.Id))
        {
            _offlineCancel?.Cancel();
            // The file of the stopped download closes as its task ends.
            for (var i = 0; i < 40 && _offlineProgress?.Id == running.Id; i++) await Task.Delay(50);
        }
        OfflineChanged();
        var left = await Task.Run(async () =>
        {
            var stayed = new List<OfflineCopy>();
            foreach (var copy in copies)
            {
                var deleted = false;
                for (var attempt = 0; attempt < 5 && !(deleted = OfflineCopies.Delete(copy)); attempt++) await Task.Delay(200);
                if (!deleted) stayed.Add(copy);
            }
            return stayed;
        });
        if (left.Count > 0)
        {
            // What stayed is still on the disk: back in the list, to be removed later (only in this account's).
            if (ReferenceEquals(client, _client))
            {
                _offline = [.. _offline.Concat(left.Where(x => CopyOf(x.Item.Id) is null && OfflineCopies.Read(x.Folder) is not null)).OrderByDescending(x => x.Added)];
                OfflineChanged();
            }
            SetNotice(L("Un fichier gardé sur ce PC est encore utilisé par un autre programme : Mira n’a pas pu le retirer. Réessaie après l’avoir fermé.", "A file kept on this PC is still in use by another program: Mira couldn’t remove it. Try again once it’s closed."));
        }
        PumpOffline();
    }

    /// <summary>Whatever shows the copies: the rail, the page « Sur ce PC », the title page and its episodes.</summary>
    private void OfflineChanged()
    {
        OfflineNav.Visibility = _offline.Count > 0 && !_demo ? Visibility.Visible : Visibility.Collapsed;
        if (_catalog.View == "offline" && LibraryShell.Visibility == Visibility.Visible && DetailOverlay.Visibility != Visibility.Visible) _ = ShowOfflinePageAsync();
        if (DetailOverlay.Visibility == Visibility.Visible && _detail is { } detail) { ShowOfflineButton(); if (detail.Type == "Series" && _episodes.Count > 0) RenderEpisodes(); }
        if (SettingsOverlay.Visibility == Visibility.Visible) ShowOfflineSettings();
    }
    /// <summary>A few times a second while a file comes: only the words that say how far it is.</summary>
    private void OfflineProgressed()
    {
        if (_catalog.View == "offline" && LibraryShell.Visibility == Visibility.Visible) CatalogDescription.Text = OfflineSummary();
        if (DetailOverlay.Visibility == Visibility.Visible) ShowOfflineButton();
        foreach (var (id, label) in _episodeCopyLabels) label.Text = CopyState(id) ?? "";
    }
    /// <summary>« Sur ce PC », « 42 % », « En attente », « En pause »; null when not kept.</summary>
    private static string Paused => L("En pause", "Paused");
    private string? CopyState(string id)
    {
        if (CopyOf(id) is not { } copy) return null;
        if (copy.Complete) return L("Sur ce PC", "On this PC");
        if (_offlineProgress is { } running && running.Id == id) return running.Total > 0 ? L($"{Math.Min(99, running.Done * 100 / running.Total)} %", $"{Math.Min(99, running.Done * 100 / running.Total)}%") : L("Arrive…", "Copying…");
        return _offlinePending.Contains(id) ? L("En attente", "Waiting") : Paused;
    }
    private string OfflineSummary()
    {
        var kept = _offline.Count(x => x.Complete);
        var parts = new List<string> { kept == 0 ? L("Rien de prêt pour l’instant", "Nothing ready yet") : L($"{kept} titre{(kept > 1 ? "s" : "")} à regarder sans connexion · {OfflineCopies.SizeText(_offline.Where(x => x.Complete).Sum(x => x.TotalSize))}", $"{kept} {(kept == 1 ? "title" : "titles")} to watch offline · {OfflineCopies.SizeText(_offline.Where(x => x.Complete).Sum(x => x.TotalSize))}") };
        if (_offlineProgress is { } running && CopyOf(running.Id) is { } copy) parts.Add(L($"« {copy.Item.DisplayTitle}{(copy.Item.Type == "Episode" ? $" S{copy.Item.ParentIndexNumber ?? 1:00} E{copy.Item.IndexNumber ?? 1:00}" : "")} » arrive : {CopyState(running.Id)}", $"Copying “{copy.Item.DisplayTitle}{(copy.Item.Type == "Episode" ? $" S{copy.Item.ParentIndexNumber ?? 1:00} E{copy.Item.IndexNumber ?? 1:00}" : "")}”: {CopyState(running.Id)}"));
        var waiting = _offlinePending.Count(x => x != _offlineProgress?.Id);
        if (waiting > 0) parts.Add(L($"{waiting} en attente", $"{waiting} waiting"));
        return string.Join("  ·  ", parts);
    }

    /// <summary>The page « Sur ce PC »: every copy, a series' episodes together; a card plays at once, even without Jellyfin.</summary>
    private async Task ShowOfflinePageAsync()
    {
        var items = OfflineCopies.Ordered(_offline).Select(x => x.Item with { UserData = x.Item.UserData with { } }).ToList();
        // Every position this PC kept since (GPT-G04), not only the last minute's: the copy's own details date from when it was kept.
        if (_store is { } store) await Task.Run(() => TryCache(() => store.ApplyLocalProgress(items, kept: true)));
        if (_catalog.View != "offline") return;
        _catalog.Items = items; _catalog.TotalCount = items.Count; _catalog.Loading = false;
        RenderLibrary();
        // Then where they were left elsewhere since (the iPhone): drawn again only when a card says something else (B1-6).
        if (_client is null || _demo || _offlineSince is not null) return;
        var changed = await LastPlace.AskAsync(_client, _store, items, kept: true, LastPlace.PagePatience, _connectionLifetime.Token);
        // Kept with the copies until Mira closes: the page's next drawing starts from there, not from this PC's place again.
        foreach (var item in items) if (CopyOf(item.Id) is { } copy) copy.Item.UserData = item.UserData with { };
        if (changed && _catalog.View == "offline" && ReferenceEquals(_catalog.Items, items)) RenderLibrary();
    }

    /// <summary>A film's or an episode's button: keep it, how far it is, or remove it; a series' is in its « ⋮ » (<see cref="AddSeriesActions"/>).</summary>
    private void ShowOfflineButton()
    {
        var state = _detail is { Type: not "Series" } ? OfflineState() : null;
        OfflineButton.Visibility = state is null ? Visibility.Collapsed : Visibility.Visible;
        if (state is { } kept) ShowState(OfflineButton, "offline", kept.On, kept.Name, kept.Tip, kept.Progress);
        else if (_detail is { } item) ShowTitleMore(item);
    }
    /// <summary>What the page may keep on this PC and how far it is: off, an arrow in a circle; coming, a ring (its words in the tooltip); kept, a solid disc. Null for nothing to keep.</summary>
    private (string Name, string Tip, bool On, double? Progress)? OfflineState()
    {
        if (_detail is not { } item || _demo) return null;
        var targets = OfflineTargets(); if (targets.Count == 0) return null;
        var copies = targets.Select(x => CopyOf(x.Id)).OfType<OfflineCopy>().ToList(); var series = item.Type == "Series"; var season = SeasonShown();
        var complete = copies.Count(x => x.Complete); var size = OfflineCopies.SizeText(copies.Sum(x => x.TotalSize));
        if (copies.Count == 0)
        {
            if (!series) { var keep = L("Garder ce film sur ce PC, pour le regarder sans connexion", "Keep this movie on this PC, to watch it offline"); return (keep, keep, false, null); }
            return (L($"Garder {SeasonName(season, true)} sur ce PC", $"Keep {SeasonName(season, false)} on this PC"), L($"{Episodes(targets.Count)}, à regarder sans connexion", $"{Episodes(targets.Count)}, to watch offline"), false, null);
        }
        if (complete == targets.Count)
            return (series ? L($"Sur ce PC · {size}", $"On this PC · {size}") : L("Sur ce PC", "On this PC"),
                series ? L("Pour la retirer de ce PC", "To remove it from this PC") : L($"Sur ce PC · {size}. Clique pour le retirer", $"On this PC · {size}. Click to remove it"), true, null);
        var label = series ? $"{complete}/{targets.Count}" + (_offlineProgress is { } running && copies.Any(x => x.Item.Id == running.Id) ? " · " + CopyState(running.Id) : "") : CopyState(item.Id) ?? "";
        var coming = L($"Arrive sur ce PC · {label}", $"Coming to this PC · {label}");
        return (coming, series ? L("Pour l’arrêter", "To stop it") : L($"Arrive sur ce PC · {label}. Clique pour l’arrêter", $"Coming to this PC · {label}. Click to stop it"), false, targets.Sum(CopyDone) / targets.Count);
    }
    /// <summary>How much of a title is on this PC, from 0 to 1: kept whole, or as far as its copy came.</summary>
    private double CopyDone(MediaItem item) => CopyOf(item.Id) is not { } copy ? 0 : copy.Complete ? 1
        : _offlineProgress is { } running && running.Id == item.Id && running.Total > 0 ? Math.Min(.99, running.Done / (double)running.Total) : 0;
    private static string Episodes(int count) => count == 1 ? L("1 épisode", "1 episode") : L($"{count} épisodes", $"{count} episodes");
    private int SeasonShown() => ((SeasonSelector.SelectedItem as ComboBoxItem)?.Tag as EpisodePage)?.Season ?? 1;
    /// <summary>What the button acts on: the film, or every episode of the season shown (not only a slice of a long one).</summary>
    private List<MediaItem> OfflineTargets()
    {
        if (_detail is not { } item) return [];
        if (item.Type == "Series") { var season = SeasonShown(); return _episodes.Where(x => (x.ParentIndexNumber ?? 1) == season && CanKeep(x)).ToList(); }
        return CanKeep(item) ? [item] : [];
    }
    private void Offline_Click(object sender, RoutedEventArgs e) => _ = ActOffline();
    private Task ActOffline()
    {
        var targets = OfflineTargets(); if (targets.Count == 0) return Task.CompletedTask;
        var copies = targets.Select(x => CopyOf(x.Id)).OfType<OfflineCopy>().ToList();
        if (copies.Count == 0) return KeepOfflineAsync(targets);
        var menu = new ContextMenu { PlacementTarget = SeriesPage ? FilesButton : OfflineButton, Placement = PlacementMode.Bottom };
        var missing = targets.Count - copies.Count;
        if (missing > 0) menu.Items.Add(MenuAction(L($"Garder {(missing == 1 ? "l’épisode qui manque" : $"les {missing} épisodes qui manquent")}", $"Keep {(missing == 1 ? "the missing episode" : $"the {missing} missing episodes")}"), "download", () => KeepOfflineAsync(targets)));
        var paused = copies.Where(x => !x.Complete && CopyState(x.Item.Id) == Paused).ToList();
        if (paused.Count > 0) menu.Items.Add(MenuAction(L("Reprendre", "Resume"), "download", () => { ResumeOffline(paused); return Task.CompletedTask; }));
        var whole = _detail?.Type == "Series" ? L("la saison", "the season") : L("le film", "the movie");
        menu.Items.Add(MenuAction(copies.All(x => x.Complete) ? L($"Retirer {whole} de ce PC · {OfflineCopies.SizeText(copies.Sum(x => x.TotalSize))}", $"Remove {whole} from this PC · {OfflineCopies.SizeText(copies.Sum(x => x.TotalSize))}") : L("Arrêter et retirer de ce PC", "Stop and remove from this PC"), "close", () => ForgetOfflineAsync(copies)));
        menu.IsOpen = true; return Task.CompletedTask;
    }
    private void ResumeOffline(IEnumerable<OfflineCopy> copies)
    {
        foreach (var copy in copies) if (!_offlinePending.Contains(copy.Item.Id)) _offlinePending.Enqueue(copy.Item.Id);
        OfflineChanged(); PumpOffline();
    }
    /// <summary>The entry of a card's or an episode's menu: keep it, resume it, or remove it.</summary>
    private MenuItem? OfflineMenuItem(MediaItem item)
    {
        if (_demo || !CanKeep(item)) return null;
        if (CopyOf(item.Id) is not { } copy) return MenuAction(L("Garder sur ce PC", "Keep on this PC"), "download", () => KeepOfflineAsync([item]));
        if (!copy.Complete && CopyState(item.Id) == Paused) return MenuAction(L("Reprendre l’arrivée sur ce PC", "Resume copying to this PC"), "download", () => { ResumeOffline([copy]); return Task.CompletedTask; });
        return MenuAction(copy.Complete ? L($"Retirer de ce PC · {OfflineCopies.SizeText(copy.TotalSize)}", $"Remove from this PC · {OfflineCopies.SizeText(copy.TotalSize)}") : L("Arrêter et retirer de ce PC", "Stop and remove from this PC"), "close", () => ForgetOfflineAsync([copy]));
    }
    /// <summary>A line under an episode's length on the title page, kept to update as it progresses.</summary>
    private TextBlock EpisodeCopyLabel(MediaItem episode)
    {
        var label = new TextBlock { Text = CopyState(episode.Id) ?? "", FontSize = 11, Foreground = Palette.Get("TextBody"), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        _episodeCopyLabels[episode.Id] = label;
        return label;
    }

    private void ShowOfflineSettings()
    {
        var kept = _offline.Where(x => x.Complete).ToList();
        OfflineFolderLine.About = OfflineFolder;
        OfflineFold.State = kept.Count == 0 ? L("Aucun", "None") : $"{Lang.Count(kept.Count, "titre", "titres", "title", "titles")} · {OfflineCopies.SizeText(kept.Sum(x => x.TotalSize))}";
        OfflineClearLine.Visibility = _offline.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void OfflineFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L("Dossier des titres gardés sur ce PC", "Folder for titles kept on this PC") };
        if (Directory.Exists(OfflineFolder)) dialog.InitialDirectory = OfflineFolder;
        if (dialog.ShowDialog(this) != true) return;
        _settings.OfflineFolder = string.Equals(dialog.FolderName, DefaultOfflineFolder, StringComparison.OrdinalIgnoreCase) ? "" : dialog.FolderName;
        RememberOfflineFolder(OfflineFolder); TrySaveSettings(); ShowOfflineSettings();
    }
    private void OfflineClear_Click(object sender, RoutedEventArgs e)
    {
        if (_offline.Count == 0) return;
        var all = _offline.ToList();
        SetNotice(L($"Retirer de ce PC les {all.Count} titre{(all.Count > 1 ? "s" : "")} gardé{(all.Count > 1 ? "s" : "")} ({OfflineCopies.SizeText(all.Sum(x => x.BytesOnDisk))}) ? Ils restent sur Jellyfin.", $"Remove {(all.Count == 1 ? "the title" : $"the {all.Count} titles")} kept on this PC ({OfflineCopies.SizeText(all.Sum(x => x.BytesOnDisk))})? {(all.Count == 1 ? "It stays" : "They stay")} on Jellyfin."), L("Retirer", "Remove"), () => _ = ForgetOfflineAsync(all), sticky: true);
    }
}
