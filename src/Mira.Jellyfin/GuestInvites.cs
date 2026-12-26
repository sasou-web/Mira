using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mira.Core;

namespace Mira.Jellyfin;

/// <summary>
/// « Inviter par lien »: the links an administrator made for guests, each with its Jellyfin account (hidden, made for
/// it, deleted with it). A link serves one device, the first that opens it; it lasts until the host takes it back, or
/// until it went <see cref="Unused"/> without serving. Kept in one file beside the plugins' settings, so that a
/// restart of Jellyfin keeps the links sent; the session tokens only by their hash. Free of ASP.NET, on a clock of its
/// own, for the tests (<see cref="GuestController"/> and <see cref="InvitesController"/> serve it, the plugin's own
/// in Plugin.Invites).
/// </summary>
public sealed partial class GuestInvites
{
    /// <summary>A link that served nothing for this long stops working, and its account goes.</summary>
    public static readonly TimeSpan Unused = TimeSpan.FromDays(7);
    /// <summary>Links at once: each is an account on Jellyfin.</summary>
    public const int MaxInvites = 20;
    /// <summary>Devices one party link lets in at once (each its own guest account).</summary>
    public const int MaxPartyGuests = 12;
    /// <summary>Openings of a link tried from one address, then from all, within a minute.</summary>
    public const int TriesPerAddress = 10, TriesInAll = 60;
    // A link in use is written down again at most this often: its last use only moves its end.
    private static readonly TimeSpan Touch = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    private readonly object _gate = new();
    private readonly string? _file;
    private readonly Func<DateTimeOffset> _now;
    private readonly Dictionary<string, Queue<DateTimeOffset>> _tries = new(StringComparer.Ordinal);
    private readonly Queue<DateTimeOffset> _allTries = new();
    // Accounts made on Jellyfin and not yet in the list (between Users/New and Add): not orphans, whatever a sweep finds.
    private readonly Dictionary<string, DateTimeOffset> _making = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan Making = TimeSpan.FromMinutes(10);
    private Store _store = new();

    public GuestInvites(string? file, Func<DateTimeOffset> now)
    {
        _file = file;
        _now = now;
        Load();
    }

    /// <summary>The address the guests' links start with (« https://pc.tailnet.ts.net »); null until it is given.</summary>
    public string? Address
    {
        get { lock (_gate) { return _store.Address; } }
    }

    /// <summary>The API key of Jellyfin that deletes the accounts of links gone unused when no administrator is there.</summary>
    public string? Key
    {
        get { lock (_gate) { return _store.Key; } }
        set { lock (_gate) { _store.Key = value; Save(); } }
    }

    /// <summary>
    /// The address the links start with: HTTPS, a name and nothing after it but « / » or « /Mira »; null takes it away.
    /// False, nothing changed, for any other.
    /// </summary>
    public bool SetAddress(string? address)
    {
        var clean = CleanAddress(address);
        if (address is not null && clean is null)
        {
            return false;
        }

        lock (_gate)
        {
            _store.Address = clean;
            Save();
        }

        return true;
    }

