using System.Net;
using System.Text.Json.Serialization;
using Mira.Core.TorLink;

namespace Mira.Core.Family;

/// <summary>A profile of the home: a Jellyfin account its administrator offered (never an administrator's), with a PIN or not.</summary>
public sealed record HomeProfile(string Id, string Name, string? ImageTag, bool Pin);

/// <summary>This device let into the home (POST Mira/home/join): its home token, once; the profiles; the device id its profiles' sessions use.</summary>
public sealed record HomeJoined(string Token, IReadOnlyList<HomeProfile> Profiles, string DeviceId);

/// <summary>The profiles this device may open (GET Mira/home/profiles), the one it has open.</summary>
public sealed record HomeProfiles(IReadOnlyList<HomeProfile> Profiles, string? Current, string DeviceId);

/// <summary>Why the home said no (<see cref="HomeRefusedException"/>).</summary>
public enum HomeRefusal
{
    /// <summary>This Jellyfin has no home (turned off, or never on).</summary>
    NoHome,
    /// <summary>Not the home's password.</summary>
    Wrong,
    /// <summary>Too many tries: a few minutes to wait.</summary>
    TooMany,
    /// <summary>The home has its most devices.</summary>
    Full,
    /// <summary>This device is no longer in the home (removed, the password changed): its password again.</summary>
    OutOfHome,
    /// <summary>The profile is no longer in the home.</summary>
    NotInHome,
    /// <summary>The profile has a PIN: asked.</summary>
    PinAsked,
    /// <summary>Not the profile's PIN.</summary>
    PinWrong,
    /// <summary>Too many wrong PINs: <see cref="HomeRefusedException.Wait"/> seconds to wait.</summary>
    PinWait,
    /// <summary>Jellyfin did not answer the extension, or an administrator must first open the home's settings.</summary>
    NotReady,
    /// <summary>Anything else, said in the extension's words.</summary>
    Other,
}

/// <summary>The home's refusal, in the extension's words (in Mira's language), and what it means.</summary>
public sealed class HomeRefusedException(string message, HttpStatusCode status, HomeRefusal kind, int? left = null, int? wait = null) : RelayRefusedException(message, status)
{
    public HomeRefusal Kind { get; } = kind;
    /// <summary>The PIN's tries left before the wait.</summary>
    public int? Left { get; } = left;
    /// <summary>The seconds to wait before another PIN.</summary>
    public int? Wait { get; } = wait;
    /// <summary>The address that refused: the home's own, or the one it was found at (<see cref="HomeMove"/>), where to ask what follows.</summary>
    public string? At { get; internal set; }
}

/// <summary>
/// This device in a home, kept protected on it (DPAPI, the keychain): where the home's Jellyfin is, its own id, its
/// name, the home token, the device id of its profiles' sessions, whether it is reached through the home's own node (a
/// home link), and the profiles last read, for the hall to show at once.
/// </summary>
public sealed record HomeMembership
{
    public required string Server { get; init; }
    public string? ServerId { get; init; }
    public required string Name { get; init; }
    public required string Token { get; init; }
    public required string DeviceId { get; init; }
    /// <summary>Joined from a home link: <see cref="Server"/> is on the home's tailnet, reached through the home's node.</summary>
    public bool ThroughTailnet { get; init; }
    public IReadOnlyList<HomeProfile> Profiles { get; init; } = [];
    /// <summary>The profile open on this device, as the home last said.</summary>
    public string? Current { get; init; }
    /// <summary>« Ask every time Mira opens », of this device (off at first): « Who's watching? » at each start, not the last profile (<see cref="HomeStart"/>).</summary>
    public bool AskEveryOpening { get; init; }

    /// <summary>Still the same home (its server, at whatever address, and its token), however its profiles, open profile or
    /// settings were read again since: a profile opened while the hall reads the profiles again, or finds the home at another
    /// address (<see cref="HomeMove"/>), belongs to the membership that reading left.</summary>
    public bool SameHome(HomeMembership? other) => other is not null && other.Token == Token && (other.Server == Server || ServerMove.SameId(other.ServerId, ServerId));

