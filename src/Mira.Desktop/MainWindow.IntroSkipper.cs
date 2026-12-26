using System.Windows;
using Mira.Core;

namespace Mira.Desktop;

// « Skip intro and credits »: Intro Skipper installed on Jellyfin by Mira for an administrator (IntroSkipperExtension),
// as « Missing episodes and air dates » installs TheTVDB's (MainWindow.Calendar.cs).
public partial class MainWindow
{
    /// <summary>The row being read, to read again once it is, and its button at work.</summary>
    private bool _introBusy, _introAgain, _introWorking;

    /// <summary>One of Jellyfin's extensions Mira installs, in a word, on its line.</summary>
    private static string ExtensionState(TvdbExtension.State state) => state switch
    {
        TvdbExtension.State.Active => SettingOn,
        TvdbExtension.State.Restart => L("Redémarrage attendu", "Restart needed"),
        _ => SettingOff
    };
    private static string SettingOn => L("Activé", "On");
    private static string SettingOff => L("Coupé", "Off");

    /// <summary>
    /// What the buttons of Intro Skipper and TheTVDB last said goes as Settings opens again, not while one is at work. Until
    /// then it stays, whatever reads the rows: Jellyfin back after the restart they asked for, both are read twice.
    /// </summary>
    private void ForgetExtensionRows()
    {
        if (!_introWorking) IntroStatus.Text = "";
        if (!_tvdbWorking) TvdbStatus.Text = "";
    }

    /// <summary>« Skip intro and credits », for an administrator: where Intro Skipper is, and the button that moves it on.</summary>
    /// <param name="said">What the button did, said at once and kept (<see cref="ForgetExtensionRows"/>); the row is then read again, even while it was being read.</param>
    private async Task ShowIntroSkipperAsync(string? said = null)
    {
        if (_demo || _client is not { } client) { IntroRow.Visibility = Visibility.Collapsed; return; }
        if (said is not null) IntroStatus.Text = said;
        if (_introBusy) { _introAgain |= said is not null; return; }
        _introBusy = true;
        try
        {
            if (!await IsAdministratorAsync(client) || await client.IntroSkipperStateAsync(_connectionLifetime.Token) is not { } state
                || state == TvdbExtension.State.Absent && IntroSkipperExtension.RepositoryFor(await client.ServerVersionAsync(_connectionLifetime.Token)) is null)
            { IntroRow.Visibility = Visibility.Collapsed; return; }
            if (!ReferenceEquals(client, _client)) return;
            IntroRow.Visibility = Visibility.Visible;
            IntroPrivacy.Text = IntroSkipperExtension.Privacy; IntroRow.State = ExtensionState(state);
            IntroButton.Visibility = Visibility.Visible; IntroButton.IsEnabled = !_introWorking;
            switch (state)
            {
                case TvdbExtension.State.Absent:
                    IntroState.Text = L("« Passer l’intro » et « Passer le générique » sur chaque épisode, même sans chapitres : Jellyfin les trouve lui-même en écoutant les épisodes de chaque saison, par l’extension Intro Skipper. La première fois, son processeur et ton disque travaillent des heures pour une grande bibliothèque, puis chaque nuit pour les nouveaux épisodes.", "“Skip intro” and “Skip credits” on every episode, even without chapters: Jellyfin finds them itself by listening to the episodes of each season, through the Intro Skipper plugin. The first time, its processor and your drive work for hours on a big library, then each night for new episodes.");
                    IntroButton.Content = L("Activer", "Turn on");
                    break;
                case TvdbExtension.State.Restart:
                    IntroState.Text = L("Intro Skipper est installée : Jellyfin la charge à son redémarrage.", "Intro Skipper is installed: Jellyfin loads it when it restarts.");
                    IntroButton.Content = L("Redémarrer Jellyfin", "Restart Jellyfin");
                    break;
                case TvdbExtension.State.Active:
                    var progress = await client.IntroAnalysisProgressAsync(_connectionLifetime.Token);
                    IntroState.Text = L("Activé.", "On.") + " " + (progress is { } share
                        ? L($"Jellyfin écoute tes épisodes ({share:P0}) : les boutons arrivent saison par saison.", $"Jellyfin is listening to your episodes ({share:P0}): the buttons arrive season by season.")
                        : L("Jellyfin écoute chaque nouvel épisode à son arrivée, et revoit la bibliothèque chaque nuit.", "Jellyfin listens to each new episode as it arrives, and goes over the library each night."));
                    IntroButton.Visibility = Visibility.Collapsed;
                    break;
                default:
                    IntroState.Text = L("Intro Skipper est désactivée dans le tableau de bord de Jellyfin (Extensions) : réactive-la là-bas.", "Intro Skipper is turned off in Jellyfin’s dashboard (Plugins): turn it back on there.");
                    IntroButton.Visibility = Visibility.Collapsed;
                    break;
            }
        }
        catch (OperationCanceledException) when (_connectionLifetime.IsCancellationRequested) { }
        // Jellyfin out of reach: the rest of the tab says so already; this comes back with it.
        catch (Exception ex) when (IsExpected(ex)) { }
        finally { _introBusy = false; if (_introAgain) { _introAgain = false; _ = ShowIntroSkipperAsync(); } }
    }

    /// <summary>
    /// Installs Intro Skipper when it isn't there, then restarts Jellyfin when nobody is watching, waits for it, and
    /// starts the first analysis (otherwise it would wait for the night).
    /// </summary>
    private async void Intro_Click(object sender, RoutedEventArgs e)
    {
        if (_client is not { } client || _introWorking) return;
        _introWorking = true; IntroButton.IsEnabled = false; IntroStatus.Text = "";
        try
        {
            if (await client.IntroSkipperStateAsync() == TvdbExtension.State.Absent)
            {
                IntroStatus.Text = L("Installation d’Intro Skipper…", "Installing Intro Skipper…");
                if (!await client.InstallIntroSkipperAsync())
                {
                    IntroStatus.Text = L("Jellyfin n’a pas pu l’installer : le catalogue d’Intro Skipper ne répond peut-être pas. Réessaie plus tard.", "Jellyfin couldn’t install it: Intro Skipper’s catalog may not be answering. Try again later.");
                    return;
                }
            }
            if ((await client.ViewersAsync()).Count > 0)
            {
                await ShowIntroSkipperAsync(L("Quelqu’un regarde sur Jellyfin en ce moment : redémarre-le quand ce sera fini.", "Someone is watching on Jellyfin right now: restart it once they’re done."));
                return;
            }
            IntroStatus.Text = L("Jellyfin redémarre…", "Jellyfin is restarting…");
            var loaded = await client.RestartToLoadAsync(client.IntroSkipperStateAsync, ct: _connectionLifetime.Token);
            if (!ReferenceEquals(client, _client)) return;
            if (!loaded)
            {
                await ShowIntroSkipperAsync(L("Jellyfin n’a pas encore chargé l’extension : réessaie dans un moment.", "Jellyfin hasn’t loaded the plugin yet: try again in a moment."));
                return;
            }
            await client.AnalyzeIntrosAsync();
            await ShowIntroSkipperAsync(L("Jellyfin écoute tes épisodes : « Passer l’intro » arrive saison par saison.", "Jellyfin is listening to your episodes: “Skip intro” arrives season by season."));
        }
        catch (OperationCanceledException) when (_connectionLifetime.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex)) { IntroStatus.Text = ServerError(ex); }
        finally { _introWorking = false; IntroButton.IsEnabled = true; }
    }
}
