using Mira.Core.AnimeLists;
using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>A page of Settings: its tag (what the app opens it by), its name in the list and at its top, its icon, and words that find the whole page in the search.</summary>
public sealed record SettingsPlace(string Tag, string Name, string Icon, string Group = "", string Words = "");
/// <summary>What a row of the list is: a page, a group that opens on its pages, or a page of the group open.</summary>
public enum SettingsRow { Page, Group, Child }
/// <summary>What ← or → does on a row of the list, as in any list with groups (<see cref="SettingsList.Arrow"/>).</summary>
public enum SettingsArrow { Nothing, Open, Close, GoIn, GoOut }
/// <summary>A row of the list as it shows. <paramref name="Open"/>: a group with its pages under it.</summary>
public sealed record SettingsListed(string Tag, string Name, string Icon, SettingsRow Row, bool Open = false);

/// <summary>
/// The list of Settings, the same on Windows and Mac (ogsas, 2026-12-22, « A améliorée »: 7 entries and the account
/// instead of 16): one moves on the left, one sets on the right. A group is no page: it opens inside the list on its first
/// page, and closes when going elsewhere or pressed again (its page stays shown, the group lit); with a single page to show, that page takes its place. Every tag used before
/// still opens the page its settings went to (<see cref="Page"/>).
/// </summary>
public static class SettingsList
{
    /// <summary>The page Settings opens on.</summary>
    public const string First = "general";
    public const string Account = "server";
    public const string People = "group:people", Apps = "group:apps", Server = "group:server";

    public static IReadOnlyList<SettingsPlace> Groups =>
    [
        new(People, L("Famille & amis", "Family & friends"), "users"),
        new(Apps, L("Discord & animes", "Discord & anime"), "status"),
        new(Server, L("Serveur", "Server"), "server"),
    ];
    /// <summary>Every page, in the order of the list.</summary>
    public static IReadOnlyList<SettingsPlace> Pages =>
    [
        new(Account, L("Compte", "Account"), "user", Words: "sign out log out switch account se déconnecter changer de compte"),
        new(First, L("Général", "General"), "sliders", Words: "essentials essentiels essentiel"),
        new("playback", L("Lecture & sous-titres", "Playback & subtitles"), "play"),
        new("library", L("Accueil & bibliothèque", "Home & library"), "library"),
        new("family", L("Famille", "Family"), "home", People, "famille foyer profils profiles"),
        new("sharing", L("Amis", "Friends"), "users", People, "invite inviter amis invités guests account compte"),
        new("away", L("Loin de chez toi", "Away from home"), "globe", People, "tailscale vpn remote distance ailleurs"),
        new("discord", "Discord", "status", Apps, "connected apps"),
        new("anime", AnimeText.Title, "list", Apps, "anilist myanimelist mal"),
        new("jellyfin", "Jellyfin", "server", Server),
        new("care", L("Soin de la bibliothèque", "Library care"), "pencil", Server),
        new("torlink", L("Téléchargements", "Downloads"), "download", Server, "torlink torrent qbittorrent"),
        new("security", L("Sécurité", "Security"), "lock", Server, "password mot de passe devices appareils"),
        new("privacy", L("Confidentialité", "Privacy"), "shield", Words: "telemetry tracking données data"),
    ];

    /// <summary>The page a tag opens: its own, or the one its settings went to (an unknown one: the first page).</summary>
    public static string Page(string? tag) => tag switch
    {
        "home" or "updates" => First,
        "subtitles" or "audio" => "playback",
        "report" => Account,
        _ => tag is not null && Pages.Any(x => x.Tag == tag) ? tag : First,
    };
    public static SettingsPlace Place(string tag) { var page = Page(tag); return Pages.First(x => x.Tag == page); }

