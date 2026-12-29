using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Mira.Core;
using Mira.Desktop.Views;

namespace Mira.Desktop;

// « Sous-titres gardés sur Jellyfin » in the player (JellyfinSubtitles): a file loaded with « Charger un fichier… » is
// kept on Jellyfin while « Garder sur Jellyfin », under it, is on, which every device then offers; « Chercher des sous-titres… », shown only when Jellyfin has a
// subtitle extension, says what leaves the server, asks it, keeps the one picked and plays it.
public partial class MainWindow
{
    private (JellyfinClient Client, Task<IReadOnlyList<string>> Providers)? _subtitleProviders;
    /// <summary>The search on screen: an answer for an earlier one (another language, another title) is dropped.</summary>
    private int _subtitleSearch;
    private string _subtitleLanguage = "";
    private bool _keepingSubtitle;

    /// <summary>Jellyfin's subtitle extensions, asked once per account (again after a failure); none in the demo.</summary>
    private Task<IReadOnlyList<string>> SubtitleProvidersAsync()
    {
        if (_demo || _client is not { } client) return Task.FromResult<IReadOnlyList<string>>([]);
        if (_subtitleProviders is { } known && known.Client == client && !known.Providers.IsFaulted) return known.Providers;
        var providers = client.SubtitleProvidersAsync(_connectionLifetime.Token);
        _subtitleProviders = (client, providers);
        return providers;
    }
    /// <summary>« Chercher… » beside « Charger un fichier… », once Jellyfin says it has an extension to ask.</summary>
    private async Task ShowSubtitleSearchAsync()
    {
        SubtitleSearchButton.Visibility = Visibility.Collapsed;
        var generation = _playGeneration;
        IReadOnlyList<string> providers;
        try { providers = await SubtitleProvidersAsync(); }
        catch (Exception e) when (IsExpected(e)) { return; }
        if (generation == _playGeneration && _session.Item is not null && providers.Count > 0) SubtitleSearchButton.Visibility = Visibility.Visible;
    }

