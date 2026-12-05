using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// « Exporter un rapport » (DiagnosticReport of Core), as on Windows: from Aide or the Help menu, a
/// text file saved where the person chooses, to send by hand. Nothing leaves this Mac by itself.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>What went wrong last time (App, ErrorLog.TakeTrouble), said once the start is done.</summary>
    internal ErrorLog.Trouble LastTrouble { get; init; }

    /// <summary>For the watchdog's lines, read from its thread: what Mira is about, in a plain word (never a title).</summary>
    internal string? WatchdogDoing => Player is not { } player ? null : player.IsMini ? "playing, mini player" : "playing";

    /// <summary>
    /// Mira froze or ended on an error last time: said with « Export a report » at hand, as on Windows. A friend who saw
    /// the spinning wheel would never find the report in Help, and errors.log now says where it got stuck.
    /// </summary>
    private void SayLastTrouble()
    {
        var said = LastTrouble switch
        {
            ErrorLog.Trouble.Froze => L("La dernière fois, Mira s’est figé (la roue qui tourne).", "Last time, Mira froze (the spinning wheel)."),
            ErrorLog.Trouble.Closed => L("La dernière fois, Mira s’est fermé sur une erreur.", "Last time, Mira closed on an error."),
            _ => null,
        };
        if (said is null) return;
        Notice(said + L(" Un rapport dit où ça a coincé, sans rien de privé : exporte-le et envoie-le à qui t’aide.", " A report says where it got stuck, with nothing private: export it and send it to whoever helps you."),
            L("Exporter un rapport", "Export a report"), () => _ = ExportReportAsync(), sticky: true);
    }

    /// <summary>A start that took long to show (on screen): written, a slow Mac is a thing to know when it hangs later.</summary>
    private void NoteSlowStart()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            var took = DateTime.Now - process.StartTime;
            if (took > SlowStart) ErrorLog.Note(Profile.DirectoryPath, $"Slow start: the window was ready {took.TotalSeconds:0} s after Mira started");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or PlatformNotSupportedException) { }
    }
    private static readonly TimeSpan SlowStart = TimeSpan.FromSeconds(15);

    /// <param name="export">The button that asked, kept disabled while the report is written; none from the menu.</param>
    public async Task ExportReportAsync(Button? export = null)

    {
        var now = DateTimeOffset.Now;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L("Enregistrer le rapport de Mira", "Save Mira’s report"),
            SuggestedFileName = DiagnosticReport.FileName(now),
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType(L("Texte", "Text")) { Patterns = ["*.txt"], MimeTypes = ["text/plain"] }],
        });
        if (file is null) return;
        if (export is not null) export.IsEnabled = false;
        try
        {
            var report = await DiagnosticTextAsync(now);
            await using (var stream = await file.OpenWriteAsync())
            await using (var writer = new StreamWriter(stream)) await writer.WriteAsync(report);
            var path = file.TryGetLocalPath();
            Notice(L("Rapport enregistré. Joins-le à ton message : rien n’est parti tout seul.", "Report saved. Attach it to your message: nothing was sent on its own."),
                path is null ? null : L("Afficher", "Show"), path is null ? null : () => Reveal(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice(L("Le rapport n’a pas pu être enregistré ici. Choisis un autre dossier.", "The report couldn’t be saved there. Choose another folder."));
        }
        finally { if (export is not null) export.IsEnabled = true; }
        file.Dispose();
    }

    private static void Reveal(string path)
    {
        try { using var _ = Process.Start(new ProcessStartInfo("/usr/bin/open") { ArgumentList = { "-R", path }, UseShellExecute = false }); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    /// <summary>The report: Jellyfin's version asked with a short wait (an unanswering server must not hold the export).</summary>
    private async Task<string> DiagnosticTextAsync(DateTimeOffset now)
    {
        var client = Session?.Client;
        string? jellyfin = null;
        if (client is not null)
        {
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            try { jellyfin = await client.ServerVersionAsync(wait.Token) ?? "no answer"; }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException) { jellyfin = "no answer (" + ex.GetType().Name + ")"; }
        }
        var settings = Settings;
        (string, string?)[] facts =
        [
            ("Signed in", client is null ? "no" : "yes"),
            ("Quality", settings.Quality),
            ("Picture", settings.Picture),
            ("Picture repair", settings.VideoRepair.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("Built-in Tailscale", settings.Tailnet ? Tailnet.Current?.State ?? "on, not running" : "off"),
            ("Updates", settings.AutoUpdate ? "automatic" : "by hand"),
            ("macOS", Environment.OSVersion.Version.ToString()),
            ("Mac", MacHardware.Model()),
        ];
        return DiagnosticReport.Build("Mira for Mac", client?.Connection.Server, jellyfin, facts, RecentPlaybacks.All,
            DiagnosticReport.ReadErrors(Profile.DirectoryPath), now, [client?.Connection.UserName, .. DiagnosticReport.ComputerNames()], GroupJournal.All, PlayerJournal.All);
    }
}
