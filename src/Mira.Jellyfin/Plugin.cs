using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Mira.Jellyfin;

/// <summary>
/// Mira's extension for Jellyfin: the plugin only declares itself; its controllers serve « Ta party », the guests'
/// gateway, the relay of « Télécharger sur le PC serveur » and the rest under /Mira. It has no settings (Jellyfin's base class, which records the
/// plugin's version, comes with an empty configuration). What it keeps on the server: the guests' links of « Inviter
/// par lien » (<see cref="GuestInvites"/>), in one file beside the plugins' settings, and their accounts on Jellyfin;
/// the series followed of « Suivre une série » (<see cref="TorLinkRelay"/>), in another file there; « Le foyer »
/// (<see cref="HomeFamily"/>), in a third.
/// </summary>
public sealed class Plugin : BasePlugin<BasePluginConfiguration>
{
    public static readonly Guid PluginId = new("4ea89259-3350-45b0-8045-f1ab627214dd");

    private static readonly object Gate = new();
    private static string? _invitesFile;
    private static GuestInvites? _invites;

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        // Beside the plugins' settings: an update of the plugin (another folder) keeps the links.
        _invitesFile = Path.Combine(applicationPaths.PluginConfigurationsPath, "Mira.invites.json");
        TorLinkRelay.FollowsFile = Path.Combine(applicationPaths.PluginConfigurationsPath, "Mira.follows.json");
        _subtitlesFile = Path.Combine(applicationPaths.PluginConfigurationsPath, "Mira.subtitles.json");
        _journalFile = Path.Combine(applicationPaths.PluginConfigurationsPath, "Mira.subtitles-journal.json");
        _queueFile = Path.Combine(applicationPaths.PluginConfigurationsPath, "Mira.subtitles-queue.json");
        _syncKeptFile = Path.Combine(applicationPaths.PluginConfigurationsPath, "Mira.subtitles-sync.json");
        TvdbOrders.File = Path.Combine(applicationPaths.PluginConfigurationsPath, "Mira.tvdb-orders.json");
        _proofFile = Path.Combine(applicationPaths.PluginConfigurationsPath, "Mira.proof.key");
        _homeFile = Path.Combine(applicationPaths.PluginConfigurationsPath, "Mira.home.json");
        _homeTailnetFile = Path.Combine(applicationPaths.PluginConfigurationsPath, "Mira.home-tailnet.json");
        _friendsFile = Path.Combine(applicationPaths.PluginConfigurationsPath, "Mira.friends.json");

        // A proof key kept in clear by 0.9.15 or older is sealed at start, not only once an app first asks for a proof.
        if (File.Exists(_proofFile))
        {
            _ = ProofSecret;
        }
    }

    private static string? _friendsFile;
    private static FriendInvites? _friends;

    /// <summary>« Inviter un ami » by a link: the invitations and the devices of friends that came in by one.</summary>
    public static FriendInvites Friends
    {
        get { lock (Gate) return _friends ??= new FriendInvites(_friendsFile, () => DateTimeOffset.UtcNow); }
    }

    private static string? _subtitlesFile, _journalFile, _queueFile, _syncKeptFile;
    private static Mira.Core.Subtitles.SubtitleSyncKept? _syncKept;

    /// <summary>« Sync the season »: where each subtitle track belongs, kept for every player (<see cref="SubtitleSyncController"/>).</summary>
    public static Mira.Core.Subtitles.SubtitleSyncKept SyncKept
    {
        get { lock (Gate) return _syncKept ??= new Mira.Core.Subtitles.SubtitleSyncKept(_syncKeptFile); }
    }

    private static string? _proofFile;
    private static string? _homeFile;
    private static HomeFamily? _home;
    private static string? _homeTailnetFile;
    private static HomeTailnet? _homeTailnet;

    /// <summary>« Le foyer » away from home: the OAuth client of the tailnet and the nodes still to delete.</summary>
    public static HomeTailnet HomeTailnet
    {
        get { lock (Gate) return _homeTailnet ??= new HomeTailnet(_homeTailnetFile, () => DateTimeOffset.UtcNow); }
    }

    /// <summary>« Le foyer »: its password, profiles and devices, read from their file the first time they are needed.</summary>
    public static HomeFamily Home
    {
        get { lock (Gate) return _home ??= new HomeFamily(_homeFile, () => DateTimeOffset.UtcNow); }
    }

    private static byte[]? _proofSecret;

    /// <summary>The secret behind each account's proof key (<see cref="ProofController"/>), made the first time it is needed; null when it cannot be kept.</summary>
    public static byte[]? ProofSecret
    {
        get { lock (Gate) return _proofSecret ??= ProofSecrets.Read(_proofFile); }
    }
    private static SubtitleConfig? _subtitles;
    private static SubtitleJournal? _journal;
    private static SubtitleQueue? _queue;

    /// <summary>The settings of « Sous-titres automatiques », read from their file the first time they are needed.</summary>
    public static SubtitleConfig Subtitles
    {
        get { lock (Gate) return _subtitles ??= new SubtitleConfig(_subtitlesFile); }
    }

    /// <summary>What « Sous-titres automatiques » did lately.</summary>
    public static SubtitleJournal SubtitleJournal
    {
        get { lock (Gate) return _journal ??= new SubtitleJournal(_journalFile); }
    }

    /// <summary>The titles « Sous-titres automatiques » still looks for.</summary>
    public static SubtitleQueue SubtitleQueue
    {
        get { lock (Gate) return _queue ??= new SubtitleQueue(_queueFile); }
    }

    /// <summary>Whether Jellyfin made the plugin, its file of links known: <see cref="Invites"/> may be read.</summary>
    public static bool InvitesReady
    {
        get { lock (Gate) return _invitesFile is not null; }
    }

    /// <summary>The guests' links, read from their file the first time they are needed.</summary>
    public static GuestInvites Invites
    {
        get
        {
            lock (Gate)
            {
                return _invites ??= new GuestInvites(_invitesFile, () => DateTimeOffset.UtcNow);
            }
        }
    }

    public override string Name => "Mira";
    public override Guid Id => PluginId;
    public override string Description =>
        "The server side of Mira for Windows, Mac and iPhone: the party link, guests without an account, downloads on the server PC, subtitles found automatically.";
}
