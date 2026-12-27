using Mira.Core;
using Mira.Core.Family;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The Mac opened away from home: the change of network asks Jellyfin at once, however good Home looks. « Hors
    /// connexion » there, « Réessayer », Mira's own tries (at their own pace) and another change of network look for Jellyfin
    /// elsewhere before anything says it still does not answer. Then « Loin de chez toi » with the Tailscale app connected
    /// here. The window is left on Home, on the account it had.
    /// </summary>
    private static async Task ElsewhereAsync(MainWindow window, MockJellyfin mock, Action<bool, string, string> check)
    {
        var before = window.Session!.Connection;
        var home = new Connection("http://192.168.1.42:8096/", MockJellyfin.UserId, "Contrôle", "check-token", window.Profile.DeviceId) { ServerId = "check-server" };
        var searched = 0; Connection? found = null;
        try
        {
            await window.ActivateAsync(home, mock); await Until(() => window.Current is HomePage { Latest.Count: > 0 }, 20);
            // What answers elsewhere is the same Jellyfin: the stand-in answers again once it is found.
            window.MoveForCheck = _ => { searched++; mock.Unreachable = found is null; return Task.FromResult(found); };
            window.Silence = new JellyfinSilence(TimeSpan.FromSeconds(1)); window.HideNotice();
            await window.NetworkChangedAsync(); var quiet = searched == 0 && window.OfflineBadgeText is null && window.NoticeText is null;
            mock.Unreachable = true;
            await window.NetworkChangedAsync(); var opened = await Until(() => window.OfflineBadgeText is not null && searched > 0, 5);
            check(quiet && opened, "autre réseau : Jellyfin redemandé tout de suite, cherché ailleurs s’il se tait, rien de dit s’il répond", $"répond : rien {quiet}, se tait : cherché {searched} fois, pastille {window.OfflineBadgeText is not null}");
            var first = searched; window.HideNotice();
            await window.RetryForCheck(); var asked = searched - first; var said = window.NoticeText ?? ""; window.HideNotice();
            await window.OwnTryForCheck(); await window.OwnTryForCheck(); var paced = searched - first - asked;
            await window.NetworkChangedAsync(); var network = searched - first - asked - paced;
            check(first == 1 && asked == 1 && paced == 0 && network == 1 && said.StartsWith(Lang.L("Jellyfin ne répond toujours pas", "Jellyfin still isn’t answering"), StringComparison.Ordinal),
                "Jellyfin injoignable : « Réessayer » et un autre réseau le cherchent ailleurs, les essais de Mira à leur rythme", $"page {first}, Réessayer {asked} (« {said} »), essais {paced}, réseau {network}");
            // « Réessayer » pressed while Mira already looks for it: the end of that search awaited, not another one.
            var looks = window.MoveForCheck; var going = new TaskCompletionSource<Connection?>(); var under = 0;
            window.MoveForCheck = _ => { under++; return going.Task; };
            var own = window.NetworkChangedAsync(); await Until(() => under > 0, 5);
            var pressed = window.RetryForCheck(); await Task.Delay(500); var early = window.NoticeText;
            going.SetResult(null); await Task.WhenAll(own, pressed); var late = window.NoticeText ?? ""; window.HideNotice();
            check(early is null && under == 1 && late.StartsWith(Lang.L("Jellyfin ne répond toujours pas", "Jellyfin still isn’t answering"), StringComparison.Ordinal),
                "Jellyfin déjà cherché ailleurs : « Réessayer » attend la fin de cette recherche avant de dire qu’il ne répond toujours pas", $"{under} recherche(s), pendant « {early} », après « {late} »");
            // Back at its own address while it is looked for elsewhere (a laptop waking at home, its Wi-Fi a moment later):
            // whatever the search ends with, the account stays there and nothing says that Jellyfin does not answer.
            var away = ServerMove.Away(home, "http://100.88.12.34:8096"); var stays = new List<string>();
            foreach (var end in new[] { null, away })
            {
                var held = new TaskCompletionSource<Connection?>(); window.MoveForCheck = _ => held.Task;
                mock.Unreachable = false; await window.RetryForCheck(); await Until(() => window.OfflineBadgeText is null, 5);
                mock.Unreachable = true; await window.NetworkChangedAsync(); await Until(() => window.OfflineBadgeText is not null, 5);
                mock.Unreachable = false; await window.RetryForCheck(); await Until(() => window.OfflineBadgeText is null, 5);
                held.SetResult(end); await Task.Delay(500);
                if (window.Session?.Connection.Server != home.Server || window.NoticeText != Lang.L("Jellyfin répond de nouveau.", "Jellyfin is answering again.")) stays.Add($"{window.Session?.Connection.Server} « {window.NoticeText} »");
            }
            check(stays.Count == 0, "Jellyfin revenu pendant qu’il est cherché ailleurs : le compte reste chez lui, rien ne dit qu’il ne répond pas", string.Join(" ; ", stays));
            mock.Unreachable = true; window.MoveForCheck = looks; await window.NetworkChangedAsync(); await Until(() => window.OfflineBadgeText is not null, 5); window.HideNotice();
            found = away;
            await window.RetryForCheck(); var there = await Until(() => window.Session?.Connection.Server == found.Server && window.OfflineBadgeText is null, 10);
            check(there && window.NoticeText == ServerMove.SaidAway && window.Profile.LoadConnection()?.Home == home.Server, "Jellyfin injoignable : « Réessayer » le retrouve par Tailscale, sans dire qu’il ne répond pas",
                $"{window.Session?.Connection.Server}, « {window.NoticeText} »");
            // Home again with a film open: left alone while it plays, at the home address once it closes.
            var asks = 0; window.HomeForCheck = _ => { asks++; return Task.FromResult<Connection?>(home); };
            await window.PlayAsync(await window.Session!.Client.ItemAsync("movie-2"), fromStart: true); await window.NetworkChangedAsync(); await Task.Delay(300);
            var during = asks; var kept = window.Player is not null && window.Session?.Connection.Server == found.Server;
            await window.StopPlaybackAsync(); var returned = await Until(() => window.Session?.Connection.Server == home.Server, 5);
            check(during == 0 && kept && returned && asks == 1, "rentré à la maison pendant un film : le compte revient à l’adresse de la maison à la fin", $"pendant {during}, film gardé {kept}, revenu {returned}, demandé {asks} fois");
        }
        finally
        {
            window.HomeForCheck = null; window.MoveForCheck = null; window.Silence = new(); mock.Unreachable = false; window.HideNotice();
            await Task.Run(window.Profile.ClearConnection);
            await window.ActivateAsync(before, mock); await Until(() => window.Current is HomePage { Latest.Count: > 0 }, 20);
        }
        // —— The account renamed by Jellyfin's administrator since it signed in here ——
        // Kept with the session: « Watch together » finds this account by its name among the group's.
        try
        {
            mock.Renamed = "Zoé"; await Task.Run(() => window.Profile.SaveConnection(before));
            await window.ActivateAsync(before, mock);
            var renamed = await Until(() => window.Session?.Connection.UserName == "Zoé" && window.Profile.LoadConnection() is { UserName: "Zoé" } saved && saved.Token == before.Token, 10);
            check(renamed && window.AccountLetterForCheck == "Z", "compte renommé sur Jellyfin : son nouveau nom, gardé avec la session", $"{window.Session?.Connection.UserName}, gardé {window.Profile.LoadConnection()?.UserName}, lettre {window.AccountLetterForCheck}");
        }
        finally
        {
            mock.Renamed = null; await Task.Run(window.Profile.ClearConnection);
            await window.ActivateAsync(before, mock); await Until(() => window.Current is HomePage { Latest.Count: > 0 }, 20);
        }
        // —— The Tailscale app connected on this Mac, never signed in to Mira's own ——
        // Without a home on its Jellyfin, whose own Tailscale would decide.
        var extension = mock.NoExtension; mock.NoExtension = true; await window.ReadAwayAsync(again: true);
        var (tailnet, app) = (window.Settings.Tailnet, window.Tailnet.AppHere);
        window.Settings.Tailnet = false; window.Tailnet.AppHere = false; var without = window.AwayNow.Level;
        window.Tailnet.AppHere = true; var with = window.AwayNow.Level;
        (window.Settings.Tailnet, window.Tailnet.AppHere) = (tailnet, app);
        mock.NoExtension = extension; await window.ReadAwayAsync(again: true);
        check(without != AwayLevel.Ready && with == AwayLevel.Ready, "Loin de chez toi : prêt avec l’app Tailscale connectée sur ce Mac", $"sans elle {without}, avec elle {with}");
    }
}