    /// <summary>
    /// This device back in a home it was in (its password changed, removed then let in again, a new link): what was chosen
    /// on it stays, « Ask every time Mira opens » (it turned itself off, 2026-12-25). The same Jellyfin by its id, at
    /// whatever address; by its address when an id is not known. Another home starts with its own.
    /// </summary>
    public HomeMembership WithChoicesOf(HomeMembership? before) =>
        before is not null && (before.ServerId is { Length: > 0 } && ServerId is { Length: > 0 } ? ServerMove.SameId(before.ServerId, ServerId) : HomeStart.SameServer(before.Server, Server))
            ? this with { AskEveryOpening = before.AskEveryOpening } : this;
}

// ---- The administrator's side ----

/// <summary>An account of the server as the home's settings show it; <see cref="Download"/>: it may use TorLink (an administrator always).</summary>
public sealed record HomeAccount(string Id, string Name, string? ImageTag, bool Admin, bool Disabled, bool Offered, bool Pin, bool AllLibraries, string? MaxRating, bool Download = false);

/// <summary>
/// A device in the home: its name, when it joined and was last seen, the profile it has open. <see cref="Waiting"/>: put
/// out by the home's new password and still on its Tailscale network, where typing it is enough to come back; removed
/// like another device. An older extension never says it.
/// </summary>
public sealed record HomeDeviceInfo(string Id, string Name, DateTimeOffset Joined, DateTimeOffset Seen, string? Profile, string? ProfileName, bool Waiting = false);

/// <summary>
/// The home as its administrator sees it (GET Mira/home/settings). <paramref name="Stays"/>: asked by a profile open on a
/// device of the home, which stays in it when the password is changed from there; an older extension never says it.
/// </summary>
public sealed record HomeSettings(bool Home, DateTimeOffset? Changed, int MinPassword, IReadOnlyList<HomeAccount> Profiles, IReadOnlyList<HomeDeviceInfo> Devices, bool Stays = false);

/// <summary>What the administrator writes once in their tailnet's policy, and the OAuth client's scopes.</summary>
public sealed record HomeTailnetSetup(string Tag, string TagOwners, string Grant, IReadOnlyList<string> Scopes);

/// <summary>A rule of the tailnet's policy that lets the home's devices go further than Jellyfin.</summary>
public sealed record HomeOpenRule(string Section, int Number, IReadOnlyList<string> Sources);

/// <summary>
/// What Mira would change in the tailnet's policy (<see cref="HomeGuide.Change"/>): « tag » (added to tagOwners), « grant »
/// (the rule to Jellyfin), « narrow » (a rule's sources, as they become).
/// </summary>
public sealed record HomePolicyChange(string Kind, string? Section, int Number, IReadOnlyList<string>? Sources);

/// <summary>A device of the home's tag on the tailnet, and the home's device it is, when it is one.</summary>
public sealed record HomeTailnetNode(string Id, string Name, IReadOnlyList<string> Addresses, DateTimeOffset? Created, DateTimeOffset? LastSeen, string? Device, string? DeviceName);

/// <summary>
/// The home on its administrator's tailnet (GET Mira/home/tailnet): connected by an OAuth client or not, the server's
/// Tailscale address, what to write once, and the policy's verdict (<see cref="HomeText.Policy"/>).
/// </summary>
public sealed record HomeTailnetState
{
    public bool Connected { get; init; }
    public DateTimeOffset? ConnectedAt { get; init; }
    public string? ClientId { get; init; }
    public string? Server { get; init; }
    public int Port { get; init; }
    public HomeTailnetSetup? Setup { get; init; }
    public string? Policy { get; init; }
    public IReadOnlyList<HomeOpenRule> Open { get; init; } = [];
    /// <summary>What Mira can change itself for the policy to be right (POST Mira/home/tailnet/fix); null when it can't, or needn't.</summary>
    public IReadOnlyList<HomePolicyChange>? Fix { get; init; }
    /// <summary>The OAuth client can do more than the home needs (« All »): its secret, kept on the server, is worth too much.</summary>
    public bool Broad { get; init; }
    /// <summary>The scopes the home needs that the client lacks (auth_keys, devices:core, policy_file).</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];
    /// <summary>Whether the tailnet's policy has the home's tag (unknown, so true, when it could not be read).</summary>
    public bool Tag { get; init; } = true;
    /// <summary>The policy's lines Mira's fix adds or changes (« See the exact lines »).</summary>
    public IReadOnlyList<string>? Lines { get; init; }
    /// <summary>Until when Mira's fix of the policy can be undone; null when it can't.</summary>
    public DateTimeOffset? UndoUntil { get; init; }
    public IReadOnlyList<HomeTailnetNode> Devices { get; init; } = [];
}

