namespace Mira.Core;

/// <summary>
/// The catalogue of the Windows app, free of WPF: which list is shown (page, favourites, library, person, studio, saga), what Jellyfin
/// gave for it, « Continuer à regarder » and the rules that turn them into titles, the banner, an empty page and the
/// demo. MainWindow.Catalog keeps one and draws it.
/// </summary>
public sealed class Catalog
{
    /// <summary>"home", "Movie", "Series", "library", "search" or "offline" (the titles kept on this PC, from no request).</summary>
    public string View { get; set; } = "home";
    /// <summary>Only the favourites of the current view (films, series, library, search): a filter like the others.</summary>
    public bool Favorites { get; set; }
    /// <summary>One Jellyfin library, or all of them.</summary>
    public string? ParentId { get; set; }
    /// <summary>
    /// Only the titles of one actor or director, chosen from a title page (Directed says which) or from a search (null:
    /// Jellyfin does not say what they did).
    /// </summary>
    public (string Id, string Name, bool? Directed)? Person { get; set; }
    /// <summary>The actors and directors whose name matches the search, shown above its titles (<see cref="SearchesPeople"/>).</summary>
    public List<MediaItem> People { get; set; } = [];
    /// <summary>Only the titles of one studio (« Studio Ghibli »), chosen from a title page or from a search.</summary>
    public (string Id, string Name)? Studio { get; set; }
    /// <summary>The studios whose name matches the search (« Ghibli »), shown above its titles: a title's search never looks at them.</summary>
    public List<MediaItem> Studios { get; set; } = [];
    /// <summary>Only the titles of one saga (a Jellyfin collection) found by a search, in the order they came out.</summary>
    public (string Id, string Name)? Saga { get; set; }
    /// <summary>
    /// Every collection of the account, by name (« See all » of Home's « Collections » row, point 16): Your library with
    /// its collections only, as their stacked cards, reached from that row alone (not in the rail).
    /// </summary>
    public bool AllCollections { get; set; }
    /// <summary>The episodes and the sagas whose name matches the search, shown under its titles, as in Mira web.</summary>
    public List<MediaItem> Episodes { get; set; } = [];
    public List<MediaItem> Sagas { get; set; } = [];
    /// <summary>The list shown: Jellyfin's titles, those of a grouped collection given as its card (<see cref="CollectionShelf"/>).</summary>
    public List<MediaItem> Items
    {
        get => _items;
        set { _items = value; Fetched = value.Count; Absorbed = 0; }
    }
    private List<MediaItem> _items = [];
    /// <summary>How many titles the list has on Jellyfin, beyond the pages loaded (those sent to the Recycle Bin left out).</summary>
    public int TotalCount { get => _total; set => _total = _listed = value; }
    private int _total;
    /// <summary>
    /// How many Jellyfin itself counts in the list, a title just sent to the Recycle Bin included until its scan: where
    /// paging stops. Measured against the shown count, a title trashed from the last page hid the list's last one (GPT-C02).
    /// </summary>
    private int _listed;
    /// <summary>How many titles Jellyfin sent for this list: where its next page starts (a collection's card stands for several).</summary>
    public int Fetched { get; private set; }
    /// <summary>Titles sent that a collection's card took the place of.</summary>
    public int Absorbed { get; private set; }
    /// <summary>The collections grouped in this account's library, once Jellyfin said (none until then: titles show one by one).</summary>
    public CollectionShelf.Index Grouping { get; set => field = WithoutTrashed(value); } = CollectionShelf.Index.None;
    /// <summary>
    /// Movies, Shows and Your library, without a search, a person's, a studio's or a collection's titles: a place of the
    /// library, asked for every title (never Jellyfin's own « Group movies into collections »). Home and the search show
    /// the titles themselves.
    /// </summary>
    public bool Place(string search) => View is "Movie" or "Series" or "library" && search.Length == 0 && Person is null && Studio is null && Saga is null && !AllCollections;
    /// <summary>
    /// Where a grouped collection shows as one card: a <see cref="Place"/> without Favorites, a filter or a sort that
    /// measures a title (<see cref="CollectionShelf.Groups"/>). A library chosen is a place, like Movies: it keeps them.
    /// </summary>
    public bool Groups(string search, CatalogQuery query) =>
        CollectionShelf.Groups(Place(search), Favorites, query.Genre is not null || query.Year is not null || query.Played is not null || query.MoreFilters > 0, query.Sort);
    /// <summary>Jellyfin may have more of this list than it sent.</summary>
    public bool HasMore => Fetched > 0 && Fetched < _listed;
    /// <summary>« 25 titles · 1 collection »: the titles a card stands for are not counted again.</summary>
    public string CountLine
    {
        get
        {
            // A collection listed by itself (Your library with Favorites) is a collection too, not a title.
            if (AllCollections) return Count(TotalCount, "collection", "collections", "collection", "collections");
            var boxes = Items.Count(x => x.Shelf is null && x.Type == "BoxSet");
            var cards = Items.Count(x => x.Shelf is not null) + boxes;
            return cards == 0 ? CountText(TotalCount) : CollectionShelf.GridCount(Math.Max(0, TotalCount - Absorbed - boxes), cards);
        }
    }
    public List<MediaItem> Resume { get; set; } = [];
    public List<MediaItem> NextUp { get; set; } = [];
    /// <summary>What was played on this PC, newest first, kept in the library cache.</summary>
    public List<MediaItem> RecentPlayback { get; set; } = [];
    /// <summary>Films and series taken out of « Continuer à regarder », with when; kept per account in its library cache.</summary>
    public Dictionary<string, DateTimeOffset> HiddenResume { get; set; } = [];
    /// <summary>The home page's rows beside Continuer à regarder and the grid: « favorites », « library:id » (<see cref="HomeLayout"/>).</summary>
    public Dictionary<string, List<MediaItem>> Shelves { get; set; } = [];
    /// <summary>Nothing to show yet: the page shows placeholders.</summary>
    public bool Loading { get; set; }

