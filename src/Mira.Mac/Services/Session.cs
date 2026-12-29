using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Mira.Core;
using Mira.Core.Tailscale;
using static Mira.Core.Lang;

namespace Mira.Mac.Services;

/// <summary>
/// One signed-in Jellyfin account: its client, its local cache and progress queue (shared with the Windows app's
/// Mira.Core), its artwork, and the server's change notifications.
/// </summary>
public sealed class Session : IAsyncDisposable
{
    public JellyfinClient Client { get; }
    public LibraryStore Store { get; }
    /// <summary>The account's choices as this Mac last kept them, read as its cache opened (<see cref="AccountChoices.Open"/>).</summary>
    public JsonObject? KeptChoices { get; }
    public SyncService Sync { get; }
    public Images Images { get; }
    /// <summary>The room titles take on the server, kept for the pages (TitleStorage).</summary>
    public TitleSizes Sizes { get; }
    /// <summary>The genres' names Jellyfin gave the lists so far: a genre clicked on a title's page finds its other names there.</summary>
    public HashSet<string> Genres { get; } = new(StringComparer.Ordinal);
    public Connection Connection => Client.Connection;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Dictionary<string, (DateTimeOffset Expires, object Task)> _requests = [];

    /// <param name="handler">Another way to reach Jellyfin: the self-check's stand-in server.</param>
    public Session(Connection connection, Profile profile, HttpMessageHandler? handler = null)
    {
        // The cache first: when even a new one cannot be written, nothing else has been opened.
        Store = new LibraryStore(profile.DirectoryPath, AccountData.LibraryProfile(connection));
        KeptChoices = AccountChoices.Document(Store);
        Client = new JellyfinClient(connection, handler);
        Sync = new SyncService(Client, Store);
        Images = new Images(Client, profile.DirectoryPath) { WarmDetails = WarmDetailsAsync };
        Sizes = new TitleSizes(Client);
        Lifetime = _lifetime.Token;
    }

    /// <summary>Ends with the session: what is sent for it stops when it closes.</summary>
    public CancellationToken Lifetime { get; }
    /// <summary>
    /// Calls <paramref name="changed"/> (on a worker thread) when the library changes on the server, <paramref name="listening"/>
    /// when the connection opens or closes, and <paramref name="syncPlay"/> with each message of « Regarder ensemble ».
    /// </summary>
    /// <param name="remote">Jellyfin's remote control (RemoteControl): only for this Mac's own account, never a party's guest.</param>
    /// <param name="titles">The titles Jellyfin read again (a subtitle file added to the one playing, <see cref="NewSubtitles"/>).</param>
    public void Listen(Action changed, Action<bool>? listening = null, Action<string, JsonElement>? syncPlay = null, Action<RemoteCommand>? remote = null, Action<IReadOnlyList<string>>? titles = null) => _ = ListenSafelyAsync(changed, listening, syncPlay, remote, titles);
    /// <summary>
    /// How many times Jellyfin said its library changed: titles added or removed, a library made. A page asks its libraries,
    /// genres and years once, then again only when this moved (B2-9): a genre that came with a new title was in no filter.
    /// </summary>
    public int LibraryChanges => Volatile.Read(ref _libraryChanges);
    public void LibraryChanged() => Interlocked.Increment(ref _libraryChanges);
    private int _libraryChanges;
    private async Task ListenSafelyAsync(Action changed, Action<bool>? listening, Action<string, JsonElement>? syncPlay, Action<RemoteCommand>? remote, Action<IReadOnlyList<string>>? titles)
    {
        try { await Client.ListenAsync(changed, Lifetime, listening, syncPlay, remote, LibraryChanged, titles); }
        catch (OperationCanceledException) { }
    }

