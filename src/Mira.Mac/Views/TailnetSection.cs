using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Mira.Core.Tailscale;
using Mira.Mac.Services;
using static Mira.Core.Lang;
using static Mira.Mac.Views.SettingUi;

namespace Mira.Mac.Views;

/// <summary>
/// « Tailscale intégré » in the settings, as in Réglages → Jellyfin on Windows: where the node is and how Mira reaches
/// Jellyfin, what it is for and what Tailscale sees of it, then the buttons that fit (sign in or its page again, try
/// again, approve in the console, sign out), and the command that lets a node Gatekeeper holds run. Drawn again each
/// time the node changes while it shows.
/// </summary>
public sealed class TailnetSection
{
    private readonly BuiltInTailscale _tailscale;
    private readonly Mira.Core.PlayerSettings _settings;
    private readonly TextBlock _state = new() { FontSize = 13, LineHeight = 19, Foreground = Ui.TextSecondary, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _way = SettingNote("", top: 4);
    private readonly TextBlock _said = SettingSaid();
    private readonly TextBlock _outage = SettingNote(TailnetText.Outage, top: 12);
    private readonly Button _signIn, _signOut, _console, _copy;
    private readonly WrapPanel _outageButtons;

    public SettingFold Section { get; }
    /// <summary>What the last press said, under the line whether it is unfolded or not.</summary>
    public Control Said { get; }

    public TailnetSection(MainWindow shell)
    {
        _tailscale = shell.Tailnet; _settings = shell.Settings;
        _signIn = SettingAction(TailnetText.SignIn, () => _ = _tailscale.SignInAsync());
        _signOut = SettingAction(TailnetText.SignOut, () => _ = _tailscale.SignOutAsync());
        _console = Ui.Action(TailnetText.Console, "globe", "", BuiltInTailscale.OpenConsole);
        _copy = Ui.Action(L("Copier la commande", "Copy the command"), "link", "", () => _ = CopyAsync(shell, TailnetExecutable.Command,
            L("Commande copiée : colle-la dans le Terminal, puis relance Mira.", "Command copied: paste it in Terminal, then open Mira again.")));
        Avalonia.Automation.AutomationProperties.SetLiveSetting(_state, Avalonia.Automation.AutomationLiveSetting.Polite);
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0), Children = { _console, _copy } };
        foreach (var button in buttons.Children) button.Margin = new Thickness(0, 4, 10, 4);
        // On a tailnet that doesn't let it start during an outage of Tailscale: the optional setting, gone once the policy
        // has it or once hidden.
        var copyOutage = Ui.Action(TailnetText.CopyOutage, "link", "", () => _ = CopyAsync(shell, TailnetText.OutageSetting, TailnetText.OutageCopied));
        var policy = Ui.Action(TailnetText.OpenPolicy, "globe", "", () => Updates.Open(new Uri(Mira.Core.TailscaleNode.Policy)));
        var hide = Ui.Action(TailnetText.HideOutage, null, "", () =>
        {
            _settings.TailnetOutageHidden = true;
            try { shell.Profile.SaveSettings(_settings); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Render();
        });
        _outageButtons = new WrapPanel { Children = { copyOutage, policy, hide } };
        foreach (var button in _outageButtons.Children) button.Margin = new Thickness(0, 4, 10, 4);
        Section = new()
        {
            Key = "away-you", Extra = SettingActions(_signIn, _signOut),
            Content = SettingInside(SettingBody(_state, _way, SettingNote(TailnetText.Purpose + " " + TailnetText.Privacy, top: 10), _outage, _outageButtons, buttons)),
        };
        Said = SettingJoined(_said);
        Section.IsVisible = _tailscale.Offered;
        if (!_tailscale.Offered) return;
        Render();
        // While Réglages shows it (not while the page waits behind a title opened from it): the Tailscale app read again
        // each time it comes back.
        Page.WhileShown(Section, shown =>
        {
            if (!shown) { _tailscale.Changed -= Render; return; }
            _tailscale.Changed += Render; _ = _tailscale.ReadAppAsync(); Render();
        });
    }