    /// <summary>The list the cards on screen belong to (<see cref="Key"/>), once Jellyfin or the cache gave it.</summary>
    public string? Shown { get; set; }

    /// <summary>Jellyfin did not answer for the list asked, and no copy of it was kept: its page says so, not « empty ».</summary>
    public bool Silent { get; set; }

    /// <summary>The home page, not searched: the banner, « Continuer à regarder » and the latest titles.</summary>
    public bool IsHome(string search) => View == "home" && search.Length == 0;
    /// <summary>Jellyfin's item types for this page.</summary>
    public string Types => AllCollections ? "BoxSet" : View is "Movie" or "Series" ? View : "Movie,Series";
    /// <summary>
    /// What the favourites ask Jellyfin for: films, series and collections (a collection's page has its heart; checked on
    /// Jellyfin 12.1: one request gives them together, with or without collapseBoxSetItems).
    /// </summary>
    public const string FavoriteTypes = "Movie,Series,BoxSet";
    /// <summary>
    /// The types a page asks: Your library with Favorites (no search, person, studio or saga) has the collections made
    /// favourites too; Movies and Shows with Favorites only show titles, a collection being neither.
    /// </summary>
    public string Asked(string search) => View == "library" && Favorites && Place(search) && ParentId is null ? FavoriteTypes : Types;
    /// <summary>Where a list is kept in the library cache.</summary>
    public string Key(string search, CatalogQuery query) => $"{View}:{(Favorites ? "favorites" : "")}{(AllCollections ? "collections" : "")}:{Parent}:{search}:{query.CacheKey}";
    /// <summary>Where Jellyfin's titles are asked from: the saga shown, else the library chosen (or all of them).</summary>
    public string? Parent => Saga?.Id ?? ParentId;
    /// <summary>The order asked: a saga's titles in the order they came out, unless another one is chosen.</summary>
    public string Sort(string chosen)
    {
        // A sort this page does not offer (« Dernière lecture » kept from Films on Your library): the default.
        if (!CatalogQuery.Offered(chosen, Types)) chosen = "recent";
        return Saga is not null && chosen is "" or "recent" ? "saga" : chosen;
    }
    /// <summary>
    /// The page whose sort is kept from one launch to the next (<see cref="SavedSorts"/>): Movies, Shows, Your library,
    /// a library; null on a person's, a studio's or a collection's titles, every collection, Home and Search.
    /// </summary>
    public string? SortPage => Person is null && Studio is null && Saga is null && !AllCollections ? SavedSorts.Page(View, ParentId) : null;
    public string PageTitle => View switch { "Movie" => L("Films", "Movies"), "Series" => L("Séries & animes", "Shows & anime"), "library" => L("Ta bibliothèque", "Your library"), "offline" => L("Sur ce PC", "On this PC"), "search" => L("Rechercher", "Search"), _ => L("Explorer", "Browse") };
    public string Description => AllCollections ? L("Tes collections et les sagas rangées par Jellyfin.", "Your collections, and the ones Jellyfin makes for movie series.") : View == "search" ? L("Un film, une série, un épisode, une collection, un acteur ou un studio de ta bibliothèque.", "A movie, a show, an episode, a collection, an actor or a studio from your library.")
        : Favorites ? L("Les histoires que tu gardes à portée de main.", "The stories you keep close at hand.") : L("Trouve ta prochaine séance dans ta bibliothèque.", "Find your next show in your library.");
    /// <summary>The search page before anything is typed: an invitation, not every title (Jellyfin is not asked).</summary>
    public bool AwaitsSearch(string search) => View == "search" && search.Length == 0 && Person is null && Studio is null && Saga is null;
    /// <summary>
    /// The filters behind « Filtrer » that are not at « Tous »: genre, year, progress, library, picture, languages and
    /// rating (<see cref="LibraryFilters"/>). The sort and the
    /// favourites stay in sight, beside it.
    /// </summary>
    public int FilterCount(CatalogQuery query) => (query.Genre is null ? 0 : 1) + (query.Year is null ? 0 : 1) + (query.Played is null ? 0 : 1) + query.MoreFilters + (ParentId is not null && Saga is null ? 1 : 0);
    /// <summary>« Filtrer », or « Filtres · 2 » while two of them narrow the list.</summary>
    public static string FiltersLabel(int count) => count == 0 ? L("Filtrer", "Filter") : L($"Filtres · {count}", $"Filters · {count}");
    public string GridTitle(string search) => IsHome(search) ? L("Ajoutés récemment", "Recently added") : View == "offline" ? L("Prêts sans connexion", "Ready offline") : search.Length > 0 ? L($"Résultats pour « {search} »", $"Results for “{search}”")
        : AllCollections ? L("Collections", "Collections") : Person is { } shown ? PersonText(shown.Name, shown.Directed) : Studio is { } studio ? studio.Name : Saga is { } saga ? saga.Name : Favorites ? L("Tes favoris", "Your favorites") : L("Tous les titres", "All titles");
    /// <summary>
    /// « Actualiser » done (Windows, Mac): what Jellyfin's scan found, <paramref name="added"/> titles more on the list it
    /// started from; <paramref name="scanned"/> false: not an administrator, only the list was read again.
    /// </summary>
    public static string Scanned(bool scanned, int added) =>
        !scanned ? L("Liste rechargée. Seul un administrateur de Jellyfin peut lui faire analyser les dossiers : un nouveau fichier apparaît après sa prochaine analyse.", "List reloaded. Only a Jellyfin administrator can have it scan the folders: a new file shows up after its next scan.")
        : added > 0 ? L($"Bibliothèque à jour : {added} nouveau{(added > 1 ? "x" : "")} titre{(added > 1 ? "s" : "")}.", $"Library up to date: {added} new {(added == 1 ? "title" : "titles")}.")
        : L("Bibliothèque à jour : Jellyfin a vérifié tous tes dossiers.", "Library up to date: Jellyfin checked all your folders.");
    /// <summary>The words of « Actualiser » while Jellyfin scans, its progress from 0 to 1 when known.</summary>
    public static string Scanning(double? share) => share is { } p ? L($"Analyse… {p * 100:0} %", $"Scanning… {p * 100:0}%") : L("Analyse…", "Scanning…");
    public static string PersonText(string name, bool? directed) => directed switch { true => L("Réalisés par ", "Directed by "), false => L("Avec ", "With "), null => "" } + name;
    /// <summary>
    /// A search of two letters or more looks for people, studios, episodes and sagas too, as Mira web does; not in a
    /// person's, a studio's or a saga's titles nor « Sur ce PC ».
    /// </summary>
    public bool SearchesPeople(string search) => search.Length >= 2 && View != "offline" && Person is null && Studio is null && Saga is null && !AllCollections;
    /// <summary>The search found people, studios, episodes or sagas: without titles, the page shows them rather than « Aucun résultat ».</summary>
    public bool FoundBeside(string search) => SearchesPeople(search) && People.Count + Studios.Count + Episodes.Count + Sagas.Count > 0;
    /// <summary>« KR » for Keanu Reeves: in a person's circle when Jellyfin has no photo, as Mira web.</summary>
    public static string Initials(string name)
    {
        var letters = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(x => char.ToUpperInvariant(x[0]));
        return string.Concat(letters) is { Length: > 0 } text ? text : "?";
    }
    public static string CountText(int count) => count.ToString("N0", Culture) + " " + Plural(count, "titre", "titres", "title", "titles");

