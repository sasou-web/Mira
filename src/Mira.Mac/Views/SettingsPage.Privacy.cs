using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

/// <summary>
/// Réglages → Confidentialité, as on Windows (<see cref="Privacy"/> of Core): every connection that leaves this Mac,
/// then those Jellyfin opens for Mira's features, each with where it goes, when, what it sends and how it stops; the
/// update check has its switch here (the same as « Mettre à jour automatiquement »), the rest a button to its section.
/// </summary>
public sealed partial class SettingsPage
{
    private ToggleSwitch _updatesSwitch = null!;
    /// <summary>For the self-check: the update check's switch on this page, once drawn.</summary>
    public ToggleSwitch? PrivacyUpdatesSwitch { get; private set; }

    private void DrawPrivacy()
    {
        var tab = _tabs["privacy"];
        tab.Children.Clear();
        var connections = Privacy.Connections(PrivacyApp.Mac);
        tab.Children.Add(SettingCard(Privacy.FromDevice(PrivacyApp.Mac), connections.Where(x => !x.FromServer).Select(PrivacyRow)));
        tab.Children.Add(SettingCard(Privacy.FromServer, connections.Where(x => x.FromServer).Select(PrivacyRow).Prepend<Control>(SettingBody(SettingNote(Privacy.ServerNote)))));
        var details = Ui.Action(Privacy.DocumentLabel, "globe", "quiet", () => Updates.Open(new Uri(Privacy.Document)));
        details.HorizontalAlignment = HorizontalAlignment.Left; details.Margin = new Thickness(0, 6, 0, 0);
        tab.Children.Add(details);
    }

    /// <summary>One connection: its name and to whom on the line, with its switch; what it sends, when, and how it stops, whole, under it.</summary>
    private SettingFold PrivacyRow(PrivacyConnection connection)
    {
        var control = PrivacyControlFor(connection);
        var facts = SettingBody(Fact(L("Vers", "To"), connection.To), Fact(L("Quand", "When"), connection.When), Fact(L("Envoie", "Sends"), connection.Sends), Fact(L("Pour l’arrêter", "To stop it"), connection.Stop), control is ToggleSwitch ? null : control);
        var server = Uri.TryCreate(Shell.Session?.Connection.Server, UriKind.Absolute, out var address) ? address.Host : null;
        return new() { Title = connection.Title, State = SettingTexts.Destination(connection.Key, server), Extra = control as ToggleSwitch, Content = SettingInside(facts) };
    }

    private static TextBlock Fact(string label, string value)
    {
        var line = SettingNote(""); line.Margin = new Thickness(0, 3);
        line.Inlines = [new Run(label + " · ") { FontWeight = FontWeight.SemiBold }, new Run(value)];
        return line;
    }

    /// <summary>The switch of the row, or the button to its section; null when nothing in Mira stops it.</summary>
    private Control? PrivacyControlFor(PrivacyConnection connection)
    {
        switch (connection.Control)
        {
            case PrivacyControl.Updates:
                // The switch of « Mettre à jour automatiquement » moved, which saves and asks GitHub again when turned on.
                var toggle = new ToggleSwitch { IsChecked = Shell.Settings.AutoUpdate, OnContent = null, OffContent = null, MinWidth = 0 };
                Avalonia.Automation.AutomationProperties.SetName(toggle, connection.Title);
                toggle.IsCheckedChanged += (_, _) => _updatesSwitch.IsChecked = toggle.IsChecked == true;
                return PrivacyUpdatesSwitch = toggle;
            case PrivacyControl.Tailscale when Tailnet.Section.IsVisible || Shell.Settings.Tailnet:
                return PrivacyGo(Shell.Settings.Tailnet ? L("Connecté · Gérer", "Signed in · Manage") : L("Coupé · Gérer", "Off · Manage"), connection.Title, () =>
                {
                    Show("away");
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => Tailnet.Section.BringIntoView(), Avalonia.Threading.DispatcherPriority.Loaded);
                });
            case PrivacyControl.Discord:
                return PrivacyGo(Shell.Settings.Discord.Enabled ? L("Activé · Gérer", "On · Manage") : L("Coupé · Gérer", "Off · Manage"), connection.Title, () => Show("discord"));
            case PrivacyControl.AnimeLists:
                return PrivacyGo(Shell.AnimeConnected ? L("Activé · Gérer", "On · Manage") : L("Coupé · Gérer", "Off · Manage"), connection.Title, () => Show("anime"));
            case PrivacyControl.Maintenance when _tabButtons["care"].IsVisible:
                return PrivacyGo(L("Gérer", "Manage"), connection.Title, () => Show("care"));
            default:
                return null;
        }
    }

    private static Button PrivacyGo(string label, string name, Action go)
    {
        var button = SettingAction(label, go); button.HorizontalAlignment = HorizontalAlignment.Left; button.Margin = new Thickness(0, 10, 0, 0);
        Avalonia.Automation.AutomationProperties.SetName(button, label + " · " + name);
        return button;
    }
}
