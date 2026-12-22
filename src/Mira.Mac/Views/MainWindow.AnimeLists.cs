using Avalonia.Controls;
using Avalonia.Threading;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Mac.Services;
using static Mira.Core.Lang;

namespace Mira.Mac.Views;

/// <summary>
/// « Anime lists », as on Windows (MainWindow.AnimeLists.cs there): AniList and MyAnimeList, kept by Mira's extension on
/// the Jellyfin server; this Mac never talks to either site, it only opens the browser for the approval and hands what
/// comes back (mira://anilist, mira://mal) to the server at once. Here: what the server says of the lists, shared by
/// Réglages → Anime lists (SettingsPage.AnimeLists.cs), « My list » in Discover (DiscoverPage.MyList.cs) and a title's
/// line (DetailPage.AnimeLists.cs), the return of the browser, and the two notices after a playback.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>What the server said last; null while nothing is known, or its extension has no lists (<see cref="AnimeOld"/>).</summary>
    public AnimeListsState? AnimeLists { get; private set; }
    public bool AnimeOld { get; private set; }
    public Exception? AnimeError { get; private set; }
    /// <summary>The site whose approval is open in the browser.</summary>
    public string? AnimeWaiting { get; private set; }
    /// <summary>The page of « My list » kept while this account is open; forgotten or old as soon as an entry changes.</summary>
    public (Session Session, AnimePage Page, DateTimeOffset At)? AnimePageKept { get; set; }
    /// <summary>The lists read again, connected, changed or gone: Réglages, Discover and a title's page draw what they show of them.</summary>
    public event Action? AnimeChanged;
    /// <summary>« My list » no longer stands: read again where it shows.</summary>
    public event Action? AnimePageForgotten;
    private AnimeReturn? _animeBack;
    private int _animeVersion;

    public bool AnimeConnected => AnimeLists is { Connected.Count: > 0 };

    /// <summary>The lists of the account signed in, asked again; what shows them follows.</summary>
    public async Task ReadAnimeListsAsync()
    {
        if (Session is not { } session) return;
        if (_animeBack is { } back) { _animeBack = null; await FinishAnimeSignInAsync(back); return; }
        var version = ++_animeVersion;
        try
        {
            var state = await session.Client.AnimeListsAsync(session.Lifetime);
            if (version != _animeVersion || !ReferenceEquals(session, Session)) return;
            AnimeError = null; TakeAnimeLists(state);
        }
        catch (Exception ex) when (Errors.Expected(ex))
        {
            if (version != _animeVersion || !ReferenceEquals(session, Session)) return;
            // What was known stays; the page says it only when it has nothing to show.
            AnimeError = ex; AnimeChanged?.Invoke();
        }
    }
    private void TakeAnimeLists(AnimeListsState? state)
    {
        var followed = AnimeLists?.Followed?.Site;
        AnimeLists = state; AnimeOld = state is null;
        if (AnimeWaiting is { } site && state?.Connected.Any(x => x.Site == site && x.Problem != AnimeProblem.SignIn) == true) AnimeWaiting = null;
        if (state?.Followed?.Site != followed) ForgetAnimePage();
        AnimeChanged?.Invoke();
    }
    /// <summary>Another account or none: nothing of this one's lists stays.</summary>
    private void ForgetAnimeLists()
    {
        ++_animeVersion; ++_animeFollow; AnimeLists = null; AnimeOld = false; AnimeError = null; AnimeWaiting = null; AnimePageKept = null;
        AnimeChanged?.Invoke();
    }
    /// <summary>« My list » read before no longer stands (another list followed, an entry changed). <paramref name="keep"/>: shown meanwhile.</summary>
    public void ForgetAnimePage(bool keep = false)
    {
        AnimePageKept = keep && AnimePageKept is { } known ? known with { At = DateTimeOffset.MinValue } : null;
        AnimePageForgotten?.Invoke();
    }
    public void OpenAnimeSettings() { if (Current is SettingsPage open) { open.Show("anime"); return; } SettingsPage.OpenAt("anime"); OpenSheet(); }

    /// <summary>A change asked to the server, then what it says of the lists read again; what went wrong is said.</summary>
    public async Task<bool> AnimeAsync(Func<JellyfinClient, CancellationToken, Task> act, string? site = null, bool read = true)
    {
        if (Session is not { } session) return false;
        try { await act(session.Client, session.Lifetime); }
        catch (Exception ex) when (Errors.Expected(ex))
        {
            if (ReferenceEquals(session, Session)) { Notice(AnimeText.Failed(ex, site), tone: NoticeTone.Error); AnimeChanged?.Invoke(); }
            return false;
        }
        if (!ReferenceEquals(session, Session)) return false;
        if (read) await ReadAnimeListsAsync();
        return true;
    }
    /// <summary>An entry changed: told to the lists, what one did not take said, « My list » read again.</summary>
    public async Task ChangeAnimeAsync(Func<JellyfinClient, CancellationToken, Task<IReadOnlyList<string>>> change)
    {
        IReadOnlyList<string> failed = [];
        if (!await AnimeAsync(async (client, ct) => failed = await change(client, ct))) return;
        if (failed.Count > 0) Notice(AnimeText.NotTaken(failed), tone: NoticeTone.Error);
        ForgetAnimePage(keep: true);
    }
    /// <summary>A choice of the page: shown and followed at once, then told to the server; put back when it did not take it.</summary>
    public async Task ChooseAnimeAsync(Func<AnimeChoices, AnimeChoices> change)
    {
        if (AnimeLists is not { } state) return;
        var choices = change(state.Choices); var followed = state.Followed?.Site;
        AnimeLists = state with { Choices = choices };
        if (AnimeLists.Followed?.Site != followed) ForgetAnimePage();
        AnimeChanged?.Invoke();
        if (await AnimeAsync((client, ct) => client.AnimeChooseAsync(choices, ct), read: false) || AnimeLists is null) return;
        AnimeLists = state; AnimeChanged?.Invoke();
    }
    public async Task UndoAnimeAsync(string id)
    {
        var whole = true;
        if (!await AnimeAsync(async (client, ct) => whole = await client.AnimeUndoAsync(id, ct))) return;
        ForgetAnimePage(keep: true);
        if (!whole) Notice(AnimeText.UndoneNotWhole);
    }

    // —— Signing in ——

    public Task ConnectAnimeAsync(string site) => AnimeAsync(async (client, ct) =>
    {
        var address = await client.AnimeSignInAsync(site, ct);
        if (!ReferenceEquals(client, Session?.Client)) return;
        AnimeWaiting = site; AnimeChanged?.Invoke();
        Updates.Open(new Uri(address));
    }, site, read: false);
    public void CancelAnimeSignIn() { AnimeWaiting = null; AnimeChanged?.Invoke(); }

    /// <summary>The browser came back: handed to the server, which only takes a sign-in this account asked for lately.</summary>
    private async Task FinishAnimeSignInAsync(AnimeReturn back)
    {
        // Mira was closed meanwhile: kept in memory until the account is open.
        if (Session is not { } session) { _animeBack = back; return; }
        AnimeWaiting = null;
        if (back.Refused) { AnimeChanged?.Invoke(); Notice(AnimeText.Refused(back.Site)); return; }
        var version = ++_animeVersion;
        try
        {
            var state = await session.Client.AnimeSignedInAsync(back, session.Lifetime);
            if (version != _animeVersion || !ReferenceEquals(session, Session)) return;
            AnimeError = null; TakeAnimeLists(state);
            OpenAnimeSettings();
        }
        catch (Exception ex) when (Errors.Expected(ex))
        {
            if (!ReferenceEquals(session, Session)) return;
            Notice(AnimeText.Failed(ex, back.Site), tone: NoticeTone.Error); await ReadAnimeListsAsync();
        }
    }

    // —— A title of the list, a season Mira could not tell ——

    /// <summary>A season Mira could not tell, from a notice or Réglages: its page, then the chooser on it.</summary>
    public async Task OpenUnsureAsync(AnimeUnsure season)
    {
        if (Session is not { } session) return;
        try
        {
            var item = await session.ItemAsync(season.ItemId);
            if (!ReferenceEquals(session, Session)) return;
            var page = new DetailPage(this, item);
            await NavigateAsync(page);
            if (ReferenceEquals(session, Session) && Current == page) page.ChooseAnime(season.Season, season.Episode);
        }
        catch (Exception ex) when (Errors.Expected(ex)) { if (ReferenceEquals(session, Session)) Notice(Errors.Friendly(ex), tone: NoticeTone.Error); }
    }

    // —— After a playback ——

    private int _animeFollow;
    /// <summary>
    /// Back from the player: the server ticks when Jellyfin marks the episode as watched, a moment later. Said twice only:
    /// the first episode ever ticked (« Undo »), and a season Mira cannot tell (« Choose… »), once each season.
    /// </summary>
    private async Task FollowAnimeAfterPlaybackAsync()
    {
        if (!AnimeConnected || !AnimeLists!.Choices.Tick || InParty) return;
        var turn = ++_animeFollow; var session = Session;
        foreach (var wait in new[] { 6, 20 })
        {
            await Task.Delay(TimeSpan.FromSeconds(wait));
            if (turn != _animeFollow || _closing || !ReferenceEquals(session, Session)) return;
            var before = AnimeLists?.Sent.FirstOrDefault()?.Id;
            await ReadAnimeListsAsync();
            if (turn != _animeFollow || AnimeLists is not { } state || !ReferenceEquals(session, Session)) return;
            if (state.Sent.FirstOrDefault()?.Id != before) ForgetAnimePage(keep: true);
            // Another episode plays over the window: said after it, not on it.
            if (Watching) return;
            if (state.First is { } first)
            {
                Notice(AnimeText.FirstTicked(first), AnimeText.Undo, () => _ = UndoAnimeAsync(first.Id));
                await SayAnimeAsync("first");
                return;
            }
            if (state.Unsure.FirstOrDefault(x => !x.Said) is { } season)
            {
                Notice(AnimeText.NotTicked(season), AnimeText.Choose, () => _ = OpenUnsureAsync(season));
                await SayAnimeAsync(season.Key);
                return;
            }
        }
    }
    /// <summary>A notice shown: never again, on any device. Not told (the server out of reach): it may show once more.</summary>
    private async Task SayAnimeAsync(string what)
    {
        try { if (Session is { } session) await session.Client.AnimeSaidAsync(what, session.Lifetime); }
        catch (Exception ex) when (Errors.Expected(ex)) { }
    }
}
