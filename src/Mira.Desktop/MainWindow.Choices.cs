using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using Mira.Core;

namespace Mira.Desktop;

/// <summary>
/// « Tes choix gardés sur ton Jellyfin » (<see cref="AccountChoices"/>): the languages, the intros, the tracks of each series
/// and the titles removed from « Continuer à regarder » follow the account to its other devices, and come from them.
/// </summary>
public partial class MainWindow
{
    // A change here goes a moment later (several together go at once); the window coming forward brings what changed elsewhere.
    private readonly DispatcherTimer _choicesSoon = new() { Interval = TimeSpan.FromSeconds(2) };
    private DateTimeOffset _choicesAsked = DateTimeOffset.MinValue;
    private bool _choicesBusy, _choicesAgain;
    private void InitializeChoices()
    {
        _choicesSoon.Tick += async (_, _) => { _choicesSoon.Stop(); await SyncChoicesAsync(); };
        Activated += (_, _) => { if (DateTimeOffset.UtcNow - _choicesAsked > TimeSpan.FromMinutes(1)) ChoicesChanged(); };
    }
    /// <summary>Something kept on Jellyfin changed here, or may have changed elsewhere: Mira and Jellyfin compare them shortly.</summary>
    private void ChoicesChanged()
    {
        if (_demo || OwnClient is null || _store is null) return;
        _choicesSoon.Stop(); _choicesSoon.Start();
    }
    /// <summary>
    /// The account just opened takes its own languages and intros, before anything is compared with its Jellyfin: the
    /// ones here may be another profile's (<see cref="AccountChoices.Open"/>). Réglages open behind the sign-in shows
    /// them too, or leaving it would write back those of the account before.
    /// </summary>
    private void OpenChoices(string account, JsonObject? kept)
    {
        if (!AccountChoices.Open(_settings, account, kept)) return;
        if (SettingsOverlay.Visibility == Visibility.Visible)
        {
            _settingsBusy = true;
            AudioLanguageBox.Text = _settings.AudioLanguage; SubtitleLanguageBox.Text = _settings.SubtitleLanguage; AutoSkipCheck.IsChecked = _settings.AutoSkip;
            ShowLanguageChoices();
            _settingsBusy = false;
            LanguageChoice_Changed(this, null!);
        }
        TrySaveSettings();
    }
    /// <summary>The account is left before the next sync: what was just changed is noted as its own, and goes to Jellyfin at its next opening.</summary>
    private async Task KeepChoicesAsync()
    {
        if (OwnClient is not { } client || _store is not { } store) return;
        // Changed on Réglages a moment ago, not applied yet.
        AutoSaveSettings();
        // Jellyfin being asked right now is no reason to lose what was chosen since: that sync ends with the session.
        var waiting = _choicesSoon.IsEnabled || _choicesAgain; _choicesSoon.Stop();
        if (waiting && AccountChoices.Of(_settings, client.Connection.UserId) is { } choices) await Task.Run(() => TryCache(() => AccountChoices.Keep(store, choices)));
    }
    private async Task SyncChoicesAsync()
    {
        if (_demo || _closing || OwnClient is not { } client || _store is not { } store) return;
        if (_choicesBusy) { _choicesAgain = true; return; }
        _choicesBusy = true; _choicesAsked = DateTimeOffset.UtcNow;
        try
        {
            var update = await AccountChoices.SyncAsync(client, store, () => AccountChoices.Of(_settings, client.Connection.UserId), _connectionLifetime.Token);
            if (ReferenceEquals(client, _client) && !_closing) UseChoices(update);
        }
        // Jellyfin or the disk not answering now: what changed here keeps its time for the next try.
        catch (Exception ex) when (IsExpected(ex)) { }
        // The account changed or Mira is quitting between two of its requests: its client is gone, nothing to sync to.
        catch (ObjectDisposedException) when (!ReferenceEquals(client, _client) || _closing) { }
        finally
        {
            _choicesBusy = false;
            if (_choicesAgain) { _choicesAgain = false; ChoicesChanged(); }
        }
    }
    private void UseChoices(AccountChoices.Update update)
    {
        if (update.SettingsChanged)
        {
            // The settings page open shows what closing it saves: what came from Jellyfin shows there too, unless it was
            // changed on the page meanwhile (that change is newer, and goes to Jellyfin once saved).
            var page = SettingsOverlay.Visibility == Visibility.Visible;
            _settingsBusy = true;
            if (update.AudioLanguage is { } audio)
            {
                if (page && AudioLanguageBox.Text.Trim() == _settings.AudioLanguage) AudioLanguageBox.Text = audio;
                _settings.AudioLanguage = audio;
            }
            if (update.SubtitleLanguage is { } subtitles)
            {
                if (page && SubtitleLanguageBox.Text.Trim() == _settings.SubtitleLanguage) SubtitleLanguageBox.Text = subtitles;
                _settings.SubtitleLanguage = subtitles;
            }
            if (update.AutoSkip is { } skip)
            {
                if (page && (AutoSkipCheck.IsChecked == true) == _settings.AutoSkip) AutoSkipCheck.IsChecked = skip;
                _settings.AutoSkip = skip;
            }
            if (page) ShowLanguageChoices();
            _settingsBusy = false;
            if (page) LanguageChoice_Changed(this, null!);
            TrySaveSettings();
        }
        if (update.Hidden is { } hidden) { _catalog.HiddenResume = hidden; RenderLibrary(); }
    }
}
