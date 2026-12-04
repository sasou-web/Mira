using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// A drive of the libraries that stopped answering, on Jellyfin's PC (maquette 7 C, ogsas, 2026-12-04): the rescue catalog
/// (<see cref="RescueCatalog"/>) says what it held. After ten minutes without it, a guide in two questions, only when the
/// window is in sight and nothing plays: unplugged or gone for good? Then where the titles come back (a drive with room,
/// in which order), and one button: the same folders made on that drive and added to Jellyfin's libraries, TorLink's
/// folders moved there, and the titles listed as « To bring back » on the Downloads page, each with « Find », until the
/// catalog shows them back.
/// </summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _drivesTimer = new() { Interval = TimeSpan.FromMinutes(2) };
    private readonly Dictionary<string, DateTimeOffset> _driveMissingSince = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan DriveGoneAfter = TimeSpan.FromMinutes(10);
    /// <summary>The titles being brought back (<see cref="RescueListPath"/>), once read; null when none.</summary>
    private RescueList? _rescueList;
    private bool _rescueListRead, _rescueAsking, _rescueShowAll;
    private string RescueListPath => Path.Combine(_profile.DirectoryPath, "mira-rescue.json");

    private void StartDriveWatch()
    {
        _drivesTimer.Tick += async (_, _) => { await ReadDiskHealthAsync(); await WatchDrivesAsync(); };
        _drivesTimer.Start();
    }

    /// <summary>
    /// A drive answers when Windows still mounts a volume at its root: a dead drive's letter is gone, and the folder a dead
    /// drive was mounted in falls back to the system drive. Read from the volume's mount, not its files: a drive asleep
    /// stays asleep. A network share: its folder.
    /// </summary>
    private static bool DriveAnswers(string root)
    {
        try
        {
            if (root.StartsWith(@"\\", StringComparison.Ordinal)) return Directory.Exists(root);
            return Volumes.Of(root) is { } volume && Volumes.Same(volume, root) && Volumes.Id(root) is { } id && id.StartsWith(@"\\?\Volume", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>A folder's drive for the catalog: its root (a drive mounted in a folder: that folder), the name the Explorer gives it, its size.</summary>
    private static RescueDrive? CatalogVolume(string folder)
    {
        if (Volumes.Of(folder) is not { Length: > 0 } root) return null;
        var (label, size) = Volumes.Describe(root);
        return new(root, label, size ?? 0);
    }

    private RescueList? ReadRescueList()
    {
        if (_rescueListRead) return _rescueList;
        _rescueListRead = true;
        try { _rescueList = File.Exists(RescueListPath) ? RescueCatalog.ReadList(File.ReadAllText(RescueListPath)) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _rescueList = null; }
        return _rescueList;
    }

    private void SaveRescueList(RescueList? list)
    {
        _rescueList = list; _rescueListRead = true;
        try
        {
            if (list is null || list.Titles.Count == 0) { File.Delete(RescueListPath); _rescueList = null; }
            else { File.WriteAllText(RescueListPath + ".tmp", RescueCatalog.WriteList(list)); File.Move(RescueListPath + ".tmp", RescueListPath, overwrite: true); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (_serverScreen && _serverLocal) RenderRescue();
    }

    /// <summary>Drives that held catalogued titles and no longer answer, apart from the one being brought back.</summary>
    private static List<(string Drive, List<RescueTitle> Titles, long Size)> LostDrives(RescueCatalogFile catalog, RescueList? rescue) =>
        RescueCatalog.Lost(catalog, root => DriveAnswers(root) || rescue is not null && string.Equals(root, rescue.Drive, StringComparison.OrdinalIgnoreCase));

    private async Task WatchDrivesAsync()
    {
        if (_demo || _rescueCatalog is not { } catalog || OwnClient is not { } client || catalog.Server != client.Connection.Server) return;
        var rescue = ReadRescueList();
        var lost = await Task.Run(() => LostDrives(catalog, rescue));
        var now = DateTimeOffset.Now;
        // A drive back: forgotten, and asked again if it stops once more.
        foreach (var root in _driveMissingSince.Keys.Where(x => !lost.Any(l => string.Equals(l.Drive, x, StringComparison.OrdinalIgnoreCase))).ToList()) _driveMissingSince.Remove(root);
        if (_settings.RescueUnplugged.RemoveAll(x => !lost.Any(l => string.Equals(l.Drive, x, StringComparison.OrdinalIgnoreCase))) > 0) TrySaveSettings();
        foreach (var (root, _, _) in lost) _driveMissingSince.TryAdd(root, now);
        // While titles come back, the catalog follows them more often than once a day.
        if (rescue is not null && now - _settings.RescueCatalogSavedAt > TimeSpan.FromMinutes(30)) _ = KeepRescueCatalogAsync(client, _connectionLifetime.Token, force: true);
        if (_rescueAsking || _settings.RescueAskLater > now) return;
        var due = lost.FirstOrDefault(x => now - _driveMissingSince[x.Drive] >= DriveGoneAfter && !_settings.RescueUnplugged.Contains(x.Drive, StringComparer.OrdinalIgnoreCase));
        if (due.Drive is null) return;
        // Asked only in sight, nothing playing, no other card: a guide nobody sees would wait for the next tick.
        if (!IsVisible || WindowState == WindowState.Minimized || _playing || _loaded || _confirm is not null || _card is not null) return;
        if (rescue is not null) return; // One drive brought back at a time; another dead drive waits its turn.
        await AskAboutDriveAsync(client, catalog, due.Drive, due.Titles, due.Size);
    }

    /// <summary>The guide: step 1, unplugged or gone; step 2, where and in which order, then the one button.</summary>
    private async Task AskAboutDriveAsync(JellyfinClient client, RescueCatalogFile catalog, string root, List<RescueTitle> titles, long size)
    {
        _rescueAsking = true;
        try
        {
            var name = catalog.DriveName(root);
            var held = RescueText.Held(titles, size);
            var first = await CardAsync(L($"{name} ne répond plus", $"{name} isn’t answering"),
                L($"Il contenait {held}. Mira en garde la liste : s’il est perdu, elle t’aide à les faire revenir.", $"It held {held}. Mira keeps their list: if it’s gone, Mira helps you bring them back."),
                null, [(L("Me redemander plus tard", "Ask me later"), "Quiet", 0), (L("Il est juste débranché", "It’s only unplugged"), "Quiet", 1), (L("Il est perdu", "It’s gone for good"), "Primary", 2)],
                step: L("Étape 1 sur 2", "Step 1 of 2"), progress: 0.5);
            if (first is 0 or -1) { _settings.RescueAskLater = DateTimeOffset.Now.AddDays(1); TrySaveSettings(); return; }
            if (first == 1) { _settings.RescueUnplugged.Add(root); TrySaveSettings(); return; }
            await ChooseRescueAsync(client, catalog, root, titles);
        }
        finally { _rescueAsking = false; }
    }

    private async Task ChooseRescueAsync(JellyfinClient client, RescueCatalogFile catalog, string root, List<RescueTitle> titles)
    {
        var drives = await Task.Run(() => DriveInfo.GetDrives().Where(x =>
        {
            try { return x.IsReady && x.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Network && !string.Equals(x.RootDirectory.FullName, root, StringComparison.OrdinalIgnoreCase); }
            catch (IOException) { return false; }
        }).Select(x => (Root: x.RootDirectory.FullName, Label: x.VolumeLabel, Free: x.AvailableFreeSpace)).OrderByDescending(x => x.Free).ToList());
        var body = new StackPanel();
        var status = FamilyNote("");
        if (drives.Count == 0)
        {
            await CardAsync(L("Aucun autre disque", "No other drive"), L("Branche le disque où les remettre, puis rouvre Mira : elle te le redemandera.", "Plug in the drive to put them on, then open Mira again: it will ask you again."),
                null, [(L("OK", "OK"), "Primary", 0)], step: L("Étape 2 sur 2", "Step 2 of 2"), progress: 1);
            return;
        }
        body.Children.Add(new TextBlock { Text = L("SUR QUEL DISQUE", "ON WHICH DRIVE"), Style = (Style)FindResource("ServerCaption"), Margin = new Thickness(0, 0, 0, 10) });
        var choices = new List<(RadioButton Choice, string Root, long Free)>();
        foreach (var (driveRoot, label, free) in drives.Take(5))
        {
            var letter = driveRoot.TrimEnd('\\');
            var choice = SecurityChoice(label.Length > 0 ? $"{label} ({letter})" : letter, L($"{OfflineCopies.SizeText(free)} libres", $"{OfflineCopies.SizeText(free)} free"), null);
            choice.GroupName = "rescue-drive";
            choices.Add((choice, driveRoot, free)); body.Children.Add(choice);
        }
        choices[0].Choice.IsChecked = true;
        body.Children.Add(new TextBlock { Text = L("DANS QUEL ORDRE", "IN WHICH ORDER"), Style = (Style)FindResource("ServerCaption"), Margin = new Thickness(0, 6, 0, 8) });
        var order = new ComboBox { Width = 280, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (value, label) in new[] { (RescueCatalog.Order.Unwatched, L("Pas encore vus d’abord", "Not watched yet first")), (RescueCatalog.Order.Favorites, L("Favoris d’abord", "Favorites first")), (RescueCatalog.Order.Name, L("De A à Z", "A to Z")) })
            order.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        order.SelectedIndex = 0;
        AutomationProperties.SetName(order, L("Ordre", "Order"));
        body.Children.Add(order);
        var fits = FamilyNote("", margin: new Thickness(0, 12, 0, 0));
        body.Children.Add(fits); body.Children.Add(status);
        (string Root, long Free) Chosen() { var picked = choices.First(x => x.Choice.IsChecked == true); return (picked.Root, picked.Free); }
        RescueCatalog.Order Ordered() => order.SelectedItem is ComboBoxItem { Tag: RescueCatalog.Order value } ? value : RescueCatalog.Order.Unwatched;
        void Describe()
        {
            var sorted = RescueCatalog.Sorted(titles, Ordered());
            var fitting = RescueCatalog.Fitting(sorted, Chosen().Free);
            FamilySay(fits, RescueText.Fits(fitting, sorted.Count), fitting < sorted.Count);
        }
        foreach (var (choice, _, _) in choices) choice.Checked += (_, _) => Describe();
        order.SelectionChanged += (_, _) => Describe();
        Describe();
        await CardAsync(L("Où les faire revenir ?", "Where should they come back?"),
            L("Mira crée les mêmes dossiers sur ce disque et les ajoute à tes bibliothèques Jellyfin, puis liste les titres dans Téléchargements, chacun avec « Chercher ».",
              "Mira makes the same folders on this drive and adds them to your Jellyfin libraries, then lists the titles in Downloads, each with “Find”."),
            body, [(L("Annuler", "Cancel"), "Quiet", 0), (L("Les faire revenir", "Bring them back"), "Primary", 1)], async pressed =>
            {
                if (pressed != 1) return true;
                var (destination, _) = Chosen();
                try
                {
                    await MoveLibrariesAsync(client, root, destination);
                    SaveRescueList(new RescueList
                    {
                        Drive = root, Label = catalog.DriveName(root), Started = DateTimeOffset.Now, Destination = destination, Order = Ordered(),
                        Total = titles.Count, Titles = RescueCatalog.Sorted(titles, Ordered()),
                    });
                    return true;
                }
                catch (Exception ex) when (IsExpected(ex) || ex is IOException or UnauthorizedAccessException) { FamilySay(status, Friendly(ex), true); return false; }
            }, step: L("Étape 2 sur 2", "Step 2 of 2"), progress: 1, width: 560);
        if (_rescueList is not null) await ShowTorLinkAsync();
    }

    /// <summary>
    /// Each library folder that was on <paramref name="dead"/> made again on <paramref name="destination"/> under the same
    /// path and added to its library (the dead folder stays: its titles keep their watched state until Jellyfin's next
    /// scan); TorLink's own folders that pointed there follow.
    /// </summary>
    private async Task MoveLibrariesAsync(JellyfinClient client, string dead, string destination)
    {
        var ct = _connectionLifetime.Token;
        foreach (var library in await client.VirtualFoldersAsync(ct) ?? [])
            foreach (var location in library.Locations.ToList())
            {
                var moved = RescueCatalog.Moved(location, dead, destination);
                if (moved == location || library.Locations.Contains(moved, StringComparer.OrdinalIgnoreCase)) continue;
                await Task.Run(() => Directory.CreateDirectory(moved), ct);
                await client.AddLibraryFolderAsync(library.Name, moved, ct);
            }
        string Follow(string folder) => folder.Length > 0 ? RescueCatalog.Moved(folder, dead, destination) : folder;
        _settings.TorLinkMoviesFolder = Follow(_settings.TorLinkMoviesFolder);
        _settings.TorLinkSeriesFolder = Follow(_settings.TorLinkSeriesFolder);
        _settings.TorLinkAnimeFolder = Follow(_settings.TorLinkAnimeFolder);
        TrySaveSettings();
        await RefreshTorLinkLibrariesAsync();
    }

    /// <summary>« To bring back » above TorLink's queue on Jellyfin's PC: what is still missing, by film or season, each with « Find ».</summary>
    private void RenderRescue()
    {
        RescueRows.Children.Clear();
        if (!_serverLocal || ReadRescueList() is not { } list || list.Titles.Count == 0) { RescueSection.Visibility = Visibility.Collapsed; return; }
        RescueSection.Visibility = Visibility.Visible;
        RescueHeading.Text = L("À faire revenir", "To bring back");
        RescueSummary.Text = RescueText.Progress(list);
        var rows = RescueCatalog.Rows(list.Titles);
        foreach (var row in _rescueShowAll ? rows : rows.Take(8))
        {
            var line = new DockPanel { Margin = new Thickness(12, 8, 8, 8) };
            var find = new Button { Content = L("Chercher", "Find"), Style = (Style)FindResource("Quiet"), Padding = new Thickness(14, 6, 14, 6), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            AutomationProperties.SetName(find, L($"Chercher {row.Name}", $"Find {row.Name}"));
            var query = row.Query;
            find.Click += async (_, _) => { ServerQueryBox.Text = query; await SearchServerAsync(); };
            DockPanel.SetDock(find, Dock.Right); line.Children.Add(find);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = row.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (row.Detail.Length > 0) words.Children.Add(new TextBlock { Text = row.Detail, FontSize = 12, Foreground = Palette.Get("Muted"), Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            line.Children.Add(words);
            RescueRows.Children.Add(line);
        }
        RescueMore.Visibility = rows.Count > 8 ? Visibility.Visible : Visibility.Collapsed;
        RescueMore.Content = _rescueShowAll ? L("Moins", "Fewer") : L($"Tout voir ({rows.Count})", $"View all ({rows.Count})");
    }

    private void RescueMore_Click(object sender, RoutedEventArgs e) { _rescueShowAll = !_rescueShowAll; RenderRescue(); }

    private async void RescueForget_Click(object sender, RoutedEventArgs e)
    {
        if (_rescueList is not { } list) return;
        if (!await ConfirmAsync(L("Oublier cette liste ?", "Forget this list?"),
            L($"Les {list.Titles.Count} titres encore à faire revenir de {list.Label} ne seront plus listés. Rien n’est supprimé.", $"The {list.Titles.Count} titles still to bring back from {list.Label} won’t be listed anymore. Nothing is deleted."),
            L("Oublier", "Forget"), L("Garder", "Keep"))) return;
        SaveRescueList(null);
    }
}

/// <summary>The words of the rescue guide and of « To bring back ».</summary>
internal static class RescueText
{
    /// <summary>« 132 films et 82 épisodes (4,1 To) ».</summary>
    public static string Held(IReadOnlyCollection<RescueTitle> titles, long size)
    {
        int movies = titles.Count(x => x.Kind == "movie"), episodes = titles.Count - movies;
        var parts = new[] { movies > 0 ? Count(movies, "film", "films", "movie", "movies") : null, episodes > 0 ? Count(episodes, "épisode", "épisodes", "episode", "episodes") : null }.OfType<string>();
        return string.Join(L(" et ", " and "), parts) + (size > 0 ? $" ({OfflineCopies.SizeText(size)})" : "");
    }

    public static string Fits(int fitting, int total) => fitting >= total
        ? L($"Les {total} titres tiennent sur ce disque.", $"All {total} titles fit on this drive.")
        : L($"{fitting} titres sur {total} tiennent sur ce disque, dans cet ordre ; les {total - fitting} autres attendront que tu fasses de la place.",
            $"{fitting} of {total} titles fit on this drive, in this order; the other {total - fitting} will wait until you make room.");

    /// <summary>« 38 sur 214 revenus · de WD Elements (E:) ».</summary>
    public static string Progress(RescueList list)
    {
        var back = Math.Max(0, list.Total - list.Titles.Count);
        return L($"{back} sur {list.Total} revenus · de {list.Label}", $"{back} of {list.Total} back · from {list.Label}");
    }
}