    /// <summary>The origin of an address as the links use it; null when it is not HTTPS to a name.</summary>
    public static string? CleanAddress(string? address)
    {
        if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || uri.HostNameType != UriHostNameType.Dns || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return null;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.Length > 0 && !path.Equals("/Mira", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
    }

    /// <summary>Every link, the newest first.</summary>
    public IReadOnlyList<GuestInvite> All()
    {
        lock (_gate)
        {
            return [.. _store.Invites.OrderByDescending(x => x.Created).Select(x => x.Copy())];
        }
    }

    public int Count
    {
        get { lock (_gate) { return _store.Invites.Count; } }
    }

    /// <summary>
    /// A new link, its account made (<paramref name="userId"/>; its password is never kept); for a guest come by a
    /// party link, that link's code and the device it is for, from the start.
    /// </summary>
    public GuestInvite Add(string name, string userId, string hostId, string hostName, string? party = null, string? device = null)
    {
        lock (_gate)
        {
            var now = _now();
            var invite = new GuestInvite
            {
                Id = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)).ToLowerInvariant(),
                Code = GuestRoutes.NewCode(), Name = name, UserId = userId, HostId = hostId, HostName = hostName,
                Created = now, Used = now, Party = party, Device = device,
            };
            _making.Remove(userId);
            _store.Invites.Add(invite);
            Save();
            return invite.Copy();
        }
    }

    /// <summary>
    /// The guest made for a device that opened a party link (<see cref="Opening.Join"/>), checked again now that its
    /// account is made: the party may have been made again meanwhile, filled up, or the same device may have got a
    /// guest by a second tap. Then the account just made goes (to delete) and the device gets its guest, or null.
    /// </summary>
    public GuestInvite? JoinParty(string name, string userId, string partyCode, string device)
    {
        lock (_gate)
        {
            var now = _now();
            var party = _store.Parties.FirstOrDefault(x => Same(x.Code, partyCode));
            var mine = party is null ? null : _store.Invites.FirstOrDefault(x => x.Party is not null && Same(x.Party, party.Code) && x.Device == device && now - x.Used < Unused);
            if (party is null || mine is not null || _store.Invites.Count >= MaxInvites
                || _store.Invites.Count(x => x.Party is not null && Same(x.Party, party.Code)) >= MaxPartyGuests)
            {
                _making.Remove(userId);
                _store.Gone.Add(userId);
                Save();
                return mine?.Copy();
            }

            return Add(name, userId, party.HostId, party.HostName, party.Code, device);
        }
    }

    /// <summary>A link taken back: no longer in the list, its account to delete. Null when there is none.</summary>
    public GuestInvite? Remove(string id)
    {
        lock (_gate)
        {
            var invite = _store.Invites.FirstOrDefault(x => x.Id == id);
            if (invite is null)
            {
                return null;
            }

            Retire(invite);
            Save();
            return invite.Copy();
        }
    }

    /// <summary>Links gone unused: out of the list, their accounts to delete. Then every account still to delete.</summary>
    public IReadOnlyList<string> Sweep()
    {
        lock (_gate)
        {
            var now = _now();
            var old = _store.Invites.Where(x => now - x.Used >= Unused).ToList();
            foreach (var invite in old)
            {
                Retire(invite);
            }

            if (old.Count > 0)
            {
                Save();
            }

            return [.. _store.Gone];
        }
    }

    /// <summary>
    /// An account Jellyfin just made for a guest, not yet in the list: no sweep takes it for an orphan meanwhile
    /// (<see cref="Orphans"/>). <see cref="Add"/> ends it, or <see cref="Unmade"/> when the account went again.
    /// </summary>
    public void Made(string userId)
    {
        lock (_gate)
        {
            _making[userId] = _now();
        }
    }

    public void Unmade(string userId)
    {
        lock (_gate)
        {
            _making.Remove(userId);
        }
    }

    /// <summary>
    /// The guests' accounts Jellyfin has (<paramref name="guestAccounts"/>: those marked as a guest's,
    /// <see cref="GuestRoutes.IsGuestAccount"/>) that no link holds, nor any being made: an account whose link was lost
    /// (the file of the links unreadable, a crash between two writes), to delete. How many were found.
    /// </summary>
    public int Orphans(IEnumerable<string> guestAccounts)
    {
        lock (_gate)
        {
            var now = _now();
            foreach (var old in _making.Where(x => now - x.Value >= Making).Select(x => x.Key).ToList())
            {
                _making.Remove(old);
            }

            var found = 0;
            foreach (var userId in guestAccounts.Where(GuestRoutes.IsId))
            {
                if (_making.ContainsKey(userId) || _store.Invites.Any(x => SameId(x.UserId, userId)) || _store.Gone.Any(x => SameId(x, userId)))
                {
                    continue;
                }

                _store.Gone.Add(userId);
                found++;
            }

            if (found > 0)
            {
                Save();
            }

            return found;
        }
    }

    /// <summary>
    /// A link out of the list, its account to delete. Its session stays a guest's (<see cref="IsGuestToken"/>) until the
    /// account is deleted (<see cref="Deleted"/>): Jellyfin keeps serving that session until then, and it must never reach
    /// Jellyfin's API outside the gateway meanwhile (a sweep that failed, or ran before; a host gone).
    /// </summary>
    private void Retire(GuestInvite invite)
    {
        _store.Invites.Remove(invite);
        _store.Gone.Add(invite.UserId);
        if (invite.Token is { } token)
        {
            _store.GoneTokens[token] = invite.UserId;
        }
    }

    private static bool SameId(string a, string b) =>
        string.Equals(a.Replace("-", "", StringComparison.Ordinal), b.Replace("-", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a session token is a guest's, of any link (no use counted): what may reach Jellyfin only through the gateway.</summary>
    public bool IsGuestToken(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        var hash = GuestRoutes.TokenHash(token);
        lock (_gate)
        {
            return _store.Invites.Any(x => x.Token is not null && Same(x.Token, hash)) || _store.GoneTokens.Keys.Any(x => Same(x, hash));
        }
    }

    /// <summary>Whether an account is a guest's, of a link or of a party, or one on its way out: never a profile of the home.</summary>
    public bool IsGuestAccount(string? userId)
    {
        if (string.IsNullOrEmpty(userId))
        {
            return false;
        }

        lock (_gate)
        {
            return _store.Invites.Any(x => SameId(x.UserId, userId)) || _store.Gone.Any(x => SameId(x, userId))
                || _making.Keys.Any(x => SameId(x, userId));
        }
    }

    /// <summary>An account deleted from Jellyfin (or already gone there): nothing more to do for it.</summary>
    public void Deleted(string userId)
    {
        lock (_gate)
        {
            var tokens = _store.GoneTokens.Where(x => SameId(x.Value, userId)).Select(x => x.Key).ToList();
            foreach (var token in tokens)
            {
                _store.GoneTokens.Remove(token);
            }

            if (_store.Gone.Remove(userId) | tokens.Count > 0)
            {
                Save();
            }
        }
    }

    /// <summary>
    /// « Ta party »: the one link of a host (<paramref name="hostId"/>), made the first time it is asked for, the same
    /// afterwards, whoever opens it: each device that opens it gets a guest of its own (<see cref="OpenParty"/>).
    /// </summary>
    public GuestParty PartyOf(string hostId, string hostName)
    {
        lock (_gate)
        {
            var party = _store.Parties.FirstOrDefault(x => x.HostId == hostId);
            if (party is null)
            {
                party = new GuestParty { Code = GuestRoutes.NewCode(), HostId = hostId, HostName = hostName, Created = _now() };
                _store.Parties.Add(party);
                Save();
            }

            HostNamed(hostId, hostName);
            return party.Copy();
        }
    }

    /// <summary>
    /// A host's name as Jellyfin has it now. Renamed: their groups carry the new name, so their party and every guest they
    /// already let in follow it, or those guests would no longer find the group. True when it changed anything.
    /// </summary>
    public bool HostNamed(string hostId, string hostName)
    {
        if (string.IsNullOrEmpty(hostName))
        {
            return false;
        }

        lock (_gate)
        {
            var parties = _store.Parties.Where(x => SameId(x.HostId, hostId) && x.HostName != hostName).ToList();
            var guests = _store.Invites.Where(x => SameId(x.HostId, hostId) && x.HostName != hostName).ToList();
            if (parties.Count + guests.Count == 0)
            {
                return false;
            }

            parties.ForEach(x => x.HostName = hostName);
            guests.ForEach(x => x.HostName = hostName);
            Save();
            return true;
        }
    }

    /// <summary>
    /// A host's party link made again: the old one stops at once, and the guests it let in go, with their accounts.
    /// </summary>
    public GuestParty NewParty(string hostId, string hostName)
    {
        lock (_gate)
        {
            var old = _store.Parties.FirstOrDefault(x => x.HostId == hostId);
            if (old is not null)
            {
                _store.Parties.Remove(old);
                foreach (var guest in _store.Invites.Where(x => x.Party is not null && Same(x.Party, old.Code)).ToList())
                {
                    Retire(guest);
                }
            }

            var party = new GuestParty { Code = GuestRoutes.NewCode(), HostId = hostId, HostName = hostName, Created = _now() };
            _store.Parties.Add(party);
            Save();
            HostNamed(hostId, hostName);
            return party.Copy();
        }
    }

    /// <summary>
    /// The account of a host deleted from Jellyfin: their party link and the links they made stop, and the guests' accounts
    /// go (a party link answered « host: … » for a host gone, seen on the Dell, 2026-12-03). True when anything went.
    /// </summary>
    public bool HostGone(string hostId) => HostsGone(x => SameId(x, hostId));

    /// <summary>
    /// Every host that is no longer among Jellyfin's accounts (<paramref name="accounts"/>, all of them): gone as by
    /// <see cref="HostGone"/>. Nothing goes when the list is empty (Jellyfin's accounts unread). How many hosts went.
    /// </summary>
    public int HostsGone(IEnumerable<string> accounts)
    {
        var known = accounts.Where(GuestRoutes.IsId).Select(x => x.Replace("-", "", StringComparison.Ordinal)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (known.Count == 0)
        {
            return 0;
        }

        var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HostsGone(x =>
        {
            var missing = GuestRoutes.IsId(x) && !known.Contains(x.Replace("-", "", StringComparison.Ordinal));
            if (missing)
            {
                gone.Add(x.Replace("-", "", StringComparison.Ordinal));
            }

            return missing;
        });
        return gone.Count;
    }

    private bool HostsGone(Func<string, bool> gone)
    {
        lock (_gate)
        {
            var parties = _store.Parties.RemoveAll(x => gone(x.HostId));
            var guests = _store.Invites.Where(x => gone(x.HostId)).ToList();
            foreach (var guest in guests)
            {
                Retire(guest);
            }

            if (parties + guests.Count == 0)
            {
                return false;
            }

            Save();
            return true;
        }
    }

    /// <summary>The party of a code; null for any other code.</summary>
    public GuestParty? Party(string? code)
    {
        if (!GuestRoutes.IsCode(code))
        {
            return null;
        }

        lock (_gate)
        {
            return _store.Parties.FirstOrDefault(x => Same(x.Code, code!))?.Copy();
        }
    }

    /// <summary>The guests a party link let in, the newest first.</summary>
    public IReadOnlyList<GuestInvite> Guests(string partyCode)
    {
        lock (_gate)
        {
            return [.. _store.Invites.Where(x => x.Party is not null && Same(x.Party, partyCode)).OrderByDescending(x => x.Created).Select(x => x.Copy())];
        }
    }

    /// <summary>
    /// A party link opened by a device: its guest when this device came before (<see cref="Opening.Opened"/>), else a
    /// guest to make (<see cref="Opening.Join"/>, the party given), unless the code is no party, the party is full,
    /// every link is taken, or too many tries came within a minute.
    /// </summary>
    public (Opening Result, GuestInvite? Invite, GuestParty? Party) OpenParty(string? code, string device, string from)
    {
        lock (_gate)
        {
            var now = _now();
            if (!Try(from, now))
            {
                return (Opening.TooMany, null, null);
            }

            var party = GuestRoutes.IsCode(code) ? _store.Parties.FirstOrDefault(x => Same(x.Code, code!)) : null;
            if (party is null)
            {
                return (Opening.Unknown, null, null);
            }

            var mine = _store.Invites.FirstOrDefault(x => x.Party is not null && Same(x.Party, party.Code) && x.Device == device && now - x.Used < Unused);
            if (mine is not null)
            {
                return (Opening.Opened, mine.Copy(), party.Copy());
            }

            if (_store.Invites.Count >= MaxInvites || _store.Invites.Count(x => x.Party is not null && Same(x.Party, party.Code)) >= MaxPartyGuests)
            {
                return (Opening.Full, null, party.Copy());
            }

            return (Opening.Join, null, party.Copy());
        }
    }

    public enum Opening { Opened, Unknown, OtherDevice, TooMany, Join, Full }

    /// <summary>
    /// A link opened by a device: refused when its code is no link (or one gone unused), when it already served another
    /// device, or when too many tries came within a minute (<paramref name="from"/>: the address they come from).
    /// </summary>
    public (Opening Result, GuestInvite? Invite) Open(string? code, string device, string from)
    {
        lock (_gate)
        {
            var now = _now();
            if (!Try(from, now))
            {
                return (Opening.TooMany, null);
            }

            var invite = GuestRoutes.IsCode(code) ? _store.Invites.FirstOrDefault(x => Same(x.Code, code!)) : null;
            if (invite is null || now - invite.Used >= Unused)
            {
                return (Opening.Unknown, null);
            }

            if (invite.Device is not null && invite.Device != device)
            {
                return (Opening.OtherDevice, null);
            }

            return (Opening.Opened, invite.Copy());
        }
    }

    /// <summary>
    /// The session Jellyfin gave the device that opened the link: the link is that device's from now on, and only this
    /// session goes through the gateway. False when the link went meanwhile, or another device took it.
    /// </summary>
    public bool Opened(string id, string device, string deviceName, string token)
    {
        lock (_gate)
        {
            var invite = _store.Invites.FirstOrDefault(x => x.Id == id);
            if (invite is null || (invite.Device is not null && invite.Device != device))
            {
                return false;
            }

            invite.Device = device;
            invite.DeviceName = deviceName;
            invite.Token = GuestRoutes.TokenHash(token);
            invite.Used = _now();
            Save();
            return true;
        }
    }

    /// <summary>The link of a session token while it serves (its last use moved); null for any other token.</summary>
    public GuestInvite? ByToken(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        var hash = GuestRoutes.TokenHash(token);
        lock (_gate)
        {
            var now = _now();
            var invite = _store.Invites.FirstOrDefault(x => x.Token is not null && Same(x.Token, hash));
            if (invite is null || now - invite.Used >= Unused)
            {
                return null;
            }

            if (now - invite.Used >= Touch)
            {
                invite.Used = now;
                Save();
            }

            return invite.Copy();
        }
    }

    private bool Try(string from, DateTimeOffset now)
    {
        var minute = now - TimeSpan.FromMinutes(1);
        while (_allTries.Count > 0 && _allTries.Peek() <= minute)
        {
            _allTries.Dequeue();
        }

        foreach (var key in _tries.Where(x => x.Value.All(t => t <= minute)).Select(x => x.Key).ToList())
        {
            _tries.Remove(key);
        }

        if (!_tries.TryGetValue(from, out var mine))
        {
            _tries[from] = mine = new Queue<DateTimeOffset>();
        }

        while (mine.Count > 0 && mine.Peek() <= minute)
        {
            mine.Dequeue();
        }

        if (mine.Count >= TriesPerAddress || _allTries.Count >= TriesInAll)
        {
            return false;
        }

        mine.Enqueue(now);
        _allTries.Enqueue(now);
        return true;
    }

    private static bool Same(string a, string b) =>
        System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));

    private void Load()
    {
        ServerSecrets.Restrict(_file);
        // Held by another program: thrown, so that nothing is kept nor written (ServerFile).
        if (ServerFile.Read(_file) is not { } text)
        {
            return;
        }

        try
        {
            ServerSecrets.Plain();
            _store = JsonSerializer.Deserialize<Store>(text, Json) ?? new Store();
            ServerFile.Whole(_store.Invites, _store.Parties, _store.Gone, _store.GoneTokens);
            _store.Gone.RemoveAll(x => !GuestRoutes.IsId(x));
            foreach (var stale in _store.GoneTokens.Where(x => !GuestRoutes.IsId(x.Value)).Select(x => x.Key).ToList())
            {
                _store.GoneTokens.Remove(stale);
            }

            // A link whose code no longer opens (sealed by another Windows account) goes, its account with it.
            foreach (var lost in _store.Invites.Where(x => !string.IsNullOrEmpty(x.Id) && GuestRoutes.IsId(x.UserId) && !GuestRoutes.IsCode(x.Code)).ToList())
            {
                Retire(lost);
            }

            _store.Invites.RemoveAll(x => string.IsNullOrEmpty(x.Id) || !GuestRoutes.IsId(x.UserId) || !GuestRoutes.IsCode(x.Code));
            _store.Parties.RemoveAll(x => !GuestRoutes.IsCode(x.Code) || string.IsNullOrEmpty(x.HostId));
            if ((ServerSecrets.Plain() && ServerSecrets.Sealing) || Passwords().IsMatch(text))
            {
                // Written by 0.9.15 or older: the codes and the API key in clear, each guest's password kept. Sealed
                // now, and the passwords forgotten (a guest's session is opened without it: GuestController.Open).
                Save();
            }
        }
        catch (JsonException)
        {
            // Unreadable: put aside; the links start again empty, but the accounts it still names go (to delete), and
            // the API key it held is kept, so that nothing of it stays on Jellyfin. Accounts it no longer names: found
            // by their mark (Orphans).
            ServerFile.PutAside(_file!, _now());
            _store = Salvage(text);
            Save();
        }
    }

    /// <summary>
    /// What an unreadable file of links still says, read as text: the guests' accounts (each « userId », those of
    /// « gone ») to delete, and the plugin's API key. Never a host's account: they are under another name (« hostId »).
    /// </summary>
    internal static Store Salvage(string? text)
    {
        var store = new Store();
        if (string.IsNullOrEmpty(text))
        {
            return store;
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(text, "\"userId\"\\s*:\\s*\"([0-9a-fA-F-]{32,36})\"", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)))
        {
            ids.Add(match.Groups[1].Value);
        }

        var gone = System.Text.RegularExpressions.Regex.Match(text, "\"gone\"\\s*:\\s*\\[([^\\]]*)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        if (gone.Success)
        {
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(gone.Groups[1].Value, "\"([0-9a-fA-F-]{32,36})\"", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)))
            {
                ids.Add(match.Groups[1].Value);
            }
        }

        store.Gone.AddRange(ids.Where(GuestRoutes.IsId));
        // Sealed, the key is base64 that the file writes escaped (« + » as « \u002B »): read as the JSON string it is.
        var key = System.Text.RegularExpressions.Regex.Match(text, "\"key\"\\s*:\\s*(\"[^\"]{32,2048}\")", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        string? written = null;
        try { written = key.Success ? JsonSerializer.Deserialize<string>(key.Groups[1].Value) : null; }
        catch (JsonException) { }
        store.Key = written is not null && ServerSecrets.Open(written) is { } opened && System.Text.RegularExpressions.Regex.IsMatch(opened, "^[0-9a-fA-F]{32}$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)) ? opened : null;
        return store;
    }

    private void Save()
    {
        if (_file is null)
        {
            return;
        }

        try
        {
            ServerSecrets.Write(_file, JsonSerializer.Serialize(_store, Json));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Kept in memory until the next change: a restart of Jellyfin would forget it.
        }
    }

    // A guest's password, as 0.9.15 and older kept it.
    [System.Text.RegularExpressions.GeneratedRegex("\"password\"\\s*:", System.Text.RegularExpressions.RegexOptions.None, 1000)]
    private static partial System.Text.RegularExpressions.Regex Passwords();

    internal sealed class Store
    {
        public string? Address { get; set; }
        /// <summary>Sealed in the file (<see cref="ServerSecrets"/>).</summary>
        [JsonConverter(typeof(ServerSecrets.Sealed))]
        public string? Key { get; set; }
        public List<GuestInvite> Invites { get; set; } = [];
        /// <summary>Each host's party link (<see cref="PartyOf"/>).</summary>
        public List<GuestParty> Parties { get; set; } = [];
        /// <summary>Accounts of links taken back or gone unused, still on Jellyfin until deleted there.</summary>
        public List<string> Gone { get; set; } = [];
        /// <summary>The session of each of those accounts (its hash, <see cref="GuestRoutes.TokenHash"/>), still a guest's until the account is deleted.</summary>
        public Dictionary<string, string> GoneTokens { get; set; } = new(StringComparer.Ordinal);
    }
}

