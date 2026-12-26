using Avalonia.Controls;
using Mira.Core.Family;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// The session of a home's profile over on Jellyfin (tried on Windows, 2026-12-25): « Who's watching? » says so, still in
    /// the home; out of it (the home's password changed), its card asks for the new one. Never the Jellyfin sign-in form,
    /// whose password the family does not have. Back in the home, « Ask every time Mira opens » is as it was. Turned off by
    /// its administrator, the home is forgotten and the sign-in form says so. « Offline » lasts until Jellyfin, back from a
    /// restart, serves its pages. Called with a profile open, over its library; Sam's is open afterwards (<c>21h-home-session-over</c>).
    /// </summary>
    private static async Task HomeOutAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Window, string, string> capture)
    {
        const string what = "foyer, séance du profil finie : ";
        string State() => $"{window.Family?.Shown.ToString() ?? (window.Login is null ? "bibliothèque" : "formulaire de Jellyfin")}, « {window.Family?.HallStatus ?? window.Family?.JoinErrorText ?? window.Login?.Error} », « Ask every time » {window.Home?.AskEveryOpening}";
        async Task<bool> Sam() { window.Family?.ClickTile("Sam"); return await Until(() => window.Session?.Connection.UserName == "Sam" && window.Family is null && window.Current is HomePage, 15); }

        // Jellyfin restarted: it answers its ping before its pages (503). « Offline » stays until they come, then goes by itself.
        mock.Unreachable = true;
        await window.RefreshPagesAsync(fromServer: true);
        var offline = await Until(() => window.OfflineBadgeText is not null, 5);
        mock.Unreachable = false; mock.Starting = true;
        await window.OwnTryForCheck();
        var held = window.OfflineBadgeText is not null;
        await Task.Delay(4000); held &= window.OfflineBadgeText is not null;
        mock.Starting = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var lifted = await Until(() => window.OfflineBadgeText is null, 8);
        check(offline && held && lifted && !window.Unanswered, "Jellyfin qui redémarre : « Offline » reste tant qu’il répond 503, puis part tout seul en quelques secondes", $"hors connexion {offline}, gardé pendant 4 s {held}, parti {(lifted ? $"{clock.Elapsed.TotalSeconds:0.0} s après" : "jamais")}");

        // Refused for now (a child's allowed hours), its session kept: said over the page, never a Jellyfin account to sign in to.
        mock.Refusing = true;
        await window.RefreshPagesAsync();
        var refused = await Until(() => window.NoticeText is not null, 5);
        check(refused && window.NoticeText == Mira.Core.JellyfinClient.AccountRefused && window.Session is not null && window.Family is null && window.Login is null, "profil hors de ses heures (403) : la page reste, ce qui se passe est dit, sans demander un compte Jellyfin", $"{State()}, « {window.NoticeText} »");
        mock.Refusing = false;
        await window.RefreshPagesAsync(fromServer: true);

        // Still in the home (signed out from Jellyfin's dashboard), seen by Mira's own refresh: the hall, with why, and a
        // profile opens again; the same found out as Mira opens. A question open over the page goes with the session.
        var question = window.ConfirmAsync("Contrôle ?", "Une carte ouverte.", "Oui", "Non");
        mock.Expired = true;
        await window.RefreshPagesAsync(fromServer: true);
        var hall = await Until(() => window.Family is { Shown: FamilyView.Stage.Hall, Tiles.Count: 2 } family && family.HallStatus == HomeText.ProfileEnded && window.Session is null, 10);
        await Task.Delay(700); capture(window, output, "21h-home-session-over");
        check(hall && window.CurrentSheet is null && question.IsCompletedSuccessfully && !question.Result, what + "la carte ouverte sur la page se ferme avec elle", $"carte {window.CurrentSheet is not null}, réponse {question.Status}");
        check(hall && window.Family?.HallStatus == HomeText.ProfileEnded && window.Login is null && window.Current is null && window.Profile.LoadConnection() is null, what + "« Qui regarde ? » le dit, jamais le formulaire de Jellyfin", State());
        mock.Expired = false;
        check(await Sam(), what + "un profil se rouvre d’un clic", State());
        mock.Expired = true;
        await window.OpenAccountAtStartForCheckAsync();
        var atStart = await Until(() => window.Session is null && window.Family is { Shown: FamilyView.Stage.Hall } family && family.HallStatus == HomeText.ProfileEnded, 10);
        await Task.Delay(1200);
        check(atStart && window.Login is null && window.Family?.HallStatus == HomeText.ProfileEnded, what + "vue à l’ouverture de Mira, dite aussi et encore là après", State());
        mock.Expired = false;
        await Sam();

        // « Sign out » of a home's profile: the hall, which says it and goes on saying it once the home has answered; it was
        // Jellyfin's form, whose password the family does not have, and « Who's watching? » only after Mira was closed. From
        // Settings, where the button is: they go with the session, as on Windows (still open over the next profile's Home).
        window.OpenSheet(); await Task.Delay(700);
        var fromSettings = window.Current is SettingsPage;
        await window.SignOutAsync();
        var signedOut = Mira.Core.AccountData.SignedOut(Mira.Core.Lang.L("ce Mac", "this Mac"), closedOnServer: true, erased: null);
        await Until(() => window.Family is { Shown: FamilyView.Stage.Hall, Tiles.Count: 2 }, 5);
        await Task.Delay(1200); capture(window, output, "21h-home-signed-out");
        check(window.Family is { Shown: FamilyView.Stage.Hall, Tiles.Count: 2 } && window.Family.HallStatus == signedOut && window.Login is null && window.Current is null && window.Session is null && window.Profile.LoadConnection() is null && window.Home is not null,
            "« Se déconnecter » depuis un profil du foyer : « Qui regarde ? », qui le dit, jamais le formulaire de Jellyfin", State());
        // The home read again under the person's hand: the keyboard stays on the profile it was on, « Alex » not yet « Sam » again.
        window.Family?.FocusTile("Alex");
        window.Family?.PressForCheck("retry");
        await Task.Delay(1200);
        check(window.Family?.FocusedTile == "Alex", "« Qui regarde ? » relue : le clavier reste sur le profil où il était", $"clavier sur {window.Family?.FocusedTile ?? "rien"}");
        check(await Sam() && fromSettings && window.PageUnderSheet is null && window.SheetBackdrop is null, "« Qui regarde ? » après « Se déconnecter » depuis les Réglages : un profil se rouvre d’un clic, sur son Accueil, les Réglages fermés", $"{State()}, page {window.Current?.GetType().Name}, depuis les Réglages {fromSettings}");

        // Found out by what is clicked, not a minute later by Mira's own refresh: a title opened, then « Play ».
        foreach (var press in new[] { false, true })
        {
            var clicked = await window.Session!.Client.ItemAsync("movie-1");
            window.HideNotice();
            mock.Expired = true;
            var since = System.Diagnostics.Stopwatch.StartNew();
            if (press) _ = window.PlayAsync(clicked, fromStart: true); else window.Open(clicked);
            var there = await Until(() => window.Session is null && window.Family is { Shown: FamilyView.Stage.Hall } family && family.HallStatus == HomeText.ProfileEnded, 10);
            var after = since.Elapsed.TotalSeconds;
            await Task.Delay(700);
            check(there && window.Player is null && window.Login is null && window.NoticeText != HomeText.ProfileEnded, what + (press ? "« Lecture » mène tout de suite à « Qui regarde ? », jamais à « Lecture impossible »" : "un titre ouvert mène tout de suite à « Qui regarde ? »"), $"{(there ? $"{after:0.0} s" : "jamais")}, {State()}, lecteur {window.Player?.FailureText ?? (window.Player is null ? "fermé" : "ouvert")}, « {window.NoticeText} »");
            mock.Expired = false;
            if (window.Session is null) await Sam(); else if (window.Player is not null) await window.StopPlaybackAsync();
        }

        // Found out by a copy still to come while a film plays: the film goes on, what follows shows once it is closed.
        var client = window.Session!.Client;
        var film = await client.ItemAsync("movie-1"); var copy = await client.ItemAsync("movie-2");
        await window.PlayAsync(film, fromStart: true);
        var plays = await Until(() => window.Player is { IsFileLoaded: true }, 30);
        mock.Expired = true;
        await window.KeepOfflineAsync([copy]);
        await Task.Delay(1500);
        var still = window.Player is { IsFileLoaded: true } && window.Session is not null && window.CopyOf(copy.Id) is { Complete: false };
        var during = $"lecteur {window.Player is not null}, séance {window.Session is not null}, copie gardée en attente {window.CopyOf(copy.Id) is not null}, « {window.NoticeText} »";
        await window.StopPlaybackAsync();
        var closed = await Until(() => window.Session is null && window.Family is { Shown: FamilyView.Stage.Hall } family && family.HallStatus == HomeText.ProfileEnded, 10);
        check(plays && still && closed, what + "un film en cours continue quand une copie en attente la découvre, puis « Qui regarde ? » le dit", $"lecture {plays}, pendant : {during} ; après : {State()}");
        mock.Expired = false;
        await Sam();
        var arrived = await Until(() => window.CopyOf(copy.Id) is { Complete: true }, 20);
        check(arrived, what + "la copie en attente arrive une fois le profil rouvert", window.CopyOf(copy.Id) is null ? "copie perdue" : $"complète {arrived}");
        await window.ForgetOfflineAsync([.. window.OfflineCopiesKept.Where(x => x.Item.Id == copy.Id)]);

        // The home's password changed elsewhere: the card of the home, then in again as before.
        window.HallForCheck(); await Until(() => window.Family is { Shown: FamilyView.Stage.Hall }, 5);
        window.Family!.Ask = true; await Until(() => window.Profile.LoadHome()?.AskEveryOpening == true, 5);
        window.Family.PressForCheck("escape"); await Until(() => window.Family is null, 3);
        mock.Expired = mock.HomeForgot = true;
        await window.RefreshPagesAsync();
        var card = await Until(() => window.Family is { Shown: FamilyView.Stage.Join, CanJoin: true, JoinErrorText.Length: > 0 }, 10);
        check(card && window.Login is null && window.Session is null, what + "hors du foyer, le mot de passe du foyer demandé, pas celui de Jellyfin", State());
        mock.Expired = false;
        if (!card) { mock.HomeForgot = false; return; }
        window.Family!.Password = MockJellyfin.HomePassword; window.Family.PressForCheck("join");
        var back = await Until(() => window.Family is { Shown: FamilyView.Stage.Hall, Tiles.Count: 2 }, 10);
        check(back && window.Family!.Ask && await Until(() => window.Profile.LoadHome()?.AskEveryOpening == true, 5), what + "revenu dans le foyer, « Ask every time Mira opens » resté allumé", State());
        window.Family!.Ask = false; await Until(() => window.Profile.LoadHome()?.AskEveryOpening == false, 5);
        check(await Sam(), what + "revenu dans le foyer, son profil s’ouvre", State());

        // Turned off by its administrator: no card for the password of a home that no longer exists, forgotten on this Mac.
        mock.HomeOn = false; mock.Expired = true;
        await window.RefreshPagesAsync(fromServer: true);
        var off = await Until(() => window.Login is not null && window.Family is null, 10);
        await Task.Delay(500); capture(window, output, "21i-home-turned-off");
        check(off && window.Home is null && window.Profile.LoadHome() is null && window.Login?.Error == HomeText.TurnedOffSignIn("Jellyfin du contrôle") && window.Login.Server == MockJellyfin.Server && window.Login.User == "Sam",
            "foyer désactivé : la connexion le dit, son serveur et son nom écrits, le foyer oublié sur ce Mac", $"{State()}, serveur « {window.Login?.Server} », nom « {window.Login?.User} »");
        mock.HomeOn = true; mock.Expired = false;
        if (window.Login is null) return;
        await window.OfferHomeForCheckAsync(MockJellyfin.Server, "Jellyfin du contrôle", "check-server");
        await Until(() => window.Family is { Shown: FamilyView.Stage.Join }, 5);
        window.Family!.Password = MockJellyfin.HomePassword; window.Family.PressForCheck("join");
        await Until(() => window.Family is { Shown: FamilyView.Stage.Hall, Tiles.Count: 2 }, 10);
        check(await Sam(), "foyer réactivé : rejoint de nouveau, son profil s’ouvre", State());
    }
}
