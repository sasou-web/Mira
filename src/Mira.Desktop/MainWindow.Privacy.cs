using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>
/// Réglages → Confidentialité: every connection that leaves this PC, then those Jellyfin opens for Mira's features
/// (<see cref="Privacy"/> of Core, the Mac's too), each with where it goes, when, what it sends and how it stops: a
/// switch here for the update checks, else a button to the section that turns it on and off. Drawn each time the
/// section opens, so a switch changed elsewhere shows as it is.
/// </summary>
public partial class MainWindow
{
    private void ShowPrivacy()
    {
        PrivacySettings.Children.Clear();
        var connections = Privacy.Connections(PrivacyApp.Windows);
        PrivacySettings.Children.Add(SettingCard(Privacy.FromDevice(PrivacyApp.Windows), connections.Where(x => !x.FromServer).Select(PrivacyRow)));
        PrivacySettings.Children.Add(SettingCard(Privacy.FromServer, connections.Where(x => x.FromServer).Select(PrivacyRow).Prepend<UIElement>(SettingBody(SettingNote(Privacy.ServerNote)))));
        var details = new Button { Content = Privacy.DocumentLabel, Style = (Style)FindResource("Quiet"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        details.Click += (_, _) => OpenWebPage(Privacy.Document);
        PrivacySettings.Children.Add(details);
    }

    /// <summary>One connection: its name and to whom on the line, with its switch; what it sends, when, and how it stops, whole, under it.</summary>
    private SettingFold PrivacyRow(PrivacyConnection connection)
    {
        var control = PrivacyControlFor(connection);
        var facts = SettingBody(Fact(L("Vers", "To"), connection.To), Fact(L("Quand", "When"), connection.When), Fact(L("Envoie", "Sends"), connection.Sends), Fact(L("Pour l’arrêter", "To stop it"), connection.Stop),
            control is Button go ? go : null);
        var server = Uri.TryCreate(_client?.Connection.Server, UriKind.Absolute, out var address) ? address.Host : null;
        return new() { Title = connection.Title, State = SettingTexts.Destination(connection.Key, server), Extra = control as CheckBox, Content = SettingInside(facts) };
    }

    private TextBlock Fact(string label, string value)
    {
        var line = new TextBlock { Style = (Style)FindResource("SettingDescription"), Margin = new Thickness(0, 3, 0, 3) };
        line.Inlines.Add(new Run(label + " · ") { FontWeight = FontWeights.SemiBold });
        line.Inlines.Add(new Run(value));
        return line;
    }

    /// <summary>The switch of the row, or the button to its section; null when nothing in Mira stops it.</summary>
    private FrameworkElement? PrivacyControlFor(PrivacyConnection connection)
    {
        switch (connection.Control)
        {
            case PrivacyControl.Updates:
                // The same setting as « Mettre à jour automatiquement »: that switch changed, Réglages applies it as it does there.
                return PrivacySwitch(connection.Title, _settings.AutoUpdate, on => AutoUpdateCheck.IsChecked = on);
            case PrivacyControl.JellyfinReleases:
                return PrivacySwitch(connection.Title, _settings.JellyfinReleaseCheck, on =>
                {
                    _settings.JellyfinReleaseCheck = on;
                    if (!TrySaveSettings()) SetNotice(SettingsNotSaved);
                });
            case PrivacyControl.Tailscale when TailnetRow.Visibility == Visibility.Visible || _settings.Tailnet:
                return PrivacyGo(_settings.Tailnet ? L("Connecté · Gérer", "Signed in · Manage") : L("Coupé · Gérer", "Off · Manage"), connection.Title, () =>
                {
                    SelectSettingsTab("away");
                    Dispatcher.BeginInvoke(() => TailnetRow.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
                });
            case PrivacyControl.Downloads when _torlinkEnabled:
                return PrivacyGo(L("Gérer", "Manage"), connection.Title, () => SelectSettingsTab("torlink"));
            case PrivacyControl.GuestLinks when SharingSettingsNav.Visibility == Visibility.Visible:
                return PrivacyGo(L("Gérer", "Manage"), connection.Title, () => SelectSettingsTab("sharing"));
            case PrivacyControl.AnimeLists:
                return PrivacyGo(_animeLists?.Connected.Count > 0 ? L("Activé · Gérer", "On · Manage") : L("Coupé · Gérer", "Off · Manage"), connection.Title, () => SelectSettingsTab("anime"));
            case PrivacyControl.Discord:
                return PrivacyGo(_settings.Discord.Enabled ? L("Activé · Gérer", "On · Manage") : L("Coupé · Gérer", "Off · Manage"), connection.Title, () => SelectSettingsTab("discord"));
            case PrivacyControl.Maintenance when CareSettingsNav.Visibility == Visibility.Visible:
                return PrivacyGo(L("Gérer", "Manage"), connection.Title, () => SelectSettingsTab("care"));
            default:
                return null;
        }
    }

    private static CheckBox PrivacySwitch(string name, bool on, Action<bool> changed)
    {
        var box = new CheckBox { IsChecked = on, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(box, name);
        box.Click += (_, _) => changed(box.IsChecked == true);
        return box;
    }

    private Button PrivacyGo(string label, string name, Action go)
    {
        var button = SettingAction(label, go); button.HorizontalAlignment = HorizontalAlignment.Left; button.Margin = new Thickness(0, 10, 0, 0);
        AutomationProperties.SetName(button, label + " · " + name);
        return button;
    }
}
