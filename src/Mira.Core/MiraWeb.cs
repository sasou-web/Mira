using System.Text.Json.Nodes;
using Mira.Core.Updates;

namespace Mira.Core;

/// <summary>
/// Mira's Jellyfin plugin (« Mira web » until 0.9.3, when it served the app for phones at /Mira): the party link, guests,
/// the relay and subtitles. Each Mira release attaches the plugin and the repository manifest that Jellyfin installs and
/// updates it from.
/// </summary>
public static class MiraWeb
{
    public static readonly Guid PluginId = new("4ea89259-3350-45b0-8045-f1ab627214dd");
    public const string PluginName = "Mira";
    /// <summary>
    /// Always the latest release's manifest, from which Jellyfin installs every new version by itself, trusting GitHub
    /// alone: the manual route of docs/INSTALLATION-WEB.md, and what Mira for Windows registered up to 0.7.4.
    /// </summary>
    public const string LatestRepository = "https://github.com/sasou-web/Mira/releases/latest/download/jellyfin-manifest.json";
    public const string RepositoryName = "Mira";
    /// <summary>
    /// The manifest of one release, which only ever offers that version: what Mira for Windows registers, once it has
    /// checked that version against the release's signed manifest (<see cref="MiraWebRelease"/>).
    /// </summary>
    public static string RepositoryFor(Version version) => UpdateClient.ReleaseFile(version, ReleaseChecks.JellyfinManifestName).AbsoluteUri;
    /// <summary>Whether a repository registered in Jellyfin is one of Mira's: the latest release, or one of them.</summary>
    public static bool IsRepository(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri.Host == "github.com"
        && uri.AbsolutePath.StartsWith("/sasou-web/Mira/releases/", StringComparison.OrdinalIgnoreCase);
    /// <summary>The version a repository of Mira's offers alone (<see cref="RepositoryFor"/>); null for any other, the
    /// latest release's included.</summary>
    public static Version? PinnedVersion(string? url)
    {
        if (!IsRepository(url)) return null;
        var path = new Uri(url!).AbsolutePath.Split('/');
        // /sasou-web/Mira/releases/download/vX.Y.Z/jellyfin-manifest.json
        return path is [_, _, _, _, "download", var tag, ReleaseChecks.JellyfinManifestName] ? ReleaseFeed.ParseVersion(tag) : null;
    }

    /// <summary>
    /// The version Jellyfin serves (Active), and a newer one its update task installed beside it, waiting for a restart
    /// (Restart; the one it replaces turns Superseded): Jellyfin 12.1's plugin list, checked with two versions of Mira's.
    /// Null where there is none: a disabled plugin is served by no one. <paramref name="Alone"/>: the one waiting replaces
    /// none, so it was just installed, or its state just changed (see <see cref="JellyfinClient.WebAppAwaitingRestartAsync"/>).
    /// </summary>
    public sealed record Versions(Version? Serving, Version? Waiting, bool Alone = false);
    public static Versions Installed(JsonArray plugins)
    {
        Version? serving = null, waiting = null; var listed = 0;
        foreach (var plugin in plugins.OfType<JsonObject>())
        {
            if (plugin["Id"] is not JsonValue id || !id.TryGetValue<string>(out var text) || !Guid.TryParse(text, out var guid) || guid != PluginId) continue;
            if (plugin["Version"] is not JsonValue written || !written.TryGetValue<string>(out var number) || !Version.TryParse(number, out var found)) continue;
            listed++;
            // Jellyfin writes four numbers (0.7.5.0), Mira three.
            var three = new Version(found.Major, found.Minor, Math.Max(found.Build, 0));
            var status = plugin["Status"] is JsonValue value && value.TryGetValue<string>(out var state) ? state : null;
            if (status == "Active" && (serving is null || three > serving)) serving = three;
            if (status == "Restart" && (waiting is null || three > waiting)) waiting = three;
        }
        return new(serving, waiting, Alone: waiting is not null && listed == 1);
    }
    /// <summary>
    /// Jellyfin holds a newer Mira's extension than it serves, or one where it serves none: installed by Mira, by another
    /// PC's Mira or by Jellyfin's own daily « Update Plugins » task, it loads only once Jellyfin restarts, and Jellyfin
    /// says so only in its log (the Dell, 2026-12-01: 0.9.18 waited from 13:50 to 16:26, and a friend went without a
    /// season's subtitles meanwhile).
    /// </summary>
    public static bool AwaitsRestart(Versions versions) => versions.Waiting is { } waiting && (versions.Serving is null || waiting > versions.Serving);
    /// <summary>Said once to an administrator while someone watches, beside <see cref="RestartNow"/>: Mira restarts Jellyfin alone once nobody does.</summary>
    public static string RestartWaits(Version waiting, IReadOnlyList<Viewer> viewers)
    {
        var who = viewers.Count == 1 ? Viewers.Who(viewers[0]) : Lang.Count(viewers.Count, "personne", "personnes", "person", "people");
        return Lang.L($"L’extension Mira {waiting.ToString(3)} attend que Jellyfin redémarre : Mira le redémarrera dès que personne ne regardera (en ce moment : {who}).",
            $"Mira’s extension {waiting.ToString(3)} is waiting for Jellyfin to restart: Mira will restart it once nobody is watching (watching now: {who}).");
    }
    public static string RestartNow => Lang.L("Redémarrer maintenant", "Restart now");
    /// <summary>While Jellyfin restarts to load it: by Mira alone (nobody watching), or by the administrator's <see cref="RestartNow"/>.</summary>
    public static string Restarting(bool asked) => asked
        ? Lang.L("Jellyfin redémarre quelques secondes pour charger la nouvelle extension Mira…", "Jellyfin is restarting for a few seconds to load the new version of Mira’s extension…")
        : Lang.L("Nouvelle version de l’extension Mira : Jellyfin redémarre quelques secondes, personne ne regarde…", "A new version of Mira’s extension: Jellyfin is restarting for a few seconds, nobody is watching…");
    /// <summary>Once restarted: the version it serves, or null when it doesn't answer yet.</summary>
    public static string Restarted(Version? serving) => serving is { } now
        ? Lang.L($"Jellyfin a redémarré : il sert l’extension Mira {now.ToString(3)}.", $"Jellyfin restarted: it serves Mira’s extension {now.ToString(3)}.")
        : Lang.L("Jellyfin n’a pas encore fini de redémarrer : la nouvelle extension Mira sert dès qu’il répond.", "Jellyfin hasn’t finished restarting yet: the new version of Mira’s extension serves as soon as it answers.");
    /// <summary>Why Jellyfin did not take the extension (<see cref="JellyfinClient.AddWebAppAsync"/>), said to the person on a Mac.</summary>
    public static string Problem(WebAppInstall result) => result switch
    {
        WebAppInstall.NotAllowed => Lang.L("Il faut le compte administrateur de Jellyfin pour installer l’extension Mira.", "Installing Mira’s extension needs Jellyfin’s administrator account."),
        WebAppInstall.Unavailable => Lang.L("Jellyfin n’a pas pu télécharger l’extension Mira : vérifie que ton serveur a accès à Internet et qu’il est en version 10.9 ou plus, puis réessaie.",
            "Jellyfin couldn’t download Mira’s extension: check that your server can reach the Internet and runs version 10.9 or later, then try again."),
        _ => Lang.L("Jellyfin finit de redémarrer : l’extension Mira sert dès qu’il répond.", "Jellyfin is finishing its restart: Mira’s extension serves as soon as it answers."),
    };
}

/// <summary>How installing Mira web on Jellyfin went.</summary>
public enum WebAppInstall
{
    /// <summary>Installed, Jellyfin restarted, and /Mira answers.</summary>
    Ready,
    /// <summary>Installed, but Jellyfin has not answered again yet: it will serve /Mira once restarted.</summary>
    Restarting,
    /// <summary>This account may not install plugins (not an administrator of Jellyfin).</summary>
    NotAllowed,
    /// <summary>Jellyfin found no version for itself in Mira's repository (no Internet, or a Jellyfin too old).</summary>
    Unavailable,
}