/// <summary>One link (see <see cref="GuestInvites"/>).</summary>
public sealed class GuestInvite
{
    public string Id { get; set; } = "";
    /// <summary>What opens the link: sealed in the file (<see cref="ServerSecrets"/>).</summary>
    [JsonConverter(typeof(ServerSecrets.Sealed))]
    public string Code { get; set; } = "";
    /// <summary>The guest's name, their account's on Jellyfin: what the group shows.</summary>
    public string Name { get; set; } = "";
    public string UserId { get; set; } = "";
    /// <summary>The administrator who made it: their groups are the only ones the guest sees and joins.</summary>
    public string HostId { get; set; } = "";
    public string HostName { get; set; } = "";
    public DateTimeOffset Created { get; set; }
    /// <summary>When it last served (or was made): its end is <see cref="GuestInvites.Unused"/> after.</summary>
    public DateTimeOffset Used { get; set; }
    /// <summary>The device it serves, once opened: Mira web's id for it.</summary>
    public string? Device { get; set; }
    public string? DeviceName { get; set; }
    /// <summary>The hash of the session Jellyfin gave that device (<see cref="GuestRoutes.TokenHash"/>).</summary>
    public string? Token { get; set; }
    /// <summary>The code of the party link that let this guest in; null for a link of its own.</summary>
    public string? Party { get; set; }

    public GuestInvite Copy() => (GuestInvite)MemberwiseClone();
}

/// <summary>A host's party link (see <see cref="GuestInvites.PartyOf"/>).</summary>
public sealed class GuestParty
{
    /// <summary>What opens the party link: sealed in the file (<see cref="ServerSecrets"/>).</summary>
    [JsonConverter(typeof(ServerSecrets.Sealed))]
    public string Code { get; set; } = "";
    /// <summary>The account that hosts: its groups are the ones the party's guests see and join.</summary>
    public string HostId { get; set; } = "";
    public string HostName { get; set; } = "";
    public DateTimeOffset Created { get; set; }

    public GuestParty Copy() => (GuestParty)MemberwiseClone();
}
