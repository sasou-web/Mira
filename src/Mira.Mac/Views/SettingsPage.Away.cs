using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Mira.Core;
using Mira.Core.Family;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

/// <summary>
/// « Loin de chez toi », as on Windows (MainWindow.Away.cs there; ogsas, 2026-11-20, maquette A
/// « En tête de liste »): the state of watching away from home on top of its page and beside its name in the list.
/// </summary>
public sealed partial class SettingsPage
{
    private SettingLine? _awaySummary;
    private Control? _awayStart;
    private Button? _awayInstall;

    /// <summary>The state on top of « Loin de chez toi » with « Vérifier à nouveau »; before anything is set up, what it brings and its one button instead.</summary>
    private Control AwaySummary()
    {
        _awayInstall = SettingAction(AwayFromHome.Install, () => Updates.Open(new Uri(TailscaleNode.DownloadMac)));
        _awayInstall.IsVisible = false;
        _awaySummary = new()
        {
            Least = 69, IsVisible = false, SearchWords = "tailscale",
            Control = Ui.Row(8, _awayInstall, SettingAction(L("Vérifier à nouveau", "Check again"), () => { _ = Shell.Tailnet.ReadAppAsync(); _ = Shell.ReadAwayAsync(again: true); })),
        };
        _awayStart = SettingEmpty("globe", L("Regarder quand tu n’es pas chez toi", "Watch when you’re not at home"), L("Mira te guide, une seule fois. Il faut un compte Tailscale gratuit.", "Mira guides you, once. You need a free Tailscale account."), Mira.Core.Family.HomeGuide.SetUp, () => { Family.StartGuide(); ShowAway(); });
        _awayStart.IsVisible = false;
        var top = new StackPanel { Children = { _awayStart, SettingCard("", _awaySummary) } };
        Page.WhileShown(top, shown => { if (shown) { Shell.AwayChanged += ShowAway; ShowAway(); _ = Shell.ReadAwayAsync(again: true); } else Shell.AwayChanged -= ShowAway; });
        return top;
    }

    /// <summary>Where away from home stands, wherever it shows in Réglages.</summary>
    private void ShowAway()
    {
        var away = Shell.AwayNow;
        if (_awaySummary is not null && _awayStart is not null)
        {
            // Jellyfin on this Mac without the Tailscale app: that first, said by the line; the guide comes after.
            var start = away.Level == AwayLevel.Off && Family.CanStartGuide && !Shell.TailscaleAppMissing;
            _awayStart.IsVisible = start;
            _awaySummary.IsVisible = !start && away.Level != AwayLevel.Unknown;
            _awaySummary.Title = away.Title; _awaySummary.About = away.Text;
            if (_awayInstall is not null) _awayInstall.IsVisible = away.Title == AwayFromHome.InstallTitle;
            _awaySummary.Lead = new Icon(away.Level == AwayLevel.Ready ? "check" : "info", 20) { Foreground = Dot(away) ?? Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
            Family.ShowAwayCard(!start);
        }
        TellPeople();
    }

    private static IBrush? Dot(AwayState away) => away.Level switch { AwayLevel.Ready => Ui.Success, AwayLevel.Attention or AwayLevel.Off => Ui.Warning, _ => null };

    /// <summary>The home's profiles and the state of « Loin de chez toi », beside their names in the list.</summary>
    private void MarkPeople() => Page.WhileShown(_settingsList, shown => { if (shown) { Shell.AwayChanged += TellPeople; TellPeople(); _ = Shell.ReadAwayAsync(); } else Shell.AwayChanged -= TellPeople; });
    private void TellPeople()
    {
        var away = Shell.AwayNow;
        Mark("away", null, Dot(away), away.Level == AwayLevel.Unknown ? null : away.Word);
        Mark("family", Shell.AwayFamily is { } family ? family.Profiles.Count(x => x.Offered).ToString(Lang.Culture) : null, null, null);
    }
}
