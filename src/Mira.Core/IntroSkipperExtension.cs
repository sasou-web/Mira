using System.Text.Json.Nodes;
using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>
/// The Intro Skipper plugin for Jellyfin (idea 9 of 2026-11-18, its GitHub accepted by ogsas the same day): Jellyfin
/// listens to the episodes of each season and finds their opening and end credits itself (audio fingerprints, black
/// frames, chapter names), then gives them as media segments, which Mira already reads (<see cref="PlaybackMarkers"/>).
/// Mira installs it as it does TheTVDB's (<see cref="TvdbExtension"/>): its catalog on GitHub registered in Jellyfin,
/// the plugin installed, Jellyfin restarted, the first analysis started. Only the server talks to GitHub, to read the
/// catalog and download the plugin, then for its updates (and jsDelivr, for the logo the catalog names); the plugin itself sends nothing (its skip-button style from
/// jsDelivr only comes with a button of its own page, which Mira never presses).
/// </summary>
public static class IntroSkipperExtension
{
    public static readonly Guid PluginId = new("c83d86bb-a1e0-4c35-a113-e2101cf4ee6b");
    public const string PluginName = "Intro Skipper";
    /// <summary>Its catalogs, one per Jellyfin generation: a plugin built for one doesn't load on another.</summary>
    public const string RepositoryBase = "https://raw.githubusercontent.com/intro-skipper/manifest/main/";
    /// <summary>Its analysis, which Jellyfin also runs each night (and the plugin on each new episode).</summary>
    public const string AnalysisTask = "IntroSkipperDetectSegmentsTask";

    /// <summary>
    /// The catalog for a Jellyfin of <paramref name="serverVersion"/> (« 10.10.7 », « 12.4.0 »): 10.9, 10.10, 10.11, then
    /// 12.0 for every 12.x; null for a version it has none for, or unreadable.
    /// </summary>
    public static string? RepositoryFor(string? serverVersion)
    {
        if (!Version.TryParse(serverVersion?.Split('-', '+')[0], out var version)) return null;
        var folder = version switch
        {
            { Major: 10, Minor: >= 9 and <= 11 } => $"10.{version.Minor}",
            { Major: 12 } => "12.0",
            _ => null,
        };
        return folder is null ? null : RepositoryBase + folder + "/manifest.json";
    }

    /// <summary>A catalog of Intro Skipper's already registered (its GitHub, jsDelivr's copy or intro-skipper.org): kept rather than another added.</summary>
    public static bool IsRepository(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https"
        && (uri.Host is "intro-skipper.org" or "www.intro-skipper.org" || uri.AbsolutePath.StartsWith("/intro-skipper/", StringComparison.OrdinalIgnoreCase)
            || uri.AbsolutePath.StartsWith("/gh/intro-skipper/", StringComparison.OrdinalIgnoreCase));

    /// <summary>The plugin as Jellyfin lists it (GET Plugins), as <see cref="TvdbExtension.Read"/> reads TheTVDB's.</summary>
    public static TvdbExtension.State Read(JsonArray plugins) => TvdbExtension.Read(plugins, PluginId);

    /// <summary>What goes out, said before turning it on and beside the setting.</summary>
    public static string Privacy => L(
        "Ton serveur Jellyfin (pas Mira) lit le catalogue d’Intro Skipper sur GitHub et y télécharge l’extension, puis ses mises à jour, et son logo sur jsDelivr : GitHub et jsDelivr voient l’adresse IP du serveur. L’analyse se fait sur le serveur, rien de tes épisodes ne sort.",
        "Your Jellyfin server (not Mira) reads Intro Skipper’s catalog on GitHub and downloads the plugin from there, then its updates, and its logo from jsDelivr: GitHub and jsDelivr see the server’s IP address. The analysis happens on the server; nothing of your episodes leaves it.");
}
