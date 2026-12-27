using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// Files checked over time (<see cref="FileChecks"/>, maquette 5 B): on Jellyfin's PC, for an administrator, Mira reads the
/// library's files at night while nobody watches, at the disk's background priority, and stops as soon as someone plays
/// or the night ends. What reads differently is listed « To replace » at the top of Downloads, each with « Find another
/// version » (the search of a better version, which replaces the file) or « It's fine, keep it ». The setting is a row of
/// Library care.
/// </summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _fileChecksTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    private FileCheckBook? _fileBook;
    private bool _checkingFiles;
    private string FileBookPath => Path.Combine(_profile.DirectoryPath, FileChecks.FileName);

    private void StartFileChecks()
    {
        _fileChecksTimer.Tick += async (_, _) => await CheckFilesAsync();
        _fileChecksTimer.Start();
    }

    private FileCheckBook FileBook()
    {
        if (_fileBook is not null) return _fileBook;
        try { _fileBook = ServerFile.Read(FileBookPath, TimeSpan.FromMilliseconds(150)) is { } text ? FileChecks.Read(text) : null; }
        // Another program holds it: nothing to show for now, read again at the next use (never written over: _fileBook stays null).
        catch (FileHeldException) { return new FileCheckBook(); }
        return _fileBook ??= new FileCheckBook();
    }

    private void SaveFileBook(FileCheckBook book)
    {
        _fileBook = book;
        try { File.WriteAllText(FileBookPath + ".tmp", FileChecks.Write(book)); File.Move(FileBookPath + ".tmp", FileBookPath, overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Nobody watches: on Jellyfin (any device) nor in this Mira.</summary>
    private async Task<bool> QuietAsync(JellyfinClient client, CancellationToken ct) => !_playing && !_loaded && (await client.ViewersAsync(ct)).Count == 0;

    /// <summary>The night's reading: the files due, one by one, until the night ends or someone watches.</summary>
    private async Task CheckFilesAsync()
    {
        if (_checkingFiles || _demo || !_settings.FileChecksOn || !FileChecks.Night(DateTime.Now) || OwnClient is not { } client) return;
        _checkingFiles = true;
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(_connectionLifetime.Token);
        var ct = lifetime.Token;
        try
        {
            if (!await JellyfinOnThisPcAsync(client) || await client.IsAdministratorAsync(ct) != true || !await QuietAsync(client, ct)) return;
            var (items, _) = await client.CatalogItemsAsync(ct);
            var targets = items.Where(x => x.Type is "Movie" or "Episode" && x.LocationType != "Virtual")
                .Select(x => new CheckTarget(x.Id, TitleUpgrade.Title(x), x.OwnSource?.Path is { Length: > 0 } own ? own : x.Path ?? "", MediaQuality.Label(x))).Where(x => x.Path.Length > 0).ToList();
            var kept = FileBook();
            if (_fileBook is null) return;
            var book = FileChecks.Prune(kept, targets);
            var now = DateTimeOffset.Now;
            var due = FileChecks.Due(book, targets, now);
            var troubled = book.Problems.Select(x => x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var regular = due.Count(x => !troubled.Contains(x.Path));
            if (book.PassStarted is null && regular > 0) book = book with { PassStarted = now, PassTotal = regular, PassDone = 0 };
            else if (book.PassStarted is not null && regular == 0)
                book = book with { PassStarted = null, PassTotal = 0, PassDone = 0, PassEnded = now, Same = Math.Max(0, book.Files.Count - book.Problems.Count) };
            SaveFileBook(book); RenderFileChecks();
            // The night ends, someone plays: stopped within a minute.
            var watch = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromMinutes(1), ct);
                    if (!FileChecks.Night(DateTime.Now) || !await Dispatcher.InvokeAsync(() => QuietAsync(client, ct)).Task.Unwrap()) { lifetime.Cancel(); return; }
                }
            }, ct);
            var answering = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var target in due)
            {
                if (ct.IsCancellationRequested) break;
                // Off the window's thread, a share once: a NAS turned off makes Windows wait at each question, for every file on it.
                var share = RescueCatalog.Drive(target.Path) is { } named && named.StartsWith(@"\\", StringComparison.Ordinal) ? named : null;
                var root = share ?? await Task.Run(() => Volumes.Of(target.Path) ?? "", ct);
                if (!answering.TryGetValue(root, out var answers)) answering[root] = answers = root.Length > 0 && await Task.Run(() => DriveAnswers(root), ct);
                // A drive not plugged in tonight: nothing of it counts as gone.
                if (!answers) continue;
                var before = book.Files.FirstOrDefault(x => string.Equals(x.Path, target.Path, StringComparison.OrdinalIgnoreCase));
                var (record, trouble, size) = await ReadFileAsync(target.Path, before, ct);
                if (ct.IsCancellationRequested) break;
                book = FileChecks.Note(book, target, before, record, trouble, size, DateTimeOffset.Now);
                if (book.PassStarted is not null && !troubled.Contains(target.Path)) book = book with { PassDone = Math.Min(book.PassTotal, book.PassDone + 1) };
                SaveFileBook(book); RenderFileChecks();
            }
            if (!ct.IsCancellationRequested && book.PassStarted is not null && book.PassDone >= book.PassTotal)
                SaveFileBook(book with { PassStarted = null, PassTotal = 0, PassDone = 0, PassEnded = DateTimeOffset.Now, Same = Math.Max(0, book.Files.Count - book.Problems.Count) });
            lifetime.Cancel();
            try { await watch; } catch (OperationCanceledException) { }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex) || ex is IOException or UnauthorizedAccessException) { }
        finally { _checkingFiles = false; lifetime.Dispose(); RenderFileChecks(); }
    }

    /// <summary>One file read on a thread of its own at the disk's background priority (never ahead of a film being watched).</summary>
    private static Task<(CheckedFile? Record, FileTrouble? Trouble, long Size)> ReadFileAsync(string path, CheckedFile? before, CancellationToken ct) =>
        Task.Factory.StartNew(() =>
        {
            var background = SetThreadPriority(GetCurrentThread(), BackgroundBegin);
            try
            {
                var file = new FileInfo(path);
                var exists = file.Exists;
                var size = exists ? file.Length : 0;
                string Hash()
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
                    return FileChecks.Fingerprint(stream, ct);
                }
                try
                {
                    var (record, trouble) = FileChecks.Judge(before, path, exists, size, exists ? file.LastWriteTimeUtc.Ticks : 0, Hash, DateTimeOffset.Now);
                    return (record, trouble, size);
                }
                // A damaged sector reads as an error (CRC, device), not as other bytes; a file held by another program is only skipped.
                catch (IOException ex) when (before is not null && !ct.IsCancellationRequested && (ex.HResult & 0xFFFF) is 23 or 483 or 1117)
                { return (before with { Checked = DateTimeOffset.Now }, FileTrouble.Damaged, size); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (before, null, size); }
            }
            finally { if (background) SetThreadPriority(GetCurrentThread(), BackgroundEnd); }
        }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private const int BackgroundBegin = 0x00010000, BackgroundEnd = 0x00020000;
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetThreadPriority(IntPtr thread, int priority);

    // —— What shows ——

    /// <summary>« To replace » above the queue, and the line beside « On this PC »: on Jellyfin's PC only.</summary>
    private void RenderFileChecks()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(RenderFileChecks); return; }
        FileProblemRows.Children.Clear();
        var shown = _serverScreen && _serverLocal && _settings.FileChecksOn && Administers;
        var book = shown ? FileBook() : null;
        FileChecksLine.Text = book is null ? "" : FileChecks.Summary(book, _checkingFiles);
        FileChecksLine.Visibility = book is null ? Visibility.Collapsed : Visibility.Visible;
        if (book is null || book.Problems.Count == 0) { FileProblemsSection.Visibility = Visibility.Collapsed; return; }
        FileProblemsSection.Visibility = Visibility.Visible;
        FileProblemsSummary.Text = L($"{Count(book.Problems.Count, "fichier ne se relit plus", "fichiers ne se relisent plus", "file no longer reads", "files no longer read")} comme avant · trouvé par la vérification de nuit",
            $"{Count(book.Problems.Count, "file no longer reads", "files no longer read", "file no longer reads", "files no longer read")} as it did · found by the nightly check");
        foreach (var problem in book.Problems.OrderBy(x => x.Since))
        {
            var line = new DockPanel { Margin = new Thickness(12, 8, 8, 8) };
            var keep = new Button
            {
                Style = (Style)FindResource("IconButton"), Width = 32, Height = 32, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0),
                Content = new Icon { Kind = "close", Width = 14, Height = 14, Foreground = Palette.Get("Muted") }, ToolTip = L("Ça va, le garder", "It’s fine, keep it")
            };
            AutomationProperties.SetName(keep, L($"Garder {problem.Title} tel quel", $"Keep {problem.Title} as it is"));
            var path = problem.Path;
            keep.Click += (_, _) => { SaveFileBook(FileChecks.Keep(FileBook(), path)); RenderFileChecks(); };
            var find = new Button { Content = L("Chercher une autre version", "Find another version"), Style = (Style)FindResource("Quiet"), Padding = new Thickness(14, 6, 14, 6), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            var (itemId, title, gone) = (problem.ItemId, problem.Title, problem.Kind == FileTrouble.Gone);
            find.Click += async (_, _) =>
            {
                // A file still there is replaced by the better version's search; a gone one has nothing to replace.
                if (!gone) await ShowUpgradeAsync(new MediaItem { Id = itemId });
                else { ServerQueryBox.Text = title; await SearchServerAsync(); }
            };
            DockPanel.SetDock(keep, Dock.Right); DockPanel.SetDock(find, Dock.Right); line.Children.Add(keep); line.Children.Add(find);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = problem.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            var what = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
            var sign = new Icon { Kind = "warning", Width = 13, Height = 13, Foreground = Palette.Get("WarningText"), Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(sign, Dock.Left); what.Children.Add(sign);
            what.Children.Add(new TextBlock { Text = (problem.Quality is { Length: > 0 } quality ? quality + " · " : "") + FileChecks.Line(problem), FontSize = 12, Foreground = Palette.Get("TextSecondary"), TextWrapping = TextWrapping.Wrap });
            words.Children.Add(what);
            line.Children.Add(words);
            FileProblemRows.Children.Add(line);
        }
    }

    /// <summary>The row of Library care: on Jellyfin's PC, for an administrator.</summary>
    private void ShowFileChecksSetting()
    {
        var here = JellyfinHere && Administers;
        FileChecksRow.Visibility = here ? Visibility.Visible : Visibility.Collapsed;
        if (!here) return;
        FileChecksCheck.IsChecked = _settings.FileChecksOn;
        var book = FileBook();
        FileChecksState.Text = !_settings.FileChecksOn ? "" : FileChecks.Summary(book, _checkingFiles) + ".";
    }

    private void FileChecks_Click(object sender, RoutedEventArgs e)
    {
        _settings.FileChecksOn = FileChecksCheck.IsChecked == true; TrySaveSettings();
        ShowFileChecksSetting(); RenderFileChecks();
    }
}
