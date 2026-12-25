using Mira.Core;
using Mira.Mac.Services;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The extension follows Mira from a Mac as from Windows (MainWindow.Extension.cs): an administrator's account opened,
    /// Jellyfin's repository moves to this version, its update task runs, and Jellyfin restarts once nobody watches; said
    /// with « Restart now » while someone does; and not looked at again at the next opening.
    /// </summary>
    private static async Task ExtensionFollowsAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        var now = Updates.Current; var old = new Version(0, 7, 5); var watching = mock.Watching;
        Connection Account(string origin) => new(MockJellyfin.Server, MockJellyfin.UserId, "Contrôle", "check-token", window.Profile.DeviceId) { Origin = origin };
        string Said() { lock (mock.ExtensionCalls) return $"sert {mock.ExtensionServed}, attend {mock.ExtensionWaiting?.ToString() ?? "rien"}, dépôt {mock.ExtensionRepository}, {string.Join(", ", mock.ExtensionCalls)} ; « {window.NoticeText} »"; }
        int Count(string call) { lock (mock.ExtensionCalls) return mock.ExtensionCalls.Count(x => x == call); }
        ExtensionSection.Verified = () => Task.FromResult(MiraWeb.RepositoryFor(now));
        try
        {
            // Nobody watches: brought in at once, Jellyfin restarted a single time.
            mock.Watching = false; mock.StartExtension(old);
            await window.ActivateAsync(Account("http://192.168.1.42:8096/"), mock);
            var brought = await Until(() => mock.ExtensionServed == now && window.NoticeText == MiraWeb.Restarted(now), 20);
            check(brought && mock.ExtensionRepository == MiraWeb.RepositoryFor(now) && Count("POST System/Restart") == 1, "extension : elle suit la version de Mira depuis un Mac", Said());
            // The same account opened again: nothing asked, nothing restarted.
            lock (mock.ExtensionCalls) mock.ExtensionCalls.Clear();
            await window.ActivateAsync(Account("http://192.168.1.42:8096/"), mock); await Task.Delay(1500);
            check(mock.ExtensionServed == now && Count("GET Repositories") == 0 && Count("POST System/Restart") == 0, "extension : regardée une fois par version et par serveur", Said());
            // Someone watches: installed, not restarted, the administrator told with « Restart now ».
            mock.Watching = true; mock.StartExtension(old);
            await window.ActivateAsync(Account("http://192.168.1.43:8096/"), mock);
            var told = await Until(() => mock.ExtensionWaiting == now && window.NoticeAction == MiraWeb.RestartNow, 20);
            check(told && mock.ExtensionServed == old && Count("POST System/Restart") == 0, "extension : jamais de redémarrage pendant que quelqu’un regarde", Said());
            // Another profile chosen meanwhile: « Restart now » was that account's, and leaves with it.
            await window.ActivateAsync(Account("http://192.168.1.44:8096/"), mock);
            check(window.NoticeAction != MiraWeb.RestartNow, "extension : « Redémarrer maintenant » part avec le compte de l’administrateur", Said());
            // And so does « Jellyfin is restarting… », the account closed before Jellyfin is back.
            mock.Watching = false; mock.StartExtension(old);
            await window.ActivateAsync(Account("http://192.168.1.45:8096/"), mock);
            var restarting = await Until(() => window.NoticeText == MiraWeb.Restarting(false), 20);
            await window.ActivateAsync(Account("http://192.168.1.46:8096/"), mock); await Task.Delay(3000);
            check(restarting && window.NoticeText != MiraWeb.Restarting(false) && Count("POST System/Restart") == 1, "extension : « Jellyfin redémarre » ne reste pas après un changement de compte", Said());
        }
        finally
        {
            ExtensionSection.Verified = null; mock.StartExtension(null); mock.Watching = watching;
            await window.ActivateAsync(new Connection(MockJellyfin.Server, MockJellyfin.UserId, "Contrôle", "check-token", window.Profile.DeviceId), mock);
            await Until(() => window.Current is HomePage, 10);
        }
    }
}
