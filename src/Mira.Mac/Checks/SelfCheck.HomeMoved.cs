using System.Net;
using Avalonia.Controls;
using Mira.Core;
using Mira.Core.Family;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// « Le foyer » once the router gave Jellyfin's PC another address (HomeMove), from the sign-in and back to it: « Who's
    /// watching? » finds it there by its proof and opens its profiles, their data still named by the first address; a home
    /// left at that address by an earlier Mira, whose session alone followed Jellyfin, is put right at the start; another
    /// device with the same public id and no proof is never taken for it (<c>21g-home-moved</c>).
    /// </summary>
    private static async Task HomeMovedAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        const string what = "foyer déplacé : ", before = "http://192.168.1.42:8096/", after = "http://192.168.1.57:8096/";
        var profile = window.Profile;
        string Kept() => $"foyer {profile.LoadHome()?.Server ?? "aucun"}, session {profile.LoadConnection()?.Server ?? "aucune"} ({profile.LoadConnection()?.Account})";
        // Read again and written by Mira itself, its last write: the next one of this check meets none.
        bool Read(string server) => profile.LoadHome() is { DeviceId: "mira-home-check" } kept && kept.Server == server;
        mock.HomeOn = true; mock.HomeUser = "0123456789abcdef0123456789abcdef"; mock.RouterGave = "192.168.1.42";
        window.HomeNetworkForCheck = [(IPAddress.Parse("192.168.1.10"), 24)];
        try
        {
            // Joined at the first address, Sam's profile open there, its session having learned its proof key.
            var home = new HomeMembership
            {
                Server = before, ServerId = "check-server", Name = "Jellyfin du contrôle", Token = MockJellyfin.HomeToken, DeviceId = "mira-home-joined",
                Current = mock.HomeUser, Profiles = [new(mock.HomeUser, "Sam", null, false), new("user-alex", "Alex", null, true)],
            };
            var sam = new Connection(before, mock.HomeUser, "Sam", "check-token", home.DeviceId) { ServerId = home.ServerId, ServerProof = Convert.ToBase64String(ServerProof.Key(MockJellyfin.ProofSecret, mock.HomeUser)) };
            profile.SaveHome(home); profile.SaveConnection(sam);
            await window.OpenAccountAtStartForCheckAsync();
            var open = await Until(() => window.Session?.Connection.UserName == "Sam" && window.Family is null && window.Current is HomePage && Read(before), 15);
            check(open && profile.LoadConnection()?.Server == before, what + "Sam ouvert à la première adresse", Kept());

            // « Ask every time Mira opens »: the hall at the start, the router having moved Jellyfin meanwhile.
            profile.SaveHome(home with { AskEveryOpening = true });
            mock.RouterGave = "192.168.1.57";
            await window.OpenAccountAtStartForCheckAsync();
            var found = await Until(() => window.Family is { Shown: FamilyView.Stage.Hall, RetryShown: false } && window.Home?.Server == after && Read(after), 20);
            check(found && profile.LoadConnection() is { } followed && followed.Server == after && followed.Account == before, what + "« Qui regarde ? » retrouve Jellyfin, la session gardée le suit", $"{Kept()}, {window.Family?.HallStatus}");
            await Task.Delay(500); capture(window, output, "21g-home-moved");
            window.Family?.ClickTile("Sam");
            check(await Until(() => window.Session?.Connection is { UserName: "Sam", Server: after, Account: before } && window.Family is null && window.Current is HomePage, 15),
                what + "le profil de Sam ouvert à la nouvelle adresse, ses données gardées", $"{window.Session?.Connection.Server} ({window.Session?.Connection.Account}), {window.Family?.HallStatus}");

            // As Mira 0.9.34 left it: the session at the new address, the home at the old one.
            profile.SaveHome(home); profile.SaveConnection(ServerMove.Moved(sam, after));
            await window.OpenAccountAtStartForCheckAsync();
            check(await Until(() => window.Session?.Connection is { UserName: "Sam", Server: after, Account: before } && window.Family is null && window.Current is HomePage && Read(after), 15),
                what + "un foyer resté à l’ancienne adresse se répare au démarrage, tout droit sur Sam", $"{Kept()}, {window.Family?.Shown.ToString() ?? "bibliothèque"}");
            // Another profile from there.
            window.HallForCheck(); await Until(() => window.Family is { Shown: FamilyView.Stage.Hall }, 5);
            window.Family?.ClickTile("Alex");
            await Until(() => window.Family is { Shown: FamilyView.Stage.Pin }, 5); window.Family?.TypePin(MockJellyfin.AlexPin);
            check(await Until(() => window.Session?.Connection is { UserName: "Alex", Server: after } && window.Family is null, 15), what + "le profil d’Alex ouvert", window.Session?.Connection.Server ?? window.Family?.HallStatus ?? "rien");
            // A film started from another device over « Who's watching? », opened from the library: closed, the rail is back.
            window.HallForCheck(); var room = await Until(() => window.Family is { Shown: FamilyView.Stage.Hall } && !window.RailForCheck, 5);
            await window.PlayAsync(await window.Session!.Client.ItemAsync("movie-2"), fromStart: true); await Task.Delay(500); await window.StopPlaybackAsync(); await Task.Delay(300);
            check(room && window.Family is null && window.RailForCheck, "« Qui regarde ? » puis une lecture lancée d’ailleurs : la barre de gauche revient", $"salle {room}, puis {window.Family?.Shown.ToString() ?? "bibliothèque"}, barre {window.RailForCheck}");

            // The address the home's had given to another Jellyfin: what it says of a home it does not know is not the home's word.
            profile.SaveHome(home with { AskEveryOpening = true }); profile.SaveConnection(sam); mock.AnotherAt = "192.168.1.42";
            await window.OpenAccountAtStartForCheckAsync();
            check(await Until(() => window.Family is { Shown: FamilyView.Stage.Hall, RetryShown: false } && window.Home?.Server == after && Read(after), 20),
                what + "un autre Jellyfin à l’ancienne adresse n’est pas pris pour celui du foyer", $"{window.Family?.Shown}, {Kept()}, {window.Family?.HallStatus}");
            mock.AnotherAt = null;

            // A home whose accounts have no proof here: never moved on the word of a public id.
            profile.SaveConnection(sam with { ServerProof = null }); foreach (var known in profile.LoadAccounts()) profile.ForgetAccount(known);
            profile.SaveHome(home with { AskEveryOpening = true });
            await window.OpenAccountAtStartForCheckAsync();
            check(await Until(() => window.Family is { Shown: FamilyView.Stage.Hall, RetryShown: true, HallStatus.Length: > 0 }, 20) && window.Home?.Server == before, what + "sans preuve, rien n’est suivi : la maison ne répond pas", $"{Kept()}, {window.Family?.HallStatus}");
        }
        finally { mock.RouterGave = mock.AnotherAt = null; mock.HomeUser = MockJellyfin.UserId; window.HomeNetworkForCheck = null; }
        if (window.Home is null) return;
        if (window.Family is not { Shown: FamilyView.Stage.Hall }) window.HallForCheck();
        await Until(() => window.Family is { Shown: FamilyView.Stage.Hall }, 5); window.Family?.PressForCheck("leave");
        check(await Until(() => window.Asking, 3) && window.AnswerConfirm(true) && await Until(() => window.Home is null && window.Login is not null, 25), what + "quitté", "");
        // Joined again with Jellyfin elsewhere, each profile finds its data here: the address it had is remembered.
        check(profile.LoadAccounts().Any(x => x is { UserId: "user-alex", Server: before, Token: "" }), what + "quitté, l’adresse qui nomme les données de ses profils est retenue", string.Join(", ", profile.LoadAccounts().Select(x => x.UserId + " " + x.Server)));
    }
}
