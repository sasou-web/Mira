using System.Net;
using Mira.Core;
using Mira.Core.Family;
using Mira.Core.Tailscale;
using Mira.Mac.Views;

namespace Mira.Mac.Checks;

public static partial class SelfCheck
{
    /// <summary>
    /// A new link of the home this Mac is in (B8-O1), its node played by a small script: signed out while no key comes with
    /// its start, on the tailnet with one. Taken off the home's network, or out of the home, the link leads to its card and
    /// its key brings the Mac back, Mira opened by it included; still in the home, to the hall, the key kept.
    /// Called in the home, its Jellyfin answering; the Mac is in it by a link afterwards.
    /// </summary>
    private static async Task HomeLinkAsync(MainWindow window, MockJellyfin mock, string output, Action<bool, string, string> check, Action<Avalonia.Controls.Window, string, string> capture)
    {
        const string what = "foyer : nouveau lien du même foyer, ", host = "100.88.12.34";
        window.UseFamilyHelperForCheck("/bin/sh", ["-c", HomeNodeStand(JellyfinClient.AppVersion)]);
        window.HomeByLinkForCheck(true, $"http://{host}:8096/");
        var name = window.Home!.Name;
        string State() => $"{window.Family?.Shown.ToString() ?? "pas de page"}, « {window.Family?.HallStatus ?? window.Family?.JoinErrorText} », nœud {window.HomeNodeForCheck?.State ?? "arrêté"}";
        void Open(string key) => window.OpenLink(JoinLink.App + JoinLink.Make(JoinLink.HomeKind, IPAddress.Parse(host), 8096, null, key)![JoinLink.Page.Length..]);
        Task<bool> Card() => Until(() => window.Family is { Shown: FamilyView.Stage.Join, CanJoin: true, JoinErrorText: null } card && card.JoinHeading == HomeText.Join(name), 5);
        async Task<bool> In(string password)
        {
            window.Family!.Password = password; window.Family.PressForCheck("join");
            return await Until(() => window.Family is { Shown: FamilyView.Stage.Hall, HallStatus: null, Tiles.Count: 2 } && window.HomeNodeForCheck?.State == TailnetStates.Running, 15);
        }

        // The administrator took it off their Tailscale network: the hall says to ask for a new link; here it is.
        window.HallForCheck();
        check(await Until(() => window.Family is { Shown: FamilyView.Stage.Hall } hall && hall.HallStatus == HomeText.Removed(name), 10), "foyer : retiré du réseau du foyer, dit sur le hall", State());
        Open("tskey-auth-kcheck-home-second01");
        var card = await Card();
        check(card, what + "retiré du réseau : sa carte", State());
        if (!card) return;
        await Task.Delay(500); capture(window, output, "21f3-home-link-again");
        check(await In(MockJellyfin.HomePassword) && window.Home is { ThroughTailnet: true, Token: MockJellyfin.HomeToken }, what + "sa clé ramène ce Mac", State());

        // Still in the home: its hall, as before, the node as it was.
        var node = window.HomeNodeForCheck?.Node;
        Open("tskey-auth-kcheck-home-third012"); await Task.Delay(1500);
        check(window.Family is { Shown: FamilyView.Stage.Hall, HallStatus: null } && ReferenceEquals(window.HomeNodeForCheck?.Node, node), what + "toujours dedans : son hall", State());

        // Out of the home (its password changed, or this Mac removed), its node still there.
        mock.HomeForgot = true;
        Open("tskey-auth-kcheck-home-fourth01");
        check(await Card(), what + "sorti du foyer : sa carte", State());
        check(await In(MockJellyfin.HomePassword), what + "sorti du foyer : le mot de passe le ramène", State());

        // Mira opened by the link, before its start has read the home: the start finds the node signed out and leaves the card
        // alone, going straight to the last profile as well as to the hall (« Ask every time Mira opens »).
        foreach (var ask in new[] { false, true })
        {
            var opened = what + (ask ? "Mira ouverte par lui sur le hall : " : "Mira ouverte par lui : ");
            window.Family!.Ask = ask;
            window.Family.ClickTile("Sam");
            await Until(() => window.Session?.Connection.UserName == "Sam" && window.Family is null && window.Profile.LoadHome() is { Current: not null } kept && kept.AskEveryOpening == ask, 15);
            await window.HomeNodeForCheck!.StopAsync(); window.HomeUnreadForCheck();
            var opening = window.OpenAccountAtStartForCheckAsync();
            Open(ask ? "tskey-auth-kcheck-home-sixth012" : "tskey-auth-kcheck-home-fifth012");
            await opening; await Task.Delay(1500);
            check(window.Home is not null && window.Family is { Shown: FamilyView.Stage.Join, CanJoin: true, JoinErrorText: null }, opened + "sa carte", State());
            if (window.Family is not { Shown: FamilyView.Stage.Join }) return;
            check(await In(MockJellyfin.HomePassword), opened + "sa clé ramène ce Mac", State());
        }
    }

    /// <summary>mira-tailscale's protocol (<see cref="TailnetProcess"/>) in a few lines of shell: on the tailnet with a key, signed out without.</summary>
    private static string HomeNodeStand(string version) => $$$"""
        say() { printf '%s\n' "$1"; }
        say '{"event":"hello","protocol":{{{TailnetProcess.Protocol}}},"version":"{{{version}}}","tailscale":"check","logUpload":false}'
        while read -r line; do
            id=${line#*'"id":'}; id=${id%%[!0-9]*}
            case $line in *'"op":"start"'*)
                case $line in *'"authKey"'*) state=running;; *) state=needs-login;; esac
                say '{"event":"proxy","address":"127.0.0.1:9"}'
                say '{"event":"status","status":{"state":"'$state'"}}';;
            esac
            say '{"id":'$id',"ok":true}'
            case $line in *'"op":"quit"'*) exit 0;; esac
        done
        """.ReplaceLineEndings("\n");
}
