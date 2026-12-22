using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

/// <summary>
/// « En ce moment sur Jellyfin » (Réglages), as on Windows: who plays what, the file as it is or converted, on which
/// hardware and why, with « Arrêter » for a device that takes it (Mira web while it plays). Read every 5 s while the
/// settings are on screen, never otherwise.
/// </summary>
public sealed class ViewersSection
{
    private readonly MainWindow _shell;
    private readonly StackPanel _list = new() { Spacing = 16 };
    private readonly TextBlock _status = SettingSaid();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    /// <summary>What is drawn (« » : no one plays); null: nothing yet, or a failure said in its place, which the next answer takes away.</summary>
    private string? _shown;
    private bool _busy;

    public SettingLine Section { get; }
    /// <summary>For the self-check: the sessions listed.</summary>
    public int Count { get; private set; } = -1;

    public ViewersSection(MainWindow shell)
    {
        _shell = shell;
        Section = new() { Key = "viewers", More = new StackPanel { Children = { _list, _status } }, IsVisible = false };
        _timer.Tick += (_, _) => _ = LoadAsync();
        // Asked only while it can be seen: not from Réglages kept behind a title opened from it.
        Page.WhileShown(Section, shown => { if (!shown) { _timer.Stop(); return; } _shown = null; _timer.Start(); _ = LoadAsync(); });
    }
    private async Task LoadAsync()
    {
        if (_busy || _shell.Session is not { } session) return;
        // Not under the player, nor while the window is in the Dock or minimized (the timer stops then too: Page.IsShowing).
        if (_shell.Watching || _shell.Away) return;
        _busy = true;
        try
        {
            var viewers = await session.Client.ViewersAsync(session.Lifetime);
            if (ReferenceEquals(session, _shell.Session)) Render(viewers);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { Section.IsVisible = true; _status.Text = Errors.Friendly(ex); _shown = null; }
        finally { _busy = false; }
    }
    private void Render(List<Viewer> viewers)
    {
        Section.IsVisible = true; Count = viewers.Count;
        var lines = viewers.Select(v => (Viewer: v, Who: Viewers.Who(v), What: Viewers.What(v), How: Viewers.How(v))).ToList();
        // Redrawn only when something changed: a button under the pointer or the keyboard stays where it is.
        var shown = string.Join("\n", lines.Select(x => $"{x.Viewer.SessionId}|{x.Who}|{x.What}|{x.How}|{x.Viewer.CanStop}"));
        Section.State = lines.Count == 0 ? L("Personne", "No one") : Lang.Count(lines.Count, "appareil", "appareils", "device", "devices");
        if (shown == _shown) return;
        _shown = shown;
        _status.Text = "";
        _list.Children.Clear();
        _list.Margin = new Thickness(0, lines.Count > 0 ? 8 : 0, 0, 0);
        foreach (var (viewer, who, what, (how, why)) in lines)
        {
            var text = Ui.Column(3,
                new TextBlock { Text = who, FontSize = 14, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = what, FontSize = 13, Foreground = Ui.TextBody, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = how, FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap });
            if (why is not null) text.Children.Add(new TextBlock { Text = why, FontSize = 13, Foreground = Ui.Muted, TextWrapping = TextWrapping.Wrap });
            var row = new DockPanel();
            if (viewer.CanStop && !viewer.Own)
            {
                Button? stop = null;
                stop = Ui.Action(L("Arrêter", "Stop"), null, "quiet", () => _ = StopAsync(viewer, who, stop!));
                Avalonia.Automation.AutomationProperties.SetName(stop, L($"Arrêter la lecture sur {who}", $"Stop playback on {who}"));
                stop.VerticalAlignment = VerticalAlignment.Top; stop.Margin = new Thickness(14, 0, 0, 0);
                DockPanel.SetDock(stop, Dock.Right); row.Children.Add(stop);
            }
            row.Children.Add(text);
            _list.Children.Add(row);
        }
    }
    private async Task StopAsync(Viewer viewer, string who, Button button)
    {
        if (_shell.Session is not { } session) return;
        button.IsEnabled = false;
        try
        {
            _status.Text = await session.Client.StopViewerAsync(viewer.SessionId, session.Lifetime) ? L($"Arrêt demandé à {who}.", $"Stop sent to {who}.") : L("Seul un administrateur de Jellyfin peut arrêter la lecture d’un autre compte.", "Only a Jellyfin administrator can stop another account’s playback.");
            await Task.Delay(1500); _shown = null; await LoadAsync();
        }
        catch (Exception ex) when (Errors.Expected(ex)) { _status.Text = Errors.Friendly(ex); button.IsEnabled = true; }
    }
}
