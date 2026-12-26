using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Mira.Core;
using Mira.Desktop.Services;

namespace Mira.Desktop;

/// <summary>
/// Jellyfin on this PC, for an administrator (« Jellyfin sur ce PC » in Réglages → Jellyfin): its backup
/// (<see cref="JellyfinBackups"/>), copied to a folder of the person's and recalled after 30 days, and its update
/// (<see cref="JellyfinReleases"/>): a backup first, then its installer, checked by Mira and again by the elevated script
/// that runs it, with one consent from Windows, never while anyone watches. Looked at three minutes after the start,
/// then every six hours; winget's catalogue on GitHub is read once a day at most.
/// </summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _jellyfinCareTimer = new() { Interval = TimeSpan.FromMinutes(3) };
    private bool _jellyfinBusy;
    /// <summary>While Mira updates Jellyfin, which stops answering for a minute: not said as a Jellyfin stopped (<see cref="SayUnansweredAsync"/>).</summary>
    private bool _updatingJellyfin;
    /// <summary>What the row shows: Jellyfin's version, whether it backs itself up (10.11 and later), its newest backup, and whether Mira may update it.</summary>
    private string? _jellyfinVersion;
    private bool _jellyfinBacksUp, _jellyfinUpdatable;
    private JellyfinBackup? _newestBackup;
    private Task _jellyfinHereShowing = Task.CompletedTask;

    private void StartJellyfinCare()
    {
        _jellyfinCareTimer.Tick += async (_, _) => { _jellyfinCareTimer.Interval = TimeSpan.FromHours(6); await CareForJellyfinAsync(); };
        _jellyfinCareTimer.Start();
        StartDriveWatch();
        StartFileChecks();
    }

    /// <summary>
    /// The timeline's previews, once per server, the light way (key frames only, idle priority): made by Jellyfin's
    /// nightly task and after each scan, never started now. Previews someone turned on in Jellyfin are left as they are.
    /// </summary>
    private async Task MakePreviewsAsync(JellyfinClient client, CancellationToken ct)
    {
        if (_settings.TrickplayAutoFor == client.Connection.Server || await client.TrickplayEnabledAsync(ct) is not { } previews) return;
        if (previews || await client.EnableTrickplayAsync(now: false, ct)) { _settings.TrickplayAutoFor = client.Connection.Server; TrySaveSettings(); }
    }

    /// <summary>
    /// Each title's NFO and images beside its files (<see cref="MetadataBeside"/>), once per server: Jellyfin's service
    /// allowed to create files in the film and series folders (never to change a video), the libraries set, then, while
    /// nobody watches, what Jellyfin kept in its own data written there, a part at each look until nothing is left.
    /// Turned off in Jellyfin afterwards, it stays off.
    /// </summary>
    private async Task KeepMetadataBesideAsync(JellyfinClient client, CancellationToken ct)
    {
        if (_keepingMetadata) return;
        _keepingMetadata = true;
        try { await KeepMetadataBesideNowAsync(client, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { }
        finally { _keepingMetadata = false; }
    }
    private bool _keepingMetadata;

    /// <summary>The rescue catalog as last written or read (<see cref="RescueCatalog"/>); null before.</summary>
    private RescueCatalogFile? _rescueCatalog;
    private bool _keepingCatalog;
    private string RescueCatalogPath => Path.Combine(_profile.DirectoryPath, RescueCatalog.FileName);

    /// <summary>
    /// The rescue catalog written again once a day (<see cref="RescueCatalog.Every"/>), on Jellyfin's PC, for an
    /// administrator: in Mira's data, and beside the copies of Jellyfin's backups when the person chose a folder for
    /// them (another drive, a USB key). Read back otherwise, for the Backup row.
    /// </summary>
    /// <param name="force">While titles come back (<see cref="WatchDrivesAsync"/>): written again before its day is over.</param>
    private async Task KeepRescueCatalogAsync(JellyfinClient client, CancellationToken ct, bool force = false)
    {
        if (_keepingCatalog) return;
        _keepingCatalog = true;
        try
        {
            var server = client.Connection.Server;
            var now = DateTimeOffset.Now;
            var path = RescueCatalogPath;
            if (File.Exists(path)) _rescueCatalog ??= await Task.Run(() => RescueCatalog.Read(File.ReadAllText(path)), ct);
            if (!force && _settings.RescueCatalogFor == server && now - _settings.RescueCatalogSavedAt < RescueCatalog.Every && _rescueCatalog is not null) return;
            var rescue = ReadRescueList();
            var (titles, series) = await client.CatalogItemsAsync(ct);
            var imports = _torlink?.Importer.Entries ?? [];
            var before = _rescueCatalog is { } previous && previous.Server == server ? previous : new RescueCatalogFile();
            // A drive that stopped answering: what the catalog knew of it stays, the others go on (it stood still for as long
            // as one drive was away). Asked after the answer of Jellyfin: one that stops meanwhile is not taken for emptied.
            var catalog = await Task.Run(() => RescueCatalog.Kept(before, RescueCatalog.Build(server, now, titles, series, imports, CatalogVolume),
                RescueWatch.Lost(before, rescue, _settings, DriveAnswers).Select(x => x.Drive), _settings.RescueGone.ToList()), ct);
            var text = RescueCatalog.Write(catalog);
            await Task.Run(() => WholeFile.Write(path, text), ct);
            // Beside the backups' copies: where the person keeps what must outlive this PC's drives.
            if (_settings.JellyfinBackupFolder is { Length: > 0 } copies)
            {
                try { await Task.Run(() => { if (Directory.Exists(copies)) File.WriteAllText(Path.Combine(copies, RescueCatalog.FileName), text); }, ct); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            _rescueCatalog = catalog;
            if (rescue is not null)
            {
                var remaining = await Task.Run(() => RescueCatalog.Remaining(rescue, catalog, DriveAnswers), ct);
                if (remaining.Count != rescue.Titles.Count) SaveRescueList(rescue with { Titles = remaining });
            }
            _settings.RescueCatalogFor = server; _settings.RescueCatalogSavedAt = now; TrySaveSettings();
            if (JellyfinHereRow.Visibility == Visibility.Visible && !_jellyfinBusy) DescribeJellyfinHere();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex) || ex is IOException or UnauthorizedAccessException) { }
        finally { _keepingCatalog = false; }
    }
    private async Task KeepMetadataBesideNowAsync(JellyfinClient client, CancellationToken ct)
    {
        var server = client.Connection.Server;
        if (_settings.MetadataBesideDoneFor == server || await client.MetadataLibrariesAsync(ct) is not { Count: > 0 } libraries) return;
        var folders = libraries.SelectMany(x => x.Locations).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // A folder added since: its service may write there too.
        await Task.Run(() => folders.ForEach(x => JellyfinServiceAccess.AllowWriting(x)), ct);
        if (_settings.MetadataBesideFor != server)
        {
            if (!await client.KeepMetadataBesideAsync(ct)) return;
            _settings.MetadataBesideFor = server; TrySaveSettings();
        }
        if ((await client.ViewersAsync(ct)).Count > 0) return;
        var now = DateTimeOffset.Now;
        // Jellyfin asks TMDb for what is missing: once a week at most, for the titles that still have no NFO.
        var ask = !(now - _settings.MetadataBesideAskedAt < TimeSpan.FromDays(7));
        // Off the window's thread: thousands of files looked at on a library's disk (it touches no control).
        var pass = await Task.Run(() => MetadataBeside.CatchUpAsync(client, ask, ct), ct);
        if (pass.Refreshed > 0) _settings.MetadataBesideAskedAt = now;
        if (pass.Done) _settings.MetadataBesideDoneFor = server;
        if (pass.Refreshed > 0 || pass.Done) TrySaveSettings();
    }

    /// <summary>
    /// Once a backup is due (<see cref="JellyfinBackups.Reminds"/>), Jellyfin backed up by Mira itself while nobody
    /// watches (looked at again every 6 hours otherwise), its own folder then kept to its newest archives; the reminder
    /// only when that failed. Else the notice of a newer Jellyfin, once per version; never over another notice on
    /// screen: the next look says it.
    /// </summary>
    private async Task CareForJellyfinAsync()
    {
        if (_jellyfinBusy || _demo || OwnClient is not { } client) return;
        var ct = _connectionLifetime.Token;
        try
        {
            if (!await JellyfinOnThisPcAsync(client) || await client.IsAdministratorAsync(ct) != true) return;
            await MakePreviewsAsync(client, ct);
            if (_settings.ScansLightFor != client.Connection.Server && await client.LightenScansAsync(ct)) { _settings.ScansLightFor = client.Connection.Server; TrySaveSettings(); }
            // Alongside the rest: the first pass may take minutes on a large library.
            _ = KeepMetadataBesideAsync(client, ct);
            _ = KeepRescueCatalogAsync(client, ct);
            // Servers where « Épisodes manquants et sorties » was turned on before 0.9.13 had TheTVDB's names cut off.
            if (_settings.TvdbTitlesFor != client.Connection.Server && await client.TvdbStateAsync(ct) == TvdbExtension.State.Active && await client.UseTvdbForSeriesAsync(ct))
            { _settings.TvdbTitlesFor = client.Connection.Server; TrySaveSettings(); }
            var now = DateTimeOffset.Now;
            if (await client.BackupsAsync(ct) is { } backups && ReferenceEquals(client, _client))
            {
                _newestBackup = backups.FirstOrDefault();
                if (_settings.JellyfinBackupWatchedSince is null) { _settings.JellyfinBackupWatchedSince = now; TrySaveSettings(); }
                if (JellyfinBackups.Reminds(_newestBackup?.Created, _settings.JellyfinBackupWatchedSince.Value, _settings.JellyfinBackupRemindedAt, now))
                {
                    if (NoticeShown || _jellyfinBusy || (await client.ViewersAsync(ct)).Count > 0) return;
                    _settings.JellyfinBackupRemindedAt = now; TrySaveSettings();
                    SetJellyfinBusy(true);
                    JellyfinBackup? made;
                    try { made = await BackUpJellyfinAsync(client, ct); }
                    finally { SetJellyfinBusy(false); }
                    // Said as it goes (« Sauvegarde de Jellyfin… », then where it is, or why not: tried again a week later).
                    if (made is not null && Path.GetDirectoryName(made.Path) is { Length: > 0 } own) await Task.Run(() => JellyfinBackups.Prune(own));
                    return;
                }
            }
            if (await CheckJellyfinReleaseAsync(client, ct) is { } release && release != _settings.JellyfinReleaseSaid && !NoticeShown && RemindersFree && ReferenceEquals(client, _client))
            {
                _settings.JellyfinReleaseSaid = release; TrySaveSettings();
                SetReminder(L($"Jellyfin {release} est disponible pour ce PC.", $"Jellyfin {release} is available for this PC."), L("Voir", "See"), OpenJellyfinHere);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { }
    }
    private bool NoticeShown => Notice.Visibility == Visibility.Visible && Notice.IsHitTestVisible && NoticeText.Text.Length > 0;

    /// <summary>
    /// The newer Jellyfin to offer (« 12.3 »), from winget's catalogue read at most once a day; what was found last
    /// stays when GitHub does not answer. Null when Jellyfin is up to date.
    /// </summary>
    private async Task<string?> CheckJellyfinReleaseAsync(JellyfinClient client, CancellationToken ct)
    {
        if (JellyfinReleases.ParseVersion(await client.ServerVersionAsync(ct)) is not { } installed) return null;
        // Réglages → Confidentialité: off, GitHub is never asked, and what an earlier look found is no longer offered.
        if (!_settings.JellyfinReleaseCheck) return null;
        if (DateTimeOffset.Now - (_settings.JellyfinReleaseCheckedAt ?? DateTimeOffset.MinValue) >= JellyfinReleases.CheckEvery)
        {
            try
            {
                _settings.JellyfinRelease = (await JellyfinReleases.FindAsync(installed, ct: ct))?.Package.Version ?? "";
                _settings.JellyfinReleaseCheckedAt = DateTimeOffset.Now; TrySaveSettings();
            }
            // Tried again at the next look.
            catch (Exception ex) when (ex is HttpRequestException or IOException or System.Text.Json.JsonException || ex is OperationCanceledException && !ct.IsCancellationRequested) { }
        }
        return JellyfinReleases.ParseVersion(_settings.JellyfinRelease) is { } offered && offered > installed ? _settings.JellyfinRelease : null;
    }

    /// <summary>« Voir » of the notice: the row, in Réglages → Jellyfin.</summary>
    private async void OpenJellyfinHere()
    {
        Settings_Click(this, new());
        SelectSettingsTab("jellyfin");
        await _jellyfinHereShowing;
        if (JellyfinHereRow.Visibility == Visibility.Visible && SettingsOverlay.Visibility == Visibility.Visible) JellyfinHereRow.BringIntoView();
    }

    /// <summary>« Jellyfin sur ce PC »: for an administrator of a Jellyfin on this PC; hidden otherwise.</summary>
    private async Task ShowJellyfinHereAsync()
    {
        if (_jellyfinBusy) return;
        JellyfinHereRow.Visibility = Visibility.Collapsed; JellyfinStatus.Text = "";
        if (_demo || OwnClient is not { } client) return;
        var ct = _connectionLifetime.Token;
        try
        {
            if (!await JellyfinOnThisPcAsync(client) || await client.IsAdministratorAsync(ct) != true) return;
            _jellyfinVersion = await client.ServerVersionAsync(ct);
            var backups = await client.BackupsAsync(ct);
            _jellyfinBacksUp = backups is not null; _newestBackup = backups?.FirstOrDefault();
            if (_rescueCatalog is null && RescueCatalogPath is var catalog && File.Exists(catalog)) _rescueCatalog = await Task.Run(() => RescueCatalog.Read(File.ReadAllText(catalog)), ct);
            // Mira updates only a Jellyfin its installer put here as a service: the installer then keeps it so.
            _jellyfinUpdatable = await Task.Run(() => JellyfinInstaller.InstalledFolder() is not null && JellyfinAutostart.ServiceState() is not (LocalJellyfin.Service.None or LocalJellyfin.Service.Unknown));
            await CheckJellyfinReleaseAsync(client, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (Exception ex) when (IsExpected(ex)) { return; }
        if (!ReferenceEquals(client, _client) || _jellyfinBusy) return;
        DescribeJellyfinHere();
        JellyfinHereRow.Visibility = Visibility.Visible;
    }

    /// <summary>The copies' folder last found on Jellyfin's own disk; null for another disk, or while it is being read.</summary>
    private string? _copiesBesideJellyfin;
    private bool _readingCopiesDisk;
    /// <summary>Said where the copy is chosen: that one copy is not enough, that it is on the same disk, what the rescue catalog holds.</summary>
    private void SayBackupWhere()
    {
        var folder = _settings.JellyfinBackupFolder; var where = new List<string>();
        if (folder.Length == 0) where.Add(L("Elle reste sur ce PC : si ce PC tombe en panne, c’est la copie qui compte.", "It stays on this PC: if this PC breaks down, the copy is the one that counts."));
        else if (folder == _copiesBesideJellyfin) where.Add(L("Ce dossier est sur le même disque que Jellyfin : si ce disque lâche, la copie part avec.", "This folder is on the same disk as Jellyfin: if that disk fails, the copy goes with it."));
        if (_rescueCatalog is { } catalog) where.Add(RescueCatalog.Summary(catalog));
        JellyfinBackupWhere.Text = string.Join(" ", where);
    }
    /// <summary>
    /// The disk of the copies' folder, off the interface thread: a network folder whose PC is off answers after many
    /// seconds, and held the whole window each time Settings opened on Jellyfin's PC.
    /// </summary>
    private async Task ReadCopiesDiskAsync()
    {
        if (_readingCopiesDisk) return;
        _readingCopiesDisk = true;
        try
        {
            string folder, backups; bool beside;
            do
            {
                (folder, backups) = (_settings.JellyfinBackupFolder, BackupsFolder);
                beside = folder.Length > 0 && await Task.Run(() => Volumes.Shared(folder, backups));
            }
            // Another folder chosen meanwhile: that one is read.
            while (folder != _settings.JellyfinBackupFolder);
            var said = beside ? folder : null;
            if (said == _copiesBesideJellyfin) return;
            _copiesBesideJellyfin = said; SayBackupWhere();
        }
        finally { _readingCopiesDisk = false; }
    }

    private void DescribeJellyfinHere()
    {
        JellyfinHereLine.Title = _jellyfinVersion is { } version ? $"Jellyfin {version}" : L("Jellyfin sur ce PC", "Jellyfin on this PC");
        var folder = _settings.JellyfinBackupFolder;
        BackupFold.About = !_jellyfinBacksUp ? L("Sa sauvegarde intégrée arrive avec Jellyfin 10.11.", "Its built-in backup comes with Jellyfin 10.11.")
            : JellyfinBackups.Summary(_newestBackup, DateTimeOffset.Now).TrimEnd('.') + (folder.Length > 0 ? L($" · copiée dans {folder}", $" · copied to {folder}") : "");
        JellyfinBackupButton.Visibility = BackupCopyLine.Visibility = BackupFolderLine.Visibility = _jellyfinBacksUp ? Visibility.Visible : Visibility.Collapsed;
        BackupByHand.Visibility = _jellyfinBacksUp ? Visibility.Collapsed : Visibility.Visible;
        BackupCopyLine.About = folder; BackupFolderLine.About = BackupsFolder;
        SayBackupWhere(); _ = ReadCopiesDiskAsync();
        JellyfinBackupFolderButton.Content = folder.Length > 0 ? L("Changer…", "Change…") : L("Choisir…", "Choose…");
        JellyfinBackupNoCopyButton.Visibility = folder.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var installed = JellyfinReleases.ParseVersion(_jellyfinVersion); var release = _settings.JellyfinRelease;
        if (installed is null || JellyfinReleases.ParseVersion(release) is not { } offered || offered <= installed)
        {
            JellyfinUpdatePanel.Visibility = JellyfinNotesButton.Visibility = Visibility.Collapsed;
            JellyfinHereLine.About = installed is not null && _settings.JellyfinReleaseCheck && _settings.JellyfinReleaseCheckedAt is not null ? L("À jour", "Up to date") : "";
            return;
        }
        var major = offered.Major > installed.Major; var updatable = _jellyfinUpdatable && _jellyfinBacksUp;
        JellyfinHereLine.About = major ? L($"Jellyfin {release} est disponible : une nouvelle version majeure.", $"Jellyfin {release} is available: a new major version.") : L($"Jellyfin {release} est disponible.", $"Jellyfin {release} is available.");
        JellyfinUpdateButton.Content = major ? L($"Passer à Jellyfin {release}", $"Move to Jellyfin {release}") : L("Mettre à jour Jellyfin", "Update Jellyfin");
        JellyfinUpdateButton.Visibility = updatable ? Visibility.Visible : Visibility.Collapsed;
        JellyfinUpdateText.Text = !_jellyfinBacksUp
            ? L("Mira ne met Jellyfin à jour qu’après l’avoir sauvegardé, ce que ce Jellyfin ne sait pas faire : télécharge cette version sur jellyfin.org, après avoir sauvegardé son dossier de données.", "Mira only updates Jellyfin after backing it up, which this Jellyfin can’t do: download this version from jellyfin.org, after backing up its data folder.")
            : !_jellyfinUpdatable
            ? L("Mira ne met à jour que le Jellyfin installé en service par son installateur. Télécharge cette version sur jellyfin.org.", "Mira only updates a Jellyfin its installer set up as a service. Download this version from jellyfin.org.")
            : (major ? L("Une version majeure peut changer ce dont l’extension Mira se sert : lis ses nouveautés avant. ", "A major version can change what Mira’s extension relies on: read what’s new first. ") : "")
                + L("Mira sauvegarde d’abord Jellyfin, puis lance son installateur officiel, vérifié par son empreinte. Windows demande ton autorisation et Jellyfin s’arrête une minute, jamais pendant que quelqu’un regarde. Ses réglages, ses comptes et tes bibliothèques restent ; revenir à l’ancienne version demande la sauvegarde.",
                    "Mira first backs Jellyfin up, then runs its official installer, checked by its fingerprint. Windows asks for your permission and Jellyfin stops for a minute, never while someone is watching. Its settings, accounts and libraries stay; going back to the old version takes the backup.");
        JellyfinUpdatePanel.Visibility = JellyfinNotesButton.Visibility = Visibility.Visible;
    }

    /// <summary>Where Jellyfin writes its backups: beside the newest one, else in its data folder.</summary>
    private string BackupsFolder => _newestBackup is { } known && Path.GetDirectoryName(known.Path) is { Length: > 0 } folder ? folder : Path.Combine(JellyfinInstaller.DataFolder(), "data", "backups");
    /// <summary>
    /// Free bytes as Jellyfin counts them before a backup (<c>StorageHelper.GetFreeSpaceOf</c>: the deepest of
    /// <see cref="DriveInfo.GetDrives"/>, drive letters only on Windows), so that its refusal is told before it: the drive
    /// letter's, even for a disk mounted in a folder of it, unlike <see cref="Volumes.FreeSpace"/>.
    /// </summary>
    private static long? FreeSpace(string folder)
    {
        try { return Path.GetPathRoot(Path.GetFullPath(folder)) is { Length: > 0 } root ? new DriveInfo(root).AvailableFreeSpace : null; }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Said in the row, and as a notice when the row is not on screen (the reminder's « Sauvegarder »). <paramref name="sticky"/>: until the next message.</summary>
    private void JellyfinSays(string text, bool sticky = false)
    {
        JellyfinStatus.Text = text;
        if (SettingsOverlay.Visibility != Visibility.Visible || JellyfinSettings.Visibility != Visibility.Visible || JellyfinHereRow.Visibility != Visibility.Visible) SetNotice(text, null, null, sticky);
    }
    private void SetJellyfinBusy(bool busy)
    {
        _jellyfinBusy = busy;
        foreach (UIElement button in new UIElement[] { JellyfinBackupButton, JellyfinBackupFolderButton, JellyfinBackupNoCopyButton, JellyfinUpdateButton }) button.IsEnabled = !busy;
    }

    private async void JellyfinBackup_Click(object sender, RoutedEventArgs e)
    {
        if (_jellyfinBusy || OwnClient is not { } client) return;
        if (!await ConfirmAsync(L("Sauvegarder Jellyfin ?", "Back up Jellyfin?"),
                L("Elle garde les comptes de Jellyfin, ta progression, tes bibliothèques, leurs images et ses réglages, pas tes vidéos. Mira en fait une quand la dernière a plus de 30 jours, et avant chaque mise à jour de Jellyfin. Pour la remettre : Tableau de bord de Jellyfin → Sauvegardes.",
                    "It keeps Jellyfin’s accounts, your progress, your libraries, their pictures and its settings, not your videos. Mira makes one when the last is over 30 days old, and before every Jellyfin update. To restore it: Jellyfin’s Dashboard → Backups."),
                L("Sauvegarder maintenant", "Back up now"), L("Annuler", "Cancel")) || _jellyfinBusy) return;
        SetJellyfinBusy(true);
        try { await BackUpJellyfinAsync(client, _connectionLifetime.Token); }
        finally { SetJellyfinBusy(false); }
    }

    /// <summary>
    /// Jellyfin's backup, then its copy into the person's folder: the backup, or null when Jellyfin made none (said).
    /// A copy that fails leaves the backup made: it is in Jellyfin's folder.
    /// </summary>
    private async Task<JellyfinBackup?> BackUpJellyfinAsync(JellyfinClient client, CancellationToken ct)
    {
        // Jellyfin refuses below 5 GiB and only says « error 500 ».
        var backups = BackupsFolder;
        if (await Task.Run(() => FreeSpace(backups)) is { } free && free < JellyfinBackups.MinimumFree)
        {
            JellyfinSays(JellyfinBackups.NoRoom(Path.GetPathRoot(backups) ?? backups, free), sticky: true);
            return null;
        }
        JellyfinSays(L("Sauvegarde de Jellyfin… Une grande bibliothèque peut prendre quelques minutes.", "Backing up Jellyfin… A big library can take a few minutes."), sticky: true);
        JellyfinBackup? backup;
        try { backup = await client.CreateBackupAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return null; }
        catch (Exception ex) when (IsExpected(ex)) { JellyfinSays(L("Jellyfin n’a pas pu se sauvegarder : ", "Jellyfin couldn’t back itself up: ") + Friendly(ex), sticky: true); return null; }
        if (backup is null) { JellyfinSays(L("Jellyfin refuse de se sauvegarder : il y faut un compte administrateur et Jellyfin 10.11 ou plus.", "Jellyfin refuses to back itself up: that takes an administrator account and Jellyfin 10.11 or later."), sticky: true); return null; }
        if (!ReferenceEquals(client, _client)) return backup;
        _newestBackup = backup; _jellyfinBacksUp = true;
        var folder = _settings.JellyfinBackupFolder;
        var said = folder.Length == 0 ? (L($"Jellyfin est sauvegardé dans son dossier ({Path.GetDirectoryName(backup.Path)}).", $"Jellyfin is backed up in its folder ({Path.GetDirectoryName(backup.Path)})."), false)
            : await CopyBackupAsync(backup, folder);
        DescribeJellyfinHere();
        JellyfinSays(said.Item1, said.Item2);
        return backup;
    }
    /// <summary>The newest backup copied into <paramref name="folder"/>: what to say, and whether it failed.</summary>
    private async Task<(string, bool)> CopyBackupAsync(JellyfinBackup backup, string folder)
    {
        JellyfinSays(L($"Copie de la sauvegarde dans {folder}…", $"Copying the backup to {folder}…"), sticky: true);
        try
        {
            await Task.Run(() => JellyfinBackups.Copy(backup.Path, folder));
            return (L($"Jellyfin est sauvegardé, et copié dans {folder}.", $"Jellyfin is backed up, and copied to {folder}."), false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var why = ex is UnauthorizedAccessException ? L("Windows en refuse l’accès.", "Windows denies access.")
                : ex.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) ? L("plus assez de place.", "not enough space.")
                : FromMira(ex) ? ex.Message : L("la copie a échoué.", "the copy failed.");
            return (L($"Jellyfin est sauvegardé dans son dossier ({Path.GetDirectoryName(backup.Path)}), mais pas copié dans {folder} : {why}", $"Jellyfin is backed up in its folder ({Path.GetDirectoryName(backup.Path)}), but not copied to {folder}: {why}"), true);
        }
    }

    /// <summary>« Change… » pressed, the folder known so far still answering: a second press opens no second window.</summary>
    private bool _choosingCopies;
    /// <summary>A folder of the person's for the copies; the newest backup is copied there at once.</summary>
    private async void JellyfinBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_jellyfinBusy || _choosingCopies) return;
        var dialog = new OpenFolderDialog { Title = L("Dossier des copies de la sauvegarde de Jellyfin (clé USB, autre disque)", "Folder for copies of Jellyfin’s backup (USB key, another disk)") };
        _choosingCopies = true;
        try { if (await FolderAnswersAsync(_settings.JellyfinBackupFolder)) dialog.InitialDirectory = _settings.JellyfinBackupFolder; }
        finally { _choosingCopies = false; }
        // Mira closed, or something started on Jellyfin, while the folder answered.
        if (_closing || _jellyfinBusy || dialog.ShowDialog(this) != true) return;
        _settings.JellyfinBackupFolder = dialog.FolderName; TrySaveSettings();
        DescribeJellyfinHere();
        if (_newestBackup is not { } newest) { JellyfinSays(L($"Les prochaines sauvegardes seront copiées dans {dialog.FolderName}.", $"The next backups will be copied to {dialog.FolderName}.")); return; }
        SetJellyfinBusy(true);
        try { var (text, failed) = await CopyBackupAsync(newest, dialog.FolderName); JellyfinSays(text, failed); }
        finally { SetJellyfinBusy(false); }
    }
    private void JellyfinBackupNoCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_jellyfinBusy) return;
        _settings.JellyfinBackupFolder = ""; TrySaveSettings();
        DescribeJellyfinHere();
        JellyfinSays(L("Les sauvegardes restent dans le dossier de Jellyfin ; celles déjà copiées restent où elles sont.", "Backups stay in Jellyfin’s folder; those already copied stay where they are."));
    }
    /// <summary>Whether a folder is there, read off the interface thread and given a few seconds: a disk may have to spin up, a network folder never answers.</summary>
    private static async Task<bool> FolderAnswersAsync(string folder)
    {
        if (folder.Length == 0) return false;
        try { return await Task.Run(() => Directory.Exists(folder)).WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (TimeoutException) { return false; }
    }
    private async void JellyfinBackupOpen_Click(object sender, RoutedEventArgs e)
    {
        var folder = await FolderAnswersAsync(_settings.JellyfinBackupFolder) ? _settings.JellyfinBackupFolder : BackupsFolder;
        if (Directory.Exists(folder)) OpenInExplorer(folder, null);
        else JellyfinSays(L($"Le dossier {folder} n’existe pas encore : il apparaît avec la première sauvegarde.", $"The folder {folder} doesn’t exist yet: it appears with the first backup."));
    }
    private void JellyfinNotes_Click(object sender, RoutedEventArgs e)
    {
        if (_settings.JellyfinRelease.Length > 0) OpenWebPage(JellyfinReleases.Notes(_settings.JellyfinRelease).AbsoluteUri);
    }

    /// <summary>
    /// « Mettre à jour Jellyfin »: nobody watching, the release read again from winget's catalogue, a backup, the
    /// installer downloaded and checked, then run by the elevated script, which checks it again and puts the service back
    /// as it was. Done once Jellyfin answers with the new version; Mira web, served before, is looked for again.
    /// </summary>
    private async void JellyfinUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_jellyfinBusy || OwnClient is not { } client) return;
        SetJellyfinBusy(true);
        var ct = _connectionLifetime.Token; string? setup = null; Task<int?>? update = null;
        try
        {
            if (await SomeoneWatchingAsync(client, ct)) return;
            var current = await client.ServerVersionAsync(ct) ?? "";
            if (JellyfinReleases.ParseVersion(current) is not { } installed) { JellyfinSays(L("Jellyfin ne dit pas sa version : Mira ne le met pas à jour.", "Jellyfin doesn’t give its version: Mira doesn’t update it."), sticky: true); return; }
            JellyfinSays(L("Recherche de la nouvelle version…", "Looking for the new version…"), sticky: true);
            JellyfinRelease? release;
            try { release = await JellyfinReleases.FindAsync(installed, ct: ct); }
            catch (Exception ex) when (ex is HttpRequestException or IOException or System.Text.Json.JsonException || ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                JellyfinSays(ex is IOException && FromMira(ex) ? ex.Message : L("Le catalogue de winget ne répond pas : réessaie plus tard.", "winget’s catalogue isn’t answering: try again later."), sticky: true);
                return;
            }
            if (release is null)
            {
                _settings.JellyfinRelease = ""; _settings.JellyfinReleaseCheckedAt = DateTimeOffset.Now; TrySaveSettings();
                DescribeJellyfinHere(); JellyfinSays(L("Jellyfin est déjà à jour.", "Jellyfin is already up to date."));
                return;
            }
            var version = release.Package.Version;
            // No way back without it: the new version moves Jellyfin's database forward at its first start.
            if (await BackUpJellyfinAsync(client, ct) is null) { JellyfinSays(JellyfinStatus.Text + " " + L("Jellyfin n’est pas mis à jour sans sauvegarde.", "Jellyfin isn’t updated without a backup."), sticky: true); return; }
            setup = await JellyfinInstaller.DownloadAsync(_profile.DirectoryPath, release.Package, new Progress<double>(p =>
                JellyfinSays(L($"Téléchargement de Jellyfin {version}… {Math.Floor(p * 100):0} %", $"Downloading Jellyfin {version}… {Math.Floor(p * 100):0}%"), sticky: true)), ct);
            if (await SomeoneWatchingAsync(client, ct)) return;
            var before = await Task.Run(() => JellyfinAutostart.Read());
            var servedMiraWeb = await client.WebAppAvailableAsync(ct);
            var started = DateTimeOffset.Now;
            JellyfinSays(L($"Accepte l’autorisation de Windows : Jellyfin s’arrête le temps d’installer la version {version}, une minute environ.", $"Accept Windows’ permission prompt: Jellyfin stops while version {version} installs, about a minute."), sticky: true);
            _updatingJellyfin = true;
            update = JellyfinAutostart.UpdateAsync(setup, release.Package.Sha256, before);
            var asked = false;
            while (!update.IsCompleted)
            {
                await Task.WhenAny(update, Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None));
                // Its message box « Could not start the Jellyfin Server service » waits, often behind Mira.
                if (!asked && !update.IsCompleted && RunningInstaller.BringForward(setup))
                {
                    asked = true;
                    JellyfinSays(L("L’installateur de Jellyfin affiche un message : si c’est « Could not start the Jellyfin Server service », choisis Ignorer. Mira attend ensuite que Jellyfin réponde.", "Jellyfin’s installer shows a message: if it’s “Could not start the Jellyfin Server service”, choose Ignore. Mira then waits for Jellyfin to answer."), sticky: true);
                }
            }
            var code = await update;
            if (code is null) { JellyfinSays(L($"Windows n’a pas reçu l’autorisation : Jellyfin reste en {current}.", $"Windows didn’t get permission: Jellyfin stays on {current}."), sticky: true); return; }
            if (code == JellyfinStartup.SetupMismatch) { JellyfinSays(L("Le fichier téléchargé ne correspond pas à la version vérifiée par Mira : rien n’a été installé.", "The downloaded file doesn’t match the version Mira checked: nothing was installed."), sticky: true); return; }
            if (code == JellyfinStartup.SetupNotStarted) { JellyfinSays(L($"L’installateur de Jellyfin n’a pas pu démarrer : Jellyfin reste en {current}.", $"Jellyfin’s installer couldn’t start: Jellyfin stays on {current}."), sticky: true); return; }
            JellyfinSays(L($"Démarrage de Jellyfin {version}…", $"Starting Jellyfin {version}…"), sticky: true);
            var answered = await NewJellyfinAsync(client, release.Version, ct);
            if (!ReferenceEquals(client, _client)) return;
            if (answered is null)
            {
                JellyfinSays(InstallerWaits(code) ? L("Jellyfin ne répond pas encore et son installateur attend une réponse : dans sa fenêtre « Could not start the Jellyfin Server service », choisis Ignorer.", "Jellyfin isn’t answering yet and its installer is waiting for an answer: in its “Could not start the Jellyfin Server service” window, choose Ignore.")
                    : L($"Jellyfin ne répond pas après sa mise à jour vers {version}.", $"Jellyfin isn’t answering after its update to {version}.") + LoggedCause(started), sticky: true);
                _ = RefreshAsync(quiet: true);
                return;
            }
            _settings.JellyfinRelease = ""; _settings.JellyfinReleaseCheckedAt = null; TrySaveSettings();
            _jellyfinVersion = answered;
            var said = L($"Jellyfin {answered} est installé ; la sauvegarde d’avant est gardée.", $"Jellyfin {answered} is installed; the backup from before is kept.");
            if (servedMiraWeb && !await MiraWebBackAsync(client, ct))
                said += " " + L($"Mais l’extension Mira n’a pas chargé avec cette version. Pour revenir à {current} : désinstalle Jellyfin, installe {current} depuis jellyfin.org, puis remets la sauvegarde (Tableau de bord → Sauvegardes).",
                    $"But Mira’s extension didn’t load with this version. To go back to {current}: uninstall Jellyfin, install {current} from jellyfin.org, then restore the backup (Dashboard → Backups).");
            if (before.RestartsAfterError && !(await Task.Run(() => JellyfinAutostart.Read())).RestartsAfterError)
                said += " " + L("Son redémarrage après une erreur n’a pas pu être remis : « Tout préparer », dans le guide, le refait.", "Its restart after an error couldn’t be put back: “Set everything up”, in the guide, does it again.");
            if (InstallerWaits(code)) said += " " + InstallerAsks;
            DescribeJellyfinHere();
            JellyfinSays(said, sticky: said.Length > 120);
            _ = RefreshAsync(quiet: true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InstallException) { JellyfinSays(ex.Message, sticky: true); }
        catch (Exception ex) when (IsExpected(ex)) { JellyfinSays(Friendly(ex), sticky: true); }
        finally
        {
            _updatingJellyfin = false; SetJellyfinBusy(false);
            // Still running (its message box): deleted at the next update, by its download.
            if (setup is not null && !(update is { IsCompleted: true } && InstallerWaits(update.Result))) JellyfinInstaller.Forget(setup);
        }
    }
    /// <summary>The script stopped waiting for the installer (<see cref="JellyfinStartup.SetupWait"/>), or Mira for the script: its message box is still open.</summary>
    private static bool InstallerWaits(int? code) => code == JellyfinStartup.SetupStillRunning || code == -1;
    /// <summary>Someone plays something on Jellyfin, this PC included: said, and nothing is updated.</summary>
    private async Task<bool> SomeoneWatchingAsync(JellyfinClient client, CancellationToken ct)
    {
        if (await client.ViewersAsync(ct) is not [var first, ..]) return false;
        JellyfinSays(L($"Quelqu’un regarde en ce moment ({Viewers.Who(first)}) : Jellyfin s’arrêterait. Réessaie quand ce sera fini.", $"Someone is watching right now ({Viewers.Who(first)}): Jellyfin would stop. Try again once they’re done."), sticky: true);
        return true;
    }
    /// <summary>Jellyfin's version once it answers ready with <paramref name="version"/> or later, within three minutes; null otherwise.</summary>
    private static async Task<string?> NewJellyfinAsync(JellyfinClient client, Version version, CancellationToken ct)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromMinutes(3);
        while (DateTime.UtcNow < limit)
        {
            try
            {
                if (await client.PingAsync(ct) && await client.ServerVersionAsync(ct) is { } answer && JellyfinReleases.ParseVersion(answer) is { } now && now >= version) return answer;
            }
            // Silent while it installs and starts.
            catch (Exception ex) when (IsExpected(ex) && !ct.IsCancellationRequested) { }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
        return null;
    }
    /// <summary>Mira web served again: its plugin loads with Jellyfin, a few seconds after it answers.</summary>
    private static async Task<bool> MiraWebBackAsync(JellyfinClient client, CancellationToken ct)
    {
        for (var tries = 0; tries < 15; tries++)
        {
            try { if (await client.WebAppAvailableAsync(ct)) return true; }
            catch (Exception ex) when (IsExpected(ex) && !ct.IsCancellationRequested) { }
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
        return false;
    }
}