    // Short-lived request sharing for the title pages (2 minutes, as Windows' MetadataCache): a card hovered asks for its
    // page's details (WarmDetailsAsync), the page opened takes them; a page read again (after a playback, a mark, its
    // refresh) drops them first (Forget).
    public Task<MediaItem> ItemAsync(string id) => Shared("item:" + id, () => Client.ItemAsync(id));
    public Task<ItemsResult> EpisodesAsync(string id) => Shared("episodes:" + id, () => Client.EpisodesAsync(id));
    public Task<ItemsResult> SimilarAsync(string id) => Shared("similar:" + id, () => Client.SimilarAsync(id));
    public Task<Saga?> SagaAsync(string id) => Shared("saga:" + id, () => Client.SagaAsync(id));
    public void Forget() => _requests.Clear();
    /// <summary>
    /// A card hovered a moment, as Windows' WarmItemAsync: its details and, for a series, its episodes asked before the
    /// click, through the sharing above, so that its page opens on them. Never fails: the page asks again.
    /// </summary>
    public async Task WarmDetailsAsync(MediaItem item)
    {
        try
        {
            await ItemAsync(item.Id);
            if (item.Type == "Series") await EpisodesAsync(item.Id);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }
    /// <summary>
    /// TheTVDB's episodes of every series (one request for the whole library), kept a minute for this session as on
    /// Windows (MainWindow.Calendar.cs): a series' page opened, read again or come back to asks for them once a minute at
    /// most, rather than at each refresh. Not dropped by <see cref="Forget"/>: <see cref="ForgetVirtualEpisodes"/> once the
    /// library changed under them (an episode placed).
    /// </summary>
    public Task<List<MediaItem>> VirtualEpisodesAsync()
    {
        if (_virtualEpisodes is { } kept && DateTimeOffset.UtcNow - kept.Asked < TimeSpan.FromMinutes(1) && !kept.Task.IsFaulted && !kept.Task.IsCanceled) return kept.Task;
        var asked = Client.VirtualEpisodesAsync(Lifetime);
        _virtualEpisodes = (DateTimeOffset.UtcNow, asked);
        return asked;
    }
    public void ForgetVirtualEpisodes() => _virtualEpisodes = null;
    private (DateTimeOffset Asked, Task<List<MediaItem>> Task)? _virtualEpisodes;
    private Task<T> Shared<T>(string key, Func<Task<T>> load)
    {
        if (_requests.TryGetValue(key, out var hit) && hit.Expires > DateTimeOffset.UtcNow && hit.Task is Task<T> task && !task.IsFaulted && !task.IsCanceled) return task;
        if (_requests.Count > 256) _requests.Clear();
        var pending = load(); _requests[key] = (DateTimeOffset.UtcNow.AddMinutes(2), pending); return pending;
    }

    /// <summary>Jellyfin's next episode of a series, with the progress still waiting to be sent applied.</summary>
    public async Task<MediaItem?> NextEpisodeAsync(string seriesId)
    {
        try
        {
            var next = await Client.NextEpisodeAsync(seriesId);
            if (next is not null) await Task.Run(() => Errors.TryCache(() => Store.ApplyLocalProgress([next])));
            // Jellyfin may still return the episode whose watched report is queued locally.
            return next?.UserData.Played == true ? null : next;
        }
        catch (Exception ex) when (Errors.Expected(ex)) { return null; }
    }

    public async ValueTask DisposeAsync() => await CloseAsync(signOut: false);
    /// <summary>Closes the session and ends it on Jellyfin too. False when Jellyfin could not be told (see LogoutAsync).</summary>
    public Task<bool> SignOutAsync() => CloseAsync(signOut: true);
    private async Task<bool> CloseAsync(bool signOut)
    {
        _lifetime.Cancel();
        // The last reports get a short chance to leave; the rest wait in SQLite for the next launch.
        await Sync.DisposeAsync();
        // After them: they still need the token Jellyfin forgets.
        var closed = signOut && await Client.LogoutAsync();
        Client.Dispose();
        _lifetime.Dispose();
        return closed;
    }
}

/// <summary>The errors Mira expects from the network and the disk, and how it words them.</summary>
public static class Errors
{
    public static bool Expected(Exception e) => ExpectedErrors.Are(e) || e is TimeoutException;
    public static string Friendly(Exception ex) => ex switch
    {
        UnauthorizedAccessException => ex.Message,
        UserInputException => ex.Message,
        ServerDiscoveryException => ex.Message,
        // Through « Tailscale intégré »: why the node could not reach Jellyfin's PC (MainWindow.Say says it with its device).
        _ when TailnetNetwork.Find(ex) is { } node && TailnetText.Problem(node.Code) is { } said => said,
        OperationCanceledException or TimeoutException => L("Jellyfin met trop de temps à répondre.", "Jellyfin is taking too long to answer."),
        HttpRequestException h when h.StatusCode is not null => h.Message,
        HttpRequestException => L("Le serveur Jellyfin est momentanément inaccessible.", "Can’t reach the Jellyfin server right now."),
        SqliteException => L("Le stockage local de Mira est indisponible (disque plein ou fichier occupé) : libère de la place sur le disque, ou relance Mira.", "Mira’s local storage is unavailable (full disk or file in use): free up some disk space, or open Mira again."),
        _ => L("L’opération n’a pas abouti. Vérifie la connexion et réessaie.", "That didn’t work. Check the connection and try again.")
    };
    /// <summary>The local cache is a bonus: a full disk, a locked or damaged database leaves Jellyfin's answer, or nothing, on screen.</summary>
    public static T? TryCache<T>(Func<T> read) { try { return read(); } catch (Exception ex) when (CacheFailure(ex)) { return default; } }
    public static void TryCache(Action write) { try { write(); } catch (Exception ex) when (CacheFailure(ex)) { } }
    private static bool CacheFailure(Exception ex) => ex is SqliteException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException;
}