    /// <summary>The button's label, which VoiceOver reads too.</summary>
    private static void Label(Button button, string text)
    {
        if (button.Content is StackPanel content && content.Children.OfType<TextBlock>().FirstOrDefault() is { } label) label.Text = text;
        else button.Content = text;
        Avalonia.Automation.AutomationProperties.SetName(button, text);
    }

    /// <summary>The node as it is now: its line, the way to Jellyfin, what was last said, and the buttons that fit.</summary>
    private void Render()
    {
        var tailnet = _tailscale.Current; var helper = tailnet?.Helper ?? TailnetHelper.Off; var state = tailnet?.State;
        var signedIn = _settings.Tailnet; var signingIn = tailnet?.SigningIn == true; var page = tailnet?.Page;
        // The Tailscale app connected here (often Jellyfin's Mac): said, rather than « Pas connecté ».
        _state.Text = _tailscale.AppHere && !signedIn && !signingIn ? TailnetText.AppHere : _tailscale.Line();
        _way.Text = _tailscale.Way() is { } way ? TailnetText.Path(way) : "";
        _way.IsVisible = _way.Text.Length > 0;
        _said.Text = _tailscale.Said == _state.Text ? "" : _tailscale.Said;
        var stopped = signedIn && helper is TailnetHelper.Off or TailnetHelper.Stopped or TailnetHelper.Failed or TailnetHelper.Restarting;
        var needsLogin = state is TailnetStates.NeedsLogin or TailnetStates.Expired;
        Label(_signIn, signingIn && page is not null ? TailnetText.ReopenPage : stopped ? TailnetText.Retry : TailnetText.SignIn);
        _signIn.IsEnabled = !signingIn || page is not null;
        _signIn.IsVisible = tailnet?.Problem is null && (!signedIn || signingIn || needsLogin || stopped) && state != TailnetStates.MachineAuth;
        // On the line: in, off, or what is happening when it is neither; the whole of it is under the line.
        var running = signedIn && state == TailnetStates.Running; var idle = !signedIn && !signingIn && tailnet?.Problem is null;
        Section.State = running ? L("Connecté", "Signed in") : idle ? _tailscale.AppHere ? L("Par l’app Tailscale", "Through the Tailscale app") : SettingOff : "";
        Section.About = running || idle ? Mira.Core.SettingTexts.Of("away-you", mac: true).About : _state.Text ?? "";
        Section.Dot = running || idle && _tailscale.AppHere ? Ui.Success : needsLogin || tailnet?.Problem is not null || stopped && helper != TailnetHelper.Restarting ? Ui.Warning : null;
        _signOut.IsVisible = signedIn;
        _signOut.IsEnabled = !_tailscale.SigningOut;
        _console.IsVisible = signedIn || state == TailnetStates.MachineAuth;
        // Held by Gatekeeper: its command, to paste in Terminal (TailnetExecutable.Blocked says it in the line above).
        _copy.IsVisible = helper == TailnetHelper.Failed && TailnetExecutable.Blocked() is not null;
        _outage.IsVisible = _outageButtons.IsVisible = tailnet?.AsksOutageCache == true && !_settings.TailnetOutageHidden;
    }

    /// <summary>What the section shows (the checks): its line, the way to Jellyfin, and which of its buttons.</summary>
    public (bool Visible, string State, string Way, bool SignIn, bool SignOut) Shown =>
        (Section.IsVisible, _state.Text ?? "", _way.IsVisible ? _way.Text ?? "" : "", _signIn.IsVisible, _signOut.IsVisible);

    private async Task CopyAsync(Visual visual, string text, string copied)
    {
        if (TopLevel.GetTopLevel(visual)?.Clipboard is not { } clipboard) { _tailscale.Show(L("Copie impossible ici.", "Can’t copy here.")); return; }
        await clipboard.SetTextAsync(text);
        _tailscale.Show(copied);
    }
}
