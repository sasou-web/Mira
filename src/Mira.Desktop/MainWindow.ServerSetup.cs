using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Mira.Core;
using Mira.Desktop.Services;
using Mira.Desktop.Views;

namespace Mira.Desktop;

/// <summary>"Installer Jellyfin sur ce PC": the server, its Films / Séries / Animes folders and its first-run wizard, then the connection.</summary>
public partial class MainWindow
{
    private bool _serverSetupBusy;
    private void ServerSetupOpen_Click(object sender, RoutedEventArgs e) => ShowServerSetup(true);
    private void ServerSetupBack_Click(object sender, RoutedEventArgs e) => ShowServerSetup(false);
    private void ShowServerSetup(bool show)
    {
        if (_serverSetupBusy) return;
        if (show)
        {
            if (SetupFolderBox.Text.Trim().Length == 0) SetupFolderBox.Text = MediaFolders.DefaultRoot;
            if (SetupUserBox.Text.Trim().Length == 0 && JellyfinSetup.IsValidUserName(Environment.UserName)) SetupUserBox.Text = Environment.UserName;
            SetupStatus.Text = ""; ShowSetupPassword();
        }
        LoginPanel.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        ServerSetupPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Motion.Reveal(show ? ServerSetupPanel : LoginPanel, Motion.Normal, 8);
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (show) (SetupUserBox.Text.Length == 0 ? SetupUserBox : (UIElement)SetupPasswordBox).Focus(); else FocusLogin();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }
    /// <summary>The sign-in form rather than the setup left open earlier; an installation still running keeps its panel.</summary>
    private void ShowSignInForm()
    {
        if (_serverSetupBusy) return;
        LoginPanel.Visibility = Visibility.Visible; ServerSetupPanel.Visibility = Visibility.Collapsed;
    }
    private void SetupFolderBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L("Dossier des vidéos (Mira y crée Films, Séries et Animes)", "Videos folder (Mira creates Movies, Shows and Anime in it)") };
        if (Directory.Exists(SetupFolderBox.Text.Trim())) dialog.InitialDirectory = SetupFolderBox.Text.Trim();
        if (dialog.ShowDialog(this) == true) SetupFolderBox.Text = dialog.FolderName;
    }
    private void ServerSetup_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !SetupStartButton.IsEnabled) return;
        e.Handled = true; ServerSetupStart_Click(SetupStartButton, new());
    }
    private async void ServerSetupStart_Click(object sender, RoutedEventArgs e) => await RunServerSetupAsync();
    private async Task RunServerSetupAsync()
    {
        if (_serverSetupBusy) return;
        var user = SetupUserBox.Text.Trim(); var password = SetupPasswordBox.Password; var root = SetupFolderBox.Text.Trim();
        if (!JellyfinSetup.IsValidUserName(user)) { SetupStatus.Text = L("Nom d’utilisateur : lettres, chiffres, espaces et - _ ' . @ +.", "Username: letters, digits, spaces and - _ ' . @ +."); SetupUserBox.Focus(); return; }
        if (JellyfinSetup.PasswordRefusal(password) is { } weak) { SetupStatus.Text = weak; SetupPasswordBox.Focus(); return; }
        if (MediaFolders.Refusal(root) is { } refusal) { SetupStatus.Text = refusal; SetupFolderBox.Focus(); return; }
        SetServerSetupBusy(true);
        var server = JellyfinSetup.LocalServer; var started = DateTimeOffset.Now.AddMinutes(-1); RunningInstaller? installer = null;
        try
        {
            SetupStatus.Text = L("Recherche de Jellyfin…", "Looking for Jellyfin…");
            var probe = await JellyfinSetup.ProbeAsync(server);
            if (probe.Answer == ServerAnswer.Other)
                throw new InstallException(L("Un autre programme utilise le port 8096, celui de Jellyfin : ferme-le, puis réessaie.", "Another program is using port 8096, Jellyfin’s port: close it, then try again."));
            var state = probe.State;
            if (state is null)
            {
                // An existing Jellyfin, even stopped, is never installed over: it holds someone's library.
                var existing = JellyfinInstaller.IsInstalled(); var installed = false;
                if (!existing && probe.Answer == ServerAnswer.Nothing)
                {
                    if (JellyfinSetup.PortInUse(server.Port))
                        throw new InstallException(L("Le port 8096, celui de Jellyfin, est déjà pris : ferme le programme qui l’utilise, puis réessaie.", "Port 8096, Jellyfin’s port, is already taken: close the program using it, then try again."));
                    var version = JellyfinServerPackage.Current.Version; SetupStatus.Text = L($"Téléchargement de Jellyfin {version}…", $"Downloading Jellyfin {version}…");
                    installer = await JellyfinInstaller.StartAsync(_profile.DirectoryPath, new Progress<double>(p => SetupStatus.Text = p < 1
                        ? L($"Téléchargement de Jellyfin {version}… {Math.Floor(p * 100):0} %", $"Downloading Jellyfin {version}… {Math.Floor(p * 100):0}%")
                        : L("Accepte l’autorisation de Windows.", "Accept Windows’ permission prompt.")));
                    // "Could not start the Jellyfin Server service" can come while the service does start ("nssm start" gives
                    // up before it runs; seen on a real PC), and its window then waits, often behind Mira: once installed,
                    // whether Jellyfin answers is what counts, and the setup goes on without that window's answer.
                    SetupStatus.Text = L("Installation de Jellyfin…", "Installing Jellyfin…"); var shown = false; var waiting = true;
                    var wait = await JellyfinSetup.AwaitInstallerAsync(installer.Exited, server, new Progress<int>(_ =>
                    {
                        // Reported on this thread, maybe after the wait: then the status says the next step.
                        if (shown || !waiting || !installer.HasWindow) return;
                        shown = true; installer.BringForward();
                        SetupStatus.Text = L("L’installateur de Jellyfin affiche un message : si c’est « Could not start the Jellyfin Server service », choisis Ignorer. Mira attend ensuite que Jellyfin réponde.", "Jellyfin’s installer shows a message: if it’s “Could not start the Jellyfin Server service”, choose Ignore. Mira then waits for Jellyfin to answer.");
                    }));
                    waiting = false; state = wait.State;
                    if (state is null && wait.ExitCode != 0 && !JellyfinInstaller.IsInstalled())
                        throw new InstallException(L($"L’installateur de Jellyfin s’est arrêté sans terminer (code {wait.ExitCode}).", $"Jellyfin’s installer stopped before finishing (code {wait.ExitCode}).") + LoggedCause(started, orWhere: false));
                    installed = true;
                }
                if (state is null)
                {
                    SetupStatus.Text = existing && probe.Answer == ServerAnswer.Nothing ? L("Jellyfin est déjà installé : attente de son démarrage…", "Jellyfin is already installed: waiting for it to start…") : L("Démarrage de Jellyfin…", "Starting Jellyfin…");
                    try { state = await JellyfinSetup.WaitAsync(server, existing && probe.Answer == ServerAnswer.Nothing ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(3)); }
                    catch (InstallException)
                    {
                        // A Jellyfin found installed may have failed at the PC's start, well before this attempt.
                        throw new InstallException(installed
                            ? L("Jellyfin est installé mais ne démarre pas : redémarre le PC, puis réessaie.", "Jellyfin is installed but doesn’t start: restart the PC, then try again.") + LoggedCause(started)
                            : L("Jellyfin est installé mais ne répond pas : lance « Jellyfin Server » depuis le menu Démarrer, puis réessaie.", "Jellyfin is installed but isn’t answering: launch “Jellyfin Server” from the Start menu, then try again.") + LoggedCause(DateTimeOffset.Now.AddDays(-1)));
                    }
                }
            }
            if (state.WizardCompleted)
            {
                // Set up earlier, by its own page or another install: its account is the one to use.
                _serverSetupBusy = false; ShowServerSetup(false);
                ServerBox.Text = server.AbsoluteUri.TrimEnd('/'); UsernameBox.Text = user;
                LoginError.Text = L("Jellyfin est déjà installé sur ce PC : connecte-toi avec ton compte.", "Jellyfin is already installed on this PC: sign in with your account.");
                return;
            }
            SetupStatus.Text = L("Création des dossiers…", "Creating the folders…");
            var folders = MediaFolders.Under(root);
            // The service reads the folders as Network Service: granted before Jellyfin is asked to add them.
            await Task.Run(() => { folders.Create(); folders.AllowJellyfinService(); });
            SetupStatus.Text = L("Configuration…", "Configuring…");
            await JellyfinSetup.ConfigureAsync(server, user, password, folders);
            SetupStatus.Text = L("Connexion…", "Signing in…");
            Connection connection;
            using (var client = new JellyfinClient(new(server.AbsoluteUri, "", user, "", _profile.DeviceId))) connection = _profile.Continue(await client.LoginAsync(user, password));
            _profile.SaveConnection(connection); SetupPasswordBox.Clear();
            // The installation's card stays until Mira opens: the sign-in form in between said « No Jellyfin found », its
            // search from before the installation (seen by a newcomer, 2026-12-27).
            _serverSetupBusy = false;
            await ActivateConnectionAsync(connection);
            ShowSignInForm();
            // The previews the light way, before the first night: the care of Jellyfin looks only every 6 hours.
            if (OwnClient is { } admin) { try { await MakePreviewsAsync(admin, _connectionLifetime.Token); } catch (Exception ex) when (IsExpected(ex)) { } }
            // On the page of the folders: what is left to do is to put a film in one (seen by a newcomer, 2026-12-27).
            OpenGuide(L("Jellyfin est prêt. Range tes fichiers dans ces dossiers : ils apparaissent dans Mira en quelques minutes, avec leurs affiches.", "Jellyfin is ready. Put your files in these folders: they show up in Mira within a few minutes, with their posters."), topic: "videos");
            if (installer is { Running: true }) InstallerStillAsking(installer);
        }
        catch (Exception ex) when (ex is InstallException or UserInputException) { SetupFailed(ex.Message, installer); }
        catch (Exception ex) when (IsExpected(ex)) { SetupFailed(Friendly(ex), installer); }
        finally { SetServerSetupBusy(false); }
    }
    private static string InstallerAsks => L("L’installateur de Jellyfin attend encore une réponse : dans sa fenêtre « Could not start the Jellyfin Server service », choisis Ignorer. Jellyfin fonctionne déjà.", "Jellyfin’s installer is still waiting for an answer: in its “Could not start the Jellyfin Server service” window, choose Ignore. Jellyfin is already running.");
    /// <summary>
    /// The installer's message box left waiting while Jellyfin runs: brought in front of Mira to be answered, and said
    /// until it ends.
    /// </summary>
    private void InstallerStillAsking(RunningInstaller installer)
    {
        SetNotice(InstallerAsks, null, null, sticky: true);
        installer.BringForward();
        _ = HideOnceEndedAsync();
        async Task HideOnceEndedAsync()
        {
            try { await installer.Exited; } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            if (NoticeText.Text == InstallerAsks) HideNotice();
        }
    }
    /// <summary>Why Jellyfin stopped, from its own log since <paramref name="since"/>; otherwise where that log is, or nothing.</summary>
    private static string LoggedCause(DateTimeOffset since, bool orWhere = true)
    {
        var folder = Path.Combine(JellyfinInstaller.DataFolder(), "log");
        return JellyfinLog.LastFatal(folder, since) is { } cause ? L($" Jellyfin indique : « {cause} ».", $" Jellyfin says: “{cause}”.") : orWhere ? L($" Son journal est dans {folder}.", $" Its log is in {folder}.") : "";
    }
    /// <summary>
    /// Shown in the setup panel, and as a notice when the library was reopened during the installation; with the
    /// installer's message box when it still waits, for it holds the next attempt (one installer at a time).
    /// </summary>
    private void SetupFailed(string message, RunningInstaller? installer = null)
    {
        if (installer is { Running: true }) { message += " " + InstallerAsks; installer.BringForward(); }
        SetupStatus.Text = message;
        if (LoginOverlay.Visibility != Visibility.Visible) SetNotice(L("Installation de Jellyfin : ", "Jellyfin installation: ") + message);
    }
    private void SetServerSetupBusy(bool busy)
    {
        _serverSetupBusy = busy;
        foreach (UIElement control in new UIElement[] { SetupFolderBox, SetupFolderBrowse, SetupUserBox, SetupPasswordBox, SetupBackButton }) control.IsEnabled = !busy;
        SetupStartText.Text = busy ? L("Installation…", "Installing…") : L("Installer", "Install");
        ShowSetupPassword();
    }
    private void SetupPassword_Changed(object sender, RoutedEventArgs e) => ShowSetupPassword();
    /// <summary>
    /// The administrator's password while it is typed: a step of the meter for each fifth of the 10 signs asked, amber
    /// until there, green after; « Install » waits for it (ogsas 2026-11-20, maquette « mot de passe à l'installation »).
    /// </summary>
    private void ShowSetupPassword()
    {
        var password = SetupPasswordBox.Password; var enough = JellyfinSetup.LongEnough(password);
        var steps = enough ? 5 : JellyfinSetup.Signs(password) * 5 / JellyfinSetup.MinPasswordLength;
        var (on, off) = (Palette.Get(enough ? "Success" : "Warning"), Palette.Get("Line"));
        for (var i = 0; i < SetupPasswordMeter.Children.Count; i++) ((System.Windows.Controls.Border)SetupPasswordMeter.Children[i]).Background = i < steps ? on : off;
        SetupPasswordHint.Text = JellyfinSetup.PasswordHint(password);
        SetupPasswordGood.Visibility = enough ? Visibility.Visible : Visibility.Collapsed;
        SetupStartButton.IsEnabled = !_serverSetupBusy && enough;
    }
}