    private void SubtitleSearch_Click(object sender, RoutedEventArgs e)
    {
        TracksMenu.Visibility = Visibility.Collapsed; SubtitleSearchMenu.Visibility = Visibility.Visible;
        var languages = JellyfinSubtitles.SearchLanguages(_settings.SubtitleLanguage);
        if (!languages.Contains(_subtitleLanguage)) _subtitleLanguage = languages[0];
        SubtitleLanguageList.Children.Clear();
        _menuBuilding = true;
        try
        {
            foreach (var code in languages)
            {
                var name = PlayerText.Language(code) ?? code;
                var chip = new ChoiceButton { Style = (Style)FindResource("PlayerSpeedChoice"), GroupName = "subtitle-language", Content = name, MinWidth = 96, IsChecked = code == _subtitleLanguage };
                AutomationProperties.SetName(chip, L("Sous-titres en " + name.ToLower(Culture), "Subtitles in " + name));
                chip.Checked += (_, _) => { if (!_menuBuilding) _ = SearchSubtitlesAsync(code); };
                SubtitleLanguageList.Children.Add(chip);
            }
        }
        finally { _menuBuilding = false; }
        _ = SearchSubtitlesAsync(_subtitleLanguage);
        Dispatcher.BeginInvoke(() => SubtitleLanguageList.Children.OfType<RadioButton>().FirstOrDefault(x => x.IsChecked == true)?.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }
    private void SubtitleSearchBack_Click(object sender, RoutedEventArgs e)
    {
        ++_subtitleSearch;
        SubtitleSearchMenu.Visibility = Visibility.Collapsed; TracksMenu.Visibility = Visibility.Visible;
        CurrentMenuChoice()?.Focus();
    }
    /// <summary>What Jellyfin's extension finds in this language, the version of this very file first.</summary>
    private async Task SearchSubtitlesAsync(string language)
    {
        if (_client is not { } client || _session.Item is not { } item) return;
        _subtitleLanguage = language;
        var search = ++_subtitleSearch;
        SubtitleResultList.Children.Clear();
        SubtitleSearchStatus.Text = L("Recherche…", "Searching…");
        try
        {
            SubtitleSearchPrivacy.Text = JellyfinSubtitles.Privacy(await SubtitleProvidersAsync());
            var found = await client.SearchSubtitlesAsync(item.Id, language, _connectionLifetime.Token);
            if (search != _subtitleSearch) return;
            SubtitleSearchStatus.Text = found.Count > 0 ? "" : L($"Aucun sous-titre trouvé en {(PlayerText.Language(language) ?? language).ToLower(Culture)}.", $"No subtitles found in {PlayerText.Language(language) ?? language}.");
            foreach (var subtitle in found.Take(40)) SubtitleResultList.Children.Add(SubtitleResultRow(subtitle));
        }
        catch (Exception e) when (IsExpected(e)) { if (search == _subtitleSearch) SubtitleSearchStatus.Text = SubtitleError(e); }
        SubtitleSearchStatus.Visibility = SubtitleSearchStatus.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private static string SubtitleError(Exception e) =>
        e is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } ? JellyfinSubtitles.KeptText(SubtitleKept.Refused, null) : Friendly(e);
    private Button SubtitleResultRow(RemoteSubtitle subtitle)
    {
        var (label, details) = JellyfinSubtitles.Describe(subtitle);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = details, FontSize = 11.5, Foreground = Palette.Get("Faint"), Margin = new Thickness(0, 1, 0, 0), TextWrapping = TextWrapping.Wrap });
        var content = new DockPanel();
        var icon = new Icon { Kind = "subtitles", Width = 15, Height = 15, Margin = new Thickness(1, 0, 11, 0), Foreground = Palette.Get("TextBody") };
        DockPanel.SetDock(icon, Dock.Left); content.Children.Add(icon); content.Children.Add(text);
        var row = new Button { Style = (Style)FindResource("PlayerMenuItem"), Content = content, ToolTip = label.Length > 40 ? label : null };
        AutomationProperties.SetName(row, L($"Garder sur Jellyfin : {label}, {details}", $"Keep on Jellyfin: {label}, {details}"));
        row.Click += (_, _) => _ = KeepFoundSubtitleAsync(subtitle);
        return row;
    }
    /// <summary>
    /// The subtitle picked, fetched and kept by Jellyfin; once Jellyfin lists it (about a second later), it plays here,
    /// and every device offers it.
    /// </summary>
    private async Task KeepFoundSubtitleAsync(RemoteSubtitle subtitle)
    {
        if (_keepingSubtitle || _client is not { } client || _session.Item is not { } item) return;
        var sourceId = _session.Source?.Id; var generation = _playGeneration; var ct = _connectionLifetime.Token;
        _keepingSubtitle = true; _subtitlesInHand++; SubtitleResultList.IsEnabled = SubtitleLanguageList.IsEnabled = false;
        SubtitleSearchStatus.Text = L("Ajout sur Jellyfin…", "Adding to Jellyfin…"); SubtitleSearchStatus.Visibility = Visibility.Visible;
        try
        {
            var before = await client.StreamsAsync(item.Id, sourceId, ct);
            var kept = await client.KeepRemoteSubtitleAsync(item.Id, subtitle, ct);
            var said = JellyfinSubtitles.KeptText(kept, subtitle.Language);
            if (kept is SubtitleKept.Refused or SubtitleKept.NotWritten or SubtitleKept.Unavailable) { SubtitleSearchStatus.Text = said; return; }
            SubtitleSearchStatus.Text = JellyfinSubtitles.ReadingText;
            var arrived = await client.KeptSubtitleAsync(item.Id, sourceId, before, TimeSpan.FromSeconds(30), subtitle.Language, ct: ct);
            if (generation != _playGeneration) return;
            PlayerOptionsPopup.IsOpen = false;
            if (arrived is not null && sourceId is not null && await PlayKeptSubtitleAsync(client, item.Id, sourceId, arrived, generation)) SaySubtitle(said, 8);
            else SaySubtitle(arrived is null ? said + JellyfinSubtitles.NotListedText : said + L(" Choisis-le à la prochaine lecture.", " Choose them the next time you play this."), 8);
        }
        catch (Exception e) when (IsExpected(e)) { if (generation == _playGeneration) SubtitleSearchStatus.Text = SubtitleError(e); }
        finally { _keepingSubtitle = false; _subtitlesInHand--; SubtitleResultList.IsEnabled = SubtitleLanguageList.IsEnabled = true; }
    }
    /// <summary>The subtitle file Jellyfin now keeps, added to this playback and chosen (and for the next episodes, <see cref="RememberTracks"/>).</summary>
    private async Task<bool> PlayKeptSubtitleAsync(JellyfinClient client, string itemId, string sourceId, MediaStream subtitle, int generation)
    {
        if (_mpv is not { } mpv) return false;
        await ReadTracksAgainAsync(client, itemId, sourceId, subtitle.Path, generation);
        if (generation != _playGeneration || _mpv is null) return false;
        mpv.SetAuthorization(client.AuthorizationHeader);
        // A request to Jellyfin: the window does not wait for it (MpvClient.CommandAsync).
        var address = client.SubtitleUri(itemId, sourceId, subtitle).AbsoluteUri;
        if (!await mpv.CommandAsync("sub-add", address, "select", subtitle.AddedTitle, subtitle.Language ?? "")) return false;
        if (generation != _playGeneration || _mpv is null) return false;
        var track = ConvertedTracks.IdOf(mpv.Get("track-list"), address) ?? mpv.Get("sid");
        _textChosen = null; _besideSubtitles.Added(track, subtitle.Path); ShownFromServer(subtitle.Path, track);
        RememberTracks();
        return true;
    }

    /// <summary>On a conversion, a file Jellyfin has just listed is one of its tracks: the one mpv shows already, never a second row for it.</summary>
    private void ShownFromServer(string? path, string? track)
    {
        if (_converted is not { } converted || path is null || track is null || ConvertedTracks.Off(track)
            || converted.Stream.Source.MediaStreams.FirstOrDefault(s => s.IsExternal && s.Path == path) is not { } stream) return;
        converted.Added(stream.Index, track);
        if (_mpv?.Get("sid") == track) _textChosen = stream.Index;
    }
    /// <summary>
    /// After « Charger un fichier… »: with « Garder sur Jellyfin » on (<see cref="PlayerSettings.KeepLoadedSubtitles"/>), for
    /// an account allowed to and a format Jellyfin keeps, the file is sent at once, then looked for in Jellyfin's list;
    /// each step is said on the video, where it is seen (the window's notice sits behind mpv). Its language comes from
    /// its name (« Film.fr.srt »), else from the subtitle preferences. The same file is sent once per title.
    /// </summary>
    private async Task KeepLoadedSubtitleAsync(string file)
    {
        if (_demo || !_settings.KeepLoadedSubtitles || _client is not { } client || _session.Item is not { } item) return;
        if (JellyfinSubtitles.Guess(Path.GetFileName(file), _settings.SubtitleLanguage) is not { } guess) return;
        var sent = (item.Id, Path.GetFullPath(file));
        // The file just loaded, while this title plays: its row gets its bin once Jellyfin lists the file.
        var generation = _playGeneration;
        void Listed(string? path)
        {
            if (generation != _playGeneration) return;
            _besideSubtitles.OnServer(file, path);
            if (path is not null) _ = ListedAsync(path);
        }
        async Task ListedAsync(string path)
        {
            await ReadTracksAgainAsync(client, item.Id, _session.Source?.Id, path, generation);
            if (generation == _playGeneration) ShownFromServer(path, _besideSubtitles.TrackOf(path));
        }
        if (!_subtitlesSent.TryAdd(sent, null)) { Listed(_subtitlesSent[sent]); return; }
        var sourceId = _session.Source?.Id;
        _subtitlesInHand++;
        try
        {
            if (await client.CanManageSubtitlesAsync(_connectionLifetime.Token) == false) { _subtitlesSent.Remove(sent); return; }
            var (said, failed, path) = await JellyfinSubtitles.KeepLoadedAsync(client, item.Id, sourceId, file, guess,
                step => { if (generation == _playGeneration) SaySubtitle(step, 0); }, TimeSpan.FromSeconds(30), _connectionLifetime.Token);
            if (failed) _subtitlesSent.Remove(sent); else { _subtitlesSent[sent] = path; Listed(path); }
            SaySubtitle(said, 8, failed, generation);
        }
        catch (Exception e) when (IsExpected(e)) { _subtitlesSent.Remove(sent); SaySubtitle(JellyfinSubtitles.NotKeptText + Friendly(e), 8, true, generation); }
        finally { _subtitlesInHand--; }
    }
    /// <summary>Files of this run already kept on Jellyfin, by title, and where on the server (null until it lists them): loaded again, they are not sent twice.</summary>
    private readonly Dictionary<(string Item, string File), string?> _subtitlesSent = [];
    /// <summary>
    /// What became of subtitles sent to Jellyfin: on the video while it plays full size (the window's notice is hidden
    /// behind mpv), else, or once that playback is over, as a notice.
    /// </summary>
    private void SaySubtitle(string text, double seconds, bool failed = false, int? generation = null)
    {
        if (_playing && !_miniPlayer && (generation is null || generation == _playGeneration)) { ShowPlayerStatus(text, seconds); return; }
        if (seconds <= 0) return;
        if (failed) SetError(text); else SetNotice(text);
    }
    /// <summary>Whether this account may add subtitles to Jellyfin, asked once per server (the season's subtitles).</summary>
    private (JellyfinClient Client, Task<bool?> Allowed)? _subtitleRight;
}
