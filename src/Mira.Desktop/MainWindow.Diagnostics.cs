using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Mira.Core;
using Mira.Desktop.Playback;
using Mira.Desktop.Services;

namespace Mira.Desktop;

/// <summary>
/// Aide → « Signaler un problème » → « Exporter un rapport » (DiagnosticReport of Core): a text file saved where the person
/// chooses, to send by hand when something goes wrong. Nothing leaves this PC by itself.
/// </summary>
public partial class MainWindow
{
    /// <summary>What went wrong last time (App, ErrorLog.TakeTrouble), said once the start is done.</summary>
    internal ErrorLog.Trouble LastTrouble { get; init; }

    /// <summary>For the watchdog's lines, read from its thread: what Mira is about, in a plain word (never a title).</summary>
    internal string? WatchdogDoing => _mpv is null ? null : _miniPlayer ? "playing, mini player" : "playing";

    /// <summary>
    /// Mira froze or ended on an error last time: said with « Export a report » at hand. A friend who saw « Not responding »
    /// would never find the report in Help, and errors.log now says where it got stuck.
    /// </summary>
    private void SayLastTrouble()
    {
        var said = LastTrouble switch
        {
            ErrorLog.Trouble.Froze => L("La dernière fois, Mira s’est figé (« Ne répond pas »).", "Last time, Mira froze (“Not responding”)."),
            ErrorLog.Trouble.Closed => L("La dernière fois, Mira s’est fermé sur une erreur.", "Last time, Mira closed on an error."),
            _ => null,
        };
        if (said is null) return;
        SetNotice(said + L(" Un rapport dit où ça a coincé, sans rien de privé : exporte-le et envoie-le à qui t’aide.", " A report says where it got stuck, with nothing private: export it and send it to whoever helps you."),
            L("Exporter un rapport", "Export a report"), () => ExportReport_Click(ExportReportButton, new RoutedEventArgs()));
    }

    /// <summary>A start that took long to show (on screen, not at sign-in): written, a slow PC is a thing to know when it hangs later.</summary>
    private void NoteSlowStart()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            var took = DateTime.Now - process.StartTime;
            if (took > SlowStart) ErrorLog.Note(AppFiles.ProfileDirectory, $"Slow start: the window was ready {took.TotalSeconds:0} s after Mira started");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
    }
    private static readonly TimeSpan SlowStart = TimeSpan.FromSeconds(15);

    private async void ExportReport_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTimeOffset.Now;
        var dialog = new SaveFileDialog
        {
            Title = L("Enregistrer le rapport de Mira", "Save Mira’s report"),
            FileName = DiagnosticReport.FileName(now),
            Filter = L("Texte|*.txt", "Text|*.txt"),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (dialog.ShowDialog(this) != true) return;
        ExportReportButton.IsEnabled = false;
        try
        {
            var report = await DiagnosticTextAsync(now);
            await File.WriteAllTextAsync(dialog.FileName, report);
            SetNotice(L("Rapport enregistré. Joins-le à ton message : rien n’est parti tout seul.", "Report saved. Attach it to your message: nothing was sent on its own."), L("Afficher", "Show"), () => ShowInExplorer(dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetNotice(L("Le rapport n’a pas pu être enregistré ici. Choisis un autre dossier.", "The report couldn’t be saved there. Choose another folder."));
        }
        finally { ExportReportButton.IsEnabled = true; }
    }

    private static void ShowInExplorer(string path)
    {
        try { using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    /// <summary>The report: Jellyfin's version asked with a short wait (an unanswering server must not hold the export).</summary>
    private static string EngineFolder(string library)
    {
        var folder = Path.GetDirectoryName(library) ?? "";
        var name = Path.GetFileName(folder);
        return name.StartsWith('_') ? Path.GetFileName(Path.GetDirectoryName(folder) ?? "") : name;
    }
    private async Task<string> DiagnosticTextAsync(DateTimeOffset now)
    {
        string? jellyfin = null;
        if (_client is { } client)
        {
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            try { jellyfin = await client.ServerVersionAsync(wait.Token) ?? "no answer"; }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException) { jellyfin = "no answer (" + ex.GetType().Name + ")"; }
        }
        // Another program's engine or one chosen: its folder's name only (« Jellyfin MPV Shim », « mpv.net »), never the whole path.
        var engine = MpvEngine.FindLibrary(_settings.MpvPath) is not { } found ? "none"
            : string.Equals(found, MpvInstaller.LibraryPath(AppFiles.ProfileDirectory), StringComparison.OrdinalIgnoreCase) ? "installed by Mira " + MpvPackage.Current.Version
            : (MpvEngine.Chosen(_settings.MpvPath) is null ? "another program's, found on this PC" : "chosen in Settings") + " (" + EngineFolder(found) + ")";
        (string, string?)[] facts =
        [
            ("Signed in", _client is null ? "no" : "yes"),
            ("Quality", _settings.Quality),
            ("Picture", _settings.Picture),
            ("Audio output", _settings.AudioDevice == AudioOutput.Default ? "default" : "chosen"),
            ("Audio channels", _settings.AudioChannels),
            ("Passthrough", _settings.AudioPassthrough),
            ("mpv engine", engine),
            ("Built-in Tailscale", _settings.Tailnet ? _tailnet?.State ?? "on, not running" : "off"),
            ("Updates", _settings.AutoUpdate ? "automatic" : "by hand"),
            ("Windows", Environment.OSVersion.Version.ToString()),
            ("Graphics", string.Join(", ", await Task.Run(GraphicsCards.Drivers)) is { Length: > 0 } cards ? cards : null),
            ("Interface drawing", System.Windows.Media.RenderCapability.Tier >> 16 == 2 ? "graphics card" : "software or partly"),
        ];
        return DiagnosticReport.Build("Mira for Windows", _client?.Connection.Server, jellyfin, facts, RecentPlaybacks.All,
            DiagnosticReport.ReadErrors(AppFiles.ProfileDirectory), now, [_client?.Connection.UserName, .. DiagnosticReport.ComputerNames()], GroupJournal.All, PlayerJournal.All);
    }
}