    /// <summary>
    /// A row of Home that did not come: the one shown stays while Jellyfin gives no answer or fails (slow once, starting),
    /// where it would have gone until the next refresh; it goes when Jellyfin refuses it (a library no longer this account's).
    /// </summary>
    public static List<MediaItem>? RowAfter(Exception why, List<MediaItem>? shown) =>
        why is HttpRequestException { StatusCode: { } status } && (int)status < 500 ? null : shown;

    /// <summary>
    /// A new account or none: nothing of the previous one stays, the page it was on included (every collection, a
    /// person's titles…): the next one's Home asked Jellyfin for collections only.
    /// </summary>
    public void Clear()
    {
        Person = null; Studio = null; Saga = null; ParentId = null; AllCollections = Favorites = false; Shelves = [];
        Items = []; Resume = []; NextUp = []; RecentPlayback = []; HiddenResume = []; People = []; Studios = []; Episodes = []; Sagas = []; TotalCount = 0; Grouping = CollectionShelf.Index.None;
    }
    /// <summary>
    /// A page kept as it was left (<see cref="PageMemory"/>): its titles, and how many Jellyfin had sent and how many a
    /// collection's card took the place of; else « 40 titles » counted again and a quiet refresh asking fewer than before.
    /// </summary>
    public void Recall(List<MediaItem> items, int total, int fetched, int absorbed)
    {
        _items = items; TotalCount = total; (Fetched, Absorbed) = (Math.Max(fetched, items.Count), Math.Max(0, absorbed)); Silent = false;
    }
    /// <summary>A page kept as it was left, with what its search found beside the titles (people, studios, episodes, sagas).</summary>
    public void Recall(PageMemory.State page)
    {
        Recall(page.Items, page.TotalCount, page.Fetched, page.Absorbed);
        (People, Studios, Episodes, Sagas) = (page.People ?? [], page.Studios ?? [], page.Episodes ?? [], page.Sagas ?? []);
    }
    /// <summary>A page from Jellyfin: the first replaces the list, the next ones (loaded as the grid scrolls) add what is new.</summary>
    /// <param name="search">The list's search: a collection's titles are grouped only where <see cref="Groups"/> says, with <paramref name="query"/>.</param>
    public void Receive(ItemsResult result, bool more, string search = "", CatalogQuery? query = null)
    {
        var (fetched, absorbed) = more ? (Fetched, Absorbed) : (0, 0);
        var page = WithoutTrashed(result.Items);
        if (Groups(search, query ?? new()) && Grouping.Shelves.Count > 0)
        {
            var placed = (more ? Items : []).Where(x => x.Shelf is not null).Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var shown = CollectionShelf.Collapse(page, Grouping, Types, placed);
            absorbed += page.Count - shown.Count(x => x.Shelf is null);
            page = shown;
        }
        // The titles already there looked up once, not each against every one of them: 5,000 films made it a scan of
        // hundreds of thousands at each page (2026-12-11).
        if (more) { var known = _items.Select(x => x.Id).ToHashSet(StringComparer.Ordinal); _items.AddRange(page.Where(x => !known.Contains(x.Id))); } else _items = page;
        (Fetched, Absorbed) = (fetched + result.Items.Count, absorbed);
        TotalCount = result.TotalRecordCount - (result.Items.Count - WithoutTrashed(result.Items).Count); _listed = result.TotalRecordCount; Silent = false;
    }
    /// <summary>« Continuer à regarder »: Jellyfin's resume and next-up rows with what this PC played, without what was taken out.</summary>
    /// <summary>
    /// On top of Films, the film last started; on top of Séries, the episode the show last watched picks up at: each page
    /// its own way back in. Only on the whole list (no search, filter, favourites or person), never on Home, which has its row.
    /// </summary>
    public MediaItem? PickUp(string search, CatalogQuery query) =>
        View is not ("Movie" or "Series") || AllCollections || search.Length > 0 || Favorites || Person is not null || Studio is not null || Saga is not null || FilterCount(query) > 0 ? null
        : ContinueRow().FirstOrDefault(x => x.Type == (View == "Movie" ? "Movie" : "Episode"));
    /// <summary>« À REPRENDRE », « À SUIVRE » (an episode not begun yet) above its title.</summary>
    public static string PickUpLabel(MediaItem item) => item.Resumable ? L("À REPRENDRE", "PICK UP WHERE YOU LEFT") : L("À SUIVRE", "UP NEXT");
    /// <summary>« 2023 · 2 h 20 · 1 h 27 restantes », « S02 E04 · L’épisode · 12 min restantes ».</summary>
    public static string PickUpLine(MediaItem item) => string.Join("  ·  ", new[]
    {
        item.Type == "Episode" ? item.EpisodeCode : item.ProductionYear?.ToString() ?? "",
        item.Type == "Episode" ? item.Name : item.DurationLabel, MediaQuality.Left(item) ?? ""
    }.Where(x => x.Length > 0));
    public List<MediaItem> ContinueRow() => WithoutTrashed(ContinueWatching.WithoutHidden(ContinueWatching.Order(Resume, NextUp, RecentPlayback), HiddenResume, RecentPlayback));

