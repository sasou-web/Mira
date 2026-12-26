using System.Diagnostics;
using Mira.Core;

namespace Mira.Desktop;

/// <summary>
/// The start on the Home kept from the last time (smoothness lot 5, 2026-12-06), as the Mac opens: the account's library
/// cache is opened and read while the built-in Tailscale node is checked, then its Home is drawn whole (« Recently
/// added », « Continue watching » with its next episodes, the rows above the grid, the « New in … » rows of its
/// libraries) before Jellyfin answers. The black lifts on it (RenderLibrary, RevealStartupAsync), and Jellyfin's answer,
/// when it brings the same, moves nothing. Each cache is one account's (<see cref="AccountData.LibraryProfile"/>): another
/// account, a home's profile or a friend's server never draws what is not theirs.
/// </summary>
public partial class MainWindow
{
    /// <summary>The start, step by step from the process' creation (<see cref="StartupTimeline"/>); --start-check times each of its starts with a new one.</summary>
    private static StartupTimeline StartTimes = new(ProcessStart());
    private static DateTimeOffset ProcessStart()
    {
        try { using var process = Process.GetCurrentProcess(); return new DateTimeOffset(process.StartTime); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return DateTimeOffset.Now; }
    }

    /// <summary>The library cache of the account saved on this PC, opened and read at the start; null once its opening took it, or another's did.</summary>
    private (string Profile, Task<(LibraryStore Store, KeptHome? Kept)> Opened)? _storeAhead;
    /// <summary>
    /// Opens <paramref name="connection"/>'s library cache and reads what its Home draws, off the window's thread, while
    /// the start checks the node of « Tailscale intégré » (mira-tailscale's 20 MB hashed): both came one after the other.
    /// </summary>
    private void OpenStoreAhead(Connection connection)
    {
        var directory = _profile.DirectoryPath;
        var opened = Task.Run(() => OpenStore(directory, connection));
        // Never taken (« Who's watching? » opened another profile): its failure is not one to write down.
        _ = opened.ContinueWith(static failed => failed.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        _storeAhead = (AccountData.LibraryProfile(connection), opened);
    }
    /// <summary>An account's library cache opened, and what its Home draws read (all empty when the cache cannot be read).</summary>
    private static (LibraryStore Store, KeptHome? Kept) OpenStore(string directory, Connection connection)
    {
        var store = new LibraryStore(directory, AccountData.LibraryProfile(connection));
        return (store, TryCache(store.ReadHome));
    }
    /// <summary>The cache opened ahead when it is this connection's; dropped either way, an account opens once.</summary>
    private Task<(LibraryStore Store, KeptHome? Kept)>? TakeStoreAhead(Connection connection)
    {
        var ahead = _storeAhead; _storeAhead = null;
        return ahead is { } known && known.Profile == AccountData.LibraryProfile(connection) ? known.Opened : null;
    }

    /// <summary>
    /// The account's Home as its last refresh left it, before Jellyfin answers: what this PC and the account played lately
    /// (the order of « Continue watching »), its libraries (their « New in … » rows and the Library filter), the season
    /// thumbnails its episodes carry (not asked again), then the page itself.
    /// </summary>
    private void ShowKeptHome(KeptHome kept)
    {
        _catalog.RecentPlayback = ContinueWatching.History(kept.RecentPlayback.Concat(kept.PlayedLately)); _catalog.HiddenResume = kept.HiddenResume;
        if (kept.Libraries is { } libraries) ShowLibraries(libraries);
        // The filters' genres, years and languages, and the chips of Movies and Shows: offered at once, read again behind.
        if (kept.Choices is { } choices) { PopulateFilters(choices.Filters, LibraryFilters.LanguagesSupported(choices.ServerVersion)); _choicesKept = choices; ShowFileFilters(); }
        foreach (var (type, genres) in kept.Genres) _pageGenres[type] = genres;
        _seasonThumbs.Seed(kept.Resume.Concat(kept.NextUp));
        // Movies and Shows grouped at once as Jellyfin last said, asked again behind them (GroupingAsync).
        if (kept.Grouping is { } grouping && _client is { } client) _grouping = (client, grouping.Index, new(grouping.Choices, StringComparer.OrdinalIgnoreCase), null, false);
        if (kept.Home is not { } home) return;
        (_catalog.Items, _catalog.TotalCount, _catalog.Resume, _catalog.NextUp, _catalog.Shelves) = (home.Items, home.TotalRecordCount, kept.Resume, kept.NextUp, kept.Shelves);
        _catalog.Loading = false; RenderLibrary();
        StartTimes.Mark(StartupTimeline.KeptHome, DateTimeOffset.Now);
    }
}
