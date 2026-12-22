using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Mira.Core;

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

    // Each file read the first time it is needed; held by another program then, its property throws (FileHeldException)
    // and nothing of it is kept nor written until it is read (ReadOnce).
    private static string? _invitesFile;
    private static readonly ReadOnce<GuestInvites> OneInvites = new(() => new(_invitesFile, () => DateTimeOffset.UtcNow));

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
        _listsFile = Path.Combine(applicationPaths.PluginConfigurationsPath, "Mira.lists.json");
        ListsCache = Path.Combine(applicationPaths.CachePath, "mira-lists");

        // A proof key kept in clear by 0.9.15 or older is sealed at start, not only once an app first asks for a proof.
        if (File.Exists(_proofFile))
        {
            _ = ProofSecret;
        }
    }

    private static string? _listsFile;
    private static readonly ReadOnce<AnimeStore> OneLists = new(() => new(_listsFile));

    /// <summary>« Anime lists »: each account's keys, choices, journal, and the seasons linked by hand.</summary>
    public static AnimeStore Lists => OneLists.Value;

    /// <summary>Where the lists last read and the table of the seasons are kept: lost with Jellyfin's cache, read again.</summary>
    public static string? ListsCache { get; private set; }

    private static string? _friendsFile;
    private static readonly ReadOnce<FriendInvites> OneFriends = new(() => new(_friendsFile, () => DateTimeOffset.UtcNow));

    /// <summary>« Inviter un ami » by a link: the invitations and the devices of friends that came in by one.</summary>
    public static FriendInvites Friends => OneFriends.Value;

    private static string? _subtitlesFile, _journalFile, _queueFile, _syncKeptFile;
    private static readonly ReadOnce<Mira.Core.Subtitles.SubtitleSyncKept> OneSyncKept = new(() => new(_syncKeptFile));

    /// <summary>« Sync the season »: where each subtitle track belongs, kept for every player (<see cref="SubtitleSyncController"/>).</summary>
    public static Mira.Core.Subtitles.SubtitleSyncKept SyncKept => OneSyncKept.Value;

    private static string? _proofFile;
    private static string? _homeFile;
    private static readonly ReadOnce<HomeFamily> OneHome = new(() => new(_homeFile, () => DateTimeOffset.UtcNow));
    private static string? _homeTailnetFile;
    private static readonly ReadOnce<HomeTailnet> OneHomeTailnet = new(() => new(_homeTailnetFile, () => DateTimeOffset.UtcNow));

    /// <summary>« Le foyer » away from home: the OAuth client of the tailnet and the nodes still to delete.</summary>
    public static HomeTailnet HomeTailnet => OneHomeTailnet.Value;

    /// <summary>« Le foyer »: its password, profiles and devices, read from their file the first time they are needed.</summary>
    public static HomeFamily Home => OneHome.Value;

    private static readonly ReadOnce<byte[]> OneProofSecret = new(() => ProofSecrets.Read(_proofFile) ?? throw new FileHeldException(_proofFile ?? "Mira.proof.key"));

    /// <summary>The secret behind each account's proof key (<see cref="ProofController"/>), made the first time it is needed; null when it cannot be read or kept for now.</summary>
    public static byte[]? ProofSecret
    {
        get
        {
            try { return OneProofSecret.Value; }
            catch (FileHeldException) { return null; }
        }
    }

    private static readonly ReadOnce<SubtitleConfig> OneSubtitles = new(() => new(_subtitlesFile));
    private static readonly ReadOnce<SubtitleJournal> OneJournal = new(() => new(_journalFile));
    private static readonly ReadOnce<SubtitleQueue> OneQueue = new(() => new(_queueFile));

    /// <summary>The settings of « Sous-titres automatiques », read from their file the first time they are needed.</summary>
    public static SubtitleConfig Subtitles => OneSubtitles.Value;

    /// <summary>What « Sous-titres automatiques » did lately.</summary>
    public static SubtitleJournal SubtitleJournal => OneJournal.Value;

    /// <summary>The titles « Sous-titres automatiques » still looks for.</summary>
    public static SubtitleQueue SubtitleQueue => OneQueue.Value;

    /// <summary>Whether Jellyfin made the plugin, its file of links known: <see cref="Invites"/> may be read.</summary>
    public static bool InvitesReady => Volatile.Read(ref _invitesFile) is not null;

    /// <summary>The guests' links, read from their file the first time they are needed.</summary>
    public static GuestInvites Invites => OneInvites.Value;

    public override string Name => "Mira";
    public override Guid Id => PluginId;
    public override string Description =>
        "The server side of Mira for Windows, Mac and iPhone: the party link, guests without an account, downloads on the server PC, subtitles found automatically.";
}