    /// <summary>How long a title sent to the Recycle Bin from Mira stays out of Jellyfin's answers (its scan takes it out for good).</summary>
    public static readonly TimeSpan TrashedFor = TimeSpan.FromMinutes(15);
    private readonly Dictionary<string, (DateTimeOffset Until, string? File)> _trashed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The list without the titles (and their episodes) sent to the Recycle Bin a moment ago.</summary>
    public List<MediaItem> WithoutTrashed(List<MediaItem> items, DateTimeOffset? now = null)
    {
        if (_trashed.Count == 0) return items;
        var at = now ?? DateTimeOffset.UtcNow;
        foreach (var gone in _trashed.Where(x => x.Value.Until <= at).Select(x => x.Key).ToList()) _trashed.Remove(gone);
        return _trashed.Count == 0 ? items : items.Where(x => !_trashed.ContainsKey(x.Id) && (x.SeriesId is null || !_trashed.ContainsKey(x.SeriesId))).ToList();
    }
    /// <summary>
    /// The titles sent to the Recycle Bin whose file is there again (downloaded again, put back): no longer kept out of
    /// Jellyfin's answers. Placed under the same name, a title keeps its id: Mira hid it for a quarter of an hour once
    /// back, while Downloads said « available in Jellyfin » (Dell, 2026-12-27). The disk is read off the interface's
    /// thread, and only while a title is kept out. True when one came back.
    /// </summary>
    public async Task<bool> ReturnedAsync()
    {
        var away = _trashed.Where(x => x.Value.File is not null).ToList();
        if (away.Count == 0) return false;
        var back = await Task.Run(() => away.Where(x => TitleFiles.HasVideo(x.Value.File!)).ToList());
        // Deleted once more meanwhile: that one stays out.
        return back.Count(x => _trashed.TryGetValue(x.Key, out var now) && now == x.Value && _trashed.Remove(x.Key)) > 0;
    }
    private CollectionShelf.Index WithoutTrashed(CollectionShelf.Index index) => _trashed.Count == 0 || index.Shelves.Count == 0 ? index
        : new(index.Shelves.Select(x => x with { Titles = WithoutTrashed([.. x.Titles]) }));
    /// <summary>The titles of the banner on Windows (<see cref="Banner"/>): the row given, then the latest titles of the grid.</summary>
    public List<MediaItem> HeroCandidates(IEnumerable<MediaItem> row) => Banner(row, Items);
    /// <summary>The titles of the banner, at most, and how many of them come from Continue watching while there are enough others.</summary>
    public const int BannerSize = 5, BannerLead = 2;
    /// <summary>
    /// The banner's titles: a latest addition first, then in turn a title of Continue watching and an addition, two of
    /// the row in all (ogsas, 2026-12-24: « the recent addition first is better »). The row lies on the banner's picture:
    /// opened on its first title, Home showed the same film twice. An addition already in the row is left to it, one per
    /// series; when either runs out, the other goes on, <see cref="BannerSize"/> at most. <paramref name="shows"/>: a
    /// latest title the banner can show (the Mac leaves out one without a backdrop). The iPhone keeps its own order, the
    /// row first (HomeContent.banner): its row is not on the picture.
    /// </summary>
    public static List<MediaItem> Banner(IEnumerable<MediaItem> row, IEnumerable<MediaItem> latest, Func<MediaItem, bool>? shows = null)
    {
        var seen = new HashSet<string>();
        List<MediaItem> resumed = [.. row.Where(x => seen.Add(ContinueWatching.Group(x)))], added = [.. latest.Where(x => (shows?.Invoke(x) ?? true) && seen.Add(ContinueWatching.Group(x)))];
        var shown = new List<MediaItem>(); int next = 0, taken = 0;
        while (shown.Count < BannerSize && (next < added.Count || taken < resumed.Count))
        {
            var addition = next < added.Count && (shown.Count % 2 == 0 || taken >= Math.Min(BannerLead, resumed.Count));
            shown.Add(addition ? added[next++] : taken < resumed.Count ? resumed[taken++] : added[next++]);
        }
        return shown;
    }
    /// <summary>The title playing, put first in the recent list and in « Continuer à regarder » while it has a position.</summary>
    public void Remember(MediaItem snapshot)
    {
        // A bonus (an opening, a trailer) is played, never picked up again: not in the row (ContinueWatching.Counts).
        if (!ContinueWatching.Counts(snapshot)) return;
        RecentPlayback = ContinueWatching.History(RecentPlayback.Append(snapshot));
        Resume.RemoveAll(x => x.Id == snapshot.Id);
        if (snapshot.Resumable) Resume.Insert(0, snapshot);
    }
    /// <summary>
    /// Seen or not seen, in every list holding a copy (and in <paramref name="others"/>, the title page's): from the
    /// start next time. A series takes its episodes with it.
    /// </summary>
    public void MarkPlayed(MediaItem item, bool played, IReadOnlyCollection<MediaItem> episodes, IEnumerable<MediaItem> others)
    {
        RecentPlayback.RemoveAll(x => x.Id == item.Id || x.SeriesId == item.Id);
        foreach (var known in Items.Concat(Resume).Concat(NextUp).Concat(episodes).Concat(others).Append(item).Where(x => x.Id == item.Id))
        { known.UserData.Played = played; known.UserData.PlaybackPositionTicks = 0; }
        if (item.Type == "Series") foreach (var episode in episodes.Concat(Resume).Where(x => x.SeriesId == item.Id)) { episode.UserData.Played = played; episode.UserData.PlaybackPositionTicks = 0; }
    }
    /// <summary>A film or series gone from Jellyfin (sent to the Recycle Bin from Mira): out of every list, its episodes with it.</summary>
    /// <param name="file">Its video, or the series' folder: there again, the title is back (<see cref="ReturnedAsync"/>).</param>
    public void Forget(string id, DateTimeOffset? now = null, string? file = null)
    {
        // Jellyfin lists a title sent to its Recycle Bin until its next scan: kept out of what it sends meanwhile.
        _trashed[id] = ((now ?? DateTimeOffset.UtcNow) + TrashedFor, file);
        bool Of(MediaItem x) => x.Id == id || x.SeriesId == id;
        // Out of Jellyfin's list too: the next page starts one place earlier, or a title would be skipped.
        var removed = Items.RemoveAll(Of); (_total, _listed) = (_total - removed, _listed - removed); Fetched = Math.Max(0, Fetched - removed);
        Resume.RemoveAll(Of); NextUp.RemoveAll(Of); RecentPlayback.RemoveAll(Of); Episodes.RemoveAll(Of);
        foreach (var shelf in Shelves.Values) shelf.RemoveAll(Of);
        Grouping = WithoutTrashed(Grouping);
    }
    /// <summary>A favourite or not, in every list holding a copy; out of the list when only favourites show. True when it left the list.</summary>
    public bool MarkFavorite(MediaItem item, bool favorite, IEnumerable<MediaItem> others)
    {
        foreach (var known in Items.Concat(Resume).Concat(NextUp).Concat(Shelves.Values.SelectMany(x => x)).Concat(others).Where(x => x.Id == item.Id)) known.UserData.IsFavorite = favorite;
        // The home page's « Your favorites » row follows at once: the title in front (Jellyfin's next answer puts it in
        // its place), or out of it.
        if (Shelves.TryGetValue(HomeLayout.Favorites, out var row))
        {
            row.RemoveAll(x => x.Id == item.Id);
            if (favorite && item.Type is "Movie" or "Series" or "BoxSet") row.Insert(0, item);
        }
        if (!Favorites || favorite) return false;
        var removed = Items.RemoveAll(x => x.Id == item.Id);
        (_total, _listed) = (Math.Max(0, _total - 1), Math.Max(0, _listed - 1)); Fetched = Math.Max(0, Fetched - removed);
        return true;
    }

