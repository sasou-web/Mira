using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// Disk health (<see cref="DiskHealth"/>, maquette 3 A): a row of Réglages → Serveur → Jellyfin on Jellyfin's PC, for an
/// administrator: « Turn on » downloads smartmontools once (checked), then one consent from Windows makes the reading task;
/// each disk then has its line, opened when it isn't healthy. A disk that wears out or fails puts a banner at Home, here,
/// until the problem goes or « Later ».
/// </summary>
public partial class MainWindow
{
    private (DateTimeOffset? Saved, List<DiskReading> Disks)? _disks;
    private DateTime _disksRead;
    private bool _diskBusy;
    private static string DiskFolder => DiskHealth.Folder(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
    private static string DiskReport => Path.Combine(DiskFolder, DiskHealth.ReportName);

    /// <summary>The task's report read again when it changed, the history kept, the Home banner said.</summary>
    private async Task ReadDiskHealthAsync()
    {
        if (_demo || !File.Exists(DiskReport)) { _disks = null; ShowDiskBanner(); return; }
        try
        {
            var written = File.GetLastWriteTimeUtc(DiskReport);
            if (_disks is not null && written == _disksRead) { ShowDiskBanner(); return; }
            var text = await File.ReadAllTextAsync(DiskReport);
            _disks = DiskHealth.Parse(text); _disksRead = written;
            _settings.DiskHistory = DiskHealth.Remember(_settings.DiskHistory, _disks.Value.Disks, DateTimeOffset.Now); TrySaveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        ShowDiskBanner();
        if (DiskRow.Visibility == Visibility.Visible) ShowDiskHealth();
    }

    private List<(DiskReading Disk, DiskState State)> JudgedDisks()
    {
        var now = DateTimeOffset.Now;
        return _disks?.Disks.Select(x => (x, DiskHealth.Judge(x, _settings.DiskHistory, now))).ToList() ?? [];
    }

    /// <summary>How many catalogued titles are on <paramref name="disk"/> (<see cref="RescueCatalog"/>).</summary>
    private int TitlesOn(DiskReading disk) => _disks is { } read && _rescueCatalog is { } catalog
        ? catalog.Titles.Count(x => DiskHealth.Holding(read.Disks, x.Path)?.Number == disk.Number) : 0;

    /// <summary>The worst disk at Home, while it wears out or fails, not when « Later » was pressed for it.</summary>
    private void ShowDiskBanner()
    {
        var worst = JudgedDisks().Where(x => x.State is DiskState.Wearing or DiskState.Failing).OrderByDescending(x => x.State).FirstOrDefault();
        var shown = worst.Disk is not null && Administers && JellyfinHere && !(_settings.DiskLaterUntil > DateTimeOffset.Now && _settings.DiskLaterFor == worst.Disk.Serial + worst.State);
        if (HomeDisk.Visibility == Visibility.Visible != shown) { HomeDisk.Visibility = shown ? Visibility.Visible : Visibility.Collapsed; PlaceHomeFront(); }
        if (!shown) return;
        var (title, text) = DiskHealth.Banner(worst.Disk!, worst.State, TitlesOn(worst.Disk!));
        HomeDiskTitle.Text = title; HomeDiskText.Text = text;
        HomeDiskLater.Tag = worst.Disk!.Serial + worst.State;
        HomeDiskLater.Visibility = Visibility.Visible;
    }

    private void HomeDiskSee_Click(object sender, RoutedEventArgs e) => OpenSettingsAt("jellyfin");

    private void HomeDiskLater_Click(object sender, RoutedEventArgs e)
    {
        // Wearing: a week of quiet; failing: until tomorrow. A disk that gets worse comes back at once (another state).
        var key = HomeDiskLater.Tag as string ?? "";
        _settings.DiskLaterFor = key; _settings.DiskLaterUntil = DateTimeOffset.Now.AddDays(key.EndsWith(nameof(DiskState.Failing), StringComparison.Ordinal) ? 1 : 7);
        TrySaveSettings(); ShowDiskBanner();
    }

    /// <summary>The row: before (Turn on), each disk, a reading that stopped.</summary>
    private void ShowDiskHealth(string? said = null)
    {
        var here = !_demo && JellyfinHere && Administers;
        DiskRow.Visibility = here ? Visibility.Visible : Visibility.Collapsed;
        if (!here) return;
        DiskList.Children.Clear();
        var installed = File.Exists(Path.Combine(DiskFolder, "bin", "smartctl.exe"));
        DiskButton.Content = installed ? L("Désactiver", "Turn off") : L("Activer", "Turn on");
        DiskButton.Style = (Style)FindResource(installed ? "Quiet" : "Primary");
        DiskButton.IsEnabled = !_diskBusy;
        var judgements = installed ? JudgedDisks().Select(x => x.State).ToList() : [];
        var bad = judgements.Any(x => x is DiskState.Wearing or DiskState.Failing);
        DiskRow.Dot = bad ? Palette.Get("Warning") : null;
        DiskRow.State = !installed ? SettingOff : bad ? L("À regarder", "Needs a look") : judgements.Contains(DiskState.Healthy) ? L("En bon état", "Healthy") : "";
        string state;
        if (!installed) state = L("Mira télécharge une fois smartmontools depuis GitHub (vérifié), puis Windows te demande une autorisation : une tâche lit l’état de chaque disque toutes les 30 minutes.",
            "Mira downloads smartmontools once from GitHub (checked), then Windows asks for your permission: a task reads each disk’s state every 30 minutes.");
        else if (_disks is not { Saved: { } saved } read) state = L("Première lecture en cours…", "First reading under way…");
        else
        {
            state = DateTimeOffset.Now - saved > DiskHealth.Stale
                ? L($"La lecture s’est arrêtée le {Day(saved)} à {Time(saved)} : désactive puis réactive pour la relancer.", $"The reading stopped on {Day(saved)} at {Time(saved)}: turn it off and on again to restart it.")
                : L($"Lu à {Time(saved)}.", $"Read at {Time(saved)}.");
            foreach (var (disk, judged) in JudgedDisks().OrderByDescending(x => x.State).ThenBy(x => x.Disk.Number)) DiskList.Children.Add(DiskLine(disk, judged));
        }
        DiskStatus.Text = said ?? state;
    }

    private FrameworkElement DiskLine(DiskReading disk, DiskState state)
    {
        var box = new StackPanel { Margin = new Thickness(0, 12, 30, 0) };
        var head = new DockPanel();
        var tone = state switch { DiskState.Healthy => "Success", DiskState.Wearing or DiskState.Failing => "Warning", _ => null };
        var pill = SecurityPill(DiskHealth.Pill(disk, state), tone);
        DockPanel.SetDock(pill, Dock.Right); head.Children.Add(pill);
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = DiskHealth.Title(disk), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var where = string.Join(" · ", new[] { string.Join(", ", disk.Paths.Select(x => x.TrimEnd('\\'))), disk.Bus, disk.Paths.FirstOrDefault() is { } path && Volumes.FreeSpace(path) is { } free ? L($"{OfflineCopies.SizeText(free)} libres", $"{OfflineCopies.SizeText(free)} free") : null }.Where(x => !string.IsNullOrEmpty(x)));
        words.Children.Add(new TextBlock { Text = where, FontSize = 12, Foreground = Palette.Get("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
        head.Children.Add(words);
        box.Children.Add(head);
        if (state is not DiskState.Healthy)
        {
            box.Children.Add(new TextBlock { Text = DiskHealth.Meaning(disk, state), Style = (Style)FindResource("SettingDescription") });
            if (state is not DiskState.Silent)
            {
                var figures = new TextBlock
                {
                    Text = string.Join("   ", new[]
                {
                    disk.Reallocated is { } r ? L($"Remplacés {r}", $"Replaced {r}") : null, disk.Pending is { } p ? L($"En attente {p}", $"Waiting {p}") : null,
                    disk.Uncorrectable is { } u ? L($"Illisibles {u}", $"Unreadable {u}") : null, disk.MediaErrors is { } m ? L($"Erreurs {m}", $"Errors {m}") : null,
                    disk.Temperature is { } t ? $"{t} °C" : null, disk.PowerOnHours is { } h ? L($"Allumé {h:N0} h", $"Powered on {h:N0} h") : null,
                }.OfType<string>()), FontSize = 12, Foreground = Palette.Get("TextSecondary"), Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap
                };
                box.Children.Add(figures);
                var copy = new Button { Content = L("Copier ces chiffres", "Copy these figures"), Style = (Style)FindResource("Quiet"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
                copy.Click += (_, _) => { try { Clipboard.SetText(DiskHealth.Figures(disk)); SetNotice(L("Chiffres copiés.", "Figures copied.")); } catch (System.Runtime.InteropServices.ExternalException) { } };
                box.Children.Add(copy);
            }
        }
        AutomationProperties.SetName(box, $"{DiskHealth.Title(disk)}, {DiskHealth.Pill(disk, state)}");
        return box;
    }

    private async void Disk_Click(object sender, RoutedEventArgs e)
    {
        if (_diskBusy) return;
        _diskBusy = true; DiskButton.IsEnabled = false;
        string? said = null;
        var installer = Path.Combine(_profile.DirectoryPath, "downloads", $"smartmontools-{DiskHealth.Version}.win32-setup.exe");
        try
        {
            var on = !File.Exists(Path.Combine(DiskFolder, "bin", "smartctl.exe"));
            if (on)
            {
                DiskStatus.Text = L("Téléchargement de smartmontools…", "Downloading smartmontools…");
                Directory.CreateDirectory(Path.GetDirectoryName(installer)!);
                await VerifiedDownload.DownloadAsync(new Uri(DiskHealth.Download), installer + ".partial", DiskHealth.Sha256, null, 20_000_000, "smartmontools", ct: _connectionLifetime.Token);
                File.Move(installer + ".partial", installer, overwrite: true);
                DiskStatus.Text = L("Windows te demande une autorisation…", "Windows asks for your permission…");
            }
            var code = await JellyfinAutostart.ElevatedScriptAsync(DiskHealth.SetupScript(on ? installer : null), TimeSpan.FromMinutes(5));
            said = code switch
            {
                null => L("Autorisation refusée : rien n’a changé.", "Permission refused: nothing changed."),
                DiskHealth.Done => on ? L("Activée : la première lecture arrive dans une minute.", "Turned on: the first reading comes in a minute.") : L("Désactivée : la tâche et smartmontools sont enlevés.", "Turned off: the task and smartmontools are removed."),
                DiskHealth.SetupMismatch => L("L’installateur n’est pas celui vérifié : rien n’a été installé.", "The installer isn’t the one checked: nothing was installed."),
                DiskHealth.TaskFailed => L("Windows a refusé de créer la tâche de lecture.", "Windows refused to make the reading task."),
                _ => L("smartmontools ne s’est pas installé.", "smartmontools didn’t install."),
            };
            if (code == DiskHealth.Done && !on) { _disks = null; ShowDiskBanner(); }
            if (code == DiskHealth.Done && on) _ = Task.Delay(TimeSpan.FromSeconds(60)).ContinueWith(_ => Dispatcher.InvokeAsync(ReadDiskHealthAsync));
        }
        catch (Exception ex) when (IsExpected(ex) || ex is IOException or UnauthorizedAccessException or InvalidDataException) { said = Friendly(ex); }
        finally
        {
            try { File.Delete(installer + ".partial"); File.Delete(installer); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            _diskBusy = false; ShowDiskHealth(said);
        }
    }
}