/// <summary>
/// The administrator's side refused something of the tailnet (connect, fix, undo): the extension's words, its code
/// (« too-broad », « missing », « refused », « no-write »…, read by <see cref="HomeGuide.Trouble"/>), the scopes missing,
/// and whether the client's id is to be typed apart (the secret did not carry it, or Tailscale refused it).
/// </summary>
public sealed class HomeTailnetRefusedException(string message, HttpStatusCode status, string? policy, IReadOnlyList<string> missing, bool needsId) : RelayRefusedException(message, status)
{
    public string? Policy { get; } = policy;
    public IReadOnlyList<string> Missing { get; } = missing;
    public bool NeedsId { get; } = needsId;
}

/// <summary>A home link made (POST Mira/home/link), and when its key ends.</summary>
public sealed record HomeLinkMade(string Link, DateTimeOffset Expires)
{
    /// <summary>How long the extension makes one last (HomeTailnet.LinkLife).</summary>
    private static readonly TimeSpan Life = TimeSpan.FromHours(48);
    /// <summary>
    /// Whether it can still be sent: not ended, and no device of <paramref name="devices"/> came into the home since it was
    /// made, by the server's own clock. A link works once: sent again after that, it said « already used » to the next one.
    /// </summary>
    public bool Waits(IEnumerable<HomeDeviceInfo> devices, DateTimeOffset now) => Expires > now && !devices.Any(x => x.Joined >= Expires - Life);
}

/// <summary>A link refused because of the tailnet (409, 502): its policy's verdict, in the extension's words.</summary>
public sealed class HomeLinkRefusedException(string message, HttpStatusCode status, string? policy, IReadOnlyList<HomeOpenRule> open) : RelayRefusedException(message, status)
{
    public string? Policy { get; } = policy;
    public IReadOnlyList<HomeOpenRule> Open { get; } = open;
}

internal sealed record HomeAnswer
{
    [JsonPropertyName("home")] public bool Home { get; init; }
    [JsonPropertyName("token")] public string? Token { get; init; }
    [JsonPropertyName("profiles")] public List<HomeProfile>? Profiles { get; init; }
    [JsonPropertyName("current")] public string? Current { get; init; }
    [JsonPropertyName("deviceId")] public string? DeviceId { get; init; }
    [JsonPropertyName("accessToken")] public string? AccessToken { get; init; }
    [JsonPropertyName("userId")] public string? UserId { get; init; }
    [JsonPropertyName("userName")] public string? UserName { get; init; }
    [JsonPropertyName("serverId")] public string? ServerId { get; init; }
    [JsonPropertyName("error")] public string? Error { get; init; }
    [JsonPropertyName("pin")] public bool Pin { get; init; }
    [JsonPropertyName("left")] public int? Left { get; init; }
    [JsonPropertyName("wait")] public int? Wait { get; init; }
    [JsonPropertyName("policy")] public string? Policy { get; init; }
    [JsonPropertyName("open")] public List<HomeOpenRule>? Open { get; init; }
    [JsonPropertyName("link")] public string? Link { get; init; }
    [JsonPropertyName("missing")] public List<string>? Missing { get; init; }
    [JsonPropertyName("needsId")] public bool NeedsId { get; init; }
    [JsonPropertyName("expires")] public DateTimeOffset? Expires { get; init; }
}