    /// <summary>What an empty page says: a search, filters, the favourites, or an empty library (then where videos go).</summary>
    public CatalogEmpty Empty(string search, CatalogQuery query, bool demo)
    {
        var filtered = query.Genre is not null || query.Year is not null || query.Played is not null || query.MoreFilters > 0 || ParentId is not null && Saga is null || query.PersonId is not null || query.StudioId is not null;
        // Nothing at all in the library (not a search, a filter or the favourites): where videos go is what is missing.
        var emptyLibrary = !demo && search.Length == 0 && !filtered && !Favorites && View is "home" or "library" && Resume.Count == 0;
        // A page of movies or of shows with nothing in it: the same question, where videos go.
        var emptyKind = !demo && search.Length == 0 && !filtered && !Favorites && !AllCollections && Saga is null && View is "Movie" or "Series";
        var (icon, title, hint) = (search.Length, filtered) switch
        {
            _ when Silent => ("server", L("Jellyfin n’a pas donné cette liste", "Jellyfin didn’t send this list"), L("Elle s’affichera dès qu’il répondra : actualise pour réessayer.", "It will show up as soon as it answers: refresh to try again.")),
            _ when AwaitsSearch(search) => ("search", L("Que veux-tu regarder ?", "What do you want to watch?"), L("Tape le nom d’un film, d’une série, d’un épisode, d’une collection, d’un acteur ou d’un studio.", "Type the name of a movie, a show, an episode, a collection, an actor or a studio.")),
            ( > 0, _) => ("search", L($"Aucun résultat pour « {search} »", $"No results for “{search}”"), L("Vérifie l’orthographe ou essaie un autre titre.", "Check the spelling or try another title.")),
            (_, true) => ("sliders", L("Aucun titre ne correspond à ces filtres", "No titles match these filters"), L("Élargis ta sélection pour retrouver tes titres.", "Widen your selection to find your titles.")),
            _ when View == "offline" => ("laptop", L("Rien sur ce PC pour l’instant", "Nothing on this PC yet"), L("Sur la fiche d’un film ou d’une série, le bouton ⤓ garde le titre sur ce PC pour le regarder sans connexion.", "On a movie or show’s page, the ⤓ button keeps the title on this PC to watch offline.")),
            _ when Favorites => ("heart", L("Aucun favori ici pour l’instant", "No favorites here yet"), L("Depuis la fiche d’un titre, choisis « Ajouter aux favoris » pour le retrouver ici.", "On a title’s page, choose “Add to favorites” to find it here.")),
            _ when emptyLibrary => ("folder", L("Ta bibliothèque est vide", "Your library is empty"), L("Range tes films et séries dans les dossiers de Jellyfin : ils apparaîtront ici.", "Put your movies and shows in Jellyfin’s folders: they’ll show up here.")),
            _ when Saga is not null => ("film", L("Aucun titre dans cette collection", "No titles in this collection"), L("Ajoute-y un film ou une série depuis son menu « Ajouter à une collection… ».", "Add a movie or show to it from its menu, “Add to collection…”.")),
            // An episode dropped straight into Shows is in no series for Jellyfin, so on no page (seen on 12.1, 2026-12-27).
            _ when emptyKind && View == "Series" => ("library", L("Aucune série pour l’instant", "No shows yet"), L("Donne à chaque série son propre dossier, dans Séries ou Animes : un épisode posé seul n’apparaît pas.", "Give each show its own folder, in Shows or Anime: an episode left on its own doesn’t show up.")),
            _ => ("library", L("Rien à afficher ici", "Nothing to show here"), L("Les titres ajoutés à ta bibliothèque Jellyfin apparaîtront ici.", "Titles added to your Jellyfin library will show up here."))
        };
        // A search alone has its own ×: « Réinitialiser les filtres » only when a filter or the favourites narrow the list.
        return new(icon, title, hint, Reset: !AwaitsSearch(search) && (filtered || Favorites || search.Length > 0 && View != "search"), Guide: (emptyLibrary || emptyKind) && !Silent);
    }

