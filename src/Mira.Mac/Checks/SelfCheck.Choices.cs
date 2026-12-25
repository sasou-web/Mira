using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Mira.Core;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// Two accounts on this Mac, as a home's profiles: each keeps its languages and « Skip intros », in what Mira uses, in
    /// Settings and on its Jellyfin; one that never chose starts with Mira's own and nothing goes in its name. The window
    /// is left on the first one's Home, its settings as before.
    /// </summary>
    private static async Task ChoicesAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        const string alex = "check-alex";
        var before = (window.Settings.AudioLanguage, window.Settings.SubtitleLanguage, window.Settings.AutoSkip);
        (string, string, bool) Uses() => (window.Settings.AudioLanguage, window.Settings.SubtitleLanguage, window.Settings.AutoSkip);
        Task OpenAsync(string user, string name) => window.ActivateAsync(new Connection(MockJellyfin.Server, user, name, "check-token", window.Profile.DeviceId), mock);
        string? Sent(string user, string setting) => AccountChoices.Read(JsonNode.Parse(mock.Preferences!.GetValueOrDefault(user, "{}"))!["CustomPrefs"]?[AccountChoices.Preference])["settings"]![setting]?["value"]?.ToString();
        // What Settings show: the language of the list, the switch.
        async Task<(string? Audio, bool Skip)> SettingsShowAsync()
        {
            window.OpenSheet(); await Until(() => window.Current is SettingsPage, 5);
            if (window.Current is not SettingsPage page) return (null, false);
            page.Show("playback"); await Task.Delay(300);
            T Of<T>(string key) where T : Control { var name = SettingTexts.Of(key, mac: true).Name; return page.GetLogicalDescendants().OfType<SettingLine>().First(x => x.Title == name).GetLogicalDescendants().OfType<T>().First(); }
            var shown = ((Of<ComboBox>("audio-language").SelectedItem as ComboBoxItem)?.Tag as string, Of<ToggleSwitch>("auto-skip").IsChecked == true);
            window.CloseSettingsWindow(); await Task.Delay(300);
            return shown;
        }
        mock.Preferences = [];
        try
        {
            // The first account: French first, the openings skipped, told to its Jellyfin.
            var french = (TrackLanguages.Audio("fr", japaneseFirst: false), TrackLanguages.Subtitles("fr"), true);
            (window.Settings.AudioLanguage, window.Settings.SubtitleLanguage, window.Settings.AutoSkip) = french; window.ChoicesChanged();
            var told = await Until(() => Sent(MockJellyfin.UserId, "autoSkip") == "true", 10);

            // Alex, who never chose: Mira's own, and nothing sent in Alex's name once compared (2 s, then Jellyfin's answer).
            await OpenAsync(alex, "Alex"); var opened = Uses(); var shown = await SettingsShowAsync(); await Task.Delay(3500);
            check(told && opened == (PlayerSettings.DefaultAudioLanguage, PlayerSettings.DefaultSubtitleLanguage, false) && shown == (TrackLanguages.FirstOf(PlayerSettings.DefaultAudioLanguage), false) && !mock.Preferences.ContainsKey(alex),
                "profils : un autre compte ouvert a les réglages de départ, rien n’est envoyé en son nom", $"envoyé pour le premier {told}, réglages {opened}, page {shown}, Jellyfin {mock.Preferences.GetValueOrDefault(alex, "rien")}");

            // Alex chooses German and leaves at once, before Mira compares: back to the first account, whose choices are there.
            var german = (TrackLanguages.Audio("de", japaneseFirst: false), TrackLanguages.Subtitles("de"), false);
            (window.Settings.AudioLanguage, window.Settings.SubtitleLanguage, window.Settings.AutoSkip) = german; window.ChoicesChanged();
            await OpenAsync(MockJellyfin.UserId, "Contrôle"); var back = Uses(); shown = await SettingsShowAsync(); await Task.Delay(3500);
            var saved = window.Profile.LoadSettings();
            check(back == french && Uses() == french && shown == ("fr", true) && Sent(MockJellyfin.UserId, "audioLanguages") == french.Item1 && Sent(MockJellyfin.UserId, "autoSkip") == "true",
                "profils : revenu au premier compte, ses langues et « Passer les génériques » dans Mira, dans Réglages et sur Jellyfin", $"réglages {back} puis {Uses()}, page {shown}, Jellyfin {Sent(MockJellyfin.UserId, "audioLanguages")} {Sent(MockJellyfin.UserId, "autoSkip")}");
            check((saved.AudioLanguage, saved.AutoSkip, saved.ChoicesOf) == (french.Item1, true, MockJellyfin.UserId), "profils : enregistrés avec le compte à qui ils sont", $"{saved.AudioLanguage}, {saved.AutoSkip}, « {saved.ChoicesOf} »");

            // Alex again: the German chosen in the last second is there, and goes to Alex's Jellyfin.
            await OpenAsync(alex, "Alex"); var again = Uses(); var sent = await Until(() => Sent(alex, "audioLanguages") is not null, 10);
            check(again == german && sent && Sent(alex, "audioLanguages") == german.Item1 && Sent(alex, "autoSkip") is null, "profils : le choix fait juste avant de changer de profil n’est pas perdu", $"réglages {again}, Jellyfin {Sent(alex, "audioLanguages")}");

            // A slow Jellyfin: Spanish chosen while it is asked, the profile left before it answers.
            var spanish = (TrackLanguages.Audio("es", japaneseFirst: false), TrackLanguages.Subtitles("es"), false);
            var answer = new TaskCompletionSource(); mock.SlowPreferences = (alex, answer.Task);
            window.ChoicesChanged(); await Task.Delay(2500);
            (window.Settings.AudioLanguage, window.Settings.SubtitleLanguage, window.Settings.AutoSkip) = spanish; window.ChoicesChanged(); await Task.Delay(2500);
            await OpenAsync(MockJellyfin.UserId, "Contrôle"); back = Uses(); answer.SetResult(); mock.SlowPreferences = null; await Task.Delay(2500);
            await OpenAsync(alex, "Alex"); again = Uses(); sent = await Until(() => Sent(alex, "audioLanguages") == spanish.Item1, 10);
            check(back == french && Sent(MockJellyfin.UserId, "audioLanguages") == french.Item1 && again == spanish && sent, "profils : un choix fait pendant que Jellyfin tarde à répondre n’est pas perdu", $"premier compte {back}, Jellyfin {Sent(MockJellyfin.UserId, "audioLanguages")} ; Alex {again}, Jellyfin {Sent(alex, "audioLanguages")}");
        }
        finally
        {
            await OpenAsync(MockJellyfin.UserId, "Contrôle"); await Until(() => window.Current is HomePage, 10);
            (window.Settings.AudioLanguage, window.Settings.SubtitleLanguage, window.Settings.AutoSkip) = before; window.Profile.SaveSettings(window.Settings); window.ChoicesChanged();
            await Task.Delay(3000); mock.Preferences = null;
        }
    }
}