    /// <summary>
    /// The list as it shows on <paramref name="page"/>, with the pages this account has (<paramref name="offered"/>): the
    /// group of that page open on its pages (closed too when <paramref name="folded"/>: pressed again), the others closed, a
    /// group with nothing left out.
    /// </summary>
    public static IReadOnlyList<SettingsListed> Rows(Func<string, bool> offered, string page, bool folded = false)
    {
        var rows = new List<SettingsListed>();
        foreach (var place in Pages)
        {
            if (place.Group.Length == 0) { if (offered(place.Tag)) rows.Add(new(place.Tag, place.Name, place.Icon, SettingsRow.Page)); continue; }
            if (rows.Any(x => x.Tag == place.Group) || Pages.First(x => x.Group == place.Group) != place) continue;
            var held = Pages.Where(x => x.Group == place.Group && offered(x.Tag)).ToList();
            if (held.Count == 0) continue;
            if (held.Count == 1) { rows.Add(new(held[0].Tag, held[0].Name, held[0].Icon, SettingsRow.Page)); continue; }
            var group = Groups.First(x => x.Tag == place.Group); var open = !folded && held.Any(x => x.Tag == page);
            rows.Add(new(group.Tag, group.Name, group.Icon, SettingsRow.Group, open));
            if (open) rows.AddRange(held.Select(x => new SettingsListed(x.Tag, x.Name, x.Icon, SettingsRow.Child)));
        }
        return rows;
    }
    /// <summary>The row lit for <paramref name="page"/>: its own, or its group's while that one is closed on it. None during a search ("").</summary>
    public static string Lit(IReadOnlyList<SettingsListed> rows, string page) => page.Length == 0 || rows.Any(x => x.Tag == page) ? page : Place(page).Group;
    /// <summary>→ opens a group, then goes to its first page; ← goes from a page to its group, then closes it (Dell, 2026-12-22: they went on to the next row).</summary>
    public static SettingsArrow Arrow(bool right, SettingsRow row, bool open) => (right, row, open) switch
    {
        (true, SettingsRow.Group, false) => SettingsArrow.Open,
        (true, SettingsRow.Group, true) => SettingsArrow.GoIn,
        (false, SettingsRow.Group, true) => SettingsArrow.Close,
        (false, SettingsRow.Child, _) => SettingsArrow.GoOut,
        _ => SettingsArrow.Nothing,
    };
    /// <summary>
    /// A fold the search finds as itself, closed, rather than opened on its lines: its name was typed, or none of its lines
    /// answers and its other words do, or so many answer that it is the list that was looked for (« sign out » found each of
    /// the 44 devices: Dell, 2026-12-22).
    /// </summary>
    public static bool FoundWhole(bool named, int lines, Func<bool> words) => named || lines > 5 || lines == 0 && words();
    /// <summary>Where a page is, above what the search found in it: « Server › Security », « Privacy ».</summary>
    public static string Path(string tag, Func<string, bool> offered) => string.Join(" › ", Steps(tag, offered));
    /// <summary>Where a page is, told in a sentence to an administrator, who has every page: « Settings → Server → Security ».</summary>
    public static string In(string tag) => L("Réglages", "Settings") + " → " + string.Join(" → ", Steps(tag, _ => true));
    private static IEnumerable<string> Steps(string tag, Func<string, bool> offered)
    {
        var place = Place(tag);
        if (place.Group.Length > 0 && Pages.Count(x => x.Group == place.Group && (x.Tag == place.Tag || offered(x.Tag))) > 1) yield return Groups.First(x => x.Tag == place.Group).Name;
        yield return place.Name;
    }

    /// <summary>The pages that hold only what the server keeps: nothing to set there while it doesn't answer.</summary>
    public static bool NeedsServer(string tag) => Page(tag) is "family" or "sharing" or "anime" or "care" or "security";
    public static string Unanswered(string server) => L($"{server} ne répond pas", $"{server} isn’t answering");
    public static string UnansweredAbout => L("Ces réglages sont sur ton serveur. Ils reviennent dès qu’il répond.", "These settings live on your server. They come back as soon as it answers.");

    /// <summary>The page itself is what was typed (« Security », « telemetry »): shown whole when none of its lines answers.</summary>
    public static bool Names(string tag, string query) { var place = Place(tag); return SheetWindow.Matches(place.Name, place.Words, query); }
    public static string Nothing(string query) => L($"Rien ne correspond à « {query} »", $"Nothing matches “{query}”");
    public static string NothingAbout => L("Essaie un autre mot, ou regarde dans l’Aide.", "Try another word, or look in Help.");

    /// <summary>The window's height under which the list's rows are lower: more of it shows at once.</summary>
    public const double ShortWindow = 760;
    public static (double Row, double Child) Heights(double window) => window < ShortWindow ? (37, 32) : (42, 37);
}