    /// <summary>The demo's list for this page, searched, filtered and sorted as Jellyfin would.</summary>
    public void ShowDemo(List<MediaItem> all, string search, CatalogQuery query)
    {
        Resume = all.Where(x => x.Progress > 0).ToList(); NextUp = [];
        if (AwaitsSearch(search)) { Items = []; TotalCount = 0; return; }
        var items = all.Where(x => (View is not ("Movie" or "Series") || x.Type == View) && (!Favorites || x.UserData.IsFavorite) &&
            (search.Length == 0 || x.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase))).ToList();
        if (View != "home")
        {
            items = items.Where(x => (query.Genre is null || GenreGroups.Has(x.Genres, query.Genre)) && (query.Year is null || x.ProductionYear == query.Year) && (query.Played is null || x.UserData.Played == query.Played)
                && (query.MinRating is null || x.CommunityRating >= query.MinRating)).ToList();
            items = query.Sort switch
            {
                "title" => items.OrderBy(x => x.Name).ToList(),
                "year" => items.OrderByDescending(x => x.ProductionYear).ToList(),
                "rating" => items.OrderByDescending(x => x.CommunityRating).ToList(),
                "played" => items.OrderByDescending(x => x.UserData.LastPlayedDate ?? DateTimeOffset.MinValue).ThenByDescending(x => x.Progress).ToList(),
                "runtime" => items.OrderBy(x => x.RunTimeTicks ?? long.MaxValue).ToList(),
                _ => items
            };
        }
        Items = items; TotalCount = items.Count;
    }
}

/// <summary>An empty page: its icon, title and hint, and whether « Réinitialiser » and the guide are offered.</summary>
public readonly record struct CatalogEmpty(string Icon, string Title, string Hint, bool Reset, bool Guide);
